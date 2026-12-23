using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls;

namespace Ringside.Platform;

/// <summary>
/// What differs between Windows, macOS and Linux for a floating meter: staying out of
/// Alt+Tab and the Dock, never stealing focus, click-through, staying on top, and sitting
/// on every desktop. Everything else in Ringside is the same code everywhere.
/// </summary>
public static class Os
{
    public static bool IsWindows => OperatingSystem.IsWindows();
    public static bool IsMac => OperatingSystem.IsMacOS();
    public static bool IsLinux => OperatingSystem.IsLinux();

    // Session hints only. Never connect to the compositor or query its workspaces.
    internal static bool IsSwaySession(bool linux, string? socket, string? desktop) =>
        linux && (!string.IsNullOrWhiteSpace(socket) || (desktop is not null &&
            Array.Exists(desktop.Split(':', StringSplitOptions.TrimEntries),
                part => string.Equals(part, "sway", StringComparison.OrdinalIgnoreCase))));

    public static string LoginItemLabel => IsWindows ? "Start with Windows" : "Open at login";
    public static string TrayName => IsMac ? "menu bar" : IsWindows ? "tray" : "panel";
    public static bool SupportsClickThrough => IsWindows || IsMac;
    public static bool SupportsFullScreenHide => IsWindows || IsMac;

    /// <summary>The system double-click time (Windows setting; 500 ms elsewhere), clamped to a sane range.</summary>
    public static int DoubleClickMs
    {
        get
        {
            int ms = 500;
            if (IsWindows) try { ms = (int)Win32.GetDoubleClickTime(); } catch { }
            return Math.Clamp(ms, 200, 900);
        }
    }

    internal static bool PrefersReducedMotion() =>
        IsWindows ? Win32.SystemParametersInfo(Win32.SPI_GETCLIENTAREAANIMATION, 0, out var animate, 0) && animate == 0
        : IsMac && Mac.ReduceMotion();

    /// <summary>On macOS, Topmost is handled through the window level instead (see ApplyTopmost).</summary>
    public static bool UseTopmostProperty => !IsMac;

    static IntPtr Handle(Window w) => w.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;

