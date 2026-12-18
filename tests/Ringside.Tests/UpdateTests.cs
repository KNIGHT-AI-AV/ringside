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
            var report = Find("Report an issue");
            Assert.Equal(Updates.RepoUrl + "/issues", ToolTip.GetTip(report));
            Assert.Contains("GitHub issues are public", ControlAutomationPeer.CreatePeerForElement(report).GetHelpText());
            Assert.DoesNotContain(buttons, b => Equals(b.Content, "★ Star it"));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Store_about_keeps_updates_in_store_and_tabs_to_public_issue_help()
    {
        var host = new DemoHost(new Settings(), Reading.Sample(DateTimeOffset.Now));
        var page = SettingsWindow.AboutPage(host, storePackage: true);
        var window = new Window { Width = 400, Height = 255, Content = new ScrollViewer { Content = page } };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var buttons = page.GetVisualDescendants().OfType<Button>().ToArray();
            var library = Assert.Single(buttons, b => Equals(b.Content, "Open Microsoft Store library"));
            var report = Assert.Single(buttons, b => Equals(b.Content, "Report an issue"));
            Assert.Equal(2, buttons.Length);
            Assert.Equal(Updates.RepoUrl + "/issues", ToolTip.GetTip(report));
            var hint = Assert.Single(page.GetVisualDescendants().OfType<TextBlock>(),
                t => t.Text?.Contains("GitHub issues are public") == true);
            Assert.Equal(hint.Text, ControlAutomationPeer.CreatePeerForElement(report).GetHelpText());
            Assert.True(library.Focus());
            window.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
            Assert.True(report.IsFocused);
            foreach (var item in new Control[] { report, hint })
            {
                var at = item.TranslatePoint(default, window)!.Value;
                Assert.InRange(at.X, -1, window.ClientSize.Width - item.Bounds.Width + 1);
                Assert.InRange(at.Y, -1, window.ClientSize.Height - item.Bounds.Height + 1);
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(ClockFormat.Hour12)]
    [InlineData(ClockFormat.Hour24)]
    public async Task About_uses_the_selected_clock_for_the_last_check(ClockFormat format)
    {
        using var clock = Fmt.PinClock(format, CultureInfo.GetCultureInfo("en-US"));
        var updates = new Updates(() => Task.FromResult<Updates.Offer?>(null), "2.2.2");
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

    [Fact]
    public void Store_upgrade_opens_local_about_and_direct_upgrade_opens_release_notes()
    {
        SettingsWindow.Page? requested = null;
        string? url = null;
        var store = Controller.UpdatedNotice(true, "2.9.0", page => requested = page, target => url = target);
        Assert.Contains("help", store.Body);
        Assert.Null(requested);
        store.Open();
        Assert.Equal(SettingsWindow.Page.About, requested);
        Assert.Null(url);

        requested = null;
        var direct = Controller.UpdatedNotice(false, "2.9.0", page => requested = page, target => url = target);
        Assert.Null(url);
        direct.Open();
        Assert.Null(requested);
        Assert.Equal(Updates.NotesUrl("2.9.0"), url);
    }

    [AvaloniaFact]
    public async Task About_offers_the_update_only_after_discovery_and_applies_on_click()
    {
        int starts = 0;
        var applyComplete = new TaskCompletionSource();
        var offer = new Updates.Offer("2.0.6", () => { starts++; return applyComplete.Task; }, PublishedTag: "V2.0.6");
        var updates = new Updates(() => Task.FromResult<Updates.Offer?>(offer), "2.0.5");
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
        var offer = new Updates.Offer("v2.0.6", () =>
        {
            starts++;
            throw new InvalidOperationException("fixture update failure");
        });
        var updates = new Updates(() => Task.FromResult(++checks == 3 ? null : offer), "2.0.5");
        var notices = new System.Collections.Generic.List<string?>();
        updates.OfferChanged += notices.Add;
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
    public void Notified_releases_remember_the_highest_version_across_settings_restarts()
    {
        var settings = Settings.Parse("{}");
        Assert.False(settings.ShareAssistantSessions);
        Assert.True(AppVersion.MarkUpdateNoticed(settings, "2.0.6"));
        var restarted = Settings.Parse(settings.ToJson());
        Assert.False(AppVersion.MarkUpdateNoticed(restarted, "2.0.6"));
        Assert.False(AppVersion.MarkUpdateNoticed(restarted, "2.0.5"));
        Assert.True(AppVersion.MarkUpdateNoticed(restarted, "2.0.7"));
        Assert.Null(AppVersion.NewerRelease("v2.0.8-beta", "2.0.7"));
        Assert.Equal("2.0.10", AppVersion.NewerRelease("v2.0.10", "2.0.9"));
        Assert.Equal("https://github.com/KNIGHT-AI-AV/ringside/releases/tag/v2.0.10", Updates.NotesUrl("2.0.10"));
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
        var updates = new Updates(() => Task.FromResult<Updates.Offer?>(offer), "2.2.2");
        await updates.CheckAsync();
        Assert.Equal("2.9.0", updates.AvailableVersion);
        Assert.Equal(Updates.RepoUrl + "/releases/tag/" + tag, updates.AvailableNotesUrl);
        Assert.Null(opened);
        await Assert.ThrowsAsync<InvalidOperationException>(offer.Apply);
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

    [Fact]
    public async Task Store_installation_has_no_github_update_offer()
    {
        var check = Updates.CreateCheck(storePackage: true);
        Assert.Null(await check());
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
