using System;
using System.IO;
using System.Runtime.InteropServices;

namespace Ringside.Platform;

internal static class StorePackage
{
    const int ErrorInsufficientBuffer = 122;
    internal const string AppAlias = "RingsideStore.exe";
    internal const string StatusLineAlias = "ringside-statusline-store.exe";
    internal const string UpdateDescription = "Updates come from Microsoft Store.";
    internal const string ProductPage = "ms-windows-store://pdp/?ProductId=9P74QBDSM13V";
    internal const string StartupSettings = "ms-settings:startupapps";

    internal static bool IsPackaged { get; } = OperatingSystem.IsWindows() && HasPackageIdentity();

    internal static string? InstalledAlias(string name)
    {
        if (Paths.FixturesOnly) return null;
        var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Microsoft", "WindowsApps", name);
        return File.Exists(path) ? path : null;
    }

    /// <summary>Where Windows really keeps this edition's settings folder, for programs that aren't Ringside.</summary>
    internal static string? RealDataFolder()
    {
        if (!IsPackaged || Paths.Sandboxed) return null;
        uint length = 0;
        if (GetCurrentPackageFamilyName(ref length, null) != ErrorInsufficientBuffer) return null;
        var family = new char[length];
        if (GetCurrentPackageFamilyName(ref length, family) != 0) return null;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "Packages", new string(family, 0, (int)length - 1), "LocalCache", "Roaming", Path.GetFileName(Paths.Data));
    }

    static bool HasPackageIdentity()
    {
        uint length = 0;
        return GetCurrentPackageFullName(ref length, IntPtr.Zero) == ErrorInsufficientBuffer;
    }

    [DllImport("kernel32.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    static extern int GetCurrentPackageFamilyName(ref uint length, char[]? family);

    [DllImport("kernel32.dll", ExactSpelling = true)]
    static extern int GetCurrentPackageFullName(ref uint length, IntPtr fullName);
}
