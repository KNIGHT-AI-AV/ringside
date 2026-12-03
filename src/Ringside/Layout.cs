using Avalonia;

namespace Ringside;

/// <summary>Screen-pixel geometry for placing the widget, kept apart from the window so it can be tested.</summary>
public static class Layout
{
    /// <summary>The centre of a window at <paramref name="position"/> with <paramref name="size"/>.</summary>
    public static PixelPoint Center(PixelPoint position, PixelSize size) =>
        new(position.X + size.Width / 2, position.Y + size.Height / 2);

    /// <summary>Where a window of <paramref name="size"/> goes so its centre lands on <paramref name="center"/>.</summary>
    public static PixelPoint CenteredAt(PixelPoint center, PixelSize size) =>
        new(center.X - size.Width / 2, center.Y - size.Height / 2);
}
