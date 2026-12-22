using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Ringside.Platform;

internal static class StorePackage
{
    const int ErrorInsufficientBuffer = 122;
    internal const string AppAlias = "RingsideStore.exe";
    internal const string StatusLineAlias = "ringside-statusline-store.exe";
    internal const string UpdateDescription = "Microsoft Store manages updates for this installation.";
    internal const string StartupSettings = "ms-settings:startupapps";

    internal static bool IsPackaged { get; } = OperatingSystem.IsWindows() && HasPackageIdentity();

    internal static string? InstalledAlias(string name)
    {
        if (Paths.FixturesOnly) return null;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", name);
        return File.Exists(path) ? path : null;
    }

    static bool HasPackageIdentity()
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, IntPtr.Zero) == ErrorInsufficientBuffer;
    }

    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern int GetCurrentPackageFullName(ref uint length, IntPtr fullName);
}
