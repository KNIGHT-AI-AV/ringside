using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace Ringside;

/// <summary>A read-only, newline-delimited MCP host. This process never starts the desktop app.</summary>
internal static class AssistantMcp
{
    const int MaxMessageLength = 64 * 1024;
    const string LatestProtocol = "2025-11-25";
    static readonly string[] Protocols = ["2024-11-05", "2025-03-26", "2025-06-18", LatestProtocol];
    static readonly object EmptySchema = new { type = "object", properties = new { }, additionalProperties = false };
    static readonly string[] Nullable = ["string", "null"];

    // Output schemas describe every shape AssistantCache can return, so clients that validate
    // structuredContent (MCP 2025-06-18 and later) accept each reply. Fields that only some states
    // carry stay optional; values are typed but not enumerated, so a new status cannot break a client.
    static readonly object ProvidersSchema = new
    {
        type = "object",
        required = new[] { "providers" },
        properties = new
        {
            providers = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    required = new[] { "id", "usage", "sessions" },
                    properties = new { id = new { type = "string" }, usage = new { type = "boolean" }, sessions = new { type = "string" } }
                }
            }
        }
    };

    static readonly object WindowSchema = new
    {
        type = "object",
        required = new[] { "label", "status" },
        properties = new
        {
            label = new { type = "string" },
            status = new { type = "string" },
            used_percent = new { type = new[] { "number", "null" } },
            remaining_percent = new { type = new[] { "number", "null" } },
            resets_at = new { type = Nullable },
            reset_kind = new { type = "string" },
            as_of = new { type = Nullable },
            source = new { type = "string" },
            time_basis = new { type = "string" }
        }
    };

    static readonly object UsageSchema = new
    {
        type = "object",
        required = new[] { "cache_status", "providers" },
        properties = new
        {
            cache_status = new { type = "string" },
            providers = new
            {
                type = "array",
                items = new
                {
                    type = "object",
                    required = new[] { "provider", "status" },
                    properties = new
                    {
                        provider = new { type = "string" },
                        status = new { type = "string" },
                        reason = new { type = "string" },
                        as_of = new { type = Nullable },
                        windows = new { type = "array", items = WindowSchema },
                        window_statuses = new { type = "array", items = WindowSchema }
                    }
                }
            }
        }
    };

    static readonly object SessionRow = new
    {
        type = "object",
        required = new[] { "id" },
        properties = new { id = new { type = "string" }, last_log_write_at = new { type = "string" }, observed_at = new { type = "string" } }
    };

    static readonly object SessionsSchema = new
    {
        type = "object",
        required = new[] { "status", "provider", "claude_status", "claude_sessions" },
        properties = new
        {
            status = new { type = "string" },
            provider = new { type = "string" },
            claude_status = new { type = "string" },
            claude_sessions = new { type = "array", items = SessionRow },
            sessions = new { type = "array", items = SessionRow }
        }
    };

    static readonly (string Name, string Title, string Description, object Output)[] Tools =
    [
        ("list_providers", "List providers", "Lists the local usage adapters and whether each can share session metadata.", ProvidersSchema),
        ("get_usage", "Get usage", "Returns Claude and Codex usage windows from the most recent desktop poll. Stale readings omit usage numbers.", UsageSchema),
        ("list_sessions", "List sessions", "Lists opted-in Codex session IDs and log write times and recently observed local Claude Code terminal IDs and observation times.", SessionsSchema)
    ];

    internal static object OutputSchema(string tool) => Tools.Single(t => t.Name == tool).Output;

    internal static int Run(TextReader input, TextWriter output, bool allowSessions, Func<DateTimeOffset>? clock = null,
        Func<Stream>? readCache = null, Func<bool>? sessionSetting = null, ClaudeSessions? sessionStore = null)
    {
        clock ??= () => DateTimeOffset.UtcNow;
        sessionSetting ??= () => Settings.Load().ShareAssistantSessions;
        ClaudeSessions? claudeSessions = allowSessions ? sessionStore ?? new(Paths.Data) : null;
        bool initialized = false, ready = false;
        string? line;
        while ((line = ReadMessage(input, out bool tooLong)) is not null)
        {
            if (tooLong) { Error(null, -32600, "Request too large"); continue; }
            JsonDocument doc;
            try { doc = JsonDocument.Parse(line); }
            catch (JsonException) { Error(null, -32700, "Parse error"); continue; }
            using (doc)
            {
                var request = doc.RootElement;
                if (request.ValueKind != JsonValueKind.Object)
                { Error(null, -32600, "Invalid request"); continue; }
                bool hasId = request.TryGetProperty("id", out var id);
                JsonElement? responseId = hasId && id.ValueKind is JsonValueKind.String or JsonValueKind.Number ? id : null;
                if (!request.TryGetProperty("jsonrpc", out var rpc) || rpc.ValueKind != JsonValueKind.String || rpc.GetString() != "2.0" ||
                    !request.TryGetProperty("method", out var method) || method.ValueKind != JsonValueKind.String ||
                    (hasId && responseId is null))
                {
                    Error(responseId, -32600, "Invalid request");
                    continue;
                }
                var name = method.GetString();
                request.TryGetProperty("params", out var parameters);
                if (!hasId)
                {
                    if (initialized && name == "notifications/initialized") ready = true;
                    continue;
                }
                if (name == "initialize" && !initialized)
                {
                    if (parameters.ValueKind != JsonValueKind.Object || !parameters.TryGetProperty("protocolVersion", out var protocol) ||
                        protocol.ValueKind != JsonValueKind.String)
                    { Error(responseId, -32602, "Expected a protocol version"); continue; }
                    string version = protocol.GetString()!;
                    initialized = true;
                    Reply(id, new
                    {
                        protocolVersion = Protocols.Contains(version, StringComparer.Ordinal) ? version : LatestProtocol,
                        serverInfo = new { name = "ringside", title = "Ringside", version = AgentCli.Version, websiteUrl = "https://github.com/KNIGHT-AI-AV/ringside" },
                        capabilities = new { tools = new { } }
                    });
                }
                else if (name == "ping") Reply(id, new { });
                else if (!ready) Error(responseId, -32600, "Complete initialization first");
                else if (name == "tools/list")
                    Reply(id, new { tools = Tools.Select(t => new
                    {
                        name = t.Name, title = t.Title, description = t.Description, inputSchema = EmptySchema, outputSchema = t.Output,
                        annotations = new { title = t.Title, readOnlyHint = true, destructiveHint = false, idempotentHint = true, openWorldHint = false }
                    }) });
                else if (name == "tools/call")
                {
                    if (parameters.ValueKind != JsonValueKind.Object ||
                        !parameters.TryGetProperty("name", out var toolName) || toolName.ValueKind != JsonValueKind.String)
                    { Error(responseId, -32602, "Expected a tool name"); continue; }
                    var tool = toolName.GetString();
                    if (!Tools.Any(t => t.Name == tool)) { Error(responseId, -32602, "Unknown tool"); continue; }
                    // MCP 2025-11-25: bad arguments are a tool execution error the model can read and correct.
                    if (parameters.TryGetProperty("arguments", out var args) &&
                        (args.ValueKind != JsonValueKind.Object || args.EnumerateObject().Any()))
                    {
                        Reply(id, new { content = new[] { new { type = "text", text = $"{tool} takes no arguments. Call it again with an empty arguments object." } }, isError = true });
                        continue;
                    }
                    object? value = tool switch
                    {
                        "list_providers" => AssistantCache.Providers(allowSessions && sessionSetting(), claudeSessions?.IsConsented() == true),
                        "get_usage" => AssistantCache.GetUsage(clock(), readCache),
                        "list_sessions" => AssistantCache.GetSessions(clock(), allowSessions && sessionSetting(), readCache,
                            claudeSessions?.Read(clock()) ?? ClaudeSessions.Disabled),
                        _ => throw new InvalidOperationException("Tool table and dispatch disagree")
                    };
                    Reply(id, new
                    {
                        content = new[] { new { type = "text", text = JsonSerializer.Serialize(value, AssistantCache.Json) } },
                        structuredContent = JsonSerializer.SerializeToElement(value, AssistantCache.Json)
                    });
                }
                else Error(responseId, -32601, "Method not found");
            }
        }
        return 0;

        void Reply(JsonElement id, object result) => Write(new { jsonrpc = "2.0", id, result });
        void Error(JsonElement? id, int code, string message) => Write(new { jsonrpc = "2.0", id, error = new { code, message } });
        void Write(object reply)
        {
            output.WriteLine(JsonSerializer.Serialize(reply));
            output.Flush();
        }
    }

    static string? ReadMessage(TextReader input, out bool tooLong)
    {
        tooLong = false;
        var line = new StringBuilder();
        for (int c = input.Read(); c >= 0; c = input.Read())
        {
            if (c == '\n') return line.ToString();
            if (line.Length < MaxMessageLength) line.Append((char)c);
            else tooLong = true;
        }
        return line.Length == 0 && !tooLong ? null : line.ToString();
    }
}
