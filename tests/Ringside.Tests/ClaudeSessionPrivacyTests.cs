using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using System.Threading;
using Xunit;

namespace Ringside.Tests;

public sealed class ClaudeSessionPrivacyTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 29, 18, 0, 0, TimeSpan.Zero);
    static readonly Guid First = Guid.Parse("adbbed22-d344-469c-86dd-92eb9fe88de3");
    static readonly Guid Second = Guid.Parse("87847757-7597-4ba0-8ec9-ac1713d05371");
    const string Initialize = """
        {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25"}}
        {"jsonrpc":"2.0","method":"notifications/initialized"}
        {"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"list_sessions"}}
        """;

    [Fact]
    public void Concurrent_observations_keep_only_four_expire_and_ignore_older_callbacks()
    {
        var dir = Directory.CreateTempSubdirectory("ringside-claude-privacy-");
        var owner = new ClaudeSessions(dir.FullName);
        try
        {
            var external = new ClaudeSessions(dir.FullName);
            var file = Path.Combine(dir.FullName, "claude-terminal-sessions.json");
            Worker(() => external.Observe(Payload(First), Now, Now));
            Assert.False(File.Exists(file));
            Assert.True(owner.SetEnabled(true));
            Thread[] workers =
            [
                new(() => external.Observe(Payload(First), Now.AddMinutes(-2), Now)),
                new(() => external.Observe(Payload(Second), Now.AddMinutes(-1), Now))
            ];
            foreach (var worker in workers) worker.Start();
            foreach (var worker in workers) Assert.True(worker.Join(TimeSpan.FromSeconds(5)));
            Worker(() =>
            {
                external.Observe(Payload(First), Now.AddMinutes(-10), Now);
                external.Observe("{\"session_id\":\"PRIVATE/PATH\"}", Now, Now);
                var initial = external.Read(Now);
                Assert.Equal(new[] { Second, First }, initial.Entries.Select(r => r.Id).ToArray());
                Assert.Equal(Now.AddMinutes(-2), initial.Entries[1].ObservedAt);
                for (int i = 0; i < 8; i++) external.Observe(Payload(Guid.NewGuid()), Now, Now);
                Assert.Equal(4, external.Read(Now).Entries.Length);
                Assert.Empty(external.Read(Now.AddHours(24)).Entries);
            });
            Assert.DoesNotContain("PRIVATE", File.ReadAllText(file));
            owner.Prune(Now.AddHours(24));
            Assert.Equal("[]", File.ReadAllText(file));
            Assert.True(owner.SetEnabled(false));
            Assert.False(File.Exists(file));
            Worker(() =>
            {
                external.Observe(Payload(First), Now, Now);
                Assert.Equal("disabled", external.Read(Now).Status);
            });
            Assert.False(File.Exists(file));
        }
        finally { owner.SetEnabled(false); dir.Delete(recursive: true); }
    }

    [Fact]
    public void Mcp_respects_client_flag_and_claude_permission_independently_of_codex()
    {
        var dir = Directory.CreateTempSubdirectory("ringside-claude-mcp-");
        var owner = new ClaudeSessions(dir.FullName);
        try
        {
            var external = new ClaudeSessions(dir.FullName);
            Assert.True(owner.SetEnabled(true));
            Worker(() => external.Observe(Payload(First), Now, Now));
            Worker(() =>
            {
                var denied = Call(external, false);
                Assert.Equal("disabled", denied.GetProperty("claude_status").GetString());
                Assert.Empty(denied.GetProperty("claude_sessions").EnumerateArray());
                var allowed = Call(external, true);
                Assert.Equal("disabled", allowed.GetProperty("status").GetString());
                Assert.Equal("fresh", allowed.GetProperty("claude_status").GetString());
                var row = Assert.Single(allowed.GetProperty("claude_sessions").EnumerateArray());
                Assert.Equal(First, row.GetProperty("id").GetGuid());
                Assert.Equal(new[] { "id", "observed_at" }, row.EnumerateObject().Select(field => field.Name).ToArray());
            });
            Assert.True(owner.SetEnabled(false));
            Worker(() =>
            {
                var revoked = Call(external, true);
                Assert.Equal("disabled", revoked.GetProperty("claude_status").GetString());
                Assert.Empty(revoked.GetProperty("claude_sessions").EnumerateArray());
            });
        }
        finally { owner.SetEnabled(false); dir.Delete(recursive: true); }
    }

    [Fact]
    public void A_store_path_that_cannot_be_written_never_grants_permission()
    {
        var dir = Directory.CreateTempSubdirectory("ringside-claude-blocked-");
        try
        {
            var owner = new ClaudeSessions(dir.FullName);
            Directory.CreateDirectory(Path.Combine(dir.FullName, "claude-terminal-sessions.json"));
            Assert.False(owner.SetEnabled(true));
            Worker(() => Assert.Equal("disabled", owner.Read(Now).Status));
        }
        finally { dir.Delete(recursive: true); }
    }

    static string Payload(Guid id) =>
        JsonSerializer.Serialize(new { session_id = id, transcript_path = "PRIVATE_PATH", session_name = "PRIVATE_TITLE", prompt = "PRIVATE_PROMPT" });

    static JsonElement Call(ClaudeSessions store, bool sessions)
    {
        using var input = new StringReader(Initialize);
        using var output = new StringWriter();
        Assert.Equal(0, AssistantMcp.Run(input, output, sessions, () => Now,
            () => throw new InvalidOperationException("Codex cache not opted in"), () => false, store));
        Assert.DoesNotContain("PRIVATE", output.ToString());
        using var reply = JsonDocument.Parse(output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries)[1]);
        return reply.RootElement.GetProperty("result").GetProperty("structuredContent").Clone();
    }

    static void Worker(Action action)
    {
        Exception? failure = null;
        var thread = new Thread(() =>
        {
            try { action(); }
            catch (Exception e) { failure = e; }
        });
        thread.Start();
        Assert.True(thread.Join(TimeSpan.FromSeconds(5)));
        if (failure is not null) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(failure).Throw();
    }
}
