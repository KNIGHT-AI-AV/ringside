using System;
using System.IO;
using System.Linq;
using Xunit;

namespace Ringside.Tests;

[CollectionDefinition(nameof(OfflineFixtureTests), DisableParallelization = true)]
public sealed class OfflineFixtureCollection { }

[Collection(nameof(OfflineFixtureTests))]
public sealed class OfflineFixtureTests
{
    [Fact]
    public void Fixture_mode_rejects_missing_and_relative_roots_before_any_callback()
    {
        var mode = Environment.GetEnvironmentVariable("RINGSIDE_FIXTURES_ONLY");
        var data = Environment.GetEnvironmentVariable("RINGSIDE_DATA");
        try
        {
            Environment.SetEnvironmentVariable("RINGSIDE_FIXTURES_ONLY", "1");
            foreach (var invalid in new[] { null, "relative" })
            {
                Environment.SetEnvironmentVariable("RINGSIDE_DATA", invalid);
                Assert.False(Paths.FixturesOnly);
                Assert.Equal(2, StatusLineBridge.Run());
            }
        }
        finally
        {
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", data);
            Environment.SetEnvironmentVariable("RINGSIDE_FIXTURES_ONLY", mode);
        }
    }

    [Fact]
    public void Fixture_mode_reads_only_the_explicit_tree()
    {
        string[] keys = ["RINGSIDE_DATA", "RINGSIDE_FIXTURES_ONLY", "CODEX_HOME", "CLAUDE_CONFIG_DIR"];
        var previous = keys.Select(Environment.GetEnvironmentVariable).ToArray();
        var temp = Directory.CreateTempSubdirectory("ringside-fixtures-");
        try
        {
            string data = Path.Combine(temp.FullName, "data");
            var outside = Directory.CreateDirectory(Path.Combine(temp.FullName, "other"));
            outside.CreateSubdirectory("sessions");
            Environment.SetEnvironmentVariable("RINGSIDE_DATA", data);
            Environment.SetEnvironmentVariable("RINGSIDE_FIXTURES_ONLY", "1");
            Environment.SetEnvironmentVariable("CODEX_HOME", outside.FullName);
            Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", outside.FullName);
            Assert.False(new CodexSource().SessionsFound);
            Assert.False(ClaudeCodeHook.ClaudeCodeFound);
            var now = DateTimeOffset.UtcNow;
            var decoy = outside.CreateSubdirectory(Path.Combine(".grok", "logs"));
            var log = Path.Combine(decoy.FullName, "unified.jsonl");
            File.WriteAllText(log, "decoy");
            var grok = new GrokBuildSource(data, outside.FullName, customHome: false);
            Assert.True(grok.SetEnabled(true, now));
            Assert.Equal(Path.Combine(data, ".grok", "logs", "unified.jsonl"), grok.LogPath);
            Assert.Equal(ProviderState.Waiting, grok.Read().State);
            Assert.True(new AntigravityBridge(Paths.Data).Connect());
            Assert.True(new GeminiSnapshot(Paths.Data).TrySave("41", null, now, out _));
            Assert.Equal("decoy", File.ReadAllText(log));
            Assert.Single(outside.EnumerateFiles("*", SearchOption.AllDirectories));
            var desktop = Directory.CreateDirectory(Path.Combine(data, "Claude"));
            File.WriteAllText(Path.Combine(desktop.FullName, "plan-usage-history.json"),
                $$$"""{"samples":[{"t":{{{now.ToUnixTimeMilliseconds()}}},"u":{"fh":22}}]}""");
            Directory.CreateDirectory(Path.Combine(data, "codex", "sessions"));
            Directory.CreateDirectory(Path.Combine(data, "claude-code"));
            var detected = Detection.Scan();
            Assert.True(detected.ClaudeDesktop && detected.ClaudeCode && detected.Codex);
            Assert.Equal(22, Assert.Single(new ClaudeSource().Read(now).Windows).Percent);
            File.WriteAllText(Paths.StatusLineFeed,
                $$$"""{"updated":{{{now.AddSeconds(1).ToUnixTimeSeconds()}}},"seven_day":{"used_percentage":61}}""");
            Assert.Equal(61, Assert.Single(new ClaudeSource().Read(now.AddSeconds(2)).Windows).Percent);
        }
        finally
        {
            for (int i = 0; i < keys.Length; ++i) Environment.SetEnvironmentVariable(keys[i], previous[i]);
            temp.Delete(recursive: true);
        }
    }
}
