using System;
using System.Linq;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class ToastTests
{
    [AvaloniaFact]
    public void A_desktop_without_a_primary_still_has_a_notification_target()
    {
        var toast = new Toast("Test", "", Colors.White, null);
        try
        {
            var all = toast.Screens.All;
            Assert.NotEmpty(all);
            Assert.Same(all[0], Toast.TargetScreen(null, all));
            Assert.Same(all[0], Toast.TargetScreen(all[0], []));
            Assert.Null(Toast.TargetScreen(null, []));
        }
        finally { toast.Close(); }
    }

    [AvaloniaFact]
    public void Hidden_meter_notification_is_visible_and_actionable_without_motion()
    {
        var app = Application.Current!;
        bool previous = UiMotion.Enabled;
        UiMotion.Apply(app, reduce: true);
        int restored = 0;
        var toast = new Toast("Ringside is hidden",
            "Open Ringside again to show the meter if you can't find the tray icon.",
            Colors.White, () => restored++, "Show");
        try
        {
            toast.Pop();
            Dispatcher.UIThread.RunJobs();
            toast.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            Assert.True(toast.IsVisible);
            Assert.Equal(1, toast.Opacity);
            var screen = toast.Screens.Primary ?? toast.Screens.All.First();
            var area = screen.WorkingArea;
            int right = toast.Position.X + (int)Math.Ceiling(toast.ClientSize.Width * screen.Scaling);
            Assert.InRange(right - area.Right, -1, (int)Math.Ceiling(4 * screen.Scaling) + 1);
            var show = Assert.Single(toast.GetVisualDescendants().OfType<Button>(), b => Equals(b.Content, "Show"));
            var origin = show.TranslatePoint(default, toast)!.Value;
            Assert.True(show.Bounds.Width > 0 && show.Bounds.Height > 0);
            Assert.True(origin.X >= 0 && origin.Y >= 0);
            Assert.True(origin.X + show.Bounds.Width <= toast.ClientSize.Width);
            Assert.True(origin.Y + show.Bounds.Height <= toast.ClientSize.Height);
            show.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
            Assert.Equal(1, restored);
            Assert.False(toast.IsVisible);
        }
        finally
        {
            if (toast.IsVisible) toast.Close();
            UiMotion.Apply(app, reduce: !previous);
        }
    }
}
