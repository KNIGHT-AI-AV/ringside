using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using Ringside.Platform;
using Ringside.Ui;

namespace Ringside;

/// <summary>Base for Ringside's own small borderless windows: a dark card with a soft shadow.</summary>
public abstract class CardWindow : Window
{
    protected readonly Border Card;

    protected CardWindow(double width, double radius = 14)
    {
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Icon = App.WindowIcon;
        if (Os.IsLinux) RenderOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
        Card = new Border
        {
            Width = width,
            CornerRadius = new CornerRadius(radius),
            BorderThickness = new Thickness(1),
            Background = Kit.Res("CardFill"),
            BorderBrush = Kit.Res("CardEdge"),
            BoxShadow = BoxShadows.Parse("0 8 28 0 #8C000000"),
            Margin = new Thickness(18),
        };
        Content = Card;
    }

    protected void FocusOnOpen(Control initial)
    {
        ShowActivated = true;
        Opened += (_, _) => Dispatcher.UIThread.Post(() =>
        {
            if (!IsVisible) return;
            Activate();
            initial.Focus(NavigationMethod.Tab);
        }, DispatcherPriority.Input);
    }

    // Keep the preferred desktop design when it fits. The borderless shadow occupies
    // 18 DIPs on each side, including on displays with fractional scaling.
    protected void FitDialog(Action<Size> layout)
    {
        PixelRect area = default;
        double scale = 0;
        void Refit()
        {
            var screen = IsVisible ? Screens.ScreenFromWindow(this) ?? Screens.Primary : Screens.Primary;
            if (screen is null || (screen.WorkingArea == area && scale == screen.Scaling)) return;
            area = screen.WorkingArea;
            scale = screen.Scaling;
            var size = new Size(Math.Max(1, Math.Floor(area.Width / scale) - 36),
                Math.Max(1, Math.Floor(area.Height / scale) - 36));
            layout(size);
        }
        void KeepVisible()
        {
            if (!IsVisible || scale <= 0) return;
            var size = new PixelSize((int)Math.Ceiling(ClientSize.Width * scale), (int)Math.Ceiling(ClientSize.Height * scale));
            var next = Clamp(Position, size, area);
            if (next != Position) Position = next;
        }
        void Changed(object? sender, EventArgs e)
        {
            Refit();
            // A monitor can disappear without changing this window's client size.
            Dispatcher.UIThread.Post(KeepVisible, DispatcherPriority.Background);
        }
        Refit();
        Opened += (_, _) =>
        {
            Screens.Changed += Changed;
            Refit();
            Dispatcher.UIThread.Post(KeepVisible, DispatcherPriority.Background);
        };
        Closed += (_, _) => Screens.Changed -= Changed;
        PositionChanged += (_, _) => Refit();
        SizeChanged += (_, _) => Dispatcher.UIThread.Post(KeepVisible, DispatcherPriority.Background);
    }

    /// <summary>Keep the whole window on the display that received the click.</summary>
    protected static PixelPoint Clamp(PixelPoint wanted, PixelSize size, PixelRect wa)
    {
        int x = Math.Clamp(wanted.X, wa.X, Math.Max(wa.X, wa.Right - size.Width));
        int y = Math.Clamp(wanted.Y, wa.Y, Math.Max(wa.Y, wa.Bottom - size.Height));
        return new PixelPoint(x, y);
    }

    protected PixelSize Measured(double scaling)
    {
        Card.Measure(Size.Infinity);
        var d = Card.DesiredSize;
        // DesiredSize already includes the card's 18 DIP shadow margin on each side.
        return new PixelSize((int)Math.Ceiling(d.Width * scaling), (int)Math.Ceiling(d.Height * scaling));
    }
}

/// <summary>
/// Widget controls opened from the meter or the native tray menu.
/// </summary>
public sealed class QuickPanel : CardWindow
{
    public sealed record Actions(
        Action<ViewKind> View, Action<FillMode> Fill, Action ToggleSplit, Action ToggleTopmost, Action ToggleClickThrough,
        Action Settings, Action Refresh, Action ToggleVisibility, Action? Restart, string? RestartLabel, Action Quit,
        Action? Providers = null, Func<Control>? Summary = null, Action? ResetPosition = null);

    bool _closing;
    readonly ScrollViewer _viewport;

