using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace Ringside;

/// <summary>Opt-in Antigravity CLI status line. Only the local quota projection crosses this boundary.</summary>
internal sealed class AntigravityBridge(string directory)
{
    const int MaxBytes = 64 * 1024;
    const int MaxGroups = 32;
    const int MaxResetSeconds = 366 * 24 * 60 * 60;
    static readonly JsonSerializerOptions Json = new() { MaxDepth = 8, AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    static readonly NamedWaitHandleOptions User = new() { CurrentUserOnly = true, CurrentSessionOnly = OperatingSystem.IsWindows() };
    sealed record Feed(Guid Consent, QuotaReading[] Rows);
    internal string FilePath => Path.Combine(directory, "antigravity-quota.json");

    public ProviderUsage Read()
    {
        try
        {
            var feed = Load();
            if (feed is null) return ProviderUsage.Off;
            return feed.Rows.Length == 0 ? ProviderUsage.Waiting : new(ProviderState.Available, feed.Rows);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return ProviderUsage.Unavailable;
        }
    }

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

    public static int Run()
    {
        // Never echo stdin, provider details or error text to the terminal.
        try
        {
            if (!Console.IsInputRedirected) return 0;
            var bridge = new AntigravityBridge(Paths.Data);
            var consent = bridge.Load()?.Consent;
            if (consent is null) return 0;
            var read = Task.Run(() => Input(Console.OpenStandardInput()));
            if (read.Wait(TimeSpan.FromSeconds(2)) && read.Result is { } bytes)
                bridge.Accept(bytes, DateTimeOffset.UtcNow, consent);
        }
        catch (Exception) { /* A status callback must not interrupt the host. */ }
        return 0;
    }

    internal static byte[]? Input(Stream stream)
    {
        var bytes = new byte[MaxBytes + 1];
        int n = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        return n is > 0 and <= MaxBytes ? bytes[..n] : null;
    }

    internal bool Accept(byte[] input, DateTimeOffset now, Guid? consent = null)
    {
        if (input.Length is 0 or > MaxBytes) return false;
        return Locked(() =>
        {
            var feed = Load();
            if (feed is null || (consent.HasValue && feed.Consent != consent)) return false;
            var rows = Parse(input, now, feed.Consent);
            if (rows is null) return false;
            // Keep the first local observation per bucket. Repeated identical
            // values and ticking countdowns do not establish a new reading.
            for (int i = 0; i < rows.Length; i++)
            {
                var row = rows[i];
                var old = feed.Rows.FirstOrDefault(r => r.BucketKey == row.BucketKey);
                if (old is null) continue;
                if (old.ObservedAt > now) return false;
                if (old.FractionLeft == row.FractionLeft && old.AmountLeft == row.AmountLeft &&
                    old.Disabled == row.Disabled && (old.ResetAt == row.ResetAt || row.RelativeReset))
                    rows[i] = old with { Group = row.Group };
            }
            if (feed.Rows.SequenceEqual(rows)) return false;
            Save(feed with { Rows = rows });
            return true;
        });
    }

    static QuotaReading[]? Parse(byte[] data, DateTimeOffset now, Guid consent)
    {
        using var doc = JsonDocument.Parse(data, new JsonDocumentOptions { MaxDepth = 24, AllowDuplicateProperties = false });
        var root = doc.RootElement;
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("product", out var product) ||
            !product.ValueEquals("antigravity") || !root.TryGetProperty("quota", out var quota) ||
            quota.ValueKind != JsonValueKind.Object) return null;
        var items = quota.EnumerateObject().Take(MaxGroups + 1).ToArray();
        if (items.Length == 0) return [];
        if (items.Length > MaxGroups) return null;
        var rows = new List<QuotaReading>();
        int other = 0;
        foreach (var item in items.OrderBy(p => p.Name, StringComparer.Ordinal))
        {
            var value = item.Value;
            if (item.Name.Length is 0 or > 80 || value.ValueKind != JsonValueKind.Object) continue;
            // Bucket IDs are supplied by the host. Never forward arbitrary ID
            // text or model names to the UI, logs or cache.
            string group = Label(item.Name) ?? $"Quota group {++other}";
            bool disabled = value.TryGetProperty("disabled", out var flag) && flag.ValueKind == JsonValueKind.True;
            bool validFlag = flag.ValueKind is JsonValueKind.Undefined or JsonValueKind.True or JsonValueKind.False;
            double? fraction = null;
            long? count = null;
            if (!disabled && validFlag)
            {
                if (value.TryGetProperty("remaining_fraction", out var f))
                {
                    if (f.ValueKind == JsonValueKind.Number && f.TryGetDouble(out double v) && v is >= 0 and <= 1) fraction = v;
                }
                else if (value.TryGetProperty("remaining_amount", out var c) && c.ValueKind == JsonValueKind.Number &&
                    c.TryGetInt64(out long amount) && amount >= 0) count = amount;
            }
            DateTimeOffset? reset = null;
            bool relative = false;
            if (value.TryGetProperty("reset_time", out var t))
            {
                if (t.ValueKind == JsonValueKind.String && t.TryGetDateTimeOffset(out var absolute) &&
                    t.GetString() is { } iso && (iso.EndsWith('Z') || (iso.Length >= 22 && iso[^6] is '+' or '-')))
                    reset = absolute;
            }
            else if (value.TryGetProperty("reset_in_seconds", out var seconds) && seconds.ValueKind == JsonValueKind.Number &&
                seconds.TryGetInt32(out int remaining) && remaining is >= 0 and <= MaxResetSeconds &&
                now <= DateTimeOffset.MaxValue.AddSeconds(-remaining))
            {
                reset = now.AddSeconds(remaining);
                relative = true;
            }
            // Numbered labels can move when groups disappear. Match by a
            // per-connection digest without storing the original bucket name.
            var key = Convert.ToHexString(HMACSHA256.HashData(consent.ToByteArray(), Encoding.UTF8.GetBytes(item.Name)));
            rows.Add(new(group, now, fraction, count, reset, disabled, relative, key));
        }
        return rows.Count == 0 ? null : rows.ToArray();
    }

