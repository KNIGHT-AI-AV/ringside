using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ringside;

/// <summary>
/// Codex usage from Codex's local session logs. Codex records the account's rate-limit
/// snapshot with every reply. No login token is read and nothing goes over the network.
/// </summary>
public sealed class CodexSource
{
    internal const string SourceText = "From Codex's local session log, which records your limits with every Codex reply.";
    const int TailBytes = 4 << 20;
    const int ActiveLogs = 4;
    const int FallbackLogsPerPoll = 12;

    readonly string _root;

    sealed record Raw(
        DateTimeOffset At,
        string? Plan,
        List<(double Used, int? Minutes, DateTimeOffset? Resets)> Windows,
        decimal? Credits,
        bool Unlimited);

    // Per log: how far it has been read and the newest snapshot found so far. Live session
    // logs only grow, so each poll reads just the bytes appended since the last one.
    sealed class LogState
    {
        public long Offset;
        public DateTime Stamp;
        public Raw? Raw;
        public long ListedLength;
        public long? OpenLength;
        public DateTime SeenAt;
        public long LastProbe;
    }

    readonly Dictionary<string, LogState> _logs = new(StringComparer.Ordinal);
    long _poll;
    Raw? _last;
    internal AssistantCache.Session[]? Sessions { get; private set; }

    public CodexSource(string? sessionsRoot = null)
    {
        _root = sessionsRoot ?? DefaultRoot();
    }

    static string DefaultRoot()
    {
        if (Paths.FixturesOnly) return Path.Combine(Paths.Data, "codex", "sessions");
        string? home = Environment.GetEnvironmentVariable("CODEX_HOME");
        if (string.IsNullOrWhiteSpace(home)) home = Path.Combine(Paths.Home, ".codex");
        return Path.Combine(home, "sessions");
    }

    public bool SessionsFound => Directory.Exists(_root);

    public Snapshot Read(DateTimeOffset now) => Read(now, collectSessions: false);