    public QuickPanel(Settings s, Actions a, bool widgetHidden = false) : base(250)
    {
        Title = "Ringside controls";
        ShowInTaskbar = false;
        Topmost = true;
        Card.Padding = new Thickness(12, 12, 12, 8);

        var stack = new StackPanel { Spacing = 2 };
        var heading = Kit.Lockup(96);
        heading.Margin = new Thickness(4, 0, 0, 8);
        stack.Children.Add(heading);

        stack.Children.Add(Caption("View"));
        stack.Children.Add(Wide(Kit.Segments(new[] { (ViewKind.Card, "Card"), (ViewKind.Pill, "Pill"), (ViewKind.Orb, "Orb") }, s.View, v => { a.View(v); }, fill: true)));
        stack.Children.Add(Caption("Show limits as"));
        stack.Children.Add(Wide(Kit.Segments(new[] { (FillMode.Used, "Used ↑"), (FillMode.Left, "Left ↓") }, s.Fill, f => { a.Fill(f); }, fill: true)));
        stack.Children.Add(Separator());

        if (s.ShowClaude && s.ShowCodex)
            stack.Children.Add(Item(s.Split ? "combine" : "split", s.Split ? "Combine into one" : "Split apart", null, a.ToggleSplit));
        stack.Children.Add(Item("pin", "Keep on top", s.Topmost, a.ToggleTopmost));
        if (Os.SupportsClickThrough)
            stack.Children.Add(Item("through", "Click-through", s.ClickThrough, a.ToggleClickThrough, hint: "Turn off from the " + Os.TrayName + " icon"));
        if (a.ResetPosition is not null)
            stack.Children.Add(Item("recenter", "Reset position", null, a.ResetPosition));
        stack.Children.Add(Separator());
        var settings = Item("gear", "Settings...", null, a.Settings);
        stack.Children.Add(settings);
        if (a.Providers is not null)
        {
            stack.Children.Add(Item("connection", "Provider usage...", null, a.Providers));
            if (s.ShowProviderSummary && a.Summary is not null)
                stack.Children.Add(a.Summary());
        }
        stack.Children.Add(Item("refresh", "Refresh now", null, a.Refresh));
        if (a.Restart is not null) stack.Children.Add(Item("spark", a.RestartLabel ?? "Restart to update", null, a.Restart));
        stack.Children.Add(Item(widgetHidden ? "show" : "hideview", widgetHidden ? "Show Ringside" : "Hide Ringside",
            null, a.ToggleVisibility));
        stack.Children.Add(Item("power", "Quit Ringside", null, a.Quit));
        _viewport = new ScrollViewer { Content = stack };
        Card.Child = _viewport;
        FocusOnOpen(settings);

        Deactivated += (_, _) => SafeClose();
        KeyDown += (_, e) => { if (e.Key == Key.Escape) SafeClose(); };
    }

    void SafeClose()
    {
        if (_closing) return;
        _closing = true;
        Dispatcher.UIThread.Post(Close);
    }

    public void ShowAt(PixelPoint screenPoint)
    {
        var screen = Screens.ScreenFromPoint(screenPoint) ?? Screens.Primary;
        double sc = screen?.Scaling ?? 1;
        if (screen is not null)
            _viewport.MaxHeight = Math.Max(100, screen.WorkingArea.Height / sc - 60);
        int g = (int)(18 * sc);
        var wanted = new PixelPoint(screenPoint.X - g + 4, screenPoint.Y - g + 4);
        Position = screen is null ? wanted : Clamp(wanted, Measured(sc), screen.WorkingArea);

        // Before Show the ScrollViewer has no template yet. Recheck using the actual
        // borderless client size, including when pinned provider rows change height.
        void Fit()
        {
            if (screen is null || !IsVisible || _closing || ClientSize.Width <= 0 || ClientSize.Height <= 0) return;
            var size = new PixelSize((int)Math.Ceiling(ClientSize.Width * sc), (int)Math.Ceiling(ClientSize.Height * sc));
            var next = Clamp(wanted, size, screen.WorkingArea);
            if (Position != next) Position = next;
        }
        SizeChanged += (_, _) => Fit();
        Show();
        Activate();
        Dispatcher.UIThread.Post(Fit, DispatcherPriority.Background);
    }

    static Control Wide(Control c) { c.HorizontalAlignment = HorizontalAlignment.Stretch; c.Margin = new Thickness(0, 0, 0, 6); return c; }

