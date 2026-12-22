using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;

namespace Ringside.Ui;

/// <summary>Updates shared chrome brushes when the operating system changes appearance.</summary>
internal static class SurfaceTheme
{
    internal static readonly (string Key, string Dark, string Light)[] Solids =
    {
        ("Surface", "#16161A", "#F7F4FC"),
        ("Surface2", "#1C1C21", "#EEEBF6"),
        ("Fg1", "#F4F4F6", "#211E2E"),
        ("Fg2", "#A6A6B0", "#454155"),
        ("Fg3", "#AAAAB5", "#575267"),
        ("TrackBrush", "#1EFFFFFF", "#30282142"),
        ("Hairline", "#14FFFFFF", "#20282142"),
        ("Raised", "#0DFFFFFF", "#0C30264F"),
        ("RaisedHover", "#1FFFFFFF", "#2030264F"),
        ("PressedFill", "#302C42", "#DED5F3"),
        ("Edge", "#2BFFFFFF", "#4630264F"),
        ("Selection", "#2EFFFFFF", "#303D286C"),
        ("Sidebar", "#08FFFFFF", "#0D35235C"),
        ("Panel", "#1E1E23", "#FCFAFF"),
        ("TipFill", "#24242A", "#F3EFFA"),
        ("FocusInk", "#E7E2FE", "#5838A2"),
        ("PrimaryEdge", "#7465CF", "#6855AD"),
        ("PrimaryFill", "#AA9EFD", "#AA99F0"),
        ("PrimaryHover", "#C1B7FF", "#C0AFF9"),
        ("PrimaryPressed", "#9688E9", "#9D8ADE"),
        ("LinkInk", "#B3A9FA", "#503780"),
        ("LinkHover", "#D0C9FC", "#382463"),
        ("WarnBrush", "#F3B048", "#744700"),
        ("AlertInk", "#FF7777", "#9D283A"),
        ("FoundInk", "#3DD68C", "#256344"),
        ("ForecastInk", "#F3C77A", "#744700"),
        ("SwitchTrack", "#33FFFFFF", "#664A4260"),
        ("SwitchOn", "#8B7CF6", "#7360CA"),
        ("SwatchHalo", "#F4F4F6", "#403062"),
        ("SliderTrackValueFill", "#8B7CF6", "#6750B4"),
        ("SliderTrackValueFillPointerOver", "#9D90F8", "#5740A3"),
        ("SliderTrackValueFillPressed", "#9D90F8", "#5740A3"),
        ("SliderThumbBackground", "#F4F4F6", "#6750B4"),
        ("SliderThumbBackgroundPointerOver", "#FFFFFF", "#5740A3"),
        ("SliderThumbBackgroundPressed", "#FFFFFF", "#5740A3"),
        ("SliderTrackFill", "#26FFFFFF", "#44362A54"),
        ("SliderTrackFillPointerOver", "#33FFFFFF", "#53362A54"),
        ("SliderTrackFillPressed", "#33FFFFFF", "#53362A54"),
    };

    static readonly (string Key, string[] Dark, string[] Light)[] Gradients =
    {
        ("CardFill", ["#1E1E23", "#16161A"], ["#FDFBFF", "#F3F0FA"]),
        ("CardEdge", ["#26FFFFFF", "#0AFFFFFF"], ["#4030264F", "#2630264F"]),
        ("StageFill", ["#1D1B29", "#141418"], ["#F0ECFA", "#EAE6F4"]),
        ("StageGlow", ["#3A8B7CF6", "#118B7CF6", "#00000000"], ["#24725BD5", "#106F54D3", "#00000000"]),
    };

    internal static void Apply(Application app, ThemeVariant variant)
    {
        bool light = variant == ThemeVariant.Light;
        // Update the same brushes so the code-built controls and XAML templates refresh together.
        foreach (var (key, dark, day) in Solids)
            ((SolidColorBrush)app.Resources[key]!).Color = Color.Parse(light ? day : dark);
        foreach (var (key, dark, day) in Gradients)
        {
            var stops = ((GradientBrush)app.Resources[key]!).GradientStops;
            var colors = light ? day : dark;
            for (int i = 0; i < stops.Count; i++) stops[i].Color = Color.Parse(colors[i]);
        }
    }
}
