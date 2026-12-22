using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class CompactDialogTests
{
    static DemoHost Demo() => new(new Settings { ReduceMotion = true }, Reading.Waiting(DateTimeOffset.UtcNow));

    static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    static Button ButtonNamed(Window window, string name) => window.GetVisualDescendants().OfType<Button>()
        .Single(b => b.IsVisible && Equals(b.Content, name));

    static void HeaderVisible(Window window) => InView(window, window.GetVisualDescendants().OfType<Button>()
        .Single(b => AutomationProperties.GetName(b) == "Close"));

    static void InView(Window window, Control control)
    {
        var origin = control.TranslatePoint(default, window)!.Value;
        Assert.True(control.IsEffectivelyVisible);
        Assert.True(control.Bounds.Height > 0 && control.Bounds.Width > 0);
        Assert.InRange(origin.X, -1, window.ClientSize.Width - control.Bounds.Width + 1);
        Assert.InRange(origin.Y, -1, window.ClientSize.Height - control.Bounds.Height + 1);
    }

    [AvaloniaTheory]
    [InlineData(1024, 600, 1)]
    [InlineData(1024, 600, 1.25)]
    [InlineData(1024, 600, 1.5)]
    [InlineData(1920, 1080, 1)]
    public void Setup_keeps_navigation_outside_the_scrolling_content(int width, int height, double scale)
    {
        var window = new OnboardingWindow(Demo(), Detection.Everything);
        window.Show();
        try
        {
            Settle(window);
            window.FitWelcome(new Size(Math.Floor(width / scale) - 36, Math.Floor(height / scale) - 36));
            for (int page = 0; page < window.PageCount; page++)
            {
                window.GoTo(page);
                Settle(window);
                Assert.True(window.ClientSize.Width * scale <= width + 1);
                Assert.True(window.ClientSize.Height * scale <= height + 1);
                HeaderVisible(window);
                string title = page switch { 0 => "Check local usage", 1 => "Start Ringside", _ when page == window.PageCount - 1 => "Start Ringside", _ => "Next" };
                InView(window, ButtonNamed(window, title));
                if (page > 0) InView(window, ButtonNamed(window, "Back"));
                if (page == 1) InView(window, ButtonNamed(window, "Customize"));
                var host = window.GetVisualDescendants().OfType<TransitioningContentControl>().First();
                Assert.Null(host.PageTransition);
                var scroll = host.GetVisualAncestors().OfType<ScrollViewer>().First();
                scroll.ScrollToEnd();
                Settle(window);
                HeaderVisible(window);
                InView(window, ButtonNamed(window, title));
                if (page > 0) InView(window, ButtonNamed(window, "Back"));
                if (scroll.Extent.Height > scroll.Viewport.Height + 1) Assert.True(scroll.Offset.Y > 0);
                if (page == 1)
                {
                    ButtonNamed(window, "Set up optional readings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                    Settle(window);
                    scroll.ScrollToEnd();
                    Settle(window);
                    Assert.True(scroll.Extent.Height > scroll.Viewport.Height && scroll.Offset.Y > 0);
                    HeaderVisible(window);
                    InView(window, ButtonNamed(window, "Save or replace"));
                    InView(window, ButtonNamed(window, "Delete snapshot"));
                    InView(window, ButtonNamed(window, "Back to setup"));
                    InView(window, ButtonNamed(window, "Start Ringside"));
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(1024, 600, 1)]
    [InlineData(1024, 600, 1.25)]
    [InlineData(1024, 600, 1.5)]
    [InlineData(1920, 1080, 1)]
    public void Providers_scrolls_to_manual_actions_and_retains_keyboard_navigation(int width, int height, double scale)
    {
        var window = new SettingsWindow(Demo(), animate: false);
        window.Show();
        try
        {
            Settle(window);
            window.FitSettings(new Size(Math.Floor(width / scale) - 36, Math.Floor(height / scale) - 36));
            Settle(window);
            for (int i = 0; i < 6; i++)
            {
                window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                Settle(window);
            }
            Assert.Equal("Providers", AutomationProperties.GetName(Assert.IsType<RadioButton>(window.FocusManager?.GetFocusedElement())));
            Assert.True(window.ClientSize.Width * scale <= width + 1);
            Assert.True(window.ClientSize.Height * scale <= height + 1);
            if (width == 1920) Assert.Equal(new Size(916, 712), window.ClientSize);
            var providers = window.GetVisualDescendants().OfType<ProvidersPage>().Single();
            var scroll = providers.GetVisualAncestors().OfType<ScrollViewer>().First();
            scroll.ScrollToEnd();
            Settle(window);
            Assert.True(scroll.Offset.Y > 0);
            HeaderVisible(window);
            InView(window, ButtonNamed(window, "Save or replace"));
            InView(window, ButtonNamed(window, "Delete snapshot"));
            InView(window, providers.GetVisualDescendants().OfType<TextBlock>().Single(x => x.Text == "YYYY-MM-DD HH:mm · 24-hour"));
            window.KeyPressQwerty(PhysicalKey.ArrowUp, RawInputModifiers.None);
            Settle(window);
            Assert.Equal("Assistants", AutomationProperties.GetName(Assert.IsType<RadioButton>(window.FocusManager?.GetFocusedElement())));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Optional_readings_return_to_setup_without_starting_or_enabling_anything()
    {
        var host = Demo();
        var window = new OnboardingWindow(host, Detection.Everything, start: 1);
        window.Show();
        try
        {
            Settle(window);
            foreach (bool escape in new[] { true, false })
            {
                ButtonNamed(window, "Set up optional readings").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                var providers = window.GetVisualDescendants().OfType<ProvidersPage>().Single();
                Assert.Same(providers.Pin, window.FocusManager?.GetFocusedElement());
                InView(window, ButtonNamed(window, "Back to setup"));
                if (escape) window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
                else ButtonNamed(window, "Back to setup").RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
                Settle(window);
                Assert.True(window.IsVisible);
                Assert.Empty(window.GetVisualDescendants().OfType<ProvidersPage>());
                Assert.False(host.Settings.OnboardingDone);
                Assert.False(host.Settings.ShowProviderSummary);
                InView(window, ButtonNamed(window, "Start Ringside"));
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Returning_to_a_broken_local_feed_offers_disconnect_and_recovery()
    {
        var data = Directory.CreateTempSubdirectory("ringside-dialog-");
        try
        {
            var bridge = new AntigravityBridge(data.FullName);
            Assert.True(bridge.Connect());
            File.WriteAllText(bridge.FilePath, "{}");
            var page = new ProvidersPage(data.FullName);
            var error = page.Children.OfType<TextBlock>().Single(t => t.Text?.StartsWith("Cannot read the saved quota") == true);
            Assert.Equal(AutomationLiveSetting.Polite, AutomationProperties.GetLiveSetting(error));
            var action = page.GetLogicalDescendants().OfType<Button>().Single(b => Equals(b.Content, "Disconnect Antigravity"));
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(ProviderState.Off, bridge.Read().State);
            Assert.Equal("Enable Antigravity", action.Content);
            action.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(ProviderState.Waiting, bridge.Read().State);
            Assert.Single(data.GetFiles());
        }
        finally { data.Delete(recursive: true); }
    }
}
