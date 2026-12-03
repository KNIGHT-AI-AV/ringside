using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Ringside.Tests;

/// <summary>When Claude has no usable reading, Ringside says what it actually found on this computer.</summary>
public sealed class ClaudeReasonTests : IDisposable
{
    static readonly DateTimeOffset Now = new(2026, 11, 30, 18, 0, 0, TimeSpan.Zero);
    readonly string _dir = Path.Combine(Path.GetTempPath(), "ringside-reason-" + Guid.NewGuid().ToString("N"));

    public ClaudeReasonTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    string Path_(string name) => Path.Combine(_dir, name);

    string Write(string name, string text)
    {
        File.WriteAllText(Path_(name), text);
        return Path_(name);
    }

    [Fact]
    public void No_log_and_no_feed_says_nothing_was_found_here()
    {
        var s = new ClaudeSource(Path_("missing-log.json"), Path_("missing-feed.json")).Read(Now);

        Assert.Empty(s.Windows);
        Assert.Equal(SourceGap.NoLocalSource, s.Gap);
        Assert.Equal(ClaudeSource.NoSourceText, s.Note);
        Assert.Empty(s.Source);
    }

    [Theory]
    [InlineData("""{"version":2,"samples":[]}""")]
    [InlineData("""{"samples":[{"t":1764525600000,"org":"a","u":{}}]}""")]
    [InlineData("not json")]
    public void A_log_without_readable_limits_is_named_as_such(string content)
    {
        var log = Write("plan-usage-history.json", content);
        var s = new ClaudeSource(log, Path_("missing-feed.json")).Read(Now);

        Assert.Empty(s.Windows);
        Assert.Equal(SourceGap.DesktopLogUnreadable, s.Gap);
        Assert.Equal(ClaudeSource.LogUnreadableText, s.Note);
        Assert.Empty(s.Source);
    }

    [Fact]
    public void A_feed_without_limits_is_named_when_there_is_no_log()
    {
        var feed = Write("claude-statusline.json", $$"""{"updated":{{Now.AddMinutes(-1).ToUnixTimeSeconds()}}}""");
        var s = new ClaudeSource(Path_("missing-log.json"), feed).Read(Now);

        Assert.Empty(s.Windows);
        Assert.Equal(SourceGap.ClaudeCodeFeedUnreadable, s.Gap);
        Assert.Equal(ClaudeSource.FeedUnreadableText, s.Note);
        Assert.Empty(s.Source);
    }

    [Fact]
    public void A_usable_reading_carries_no_gap()
    {
        var feed = Write("claude-statusline.json", $$$"""
            {"updated":{{{Now.AddMinutes(-1).ToUnixTimeSeconds()}}},
             "five_hour":{"used_percentage":12,"resets_at":{{{Now.AddHours(2).ToUnixTimeSeconds()}}}}}
            """);
        var s = new ClaudeSource(Path_("missing-log.json"), feed).Read(Now);

        Assert.Single(s.Windows);
        Assert.Equal(SourceGap.None, s.Gap);
    }

    [Fact]
    public void The_same_source_clears_its_reason_once_limits_arrive()
    {
        var feedPath = Path_("claude-statusline.json");
        var source = new ClaudeSource(Path_("missing-log.json"), feedPath);
        Assert.Equal(SourceGap.NoLocalSource, source.Read(Now).Gap);

        File.WriteAllText(feedPath, $$"""{"updated":{{Now.ToUnixTimeSeconds()}}}""");
        File.SetLastWriteTimeUtc(feedPath, Now.UtcDateTime.AddSeconds(-30));
        Assert.Equal(SourceGap.ClaudeCodeFeedUnreadable, source.Read(Now).Gap);

        File.WriteAllText(feedPath, $$$"""
            {"updated":{{{Now.ToUnixTimeSeconds()}}},"five_hour":{"used_percentage":30,"resets_at":{{{Now.AddHours(1).ToUnixTimeSeconds()}}}}}
            """);
        File.SetLastWriteTimeUtc(feedPath, Now.UtcDateTime);
        var ready = source.Read(Now);
        Assert.Equal(SourceGap.None, ready.Gap);
        Assert.Equal(30, Assert.Single(ready.Windows).Percent);
    }

    [Fact]
    public void An_empty_log_beside_a_usable_feed_has_no_reason()
    {
        var log = Write("plan-usage-history.json", """{"samples":[]}""");
        var feed = Write("claude-statusline.json", $$$"""
            {"updated":{{{Now.ToUnixTimeSeconds()}}},"seven_day":{"used_percentage":5,"resets_at":{{{Now.AddDays(2).ToUnixTimeSeconds()}}}}}
            """);
        var s = new ClaudeSource(log, feed).Read(Now);
        Assert.Equal(SourceGap.None, s.Gap);
        Assert.Single(s.Windows);

        var state = AssistantCache.Capture(Now, s, Snapshot.Empty("Codex", "Waiting for a Codex reply", ""), null);
        Assert.Null(state.Claude.Reason);
        var claude = Providers(JsonSerializer.SerializeToUtf8Bytes(state, AssistantCache.Json))[0];
        Assert.Equal("fresh", claude.GetProperty("status").GetString());
        Assert.False(claude.TryGetProperty("reason", out _));
    }

