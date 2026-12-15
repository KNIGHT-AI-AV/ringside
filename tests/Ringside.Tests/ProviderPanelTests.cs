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
