using System;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Ringside.Tests;

/// <summary>
/// Every shape of Claude Code's status line rate_limits Ringside knows of, from the bridge's input to
/// the widget's windows. Source: https://code.claude.com/docs/en/statusline (read 2026-12-09) and
/// reports in github.com/anthropics/claude-code (#59462, #60263, #91920, #112109).
/// </summary>
public sealed class ClaudeFeedShapeTests : IDisposable
{
    // Between the docs example's own timestamps: the 5-hour window resets at 16:00 UTC that day.
    static readonly DateTimeOffset DocsNow = new(2025, 2, 1, 14, 0, 0, TimeSpan.Zero);
    const long DocsFiveHourReset = 1738425600;
    const long DocsSevenDayReset = 1738857600;

    readonly string _dir = Path.Combine(Path.GetTempPath(), "ringside-feedshape-" + Guid.NewGuid().ToString("N"));

    public ClaudeFeedShapeTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    string FeedPath => Path.Combine(_dir, "claude-statusline.json");

    Snapshot Read(DateTimeOffset now) => new ClaudeSource(Path.Combine(_dir, "missing-log.json"), FeedPath).Read(now);

    // The "Full JSON schema" example from the status line docs, verbatim.
    const string DocsExample = """
        {
          "cwd": "/current/working/directory",
          "session_id": "abc123...",
          "session_name": "my-session",
          "prompt_id": "550e8400-e29b-41d4-a716-446655440000",
          "transcript_path": "/path/to/transcript.jsonl",
          "model": {
            "id": "claude-opus-5-5",
            "display_name": "Opus"
          },
          "workspace": {
            "current_dir": "/current/working/directory",
            "project_dir": "/original/project/directory",
            "added_dirs": [],
            "git_worktree": "feature-xyz",
            "repo": {
              "host": "github.com",
              "owner": "anthropics",
              "name": "claude-code"
            }
          },
          "version": "2.1.90",
          "output_style": {
            "name": "default"
          },
          "cost": {
            "total_cost_usd": 0.01234,
            "total_duration_ms": 45000,
            "total_api_duration_ms": 2300,
            "total_lines_added": 156,
            "total_lines_removed": 23
          },
          "context_window": {
            "total_input_tokens": 15500,
            "total_output_tokens": 1200,
            "context_window_size": 200000,
            "used_percentage": 8,
            "remaining_percentage": 92,
            "current_usage": {
              "input_tokens": 8500,
              "output_tokens": 1200,
              "cache_creation_input_tokens": 5000,
              "cache_read_input_tokens": 2000
            }
          },
          "exceeds_200k_tokens": false,
          "prompt_cache": {
            "warm": true,
            "caching_observed": true,
            "ttl": "1h",
            "expires_at": 1738429200,
            "requests": 14,
            "misses": 2,
            "expected_rebuilds": 1,
            "hit_ratio": 0.91,
            "cache_write_tokens": 352000,
            "miss_recache_tokens": 310200,
            "last_miss_at": 1738425230,
            "last_miss_cause": {
              "causes": ["tools_changed"],
              "tools_added": 2,
              "tools_removed": 0
            },
            "miss_causes": {
              "tools_changed": 2
            },
            "recache_tokens_if_cold": 45000
          },
          "fast_mode": false,
          "effort": {
            "level": "high"
          },
          "thinking": {
            "enabled": true
          },
          "rate_limits": {
            "five_hour": {
              "used_percentage": 23.5,
              "resets_at": 1738425600
            },
            "seven_day": {
              "used_percentage": 41.2,
              "resets_at": 1738857600
            },
            "spend_limit": {
              "used_percentage": 62.8,
              "resets_at": 1740787200,
              "used_usd": 314.12,
              "limit_usd": 500,
              "period": "monthly"
            }
          },
          "vim": {
            "mode": "NORMAL"
          },
          "agent": {
            "name": "security-reviewer"
          },
          "pr": {
            "number": 1234,
            "url": "https://github.com/anthropics/claude-code/pull/1234",
            "review_state": "pending"
          },
          "worktree": {
            "name": "my-feature",
            "path": "/path/to/.claude/worktrees/my-feature",
            "branch": "worktree-my-feature",
            "original_cwd": "/path/to/project",
            "original_branch": "main"
          }
        }
        """;