    [Fact]
    public void When_both_files_exist_without_limits_the_app_log_is_named()
    {
        var log = Write("plan-usage-history.json", """{"samples":[]}""");
        var feed = Write("claude-statusline.json", $$"""{"updated":{{Now.ToUnixTimeSeconds()}}}""");
        // Both are facts about this computer; the app log is named first and its action mentions Claude Code too.
        var s = new ClaudeSource(log, feed).Read(Now);
        Assert.Equal(SourceGap.DesktopLogUnreadable, s.Gap);
        Assert.Contains("Live Claude limits", ClaudeSource.NextAction(s.Gap, claudeCodeLinked: true));
    }

    [Fact]
    public void Next_action_follows_the_reason_and_the_Claude_Code_link()
    {
        Assert.Contains("Live Claude limits", ClaudeSource.NextAction(SourceGap.NoLocalSource, claudeCodeLinked: false));
        Assert.Contains("if your plan shows it", ClaudeSource.NextAction(SourceGap.NoLocalSource, claudeCodeLinked: false));
        Assert.Contains("Claude Code is linked", ClaudeSource.NextAction(SourceGap.NoLocalSource, claudeCodeLinked: true));
        Assert.Contains("Usage in Claude Desktop", ClaudeSource.NextAction(SourceGap.DesktopLogUnreadable, claudeCodeLinked: false));
        Assert.Contains("message in Claude Code", ClaudeSource.NextAction(SourceGap.ClaudeCodeFeedUnreadable, claudeCodeLinked: true));
        // Every reason has its own action, and none of them is empty.
        var all = Enum.GetValues<SourceGap>().SelectMany(g => new[] { true, false }.Select(l => ClaudeSource.NextAction(g, l)));
        Assert.All(all, text => Assert.False(string.IsNullOrWhiteSpace(text)));
    }

    [Fact]
    public void Widget_notes_stay_short_enough_for_the_pill()
    {
        foreach (var note in new[] { ClaudeSource.NoSourceText, ClaudeSource.LogUnreadableText, ClaudeSource.FeedUnreadableText })
            Assert.InRange(note.Length, 1, 42);
    }

    [Fact]
    public void Assistants_receive_the_reason_code_and_old_caches_stay_compatible()
    {
        var empty = new ClaudeSource(Path_("missing-log.json"), Path_("missing-feed.json")).Read(Now);
        var codex = Snapshot.Empty("Codex", "Waiting for a Codex reply", "");
        var state = AssistantCache.Capture(Now, empty, codex, null);
        Assert.Equal("no_local_source", state.Claude.Reason);
        Assert.Null(state.Codex.Reason);

        byte[] written = JsonSerializer.SerializeToUtf8Bytes(state, AssistantCache.Json);
        var providers = Providers(written);
        Assert.Equal("unavailable", providers[0].GetProperty("status").GetString());
        Assert.Equal("no_local_source", providers[0].GetProperty("reason").GetString());
        Assert.False(providers[1].TryGetProperty("reason", out _));

        // A cache written by 2.0.8 has no reason; the reply keeps its old shape.
        var old = System.Text.Json.Nodes.JsonNode.Parse(written)!.AsObject();
        old["claude"]!.AsObject().Remove("reason");
        old["codex"]!.AsObject().Remove("reason");
        string oldJson = old.ToJsonString();
        Assert.DoesNotContain("reason", oldJson);
        Assert.False(Providers(System.Text.Encoding.UTF8.GetBytes(oldJson))[0].TryGetProperty("reason", out _));

        // A value Ringside never writes is not echoed to an assistant.
        old["claude"]!["reason"] = "C:\\Users\\PRIVATE";
        string tampered = old.ToJsonString();
        var reply = Providers(System.Text.Encoding.UTF8.GetBytes(tampered));
        Assert.False(reply[0].TryGetProperty("reason", out _));
        Assert.DoesNotContain("PRIVATE", reply[0].GetRawText());

        // 2.0.8 reads the 2.0.9 cache: the same schema, and the extra field is ignored.
        var roundTrip = JsonSerializer.Deserialize<AssistantCache.State>(written, AssistantCache.Json);
        Assert.Equal(AssistantCache.SchemaVersion, roundTrip!.SchemaVersion);
    }

    static JsonElement[] Providers(byte[] cache)
    {
        var json = JsonSerializer.SerializeToElement(AssistantCache.GetUsage(Now, () => new MemoryStream(cache)), AssistantCache.Json);
        return json.GetProperty("providers").EnumerateArray().ToArray();
    }
}
