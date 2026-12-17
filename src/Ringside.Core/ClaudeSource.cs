using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json;

namespace Ringside;

/// <summary>
/// Claude usage from two local files, never from your login:
/// the Claude desktop app's own usage log (sampled every 15 minutes while the app is open),
/// and, when connected, the limits Claude Code hands to its status line after each reply.
/// The newer of the two wins.
/// </summary>
public sealed class ClaudeSource
{
    static readonly TimeSpan FiveHours = TimeSpan.FromHours(5);
    static readonly TimeSpan DesktopAge = TimeSpan.FromMinutes(35);
    internal const string DesktopText =
        "From the Claude app's own usage log, which it updates when it refreshes its usage card, sometimes hours apart. " +
        "The reset time is estimated from those samples.";
    internal const string StaleText = "Waiting for the Claude app to refresh its usage";
    internal const string FeedText =
        "Observed locally from Claude Code. The provider supplies reset times when available.";
    // Short enough for the pill. Each says only what Ringside found on this computer.
    internal const string NoSourceText = "No Claude usage found on this computer";
    internal const string LogUnreadableText = "No readable limits in the Claude app's log";
    internal const string FeedUnreadableText = "No readable limits from Claude Code yet";

    readonly string? _logOverride;
    readonly string[]? _feedOverride;

    sealed record Sample(DateTimeOffset T, string Org, double? FiveHour, double? Weekly, bool InvalidFiveHour);
    sealed record Reading(IReadOnlyList<LimitWindow> Windows, DateTimeOffset AsOf);

    List<Sample> _samples = new();
    DateTime _logStamp;
    string? _samplePath;
    string? _logPath;
    DateTimeOffset _logLookup = DateTimeOffset.MinValue;
    bool _logFound;

    bool _feedFound;
    JsonDocument? _feed;
    DateTime _feedStamp;
    string? _feedPath;
    string[] _feeds = Array.Empty<string>();
    DateTimeOffset _feedLookup = DateTimeOffset.MinValue;

    /// <param name="feeds">Where Claude Code's feed may be; by default Ringside's own folder and
    /// the Store app's copies of it.</param>
    public ClaudeSource(string? desktopLog = null, params string[] feeds)
    {
        _logOverride = desktopLog;
        _feedOverride = feeds.Length > 0 ? feeds : null;
    }

    public bool DesktopLogFound => ResolveLog(DateTimeOffset.Now) is not null;

    /// <summary>The next step for a Claude row that has no usable reading.</summary>
    public static string NextAction(SourceGap gap, bool claudeCodeLinked) => gap switch
    {
        SourceGap.NoLocalSource when claudeCodeLinked =>
            "Claude Code is linked. Send it a message, then reread.",
        SourceGap.NoLocalSource =>
            "Turn on Live Claude limits for Claude Code, or open Usage in Claude Desktop if your plan shows it.",
        SourceGap.DesktopLogUnreadable =>
            "Open Usage in Claude Desktop so it rewrites its log, or turn on Live Claude limits.",
        SourceGap.ClaudeCodeFeedUnreadable =>
            "Send a message in Claude Code, then reread.",
        _ => "Check Usage in Claude Desktop, or connect Claude Code and wait for a reply.",
    };

    public Snapshot Read(DateTimeOffset now)
    {
        RefreshLog(now);
        RefreshFeed(now);
        var desktop = FromLog(now);
        var feed = FromFeed(now);

        if (desktop is null && feed is null)
        {
            // Say what is actually on this computer, so the next step fits it.
            var (gap, missing) = _logFound ? (SourceGap.DesktopLogUnreadable, LogUnreadableText)
                : _feedFound ? (SourceGap.ClaudeCodeFeedUnreadable, FeedUnreadableText)
                : (SourceGap.NoLocalSource, NoSourceText);
            return Snapshot.Empty("Claude", missing, "") with { Gap = gap };
        }

        // These sources lack a shared account identifier. Do not borrow windows or resets
        // from the older source, even if its window labels match.
        if (feed is not null && (desktop is null ||
            (feed.AsOf <= now && (desktop.AsOf > now || feed.AsOf >= desktop.AsOf))))
            return new Snapshot("Claude", null, feed.Windows, feed.AsOf, TimeSpan.FromMinutes(60), null, FeedText)
            { Origin = ReadingSource.ClaudeCode, TimeBasis = ObservationBasis.LocalObservation };
        // The Claude app only writes its log while its own usage card refreshes, which can be a day
        // apart. Say so, rather than showing an old number as if it were current.
        string? note = now - desktop!.AsOf >= DesktopAge ? StaleText : null;
        return new Snapshot("Claude", null, desktop.Windows, desktop.AsOf, DesktopAge, note, DesktopText)
        { Origin = ReadingSource.ClaudeDesktop, TimeBasis = ObservationBasis.ProviderRecord };
    }

    // ---- the Claude desktop app's usage log ------------------------------------------

