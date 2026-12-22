using System;
using System.IO;
using System.Linq;
using System.Text;
using Ringside.Platform;
using Xunit;

namespace Ringside.Tests;

/// <summary>The Linux app menu entry. Every file test uses its own temp data folder, never the real home.</summary>
public sealed class AppMenuEntryTests : IDisposable
{
    readonly string _data = Path.Combine(Path.GetTempPath(), "ringside-menu-" + Guid.NewGuid().ToString("N"));

    public AppMenuEntryTests() => Directory.CreateDirectory(_data);

    public void Dispose()
    {
        try { Directory.Delete(_data, recursive: true); } catch (IOException) { }
    }

    // A real 1 x 1 PNG: signature, IHDR, IDAT, IEND.
    static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mP8z8BQDwAEhQGAhKmMIQAAAABJRU5ErkJggg==");

    static readonly byte[] OtherPng = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAQAAAC1HAwCAAAAC0lEQVR42mNkYAAAAAYAAjCB0C8AAAAASUVORK5CYII=");

    string DesktopPath => AppMenuEntry.DesktopFile(_data);
    string IconPath => AppMenuEntry.IconFile(_data);

    [Fact]
    public void Entry_is_offered_only_to_a_linux_appimage()
    {
        Assert.Equal("/home/me/Ringside.AppImage", AppMenuEntry.AppImageFrom(true, "/home/me/Ringside.AppImage"));
        Assert.Null(AppMenuEntry.AppImageFrom(true, null));
        Assert.Null(AppMenuEntry.AppImageFrom(true, ""));
        Assert.Null(AppMenuEntry.AppImageFrom(true, "Ringside.AppImage")); // not absolute
        Assert.Null(AppMenuEntry.AppImageFrom(false, "/home/me/Ringside.AppImage"));
        if (!OperatingSystem.IsLinux()) Assert.Null(AppMenuEntry.CurrentAppImage);
    }

    [Fact]
    public void Data_home_follows_xdg_rules()
    {
        string home = Path.Combine(_data, "home");
        Assert.Equal(Path.Combine(home, ".local", "share"), AppMenuEntry.DataHomeFrom(null, home));
        Assert.Equal(Path.Combine(home, ".local", "share"), AppMenuEntry.DataHomeFrom("", home));
        Assert.Equal(Path.Combine(home, ".local", "share"), AppMenuEntry.DataHomeFrom("relative/share", home));
        string custom = Path.Combine(_data, "xdg");
        Assert.Equal(custom, AppMenuEntry.DataHomeFrom(custom, home));
        Assert.Equal(Path.Combine(custom, "applications", "ringside.desktop"), AppMenuEntry.DesktopFile(custom));
        Assert.Equal(Path.Combine(custom, "icons", "hicolor", "256x256", "apps", "ringside.png"), AppMenuEntry.IconFile(custom));
    }

    [Fact]
    public void Desktop_file_is_marked_and_complete()
    {
        string text = AppMenuEntry.DesktopEntryFor("/home/me/Apps/Ringside.AppImage", "/home/me/.local/share/icons/hicolor/256x256/apps/ringside.png")!;
        var lines = text.Split('\n');
        Assert.Equal("[Desktop Entry]", lines[0]);
        Assert.Contains(AppMenuEntry.Marker, lines);
        Assert.Contains("Type=Application", lines);
        Assert.Contains("Name=Ringside", lines);
        Assert.Contains("Exec=\"/home/me/Apps/Ringside.AppImage\"", lines);
        Assert.Contains("TryExec=/home/me/Apps/Ringside.AppImage", lines);
        Assert.Contains("Icon=/home/me/.local/share/icons/hicolor/256x256/apps/ringside.png", lines);
        Assert.Contains("Categories=Utility;", lines);
        Assert.Contains("Terminal=false", lines);
        Assert.Contains("StartupWMClass=Ringside", lines);
        Assert.DoesNotContain('\r', text);
        Assert.EndsWith("\n", text);
        Assert.DoesNotContain("Icon=", AppMenuEntry.DesktopEntryFor("/a", null)!);
    }

    [Theory]
    [InlineData("/home/me/My Apps/Ringside.AppImage", "\"/home/me/My Apps/Ringside.AppImage\"")]
    [InlineData("/home/o\"neil/Ringside.AppImage", "\"/home/o\\\\\"neil/Ringside.AppImage\"")]
    [InlineData("/home/o'neil/Ringside.AppImage", "\"/home/o'neil/Ringside.AppImage\"")]
    [InlineData("/home/me/$HOME/Ringside.AppImage", "\"/home/me/\\\\$HOME/Ringside.AppImage\"")]
    [InlineData("/home/me/`x`/Ringside.AppImage", "\"/home/me/\\\\`x\\\\`/Ringside.AppImage\"")]
    [InlineData("/home/me/back\\slash/Ringside.AppImage", "\"/home/me/back\\\\\\\\slash/Ringside.AppImage\"")]
    [InlineData("/home/me/100%/Ringside.AppImage", "\"/home/me/100%%/Ringside.AppImage\"")]
    public void Exec_quotes_and_escapes_per_the_desktop_entry_spec(string path, string expected)
    {
        Assert.Equal(expected, AppMenuEntry.ExecArgument(path));
        Assert.Contains("\nExec=" + expected + "\n", AppMenuEntry.DesktopEntryFor(path, null)!);
    }

