using System.Text.Json;
using System.Text.Json.Nodes;

namespace NativeScreen.Core;

/// <summary>
/// What the <c>--mcp</c> bridge answers while the app is not running (spec/06 ADR-121). Clients start every configured
/// server when a session opens and ask only for the handshake and the tool list, so the bridge answers those from
/// MCPTools.json and starts the app at the first <c>tools/call</c>. Before forwarding that call it replays the client's
/// <c>initialize</c> under <see cref="ReplayId"/>, so the app knows the client, and drops the app's answer to it.
/// </summary>
public sealed class McpHandshake(string instructions, JsonArray tools, string version)
{
    public static readonly string[] SupportedProtocolVersions = ["2025-06-18", "2025-03-26", "2024-11-05"];

    /// <summary>The id of the replayed initialize; the app's reply with this id is not passed to the client.</summary>
    public const string ReplayId = "nativescreen-bridge-initialize";

    private JsonObject? initialize;
    private bool initialized;

    /// <summary>The <c>initialize</c> result; the app's server sends the same one.</summary>
    public static JsonObject InitializeResult(JsonObject parameters, string instructions, string version)
    {
        var requested = parameters["protocolVersion"]?.GetValue<string>();
        return new JsonObject
        {
            ["protocolVersion"] = requested is not null && SupportedProtocolVersions.Contains(requested) ? requested : SupportedProtocolVersions[0],
            ["capabilities"] = new JsonObject { ["tools"] = new JsonObject { ["listChanged"] = false } },
            ["serverInfo"] = new JsonObject { ["name"] = "nativescreen", ["title"] = "Native Screen", ["version"] = version },
            ["instructions"] = instructions
        };
    }

    /// <summary>
    /// The reply to one line from the client, or <c>NeedsApp</c> when only the app can answer it (a tool call or a batch).
    /// A notification gets no reply (<c>Reply</c> is null).
    /// </summary>
    public (bool NeedsApp, string? Reply) Answer(string line)
    {
        JsonNode? node;
        try
        {
            node = JsonNode.Parse(line);
        }
        catch (JsonException)
        {
            return (false, Error(null, -32700, "Parse error"));
        }

        if (node is not JsonObject request)
        {
            return (node is JsonArray, null);
        }

        if (request["method"]?.GetValue<string>() is not { } method)
        {
            return (false, null);
        }

        var id = request["id"];
        var parameters = request["params"] as JsonObject ?? [];
        switch (method)
        {
            case "initialize":
                initialize = (JsonObject)request.DeepClone();
                return (false, Result(id, InitializeResult(parameters, instructions, version)));
            case "notifications/initialized":
                initialized = true;
                return (false, null);
            case "ping":
                return (false, Result(id, []));
            case "tools/list":
                return (false, Result(id, new JsonObject { ["tools"] = tools.DeepClone() }));
            case "resources/list":
                return (false, Result(id, new JsonObject { ["resources"] = new JsonArray() }));
            case "prompts/list":
                return (false, Result(id, new JsonObject { ["prompts"] = new JsonArray() }));
            case "tools/call":
                return (true, null);
            default:
                return (false, id is null ? null : Error(id, -32601, "Method not found: " + method));
        }
    }

    /// <summary>The lines to send the app before the call that started it.</summary>
    public IEnumerable<string> Replay()
    {
        if (initialize is null)
        {
            yield break;
        }

        var request = (JsonObject)initialize.DeepClone();
        request["id"] = ReplayId;
        yield return request.ToJsonString();
        if (initialized)
        {
            yield return new JsonObject { ["jsonrpc"] = "2.0", ["method"] = "notifications/initialized" }.ToJsonString();
        }
    }

    /// <summary>Whether a line from the app answers the replayed initialize.</summary>
    public static bool IsReplayReply(string line)
    {
        try
        {
            return JsonNode.Parse(line) is JsonObject message && message["id"] is JsonValue id
                && id.TryGetValue<string>(out var text) && text == ReplayId;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>The id of a request line, so a reply can name it; null when there is none.</summary>
    public static JsonNode? IdOf(string line)
    {
        try
        {
            return (JsonNode.Parse(line) as JsonObject)?["id"]?.DeepClone();
        }
        catch (JsonException)
        {
            return null;
        }
    }

    /// <summary>A tool result the agent reads as a failure, for a call the bridge could not pass on.</summary>
    public static string ToolFailure(JsonNode? id, string message) => Result(id, new JsonObject
    {
        ["content"] = new JsonArray(new JsonObject { ["type"] = "text", ["text"] = message }),
        ["isError"] = true
    });

    private static string Result(JsonNode? id, JsonObject result) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["result"] = result }.ToJsonString();

    private static string Error(JsonNode? id, int code, string message) =>
        new JsonObject { ["jsonrpc"] = "2.0", ["id"] = id?.DeepClone(), ["error"] = new JsonObject { ["code"] = code, ["message"] = message } }.ToJsonString();
}