    static TextBlock Caption(string text) => new()
    {
        Text = text, FontFamily = Brand.TitleFace, FontSize = 12, FontWeight = Brand.TitleWeight, LetterSpacing = Brand.ModuleTracking,
        Foreground = Brand.Fg2Brush, Margin = new Thickness(4, 2, 0, 5),
    };

    static Border Separator() => new() { Height = 1, Background = Kit.Res("Hairline"), Margin = new Thickness(2, 4) };

    Button Item(string icon, string text, bool? check, Action click, string? hint = null)
    {
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("22,*,Auto") };
        grid.Children.Add(Brand.Icon(icon, 15, Brand.Fg2Brush));
        var label = new TextBlock
        {
            Text = text, FontSize = 13, FontWeight = FontWeight.Medium, Foreground = Brand.Fg1Brush,
            VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(7, 0, 0, 0),
        };
        Grid.SetColumn(label, 1);
        grid.Children.Add(label);
        if (check == true)
        {
            var mark = Brand.Icon("check", 14, Kit.Res("LinkInk"));
            Grid.SetColumn(mark, 2);
            grid.Children.Add(mark);
        }
        var b = new Button
        {
            Classes = { "panel-action" },
            Content = grid, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Stretch,
            Padding = new Thickness(8, 7),
        };
        Avalonia.Automation.AutomationProperties.SetName(b, text);
        if (hint is not null) ToolTip.SetTip(b, hint);
        b.Click += (_, _) => { SafeClose(); click(); };
        return b;
    }
}

/// <summary>Ringside's own notification card: the same look on Windows, macOS and Linux.</summary>
public sealed class Toast : CardWindow
{
    /// <summary>A button on the card. The card closes after a click unless it is about to say something new.</summary>
    internal sealed record Choice(string Label, Action Click, bool Primary = false, bool KeepOpen = false);

