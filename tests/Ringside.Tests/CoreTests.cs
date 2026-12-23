using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text.Json.Nodes;
using Xunit;

namespace Ringside.Tests;

public sealed class CoreTests
{
    static readonly DateTimeOffset Now = new(2026, 10, 15, 18, 0, 0, TimeSpan.Zero);

    static LimitWindow Window(double used, double resetHours = 2) =>
        new("5-hour", used, Now.AddHours(resetHours), ResetKind.Exact, false);

    [Theory]
    [InlineData(6, FillMode.Used, 6, "6% used")]
    [InlineData(6, FillMode.Left, 94, "94% left")]
    [InlineData(100, FillMode.Left, 0, "0% left")]
    [InlineData(120, FillMode.Used, 100, "100% used")]
    public void Used_fills_up_and_left_drains(double used, FillMode fill, double shown, string amount)
    {
        Assert.Equal(shown, Display.Shown(used, fill));
        Assert.Equal(amount, Display.Amount(used, fill));
    }

    [Fact]
    public void Thresholds_read_in_the_words_of_the_mode()
    {
        Assert.Equal("75% used", Display.Threshold(75, FillMode.Used));
        Assert.Equal("25% left", Display.Threshold(75, FillMode.Left));
    }

    [Fact]
    public void Levels_follow_the_custom_thresholds()
    {
        var s = new Settings { WarnAt = 60, AlertAt = 80 };
        Assert.Equal(Level.Ok, Display.LevelOf(59, s));
        Assert.Equal(Level.Warn, Display.LevelOf(60, s));
        Assert.Equal(Level.Alert, Display.LevelOf(80, s));
    }

    [Fact]
    public void Reset_text_as_countdown_or_clock()
    {
        var w = Window(10, 2.5);
        string clock = Fmt.Clock(Now.AddHours(2.5));
        Assert.Equal($"resets in 2h 30m ({clock})", Fmt.Reset(w, Now, ResetStyle.Countdown));
        Assert.Equal($"resets at {clock} (in 2h 30m)", Fmt.Reset(w, Now, ResetStyle.Clock));
    }

    [Fact]
    public void Reset_text_always_carries_both_the_countdown_and_the_clock()
    {
        var at = Now.AddMinutes(48);
        string clock = Fmt.Clock(at);
        Assert.Equal($"resets in ~48m (~{clock})", Fmt.Reset(new("5-hour", 10, at, ResetKind.Estimate, false), Now));
        Assert.Equal($"resets by {clock} (within 48m)", Fmt.Reset(new("5-hour", 10, at, ResetKind.UpperBound, false), Now));
        Assert.EndsWith("(in 1d 3h)", Fmt.Reset(Window(10, 27), Now));
        Assert.Equal($"5-hour: 90% used, resets in 2h 0m ({Fmt.Clock(Now.AddHours(2))})", Display.Line(Window(90), Now, new Settings()));
    }

    [Fact]
    public void Old_readings_say_which_day()
    {
        // "Yesterday" is the user's own calendar day, so build the clock in this machine's time zone.
        var now = new DateTimeOffset(new DateTime(2026, 10, 15, 17, 30, 0, DateTimeKind.Local));
        Assert.StartsWith("as of yesterday ", Fmt.AsOf(now.AddHours(-20), now));
        Assert.DoesNotContain("yesterday", Fmt.AsOf(now.AddHours(-2), now));
    }

    [Fact]
    public void Settings_from_1x_turn_compact_into_the_pill_view()
    {
        var s = Settings.Parse("""{"OnboardingDone":true,"Compact":true,"Scale":5,"ShowClaude":false,"ShowCodex":false}""");
        Assert.Equal(ViewKind.Pill, s.View);
        Assert.Null(s.Compact);
        Assert.Equal(1.6, s.Scale);
        Assert.True(s.ShowClaude && s.ShowCodex);
        Assert.DoesNotContain("Compact", s.ToJson());
    }

