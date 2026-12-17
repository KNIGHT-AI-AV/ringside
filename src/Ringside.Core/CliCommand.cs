using System;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace Ringside;

/// <summary>
/// Opt-in: puts the `ringside` command on the user's PATH, and takes it off again.
/// Windows adds the app's own cli folder (which holds only ringside.exe) to the user PATH.
/// macOS and Linux write a small marked script to ~/.local/bin/ringside.
/// </summary>
public static class CliCommand
{
    public const string ScriptMarker = "# ringside command (written by the Ringside app; removed when you turn it off)";

    /// <summary>The cli folder inside the installed app (Windows).</summary>
    public static string WindowsDir => Path.Combine(AppContext.BaseDirectory, "cli");

    public static string UnixScript(string home) => Path.Combine(home, ".local", "bin", "ringside");

    public static bool Available =>
        OperatingSystem.IsWindows() ? File.Exists(Path.Combine(WindowsDir, "ringside.exe")) : true;

    // ---- pure helpers (tested) ------------------------------------------------------------------

    static string Norm(string p) => p.Trim().Trim('"').TrimEnd('\\', '/');

    public static bool PathContains(string? path, string dir) =>
        (path ?? "").Split(';').Any(p => string.Equals(Norm(p), Norm(dir), StringComparison.OrdinalIgnoreCase));

    public static string PathWith(string? path, string dir)
    {
        if (PathContains(path, dir)) return path ?? "";
        string current = (path ?? "").TrimEnd(';');
        return current.Length == 0 ? dir : current + ";" + dir;
    }

    public static string PathWithout(string? path, string dir) =>
        string.Join(";", (path ?? "").Split(';').Where(p => p.Length > 0 && !string.Equals(Norm(p), Norm(dir), StringComparison.OrdinalIgnoreCase)));

    public static string ScriptFor(string executable) =>
        "#!/bin/sh\n" + ScriptMarker + "\nexec '" + executable.Replace("'", "'\"'\"'") + "' --cli \"$@\"\n";

    public static bool IsOurScript(string path)
    {
        try { return File.Exists(path) && File.ReadAllText(path).Contains(ScriptMarker, StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    // ---- the computer ---------------------------------------------------------------------------

    public static bool IsEnabled(string? home = null)
    {
        if (Paths.FixturesOnly) return false;
        if (OperatingSystem.IsWindows()) return PathContains(ReadUserPath(), WindowsDir);
        return IsOurScript(UnixScript(home ?? Paths.Home));
    }

    /// <param name="executable">macOS/Linux: the app to run (on Linux the AppImage file itself).</param>
    public static bool Enable(string? executable, string? home = null)
    {
        if (Paths.FixturesOnly) return false;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                if (!Available) return false;
                WriteUserPath(PathWith(ReadUserPath(), WindowsDir));
                return true;
            }
            if (string.IsNullOrEmpty(executable)) return false;
            string script = UnixScript(home ?? Paths.Home);
            // Never overwrite someone else's ringside.
            if (File.Exists(script) && !IsOurScript(script)) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(script)!);
            File.WriteAllText(script, ScriptFor(executable));
            File.SetUnixFileMode(script, UnixFileMode.UserRead | UnixFileMode.UserWrite | UnixFileMode.UserExecute |
                UnixFileMode.GroupRead | UnixFileMode.GroupExecute | UnixFileMode.OtherRead | UnixFileMode.OtherExecute);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static void Disable(string? home = null)
    {
        if (Paths.FixturesOnly) return;
        try
        {
            if (OperatingSystem.IsWindows())
            {
                var path = ReadUserPath();
                if (PathContains(path, WindowsDir)) WriteUserPath(PathWithout(path, WindowsDir));
                return;
            }
            string script = UnixScript(home ?? Paths.Home);
            if (IsOurScript(script)) File.Delete(script);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>macOS/Linux: keep an existing script pointing at where the app is now (an AppImage can move).</summary>
    public static void Refresh(string? executable, string? home = null)
    {
        if (OperatingSystem.IsWindows() || string.IsNullOrEmpty(executable)) return;
        string script = UnixScript(home ?? Paths.Home);
        try
        {
            if (IsOurScript(script) && File.ReadAllText(script) != ScriptFor(executable)) Enable(executable, home);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // ---- Windows user PATH ----------------------------------------------------------------------

    static string? ReadUserPath()
    {
        if (!OperatingSystem.IsWindows()) return null;
        using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey("Environment");
        // Keep %VARIABLES% as written.
        return key?.GetValue("Path", null, Microsoft.Win32.RegistryValueOptions.DoNotExpandEnvironmentNames) as string;
    }

    static void WriteUserPath(string value)
    {
        if (!OperatingSystem.IsWindows()) return;
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey("Environment");
        var kind = key.GetValueNames().Contains("Path", StringComparer.OrdinalIgnoreCase)
            ? key.GetValueKind("Path") : Microsoft.Win32.RegistryValueKind.ExpandString;
        if (value.Length == 0) key.DeleteValue("Path", throwOnMissingValue: false);
        else key.SetValue("Path", value, kind == Microsoft.Win32.RegistryValueKind.String ? kind : Microsoft.Win32.RegistryValueKind.ExpandString);
        // Tell Explorer, so terminals opened from now on see the change.
        SendMessageTimeout((IntPtr)0xffff, 0x001A, IntPtr.Zero, "Environment", 0x0002, 5000, out _);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern IntPtr SendMessageTimeout(IntPtr hWnd, uint msg, IntPtr wParam, string lParam, uint flags, uint timeout, out IntPtr result);
}
