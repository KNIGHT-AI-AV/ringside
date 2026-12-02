using System;
using System.IO;
using System.Linq;
using System.Text.Json;
using Xunit;

namespace Ringside.Tests;

public sealed class AssistantMcpTests
{
    static readonly DateTimeOffset Now = new(2026, 11, 29, 18, 0, 0, TimeSpan.Zero);
    const string Initialize = """
        {"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-11-25","capabilities":{},"clientInfo":{"name":"test","version":"1"}}}
        {"jsonrpc":"2.0","method":"notifications/initialized"}
        """;

    [Fact]
    public void Existing_adapters_feed_both_providers_and_only_approved_session_fields()
    {
        var dir = Directory.CreateTempSubdirectory("ringside-mcp-fixture-");
        try
        {
            var id = Guid.Parse("adbbed22-d344-469c-86dd-92eb9fe88de3");
            var session = Path.Combine(dir.FullName, $"rollout-2026-11-29T17-55-00-{id:D}.jsonl");
            long reset = Now.AddHours(2).ToUnixTimeSeconds();
            File.WriteAllText(session, $$$$"""
                {"timestamp":"{{{{Now:O}}}}","type":"event_msg","payload":{"type":"user_message","message":"PRIVATE_PROMPT"}}
                {"timestamp":"{{{{Now:O}}}}","type":"event_msg","payload":{"type":"token_count","rate_limits":{"primary":{"used_percent":41,"window_minutes":300,"resets_at":{{{{reset}}}}},"plan_type":"PRIVATE_PLAN"}}}
                """ + "\n");
            File.SetLastWriteTimeUtc(session, Now.UtcDateTime);
            string feed = Path.Combine(dir.FullName, "claude-statusline.json");
            File.WriteAllText(feed, $$"""
                {"updated":{{Now.ToUnixTimeSeconds()}},"five_hour":{"used_percentage":27,"resets_at":{{reset}}},"email":"PRIVATE_EMAIL"}
                """);
            var codex = new CodexSource(dir.FullName);
            var claude = new ClaudeSource(Path.Combine(dir.FullName, "absent"), feed);
            var state = AssistantCache.Capture(Now, claude.Read(Now), codex.Read(Now, true), codex.Sessions);
            byte[] cache = JsonSerializer.SerializeToUtf8Bytes(state, AssistantCache.Json);
            var responses = Run(Call(2, "get_usage") + "\n" + Call(3, "list_sessions"),
                () => new MemoryStream(cache), allowSessions: true, sessionSetting: () => true, sessionStore: new(dir.FullName));

            Assert.Equal("2025-11-25", responses[0].GetProperty("result").GetProperty("protocolVersion").GetString());
            var providers = Value(responses[1]).GetProperty("providers");
            Assert.Equal("claude", providers[0].GetProperty("provider").GetString());
            Assert.Equal(27, providers[0].GetProperty("windows")[0].GetProperty("used_percent").GetDouble());
            Assert.Equal("codex", providers[1].GetProperty("provider").GetString());
            Assert.Equal(41, providers[1].GetProperty("windows")[0].GetProperty("used_percent").GetDouble());
            var sessions = Value(responses[2]);
            Assert.Equal("disabled", sessions.GetProperty("claude_status").GetString());
            var entry = Assert.Single(sessions.GetProperty("sessions").EnumerateArray());
            Assert.Equal(new[] { "id", "last_log_write_at" }, entry.EnumerateObject().Select(p => p.Name));
            Assert.Equal(id, entry.GetProperty("id").GetGuid());
            Assert.Equal(Now, entry.GetProperty("last_log_write_at").GetDateTimeOffset());
            Assert.DoesNotContain("PRIVATE_", System.Text.Encoding.UTF8.GetString(cache));
            Assert.All(responses, item => Assert.DoesNotContain("PRIVATE_", item.GetRawText()));

            codex.Read(Now, collectSessions: false);
            Assert.Null(codex.Sessions);
        }
        finally { dir.Delete(recursive: true); }
    }

    [Fact]
    public void Session_access_requires_both_flags_and_checks_persisted_permission_on_every_call()
    {
        int reads = 0, permissionChecks = 0;
        Stream Read()
        {
            reads++;
            return Cache(DateTimeOffset.FromUnixTimeSeconds(1));
        }

        var defaultClient = Value(Run(Call(2, "list_sessions"), Read, false, () => true)[1]);
        Assert.Equal("disabled", defaultClient.GetProperty("status").GetString());
        var optedIn = Run(Call(2, "list_sessions") + "\n" + Call(3, "list_sessions"), Read, true,
            () => ++permissionChecks == 1);
        Assert.Equal("stale", Value(optedIn[1]).GetProperty("status").GetString());
        Assert.Equal("disabled", Value(optedIn[2]).GetProperty("status").GetString());
        Assert.Equal(1, reads);
    }

