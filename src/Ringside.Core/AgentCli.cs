using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ringside;

/// <summary>
/// The `ringside` command for agents: the smallest useful reading of Ringside's local cache.
/// It renders the exact reply MCP get_usage gives, so state names and reasons never drift,
/// reads nothing but that cache, makes no provider requests and never prints session IDs.
/// </summary>
public static class AgentCli
{
    public const int Fresh = 0, UsageError = 1, Stale = 2, NotRunning = 3, NoData = 4;
    const string Tag = "[ringside:skill]";
    static readonly string[] Known = { "claude", "codex" };
    static readonly JsonSerializerOptions Compact = new(AssistantCache.Json)
    {
        DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull
    };

    public static string Version
    {
        get
        {
            var v = typeof(AgentCli).Assembly.GetName().Version;
            return v is null ? "0.0.0" : $"{v.Major}.{v.Minor}.{Math.Max(0, v.Build)}";
        }
    }

    public static int Run(string[] args, TextWriter output, TextWriter error, DateTimeOffset now, Func<Stream>? openCache = null,
        string? home = null)
    {
        string verb = args.Length == 0 ? "help" : args[0];
        switch (verb)
        {
            case "usage":
                return Usage(args.Skip(1).ToArray(), output, error, now, openCache);
            case "skill" when args.Length == 1:
                output.Write(Skill());
                return Fresh;
            case "skill" when args.Length == 2 && args[1] is "install" or "uninstall":
                return SkillFiles(args[1] == "install", output, home);
            case "version" or "--version" when args.Length == 1:
                output.WriteLine("ringside " + Version);
                return Fresh;
            case "help" or "--help" or "-h":
                output.WriteLine("ringside usage [claude|codex] [--json]   current limits from Ringside's local cache");
                output.WriteLine("ringside skill                           guide for agents (read once)");
                output.WriteLine("ringside skill install|uninstall         add or remove a Claude Code and Codex skill that points here");
                output.WriteLine("ringside controls                        open the desktop controls");
                output.WriteLine("ringside version");
                return Fresh;
            default:
                error.WriteLine($"ringside: unknown command '{verb}'. Run 'ringside help'.");
                return UsageError;
        }
    }

    static int Usage(string[] args, TextWriter output, TextWriter error, DateTimeOffset now, Func<Stream>? openCache)
    {
        bool json = false;
        var wanted = new List<string>();
        foreach (var a in args)
        {
            if (a == "--json") json = true;
            else if (Known.Contains(a) && !wanted.Contains(a)) wanted.Add(a);
            else { error.WriteLine($"ringside: unknown option '{a}'. Use claude, codex or --json."); return UsageError; }
        }
        if (wanted.Count == 0) wanted.AddRange(Known);

        var reply = JsonSerializer.SerializeToElement(AssistantCache.GetUsage(now, openCache), AssistantCache.Json);
        string cache = reply.GetProperty("cache_status").GetString() ?? "error";
        var providers = reply.GetProperty("providers").EnumerateArray()
            .Where(p => wanted.Contains(p.GetProperty("provider").GetString() ?? "")).ToList();

        if (cache != "fresh")
        {
            if (json) output.WriteLine($$"""{"v":1,"cache":"{{cache}}"}""");
            else output.WriteLine($"ringside: not running (cache {cache}). Start the Ringside app, then retry.");
            return NotRunning;
        }

        int code = Fresh;
        bool anyData = false;
        var text = new StringBuilder();
        var compact = new List<object>();
        foreach (var p in providers)
        {
            string name = p.GetProperty("provider").GetString()!;
            string status = p.GetProperty("status").GetString() ?? "error";
            string? reason = p.TryGetProperty("reason", out var r) ? r.GetString() : null;
            var windows = p.TryGetProperty("windows", out var w) ? w : p.TryGetProperty("window_statuses", out var ws) ? ws : default;
            var rows = new List<object>();
            if (windows.ValueKind == JsonValueKind.Array)
            {
                foreach (var win in windows.EnumerateArray())
                {
                    var row = Window(name, win, now, text);
                    rows.Add(row);
                }
            }
            if (rows.Count == 0) text.Append(name).Append(": no reading (").Append(reason ?? status).Append(")\n");
            else anyData = true;
            if (status is "stale" or "reset_elapsed") code = Stale;
            compact.Add(reason is null
                ? new { provider = name, status, windows = rows }
                : (object)new { provider = name, status, reason, windows = rows });
        }
        if (!anyData && code == Fresh) code = NoData;

        if (json) output.WriteLine(JsonSerializer.Serialize(new { v = 1, cache, providers = compact }, Compact));
        else output.Write(text.ToString());
        return code;
    }

    static object Window(string provider, JsonElement w, DateTimeOffset now, StringBuilder text)
    {
        string label = w.GetProperty("label").GetString() ?? "";
        string status = w.GetProperty("status").GetString() ?? "unavailable";
        double? used = w.TryGetProperty("used_percent", out var u) && u.ValueKind == JsonValueKind.Number ? u.GetDouble() : null;
        DateTimeOffset? resets = Time(w, "resets_at");
        DateTimeOffset? asOf = Time(w, "as_of");
        string kind = w.TryGetProperty("reset_kind", out var k) ? k.GetString() ?? "none" : "none";

        text.Append(provider).Append(' ').Append(label).Append(' ');
        if (status == "fresh" && used is double pct)
        {
            text.Append(Math.Round(pct).ToString(CultureInfo.InvariantCulture)).Append("% used, ");
            text.Append(resets is { } at ? (kind == "upper_bound" ? "resets by " : kind == "estimate" ? "resets ~" : "resets ") + Span(at - now) : "reset unknown");
        }
        else text.Append(status == "reset_elapsed" ? "reset passed, no new reading yet" : status);
        if (asOf is { } seen && status != "reset_elapsed") text.Append(", read ").Append(Span(now - seen)).Append(" ago");
        text.Append('\n');

