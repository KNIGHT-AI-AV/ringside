using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Ringside.Tests;

public sealed class SourceTests : IDisposable
{
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ringside-tests-" + Guid.NewGuid().ToString("N"));

    public SourceTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    string Write(string name, string text)
    {
        var path = Path.Combine(_dir, name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, text);
        return path;
    }

    static long Ms(DateTimeOffset t) => t.ToUnixTimeMilliseconds();

    [Fact]
    public void A_5_hour_limit_the_account_no_longer_has_leaves_the_meter()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var log = Write("plan-usage-history.json", $$$"""
            {"samples":[
              {"t":{{{Ms(now.AddDays(-21))}}},"org":"a","u":{"fh":9,"sd":85}},
              {"t":{{{Ms(now.AddDays(-19))}}},"org":"a","u":{"sd":100}},
              {"t":{{{Ms(now)}}},"org":"a","u":{"sd":85,"xu":51.3}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        var weekly = Assert.Single(s.Windows);
        Assert.Equal("Weekly", weekly.Label);
        Assert.Equal(85, weekly.Percent);
    }

    [Theory]
    [InlineData(900, 9, true)]
    [InlineData(17999, 9, true)]
    [InlineData(18000, 9, false)]
    [InlineData(18000, 0, false)]
    public void Claude_omission_uses_the_latest_same_org_samples_in_time_order(int seconds, int percent, bool keep)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var last = now.AddSeconds(-seconds);
        var log = Write("history.json", $$$"""
            {"samples":[
              {"t":{{{Ms(now)}}},"org":"a","u":{"sd":85}},
              {"t":{{{Ms(now.AddSeconds(-1))}}},"org":"b","u":{"fh":76}},
              {"t":{{{Ms(last)}}},"org":"a","u":{"fh":{{{percent}}}}},
              {"t":{{{Ms(last.AddDays(-1))}}},"org":"a","u":{"sd":49}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        Assert.Equal(85, s.Windows.Single(w => w.Label == "Weekly").Percent);
        Assert.Equal(keep, s.Windows.Any(w => w.Label == "5-hour"));
        if (keep) Assert.Equal(percent, s.Windows.Single(w => w.Label == "5-hour").Percent);
    }

    [Fact]
    public void Claude_omission_does_not_expire_a_row_by_wall_clock_alone()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var log = Write("history.json", $$$"""
            {"samples":[{"t":{{{Ms(now.AddDays(-1))}}},"org":"a","u":{"fh":0}}]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        Assert.Equal("5-hour", Assert.Single(s.Windows).Label);
        Assert.Equal(now.AddDays(-1), s.AsOf);
    }

    [Theory]
    [InlineData(60, WindowState.Fresh, "5-hour")]
    [InlineData(2099, WindowState.Fresh, "5-hour")]
    [InlineData(2100, WindowState.Stale, "Weekly")]
    [InlineData(17999, WindowState.Stale, "Weekly")]
    public void Claude_weekly_update_keeps_the_five_hour_observation_time(int seconds, WindowState state, string focus)
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var seen = now.AddSeconds(-seconds);
        var log = Write("history.json", $$$"""
            {"samples":[
              {"t":{{{Ms(seen)}}},"org":"a","u":{"fh":9}},
              {"t":{{{Ms(now)}}},"org":"a","u":{"sd":85}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        var five = s.Windows.Single(w => w.Label == "5-hour");
        var weekly = s.Windows.Single(w => w.Label == "Weekly");
        Assert.Equal(9, five.Percent);
        Assert.Equal(85, weekly.Percent);
        Assert.Equal(state, s.State(five, now));
        Assert.Equal(focus, s.PickUsable(FocusWindow.FiveHour, now)?.Label);
        Assert.Equal(seen, s.Observe(five).At);
        Assert.Equal(now, s.Observe(weekly).At);
        Assert.Equal(WindowState.Fresh, s.State(weekly, now));
    }

    [Fact]
    public void Claude_omission_allows_a_returning_limit_or_a_newer_feed()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var samples = $$$"""
            {"t":{{{Ms(now.AddDays(-1))}}},"org":"a","u":{"fh":9}},
            {"t":{{{Ms(now.AddMinutes(-1))}}},"org":"a","u":{"sd":85}}
            """;
        var log = Write("history.json", $$$"""{"samples":[{{{samples}}}]}""");
        var feed = Write("feed.json", $$$"""
            {"updated":{{{now.ToUnixTimeSeconds()}}},"five_hour":{"used_percentage":34}}
            """);
        var s = new ClaudeSource(log, feed).Read(now);
        Assert.Equal(ReadingSource.ClaudeCode, s.Origin);
        Assert.Equal(34, Assert.Single(s.Windows).Percent);

        log = Write("returned.json", $$$"""
            {"samples":[{{{samples}}},{"t":{{{Ms(now)}}},"org":"a","u":{"fh":13,"sd":86}}]}
            """);
        s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        var returned = s.Windows.Single(w => w.Label == "5-hour");
        Assert.False(returned.Lapsed);
        Assert.Equal(13, returned.Percent);
        Assert.Equal(now, s.Observe(returned).At);
        Assert.Equal(86, s.Windows.Single(w => w.Label == "Weekly").Percent);
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("""{"samples":[{"t":999999999999999,"u":{"fh":20}}]}""")]
    [InlineData("""{"samples":[{"t":253402300799999,"u":{"fh":20}}]}""")]
    [InlineData("""{"samples":[{"t":1764525600000,"u":{"fh":-5}}]}""")]
    [InlineData("""{"samples":[{"t":1764525600000,"u":{"fh":140}}]}""")]
    [InlineData("""{"samples":[{"t":1764525600000,"u":{"sd":1e400}}]}""")]
    public void Claude_desktop_rejects_invalid_history_without_inventing_usage(string json)
    {
        var log = Write("history.json", json);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(DateTimeOffset.FromUnixTimeMilliseconds(1764525600000));
        Assert.Empty(s.Windows);
        Assert.Equal(SourceGap.DesktopLogUnreadable, s.Gap);
    }

    [Fact]
    public void Claude_desktop_preserves_the_older_five_hour_observation_when_only_weekly_refreshes()
    {
        var now = DateTimeOffset.UtcNow;
        var old = now.AddHours(-2);
        var log = Write("history.json", $$$"""
            {"samples":[
              {"t":{{{Ms(old)}}},"org":"a","u":{"fh":41}},
              {"t":{{{Ms(now)}}},"org":"a","u":{"sd":32}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        var five = s.Windows.Single(w => w.Label == "5-hour");
        Assert.Equal(WindowState.Stale, s.State(five, now));
        Assert.Equal(Ms(old), Ms(s.Observe(five).At!.Value));
        Assert.Equal("Weekly", s.PickUsable(FocusWindow.FiveHour, now)?.Label);
    }

    [Fact]
    public void Claude_desktop_drops_a_removed_log_immediately_and_recovers_on_replacement()
    {
        var now = DateTimeOffset.UtcNow;
        var log = Write("history.json", $$$"""{"samples":[{"t":{{{Ms(now)}}},"org":"a","u":{"fh":0,"sd":32}}]}""");
        var source = new ClaudeSource(log, Path.Combine(_dir, "none.json"));
        Assert.Equal(2, source.Read(now).Windows.Count);
        var stamp = File.GetLastWriteTimeUtc(log);
        File.Delete(log);
        Assert.Equal(SourceGap.NoLocalSource, source.Read(now.AddSeconds(1)).Gap);
        Write("history.json", $$$"""{"samples":[{"t":{{{Ms(now)}}},"org":"b","u":{"sd":11}}]}""");
        File.SetLastWriteTimeUtc(log, stamp);
        Assert.Equal(11, Assert.Single(source.Read(now.AddSeconds(2)).Windows).Percent);
    }

    [Fact]
    public void Claude_desktop_invalid_five_hour_value_does_not_resurrect_previous_usage()
    {
        var now = DateTimeOffset.UtcNow;
        var log = Write("history.json", $$$"""
            {"samples":[
              {"t":{{{Ms(now.AddMinutes(-4))}}},"org":"a","u":{"fh":35}},
              {"t":{{{Ms(now)}}},"org":"a","u":{"fh":-5,"sd":20}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        Assert.Equal("Weekly", Assert.Single(s.Windows).Label);
    }

    [Fact]
    public void Claude_invalid_observation_does_not_move_the_five_hour_reset_when_a_reading_returns()
    {
        var now = DateTimeOffset.FromUnixTimeSeconds(1800000000);
        var first = now.AddMinutes(-42);
        var log = Write("history.json", $$$"""
            {"samples":[
              {"t":{{{Ms(first)}}},"org":"a","u":{"fh":32}},
              {"t":{{{Ms(now.AddMinutes(-10))}}},"org":"a","u":{"fh":101,"sd":20}},
              {"t":{{{Ms(now)}}},"org":"a","u":{"fh":43}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        var five = Assert.Single(s.Windows);
        Assert.Equal(43, five.Percent);
        Assert.Equal(now, s.AsOf);
        Assert.Equal(first.AddHours(5), five.ResetsAt);
    }

    [Fact]
    public void Claude_log_estimates_the_reset_from_where_usage_dropped()
    {
        var now = DateTimeOffset.UtcNow;
        var t0 = now.AddMinutes(-60);
        var log = Write("plan-usage-history.json", $$$"""
            {"version":2,"samples":[
              {"t":{{{Ms(t0)}}},"org":"a","u":{"fh":92}},
              {"t":{{{Ms(t0.AddMinutes(15))}}},"org":"a","u":{"fh":2}},
              {"t":{{{Ms(t0.AddMinutes(30))}}},"org":"a","u":{"fh":7}},
              {"t":{{{Ms(t0.AddMinutes(45))}}},"org":"a","u":{"fh":19}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);

        var w = Assert.Single(s.Windows);
        Assert.Equal("5-hour", w.Label);
        Assert.Equal(19, w.Percent);
        Assert.Equal(ResetKind.Estimate, w.Kind);
        // The window began between the 92 and the 2 sample, so it resets 5 h after the midpoint.
        var expected = t0.AddMinutes(7.5).AddHours(5);
        Assert.InRange((w.ResetsAt!.Value - expected).Duration().TotalSeconds, 0, 1);
    }

    [Fact]
    public void Claude_log_skips_bad_timestamps_on_every_poll()
    {
        var now = DateTimeOffset.FromUnixTimeMilliseconds(1796826787000);
        var log = Write("plan-usage-history.json", """
            {"samples":[
              {"t":1796826787000000,"u":{"fh":99}},
              {"t":1796826787000.75,"u":{"fh":18,"sd":35}},
              {"t":1796826727000,"u":{"fh":7}}
            ]}
            """);
        var source = new ClaudeSource(log, Path.Combine(_dir, "none.json"));
        foreach (var at in new[] { now, now.AddMinutes(1) })
        {
            var s = source.Read(at);
            Assert.Equal(now, s.AsOf);
            Assert.Equal(18, s.Windows.Single(w => w.Label == "5-hour").Percent);
            Assert.Equal(35, s.Windows.Single(w => w.Label == "Weekly").Percent);
        }
    }

    [Fact]
    public void Claude_log_with_only_invalid_timestamps_has_no_reading()
    {
        long tooLate = Ms(DateTimeOffset.MaxValue.AddHours(-5)) + 1;
        var log = Write("plan-usage-history.json", $$$"""
            {"samples":[
              {"t":{{{tooLate}}},"u":{"fh":20}},
              {"t":{{{Ms(DateTimeOffset.MinValue) - 1}}},"u":{"fh":40}},
              {"t":1e400,"u":{"fh":10}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(DateTimeOffset.UtcNow);
        Assert.Empty(s.Windows);
        Assert.Equal(SourceGap.DesktopLogUnreadable, s.Gap);
    }

    [Fact]
    public void Claude_log_accepts_the_last_safe_reset()
    {
        var last = DateTimeOffset.FromUnixTimeMilliseconds(Ms(DateTimeOffset.MaxValue));
        var now = last.AddHours(-5);
        var log = Write("plan-usage-history.json", $$$"""
            {"samples":[{"t":{{{Ms(now)}}},"u":{"fh":17}}]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        Assert.Equal(last, Assert.Single(s.Windows).ResetsAt);
    }

    [Fact]
    public void Claude_log_follows_the_signed_in_account()
    {
        var now = DateTimeOffset.UtcNow;
        var log = Write("plan-usage-history.json", $$$"""
            {"samples":[
              {"t":{{{Ms(now.AddMinutes(-30))}}},"org":"old","u":{"fh":80,"sd":50}},
              {"t":{{{Ms(now.AddMinutes(-5))}}},"org":"new","u":{"fh":10}}
            ]}
            """);
        var s = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now);
        Assert.Equal(10, s.Primary!.Percent);
        Assert.DoesNotContain(s.Windows, w => w.Label == "Weekly");
    }

    [Fact]
    public void Claude_at_the_limit_stops_reading_full_once_the_window_may_have_reset()
    {
        // 2026-10-16: the app logged 0 at the 09:00 reset and 100 at 13:59; the window reset at 14:00.
        var reset = new DateTimeOffset(2026, 10, 16, 9, 0, 0, TimeSpan.Zero);
        var full = new DateTimeOffset(2026, 10, 16, 13, 59, 21, TimeSpan.Zero);
        var log = Write("plan-usage-history.json", $$$"""
            {"version":2,"samples":[
              {"t":{{{Ms(reset)}}},"org":"a","u":{"fh":0}},
              {"t":{{{Ms(full)}}},"org":"a","u":{"fh":100}}
            ]}
            """);
        var before = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(full.AddSeconds(20)).Windows.Single();
        Assert.False(before.Lapsed);
        Assert.Equal(100, before.Percent);

        var after = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(reset.AddHours(5).AddMinutes(2)).Windows.Single();
        Assert.True(after.Lapsed);
        Assert.Equal(0, after.Percent);
        Assert.Equal("5-hour may have reset since the last reading", Display.LapsedText(after));
    }

    [Fact]
    public void Claude_window_that_must_have_reset_reads_zero()
    {
        var now = DateTimeOffset.UtcNow;
        var log = Write("plan-usage-history.json", $$$"""
            {"samples":[{"t":{{{Ms(now.AddHours(-6))}}},"org":"a","u":{"fh":55}}]}
            """);
        var w = new ClaudeSource(log, Path.Combine(_dir, "none.json")).Read(now).Windows.Single();
        Assert.True(w.Lapsed);
        Assert.Equal(0, w.Percent);
    }

    [Fact]
    public void Claude_status_line_feed_wins_when_newer_and_gives_exact_resets()
    {
        var now = DateTimeOffset.UtcNow;
        var log = Write("plan-usage-history.json", $$$"""
            {"samples":[{"t":{{{Ms(now.AddMinutes(-20))}}},"org":"a","u":{"fh":30}}]}
            """);
        var resets = now.AddHours(2).ToUnixTimeSeconds();
        var feed = Write("claude-statusline.json", $$$"""
            {"updated":{{{now.AddMinutes(-1).ToUnixTimeSeconds()}}},
             "five_hour":{"used_percentage":34.5,"resets_at":{{{resets}}}},
             "seven_day":{"used_percentage":61,"resets_at":{{{now.AddDays(3).ToUnixTimeSeconds()}}}}}
            """);
        var s = new ClaudeSource(log, feed).Read(now);
        Assert.Equal(ClaudeSource.FeedText, s.Source);
        var five = s.Windows.Single(w => w.Label == "5-hour");
        Assert.Equal(34.5, five.Percent);
        Assert.Equal(ResetKind.Exact, five.Kind);
        Assert.Equal(resets, five.ResetsAt!.Value.ToUnixTimeSeconds());
        Assert.Equal(61, s.Primary!.Percent);
    }

    [Fact]
    public void Claude_feed_follows_whichever_copy_Claude_Code_wrote_last()
    {
        // 2026-11-01: Claude Code in the Store app's Code tab had been saving the feed into the app's
        // private copy of AppData for two days, while Ringside read only its own folder and showed
        // the Claude app's usage log instead, with its guessed reset time.
        var now = DateTimeOffset.UtcNow;
        var mine = Write("Ringside/claude-statusline.json", Feed(now.AddDays(-2), 43));
        File.SetLastWriteTimeUtc(mine, now.UtcDateTime.AddDays(-2));
        var store = Write("Store/Ringside/claude-statusline.json", Feed(now.AddMinutes(-1), 27));
        File.SetLastWriteTimeUtc(store, now.UtcDateTime.AddMinutes(-1));

        var src = new ClaudeSource(Path.Combine(_dir, "none.json"), mine, store);
        var s = src.Read(now);
        Assert.Equal(ClaudeSource.FeedText, s.Source);
        Assert.Equal(27, s.Windows.Single(w => w.Label == "5-hour").Percent);
        Assert.Equal(64, s.Windows.Single(w => w.Label == "Weekly").Percent);

        // A later write to Ringside's own folder takes over again on the next poll.
        File.WriteAllText(mine, Feed(now, 31));
        File.SetLastWriteTimeUtc(mine, now.UtcDateTime);
        Assert.Equal(31, src.Read(now).Windows.Single(w => w.Label == "5-hour").Percent);

        static string Feed(DateTimeOffset at, double fiveHour) =>
            "{\"updated\":" + at.ToUnixTimeSeconds() +
            ",\"five_hour\":{\"used_percentage\":" + fiveHour + ",\"resets_at\":" + at.AddHours(3).ToUnixTimeSeconds() + "}" +
            ",\"seven_day\":{\"used_percentage\":64,\"resets_at\":" + at.AddDays(3).ToUnixTimeSeconds() + "}}";
    }

    [Fact]
    public void Store_app_copies_of_AppData_are_found_for_Claude_only()
    {
        var packages = Path.Combine(_dir, "Packages");
        Directory.CreateDirectory(Path.Combine(packages, "Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming"));
        Directory.CreateDirectory(Path.Combine(packages, "OpenAI.Codex_2p2nqsd0c76g0", "LocalCache", "Roaming"));

        var roaming = Assert.Single(Paths.ClaudeStoreRoaming(packages));
        Assert.Equal(Path.Combine(packages, "Claude_pzs8sxrjxfjjc", "LocalCache", "Roaming"), roaming);
        Assert.Empty(Paths.ClaudeStoreRoaming(Path.Combine(_dir, "missing")));
    }

    [Fact]
    public void A_stale_plugin_in_the_Store_app_copy_is_cleared_and_nothing_else()
    {
        // Claude Code refuses a plugin whose module resolves outside the folder it was told to load,
        // which is what a leftover copy in the Store app's private AppData makes it do.
        var roaming = Path.Combine(_dir, "Roaming");
        Write("Roaming/Ringside/claude-plugin/hooks/register.js", "// old");
        var feed = Write("Roaming/Ringside/claude-statusline.json", "{}");

        ClaudeCodeHook.ClearStoreCopies(new[] { roaming, Path.Combine(_dir, "missing") });

        Assert.False(Directory.Exists(Path.Combine(roaming, "Ringside", "claude-plugin")));
        Assert.True(File.Exists(feed));
    }

    [Fact]
    public void Codex_reads_the_newest_rate_limits_from_session_logs()
    {
        var now = DateTimeOffset.UtcNow;
        var resets = now.AddDays(2).ToUnixTimeSeconds();
        var root = Path.Combine(_dir, "sessions");
        Write(Path.Combine("sessions", "2026", "10", "14", "rollout-a.jsonl"),
            "{\"timestamp\":\"2026-10-14T10:00:00Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":null}}\n" +
            "{\"timestamp\":\"2026-10-14T10:05:00Z\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":" +
            "{\"primary\":{\"used_percent\":12.0,\"window_minutes\":300,\"resets_at\":" + now.AddHours(3).ToUnixTimeSeconds() + "}," +
            "\"secondary\":{\"used_percent\":47.0,\"window_minutes\":10080,\"resets_at\":" + resets + "}," +
            "\"credits\":{\"has_credits\":true,\"unlimited\":false,\"balance\":\"1234.5\"},\"plan_type\":\"pro\"}}}\n");

        var s = new CodexSource(root).Read(now);
        Assert.Equal("Pro", s.Plan);
        Assert.Equal(new[] { "5-hour", "Weekly" }, s.Windows.Select(w => w.Label));
        Assert.Equal(47, s.Primary!.Percent);
        Assert.Equal(resets, s.Primary.ResetsAt!.Value.ToUnixTimeSeconds());
        Assert.Contains("credits left", s.Note);
    }

    [Fact]
    public void Codex_picks_up_lines_appended_after_the_first_read()
    {
        var now = DateTimeOffset.UtcNow;
        var root = Path.Combine(_dir, "sessions");
        var log = Write(Path.Combine("sessions", "2026", "10", "15", "rollout-b.jsonl"),
            Line(20, now, now.AddDays(1)));
        var src = new CodexSource(root);
        Assert.Equal(20, src.Read(now).Primary!.Percent);

        File.AppendAllText(log, Line(35, now.AddSeconds(1), now.AddDays(1)));
        File.SetLastWriteTimeUtc(log, DateTime.UtcNow.AddSeconds(5));
        Assert.Equal(35, src.Read(now.AddSeconds(1)).Primary!.Percent);

        static string Line(double pct, DateTimeOffset at, DateTimeOffset reset) =>
            "{\"timestamp\":\"" + at.ToString("o") + "\",\"payload\":{\"rate_limits\":{\"primary\":" +
            "{\"used_percent\":" + pct + ",\"window_minutes\":10080,\"resets_at\":" + reset.ToUnixTimeSeconds() + "}}}}\n";
    }

    [Fact]
    public void Codex_follows_a_resumed_thread_whose_log_sits_in_an_older_day_folder()
    {
        // Codex appends a resumed thread to the log in the folder of the day the thread
        // started, so the log written last can sit behind many newer day folders.
        var now = DateTimeOffset.UtcNow;
        var root = Path.Combine(_dir, "sessions");
        for (int day = 10; day <= 21; day++)
        {
            var idle = Write(Path.Combine("sessions", "2026", "10", day.ToString("00"), $"rollout-idle-{day}.jsonl"),
                Line(10, now.AddDays(-3), now.AddDays(4)));
            File.SetLastWriteTimeUtc(idle, now.UtcDateTime.AddDays(-3).AddMinutes(day));
        }
        var resumed = Write(Path.Combine("sessions", "2026", "09", "26", "rollout-resumed.jsonl"),
            Line(63, now.AddMinutes(-2), now.AddDays(4)));
        File.SetLastWriteTimeUtc(resumed, now.UtcDateTime.AddMinutes(-2));

        var s = new CodexSource(root).Read(now);
        Assert.Equal(63, s.Primary!.Percent);
        Assert.Equal(now.AddMinutes(-2).ToUnixTimeSeconds(), s.AsOf!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public void Codex_cold_start_finds_a_fresh_record_behind_stale_file_timestamps()
    {
        var now = DateTimeOffset.UtcNow;
        var root = Path.Combine(_dir, "sessions");
        for (int i = 0; i < 12; i++)
        {
            var idle = Write(Path.Combine("sessions", $"rollout-idle-{i}.jsonl"),
                Line(10, now.AddHours(-2), now.AddDays(4)));
            File.SetLastWriteTimeUtc(idle, now.UtcDateTime.AddHours(-2).AddMinutes(i));
        }
        var live = Write(Path.Combine("sessions", "rollout-live.jsonl"),
            Line(63, now.AddMinutes(-1), now.AddDays(4)));
        File.SetLastWriteTimeUtc(live, now.UtcDateTime.AddDays(-1));

        var reading = new CodexSource(root).Read(now);
        Assert.Equal(63, reading.Primary!.Percent);
        Assert.Equal(now.AddMinutes(-1).ToUnixTimeSeconds(), reading.AsOf!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public void Codex_detects_appends_even_when_a_resumed_logs_write_time_stays_old()
    {
        var now = DateTimeOffset.UtcNow;
        var root = Path.Combine(_dir, "sessions");
        for (int i = 0; i < 20; i++)
        {
            var idle = Write(Path.Combine("sessions", $"rollout-idle-{i}.jsonl"),
                Line(10, now.AddMinutes(-4), now.AddDays(4)));
            File.SetLastWriteTimeUtc(idle, now.UtcDateTime.AddMinutes(-4).AddSeconds(i));
        }
        var live = Write(Path.Combine("sessions", "rollout-live.jsonl"),
            Line(30, now.AddHours(-3), now.AddDays(4)));
        var oldStamp = now.UtcDateTime.AddDays(-1);
        File.SetLastWriteTimeUtc(live, oldStamp);
        var source = new CodexSource(root);
        Assert.Equal(10, source.Read(now).Primary!.Percent);

        using var stream = File.Open(live, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        using var writer = new StreamWriter(stream);
        writer.Write(Line(73, now.AddSeconds(2), now.AddDays(4)));
        writer.Flush();
        File.SetLastWriteTimeUtc(live, oldStamp);

        var reading = source.Read(now.AddSeconds(3));
        Assert.Equal(73, reading.Primary!.Percent);
        Assert.Equal(now.AddSeconds(2).ToUnixTimeSeconds(), reading.AsOf!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public void Codex_finishes_the_bounded_search_when_an_older_reading_is_still_fresh()
    {
        var now = DateTimeOffset.UtcNow;
        for (int i = 0; i < 20; i++)
        {
            var seen = now.AddMinutes(-25).AddSeconds(i);
            var file = Write(Path.Combine("sessions", $"rollout-recent-{i}.jsonl"),
                Line(10, seen, now.AddDays(4)));
            File.SetLastWriteTimeUtc(file, seen.UtcDateTime);
        }
        var live = Write(Path.Combine("sessions", "rollout-live.jsonl"),
            Line(89, now.AddMinutes(-1), now.AddDays(4)));
        File.SetLastWriteTimeUtc(live, now.UtcDateTime.AddDays(-1));
        var source = new CodexSource(Path.Combine(_dir, "sessions"));
        Assert.Equal(10, source.Read(now).Primary!.Percent);
        var reading = source.Read(now.AddSeconds(1));
        Assert.Equal(89, reading.Primary!.Percent);
        Assert.Equal(now.AddMinutes(-1).ToUnixTimeSeconds(), reading.AsOf!.Value.ToUnixTimeSeconds());
    }

    [Fact]
    public void Codex_reads_an_open_append_even_when_listed_length_and_timestamp_stay_old()
    {
        var now = DateTimeOffset.UtcNow;
        var old = now.AddMinutes(-25);
        var path = Write(Path.Combine("sessions", "rollout-live.jsonl"), Line(10, old, now.AddDays(4)));
        File.SetLastWriteTimeUtc(path, old.UtcDateTime);
        var listed = new FileInfo(path);
        var listedLength = listed.Length;
        var listedStamp = listed.LastWriteTimeUtc;
        var source = new CodexSource(Path.GetDirectoryName(path));
        Assert.Equal(10, source.Read(now, collectSessions: false, listedLogs: new[] { listed }).Primary!.Percent);

        using var stream = File.Open(path, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
        using var writer = new StreamWriter(stream);
        writer.Write(Line(84, now.AddSeconds(1), now.AddDays(4)));
        writer.Flush();
        Assert.True(stream.Length > listedLength);
        Assert.Equal(listedLength, listed.Length);
        Assert.Equal(listedStamp, listed.LastWriteTimeUtc);

        var reading = source.Read(now.AddSeconds(2), collectSessions: false, listedLogs: new[] { listed });
        Assert.Equal(84, reading.Primary!.Percent);
    }

    [Fact]
    public void Codex_fallback_keeps_progress_when_a_log_moves_to_the_active_set()
    {
        var now = DateTimeOffset.UtcNow;
        var paths = new string[29];
        for (int i = 0; i < paths.Length; i++)
        {
            var stamp = now.AddMinutes(-25).AddSeconds(-i);
            paths[i] = Write(Path.Combine("sessions", $"rollout-{i:00}.jsonl"),
                i == 16 ? Line(87, now.AddMinutes(-1), now.AddDays(4)) : Line(10, stamp, now.AddDays(4)));
            File.SetLastWriteTimeUtc(paths[i], stamp.UtcDateTime);
        }
        var source = new CodexSource(Path.Combine(_dir, "sessions"));
        Assert.Equal(10, source.Read(now).Primary!.Percent);

        var originalStamp = File.GetLastWriteTimeUtc(paths[4]);
        File.AppendAllText(paths[4], Line(10, now.AddMinutes(-2), now.AddDays(4)));
        File.SetLastWriteTimeUtc(paths[4], originalStamp);
        Assert.Equal(87, source.Read(now.AddSeconds(1)).Primary!.Percent);
    }

    [Fact]
    public void Codex_reads_a_new_log_even_when_four_known_logs_grow_between_polls()
    {
        var now = DateTimeOffset.UtcNow;
        var known = new string[4];
        for (int i = 0; i < known.Length; i++)
        {
            var file = Write(Path.Combine("sessions", $"rollout-known-{i}.jsonl"),
                Line(10, now.AddMinutes(-10), now.AddDays(4)));
            File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddMinutes(-10));
            known[i] = file;
        }
        var source = new CodexSource(Path.Combine(_dir, "sessions"));
        Assert.Equal(10, source.Read(now).Primary!.Percent);

        foreach (var file in known)
        {
            File.AppendAllText(file, Line(34, now.AddSeconds(1), now.AddDays(4)));
            File.SetLastWriteTimeUtc(file, now.UtcDateTime.AddMinutes(-10));
        }
        var latest = Write(Path.Combine("sessions", "rollout-new.jsonl"),
            Line(91, now.AddSeconds(2), now.AddDays(4)));
        File.SetLastWriteTimeUtc(latest, now.UtcDateTime.AddSeconds(2));
        Assert.Equal(91, source.Read(now.AddSeconds(3)).Primary!.Percent);
    }

    [Fact]
    public void Codex_can_read_case_distinct_log_paths_when_the_filesystem_supports_them()
    {
        var now = DateTimeOffset.UtcNow;
        var lower = Write(Path.Combine("sessions", "rollout-a.jsonl"),
            Line(10, now.AddMinutes(-5), now.AddDays(4)));
        var upper = Path.Combine(Path.GetDirectoryName(lower)!, "rollout-A.jsonl");
        if (File.Exists(upper)) return;
        Write(Path.Combine("sessions", "rollout-A.jsonl"), Line(92, now, now.AddDays(4)));
        Assert.Equal(92, new CodexSource(Path.GetDirectoryName(lower)).Read(now).Primary!.Percent);
    }

    [Fact]
    public void Codex_leaves_compressed_logs_alone()
    {
        // Codex compresses logs untouched for a week to .jsonl.zst; they are not text and
        // must never be read as a log, even when they are the newest file.
        var now = DateTimeOffset.UtcNow;
        var root = Path.Combine(_dir, "sessions");
        var plain = Write(Path.Combine("sessions", "2026", "10", "21", "rollout-live.jsonl"),
            Line(41, now.AddMinutes(-5), now.AddDays(4)));
        File.SetLastWriteTimeUtc(plain, now.UtcDateTime.AddMinutes(-5));
        var packed = Path.Combine(root, "2026", "10", "22", "rollout-old.jsonl.zst");
        Directory.CreateDirectory(Path.GetDirectoryName(packed)!);
        File.WriteAllBytes(packed, new byte[] { 0x28, 0xB5, 0x2F, 0xFD, 0x00, 0x22, 0x72, 0x61 });

        Assert.Equal(41, new CodexSource(root).Read(now).Primary!.Percent);
    }

    static string Line(double pct, DateTimeOffset at, DateTimeOffset reset) =>
        "{\"timestamp\":\"" + at.ToString("o") + "\",\"type\":\"event_msg\",\"payload\":{\"type\":\"token_count\",\"rate_limits\":" +
        "{\"limit_id\":\"codex\",\"primary\":{\"used_percent\":" + pct.ToString(System.Globalization.CultureInfo.InvariantCulture) +
        ",\"window_minutes\":10080,\"resets_at\":" + reset.ToUnixTimeSeconds() + "},\"secondary\":null}}}\n";

    [Theory]
    [InlineData("\"resets_at\":1e400")]
    [InlineData("\"resets_in_seconds\":1e400")]
    [InlineData("\"resets_in_seconds\":-1")]
    [InlineData("\"resets_at\":999999999999")]
    public void Codex_drops_bad_reset_only_and_keeps_the_sibling(string reset)
    {
        var now = DateTimeOffset.UtcNow;
        var json = $$$$"""
            {"timestamp":"{{{{now:o}}}}","payload":{"rate_limits":{
              "primary":{"used_percent":22,"window_minutes":300,{{{{reset}}}}},
              "secondary":{"used_percent":63,"window_minutes":10080}
            }}}
            """ + "\n";
        Write("usage.jsonl", json.ReplaceLineEndings("") + "\n");
        var s = new CodexSource(_dir).Read(now);
        Assert.Equal(63, s.Windows.Single(w => w.Label == "Weekly").Percent);
        Assert.Null(s.Windows.Single(w => w.Label == "5-hour").ResetsAt);
    }

    [Theory]
    [InlineData("-5", "300")]
    [InlineData("101", "300")]
    [InlineData("1e400", "300")]
    [InlineData("45", "1e400")]
    [InlineData("45", "0")]
    [InlineData("45", "-45")]
    [InlineData("45", "300.5")]
    public void Codex_drops_invalid_windows_and_keeps_good_siblings(string used, string minutes)
    {
        var now = DateTimeOffset.UtcNow;
        var json = $$$$"""
            {"timestamp":"{{{{now:o}}}}","payload":{"rate_limits":{
              "primary":{"used_percent":{{{{used}}}},"window_minutes":{{{{minutes}}}}},
              "secondary":{"used_percent":63,"window_minutes":10080}
            }}}
            """ + "\n";
        Write("usage.jsonl", json.ReplaceLineEndings("") + "\n");
        var s = new CodexSource(_dir).Read(now);
        Assert.Equal("Weekly", Assert.Single(s.Windows).Label);
    }

    [Fact]
    public void Codex_without_logs_waits_politely()
    {
        var s = new CodexSource(Path.Combine(_dir, "missing")).Read(DateTimeOffset.UtcNow);
        Assert.Null(s.Primary);
        Assert.Equal("Waiting for a Codex reply", s.Note);
    }

    [Fact]
    public void Codex_reports_unreadable_logs_and_retries_without_discarding_a_reading()
    {
        var now = DateTimeOffset.UtcNow;
        var path = Write(Path.Combine("sessions", "rollout.jsonl"), Line(41, now, now.AddHours(2)));
        var source = new CodexSource(Path.GetDirectoryName(path));

        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var failed = source.Read(now);
            Assert.Empty(failed.Windows);
            Assert.Equal(SourceGap.ProviderReadFailed, failed.Gap);
        }

        var recovered = source.Read(now.AddSeconds(1));
        Assert.Equal(41, recovered.Primary!.Percent);
        Assert.Equal(SourceGap.None, recovered.Gap);

        using (File.Open(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
        {
            var prior = source.Read(now.AddSeconds(2));
            Assert.Equal(recovered.AsOf, prior.AsOf);
            Assert.Equal(recovered.Primary, prior.Primary);
        }
    }

    [Fact]
    public void Codex_waits_when_a_listed_log_rotates_away()
    {
        var now = DateTimeOffset.UtcNow;
        var path = Write(Path.Combine("sessions", "rollout.jsonl"), Line(41, now, now.AddHours(2)));
        var listed = new FileInfo(path);
        _ = listed.Length;
        File.Move(path, path + ".zst");

        var source = new CodexSource(Path.GetDirectoryName(path));
        var reading = source.Read(now, collectSessions: false, listedLogs: new[] { listed });
        Assert.Empty(reading.Windows);
        Assert.Equal(SourceGap.None, reading.Gap);
        Assert.Equal("Waiting for a Codex reply", reading.Note);
    }

    [Theory]
    [InlineData(300, "5-hour")]
    [InlineData(10080, "Weekly")]
    [InlineData(1440, "Daily")]
    [InlineData(120, "2-hour")]
    public void Codex_window_labels(int minutes, string label) => Assert.Equal(label, CodexSource.Label(minutes));

    [Fact]
    public void Alerts_fire_once_when_crossing_a_threshold()
    {
        var alerts = new Alerts();
        var settings = new Settings();
        var history = new UsageHistory();
        var now = DateTimeOffset.UtcNow;
        Snapshot At(double pct) => new("Claude", null,
            new[] { new LimitWindow("5-hour", pct, now.AddHours(1), ResetKind.Exact, false) }, now, null, null, "");

        Assert.Empty(alerts.Evaluate(At(70), settings, history, now));            // baseline
        Assert.Single(alerts.Evaluate(At(80), settings, history, now));           // crossed 75
        Assert.Empty(alerts.Evaluate(At(85), settings, history, now));
        Assert.Single(alerts.Evaluate(At(91), settings, history, now));           // crossed 90
        var reset = alerts.Evaluate(At(3), settings, history, now).Single();      // window reset
        Assert.Contains("reset", reset.Title);
    }
}
