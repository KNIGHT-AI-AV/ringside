using System;
using System.Collections.Generic;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Threading;
using Ringside.Platform;
using Ringside.Ui;

namespace Ringside;

/// <summary>
/// A floating meter on the desktop. Combined, one window shows both apps; split apart,
/// each app gets its own window, and dropping one onto the other joins them again.
/// </summary>
public sealed class WidgetWindow : Window
{
    const double Gap = 16, SnapZone = 28, JoinZone = 24;

    readonly Settings _s;
    readonly WidgetView _view;
    public readonly string Key; // "Both", "Claude" or "Codex"
    public readonly IReadOnlyList<string> Providers;
    internal WidgetWindow? Partner { get; set; }

    bool _placed, _anchoring, _hovered, _dragging, _moved, _displayChanged;
    PixelPoint _dragStartScreen, _dragStartPos, _initialSpot;
    WidgetWindow? _startupPeer;
    Size _lastSize;
    PixelPoint? _centerAt;
    readonly DispatcherTimer _guard = new() { Interval = TimeSpan.FromSeconds(3) };
    int _guardTicks;
    bool _fullScreenHidden;

    public event Action<WidgetWindow, PixelPoint>? MenuRequested;
    public event Action? SettingsRequested;
    public event Action? CycleViewRequested;
    public event Action? SplitToggleRequested;
    public event Action? PinToggleRequested;
    public event Action<WidgetWindow>? HideRequested;
    public event Action<WidgetWindow>? DragEnded;
    public event Action? Interacted;

    public WidgetWindow(Settings settings, string key, IReadOnlyList<string> providers, bool showHint)
    {
        _s = settings;
        Key = key;
        Providers = providers;
        Title = "Ringside";
        SystemDecorations = SystemDecorations.None;
        TransparencyLevelHint = new[] { WindowTransparencyLevel.Transparent };
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        CanResize = false;
        SizeToContent = SizeToContent.WidthAndHeight;
        WindowStartupLocation = WindowStartupLocation.Manual;
        if (Os.IsLinux) RenderOptions.SetTextRenderingMode(this, TextRenderingMode.Antialias);
        Icon = App.WindowIcon;

        _view = new WidgetView { ShowHint = showHint };
        _view.SettingsRequested += () => SettingsRequested?.Invoke();
        _view.CycleViewRequested += () => CycleViewRequested?.Invoke();
        _view.SplitToggleRequested += () => SplitToggleRequested?.Invoke();
        _view.PinToggleRequested += () => PinToggleRequested?.Invoke();
        _view.HideRequested += () => HideRequested?.Invoke(this);
        _view.Configure(settings, providers);
        _view.SetCombineRecovery(Os.IsSwaySession(Os.IsLinux,
            Environment.GetEnvironmentVariable("SWAYSOCK"), Environment.GetEnvironmentVariable("XDG_CURRENT_DESKTOP")));
        Content = _view;
        Opacity = 0;

        _guard.Tick += (_, _) => Guard();
        Opened += (_, _) =>
        {
            Os.PrepareWidget(this, _s);
            _guard.Start();
        };
        Screens.Changed += OnDisplayChanged;
        ScalingChanged += OnDisplayChanged;
        Closed += (_, _) =>
        {
            _guard.Stop();
            Screens.Changed -= OnDisplayChanged;
            ScalingChanged -= OnDisplayChanged;
        };
    }

    public void Show(Reading r) => _view.Show(r);

    /// <summary>Re-applies every setting. The docked edges stay where they are.</summary>
    public void Apply(bool hint)
    {
        _view.ShowHint = hint;
        _view.Configure(_s, Providers);
        _view.ShowControls(_hovered);
        Os.ApplyTopmost(this, _s.Topmost);
        Os.ApplyClickThrough(this, _s.ClickThrough);
        if (!_hovered) Opacity = _s.Opacity;
    }

    // ---- placement --------------------------------------------------------------------

    (int? X, int? Y) Saved => Key switch
    {
        "Claude" => (_s.ClaudeX, _s.ClaudeY),
        "Codex" => (_s.CodexX, _s.CodexY),
        _ => (_s.X, _s.Y),
    };

