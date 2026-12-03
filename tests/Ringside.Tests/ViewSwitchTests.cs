using System;
using System.IO;
using Avalonia;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Xunit;

namespace Ringside.Tests;

public sealed class ViewSwitchTests
{
    [Theory]
    [InlineData(100, 200, 300, 180)]
    [InlineData(-1600, 40, 121, 77)]
    public void Centering_round_trips_within_a_pixel(int x, int y, int w, int h)
    {
        var size = new PixelSize(w, h);
        var center = Layout.Center(new PixelPoint(x, y), size);
        var back = Layout.CenteredAt(center, size);
        Assert.Equal(new PixelPoint(x, y), back);
        var other = new PixelSize(90, 60);
        var moved = Layout.CenteredAt(center, other);
        Assert.Equal(center, Layout.Center(moved, other));
    }

    [AvaloniaFact]
    public void Switching_views_keeps_the_widget_centred_where_it_was()
    {
        var old = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        var dir = Directory.CreateTempSubdirectory("ringside-view-switch-");
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", dir.FullName);
        try
        {
            var s = new Settings { OnboardingDone = true, HintShown = true, View = ViewKind.Card, X = 700, Y = 400 };
            var w = new WidgetWindow(s, "Both", new[] { "Claude", "Codex" }, false);
            w.Place();
            Dispatcher.UIThread.RunJobs();
            var screen = w.Screens.ScreenFromWindow(w);
            Assert.NotNull(screen);

            foreach (var view in new[] { ViewKind.Orb, ViewKind.Pill, ViewKind.Card })
            {
                var before = Center(w);
                var sizeBefore = w.ClientSize;
                w.CenterNextResize();
                s.View = view;
                w.Apply(false);
                Dispatcher.UIThread.RunJobs();
                Assert.NotEqual(sizeBefore, w.ClientSize);
                var after = Center(w);
                Assert.InRange(Math.Abs(after.X - before.X), 0, 1);
                Assert.InRange(Math.Abs(after.Y - before.Y), 0, 1);
            }

            // An ordinary content resize after the switch keeps the old edge anchoring, not the centring.
            w.Close();
        }
        finally
        {
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", old);
            dir.Delete(recursive: true);
        }
    }

    static PixelPoint Center(WidgetWindow w)
    {
        double sc = w.RenderScaling;
        return Layout.Center(w.Position, new PixelSize((int)Math.Round(w.ClientSize.Width * sc), (int)Math.Round(w.ClientSize.Height * sc)));
    }
}