    static IEnumerable<string> LogCandidates()
    {
        const string LogName = "plan-usage-history.json";
        if (Paths.FixturesOnly)
        {
            yield return Path.Combine(Paths.Data, "Claude", LogName);
            yield break;
        }
        if (OperatingSystem.IsMacOS())
        {
            yield return Path.Combine(Paths.Home, "Library", "Application Support", "Claude", LogName);
            yield break;
        }
        if (!OperatingSystem.IsWindows())
        {
            yield return Path.Combine(Paths.XdgConfig, "Claude", LogName);
            yield break;
        }

        string roaming = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        yield return Path.Combine(roaming, "Claude", LogName);

        // Store (MSIX) installs keep their roaming data inside the package folder.
        foreach (var r in Paths.ClaudeStoreRoaming())
            yield return Path.Combine(r, "Claude", LogName);
    }

    string? ResolveLog(DateTimeOffset now)
    {
        if (_logOverride is not null) return File.Exists(_logOverride) ? _logOverride : null;
        if (now - _logLookup < TimeSpan.FromMinutes(5) && _logPath is not null && File.Exists(_logPath)) return _logPath;
        _logLookup = now;
        _logPath = LogCandidates().Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
        return _logPath;
    }

    void RefreshLog(DateTimeOffset now)
    {
        try
        {
            var path = ResolveLog(now);
            _logFound = path is not null;
            if (path != _samplePath)
            {
                _samples.Clear();
                _samplePath = null;
            }
            if (path is null) return;
            var stamp = File.GetLastWriteTimeUtc(path);
            if (path == _samplePath && stamp == _logStamp) return;
            using var fs = SharedFile.Open(path);
            _samples = ParseLog(fs);
            _samplePath = path;
            _logStamp = stamp;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Caught mid-write; the next poll reads it.
        }
    }