    public void SavePosition()
    {
        var p = Position;
        switch (Key)
        {
            case "Claude": _s.ClaudeX = p.X; _s.ClaudeY = p.Y; break;
            case "Codex": _s.CodexX = p.X; _s.CodexY = p.Y; break;
            default: _s.X = p.X; _s.Y = p.Y; break;
        }
        _s.Save();
    }

    /// <summary>Puts the window where it was, or at the first-run spot, then fades it in.</summary>
    public void Place(PixelPoint? requested = null)
    {
        var (x, y) = Saved;
        var saved = x is int sx && y is int sy ? new PixelPoint(sx, sy) : (PixelPoint?)null;
        var preferred = requested ?? saved;
        bool besidePartner = Partner is { _placed: true } && (preferred is null || DisplayAt(preferred.Value) is null);
        var pos = Placement(preferred);
        if (!_placed)
        {
            _initialSpot = pos;
            // Only the second window owns the one-shot post-map check.
            if (Partner is { _placed: true } peer && peer._initialSpot != pos)
                _startupPeer = peer;
        }
        _anchoring = false;
        Position = pos;
        _placed = true;
        if (!IsVisible) Show();
        FadeTo(_s.Opacity);
        SavePosition();
        // The first poll may arrive during layout. Refit the final size before edge anchoring
        // begins, keeping a newly split meter beside its partner as both labels grow.
        Dispatcher.UIThread.Post(() =>
        {
            _lastSize = ClientSize;
            _anchoring = true;
            if (!IsVisible || _dragging || Position != pos) return;
            var fit = Placement(besidePartner ? null : Position);
            if (Position == fit) return;
            Position = fit;
            SavePosition();
        }, DispatcherPriority.Background);
    }

    /// <summary>
    /// Call just before the view changes: the resize that follows keeps the widget centred on
    /// its current centre instead of sliding toward a screen edge.
    /// </summary>
    public void CenterNextResize()
    {
        if (!_placed || !IsVisible) return;
        double sc = RenderScaling;
        _centerAt = Layout.Center(Position, new PixelSize((int)Math.Round(ClientSize.Width * sc), (int)Math.Round(ClientSize.Height * sc)));
        // Layout runs before ContextIdle, so every resize this switch causes is centred, and nothing after it.
        Dispatcher.UIThread.Post(() => _centerAt = null, DispatcherPriority.ContextIdle);
    }

    Avalonia.Platform.Screen? DisplayAt(PixelPoint point) =>
        Screens.All.FirstOrDefault(s => s.WorkingArea.Contains(new PixelPoint(point.X + 60, point.Y + 40)));

    internal bool HasReachablePosition => Saved is (int x, int y) && DisplayAt(new PixelPoint(x, y)) is not null;

    PixelPoint Placement(PixelPoint? preferred)
    {
        if (preferred is { } p && DisplayAt(p) is { } destination)
            return ClampToArea(p, MeasuredPixels(destination.Scaling), destination.WorkingArea, destination.Scaling);
        if (Partner is { _placed: true } partner && DisplayAt(partner.Position) is { } screen)
        {
            double scale = screen.Scaling;
            var size = MeasuredPixels(scale);
            var other = partner.MeasuredPixels(scale);
            var wa = screen.WorkingArea;
            var origin = partner.Position;
            // The shadow gutters can overlap. Keep a visible 14 DIP gap between the cards.
            int spacing = (int)Math.Round((14 - 2 * WidgetView.Gutter) * scale);
            int right = origin.X + other.Width + spacing, left = origin.X - size.Width - spacing;
            int x = origin.X + other.Width / 2 > wa.X + wa.Width / 2 ? left : right;
            var beside = ClampToArea(new PixelPoint(x, origin.Y), size, wa, scale);
            if (beside.X <= left || beside.X >= right) return beside;
            int y = origin.Y + other.Height / 2 > wa.Y + wa.Height / 2
                ? origin.Y - size.Height - spacing : origin.Y + other.Height + spacing;
            return ClampToArea(new PixelPoint(origin.X, y), size, wa, scale);
        }
        var primarySize = MeasuredPixels((Screens.Primary ?? Screens.All.FirstOrDefault())?.Scaling ?? 1);
        return KeepOnScreen(FirstRunSpot(primarySize), primarySize);
    }

