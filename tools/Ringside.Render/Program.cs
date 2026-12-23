using System;
using System.Collections.Generic;
using System.IO;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Threading;
using Ringside.Ui;

namespace Ringside.Render;

/// <summary>
/// Draws Ringside's windows with sample data straight to PNG: README images, release notes
/// and the frames of the demo GIF. Usage: Ringside.Render &lt;out dir&gt; [stills|frames|all|review|typography] [light|dark]
/// </summary>
static class Program
{
    static readonly DateTimeOffset Now = new(2026, 10, 15, 14, 20, 0, TimeSpan.FromHours(-7));
    static string _out = ".";

    static int Main(string[] args)
    {
        _out = Path.GetFullPath(args.Length > 0 ? args[0] : "renders");
        string what = args.Length > 1 ? args[1] : "all";
        Directory.CreateDirectory(_out);
        // Keep the renders away from the user's own settings.
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", Path.Combine(Path.GetTempPath(), "ringside-render"));
        App.RenderOnly = true;

        AppBuilder.Configure<App>()
            .UseSkia()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            .SetupWithoutStarting();

        if (args.Length > 2)
            Application.Current!.RequestedThemeVariant = args[2] == "dark" ? ThemeVariant.Dark : ThemeVariant.Light;
        if (what is "all" or "stills") Stills();
        if (what is "all" or "frames") Frames();
        if (what is "all" or "stills") Social();
        if (what == "review") Review();
        if (what == "typography")
        {
            var face = new Typeface(Brand.TitleFace, FontStyle.Normal, Brand.TitleWeight).GlyphTypeface;
            Console.WriteLine($"Title face: {face.FamilyName} {(int)face.Weight}");
            var sample = Reading.Sample(Now);
            foreach (var kind in Enum.GetValues<ViewKind>())
                Save("instrument-" + kind.ToString().ToLowerInvariant(), Desk(Widget(Look(s => s.View = kind), sample)));
            Windows(sample, sample, Enum.GetValues<SettingsWindow.Page>());
            Social();
        }
        Console.WriteLine("rendered to " + _out);
        return 0;
    }

    static void Review()
    {
        var fresh = Reading.Sample(Now);
        var missing = fresh with
        {
            Codex = Snapshot.Empty("Codex", "Couldn't read the local Codex logs", "") with { Gap = SourceGap.ProviderReadFailed }
        };

        foreach (var view in Enum.GetValues<ViewKind>())
        {
            var settings = Look(s => s.View = view);
            Control Meter(Reading reading)
            {
                var widget = new WidgetView(animate: false);
                widget.Configure(settings, ["Claude", "Codex"]);
                widget.Show(reading);
                widget.ShowControls(true);
                return Desk(widget);
            }
            Save("controls-" + view.ToString().ToLowerInvariant(), Meter(fresh));
            Save("unavailable-" + view.ToString().ToLowerInvariant(), Meter(missing));
        }

        string[] symbols =
        [
            "gear", "close", "pin", "pinoff", "views", "split", "combine", "hide",
            "show", "hideview", "refresh", "check", "drag", "bell", "spark", "terminal",
            "connection", "palette", "info", "sliders", "through", "recenter", "power",
        ];
        var gallery = new WrapPanel { Width = 520, ItemWidth = 64, ItemHeight = 52 };
        foreach (var name in symbols)
        {
            var tile = new StackPanel { HorizontalAlignment = HorizontalAlignment.Center, Spacing = 2 };
            tile.Children.Add(new Button { Classes = { "icon" }, Content = Brand.Icon(name), HorizontalAlignment = HorizontalAlignment.Center });
            tile.Children.Add(new TextBlock { Text = name, HorizontalAlignment = HorizontalAlignment.Center, FontSize = 10, Foreground = Brand.Fg2Brush });
            gallery.Children.Add(tile);
        }
        Save("control-icons", Desk(new Border
        {
            Background = Kit.Res("Panel"), CornerRadius = new CornerRadius(12), Padding = new Thickness(14),
            Child = gallery,
        }));
        foreach (var page in Enum.GetValues<SettingsWindow.Page>())
        {
            var settings = new SettingsWindow(new DemoHost(Look(), fresh), page, animate: false);
            Save("settings-" + page.ToString().ToLowerInvariant(), Desk(Detach(settings)));
            settings.Close();
        }
        UpdateStates(fresh);
    }

