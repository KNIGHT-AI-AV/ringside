using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;

namespace Ringside.Ui;

/// <summary>Colors and icons shared by every window.</summary>
public static class Brand
{
    // Reserve the display face for headings. Inter supplies UI text and tabular numerals.
    public static FontFamily DisplayFace { get; } = new("avares://Ringside/Assets/Fonts#Space Grotesk, fonts:Inter#Inter");
    public static readonly Color Accent = Color.Parse("#8B7CF6");
    public static IBrush Fg1Brush => Kit.Res("Fg1");
    public static IBrush Fg2Brush => Kit.Res("Fg2");
    public static IBrush Fg3Brush => Kit.Res("Fg3");
    public static IBrush TrackBrush => Kit.Res("TrackBrush");

    public static Color ToColor(Rgb c) => Color.FromRgb(c.R, c.G, c.B);
    public static IBrush Solid(Rgb c) => new SolidColorBrush(ToColor(c));
    public static IBrush Diagonal(Rgb from, Rgb to) => new LinearGradientBrush
    {
        StartPoint = new RelativePoint(0, 0, RelativeUnit.Relative),
        EndPoint = new RelativePoint(1, 1, RelativeUnit.Relative),
        GradientStops = { new(ToColor(from), 0), new(ToColor(to), 1) },
    };

    public static IconGlyph Icon(string name, double size = 15, IBrush? ink = null)
    {
        var glyph = new IconGlyph
        {
            Symbol = name,
            Width = size,
            Height = size,
            HorizontalAlignment = HorizontalAlignment.Center,
            VerticalAlignment = VerticalAlignment.Center,
            IsHitTestVisible = false,
        };
        if (ink is not null) glyph.Foreground = ink;
        return glyph;
    }
}
