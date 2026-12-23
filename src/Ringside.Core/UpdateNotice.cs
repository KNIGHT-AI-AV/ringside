using System;

namespace Ringside;

/// <summary>
/// When the notice about a new version may appear. It comes back until the update is in: a day after
/// one nobody answered, three days after Later. Settings and the tray keep a quiet mark meanwhile.
/// </summary>
public static class UpdateNotice
{
    internal static readonly TimeSpan Unanswered = TimeSpan.FromDays(1);
    internal static readonly TimeSpan Later = TimeSpan.FromDays(3);

    /// <summary>
    /// Names the version a notice is about. Microsoft Store says only that something newer than the
    /// running version is ready, so that notice is about "newer than this one".
    /// </summary>
    internal static string Key(string? version, string current) => version ?? ">" + current;

    internal static bool Due(Settings s, string key, DateTimeOffset now) =>
        s.LastUpdateNoticeVersion != key || s.NextUpdateNotice is not { } next || now >= next ||
        next - now > Later; // the clock was set back

    internal static void Shown(Settings s, string key, DateTimeOffset now) => Set(s, key, now + Unanswered);

    internal static void Postponed(Settings s, string key, DateTimeOffset now) => Set(s, key, now + Later);

    static void Set(Settings s, string key, DateTimeOffset next)
    {
        s.LastUpdateNoticeVersion = key;
        s.NextUpdateNotice = next;
    }
}
