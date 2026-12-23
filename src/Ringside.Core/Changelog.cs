using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;

namespace Ringside;

/// <summary>Reads CHANGELOG.md, the one source for the release notes on GitHub and in the app.</summary>
public static partial class Changelog
{
    public sealed record Release(string Version, DateOnly? Date, IReadOnlyList<string> Changes);

    /// <summary>A piece of one change: plain, or strong where the file has **bold**.</summary>
    public readonly record struct Piece(string Text, bool Strong);

    public static IReadOnlyList<Release> Parse(string markdown)
    {
        var releases = new List<Release>();
        List<string>? changes = null;
        foreach (var raw in markdown.Split('\n'))
        {
            var line = raw.Trim();
            if (Heading().Match(line) is { Success: true } h)
            {
                changes = new List<string>();
                releases.Add(new(h.Groups[1].Value,
                    DateOnly.TryParseExact(h.Groups[2].Value, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null,
                    changes));
            }
            else if (line.StartsWith('#')) changes = changes is null || line.StartsWith("###") ? changes : null;
            else if (changes is null || line.Length == 0) continue;
            else if (line.StartsWith("- ")) changes.Add(line[2..].Trim());
            else if (changes.Count > 0 && raw.StartsWith(' ')) changes[^1] += " " + line; // a wrapped line
            else changes.Add(line);
        }
        return releases.Where(r => r.Changes.Count > 0).ToList();
    }

    /// <summary>Links become their text and code loses its marks; bold is kept as strong pieces.</summary>
    public static IReadOnlyList<Piece> Pieces(string change)
    {
        var plain = Link().Replace(change, "$1").Replace("`", "");
        var parts = plain.Split("**");
        return parts.Select((text, i) => new Piece(text, i % 2 == 1 && i < parts.Length - 1))
            .Where(p => p.Text.Length > 0).ToList();
    }

    [GeneratedRegex(@"^## (\d+(?:\.\d+)+)(?: \((\d{4}-\d{2}-\d{2})\))?$")] private static partial Regex Heading();
    [GeneratedRegex(@"\[([^\]]+)\]\([^)]+\)")] private static partial Regex Link();
}