    /// <summary>The update card in each state, and About as the Microsoft Store edition shows it.</summary>
    static void UpdateStates(Reading reading)
    {
        static Toast.Choice Pick(string label, bool primary = false) => new(label, () => { }, primary);
        Toast[] cards =
        [
            new("Ringside 2.9.3 is available", "Ringside downloads it, then restarts. Your settings stay as they are.", Brand.Accent, null, Pick("Update", true), Pick("Later")),
            new("A new Ringside is ready", "Choose Update on its Microsoft Store page. Your settings stay as they are.", Brand.Accent, null, Pick("Open Store page", true), Pick("Later")),
            new("Updating to Ringside 2.9.3", "43% downloaded", Brand.Accent, null),
            new("Ringside was not updated", "The update didn't finish. Try again, or get it from the downloads.", Brand.Accent, null, Pick("Try again", true), Pick("Downloads")),
        ];
        cards[2].Say("Updating to Ringside 2.9.3", "43% downloaded", 43, null);
        var stack = new StackPanel { Spacing = 14 };
        foreach (var card in cards) { stack.Children.Add(Detach(card)); card.Close(); }
        Save("update-cards", Desk(stack));

        var about = SettingsWindow.AboutPage(new DemoHost(Look(), reading), storePackage: true);
        Save("about-store", Desk(new Border { Background = Kit.Res("Panel"), CornerRadius = new CornerRadius(12), Padding = new Thickness(24), Width = 560, Child = about }));
    }

    // ---- stills -----------------------------------------------------------------------

    static Settings Look(Action<Settings>? edit = null)
    {
        var s = new Settings { OnboardingDone = true, HintShown = true };
        edit?.Invoke(s);
        s.Normalize();
        return s;
    }

    static WidgetView Widget(Settings s, Reading r, params string[] providers)
    {
        var v = new WidgetView(animate: false) { Interactive = false };
        v.Configure(s, providers.Length == 0 ? new[] { "Claude", "Codex" } : providers);
        v.Show(r);
        return v;
    }

    static void Stills()
    {
        var r = Reading.Sample(Now);
        var hot = Reading.Sample(Now, claude: 93, codex: 78, claudeRunsOut: null);
        var climbing = Reading.Sample(Now, claude: 81, claudeRunsOut: Now.AddMinutes(52));

        Save("widget-card", Desk(Widget(Look(), climbing)));
        Save("widget-card-left", Desk(Widget(Look(s => s.Fill = FillMode.Left), r)));
        Save("widget-bars", Desk(Widget(Look(s => s.Gauge = GaugeStyle.Bar), r)));
        Save("widget-bars-left", Desk(Widget(Look(s => { s.Gauge = GaugeStyle.Bar; s.Fill = FillMode.Left; }), r)));
        Save("widget-pill", Desk(Widget(Look(s => s.View = ViewKind.Pill), r)));
        Save("widget-orb", Desk(Widget(Look(s => s.View = ViewKind.Orb), r)));
        Save("widget-alert", Desk(Widget(Look(), hot)));
        Save("widget-traffic", Desk(Widget(Look(s => { s.View = ViewKind.Orb; s.Colors = ColorMode.TrafficLight; }), r)));

        // Every view side by side, and the colors at work.
        Save("views", Desk(Row(
            Widget(Look(), r),
            new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 0, Children = { Widget(Look(s => s.View = ViewKind.Orb), r), Widget(Look(s => s.View = ViewKind.Pill), r) } })));
        Save("used-vs-left", Desk(Row(Widget(Look(s => s.View = ViewKind.Orb), r), Widget(Look(s => { s.View = ViewKind.Orb; s.Fill = FillMode.Left; }), r))));
        Save("colors", Desk(Row(
            Widget(Look(s => { s.View = ViewKind.Orb; s.ClaudeColor = "#8B7CF6"; s.CodexColor = "#4EA8F5"; }), r),
            Widget(Look(s => { s.View = ViewKind.Orb; s.ClaudeColor = "#EF5D8C"; s.CodexColor = "#E2B53C"; }), r),
            Widget(Look(s => { s.View = ViewKind.Orb; s.Colors = ColorMode.TrafficLight; }), r))));
        Save("split", Desk(Row(
            Widget(Look(s => s.View = ViewKind.Orb), r, "Claude"),
            new Border { Width = 70 },
            Widget(Look(s => s.View = ViewKind.Orb), r, "Codex"))));

        // Live Claude limits: Claude Code's three homes feeding the meter.
        Save("live-limits", Desk(Art.LiveSurfaces(FillMode.Used, Widget(Look(s => s.View = ViewKind.Orb), r)), pad: 34));

        // Transparent cut-outs for the social card.
        Save("orb-clear", Widget(Look(s => s.View = ViewKind.Orb), r));
        Save("card-clear", Widget(Look(), r));