    [Fact]
    public void Exec_round_trips_through_the_spec_unescaping()
    {
        string path = "/home/a \"b\" $c `d` \\e 50%/R.AppImage";
        Assert.Equal(path, UnescapeExec(AppMenuEntry.ExecArgument(path)!));
        // TryExec and Icon are plain strings: only backslashes are escaped.
        Assert.Contains("\nTryExec=/home/a \"b\" $c `d` \\\\e 50%/R.AppImage\n", AppMenuEntry.DesktopEntryFor(path, null)!);
    }

    [Fact]
    public void Paths_with_control_characters_are_refused()
    {
        Assert.Null(AppMenuEntry.ExecArgument("/home/me/new\nline.AppImage"));
        Assert.Null(AppMenuEntry.DesktopEntryFor("/home/me/tab\there.AppImage", null));
        Assert.False(AppMenuEntry.Enable("/home/me/new\nline.AppImage", Png, _data));
        Assert.False(File.Exists(DesktopPath));
    }

    [Fact]
    public void Icon_marker_is_a_valid_png_text_chunk()
    {
        byte[] marked = AppMenuEntry.MarkIcon(Png)!;
        Assert.True(marked.AsSpan(0, 8).SequenceEqual(Png.AsSpan(0, 8)));
        // Signature (8) + IHDR chunk (25), then our tEXt chunk.
        Assert.Equal("tEXt", Encoding.ASCII.GetString(marked, 33 + 4, 4));
        int length = (marked[33] << 24) | (marked[34] << 16) | (marked[35] << 8) | marked[36];
        string data = Encoding.ASCII.GetString(marked, 33 + 8, length);
        Assert.Equal("Comment\0" + AppMenuEntry.IconMarker, data);
        uint crc = (uint)((marked[41 + length] << 24) | (marked[42 + length] << 16) | (marked[43 + length] << 8) | marked[44 + length]);
        Assert.Equal(AppMenuEntry.Crc32(marked.AsSpan(37, 4 + length)), crc);
        // Everything after it is the original image, untouched.
        Assert.True(marked.AsSpan(45 + length).SequenceEqual(Png.AsSpan(33)));
        Assert.Equal(0xCBF43926u, AppMenuEntry.Crc32(Encoding.ASCII.GetBytes("123456789"))); // standard check value
        Assert.Null(AppMenuEntry.MarkIcon(Encoding.ASCII.GetBytes("not a png at all, just some text bytes")));
    }

    [Fact]
    public void Enable_writes_both_files_and_disable_removes_them()
    {
        Assert.False(AppMenuEntry.IsEnabled(_data));
        Assert.True(AppMenuEntry.Enable("/opt/Ringside.AppImage", Png, _data));
        Assert.True(AppMenuEntry.IsEnabled(_data));
        Assert.True(AppMenuEntry.IsOurIcon(IconPath));
        string text = File.ReadAllText(DesktopPath);
        Assert.Contains("Exec=\"/opt/Ringside.AppImage\"", text);
        Assert.Contains("Icon=" + IconPath.Replace("\\", "\\\\") + "\n", text);
        Assert.False(File.Exists(DesktopPath + ".tmp"));

        // Turning it on twice changes nothing.
        Assert.True(AppMenuEntry.Enable("/opt/Ringside.AppImage", Png, _data));
        Assert.Equal(text, File.ReadAllText(DesktopPath));

        AppMenuEntry.Disable(_data);
        Assert.False(AppMenuEntry.IsEnabled(_data));
        Assert.False(File.Exists(DesktopPath));
        Assert.False(File.Exists(IconPath));
        AppMenuEntry.Disable(_data); // already off: nothing to do, no error
    }