    [Fact]
    public void Usage_distinguishes_cache_access_errors_and_provider_freshness()
    {
        AssertCache("permission_denied", () => throw new UnauthorizedAccessException("PRIVATE_PATH"));
        AssertCache("unavailable", () => throw new FileNotFoundException());
        AssertCache("error", () => new MemoryStream("broken"u8.ToArray()));
        AssertCache("stale", () => Cache(Now.AddMinutes(-2)));

        var usage = new AssistantCache.Usage(Now.AddMinutes(-1), Now.AddMinutes(4),
            [new("5-hour", 25, Now.AddSeconds(-1), ResetKind.Exact, false)]);
        var both = Value(Run(Call(2, "get_usage"), () => Cache(Now, usage, usage with { FreshUntil = Now }))[1])
            .GetProperty("providers");
        Assert.Equal("reset_elapsed", both[0].GetProperty("status").GetString());
        Assert.Equal(JsonValueKind.Null, both[0].GetProperty("windows")[0].GetProperty("used_percent").ValueKind);
        Assert.Equal("stale", both[1].GetProperty("status").GetString());
        Assert.False(both[1].TryGetProperty("windows", out _));

        var isolated = Value(Run(Call(2, "get_usage"), () => Cache(Now, usage with { ReadFailed = true },
            usage with { Windows = [new("Weekly", 40, Now.AddMinutes(4), ResetKind.Exact, false)] }))[1])
            .GetProperty("providers");
        Assert.Equal("error", isolated[0].GetProperty("status").GetString());
        Assert.Equal("fresh", isolated[1].GetProperty("status").GetString());
    }

