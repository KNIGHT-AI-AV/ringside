using System;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Velopack;
using Velopack.Sources;

namespace Ringside.Platform;

/// <summary>One Ringside per user. A second launch asks the first one to come forward.</summary>
public static class SingleInstance
{
    internal const string ControlsCommand = "show-controls";

    static Mutex? _mutex;
    // A sandboxed test run gets its own names, so it never collides with the installed copy.
    static string Suffix => Paths.Sandboxed ? "-test" + Stable(Paths.Data) : "";

    // string.GetHashCode changes per process; names must match across processes.
    static uint Stable(string s)
    {
        uint h = 2166136261;
        foreach (char c in s) h = (h ^ c) * 16777619;
        return h % 100000;
    }
    static string PipeName => "ringside-" + Sanitize(Environment.UserName) + Suffix;
    static string MutexName => (OperatingSystem.IsWindows() ? @"Local\" : "") + "Ringside.Singleton" + Suffix;

    static string Sanitize(string s)
    {
        var chars = s.ToCharArray();
        for (int i = 0; i < chars.Length; i++) if (!char.IsLetterOrDigit(chars[i])) chars[i] = '_';
        return new string(chars).ToLowerInvariant();
    }

    public static bool Claim()
    {
        try
        {
            _mutex = new Mutex(true, MutexName, out bool first);
            return first;
        }
        catch (Exception e)
        {
            Log.Write("single-instance check failed: " + e.Message);
            return true;
        }
    }

    /// <summary>Sends a command to the running copy. False when none answers.</summary>
    public static bool Signal(string message)
    {
        try
        {
            using var c = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
            c.Connect(600);
            using var w = new StreamWriter(c) { AutoFlush = true };
            w.WriteLine(message);
            return true;
        }
        catch (Exception) { return false; }
    }

    public static void Listen(Action<string> onMessage)
    {
        var t = new Thread(() =>
        {
            while (true)
            {
                try
                {
                    // Only this user's processes may ask Ringside to come forward or quit.
                    using var s = new NamedPipeServerStream(PipeName, PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                    s.WaitForConnection();
                    using var r = new StreamReader(s);
                    var line = r.ReadLine();
                    if (!string.IsNullOrWhiteSpace(line)) onMessage(line.Trim());
                }
                catch (Exception e)
                {
                    Log.Write("signal listener: " + e.Message);
                    Thread.Sleep(2000);
                }
            }
        }) { IsBackground = true, Name = "Ringside signals" };
        t.Start();
    }
}

/// <summary>Launch at login: the Run key on Windows, a LaunchAgent on macOS, XDG autostart on Linux.</summary>
public static class AutoStart
{
    const string Name = "Ringside";
    const string MacLabel = "com.knightaiav.ringside";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    static string MacPlist => Path.Combine(Paths.Home, "Library", "LaunchAgents", MacLabel + ".plist");
    static string LinuxDesktop => Path.Combine(Paths.XdgConfig, "autostart", "ringside.desktop");

    public static bool Enabled
    {
        get
        {
            if (Paths.FixturesOnly) return false;
            try
            {
                if (OperatingSystem.IsWindows())
                {
                    using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey);
                    return k?.GetValue(Name) is string;
                }
                return File.Exists(OperatingSystem.IsMacOS() ? MacPlist : LinuxDesktop);
            }
            catch (Exception) { return false; }
        }
    }

    public static void Set(bool on)
    {
        // Packaged startup uses the Store manifest's startup task instead of the Run key.
        if (StorePackage.IsPackaged) return;
        if (Paths.Sandboxed) { Log.Write($"sandbox: login item {(on ? "on" : "off")} not written"); return; }
        try
        {
            string? exe = Os.AppExecutable;
            if (OperatingSystem.IsWindows())
            {
                using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
                if (k is null) return;
                if (on && exe is not null) k.SetValue(Name, $"\"{exe}\"");
                else k.DeleteValue(Name, throwOnMissingValue: false);
            }
            else if (OperatingSystem.IsMacOS())
            {
                if (!on || exe is null) { if (File.Exists(MacPlist)) File.Delete(MacPlist); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(MacPlist)!);
                File.WriteAllText(MacPlist, $"""
                    <?xml version="1.0" encoding="UTF-8"?>
                    <!DOCTYPE plist PUBLIC "-//Apple//DTD PLIST 1.0//EN" "http://www.apple.com/DTDs/PropertyList-1.0.dtd">
                    <plist version="1.0">
                    <dict>
                      <key>Label</key><string>{MacLabel}</string>
                      <key>ProgramArguments</key><array><string>{Escape(exe)}</string></array>
                      <key>AssociatedBundleIdentifiers</key><array><string>{MacLabel}</string></array>
                      <key>RunAtLoad</key><true/>
                      <key>ProcessType</key><string>Interactive</string>
                      <key>LimitLoadToSessionType</key><string>Aqua</string>
                    </dict>
                    </plist>
                    """);
            }
            else
            {
                if (!on || exe is null) { if (File.Exists(LinuxDesktop)) File.Delete(LinuxDesktop); return; }
                Directory.CreateDirectory(Path.GetDirectoryName(LinuxDesktop)!);
                File.WriteAllText(LinuxDesktop, $"""
                    [Desktop Entry]
                    Type=Application
                    Name=Ringside
                    Comment=Claude Code and Codex usage limits at a glance
                    Exec="{exe}"
                    Terminal=false
                    X-GNOME-Autostart-enabled=true
                    """);
            }
        }
        catch (Exception e) { Log.Write("autostart change failed: " + e.Message); }
    }

    static string Escape(string s) => s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
}

/// <summary>Quiet background updates from the project's GitHub releases.</summary>
public sealed class Updates
{
    public const string RepoUrl = "https://github.com/KNIGHT-AI-AV/ringside";
    public const string ReleasesUrl = RepoUrl + "/releases/latest";
    const string LatestDownloads = RepoUrl + "/releases/latest/download/";