    static string? Label(string id) => id switch
    {
        "gemini-weekly" => "Gemini weekly",
        "gemini-pro" => "Gemini Pro",
        "gemini-flash" => "Gemini Flash",
        _ => null
    };

    Feed? Load()
    {
        if (!File.Exists(FilePath)) return null;
        using var file = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        var bytes = Input(file) ?? throw new JsonException();
        var feed = JsonSerializer.Deserialize<Feed>(bytes, Json);
        if (feed is null || feed.Consent == Guid.Empty || feed.Rows is null || feed.Rows.Length > MaxGroups ||
            feed.Rows.Any(r => r is null || !ValidGroup(r.Group) || r.ObservedAt == default ||
                r.BucketKey is not { Length: 64 } || !r.BucketKey.All(Uri.IsHexDigit) ||
                r.FractionLeft is < 0 or > 1 || r.AmountLeft is < 0 || (r.AmountLeft.HasValue && r.FractionLeft.HasValue)) ||
            feed.Rows.Select(r => r.BucketKey).Distinct().Count() != feed.Rows.Length ||
            feed.Rows.Select(r => r.Group).Distinct().Count() != feed.Rows.Length)
            throw new JsonException();
        return feed;
    }

    static bool ValidGroup(string name) => name is "Gemini weekly" or "Gemini Pro" or "Gemini Flash" ||
        (name is not null && Enumerable.Range(1, MaxGroups).Any(n => name == $"Quota group {n}"));

    void Save(Feed feed)
    {
        Directory.CreateDirectory(directory);
        string temp = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temp, options)) JsonSerializer.Serialize(output, feed, Json);
            File.Move(temp, FilePath, overwrite: true);
        }
        finally { File.Delete(temp); }
    }

    static bool Locked(Func<bool> action)
    {
        try
        {
            using var mutex = new Mutex(false, "Ringside.AntigravityQuota", User);
            try { if (!mutex.WaitOne(250)) return false; }
            catch (AbandonedMutexException) { }
            try { return action(); }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or PlatformNotSupportedException or WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }
}
