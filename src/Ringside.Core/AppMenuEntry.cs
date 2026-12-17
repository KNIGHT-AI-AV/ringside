using System;
using System.IO;
using System.Linq;
using System.Text;

namespace Ringside;

/// <summary>
/// Opt-in, Linux AppImage only: puts Ringside in the desktop's app menu, and takes it out again.
/// Writes a marked ringside.desktop under $XDG_DATA_HOME/applications (default ~/.local/share)
/// and a marked ringside.png under icons/hicolor/256x256/apps. Never overwrites or deletes a
/// file without the marker. Every file method takes the data folder, so tests run anywhere.
/// </summary>
public static class AppMenuEntry
{
    public const string Marker = "# ringside app menu entry (written by the Ringside app; removed when you turn it off)";
    /// <summary>Kept inside the icon as a PNG text chunk, so Ringside can tell its own icon apart.</summary>
    public const string IconMarker = "ringside app menu icon (written by the Ringside app)";

    public const string Comment = "Claude Code and Codex usage limits at a glance";

    // ---- where things go ------------------------------------------------------------------------

    /// <summary>The AppImage this copy runs from, or null when the entry does not apply (not Linux, not an AppImage).</summary>
    public static string? CurrentAppImage =>
        Paths.Sandboxed ? null : AppImageFrom(OperatingSystem.IsLinux(), Environment.GetEnvironmentVariable("APPIMAGE"));

    public static string? AppImageFrom(bool linux, string? appImageVariable) =>
        linux && appImageVariable is { Length: > 0 } image && image.StartsWith('/') ? image : null;

    /// <summary>$XDG_DATA_HOME when it is an absolute path (the spec says to ignore anything else), else ~/.local/share.</summary>
    public static string DataHomeFrom(string? xdgDataHome, string home) =>
        xdgDataHome is { Length: > 0 } x && Path.IsPathRooted(x) ? x : Path.Combine(home, ".local", "share");

    public static string DefaultDataHome => DataHomeFrom(Environment.GetEnvironmentVariable("XDG_DATA_HOME"), Paths.Home);

    public static string DesktopFile(string dataHome) => Path.Combine(dataHome, "applications", "ringside.desktop");

    public static string IconFile(string dataHome) => Path.Combine(dataHome, "icons", "hicolor", "256x256", "apps", "ringside.png");

    // ---- pure helpers (tested) ------------------------------------------------------------------

    /// <summary>
    /// One Exec argument per the Desktop Entry spec: in double quotes, with " ` $ \ escaped by a
    /// backslash, then the string-value rule doubles every backslash again, and % becomes %%.
    /// Null for a path no desktop file can hold (control characters).
    /// </summary>
    public static string? ExecArgument(string path)
    {
        if (path.Any(char.IsControl)) return null;
        var quoted = new StringBuilder("\"");
        foreach (char c in path)
        {
            if (c is '"' or '`' or '$' or '\\') quoted.Append('\\');
            quoted.Append(c);
        }
        quoted.Append('"');
        return quoted.ToString().Replace("\\", "\\\\").Replace("%", "%%");
    }

    /// <summary>A plain string value (TryExec, Icon): only backslashes need escaping.</summary>
    static string StringValue(string s) => s.Replace("\\", "\\\\");

    /// <summary>The ringside.desktop text, or null when the path cannot be written into one.</summary>
    public static string? DesktopEntryFor(string appImage, string? iconPath)
    {
        if (ExecArgument(appImage) is not { } exec) return null;
        if (iconPath is not null && iconPath.Any(char.IsControl)) iconPath = null;
        var b = new StringBuilder();
        b.Append("[Desktop Entry]\n");
        b.Append(Marker).Append('\n');
        b.Append("Type=Application\n");
        b.Append("Name=Ringside\n");
        b.Append("Comment=").Append(Comment).Append('\n');
        b.Append("Exec=").Append(exec).Append('\n');
        // Hides the entry instead of leaving a broken one if the AppImage is deleted.
        b.Append("TryExec=").Append(StringValue(appImage)).Append('\n');
        if (iconPath is not null) b.Append("Icon=").Append(StringValue(iconPath)).Append('\n');
        b.Append("Terminal=false\n");
        b.Append("Categories=Utility;\n");
        // Matches the X11 WM_CLASS Ringside sets, so docks group the window under this entry.
        b.Append("StartupWMClass=Ringside\n");
        return b.ToString();
    }