    internal Snapshot Read(DateTimeOffset now, bool collectSessions, IEnumerable<FileInfo>? listedLogs = null)
    {
        Raw? best = null;
        bool readLog = false;
        bool readFailed = false;
        Sessions = null;
        try
        {
            var probe = ++_poll;
            var available = new List<(string Path, DateTime Stamp, LogState State)>();
            var paths = new HashSet<string>(StringComparer.Ordinal);
            foreach (var file in listedLogs ?? EnumerateLogs())
            {
                try
                {
                    var path = file.FullName;
                    var stamp = file.LastWriteTimeUtc;
                    var length = file.Length;
                    if (!_logs.TryGetValue(path, out var state))
                        _logs[path] = state = new LogState { SeenAt = stamp, ListedLength = length, LastProbe = probe - 1 };
                    else if (state.ListedLength != length)
                        state.SeenAt = now.UtcDateTime;
                    else if (stamp > state.SeenAt)
                        state.SeenAt = stamp;
                    state.ListedLength = length;
                    paths.Add(path);
                    available.Add((path, stamp, state));
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // An idle log can disappear during enumeration when Codex archives it.
                    readFailed |= e is not (FileNotFoundException or DirectoryNotFoundException);
                }
            }
            foreach (var gone in _logs.Keys.Where(key => !paths.Contains(key)).ToArray()) _logs.Remove(gone);
            var recent = available.OrderByDescending(log => log.Stamp).ToList();
            if (collectSessions && SessionsFound)
                Sessions = recent.Take(ActiveLogs).Select(log => SessionFromFile(log.Path, log.Stamp))
                    .OfType<AssistantCache.Session>().ToArray();

            // Reserve probes for the latest file write times as well as observed growth.
            var active = recent.Take(ActiveLogs).Concat(recent
                .OrderByDescending(log => log.State.SeenAt).Take(ActiveLogs)).Distinct().ToList();
            foreach (var log in active) Consider(log.Path, log.Stamp, log.State);

            // A fresh reading can still be older than one in a file with a lagging timestamp.
            // Track the last probe per path so a changing active set cannot skip the same log.
            var fallback = recent.Where(log => log.State.LastProbe != probe)
                .OrderBy(log => log.State.LastProbe).Take(FallbackLogsPerPoll);
            foreach (var log in fallback) Consider(log.Path, log.Stamp, log.State);

            void Consider(string path, DateTime stamp, LogState state)
            {
                state.LastProbe = probe;
                try
                {
                    var result = Update(path, stamp, state, now);
                    readLog = true;
                    if (result is { } r && r.At <= now && (best is null || r.At > best.At))
                        best = r;
                }
                catch (Exception e) when (e is IOException or UnauthorizedAccessException)
                {
                    // One log can be locked or removed while Codex rotates its files.
                    readFailed |= e is not (FileNotFoundException or DirectoryNotFoundException);
                }
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            readFailed |= e is not (FileNotFoundException or DirectoryNotFoundException);
        }
        if (best is not null && (_last is null || best.At >= _last.At)) _last = best;
        if (_last is null && readFailed && !readLog)
            return Snapshot.Empty("Codex", "Couldn't read the local Codex logs", SourceText)
                with { Gap = SourceGap.ProviderReadFailed };
        return Build(_last, now);
    }

    static AssistantCache.Session? SessionFromFile(string path, DateTime stamp)
    {
        var name = Path.GetFileNameWithoutExtension(path);
        const int idStart = 8 + 19 + 1; // rollout-YYYY-MM-DDTHH-mm-ss-<uuid>
        if (name.Length != idStart + 36 || !name.StartsWith("rollout-", StringComparison.Ordinal) ||
            name[idStart - 1] != '-' ||
            !DateTime.TryParseExact(name.AsSpan(8, 19), "yyyy-MM-dd'T'HH-mm-ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out _) ||
            !Guid.TryParseExact(name.AsSpan(idStart), "D", out var id))
            return null;
        return new(id, stamp);
    }

    // Codex files a thread's log under the day the thread started and keeps appending to it
    // when the thread is resumed, days or weeks later, so the log written last can sit in any
    // day folder. Rank every plain log by its last write (the directory listing carries it).
    // Logs idle for a week are compressed to .jsonl.zst; they are not read.
    static readonly EnumerationOptions AllLogs = new()
    {
        RecurseSubdirectories = true,
        IgnoreInaccessible = true,
        MatchType = MatchType.Simple,
    };

    IEnumerable<FileInfo> EnumerateLogs()
    {
        if (!Directory.Exists(_root)) return Array.Empty<FileInfo>();
        return new DirectoryInfo(_root).EnumerateFiles("*.jsonl", AllLogs)
            .Where(f => f.Name.EndsWith(".jsonl", StringComparison.OrdinalIgnoreCase));
    }

    static Raw? Update(string path, DateTime stamp, LogState st, DateTimeOffset now)
    {
        using var fs = SharedFile.Open(path);
        // Windows directory metadata can lag both the write time and length of an open file.
        long len = fs.Length;
        if (st.OpenLength is { } previous && previous != len) st.SeenAt = now.UtcDateTime;
        st.OpenLength = len;
        if (st.Stamp == stamp && st.Offset == len) return st.Raw;
        long start = st.Offset;
        bool cut = false;
        if (start > len) { start = 0; st.Raw = null; } // replaced by a shorter file
        if (len - start > TailBytes) { start = len - TailBytes; cut = true; }

        var (raw, end) = ScanFrom(fs, start, len, cut);
        if (raw is not null)
        {
            st.Raw = raw;
            if (raw.At <= now && raw.At.UtcDateTime > st.SeenAt) st.SeenAt = raw.At.UtcDateTime;
        }
        st.Offset = end;
        st.Stamp = stamp;
        return st.Raw;
    }

    // Reads complete lines in [start, len) and returns the newest snapshot plus the offset
    // just past the last complete line, so a half-written line is read next time.
    static (Raw? Raw, long End) ScanFrom(FileStream fs, long start, long len, bool cut)
    {
        int count = (int)(len - start);
        if (count <= 0) return (null, start);
        var buf = new byte[count];
        fs.Seek(start, SeekOrigin.Begin);
        int read = 0;
        while (read < count)
        {
            int n = fs.Read(buf, read, count - read);
            if (n == 0) break;
            read += n;
        }
        if (read == 0) return (null, start);
        int lastNl = Array.LastIndexOf(buf, (byte)'\n', read - 1);
        if (lastNl < 0) return (null, start);
        int from = 0;
        if (cut) from = Array.IndexOf(buf, (byte)'\n', 0, lastNl + 1) + 1; // the first line is cut
        string text = Encoding.UTF8.GetString(buf, from, lastNl + 1 - from);

        for (int end = text.Length; end > 0;)
        {
            int nl = text.LastIndexOf('\n', end - 1);
            var line = text.AsSpan(nl + 1, end - nl - 1).TrimEnd('\r');
            end = Math.Max(nl, 0);
            if (line.IsEmpty || !line.Contains("\"rate_limits\"", StringComparison.Ordinal)) continue;
            if (line.Contains("\"rate_limits\":null", StringComparison.Ordinal)) continue;
            if (Parse(line.ToString()) is { } r) return (r, start + lastNl + 1);
        }
        return (null, start + lastNl + 1);
    }

    static Raw? Parse(string line)
    {
        try
        {
            using var doc = JsonDocument.Parse(line);
            var root = doc.RootElement;
            if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("payload", out var payload) ||
                payload.ValueKind != JsonValueKind.Object) return null;
            // Legacy logs can lack event names. An explicit name must identify a quota event.
            if ((root.TryGetProperty("type", out var type) && !type.ValueEquals("event_msg")) ||
                (payload.TryGetProperty("type", out var kind) && !kind.ValueEquals("token_count")) ||
                !payload.TryGetProperty("rate_limits", out var rl) || rl.ValueKind != JsonValueKind.Object)
                return null;
            if (rl.TryGetProperty("limit_id", out var id) && id.ValueKind != JsonValueKind.Null &&
                !id.ValueEquals("codex")) return null;

            var at = DateTimeOffset.MinValue;
            if (root.TryGetProperty("timestamp", out var ts) && ts.ValueKind == JsonValueKind.String &&
                DateTimeOffset.TryParse(ts.GetString(), CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var p))
                at = p;

            var windows = new List<(double, int?, DateTimeOffset?)>();
            foreach (var key in new[] { "primary", "secondary" })
            {
                if (!rl.TryGetProperty(key, out var w) || w.ValueKind != JsonValueKind.Object) continue;
                if (!w.TryGetProperty("used_percent", out var up) || up.ValueKind != JsonValueKind.Number ||
                    !up.TryGetDouble(out double used) || !double.IsFinite(used) || used is < 0 or > 100) continue;
                int? minutes = null;
                if (w.TryGetProperty("window_minutes", out var wm) && wm.ValueKind != JsonValueKind.Null)
                {
                    if (wm.ValueKind != JsonValueKind.Number || !wm.TryGetDouble(out var duration) ||
                        duration is <= 0 or > int.MaxValue || Math.Truncate(duration) != duration) continue;
                    minutes = (int)duration;
                }
                // An unreadable reset is unknown. Keep the percentage and the other window.
                DateTimeOffset? resets = null;
                if (w.TryGetProperty("resets_at", out var ra) && ra.ValueKind == JsonValueKind.Number &&
                    ra.TryGetDouble(out var unix) && unix is >= 0 and <= 253402300799)
                    resets = DateTimeOffset.FromUnixTimeSeconds((long)unix);
                else if (w.TryGetProperty("resets_in_seconds", out var rs) && rs.ValueKind == JsonValueKind.Number &&
                    at != DateTimeOffset.MinValue && rs.TryGetDouble(out var seconds) && seconds >= 0 &&
                    seconds < DateTimeOffset.MaxValue.ToUnixTimeSeconds() - at.ToUnixTimeSeconds())
                    resets = at.ToUniversalTime().AddSeconds(seconds);
                windows.Add((used, minutes, resets));
            }
            if (windows.Count == 0) return null;

            decimal? credits = null;
            bool unlimited = false;
            if (rl.TryGetProperty("credits", out var cr) && cr.ValueKind == JsonValueKind.Object)
            {
                unlimited = cr.TryGetProperty("unlimited", out var un) && un.ValueKind == JsonValueKind.True;
                bool has = cr.TryGetProperty("has_credits", out var hc) && hc.ValueKind == JsonValueKind.True;
                if (has && cr.TryGetProperty("balance", out var bal))
                {
                    if (bal.ValueKind == JsonValueKind.String &&
                        decimal.TryParse(bal.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var b))
                        credits = b;
                    else if (bal.ValueKind == JsonValueKind.Number && bal.TryGetDecimal(out var balance))
                        credits = balance;
                }
            }

            string? plan = rl.TryGetProperty("plan_type", out var pt) && pt.ValueKind == JsonValueKind.String ? pt.GetString() : null;
            return new Raw(at, plan, windows, credits, unlimited);
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException or OverflowException or ArgumentOutOfRangeException)
        {
            return null;
        }
    }

    static Snapshot Build(Raw? r, DateTimeOffset now)
    {
        if (r is null) return Snapshot.Empty("Codex", "Waiting for a Codex reply", SourceText);

        var windows = r.Windows
            .OrderBy(w => w.Minutes ?? int.MaxValue)
            .GroupBy(w => Label(w.Minutes))
            .Where(group => group.Count() == 1)
            .Select(group => group.Single())
            .Select(w =>
            {
                bool lapsed = w.Resets is { } x && now >= x;
                return new LimitWindow(Label(w.Minutes), lapsed ? 0 : w.Used, w.Resets,
                    w.Resets is null ? ResetKind.None : ResetKind.Exact, lapsed);
            })
            .ToList();

        string? note = r.Unlimited ? "Unlimited credits"
            : r.Credits is decimal c ? string.Format(CultureInfo.CurrentCulture, "{0:N0} credits left", c)
            : null;
        return new Snapshot("Codex", Title(r.Plan), windows, r.At == DateTimeOffset.MinValue ? null : r.At, null, note, SourceText)
        { Origin = ReadingSource.CodexLog, TimeBasis = ObservationBasis.ProviderRecord };
    }

    internal static string Label(int? minutes) => minutes switch
    {
        null => "Limit",
        300 => "5-hour",
        1440 => "Daily",
        10080 => "Weekly",
        int m when m % 1440 == 0 => $"{m / 1440}-day",
        int m when m % 60 == 0 => $"{m / 60}-hour",
        int m => $"{m}-min",
    };

    static string? Title(string? plan) =>
        string.IsNullOrWhiteSpace(plan) ? null : char.ToUpperInvariant(plan[0]) + plan[1..];
}
