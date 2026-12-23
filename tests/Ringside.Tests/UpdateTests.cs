using System;
using System.Globalization;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Platform;
using Ringside.Ui;
using Xunit;

[assembly: AvaloniaTestApplication(typeof(Ringside.Tests.UpdateTestApp))]

namespace Ringside.Tests;

public static class UpdateTestApp
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>().UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false }).UseSkia().WithInterFont();
}

public sealed class UpdateTests
{
    [AvaloniaFact]
    public void About_names_the_repository_and_issue_tracker_and_shows_distinct_destinations()
    {
        var window = new SettingsWindow(new DemoHost(new Settings(), Reading.Sample(DateTimeOffset.Now)),
            SettingsWindow.Page.About, animate: false);
        window.Show();
        try
        {
            var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            Button Find(string name) => Assert.Single(buttons,
                b => ControlAutomationPeer.CreatePeerForElement(b).GetName() == name);
            Assert.Equal(Updates.RepoUrl, ToolTip.GetTip(Find("View on GitHub")));
            var report = Find("Report a problem");
            Assert.StartsWith(Updates.RepoUrl + "/issues/new?template=bug_report.yml&version=", (string)ToolTip.GetTip(report)!);
            Assert.Contains("GitHub issues are public", ControlAutomationPeer.CreatePeerForElement(report).GetHelpText());
            Assert.Equal(AppInfo.IdeaUrl, ToolTip.GetTip(Find("Suggest an idea")));
            Assert.Equal(AppInfo.PrivacyUrl, ToolTip.GetTip(Find("Privacy")));
            Find("Copy version");
            Assert.DoesNotContain(buttons, b => Equals(b.Content, "★ Star it"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task Store_about_checks_the_Store_and_opens_Ringsides_own_page()
    {
        string? opened = null;
        bool ready = false;
        var updates = new Updates(() => Updates.CheckStoreAsync(() => Task.FromResult(ready),
            url => { opened = url; return Task.FromResult(true); }), "2.9.2");
        var page = SettingsWindow.AboutPage(new TestHost(updates), storePackage: true);
        var window = new Window { Width = 620, Height = 900, Content = new ScrollViewer { Content = page } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var buttons = page.GetVisualDescendants().OfType<Button>().ToArray();
            Assert.Equal("ms-windows-store://pdp/?ProductId=9P74QBDSM13V",
                ToolTip.GetTip(Assert.Single(buttons, b => Equals(b.Content, "Open Store page"))));
            Assert.DoesNotContain(buttons, b => Equals(b.Content, "Downloads"));
            Assert.Single(buttons, b => Equals(b.Content, "Remove Ringside's changes and quit"));
            await updates.CheckAsync();
            Assert.False(updates.Available);
            Assert.StartsWith("You're up to date.", updates.Status());

            ready = true;
            await updates.CheckAsync();
            Assert.True(updates.Available);
            Assert.Null(updates.AvailableVersion);
            Assert.Equal("A new version is ready in Microsoft Store.", updates.Status());
            await updates.UpdateAsync();
            Assert.Equal(StorePackage.ProductPage, opened);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(ClockFormat.Hour12)]
    [InlineData(ClockFormat.Hour24)]
    public async Task About_uses_the_selected_clock_for_the_last_check(ClockFormat format)
    {
        using var clock = Fmt.PinClock(format, CultureInfo.GetCultureInfo("en-US"));
        var updates = new Updates(() => Task.FromResult(new Updates.Finding()), "2.2.2");
        await updates.CheckAsync();
        var window = new SettingsWindow(new TestHost(updates), animate: false);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.ShowAbout();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text?.EndsWith($"Checked at {Fmt.Clock(updates.LastChecked!.Value)}.") == true);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public async Task About_offers_the_update_only_after_discovery_and_applies_on_click()
    {
        int starts = 0;
        var applyComplete = new TaskCompletionSource();
        var offer = new Updates.Offer("2.0.6", _ => { starts++; return applyComplete.Task; }, PublishedTag: "V2.0.6");
        var updates = new Updates(() => Task.FromResult(new Updates.Finding(offer)), "2.0.5");
        var window = new SettingsWindow(new TestHost(updates), SettingsWindow.Page.About, animate: false);
        window.Show();
        try
        {
            var buttons = window.GetVisualDescendants().OfType<Button>().ToArray();
            var update = Assert.Single(buttons, b => Equals(b.Content, "Update"));
            var check = Assert.Single(buttons, b => Equals(b.Content, "Check for updates"));
            Assert.True(check.IsEnabled);
            Assert.False(update.IsVisible);
            var downloads = Assert.Single(buttons, b => Equals(b.Content, "Downloads"));
            Assert.True(downloads.IsVisible);
            Assert.Equal(Updates.ReleasesUrl, ToolTip.GetTip(downloads));

            check.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal("2.0.6", updates.AvailableVersion);
            Assert.Equal(Updates.RepoUrl + "/releases/tag/V2.0.6", ToolTip.GetTip(downloads));
            Assert.True(update.IsVisible);
            Assert.Equal(0, starts);
            update.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.False(update.IsEnabled);
            await updates.UpdateAsync();
            Assert.Equal(1, starts);
            applyComplete.SetResult();
        }
        finally { window.Close(); }
    }

    [Fact]
    public async Task Discovery_deduplicates_and_clears_offers_and_keeps_retry_after_failure()
    {
        int checks = 0, starts = 0;
        var offer = new Updates.Offer("v2.0.6", _ =>
        {
            starts++;
            throw new InvalidOperationException("fixture update failure");
        });
        var updates = new Updates(() => Task.FromResult(++checks == 3 ? new Updates.Finding() : new Updates.Finding(offer)), "2.0.5");
        var notices = new System.Collections.Generic.List<string?>();
        updates.OfferChanged += () => notices.Add(updates.AvailableVersion);
        await updates.CheckAsync();
        await updates.CheckAsync();
        Assert.Equal(new[] { "2.0.6" }, notices);
        Assert.Equal(0, starts);
        await updates.UpdateAsync();
        Assert.Equal(1, starts);
        Assert.False(updates.IsBusy);
        Assert.Contains("downloads", updates.LastError);
        Assert.Equal("2.0.6", updates.AvailableVersion);
        await updates.CheckAsync();
        Assert.Null(updates.AvailableVersion);
        Assert.Equal(Updates.ReleasesUrl, updates.AvailableNotesUrl);
        Assert.Equal(new[] { "2.0.6", null }, notices);
    }

    [Fact]
    public void A_notice_returns_a_day_later_or_three_days_after_Later_and_at_once_for_a_newer_version()
    {
        var now = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        var s = Settings.Parse("""{"OnboardingDone":true,"LastUpdateNoticeVersion":"2.9.2"}""");
        Assert.True(UpdateNotice.Due(s, "2.9.2", now)); // 2.9.1 and earlier showed it once and stopped
        UpdateNotice.Shown(s, "2.9.2", now);
        s = Settings.Parse(s.ToJson());
        Assert.False(UpdateNotice.Due(s, "2.9.2", now.AddHours(23)));
        Assert.True(UpdateNotice.Due(s, "2.9.2", now.AddHours(24)));
        UpdateNotice.Postponed(s, "2.9.2", now);
        Assert.False(UpdateNotice.Due(s, "2.9.2", now.AddHours(71)));
        Assert.True(UpdateNotice.Due(s, "2.9.2", now.AddHours(72)));
        Assert.True(UpdateNotice.Due(s, "2.9.3", now.AddHours(1)));
        Assert.True(UpdateNotice.Due(s, "2.9.2", now.AddYears(-1))); // the clock was set back
        Assert.NotEqual(UpdateNotice.Key(null, "2.9.2"), UpdateNotice.Key(null, "2.9.3"));
        Assert.Null(AppVersion.NewerRelease("v2.0.8-beta", "2.0.7"));
        Assert.Equal("2.0.10", AppVersion.NewerRelease("v2.0.10", "2.0.9"));
        Assert.Equal("https://github.com/KNIGHT-AI-AV/ringside/releases/tag/v2.0.10", Updates.NotesUrl("2.0.10"));
    }

    [AvaloniaFact]
    public async Task The_update_card_waits_for_full_screen_then_shows_progress_and_a_failure_with_a_way_on()
    {
        var now = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        var settings = new Settings();
        Action<int>? report = null;
        var download = new TaskCompletionSource();
        int tries = 0, saves = 0;
        bool fullScreen = true;
        string? opened = null;
        var updates = new Updates(() => Task.FromResult(new Updates.Finding(new Updates.Offer("2.9.3", p =>
        {
            report = p;
            return ++tries == 1 ? download.Task : Task.Delay(-1);
        }, PublishedTag: "v2.9.3"))), "2.9.2");
        var cards = new UpdateCards(updates, settings, () => saves++, url => opened = url, () => fullScreen, () => now);
        Button Press(string label) => Assert.Single(cards.Card!.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, label));
        string Said() => string.Join("|", cards.Card!.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text));
        await updates.CheckAsync();
        cards.ShowWhenDue();
        Assert.Null(cards.Card);
        Assert.Equal(0, saves); // a hidden notice doesn't count as shown
        fullScreen = false;
        cards.ShowWhenDue();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Ringside 2.9.3 is available", Said());

        Press("Update").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        report!(43);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("43% downloaded", Said());
        Assert.Equal("Downloading the update: 43%", updates.Status());
        Assert.Equal(43, cards.Card!.GetVisualDescendants().OfType<RingGauge>().Single().GetBaseValue(GaugeBase.ValueProperty).Value);
        report!(100);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("Restarting Ringside", Said());

        download.SetException(new InvalidOperationException("fixture"));
        for (int i = 0; i < 50 && updates.IsApplying; i++) { await Task.Delay(10); Dispatcher.UIThread.RunJobs(); }
        Assert.Contains("Ringside was not updated", Said());
        Press("Downloads").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        Assert.Equal(Updates.RepoUrl + "/releases/tag/v2.9.3", opened);
        Assert.Null(cards.Card);
        cards.ShowWhenDue();
        Assert.Null(cards.Card); // shown today already
        now = now.AddDays(1);
        cards.ShowWhenDue();
        Dispatcher.UIThread.RunJobs();
        Press("Later").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        now = now.AddDays(2);
        cards.ShowWhenDue();
        Assert.Null(cards.Card);
        now = now.AddDays(1);
        cards.ShowWhenDue();
        Assert.NotNull(cards.Card);
        cards.Card!.Close();
    }

    [AvaloniaFact]
    public async Task A_Store_page_that_does_not_open_leaves_a_card_and_closing_it_is_not_Later()
    {
        var now = new DateTimeOffset(2026, 12, 23, 9, 0, 0, TimeSpan.Zero);
        var settings = new Settings();
        bool opens = false, ready = true;
        var updates = new Updates(() => Updates.CheckStoreAsync(() => Task.FromResult(ready), _ => Task.FromResult(opens)), "2.9.2");
        var cards = new UpdateCards(updates, settings, () => { }, _ => { }, () => false, () => now);
        void Press(string label) => Assert.Single(cards.Card!.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, label))
            .RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
        await updates.CheckAsync();
        cards.ShowWhenDue();
        Dispatcher.UIThread.RunJobs();
        Press("Open Store page");
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(cards.Card!.GetVisualDescendants().OfType<TextBlock>(), t => t.Text!.StartsWith("Couldn't open Microsoft Store"));
        cards.Card!.Dismiss();
        Assert.True(UpdateNotice.Due(settings, updates.NoticeKey, now.AddDays(1)));

        now = now.AddDays(1);
        opens = true;
        cards.ShowWhenDue();
        Dispatcher.UIThread.RunJobs();
        Press("Open Store page");
        Dispatcher.UIThread.RunJobs();
        Assert.Null(cards.Card);

        now = now.AddDays(1);
        cards.ShowWhenDue();
        Assert.NotNull(cards.Card);
        ready = false; // updated in the Store meanwhile, or withdrawn
        await updates.CheckAsync();
        Assert.Null(cards.Card);
    }

    [AvaloniaFact]
    public async Task An_update_started_from_the_menu_shows_its_card_and_closing_it_keeps_the_download()
    {
        Action<int>? report = null;
        var updates = new Updates(() => Task.FromResult(new Updates.Finding(new Updates.Offer("2.9.3", p => { report = p; return Task.Delay(-1); }))), "2.9.2");
        var cards = new UpdateCards(updates, new Settings { CheckForUpdates = false }, () => { }, _ => { }, () => false);
        await updates.CheckAsync();
        cards.ShowWhenDue();
        Assert.Null(cards.Card);
        Assert.Equal("Update to 2.9.3", UpdateCards.Label(updates));
        updates.StartUpdate();
        Assert.NotNull(cards.Card);
        cards.Card!.Dismiss();
        report!(20);
        Dispatcher.UIThread.RunJobs();
        Assert.Null(cards.Card);
        Assert.True(updates.IsApplying);
        Assert.Equal(20, updates.Progress);
    }

    [Fact]
    public async Task A_check_says_why_there_is_nothing_to_install()
    {
        async Task<string> Say(Updates.Finding finding)
        {
            var updates = new Updates(() => Task.FromResult(finding), "2.9.2");
            await updates.CheckAsync();
            Assert.False(updates.Available);
            return updates.Status();
        }
        Assert.StartsWith("You're up to date.", await Say(new()));
        Assert.Contains("no Ringside for Intel Macs", await Say(Updates.Missing("Ringside-osx-x64.zip", "2.9.3")));
        Assert.Contains("no Ringside for Intel Macs", await Say(Updates.Missing("Ringside-osx-x64.zip", "2.9.2")));
        Assert.Contains("2.9.3 is out, but its download", await Say(Updates.Missing("Ringside-osx-arm64.zip", "2.9.3")));
        Assert.StartsWith("You're up to date.", await Say(Updates.Missing("Ringside-osx-arm64.zip", "2.9.2")));
        Assert.Contains("no Ringside download for this kind", await Say(new(Gap: Updates.Gap.NoPackage)));
        var failing = new Updates(() => throw new InvalidOperationException("fixture"), "2.9.2");
        await failing.CheckAsync();
        Assert.DoesNotContain("up to date", failing.Status());
    }

    [AvaloniaFact]
    public void Whats_new_and_licences_open_inside_About_and_lead_back()
    {
        var window = new SettingsWindow(new DemoHost(new Settings(), Reading.Sample(DateTimeOffset.Now)), SettingsWindow.Page.WhatsNew, animate: false);
        window.Show();
        try
        {
            void Press(string label)
            {
                Dispatcher.UIThread.RunJobs();
                Assert.Single(window.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, label)).RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Dispatcher.UIThread.RunJobs();
            }
            bool Shows(string text) => window.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == text);
            Dispatcher.UIThread.RunJobs();
            Assert.True(Shows("2.9.1"));
            Press("Back to About");
            Press("License and notices");
            foreach (var part in AppInfo.Parts) Assert.True(Shows(part.Name), part.Name);
            Press("Back to About");
            Press("What's new");
            Assert.True(Shows("December 22, 2026"));
            Assert.Contains(window.GetVisualDescendants().OfType<RadioButton>(), r => r.IsChecked == true &&
                ControlAutomationPeer.CreatePeerForElement(r).GetName() == "About");
        }
        finally { window.Close(); }
    }

