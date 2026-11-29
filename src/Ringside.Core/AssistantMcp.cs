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
    static readonly (string Name, string Description)[] Tools =
    [
        ("list_providers", "Lists the local usage adapters and whether each can share session metadata."),
        ("get_usage", "Returns Claude and Codex usage windows from the most recent desktop poll. Stale readings omit usage numbers."),
        ("list_sessions", "Lists opted-in Codex session IDs and log write times and recently observed local Claude Code terminal IDs and observation times.")
    ];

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
                        serverInfo = new { name = "ringside", version = "1.0.0" },
                        capabilities = new { tools = new { } }
                    });
                }
                else if (name == "ping") Reply(id, new { });
                else if (!ready) Error(responseId, -32600, "Complete initialization first");
                else if (name == "tools/list")
                    Reply(id, new { tools = Tools.Select(t => new
                    {
                        name = t.Name, description = t.Description, inputSchema = EmptySchema,
                        annotations = new { readOnlyHint = true, destructiveHint = false, openWorldHint = false }
                    }) });
                else if (name == "tools/call")
                {
                    if (parameters.ValueKind != JsonValueKind.Object ||
                        !parameters.TryGetProperty("name", out var toolName) || toolName.ValueKind != JsonValueKind.String ||
                        (parameters.TryGetProperty("arguments", out var args) &&
                         (args.ValueKind != JsonValueKind.Object || args.EnumerateObject().Any())))
                    { Error(responseId, -32602, "Expected a tool name and no arguments"); continue; }
                    var tool = toolName.GetString();
                    object? value = tool switch
                    {
                        "list_providers" => AssistantCache.Providers(allowSessions && sessionSetting(), claudeSessions?.IsConsented() == true),
                        "get_usage" => AssistantCache.GetUsage(clock(), readCache),
                        "list_sessions" => AssistantCache.GetSessions(clock(), allowSessions && sessionSetting(), readCache,
                            claudeSessions?.Read(clock()) is { Status: not "disabled" } observed ? observed : null),
                        _ => null
                    };
                    if (value is null) { Error(responseId, -32602, "Unknown tool"); continue; }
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
