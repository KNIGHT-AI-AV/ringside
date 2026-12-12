using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Styling;

namespace Ringside.Ui;

/// <summary>Small builders so the settings, onboarding and quick panel read like a layout.</summary>
public static class Kit
{
    public static TextBlock Text(string text, string cls, double? top = null)
    {
        var t = new TextBlock { Text = text, Classes = { cls } };
        if (top is double m) t.Margin = new Thickness(0, m, 0, 0);
        return t;
    }

    public static TextBlock Section(string text) => new() { Text = text, Classes = { "section" } };

    /// <summary>A label (and optional hint) with a switch on the right.</summary>
    public static CheckBox Switch(string label, string? hint, bool value, Action<bool> changed)
    {
        Control content = hint is null
            ? new TextBlock { Text = label, Classes = { "label" } }
            : new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = label, Classes = { "label" } },
                    new TextBlock { Text = hint, Classes = { "hint" }, Margin = new Thickness(0, 2, 0, 0) },
                },
            };
        var cb = new CheckBox { Classes = { "switch" }, Content = content, IsChecked = value };
        AutomationProperties.SetName(cb, label);
        cb.IsCheckedChanged += (_, _) => changed(cb.IsChecked == true);
        return cb;
    }

    /// <summary>A row of mutually exclusive choices drawn as one pill.</summary>
    public static Border Segments<T>(IReadOnlyList<(T Value, string Label)> options, T selected, Action<T> changed, bool fill = false)
    {
        string group = "seg" + Guid.NewGuid().ToString("N");
        Panel panel = fill
            ? new Avalonia.Controls.Primitives.UniformGrid { Columns = options.Count, Rows = 1 }
            : new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var (value, label) in options)
        {
            var rb = new RadioButton { Classes = { "segment" }, Content = label, GroupName = group, IsChecked = Equals(value, selected), HorizontalAlignment = HorizontalAlignment.Stretch };
            var v = value;
            rb.IsCheckedChanged += (_, _) => { if (rb.IsChecked == true) changed(v); };
            panel.Children.Add(rb);
        }
        return new Border { Classes = { "segments" }, Child = panel, HorizontalAlignment = fill ? HorizontalAlignment.Stretch : HorizontalAlignment.Left };
    }

    /// <summary>A labelled row: text on the left, any control on the right.</summary>
    public static Grid Row(string label, Control right, string? hint = null)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(0, 6) };
        Control left = hint is null
            ? new TextBlock { Text = label, Classes = { "label" } }
            : new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Children =
                {
                    new TextBlock { Text = label, Classes = { "label" } },
                    new TextBlock { Text = hint, Classes = { "hint" }, Margin = new Thickness(0, 2, 12, 0) },
                },
            };
        right.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetColumn(right, 1);
        g.Children.Add(left);
        g.Children.Add(right);
        return g;
    }

    /// <summary>The color choices for one app, plus a box for any #RRGGBB.</summary>
    public static Control Swatches(string current, Action<string> changed, string? owner = null)
    {
        string group = "sw" + Guid.NewGuid().ToString("N");
        var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
        var hex = new TextBox { Classes = { "hex" }, Text = current.ToUpperInvariant(), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 0, 8) };
        var buttons = new List<(RadioButton Button, string Hex)>();
        bool syncing = false;
        foreach (var (name, h) in Palette.Swatches)
        {
            var rb = new RadioButton { Classes = { "swatch" }, GroupName = group, Background = new SolidColorBrush(Color.Parse(h)) };
            ToolTip.SetTip(rb, name);
            AutomationProperties.SetName(rb, name);
            var hexValue = h;
            rb.IsChecked = string.Equals(h, current, StringComparison.OrdinalIgnoreCase);
            rb.IsCheckedChanged += (_, _) =>
            {
                if (rb.IsChecked != true || syncing) return;
                syncing = true;
                hex.Text = hexValue;
                syncing = false;
                changed(hexValue);
            };
            buttons.Add((rb, h));
            wrap.Children.Add(rb);
        }
        hex.TextChanged += (_, _) =>
        {
            if (syncing || !Palette.TryParse(hex.Text, out var rgb)) return;
            syncing = true;
            foreach (var (b, h) in buttons) b.IsChecked = string.Equals(h, rgb.Hex, StringComparison.OrdinalIgnoreCase);
            syncing = false;
            changed(rgb.Hex);
        };
        // The color field sits under its provider's label; screen readers hear that name with it.
        if (owner is not null) AutomationProperties.SetName(hex, owner);
        wrap.Children.Add(hex);
        return wrap;
    }

    static readonly Lazy<Bitmap> DarkHeader = new(() => Artwork("lockup-horizontal-dark.png"));
    static readonly Lazy<Bitmap> LightHeader = new(() => Artwork("lockup-horizontal-light.png"));
    static readonly Lazy<Bitmap> Mark = new(() => Artwork("ringside.png"));

    static Bitmap Artwork(string file)
    {
        using var stream = AssetLoader.Open(new Uri($"avares://Ringside/Assets/{file}"));
        return new Bitmap(stream);
    }

    static Image BrandImage(Bitmap bitmap, double width)
    {
        var image = new Image
        {
            Source = bitmap, Width = width, Height = width * bitmap.PixelSize.Height / bitmap.PixelSize.Width,
            HorizontalAlignment = HorizontalAlignment.Left, VerticalAlignment = VerticalAlignment.Center,
            Stretch = Stretch.Uniform, IsHitTestVisible = false,
        };
        RenderOptions.SetBitmapInterpolationMode(image, BitmapInterpolationMode.HighQuality);
        return image;
    }

    public static Image Logo(double size) => BrandImage(Mark.Value, size);

    public static Image Lockup(double width, bool alwaysDark = false)
    {
        static Bitmap ForSurface(ThemeVariant variant) =>
            variant == ThemeVariant.Light ? LightHeader.Value : DarkHeader.Value;

        var image = BrandImage(alwaysDark ? DarkHeader.Value : ForSurface(Application.Current!.ActualThemeVariant), width);
        if (!alwaysDark)
            image.ActualThemeVariantChanged += (_, _) => image.Source = ForSurface(image.ActualThemeVariant);
        AutomationProperties.SetName(image, "Ringside");
        return image;
    }

    /// <summary>A soft stage with a violet glow for hero art and previews.</summary>
    public static Border Stage(Control child, double height, double radius = 16)
    {
        var glow = new Border { Background = Res("StageGlow"), CornerRadius = new CornerRadius(radius) };
        var grid = new Grid { Children = { glow, child } };
        return new Border
        {
            Height = height,
            CornerRadius = new CornerRadius(radius),
            Background = Res("StageFill"),
            BorderBrush = Res("Hairline"),
            BorderThickness = new Thickness(1),
            ClipToBounds = true,
            Child = grid,
        };
    }

    public static IBrush Res(string key) => (IBrush)Application.Current!.FindResource(key)!;

    public static Button Primary(string text, Action click)
    {
        var b = new Button { Classes = { "primary" }, Content = text };
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Ghost(string text, Action click)
    {
        var b = new Button { Classes = { "ghost" }, Content = text };
        b.Click += (_, _) => click();
        return b;
    }

    public static Button Link(string text, Action click)
    {
        var b = new Button { Classes = { "link" }, Content = text };
        b.Click += (_, _) => click();
        return b;
    }

    public static Ellipse Dot(Color c, double size = 7) => new() { Width = size, Height = size, Fill = new SolidColorBrush(c), VerticalAlignment = VerticalAlignment.Center };
}

/// <summary>
/// A layout-neutral wrapper that screen readers announce as a named group. Avalonia's own layout
/// containers ignore an automation name, so a name set on them never reaches Narrator or VoiceOver.
/// </summary>
public sealed class NamedGroup : Avalonia.Controls.Decorator
{
    public NamedGroup(Control child, string name)
    {
        Child = child;
        AutomationProperties.SetName(this, name);
    }

    protected override Avalonia.Automation.Peers.AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    sealed class Peer(Control owner) : Avalonia.Automation.Peers.ControlAutomationPeer(owner)
    {
        protected override Avalonia.Automation.Peers.AutomationControlType GetAutomationControlTypeCore() =>
            Avalonia.Automation.Peers.AutomationControlType.Group;
    }
}
