using System;
using System.Globalization;
using Xunit;

namespace Ringside.Tests;

/// <summary>Clock times follow the 12/24-hour setting, or the system's own short time (issue #13).</summary>
public sealed class ClockFormatTests
{
    // Local wall-clock times, so the expected text does not depend on this machine's time zone.
    static readonly DateTimeOffset Now = new(new DateTime(2026, 10, 15, 14, 20, 0, DateTimeKind.Local)); // a Thursday
    static readonly DateTimeOffset At = Now.AddHours(2).AddMinutes(14); // 4:34 PM

    static CultureInfo C(string name) => CultureInfo.GetCultureInfo(name);

    static LimitWindow Exact(DateTimeOffset resets) => new("5-hour", 40, resets, ResetKind.Exact, false);

    [Theory]
    [InlineData(ClockFormat.Hour12, "en-US", "4:34 PM")]
    [InlineData(ClockFormat.Hour12, "de-DE", "4:34 PM")]
    [InlineData(ClockFormat.Hour24, "en-US", "16:34")]
    [InlineData(ClockFormat.Hour24, "en-GB", "16:34")]
    [InlineData(ClockFormat.System, "en-US", "4:34 PM")]
    [InlineData(ClockFormat.System, "en-GB", "16:34")]
    [InlineData(ClockFormat.System, "de-DE", "16:34")]
    public void Reset_text_follows_the_clock_format(ClockFormat format, string culture, string clock)
    {
        using var _ = Fmt.PinClock(format, C(culture));
        Assert.Equal(clock, Fmt.Clock(At));
        Assert.Equal($"resets in 2h 14m ({clock})", Fmt.Reset(Exact(At), Now, ResetStyle.Countdown));
        Assert.Equal($"resets at {clock} (in 2h 14m)", Fmt.Reset(Exact(At), Now, ResetStyle.Clock));
        Assert.Equal($"resets in ~2h 14m (~{clock})", Fmt.Reset(new("5-hour", 40, At, ResetKind.Estimate, false), Now));
        Assert.Equal($"resets by {clock} (within 2h 14m)", Fmt.Reset(new("5-hour", 40, At, ResetKind.UpperBound, false), Now));
        Assert.Equal($"5-hour: 40% used, resets in 2h 14m ({clock})", Display.Line(Exact(At), Now, new Settings()));
    }

    [Theory]
    [InlineData(ClockFormat.Hour12, "en-GB", "Fri 4:34 PM")]
    [InlineData(ClockFormat.Hour24, "en-US", "Fri 16:34")]
    [InlineData(ClockFormat.System, "en-US", "Fri 4:34 PM")]
    [InlineData(ClockFormat.System, "en-GB", "Fri 16:34")]
    public void Resets_a_day_or_more_away_name_the_day(ClockFormat format, string culture, string when)
    {
        using var _ = Fmt.PinClock(format, C(culture));
        string text = Fmt.Reset(Exact(At.AddDays(1)), Now);
        // en-GB writes "pm" in lower case; the hour form is what matters here.
        Assert.Equal($"resets {when} (in 1d 2h)", text, ignoreCase: true);
    }

    [Theory]
    [InlineData(ClockFormat.Hour12, "en-US", "4:34 PM")]
    [InlineData(ClockFormat.Hour24, "en-US", "16:34")]
    [InlineData(ClockFormat.System, "en-US", "4:34 PM")]
    [InlineData(ClockFormat.System, "en-GB", "16:34")]
    [InlineData(ClockFormat.System, "de-DE", "16:34")]
    public void As_of_follows_the_clock_format(ClockFormat format, string culture, string clock)
    {
        using var _ = Fmt.PinClock(format, C(culture));
        var later = At.AddHours(1);
        Assert.Equal($"as of {clock}", Fmt.AsOf(At, later));
        Assert.Equal($"as of yesterday {clock}", Fmt.AsOf(At.AddDays(-1), later));
    }

