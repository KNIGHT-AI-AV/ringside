using System;

namespace Ringside;

/// <summary>Version arithmetic for updates, kept apart from the network so it can be tested.</summary>
public static class AppVersion
{
    internal static string? NewerRelease(string? candidate, string current) =>
        Version.TryParse(candidate?.TrimStart('v', 'V'), out var next) &&
        Version.TryParse(current, out var live) && next > live ? next.ToString() : null;

    internal static bool MarkUpdateNoticed(Settings settings, string version)
    {
        if (!Version.TryParse(version, out var next) ||
            (Version.TryParse(settings.LastUpdateNoticeVersion, out var seen) && next <= seen))
            return false;
        settings.LastUpdateNoticeVersion = next.ToString();
        return true;
    }

    /// <summary>
    /// True on the first run after Ringside updated itself. A copy with settings but no recorded
    /// version came from 2.0.2 or earlier, before Ringside remembered which version last ran.
    /// </summary>
    public static bool JustUpdated(string? lastRun, string current, bool hadSettings)
    {
        if (!Version.TryParse(current, out var now)) return false; // a dev build
        if (lastRun is null) return hadSettings;
        return Version.TryParse(lastRun, out var last) && now > last;
    }

    /// <summary>The version a GitHub release page link names, such as 2.0.3 for .../releases/tag/v2.0.3.</summary>
    public static string? FromReleaseUrl(Uri? url) => VersionFromTag(TagFromReleaseUrl(url));

    // GitHub asset URLs are case-sensitive. Keep the exact tag for the link and
    // parse a separate version for comparison and display.
    internal static string? VersionFromTag(string? tag)
    {
        if (string.IsNullOrEmpty(tag)) return null;
        string number = tag[0] is 'v' or 'V' ? tag[1..] : tag;
        foreach (char c in number)
            if (c != '.' && !char.IsAsciiDigit(c)) return null;
        return Version.TryParse(number, out var version) ? version.ToString() : null;
    }

    internal static string? TagFromReleaseUrl(Uri? url)
    {
        if (url is null) return null;
        string path = url.IsAbsoluteUri ? url.AbsolutePath : url.OriginalString;
        int at = path.LastIndexOf("/tag/", StringComparison.Ordinal);
        if (at < 0) return null;
        string tag = Uri.UnescapeDataString(path[(at + 5)..].TrimEnd('/'));
        return VersionFromTag(tag) is null ? null : tag;
    }
}
