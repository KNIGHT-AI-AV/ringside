using System;
using System.Linq;
using Xunit;

namespace Ringside.Tests;

public sealed class AlertFreshnessTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 14, 18, 0, 0, TimeSpan.Zero);

    static Snapshot Reading(double percent, DateTimeOffset? at = null, bool lapsed = false,
        ResetKind kind = ResetKind.Exact) =>
        new("Claude", null, new[]
        {
            new LimitWindow("5-hour", percent, Now.AddHours(3), kind, lapsed),
        }, at ?? Now, TimeSpan.FromMinutes(35), null, "synthetic");

    [Theory]
    [InlineData(ResetKind.Exact)]
    [InlineData(ResetKind.Estimate)]
    public void Lapsed_reading_waits_for_a_confirmed_reset(ResetKind kind)
    {
        var alerts = new Alerts();
        var history = new UsageHistory();
        var settings = new Settings();
        Assert.Empty(alerts.Evaluate(Reading(92), settings, history, Now));

        Assert.Empty(alerts.Evaluate(Reading(0, lapsed: true, kind: kind), settings, history, Now));
        var reset = alerts.Evaluate(Reading(4, Now.AddMinutes(1)), settings, history, Now.AddMinutes(1)).Single();
        Assert.Equal("Claude 5-hour limit reset", reset.Title);
        Assert.Empty(alerts.Evaluate(Reading(4, Now.AddMinutes(1)), settings, history, Now.AddMinutes(1)));
    }

    [Theory]
    [InlineData(70, 80)]
    [InlineData(80, 95)]
    [InlineData(92, 4)]
    public void Stale_reading_cannot_trigger_or_consume_an_alert(double previous, double next)
    {
        var alerts = new Alerts();
        var history = new UsageHistory();
        var settings = new Settings();
        Assert.Empty(alerts.Evaluate(Reading(previous), settings, history, Now));

        Assert.Empty(alerts.Evaluate(Reading(next, Now.AddMinutes(-36)), settings, history, Now));
        Assert.Single(alerts.Evaluate(Reading(next, Now.AddMinutes(1)), settings, history, Now.AddMinutes(1)));
    }

    [Fact]
    public void Stale_first_reading_does_not_establish_a_notification_baseline()
    {
        var alerts = new Alerts();
        var history = new UsageHistory();
        var settings = new Settings();
        Assert.Empty(alerts.Evaluate(Reading(10, Now.AddHours(-2)), settings, history, Now));
        Assert.Empty(alerts.Evaluate(Reading(95), settings, history, Now));
    }

    [Fact]
    public void Stale_reading_cannot_trigger_or_consume_a_forecast_warning()
    {
        var alerts = new Alerts();
        var history = new UsageHistory();
        var settings = new Settings();
        history.Record(Reading(30, Now.AddMinutes(-40)), Now.AddMinutes(-40));
        history.Record(Reading(60), Now);
        Assert.Empty(alerts.Evaluate(Reading(60), settings, history, Now));
        Assert.NotNull(history.RunsOutAt(Reading(60), Reading(60).Windows[0], Now));

        Assert.Empty(alerts.Evaluate(Reading(60, Now.AddMinutes(-36)), settings, history, Now));
        var forecast = alerts.Evaluate(Reading(60, Now.AddMinutes(1)), settings, history, Now.AddMinutes(1)).Single();
        Assert.Equal("Claude 5-hour limit may run out soon", forecast.Title);
    }

    [Theory]
    [InlineData(ResetKind.Exact, FillMode.Used, "5-hour: reset since last update")]
    [InlineData(ResetKind.Exact, FillMode.Left, "5-hour: reset since last update")]
    [InlineData(ResetKind.Estimate, FillMode.Used, "5-hour: may have reset since last update")]
    [InlineData(ResetKind.Estimate, FillMode.Left, "5-hour: may have reset since last update")]
    public void Lapsed_tooltip_does_not_present_a_fabricated_usage_amount(ResetKind kind, FillMode fill, string expected)
    {
        var window = Reading(0, lapsed: true, kind: kind).Windows[0];
        Assert.Equal(expected, Display.Line(window, Now, new Settings { Fill = fill }));
    }
}
