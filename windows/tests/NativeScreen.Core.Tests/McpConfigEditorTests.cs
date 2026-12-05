using NativeScreen.Core;

namespace NativeScreen.Core.Tests;

/// <summary>spec/06 ADR-112: the app's server is spliced into an agent's config, leaving the rest of the file as it was.</summary>
public sealed class McpConfigEditorTests
{
    private const string Exe = @"C:\Users\Me\AppData\Local\Microsoft\WindowsApps\nativescreen.exe";

    private static readonly OrderedJson Entry = McpEntryStyle.CommandArgs.Value(Exe);

    private static McpConfigEdit Upsert(string text, string key = "mcpServers") =>
        JsonConfigEditor.Upsert(text, key, "nativescreen", Entry, "test.json");

    [Fact]
    public void EmptyOrMissingFileGetsTheWholeConfig()
    {
        var edit = Upsert("");
        Assert.Equal(McpConfigState.Add, edit.State);
        Assert.Equal(
            "{\n  \"mcpServers\": {\n    \"nativescreen\": {\n      \"command\": \"C:\\\\Users\\\\Me\\\\AppData\\\\Local\\\\Microsoft\\\\WindowsApps\\\\nativescreen.exe\",\n      \"args\": [\"--mcp\"]\n    }\n  }\n}\n",
            edit.Text);
        Assert.Equal(McpConfigState.AlreadyAdded, Upsert(edit.Text).State);
    }

