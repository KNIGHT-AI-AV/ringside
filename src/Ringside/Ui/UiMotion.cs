using System;
using Avalonia;
using Ringside.Platform;

namespace Ringside.Ui;

internal static class UiMotion
{
    internal static bool Enabled { get; private set; } = true;

    internal static TimeSpan Duration(int milliseconds) =>
        Enabled ? TimeSpan.FromMilliseconds(milliseconds) : TimeSpan.Zero;

    internal static void Apply(Application app, bool reduce)
    {
        Enabled = !reduce && !Os.PrefersReducedMotion();
        app.Resources["InteractionDuration"] = Duration(125);
    }
}