    [Fact]
    public void Protocol_lists_read_only_tools_and_recovers_after_invalid_messages()
    {
        var replies = Run("PRIVATE_INVALID\n" + new string('x', 70 * 1024) + "\n" +
            "{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}\n" +
            Call(3, "unknown"), () => throw new InvalidOperationException("Unexpected cache read"));
        Assert.Equal(-32700, replies[1].GetProperty("error").GetProperty("code").GetInt32());
        Assert.DoesNotContain("PRIVATE_", replies[1].GetRawText());
        Assert.Equal(-32600, replies[2].GetProperty("error").GetProperty("code").GetInt32());
        var tools = replies[3].GetProperty("result").GetProperty("tools").EnumerateArray().ToArray();
        Assert.Equal(new[] { "list_providers", "get_usage", "list_sessions" }, tools.Select(t => t.GetProperty("name").GetString()));
        Assert.All(tools, tool => Assert.True(tool.GetProperty("annotations").GetProperty("readOnlyHint").GetBoolean()));
        Assert.Equal(-32602, replies[4].GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public void Server_reports_its_real_version_and_tools_carry_titles_and_output_schemas()
    {
        var replies = Run("{\"jsonrpc\":\"2.0\",\"id\":2,\"method\":\"tools/list\"}", () => Cache(Now));
        var info = replies[0].GetProperty("result").GetProperty("serverInfo");
        Assert.Equal("ringside", info.GetProperty("name").GetString());
        Assert.Equal("Ringside", info.GetProperty("title").GetString());
        Assert.Equal(AgentCli.Version, info.GetProperty("version").GetString());
        Assert.All(replies[1].GetProperty("result").GetProperty("tools").EnumerateArray(), tool =>
        {
            Assert.False(string.IsNullOrEmpty(tool.GetProperty("title").GetString()));
            Assert.Equal("object", tool.GetProperty("outputSchema").GetProperty("type").GetString());
            Assert.True(tool.GetProperty("annotations").GetProperty("idempotentHint").GetBoolean());
        });
    }

    [Fact]
    public void Arguments_on_a_no_argument_tool_are_a_readable_tool_error_not_a_protocol_error()
    {
        var replies = Run(
            """{"jsonrpc":"2.0","id":2,"method":"tools/call","params":{"name":"get_usage","arguments":{"provider":"claude"}}}""" + "\n" +
            """{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"get_usage","arguments":{}}}""" + "\n" +
            """{"jsonrpc":"2.0","id":4,"method":"tools/call","params":{"name":"nope","arguments":{"x":1}}}""",
            () => Cache(Now));
        var bad = replies[1].GetProperty("result");
        Assert.True(bad.GetProperty("isError").GetBoolean());
        Assert.Contains("takes no arguments", bad.GetProperty("content")[0].GetProperty("text").GetString());
        Assert.False(replies[2].GetProperty("result").TryGetProperty("isError", out _));
        Assert.Equal(-32602, replies[3].GetProperty("error").GetProperty("code").GetInt32());
    }

    [Fact]
    public void Every_structured_result_conforms_to_its_declared_output_schema()
    {
        var fresh = new AssistantCache.Usage(Now.AddMinutes(-1), Now.AddMinutes(4),
            [new("5-hour", 25, Now.AddHours(2), ResetKind.Exact, false), new("Weekly", 60, null, ResetKind.None, false)]);
        var stale = fresh with { FreshUntil = Now.AddMinutes(-1) };
        var missing = new AssistantCache.Usage(null, null, [], Reason: "no_local_source");
        Func<Stream>[] caches =
        [
            () => Cache(Now, fresh, fresh), () => Cache(Now, stale, fresh), () => Cache(Now, missing, fresh with { ReadFailed = true }),
            () => Cache(Now.AddMinutes(-2)), () => throw new UnauthorizedAccessException(), () => new MemoryStream("broken"u8.ToArray()),
        ];
        int checkedResults = 0;
        var dir = Directory.CreateTempSubdirectory("ringside-mcp-schema-");
        try
        {
        foreach (var cache in caches)
            foreach (var allow in new[] { false, true })
            {
                var replies = Run(Call(2, "list_providers") + "\n" + Call(3, "get_usage") + "\n" + Call(4, "list_sessions"),
                    cache, allowSessions: allow, sessionSetting: () => allow, sessionStore: new(dir.FullName));
                string[] tools = ["list_providers", "get_usage", "list_sessions"];
                for (int i = 0; i < tools.Length; i++)
                {
                    var schema = JsonSerializer.SerializeToElement(AssistantMcp.OutputSchema(tools[i]));
                    var errors = Validate(Value(replies[i + 1]), schema, tools[i]);
                    Assert.True(errors.Count == 0, string.Join("\n", errors));
                    checkedResults++;
                }
            }
        }
        finally { dir.Delete(recursive: true); }
        Assert.Equal(36, checkedResults);
    }

    // A small JSON Schema subset (type, required, properties, items): enough for the declared output schemas.
    static System.Collections.Generic.List<string> Validate(JsonElement value, JsonElement schema, string path)
    {
        var errors = new System.Collections.Generic.List<string>();
        if (schema.TryGetProperty("type", out var type))
        {
            var allowed = type.ValueKind == JsonValueKind.Array ? type.EnumerateArray().Select(t => t.GetString()).ToArray() : [type.GetString()];
            string actual = value.ValueKind switch
            {
                JsonValueKind.Object => "object", JsonValueKind.Array => "array", JsonValueKind.String => "string",
                JsonValueKind.Number => "number", JsonValueKind.True or JsonValueKind.False => "boolean", _ => "null"
            };
            if (!allowed.Contains(actual)) { errors.Add($"{path}: {actual} is not {string.Join("|", allowed)}"); return errors; }
        }
        if (value.ValueKind == JsonValueKind.Object)
        {
            if (schema.TryGetProperty("required", out var required))
                foreach (var name in required.EnumerateArray())
                    if (!value.TryGetProperty(name.GetString()!, out _)) errors.Add($"{path}: missing {name.GetString()}");
            if (schema.TryGetProperty("properties", out var properties))
                foreach (var p in properties.EnumerateObject())
                    if (value.TryGetProperty(p.Name, out var child)) errors.AddRange(Validate(child, p.Value, path + "." + p.Name));
        }
        if (value.ValueKind == JsonValueKind.Array && schema.TryGetProperty("items", out var items))
        {
            int i = 0;
            foreach (var item in value.EnumerateArray()) errors.AddRange(Validate(item, items, $"{path}[{i++}]"));
        }
        return errors;
    }

    static void AssertCache(string expected, Func<Stream> read)
    {
        var value = Value(Run(Call(2, "get_usage"), read)[1]);
        Assert.Equal(expected, value.GetProperty("cache_status").GetString());
        Assert.DoesNotContain("PRIVATE_", value.GetRawText());
        Assert.All(value.GetProperty("providers").EnumerateArray(), provider =>
        {
            Assert.Equal(expected, provider.GetProperty("status").GetString());
            Assert.False(provider.TryGetProperty("windows", out _));
        });
    }

    static MemoryStream Cache(DateTimeOffset collectedAt, AssistantCache.Usage? claude = null, AssistantCache.Usage? codex = null)
    {
        var missing = new AssistantCache.Usage(null, null, []);
        static AssistantCache.Usage WithObservations(AssistantCache.Usage usage) => usage with
        {
            Windows = usage.Windows.Select(w => w with
            {
                Observed = w.Observed ?? new Observation(usage.AsOf, (usage.FreshUntil - usage.AsOf) ?? TimeSpan.Zero,
                    ReadingSource.Unknown, ObservationBasis.Unknown)
            }).ToArray()
        };
        var state = new AssistantCache.State(collectedAt, WithObservations(claude ?? missing),
            WithObservations(codex ?? missing), [], AssistantCache.SchemaVersion);
        return new MemoryStream(JsonSerializer.SerializeToUtf8Bytes(state, AssistantCache.Json));
    }

    static string Call(int id, string name) =>
        $$$"""{"jsonrpc":"2.0","id":{{{id}}},"method":"tools/call","params":{"name":"{{{name}}}"}}""";

    static JsonElement[] Run(string requests, Func<Stream> read, bool allowSessions = false, Func<bool>? sessionSetting = null,
        ClaudeSessions? sessionStore = null)
    {
        using var input = new StringReader(Initialize + "\n" + requests);
        using var output = new StringWriter();
        Assert.Equal(0, AssistantMcp.Run(input, output, allowSessions, () => Now, read, sessionSetting, sessionStore));
        return output.ToString().Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(line =>
        {
            using var doc = JsonDocument.Parse(line);
            return doc.RootElement.Clone();
        }).ToArray();
    }

    static JsonElement Value(JsonElement result) => result.GetProperty("result").GetProperty("structuredContent");
}
