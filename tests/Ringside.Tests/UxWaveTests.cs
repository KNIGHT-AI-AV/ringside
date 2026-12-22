using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class UxWaveTests
{
    [AvaloniaTheory]
    [InlineData("Pro")]
    [InlineData("Enterprise")]
    public void Ring_card_keeps_yesterdays_timestamp_clear_of_the_plan(string plan)
    {
        var view = new WidgetView(animate: false);
        view.Configure(new Settings { View = ViewKind.Card, ShowClaude = false }, new[] { "Codex" });
        var now = new DateTimeOffset(DateTime.Today.AddMinutes(2));
        var reading = Reading.Sample(now);
        var seen = now.AddMinutes(-3);
        view.Show(reading with { Codex = reading.Codex with { Plan = plan, AsOf = seen } });
        var window = new Window { Content = view, SizeToContent = SizeToContent.WidthAndHeight };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var labels = view.GetVisualDescendants().OfType<TextBlock>().ToArray();
            var badge = Assert.Single(labels, t => t.Text == plan).GetVisualParent()!;
            var age = Assert.Single(labels, t => t.Text == $"Yesterday\n{Fmt.Clock(seen)}");
            Assert.Equal(Fmt.AsOf(seen, now), ControlAutomationPeer.CreatePeerForElement(age).GetName());
            Assert.Equal(2, age.TextLayout.TextLines.Count);
            var right = badge.TranslatePoint(new Point(badge.Bounds.Width, 0), view)!.Value.X;
            var left = age.TranslatePoint(default, view)!.Value.X;
            Assert.True(left >= right + 4, $"Plan ends at {right}, timestamp starts at {left}");
            Assert.All(age.TextLayout.TextLines, line => Assert.True(line.Width <= age.Bounds.Width + 1));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("h1")]
    [InlineData("h2")]
    [InlineData("section")]
    public void Display_headings_use_the_bundled_face_and_cover_accented_text(string style)
    {
        var heading = Kit.Text("Résumé · São Paulo · Łódź", style);
        var window = new Window { Content = heading };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var typeface = new Typeface(heading.FontFamily, heading.FontStyle, heading.FontWeight);
            var hunt = Avalonia.Platform.AssetLoader.Exists(new Uri("avares://Ringside/Assets/TitleFonts/Ringside-HUNT.ttf"));
            if (string.Equals(Environment.GetEnvironmentVariable("RingsideRequireHunt"), "true", StringComparison.OrdinalIgnoreCase))
                Assert.True(hunt);
            Assert.StartsWith(hunt ? "Ringside" : "Space Grotesk", typeface.GlyphTypeface.FamilyName);
            Assert.Equal(hunt ? FontWeight.Medium : FontWeight.SemiBold, heading.FontWeight);
            Assert.Equal(heading.FontWeight, typeface.GlyphTypeface.Weight);
            var expectedSpacing = style switch
            {
                "h1" => hunt ? 0.20 : -0.7,
                "h2" => hunt ? 0.20 : -0.35,
                _ => hunt ? 0.30 : -0.15,
            };
            Assert.Equal(expectedSpacing, heading.LetterSpacing);
            foreach (char c in "éãŁóź")
                Assert.True(typeface.GlyphTypeface.TryGetGlyph(c, out _));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Widget_and_quick_panel_keep_instrument_and_command_labels_separate_from_titles()
    {
        var widget = new WidgetView(animate: false);
        widget.Configure(new Settings { View = ViewKind.Card }, ["Claude", "Codex"]);
        widget.Show(Reading.Sample(DateTimeOffset.Now));
        var window = new Window { Content = widget, SizeToContent = SizeToContent.WidthAndHeight };
        var panel = new QuickPanel(new Settings(), new QuickPanel.Actions(
            _ => { }, _ => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, null, null, () => { }));
        window.Show();
        panel.ShowAt(new PixelPoint(200, 200));
        try
        {
            Dispatcher.UIThread.RunJobs();
            var labels = widget.GetVisualDescendants().OfType<TextBlock>().ToArray();
            foreach (string provider in new[] { "Claude", "Codex" })
            {
                var name = Assert.Single(labels, t => t.Text == provider);
                Assert.Equal(Brand.DisplayFace, name.FontFamily);
                Assert.Equal(FontWeight.SemiBold, name.FontWeight);
            }
            var controls = panel.GetVisualDescendants().OfType<TextBlock>().ToArray();
            foreach (string text in new[] { "View", "Show limits as" })
            {
                var caption = Assert.Single(controls, t => t.Text == text);
                Assert.Equal(Brand.TitleFace, caption.FontFamily);
                Assert.Equal(Brand.TitleWeight, caption.FontWeight);
                Assert.Equal(12d, caption.FontSize);
                Assert.Equal(Brand.TitleWeight == FontWeight.Medium ? 0.30 : 0d, caption.LetterSpacing);
                Assert.Single(caption.TextLayout.TextLines);
                Assert.True(caption.TextLayout.Width <= caption.Bounds.Width + 1);
            }
            var action = Assert.Single(controls, t => t.Text == "Keep on top");
            Assert.NotEqual(Brand.TitleFace, action.FontFamily);
        }
        finally { panel.Close(); window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData("Dark")]
    [InlineData("Light")]
    public void Keyboard_focus_draws_a_rounded_ringside_ring(string theme)
    {
        var window = new OnboardingWindow(new DemoHost(new Settings(), Reading.Sample(DateTimeOffset.Now)), Detection.Everything, animate: false)
        {
            RequestedThemeVariant = theme == "Dark" ? ThemeVariant.Dark : ThemeVariant.Light
        };
        window.Show();
        try
        {
            window.GoTo(0);
            Dispatcher.UIThread.RunJobs();
            var next = Assert.IsType<Button>(window.FocusManager?.GetFocusedElement());
            Assert.Contains("primary", next.Classes);
            var ring = Assert.Single(AdornerLayer.GetAdornerLayer(next)!.GetVisualDescendants().OfType<Border>());
            Assert.True(ring.CornerRadius.TopLeft >= 9, "The ring must follow the rounded control inside it.");
            Assert.Equal(2, ring.BorderThickness.Left);
            window.CaptureRenderedFrame(); // the adorner takes the control's size on the next frame
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(new Rect(next.Bounds.Size), ring.Bounds); // anything outside is clipped away
            Assert.True(next.TryFindResource("FocusInk", next.ActualThemeVariant, out var ink));
            Assert.Same(ink, ring.BorderBrush);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Switch_focus_ring_marks_the_track_and_leaves_the_label_clear()
    {
        var toggle = new CheckBox { Classes = { "switch" }, Content = "Smart forecast", Width = 400 };
        var window = new Window { Content = toggle };
        window.Show();
        try
        {
            Assert.True(toggle.Focus(NavigationMethod.Tab));
            Dispatcher.UIThread.RunJobs();
            window.CaptureRenderedFrame();
            Dispatcher.UIThread.RunJobs();
            var ring = AdornerLayer.GetAdornerLayer(toggle)!.GetVisualDescendants().OfType<Border>().First();
            var track = toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "Track");
            Assert.Equal(new Rect(track.TranslatePoint(default, toggle)!.Value, track.Bounds.Size), ring.Bounds);
        }
        finally { window.Close(); }
    }

    [Theory]
    [InlineData("SliderThumbBackground")]
    [InlineData("SliderThumbBackgroundPointerOver")]
    [InlineData("SliderThumbBackgroundPressed")]
    public void Slider_knob_stands_out_on_both_surfaces(string key)
    {
        var thumb = Assert.Single(SurfaceTheme.Solids, s => s.Key == key);
        var panel = Assert.Single(SurfaceTheme.Solids, s => s.Key == "Panel");
        Assert.True(Contrast(thumb.Dark, panel.Dark) >= 3);
        Assert.True(Contrast(thumb.Light, panel.Light) >= 3);

        static double Contrast(string a, string b)
        {
            double x = Luminance(Color.Parse(a)), y = Luminance(Color.Parse(b));
            return (Math.Max(x, y) + 0.05) / (Math.Min(x, y) + 0.05);
        }
        static double Luminance(Color c) => 0.2126 * Linear(c.R) + 0.7152 * Linear(c.G) + 0.0722 * Linear(c.B);
        static double Linear(byte v) => v / 255.0 is var s && s <= 0.04045 ? s / 12.92 : Math.Pow((s + 0.055) / 1.055, 2.4);
    }

    [AvaloniaFact]
    public void Ringside_header_follows_the_surface_without_changing_its_size_or_name()
    {
        var header = Kit.Lockup(110);
        var window = new Window { RequestedThemeVariant = ThemeVariant.Dark, Content = header };
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var dark = header.Source;
            Assert.NotNull(dark);
            Assert.Equal("Ringside", AutomationProperties.GetName(header));
            Assert.Equal(33, header.Height);
            window.RequestedThemeVariant = ThemeVariant.Light;
            Dispatcher.UIThread.RunJobs();
            Assert.NotNull(header.Source);
            Assert.NotSame(dark, header.Source);
            Assert.Equal(33, header.Height);
            Assert.Equal("Ringside", AutomationProperties.GetName(header));
            window.RequestedThemeVariant = ThemeVariant.Dark;
            Dispatcher.UIThread.RunJobs();
            Assert.Same(dark, header.Source);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Welcome_keyboard_reaches_live_reading_then_starts_without_customizing()
    {
        var host = new DemoHost(new Settings { CheckForUpdates = false }, Reading.Sample(DateTimeOffset.Now));
        var window = new OnboardingWindow(host, Detection.Everything, animate: false);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Equal("Check local usage", (window.FocusManager?.GetFocusedElement() as Button)?.Content);
            window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Text?.Contains("Codex · 5-hour", StringComparison.Ordinal) == true);
            Assert.Contains(window.GetVisualDescendants().OfType<Button>(), button => Equals(button.Content, "Customize"));
            Assert.Equal("Start Ringside", (window.FocusManager?.GetFocusedElement() as Button)?.Content);

            window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Assert.False(window.IsVisible);
            Assert.True(host.Settings.OnboardingDone);
            Assert.False(host.Settings.CheckForUpdates);
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [AvaloniaFact]
    public void Setup_and_assistants_match_the_selected_meter_and_drop_hidden_readiness()
    {
        var now = DateTimeOffset.UtcNow;
        var codex = new Snapshot("Codex", null, new[]
        {
            new LimitWindow("5-hour", 41, now.AddHours(1), ResetKind.Exact, false),
            new LimitWindow("Weekly", 63, now.AddDays(1), ResetKind.Exact, false)
        }, now, null, null, "") { Origin = ReadingSource.CodexLog };
        var reading = Reading.Waiting(now) with { Codex = codex };
        var settings = new Settings { Focus = FocusWindow.FiveHour, Fill = FillMode.Used };
        var host = new DemoHost(settings, reading);
        static void Shows(Window window, string prefix) => Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
            text => text.Text?.StartsWith(prefix, StringComparison.Ordinal) == true);
        var setup = new OnboardingWindow(host, Detection.Everything, animate: false);
        setup.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            setup.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
            Shows(setup, "Codex · 5-hour, 41% used");
            var toggle = setup.GetVisualDescendants().OfType<CheckBox>().Single(x => AutomationProperties.GetName(x) == "Codex meter");
            toggle.IsChecked = false;
            Shows(setup, "Codex · Hidden on the meter");
            Shows(setup, "Waiting for a useful reading");
            toggle.IsChecked = true;
            Shows(setup, "First reading ready · one provider");
        }
        finally { setup.Close(); }
        var assistants = new SettingsWindow(host, SettingsWindow.Page.Assistants, animate: false);
        assistants.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Shows(assistants, "Codex · 5-hour, 41% used");
            settings.Focus = FocusWindow.Weekly;
            settings.Fill = FillMode.Left;
            assistants.SettingsChanged();
            Shows(assistants, "Codex · Weekly, 37% left");
            settings.Focus = FocusWindow.FiveHour;
            settings.Fill = FillMode.Used;
            assistants.ShowReading(reading with
            {
                Codex = codex with { Windows = new[] { codex.Windows[0] with { Lapsed = true }, codex.Windows[1] } }
            });
            Shows(assistants, "Codex · Weekly, 63% used");
            assistants.ShowReading(reading with { Now = now.AddHours(1) });
            Shows(assistants, "Codex · 5-hour · Stale reading");
        }
        finally { assistants.Close(); }
    }

    [AvaloniaFact]
    public void Source_setup_distinguishes_checking_waiting_and_ready()
    {
        var now = DateTimeOffset.Now;
        var waiting = Reading.Waiting(now);
        var setup = new SourceSetup(new DemoHost(new Settings(), waiting));
        void Shows(string text) => Assert.Contains(setup.Children.OfType<TextBlock>(), label => label.Text == text);
        setup.ShowReading(null);
        Shows("Checking local usage…");
        setup.ShowReading(waiting);
        Shows("Waiting for a useful reading");
        setup.ShowReading(waiting with
        {
            Codex = Snapshot.Empty("Codex", "Couldn't read the local Codex logs", "") with { Gap = SourceGap.ProviderReadFailed }
        });
        Shows("Codex · Couldn't read the local Codex logs. Choose Reread local usage to try again.");
        setup.ShowReading(Reading.Sample(now));
        Shows("Both providers ready");
    }

    [AvaloniaFact]
    public void Settings_sidebar_arrows_select_the_page_and_stay_out_of_content_controls()
    {
        var host = new DemoHost(new Settings(), Reading.Sample(DateTimeOffset.Now));
        var window = new SettingsWindow(host, SettingsWindow.Page.Look, animate: false);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            void Press(PhysicalKey key)
            {
                window.KeyPressQwerty(key, RawInputModifiers.None);
                if (window.IsVisible) window.KeyReleaseQwerty(key, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
            }
            void Selected(string label)
            {
                var radio = Assert.IsType<RadioButton>(window.FocusManager?.GetFocusedElement());
                Assert.True(radio.IsChecked);
                Assert.Equal(label, AutomationProperties.GetName(radio));
                Assert.Contains(window.GetVisualDescendants().OfType<TextBlock>(),
                    t => t.Classes.Contains("h2") && t.Text == label);
            }
            Selected("Look");
            for (int i = 0; i < 5; i++) Press(PhysicalKey.ArrowDown);
            Press(PhysicalKey.Space);
            Selected("Assistants");
            Assert.Single(window.GetVisualDescendants().OfType<SourceSetup>());
            Press(PhysicalKey.ArrowUp);
            Selected("Claude Code");
            for (int i = 0; i < 4; i++) Press(PhysicalKey.ArrowUp);
            Selected("Look");
            var slider = window.GetVisualDescendants().OfType<Slider>().First();
            Assert.True(slider.Focus(NavigationMethod.Tab));
            Press(PhysicalKey.ArrowDown);
            Assert.Same(slider, window.FocusManager?.GetFocusedElement());
            Press(PhysicalKey.Tab);
            Assert.NotSame(slider, window.FocusManager?.GetFocusedElement());
            Press(PhysicalKey.Escape);
            Assert.False(window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [AvaloniaFact]
    public void Settings_opens_with_its_current_section_focused_and_escape_closes()
    {
        var host = new DemoHost(new Settings(), Reading.Sample(DateTimeOffset.Now));
        var window = new SettingsWindow(host, SettingsWindow.Page.Assistants, animate: false);
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var focused = Assert.IsType<RadioButton>(window.FocusManager?.GetFocusedElement());
            Assert.Equal("Assistants", AutomationProperties.GetName(focused));
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(ViewKind.Pill)]
    [InlineData(ViewKind.Orb)]
    public void Widget_controls_focus_a_named_action_and_allow_keyboard_activation(ViewKind kind)
    {
        int openedSettings = 0;
        var panel = new QuickPanel(new Settings { View = kind }, new QuickPanel.Actions(
            _ => { }, _ => { }, () => { }, () => { }, () => { },
            () => openedSettings++, () => { }, () => { }, null, null, () => { }));
        panel.ShowAt(new PixelPoint(200, 200));
        Dispatcher.UIThread.RunJobs();
        try
        {
            Assert.Equal("Ringside controls", panel.Title);
            var focused = Assert.IsType<Button>(panel.FocusManager?.GetFocusedElement());
            Assert.Equal("Settings...", ControlAutomationPeer.CreatePeerForElement(focused).GetName());
            panel.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, openedSettings);
            Assert.False(panel.IsVisible);
        }
        finally { if (panel.IsVisible) panel.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false, "Hide Ringside")]
    [InlineData(true, "Show Ringside")]
    public void Widget_controls_reach_the_correct_visibility_action_by_tab(bool hidden, string label)
    {
        int toggled = 0;
        var panel = new QuickPanel(new Settings { View = ViewKind.Pill }, new QuickPanel.Actions(
            _ => { }, _ => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => toggled++, null, null, () => { }), widgetHidden: hidden);
        panel.ShowAt(new PixelPoint(200, 200));
        Dispatcher.UIThread.RunJobs();
        try
        {
            string FocusedName() => ControlAutomationPeer.CreatePeerForElement(
                Assert.IsType<Button>(panel.FocusManager?.GetFocusedElement())).GetName();

            Assert.Equal("Settings...", FocusedName());
            panel.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            panel.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.Equal("Refresh now", FocusedName());
            panel.KeyPressQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            panel.KeyReleaseQwerty(PhysicalKey.Tab, RawInputModifiers.None);
            Assert.Equal(label, FocusedName());
            panel.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            panel.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, toggled);
            Assert.False(panel.IsVisible);
        }
        finally { if (panel.IsVisible) panel.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(ViewKind.Pill)]
    [InlineData(ViewKind.Orb)]
    public void Compact_views_name_statuses_and_expose_working_hover_actions(ViewKind kind)
    {
        var view = new WidgetView(animate: false) { ShowHint = true };
        view.Configure(new Settings { View = kind, ShowClaude = false }, new[] { "Codex" });
        var window = new Window { Content = view, Width = 280, Height = 240 };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        try
        {
            var now = DateTimeOffset.Now;
            var fresh = Reading.Sample(now);
            var stale = fresh with { Codex = fresh.Codex with { AsOf = now.AddHours(-2) } };
            var elapsed = fresh with { Codex = fresh.Codex with
            {
                Windows = fresh.Codex.Windows.Select(w => w with { ResetsAt = now.AddMinutes(-1) }).ToArray()
            } };
            var unavailable = fresh with { Codex = fresh.Codex with { AsOf = null } };
            var readFailed = fresh with
            {
                Codex = Snapshot.Empty("Codex", "Couldn't read Codex usage", "") with { Gap = SourceGap.ProviderReadFailed }
            };
            var cases = new[]
            {
                (Reading.Waiting(now), "Waiting"), (stale, "Stale"), (elapsed, "Reset passed"),
                (unavailable, "Unavailable"), (readFailed, "Unavailable")
            };
            foreach (var (reading, status) in cases)
            {
                view.Show(reading);
                Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(),
                    text => ControlAutomationPeer.CreatePeerForElement(text).GetName() == $"Codex: {status}" &&
                        text.Inlines?.OfType<Run>().Any(run => run.Text == status) == true);
            }
            view.Show(fresh);
            var freshLabel = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(),
                text => text.Inlines?.OfType<Run>().Any(run => run.Text == "%") == true);
            var freshName = ControlAutomationPeer.CreatePeerForElement(freshLabel).GetName();
            Assert.StartsWith("Codex: ", freshName);
            Assert.EndsWith("% used", freshName);

            Assert.Contains(view.GetVisualDescendants().OfType<Control>(),
                control => ToolTip.GetTip(control) is string tip && tip.Contains("Double-click to switch views."));
            int activated = 0;
            view.SettingsRequested += () => activated++;
            view.CycleViewRequested += () => activated++;
            view.HideRequested += () => activated++;
            view.ShowControls(true);
            Dispatcher.UIThread.RunJobs();
            var meter = view.GetVisualDescendants().OfType<RingGauge>().First().GetVisualAncestors().OfType<Border>().First();
            var meterBottom = meter.TranslatePoint(new Point(0, meter.Bounds.Height), view);
            Assert.NotNull(meterBottom);
            foreach (var name in new[] { "Settings", "Switch view (or double-click)", "Hide" })
            {
                var button = Assert.Single(view.GetVisualDescendants().OfType<Button>(),
                    control => control.IsVisible && AutomationProperties.GetName(control) == name);
                var glyph = Assert.IsType<IconGlyph>(button.Content);
                var glyphCenter = glyph.TranslatePoint(new Point(glyph.Bounds.Width / 2, glyph.Bounds.Height / 2), button);
                Assert.NotNull(glyphCenter);
                Assert.InRange(glyphCenter.Value.X, button.Bounds.Width / 2 - 0.5, button.Bounds.Width / 2 + 0.5);
                Assert.InRange(glyphCenter.Value.Y, button.Bounds.Height / 2 - 0.5, button.Bounds.Height / 2 + 0.5);
                var buttonTop = button.TranslatePoint(default, view);
                Assert.NotNull(buttonTop);
                Assert.True(buttonTop.Value.Y >= meterBottom.Value.Y);
                var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
                Assert.NotNull(center);
                window.MouseMove(center.Value);
                window.MouseDown(center.Value, MouseButton.Left);
                window.MouseUp(center.Value, MouseButton.Left);
            }
            Assert.Equal(3, activated);
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Reduced_motion_disables_control_and_gauge_transitions_and_unavailable_clears_the_gauge()
    {
        var app = Application.Current!;
        UiMotion.Apply(app, reduce: true);
        var checkbox = Kit.Switch("Example", null, false, _ => { });
        var view = new WidgetView { Interactive = false };
        view.Configure(new Settings { View = ViewKind.Pill }, ["Codex"]);
        var window = new Window { Content = new StackPanel { Children = { checkbox, view } } };
        try
        {
            window.Show();
            Dispatcher.UIThread.RunJobs();
            var knob = Assert.Single(checkbox.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>(),
                shape => shape.Name == "Knob");
            Assert.Equal(TimeSpan.Zero,
                Assert.IsType<Avalonia.Animation.TransformOperationsTransition>(Assert.Single(knob.Transitions!)).Duration);
            var gauge = Assert.Single(view.GetVisualDescendants().OfType<RingGauge>());
            Assert.False(gauge.Animate);

            var now = DateTimeOffset.UtcNow;
            var fresh = Reading.Sample(now);
            view.Show(fresh);
            Assert.True(gauge.HasReading);
            Assert.True(gauge.Value > 0);
            view.Show(fresh with { Codex = fresh.Codex with { AsOf = now.AddHours(-2) } });
            Assert.False(gauge.HasReading);
            Assert.Equal(0, gauge.Value);
            Assert.Contains("Codex · unavailable", TrayArt.Tooltip(fresh with
            {
                Codex = Snapshot.Empty("Codex", "", "") with { Gap = SourceGap.ProviderReadFailed }
            }, new Settings()));
            UiMotion.Apply(app, reduce: false);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(UiMotion.Duration(125),
                Assert.IsType<Avalonia.Animation.TransformOperationsTransition>(Assert.Single(knob.Transitions!)).Duration);
        }
        finally
        {
            window.Close();
            UiMotion.Apply(app, reduce: false);
        }
    }

    [AvaloniaFact]
    public void System_theme_updates_shared_brushes_and_preserves_text_contrast()
    {
        var app = Application.Current!;
        var original = app.RequestedThemeVariant;
        var brush = Brand.Fg3Brush;
        try
        {
            app.RequestedThemeVariant = ThemeVariant.Dark;
            var darkInk = ((ISolidColorBrush)brush).Color;
            CheckTheme(app);

            app.RequestedThemeVariant = ThemeVariant.Light;
            Assert.Same(brush, Brand.Fg3Brush);
            Assert.NotEqual(darkInk, ((ISolidColorBrush)brush).Color);
            CheckTheme(app);
        }
        finally { app.RequestedThemeVariant = original; }
    }

    static void CheckTheme(Application app)
    {
        Color Solid(string name) => ((ISolidColorBrush)app.FindResource(name)!).Color;
        Color[] Stops(string name) => ((GradientBrush)app.FindResource(name)!).GradientStops.Select(s => s.Color).ToArray();
        Assert.True(Contrast(Solid("PrimaryInk"), Solid("PrimaryFill")) >= 4.5);
        foreach (var surface in Stops("CardFill").Concat(Stops("StageFill")).Append(Solid("TipFill")))
            foreach (var ink in new[] { "Fg1", "Fg2", "Fg3", "FoundInk", "ForecastInk", "AlertInk", "LinkInk" })
                Assert.True(Contrast(Solid(ink), surface) >= 4.5, $"{ink} on {surface} in {app.ActualThemeVariant}");
    }

    static double Contrast(Color a, Color b)
    {
        static double Luminance(Color color)
        {
            static double Linear(byte value)
            {
                double v = value / 255.0;
                return v <= 0.04045 ? v / 12.92 : Math.Pow((v + 0.055) / 1.055, 2.4);
            }
            return 0.2126 * Linear(color.R) + 0.7152 * Linear(color.G) + 0.0722 * Linear(color.B);
        }
        return (Math.Max(Luminance(a), Luminance(b)) + 0.05) / (Math.Min(Luminance(a), Luminance(b)) + 0.05);
    }
}