    [Fact]
    public void The_changelog_reads_as_dated_releases_with_plain_text()
    {
        var releases = Changelog.Parse(AppInfo.Changelog());
        Assert.True(releases.Count >= 18);
        Assert.All(releases, r => Assert.NotNull(r.Date));
        Assert.All(releases, r => Assert.NotEmpty(r.Changes));
        Assert.Equal(releases.Select(r => Version.Parse(r.Version)).OrderDescending(), releases.Select(r => Version.Parse(r.Version)));
        var text = releases.SelectMany(r => r.Changes).SelectMany(Changelog.Pieces).Select(p => p.Text).ToArray();
        Assert.All(text, t => Assert.DoesNotContain("](", t));
        Assert.All(text, t => Assert.DoesNotContain("**", t));
        Assert.Equal([new("Choose ", false), new("Update", true), new(" now", false)], Changelog.Pieces("Choose **Update** [now](https://example.com)"));
        var one = Assert.Single(Changelog.Parse("# Changelog\r\n\r\n## 1.2.3\r\n\r\n- First\r\n  goes on\r\n- Second\r\n"));
        Assert.Null(one.Date);
        Assert.Equal(["First goes on", "Second"], one.Changes);
    }

    [Fact]
    public void A_report_is_filled_in_with_the_setup_and_nothing_else()
    {
        string root = AppContext.BaseDirectory;
        while (!System.IO.Directory.Exists(System.IO.Path.Combine(root, ".github"))) root = System.IO.Path.GetDirectoryName(root)!;
        var form = System.IO.File.ReadAllText(System.IO.Path.Combine(root, ".github", "ISSUE_TEMPLATE", "bug_report.yml"));
        foreach (var kind in new[] { AppInfo.Store, AppInfo.Installer, AppInfo.Portable, AppInfo.Mac, AppInfo.AppImage, AppInfo.Source })
            Assert.Contains("- " + kind, form);
        foreach (var id in new[] { "version", "install", "system" }) Assert.Contains("id: " + id, form);
        Assert.True(System.IO.File.Exists(System.IO.Path.Combine(root, ".github", "ISSUE_TEMPLATE", "idea.yml")));

        Assert.Equal(Updates.RepoUrl + "/issues/new?template=bug_report.yml&version=2.9.2&install=Microsoft%20Store&system=Windows%2011%20%28build%2026100%29%2C%20x64",
            AppInfo.BugUrl("2.9.2", AppInfo.Store, AppInfo.SystemName(true, false, new Version(10, 0, 26100), "", Architecture.X64)));
        Assert.Equal("macOS 15.1, arm64", AppInfo.SystemName(false, true, new Version(15, 1, 0), "Darwin 24.1", Architecture.Arm64));
        Assert.Equal("Ubuntu 24.04.1 LTS, x64", AppInfo.SystemName(false, false, new Version(6, 8), "Ubuntu 24.04.1 LTS", Architecture.X64));
        var mail = Uri.UnescapeDataString(AppInfo.MailUrl("Ringside 2.9.2, Microsoft Store, Windows 11"));
        Assert.StartsWith("mailto:Build@knightaiav.com?subject=Ringside help&body=", mail);
        Assert.EndsWith("My setup: Ringside 2.9.2, Microsoft Store, Windows 11", mail);
        Assert.DoesNotContain(Environment.UserName, AppInfo.Summary("2.9.2", AppInfo.Install, AppInfo.System));
    }