    [Fact]
    public void EmptyObjectGetsTheContainer()
    {
        var edit = Upsert("{}");
        Assert.Equal(McpConfigState.Add, edit.State);
        Assert.StartsWith("{\n  \"mcpServers\": {\n    \"nativescreen\": {", edit.Text, StringComparison.Ordinal);
        Assert.EndsWith("    }\n  }\n}", edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void OtherKeysStayInOrderAndTheContainerIsAddedLast()
    {
        const string text = "{\n    \"theme\": \"dark\",\n    \"zeta\": 1\n}\n";
        var edit = Upsert(text);
        Assert.Equal(
            "{\n    \"theme\": \"dark\",\n    \"zeta\": 1,\n    \"mcpServers\": {\n        \"nativescreen\": {\n            \"command\": "
            + OrderedJson.Quote(Exe) + ",\n            \"args\": [\"--mcp\"]\n        }\n    }\n}\n",
            edit.Text);
    }

    [Fact]
    public void ExistingServerObjectGetsTheEntryAsItsLastMember()
    {
        const string text = "{\n  \"mcpServers\": {\n    \"other\": {\n      \"command\": \"x\"\n    }\n  },\n  \"after\": true\n}\n";
        var edit = Upsert(text);
        Assert.Equal(McpConfigState.Add, edit.State);
        Assert.Contains("    },\n    \"nativescreen\": {\n      \"command\": ", edit.Text, StringComparison.Ordinal);
        Assert.EndsWith("    }\n  },\n  \"after\": true\n}\n", edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void EmptyServerObjectIsFilled()
    {
        var edit = Upsert("{\n  \"mcpServers\": {}\n}");
        Assert.Contains("\"mcpServers\": {\n    \"nativescreen\": {\n", edit.Text, StringComparison.Ordinal);
        Assert.EndsWith("    }\n  }\n}", edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void TabsAreKept()
    {
        var edit = Upsert("{\n\t\"a\": 1\n}");
        Assert.Contains(",\n\t\"mcpServers\": {\n\t\t\"nativescreen\": {\n\t\t\t\"command\"", edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void CommentsAndTrailingCommasAreKept()
    {
        const string text = "// settings\n{\n  /* servers */\n  \"mcpServers\": {\n    \"other\": { \"command\": \"x\" }, // keep\n  },\n}\n";
        var edit = Upsert(text);
        Assert.Equal(McpConfigState.Add, edit.State);
        Assert.StartsWith("// settings\n{\n  /* servers */\n", edit.Text, StringComparison.Ordinal);
        Assert.Contains("\"other\": { \"command\": \"x\" },\n    \"nativescreen\": {", edit.Text, StringComparison.Ordinal);
        Assert.Contains("    }, // keep\n  },\n}\n", edit.Text, StringComparison.Ordinal);
        Assert.Equal(McpConfigState.AlreadyAdded, Upsert(edit.Text).State);
    }

    [Fact]
    public void OneLineFileUsesTwoSpaces()
    {
        var edit = Upsert("{\"a\": 1}");
        Assert.Equal("{\"a\": 1,\n  \"mcpServers\": {\n    \"nativescreen\": {\n      \"command\": " + OrderedJson.Quote(Exe) + ",\n      \"args\": [\"--mcp\"]\n    }\n  }}", edit.Text);
    }

    [Fact]
    public void OldPathIsReplacedAndNothingElse()
    {
        const string text = "{\n  \"mcpServers\": {\n    \"nativescreen\": {\n      \"command\": \"C:\\\\old\\\\NativeScreen.App.exe\",\n      \"args\": [\"--mcp\"]\n    },\n    \"z\": {}\n  }\n}\n";
        var edit = Upsert(text);
        Assert.Equal(McpConfigState.Update, edit.State);
        Assert.Equal(text.Replace("\"command\": \"C:\\\\old\\\\NativeScreen.App.exe\"", "\"command\": " + OrderedJson.Quote(Exe), StringComparison.Ordinal), edit.Text);
    }

    [Fact]
    public void SameEntryInAnotherKeyOrderIsAlreadyAdded()
    {
        var text = "{ \"mcpServers\": { \"nativescreen\": { \"args\": [ \"--mcp\" ], \"command\": " + OrderedJson.Quote(Exe) + " } } }";
        var edit = Upsert(text);
        Assert.Equal(McpConfigState.AlreadyAdded, edit.State);
        Assert.Same(text, edit.Text);
    }

    [Fact]
    public void BrokenFileAndNonObjectContainerAreLeftAlone()
    {
        var broken = Assert.Throws<McpConfigException>(() => Upsert("{ \"a\": 1,, }"));
        Assert.Equal(McpConfigException.Reason.Unreadable, broken.Kind);
        Assert.Equal("test.json", broken.Subject);
        Assert.Equal(McpConfigException.Reason.Unreadable, Assert.Throws<McpConfigException>(() => Upsert("[1, 2]")).Kind);
        var notObject = Assert.Throws<McpConfigException>(() => Upsert("{ \"mcpServers\": [] }"));
        Assert.Equal(McpConfigException.Reason.NotAnObject, notObject.Kind);
        Assert.Equal("mcpServers", notObject.Subject);
    }

    [Fact]
    public void CrlfFileStaysCrlf()
    {
        const string text = "{\r\n  \"mcpServers\": {\r\n    \"other\": {}\r\n  }\r\n}\r\n";
        var edit = Upsert(text);
        Assert.DoesNotContain("\n", edit.Text.Replace("\r\n", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Contains("\"other\": {},\r\n    \"nativescreen\": {\r\n      \"command\"", edit.Text, StringComparison.Ordinal);
        var diff = McpDiffLine.Diff(text, edit.Text);
        Assert.All(diff, line => Assert.DoesNotContain('\r', line.Text));
    }

    [Fact]
    public void ByteOrderMarkIsKept()
    {
        var edit = Upsert("\uFEFF{\n  \"a\": 1\n}\n");
        Assert.StartsWith("\uFEFF{\n  \"a\": 1,\n  \"mcpServers\"", edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void EntryStylesMatchTheMacOsShapes()
    {
        Assert.Equal("{\"type\": \"stdio\", \"command\": \"x\", \"args\": [\"--mcp\"]}",
            Flat(McpEntryStyle.TypedStdio.Value("x")));
        Assert.Equal("{\"type\": \"local\", \"command\": [\"x\", \"--mcp\"], \"enabled\": true}",
            Flat(McpEntryStyle.Opencode.Value("x")));
        var edit = JsonConfigEditor.Upsert("{}", "mcp", "nativescreen", McpEntryStyle.Opencode.Value("x"), "opencode.json");
        Assert.Contains("\"command\": [\"x\", \"--mcp\"],", edit.Text, StringComparison.Ordinal);
    }

    [Fact]
    public void CodexTomlAddedAlreadyAddedAndReplaced()
    {
        var added = CodexTomlEditor.Upsert("model = \"o3\"\n", "nativescreen", Exe);
        Assert.Equal(McpConfigState.Add, added.State);
        Assert.Equal("model = \"o3\"\n\n[mcp_servers.nativescreen]\ncommand = \"C:\\\\Users\\\\Me\\\\AppData\\\\Local\\\\Microsoft\\\\WindowsApps\\\\nativescreen.exe\"\nargs = [\"--mcp\"]\n", added.Text);
        Assert.Equal(McpConfigState.AlreadyAdded, CodexTomlEditor.Upsert(added.Text, "nativescreen", Exe).State);

        const string old = "[mcp_servers.nativescreen]\ncommand = \"C:\\\\old.exe\"\nargs = [\"--mcp\"]\n\n[other]\nx = 1\n";
        var replaced = CodexTomlEditor.Upsert(old, "nativescreen", Exe);
        Assert.Equal(McpConfigState.Update, replaced.State);
        Assert.Equal(CodexTomlEditor.Block("nativescreen", Exe) + "\n[other]\nx = 1\n", replaced.Text);

        Assert.Equal(CodexTomlEditor.Block("nativescreen", Exe), CodexTomlEditor.Upsert("", "nativescreen", Exe).Text);
    }

    [Fact]
    public void CodexTomlCrlfStaysCrlf()
    {
        var edit = CodexTomlEditor.Upsert("model = \"o3\"\r\n", "nativescreen", Exe);
        Assert.Equal("model = \"o3\"\r\n\r\n" + CodexTomlEditor.Block("nativescreen", Exe, "\r\n"), edit.Text);
        Assert.Equal(McpConfigState.AlreadyAdded, CodexTomlEditor.Upsert(edit.Text, "nativescreen", Exe).State);
    }

    [Fact]
    public void DiffShowsOnlyTheChangeWithFourLinesOfContext()
    {
        var old = string.Join('\n', Enumerable.Range(1, 20).Select(i => $"line {i}")) + "\n";
        var updated = old.Replace("line 10\n", "line 10\nadded\n", StringComparison.Ordinal);
        var diff = McpDiffLine.Diff(old, updated);
        Assert.Equal(McpDiffLine.Kind.Gap, diff[0].LineKind);
        Assert.Equal(["line 7", "line 8", "line 9", "line 10"], diff.Skip(1).Take(4).Select(line => line.Text));
        Assert.Equal(new McpDiffLine(McpDiffLine.Kind.Added, "added"), diff[5]);
        Assert.Equal(["line 11", "line 12", "line 13", "line 14"], diff.Skip(6).Take(4).Select(line => line.Text));
        Assert.Equal(McpDiffLine.Kind.Gap, diff[^1].LineKind);
        Assert.Equal(11, diff.Count);

        var fromEmpty = McpDiffLine.Diff("", "{\n}\n");
        Assert.Equal([McpDiffLine.Kind.Added, McpDiffLine.Kind.Added], fromEmpty.Select(line => line.LineKind));
    }

    private static string Flat(OrderedJson value) => value.Text("", "").Replace("\n", "", StringComparison.Ordinal)
        .Replace("{\"", "{\"", StringComparison.Ordinal).Replace(",\"", ", \"", StringComparison.Ordinal);
}