    [Fact]
    public void Settings_keep_enums_as_words_and_sane_thresholds()
    {
        var s = Settings.Parse("""{"Fill":"Left","View":"Orb","WarnAt":95,"AlertAt":50,"ClaudeColor":"nope"}""");
        Assert.Equal(FillMode.Left, s.Fill);
        Assert.Equal(ViewKind.Orb, s.View);
        Assert.True(s.AlertAt > s.WarnAt);
        Assert.Equal(Palette.ClaudeDefault, s.ClaudeColor);
        Assert.Contains("\"Fill\": \"Left\"", s.ToJson());
    }

    [Fact]
    public void Settings_know_when_they_came_from_1x()
    {
        Assert.True(Settings.Parse("""{"OnboardingDone":true}""").UpgradedFromV1);
        Assert.False(Settings.Parse("""{"OnboardingDone":true,"Version":2}""").UpgradedFromV1);
        Assert.False(Settings.Parse("""{"OnboardingDone":false}""").UpgradedFromV1);
    }

    [Fact]
    public void Split_needs_both_meters()
    {
        var s = Settings.Parse("""{"Split":true,"ShowCodex":false}""");
        Assert.False(s.Split);
    }

    [Fact]
    public void Palette_parses_and_shades()
    {
        Assert.True(Palette.TryParse("#8b7cf6", out var c));
        Assert.Equal("#8B7CF6", c.Hex);
        Assert.True(Palette.TryParse("fff", out var w));
        Assert.Equal("#FFFFFF", w.Hex);
        Assert.False(Palette.TryParse("#12345", out _));
        var (from, to) = Palette.Gradient(c);
        Assert.True(from.Luminance > c.Luminance && to.Luminance < c.Luminance);
        // The 1.x tints stay exact for the default colors.
        Assert.Equal("#F4A688", Palette.Gradient(Palette.Parse(Palette.ClaudeDefault, "")).From.Hex);
    }

    [Fact]
    public void Gauge_color_turns_amber_and_red_unless_turned_off()
    {
        var s = new Settings { CodexColor = "#4EA8F5" };
        Assert.Equal("#4EA8F5", Palette.Solid("Codex", 10, s).Hex);
        Assert.Equal(Palette.Amber, Palette.Solid("Codex", 80, s));
        Assert.Equal(Palette.Red, Palette.Solid("Codex", 95, s));
        s.LevelColors = false;
        Assert.Equal("#4EA8F5", Palette.Solid("Codex", 95, s).Hex);
        s.Colors = ColorMode.TrafficLight;
        Assert.Equal(Palette.Green, Palette.Solid("Codex", 10, s));
    }

    [Fact]
    public void Forecast_projects_a_steady_climb_before_the_reset()
    {
        // 30 % to 60 % in 40 minutes: 0.75 % a minute, so 100 % about 53 minutes later.
        var pts = new List<(DateTimeOffset, double)>
        {
            (Now.AddMinutes(-40), 30), (Now.AddMinutes(-20), 45), (Now, 60),
        };
        var eta = UsageHistory.Project(pts, Window(60, 3), Now);
        Assert.NotNull(eta);
        Assert.InRange((eta!.Value - Now).TotalMinutes, 50, 56);
        Assert.Contains("full by", Display.Forecast(eta, Now, FillMode.Used));
        Assert.Contains("empty by", Display.Forecast(eta, Now, FillMode.Left));
    }

    [Fact]
    public void Forecast_stays_quiet_when_the_reset_comes_first_or_usage_is_flat()
    {
        var climb = new List<(DateTimeOffset, double)> { (Now.AddMinutes(-40), 30), (Now, 60) };
        Assert.Null(UsageHistory.Project(climb, Window(60, 0.5), Now));        // resets in 30 min
        var flat = new List<(DateTimeOffset, double)> { (Now.AddMinutes(-40), 30), (Now, 30.2) };
        Assert.Null(UsageHistory.Project(flat, Window(30.2), Now));
        var tooShort = new List<(DateTimeOffset, double)> { (Now.AddMinutes(-3), 30), (Now, 40) };
        Assert.Null(UsageHistory.Project(tooShort, Window(40), Now));
    }

