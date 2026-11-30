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
    internal sealed record Window(string Label, double UsedPercent, DateTimeOffset? ResetsAt, ResetKind ResetKind, bool Lapsed,
        Observation? Observed = null);
    // Reason is additive: readers from before it ignore the field, and the schema version is unchanged.
    internal sealed record Usage(DateTimeOffset? AsOf, DateTimeOffset? FreshUntil, Window[] Windows, bool ReadFailed = false,
        string? Reason = null);
    internal sealed record Session(Guid Id, DateTimeOffset LastLogWriteAt);
    internal sealed record State(DateTimeOffset CollectedAt, Usage Claude, Usage Codex, Session[]? CodexSessions,
        int SchemaVersion = 0);

    static readonly Regex WindowLabel = new(@"\A(?:Limit|Daily|Weekly|[0-9]{1,10}-(?:hour|day|min))\z", RegexOptions.CultureInvariant);
    static readonly TimeSpan CacheLifetime = TimeSpan.FromSeconds(60);
    internal const int SchemaVersion = 2;
    internal static readonly JsonSerializerOptions Json = new() { PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower };
    const int MaxCacheBytes = 64 * 1024;
    // Both generations keep their own cache during an upgrade or rollback.
    static string FilePath => Path.Combine(Paths.Data, "assistant-cache-v2.json");

    internal static State Capture(DateTimeOffset now, Snapshot? claude, Snapshot? codex, Session[]? sessions) =>
        new(now, Project(claude), Project(codex), sessions?.Take(4).ToArray(), SchemaVersion);

    static Usage Project(Snapshot? snapshot)
    {
        if (snapshot is null) return new(null, null, [], ReadFailed: true);
        var asOf = snapshot.AsOf;
        var age = snapshot.StaleAfter ?? Freshness.MaximumAge;
        var validTime = asOf is { } seen && seen < DateTimeOffset.MaxValue - age;
        return new(asOf, validTime ? asOf + age : null,
            snapshot.Windows.Where(w => IsSafeLabel(w.Label) && double.IsFinite(w.Percent))
                .Take(8)
                .Select(w => new Window(w.Label, w.Percent, w.ResetsAt, w.Kind, w.Lapsed, snapshot.Observe(w)))
                .ToArray(),
            Reason: snapshot.Windows.Count == 0 ? ReasonCode(snapshot.Gap) : null);
    }

    // A closed set: the reply never echoes a string Ringside did not write itself.
    static string? ReasonCode(SourceGap gap) => gap switch
    {
        SourceGap.NoLocalSource => "no_local_source",
        SourceGap.DesktopLogUnreadable => "desktop_log_unreadable",
        SourceGap.ClaudeCodeFeedUnreadable => "claude_code_feed_unreadable",
        _ => null
    };

    static bool IsKnownReason(string? reason) => reason is "no_local_source" or "desktop_log_unreadable" or "claude_code_feed_unreadable";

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
            if (state.SchemaVersion != SchemaVersion) return (null, "unavailable");
            return now - state.CollectedAt >= CacheLifetime ? (null, "stale") : (state, "fresh");
        }
        catch (UnauthorizedAccessException) { return (null, "permission_denied"); }
        catch (Exception e) when (e is FileNotFoundException or DirectoryNotFoundException) { return (null, "unavailable"); }
        catch (Exception e) when (e is IOException or JsonException or NotSupportedException) { return (null, "error"); }
    }

    internal static object Providers(bool sessionsEnabled, bool claudeEnabled = false) => new
    {
        providers = new[]
        {
            new { id = "claude", usage = true, sessions = claudeEnabled ? "enabled" : "unavailable" },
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

    internal static object GetSessions(DateTimeOffset now, bool enabled, Func<Stream>? open = null, ClaudeSessions.Result? claude = null)
    {
        string claudeStatus = claude?.Status ?? "unavailable";
        var claudeRows = claude?.Entries ?? Array.Empty<ClaudeSessions.Entry>();
        if (!enabled) return new { status = "disabled", provider = "codex", claude_status = claudeStatus, claude_sessions = claudeRows };
        var (sample, status) = Read(now, open);
        if (sample?.CodexSessions is not { } sessions)
            return new { status = sample is null ? status : "unavailable", provider = "codex", claude_status = claudeStatus, claude_sessions = claudeRows };
        return new
        {
            status = "fresh",
            provider = "codex",
            claude_status = claudeStatus,
            claude_sessions = claudeRows,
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
        if (safeWindows.Length == 0)
            return IsKnownReason(usage.Reason)
                ? (object)new { provider, status = "unavailable", reason = usage.Reason }
                : new { provider, status = "unavailable" };
        var windows = safeWindows.Select(w =>
        {
            var seen = w.Observed ?? new Observation(null, TimeSpan.Zero, ReadingSource.Unknown, ObservationBasis.Unknown);
            var state = Freshness.Evaluate(new(w.Label, w.UsedPercent, w.ResetsAt, w.ResetKind, w.Lapsed), seen, now);
            bool fresh = state == WindowState.Fresh;
            return new
            {
                label = w.Label,
                status = EnumName(state),
                used_percent = fresh ? w.UsedPercent : (double?)null,
                remaining_percent = fresh ? 100 - w.UsedPercent : (double?)null,
                resets_at = w.ResetsAt,
                reset_kind = EnumName(w.ResetKind),
                as_of = seen.At,
                source = Enum.IsDefined(seen.Source) ? EnumName(seen.Source) : "unknown",
                time_basis = Enum.IsDefined(seen.Basis) ? EnumName(seen.Basis) : "unknown"
            };
        }).ToArray();
        string status = windows.Any(w => w.status == "fresh") ? "fresh" :
            windows.Any(w => w.status == "reset_elapsed") ? "reset_elapsed" :
            windows.Any(w => w.status == "stale") ? "stale" : "unavailable";
        if (status == "stale" && windows.All(w => w.status == "stale"))
            return new { provider, status, as_of = windows.Max(w => w.as_of), window_statuses = windows };
        return new { provider, status, as_of = windows.Max(w => w.as_of), windows };
    }

    static string EnumName<T>(T value) where T : struct, Enum =>
        JsonNamingPolicy.SnakeCaseLower.ConvertName(value.ToString());

    static bool IsSafeLabel(string? label) => label is not null && label.Length <= 16 && WindowLabel.IsMatch(label);
}
