using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Ringside;

/// <summary>The desktop poll publishes only approved fields. MCP clients never open provider files.</summary>
internal static class AssistantCache
{
    internal sealed record Window(string Label, double UsedPercent, DateTimeOffset? ResetsAt, ResetKind ResetKind, bool Lapsed);
    internal sealed record Usage(DateTimeOffset? AsOf, DateTimeOffset? FreshUntil, Window[] Windows, bool ReadFailed = false);
    internal sealed record Session(Guid Id, DateTimeOffset LastLogWriteAt);
    internal sealed record State(DateTimeOffset CollectedAt, Usage Claude, Usage Codex, Session[]? CodexSessions);

    static readonly Regex WindowLabel = new(@"\A(?:Limit|Daily|Weekly|[0-9]{1,10}-(?:hour|day|min))\z", RegexOptions.CultureInvariant);
    static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);
    static readonly TimeSpan DefaultUsageAge = TimeSpan.FromHours(1);
    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    const int MaxCacheBytes = 64 * 1024;
    static string FilePath => Path.Combine(Paths.Data, "assistant-cache.json");

    internal static State Capture(DateTimeOffset now, Snapshot? claude, Snapshot? codex, Session[]? sessions) =>
        new(now, Project(claude), Project(codex), sessions?.Take(4).ToArray());

    static Usage Project(Snapshot? snapshot)
    {
        if (snapshot is null) return new(null, null, [], ReadFailed: true);
        var asOf = snapshot.AsOf;
        var age = snapshot.StaleAfter ?? DefaultUsageAge;
        var validTime = asOf is { } seen && seen < DateTimeOffset.MaxValue - age;
        return new(asOf, validTime ? asOf + age : null,
            snapshot.Windows.Where(w => IsSafeLabel(w.Label) && double.IsFinite(w.Percent))
                .Take(8)
                .Select(w => new Window(w.Label, Math.Clamp(w.Percent, 0, 100), w.ResetsAt, w.Kind, w.Lapsed))
                .ToArray());
    }

    internal static void Publish(State state)
    {
        // Keep the temporary file beside the final file so a reader sees one complete sample.
        Directory.CreateDirectory(Paths.Data);
        string target = FilePath;
        string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(temp, options))
                JsonSerializer.Serialize(file, state, Json);
            File.Move(temp, target, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }

    internal static (State? Sample, string Status) Read(DateTimeOffset now, Func<Stream>? open = null)
    {
        try
        {
            using var file = open is null ? SharedFile.Open(FilePath) : open();
            if (file.Length > MaxCacheBytes) return (null, "error");
            var state = JsonSerializer.Deserialize<State>(file, Json);
            if (state is null || state.Claude?.Windows is null || state.Codex?.Windows is null ||
                state.CollectedAt == default || state.CollectedAt > now.AddSeconds(5))
                return (null, "error");
            return now - state.CollectedAt >= CacheLifetime ? (null, "stale") : (state, "fresh");
        }
        catch (UnauthorizedAccessException) { return (null, "permission_denied"); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return (null, "unavailable"); }
        catch (Exception e) when (e is IOException or JsonException or NotSupportedException) { return (null, "error"); }
    }

    internal static object Providers(bool sessionsEnabled) => new
    {
        providers = new[]
        {
            new { id = "claude", usage = true, sessions = "unavailable" },
            new { id = "codex", usage = true, sessions = sessionsEnabled ? "enabled" : "disabled" }
        }
    };

    internal static object GetUsage(DateTimeOffset now, Func<Stream>? open = null)
    {
        var (sample, status) = Read(now, open);
        return new
        {
            cache_status = status,
            providers = new[] { FormatUsage("claude", sample?.Claude, status, now), FormatUsage("codex", sample?.Codex, status, now) }
        };
    }

    internal static object GetSessions(DateTimeOffset now, bool enabled, Func<Stream>? open = null)
    {
        if (!enabled) return new { status = "disabled", provider = "codex", claude_status = "unavailable" };
        var (sample, status) = Read(now, open);
        if (sample?.CodexSessions is not { } sessions)
            return new { status = sample is null ? status : "unavailable", provider = "codex", claude_status = "unavailable" };
        return new
        {
            status = "fresh",
            provider = "codex",
            claude_status = "unavailable",
            sessions = sessions.OfType<Session>().Where(s => s.Id != Guid.Empty &&
                s.LastLogWriteAt != default && s.LastLogWriteAt <= now.AddSeconds(5))
                .DistinctBy(s => s.Id).Take(4).ToArray()
        };
    }

    static object FormatUsage(string provider, Usage? usage, string cacheStatus, DateTimeOffset now)
    {
        if (usage is null) return new { provider, status = cacheStatus };
        if (usage.ReadFailed) return new { provider, status = "error" };
        var safeWindows = usage.Windows.OfType<Window>().Where(w =>
            IsSafeLabel(w.Label) && double.IsFinite(w.UsedPercent) && w.UsedPercent is >= 0 and <= 100 &&
            Enum.IsDefined(w.ResetKind)).Take(8).ToArray();
        if (safeWindows.Length == 0) return new { provider, status = "unavailable" };
        if (usage.AsOf is not { } asOf || usage.FreshUntil is not { } until || asOf > now.AddSeconds(5))
            return new { provider, status = "unavailable" };
        if (until <= now || now - asOf >= DefaultUsageAge)
            return new { provider, status = "stale", as_of = asOf };
        var windows = safeWindows.Select(w =>
        {
            bool elapsed = w.Lapsed || w.ResetsAt <= now;
            return new
            {
                label = w.Label,
                status = elapsed ? "reset_elapsed" : "fresh",
                used_percent = elapsed ? (double?)null : w.UsedPercent,
                remaining_percent = elapsed ? (double?)null : 100 - w.UsedPercent,
                resets_at = w.ResetsAt,
                reset_kind = JsonNamingPolicy.SnakeCaseLower.ConvertName(w.ResetKind.ToString())
            };
        }).ToArray();
        return new { provider, status = windows.Any(w => w.status == "fresh") ? "fresh" : "reset_elapsed", as_of = asOf, windows };
    }

    static bool IsSafeLabel(string? label) => label is not null && label.Length <= 16 && WindowLabel.IsMatch(label);
}
