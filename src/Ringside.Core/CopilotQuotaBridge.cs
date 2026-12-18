using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Tasks;

namespace Ringside;

/// <summary>One-way snapshot from a separate GitHub Copilot SDK client. No account access.</summary>
internal sealed class CopilotQuotaBridge(string directory)
{
    static readonly (string Key, string Label)[] Groups =
    [
        ("premium_interactions", "Premium interactions"),
        ("chat", "Chat"),
        ("completions", "Completions")
    ];
    static readonly JsonSerializerOptions Json = new()
    {
        MaxDepth = 8, AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow
    };
    sealed record Row(string Group, DateTimeOffset ObservedAt, double? RemainingPercentage, bool Unlimited, DateTimeOffset? ResetAt);
    sealed record Feed(Guid Consent, Row[] Rows);
    internal string FilePath => Path.Combine(directory, "copilot-quota.json");
    static bool Locked(Func<bool> action) => ProviderFile.Locked("Ringside.CopilotQuota", action);

    public bool Connect() => Locked(() =>
    {
        if (Load() is null) Save(new(Guid.NewGuid(), []));
        return true;
    });

    public bool Disconnect() => Locked(() =>
    {
        if (File.Exists(FilePath)) File.Delete(FilePath);
        return true;
    });

    public ProviderUsage Read()
    {
        try
        {
            var feed = Load();
            if (feed is null) return ProviderUsage.Off;
            if (feed.Rows.Length == 0) return ProviderUsage.Waiting;
            var rows = feed.Rows.Select(r => new QuotaReading(r.Group, r.ObservedAt,
                r.RemainingPercentage / 100, null, r.ResetAt) { Unlimited = r.Unlimited }).ToArray();
            return new(ProviderState.Available, rows);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return ProviderUsage.Unavailable;
        }
    }

    // Silent callback. The caller can distinguish rejected input from unavailable local storage.
    public static int Run()
    {
        try
        {
            var bridge = new CopilotQuotaBridge(Paths.Data);
            if (bridge.Load()?.Consent is not { } consent) return 3;
            if (!Console.IsInputRedirected) return 2;
            var read = Task.Run(() => ProviderFile.Input(Console.OpenStandardInput()));
            if (!read.Wait(TimeSpan.FromSeconds(2)) || read.Result is not { } bytes) return 2;
            return bridge.Accept(bytes, DateTimeOffset.UtcNow, consent);
        }
        catch (Exception) { return 3; }
    }

    internal int Accept(byte[] bytes, DateTimeOffset now, Guid? consent = null)
    {
        if (bytes.Length is 0 or > ProviderFile.MaxBytes) return 2;
        int result = 3;
        bool saved = Locked(() =>
        {
            var feed = Load();
            if (feed is null || (consent.HasValue && consent != feed.Consent)) return false;
            Row[]? rows;
            try { rows = Parse(bytes, now); }
            catch (JsonException) { rows = null; }
            if (rows is null) { result = 2; return false; }
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var prior = feed.Rows.FirstOrDefault(r => r.Group == row.Group);
                if (prior is null) continue;
                if (prior.ObservedAt > now) return false;
                if ((row with { ObservedAt = prior.ObservedAt }) == prior) rows[i] = prior;
            }
            if (!feed.Rows.SequenceEqual(rows)) Save(feed with { Rows = rows });
            result = rows.Any(r => !r.Unlimited && r.RemainingPercentage is null) ? 2 : 0;
            return true;
        });
        return saved || result == 2 ? result : 3;
    }

    // The SDK map has arbitrary keys. Select only documented types, never copy account metadata.
    static Row[]? Parse(byte[] bytes, DateTimeOffset now)
    {
        using var doc = JsonDocument.Parse(bytes, new JsonDocumentOptions { MaxDepth = 12, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("quotaSnapshots", out var map) ||
            map.ValueKind != JsonValueKind.Object) return null;
        var rows = new List<Row>();
        foreach (var (key, label) in Groups)
        {
            if (!map.TryGetProperty(key, out var item)) continue;
            rows.Add(ParseRow(item, label, now) ?? new(label, now, null, false, null));
        }
        return rows.ToArray();
    }

    static Row? ParseRow(JsonElement item, string label, DateTimeOffset now)
    {
        if (item.ValueKind != JsonValueKind.Object ||
            !item.TryGetProperty("entitlementRequests", out var entitlement) ||
            entitlement.ValueKind != JsonValueKind.Number || !entitlement.TryGetInt64(out long limit) ||
            limit < -1) return null;
        // Accepted unlimited shapes are the documented -1 sentinel and an
        // explicit unlimited flag with a zero quota. Never infer it from zero.
        bool unlimited = limit == -1;
        if (item.TryGetProperty("isUnlimitedEntitlement", out var flag))
        {
            if (flag.ValueKind is not (JsonValueKind.True or JsonValueKind.False)) return null;
            unlimited = flag.GetBoolean();
            if (unlimited ? limit > 0 : limit <= 0) return null;
        }
        if (!unlimited && limit == 0) return null;

        DateTimeOffset? reset = null;
        if (item.TryGetProperty("resetDate", out var date) && date.ValueKind != JsonValueKind.Null)
        {
            if (date.ValueKind != JsonValueKind.String || date.GetString() is not { Length: >= 20 } iso ||
                !(iso.EndsWith('Z') || iso[^6] is '+' or '-') || !date.TryGetDateTimeOffset(out var at)) return null;
            reset = at;
        }
        if (unlimited) return new(label, now, null, true, reset);
        if (!item.TryGetProperty("remainingPercentage", out var p) || p.ValueKind != JsonValueKind.Number ||
            !p.TryGetDouble(out var pct) || !double.IsFinite(pct) || pct is < 0 or > 100) return null;
        return new(label, now, pct, false, reset);
    }

    Feed? Load()
    {
        if (!File.Exists(FilePath)) return null;
        using var input = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        if (input.Length > 4096) throw new JsonException();
        var feed = JsonSerializer.Deserialize<Feed>(input, Json);
        if (feed is null || feed.Consent == Guid.Empty || feed.Rows is null || feed.Rows.Length > Groups.Length ||
            feed.Rows.Any(r => r is null || !Groups.Any(g => g.Label == r.Group) || r.ObservedAt == default ||
                r.RemainingPercentage is < 0 or > 100 || (r.Unlimited && r.RemainingPercentage.HasValue)) ||
            feed.Rows.Select(r => r.Group).Distinct().Count() != feed.Rows.Length) throw new JsonException();
        return feed;
    }

    void Save(Feed feed) => ProviderFile.Write(FilePath, feed, Json);
}
