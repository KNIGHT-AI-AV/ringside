using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class SharedFreshnessTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 29, 18, 0, 0, TimeSpan.Zero);

    [Fact]
    public void An_hour_old_codex_window_is_stale_in_tray_alerts_and_mcp()
    {
        var quota = new LimitWindow("Weekly", 90, Now.AddDays(1), ResetKind.Exact, false);
        var codex = new Snapshot("Codex", null, [quota], Now.AddHours(-1), null, null, "");
        var claude = Snapshot.Empty("Claude", "Waiting", "");
        var view = new Reading(claude, codex, Now, new System.Collections.Generic.Dictionary<string, DateTimeOffset?>());
        Assert.Null(codex.PickUsable(FocusWindow.Weekly, Now));
        Assert.Contains("Stale reading", TrayArt.Tooltip(view, new Settings()));
        Assert.DoesNotContain("90%", TrayArt.Tooltip(view, new Settings()));
        Assert.Empty(new Alerts().Evaluate(codex, new Settings(), new UsageHistory(), Now));
        var sample = AssistantCache.Capture(Now, claude, codex, null);
        var mcp = JsonSerializer.SerializeToElement(AssistantCache.GetUsage(Now,
            () => new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(sample, AssistantCache.Json))), AssistantCache.Json);
        Assert.Equal("stale", mcp.GetProperty("providers")[1].GetProperty("status").GetString());
        Assert.False(mcp.GetProperty("providers")[1].TryGetProperty("windows", out _));
    }

    [Fact]
    public void Age_and_elapsed_reset_are_per_window_and_zero_and_hundred_are_valid()
    {
        var fresh = new Observation(Now.AddMinutes(-2), TimeSpan.FromMinutes(35),
            ReadingSource.ClaudeDesktop, ObservationBasis.ProviderRecord);
        var zero = new LimitWindow("5-hour", 0, Now.AddHours(1), ResetKind.Estimate, false) { Observed = fresh };
        var other = new LimitWindow("Weekly", 100, Now.AddHours(1), ResetKind.Exact, false)
        { Observed = fresh with { At = Now.AddHours(-1), Source = ReadingSource.ClaudeCode } };
        var snapshot = new Snapshot("Claude", null, [zero, other], Now, null, null, "");
        Assert.Same(zero, snapshot.PickUsable(FocusWindow.Weekly, Now));
        Assert.Equal(WindowState.Fresh, snapshot.State(other with { Observed = fresh }, Now));
        Assert.Equal(WindowState.ResetElapsed, snapshot.State(zero with { ResetsAt = Now }, Now));
        Assert.Equal(WindowState.Unavailable, snapshot.State(zero with { Observed = fresh with { At = Now.AddSeconds(1) } }, Now));
        var sample = AssistantCache.Capture(Now, snapshot, null, null);
        var mcp = JsonSerializer.SerializeToElement(AssistantCache.GetUsage(Now,
            () => new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(sample, AssistantCache.Json))), AssistantCache.Json);
        var windows = mcp.GetProperty("providers")[0].GetProperty("windows");
        Assert.Equal(0, windows[0].GetProperty("used_percent").GetDouble());
        Assert.Equal("claude_desktop", windows[0].GetProperty("source").GetString());
        Assert.Equal("stale", windows[1].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, windows[1].GetProperty("used_percent").ValueKind);
    }

    [Fact]
    public void An_older_code_weekly_window_is_not_attributed_to_the_desktop_reading()
    {
        var dir = Directory.CreateTempSubdirectory("ringside-freshness-");
        try
        {
            var log = Path.Combine(dir.FullName, "desktop.json");
            var feed = Path.Combine(dir.FullName, "feed.json");
            File.WriteAllText(log, $$$"""{"samples":[{"t":{{{Now.ToUnixTimeMilliseconds()}}},"org":"fixture","u":{"fh":20}}]}""");
            File.WriteAllText(feed, $$$"""{"updated":{{{Now.AddMinutes(-5).ToUnixTimeSeconds()}}},"seven_day":{"used_percentage":98}}""");
            var reading = new ClaudeSource(log, feed).Read(Now);
            Assert.Equal(ReadingSource.ClaudeDesktop, reading.Origin);
            Assert.Equal("5-hour", Assert.Single(reading.Windows).Label);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void Status_line_redraw_and_partial_change_do_not_refresh_another_window()
    {
        var dir = Directory.CreateTempSubdirectory("ringside-statusline-");
        try
        {
            const string first = """
                {"rate_limits":{"five_hour":{"used_percentage":30},"seven_day":{"used_percentage":25}}}
                """;
            const string changed = """
                {"rate_limits":{"five_hour":{"used_percentage":32},"seven_day":{"used_percentage":25}}}
                """;
            var old = StatusLineBridge.Save(first, Now, dir.FullName)!;
            var later = StatusLineBridge.Save(first, Now.AddMinutes(59), dir.FullName)!;
            Assert.Equal(old["updated"]!.GetValue<long>(), later["updated"]!.GetValue<long>());
            var newer = StatusLineBridge.Save(changed, Now.AddHours(1), dir.FullName)!;
            Assert.Equal(Now.ToUnixTimeSeconds(), newer["seven_day"]!["observed_at"]!.GetValue<long>());
            var reading = new ClaudeSource(Path.Combine(dir.FullName, "missing"),
                Path.Combine(dir.FullName, "claude-statusline.json")).Read(Now.AddHours(1));
            Assert.Equal(WindowState.Fresh, reading.State(reading.Windows.Single(w => w.Label == "5-hour"), Now.AddHours(1)));
            Assert.Equal(WindowState.Stale, reading.State(reading.Windows.Single(w => w.Label == "Weekly"), Now.AddHours(1)));
        }
        finally { dir.Delete(recursive: true); }
    }
}
