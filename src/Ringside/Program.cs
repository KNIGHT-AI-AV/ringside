using System;
using Avalonia;
using Avalonia.Media;
using Ringside.Platform;
using Velopack;

namespace Ringside;

public static class Program
{
    internal static bool RequestsControls(string[]? args) =>
        args is ["--controls"] or ["--cli", "controls"];

    [STAThread]
    public static int Main(string[] args)
    {
        // Validate the fixture root before any callback or profile lookup.
        if (Environment.GetEnvironmentVariable("RINGSIDE_FIXTURES_ONLY") == "1" && !Paths.FixturesOnly) return 2;
        if (args is ["--copilot-quota"] or ["--cli", "--copilot-quota"])
            return CopilotQuotaBridge.Run();
        if (args is ["--antigravity-statusline"] or ["--cli", "--antigravity-statusline"])
            return AntigravityBridge.Run();
        if (Array.IndexOf(args, "--copilot-quota") >= 0 || Array.IndexOf(args, "--antigravity-statusline") >= 0)
            return 2;
        // Claude Code runs this for its status line after every reply (macOS and Linux;
        // Windows uses the native ringside-statusline.exe). Nothing else may start first.
        if (args.Length > 0 && args[0] == "--statusline")
            return StatusLineBridge.Run();
        // The `ringside` command for agents (the Windows ringside.exe shim and the macOS/Linux script call this).
        bool controls = RequestsControls(args);
        if (args.Length > 0 && args[0] == "--cli" && !controls)
        {
            Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            return AgentCli.Run(args[1..], Console.Out, Console.Error, DateTimeOffset.UtcNow);
        }
        if (args.Length > 0 && args[0] == "--mcp")
        {
            bool sessions = args.Length == 2 && args[1] == "--sessions";
            if (args.Length != 1 && !sessions) return 2;
            Console.InputEncoding = Console.OutputEncoding = new System.Text.UTF8Encoding(false);
            return AssistantMcp.Run(Console.In, Console.Out, sessions);
        }

        // Must run before the UI: the installer calls back into the app through it on
        // install, update and uninstall.
        var velopack = VelopackApp.Build().SetAutoApplyOnStartup(false);
        // Only Windows has an uninstaller; macOS and Linux clean up from Settings instead.
        if (OperatingSystem.IsWindows())
            velopack = velopack.OnBeforeUninstallFastCallback(_ => Cleanup.Run(quitRunningCopy: true));
        if (!Paths.FixturesOnly) velopack.Run();

        // Send the launch request to the current desktop instance.
        if (!SingleInstance.Claim())
        {
            bool signaled = SingleInstance.Signal(controls ? SingleInstance.ControlsCommand : "activate");
            return controls && !signaled ? 1 : 0;
        }

        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args, Avalonia.Controls.ShutdownMode.OnExplicitShutdown);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .With(new FontManagerOptions { DefaultFamilyName = "fonts:Inter#Inter" })
            // A menu bar app on macOS: no Dock icon, no app menu of its own.
            .With(new MacOSPlatformOptions { ShowInDock = false, DisableDefaultApplicationMenuItems = true })
            .With(new Win32PlatformOptions { OverlayPopups = false })
            // Matches StartupWMClass in the AppImage's desktop file, so docks group it right.
            .With(new X11PlatformOptions { WmClass = "Ringside" })
            .LogToTrace();
}
