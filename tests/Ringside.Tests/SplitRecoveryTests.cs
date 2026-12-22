using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Platform;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class SplitRecoveryTests
{
    [Theory]
    [InlineData(true, "present", null, true)]
    [InlineData(true, null, "sway", true)]
    [InlineData(true, "", "Wayland:SWAY", true)]
    [InlineData(true, " ", "GNOME", false)]
    [InlineData(true, null, "sway-like", false)]
    [InlineData(false, "present", "sway", false)]
    public void Sway_requires_a_linux_session_hint(bool linux, string? socket, string? desktop, bool expected) =>
        Assert.Equal(expected, Os.IsSwaySession(linux, socket, desktop));

    static Button? Combine(Window window) => window.GetVisualDescendants().OfType<Button>()
        .SingleOrDefault(b => b.IsVisible && Equals(b.Content, "Combine"));

    static void Settle(Window window)
    {
        Dispatcher.UIThread.RunJobs();
        window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaTheory]
    [InlineData(ViewKind.Card, 0.7)]
    [InlineData(ViewKind.Pill, 0.7)]
    [InlineData(ViewKind.Orb, 0.7)]
    [InlineData(ViewKind.Card, 1)]
    [InlineData(ViewKind.Pill, 1)]
    [InlineData(ViewKind.Orb, 1)]
    public void Visible_combine_reuses_the_controls_gutter_and_works_with_keys_and_pointer(ViewKind kind, double scale)
    {
        var settings = new Settings { View = kind, Split = true, Scale = scale };
        var view = new WidgetView(animate: false);
        view.Configure(settings, ["Codex"]);
        view.Show(Reading.Sample(DateTimeOffset.UtcNow));
        int requests = 0;
        view.SplitToggleRequested += () => requests++;
        var window = new Window { Content = view, SizeToContent = SizeToContent.WidthAndHeight };
        window.Show();
        try
        {
            Settle(window);
            Assert.Null(Combine(window));
            var size = view.Bounds.Size;
            view.SetCombineRecovery(true);
            view.ShowControls(false);
            Settle(window);
            var combine = Assert.IsType<Button>(Combine(window));
            Assert.Equal("Combine into one", ControlAutomationPeer.CreatePeerForElement(combine).GetName());
            Assert.Equal(size, view.Bounds.Size);
            var tools = view.GetVisualDescendants().OfType<Button>().Where(b => b.IsVisible).ToList();
            Assert.Equal(kind == ViewKind.Card ? 5 : 4, tools.Count);
            foreach (var tool in tools)
            {
                var top = tool.TranslatePoint(default, view)!.Value;
                Assert.InRange(top.X, -1, size.Width - tool.Bounds.Width + 1);
                Assert.InRange(top.Y, size.Height - WidgetView.ControlsGutter - 1, size.Height - tool.Bounds.Height + 1);
                Assert.True(tool.Bounds.Width >= 18 && tool.Bounds.Height >= 24);
                Assert.True(tool.Focusable);
            }
            Assert.True(combine.Focus(NavigationMethod.Tab));
            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.Equal(1, requests);

            var center = combine.TranslatePoint(new Point(combine.Bounds.Width / 2, combine.Bounds.Height / 2), window)!.Value;
            window.MouseMove(center);
            view.ShowControls(true);
            view.ShowControls(false);
            Settle(window);
            Assert.Equal(size, view.Bounds.Size);
            window.MouseDown(center, MouseButton.Left);
            window.MouseUp(center, MouseButton.Left);
            Assert.Equal(2, requests);
            Assert.True(settings.Split);
            view.SetCombineRecovery(false);
            Settle(window);
            Assert.Null(Combine(window));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false, true, true)]
    [InlineData(true, false, true)]
    [InlineData(true, true, false)]
    public void No_extra_button_for_previews_joined_or_single_provider(bool interactive, bool split, bool both)
    {
        var view = new WidgetView(animate: false) { Interactive = interactive };
        view.Configure(new Settings { Split = split, ShowClaude = both }, split ? ["Codex"] : ["Claude", "Codex"]);
        view.SetCombineRecovery(true);
        var window = new Window { Content = view };
        window.Show();
        try
        {
            Settle(window);
            Assert.Null(Combine(window));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void A_still_stacked_linux_pair_exposes_the_action_on_either_window()
    {
        var settings = new Settings { Split = true, View = ViewKind.Orb };
        var first = new WidgetWindow(settings, "Claude", ["Claude"], false);
        var second = new WidgetWindow(settings, "Codex", ["Codex"], false);
        first.Partner = second;
        second.Partner = first;
        try
        {
            first.Show();
            second.Show();
            foreach (var window in new[] { first, second })
            {
                // Exercise the observable overlap path independently of the test desktop.
                window.GetVisualDescendants().OfType<WidgetView>().Single().SetCombineRecovery(false);
                Settle(window);
            }
            first.Position = new PixelPoint(100, 100);
            second.Position = new PixelPoint(400, 100);
            first.RevealStackedControls(true);
            Assert.Null(Combine(first));
            second.Position = first.Position;
            first.RevealStackedControls(false);
            Assert.Null(Combine(second));
            first.RevealStackedControls(true);
            Settle(first);
            Settle(second);
            Assert.NotNull(Combine(first));
            Assert.NotNull(Combine(second));
        }
        finally { first.Close(); second.Close(); }
    }
}
