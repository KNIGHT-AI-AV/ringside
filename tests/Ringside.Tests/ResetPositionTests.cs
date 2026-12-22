using System.Linq;
using Avalonia;
using Avalonia.Automation.Peers;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Xunit;

namespace Ringside.Tests;

public sealed class ResetPositionTests
{
    static Button? FindButton(Window w, string name) => w.GetVisualDescendants().OfType<Button>()
        .FirstOrDefault(b => ControlAutomationPeer.CreatePeerForElement(b).GetName() == name);

    [AvaloniaFact]
    public void Widget_controls_offer_a_named_reset_position_that_runs_the_action()
    {
        int resets = 0;
        var panel = new QuickPanel(new Settings(), new QuickPanel.Actions(
            _ => { }, _ => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, null, null, () => { }, ResetPosition: () => resets++));
        panel.ShowAt(new PixelPoint(200, 200));
        Dispatcher.UIThread.RunJobs();
        try
        {
            var reset = FindButton(panel, "Reset position");
            Assert.NotNull(reset);
            reset!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, resets);
        }
        finally { if (panel.IsVisible) panel.Close(); }
    }

    [AvaloniaFact]
    public void Without_a_reset_action_the_panel_shows_no_reset_item()
    {
        var panel = new QuickPanel(new Settings(), new QuickPanel.Actions(
            _ => { }, _ => { }, () => { }, () => { }, () => { },
            () => { }, () => { }, () => { }, null, null, () => { }));
        panel.ShowAt(new PixelPoint(200, 200));
        Dispatcher.UIThread.RunJobs();
        try { Assert.Null(FindButton(panel, "Reset position")); }
        finally { if (panel.IsVisible) panel.Close(); }
    }
}