    [Theory]
    [InlineData("v2.9.0")]
    [InlineData("V2.9.0")]
    [InlineData("2.9.0")]
    public async Task Manual_download_uses_the_exact_published_tag_and_propagates_an_opener_failure(string tag)
    {
        var location = new Uri("/owner/project/releases/tag/" + tag, UriKind.Relative);
        Assert.Equal(tag, AppVersion.TagFromReleaseUrl(location));
        Assert.Equal("2.9.0", AppVersion.FromReleaseUrl(location));
        using var metadata = JsonDocument.Parse($$$"""
            {"tag_name":"{{{tag}}}","assets":[{"name":"Ringside.AppImage","state":"uploaded"}]}
            """);
        var version = Updates.ManualReleaseVersion(metadata.RootElement, "Ringside.AppImage");
        Assert.Equal("2.9.0", version);
        string? opened = null;
        var offer = Updates.ManualOffer(version!, tag, "Ringside.AppImage", url =>
        {
            opened = url;
            return Task.FromResult(false);
        });
        var updates = new Updates(() => Task.FromResult(new Updates.Finding(offer)), "2.2.2");
        await updates.CheckAsync();
        Assert.Equal("2.9.0", updates.AvailableVersion);
        Assert.Equal(Updates.RepoUrl + "/releases/tag/" + tag, updates.AvailableNotesUrl);
        Assert.Null(opened);
        await Assert.ThrowsAsync<InvalidOperationException>(() => offer.Apply(_ => { }));
        Assert.Equal("https://github.com/KNIGHT-AI-AV/ringside/releases/download/" + tag + "/Ringside.AppImage", opened);
    }

