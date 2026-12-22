using Avalonia;
using Avalonia.Layout;
using Avalonia.Media;

namespace Ringside.Ui;

/// <summary>Colors and icons shared by every window.</summary>
public static class Brand
{
    // Keep the instrument face independent from titles and module names.
    public static FontFamily DisplayFace { get; } = new("avares://Ringside/Assets/Fonts#Space Grotesk, fonts:Inter#Inter");
    public const double VersionTracking = -0.35;
#if RINGSIDE_HUNT
    const double HeadingTracking = 0.20;
    public const double ModuleTracking = 0.30;
    public const double PageTracking = HeadingTracking;
    public const double SocialTracking = 0.30;
    public static double H1Tracking => HeadingTracking;
    public static double H2Tracking => HeadingTracking;
    public static double SectionTracking => ModuleTracking;

    public static FontFamily TitleFace { get; } = new("avares://Ringside/Assets/TitleFonts#Ringside, fonts:Inter#Inter");
    public static FontWeight TitleWeight => FontWeight.Medium;
    public static FontFamily ModuleFace => TitleFace;
#else
    public const double ModuleTracking = 0;
    public const double PageTracking = -0.5;
    public const double SocialTracking = -1.55;
    public static double H1Tracking => -0.7;
    public static double H2Tracking => VersionTracking;
    public static double SectionTracking => -0.15;

    public static FontFamily TitleFace => DisplayFace;
    public static FontWeight TitleWeight => FontWeight.SemiBold;
    public static FontFamily ModuleFace { get; } = new("fonts:Inter#Inter");
#endif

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