    [Theory]
    [InlineData(ClockFormat.Hour12, "en-US", "4:34 PM")]
    [InlineData(ClockFormat.Hour24, "en-US", "16:34")]
    [InlineData(ClockFormat.System, "en-US", "4:34 PM")]
    [InlineData(ClockFormat.System, "en-GB", "16:34")]
    [InlineData(ClockFormat.System, "de-DE", "16:34")]
    public void Forecast_line_follows_the_clock_format(ClockFormat format, string culture, string clock)
    {
        using var _ = Fmt.PinClock(format, C(culture));
        Assert.Equal($"At this pace: full by {clock}", Display.Forecast(At, Now, FillMode.Used));
        Assert.Equal($"At this pace: empty by {clock}", Display.Forecast(At, Now, FillMode.Left));
    }

    [Fact]
    public void System_honours_a_custom_short_time_but_never_shows_seconds()
    {
        // A Windows user can set Region > Short time to anything, seconds included.
        var custom = (CultureInfo)C("en-US").Clone();
        custom.DateTimeFormat.ShortTimePattern = "HH:mm:ss";
        using var _ = Fmt.PinClock(ClockFormat.System, custom);
        Assert.Equal("16:34", Fmt.Clock(At));
    }

    [Theory]
    [InlineData("HH:mm", "HH:mm")]
    [InlineData("HH:mm:ss", "HH:mm")]
    [InlineData("h:mm:ss tt", "h:mm tt")]
    [InlineData("tt h:mm:ss", "tt h:mm")]
    [InlineData("H.mm.ss", "H.mm")]
    [InlineData("HH:mm:ss.fff", "HH:mm")]
    [InlineData("HH 'h' mm", "HH 'h' mm")]
    [InlineData("HH:mm 'Uhr's", "HH:mm 'Uhr'")]
    public void Seconds_come_out_of_the_system_pattern(string pattern, string expected) =>
        Assert.Equal(expected, Fmt.WithoutSeconds(pattern));

    [Theory]
    [InlineData(null, null, "en_GB.UTF-8", "en-GB")]
    [InlineData("de_DE.UTF-8", "en_US.UTF-8", "en_US.UTF-8", "de-DE")]
    [InlineData(null, "fr_FR@euro", "en_US.UTF-8", "fr-FR")]
    [InlineData("", "en_GB", "en_US", "en-GB")]
    [InlineData("C", "en_GB", null, null)]
    [InlineData(null, null, "POSIX", null)]
    [InlineData(null, null, "C.UTF-8", null)]
    [InlineData(null, null, "xx_QQ.UTF-8", null)]
    [InlineData(null, null, null, null)]
    public void Unix_time_locale_comes_from_the_environment(string? lcAll, string? lcTime, string? lang, string? expected) =>
        Assert.Equal(expected, Fmt.CultureFromLocale(lcAll, lcTime, lang)?.Name);

    [Fact]
    public void Clock_setting_defaults_to_system_and_round_trips_as_a_word()
    {
        Assert.Equal(ClockFormat.System, new Settings().ClockFormat);
        Assert.Equal(ClockFormat.System, Settings.Parse("{}").ClockFormat);
        var s = Settings.Parse("""{"ClockFormat":"Hour24"}""");
        Assert.Equal(ClockFormat.Hour24, s.ClockFormat);
        Assert.Contains("\"ClockFormat\": \"Hour24\"", s.ToJson());
        Assert.Equal(ClockFormat.Hour24, Settings.Parse(s.ToJson()).ClockFormat);
    }

    [Theory]
    [InlineData("\"Hour36\"")]
    [InlineData("7")]
    [InlineData("null")]
    [InlineData("{}")]
    public void Unknown_clock_values_fall_back_to_system_and_keep_other_settings(string value)
    {
        var s = Settings.Parse($$"""{"Fill":"Left","ClockFormat":{{value}},"View":"Orb"}""");
        Assert.Equal(ClockFormat.System, s.ClockFormat);
        Assert.Equal(FillMode.Left, s.Fill);
        Assert.Equal(ViewKind.Orb, s.View);
    }
}
