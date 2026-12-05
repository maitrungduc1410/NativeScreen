namespace NativeScreen.Core;

/// <summary>How one agent writes a stdio server (spec/06 ADR-112, MCPEntryStyle in MCPAgentInstaller.swift).</summary>
public enum McpEntryStyle
{
    /// <summary><c>{ "command": ..., "args": [...] }</c></summary>
    CommandArgs,

    /// <summary><c>{ "type": "stdio", "command": ..., "args": [...] }</c></summary>
    TypedStdio,

    /// <summary><c>{ "type": "local", "command": [..., ...], "enabled": true }</c></summary>
    Opencode
}

public static class McpEntryStyles
{
    public static OrderedJson Value(this McpEntryStyle style, string executable) => style switch
    {
        McpEntryStyle.TypedStdio => OrderedJson.Object(
            ("type", new OrderedJson.Str("stdio")), ("command", new OrderedJson.Str(executable)), ("args", OrderedJson.Array(new OrderedJson.Str("--mcp")))),
        McpEntryStyle.Opencode => OrderedJson.Object(
            ("type", new OrderedJson.Str("local")),
            ("command", OrderedJson.Array(new OrderedJson.Str(executable), new OrderedJson.Str("--mcp"))),
            ("enabled", new OrderedJson.Bool(true))),
        _ => OrderedJson.Object(("command", new OrderedJson.Str(executable)), ("args", OrderedJson.Array(new OrderedJson.Str("--mcp"))))
    };
}
