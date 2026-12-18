using System;
using System.IO;
using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Xunit;

namespace Ringside.Tests;

public sealed class ViewSwitchTests
{
    [AvaloniaFact]
    public void First_live_pill_stays_inside_the_work_area_before_background_layout()
    {
        var old = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        var dir = Directory.CreateTempSubdirectory("ringside-pill-");
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", dir.FullName);
        var settings = new Settings { View = ViewKind.Pill, Fill = FillMode.Left, Focus = FocusWindow.Weekly, ShowClaude = false };
        var pill = new WidgetWindow(settings, "Codex", ["Codex"], false);
        try
        {
            pill.Place();
            pill.Show(Ui.Reading.Sample(DateTimeOffset.Now, codex: 41, codexWeek: 63));
            Dispatcher.UIThread.RunJobs();
            var area = pill.Screens.Primary!.WorkingArea;
            Assert.True(pill.CardRect.Right <= area.Right - 15,
                $"Right edge {pill.CardRect.Right} leaves {area.Right - pill.CardRect.Right} px of padding");
            Assert.True(pill.CardRect.X >= area.X);
        }
        finally
        {
            pill.Close();
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", old);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void Split_pills_keep_a_gap_when_the_first_reading_arrives_during_layout()
    {
        var old = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        var dir = Directory.CreateTempSubdirectory("ringside-split-pill-");
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", dir.FullName);
        var settings = new Settings { View = ViewKind.Pill, Split = true, Fill = FillMode.Left, Focus = FocusWindow.Weekly };
        var claude = new WidgetWindow(settings, "Claude", ["Claude"], false);
        var codex = new WidgetWindow(settings, "Codex", ["Codex"], false);
        claude.Partner = codex;
        codex.Partner = claude;
        try
        {
            claude.Place();
            codex.Place();
            var sample = Ui.Reading.Sample(DateTimeOffset.Now, codex: 41, codexWeek: 63);
            claude.Show(sample);
            codex.Show(sample);
            Dispatcher.UIThread.RunJobs();
            Assert.True(claude.CardRect.Right <= claude.Screens.Primary!.WorkingArea.Right - 15);
            Assert.True(codex.CardRect.Right <= claude.CardRect.X - 13);
        }
        finally
        {
            claude.Close();
            codex.Close();
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", old);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaTheory]
    [InlineData("stacked")]
    [InlineData("hidden")]
    [InlineData("touched")]
    [InlineData("partially moved")]
    [InlineData("same requested position")]
    [InlineData("pair changed")]
    public void Only_a_new_untouched_split_pair_gets_one_post_map_correction(string scenario)
    {
        var old = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        var dir = Directory.CreateTempSubdirectory("ringside-startup-");
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", dir.FullName);
        var settings = new Settings { Split = true, View = ViewKind.Card };
        var first = new WidgetWindow(settings, "Claude", ["Claude"], false);
        var second = new WidgetWindow(settings, "Codex", ["Codex"], false);
        first.Partner = second;
        second.Partner = first;
        try
        {
            var left = new PixelPoint(90, 90);
            first.Place(left);
            second.Place(scenario == "same requested position" ? left : new PixelPoint(550, 90));
            Dispatcher.UIThread.RunJobs();
            var saved = (settings.CodexX, settings.CodexY);
            var center = new PixelPoint(346, 316);
            first.Position = center;
            second.Position = scenario == "partially moved" ? new PixelPoint(366, 316) : center;
            if (scenario == "hidden") { first.Hide(); first.Show(); }
            if (scenario == "touched")
            {
                first.MouseDown(new Point(115, 52), MouseButton.Left);
                first.MouseUp(new Point(115, 52), MouseButton.Left);
            }
            if (scenario == "pair changed") first.Partner = null;
            var before = second.Position;
            second.CheckSplitStartup();
            Assert.Equal(center, first.Position);
            if (scenario == "stacked") Assert.False(first.CardRect.Intersects(second.CardRect));
            else Assert.Equal(before, second.Position);
            Assert.Equal(saved, (settings.CodexX, settings.CodexY));
            // Simulate a declined request. No subsequent guard may move either meter.
            second.Position = center;
            second.CheckSplitStartup();
            Assert.Equal(center, second.Position);
        }
        finally
        {
            first.Close();
            second.Close();
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", old);
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Display_refit_uses_the_destination_scale_and_keeps_the_unclipped_axis()
    {
        var area = new PixelRect(-1536, -120, 1536, 900);
        var point = new PixelPoint(-340, 110);
        Assert.Equal(point, WidgetWindow.RefitAfterDisplayChange(point, new PixelSize(330, 160), area, 1));
        var larger = WidgetWindow.RefitAfterDisplayChange(point, new PixelSize(495, 240), area, 1.5);
        Assert.True(larger.X < point.X);
        Assert.Equal(point.Y, larger.Y);
        Assert.True(larger.X + 495 - 27 <= area.Right);
    }

    [AvaloniaFact]
    public void Still_reachable_anchor_is_refitted_only_after_a_screen_change()
    {
        var old = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        var dir = Directory.CreateTempSubdirectory("ringside-shrink-");
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", dir.FullName);
        var meter = new WidgetWindow(new Settings { View = ViewKind.Card }, "Codex", ["Codex"], false);
        try
        {
            meter.Place();
            Dispatcher.UIThread.RunJobs();
            var area = meter.Screens.Primary!.WorkingArea;
            var clipped = new PixelPoint(area.Right - 90, area.Bottom - 60);
            meter.Position = clipped;
            meter.RecoverIfLost();
            Assert.Equal(clipped, meter.Position);
            meter.OnDisplayChanged(null, EventArgs.Empty);
            Dispatcher.UIThread.RunJobs();
            Assert.True(meter.CardRect.Right <= area.Right);
            Assert.True(meter.Position.Y + meter.ClientSize.Height * meter.RenderScaling <= area.Bottom);
            var settled = meter.Position;
            meter.OnDisplayChanged(null, EventArgs.Empty);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(settled, meter.Position);
        }
        finally
        {
            meter.Close();
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", old);
            dir.Delete(recursive: true);
        }
    }

    [AvaloniaFact]
    public void Split_meters_recover_distinct_positions_after_a_monitor_disappears()
    {
        var old = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        var dir = Directory.CreateTempSubdirectory("ringside-recovery-");
        Environment.SetEnvironmentVariable("RINGSIDE_DATA", dir.FullName);
        var s = new Settings { Split = true, View = ViewKind.Card, ClaudeX = -4400, ClaudeY = -1200, CodexX = -4000, CodexY = -1200 };
        var a = new WidgetWindow(s, "Claude", ["Claude"], false);
        var b = new WidgetWindow(s, "Codex", ["Codex"], false);
        a.Partner = b;
        b.Partner = a;
        try
        {
            a.Place();
            b.Place();
            Dispatcher.UIThread.RunJobs();
            Assert.True(a.HasReachablePosition && b.HasReachablePosition);
            Assert.NotEqual(a.Position, b.Position);
            var anchor = a.Position;
            b.Position = new PixelPoint(-4000, -1200);
            a.RecoverIfLost();
            b.RecoverIfLost();
            Assert.Equal(anchor, a.Position);
            Assert.True(b.HasReachablePosition);
            Assert.NotEqual(a.Position, b.Position);
            a.Position = new PixelPoint(-4400, -1200);
            b.Position = new PixelPoint(-4000, -1200);
            a.RecoverIfLost();
            b.RecoverIfLost();
            Assert.True(a.HasReachablePosition && b.HasReachablePosition);
            Assert.NotEqual(a.Position, b.Position);
        }
        finally
        {
            a.Close();
            b.Close();
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", old);
            dir.Delete(recursive: true);
        }
    }

    [Fact]
    public void Destination_scale_clamps_to_negative_coordinate_work_area()
    {
        var area = new PixelRect(-1920, -240, 1920, 1080);
        var position = WidgetWindow.ClampToArea(new PixelPoint(-20, 810), new PixelSize(600, 440), area, 2);
        Assert.Equal(new PixelPoint(-596, 400), position);
    }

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
