using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;

namespace Ringside.Ui;

/// <summary>
/// The meter itself, in any of its three views. The live widget, the settings preview, the
/// onboarding cards and the README renders all draw through this one control.
/// </summary>
public sealed class WidgetView : UserControl
{
    public const double Gutter = 18; // room for the soft shadow around the card
    public const double ControlsGutter = 32;
    static readonly FontFeatureCollection QuotaDigits = new() { FontFeature.Parse("tnum") };

    Settings _s = new();
    IReadOnlyList<string> _providers = new[] { "Claude", "Codex" };
    readonly bool _animate;
    Reading? _last;

    readonly LayoutTransformControl _scaler = new() { ClipToBounds = false };
    readonly Grid _shell = new() { HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    readonly Border _card = new();
    readonly Grid _layer = new();
    readonly Border _controls;
    readonly List<IPart> _parts = new();
    Button? _splitButton, _pinButton;
    readonly Button _combine = new()
    {
        Classes = { "ghost" }, Content = "Combine", Width = 58, Height = 26, MinHeight = 0, MinWidth = 0,
        Padding = new Thickness(1, 0), FontSize = 11.5, Focusable = true
    };
    bool _recoveryRequested, _recovering;

    public event Action? SettingsRequested;
    public event Action? CycleViewRequested;
    public event Action? SplitToggleRequested;
    public event Action? PinToggleRequested;
    public event Action? HideRequested;

    /// <summary>First-run tip under the card; hidden once the user has moved or clicked it.</summary>
    public bool ShowHint { get; set; }

    /// <summary>The hover buttons on the widget; off for previews and still renders.</summary>
    public bool Interactive { get; init; } = true;

    public ViewKind View => _s.View;

    public WidgetView(bool animate = true)
    {
        _animate = animate;
        _card.BorderThickness = new Thickness(1);
        _card.Background = (IBrush)Application.Current!.FindResource("CardFill")!;
        _card.BorderBrush = (IBrush)Application.Current!.FindResource("CardEdge")!;
        _card.BoxShadow = BoxShadows.Parse("0 5 19 0 #66000000");
        _card.Child = _layer;
        _scaler.Child = _card;
        // The card keeps its own size even when a parent stretches the view.
        _scaler.HorizontalAlignment = HorizontalAlignment.Center;
        _scaler.VerticalAlignment = VerticalAlignment.Center;
        _controls = BuildControls();
        _shell.Children.Add(_scaler);
        Content = _shell;
    }

    public void Configure(Settings settings, IReadOnlyList<string> providers)
    {
        _s = settings;
        _providers = providers.Where(settings.Shows).ToList();
        if (_providers.Count == 0) _providers = providers.ToList();
        Rebuild();
        if (_last is not null) Show(_last);
    }

    public void Show(Reading r)
    {
        _last = r;
        foreach (var p in _parts) p.Update(r, _s);
    }

    internal void SetCombineRecovery(bool enabled)
    {
        if (_recoveryRequested == enabled) return;
        _recoveryRequested = enabled;
        if (Interactive)
        {
            ConfigureTools();
            ShowControls(false);
        }
    }

    public void ShowControls(bool on)
    {
        bool want = Interactive && (on || _recovering);
        _controls.IsHitTestVisible = want;
        _controls.Opacity = want ? 1 : 0;
    }

    // ---- layout -----------------------------------------------------------------------

    void Rebuild()
    {
        _parts.Clear();
        _layer.Children.Clear();
        _scaler.Margin = new Thickness(Gutter, Gutter, Gutter, Interactive ? ControlsGutter : Gutter);
        double scale = _s.Scale;
        _scaler.LayoutTransform = Math.Abs(scale - 1) < 0.01 ? null : new ScaleTransform(scale, scale);

        Control content = _s.View switch
        {
            ViewKind.Pill => BuildPill(),
            ViewKind.Orb => BuildOrb(),
            _ => BuildCard(),
        };
        _layer.Children.Add(content);
        if (Interactive)
        {
            if (!_shell.Children.Contains(_controls)) _shell.Children.Add(_controls);
            ConfigureTools();
        }
        ShowControls(false);
    }

    void ConfigureTools()
    {
        bool compact = _s.View != ViewKind.Card;
        bool both = _s.ShowClaude && _s.ShowCodex;
        _recovering = _recoveryRequested && _s.Split && both && _providers.Count == 1;
        _controls.Transitions = !_recovering && _animate && UiMotion.Enabled ? new Avalonia.Animation.Transitions
        {
            new Avalonia.Animation.DoubleTransition { Property = OpacityProperty, Duration = UiMotion.Duration(125) },
        } : null;
        _controls.HorizontalAlignment = compact ? HorizontalAlignment.Center : HorizontalAlignment.Right;
        _controls.Margin = compact ? default : new Thickness(0, 0, Gutter, 0);
        _splitButton!.IsVisible = !compact && both;
        _pinButton!.IsVisible = !compact;
        ((IconGlyph)_splitButton.Content!).Symbol = _s.Split ? "combine" : "split";
        string split = _s.Split ? "Combine into one" : "Split apart";
        ToolTip.SetTip(_splitButton, split);
        AutomationProperties.SetName(_splitButton, split);
        ((IconGlyph)_pinButton.Content!).Symbol = _s.Topmost ? "pin" : "pinoff";
        string pin = _s.Topmost ? "Stays on top (click to release)" : "Keep on top";
        ToolTip.SetTip(_pinButton, pin);
        AutomationProperties.SetName(_pinButton, pin);

        // Reuse the split slot and the 32 DIP controls gutter. At the smallest
        // scale an Orb is 122 DIPs plus unscaled side gutters. Only the three
        // accessory buttons need to narrow; the text and glyph sizes stay fixed.
        var tools = ((StackPanel)_controls.Child!).Children;
        var previous = _recovering ? _splitButton : _combine;
        int index = tools.IndexOf(previous);
        if (index >= 0) tools[index] = _recovering ? _combine : _splitButton;
        double space = Math.Floor(122 * _s.Scale + Gutter * 2) - _combine.Width - 6;
        foreach (var tool in tools.OfType<Button>())
        {
            if (tool == _combine) continue;
            tool.Width = _recovering && compact ? Math.Clamp(Math.Floor(space / 3), 19, 26) : 26;
            tool.Focusable = _recovering;
        }
    }

    Control BuildCard()
    {
        _card.CornerRadius = new CornerRadius(16);
        _card.Padding = new Thickness(16, 14, 16, 14);
        var stack = new StackPanel { Width = 262 };
        for (int i = 0; i < _providers.Count; i++)
        {
            if (i > 0) stack.Children.Add(new Border { Height = 1, Background = Brush("Hairline"), Margin = new Thickness(0, 13) });
            var row = new CardRow(_providers[i], _s.Gauge, _animate);
            _parts.Add(row);
            stack.Children.Add(row.Root);
        }
        if (ShowHint)
            stack.Children.Add(new TextBlock
            {
                Text = "Drag to move. Double-click to switch view.\nRight-click for views, colors and more.",
                FontSize = 10.5, LineHeight = 15, Foreground = Brand.Fg3Brush, Margin = new Thickness(0, 12, 0, 0),
                TextWrapping = TextWrapping.Wrap,
            });
        return stack;
    }

    Control BuildPill()
    {
        _card.CornerRadius = new CornerRadius(19);
        _card.Padding = new Thickness(11, Interactive ? 14 : 8, 14, 8);
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14 };
        foreach (var p in _providers)
        {
            var item = new PillItem(p, _animate, ShowHint);
            _parts.Add(item);
            row.Children.Add(item.Root);
        }
        return row;
    }

