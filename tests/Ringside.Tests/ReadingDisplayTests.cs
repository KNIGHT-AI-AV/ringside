using System;
using System.Globalization;
using System.Linq;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using Ringside.Ui;
using Xunit;

namespace Ringside.Tests;

public sealed class ReadingDisplayTests
{
    static readonly Reading Sample = Reading.Sample(new DateTimeOffset(2026, 3, 1, 12, 0, 0, TimeSpan.Zero));

    [AvaloniaTheory]
    [InlineData(ClockFormat.Hour12, ResetStyle.Clock)]
    [InlineData(ClockFormat.Hour24, ResetStyle.Clock)]
    [InlineData(ClockFormat.Hour12, ResetStyle.Countdown)]
    [InlineData(ClockFormat.Hour24, ResetStyle.Countdown)]
    public void Card_keeps_both_reset_details_legible_without_widening(ClockFormat clock, ResetStyle order)
    {
        using var pin = Fmt.PinClock(clock, CultureInfo.GetCultureInfo("en-US"));
        var now = new DateTimeOffset(new DateTime(2026, 10, 15, 11, 5, 0, DateTimeKind.Local));
        var reading = Reading.Sample(now, codex: 41);
        var view = new WidgetView(animate: false);
        var window = new Window { Content = view, SizeToContent = SizeToContent.WidthAndHeight };
        window.Show();
        try
        {
            foreach (var gauge in new[] { GaugeStyle.Ring, GaugeStyle.Bar })
            {
                view.Configure(new Settings { View = ViewKind.Card, Gauge = gauge, ShowClaude = false, Resets = order }, ["Codex"]);
                double? width = null;
                foreach (var (kind, minutes) in new[] { (ResetKind.None, 0), (ResetKind.Exact, 5), (ResetKind.Exact, 325),
                             (ResetKind.Estimate, 685), (ResetKind.UpperBound, 685), (ResetKind.Exact, 8705) })
                {
                    var limit = new LimitWindow("5-hour", 41, minutes == 0 ? null : now.AddMinutes(minutes), kind, false);
                    view.Show(reading with { Codex = reading.Codex with { Windows = [limit], Note = null, Plan = null } });
                    Dispatcher.UIThread.RunJobs();
                    var block = Assert.Single(view.GetVisualDescendants().OfType<TextBlock>(),
                        t => t.Text?.StartsWith("5-hour") == true);
                    var expected = minutes == 0 ? "5-hour" : $"5-hour · {Fmt.Reset(limit, now, order)}";
                    Assert.Equal(expected, block.Text!.Replace('\u00a0', ' '));
                    Assert.True(block.FontSize >= 11);
                    var lines = block.TextLayout.TextLines;
                    Assert.All(lines, line => Assert.True(!line.HasCollapsed && line.Width <= block.Bounds.Width + 0.5,
                        $"Clipped {expected} in {gauge} at {block.Bounds.Width} DIP"));
                    Assert.True(lines.Sum(line => line.Height) <= block.Bounds.Height + 1);
                    Assert.InRange(lines.Count, 1, 2);
                    if (lines.Count == 2) Assert.Equal('(', block.Text![lines[1].FirstTextSourceIndex]);
                    width ??= view.Bounds.Width;
                    Assert.Equal(width.Value, view.Bounds.Width);
                }
            }
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Empty_assistants_preview_never_substitutes_sample_usage()
    {
        var host = new DemoHost(new Settings { View = ViewKind.Orb }, Reading.Waiting(Sample.Now));
        var window = new SettingsWindow(host, SettingsWindow.Page.Assistants, animate: false);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var preview = Assert.Single(window.GetVisualDescendants().OfType<WidgetView>());
            var gauges = preview.GetVisualDescendants().OfType<RingGauge>().ToArray();
            Assert.NotEmpty(gauges);
            Assert.All(gauges, g => Assert.False(g.HasReading));
        }
        finally { window.Close(); }
    }

    static string ClaudeRow(SourceSetup setup) => Assert.Single(setup.Children.OfType<TextBlock>(),
        t => t.Text?.StartsWith("Claude · ") == true).Text!;

    [AvaloniaFact]
    public void Hidden_provider_cannot_mark_the_selected_meter_ready()
    {
        var s = new Settings { ShowClaude = true, ShowCodex = false };
        var r = Sample with { Claude = Reading.Waiting(Sample.Now).Claude };
        var setup = new SourceSetup(new DemoHost(s, r));
        Assert.Contains(setup.Children.OfType<TextBlock>(), t => t.Text == "Waiting for a useful reading");
        Assert.Contains(setup.Children.OfType<TextBlock>(), t => t.Text == "Codex · Hidden on the meter");
        s.ShowCodex = true;
        setup.ShowReading(r);
        Assert.Contains(setup.Children.OfType<TextBlock>(), t => t.Text == "First reading ready · one provider");
    }

    [AvaloniaFact]
    public void Orb_names_each_providers_distinct_window_in_its_visible_row()
    {
        var view = new WidgetView(animate: false);
        view.Configure(new Settings { View = ViewKind.Orb }, ["Claude", "Codex"]);
        var window = new Window { Content = view };
        window.Show();
        try
        {
            view.Show(Reading.Sample(Sample.Now, codexWeek: 72));
            Dispatcher.UIThread.RunJobs();
            var labels = view.GetVisualDescendants().OfType<TextBlock>().Where(t => t.Inlines is not null)
                .Select(t => string.Concat(t.Inlines!.OfType<Run>().Select(run => run.Text))).ToList();
            Assert.Contains("Claude 5h 42%", labels);
            Assert.Contains("Codex 7d 72%", labels);
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(FocusWindow.Tightest, FillMode.Used, "5-hour, 42% used")]
    [InlineData(FocusWindow.FiveHour, FillMode.Left, "5-hour, 58% left")]
    [InlineData(FocusWindow.Weekly, FillMode.Used, "Weekly, 31% used")]
    [InlineData(FocusWindow.Weekly, FillMode.Left, "Weekly, 69% left")]
    public void Setup_follows_the_selected_window_and_unit(FocusWindow focus, FillMode fill, string expected)
    {
        var host = new DemoHost(new Settings { Focus = focus, Fill = fill }, Sample);
        var window = new OnboardingWindow(host, Detection.Everything, animate: false);
        window.GoTo(1);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(expected, ClaudeRow(Assert.Single(window.GetVisualDescendants().OfType<SourceSetup>())));
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Open_assistants_and_preview_follow_changed_preferences_without_a_poll()
    {
        var host = new DemoHost(new Settings { View = ViewKind.Card, Fill = FillMode.Left }, Sample);
        var window = new SettingsWindow(host, SettingsWindow.Page.Assistants, animate: false);
        window.Show();
        try
        {
            Dispatcher.UIThread.RunJobs();
            var setup = Assert.Single(window.GetVisualDescendants().OfType<SourceSetup>());
            Assert.Contains("5-hour, 58% left", ClaudeRow(setup));
            host.Change(s => { s.Focus = FocusWindow.Weekly; s.Fill = FillMode.Used; });
            window.SettingsChanged();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Weekly, 31% used", ClaudeRow(setup));
            var preview = Assert.Single(window.GetVisualDescendants().OfType<WidgetView>());
            Assert.Contains(preview.GetVisualDescendants().OfType<Control>(),
                c => ToolTip.GetTip(c) is string tip && tip.StartsWith("Claude\nWeekly: 31% used"));
        }
        finally { window.Close(); }
    }

    [AvaloniaTheory]
    [InlineData(ViewKind.Pill)]
    [InlineData(ViewKind.Orb)]
    [InlineData(ViewKind.Card)]
    public void Fallback_is_named_and_never_exposes_an_expired_value(ViewKind kind)
    {
        var s = new Settings { View = kind, Focus = FocusWindow.FiveHour, ShowCodex = false };
        var five = Sample.Claude.Windows[0] with { ResetsAt = Sample.Now };
        var week = Sample.Claude.Windows[1];
        var r = Sample with { Claude = Sample.Claude with { Windows = [five, week] } };
        var view = new WidgetView(animate: false);
        view.Configure(s, ["Claude"]);
        var window = new Window { Content = view };
        window.Show();
        try
        {
            view.Show(r);
            Dispatcher.UIThread.RunJobs();
            Assert.Contains("Weekly, 31% used", ClaudeRow(new SourceSetup(new DemoHost(s, r))));
            Assert.Contains("Claude Weekly 31% used", TrayArt.Tooltip(r, s));
            Assert.Contains(view.GetVisualDescendants().OfType<Control>(), c => ToolTip.GetTip(c) is string tip &&
                tip.StartsWith("Claude\nWeekly: 31% used") && tip.Contains("5-hour · Reset needs a new reading") && !tip.Contains("42%"));
            if (kind != ViewKind.Card)
                Assert.Contains(view.GetVisualDescendants().OfType<TextBlock>(), t => AutomationProperties.GetName(t) == "Claude: Weekly 31% used");
        }
        finally { window.Close(); }
    }

    [AvaloniaFact]
    public void Stale_reset_and_missing_readings_never_turn_into_percentages()
    {
        var s = new Settings { Focus = FocusWindow.Weekly, Fill = FillMode.Left, ShowCodex = false };
        var old = Sample.Claude.Windows[0] with { Observed = new(Sample.Now.AddHours(-2), TimeSpan.FromHours(1),
            ReadingSource.ClaudeCode, ObservationBasis.ProviderRecord) };
        var reset = Sample.Claude.Windows[1] with { ResetsAt = Sample.Now };
        var setup = new SourceSetup(new DemoHost(s, Sample));
        foreach (var (windows, expected) in new (LimitWindow[], string)[]
        {
            ([old, reset], "Reset needs a new reading"), ([old], "Stale reading"),
            ([reset with { Percent = double.NaN }], "Reading unavailable"), ([], "No reading yet")
        })
        {
            var r = Sample with { Claude = Sample.Claude with { Windows = windows } };
            setup.ShowReading(r);
            Assert.Contains(expected, ClaudeRow(setup));
            Assert.DoesNotContain("%", ClaudeRow(setup));
            Assert.DoesNotContain("%", TrayArt.Tooltip(r, s));
        }
    }
}