    [Theory]
    [InlineData("vv2.9.0")]
    [InlineData("V2.9.0/extra")]
    [InlineData("2.9.0?other")]
    [InlineData("v3.0.0")]
    public void Download_links_reject_malformed_or_mismatched_tags(string tag) =>
        Assert.Throws<InvalidOperationException>(() => Updates.ManualDownloadUrl("2.9.0", "Ringside.AppImage", tag));

    [Fact]
    public void Manual_updates_require_the_uploaded_package_for_the_current_distribution()
    {
        using var doc = JsonDocument.Parse("""
            {"tag_name":"v2.0.6","assets":[
              {"name":"Ringside-win-Setup.exe","state":"uploaded"},
              {"name":"Ringside-win-Portable.zip","state":"uploaded"},
              {"name":"Ringside-osx-arm64.zip","state":"new"}
            ]}
            """);
        string portable = Assert.IsType<string>(Updates.ManualAssetName(true, false, false, Architecture.X64));
        string mac = Assert.IsType<string>(Updates.ManualAssetName(false, true, false, Architecture.Arm64));
        string linux = Assert.IsType<string>(Updates.ManualAssetName(false, false, true, Architecture.X64));
        Assert.Equal("2.0.6", Updates.ManualReleaseVersion(doc.RootElement, portable));
        Assert.Null(Updates.ManualReleaseVersion(doc.RootElement, mac));
        Assert.Null(Updates.ManualReleaseVersion(doc.RootElement, linux));
        Assert.Null(Updates.ManualAssetName(false, true, false, Architecture.X86));
        Assert.Equal("https://github.com/KNIGHT-AI-AV/ringside/releases/download/v2.0.6/Ringside-win-Portable.zip",
            Updates.ManualDownloadUrl("2.0.6", portable));
    }