        Windows(r, climbing, [SettingsWindow.Page.Look, SettingsWindow.Page.Colors, SettingsWindow.Page.Alerts, SettingsWindow.Page.ClaudeCode, SettingsWindow.Page.About]);
    }

    static void Windows(Reading r, Reading climbing, SettingsWindow.Page[] pages)
    {
        for (int i = 0; i < 8; i++)
        {
            var o = new OnboardingWindow(new DemoHost(Look(s => s.OnboardingDone = false), r), Detection.Everything, i, animate: false);
            Save($"onboarding-{i + 1}", Desk(Detach(o)));
            o.Close();
        }
        foreach (var page in pages)
        {
            var w = new SettingsWindow(new DemoHost(Look(), climbing), page, animate: false);
            Save("settings-" + page.ToString().ToLowerInvariant(), Desk(Detach(w)));
            w.Close();
        }
        var panel = new QuickPanel(Look(), new QuickPanel.Actions(_ => { }, _ => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, null, null, () => { }, Providers: () => { }, ResetPosition: () => { }));
        Save("quick-panel", Desk(Detach(panel)));
        var toast = new Toast("Claude 5-hour limit may run out soon", "At this pace it runs out around 3:12 PM, before it resets at 4:34 PM.", Brand.ToColor(Palette.Amber), null);
        Save("toast", Desk(Detach(toast)));
        var updated = new Toast("Ringside updated to 2.0.3", "Click to see what's new.", Brand.Accent, null);
        Save("toast-updated", Desk(Detach(updated)));
    }

    /// <summary>Takes a window's content out so it can be drawn on the backdrop.</summary>
    static Control Detach(Window w)
    {
        var c = (Control)w.Content!;
        w.Content = null;
        return c;
    }

    static Control Scaled(Control c, double scale) => new LayoutTransformControl { LayoutTransform = new ScaleTransform(scale, scale), Child = c };

    static Control Row(params Control[] items)
    {
        var p = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var i in items) p.Children.Add(i);
        return p;
    }

    /// <summary>A dark desktop-like backdrop, so the soft shadows read like they do on screen.</summary>
    static Control Desk(Control content, double pad = 26) => new Border
    {
        Background = new LinearGradientBrush
        {
            StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
            GradientStops = { new GradientStop(Color.Parse("#2A2540"), 0), new GradientStop(Color.Parse("#14141B"), 0.55), new GradientStop(Color.Parse("#0F1A1A"), 1) },
        },
        Padding = new Thickness(pad),
        Child = content,
    };

    static void Save(string name, Control content, double scale = 2)
    {
        var path = Path.Combine(_out, name + ".png");
        Capture(content, scale, path);
        Console.WriteLine(path);
    }

    static void Capture(Control content, double scale, string path, Size? frameSize = null)
    {
        // The demo stage is fixed. Avoid allocating a 6000-square surface for every frame.
        // Natural-size stills need a layout pass before the final screen capture.
        var scaled = new LayoutTransformControl
        {
            LayoutTransform = new ScaleTransform(scale, scale), Child = content,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Top,
        };
        var host = new Window
        {
            Width = frameSize?.Width ?? 2560, Height = frameSize?.Height ?? 2160,
            SystemDecorations = SystemDecorations.None,
            Background = Brushes.Transparent,
            Content = scaled,
        };
        host.Show();
        Pump();
        if (frameSize is null)
        {
            var size = scaled.Bounds.Size;
            host.Width = Math.Ceiling(size.Width);
            host.Height = Math.Ceiling(size.Height);
            Pump();
        }
        using var frame = host.CaptureRenderedFrame() ?? throw new InvalidOperationException("Unable to capture " + path);
        frame.Save(path);
        host.Content = null;
        host.Close();
    }

    static void Pump()
    {
        for (int i = 0; i < 3; i++)
        {
            Dispatcher.UIThread.RunJobs();
            AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        }
    }

    // ---- animation frames -------------------------------------------------------------

    /// <summary>
    /// The demo GIF: rings climb, the meter switches views, flips to "left", recolors, splits
    /// apart and joins again. Frames are numbered; tools/make-media.py assembles them.
    /// </summary>
    static void Frames()
    {
        var dir = Path.Combine(_out, "frames");
        Directory.CreateDirectory(dir);
        int n = 0;
        string caption = "";
        double contentScale = 1.2;
        void Frame(Control c)
        {
            var label = new TextBlock
            {
                Text = caption, FontSize = 15, FontWeight = FontWeight.Medium, Foreground = Brand.Fg2Brush,
                HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 14),
            };
            var scaled = new LayoutTransformControl { LayoutTransform = new ScaleTransform(contentScale, contentScale), Child = c, ClipToBounds = false };
            var stage = new Grid { Width = 600, Height = 330, RowDefinitions = new RowDefinitions("*,Auto"), Children = { Center(scaled), label } };
            Grid.SetRow(label, 1);
            const double padding = 26, scale = 1.5;
            Capture(Desk(stage, padding), scale, Path.Combine(dir, $"f{n++:000}.png"),
                new Size((stage.Width + 2 * padding) * scale, (stage.Height + 2 * padding) * scale));
        }
        static Control Center(Control c) { c.HorizontalAlignment = HorizontalAlignment.Center; c.VerticalAlignment = VerticalAlignment.Center; return c; }
        static double Ease(double t) => 1 - Math.Pow(1 - t, 3);

        // 1. Card: usage climbs from nothing.
        caption = "Your Claude and Codex limits, always in view";
        for (int i = 0; i <= 12; i++)
        {
            double t = Ease(i / 12.0);
            Frame(Widget(Look(), Reading.Sample(Now, claude: 42 * t, codex: 18 * t, claudeWeek: 31 * t, codexWeek: 12 * t)));
        }
        Hold(Frame, () => Widget(Look(), Reading.Sample(Now)), 8);

        // 2. Flip units without interpolating through invented readings or switching windows.
        caption = "Fill up, or drain like a tank";
        Hold(Frame, () => Widget(Look(x => x.Fill = FillMode.Left), Reading.Sample(Now)), 11);

        // 3. Views: pill, then the orb.
        caption = "Three views: card, pill and orb";
        Hold(Frame, () => Widget(Look(x => x.View = ViewKind.Pill), Reading.Sample(Now)), 8);
        for (int i = 0; i <= 10; i++)
        {
            double t = Ease(i / 10.0);
            Frame(Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now, claude: 42 * t, codex: 18 * t,
                claudeWeek: 31 * t, codexWeek: 12 * t)));
        }
        Hold(Frame, () => Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now)), 6);

        // 4. Colors.
        caption = "Your colors";
        foreach (var (c1, c2) in new[] { ("#8B7CF6", "#4EA8F5"), ("#EF5D8C", "#E2B53C"), ("#4EA8F5", "#8CCB45") })
            Hold(Frame, () => Widget(Look(x => { x.View = ViewKind.Orb; x.ClaudeColor = c1; x.CodexColor = c2; }), Reading.Sample(Now)), 5);

        // 5. Split apart, then join.
        caption = "Split them apart, snap them together";
        for (int i = 0; i <= 8; i++)
        {
            double gap = 120 * Ease(i / 8.0);
            Frame(Row(Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now), "Claude"), new Border { Width = gap }, Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now), "Codex")));
        }
        Hold(Frame, () => Row(Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now), "Claude"), new Border { Width = 120 }, Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now), "Codex")), 6);
        Hold(Frame, () => Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now)), 6);

        // 6. The forecast.
        caption = "A forecast when your pace could hit the limit";
        Hold(Frame, () => Widget(Look(), Reading.Sample(Now, claude: 81, claudeRunsOut: Now.AddMinutes(52))), 10);

        // Keep the example source chips and meter on the same observation.
        caption = "Optional Claude Code connection";
        contentScale = 1.08;
        Hold(Frame, () => Art.LiveSurfaces(FillMode.Used, Scaled(Widget(Look(x => x.View = ViewKind.Orb), Reading.Sample(Now)), 0.55), 118), 12);
        Console.WriteLine($"{n} frames in {dir}");
    }

    /// <summary>GitHub's social preview, 1280x640, drawn from the real controls.</summary>
    static void Social()
    {
        var r = Reading.Sample(Now);
        var lockup = Kit.Lockup(250, alwaysDark: true);
        lockup.Margin = new Thickness(-7, 0, 0, 34);
        var left = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(80, 0, 0, 10), Width = 610,
            Children =
            {
                lockup,
                new TextBlock
                {
                    Text = "Claude Code\n& Codex limits", FontFamily = Brand.TitleFace,
                    FontSize = 76, FontWeight = Brand.TitleWeight, LetterSpacing = Brand.SocialTracking,
                    Foreground = Brand.Fg1Brush, Margin = new Thickness(-4, 0, 0, 18),
                },
                new TextBlock
                {
                    Text = "See what’s left and when it resets.",
                    FontSize = 34, FontWeight = FontWeight.Medium, LineHeight = 48, LetterSpacing = -0.35,
                    Foreground = new SolidColorBrush(Color.Parse("#BEC1C9")),
                },
            },
        };
        var widgets = new Border
        {
            Margin = new Thickness(0, 0, 29, 0), HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Center, Child = Scaled(Widget(Look(s => s.Fill = FillMode.Left), r), 1.85),
        };
        var card = new Grid
        {
            Width = 1280, Height = 640, ClipToBounds = true,
            Background = new LinearGradientBrush
            {
                StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative), EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
                GradientStops = { new GradientStop(Color.Parse("#2C2646"), 0), new GradientStop(Color.Parse("#16161D"), 0.55), new GradientStop(Color.Parse("#0E1716"), 1) },
            },
            Children = { left, widgets },
        };
        Save("social-card", card, scale: 1);
    }

    static void Hold(Action<Control> frame, Func<Control> make, int count)
    {
        for (int i = 0; i < count; i++) frame(make());
    }
}
