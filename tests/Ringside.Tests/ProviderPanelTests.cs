using System;
using System.IO;
using System.Linq;
using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class ProviderPanelTests
{
    [AvaloniaTheory]
    [InlineData(false)]
    [InlineData(true)]
    public void Quick_panel_stays_inside_the_work_area_after_its_template_and_rows_load(bool pinned)
    {
        var rows = new Border { Height = 70 };
        var panel = new QuickPanel(new Settings { ShowProviderSummary = pinned }, new QuickPanel.Actions(
            _ => { }, _ => { }, () => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, null, null, () => { }, () => { }, () => rows));
        var screen = panel.Screens.Primary!;
        var area = screen.WorkingArea;
        panel.ShowAt(new PixelPoint(area.Right - 24, area.Bottom - 24));
        try
        {
            void CheckPlacement()
            {
                Dispatcher.UIThread.RunJobs();
                panel.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                var pos = panel.Position;
                Assert.True(pos.X >= area.X && pos.Y >= area.Y);
                Assert.True(pos.X + Math.Ceiling(panel.ClientSize.Width * screen.Scaling) <= area.Right);
                Assert.True(pos.Y + Math.Ceiling(panel.ClientSize.Height * screen.Scaling) <= area.Bottom);
            }
            CheckPlacement();
            double initialHeight = panel.ClientSize.Height;
            rows.Height = 155;
            CheckPlacement();
            if (!pinned)
                Assert.Equal(initialHeight, panel.ClientSize.Height);
            else if (area.Height / screen.Scaling >= initialHeight + 90)
                Assert.True(panel.ClientSize.Height > initialHeight, "Pinned provider rows should grow the panel when there is room.");
            Assert.Equal("Settings...", AutomationProperties.GetName(Assert.IsType<Button>(panel.FocusManager?.GetFocusedElement())));
        }
        finally { panel.Close(); }
    }

    [AvaloniaFact]
    public void Overflowing_glance_scrolls_to_the_last_group_in_a_short_panel()
    {
        var data = Directory.CreateTempSubdirectory("ringside-groups-");
        var now = DateTimeOffset.UtcNow;
        try
        {
            var bridge = new AntigravityBridge(data.FullName);
            Assert.True(bridge.Connect());
            var quota = Enumerable.Range(1, 8).ToDictionary(i => "group" + i, i => new { remaining_amount = i });
            Assert.True(bridge.Accept(System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new { product = "antigravity", quota }), now));
            var panel = new QuickPanel(new Settings { ShowProviderSummary = true }, new QuickPanel.Actions(
                _ => { }, _ => { }, () => { }, () => { }, () => { },
                () => { }, () => { }, () => { }, null, null, () => { }, () => { },
                () => new ProviderGlance(data.FullName, data.FullName, () => now)));
            panel.ShowAt(new PixelPoint(100, 100));
            try
            {
                void Layout() { Dispatcher.UIThread.RunJobs(); panel.UpdateLayout(); }
                Layout();
                var outer = panel.GetVisualDescendants().OfType<ScrollViewer>().First();
                var glance = panel.GetVisualDescendants().OfType<ProviderGlance>().Single();
                outer.MaxHeight = 420;
                Layout();
                Assert.True(glance.Viewport.Height > 0 && glance.Extent.Height > glance.Viewport.Height);
                var last = glance.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Text == "8 left");
                Assert.True(last.TranslatePoint(default, glance)!.Value.Y > glance.Viewport.Height);
                outer.ScrollToEnd();
                Layout();
                var pointer = glance.TranslatePoint(new Point(50, 40), panel)!.Value;
                panel.MouseMove(pointer, RawInputModifiers.None);
                panel.MouseWheel(pointer, new Vector(0, -1), RawInputModifiers.None);
                Layout();
                Assert.True(glance.Offset.Y > 0);
                Assert.Equal("Settings...", AutomationProperties.GetName(Assert.IsType<Button>(panel.FocusManager?.GetFocusedElement())));
                glance.ScrollToEnd();
                Layout();
                Assert.True(outer.Offset.Y > 0 && glance.Offset.Y > 0);
                Assert.InRange(last.TranslatePoint(default, glance)!.Value.Y, 0, glance.Viewport.Height - last.Bounds.Height + 1);
                Assert.InRange(last.TranslatePoint(default, outer)!.Value.Y, 0, outer.Viewport.Height - last.Bounds.Height + 1);
            }
            finally { panel.Close(); }
        }
        finally { data.Delete(recursive: true); }
    }

    [AvaloniaFact]
    public void Existing_settings_can_open_providers_and_pin_from_keyboard()
    {
        var host = new DemoHost(new Settings(), Reading.Sample(DateTimeOffset.Now));
        var window = new SettingsWindow(host, animate: false);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            window.ShowProviders();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("Providers", AutomationProperties.GetName(Assert.IsType<RadioButton>(window.FocusManager?.GetFocusedElement())));
            var pin = window.GetVisualDescendants().OfType<CheckBox>().Single(x => AutomationProperties.GetName(x) == "Show readings in the quick panel");
            Assert.False(host.Settings.ShowProviderSummary);
            Assert.True(pin.Focus());
            window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
            window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
            Assert.True(host.Settings.ShowProviderSummary);
            window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
            Assert.False(window.IsVisible);
        }
        finally { if (window.IsVisible) window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(false, 0)]
    [InlineData(true, 0)]
    [InlineData(true, 61)]
    public void Quick_panel_avoids_reads_until_pinned_and_shows_only_fresh_bars(bool pin, int minutes)
    {
        var data = Directory.CreateTempSubdirectory("ringside-panel-");
        var now = DateTimeOffset.UtcNow;
        try
        {
            Assert.True(new GeminiSnapshot(data.FullName).TrySave("65", "", now, out _));
            var bridge = new AntigravityBridge(data.FullName);
            Assert.True(bridge.Connect());
            Assert.True(bridge.Accept("""{"product":"antigravity","quota":{"a":{"remaining_amount":12}}}"""u8.ToArray(), now));
            int opened = 0, reads = 0;
            var panel = new QuickPanel(new Settings { ShowProviderSummary = pin }, new QuickPanel.Actions(
                _ => { }, _ => { }, () => { }, () => { }, () => { },
                () => { }, () => { }, () => { }, null, null, () => { }, () => opened++,
                () => { reads++; return new ProviderGlance(data.FullName, data.FullName, () => now.AddMinutes(minutes)); }));
            panel.ShowAt(new PixelPoint(200, 200));
            Dispatcher.UIThread.RunJobs();
            try
            {
                Assert.Equal(pin ? 1 : 0, reads);
                if (pin)
                {
                    var glance = panel.GetVisualDescendants().OfType<ProviderGlance>().Single();
                    var values = glance.GetVisualDescendants().OfType<TextBlock>().Select(x => x.Text).ToList();
                    Assert.Contains("Gemini CLI · manual", values);
                    Assert.Contains(minutes == 0 ? "65% left" : "Stale reading", values);
                    Assert.Contains(minutes == 0 ? "12 left" : "Stale reading", values);
                    var ages = values.Where(t => t?.StartsWith("Observed ", StringComparison.Ordinal) == true).ToArray();
                    if (minutes == 0) Assert.Empty(ages);
                    else
                    {
                        Assert.Equal(2, ages.Length);
                        Assert.All(ages, text => Assert.Equal("Observed " + Fmt.Age(now, now.AddMinutes(minutes)), text));
                    }
                    var bars = glance.GetVisualDescendants().OfType<Border>().Where(x => x.Height == 4 && x.Child is Grid);
                    Assert.Equal(minutes == 0 ? 1 : 0, bars.Count());
                }
                var button = panel.GetVisualDescendants().OfType<Button>().Single(x => AutomationProperties.GetName(x) == "Provider usage...");
                Assert.True(button.Focus());
                panel.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                panel.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(1, opened);
            }
            finally { if (panel.IsVisible) panel.Close(); }
        }
        finally { data.Delete(recursive: true); }
    }
}