    void CancelStartupCheck()
    {
        _startupPeer = null;
        if (Partner is { } peer) peer._startupPeer = null;
    }

    internal void CheckSplitStartup()
    {
        var peer = _startupPeer;
        _startupPeer = null;
        if (peer is null || Partner != peer || peer.Partner != this || !_s.Split ||
            !_anchoring || !peer._anchoring || !IsVisible || !peer.IsVisible ||
            _dragging || peer._dragging || _moved || peer._moved ||
            _fullScreenHidden || peer._fullScreenHidden) return;

        // A compositor can center both windows after Show, overriding distinct
        // requests. Leave partial overlaps and ordinary user placement alone.
        if (Position != peer.Position || DisplayAt(Position) is null) return;
        var next = Placement(null);
        var moved = CardRect.Translate(new PixelVector(next.X - Position.X, next.Y - Position.Y));
        if (moved.Intersects(peer.CardRect)) return;
        // The compositor can decline this request. Never retry or save it as a user move.
        Position = next;
    }

    internal void OnDisplayChanged(object? sender, EventArgs args)
    {
        if (_displayChanged) return;
        _displayChanged = true;
        Dispatcher.UIThread.Post(RecoverIfLost, DispatcherPriority.Background);
    }

    internal void RecoverIfLost()
    {
        if (!_placed || _dragging || !IsVisible || _fullScreenHidden || Screens.All.Count == 0) return;
        var screen = DisplayAt(Position);
        if (screen is not null && !_displayChanged) return;
        _displayChanged = false;
        PixelPoint next;
        if (screen is null) next = Placement(null);
        else
        {
            // Only correct clipping after an actual display change. A visible anchor
            // does not imply that the whole meter or its controls still fit.
            var sc = screen.Scaling;
            var size = MeasuredPixels(sc);
            next = RefitAfterDisplayChange(Position, size, screen.WorkingArea, sc);
            if (next == Position) return;
            if (Partner is { _placed: true } peer && DisplayAt(peer.Position) == screen)
            {
                var other = peer.MeasuredPixels(sc);
                int gutter = (int)(WidgetView.Gutter * sc);
                if (next.X + size.Width - 2 * gutter > peer.Position.X &&
                    peer.Position.X + other.Width - 2 * gutter > next.X &&
                    next.Y + size.Height - gutter > peer.Position.Y &&
                    peer.Position.Y + other.Height - gutter > next.Y)
                    next = Placement(null);
            }
        }
        if (next == Position) return;
        Position = next;
        SavePosition();
    }

    internal static PixelPoint RefitAfterDisplayChange(PixelPoint pos, PixelSize size, PixelRect area, double sc)
    {
        int gutter = (int)(WidgetView.Gutter * sc);
        bool fitsWidth = pos.X + gutter >= area.X && pos.X + size.Width - gutter <= area.Right;
        bool fitsHeight = pos.Y + gutter >= area.Y && pos.Y + size.Height <= area.Bottom;
        if (fitsWidth && fitsHeight) return pos;
        var clamped = ClampToArea(pos, size, area, sc);
        return new PixelPoint(fitsWidth ? pos.X : clamped.X, fitsHeight ? pos.Y : clamped.Y);
    }

    /// <summary>Pulls a spot back inside the work area, e.g. when a bigger meter takes a smaller one's place.</summary>
    PixelPoint KeepOnScreen(PixelPoint pos, PixelSize size)
    {
        var screen = Screens.ScreenFromPoint(new PixelPoint(pos.X + size.Width / 2, pos.Y + size.Height / 2))
                     ?? Screens.ScreenFromPoint(pos) ?? Screens.Primary;
        if (screen is null) return pos;
        return ClampToArea(pos, size, screen.WorkingArea, screen.Scaling);
    }

