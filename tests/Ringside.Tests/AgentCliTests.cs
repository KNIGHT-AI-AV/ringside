using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Text.RegularExpressions;
using Xunit;

namespace Ringside.Tests;

public sealed class AgentCliTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);

    static Snapshot Provider(string name, DateTimeOffset asOf, params LimitWindow[] windows) =>
        new(name, null, windows, asOf, TimeSpan.FromHours(1), null, "")
        { Origin = name == "Codex" ? ReadingSource.CodexLog : ReadingSource.ClaudeCode, TimeBasis = ObservationBasis.LocalObservation };

    static Func<Stream> Cache(Snapshot? claude, Snapshot? codex, DateTimeOffset? collected = null)
    {
        var state = AssistantCache.Capture(collected ?? Now, claude, codex,
            new[] { new AssistantCache.Session(Guid.Parse("11111111-2222-3333-4444-555555555555"), Now) });
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(state, AssistantCache.Json);
        return () => new MemoryStream(bytes);
    }

    static Snapshot TypicalClaude => Provider("Claude", Now.AddMinutes(-2),
        new LimitWindow("5-hour", 27, Now.AddHours(1).AddMinutes(25), ResetKind.Exact, false),
        new LimitWindow("Weekly", 12, Now.AddDays(3).AddHours(4), ResetKind.Exact, false));

    static Snapshot TypicalCodex => Provider("Codex", Now.AddMinutes(-1),
        new LimitWindow("5-hour", 41, Now.AddHours(3).AddMinutes(41), ResetKind.Exact, false),
        new LimitWindow("Weekly", 9, Now.AddDays(5).AddHours(2), ResetKind.Exact, false));

    static (int Code, string Out, string Err) Run(Func<Stream>? cache, params string[] args)
    {
        var o = new StringWriter { NewLine = "\n" };
        var e = new StringWriter { NewLine = "\n" };
        int code = AgentCli.Run(args, o, e, Now, cache);
        return (code, o.ToString(), e.ToString());
    }

    // A deliberately pessimistic count: every word and every punctuation mark is a token.
    // Real model tokenizers merge many of these, so the true count is lower.
    static int Tokens(string text) => Regex.Matches(text, @"\w+|[^\w\s]").Count;

    [Fact]
    public void Default_usage_is_one_short_line_per_window_and_fits_the_token_budget()
    {
        var (code, output, _) = Run(Cache(TypicalClaude, TypicalCodex), "usage");
        Assert.Equal(AgentCli.Fresh, code);
        var lines = output.TrimEnd('\n').Split('\n');
        Assert.Equal(new[]
        {
            "claude 5-hour 27% used, resets 1h25m, read 2m ago",
            "claude Weekly 12% used, resets 3d4h, read 2m ago",
            "codex 5-hour 41% used, resets 3h41m, read 1m ago",
            "codex Weekly 9% used, resets 5d2h, read 1m ago",
        }, lines);
        Assert.InRange(Tokens(output), 1, 60);
        Assert.InRange(output.Length, 1, 220);
        Assert.DoesNotContain("11111111", output);
    }

    [Fact]
    public void A_filtered_provider_prints_only_its_own_lines()
    {
        var (code, output, _) = Run(Cache(TypicalClaude, TypicalCodex), "usage", "codex");
        Assert.Equal(AgentCli.Fresh, code);
        Assert.All(output.TrimEnd('\n').Split('\n'), l => Assert.StartsWith("codex ", l));
    }

    [Fact]
    public void Stale_readings_show_no_number_and_exit_stale()
    {
        var old = Provider("Claude", Now.AddHours(-2), new LimitWindow("5-hour", 88, Now.AddHours(1), ResetKind.Exact, false));
        var (code, output, _) = Run(Cache(old, TypicalCodex), "usage");
        Assert.Equal(AgentCli.Stale, code);
        Assert.Contains("claude 5-hour stale, read 2h ago", output);
        Assert.DoesNotContain("88", output);
    }

    [Fact]
    public void A_missing_or_old_cache_means_ringside_is_not_running()
    {
        Assert.Equal(AgentCli.NotRunning, Run(() => throw new FileNotFoundException(), "usage").Code);
        var (code, output, _) = Run(Cache(TypicalClaude, TypicalCodex, Now.AddMinutes(-5)), "usage");
        Assert.Equal(AgentCli.NotRunning, code);
        Assert.StartsWith("ringside: not running (cache stale)", output);
        Assert.Equal("""{"v":1,"cache":"unavailable"}""", Run(() => throw new FileNotFoundException(), "usage", "--json").Out.Trim());
    }

    [Fact]
    public void No_reading_names_the_same_reason_as_the_app_and_mcp()
    {
        var empty = Snapshot.Empty("Claude", ClaudeSource.NoSourceText, "") with { Gap = SourceGap.NoLocalSource };
        var (code, output, _) = Run(Cache(empty, TypicalCodex), "usage");
        Assert.Equal(AgentCli.Fresh, code);
        Assert.StartsWith("claude: no reading (no_local_source)\n", output);
        Assert.Equal(AgentCli.NoData, Run(Cache(empty, TypicalCodex), "usage", "claude").Code);
    }

    [Fact]
    public void Json_is_compact_and_uses_the_mcp_state_names()
    {
        var empty = Snapshot.Empty("Claude", ClaudeSource.NoSourceText, "") with { Gap = SourceGap.NoLocalSource };
        var cache = Cache(empty, TypicalCodex);
        var (code, output, _) = Run(cache, "usage", "--json");
        Assert.Equal(AgentCli.Fresh, code);
        Assert.DoesNotContain("\n", output.TrimEnd('\n'));
        Assert.DoesNotContain("11111111", output);
        using var doc = JsonDocument.Parse(output);
        var root = doc.RootElement;
        Assert.Equal(1, root.GetProperty("v").GetInt32());
        Assert.Equal("fresh", root.GetProperty("cache").GetString());
        var mcp = JsonSerializer.SerializeToElement(AssistantCache.GetUsage(Now, cache), AssistantCache.Json).GetProperty("providers");
        var mine = root.GetProperty("providers");
        for (int i = 0; i < 2; i++)
            Assert.Equal(mcp[i].GetProperty("status").GetString(), mine[i].GetProperty("status").GetString());
        Assert.Equal("no_local_source", mine[0].GetProperty("reason").GetString());
        var w = mine[1].GetProperty("windows")[0];
        Assert.Equal(41, w.GetProperty("used").GetDouble());
        Assert.Equal("2026-11-30T21:41:00Z", w.GetProperty("resets_at").GetString());
        Assert.Equal(60, w.GetProperty("age_s").GetInt64());
    }

    [Fact]
    public void Bad_commands_fail_with_a_short_hint()
    {
        Assert.Equal(AgentCli.UsageError, Run(null, "usage", "gemini").Code);
        Assert.Equal(AgentCli.UsageError, Run(null, "fly").Code);
        Assert.Equal(AgentCli.Fresh, Run(null, "help").Code);
        Assert.Equal("ringside " + AgentCli.Version + "\n", Run(null, "version").Out);
    }

    [Fact]
    public void Skill_guide_is_versioned_closed_by_a_marker_and_covers_every_state_and_reason()
    {
        var (code, guide, _) = Run(null, "skill");
        Assert.Equal(AgentCli.Fresh, code);
        string v = AgentCli.Version;
        Assert.StartsWith($"[ringside:skill] Ringside agent guide v{v}\n", guide);
        Assert.EndsWith($"[ringside:skill] end of guide v{v}\n", guide);
        foreach (var word in new[] { "fresh", "stale", "reset_elapsed", "unavailable", "error", "permission_denied",
                     "no_local_source", "desktop_log_unreadable", "claude_code_feed_unreadable", "--json" })
            Assert.Contains(word, guide);
        Assert.DoesNotContain("\r", guide);
        Assert.InRange(Tokens(guide), 100, 700);
    }

    [Theory]
    [InlineData(30, "30s")]
    [InlineData(12 * 60, "12m")]
    [InlineData(85 * 60, "1h25m")]
    [InlineData(2 * 3600, "2h")]
    [InlineData(76 * 3600, "3d4h")]
    [InlineData(-5, "0s")]
    public void Spans_are_short(int seconds, string expected) =>
        Assert.Equal(expected, AgentCli.Span(TimeSpan.FromSeconds(seconds)));
}
