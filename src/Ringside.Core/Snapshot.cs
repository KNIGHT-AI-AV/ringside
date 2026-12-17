using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Ringside;

public enum ResetKind { None, Exact, Estimate, UpperBound }

public enum ReadingSource { Unknown, CodexLog, ClaudeDesktop, ClaudeCode }
public enum ObservationBasis { Unknown, ProviderRecord, LocalObservation }
public enum WindowState { Fresh, Stale, ResetElapsed, Unavailable }

/// <summary>Why a provider has no usable reading, as far as Ringside can tell from this computer.</summary>
public enum SourceGap { None, NoLocalSource, DesktopLogUnreadable, ClaudeCodeFeedUnreadable, ProviderReadFailed }

public sealed record Observation(DateTimeOffset? At, TimeSpan MaxAge, ReadingSource Source, ObservationBasis Basis);
public sealed record LimitWindow(string Label, double Percent, DateTimeOffset? ResetsAt, ResetKind Kind, bool Lapsed)
{
    public Observation? Observed { get; init; }
}

public static class Freshness
{
    public static readonly TimeSpan MaximumAge = TimeSpan.FromHours(1);

    public static WindowState Evaluate(LimitWindow window, Observation observation, DateTimeOffset now)
    {
        if (observation.At is not { } at || at == default || at > now ||
            !double.IsFinite(window.Percent) || window.Percent is < 0 or > 100)
            return WindowState.Unavailable;
        if (now - at >= observation.MaxAge || now - at >= MaximumAge)
            return WindowState.Stale;
        return window.Lapsed || window.ResetsAt <= now ? WindowState.ResetElapsed : WindowState.Fresh;
    }

    public static string StateText(WindowState state) => state switch
    {
        WindowState.Stale => "Stale reading",
        WindowState.ResetElapsed => "Reset needs a new reading",
        WindowState.Unavailable => "Reading unavailable",
        _ => "Ready"
    };
}

public sealed record Snapshot(
    string Provider,
    string? Plan,
    IReadOnlyList<LimitWindow> Windows,
    DateTimeOffset? AsOf,
    TimeSpan? StaleAfter,
    string? Note,
    string Source)
{
    public ReadingSource Origin { get; init; }
    public ObservationBasis TimeBasis { get; init; }
    public SourceGap Gap { get; init; }

    public Observation Observe(LimitWindow window) =>
        window.Observed ?? new(AsOf, StaleAfter ?? Freshness.MaximumAge, Origin, TimeBasis);

    public WindowState State(LimitWindow window, DateTimeOffset now) => Freshness.Evaluate(window, Observe(window), now);

    // The window closest to blocking you is the one worth a glance.
    public LimitWindow? Primary => Windows.OrderByDescending(w => w.Percent).FirstOrDefault();

    /// <summary>The window the big gauge shows: the tightest one, or the one the user pinned.</summary>
    public LimitWindow? Pick(FocusWindow focus) => focus switch
    {
        FocusWindow.FiveHour => Windows.FirstOrDefault(w => w.Label == "5-hour") ?? Primary,
        FocusWindow.Weekly => Windows.FirstOrDefault(w => w.Label == "Weekly") ?? Primary,
        _ => Primary,
    };

    public LimitWindow? PickUsable(FocusWindow focus, DateTimeOffset now)
    {
        var selected = Pick(focus);
        if (selected is not null && State(selected, now) == WindowState.Fresh) return selected;
        return Windows.Where(w => State(w, now) == WindowState.Fresh).MaxBy(w => w.Percent);
    }

    public bool IsStale(DateTimeOffset now) => Windows.Any(w => State(w, now) == WindowState.Stale)
        && Windows.All(w => State(w, now) != WindowState.Fresh);

    public static Snapshot Empty(string provider, string note, string source) =>
        new(provider, null, Array.Empty<LimitWindow>(), null, null, note, source);
}

static class SharedFile
{
    // The apps that write these files keep writing them; never lock them.
    public static FileStream Open(string path) =>
        new(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16);
}

public static class Paths
{
    /// <summary>Where Ringside keeps its settings, log and the Claude Code feed, per platform.</summary>
    public static string Data
    {
        get
        {
            if (Environment.GetEnvironmentVariable("RINGSIDE_DATA") is { Length: > 0 } custom) return custom;
            if (OperatingSystem.IsWindows())
                return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Ringside");
            if (OperatingSystem.IsMacOS())
                return Path.Combine(Home, "Library", "Application Support", "Ringside");
            return Path.Combine(XdgConfig, "Ringside");
        }
    }

    public static string StatusLineFeed => Path.Combine(Data, "claude-statusline.json");

    /// <summary>
    /// The private AppData\Roaming of each Claude desktop app installed from the Microsoft Store.
    /// The app and everything it starts (Claude Code in its Code tab, and whatever that runs) write
    /// new folders there instead of to the real AppData, and from then on see that copy in place of
    /// the real folder of the same name.
    /// </summary>
    public static List<string> ClaudeStoreRoaming(string? packages = null)
    {
        if (packages is null)
        {
            if (FixturesOnly || !OperatingSystem.IsWindows()) return new List<string>();
            packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        }
        try
        {
            return Directory.Exists(packages)
                ? Directory.EnumerateDirectories(packages, "*Claude*").Select(d => Path.Combine(d, "LocalCache", "Roaming")).ToList()
                : new List<string>();
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return new List<string>();
        }
    }

    /// <summary>
    /// A test run with its own data folder (RINGSIDE_DATA). It may read everything but must
    /// change nothing outside that folder: no Claude Code link, no login item.
    /// </summary>
    public static bool Sandboxed => Environment.GetEnvironmentVariable("RINGSIDE_DATA") is { Length: > 0 };

    // Explicit offline acceptance mode. RINGSIDE_DATA alone retains its usual discovery behavior.
    public static bool FixturesOnly => Environment.GetEnvironmentVariable("RINGSIDE_FIXTURES_ONLY") == "1"
        && Sandboxed && Path.IsPathFullyQualified(Data);

    public static string Home => Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

    public static string XdgConfig =>
        Environment.GetEnvironmentVariable("XDG_CONFIG_HOME") is { Length: > 0 } x ? x : Path.Combine(Home, ".config");

    /// <summary>What to call this computer in sentences: "this PC" or "this Mac".</summary>
    public static string ThisComputer =>
        OperatingSystem.IsWindows() ? "this PC" : OperatingSystem.IsMacOS() ? "this Mac" : "this computer";
}
