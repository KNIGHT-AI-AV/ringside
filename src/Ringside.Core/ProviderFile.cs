using System;
using System.IO;
using System.Text.Json;

namespace Ringside;

internal static class ProviderFile
{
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
