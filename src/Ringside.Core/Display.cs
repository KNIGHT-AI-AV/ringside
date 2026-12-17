using System;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Threading;

namespace Ringside;

public enum Level { Ok, Warn, Alert }

/// <summary>
/// Every number and phrase on screen goes through here, so "used" (filling up) and "left"
/// (a tank draining) read naturally everywhere: the meter, tooltips, the tray and alerts.
/// Thresholds are always stored as percent used.
/// </summary>
public static class Display
{
    /// <summary>The card's main line for a reading whose window has (or may have) reset since.</summary>
    public static string LapsedText(LimitWindow w) =>
        w.Kind == ResetKind.Exact ? $"{w.Label} reset since the last reading" : $"{w.Label} may have reset since the last reading";

    /// <summary>The value a gauge draws: used fills toward 100, left drains toward 0.</summary>
    public static double Shown(double used, FillMode fill) =>
        Math.Clamp(fill == FillMode.Used ? used : 100 - used, 0, 100);

    public static string Word(FillMode fill) => fill == FillMode.Used ? "used" : "left";

    public static string ShortLabel(LimitWindow window) => window.Label switch
    {
        "Weekly" => "7d", "Daily" => "1d",
        var label => label.Replace("-hour", "h").Replace("-day", "d").Replace("-min", "m")
    };

    public static Level LevelOf(double used, Settings s) =>
        used >= s.AlertAt ? Level.Alert : used >= s.WarnAt ? Level.Warn : Level.Ok;

    /// <summary>"42" for 42 % used, or "58" for the same limit shown as left.</summary>
    public static string Number(double used, FillMode fill) => Fmt.Pct(Shown(used, fill));

    /// <summary>"42% used" or "58% left".</summary>
    public static string Amount(double used, FillMode fill) => $"{Number(used, fill)}% {Word(fill)}";

    /// <summary>A threshold in the words of the current mode: "75% used" or "25% left".</summary>
    public static string Threshold(double usedAt, FillMode fill) => Amount(usedAt, fill);

    /// <summary>One line for a tooltip: "5-hour: 58% left, resets in 2h 14m".</summary>
    public static string Line(LimitWindow w, DateTimeOffset now, Settings s)
    {
        string reset = Fmt.Reset(w, now, s.Resets);
        if (w.Lapsed) return $"{w.Label}: {reset}";
        return $"{w.Label}: {Amount(w.Percent, s.Fill)}{(reset.Length > 0 ? ", " + reset : "")}";
    }

    /// <summary>The forecast line under a meter, or empty when there is nothing to warn about.</summary>
    public static string Forecast(DateTimeOffset? runsOut, DateTimeOffset now, FillMode fill)
    {
        if (runsOut is not { } t) return "";
        string when = t - now < TimeSpan.FromMinutes(1) ? "any minute" : "by " + Fmt.Clock(t);
        return fill == FillMode.Used ? $"At this pace: full {when}" : $"At this pace: empty {when}";
    }
}

public static class Fmt
{
    public static string Pct(double p) =>
        Math.Round(Math.Clamp(p, 0, 999)).ToString("0", CultureInfo.InvariantCulture);

    public static string Span(TimeSpan d)
    {
        if (d.TotalMinutes < 1) return "<1m";
        if (d.TotalHours < 1) return $"{(int)d.TotalMinutes}m";
        if (d.TotalHours < 24) return $"{(int)d.TotalHours}h {d.Minutes}m";
        return $"{(int)d.TotalDays}d {d.Hours}h";
    }

    /// <summary>12- or 24-hour clock times. The app keeps this in step with <see cref="Settings.ClockFormat"/>.</summary>
    public static ClockFormat ClockFormat { get; set; } = ClockFormat.System;

    // A per-test (per async flow) override, so tests can pin a format and culture without racing each other.
    static readonly AsyncLocal<(ClockFormat Format, CultureInfo Culture)?> Pinned = new();

    /// <summary>Formats clock times with this format and culture until disposed. For tests and previews.</summary>
    public static IDisposable PinClock(ClockFormat format, CultureInfo culture)
    {
        var before = Pinned.Value;
        Pinned.Value = (format, culture);
        return new Restore(() => Pinned.Value = before);
    }

    sealed class Restore(Action undo) : IDisposable { public void Dispose() => undo(); }

    static ClockFormat CurrentFormat => Pinned.Value?.Format ?? ClockFormat;

    /// <summary>The culture for times and day names: the pinned one, else the system's.</summary>
    static CultureInfo TimeCulture => Pinned.Value?.Culture ?? SystemTimeCulture();

    static readonly Lazy<CultureInfo?> UnixLocale = new(() => CultureFromLocale(
        Environment.GetEnvironmentVariable("LC_ALL"), Environment.GetEnvironmentVariable("LC_TIME"), Environment.GetEnvironmentVariable("LANG")));

    /// <summary>
    /// Windows: the current culture, which carries the user's own Region "Short time" choice.
    /// macOS and Linux: the time locale from LC_ALL, LC_TIME or LANG, else the current culture.
    /// </summary>
    static CultureInfo SystemTimeCulture() =>
        OperatingSystem.IsWindows() ? CultureInfo.CurrentCulture : UnixLocale.Value ?? CultureInfo.CurrentCulture;