    static string Limits(string rateLimits) => $$"""{"version":"2.1.339","rate_limits":{{rateLimits}}}""";

    [Fact]
    public void The_documented_example_gives_both_windows_and_nothing_else()
    {
        var saved = StatusLineBridge.Save(DocsExample, DocsNow, _dir)!;

        Assert.Equal(new[] { "five_hour", "seven_day", "updated" }, saved.Select(p => p.Key).OrderBy(k => k));
        Assert.Equal(23.5, (double)saved["five_hour"]!["used_percentage"]!);
        Assert.Equal(DocsFiveHourReset, (long)saved["five_hour"]!["resets_at"]!);
        Assert.Equal(41.2, (double)saved["seven_day"]!["used_percentage"]!);
        Assert.Equal(DocsSevenDayReset, (long)saved["seven_day"]!["resets_at"]!);
        Assert.DoesNotContain("spend", File.ReadAllText(FeedPath));

        var s = Read(DocsNow);
        Assert.Equal(SourceGap.None, s.Gap);
        Assert.Equal(ReadingSource.ClaudeCode, s.Origin);
        Assert.Collection(s.Windows,
            w =>
            {
                Assert.Equal("5-hour", w.Label);
                Assert.Equal(23.5, w.Percent);
                Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(DocsFiveHourReset), w.ResetsAt);
                Assert.Equal(ResetKind.Exact, w.Kind);
                Assert.Equal(WindowState.Fresh, s.State(w, DocsNow));
            },
            w =>
            {
                Assert.Equal("Weekly", w.Label);
                Assert.Equal(41.2, w.Percent);
                Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(DocsSevenDayReset), w.ResetsAt);
                Assert.Equal(WindowState.Fresh, s.State(w, DocsNow));
            });

        Assert.Equal("5h 24% · resets 2h 0m | 7d 41%", StatusLineBridge.Summary(saved, left: false, DocsNow));
    }

    // Shapes the field has had over time, plus the ones that report nothing to show.
    [Theory]
    [InlineData("""{"version":"2.1.79","model":{"id":"claude-sonnet-4-6"}}""")]                // before 2.1.80: no field
    [InlineData("""{"version":"2.1.141","rate_limits":null}""")]                                // #59462
    [InlineData("""{"version":"2.1.86","rate_limits":{}}""")]                                   // first response not in yet
    [InlineData("""{"rate_limits":{"spend_limit":{"used_percentage":62.8,"resets_at":1740787200}}}""")] // gateway only
    [InlineData("""{"rate_limits":{"seven_day_opus":{"used_percentage":40,"resets_at":1738857600},"model_scoped":[{"display_name":"Fable","utilization":42}]}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":1779124800,"resets_at":1779124800}}}""")] // #60263, after /clear
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":-1,"resets_at":1738425600}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":100.5,"resets_at":1738425600}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":null,"resets_at":1738425600}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":true}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":"lots"}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"used_percentage":"NaN"}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":{"resets_at":1738425600}}}""")]
    [InlineData("""{"rate_limits":{"five_hour":[23.5],"seven_day":41.2}}""")]
    [InlineData("""{"rate_limits":"23.5"}""")]
    public void Input_without_a_valid_plan_window_saves_nothing_and_shows_no_reading(string input)
    {
        Assert.Null(StatusLineBridge.Save(input, DocsNow, _dir));
        Assert.False(File.Exists(FeedPath));

        var s = Read(DocsNow);
        Assert.Empty(s.Windows);
        Assert.Equal(SourceGap.NoLocalSource, s.Gap);
    }

    [Fact]
    public void Bad_input_never_replaces_a_good_saved_reading()
    {
        StatusLineBridge.Save(DocsExample, DocsNow, _dir);
        string before = File.ReadAllText(FeedPath);

        Assert.Null(StatusLineBridge.Save(Limits("""{"five_hour":{"used_percentage":1779124800,"resets_at":1779124800}}"""), DocsNow.AddMinutes(1), _dir));
        Assert.Null(StatusLineBridge.Save(Limits("null"), DocsNow.AddMinutes(2), _dir));
        Assert.Equal(before, File.ReadAllText(FeedPath));
    }

    // Variants a future or past Claude Code could send for the same reading.
    [Theory]
    [InlineData("23.5", "1738425600")]
    [InlineData("\"23.5\"", "1738425600")]
    [InlineData("23.5", "1738425600000")]                    // milliseconds
    [InlineData("23.5", "\"1738425600\"")]
    [InlineData("23.5", "\"2025-02-01T16:00:00Z\"")]         // ISO 8601
    [InlineData("23.5", "\"2025-02-01T17:00:00+01:00\"")]
    [InlineData("23.50", "1738425600.0")]
    public void Number_and_time_variants_read_the_same(string percent, string resets)
    {
        var saved = StatusLineBridge.Save(Limits($$$"""{"five_hour":{"used_percentage":{{{percent}}},"resets_at":{{{resets}}}}}"""), DocsNow, _dir)!;
        Assert.Equal(23.5, (double)saved["five_hour"]!["used_percentage"]!);
        Assert.Equal(DocsFiveHourReset, (long)saved["five_hour"]!["resets_at"]!);

        var w = Assert.Single(Read(DocsNow).Windows);
        Assert.Equal(23.5, w.Percent);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(DocsFiveHourReset), w.ResetsAt);
    }

    // A reset time that is missing or is not a real moment gives a reading with no reset time.
    [Theory]
    [InlineData("")]
    [InlineData(""","resets_at":null""")]
    [InlineData(""","resets_at":0""")]
    [InlineData(""","resets_at":-5""")]
    [InlineData(""","resets_at":1e15""")]
    [InlineData(""","resets_at":1e300""")]
    [InlineData(""","resets_at":"Infinity" """)]
    [InlineData(""","resets_at":"soon" """)]
    [InlineData(""","resets_at":{}""")]
    public void Missing_or_unusable_reset_times_keep_the_percentage_without_a_reset(string resets)
    {
        var saved = StatusLineBridge.Save(Limits($$$"""{"five_hour":{"used_percentage":30{{{resets}}}}}"""), DocsNow, _dir)!;
        Assert.False(saved["five_hour"]!.AsObject().ContainsKey("resets_at"));
        Assert.Equal("5h 30%", StatusLineBridge.Summary(saved, left: false, DocsNow));

        var w = Assert.Single(Read(DocsNow).Windows);
        Assert.Equal(30, w.Percent);
        Assert.Null(w.ResetsAt);
        Assert.Equal(ResetKind.None, w.Kind);
        Assert.False(w.Lapsed);
    }

    [Fact]
    public void A_plan_with_only_a_weekly_window_shows_only_weekly()
    {
        // The stdin a 2.1.332 Ultra plan sent, from claude-code issue #112109.
        var saved = StatusLineBridge.Save("""{"rate_limits":{"seven_day":{"used_percentage":71,"resets_at":1795640400}}}""",
            new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero), _dir)!;
        Assert.False(saved.ContainsKey("five_hour"));

        var w = Assert.Single(Read(new DateTimeOffset(2026, 11, 25, 12, 0, 0, TimeSpan.Zero)).Windows);
        Assert.Equal("Weekly", w.Label);
        Assert.Equal(71, w.Percent);
    }

    [Fact]
    public void Extra_and_unknown_windows_are_ignored()
    {
        var saved = StatusLineBridge.Save(Limits("""
            {"five_hour":{"used_percentage":20,"resets_at":1738425600},
             "seven_day":{"used_percentage":22,"resets_at":1738857600},
             "seven_day_opus":{"used_percentage":90,"resets_at":1738857600},
             "seven_day_sonnet":{"used_percentage":95,"resets_at":1738857600},
             "seven_day_model":{"model":"Fable","used_percentage":42,"resets_at":1738857600},
             "model_scoped":[{"display_name":"Fable","utilization":42,"resets_at":"2025-02-06T16:00:00Z"}],
             "limits":[{"kind":"weekly_scoped","percent":42,"scope":{"model":{"display_name":"Fable"}}}],
             "spend_limit":{"used_percentage":130,"resets_at":1740787200,"used_usd":650,"limit_usd":500,"period":"monthly"}}
            """), DocsNow, _dir)!;

        Assert.Equal(new[] { "five_hour", "seven_day", "updated" }, saved.Select(p => p.Key).OrderBy(k => k));
        var s = Read(DocsNow);
        Assert.Equal(new[] { "5-hour", "Weekly" }, s.Windows.Select(w => w.Label));
        Assert.Equal(new double[] { 20, 22 }, s.Windows.Select(w => w.Percent));
    }

    [Fact]
    public void A_window_Claude_Code_drops_at_its_reset_stays_as_reset_passed_for_a_while()
    {
        var start = DocsNow;
        long fiveHourReset = start.AddMinutes(30).ToUnixTimeSeconds();
        StatusLineBridge.Save(Limits($$$"""
            {"five_hour":{"used_percentage":63,"resets_at":{{{fiveHourReset}}}},
             "seven_day":{"used_percentage":15,"resets_at":{{{DocsSevenDayReset}}}}}
            """), start, _dir);

        // At the reset Claude Code reruns the status line without the window that just reset.
        var atReset = start.AddMinutes(31);
        string weeklyOnly = Limits($$$"""{"seven_day":{"used_percentage":16,"resets_at":{{{DocsSevenDayReset}}}}}""");
        var saved = StatusLineBridge.Save(weeklyOnly, atReset, _dir)!;
        Assert.Equal(fiveHourReset, (long)saved["five_hour"]!["resets_at"]!);
        Assert.Equal("7d 16%", StatusLineBridge.Summary(saved, left: false, atReset));

        var s = Read(atReset);
        var five = s.Windows.Single(w => w.Label == "5-hour");
        Assert.True(five.Lapsed);
        Assert.Equal(WindowState.ResetElapsed, s.State(five, atReset));
        var week = s.Windows.Single(w => w.Label == "Weekly");
        Assert.Equal(16, week.Percent);
        Assert.Equal(WindowState.Fresh, s.State(week, atReset));
        Assert.Same(week, s.PickUsable(FocusWindow.FiveHour, atReset));

        // Long after the reset the old window is gone for good.
        var later = start.AddHours(7);
        saved = StatusLineBridge.Save(weeklyOnly, later, _dir)!;
        Assert.False(saved.ContainsKey("five_hour"));
        Assert.Equal(new[] { "Weekly" }, Read(later).Windows.Select(w => w.Label));
    }

    [Fact]
    public void A_missing_window_that_has_not_reset_is_not_carried_over()
    {
        StatusLineBridge.Save(Limits($$$"""{"five_hour":{"used_percentage":63,"resets_at":{{{DocsFiveHourReset}}}}}"""), DocsNow, _dir);

        // Still before the old reset, so the old number cannot be marked as passed: drop it.
        var saved = StatusLineBridge.Save(Limits($$$"""{"seven_day":{"used_percentage":16,"resets_at":{{{DocsSevenDayReset}}}}}"""),
            DocsNow.AddMinutes(5), _dir)!;
        Assert.False(saved.ContainsKey("five_hour"));
        Assert.Equal(new[] { "Weekly" }, Read(DocsNow.AddMinutes(5)).Windows.Select(w => w.Label));
    }

    [Fact]
    public void A_saved_feed_with_an_impossible_percentage_shows_no_reading()
    {
        // Older bridges saved whatever arrived, including the timestamp 2.1.143 sent after /clear.
        long updated = DocsNow.ToUnixTimeSeconds();
        File.WriteAllText(FeedPath, $$$"""
            {"updated":{{{updated}}},"five_hour":{"used_percentage":1779124800,"resets_at":1779124800}}
            """);
        var s = Read(DocsNow);
        Assert.Empty(s.Windows);
        Assert.Equal(SourceGap.ClaudeCodeFeedUnreadable, s.Gap);
        Assert.Equal(ClaudeSource.FeedUnreadableText, s.Note);

        File.WriteAllText(FeedPath, $$$"""
            {"updated":{{{updated}}},"five_hour":{"used_percentage":-3},"seven_day":{"used_percentage":41.2}}
            """);
        var w = Assert.Single(Read(DocsNow).Windows);
        Assert.Equal("Weekly", w.Label);
        Assert.Equal(41.2, w.Percent);
    }

    [Fact]
    public void The_summary_survives_any_saved_reset_value()
    {
        var limits = JsonNode.Parse("""
            {"five_hour":{"used_percentage":42,"resets_at":999999999999999},"seven_day":{"used_percentage":10,"resets_at":"later"}}
            """)!.AsObject();
        Assert.Equal("5h 42% | 7d 10%", StatusLineBridge.Summary(limits, left: false, DocsNow));
    }
}