    [Fact]
    public void Never_overwrites_or_deletes_files_it_did_not_write()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(DesktopPath)!);
        const string theirs = "[Desktop Entry]\nType=Application\nName=Some other Ringside\nExec=/usr/bin/ringside\n";
        File.WriteAllText(DesktopPath, theirs);
        Assert.False(AppMenuEntry.Enable("/opt/Ringside.AppImage", Png, _data));
        Assert.False(AppMenuEntry.IsEnabled(_data));
        AppMenuEntry.Disable(_data);
        AppMenuEntry.Refresh("/new/Ringside.AppImage", () => Png, _data);
        Assert.Equal(theirs, File.ReadAllText(DesktopPath));
        Assert.False(File.Exists(IconPath));
        File.Delete(DesktopPath);

        // Someone else's ringside.png stays, and the entry points at no icon rather than theirs.
        Directory.CreateDirectory(Path.GetDirectoryName(IconPath)!);
        File.WriteAllBytes(IconPath, OtherPng);
        Assert.True(AppMenuEntry.Enable("/opt/Ringside.AppImage", Png, _data));
        Assert.Equal(OtherPng, File.ReadAllBytes(IconPath));
        Assert.DoesNotContain("Icon=", File.ReadAllText(DesktopPath));
        AppMenuEntry.Disable(_data);
        Assert.False(File.Exists(DesktopPath));
        Assert.Equal(OtherPng, File.ReadAllBytes(IconPath));
    }

    [Fact]
    public void Refresh_follows_a_moved_appimage_and_a_new_icon_but_only_when_opted_in()
    {
        // Not opted in: refresh writes nothing.
        AppMenuEntry.Refresh("/opt/Ringside.AppImage", () => Png, _data);
        Assert.False(File.Exists(DesktopPath));
        Assert.False(File.Exists(IconPath));

        Assert.True(AppMenuEntry.Enable("/opt/Ringside.AppImage", Png, _data));
        var written = File.GetLastWriteTimeUtc(DesktopPath);
        int calls = 0;
        AppMenuEntry.Refresh("/opt/Ringside.AppImage", () => { calls++; return Png; }, _data);
        Assert.Equal(written, File.GetLastWriteTimeUtc(DesktopPath)); // unchanged: no rewrite

        AppMenuEntry.Refresh("/home/me/Downloads/Ringside (1).AppImage", () => Png, _data);
        Assert.Contains("Exec=\"/home/me/Downloads/Ringside (1).AppImage\"", File.ReadAllText(DesktopPath));
        Assert.Contains("TryExec=/home/me/Downloads/Ringside (1).AppImage", File.ReadAllText(DesktopPath));

        // An update with a new icon replaces our old one; a deleted icon comes back.
        AppMenuEntry.Refresh("/home/me/Downloads/Ringside (1).AppImage", () => OtherPng, _data);
        Assert.Equal(AppMenuEntry.MarkIcon(OtherPng), File.ReadAllBytes(IconPath));
        File.Delete(IconPath);
        AppMenuEntry.Refresh("/home/me/Downloads/Ringside (1).AppImage", () => OtherPng, _data);
        Assert.True(AppMenuEntry.IsOurIcon(IconPath));

        // Not an AppImage this run: leave the entry alone.
        string before = File.ReadAllText(DesktopPath);
        AppMenuEntry.Refresh(null, () => Png, _data);
        Assert.Equal(before, File.ReadAllText(DesktopPath));
        Assert.True(calls >= 1);
    }

    [Fact]
    public void Default_locations_are_untouched_off_linux()
    {
        if (OperatingSystem.IsLinux()) return; // Linux would use the real data folder; hosted QA covers it.
        Assert.False(AppMenuEntry.IsEnabled());
        Assert.False(AppMenuEntry.Enable("/opt/Ringside.AppImage", Png));
        AppMenuEntry.Disable();
        AppMenuEntry.Refresh("/opt/Ringside.AppImage", () => throw new InvalidOperationException("must not run"));
    }

    [Theory]
    [InlineData("(<true>,)\n", true)]
    [InlineData("(<false>,)\n", false)]
    [InlineData("untrue", null)]
    [InlineData("(true,)", null)]
    [InlineData("boolean true", null)]
    [InlineData("variant boolean true extra", null)]
    [InlineData("error: (<false>,)", null)]
    [InlineData("boolean true\nboolean false", null)]
    [InlineData("method return time=1.0 sender=org.freedesktop.DBus -> destination=:1.9 serial=3 reply_serial=2\n   variant       boolean true\n", true)]
    [InlineData("method return time=1.0 sender=org.freedesktop.DBus -> destination=:1.9 serial=3 reply_serial=2\n   variant       boolean false\n", false)]
    [InlineData("", null)]
    [InlineData(null, null)]
    public void Tray_host_answer_is_read_from_gdbus_or_dbus_send(string? output, bool? expected) =>
        Assert.Equal(expected, TrayHost.ParseHostProperty(output));

    [Fact]
    public async System.Threading.Tasks.Task Tray_host_is_assumed_present_off_linux()
    {
        if (OperatingSystem.IsLinux()) return;
        Assert.True(await TrayHost.PresentAsync());
    }

    // The Desktop Entry spec's reading of one quoted Exec argument: string escapes, then %%, then quoting.
    static string UnescapeExec(string value)
    {
        var s = new StringBuilder();
        for (int i = 0; i < value.Length; i++)
        {
            if (value[i] == '\\' && i + 1 < value.Length && value[i + 1] == '\\') { s.Append('\\'); i++; }
            else s.Append(value[i]);
        }
        string unstring = s.ToString().Replace("%%", "%");
        Assert.StartsWith("\"", unstring);
        Assert.EndsWith("\"", unstring);
        var arg = new StringBuilder();
        for (int i = 1; i < unstring.Length - 1; i++)
        {
            if (unstring[i] == '\\' && "\"`$\\".Contains(unstring[i + 1])) { arg.Append(unstring[i + 1]); i++; }
            else arg.Append(unstring[i]);
        }
        return arg.ToString();
    }
}