    /// <summary>"en_GB.UTF-8" becomes en-GB. The first variable that is set wins, as in POSIX; C and POSIX mean no preference.</summary>
    internal static CultureInfo? CultureFromLocale(string? lcAll, string? lcTime, string? lang)
    {
        string? raw = new[] { lcAll, lcTime, lang }.FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
        if (raw is null) return null;
        string name = raw.Trim();
        int cut = name.IndexOfAny(new[] { '.', '@' });
        if (cut >= 0) name = name[..cut];
        if (name.Length == 0 || name is "C" or "POSIX") return null;
        try { return CultureInfo.GetCultureInfo(name.Replace('_', '-'), predefinedOnly: true); }
        catch (CultureNotFoundException) { return null; }
    }

    /// <summary>The .NET pattern for a clock time: "h:mm tt", "HH:mm", or the culture's short time without seconds.</summary>
    internal static string ClockPattern(ClockFormat format, CultureInfo culture) => format switch
    {
        ClockFormat.Hour12 => "h:mm tt",
        ClockFormat.Hour24 => "HH:mm",
        _ => WithoutSeconds(culture.DateTimeFormat.ShortTimePattern) is { Length: > 0 } p ? p : "h:mm tt",
    };

    /// <summary>Drops seconds (and any fraction) from a time pattern, with the separator before them: "HH:mm:ss" to "HH:mm".</summary>
    internal static string WithoutSeconds(string pattern)
    {
        var sb = new StringBuilder(pattern.Length);
        char quote = '\0';
        for (int i = 0; i < pattern.Length; i++)
        {
            char c = pattern[i];
            if (quote != '\0')
            {
                sb.Append(c);
                if (c == quote) quote = '\0';
                continue;
            }
            if (c is '\'' or '"') { quote = c; sb.Append(c); continue; }
            if (c == '\\' && i + 1 < pattern.Length) { sb.Append(c).Append(pattern[++i]); continue; }
            if (c is 's' or 'f' or 'F')
            {
                while (sb.Length > 0 && sb[^1] is ':' or '.' or ',' or ' ') sb.Length--;
                while (i + 1 < pattern.Length && pattern[i + 1] is 's' or 'f' or 'F' or '.' or ',') i++;
                continue;
            }
            sb.Append(c);
        }
        return sb.ToString().Trim();
    }

    public static string Clock(DateTimeOffset t) => Clock(t, CurrentFormat, TimeCulture);

    internal static string Clock(DateTimeOffset t, ClockFormat format, CultureInfo culture)
    {
        // A 12-hour clock needs AM and PM even where the culture has none to offer.
        if (format == ClockFormat.Hour12 && (culture.DateTimeFormat.AMDesignator.Length == 0 || culture.DateTimeFormat.PMDesignator.Length == 0))
        {
            var c = (CultureInfo)culture.Clone();
            c.DateTimeFormat.AMDesignator = CultureInfo.InvariantCulture.DateTimeFormat.AMDesignator;
            c.DateTimeFormat.PMDesignator = CultureInfo.InvariantCulture.DateTimeFormat.PMDesignator;
            culture = c;
        }
        return t.ToLocalTime().ToString(ClockPattern(format, culture), culture).Trim();
    }

    static string Day(DateTimeOffset t) => t.ToLocalTime().ToString("ddd", TimeCulture);

    public static string Reset(LimitWindow w, DateTimeOffset now, ResetStyle style = ResetStyle.Countdown)
    {
        if (w.Lapsed) return w.Kind == ResetKind.Exact ? "reset since last update" : "may have reset since last update";
        if (w.ResetsAt is not { } r) return "";
        var d = r - now;
        if (d <= TimeSpan.Zero) return "resetting now";
        bool far = d.TotalHours >= 24;
        // Both forms every time: the chosen one leads, the other follows in brackets,
        // so "resets in 2h 14m (4:30 PM)" or "resets at 4:30 PM (in 2h 14m)".
        return w.Kind switch
        {
            ResetKind.UpperBound => $"resets by {Clock(r)} (within {Span(d)})",
            ResetKind.Estimate when style == ResetStyle.Clock => $"resets ~{Clock(r)} (in ~{Span(d)})",
            ResetKind.Estimate => $"resets in ~{Span(d)} (~{Clock(r)})",
            _ when far => $"resets {Day(r)} {Clock(r)} (in {Span(d)})",
            _ when style == ResetStyle.Clock => $"resets at {Clock(r)} (in {Span(d)})",
            _ => $"resets in {Span(d)} ({Clock(r)})",
        };
    }

    /// <summary>When an old reading was taken: "as of 3:12 PM", "as of yesterday 9:09 PM" or "as of Tue 9:09 PM".</summary>
    public static string AsOf(DateTimeOffset t, DateTimeOffset now)
    {
        var day = t.ToLocalTime().Date;
        var today = now.ToLocalTime().Date;
        if (day == today) return "as of " + Clock(t);
        if (day == today.AddDays(-1)) return "as of yesterday " + Clock(t);
        if (today - day < TimeSpan.FromDays(7)) return $"as of {Day(t)} {Clock(t)}";
        return "as of " + t.ToLocalTime().ToString("MMM d", TimeCulture);
    }

    public static string Age(DateTimeOffset t, DateTimeOffset now)
    {
        var d = now - t;
        if (d.TotalMinutes < 1) return "just now";
        if (d.TotalMinutes < 60) return $"{(int)d.TotalMinutes}m ago";
        if (d.TotalHours < 48) return $"{(int)d.TotalHours}h ago";
        return t.ToLocalTime().ToString("MMM d", TimeCulture);
    }

    public static string Capitalize(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];
}