    static List<Sample> ParseLog(Stream s)
    {
        using var doc = JsonDocument.Parse(s);
        var list = new List<Sample>();
        if (doc.RootElement.ValueKind != JsonValueKind.Object ||
            !doc.RootElement.TryGetProperty("samples", out var arr) || arr.ValueKind != JsonValueKind.Array) return list;
        static double? Percent(JsonElement e) => e.ValueKind == JsonValueKind.Number &&
            e.TryGetDouble(out var p) && p is >= 0 and <= 100 ? p : null;
        long lastSafe = (DateTimeOffset.MaxValue - FiveHours).ToUnixTimeMilliseconds();
        foreach (var e in arr.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) continue;
            if (!e.TryGetProperty("t", out var t) || t.ValueKind != JsonValueKind.Number) continue;
            if (!t.TryGetDouble(out var timestamp) || !(timestamp >= 0 && timestamp <= lastSafe)) continue;
            long ms = (long)timestamp;
            string org = e.TryGetProperty("org", out var o) && o.ValueKind == JsonValueKind.String ? o.GetString()! : "";
            double? fh = null, sd = null;
            bool invalidFiveHour = false;
            if (e.TryGetProperty("u", out var u) && u.ValueKind == JsonValueKind.Object)
            {
                if (u.TryGetProperty("fh", out var f))
                {
                    fh = Percent(f);
                    invalidFiveHour = fh is null;
                }
                if (u.TryGetProperty("sd", out var d)) sd = Percent(d);
            }
            list.Add(new Sample(DateTimeOffset.FromUnixTimeMilliseconds(ms), org, fh, sd, invalidFiveHour));
        }
        list.Sort((a, b) => a.T.CompareTo(b.T));
        return list;
    }

    Reading? FromLog(DateTimeOffset now)
    {
        if (_samples.Count == 0) return null;
        // The newest sample belongs to the account the app is signed in to now.
        var latest = _samples[^1];
        var fh = new List<Sample>();
        bool blocked = false;
        foreach (var sample in _samples)
        {
            if (sample.Org != latest.Org) continue;
            if (sample.FiveHour.HasValue)
            {
                fh.Add(sample);
                blocked = false;
            }
            // An invalid number is not a reset. Suppress the old amount until
            // another real observation, but retain valid reset evidence.
            else if (sample.InvalidFiveHour) blocked = true;
            // A brief omission is inconclusive. A full window of absence ends the
            // series so an old reset estimate cannot invalidate a returning limit.
            else if (fh.Count > 0 && sample.T - fh[^1].T >= FiveHours) fh.Clear();
        }
        var windows = new List<LimitWindow>();
        if (!blocked && fh.Count > 0)
            windows.Add(FiveHour(fh, now) with
            {
                Observed = new(fh[^1].T, DesktopAge, ReadingSource.ClaudeDesktop, ObservationBasis.ProviderRecord)
            });
        if (latest.Weekly is double w) windows.Add(new LimitWindow("Weekly", w, null, ResetKind.None, false));
        return windows.Count == 0 ? null : new Reading(windows, latest.Weekly.HasValue ? latest.T : fh[^1].T);
    }

    // Usage only rises inside one 5-hour window, so the current window began just after
    // the last sample that was zero or higher than the one that followed it.
    static LimitWindow FiveHour(List<Sample> s, DateTimeOffset now)
    {
        int n = s.Count - 1;
        double v = s[n].FiveHour!.Value;
        if (v <= 0) return new LimitWindow("5-hour", 0, null, ResetKind.None, false);

        int k = n;
        while (k > 0)
        {
            double prev = s[k - 1].FiveHour!.Value;
            if (prev <= 0 || prev > s[k].FiveHour!.Value || s[n].T - s[k - 1].T >= FiveHours) break;
            k--;
        }

        var upper = s[k].T + FiveHours;
        if (now >= upper) return new LimitWindow("5-hour", 0, upper, ResetKind.Exact, true);
        if (k > 0)
        {
            var lower = s[k - 1].T + FiveHours;
            // Past the earliest moment the window could have reset, the old number may belong to
            // a window that is gone (the app logs 100% at the limit, then nothing until it next
            // refreshes), so it must not pass for the current one.
            if (now >= lower) return new LimitWindow("5-hour", 0, lower, ResetKind.Estimate, true);
            if (upper - lower <= TimeSpan.FromMinutes(31))
                return new LimitWindow("5-hour", v, lower + (upper - lower) / 2, ResetKind.Estimate, false);
        }
        return new LimitWindow("5-hour", v, upper, ResetKind.UpperBound, false);
    }

    // ---- Claude Code's status line (written by the Ringside status line bridge) ----------------

    // Claude Code run inside the Claude app from the Store saves the feed into the app's own copy
    // of Ringside's folder whenever that copy exists (see Paths.ClaudeStoreRoaming), and Ringside
    // started from Windows never sees it there. So look in every copy; the one written last is current.
    static IEnumerable<string> FeedCandidates()
    {
        yield return Paths.StatusLineFeed;
        if (Paths.Sandboxed) yield break;
        foreach (var r in Paths.ClaudeStoreRoaming())
            yield return Path.Combine(r, "Ringside", "claude-statusline.json");
    }

    string? ResolveFeed(DateTimeOffset now)
    {
        if (_feedOverride is null && now - _feedLookup >= TimeSpan.FromMinutes(5))
        {
            _feedLookup = now;
            _feeds = FeedCandidates().ToArray();
        }
        return (_feedOverride ?? _feeds).Where(File.Exists).OrderByDescending(File.GetLastWriteTimeUtc).FirstOrDefault();
    }

    void RefreshFeed(DateTimeOffset now)
    {
        try
        {
            var path = ResolveFeed(now);
            _feedFound = path is not null;
            if (path is null) { _feed?.Dispose(); _feed = null; return; }
            var stamp = File.GetLastWriteTimeUtc(path);
            if (path == _feedPath && stamp == _feedStamp && _feed is not null) return;
            using var fs = SharedFile.Open(path);
            var doc = JsonDocument.Parse(fs);
            _feed?.Dispose();
            _feed = doc;
            _feedPath = path;
            _feedStamp = stamp;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
        }
    }

    Reading? FromFeed(DateTimeOffset now)
    {
        if (_feed is null) return null;
        var root = _feed.RootElement;
        if (root.ValueKind != JsonValueKind.Object) return null;
        if (!root.TryGetProperty("updated", out var up) || up.ValueKind != JsonValueKind.Number ||
            !up.TryGetInt64(out long unix) || unix < 0 || unix > 253402300799) return null;
        var asOf = DateTimeOffset.FromUnixTimeSeconds(unix);

        var windows = new List<LimitWindow>();
        foreach (var (key, label) in new[] { ("five_hour", "5-hour"), ("seven_day", "Weekly") })
        {
            if (!root.TryGetProperty(key, out var w) || w.ValueKind != JsonValueKind.Object) continue;
            // Claude Code reports 0-100 (code.claude.com/docs/en/statusline). Older bridges saved the
            // value unchecked, and Claude Code 2.1.143 could put a timestamp there; neither is a reading.
            if (!w.TryGetProperty("used_percentage", out var pct) || pct.ValueKind != JsonValueKind.Number ||
                !pct.TryGetDouble(out double percent) || !double.IsFinite(percent) || percent is < 0 or > 100) continue;
            DateTimeOffset? resets = w.TryGetProperty("resets_at", out var r) && r.ValueKind == JsonValueKind.Number &&
                r.TryGetInt64(out long reset) && reset is >= 0 and <= 253402300799
                ? DateTimeOffset.FromUnixTimeSeconds(reset)
                : null;
            bool lapsed = resets is { } x && now >= x;
            var observed = asOf;
            if (w.TryGetProperty("observed_at", out var windowTime))
            {
                if (windowTime.ValueKind != JsonValueKind.Number || !windowTime.TryGetInt64(out long seconds) ||
                    seconds is < 0 or > 253402300799) continue;
                observed = DateTimeOffset.FromUnixTimeSeconds(seconds);
            }
            windows.Add(new LimitWindow(label, percent, resets,
                resets is null ? ResetKind.None : ResetKind.Exact, lapsed)
            { Observed = new(observed, TimeSpan.FromHours(1), ReadingSource.ClaudeCode, ObservationBasis.LocalObservation) });
        }
        return windows.Count == 0 ? null : new Reading(windows, asOf);
    }
}
