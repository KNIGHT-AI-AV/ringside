using System;
using System.Globalization;
using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Ringside;

/// <summary>Manual pooled quota only. Never read a Gemini file or start a client.</summary>
internal sealed class GeminiSnapshot(string directory)
{
    static readonly JsonSerializerOptions Json = new() { MaxDepth = 2, AllowDuplicateProperties = false, UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow };
    internal string FilePath => Path.Combine(directory, "gemini-cli-manual.json");
    sealed record Snapshot(decimal? RemainingPercent, DateTimeOffset SavedAt, DateTimeOffset? ResetAt);

    public ProviderUsage Read()
    {
        if (!File.Exists(FilePath)) return ProviderUsage.Off;
        try
        {
            using var input = new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
            if (input.Length > 1024) return ProviderUsage.Unavailable;
            var saved = JsonSerializer.Deserialize<Snapshot>(input, Json);
            if (saved?.RemainingPercent is not decimal percentage || percentage is < 0 or > 100 ||
                saved.SavedAt == default || saved.ResetAt <= saved.SavedAt) return ProviderUsage.Unavailable;
            return new(ProviderState.Available, [new("Pooled quota", saved.SavedAt, (double)(percentage / 100), null, saved.ResetAt)]);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            return ProviderUsage.Unavailable;
        }
    }

    public bool TrySave(string? remaining, string? reset, DateTimeOffset now, out string message)
    {
        remaining = remaining?.Trim();
        const NumberStyles style = NumberStyles.AllowDecimalPoint;
        if (remaining is not { Length: > 0 and <= 12 } ||
            (!decimal.TryParse(remaining, style, CultureInfo.CurrentCulture, out var percent) &&
             !decimal.TryParse(remaining, style, CultureInfo.InvariantCulture, out percent)) || percent is < 0 or > 100)
        {
            message = "Enter the percentage left, from 0 to 100, without a percent sign.";
            return false;
        }
        DateTimeOffset? end = null;
        if (!string.IsNullOrWhiteSpace(reset))
        {
            if (!DateTime.TryParseExact(reset.Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.None, out var local) ||
                TimeZoneInfo.Local.IsInvalidTime(local) || TimeZoneInfo.Local.IsAmbiguousTime(local) ||
                local.Year is 1 or 9999 || new DateTimeOffset(local) <= now)
            {
                message = "Use a future local reset in YYYY-MM-DD HH:mm format (24-hour), or leave it blank.";
                return false;
            }
            end = new DateTimeOffset(local);
        }
        try
        {
            ProviderFile.Write(FilePath, new Snapshot(percent, now, end), Json);
            message = "Saved on this computer.";
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            message = "Could not save this snapshot. Check folder permissions.";
            return false;
        }
    }

    public bool Delete()
    {
        try
        {
            if (File.Exists(FilePath)) File.Delete(FilePath);
            return true;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { return false; }
    }
}
