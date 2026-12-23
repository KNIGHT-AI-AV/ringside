// Ringside's status line bridge for Claude Code.
//
// Claude Code pipes a JSON description of the session to its status line command after
// each reply. It keeps the supported quota values and reset times. A terminal launched
// with the dedicated environment flag can additionally supply an ID when the desktop
// has granted sharing this run. It prints the previous status line or a quota summary.
// It never sees or stores a login token; Claude Code does not send one.
//
// This file stands alone: the Windows build compiles it into the native
// ringside-statusline.exe, and on macOS and Linux Ringside runs it for --statusline.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Text.Json.Nodes;

namespace Ringside;

public static class StatusLineBridge
{
    /// <summary>Must match Paths.Data; a test holds them together.</summary>
    public static string DataDir
    {
        get
        {
            if (Environment.GetEnvironmentVariable("RINGSIDE_DATA") is { Length: > 0 } custom) return custom;
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ringside");
            if (OperatingSystem.IsMacOS())
                return Path.Combine(home, "Library", "Application Support", "Ringside");
            string xdg = Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x ? x : Path.Combine(home, ".config");
            return Path.Combine(xdg, "Ringside");
        }
    }

    public static int Run()
    {
        // The Windows native bridge also runs without the desktop entry point.
        bool fixtures = Environment.GetEnvironmentVariable("RINGSIDE_FIXTURES_ONLY") == "1";
        if (fixtures && (Environment.GetEnvironmentVariable("RINGSIDE_DATA") is not { Length: > 0 } root ||
            !Path.IsPathFullyQualified(root))) return 2;
        string input;
        try
        {
            using var reader = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
            input = reader.ReadToEnd();
        }
        catch (Exception) { input = ""; }

        JsonObject? limits = null;
        if (Environment.GetEnvironmentVariable("RINGSIDE_CLAUDE_TERMINAL") == "1")
        {
            try { new ClaudeSessions(DataDir).Observe(input, DateTimeOffset.UtcNow); }
            catch (Exception) { /* status-line forwarding still runs */ }
        }
        try { limits = Save(input); }
        catch (Exception) { /* a status line must never fail */ }

        string? previous = null;
        try { if (!fixtures) previous = RunPrevious(input); }
        catch (Exception) { }

        string text = previous ?? "";
        if (previous is null)
        {
            try { text = Summary(limits, ShowsLeft()); }
            catch (Exception) { }
        }
        var stdout = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        stdout.Write(text);
        return 0;
    }

    // What Claude Code sends, per https://code.claude.com/docs/en/statusline (read 2026-12-09):
    //   "rate_limits": {
    //     "five_hour":   { "used_percentage": 23.5, "resets_at": 1738425600 },
    //     "seven_day":   { "used_percentage": 41.2, "resets_at": 1738857600 },
    //     "spend_limit": { "used_percentage": 62.8, "resets_at": 1740787200,
    //                      "used_usd": 314.12, "limit_usd": 500, "period": "monthly" } }
    // used_percentage runs from 0 to 100 and resets_at is Unix epoch seconds. rate_limits exists only
    // for claude.ai Pro, Max and Ultra plans (or behind a gateway with a spend limit), and only after the
    // session's first API response; each window may be absent on its own, and Claude Code drops a window
    // once its resets_at passes. Field added in Claude Code 2.1.80. Seen in the wild
    // (github.com/anthropics/claude-code issues): "rate_limits": null (#59462, 2.1.141), only "seven_day"
    // (#112109, 2.1.332), and used_percentage carrying the resets_at timestamp after /clear (#60263, 2.1.143).
    // Only five_hour and seven_day are kept. spend_limit is a gateway dollar budget that may run past 100,
    // not a plan window, and per-model weekly windows are not sent (#91920, #112109); both are ignored.
    // Anything outside 0-100 is dropped rather than shown.
    static readonly string[] Windows = { "five_hour", "seven_day" };

    // Claude Code drops a window from its input once it resets. Keep the saved, now lapsed, reading a
    // while so the widget says the reset passed instead of losing the row until the next reply.
    const long KeepLapsedSeconds = 5 * 3600;

    /// <summary>Records when each distinct quota reading was locally observed.</summary>
    internal static JsonObject? Save(string input, DateTimeOffset? clock = null, string? dataDirectory = null)
    {
        if (string.IsNullOrWhiteSpace(input)) return null;
        if (JsonNode.Parse(input) is not JsonObject root || root["rate_limits"] is not JsonObject rl) return null;

        long now = (clock ?? DateTimeOffset.UtcNow).ToUnixTimeSeconds();
        var outObj = new JsonObject();
        foreach (var key in Windows)
        {
            if (rl[key] is not JsonObject w) continue;
            if (!TryNumber(w["used_percentage"], out double pct) || !double.IsFinite(pct) || pct is < 0 or > 100) continue;
            var item = new JsonObject { ["used_percentage"] = Math.Round(pct, 2) };
            if (ToUnixSeconds(w["resets_at"]) is long resets) item["resets_at"] = resets;
            outObj[key] = item;
        }
        if (outObj.Count == 0) return null;

        string directory = dataDirectory ?? DataDir;
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "claude-statusline.json");
        JsonObject? previous = null;
        try { previous = JsonNode.Parse(File.ReadAllText(path)) as JsonObject; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.Text.Json.JsonException) { }