    Control BuildOrb()
    {
        var orb = new OrbPart(_providers, _animate, ShowHint);
        _parts.Add(orb);
        double d = orb.Diameter + 20;
        _card.CornerRadius = new CornerRadius(d / 2);
        _card.Padding = new Thickness(10);
        return orb.Root;
    }

    Border BuildControls()
    {
        Button Icon(string name, string tip, Action click)
        {
            var b = new Button { Classes = { "icon" }, Content = Brand.Icon(name) };
            ToolTip.SetTip(b, tip);
            // The icon has no text, so screen readers need the tip as the button's name.
            Avalonia.Automation.AutomationProperties.SetName(b, tip);
            b.Click += (_, e) => { click(); e.Handled = true; };
            return b;
        }
        ToolTip.SetTip(_combine, "Combine into one");
        AutomationProperties.SetName(_combine, "Combine into one");
        _combine.Click += (_, e) => { e.Handled = true; SplitToggleRequested?.Invoke(); };
        _splitButton = Icon("split", "Split apart", () => SplitToggleRequested?.Invoke());
        _pinButton = Icon("pin", "Keep on top", () => PinToggleRequested?.Invoke());
        return new Border
        {
            HorizontalAlignment = HorizontalAlignment.Right,
            VerticalAlignment = VerticalAlignment.Bottom,
            Padding = new Thickness(2),
            CornerRadius = new CornerRadius(8),
            Background = Brush("Panel"),
            BorderBrush = Brush("Edge"),
            BorderThickness = new Thickness(1),
            BoxShadow = BoxShadows.Parse("0 2 7 0 #4C000000"),
            Opacity = 0,
            IsHitTestVisible = false,
            Child = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Children =
                {
                    Icon("gear", "Settings", () => SettingsRequested?.Invoke()),
                    Icon("views", "Switch view (or double-click)", () => CycleViewRequested?.Invoke()),
                    _splitButton,
                    _pinButton,
                    Icon("hide", "Hide", () => HideRequested?.Invoke()),
                },
            },
        };
    }

    static IBrush Brush(string key) => (IBrush)Application.Current!.FindResource(key)!;

    // ---- the pieces --------------------------------------------------------------------

    interface IPart
    {
        void Update(Reading r, Settings s);
    }

    // Above the meter (below near the top of the screen), never under the pointer: a tooltip
    // window there would catch the clicks meant for the meter.
    static void Tip(Control c, string text)
    {
        ToolTip.SetTip(c, text);
        ToolTip.SetPlacement(c, PlacementMode.Top);
        ToolTip.SetVerticalOffset(c, -6);
        ToolTip.SetShowDelay(c, 500);
    }

    static string Tooltip(Snapshot snap, LimitWindow? selected, Reading r, Settings s)
    {
        var sb = new StringBuilder();
        sb.Append(snap.Provider);
        if (snap.Plan is { } plan) sb.Append(" (").Append(plan).Append(')');
        sb.Append('\n');
        if (snap.Windows.Count == 0) sb.Append(snap.Note ?? "No data yet").Append('\n');
        var first = selected ?? snap.Pick(s.Focus);
        foreach (var w in snap.Windows.OrderByDescending(w => ReferenceEquals(w, first)))
        {
            var state = snap.State(w, r.Now);
            sb.Append(state == WindowState.Fresh ? Display.Line(w, r.Now, s) : $"{w.Label} · {Freshness.StateText(state)}");
            if (snap.Observe(w).At is { } seen && seen <= r.Now)
                sb.Append(" · observed ").Append(Fmt.Age(seen, r.Now));
            sb.Append('\n');
        }
        if (selected is not null && s.Forecast && Display.Forecast(r.RunsOutFor(snap.Provider), r.Now, s.Fill) is { Length: > 0 } f)
            sb.Append(selected.Label).Append(" · ").Append(f).Append('\n');
        if (snap.Source.Length > 0) sb.Append('\n').Append(snap.Source);
        return sb.ToString().TrimEnd();
    }

    static Color BaseColor(string provider, Settings s) =>
        Brand.ToColor(Palette.Parse(s.ColorOf(provider), provider == "Codex" ? Palette.CodexDefault : Palette.ClaudeDefault));

    static Avalonia.Media.IEffect? Glow(Level level) => level == Level.Alert
        ? new DropShadowEffect { Color = Brand.ToColor(Palette.Red), BlurRadius = 14, OffsetX = 0, OffsetY = 0, Opacity = 0.55 }
        : null;

    /// <summary>One app's full readout in the card: a ring or a bar, then the details.</summary>
    sealed class CardRow : IPart
    {
        readonly string _p;
        readonly GaugeStyle _style;
        public readonly Control Root;
        readonly GaugeBase _gauge;
        readonly Run _num = new() { FontWeight = FontWeight.Bold };
        readonly Run _sign = new() { FontWeight = FontWeight.Medium };
        readonly TextBlock _word = new() { FontSize = 9.5, FontWeight = FontWeight.Medium, Foreground = Brand.Fg2Brush, HorizontalAlignment = HorizontalAlignment.Center, LetterSpacing = 0.2 };
        readonly Ellipse _dot = new() { Width = 6, Height = 6, Margin = new Thickness(0, 1, 7, 0), VerticalAlignment = VerticalAlignment.Center };
        readonly CompactLabel _age = new()
        {
            FontSize = 10.5, Opacity = 0.86, Foreground = Brand.Fg3Brush, Margin = new Thickness(6, 0, 0, 0),
            TextWrapping = TextWrapping.Wrap, TextAlignment = TextAlignment.Right,
            HorizontalAlignment = HorizontalAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
        };
        readonly TextBlock _planText = new() { FontSize = 9.5, MaxWidth = 72, TextTrimming = TextTrimming.CharacterEllipsis, FontWeight = FontWeight.Medium, Foreground = Brand.Fg2Brush };
        readonly Border _plan;
        readonly TextBlock _primary = new() { FontSize = 11, Foreground = Brand.Fg2Brush, Margin = new Thickness(0, 4, 0, 0), TextWrapping = TextWrapping.Wrap };
        readonly StackPanel _bars = new();
        readonly StackPanel _forecast;
        readonly TextBlock _forecastText = new() { FontSize = 10.5, FontWeight = FontWeight.Medium, Foreground = Brush("ForecastInk"), VerticalAlignment = VerticalAlignment.Center };
        readonly TextBlock _note = new() { FontSize = 10.5, Foreground = Brand.Fg3Brush, Margin = new Thickness(0, 4, 0, 0) };

        public CardRow(string provider, GaugeStyle style, bool animate)
        {
            _p = provider;
            _style = style;
            _plan = new Border
            {
                CornerRadius = new CornerRadius(4), BorderThickness = new Thickness(1), BorderBrush = Brush("Edge"),
                Padding = new Thickness(5, 0, 5, 1), Margin = new Thickness(7, 1, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                Child = _planText, IsVisible = false,
            };
            var header = new Grid
            {
                // Keep the plan intact and let a longer timestamp wrap in the remaining space.
                ColumnDefinitions = new ColumnDefinitions("Auto,*"),
                Children =
                {
                    new StackPanel
                    {
                        Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center,
                        Children = { _dot, new TextBlock { Text = provider, FontFamily = Brand.DisplayFace, FontSize = 14, LetterSpacing = -0.18, FontWeight = FontWeight.SemiBold, Foreground = Brand.Fg1Brush, VerticalAlignment = VerticalAlignment.Center }, _plan },
                    },
                    _age,
                },
            };
            Grid.SetColumn(_age, 1);
            _forecast = new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 5, Margin = new Thickness(0, 5, 0, 0), IsVisible = false,
                Children = { Brand.Icon("spark", 12, Brush("ForecastInk")), _forecastText },
            };

            if (style == GaugeStyle.Bar)
            {
                _num.FontSize = 19;
                _sign.FontSize = 11;
                var bar = new BarGauge { Thickness = 8, Height = 12, VerticalAlignment = VerticalAlignment.Center, Animate = animate };
                _gauge = bar;
                _word.FontSize = 10;
                _word.Margin = new Thickness(4, 0, 0, 2);
                _word.VerticalAlignment = VerticalAlignment.Bottom;
                var value = new StackPanel
                {
                    Orientation = Orientation.Horizontal, Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center,
                    Children = { new TextBlock { Inlines = new InlineCollection { _num, _sign }, FontFeatures = QuotaDigits, Foreground = Brand.Fg1Brush }, _word },
                };
                var line = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 8, 0, 0) };
                Grid.SetColumn(value, 1);
                line.Children.Add(bar);
                line.Children.Add(value);
                var details = new StackPanel { Children = { _primary, _bars, _forecast, _note } };
                Root = new StackPanel { Children = { header, line, details } };
                _sign.Foreground = Brand.Fg2Brush;
            }
            else
            {
                _num.FontSize = 15.5;
                _sign.FontSize = 9.5;
                _sign.Foreground = Brand.Fg2Brush;
                var ring = new RingGauge { Thickness = 5, Animate = animate };
                _gauge = ring;
                var center = new StackPanel
                {
                    VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center,
                    Children =
                    {
                        new TextBlock { Inlines = new InlineCollection { _num, _sign }, FontFeatures = QuotaDigits, Foreground = Brand.Fg1Brush, HorizontalAlignment = HorizontalAlignment.Center },
                        _word,
                    },
                };
                _word.Margin = new Thickness(0, -2, 0, 0);
                var host = new Grid { Width = 56, Height = 56, VerticalAlignment = VerticalAlignment.Top, Background = Brushes.Transparent, Children = { ring, center } };
                var right = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Children = { header, _primary, _bars, _forecast, _note } };
                var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("56,14,*") };
                Grid.SetColumn(right, 2);
                grid.Children.Add(host);
                grid.Children.Add(right);
                Root = grid;
            }
        }

        public void Update(Reading r, Settings s)
        {
            var snap = r.Of(_p);
            _dot.Fill = new SolidColorBrush(BaseColor(_p, s));
            _planText.Text = snap.Plan ?? "";
            _plan.IsVisible = snap.Plan is not null;
            var p = snap.PickUsable(s.Focus, r.Now);
            var fallback = p ?? snap.Pick(s.Focus);
            if (fallback is not null && snap.Observe(fallback).At is { } t && t <= r.Now)
            {
                var asOf = Fmt.AsOf(t, r.Now);
                _age.Text = t.ToLocalTime().Date == r.Now.ToLocalTime().Date.AddDays(-1)
                    ? $"Yesterday\n{Fmt.Clock(t)}"
                    : asOf;
                AutomationProperties.SetName(_age, asOf);
            }
            else
            {
                _age.Text = "";
                AutomationProperties.SetName(_age, "");
            }
            Tip(Root, Tooltip(snap, p, r, s));
            _bars.Children.Clear();

            if (p is null)
            {
                _num.Text = "–";
                _sign.Text = "";
                _word.Text = "";
                _gauge.HasReading = false;
                _gauge.Value = 0;
                _gauge.Effect = null;
                _primary.Text = fallback is null ? snap.Note ?? "No data yet" : $"{fallback.Label} · {Freshness.StateText(snap.State(fallback, r.Now))}";
                _note.Text = fallback is not null ? snap.Note ?? "" : "";
                _note.IsVisible = _note.Text.Length > 0;
                _forecast.IsVisible = false;
                return;
            }

            var level = Display.LevelOf(p.Percent, s);
            _num.Text = Display.Number(p.Percent, s.Fill);
            _sign.Text = "%";
            _word.Text = Display.Word(s.Fill);
            _num.Foreground = level == Level.Alert ? Brush("AlertInk") : Brand.Fg1Brush;
            _gauge.SetColors(Palette.For(_p, p.Percent, s));
            _gauge.HasReading = true;
            _gauge.Effect = Glow(level);
            _gauge.Value = Display.Shown(p.Percent, s.Fill);

            string reset = Fmt.Reset(p, r.Now, s.Resets);
            // Let a long reset wrap before the alternate time, keeping "(in 5h 25m)" together.
            int alternate = reset.LastIndexOf('(');
            if (alternate >= 0) reset = reset[..alternate] + reset[alternate..].Replace(' ', '\u00a0');
            _primary.Text = reset.Length == 0 ? p.Label : $"{p.Label} · {reset}";

            foreach (var w in snap.Windows)
                if (!ReferenceEquals(w, p))
                    _bars.Children.Add(snap.State(w, r.Now) == WindowState.Fresh
                        ? BarRow(w, r, s)
                        : Kit.Text($"{w.Label} · {Freshness.StateText(snap.State(w, r.Now))}", "hint"));

            string forecast = s.Forecast ? Display.Forecast(r.RunsOutFor(_p), r.Now, s.Fill) : "";
            _forecastText.Text = forecast;
            _forecast.IsVisible = forecast.Length > 0;

            _note.Text = snap.Note ?? "";
            _note.IsVisible = !string.IsNullOrEmpty(snap.Note);
        }

        Control BarRow(LimitWindow w, Reading r, Settings s)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("50,*,Auto"), Margin = new Thickness(0, 6, 0, 0) };
            var label = new TextBlock { Text = w.Label, FontSize = 10.5, FontWeight = FontWeight.Medium, Foreground = Brand.Fg2Brush, VerticalAlignment = VerticalAlignment.Center };
            var bar = new BarGauge { Thickness = 4, Height = 8, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center };
            bar.SetColors(Palette.For(_p, w.Percent, s));
            bar.Value = Display.Shown(w.Percent, s.Fill);
            var value = new TextBlock
            {
                Text = Display.Number(w.Percent, s.Fill) + "%", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Brand.Fg1Brush,
                FontFeatures = QuotaDigits, MinWidth = 30, TextAlignment = TextAlignment.Right, VerticalAlignment = VerticalAlignment.Center,
            };
            Grid.SetColumn(bar, 1);
            Grid.SetColumn(value, 2);
            g.Children.Add(label);
            g.Children.Add(bar);
            g.Children.Add(value);
            Tip(g, Display.Line(w, r.Now, s));
            return g;
        }
    }

    static string CompactStatus(Snapshot snapshot, DateTimeOffset now, FocusWindow focus)
    {
        var window = snapshot.Pick(focus);
        if (window is null)
            return snapshot.Gap is SourceGap.DesktopLogUnreadable or SourceGap.ClaudeCodeFeedUnreadable or SourceGap.ProviderReadFailed
                ? "Unavailable" : "Waiting";
        return snapshot.State(window, now) switch
        {
            WindowState.Stale => "Stale",
            WindowState.ResetElapsed => "Reset passed",
            _ => "Unavailable",
        };
    }

    // The default TextBlock peer reads only the visible runs, omitting context in compact labels.
    sealed class CompactLabel : TextBlock
    {
        protected override Type StyleKeyOverride => typeof(TextBlock);

        protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

        sealed class Peer : TextBlockAutomationPeer
        {
            public Peer(CompactLabel owner) : base(owner) => owner.PropertyChanged += OnOwnerPropertyChanged;

            protected override string? GetNameCore() => AutomationProperties.GetName(Owner) ?? base.GetNameCore();

            void OnOwnerPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs change)
            {
                if (change.Property == AutomationProperties.NameProperty)
                    RaisePropertyChangedEvent(AutomationElementIdentifiers.NameProperty, change.OldValue, change.NewValue);
            }
        }
    }

    /// <summary>One app in the slim pill: a small ring and its number or status.</summary>
    sealed class PillItem : IPart
    {
        readonly string _p;
        readonly bool _hint;
        public readonly Control Root;
        readonly RingGauge _ring;
        readonly Run _name, _num, _sign, _word;
        readonly TextBlock _text;

        public PillItem(string provider, bool animate, bool hint)
        {
            _p = provider;
            _hint = hint;
            _ring = new RingGauge { Width = 18, Height = 18, Thickness = 3, VerticalAlignment = VerticalAlignment.Center, Animate = animate };
            _name = new Run(provider + " ") { FontSize = 11, Foreground = Brand.Fg2Brush };
            _num = new Run("-") { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Brand.Fg1Brush };
            _sign = new Run("") { FontSize = 11, Foreground = Brand.Fg1Brush };
            _word = new Run("") { FontSize = 10.5, Foreground = Brand.Fg3Brush };
            _text = new CompactLabel { VerticalAlignment = VerticalAlignment.Center, MinWidth = 78, FontFeatures = QuotaDigits, Margin = new Thickness(7, 0, 0, 0), Inlines = new InlineCollection { _name, _num, _sign, _word } };
            Root = new StackPanel { Orientation = Orientation.Horizontal, Background = Brushes.Transparent, Children = { _ring, _text } };
        }

        public void Update(Reading r, Settings s)
        {
            var snap = r.Of(_p);
            var p = snap.PickUsable(s.Focus, r.Now);
            Tip(Root, Tooltip(snap, p, r, s) + (_hint ? "\n\nDouble-click to switch views." : ""));
            if (p is null || p.Lapsed)
            {
                string status = CompactStatus(snap, r.Now, s.Focus);
                _name.Text = _p + " ";
                _num.Text = status;
                AutomationProperties.SetName(_text, $"{_p}: {status}");
                _num.Foreground = Brand.Fg2Brush;
                _sign.Text = _word.Text = "";
                _ring.HasReading = false;
                _ring.Value = 0;
                return;
            }
            var level = Display.LevelOf(p.Percent, s);
            _num.Text = Display.Number(p.Percent, s.Fill);
            _sign.Text = "%";
            _name.Text = $"{_p} {Display.ShortLabel(p)} ";
            _word.Text = " " + Display.Word(s.Fill);
            AutomationProperties.SetName(_text, $"{_p}: {p.Label} {Display.Amount(p.Percent, s.Fill)}");
            _num.Foreground = level == Level.Alert ? Brush("AlertInk") : Brand.Fg1Brush;
            _ring.SetColors(Palette.For(_p, p.Percent, s));
            _ring.HasReading = true;
            _ring.Value = Display.Shown(p.Percent, s.Fill);
        }
    }

    /// <summary>The logo view: Claude's ring outside, Codex's ring inside, numbers in the middle.</summary>
    sealed class OrbPart : IPart
    {
        readonly IReadOnlyList<string> _providers;
        readonly bool _hint;
        public readonly Control Root;
        public readonly double Diameter;
        readonly List<RingGauge> _rings = new();
        readonly List<Run> _names = new();
        readonly List<Run> _nums = new();
        readonly List<Run> _signs = new();
        readonly List<TextBlock> _lines = new();
        readonly TextBlock _word = new() { FontSize = 8.5, Foreground = Brand.Fg3Brush, HorizontalAlignment = HorizontalAlignment.Center, LetterSpacing = 0.5, Margin = new Thickness(0, 1, 0, 0) };

        public OrbPart(IReadOnlyList<string> providers, bool animate, bool hint)
        {
            _providers = providers;
            _hint = hint;
            bool both = providers.Count > 1;
            Diameter = both ? 140 : 100;
            const double thick = 10, gap = 6;
            var grid = new Grid { Width = Diameter, Height = Diameter, Background = Brushes.Transparent };
            for (int i = 0; i < providers.Count; i++)
            {
                double inset = i * (thick + gap);
                var ring = new RingGauge { Thickness = thick, Margin = new Thickness(inset), Animate = animate };
                _rings.Add(ring);
                grid.Children.Add(ring);
            }

            var center = new StackPanel { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
            foreach (var provider in providers)
            {
                var num = new Run("-") { FontSize = both ? 15 : 24, FontWeight = FontWeight.SemiBold };
                var sign = new Run("%") { FontSize = both ? 9.5 : 13, FontWeight = FontWeight.Medium };
                var runs = new InlineCollection();
                var name = new Run(both ? provider + " " : "") { FontSize = 9.5, Foreground = Brand.Fg2Brush };
                _names.Add(name);
                runs.Add(name);
                runs.Add(num);
                runs.Add(sign);
                var tb = new CompactLabel { HorizontalAlignment = HorizontalAlignment.Center, FontFeatures = QuotaDigits, Inlines = runs, LineHeight = both ? 18 : 26 };
                _nums.Add(num);
                _signs.Add(sign);
                _lines.Add(tb);
                // Keep each window label with its own provider, clear of the inner ring.
                center.Children.Add(new Viewbox { Child = tb, MaxWidth = both ? 78 : 74, StretchDirection = StretchDirection.DownOnly });
            }
            center.Children.Add(new Viewbox { Child = _word, MaxWidth = both ? 72 : 60, StretchDirection = StretchDirection.DownOnly });
            if (!both)
            {
                var name = new TextBlock { Text = providers[0], FontSize = 9, Foreground = Brand.Fg2Brush, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 1) };
                center.Children.Insert(0, name);
            }
            grid.Children.Add(center);
            Root = grid;
        }

        public void Update(Reading r, Settings s)
        {
            var tips = new List<string>();
            bool anyFresh = false;
            bool both = _providers.Count > 1;
            _word.Text = "";
            for (int i = 0; i < _providers.Count; i++)
            {
                var snap = r.Of(_providers[i]);
                var p = snap.PickUsable(s.Focus, r.Now);
                tips.Add(Tooltip(snap, p, r, s));

                if (p is null || p.Lapsed)
                {
                    string status = CompactStatus(snap, r.Now, s.Focus);
                    _names[i].Text = both ? _providers[i] + " " : "";
                    _nums[i].Text = status;
                    _nums[i].FontSize = 10;
                    _signs[i].Text = "";
                    _lines[i].Foreground = Brand.Fg2Brush;
                    AutomationProperties.SetName(_lines[i], $"{_providers[i]}: {status}");
                    _rings[i].HasReading = false;
                    _rings[i].Value = 0;
                    _rings[i].Effect = null;
                    continue;
                }
                anyFresh = true;
                _names[i].Text = both ? $"{_providers[i]} {Display.ShortLabel(p)} " : "";
                if (!both) _word.Text = $"{Display.ShortLabel(p)} {Display.Word(s.Fill)}";
                _nums[i].Text = Display.Number(p.Percent, s.Fill);
                _nums[i].FontSize = _providers.Count > 1 ? 15 : 24;
                _signs[i].Text = "%";
                _lines[i].Foreground = Display.LevelOf(p.Percent, s) == Level.Alert ? Brush("AlertInk") : Brand.Fg1Brush;
                AutomationProperties.SetName(_lines[i], $"{_providers[i]}: {p.Label} {Display.Amount(p.Percent, s.Fill)}");
                _rings[i].SetColors(Palette.For(_providers[i], p.Percent, s));
                _rings[i].HasReading = true;
                _rings[i].Effect = Glow(Display.LevelOf(p.Percent, s));
                _rings[i].Value = Display.Shown(p.Percent, s.Fill);
            }
            if (both && anyFresh) _word.Text = Display.Word(s.Fill);
            if (_hint) tips.Add("Double-click to switch views.");
            Tip(Root, string.Join("\n\n", tips));
        }
    }
}
