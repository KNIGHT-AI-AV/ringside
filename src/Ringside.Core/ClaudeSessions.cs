using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Threading;

namespace Ringside;

/// <summary>
/// Keeps only recent IDs observed by the existing status line. The desktop holds a
/// per-run lease so a crash, a restart or a failed disk write cannot leave sharing enabled.
/// A second mutex orders writes and reads against revocation and cleanup.
/// </summary>
internal sealed class ClaudeSessions
{
    internal sealed record Entry(Guid Id, DateTimeOffset ObservedAt);
    internal sealed record Result(string Status, Entry[] Entries);
    internal static readonly Result Disabled = new("disabled", []);
    // Unix desktops, terminals and their MCP clients can have different shell sessions.
    static readonly NamedWaitHandleOptions LocalUser = new()
    {
        CurrentUserOnly = true,
        CurrentSessionOnly = OperatingSystem.IsWindows()
    };

    readonly string _directory, _leaseName, _gateName;
    Mutex? _lease;
    string FilePath => Path.Combine(_directory, "claude-terminal-sessions.json");

    internal ClaudeSessions(string directory)
    {
        _directory = Path.TrimEndingDirectorySeparator(Path.GetFullPath(directory));
        string key = OperatingSystem.IsWindows() ? _directory.ToUpperInvariant() : _directory;
        string hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        _leaseName = "Ringside.ClaudeConsent." + hash;
        _gateName = "Ringside.ClaudeSessions." + hash;
    }

    internal bool Enabled => _lease is not null;

    // Only the desktop UI thread owns the lease. Release it before attempting disk cleanup.
    internal bool SetEnabled(bool value)
    {
        if (!value && _lease is { } active)
        {
            active.ReleaseMutex();
            active.Dispose();
            _lease = null;
        }
        if (value && Enabled) return true;
        return Locked(() =>
        {
            if (ConsentActive()) return false;
            if (value) Directory.CreateDirectory(_directory);
            File.Delete(FilePath);
            if (!value) return true;
            // Verify the store is writable before granting consent.
            Replace([]);
            var candidate = new Mutex(false, _leaseName, LocalUser);
            if (!Acquire(candidate, 0))
            {
                candidate.Dispose();
                return false;
            }
            _lease = candidate;
            return true;
        }, false);
    }

    bool ConsentActive()
    {
        if (!Mutex.TryOpenExisting(_leaseName, LocalUser, out var active)) return false;
        using (active)
        {
            if (!Acquire(active, 0)) return true;
            active.ReleaseMutex();
            return false;
        }
    }

    internal void Observe(string input, DateTimeOffset observedAt, DateTimeOffset? clock = null)
    {
        if (input.Length > 64 * 1024) return;
        _ = Locked(() =>
        {
            if (!ConsentActive()) return false;
            using var doc = JsonDocument.Parse(input);
            if (doc.RootElement.ValueKind != JsonValueKind.Object ||
                !doc.RootElement.TryGetProperty("session_id", out var id) ||
                id.ValueKind != JsonValueKind.String ||
                !Guid.TryParseExact(id.GetString(), "D", out var uuid) || uuid == Guid.Empty) return false;
            var now = clock ?? DateTimeOffset.UtcNow;
            if (observedAt > now || now - observedAt >= TimeSpan.FromHours(24)) return false;
            var rows = Load(now, prune: true);
            var next = rows.Append(new Entry(uuid, observedAt))
                .GroupBy(row => row.Id).Select(group => group.MaxBy(row => row.ObservedAt)!)
                .OrderByDescending(row => row.ObservedAt).Take(4).ToArray();
            if (!rows.SequenceEqual(next)) Replace(next);
            return true;
        }, false);
    }

    internal Result Read(DateTimeOffset now) => Locked(() =>
    {
        if (!ConsentActive()) return Disabled;
        var rows = Load(now, prune: false);
        return rows.Length == 0 ? new("unavailable", []) : new Result("fresh", rows);
    }, new Result("unavailable", []));

    internal bool IsConsented() => Locked(ConsentActive, false);

    internal void Prune(DateTimeOffset now)
    {
        if (Enabled) _ = Locked(() => Load(now, prune: true), Array.Empty<Entry>());
    }

    Entry[] Load(DateTimeOffset now, bool prune)
    {
        if (!File.Exists(FilePath)) return [];
        using var file = File.OpenRead(FilePath);
        if (file.Length > 1024) throw new IOException("Invalid session store");
        using var doc = JsonDocument.Parse(file);
        var rows = new List<Entry>();
        int retained = 0;
        foreach (var row in doc.RootElement.EnumerateArray())
        {
            retained++;
            if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("id", out var id) &&
                id.ValueKind == JsonValueKind.String && id.TryGetGuid(out var guid) && guid != Guid.Empty &&
                row.TryGetProperty("observed_at", out var time) && time.ValueKind == JsonValueKind.String &&
                time.TryGetDateTimeOffset(out var observed) && observed <= now && now - observed < TimeSpan.FromHours(24))
                rows.Add(new(guid, observed));
        }
        var result = rows.GroupBy(r => r.Id).Select(g => g.MaxBy(r => r.ObservedAt)!)
            .OrderByDescending(r => r.ObservedAt).Take(4).ToArray();
        if (prune && retained != result.Length)
        {
            file.Dispose();
            Replace(result);
        }
        return result;
    }

    void Replace(Entry[] rows)
    {
        var temporary = FilePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var file = new FileStream(temporary, options))
            using (var json = new Utf8JsonWriter(file))
            {
                json.WriteStartArray();
                foreach (var row in rows)
                {
                    json.WriteStartObject();
                    json.WriteString("id", row.Id);
                    json.WriteString("observed_at", row.ObservedAt);
                    json.WriteEndObject();
                }
                json.WriteEndArray();
            }
            File.Move(temporary, FilePath, overwrite: true);
        }
        finally { File.Delete(temporary); }
    }

    T Locked<T>(Func<T> action, T whenUnavailable)
    {
        try
        {
            using var gate = new Mutex(false, _gateName, LocalUser);
            if (!Acquire(gate, 500)) return whenUnavailable;
            try { return action(); }
            finally { gate.ReleaseMutex(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or WaitHandleCannotBeOpenedException or PlatformNotSupportedException)
        {
            return whenUnavailable;
        }
    }

    static bool Acquire(Mutex mutex, int milliseconds)
    {
        try { return mutex.WaitOne(milliseconds); }
        catch (AbandonedMutexException) { return true; }
    }
}