    [Fact]
    public void History_forgets_the_old_climb_after_a_reset()
    {
        var h = new UsageHistory();
        Snapshot At(DateTimeOffset t, double used) =>
            new("Codex", null, new[] { new LimitWindow("5-hour", used, Now.AddHours(4), ResetKind.Exact, false) }, t, null, null, "");
        h.Record(At(Now.AddMinutes(-50), 40), Now);
        h.Record(At(Now.AddMinutes(-30), 70), Now);
        h.Record(At(Now.AddMinutes(-10), 2), Now);   // reset
        h.Record(At(Now, 3), Now);
        var current = new Snapshot("Codex", null, [new LimitWindow("5-hour", 3, Now.AddHours(4), ResetKind.Exact, false)],
            Now, null, null, "");
        Assert.Null(h.RunsOutAt(current, current.Windows[0], Now));
    }

    [Fact]
    public void Alerts_speak_in_left_mode()
    {
        var alerts = new Alerts();
        var s = new Settings { Fill = FillMode.Left };
        var h = new UsageHistory();
        Snapshot At(double pct) => new("Claude", null, new[] { Window(pct) }, Now, null, null, "");
        Assert.Empty(alerts.Evaluate(At(70), s, h, Now));
        var a = alerts.Evaluate(At(92), s, h, Now).Single();
        Assert.Equal("Claude 5-hour: 8% left", a.Title);
    }

    [Fact]
    public void Bridge_and_app_agree_on_the_data_folder() =>
        Assert.Equal(Paths.Data, StatusLineBridge.DataDir);

    [Fact]
    public void Bridge_summary_says_used_or_left()
    {
        var limits = JsonNode.Parse("""{"five_hour":{"used_percentage":42},"seven_day":{"used_percentage":10}}""")!.AsObject();
        Assert.Equal("5h 42% | 7d 10%", StatusLineBridge.Summary(limits, left: false));
        Assert.Equal("5h 58% left | 7d 90% left", StatusLineBridge.Summary(limits, left: true));
    }

    [Theory]
    [InlineData("\"C:/Users/a/AppData/Local/Ringside/current/ringside-statusline.exe\"", true)]
    [InlineData("\"/Applications/Ringside.app/Contents/MacOS/Ringside\" --statusline", true)]
    [InlineData("bash ~/.claude/statusline.sh", false)]
    public void Hook_recognizes_its_own_status_line(string command, bool ours) =>
        Assert.Equal(ours, ClaudeCodeHook.IsOurs(new JsonObject { ["type"] = "command", ["command"] = command }));

    [Fact]
    public void Plugin_dirs_keep_everyone_elses_entries()
    {
        Assert.Equal(@"C:\other;C:\Ringside", ClaudeCodeHook.AddDir(@"C:\other", @"C:\Ringside", ';'));
        Assert.Equal(@"C:\other;C:\Ringside", ClaudeCodeHook.AddDir(@"C:\other;C:\Ringside", @"c:\ringside", ';'));
        Assert.Equal("/home/a/.config/Ringside/claude-plugin", ClaudeCodeHook.AddDir(null, "/home/a/.config/Ringside/claude-plugin", ':'));
        Assert.Equal(@"C:\other", ClaudeCodeHook.RemoveDir(@"C:\other;C:\Ringside", @"C:\Ringside", ';'));
        Assert.Null(ClaudeCodeHook.RemoveDir("/r", "/r", ':'));
    }

