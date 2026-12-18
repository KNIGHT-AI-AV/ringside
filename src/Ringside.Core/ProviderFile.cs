using System;
using System.IO;
using System.Text.Json;
using System.Threading;

namespace Ringside;

internal static class ProviderFile
{
    internal const int MaxBytes = 64 * 1024;
    static readonly NamedWaitHandleOptions User = new() { CurrentUserOnly = true, CurrentSessionOnly = OperatingSystem.IsWindows() };

    internal static byte[]? Input(Stream stream)
    {
        var bytes = new byte[MaxBytes + 1];
        int n = stream.ReadAtLeast(bytes, bytes.Length, throwOnEndOfStream: false);
        return n is > 0 and <= MaxBytes ? bytes[..n] : null;
    }

    internal static bool Locked(string name, Func<bool> action)
    {
        try
        {
            using var mutex = new Mutex(false, name, User);
            try { if (!mutex.WaitOne(250)) return false; }
            catch (AbandonedMutexException) { }
            try { return action(); }
            finally { mutex.ReleaseMutex(); }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException or
            InvalidOperationException or PlatformNotSupportedException or WaitHandleCannotBeOpenedException)
        {
            return false;
        }
    }

    internal static void Write<T>(string path, T value, JsonSerializerOptions json)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            var options = new FileStreamOptions { Mode = FileMode.CreateNew, Access = FileAccess.Write, Share = FileShare.None };
            if (!OperatingSystem.IsWindows()) options.UnixCreateMode = UnixFileMode.UserRead | UnixFileMode.UserWrite;
            using (var output = new FileStream(temp, options)) JsonSerializer.Serialize(output, value, json);
            File.Move(temp, path, overwrite: true);
        }
        finally { File.Delete(temp); }
    }
}