        return new
        {
            label,
            status,
            used = status == "fresh" ? used : null,
            resets_at = resets?.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture),
            reset_kind = kind,
            age_s = asOf is { } t ? (long?)Math.Max(0, (long)(now - t).TotalSeconds) : null
        };
    }

    static DateTimeOffset? Time(JsonElement w, string name) =>
        w.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String && v.TryGetDateTimeOffset(out var t) ? t : null;

    /// <summary>A short duration: 45s, 12m, 1h25m, 3d4h.</summary>
    public static string Span(TimeSpan t)
    {
        if (t < TimeSpan.Zero) t = TimeSpan.Zero;
        if (t.TotalMinutes < 1) return $"{(int)t.TotalSeconds}s";
        if (t.TotalHours < 1) return $"{(int)t.TotalMinutes}m";
        if (t.TotalDays < 1) return t.Minutes == 0 ? $"{(int)t.TotalHours}h" : $"{(int)t.TotalHours}h{t.Minutes}m";
        return t.Hours == 0 ? $"{(int)t.TotalDays}d" : $"{(int)t.TotalDays}d{t.Hours}h";
    }

    public const string SkillMarker = "managed-by: ringside";

    /// <summary>The short skill file that sends Claude Code and Codex to `ringside skill`.</summary>
    public static string SkillFile() => """
        ---
        name: ringside
        description: Read the user's current Claude and Codex plan limits (5-hour and weekly) from the local Ringside app before long or heavy work. One short line per limit, no network, very few tokens.
        metadata:
          managed-by: ringside
        ---

        # ringside

        Run `ringside skill` once and follow its output. After that, `ringside usage` prints one line per limit window.
        If `ringside` is not found, the user can turn on "Add the ringside command" in Ringside Settings > Assistants.

        """.Replace("\r\n", "\n");

    static int SkillFiles(bool install, TextWriter output, string? home)
    {
        if (Paths.FixturesOnly) return NoData;
        home ??= Paths.Home;
        string claude = Environment.GetEnvironmentVariable("CLAUDE_CONFIG_DIR") is { Length: > 0 } c ? c : Path.Combine(home, ".claude");
        string codex = Environment.GetEnvironmentVariable("CODEX_HOME") is { Length: > 0 } x ? x : Path.Combine(home, ".codex");
        int done = 0;
        foreach (var (tool, root) in new[] { ("Claude Code", claude), ("Codex", codex) })
        {
            string dir = Path.Combine(root, "skills", "ringside"), file = Path.Combine(dir, "SKILL.md");
            try
            {
                if (install)
                {
                    // Only for tools that are on this computer, and never over someone else's file.
                    if (!Directory.Exists(root)) continue;
                    if (File.Exists(file) && !File.ReadAllText(file).Contains(SkillMarker, StringComparison.Ordinal))
                    {
                        output.WriteLine($"{tool}: kept the existing {file} (not written by Ringside)");
                        continue;
                    }
                    Directory.CreateDirectory(dir);
                    File.WriteAllText(file, SkillFile());
                    output.WriteLine($"{tool}: wrote {file}");
                    done++;
                }
                else if (File.Exists(file) && File.ReadAllText(file).Contains(SkillMarker, StringComparison.Ordinal))
                {
                    File.Delete(file);
                    if (!Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir);
                    output.WriteLine($"{tool}: removed {file}");
                    done++;
                }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                output.WriteLine($"{tool}: could not change {file} ({e.GetType().Name})");
            }
        }
        if (done == 0) output.WriteLine(install ? "No Claude Code or Codex folder found." : "No Ringside skill files found.");
        return install && done == 0 ? NoData : Fresh;
    }

    /// <summary>The agent guide. Versioned, self-contained, and closed by an end marker.</summary>
    public static string Skill()
    {
        string v = Version;
        return $"""
            {Tag} Ringside agent guide v{v}

            Ringside is a local desktop app that shows the user's Claude and Codex plan limits (5-hour and weekly
            windows). This command reads only the small cache the running app writes. It makes no network calls
            and costs no provider usage.

            Commands
              ringside usage                 one line per limit window, both providers
              ringside usage claude|codex    one provider
              ringside usage --json          compact JSON with the same states
              ringside version

            Reading a line
              claude 5-hour 27% used, resets 1h25m, read 2m ago
              "resets ~" is an estimate, "resets by" is the latest it can reset, "reset unknown" has no time.
              Numbers appear only for fresh windows. Other window states:
                stale            the reading is too old to trust; no number is shown
                reset_elapsed    the window has reset since the last reading; wait for a new one
                unavailable      no usable value
              A provider with no windows prints "no reading (<reason>)":
                no_local_source              no Claude usage log or Claude Code reading on this computer
                desktop_log_unreadable       the Claude app's usage log has no readable limits
                claude_code_feed_unreadable  Claude Code's reading has no limits yet
                unavailable, error, permission_denied   Ringside could not read that provider

            Exit codes
              0 fresh    2 some requested window is stale or reset    3 Ringside app not running
              4 no data for any requested provider    1 bad command

            When to check again
              The app refreshes the cache about every 15 seconds while it runs. A reading's age is in "read ... ago".
              Re-run before a long task, or when a limit is near 100% or a reset time has passed. Never treat a
              stale or missing reading as headroom.

            {Tag} end of guide v{v}

            """.Replace("\r\n", "\n");
    }
}