    [Fact]
    public void A_status_line_link_from_1x_gains_the_plugin_once()
    {
        var source = Directory.CreateTempSubdirectory().FullName;
        ClaudeCodeHook.PluginSource = source;
        // A plugin-dirs value in the runner's own environment (any run inside Claude Code) is kept
        // on purpose, so start this test from none and put the runner's back afterwards.
        var inherited = Environment.GetEnvironmentVariable("CLAUDE_CODE_PLUGIN_DIRS");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_PLUGIN_DIRS", null);
        try
        {
            var linked = JsonNode.Parse("""{"statusLine":{"type":"command","command":"'C:/x/ringside-statusline.exe'"}}""")!.AsObject();
            Assert.True(ClaudeCodeHook.Refresh(linked));
            Assert.EndsWith("claude-plugin", linked["env"]!["CLAUDE_CODE_PLUGIN_DIRS"]!.GetValue<string>());
            Assert.False(ClaudeCodeHook.Refresh(linked));

            // Someone who never linked Claude Code is left alone.
            var mine = JsonNode.Parse("""{"statusLine":{"type":"command","command":"bash ~/.claude/statusline.sh"}}""")!.AsObject();
            Assert.False(ClaudeCodeHook.Refresh(mine));
            Assert.Null(mine["env"]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CLAUDE_CODE_PLUGIN_DIRS", inherited);
            ClaudeCodeHook.PluginSource = null;
            Directory.Delete(source);
        }
    }

    [Fact]
    public void Plugin_dirs_from_the_users_environment_are_kept_when_linking()
    {
        var source = Directory.CreateTempSubdirectory().FullName;
        ClaudeCodeHook.PluginSource = source;
        var inherited = Environment.GetEnvironmentVariable("CLAUDE_CODE_PLUGIN_DIRS");
        var theirs = Path.Combine(source, "their-plugin");
        Environment.SetEnvironmentVariable("CLAUDE_CODE_PLUGIN_DIRS", theirs);
        try
        {
            var linked = JsonNode.Parse("""{"statusLine":{"type":"command","command":"'C:/x/ringside-statusline.exe'"}}""")!.AsObject();
            Assert.True(ClaudeCodeHook.Refresh(linked));
            var dirs = linked["env"]!["CLAUDE_CODE_PLUGIN_DIRS"]!.GetValue<string>().Split(Path.PathSeparator);
            Assert.Equal(2, dirs.Length);
            Assert.Equal(theirs, dirs[0]);
            Assert.EndsWith("claude-plugin", dirs[1]);
        }
        finally
        {
            Environment.SetEnvironmentVariable("CLAUDE_CODE_PLUGIN_DIRS", inherited);
            ClaudeCodeHook.PluginSource = null;
            Directory.Delete(source);
        }
    }

    [Fact]
    public void The_Store_status_line_hands_back_to_the_previous_one_once_Ringside_is_gone()
    {
        const string alias = @"C:\Users\a b\AppData\Local\Microsoft\WindowsApps\ringside-statusline-store.exe";
        const string ours = "'C:/Users/a b/AppData/Local/Microsoft/WindowsApps/ringside-statusline-store.exe'";
        Assert.Equal($"if [ -e {ours} ]; then {ours}; fi", ClaudeCodeHook.StoreCommand(alias, null));
        Assert.Equal($"if [ -e {ours} ]; then {ours}; else eval 'echo '\\''hi there'\\'' # mine'; fi",
            ClaudeCodeHook.StoreCommand(alias, new JsonObject { ["type"] = "command", ["command"] = "echo 'hi there' # mine" }));
        Assert.Equal($"if [ -e {ours} ]; then {ours}; else powershell.exe -NoProfile -NonInteractive -Command 'Get-Date'; fi",
            ClaudeCodeHook.StoreCommand(alias, new JsonObject { ["command"] = "Get-Date", ["shell"] = "powershell" }));
        // Never hand back to an older Ringside link, and still know the result as Ringside's own.
        Assert.DoesNotContain("else", ClaudeCodeHook.StoreCommand(alias, new JsonObject { ["command"] = "'C:/old/ringside-statusline.exe'" }));
        Assert.True(ClaudeCodeHook.IsOurs(new JsonObject { ["command"] = ClaudeCodeHook.StoreCommand(alias, new JsonObject { ["command"] = "echo hi" }) }));
    }

    [Fact]
    public void The_previous_status_line_can_be_read_back_from_the_Store_one()
    {
        const string alias = "C:/a b/ringside-statusline-store.exe";
        foreach (var command in new[] { "echo hi", "printf '%s' \"it's $HOME\"; fi", "a ''b'' }" })
            foreach (var shell in new[] { null, "powershell" })
                foreach (bool powershell in new[] { false, true })
                {
                    var mine = new JsonObject { ["type"] = "command", ["command"] = command };
                    if (shell is not null) mine["shell"] = shell;
                    var line = new JsonObject { ["command"] = ClaudeCodeHook.StoreCommand(alias, mine, powershell) };
                    var kept = ClaudeCodeHook.KeptInStoreLine(line)!;
                    Assert.Equal(command, (string?)kept["command"]);
                    Assert.Equal(shell ?? (powershell ? "powershell" : null), (string?)kept["shell"]);
                }
        Assert.Null(ClaudeCodeHook.KeptInStoreLine(new JsonObject { ["command"] = ClaudeCodeHook.StoreCommand(alias, null) }));
        Assert.Null(ClaudeCodeHook.KeptInStoreLine(new JsonObject { ["command"] = "echo hi" }));
    }

    [Fact]
    public void Without_Git_Bash_the_status_lines_are_PowerShell()
    {
        Assert.Equal("& 'C:/x y/it''s/ringside-statusline.exe'", ClaudeCodeHook.Command(@"C:\x y\it's\ringside-statusline.exe", isApp: false, powershell: true));
        if (!OperatingSystem.IsWindows()) return;
        string Run(string exe, string mine)
        {
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { RedirectStandardInput = true, RedirectStandardOutput = true, UseShellExecute = false, CreateNoWindow = true };
            foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-Command", ClaudeCodeHook.StoreCommand(exe, new JsonObject { ["command"] = mine }, powershell: true) }) start.ArgumentList.Add(a);
            using var p = System.Diagnostics.Process.Start(start)!;
            p.StandardInput.Write("{\"five\":1}");
            p.StandardInput.Close();
            return p.StandardOutput.ReadToEnd().Trim();
        }
        Assert.Equal("it's mine", Run(@"C:\gone\ringside-statusline-store.exe", "Write-Output 'it''s mine'"));
        // An app that is there runs, and gets Claude Code's input.
        Assert.Equal("{\"five\":1}", Run(Path.Combine(Environment.SystemDirectory, "more.com"), "Write-Output no"));
    }

    [Fact]
    public void Each_edition_leaves_the_others_link_alone()
    {
        char separator = OperatingSystem.IsWindows() ? ';' : ':';
        var direct = Path.Combine(Paths.Data, "claude-plugin");
        ClaudeCodeHook.PluginSource = AppContext.BaseDirectory;
        try
        {
            JsonObject Linked(string exe, string dirs) => new()
            {
                ["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = $"'{exe}'" },
                ["env"] = new JsonObject { ["CLAUDE_CODE_PLUGIN_DIRS"] = dirs },
            };
            // The Store edition meets a direct link, also when its own plugin is listed.
            ClaudeCodeHook.StoreData = Path.Combine(Path.GetTempPath(), "store-ringside");
            var both = direct + separator + Path.Combine(ClaudeCodeHook.StoreData, "claude-plugin");
            foreach (var dirs in new[] { direct, both })
            {
                var root = Linked("C:/a/ringside-statusline.exe", dirs);
                string before = root.ToJsonString();
                Assert.False(ClaudeCodeHook.Refresh(root));
                Assert.Equal(before, root.ToJsonString());
            }
            // The direct edition meets a Store link.
            ClaudeCodeHook.StoreData = null;
            var store = Linked("C:/a/ringside-statusline-store.exe", "/mine");
            Assert.False(ClaudeCodeHook.Refresh(store));
        }
        finally { ClaudeCodeHook.StoreData = null; ClaudeCodeHook.PluginSource = null; }
    }

    [Fact]
    public void The_Store_plugin_saves_where_the_Store_edition_reads()
    {
        string root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "claude-plugin", "hooks"))) root = Path.GetDirectoryName(root)!;
        var script = File.ReadAllText(Path.Combine(root, "claude-plugin", "hooks", "register.js"));
        Assert.Contains("const storeFeed = null", script);
        var filled = ClaudeCodeHook.WithStoreFeed(script, @"C:\Users\a\Packages\X\claude-statusline.json");
        Assert.Contains("""const storeFeed = "C:\\Users\\a\\Packages\\X\\claude-statusline.json" """.TrimEnd(), filled);
        Assert.DoesNotContain("storeFeed = null", filled);
    }

    [Fact]
    public void The_Store_edition_replaces_the_plugin_folder_nobody_else_could_see()
    {
        var hidden = Path.Combine(Paths.Data, "claude-plugin");
        ClaudeCodeHook.PluginSource = AppContext.BaseDirectory;
        ClaudeCodeHook.StoreData = Path.Combine(Path.GetTempPath(), "Packages", "Ringside", "LocalCache", "Roaming", "Ringside");
        char separator = OperatingSystem.IsWindows() ? ';' : ':';
        try
        {
            var root = new JsonObject
            {
                ["statusLine"] = new JsonObject { ["type"] = "command", ["command"] = "'C:/a/ringside-statusline-store.exe'" },
                ["env"] = new JsonObject { ["CLAUDE_CODE_PLUGIN_DIRS"] = "/mine" + separator + hidden },
            };
            Assert.True(ClaudeCodeHook.Refresh(root));
            Assert.Equal("/mine" + separator + Path.Combine(ClaudeCodeHook.StoreData, "claude-plugin"), (string?)root["env"]!["CLAUDE_CODE_PLUGIN_DIRS"]);
            Assert.False(ClaudeCodeHook.Refresh(root));
        }
        finally { ClaudeCodeHook.StoreData = null; ClaudeCodeHook.PluginSource = null; }
    }

    [Fact]
    public void Hook_command_quotes_the_path_and_adds_the_flag_for_the_app()
    {
        Assert.Equal("'C:/x y/ringside-statusline.exe'", ClaudeCodeHook.Command(@"C:\x y\ringside-statusline.exe", false));
        Assert.Equal("'/Applications/Ringside.app/Contents/MacOS/Ringside' --statusline",
            ClaudeCodeHook.Command("/Applications/Ringside.app/Contents/MacOS/Ringside", true));
        // Shell syntax in a folder name stays literal.
        Assert.Equal(@"'/home/a$(x)/it'\''s/Ringside.AppImage' --statusline",
            ClaudeCodeHook.Command("/home/a$(x)/it's/Ringside.AppImage", true));
    }

    [Theory]
    [InlineData("2.0.2", "2.0.3", true, true)]
    [InlineData("2.0.3", "2.0.3", true, false)]
    [InlineData("2.1.0", "2.0.3", true, false)]   // went back a version: nothing new to show
    [InlineData(null, "2.0.3", true, true)]       // settings from 2.0.2 or earlier
    [InlineData(null, "2.0.3", false, false)]     // a fresh install gets the welcome cards instead
    [InlineData("2.0.2", "dev", true, false)]     // a dev build
    [InlineData("junk", "2.0.3", true, false)]
    public void What_is_new_shows_once_after_an_update(string? lastRun, string current, bool hadSettings, bool expected) =>
        Assert.Equal(expected, AppVersion.JustUpdated(lastRun, current, hadSettings));

    [Theory]
    [InlineData("https://github.com/KNIGHT-AI-AV/ringside/releases/tag/v2.0.3", "2.0.3")]
    [InlineData("https://github.com/KNIGHT-AI-AV/ringside/releases/tag/2.1.0", "2.1.0")]
    [InlineData("/KNIGHT-AI-AV/ringside/releases/tag/v2.0.3/", "2.0.3")]
    [InlineData("https://github.com/KNIGHT-AI-AV/ringside/releases", null)]
    [InlineData("https://github.com/KNIGHT-AI-AV/ringside/releases/tag/nightly", null)]
    public void Latest_release_page_redirect_names_the_version(string url, string? expected) =>
        Assert.Equal(expected, AppVersion.FromReleaseUrl(new Uri(url, UriKind.RelativeOrAbsolute)));

    [Fact]
    public void Settings_remember_the_version_that_last_ran()
    {
        var s = Settings.Parse("""{"Version":2,"OnboardingDone":true,"LastRunVersion":"2.0.3"}""");
        Assert.Equal("2.0.3", s.LastRunVersion);
        Assert.Contains("\"LastRunVersion\"", s.ToJson());
        Assert.Null(Settings.Parse("""{"Version":2,"OnboardingDone":true}""").LastRunVersion);
    }
}
