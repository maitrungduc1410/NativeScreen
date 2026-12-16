using System.Text.Json.Nodes;
using NativeScreen.Core;

namespace NativeScreen.Core.Tests;

public sealed class McpHandshakeTests
{
    private static McpHandshake Handshake() =>
        new("Use the tools.", new JsonArray(new JsonObject { ["name"] = "get_status" }), "1.2.3");

    private static JsonObject Parse(string? line) => (JsonObject)JsonNode.Parse(line!)!;

    [Fact]
    public void ASessionThatOnlyListsToolsNeverNeedsTheApp()
    {
        var handshake = Handshake();
        var initialize = handshake.Answer("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"2025-03-26","clientInfo":{"name":"test"}}}""");
        Assert.False(initialize.NeedsApp);
        var result = Parse(initialize.Reply)["result"]!;
        Assert.Equal("2025-03-26", result["protocolVersion"]!.GetValue<string>());
        Assert.Equal("1.2.3", result["serverInfo"]!["version"]!.GetValue<string>());
        Assert.Equal("Use the tools.", result["instructions"]!.GetValue<string>());

        Assert.Equal((false, null), handshake.Answer("""{"jsonrpc":"2.0","method":"notifications/initialized"}"""));
        var list = handshake.Answer("""{"jsonrpc":"2.0","id":1,"method":"tools/list"}""");
        Assert.False(list.NeedsApp);
        Assert.Equal("get_status", Parse(list.Reply)["result"]!["tools"]![0]!["name"]!.GetValue<string>());
        Assert.Equal(1, Parse(list.Reply)["id"]!.GetValue<int>());

        Assert.False(handshake.Answer("""{"jsonrpc":"2.0","id":2,"method":"ping"}""").NeedsApp);
        Assert.False(handshake.Answer("""{"jsonrpc":"2.0","id":3,"method":"resources/list"}""").NeedsApp);
        var unknown = handshake.Answer("""{"jsonrpc":"2.0","id":4,"method":"resources/templates/list"}""");
        Assert.False(unknown.NeedsApp);
        Assert.Equal(-32601, Parse(unknown.Reply)["error"]!["code"]!.GetValue<int>());
    }

    [Fact]
    public void AnUnknownProtocolVersionGetsTheNewest()
    {
        var reply = Handshake().Answer("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"protocolVersion":"1999-01-01"}}""").Reply;
        Assert.Equal(McpHandshake.SupportedProtocolVersions[0], Parse(reply)["result"]!["protocolVersion"]!.GetValue<string>());
    }

    [Fact]
    public void AToolCallNeedsTheAppAndReplaysTheHandshakeFirst()
    {
        var handshake = Handshake();
        Assert.Empty(handshake.Replay());
        handshake.Answer("""{"jsonrpc":"2.0","id":0,"method":"initialize","params":{"clientInfo":{"name":"test"}}}""");
        Assert.Single(handshake.Replay());
        handshake.Answer("""{"jsonrpc":"2.0","method":"notifications/initialized"}""");

        Assert.Equal((true, null), handshake.Answer("""{"jsonrpc":"2.0","id":5,"method":"tools/call","params":{"name":"get_status"}}"""));
        Assert.True(handshake.Answer("""[{"jsonrpc":"2.0","id":6,"method":"tools/call"}]""").NeedsApp);

        var replay = handshake.Replay().ToList();
        Assert.Equal(2, replay.Count);
        var initialize = Parse(replay[0]);
        Assert.Equal(McpHandshake.ReplayId, initialize["id"]!.GetValue<string>());
        Assert.Equal("test", initialize["params"]!["clientInfo"]!["name"]!.GetValue<string>());
        Assert.Equal("notifications/initialized", Parse(replay[1])["method"]!.GetValue<string>());
    }

    [Fact]
    public void OnlyTheAnswerToTheReplayIsDropped()
    {
        Assert.True(McpHandshake.IsReplayReply($$$"""{"jsonrpc":"2.0","id":"{{{McpHandshake.ReplayId}}}","result":{}}"""));
        Assert.False(McpHandshake.IsReplayReply("""{"jsonrpc":"2.0","id":0,"result":{}}"""));
        Assert.False(McpHandshake.IsReplayReply("""{"jsonrpc":"2.0","method":"notifications/progress"}"""));
        Assert.False(McpHandshake.IsReplayReply("not json"));
    }

    [Fact]
    public void BadInputIsAnsweredWithoutTheApp()
    {
        var handshake = Handshake();
        var parse = handshake.Answer("{not json");
        Assert.False(parse.NeedsApp);
        Assert.Equal(-32700, Parse(parse.Reply)["error"]!["code"]!.GetValue<int>());
        Assert.Equal((false, null), handshake.Answer("""{"jsonrpc":"2.0","id":1,"result":{}}"""));

        var failure = Parse(McpHandshake.ToolFailure(McpHandshake.IdOf("""{"id":"x","method":"tools/call"}"""), "No app."));
        Assert.Equal("x", failure["id"]!.GetValue<string>());
        Assert.True(failure["result"]!["isError"]!.GetValue<bool>());
        Assert.Equal("No app.", failure["result"]!["content"]![0]!["text"]!.GetValue<string>());
    }
}
