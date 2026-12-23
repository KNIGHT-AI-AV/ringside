using System;
using System.IO;
using System.Runtime.InteropServices;
using Velopack;
using Velopack.Sources;

namespace Ringside.Platform;

/// <summary>What to say about this copy when someone asks for help, and where to send it.</summary>
internal static class AppInfo
{
    // Must stay equal to the choices in .github/ISSUE_TEMPLATE/bug_report.yml; a test holds them together.
    internal const string Store = "Microsoft Store", Installer = "Windows installer", Portable = "Windows portable ZIP",
        Mac = "macOS ZIP", AppImage = "Linux AppImage", Source = "Built from source";

    internal const string SupportEmail = "Build@knightaiav.com";
    internal const string PrivacyUrl = Updates.RepoUrl + "#privacy";
    internal const string NoticesUrl = Updates.RepoUrl + "/blob/main/THIRD-PARTY-NOTICES.txt";

    static readonly Lazy<string> Kind = new(() =>
    {
        if (StorePackage.IsPackaged) return Store;
        if (Os.IsMac) return Os.MacBundle is null ? Source : Mac;
        if (Os.IsLinux) return Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } ? AppImage : Source;
        try
        {
            var manager = new UpdateManager(new GithubSource(Updates.RepoUrl, null, false));
            return !manager.IsInstalled ? Source : manager.IsPortable ? Portable : Installer;
        }
        catch (Exception) { return Source; }
    });

    /// <summary>How this copy was installed.</summary>
    internal static string Install => Kind.Value;

    internal static string System => SystemName(Os.IsWindows, Os.IsMac, Environment.OSVersion.Version,
        RuntimeInformation.OSDescription, RuntimeInformation.OSArchitecture);

    internal static string SystemName(bool windows, bool mac, Version version, string description, Architecture cpu)
    {
        string name = windows ? $"Windows {(version.Build >= 22000 ? "11" : "10")} (build {version.Build})"
            : mac ? $"macOS {version.Major}.{Math.Max(0, version.Minor)}" : description.Trim();
        return $"{name}, {cpu.ToString().ToLowerInvariant()}";
    }

    /// <summary>One line for a report. It names no person, account, folder or usage number.</summary>
    internal static string Summary(string version, string install, string system) => $"Ringside {version}, {install}, {system}";

    /// <summary>The bug form with the setup already filled in.</summary>
    internal static string BugUrl(string version, string install, string system) =>
        Updates.RepoUrl + "/issues/new?template=bug_report.yml&version=" + Uri.EscapeDataString(version) +
        "&install=" + Uri.EscapeDataString(install) + "&system=" + Uri.EscapeDataString(system);

    internal const string IdeaUrl = Updates.RepoUrl + "/issues/new?template=idea.yml";

    internal static string MailUrl(string summary) =>
        $"mailto:{SupportEmail}?subject={Uri.EscapeDataString("Ringside help")}&body=" +
        Uri.EscapeDataString("What happened:\r\n\r\n\r\nWhat I expected:\r\n\r\n\r\nMy setup: " + summary);

    internal static string Changelog() => Embedded("Ringside.CHANGELOG.md");

    static string Embedded(string name)
    {
        using var stream = typeof(AppInfo).Assembly.GetManifestResourceStream(name);
        if (stream is null) return "";
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    internal sealed record Part(string Name, string License, string Owner);

    /// <summary>The open-source parts inside the download; their full texts are in THIRD-PARTY-NOTICES.txt.</summary>
    internal static readonly Part[] Parts =
    [
        new("Avalonia", "MIT", "AvaloniaUI OÜ and the Avalonia project"),
        new("Skia and SkiaSharp", "BSD and MIT", "Google, Xamarin and Microsoft"),
        new("HarfBuzz and HarfBuzzSharp", "Old MIT and MIT", "The HarfBuzz authors, Xamarin and Microsoft"),
        new("ANGLE", "BSD", "The ANGLE project authors"),
        new("Velopack", "MIT", "Caelan Sayler and Velopack Ltd"),
        new(".NET", "MIT", ".NET Foundation and contributors"),
        new("MicroCom", "MIT", "Nikita Tsukanov"),
        new("Tmds.DBus", "MIT", "Tom Deseyn, Alp Toker and contributors"),
        new("Inter", "SIL Open Font License 1.1", "The Inter project authors"),
        new("Space Grotesk", "SIL Open Font License 1.1", "The Space Grotesk project authors"),
    ];
}