    [Fact]
    public void Each_mac_cpu_gets_only_its_own_package()
    {
        Assert.Equal("Ringside-osx-arm64.zip", Updates.ManualAssetName(false, true, false, Architecture.Arm64));
        Assert.Equal("Ringside-osx-x64.zip", Updates.ManualAssetName(false, true, false, Architecture.X64));
        // No Mac package for CPUs Ringside is not built for, and no Mac package off a Mac.
        Assert.Null(Updates.ManualAssetName(false, true, false, Architecture.X86));
        Assert.Null(Updates.ManualAssetName(false, true, false, Architecture.Arm));
        Assert.Null(Updates.ManualAssetName(true, false, false, Architecture.Arm64));
        Assert.Null(Updates.ManualAssetName(false, false, true, Architecture.Arm64));
        Assert.Equal("Ringside.AppImage", Updates.ManualAssetName(false, false, true, Architecture.X64));
        Assert.Equal("https://github.com/KNIGHT-AI-AV/ringside/releases/download/v2.3.0/Ringside-osx-x64.zip",
            Updates.ManualDownloadUrl("2.3.0", "Ringside-osx-x64.zip"));
    }

    [Fact]
    public void A_release_without_the_intel_zip_offers_intel_macs_nothing_and_the_other_way_round()
    {
        string arm = Assert.IsType<string>(Updates.ManualAssetName(false, true, false, Architecture.Arm64));
        string intel = Assert.IsType<string>(Updates.ManualAssetName(false, true, false, Architecture.X64));

        // Releases before Intel builds existed: Apple silicon updates, Intel Macs are not sent the arm64 ZIP.
        using var armOnly = JsonDocument.Parse("""
            {"tag_name":"v2.2.2","assets":[
              {"name":"Ringside-osx-arm64.zip","state":"uploaded"},
              {"name":"Ringside-osx-arm64-unsigned.tar.gz","state":"uploaded"}
            ]}
            """);
        Assert.Equal("2.2.2", Updates.ManualReleaseVersion(armOnly.RootElement, arm));
        Assert.Null(Updates.ManualReleaseVersion(armOnly.RootElement, intel));

        // An Intel ZIP alone, or one still uploading, never reaches Apple silicon or Intel early.
        using var intelOnly = JsonDocument.Parse("""
            {"tag_name":"v2.3.0","assets":[
              {"name":"Ringside-osx-x64.zip","state":"uploaded"},
              {"name":"Ringside-osx-arm64.zip","state":"new"}
            ]}
            """);
        Assert.Equal("2.3.0", Updates.ManualReleaseVersion(intelOnly.RootElement, intel));
        Assert.Null(Updates.ManualReleaseVersion(intelOnly.RootElement, arm));

        using var both = JsonDocument.Parse("""
            {"tag_name":"v2.3.0","assets":[
              {"name":"Ringside-osx-arm64.zip","state":"uploaded"},
              {"name":"Ringside-osx-x64.zip","state":"uploaded"}
            ]}
            """);
        Assert.Equal("2.3.0", Updates.ManualReleaseVersion(both.RootElement, arm));
        Assert.Equal("2.3.0", Updates.ManualReleaseVersion(both.RootElement, intel));
    }

    sealed class TestHost(Updates updates) : IHost
    {
        public Settings Settings { get; } = new() { CheckForUpdates = false };
        public Reading? Last => null;
        public Updates Updates => updates;
        public bool Demo => false;
        public void Change(Action<Settings> edit) => edit(Settings);
        public void ResetPosition() { }
        public void ShowOnboarding() { }
        public void Quit() { }
    }
}
