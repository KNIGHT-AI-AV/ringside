using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.Json;

namespace Ringside;

/// <summary>One local Grok Build profile. No machine-wide discovery or billing requests.</summary>
internal sealed class GrokBuildSource(string directory, string home, bool customHome)
{
    public GrokBuildSource(string directory, string home)
        : this(directory, home, !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("GROK_HOME"))) { }

    const int TailSize = 256 * 1024;
    const int MaxLine = 64 * 1024;
    const string Success = "billing: fetched credits config";
    internal string Marker => Path.Combine(directory, "grok-build.enabled");
    internal string LogPath => Path.Combine(Paths.Sandboxed ? directory : home, ".grok", "logs", "unified.jsonl");
    internal bool CustomHome => customHome;

    public bool SetEnabled(bool enabled, DateTimeOffset now)
    {
        try
        {
            if (!enabled)
            {
                if (File.Exists(Marker)) File.Delete(Marker);
                return true;
            }
            if (CustomHome) return false;
            Directory.CreateDirectory(directory);
            // No account identifier is available. Only accept observations after consent.
            using var output = new FileStream(Marker, FileMode.CreateNew, FileAccess.Write, FileShare.None);
            output.Write(Encoding.ASCII.GetBytes(now.ToString("O", CultureInfo.InvariantCulture)));
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public ProviderUsage Read()
    {
        try
        {
            if (!File.Exists(Marker)) return ProviderUsage.Off;
            if (CustomHome) return ProviderUsage.Unavailable;
            using var marker = File.OpenRead(Marker);
            if (marker.Length > 64) return ProviderUsage.Unavailable;
            using var reader = new StreamReader(marker);
            if (!DateTimeOffset.TryParseExact(reader.ReadToEnd(), "O", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var since)) return ProviderUsage.Unavailable;
            if (string.IsNullOrWhiteSpace(home) || !Path.IsPathFullyQualified(home) || !File.Exists(LogPath))
                return ProviderUsage.Waiting;
            using var file = new FileStream(LogPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return Latest(file, since);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or InvalidOperationException)
        {
            return ProviderUsage.Unavailable;
        }
    }

    static ProviderUsage Latest(FileStream file, DateTimeOffset since)
    {
        long total = file.Length;
        int length = (int)Math.Min(total, TailSize);
        file.Position = total - length;
        byte[] tail = new byte[length];
        file.ReadExactly(tail);
        // Never parse a partial record at the start of the bounded tail.
        int first = total == length ? 0 : Array.IndexOf(tail, (byte)'\n') + 1;
        if (total > length && first == 0) return ProviderUsage.Unavailable;
        for (int end = length; end > first;)
        {
            int start = Array.LastIndexOf(tail, (byte)'\n', end - 1, end - first) + 1;
            if (start < first) start = first;
            int count = end - start;
            end = start - 1;
            if (count == 0 || (count == 1 && tail[start] == '\r')) continue;
            if (count > MaxLine) return ProviderUsage.Unavailable;
            using var doc = JsonDocument.Parse(tail.AsMemory(start, count),
                new JsonDocumentOptions { MaxDepth = 32, AllowDuplicateProperties = false });
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || Text(root, "src") != "shell") continue;
            string? message = Text(root, "msg");
            if (message is not (Success or "billing: upstream error" or "billing: upstream request failed" or "billing: failed to parse response"))
                continue;
            if (!Time(root, "ts", out var seen)) return ProviderUsage.Unavailable;
            if (seen <= since) return ProviderUsage.Waiting;
            // The latest billing event is authoritative, including failures and incomplete data.
            if (message != Success || Text(root, "lvl") != "info" ||
                !Object(root, "ctx", out var ctx) || !Object(ctx, "config", out var config) ||
                !config.TryGetProperty("creditUsagePercent", out var pct) ||
                pct.ValueKind != JsonValueKind.Number || !pct.TryGetDouble(out var used) ||
                !double.IsFinite(used) || used is < 0 or > 100) return ProviderUsage.Unavailable;

            string label = "Coding credits";
            DateTimeOffset? reset = null;
            if (Object(config, "currentPeriod", out var period))
            {
                label = Text(period, "type") switch
                {
                    "USAGE_PERIOD_TYPE_WEEKLY" => "Weekly coding credits",
                    "USAGE_PERIOD_TYPE_MONTHLY" => "Monthly coding credits",
                    _ => label
                };
                if (Time(period, "end", out var endAt)) reset = endAt;
            }
            return new(ProviderState.Available, [new(label, seen, 1 - used / 100, null, reset)]);
        }
        return ProviderUsage.Waiting;
    }

    static bool Object(JsonElement parent, string name, out JsonElement value) =>
        parent.TryGetProperty(name, out value) && value.ValueKind == JsonValueKind.Object;

    static string? Text(JsonElement parent, string name) =>
        parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() : null;

    static bool Time(JsonElement parent, string name, out DateTimeOffset result)
    {
        result = default;
        return parent.TryGetProperty(name, out var value) && value.ValueKind == JsonValueKind.String &&
            value.GetString() is { Length: >= 20 } iso && (iso.EndsWith('Z') || iso[^6] is '+' or '-') &&
            value.TryGetDateTimeOffset(out result);
    }
}