    /// <summary>Called once the widget window exists on screen.</summary>
    public static void PrepareWidget(Window w, Settings s)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        try
        {
            if (IsWindows)
            {
                // A tool window stays out of Alt+Tab; NOACTIVATE means clicking it never steals
                // focus from whatever you are typing in.
                int ex = Win32.GetWindowLong(h, Win32.GWL_EXSTYLE);
                Win32.SetWindowLong(h, Win32.GWL_EXSTYLE, ex | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE);
            }
            else if (IsMac)
            {
                // On every Space; beside full-screen apps only if the user wants it there.
                nuint behavior = Mac.CanJoinAllSpaces | Mac.Stationary | Mac.IgnoresCycle;
                if (!s.HideOverFullScreen) behavior |= Mac.FullScreenAuxiliary;
                Mac.Send(h, "setCollectionBehavior:", behavior);
                Mac.Send(h, "setHasShadow:", false); // Ringside draws its own soft shadow
            }
        }
        catch (Exception e) { Log.Write("window setup failed: " + e.Message); }
        ApplyTopmost(w, s.Topmost);
        ApplyClickThrough(w, s.ClickThrough);
    }

    /// <summary>Notifications: never take focus, never show in Alt+Tab, visible on every Space.</summary>
    public static void PrepareToast(Window w)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        try
        {
            if (IsWindows)
            {
                int ex = Win32.GetWindowLong(h, Win32.GWL_EXSTYLE);
                Win32.SetWindowLong(h, Win32.GWL_EXSTYLE, ex | Win32.WS_EX_TOOLWINDOW | Win32.WS_EX_NOACTIVATE);
            }
            else if (IsMac)
            {
                Mac.Send(h, "setCollectionBehavior:", Mac.CanJoinAllSpaces | Mac.Stationary | Mac.IgnoresCycle | Mac.FullScreenAuxiliary);
                Mac.Send(h, "setLevel:", (nint)Mac.StatusLevel);
                Mac.Send(h, "setHasShadow:", false);
            }
        }
        catch (Exception e) { Log.Write("toast setup failed: " + e.Message); }
    }

    public static void ApplyTopmost(Window w, bool on)
    {
        if (UseTopmostProperty) { w.Topmost = on; return; }
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        try { Mac.Send(h, "setLevel:", (nint)(on ? Mac.FloatingLevel : Mac.NormalLevel)); }
        catch (Exception e) { Log.Write("level change failed: " + e.Message); }
    }

    public static void ApplyClickThrough(Window w, bool on)
    {
        var h = Handle(w);
        if (h == IntPtr.Zero) return;
        try
        {
            if (IsWindows)
            {
                int ex = Win32.GetWindowLong(h, Win32.GWL_EXSTYLE);
                Win32.SetWindowLong(h, Win32.GWL_EXSTYLE, on ? ex | Win32.WS_EX_TRANSPARENT : ex & ~Win32.WS_EX_TRANSPARENT);
            }
            else if (IsMac)
            {
                Mac.Send(h, "setIgnoresMouseEvents:", on);
            }
        }
        catch (Exception e) { Log.Write("click-through change failed: " + e.Message); }
    }

    /// <summary>Other always-on-top windows can bury it; take the top back without taking focus.</summary>
    public static void Reassert(Window w)
    {
        if (!IsWindows) return;
        var h = Handle(w);
        if (h != IntPtr.Zero)
            Win32.SetWindowPos(h, Win32.HWND_TOPMOST, 0, 0, 0, 0, Win32.SWP_NOMOVE | Win32.SWP_NOSIZE | Win32.SWP_NOACTIVATE);
    }

    /// <summary>True while a full-screen game, video or presentation is in front (Windows).</summary>
    public static bool FullScreenAppActive()
    {
        if (!IsWindows) return false;
        // 2 = a full-screen app, 3 = full-screen Direct3D, 4 = presentation mode. 6 = quiet time, the first
        // hour of a new Windows account, which hides the other answers.
        return Win32.SHQueryUserNotificationState(out int state) == 0 &&
               (state is 2 or 3 or 4 || (state == 6 && Win32.FrontWindowFillsItsScreen()));
    }

    /// <summary>
    /// The same question for notices that can wait, on every system. A Mac app that hides the menu
    /// bar counts; on Linux the X11 desktop is asked, and a Wayland one doesn't say.
    /// </summary>
    internal static bool FullScreenAppInFront()
    {
        try { return IsMac ? Mac.FullScreen() : IsLinux ? X11.FullScreen() : FullScreenAppActive(); }
        catch (Exception e) { Log.Write("full-screen check failed: " + e.GetType().Name); return false; }
    }

    /// <summary>
    /// Asks Windows to open Ringside again after Microsoft Store closes it to update it.
    /// Not after a crash, a hang or a restart of the computer.
    /// </summary>
    internal static void ReopenAfterStoreUpdate()
    {
        const int noCrash = 1, noHang = 2, noReboot = 8;
        if (StorePackage.IsPackaged) _ = Win32.RegisterApplicationRestart(null, noCrash | noHang | noReboot);
    }

    /// <summary>Hands memory from the large first read back to the system (Windows).</summary>
    public static void TrimWorkingSet()
    {
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        if (IsWindows) Win32.SetProcessWorkingSetSize(Win32.GetCurrentProcess(), new IntPtr(-1), new IntPtr(-1));
    }

    /// <summary>The program to launch at login and to hand Claude Code: stable across updates.</summary>
    public static string? AppExecutable =>
        IsLinux && Environment.GetEnvironmentVariable("APPIMAGE") is { Length: > 0 } appImage
            ? appImage
            : Environment.ProcessPath;

    /// <summary>macOS runs apps opened straight from Downloads from a random read-only copy.</summary>
    public static bool IsTranslocated =>
        IsMac && (Environment.ProcessPath ?? "").Contains("/AppTranslocation/", StringComparison.Ordinal);

    /// <summary>The .app bundle Ringside runs from on macOS, if any.</summary>
    public static string? MacBundle
    {
        get
        {
            var exe = Environment.ProcessPath;
            if (!IsMac || exe is null) return null;
            var dir = Path.GetDirectoryName(Path.GetDirectoryName(Path.GetDirectoryName(exe)));
            return dir is not null && dir.EndsWith(".app", StringComparison.OrdinalIgnoreCase) ? dir : null;
        }
    }

    public static void OpenUrl(string url) => _ = TryOpenUrlAsync(url);

    internal static async Task<bool> TryOpenUrlAsync(string url)
    {
        if (Paths.FixturesOnly) return false;
        try
        {
            var psi = IsWindows
                ? new System.Diagnostics.ProcessStartInfo(url) { UseShellExecute = true }
                : new System.Diagnostics.ProcessStartInfo(IsMac ? "open" : "xdg-open") { ArgumentList = { url }, UseShellExecute = false };
            using var process = System.Diagnostics.Process.Start(psi);
            // A successful Windows shell handoff can reuse a browser and return no handle.
            if (IsWindows) return true;
            if (process is null) return false;
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(3));
            try { await process.WaitForExitAsync(timeout.Token); }
            catch (OperationCanceledException) { return true; } // Some openers stay attached to the browser.
            return process.ExitCode == 0;
        }
        catch (Exception e)
        {
            Log.Write("open link failed: " + e.GetType().Name);
            return false;
        }
    }

    static class Win32
    {
        public const int GWL_EXSTYLE = -20;
        public const uint SPI_GETCLIENTAREAANIMATION = 0x1042;
        public const int WS_EX_TRANSPARENT = 0x20;
        public const int WS_EX_TOOLWINDOW = 0x80;
        public const int WS_EX_LAYERED = 0x80000;
        public const int WS_EX_NOACTIVATE = 0x08000000;
        public const uint SWP_NOSIZE = 0x1, SWP_NOMOVE = 0x2, SWP_NOACTIVATE = 0x10;
        public static readonly IntPtr HWND_TOPMOST = new(-1);

        [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] public static extern int SetWindowLong(IntPtr hwnd, int index, int value);
        [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int cx, int cy, uint flags);
        [DllImport("kernel32.dll")] public static extern IntPtr GetCurrentProcess();
        [DllImport("kernel32.dll")] public static extern bool SetProcessWorkingSetSize(IntPtr process, IntPtr min, IntPtr max);
        [DllImport("shell32.dll")] public static extern int SHQueryUserNotificationState(out int state);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] public static extern int RegisterApplicationRestart(string? arguments, int flags);
        [DllImport("user32.dll")] public static extern uint GetDoubleClickTime();
        [DllImport("user32.dll", EntryPoint = "SystemParametersInfoW")]
        public static extern bool SystemParametersInfo(uint action, uint param, out int value, uint update);

        [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MonitorInfo { public int Size; public Rect Monitor, Work; public uint Flags; }

        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out Rect rect);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint fallback);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, [Out] char[] name, int length);

        /// <summary>A window with no title bar or resize border over its whole screen, and not the desktop or Start.</summary>
        public static bool FrontWindowFillsItsScreen()
        {
            const int GWL_STYLE = -16, WS_CAPTION = 0xC00000, WS_THICKFRAME = 0x40000;
            var front = GetForegroundWindow();
            if (front == 0 || (GetWindowLong(front, GWL_STYLE) & (WS_CAPTION | WS_THICKFRAME)) != 0) return false;
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            if (!GetWindowRect(front, out var w) || !GetMonitorInfo(MonitorFromWindow(front, 2), ref info)) return false;
            var name = new char[64];
            if (new string(name, 0, GetClassName(front, name, name.Length)) is "Progman" or "WorkerW" or "Windows.UI.Core.CoreWindow") return false;
            var m = info.Monitor;
            return w.Left <= m.Left && w.Top <= m.Top && w.Right >= m.Right && w.Bottom >= m.Bottom;
        }
    }

    static class Mac
    {
        const string ObjC = "/usr/lib/libobjc.A.dylib";
        public const nuint CanJoinAllSpaces = 1 << 0, Stationary = 1 << 4, IgnoresCycle = 1 << 6, FullScreenAuxiliary = 1 << 8;
        public const int NormalLevel = 0, FloatingLevel = 3, StatusLevel = 25;

        [DllImport(ObjC)] static extern IntPtr sel_registerName(string name);
        [DllImport(ObjC)] static extern IntPtr objc_getClass(string name);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern IntPtr GetObject(IntPtr obj, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern byte GetBool(IntPtr obj, IntPtr selector);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SendU(IntPtr r, IntPtr s, nuint a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SendN(IntPtr r, IntPtr s, nint a);
        [DllImport(ObjC, EntryPoint = "objc_msgSend")] static extern void SendB(IntPtr r, IntPtr s, [MarshalAs(UnmanagedType.I1)] bool a);

        public static void Send(IntPtr obj, string selector, nuint value) => SendU(obj, sel_registerName(selector), value);
        public static void Send(IntPtr obj, string selector, nint value) => SendN(obj, sel_registerName(selector), value);
        public static void Send(IntPtr obj, string selector, bool value) => SendB(obj, sel_registerName(selector), value);

        public static bool FullScreen()
        {
            const nint hideMenuBar = 1 << 3, fullScreen = 1 << 10;
            var app = GetObject(objc_getClass("NSApplication"), sel_registerName("sharedApplication"));
            return (GetObject(app, sel_registerName("currentSystemPresentationOptions")) & (hideMenuBar | fullScreen)) != 0;
        }

        public static bool ReduceMotion()
        {
            var workspace = GetObject(objc_getClass("NSWorkspace"), sel_registerName("sharedWorkspace"));
            return GetBool(workspace, sel_registerName("accessibilityDisplayShouldReduceMotion")) != 0;
        }
    }

    // Two window properties every X11 desktop keeps: which window is active, and that window's state.
    static class X11
    {
        const string Lib = "libX11.so.6";
        const nint AnyType = 0;

        [DllImport(Lib)] static extern IntPtr XOpenDisplay(IntPtr name);
        [DllImport(Lib)] static extern int XCloseDisplay(IntPtr display);
        [DllImport(Lib)] static extern nint XDefaultRootWindow(IntPtr display);
        [DllImport(Lib)] static extern nint XInternAtom(IntPtr display, string name, bool onlyIfExists);
        [DllImport(Lib)] static extern int XFree(IntPtr data);
        [DllImport(Lib)]
        static extern int XGetWindowProperty(IntPtr display, nint window, nint property, nint offset, nint length, bool delete,
            nint type, out nint actualType, out int format, out nint count, out nint left, out IntPtr data);

        public static bool FullScreen()
        {
            var display = XOpenDisplay(0);
            if (display == 0) return false;
            try
            {
                nint fullScreen = XInternAtom(display, "_NET_WM_STATE_FULLSCREEN", true);
                foreach (var window in Read(display, XDefaultRootWindow(display), "_NET_ACTIVE_WINDOW"))
                    if (window != 0 && fullScreen != 0 && Array.IndexOf(Read(display, window, "_NET_WM_STATE"), fullScreen) >= 0) return true;
                return false;
            }
            finally { XCloseDisplay(display); }
        }

        static nint[] Read(IntPtr display, nint window, string property)
        {
            nint atom = XInternAtom(display, property, true);
            if (atom == 0 || XGetWindowProperty(display, window, atom, 0, 64, false, AnyType,
                    out _, out int format, out nint count, out _, out var data) != 0 || data == 0) return [];
            var values = new nint[format == 32 ? count : 0];
            Marshal.Copy(data, values, 0, values.Length);
            XFree(data);
            return values;
        }
    }
}