    static readonly List<Toast> Open = new();
    readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(7) };
    readonly TextBlock _title = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Brand.Fg1Brush, TextWrapping = TextWrapping.Wrap };
    readonly TextBlock _body = new() { FontSize = 12, LineHeight = 17, Foreground = Brand.Fg2Brush, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 3, 0, 0) };
    readonly StackPanel _choices = new() { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 8, 0, 0) };
    readonly Border _bar;
    readonly RingGauge _ring;
    bool _stays;

    /// <summary>The person closed the card themselves, with its close button or Later.</summary>
    internal bool Dismissed { get; private set; }

    /// <summary>A card with its own buttons that stays up for a set time, or until it is changed when that is null.</summary>
    internal Toast(string title, string body, Color accent, TimeSpan? stay, params Choice[] choices) : this(title, body, accent, null)
    {
        Cursor = Card.Cursor = null;
        Say(title, body, null, stay, choices);
    }

    /// <summary>Changes what the card says while it is up. The ring fills with the real percentage.</summary>
    internal void Say(string title, string body, int? percent, TimeSpan? stay, params Choice[] choices)
    {
        _title.Text = title;
        _body.Text = body;
        _body.IsVisible = body.Length > 0;
        _ring.IsVisible = percent is not null;
        _bar.IsVisible = percent is null;
        _ring.Value = percent ?? 0;
        Avalonia.Automation.AutomationProperties.SetName(_ring, percent is { } p ? $"{p}% downloaded" : "");
        // Progress arrives many times a second at best; the same buttons must keep their focus.
        if (!choices.Select(c => c.Label).SequenceEqual(_choices.Children.OfType<Button>().Select(b => b.Content as string)))
        {
            _choices.Children.Clear();
            foreach (var c in choices)
            {
                void Click() { c.Click(); if (!c.KeepOpen) Close(); }
                var button = c.Primary ? Kit.Primary(c.Label, Click) : Kit.Ghost(c.Label, Click);
                if (c.Primary) button.Padding = new Thickness(16, 8);
                button.VerticalAlignment = VerticalAlignment.Stretch; // one height for the row
                _choices.Children.Add(button);
            }
        }
        _choices.IsVisible = choices.Length > 0;
        _stays = stay is null;
        _timer.Stop();
        if (stay is { } time) _timer.Interval = time;
        if (IsVisible && !_stays && !IsPointerOver) _timer.Start();
    }

    internal void Dismiss() { Dismissed = true; Close(); }

    public Toast(string title, string body, Color accent, Action? clicked, string? actionLabel = null) : base(330)
    {
        ShowInTaskbar = false;
        ShowActivated = false;
        Topmost = true;
        Card.Padding = new Thickness(14, 12, 10, 13);
        var close = new Button { Classes = { "icon" }, Content = Brand.Icon("close"), VerticalAlignment = VerticalAlignment.Top };
        Avalonia.Automation.AutomationProperties.SetName(close, "Close");
        close.Click += (_, e) => { e.Handled = true; Dismiss(); };
        (_title.Text, _body.Text, _body.IsVisible, _choices.IsVisible) = (title, body, body.Length > 0, false);
        Avalonia.Automation.AutomationProperties.SetLiveSetting(_body, Avalonia.Automation.AutomationLiveSetting.Polite);
        var text = new StackPanel { Children = { _title, _body, _choices } };
        _bar = new Border { Width = 3, CornerRadius = new CornerRadius(2), Background = new SolidColorBrush(accent), Margin = new Thickness(0, 2, 12, 2) };
        _ring = new RingGauge
        {
            Width = 30, Height = 30, Thickness = 4, From = Color.Parse("#A99CFA"), To = Color.Parse("#7262EE"), Animate = true,
            Margin = new Thickness(0, 1, 12, 0), VerticalAlignment = VerticalAlignment.Top, IsVisible = false,
        };
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
        Grid.SetColumn(text, 1);
        Grid.SetColumn(close, 2);
        grid.Children.Add(_bar);
        grid.Children.Add(_ring);
        grid.Children.Add(text);
        grid.Children.Add(close);
        Card.Child = grid;
        if (actionLabel is not null && clicked is not null)
        {
            Say(title, body, null, _timer.Interval, new Choice(actionLabel, clicked, Primary: true), new Choice("Later", Dismiss));
        }
        else
        {
            Card.Cursor = new Cursor(StandardCursorType.Hand);
            PointerReleased += (_, _) => { if (_choices.IsVisible || _ring.IsVisible) return; clicked?.Invoke(); Close(); };
        }
        PointerEntered += (_, _) => _timer.Stop();
        PointerExited += (_, _) => { if (!_stays) _timer.Start(); };
        _timer.Tick += (_, _) => Close();
        Opened += (_, _) => { if (Os.IsWindows || Os.IsMac) Os.PrepareToast(this); };
        SizeChanged += (_, _) => { if (IsVisible) Restack(); };
        Closed += (_, _) => { _timer.Stop(); Open.Remove(this); Restack(); };
    }

    // Some X11 desktops enumerate displays without nominating a primary.
    internal static Screen? TargetScreen(Screen? primary, IReadOnlyList<Screen> screens) =>
        primary ?? screens.FirstOrDefault();

    /// <summary>Bottom-right on Windows and Linux (above the clock), top-right on macOS.</summary>
    public void Pop()
    {
        if (TargetScreen(Screens.Primary, Screens.All) is null)
        {
            Log.Write("notification skipped: no displays available");
            return;
        }
        if (UiMotion.Enabled)
        {
            Opacity = 0;
            Transitions = new Avalonia.Animation.Transitions
            {
                new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = UiMotion.Duration(125) },
            };
        }
        Open.Add(this);
        try
        {
            Restack();
            Show();
            Opacity = 1;
            if (!_stays) _timer.Start();
        }
        catch
        {
            Open.Remove(this);
            throw; // Controller.Notify logs the error.
        }
    }

    static void Restack()
    {
        int offset = 0;
        foreach (var t in Open.ToList())
        {
            var screen = TargetScreen(t.Screens.Primary, t.Screens.All);
            if (screen is null) continue;
            double sc = screen.Scaling;
            // Initial measurement precedes templates. Use the actual size as soon as it settles.
            var size = t.IsVisible && t.ClientSize.Width > 0 && t.ClientSize.Height > 0
                ? new PixelSize((int)Math.Ceiling(t.ClientSize.Width * sc), (int)Math.Ceiling(t.ClientSize.Height * sc))
                : t.Measured(sc);
            var wa = screen.WorkingArea;
            int gap = (int)(4 * sc);
            int x = wa.Right - size.Width + gap;
            int y = Os.IsMac ? wa.Y - gap + offset : wa.Bottom - size.Height + gap - offset;
            var next = new PixelPoint(x, y);
            if (next != t.Position) t.Position = next;
            offset += size.Height - (int)(30 * sc);
        }
    }
}