    internal sealed record Offer(string Version, Func<Task> Apply, string? PublishedTag = null);
    readonly Func<Task<Offer?>> _check;
    readonly string _currentVersion;
    Offer? _offer;
    bool _checking, _applying;

    public event Action<string?>? OfferChanged;
    public event Action? Changed;

    public Updates() : this(CreateCheck(StorePackage.IsPackaged), CurrentVersion) { }

    internal Updates(Func<Task<Offer?>> check, string currentVersion)
    {
        _check = check;
        _currentVersion = currentVersion;
    }

    internal static Func<Task<Offer?>> CreateCheck(bool storePackage)
    {
        if (Paths.FixturesOnly || storePackage) return () => Task.FromResult<Offer?>(null);
        try
        {
            var manager = new UpdateManager(new GithubSource(RepoUrl, null, false));
            if (manager.IsInstalled)
            {
                var fallback = new UpdateManager(new SimpleWebSource(LatestDownloads));
                return () => CheckInstalledAsync(manager, fallback);
            }
        }
        catch (Exception e) { Log.Write("updater unavailable: " + e.GetType().Name); }
        // Manual distributions use the same packages as the official download links.
        string? asset = ManualAssetName(OperatingSystem.IsWindows(), OperatingSystem.IsMacOS(),
            OperatingSystem.IsLinux(), RuntimeInformation.ProcessArchitecture);
        return asset is null ? () => Task.FromResult<Offer?>(null) : () => CheckManualReleaseAsync(asset);
    }

    // The package for the build that is running, by the CPU it was built for: an Intel Mac copy
    // (or one under Rosetta) is only ever offered the Intel ZIP, an Apple silicon copy only the arm64 ZIP.
    internal static string? ManualAssetName(bool windows, bool mac, bool linux, Architecture architecture)
    {
        if (windows && architecture == Architecture.X64) return "Ringside-win-Portable.zip";
        if (mac && architecture == Architecture.Arm64) return "Ringside-osx-arm64.zip";
        if (mac && architecture == Architecture.X64) return "Ringside-osx-x64.zip";
        if (linux && architecture == Architecture.X64) return "Ringside.AppImage";
        return null;
    }

    internal static string ManualDownloadUrl(string version, string asset, string? tag = null)
    {
        tag ??= "v" + version;
        if (AppVersion.VersionFromTag(tag) is not { } parsed || parsed != version)
            throw new InvalidOperationException("Release tag does not match the offered version");
        return RepoUrl + "/releases/download/" + tag + "/" + asset;
    }

    public string? AvailableVersion => _offer?.Version;
    internal string AvailableNotesUrl => _offer?.PublishedTag is { } tag
        ? RepoUrl + "/releases/tag/" + tag
        : NotesUrl(AvailableVersion ?? "");
    public bool IsBusy => _checking || _applying;
    public bool IsApplying => _applying;
    public DateTimeOffset? LastChecked { get; private set; }
    public string? LastError { get; private set; }

    public static string CheckDescription =>
        "Checks GitHub for new versions every few hours. GitHub sees your IP address and may see Ringside's version and system type. " +
        "Updates start when you choose Update. Update checks send no usage readings.";

    public static string CurrentVersion =>
        typeof(Updates).Assembly.GetName().Version is { } v ? $"{v.Major}.{v.Minor}.{v.Build}" : "dev";

    public static string NotesUrl(string version) =>
        Version.TryParse(version, out _) ? RepoUrl + "/releases/tag/v" + version : ReleasesUrl;

    public async Task CheckAsync()
    {
        if (Paths.FixturesOnly || IsBusy) return;
        _checking = true;
        LastError = null;
        Changed?.Invoke();
        try
        {
            var result = await _check();
            LastChecked = DateTimeOffset.Now;
            string? version = AppVersion.NewerRelease(result?.Version, _currentVersion);
            var previous = AvailableVersion;
            _offer = result is not null && version is not null ? result with { Version = version } : null;
            if (version != previous)
                OfferChanged?.Invoke(version);
        }
        catch (Exception e)
        {
            LastError = "Couldn't check for updates. Try again later.";
            Log.Write("update check failed: " + e.GetType().Name);
        }
        finally
        {
            _checking = false;
            Changed?.Invoke();
        }
    }

