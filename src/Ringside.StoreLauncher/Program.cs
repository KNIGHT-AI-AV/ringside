using System.Diagnostics;

namespace Ringside.StoreLauncher;

internal static class Program
{
    public static int Main(string[] args)
    {
        // WindowsApps activation keeps the invoked alias in argv[0], even though
        // all three aliases target this same console executable.
        var alias = Path.GetFileName(Environment.GetCommandLineArgs()[0]);
        var executable = alias.ToLowerInvariant() switch
        {
            "ringside.exe" => Path.Combine("cli", "ringside.exe"),
            "ringside-statusline-store.exe" => "ringside-statusline.exe",
            _ => "Ringside.exe",
        };
        var start = new ProcessStartInfo(Path.Combine(AppContext.BaseDirectory, executable))
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
        };
        foreach (var arg in args) start.ArgumentList.Add(arg);

        using var child = Process.Start(start);
        if (child is null) return 3;
        using var stdout = Console.OpenStandardOutput();
        using var stderr = Console.OpenStandardError();
        var output = child.StandardOutput.BaseStream.CopyToAsync(stdout);
        var errors = child.StandardError.BaseStream.CopyToAsync(stderr);
        // A long-lived MCP client's input may remain open after its child exits.
        // Copy on a background thread so it never delays the child's exit status.
        var destination = child.StandardInput.BaseStream;
        _ = Task.Run(() => ForwardInput(destination));
        child.WaitForExit();
        Task.WhenAll(output, errors).GetAwaiter().GetResult();
        return child.ExitCode;
    }

    private static async Task ForwardInput(Stream destination)
    {
        using var input = Console.OpenStandardInput();
        using (destination)
        {
            try
            {
                var buffer = new byte[4096];
                int count;
                while ((count = await input.ReadAsync(buffer)) != 0)
                {
                    await destination.WriteAsync(buffer.AsMemory(0, count));
                    await destination.FlushAsync();
                }
            }
            catch (IOException) { /* The child can exit before consuming all input. */ }
        }
    }
}