        foreach (var key in Windows)
        {
            if (outObj.ContainsKey(key) || previous?[key] is not JsonObject gone) continue;
            if (ToUnixSeconds(gone["resets_at"]) is long reset && reset <= now && now - reset < KeepLapsedSeconds &&
                TryNumber(gone["used_percentage"], out double kept) && double.IsFinite(kept) && kept is >= 0 and <= 100)
                outObj[key] = new JsonObject { ["used_percentage"] = kept, ["resets_at"] = reset };
        }

        long latest = 0;
        foreach (var (key, item) in outObj)
        {
            long observed = now;
            if (previous?[key] is JsonObject old && item is JsonObject current &&
                JsonNode.DeepEquals(old["used_percentage"], current["used_percentage"]) &&
                JsonNode.DeepEquals(old["resets_at"], current["resets_at"]) &&
                ToUnixSeconds(old["observed_at"] ?? previous["updated"]) is long prior &&
                prior is > 0 and <= 253402300799)
                observed = prior;
            item!["observed_at"] = observed;
            latest = Math.Max(latest, observed);
        }
        outObj["updated"] = latest;
        if (JsonNode.DeepEquals(previous, outObj)) return outObj;
        var tmp = path + "." + Environment.ProcessId + ".tmp";
        try
        {
            File.WriteAllText(tmp, outObj.ToJsonString());
            File.Move(tmp, path, overwrite: true);
        }
        finally { File.Delete(tmp); }
        return outObj;
    }

    static bool TryNumber(JsonNode? node, out double value)
    {
        value = 0;
        if (node is not JsonValue v) return false;
        if (v.TryGetValue(out double d)) { value = d; return true; }
        if (v.TryGetValue(out long l)) { value = l; return true; }
        if (v.TryGetValue(out int i)) { value = i; return true; }
        return v.TryGetValue(out string? s) && double.TryParse(s, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    const long MaxUnixSeconds = 253402300799; // 9999-12-31, the last second DateTimeOffset can hold

    // Accepts Unix seconds (documented), Unix milliseconds or an ISO 8601 timestamp. Anything that is
    // not a real moment gives no reset time rather than a wrong one.
    static long? ToUnixSeconds(JsonNode? node)
    {
        if (TryNumber(node, out double n))
        {
            if (!double.IsFinite(n) || n <= 0) return null;
            double seconds = n > 1e11 ? n / 1000 : n;
            return seconds <= MaxUnixSeconds ? (long)seconds : null;
        }
        if (node is JsonValue v && v.TryGetValue(out string? s) &&
            DateTimeOffset.TryParse(s, System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal, out var t) && t.ToUnixTimeSeconds() > 0)
            return t.ToUnixTimeSeconds();
        return null;
    }

    // The summary speaks the same way as the widget: "used" or "left".
    static bool ShowsLeft()
    {
        try
        {
            var file = Path.Combine(DataDir, "settings.json");
            return File.Exists(file) && JsonNode.Parse(File.ReadAllText(file)) is JsonObject s &&
                   s["Fill"] is JsonValue f && f.TryGetValue(out string? fill) &&
                   string.Equals(fill, "Left", StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
    }

    internal static string Summary(JsonObject? limits, bool left, DateTimeOffset? clock = null)
    {
        if (limits is null) return "";
        var now = clock ?? DateTimeOffset.UtcNow;
        var parts = new StringBuilder();
        // A window whose reset has passed no longer holds that number; leave it out.
        if (limits["five_hour"] is JsonObject fh && !Lapsed(fh, now))
        {
            parts.Append("5h ").Append(Pct(fh, left)).Append(left ? "% left" : "%");
            if (ToUnixSeconds(fh["resets_at"]) is long at)
            {
                var remaining = DateTimeOffset.FromUnixTimeSeconds(at) - now;
                if (remaining > TimeSpan.Zero) parts.Append(" · resets ").Append(Span(remaining));
            }
        }
        if (limits["seven_day"] is JsonObject sd && !Lapsed(sd, now))
        {
            if (parts.Length > 0) parts.Append(" | ");
            parts.Append("7d ").Append(Pct(sd, left)).Append(left ? "% left" : "%");
        }
        return parts.ToString();
    }

    static bool Lapsed(JsonObject w, DateTimeOffset now) =>
        ToUnixSeconds(w["resets_at"]) is long at && at <= now.ToUnixTimeSeconds();

    static string Pct(JsonObject w, bool left) =>
        TryNumber(w["used_percentage"], out double p)
            ? Math.Round(Math.Clamp(left ? 100 - p : p, 0, 100)).ToString("0")
            : "-";

    static string Span(TimeSpan d) =>
        d.TotalDays >= 1 ? $"{(int)d.TotalDays}d {d.Hours}h"
        : d.TotalHours >= 1 ? $"{(int)d.TotalHours}h {d.Minutes}m"
        : $"{Math.Max(1, (int)d.TotalMinutes)}m";

    /// <summary>Runs the status line the user had before Ringside, feeding it the same input.</summary>
    static string? RunPrevious(string input)
    {
        var file = Path.Combine(DataDir, "statusline-previous.json");
        if (!File.Exists(file)) return null;
        if (JsonNode.Parse(File.ReadAllText(file)) is not JsonObject prev) return null;
        if (prev["command"] is not JsonValue c || !c.TryGetValue(out string? command) || string.IsNullOrWhiteSpace(command)) return null;
        if (command.Contains("ringside-statusline", StringComparison.OrdinalIgnoreCase) ||
            command.Contains("--statusline", StringComparison.Ordinal) && command.Contains("Ringside", StringComparison.OrdinalIgnoreCase))
            return null;

        bool powershell = prev["shell"] is JsonValue sh && sh.TryGetValue(out string? shell) &&
                          string.Equals(shell, "powershell", StringComparison.OrdinalIgnoreCase);
        var psi = Launcher(command, powershell);
        if (psi is null) return null;
        psi.RedirectStandardInput = true;
        psi.RedirectStandardOutput = true;
        psi.RedirectStandardError = true;
        psi.UseShellExecute = false;
        psi.CreateNoWindow = true;
        psi.StandardOutputEncoding = Encoding.UTF8;

        using var p = Process.Start(psi);
        if (p is null) return null;
        var output = p.StandardOutput.ReadToEndAsync();
        _ = p.StandardError.ReadToEndAsync();
        // A status line may produce its text without reading stdin. A closed input
        // pipe must not discard that command's otherwise valid output.
        try { p.StandardInput.Write(input); p.StandardInput.Close(); }
        catch (IOException)
        {
            try { p.StandardInput.Close(); }
            catch (IOException) { }
        }
        if (!p.WaitForExit(4000))
        {
            try { p.Kill(entireProcessTree: true); } catch (Exception) { }
            return null;
        }
        return output.Result.TrimEnd();
    }

    /// <summary>
    /// Git Bash on Windows, or null when there is none and Claude Code runs status lines with PowerShell.
    /// Windows' own bash.exe starts WSL, so it doesn't count.
    /// </summary>
    internal static string? GitBash()
    {
        if (Environment.GetEnvironmentVariable("CLAUDE_CODE_GIT_BASH_PATH") is { Length: > 0 } set && File.Exists(set)) return set;
        if (Find("bash.exe", dir => !dir.Contains("System32", StringComparison.OrdinalIgnoreCase) &&
                                    !dir.Contains("WindowsApps", StringComparison.OrdinalIgnoreCase)) is { } onPath) return onPath;
        var roots = new List<string>();
        if (Find("git.exe") is { } git) roots.Add(Path.GetFullPath(Path.Combine(git, "..", "..")));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Git"));
        roots.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "Git"));
        foreach (var root in roots)
            if (Path.Combine(root, "bin", "bash.exe") is var bash && File.Exists(bash)) return bash;
        return null;
    }

    // Claude Code runs status lines with bash. On Windows that is Git Bash, or PowerShell without it.
    static ProcessStartInfo? Launcher(string command, bool powershell)
    {
        if (!OperatingSystem.IsWindows())
        {
            var unixShell = File.Exists("/bin/bash") ? "/bin/bash" : "/bin/sh";
            var u = new ProcessStartInfo(unixShell);
            u.ArgumentList.Add("-c");
            u.ArgumentList.Add(command);
            return u;
        }
        var bash = GitBash();
        if (powershell || bash is null)
        {
            var exe = Find("pwsh.exe") ?? Find("powershell.exe");
            if (exe is null) return null;
            var ps = new ProcessStartInfo(exe);
            ps.ArgumentList.Add("-NoProfile");
            ps.ArgumentList.Add("-NonInteractive");
            ps.ArgumentList.Add("-Command");
            ps.ArgumentList.Add(command);
            return ps;
        }
        var b = new ProcessStartInfo(bash);
        b.ArgumentList.Add("-c");
        b.ArgumentList.Add(command);
        return b;
    }

    static string? Find(string exe, Func<string, bool>? allowed = null)
    {
        foreach (var dir in (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator))
        {
            if (dir.Length == 0 || allowed?.Invoke(dir) == false) continue;
            try
            {
                var candidate = Path.Combine(dir.Trim('"'), exe);
                if (File.Exists(candidate)) return candidate;
            }
            catch (ArgumentException) { }
        }
        return null;
    }
}
