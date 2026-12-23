using System;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Ringside.Platform;
using Ringside.Ui;

namespace Ringside;

/// <summary>
/// Settings: a sidebar of sections and a live preview on top that redraws the meter the
/// moment anything changes.
/// </summary>
public sealed class SettingsWindow : CardWindow
{
    public enum Page { Look, Colors, Alerts, Behavior, ClaudeCode, About, Assistants, Providers, WhatsNew, Licenses }

    readonly IHost _host;
    readonly bool _animate;
    Settings S => _host.Settings;
    readonly StackPanel _previewRow = new() { Orientation = Orientation.Horizontal, Spacing = 4, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly TextBlock _sampleNote = new() { FontSize = 10.5, Foreground = Brand.Fg3Brush, HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 14, 10) };
    readonly ContentControl _page = new();
    readonly TextBlock _pageTitle = new() { Classes = { "h2" }, FontSize = 22, LetterSpacing = Brand.PageTracking };
    Page _current;
    Reading? _reading;
    SourceSetup? _connections;
    readonly Control _stage;
    readonly ScrollViewer _scroll;
    double _pageHeight = 592;
    readonly RadioButton? _providers;
    readonly RadioButton? _about;

    public SettingsWindow(IHost host, Page start = Page.Look, bool animate = true) : base(880, 18)
    {
        _host = host;
        _animate = animate;
        Title = "Ringside Settings";
        ShowInTaskbar = true;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;

        var nav = new StackPanel { Spacing = 0 };
        nav.Children.Add(new StackPanel
        {
            Margin = new Thickness(8, 0, 0, 14),
            Children =
            {
                Kit.Lockup(112),
                new TextBlock { Text = "Settings", FontSize = 11, Foreground = Brand.Fg3Brush, Margin = new Thickness(32, 0, 0, 0) },
            },
        });
        RadioButton? initial = null;
        // What's new and the licences are pages inside About.
        var startTab = IsInsideAbout(start) ? Page.About : start;
        foreach (var (page, icon, label) in new[]
                 {
                     (Page.Look, "views", "Look"), (Page.Colors, "palette", "Colors"), (Page.Alerts, "bell", "Alerts"),
                     (Page.Behavior, "sliders", "Behavior"), (Page.ClaudeCode, "terminal", "Claude Code"),
                     (Page.Assistants, "connection", "Assistants"), (Page.Providers, "views", "Providers"),
                     (Page.About, "info", "About"),
                 })
        {
            var rb = new RadioButton
            {
                Classes = { "nav" }, GroupName = "nav", IsChecked = page == startTab,
                Content = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Spacing = 10,
                    Children = { Brand.Icon(icon, 16), new TextBlock { Text = label, FontFamily = Brand.ModuleFace, FontWeight = FontWeight.Medium, LetterSpacing = Brand.ModuleTracking, VerticalAlignment = VerticalAlignment.Center } },
                },
            };
            AutomationProperties.SetName(rb, label);
            if (page == startTab) initial = rb;
            if (page == Page.Providers) _providers = rb;
            if (page == Page.About)
            {
                _about = rb;
                MarkUpdate(rb, (StackPanel)rb.Content);
            }
            var p = page;
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) Go(p); };
            nav.Children.Add(rb);
        }
        var sections = nav.Children.OfType<RadioButton>().ToArray();
        nav.KeyDown += (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None || e.Key is not (Key.Up or Key.Down) ||
                e.Source is not RadioButton current) return;
            int index = Array.IndexOf(sections, current);
            if (index < 0) return;
            int offset = e.Key == Key.Down ? 1 : -1;
            var next = sections[(index + offset + sections.Length) % sections.Length];
            e.Handled = true;
            next.IsChecked = true;
            next.Focus(NavigationMethod.Directional);
        };
        var version = new TextBlock { Text = "Version " + Updates.CurrentVersion, FontSize = 11, Foreground = Brand.Fg3Brush, Margin = new Thickness(10, 0, 0, 4), VerticalAlignment = VerticalAlignment.Bottom };
        var sidebar = new Grid
        {
            RowDefinitions = new RowDefinitions("*,Auto"),
            Children = { new ScrollViewer { Content = nav }, version },
        };
        Grid.SetRow(version, 1);
        var sideBorder = new Border
        {
            Background = Kit.Res("Sidebar"),
            BorderBrush = Kit.Res("Hairline"), BorderThickness = new Thickness(0, 0, 1, 0),
            Padding = new Thickness(12, 18, 12, 14), Child = sidebar,
            CornerRadius = new CornerRadius(18, 0, 0, 18),
        };

        var close = new Button { Classes = { "icon" }, Content = Brand.Icon("close"), Focusable = true, HorizontalAlignment = HorizontalAlignment.Right };
        AutomationProperties.SetName(close, "Close");
        close.Click += (_, _) => Close();
        var titleBar = new Grid { Height = 40, Background = Brushes.Transparent, Children = { _pageTitle, close } };
        _pageTitle.VerticalAlignment = VerticalAlignment.Center;
        titleBar.PointerPressed += (_, e) => { if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) BeginMoveDrag(e); };

        // The preview shrinks to fit when a view is taller than the stage.
        var fit = new Viewbox { Stretch = Stretch.Uniform, StretchDirection = StretchDirection.DownOnly, Child = _previewRow, Margin = new Thickness(6, 4, 6, 18) };
        _stage = Kit.Stage(new Grid { Children = { fit, _sampleNote } }, 236);
        // The scroll bar sits in the 14 px gutter right of the page. The gutter is padding on the
        // content itself: the viewer's own Padding does not narrow its content, which let the
        // text run under the window's edge.
        _scroll = new ScrollViewer { Content = new Border { Padding = new Thickness(0, 0, 14, 0), Child = _page }, Height = 356, Margin = new Thickness(0, 14, -14, 0) };

        var right = new StackPanel { Margin = new Thickness(22, 10, 22, 18), Children = { titleBar, _stage, _scroll } };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("200,*"), Children = { sideBorder, right } };
        Grid.SetColumn(right, 1);
        Card.Child = grid;
        FitDialog(FitSettings);

        KeyDown += (_, e) =>
        {
            if (e.Key != Key.Escape) return;
            e.Handled = true;
            Close();
        };
        if (initial is not null) FocusOnOpen(initial);
        ShowReading(host.Last);
        Go(start);
    }

    /// <summary>Keep connection status and the preview on the same poll, including empty results.</summary>
    public void ShowReading(Reading? r)
    {
        _connections?.ShowReading(r);
        _reading = r ?? Reading.Waiting(DateTimeOffset.Now);
        _sampleNote.Text = _host.Demo ? "" : "Live preview";
        BuildPreview();
    }

    /// <summary>Called after any change: the preview redraws, the open page stays as it is.</summary>
    public void SettingsChanged() => ShowReading(_host.Last);

    void BuildPreview()
    {
        _previewRow.Children.Clear();
        var groups = S.Split && S.ShowClaude && S.ShowCodex ? new[] { new[] { "Claude" }, new[] { "Codex" } } : new[] { new[] { "Claude", "Codex" } };
        foreach (var g in groups)
        {
            var v = new WidgetView(_animate) { Interactive = false };
            v.Configure(S, g);
            if (_reading is not null) v.Show(_reading);
            _previewRow.Children.Add(v);
        }
    }

    internal void ShowProviders() => SelectTab(_providers);
    internal void ShowAbout() => SelectTab(_about);

    internal void ShowWhatsNew()
    {
        if (_about is { IsChecked: not true }) _about.IsChecked = true;
        Go(Page.WhatsNew);
    }

    static bool IsInsideAbout(Page page) => page is Page.WhatsNew or Page.Licenses;

    // A small dot beside About for as long as an update is waiting, however often the notice was closed.
    void MarkUpdate(RadioButton tab, StackPanel label)
    {
        if (_host.Updates is not { } updates) return;
        var dot = Kit.Dot(Brand.Accent);
        label.Children.Add(dot);
        void Refresh()
        {
            dot.IsVisible = updates.Available;
            AutomationProperties.SetName(tab, updates.Available ? "About, update ready" : "About");
        }
        updates.Changed += Refresh;
        Closed += (_, _) => updates.Changed -= Refresh;
        Refresh();
    }

    static void SelectTab(RadioButton? tab)
    {
        if (tab is null) return;
        tab.IsChecked = true;
        tab.Focus(NavigationMethod.Tab);
    }

    internal void FitSettings(Size card)
    {
        Card.Width = Math.Min(880, card.Width);
        Card.Height = Math.Min(676, card.Height);
        _pageHeight = Math.Max(1, Card.Height - 84);
        _stage.Height = Math.Clamp(_pageHeight - 356, 128, 236);
        // Most pages contain fixed-width segmented controls. Permit horizontal
        // scrolling only if the available width cannot fit those controls.
        _scroll.HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto;
        SizePage(_current);
    }

    void SizePage(Page page)
    {
        bool words = page is Page.Providers or Page.About || IsInsideAbout(page);
        _stage.IsVisible = !words && _pageHeight >= 304;
        _scroll.Height = _stage.IsVisible ? _pageHeight - _stage.Height : _pageHeight;
        _page.Width = Math.Max(words ? 400 : 590, Card.Width - 246);
    }

    void Go(Page page)
    {
        _current = page;
        _connections = null;
        SizePage(page);
        _scroll.Offset = default;
        (_pageTitle.Text, _page.Content) = page switch
        {
            Page.Colors => ("Colors", (Control)ColorsPage()),
            Page.Alerts => ("Alerts", AlertsPage()),
            Page.Behavior => ("Behavior", BehaviorPage()),
            Page.ClaudeCode => ("Claude Code", ClaudeCodePage()),
            Page.Assistants => ("Assistants", AssistantsPage()),
            Page.Providers => ("Providers", new ProvidersPage(_host.Demo ? null : Paths.Data, host: _host)),
            Page.About => ("About", AboutPage(_host, StorePackage.IsPackaged, Go)),
            Page.WhatsNew => ("What's new", WhatsNewPage(Changelog.Parse(AppInfo.Changelog()), Updates.CurrentVersion, () => Go(Page.About))),
            Page.Licenses => ("License and notices", LicensesPage(() => Go(Page.About))),
            _ => ("Look", LookPage()),
        };
    }

    void Set(Action<Settings> edit) => _host.Change(edit);

    Control AssistantsPage()
    {
        _connections = new SourceSetup(_host);
        var content = new StackPanel { Spacing = 9, Children = { _connections } };
        content.Children.Add(Kit.Section("The ringside command"));
        content.Children.Add(Kit.Text("Any assistant on this computer can read your limits with ringside usage: one short line per limit, from Ringside's local cache, with no network calls. Assistants learn it by running ringside skill once.", "body"));
        var cliFeedback = Kit.Text("", "hint");
        string? cliTarget = Os.IsWindows ? null : Os.IsTranslocated ? null
            : Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : Os.AppExecutable;
        CheckBox? cliSwitch = null;
        cliSwitch = Kit.Switch("Add the ringside command",
            Os.IsWindows ? "Adds Ringside's command folder to your PATH for new terminals. Turning it off removes it."
                : "Writes ~/.local/bin/ringside for new terminals. Turning it off removes it.",
            !_host.Demo && CliCommand.IsEnabled(), on =>
            {
                if (_host.Demo) return;
                if (!on) { CliCommand.Disable(); cliFeedback.Text = ""; return; }
                if (CliCommand.Enable(cliTarget)) { cliFeedback.Text = ""; return; }
                cliFeedback.Text = "Could not add the command.";
                cliSwitch!.IsChecked = false;
            });
        if (!StorePackage.IsPackaged)
        {
            content.Children.Add(cliSwitch);
            content.Children.Add(cliFeedback);
        }
        content.Children.Add(Kit.Section("Ask an assistant from your chat"));
        content.Children.Add(Kit.Text("Register Ringside with a local client you trust, then restart that client if needed. The client receives cached readings and controls any onward sharing.", "body"));
        if (Os.IsWindows)
            content.Children.Add(Kit.Text("Run these commands in PowerShell 7 (pwsh).", "hint"));
        string? executable = StorePackage.IsPackaged ? StorePackage.InstalledAlias(StorePackage.AppAlias) : Os.IsWindows
            ? System.IO.Path.Combine(AppContext.BaseDirectory, "Ringside.exe")
            : Os.AppExecutable;
        if (Os.IsTranslocated) executable = null;
        var feedback = Kit.Text("", "hint");

        void AddCommand(string label, string? command)
        {
            if (command is null) return;
            var row = new StackPanel { Spacing = 4 };
            row.Children.Add(new SelectableTextBlock { Text = command, TextWrapping = TextWrapping.Wrap });
            var copy = new Button { Classes = { "ghost" }, Content = label };
            copy.Click += async (_, _) =>
            {
                try
                {
                    if (Clipboard is not { } clipboard) { feedback.Text = "Select the command to copy it."; return; }
                    await clipboard.SetTextAsync(command);
                    feedback.Text = "Command copied";
                }
                catch (Exception) { feedback.Text = "Select the command to copy it."; }
            };
            row.Children.Add(copy);
            content.Children.Add(row);
        }
        AddCommand("Copy Codex setup", SourceSetup.Command(claude: false, sessions: false, executable));
        AddCommand("Copy Claude Code setup", SourceSetup.Command(claude: true, sessions: false, executable));
        AddCommand("Copy skill install", "ringside skill install");
        if (executable is null)
            content.Children.Add(Kit.Text(StorePackage.IsPackaged
                ? "Enable RingsideStore.exe in Windows App execution aliases before registering it."
                : "Install Ringside in its permanent location before registering it.", "hint"));
        content.Children.Add(Kit.Text("Example · Ask Ringside for Claude and Codex usage, with each window, its age, and anything unavailable.", "body"));
        content.Children.Add(Kit.Section("Optional session metadata"));
        content.Children.Add(Kit.Text("Choose the provider permissions in Behavior and use the setup command with sessions. Ask for recent session IDs. Codex returns IDs and log write times. Claude Code terminal returns IDs observed by the existing Ringside status line and their observation times. Remove an existing registration before adding the session-enabled command if your client requires it.", "body"));
        AddCommand("Copy Codex setup with sessions", SourceSetup.Command(claude: false, sessions: true, executable));
        AddCommand("Copy Claude Code setup with sessions", SourceSetup.Command(claude: true, sessions: true, executable));
        content.Children.Add(Kit.Text("For Claude IDs, connect the Ringside status line and start Claude Code from the terminal with this command.", "body"));
        AddCommand("Copy Claude Code terminal launch", Os.IsWindows
            ? "pwsh -NoProfile -Command '$env:RINGSIDE_CLAUDE_TERMINAL = \"1\"; claude'"
            : "RINGSIDE_CLAUDE_TERMINAL=1 claude");
        content.Children.Add(Kit.Section("Remove access in the client"));
        AddCommand("Copy Codex removal", "codex mcp remove ringside");
        AddCommand("Copy Claude Code removal", "claude mcp remove ringside");
        content.Children.Add(feedback);
        return content;
    }

    // ---- pages ------------------------------------------------------------------------

    Control LookPage()
    {
        var p = new StackPanel();
        p.Children.Add(Kit.Row("View", Kit.Segments(new[] { (ViewKind.Card, "Card"), (ViewKind.Pill, "Pill"), (ViewKind.Orb, "Orb") }, S.View, v => Set(s => s.View = v)),
            "Choose a detailed Card, a one-line Pill or a compact Orb."));
        p.Children.Add(Kit.Row("Show limits as", Kit.Segments(new[] { (FillMode.Used, "Used (fills up)"), (FillMode.Left, "Left (tank)") }, S.Fill, f => Set(s => s.Fill = f)),
            "See how much you've used or how much you have left."));
        p.Children.Add(Kit.Row("Card gauges", Kit.Segments(new[] { (GaugeStyle.Ring, "Rings"), (GaugeStyle.Bar, "Bars") }, S.Gauge, g => Set(s => s.Gauge = g))));

        p.Children.Add(Kit.Section("Meters"));
        CheckBox? claude = null, codex = null, split = null;
        claude = Kit.Switch("Claude", "Claude Code and the Claude app", S.ShowClaude, on =>
        {
            Set(s => { s.ShowClaude = on; if (!on && !s.ShowCodex) s.ShowCodex = true; });
            Sync();
        });
        codex = Kit.Switch("Codex", "Codex in the terminal, app or editor", S.ShowCodex, on =>
        {
            Set(s => { s.ShowCodex = on; if (!on && !s.ShowClaude) s.ShowClaude = true; });
            Sync();
        });
        split = Kit.Switch("Split apart", "Each app gets its own meter. If your desktop stacks them, turn this off to see both together.", S.Split, on => Set(s => s.Split = on));
        void Sync()
        {
            claude!.IsChecked = S.ShowClaude;
            codex!.IsChecked = S.ShowCodex;
            split!.IsEnabled = S.ShowClaude && S.ShowCodex;
            split.IsChecked = S.Split;
        }
        split.IsEnabled = S.ShowClaude && S.ShowCodex;
        p.Children.Add(claude);
        p.Children.Add(codex);
        p.Children.Add(split);

        p.Children.Add(Kit.Section("Details"));
        p.Children.Add(Kit.Row("Main gauge shows", Kit.Segments(new[] { (FocusWindow.Tightest, "Closest to limit"), (FocusWindow.FiveHour, "5-hour"), (FocusWindow.Weekly, "Weekly") }, S.Focus, f => Set(s => s.Focus = f))));
        p.Children.Add(Kit.Row("Reset times", Kit.Segments(new[] { (ResetStyle.Countdown, "Countdown"), (ResetStyle.Clock, "Clock time") }, S.Resets, r => Set(s => s.Resets = r))));
        p.Children.Add(Kit.Row("Clock", Kit.Segments(new[] { (ClockFormat.System, "System"), (ClockFormat.Hour12, "12-hour"), (ClockFormat.Hour24, "24-hour") }, S.ClockFormat, c => Set(s => s.ClockFormat = c))));
        p.Children.Add(Kit.Switch("Smart forecast", "When a limit is climbing fast, show when it will run out at this pace.", S.Forecast, on => Set(s => s.Forecast = on)));
        p.Children.Add(Kit.Switch("Reduce motion", "Show gauge and control changes immediately.", S.ReduceMotion, on => Set(s => s.ReduceMotion = on)));

        p.Children.Add(Kit.Section("Size and see-through"));
        p.Children.Add(SliderRow("Size", 70, 160, S.Scale * 100, v => $"{v:0}%", v => Set(s => s.Scale = Math.Round(v) / 100)));
        p.Children.Add(SliderRow("Opacity when idle", 40, 100, S.Opacity * 100, v => $"{v:0}%", v => Set(s => s.Opacity = Math.Round(v) / 100)));
        return p;
    }

    Control ColorsPage()
    {
        var p = new StackPanel();
        p.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 4, 0, 8),
            Children = { Kit.Dot(Brand.ToColor(Palette.Parse(S.ClaudeColor, Palette.ClaudeDefault))), Kit.Text("Claude", "label") },
        });
        p.Children.Add(Kit.Swatches(S.ClaudeColor, hex => Set(s => s.ClaudeColor = hex), "Claude"));
        p.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 12, 0, 8),
            Children = { Kit.Dot(Brand.ToColor(Palette.Parse(S.CodexColor, Palette.CodexDefault))), Kit.Text("Codex", "label") },
        });
        p.Children.Add(Kit.Swatches(S.CodexColor, hex => Set(s => s.CodexColor = hex), "Codex"));

        p.Children.Add(Kit.Section("Color style"));
        CheckBox? levels = null;
        p.Children.Add(Kit.Row("Gauges", Kit.Segments(new[] { (ColorMode.AppColors, "App colors"), (ColorMode.TrafficLight, "Traffic light") }, S.Colors, m =>
        {
            Set(s => s.Colors = m);
            if (levels is not null) levels.IsEnabled = m == ColorMode.AppColors;
        }), "Traffic light is green while there's room, amber near the limit, red at it."));
        levels = Kit.Switch("Turn amber and red near the limit", "App colors only. Thresholds are under Alerts.", S.LevelColors, on => Set(s => s.LevelColors = on));
        levels.IsEnabled = S.Colors == ColorMode.AppColors;
        p.Children.Add(levels);
        p.Children.Add(new Border
        {
            Margin = new Thickness(0, 14, 0, 0),
            Child = Kit.Link("Back to the original colors", () =>
            {
                Set(s => { s.ClaudeColor = Palette.ClaudeDefault; s.CodexColor = Palette.CodexDefault; s.Colors = ColorMode.AppColors; s.LevelColors = true; });
                Go(Page.Colors);
            }),
        });
        return p;
    }

    Control AlertsPage()
    {
        var p = new StackPanel();
        p.Children.Add(Kit.Text($"Limits turn amber, then red, as they get close. Ringside {(S.Fill == FillMode.Used ? "counts what you've used" : "counts what's left")}, as set under Look.", "hint"));
        p.Children.Add(Kit.Section("Thresholds"));
        p.Children.Add(SliderRow("Amber at", 30, 90, S.WarnAt, v => Display.Threshold(Math.Round(v), S.Fill), v => Set(s => s.WarnAt = Math.Round(v))));
        p.Children.Add(SliderRow("Red at", 35, 99, S.AlertAt, v => Display.Threshold(Math.Round(v), S.Fill), v => Set(s => s.AlertAt = Math.Max(Math.Round(v), s.WarnAt + 5))));

        p.Children.Add(Kit.Section("Notify me"));
        p.Children.Add(Kit.Switch("When a limit turns amber", null, S.NotifyAtWarn, on => Set(s => s.NotifyAtWarn = on)));
        p.Children.Add(Kit.Switch("When a limit turns red", null, S.NotifyAtAlert, on => Set(s => s.NotifyAtAlert = on)));
        p.Children.Add(Kit.Switch("When a limit resets", "After you've used at least half of it.", S.NotifyOnReset, on => Set(s => s.NotifyOnReset = on)));
        p.Children.Add(Kit.Switch("Before I run out", "A heads-up when, at your current pace, a limit runs out within the hour and before it resets.", S.NotifyForecast,
            on => Set(s => { s.NotifyForecast = on; if (on) s.Forecast = true; })));
        return p;
    }

    Control BehaviorPage()
    {
        var p = new StackPanel();
        p.Children.Add(Kit.Switch("Keep on top", "Stays above other windows.", S.Topmost, on => Set(s => s.Topmost = on)));
        if (Os.SupportsClickThrough)
            p.Children.Add(Kit.Switch("Click-through", $"Clicks pass straight through the meter. Turn it off again from the {Os.TrayName} icon.", S.ClickThrough, on => Set(s => s.ClickThrough = on)));
        if (Os.SupportsFullScreenHide)
            p.Children.Add(Kit.Switch("Hide over full-screen apps", "Steps aside for games, videos and presentations.", S.HideOverFullScreen, on => Set(s => s.HideOverFullScreen = on)));
        if (StorePackage.IsPackaged)
            p.Children.Add(Kit.Ghost("Manage startup apps in Windows", () => Os.OpenUrl(StorePackage.StartupSettings)));
        else
        {
            p.Children.Add(Kit.Switch(Os.LoginItemLabel, null, _host.Demo || AutoStart.Enabled, on => { if (!_host.Demo) AutoStart.Set(on); }));
            if (AppMenuEntry.CurrentAppImage is { } appImage) AddAppMenuSwitch(p, appImage);
        }
        p.Children.Add(Kit.Switch("Check for updates", Updates.CheckDescription, S.CheckForUpdates, on => Set(s => s.CheckForUpdates = on)));
        p.Children.Add(Kit.Switch("Share Codex session metadata", "Allow an opted-in local assistant to see up to four recent Codex session IDs and log times.",
            S.ShareAssistantSessions, on => Set(s => s.ShareAssistantSessions = on)));
        var claudeConsent = new CheckBox
        {
            Content = "Share Claude Code terminal session IDs for this run",
            IsChecked = _host.ClaudeSessionSharing,
            IsEnabled = !_host.Demo
        };
        var consentResult = Kit.Text("", "hint");
        claudeConsent.IsCheckedChanged += (_, _) =>
        {
            bool enabled = claudeConsent.IsChecked == true;
            if (enabled == _host.ClaudeSessionSharing) return;
            bool saved = _host.SetClaudeSessionSharing(enabled);
            claudeConsent.IsChecked = _host.ClaudeSessionSharing;
            consentResult.Text = saved
                ? enabled ? "Claude Code terminal sharing enabled for this run." : "Claude session sharing disabled and local IDs removed."
                : "Claude session sharing is off. Ringside could not update the local session store.";
        };
        p.Children.Add(claudeConsent);
        p.Children.Add(Kit.Text("Connect the Ringside status line and use the terminal launch command in Assistants. A session-enabled client you configure can read up to four IDs observed in the last 24 hours. Quitting or an unexpected exit ends access. Ringside attempts to clear any leftover cache the next time it starts. Turning off sharing cannot retract results the client already received.", "hint"));
        p.Children.Add(consentResult);

        p.Children.Add(Kit.Section("Layout"));
        p.Children.Add(new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 10,
            Children =
            {
                Kit.Ghost("Reset position", () => _host.ResetPosition()),
                Kit.Ghost("Show the welcome cards", () => { _host.ShowOnboarding(); }),
            },
        });
        return p;
    }

    // Linux AppImage only: a menu entry, so Ringside opens like any other app.
    void AddAppMenuSwitch(Panel p, string appImage)
    {
        var feedback = Kit.Text("", "hint");
        CheckBox? toggle = null;
        toggle = Kit.Switch("Add Ringside to the app menu",
            "Opens Ringside from your app menu without finding the AppImage. Turning it off removes it.",
            !_host.Demo && AppMenuEntry.IsEnabled(), on =>
            {
                if (_host.Demo) return;
                if (!on) { AppMenuEntry.Disable(); feedback.Text = ""; return; }
                if (AppMenuEntry.Enable(appImage, AppMenuIcon.Png())) { feedback.Text = ""; return; }
                feedback.Text = "Could not add Ringside to the app menu.";
                toggle!.IsChecked = false;
            });
        p.Children.Add(toggle);
        p.Children.Add(feedback);
    }

    Control ClaudeCodePage()
    {
        var p = new StackPanel();
        p.Children.Add(Kit.Text("Claude Code knows your exact limits after every reply. Connecting adds Ringside's small Claude Code plugin, which hands them over in the terminal, the Claude app's Code tab and VS Code, plus a status line link for the terminal. It reads no credentials and sends nothing anywhere. Your own status line keeps working.", "body"));
        p.Children.Add(new Border { Margin = new Thickness(0, 16, 0, 0), HorizontalAlignment = HorizontalAlignment.Left, Child = Art.LiveSurfaces(S.Fill, surfaceWidth: 150, focus: S.Focus) });
        var status = new TextBlock { Classes = { "hint" }, Margin = new Thickness(0, 12, 0, 8) };
        var button = new Button { Classes = { "ghost" }, HorizontalAlignment = HorizontalAlignment.Left };
        void Refresh()
        {
            bool found = _host.Demo || ClaudeCodeHook.ClaudeCodeFound;
            bool connected = _host.Demo || ClaudeCodeHook.IsConnected;
            button.Content = connected ? "Disconnect" : "Connect";
            button.IsEnabled = _host.Demo || (found && (ClaudeCodeHook.BridgeAvailable || ClaudeCodeHook.PluginAvailable));
            status.Text = connected ? "Connected. Claude's limits come straight from Claude Code. New sessions pick it up."
                : Os.IsTranslocated ? "Move Ringside to your Applications folder first, then connect."
                : found ? "Not connected. Claude's numbers come from the Claude app's own log, which can be hours old."
                : "Claude Code was not found on " + Paths.ThisComputer + ".";
        }
        button.Click += (_, _) =>
        {
            if (_host.Demo) return;
            if (ClaudeCodeHook.IsConnected) ClaudeCodeHook.Disconnect();
            else ClaudeCodeHook.Connect();
            Refresh();
        };
        Refresh();
        p.Children.Add(status);
        p.Children.Add(button);
        return p;
    }

    internal static Control AboutPage(IHost host, bool storePackage, Action<Page>? go = null)
    {
        string install = host.Demo ? storePackage ? AppInfo.Store : AppInfo.Installer : AppInfo.Install;
        string system = host.Demo ? "Windows 11 (build 26100), x64" : AppInfo.System;
        string summary = AppInfo.Summary(Updates.CurrentVersion, install, system);
        var p = new StackPanel();

        static Button Out(string name, string url)
        {
            var button = Kit.Ghost(name, () => Os.OpenUrl(url));
            ToolTip.SetTip(button, url);
            return button;
        }
        static WrapPanel Buttons(params Control[] items)
        {
            var row = new WrapPanel { ItemSpacing = 10, LineSpacing = 8 };
            row.Children.AddRange(items);
            return row;
        }

        Button? copy = null;
        copy = Kit.Ghost("Copy version", async () =>
        {
            try
            {
                if (TopLevel.GetTopLevel(copy)?.Clipboard is not { } clipboard) return;
                await clipboard.SetTextAsync(summary);
                copy!.Content = "Copied";
            }
            catch (Exception e) { Log.Write("copy version failed: " + e.GetType().Name); }
        });
        copy.VerticalAlignment = VerticalAlignment.Center;
        copy.MinWidth = 112;
        var words = new StackPanel
        {
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(16, 0),
            Children =
            {
                // Keep version numerals in the original instrument face.
                new TextBlock { Text = "Ringside " + Updates.CurrentVersion, Classes = { "h2" }, FontFamily = Brand.DisplayFace, FontWeight = FontWeight.SemiBold, LetterSpacing = Brand.VersionTracking },
                Kit.Text($"{install} · {system}", "hint", 2),
                Kit.Text("Free · MIT license · Knight AI+AV", "hint", 1),
            },
        };
        Grid.SetColumn(words, 1);
        Grid.SetColumn(copy, 2);
        p.Children.Add(new Grid
        {
            ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), Margin = new Thickness(0, 4, 0, 12),
            Children = { Kit.Logo(54), words, copy },
        });
        p.Children.Add(Kit.Text("Ringside reads usage numbers that Claude and Codex save locally. Connecting an MCP client lets that client read selected usage. " +
            (storePackage ? StorePackage.UpdateDescription : "Ringside contacts GitHub for updates and sends it no usage data."), "body"));

        p.Children.Add(Kit.Section("Updates"));
        var status = new TextBlock { Classes = { "hint" }, Margin = new Thickness(0, 9, 0, 0) };
        AutomationProperties.SetLiveSetting(status, AutomationLiveSetting.Polite);
        var progress = new BarGauge
        {
            Height = 6, Thickness = 6, Margin = new Thickness(0, 10, 0, 0), Animate = true, IsVisible = false,
            From = Color.Parse("#A99CFA"), To = Color.Parse("#7262EE"),
        };
        var updates = host.Updates;
        var check = new Button { Classes = { "ghost" }, Content = "Check for updates" };
        var update = Kit.Primary("Update", () => updates?.StartUpdate());
        update.Padding = new Thickness(16, 8);
        var downloads = storePackage ? Out("Open Store page", StorePackage.ProductPage)
            : Kit.Ghost("Downloads", () => Os.OpenUrl(updates?.AvailableNotesUrl ?? Updates.ReleasesUrl));
        void RefreshUpdateControls()
        {
            check.IsEnabled = updates is { IsBusy: false };
            update.IsVisible = updates is { Available: true } && !storePackage;
            update.IsEnabled = updates is { IsBusy: false };
            update.Content = updates?.OfferRoute == Updates.Route.Download ? "Download" : "Update";
            downloads.IsVisible = storePackage || updates is not null;
            if (!storePackage) ToolTip.SetTip(downloads, updates?.AvailableNotesUrl);
            progress.IsVisible = updates?.Progress is not null;
            progress.Value = updates?.Progress ?? 0;
            status.Text = updates?.Status() ?? "";
            status.IsVisible = status.Text.Length > 0;
        }
        check.Click += async (_, _) => { if (updates is not null) await updates.CheckAsync(); };
        if (updates is not null)
        {
            p.AttachedToVisualTree += (_, _) => { updates.Changed += RefreshUpdateControls; RefreshUpdateControls(); };
            p.DetachedFromVisualTree += (_, _) => updates.Changed -= RefreshUpdateControls;
        }
        RefreshUpdateControls();
        p.Children.Add(Buttons(check, update, downloads, Kit.Ghost("What's new", () => go?.Invoke(Page.WhatsNew))));
        p.Children.Add(progress);
        p.Children.Add(status);

        p.Children.Add(Kit.Section("Get help"));
        const string guidance = "GitHub issues are public, so leave out personal details, logs and screenshots. The form opens with your version and system filled in.";
        var report = Out("Report a problem", AppInfo.BugUrl(Updates.CurrentVersion, install, system));
        AutomationProperties.SetHelpText(report, guidance);
        p.Children.Add(Buttons(report, Out("Suggest an idea", AppInfo.IdeaUrl), Kit.Ghost("Email us", () => Os.OpenUrl(AppInfo.MailUrl(summary)))));
        p.Children.Add(Kit.Text(guidance, "hint", 9));
        p.Children.Add(new SelectableTextBlock
        {
            Text = $"No GitHub account, or something private? Write to {AppInfo.SupportEmail}.", Classes = { "hint" },
            FontSize = 12, LineHeight = 17, Foreground = Brand.Fg2Brush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0),
        });

        p.Children.Add(Kit.Section("Privacy and license"));
        p.Children.Add(Buttons(Out("Privacy", AppInfo.PrivacyUrl), Kit.Ghost("License and notices", () => go?.Invoke(Page.Licenses)),
            Out("View on GitHub", Updates.RepoUrl)));

        p.Children.Add(Kit.Section("Uninstall"));
        if (install == AppInfo.Installer)
        {
            p.Children.Add(Kit.Text("Uninstall Ringside in Windows Settings → Apps. Its uninstaller also undoes the changes Ringside made.", "hint"));
            return p;
        }
        p.Children.Add(Kit.Text(
            storePackage ? "First remove Ringside's changes here, then uninstall Ringside in Windows Settings → Apps. That gives Claude Code back the status line it had."
            : Os.IsMac ? "First remove Ringside's changes here, then drag Ringside from Applications to the Trash."
            : Os.IsLinux ? "First remove Ringside's changes here, then delete the Ringside AppImage."
            : "First remove Ringside's changes here, then delete the Ringside folder.", "hint"));
        p.Children.Add(Kit.Text("If you added Ringside to an assistant, use the removal commands under Assistants too.", "hint", 4));
        var remove = Kit.Ghost("Remove Ringside's changes and quit", () =>
        {
            if (host.Demo) return;
            Cleanup.Run(quitRunningCopy: false);
            host.Settings.OnboardingDone = false; // quitting saves these, and setup should run again next time
            host.Quit();
        });
        remove.HorizontalAlignment = HorizontalAlignment.Left;
        remove.Margin = new Thickness(0, 10, 0, 4);
        p.Children.Add(remove);
        return p;
    }

    static Button BackToAbout(Action back)
    {
        var button = Kit.Ghost("Back to About", back);
        button.HorizontalAlignment = HorizontalAlignment.Left;
        button.Margin = new Thickness(0, 2, 0, 0);
        // The button that opened this page is gone, so the keyboard continues from here.
        button.AttachedToVisualTree += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(() => button.Focus());
        return button;
    }

    internal static Control WhatsNewPage(System.Collections.Generic.IReadOnlyList<Changelog.Release> releases, string current, Action back)
    {
        var p = new StackPanel { Children = { BackToAbout(back) } };
        foreach (var release in releases)
        {
            var heading = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(0, 20, 0, 6) };
            heading.Children.Add(new TextBlock
            {
                Text = release.Version, FontFamily = Brand.DisplayFace, FontSize = 17, FontWeight = FontWeight.SemiBold,
                Foreground = Brand.Fg1Brush, VerticalAlignment = VerticalAlignment.Bottom,
            });
            string when = string.Join(" · ", new[]
            {
                release.Date?.ToString("MMMM d, yyyy", System.Globalization.CultureInfo.InvariantCulture),
                release.Version == current ? "This version" : null,
            }.Where(x => x is not null));
            if (when.Length > 0) heading.Children.Add(new TextBlock { Text = when, Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 1) });
            p.Children.Add(heading);
            foreach (var change in release.Changes)
            {
                var text = new TextBlock { Classes = { "body" }, FontSize = 13 };
                foreach (var piece in Changelog.Pieces(change))
                    text.Inlines!.Add(new Avalonia.Controls.Documents.Run(piece.Text)
                    {
                        FontWeight = piece.Strong ? FontWeight.SemiBold : FontWeight.Normal,
                        Foreground = piece.Strong ? Brand.Fg1Brush : Brand.Fg2Brush,
                    });
                Grid.SetColumn(text, 1);
                var dot = Kit.Dot(Brand.Accent, 5);
                dot.VerticalAlignment = VerticalAlignment.Top;
                dot.Margin = new Thickness(1, 8, 0, 0);
                p.Children.Add(new Grid { ColumnDefinitions = new ColumnDefinitions("18,*"), Margin = new Thickness(0, 3), Children = { dot, text } });
            }
        }
        if (releases.Count == 0) p.Children.Add(Kit.Text("The release notes are on GitHub.", "body", 16));
        return p;
    }

    internal static Control LicensesPage(Action back)
    {
        var p = new StackPanel { Children = { BackToAbout(back) } };
        p.Children.Add(Kit.Text("Ringside is open source under the MIT license, copyright 2026 Knight AI+AV. It is built with the open-source parts below. " +
            "Their full license texts come with Ringside, in the licenses folder beside the app.", "body", 16));
        foreach (var part in AppInfo.Parts)
        {
            var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 9, 0, 0) };
            row.Children.Add(new StackPanel
            {
                Children = { new TextBlock { Text = part.Name, Classes = { "label" } }, new TextBlock { Text = part.Owner, Classes = { "hint" }, Margin = new Thickness(0, 1, 12, 0) } },
            });
            var license = new TextBlock { Text = part.License, Classes = { "hint" }, VerticalAlignment = VerticalAlignment.Center };
            Grid.SetColumn(license, 1);
            row.Children.Add(license);
            p.Children.Add(row);
        }
        var full = Kit.Ghost("Read the full texts", () => Os.OpenUrl(AppInfo.NoticesUrl));
        ToolTip.SetTip(full, AppInfo.NoticesUrl);
        full.HorizontalAlignment = HorizontalAlignment.Left;
        full.Margin = new Thickness(0, 18, 0, 4);
        p.Children.Add(full);
        return p;
    }

    Control SliderRow(string label, double min, double max, double value, Func<double, string> format, Action<double> changed)
    {
        var text = new TextBlock { Text = format(value), FontSize = 12, Foreground = Brand.Fg2Brush, MinWidth = 86, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center };
        var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 260, VerticalAlignment = VerticalAlignment.Center };
        AutomationProperties.SetName(slider, label);
        slider.ValueChanged += (_, e) =>
        {
            text.Text = format(e.NewValue);
            changed(e.NewValue);
        };
        return Kit.Row(label, new StackPanel { Orientation = Orientation.Horizontal, Spacing = 12, Children = { slider, text } });
    }
}
