using System;
using System.Collections.Generic;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;

namespace Ringside.Ui;

/// <summary>One fixed 20-unit canvas for the app's original outline symbols.</summary>
public sealed class IconGlyph : Control
{
    const double CanvasSize = 20;
    const double Stroke = 1.8;

    public static readonly StyledProperty<string> SymbolProperty =
        AvaloniaProperty.Register<IconGlyph, string>(nameof(Symbol), "");
    public static readonly StyledProperty<IBrush?> ForegroundProperty =
        TextElement.ForegroundProperty.AddOwner<IconGlyph>();

    static readonly Dictionary<string, Geometry> Symbols = new(StringComparer.Ordinal)
    {
        ["gear"] = Path("M7.991 3.818 8.611 2.122 11.389 2.122 12.009 3.818 12.951 4.208 14.589 3.447 16.553 5.411 15.792 7.049 16.182 7.991 17.878 8.611 17.878 11.389 16.182 12.009 15.792 12.951 16.553 14.589 14.589 16.553 12.951 15.792 12.009 16.182 11.389 17.878 8.611 17.878 7.991 16.182 7.049 15.792 5.411 16.553 3.447 14.589 4.208 12.951 3.818 12.009 2.122 11.389 2.122 8.611 3.818 7.991 4.208 7.049 3.447 5.411 5.411 3.447 7.049 4.208 Z M12.6 10 A2.6 2.6 0 1 1 7.4 10 A2.6 2.6 0 1 1 12.6 10 Z"),
        ["close"] = Path("M4.5 4.5 L15.5 15.5 M15.5 4.5 L4.5 15.5"),
        ["pin"] = Path("M11.5 2.7 L17.3 8.5 L15.7 10.1 L14.5 8.9 L11.6 11.8 L11.7 14.1 L10.3 15.5 L4.5 9.7 L5.9 8.3 L8.2 8.4 L11.1 5.5 L9.9 4.3 Z M7.4 12.6 L3.1 16.9"),
        ["pinoff"] = Path("M11.5 2.7 L17.3 8.5 L15.7 10.1 L14.5 8.9 L12.1 11.3 M8.2 8.4 L11.1 5.5 L9.9 4.3 L11.5 2.7 M10.3 15.5 L4.5 9.7 M7.4 12.6 L3.1 16.9 M3 3 L17 17"),
        ["views"] = Path("M3 3.5 H17 V8 H3 Z M3 11.5 H9 V16.5 H3 Z M17 14 A2.5 2.5 0 1 1 12 14 A2.5 2.5 0 1 1 17 14 Z"),
        ["split"] = Path("M2.8 4.8 H8 V15.2 H2.8 Z M12 4.8 H17.2 V15.2 H12 Z"),
        ["combine"] = Path("M3 4.8 H17 V15.2 H3 Z M10 7.5 V12.5"),
        ["hide"] = Path("M3.5 10 H16.5"),
        ["show"] = Path("M2 10 Q10 1.5 18 10 Q10 18.5 2 10 Z M12.3 10 A2.3 2.3 0 1 1 7.7 10 A2.3 2.3 0 1 1 12.3 10 Z"),
        ["hideview"] = Path("M3 3 L17 17 M2 10 C3.2 8.8 4.4 7.8 5.6 7.2 M8.3 6.2 C11.7 5.4 14.8 6.6 18 10 C16.8 11.2 15.6 12.2 14.4 12.8 M11.7 13.8 C8.3 14.6 5.2 13.4 2 10"),
        ["refresh"] = Path("M16.2 7.8 A6.6 6.6 0 1 0 16.2 12.2 M16.4 3.6 V8 H12"),
        ["check"] = Path("M3.8 10 L8 14.2 L16.2 6"),
        ["drag"] = Path("M10 2.5 V17.5 M2.5 10 H17.5 M7 5.5 L10 2.5 L13 5.5 M7 14.5 L10 17.5 L13 14.5 M5.5 7 L2.5 10 L5.5 13 M14.5 7 L17.5 10 L14.5 13"),
        ["bell"] = Path("M3.5 13.7 C5.6 11.8 5.4 9.5 5.4 7.6 A4.6 4.6 0 0 1 14.6 7.6 C14.6 9.5 14.4 11.8 16.5 13.7 Z M7.9 16.2 Q10 18.8 12.1 16.2"),
        ["spark"] = Path("M10 2.6 Q11 8.8 17.4 10 Q11 11.2 10 17.4 Q9 11.2 2.6 10 Q9 8.8 10 2.6 Z"),
        ["terminal"] = Path("M2.8 4 H17.2 V16 H2.8 Z M5.8 7.5 L8.3 10 L5.8 12.5 M10.2 12.5 H14.4"),
        ["connection"] = Path("M8 12 L12 8 M7.5 15 Q5 17.5 2.8 15.3 Q0.6 13.1 3.1 10.6 L6.3 7.4 Q8.2 5.5 10 7 M12.5 5 Q15 2.5 17.2 4.7 Q19.4 6.9 16.9 9.4 L13.7 12.6 Q11.8 14.5 10 13"),
        ["palette"] = Path("M10 3 A7 7 0 0 0 10 17 C11.8 17 12.1 15.8 11.5 15 C10.8 13.8 11.5 12.9 12.8 12.9 H14.2 C15.9 12.9 17 11.5 17 9.8 A7 7 0 0 0 10 3 Z M6.3 9 H6.5 M9.4 6.3 H9.6 M13 7.7 H13.2"),
        ["info"] = Path("M17 10 A7 7 0 1 1 3 10 A7 7 0 1 1 17 10 Z M10 9.2 V13.5 M10 6.6 H10.05"),
        ["sliders"] = Path("M3 5 H10 M13.5 5 H17 M10 3.6 V6.4 M3 10 H6 M9.5 10 H17 M6 8.6 V11.4 M3 15 H12 M15.5 15 H17 M12 13.6 V16.4"),
        ["through"] = Path("M4.5 3 L15.7 10.5 L10.6 11.4 L13 16.3 L10.6 17.5 L8.3 12.7 L4.8 16 Z"),
        ["recenter"] = Path("M15 10 A5 5 0 1 1 5 10 A5 5 0 1 1 15 10 Z M10 2 V5 M10 15 V18 M2 10 H5 M15 10 H18 M10.9 10 A0.9 0.9 0 1 1 9.1 10 A0.9 0.9 0 1 1 10.9 10 Z"),
        ["power"] = Path("M10 2.6 V9.8 M6 5.5 A6.7 6.7 0 1 0 14 5.5"),
    };

    static IconGlyph() => AffectsRender<IconGlyph>(SymbolProperty, ForegroundProperty);

    public string Symbol { get => GetValue(SymbolProperty); set => SetValue(SymbolProperty, value); }
    public IBrush? Foreground { get => GetValue(ForegroundProperty); set => SetValue(ForegroundProperty, value); }

    public override void Render(DrawingContext context)
    {
        if (!Symbols.TryGetValue(Symbol, out var geometry)) return;
        var scale = Math.Min(Bounds.Width, Bounds.Height) / CanvasSize;
        if (scale <= 0) return;
        var x = (Bounds.Width - CanvasSize * scale) / 2;
        var y = (Bounds.Height - CanvasSize * scale) / 2;
        using var transform = context.PushTransform(new Matrix(scale, 0, 0, scale, x, y));
        context.DrawGeometry(null, new Pen(Foreground ?? Brand.Fg2Brush, Stroke,
            lineCap: PenLineCap.Round, lineJoin: PenLineJoin.Round), geometry);
    }

    static Geometry Path(string data) => StreamGeometry.Parse(data);
}
