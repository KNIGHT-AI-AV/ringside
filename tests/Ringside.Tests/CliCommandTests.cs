using System;
using System.IO;
using Xunit;

namespace Ringside.Tests;

public sealed class CliCommandTests : IDisposable
{
    readonly string _home = Path.Combine(Path.GetTempPath(), "ringside-cli-" + Guid.NewGuid().ToString("N"));

    public CliCommandTests() => Directory.CreateDirectory(_home);

    public void Dispose()
    {
        try { Directory.Delete(_home, recursive: true); } catch (IOException) { }
    }

    const string Dir = @"C:\Users\me\AppData\Local\Ringside\current\cli";

    [Fact]
    public void Path_entries_are_added_once_and_removed_cleanly()
    {
        Assert.Equal(Dir, CliCommand.PathWith(null, Dir));
        Assert.Equal(@"%USERPROFILE%\bin;" + Dir, CliCommand.PathWith(@"%USERPROFILE%\bin;", Dir));
        string twice = CliCommand.PathWith(CliCommand.PathWith(@"C:\tools", Dir), Dir);
        Assert.Equal(@"C:\tools;" + Dir, twice);
        // Case, quotes and a trailing slash still count as the same folder.
        Assert.True(CliCommand.PathContains(@"C:\tools;""" + Dir.ToUpperInvariant() + @"\""", Dir));
        Assert.Equal(@"C:\tools;%USERPROFILE%\bin", CliCommand.PathWithout(@"C:\tools;" + Dir + @";%USERPROFILE%\bin", Dir));
        Assert.Equal("", CliCommand.PathWithout(Dir, Dir));
    }

    [Fact]
    public void The_unix_script_is_marked_quoted_and_passes_every_argument()
    {
        string script = CliCommand.ScriptFor("/Applications/Ringside.app/Contents/MacOS/Ringside");
        Assert.StartsWith("#!/bin/sh\n" + CliCommand.ScriptMarker + "\n", script);
        Assert.Contains("exec '/Applications/Ringside.app/Contents/MacOS/Ringside' --cli \"$@\"", script);
        Assert.Contains(@"'/home/o'""'""'neil/Ringside.AppImage'", CliCommand.ScriptFor("/home/o'neil/Ringside.AppImage"));
    }

    [Fact]
    public void Unix_enable_never_overwrites_a_ringside_it_did_not_write()
    {
        if (OperatingSystem.IsWindows()) return; // The Windows path edits the user registry; hosted acceptance covers it.
        string script = CliCommand.UnixScript(_home);
        Assert.True(CliCommand.Enable("/opt/Ringside", _home));
        Assert.True(CliCommand.IsEnabled(_home));
        CliCommand.Refresh("/new/place/Ringside.AppImage", _home);
        Assert.Contains("/new/place/Ringside.AppImage", File.ReadAllText(script));
        CliCommand.Disable(_home);
        Assert.False(File.Exists(script));
        File.WriteAllText(script, "#!/bin/sh\necho someone else\n");
        Assert.False(CliCommand.Enable("/opt/Ringside", _home));
        CliCommand.Disable(_home);
        Assert.Equal("#!/bin/sh\necho someone else\n", File.ReadAllText(script));
    }

    [Fact]
    public void Skill_install_writes_only_for_tools_present_and_uninstall_removes_only_its_own()
    {
        Environment.SetEnvironmentVariable("CLAUDE_CONFIG_DIR", null);
        Environment.SetEnvironmentVariable("CODEX_HOME", null);
        string claude = Path.Combine(_home, ".claude"), codex = Path.Combine(_home, ".codex");
        var o = new StringWriter();
        Assert.Equal(AgentCli.NoData, AgentCli.Run(new[] { "skill", "install" }, o, o, DateTimeOffset.UtcNow, null, _home));
        Assert.False(Directory.Exists(claude));

        Directory.CreateDirectory(claude);
        Assert.Equal(AgentCli.Fresh, AgentCli.Run(new[] { "skill", "install" }, o, o, DateTimeOffset.UtcNow, null, _home));
        string file = Path.Combine(claude, "skills", "ringside", "SKILL.md");
        string text = File.ReadAllText(file);
        Assert.StartsWith("---\nname: ringside\n", text);
        Assert.Contains(AgentCli.SkillMarker, text);
        Assert.Contains("`ringside skill`", text);
        Assert.False(Directory.Exists(codex)); // No Codex here, so nothing was created for it.

        Directory.CreateDirectory(Path.Combine(codex, "skills", "ringside"));
        string theirs = Path.Combine(codex, "skills", "ringside", "SKILL.md");
        File.WriteAllText(theirs, "---\nname: ringside\n---\nsomeone else's\n");
        AgentCli.Run(new[] { "skill", "install" }, o, o, DateTimeOffset.UtcNow, null, _home);
        Assert.Equal("---\nname: ringside\n---\nsomeone else's\n", File.ReadAllText(theirs));

        Assert.Equal(AgentCli.Fresh, AgentCli.Run(new[] { "skill", "uninstall" }, o, o, DateTimeOffset.UtcNow, null, _home));
        Assert.False(File.Exists(file));
        Assert.False(Directory.Exists(Path.GetDirectoryName(file)));
        Assert.True(File.Exists(theirs));
    }
}
