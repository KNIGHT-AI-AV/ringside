using System;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;

namespace Ringside.Cli;

/// <summary>
/// `ringside` on Windows. It lives in the app's cli folder and passes its arguments to
/// Ringside.exe --cli, copying that output byte for byte and returning its exit code.
/// </summary>
public static class Program
{
    public static int Main(string[] args)
    {
        string app = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "Ringside.exe"));
        if (!File.Exists(app))
        {
            Console.Error.WriteLine("ringside: Ringside.exe was not found next to this command. Reinstall Ringside.");
            return 3;
        }
        var start = new ProcessStartInfo(app)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        // Only one-shot quota callbacks consume stdin. Preserve normal command behavior.
        start.RedirectStandardInput = args is ["--copilot-quota"] or ["--antigravity-statusline"];
        start.ArgumentList.Add("--cli");
        foreach (var a in args) start.ArgumentList.Add(a);
        using var child = Process.Start(start);
        if (child is null) return 3;
        if (start.RedirectStandardInput)
        {
            var destination = child.StandardInput.BaseStream;
            // The child enforces the size and time limits. Never wait for a producer
            // that keeps stdin open after the child rejected a disconnected callback.
            _ = Task.Run(async () =>
            {
                using (destination)
                {
                    try
                    {
                        using var input = Console.OpenStandardInput();
                        await input.CopyToAsync(destination);
                    }
                    catch (IOException) { /* Child already exited. */ }
                }
            });
        }
        using var stderr = Console.OpenStandardError();
        var errors = child.StandardError.BaseStream.CopyToAsync(stderr);
        using (var stdout = Console.OpenStandardOutput())
            child.StandardOutput.BaseStream.CopyTo(stdout);
        errors.GetAwaiter().GetResult();
        child.WaitForExit();
        return child.ExitCode;
    }
}