    static async Task<Offer?> CheckInstalledAsync(UpdateManager manager, UpdateManager fallback)
    {
        UpdateInfo? info;
        try { info = await manager.CheckForUpdatesAsync(); }
        catch (Exception e)
        {
            Log.Write("update check through GitHub failed, trying the release link: " + e.GetType().Name);
            manager = fallback;
            info = await manager.CheckForUpdatesAsync();
        }
        if (info is null) return null;
        return new(info.TargetFullRelease.Version.ToString(), async () =>
        {
            await manager.DownloadUpdatesAsync(info);
            manager.ApplyUpdatesAndRestart(info.TargetFullRelease);
        });
    }

    static async Task<Offer?> CheckManualReleaseAsync(string asset)
    {
        using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(20) };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Ringside/" + CurrentVersion);
        string version, tag;
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync("https://api.github.com/repos/KNIGHT-AI-AV/ringside/releases/latest"));
            var match = ManualReleaseVersion(doc.RootElement, asset);
            if (match is null) return null;
            version = match;
            tag = doc.RootElement.GetProperty("tag_name").GetString()!;
        }
        catch (Exception e)
        {
            Log.Write("version check through GitHub failed, trying the release page: " + e.GetType().Name);
            using var plain = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(20) };
            plain.DefaultRequestHeaders.UserAgent.ParseAdd("Ringside/" + CurrentVersion);
            using var response = await plain.GetAsync(ReleasesUrl);
            tag = AppVersion.TagFromReleaseUrl(response.Headers.Location) ?? throw new InvalidOperationException("GitHub gave no latest release");
            version = AppVersion.VersionFromTag(tag)!;
            using var request = new HttpRequestMessage(HttpMethod.Head, ManualDownloadUrl(version, asset, tag));
            using var package = await http.SendAsync(request);
            if (package.StatusCode == System.Net.HttpStatusCode.NotFound) return null;
            package.EnsureSuccessStatusCode();
        }
        return ManualOffer(version, tag, asset, Os.TryOpenUrlAsync);
    }

    internal static Offer ManualOffer(string version, string tag, string asset, Func<string, Task<bool>> open)
    {
        var url = ManualDownloadUrl(version, asset, tag);
        return new(version, async () =>
        {
            if (!await open(url)) throw new InvalidOperationException("Could not open the download link");
        }, PublishedTag: tag);
    }

    internal static string? ManualReleaseVersion(JsonElement release, string asset)
    {
        if (!release.TryGetProperty("tag_name", out var tag) ||
            AppVersion.VersionFromTag(tag.GetString()) is not { } version ||
            !release.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("GitHub gave no valid latest release metadata");
        foreach (var item in assets.EnumerateArray())
            if (item.TryGetProperty("name", out var name) && name.GetString() == asset &&
                item.TryGetProperty("state", out var state) && state.GetString() == "uploaded")
                return version;
        return null;
    }

    public void StartUpdate() => _ = UpdateAsync();

    internal async Task UpdateAsync()
    {
        if (Paths.FixturesOnly || IsBusy || _offer is not { } offer) return;
        _applying = true;
        LastError = null;
        Changed?.Invoke();
        try { await offer.Apply(); }
        catch (Exception e)
        {
            LastError = "Couldn't start the update. Try again or open the downloads.";
            Log.Write("update failed: " + e.GetType().Name);
        }
        finally
        {
            _applying = false;
            Changed?.Invoke();
        }
    }
}

/// <summary>Undoes everything Ringside changed outside its own folder.</summary>
public static class Cleanup
{
    public static void Run(bool quitRunningCopy)
    {
        AutoStart.Set(false);
        ClaudeCodeHook.Disconnect();
        new AntigravityBridge(Paths.Data).Disconnect();
        new CopilotQuotaBridge(Paths.Data).Disconnect();
        new GrokBuildSource(Paths.Data, "").SetEnabled(false, DateTimeOffset.UtcNow);
        new GeminiSnapshot(Paths.Data).Delete();
        CliCommand.Disable();
        if (!Paths.Sandboxed) AppMenuEntry.Disable();
        if (quitRunningCopy && !Paths.FixturesOnly) CloseRunningCopy();

        // Keep the user's preferences, but walk through setup again after a reinstall,
        // since the startup entry and the Claude Code link are gone now.
        var settings = Settings.Load();
        settings.OnboardingDone = false;
        settings.Save();
    }

    // A running Ringside holds its own files open, which would leave them behind (Windows).
    static void CloseRunningCopy()
    {
        SingleInstance.Signal("quit");
        string installRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, ".."));
        foreach (var p in Process.GetProcessesByName("Ringside"))
        {
            using (p)
            {
                try
                {
                    if (p.Id == Environment.ProcessId) continue;
                    if (p.MainModule?.FileName is not { } exe ||
                        !exe.StartsWith(installRoot, StringComparison.OrdinalIgnoreCase)) continue;
                    if (!p.WaitForExit(4000)) p.Kill();
                }
                catch (Exception) { }
            }
        }
    }
}