    public static bool IsOurDesktopFile(string path)
    {
        try { return File.Exists(path) && File.ReadAllText(path).Contains(Marker, StringComparison.Ordinal); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    public static bool IsOurIcon(string path)
    {
        try { return File.Exists(path) && Contains(File.ReadAllBytes(path), Encoding.ASCII.GetBytes(IconMarker)); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    static bool Contains(byte[] haystack, byte[] needle) =>
        haystack.AsSpan().IndexOf(needle) >= 0;

    static readonly byte[] PngSignature = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

    /// <summary>
    /// The PNG with a tEXt chunk (Comment = <see cref="IconMarker"/>) right after IHDR. Null if the
    /// bytes are not a PNG. Image viewers ignore text chunks, so the picture is unchanged.
    /// </summary>
    public static byte[]? MarkIcon(byte[] png)
    {
        if (png.Length < 33 || !png.AsSpan(0, 8).SequenceEqual(PngSignature)) return null;
        if (Encoding.ASCII.GetString(png, 12, 4) != "IHDR") return null;
        int ihdrLength = ReadInt(png, 8);
        int afterIhdr = 8 + 12 + ihdrLength;
        if (ihdrLength < 0 || afterIhdr > png.Length) return null;

        byte[] data = Encoding.ASCII.GetBytes("Comment\0" + IconMarker);
        byte[] typeAndData = new byte[4 + data.Length];
        Encoding.ASCII.GetBytes("tEXt").CopyTo(typeAndData, 0);
        data.CopyTo(typeAndData, 4);

        using var o = new MemoryStream(png.Length + typeAndData.Length + 8);
        o.Write(png, 0, afterIhdr);
        WriteInt(o, data.Length);
        o.Write(typeAndData);
        WriteInt(o, (int)Crc32(typeAndData));
        o.Write(png, afterIhdr, png.Length - afterIhdr);
        return o.ToArray();
    }

    static int ReadInt(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];

    static void WriteInt(Stream s, int v)
    {
        s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v);
    }

    internal static uint Crc32(ReadOnlySpan<byte> bytes)
    {
        uint crc = 0xFFFFFFFF;
        foreach (byte x in bytes)
        {
            crc ^= x;
            for (int k = 0; k < 8; k++) crc = (crc & 1) != 0 ? (crc >> 1) ^ 0xEDB88320 : crc >> 1;
        }
        return ~crc;
    }

    // ---- the computer ---------------------------------------------------------------------------

    /// <param name="dataHome">Tests pass a temp folder. Left null, the real one is used, on Linux only.</param>
    public static bool IsEnabled(string? dataHome = null)
    {
        if (Resolve(dataHome) is not { } data) return false;
        return IsOurDesktopFile(DesktopFile(data));
    }

    /// <param name="appImage">The AppImage file itself (absolute path).</param>
    /// <param name="iconPng">Ringside's icon as PNG bytes; without it the entry has no icon.</param>
    public static bool Enable(string? appImage, byte[]? iconPng, string? dataHome = null)
    {
        if (Resolve(dataHome) is not { } data || string.IsNullOrEmpty(appImage)) return false;
        try
        {
            string desktop = DesktopFile(data);
            // Never overwrite someone else's ringside.desktop.
            if (File.Exists(desktop) && !IsOurDesktopFile(desktop)) return false;
            string? icon = WriteIcon(data, iconPng);
            if (DesktopEntryFor(appImage, icon) is not { } text) return false;
            Directory.CreateDirectory(Path.GetDirectoryName(desktop)!);
            // Write beside it and move into place, so the menu never reads a half-written file.
            string temp = desktop + ".tmp";
            File.WriteAllText(temp, text, new UTF8Encoding(false));
            File.Move(temp, desktop, overwrite: true);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }

    /// <summary>Writes our icon unless someone else's is there. Returns the icon path to use, or null.</summary>
    static string? WriteIcon(string dataHome, byte[]? iconPng)
    {
        string icon = IconFile(dataHome);
        bool exists = File.Exists(icon);
        if (exists && !IsOurIcon(icon)) return null; // theirs: leave it, and point at no icon
        if (iconPng is null || MarkIcon(iconPng) is not { } marked) return exists ? icon : null;
        if (exists && File.ReadAllBytes(icon).AsSpan().SequenceEqual(marked)) return icon;
        Directory.CreateDirectory(Path.GetDirectoryName(icon)!);
        File.WriteAllBytes(icon, marked);
        return icon;
    }

    public static void Disable(string? dataHome = null)
    {
        if (Resolve(dataHome) is not { } data) return;
        try
        {
            string desktop = DesktopFile(data), icon = IconFile(data);
            if (IsOurDesktopFile(desktop)) File.Delete(desktop);
            if (IsOurIcon(icon)) File.Delete(icon);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    /// <summary>Keeps an existing entry pointing at where the AppImage is now (it can move), with the current icon.</summary>
    public static void Refresh(string? appImage, Func<byte[]?> iconPng, string? dataHome = null)
    {
        if (Resolve(dataHome) is not { } data || string.IsNullOrEmpty(appImage)) return;
        string desktop = DesktopFile(data), icon = IconFile(data);
        try
        {
            if (!IsOurDesktopFile(desktop)) return;
            byte[]? png = iconPng();
            bool iconStale = png is not null && MarkIcon(png) is { } marked &&
                (!File.Exists(icon) || IsOurIcon(icon) && !File.ReadAllBytes(icon).AsSpan().SequenceEqual(marked));
            string? iconPath = File.Exists(icon) && IsOurIcon(icon) || iconStale ? icon : null;
            if (iconStale || File.ReadAllText(desktop) != DesktopEntryFor(appImage, iconPath))
                Enable(appImage, png, data);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static string? Resolve(string? dataHome) =>
        dataHome ?? (!Paths.Sandboxed && OperatingSystem.IsLinux() ? DefaultDataHome : null);
}