    internal static PixelPoint ClampToArea(PixelPoint pos, PixelSize size, PixelRect wa, double sc)
    {
        int gutter = (int)(WidgetView.Gutter * sc), gap = (int)(Gap * sc);
        int minX = wa.X + gap - gutter, maxX = wa.Right - gap - (size.Width - gutter);
        int minY = wa.Y + gap - gutter, maxY = wa.Bottom - size.Height;
        return new PixelPoint(Math.Clamp(pos.X, minX, Math.Max(minX, maxX)), Math.Clamp(pos.Y, minY, Math.Max(minY, maxY)));
    }

    PixelSize MeasuredPixels(double scaling)
    {
        _view.Measure(Size.Infinity);
        var d = _view.DesiredSize;
        return new PixelSize((int)Math.Ceiling(d.Width * scaling), (int)Math.Ceiling(d.Height * scaling));
    }

    // First run: Windows and Linux put it bottom-right, above the clock, where it covers no
    // title-bar buttons; macOS puts it top-right, under the menu bar, clear of the Dock.
    PixelPoint FirstRunSpot(PixelSize size)
    {
        var screen = Screens.Primary ?? Screens.All.FirstOrDefault();
        if (screen is null) return new PixelPoint(100, 100);
        var wa = screen.WorkingArea;
        double sc = screen.Scaling;
        int gutter = (int)(WidgetView.Gutter * sc), gap = (int)(Gap * sc);
        int x = wa.Right - gap - (size.Width - gutter);
        int y = Os.IsMac ? wa.Y + gap - gutter : wa.Bottom - size.Height;
        return new PixelPoint(x, y);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == IsVisibleProperty && !IsVisible) CancelStartupCheck();
        if (change.Property != ClientSizeProperty || !_placed || !_anchoring || _dragging) return;
        var now = ClientSize;
        var old = _lastSize;
        _lastSize = now;
        if (old.Width <= 0 || Screens.ScreenFromWindow(this) is not { } screen) return;
        double sc = RenderScaling;
        if (_centerAt is { } c)
        {
            // A view switch: the new view sits centred where the old one was, pulled back on screen if needed.
            var size = new PixelSize((int)Math.Round(now.Width * sc), (int)Math.Round(now.Height * sc));
            Position = KeepOnScreen(Layout.CenteredAt(c, size), size);
            SavePosition();
            return;
        }
        // Content grew or shrank (a forecast line, a note): grow inward from whichever edges it is docked to.
        var wa = screen.WorkingArea;
        int dx = (int)Math.Round((now.Width - old.Width) * sc), dy = (int)Math.Round((now.Height - old.Height) * sc);
        int oldW = (int)(old.Width * sc), oldH = (int)(old.Height * sc);
        bool right = Position.X + oldW / 2 > wa.X + wa.Width / 2;
        bool bottom = Position.Y + oldH / 2 > wa.Y + wa.Height / 2;
        if ((right && dx != 0) || (bottom && dy != 0))
        {
            Position = new PixelPoint(Position.X - (right ? dx : 0), Position.Y - (bottom ? dy : 0));
            SavePosition();
        }
    }

    void Snap()
    {
        if (Screens.ScreenFromWindow(this) is not { } screen) return;
        var wa = screen.WorkingArea;
        double sc = RenderScaling;
        int gutter = (int)(WidgetView.Gutter * sc), gap = (int)(Gap * sc), zone = (int)(SnapZone * sc);
        int w = (int)(ClientSize.Width * sc), h = (int)(ClientSize.Height * sc);
        int left = Position.X + gutter, top = Position.Y + gutter, right = Position.X + w - gutter, bottom = Position.Y + h;
        int x = Position.X, y = Position.Y;
        if (Math.Abs(left - wa.X) < zone) x = wa.X + gap - gutter;
        else if (Math.Abs(wa.Right - right) < zone) x = wa.Right - gap - (w - gutter);
        if (Math.Abs(top - wa.Y) < zone) y = wa.Y + gap - gutter;
        else if (Math.Abs(wa.Bottom - bottom) < zone) y = wa.Bottom - h;
        Position = new PixelPoint(x, y);
    }

    /// <summary>The visible card in screen pixels, without the shadow gutter.</summary>
    public PixelRect CardRect
    {
        get
        {
            double sc = RenderScaling;
            int g = (int)(WidgetView.Gutter * sc);
            return new PixelRect(Position.X + g, Position.Y + g,
                Math.Max(1, (int)(ClientSize.Width * sc) - 2 * g),
                Math.Max(1, (int)(ClientSize.Height * sc) - (int)(WidgetView.ControlsGutter * sc) - g));
        }
    }

    /// <summary>Whether this window was dropped on top of (or right against) the other one.</summary>
    public bool Touches(WidgetWindow other)
    {
        int zone = (int)(JoinZone * RenderScaling);
        var a = CardRect;
        var b = other.CardRect;
        return a.X - zone < b.X + b.Width && b.X < a.X + a.Width + zone &&
               a.Y - zone < b.Y + b.Height && b.Y < a.Y + a.Height + zone;
    }

    // ---- pointer ----------------------------------------------------------------------

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        CancelStartupCheck();
        base.OnPointerPressed(e);
        var point = e.GetCurrentPoint(this);
        if (point.Properties.IsRightButtonPressed)
        {
            e.Handled = true;
            return;
        }
        if (!point.Properties.IsLeftButtonPressed) return;
        if (e.ClickCount == 2)
        {
            Interacted?.Invoke();
            CycleViewRequested?.Invoke();
            e.Handled = true;
            return;
        }
        _dragging = true;
        _moved = false;
        _dragStartScreen = this.PointToScreen(point.Position);
        _dragStartPos = Position;
        e.Pointer.Capture(this);
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (!_dragging) return;
        var now = this.PointToScreen(e.GetPosition(this));
        int dx = now.X - _dragStartScreen.X, dy = now.Y - _dragStartScreen.Y;
        if (!_moved && Math.Abs(dx) + Math.Abs(dy) < 4) return;
        _moved = true;
        Position = new PixelPoint(_dragStartPos.X + dx, _dragStartPos.Y + dy);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.InitialPressMouseButton == MouseButton.Right)
        {
            Interacted?.Invoke();
            MenuRequested?.Invoke(this, this.PointToScreen(e.GetPosition(this)));
            e.Handled = true;
            return;
        }
        if (!_dragging) return;
        _dragging = false;
        e.Pointer.Capture(null);
        if (!_moved) return;
        Snap();
        _lastSize = ClientSize;
        SavePosition();
        Interacted?.Invoke();
        DragEnded?.Invoke(this);
    }

    protected override void OnPointerEntered(PointerEventArgs e)
    {
        base.OnPointerEntered(e);
        _hovered = true;
        FadeTo(1);
        _view.ShowControls(true);
    }

    protected override void OnPointerExited(PointerEventArgs e)
    {
        base.OnPointerExited(e);
        _hovered = false;
        FadeTo(_s.Opacity);
        _view.ShowControls(false);
    }

    void FadeTo(double to)
    {
        if (!UiMotion.Enabled) Transitions = null;
        else Transitions ??= new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = UiMotion.Duration(140) },
        };
        Opacity = to;
    }

    void Guard()
    {
        // Step aside for full-screen video, games and presentations, like notifications do.
        bool fullScreen = _s.HideOverFullScreen && Os.FullScreenAppActive();
        if (fullScreen != _fullScreenHidden)
        {
            _fullScreenHidden = fullScreen;
            _view.IsVisible = !fullScreen;
        }
        if (++_guardTicks % 10 == 0 && _s.Topmost && IsVisible) Os.Reassert(this);
        RecoverIfLost();
        if (_guardTicks == 1) CheckSplitStartup();
        else RevealStackedControls(Os.IsLinux);
    }

    internal void RevealStackedControls(bool linux)
    {
        if (linux && _s.Split && Partner is { } peer && peer.Partner == this &&
            IsVisible && peer.IsVisible && !_fullScreenHidden && !peer._fullScreenHidden &&
            !_dragging && !peer._dragging && Position == peer.Position && CardRect.Intersects(peer.CardRect))
        {
            // A denied request can leave either window on top. Latch the action
            // on both until the pair is rebuilt so a hover can never remove it.
            _view.SetCombineRecovery(true);
            peer._view.SetCombineRecovery(true);
        }
    }
}
