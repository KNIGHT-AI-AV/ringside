using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using Ringside.Platform;
using Ringside.Ui;

namespace Ringside;

/// <summary>
/// Runs Ringside: reads the logs every 15 seconds, feeds the meters, the tray icon and the
/// alerts, and owns every window (meters, onboarding, settings, quick panel).
/// </summary>
public sealed class Controller : IHost
{
    readonly IClassicDesktopStyleApplicationLifetime _life;
    Settings _s = new();
    readonly ClaudeSource _claude = new();
    readonly CodexSource _codex = new();
    readonly UsageHistory _history = new();
    readonly Alerts _alerts = new();
    readonly ClaudeSessions _claudeSessions = new(Paths.Data);
    Updates _updates = null!;
    readonly List<WidgetWindow> _widgets = new();
    TrayIcon? _tray;
    Reading? _last;
    AssistantCache.State? _assistantSample;
    readonly UsageRefresh _refresh = new();
    bool _hidden, _started, _quitting;
    bool _openControlsAfterOnboarding;
    (bool Split, bool Claude, bool Codex) _layout;
    SettingsWindow? _settingsWin;
    OnboardingWindow? _onboarding;
    QuickPanel? _panel;
    readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(15) };
    readonly DispatcherTimer _updateTimer = new() { Interval = TimeSpan.FromSeconds(90) };
    string _trayKey = "";

    public Controller(IClassicDesktopStyleApplicationLifetime life) => _life = life;

    public Settings Settings => _s;
    public Reading? Last => _last;
    public Updates? Updates => _updates;
    public bool Demo => false;
    public bool ClaudeSessionSharing => _claudeSessions.Enabled;
    public bool SetClaudeSessionSharing(bool enabled) => _claudeSessions.SetEnabled(enabled);

    public void Start(bool openControls = false)
    {
        _s = Settings.Load();
        Fmt.ClockFormat = _s.ClockFormat;
        UiMotion.Apply(Application.Current!, _s.ReduceMotion);
        _claudeSessions.SetEnabled(false);
        if (Os.IsWindows)
        {
            ClaudeCodeHook.BridgeExe = StorePackage.IsPackaged
                ? StorePackage.InstalledAlias(StorePackage.StatusLineAlias)
                : Path.Combine(AppContext.BaseDirectory, "ringside-statusline.exe");
            ClaudeCodeHook.BridgeIsApp = false;
        }
        else
        {
            // Never hand Claude Code a path macOS made up for an app run straight from Downloads.
            ClaudeCodeHook.BridgeExe = Os.IsTranslocated ? null : Os.AppExecutable;
            ClaudeCodeHook.BridgeIsApp = true;
        }
        // The macOS bundle keeps the plugin in Contents/Resources, outside the signed code folder.
        string plugin = Path.Combine(AppContext.BaseDirectory, "claude-plugin");
        if (!Directory.Exists(plugin))
            plugin = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Resources", "claude-plugin"));
        ClaudeCodeHook.PluginSource = plugin;
        if (!StorePackage.IsPackaged) ClaudeCodeHook.Repair();
        // An AppImage can move: keep an opted-in ringside command pointing at where this copy is now.
        if (!Paths.FixturesOnly && !Os.IsWindows && !Os.IsTranslocated)
            CliCommand.Refresh(Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } image ? image : Os.AppExecutable);

        if (!Paths.Sandboxed) AppMenuEntry.Refresh(AppMenuEntry.CurrentAppImage, AppMenuIcon.Png);

        SingleInstance.Listen(msg => Dispatcher.UIThread.Post(() =>
        {
            if (msg == "quit") Quit();
            else if (msg == SingleInstance.ControlsCommand) OpenWidgetControls();
            else BringForward();
        }));

        _updates = new Updates();
        _updates.OfferChanged += v =>
        {
            RebuildTray();
            if (v is null || !_s.CheckForUpdates || !AppVersion.MarkUpdateNoticed(_s, v)) return;
            _s.Save();
            Notify($"Ringside {v} is available", "Update whenever you're ready.", Brand.Accent, _updates.StartUpdate, "Update");
        };

        _poll.Tick += async (_, _) => await RefreshAsync();
        _updateTimer.Tick += async (_, _) =>
        {
            _updateTimer.Interval = TimeSpan.FromHours(6);
            if (_s.CheckForUpdates) await _updates.CheckAsync();
        };

        BuildTray();
        bool upgraded = _s.UpgradedFromV1;
        string current = Updates.CurrentVersion;
        bool updated = !upgraded && AppVersion.JustUpdated(_s.LastRunVersion, current, _s.OnboardingDone);
        if (Version.TryParse(current, out _)) _s.LastRunVersion = current;
        if (_s.OnboardingDone) StartMeters();
        else ShowOnboarding();
        if (openControls) OpenWidgetControls();
        _s.Save(); // writes Version and LastRunVersion, so each welcome back happens once
        if (upgraded)
            Notify("Ringside 2.0 is here", "New views, used or left, your own colors and more. Click for the tour.", Brand.Accent, ShowOnboarding);
        else if (updated)
        {
            var notice = UpdatedNotice(StorePackage.IsPackaged, current, OpenSettingsAt, url => Os.OpenUrl(url));
            Notify($"Ringside updated to {current}", notice.Body, Brand.Accent, notice.Open);
        }
    }

    internal static (string Body, Action Open) UpdatedNotice(bool storePackage, string version,
        Action<SettingsWindow.Page> openSettings, Action<string> openUrl) =>
        storePackage
            ? ("Click for version details and help.", () => openSettings(SettingsWindow.Page.About))
            : ("Click to see what's new.", () => openUrl(Updates.NotesUrl(version)));

    // ---- meters -----------------------------------------------------------------------

    async void StartMeters()
    {
        if (_started || _quitting) return;
        _started = true;
        BuildWidgets();
        RebuildTray();
        if (!await _refresh.WaitForStartupAsync(RefreshCoreAsync, () => _quitting) || _quitting) return;
        _poll.Start();
        if (!Paths.FixturesOnly && !StorePackage.IsPackaged) _updateTimer.Start();

        // The first read of each log is the only large one; hand that memory back.
        await Task.Delay(TimeSpan.FromSeconds(5));
        Os.TrimWorkingSet();
    }

    void BuildWidgets(PixelPoint? at = null)
    {
        foreach (var w in _widgets.ToList()) { w.Close(); }
        _widgets.Clear();
        _layout = (_s.Split, _s.ShowClaude, _s.ShowCodex);
        bool hint = !_s.HintShown;
        if (_s.Split && _s.ShowClaude && _s.ShowCodex)
        {
            var claude = NewWidget("Claude", new[] { "Claude" }, hint);
            var codex = NewWidget("Codex", new[] { "Codex" }, false);
            claude.Partner = codex;
            codex.Partner = claude;
            // Position a surviving meter first so its missing partner has a reference point.
            if (!claude.HasReachablePosition && codex.HasReachablePosition)
            {
                codex.Place();
                claude.Place();
            }
            else
            {
                claude.Place(_s.ClaudeX is null ? at : null);
                codex.Place();
            }
        }
        else
        {
            var providers = new[] { "Claude", "Codex" }.Where(_s.Shows).ToArray();
            NewWidget("Both", providers, hint).Place(at);
        }
        if (_hidden) foreach (var w in _widgets) w.Hide();
    }

    WidgetWindow NewWidget(string key, string[] providers, bool hint)
    {
        var w = new WidgetWindow(_s, key, providers, hint);
        if (_last is not null) w.Show(_last);
        w.MenuRequested += (win, at) => ShowPanel(at);
        w.SettingsRequested += OpenSettings;
        w.CycleViewRequested += CycleView;
        w.SplitToggleRequested += () => ToggleSplit();
        w.PinToggleRequested += () => Change(s => s.Topmost = !s.Topmost);
        w.HideRequested += _ => SetHidden(true);
        w.DragEnded += OnDragEnded;
        w.Interacted += () =>
        {
            if (_s.HintShown) return;
            _s.HintShown = true;
            _s.Save();
            foreach (var x in _widgets) x.Apply(false);
        };
        _widgets.Add(w);
        return w;
    }

    void OnDragEnded(WidgetWindow moved)
    {
        // Drop one split meter onto the other and they become one again.
        if (!_s.Split || _widgets.Count != 2) return;
        var other = _widgets.First(w => w != moved);
        if (!moved.Touches(other)) return;
        ToggleSplit(other.Position);
    }

    public Task RefreshAsync() => _quitting ? Task.CompletedTask : _refresh.Run(RefreshCoreAsync);

    async Task RefreshCoreAsync()
    {
        try
        {
            var now = DateTimeOffset.Now;
            _claudeSessions.Prune(now);
            var shareSessions = _s.ShareAssistantSessions;
            var (claudeRead, codexRead, sessions) = await Task.Run(() =>
            {
                var claudeReading = ReadProvider("Claude", () => _claude.Read(now));
                var codexReading = ReadProvider("Codex", () => _codex.Read(now, shareSessions));
                return (claudeReading, codexReading, codexReading is null ? null : _codex.Sessions);
            });
            if (_quitting) return;
            SaveAssistantSample(AssistantCache.Capture(now, claudeRead, codexRead, _s.ShareAssistantSessions ? sessions : null));
            var claude = claudeRead ?? Snapshot.Empty("Claude", "Couldn't read Claude usage", "") with { Gap = SourceGap.ProviderReadFailed };
            var codex = codexRead ?? Snapshot.Empty("Codex", "Couldn't read Codex usage", "") with { Gap = SourceGap.ProviderReadFailed };
            _history.Record(claude, now);
            _history.Record(codex, now);
            var runsOut = new Dictionary<string, DateTimeOffset?>();
            foreach (var snap in new[] { claude, codex })
                runsOut[snap.Provider] = snap.PickUsable(_s.Focus, now) is { } w ? _history.RunsOutAt(snap, w, now) : null;
            _last = new Reading(claude, codex, now, runsOut);

            foreach (var w in _widgets) w.Show(_last);
            _settingsWin?.ShowReading(_last);
            _onboarding?.ShowReading(_last);
            UpdateTrayIcon();

            foreach (var snap in new[] { claude, codex })
            {
                if (!_s.Shows(snap.Provider)) continue;
                foreach (var (title, body) in _alerts.Evaluate(snap, _s, _history, now))
                    Notify(title, body, Brand.ToColor(Palette.Solid(snap.Provider, snap.PickUsable(_s.Focus, now)?.Percent ?? 0, _s)), BringForward);
            }
        }
        catch (Exception ex) { Log.Write("refresh failed: " + ex); }
    }

    static Snapshot? ReadProvider(string provider, Func<Snapshot> read)
    {
        try { return read(); }
        catch (Exception e)
        {
            Log.Write(provider + " reading failed: " + e.GetType().Name);
            return null;
        }
    }

    void SaveAssistantSample(AssistantCache.State sample)
    {
        _assistantSample = sample;
        try { AssistantCache.Publish(sample); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        { Log.Write("assistant cache write failed: " + e.GetType().Name); }
    }

    void Notify(string title, string body, Avalonia.Media.Color accent, Action? clicked = null, string? actionLabel = null)
    {
        try { new Toast(title, body, accent, clicked, actionLabel).Pop(); }
        catch (Exception e) { Log.Write("notification failed: " + e.Message); }
    }

    // ---- settings ---------------------------------------------------------------------

    /// <summary>Changes settings, saves them and redraws everything that depends on them.</summary>
    public void Change(Action<Settings> edit)
    {
        var sharedSessions = _s.ShareAssistantSessions;
        var view = _s.View;
        bool reduce = _s.ReduceMotion;
        edit(_s);
        _s.Normalize();
        Fmt.ClockFormat = _s.ClockFormat;
        if (reduce != _s.ReduceMotion) UiMotion.Apply(Application.Current!, _s.ReduceMotion);
        if (_s.View != view) foreach (var w in _widgets) w.CenterNextResize();
        _s.Save();
        if (sharedSessions && !_s.ShareAssistantSessions && _assistantSample is { } sample)
            SaveAssistantSample(sample with { CodexSessions = null });
        ApplyAll();
    }

    void ApplyAll()
    {
        if (_started)
        {
            var layout = (_s.Split, _s.ShowClaude, _s.ShowCodex);
            if (layout != _layout)
            {
                var at = _widgets.FirstOrDefault()?.Position;
                BuildWidgets(_s.Split ? null : at);
            }
            else foreach (var w in _widgets) w.Apply(!_s.HintShown);
            if (_last is not null)
            {
                // Recompute forecasts if the focused window changed.
                var runsOut = new Dictionary<string, DateTimeOffset?>();
                foreach (var snap in new[] { _last.Claude, _last.Codex })
                    runsOut[snap.Provider] = snap.PickUsable(_s.Focus, _last.Now) is { } w ? _history.RunsOutAt(snap, w, _last.Now) : null;
                _last = _last with { RunsOut = runsOut };
                foreach (var w in _widgets) w.Show(_last);
            }
        }
        _settingsWin?.SettingsChanged();
        if (_last is not null) _onboarding?.ShowReading(_last);
        RebuildTray();
        UpdateTrayIcon();
    }

    void CycleView() => Change(s => s.View = s.View switch
    {
        ViewKind.Card => ViewKind.Pill,
        ViewKind.Pill => ViewKind.Orb,
        _ => ViewKind.Card,
    });

    void ToggleSplit(PixelPoint? combineAt = null)
    {
        if (!(_s.ShowClaude && _s.ShowCodex)) return;
        if (_s.Split)
        {
            var at = combineAt ?? _widgets.FirstOrDefault(w => w.Key == "Claude")?.Position;
            _s.Split = false;
            _s.Save();
            BuildWidgets(at);
        }
        else
        {
            var at = _widgets.FirstOrDefault()?.Position;
            _s.Split = true;
            // Split from wherever the combined meter is now.
            _s.ClaudeX = at?.X;
            _s.ClaudeY = at?.Y;
            _s.CodexX = _s.CodexY = null;
            _s.Save();
            BuildWidgets();
        }
        _layout = (_s.Split, _s.ShowClaude, _s.ShowCodex);
        ApplyAll();
    }

    void SetHidden(bool hidden)
    {
        _hidden = hidden;
        foreach (var w in _widgets)
        {
            if (hidden) w.Hide();
            else w.Show();
        }
        RebuildTray();
        if (hidden && Os.IsLinux) _ = TellHowToShowAgainAsync();
    }

    // Stock GNOME shows no tray icons, so the tray's Show item isn't there. Opening Ringside again
    // still brings the meter back (the second copy asks this one to come forward); say so.
    async Task TellHowToShowAgainAsync()
    {
        if (await TrayHost.PresentAsync() == true || !_hidden || _quitting) return;
        Notify("Ringside is hidden", "Open Ringside again to show the meter if you can't find the tray icon.",
            Brand.Accent, () => SetHidden(false), "Show");
    }

    void BringForward()
    {
        if (_onboarding is not null) { _onboarding.Activate(); return; }
        if (!_started) return;
        SetHidden(false);
        _ = RefreshAsync();
    }

    public void OpenSettings() => OpenSettingsAt(SettingsWindow.Page.Look);

    void OpenProviders() => OpenSettingsAt(SettingsWindow.Page.Providers);

    void OpenSettingsAt(SettingsWindow.Page page)
    {
        if (_settingsWin is not null)
        {
            _settingsWin.Activate();
            if (page == SettingsWindow.Page.Providers) _settingsWin.ShowProviders();
            else if (page == SettingsWindow.Page.About) _settingsWin.ShowAbout();
            return;
        }
        _settingsWin = new SettingsWindow(this, page);
        _settingsWin.Closed += (_, _) => _settingsWin = null;
        _settingsWin.Show();
        _settingsWin.Activate();
    }

    public void ShowOnboarding()
    {
        if (_onboarding is not null) { _onboarding.Activate(); return; }
        _settingsWin?.Close();
        _onboarding = new OnboardingWindow(this);
        _onboarding.Closed += (_, _) =>
        {
            _onboarding = null;
            // Closing the welcome cards without finishing still starts the meter, changing nothing else.
            if (!_s.OnboardingDone) Change(s => s.OnboardingDone = true);
            if (_started) ApplyAll();
            else StartMeters();
            if (_openControlsAfterOnboarding)
            {
                _openControlsAfterOnboarding = false;
                OpenWidgetControls();
            }
        };
        _onboarding.Show();
        _onboarding.Activate();
    }

    void OpenWidgetControls()
    {
        if (_quitting) return;
        if (_onboarding is not null)
        {
            _openControlsAfterOnboarding = true;
            _onboarding.Activate();
            return;
        }
        if (_widgets.FirstOrDefault() is { } widget) ShowPanel(widget.Position);
    }

    public void ResetPosition()
    {
        _hidden = false;
        _s.X = _s.Y = _s.ClaudeX = _s.ClaudeY = _s.CodexX = _s.CodexY = null;
        _s.Save();
        if (_started) { BuildWidgets(); RebuildTray(); }
    }

    void ShowPanel(PixelPoint at)
    {
        _panel?.Close();
        _panel = new QuickPanel(_s, new QuickPanel.Actions(
            View: v => Change(s => s.View = v),
            Fill: f => Change(s => s.Fill = f),
            ToggleSplit: () => ToggleSplit(),
            ToggleTopmost: () => Change(s => s.Topmost = !s.Topmost),
            ToggleClickThrough: () => Change(s => s.ClickThrough = !s.ClickThrough),
            Settings: OpenSettings,
            Refresh: () => _ = RefreshAsync(),
            ToggleVisibility: () => SetHidden(!_hidden),
            Restart: _updates.AvailableVersion is not null ? _updates.StartUpdate : null,
            RestartLabel: _updates.AvailableVersion is { } version ? $"Update to {version}" : null,
            Quit: Quit, Providers: OpenProviders, ResetPosition: ResetPosition,
            Summary: () => new ProviderGlance(Paths.Data, Paths.Sandboxed ? Paths.Data : Paths.Home)), widgetHidden: _hidden);
        _panel.Closed += (_, _) => _panel = null;
        _panel.ShowAt(at);
    }

    // ---- tray -------------------------------------------------------------------------

    void BuildTray()
    {
        _tray = new TrayIcon { ToolTipText = "Ringside", Icon = TrayArt.Render(null, _s), IsVisible = true };
        _tray.Clicked += (_, _) =>
        {
            if (!_started) { _onboarding?.Activate(); return; }
            // A second click within the double-click time resets the meter to its first-run spot and shows it.
            var now = DateTime.UtcNow;
            bool doubleClick = now - _lastTrayClick <= TrayDoubleClick;
            _lastTrayClick = doubleClick ? DateTime.MinValue : now;
            if (doubleClick)
            {
                ResetPosition();
                return;
            }
            SetHidden(!_hidden);
        };
        TrayIcon.SetIcons(Application.Current!, new TrayIcons { _tray });
        RebuildTray();
    }

    // One menu for the tray's whole life. On macOS, Avalonia's native menu exporter refuses a
    // different NativeMenu once the tray has one ("The menu being updated does not match",
    // an unhandled ArgumentException that ends the process), so the items are refilled in place.
    NativeMenu? _trayMenu;
    DateTime _lastTrayClick = DateTime.MinValue;
    static readonly TimeSpan TrayDoubleClick = TimeSpan.FromMilliseconds(Os.DoubleClickMs);

    void RebuildTray()
    {
        if (_tray is null) return;
        var menu = _trayMenu ??= new NativeMenu();
        menu.Items.Clear();
        NativeMenuItem Item(string text, Action click, bool? check = null, bool radio = false)
        {
            var i = new NativeMenuItem(text);
            if (check is bool c)
            {
                i.ToggleType = radio ? NativeMenuItemToggleType.Radio : NativeMenuItemToggleType.CheckBox;
                i.IsChecked = c;
            }
            i.Click += (_, _) => click();
            return i;
        }
        NativeMenuItem Sub(string text, params NativeMenuItem[] items)
        {
            var m = new NativeMenu();
            foreach (var x in items) m.Add(x);
            return new NativeMenuItem(text) { Menu = m };
        }

        if (_started) menu.Add(Item(_hidden ? "Show Ringside" : "Hide Ringside", () => SetHidden(!_hidden)));
        else menu.Add(Item("Finish setting up Ringside", ShowOnboarding));
        if (_widgets.FirstOrDefault() is { } widget)
            menu.Add(Item("Widget controls...", () => ShowPanel(widget.Position)));
        if (_started)
            menu.Add(Item("Reset position", ResetPosition));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Sub("View",
            Item("Card", () => Change(s => s.View = ViewKind.Card), _s.View == ViewKind.Card, true),
            Item("Pill", () => Change(s => s.View = ViewKind.Pill), _s.View == ViewKind.Pill, true),
            Item("Orb", () => Change(s => s.View = ViewKind.Orb), _s.View == ViewKind.Orb, true)));
        menu.Add(Sub("Show limits as",
            Item("Used (fills up)", () => Change(s => s.Fill = FillMode.Used), _s.Fill == FillMode.Used, true),
            Item("Left (drains like a tank)", () => Change(s => s.Fill = FillMode.Left), _s.Fill == FillMode.Left, true)));
        if (_s.ShowClaude && _s.ShowCodex)
            menu.Add(Item(_s.Split ? "Combine into one" : "Split apart", () => ToggleSplit()));
        menu.Add(Item("Keep on top", () => Change(s => s.Topmost = !s.Topmost), _s.Topmost));
        if (Os.SupportsClickThrough)
            menu.Add(Item("Click-through", () => Change(s => s.ClickThrough = !s.ClickThrough), _s.ClickThrough));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Settings...", OpenSettings));
        menu.Add(Item("Provider usage...", OpenProviders));
        menu.Add(Item("Refresh now", () => _ = RefreshAsync()));
        if (_updates?.AvailableVersion is { } available) menu.Add(Item($"Update to {available}", _updates.StartUpdate));
        menu.Add(new NativeMenuItemSeparator());
        menu.Add(Item("Quit Ringside", Quit));
        if (!ReferenceEquals(_tray.Menu, menu)) _tray.Menu = menu;
    }

    void UpdateTrayIcon()
    {
        if (_tray is null) return;
        string tip = TrayArt.Tooltip(_last, _s);
        string key = tip + "|" + _s.ClaudeColor + _s.CodexColor + _s.Colors + _s.LevelColors + _s.Fill;
        if (key == _trayKey) return;
        _trayKey = key;
        _tray.Icon = TrayArt.Render(_last, _s);
        _tray.ToolTipText = tip;
    }

    public void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _claudeSessions.SetEnabled(false);
        _poll.Stop();
        _updateTimer.Stop();
        _s.Save();
        if (_tray is not null) { _tray.IsVisible = false; _tray.Dispose(); }
        _life.Shutdown();
    }
}
