using System;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

namespace Ringside.Platform;

/// <summary>The app menu entry's icon, from the icon built into Ringside.</summary>
public static class AppMenuIcon
{
    const string Asset = "avares://Ringside/Assets/ringside.png";

    /// <summary>Ringside's icon as a 256 x 256 PNG (the size of the folder it goes in); null if it can't be read.</summary>
    public static byte[]? Png()
    {
        try
        {
            using var source = AssetLoader.Open(new Uri(Asset));
            using var full = new Bitmap(source);
            using var scaled = full.PixelSize.Width == 256 ? null : full.CreateScaledBitmap(new PixelSize(256, 256), BitmapInterpolationMode.HighQuality);
            using var o = new MemoryStream();
            (scaled ?? full).Save(o);
            return o.ToArray();
        }
        catch (Exception e)
        {
            Log.Write("app menu icon unavailable: " + e.GetType().Name);
            try
            {
                using var raw = AssetLoader.Open(new Uri(Asset));
                using var o = new MemoryStream();
                raw.CopyTo(o);
                return o.ToArray();
            }
            catch (Exception) { return null; }
        }
    }
}

/// <summary>
/// Linux: a StatusNotifierWatcher alone does not display icons. A desktop panel must
/// register as a host. When this is uncertain, keep the relaunch guidance visible.
/// </summary>
public static class TrayHost
{
    const string Watcher = "org.kde.StatusNotifierWatcher";
    const string WatcherPath = "/StatusNotifierWatcher";
    const string HostProperty = "IsStatusNotifierHostRegistered";
    static readonly TimeSpan Timeout = TimeSpan.FromSeconds(2);

    /// <summary>True when a tray host is there, false when none is, null when Ringside can't tell. Always true off Linux.</summary>
    public static async Task<bool?> PresentAsync()
    {
        if (!OperatingSystem.IsLinux()) return true;
        if (Paths.FixturesOnly) return null;
        try { return await AskBusAsync(); }
        catch (Exception e) { Log.Write("tray host check over D-Bus failed: " + e.GetType().Name); }
        // Fallback: the command-line D-Bus clients most desktops ship.
        return await AskCommandAsync("gdbus", "call", "--session", "--timeout", "2", "--dest", Watcher,
                   "--object-path", WatcherPath, "--method", "org.freedesktop.DBus.Properties.Get", Watcher, HostProperty)
            ?? await AskCommandAsync("dbus-send", "--session", "--print-reply", "--reply-timeout=2000",
                   "--dest=" + Watcher, WatcherPath, "org.freedesktop.DBus.Properties.Get", "string:" + Watcher, "string:" + HostProperty);
    }

    // The same D-Bus library Avalonia's Linux tray uses (Tmds.DBus.Protocol, through Avalonia.FreeDesktop).
    static async Task<bool?> AskBusAsync()
    {
        if (Tmds.DBus.Protocol.Address.Session is not { Length: > 0 } address) return null;
        using var cts = new CancellationTokenSource(Timeout);
        using var connection = new Tmds.DBus.Protocol.Connection(address);
        await connection.ConnectAsync().AsTask().WaitAsync(cts.Token);
        Tmds.DBus.Protocol.MessageBuffer Request()
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: "org.freedesktop.DBus", path: "/org/freedesktop/DBus",
                @interface: "org.freedesktop.DBus", member: "NameHasOwner", signature: "s");
            writer.WriteString(Watcher);
            return writer.CreateMessage();
        }
        bool owner = await connection.CallMethodAsync(Request(),
            static (Tmds.DBus.Protocol.Message m, object? _) => m.GetBodyReader().ReadBool(), null).WaitAsync(cts.Token);
        if (!owner) return false;
        Tmds.DBus.Protocol.MessageBuffer GetHost()
        {
            using var writer = connection.GetMessageWriter();
            writer.WriteMethodCallHeader(destination: Watcher, path: WatcherPath,
                @interface: "org.freedesktop.DBus.Properties", member: "Get", signature: "ss",
                flags: Tmds.DBus.Protocol.MessageFlags.NoAutoStart);
            writer.WriteString(Watcher);
            writer.WriteString(HostProperty);
            return writer.CreateMessage();
        }
        return await connection.CallMethodAsync(GetHost(),
            static (Tmds.DBus.Protocol.Message m, object? _) => m.GetBodyReader().ReadVariantValue().GetBool(),
            null).WaitAsync(cts.Token);
    }

    static async Task<bool?> AskCommandAsync(string program, params string[] args)
    {
        try
        {
            var psi = new ProcessStartInfo(program) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false };
            foreach (var a in args) psi.ArgumentList.Add(a);
            using var p = Process.Start(psi);
            if (p is null) return null;
            using var cts = new CancellationTokenSource(Timeout + TimeSpan.FromSeconds(1));
            try
            {
                var errors = p.StandardError.ReadToEndAsync(cts.Token);
                string output = await p.StandardOutput.ReadToEndAsync(cts.Token);
                await p.WaitForExitAsync(cts.Token);
                await errors;
                return p.ExitCode == 0 ? ParseHostProperty(output) : null;
            }
            catch (OperationCanceledException)
            {
                try { p.Kill(); } catch (Exception) { }
                return null;
            }
        }
        catch (Exception) { return null; } // not installed
    }

    /// <summary>Properties.Get returns a variant, unlike the bare boolean returned by NameHasOwner.</summary>
    internal static bool? ParseHostProperty(string? output)
    {
        string text = (output ?? "").Trim();
        int newline = text.IndexOf('\n');
        if (newline >= 0 && text.StartsWith("method return ", StringComparison.Ordinal))
            text = text[(newline + 1)..].Trim();
        return text.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries) switch
        {
            ["(<true>,)"] or ["variant", "boolean", "true"] => true,
            ["(<false>,)"] or ["variant", "boolean", "false"] => false,
            _ => null
        };
    }
}
