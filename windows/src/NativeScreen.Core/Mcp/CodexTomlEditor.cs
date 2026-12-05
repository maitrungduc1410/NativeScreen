namespace NativeScreen.Core;

/// <summary>Codex's <c>config.toml</c>: a <c>[mcp_servers.&lt;name&gt;]</c> table (spec/06 ADR-112, CodexTOMLEditor in MCPAgentInstaller.swift).</summary>
public static class CodexTomlEditor
{
    /// <summary>The table, ending with a newline.</summary>
    public static string Block(string name, string executable, string newline = "\n") =>
        $"[mcp_servers.{name}]{newline}command = {TomlString(executable)}{newline}args = [\"--mcp\"]{newline}";

    public static McpConfigEdit Upsert(string text, string name, string executable)
    {
        var newline = JsonConfigEditor.NewlineOf(text);
        var block = Block(name, executable, newline);
        // Split on "\n" as the Swift code does; a CRLF file keeps its "\r" at each line end and is joined back unchanged.
        var lines = text.Split('\n').ToList();
        string[] headers = [$"[mcp_servers.{name}]", $"[mcp_servers.\"{name}\"]"];

        var start = lines.FindIndex(line => headers.Contains(TrimSpaces(line)));
        if (start >= 0)
        {
            var end = start + 1;
            while (end < lines.Count && !TrimSpaces(lines[end]).StartsWith('['))
            {
                end++;
            }

            // Keep blank lines before the next table where they were.
            var bodyEnd = end;
            while (bodyEnd > start + 1 && TrimSpaces(lines[bodyEnd - 1]).Length == 0)
            {
                bodyEnd--;
            }

            var current = string.Join('\n', lines.GetRange(start, bodyEnd - start)) + "\n";
            if (Normalized(current).SequenceEqual(Normalized(block)))
            {
                return new McpConfigEdit(text, McpConfigState.AlreadyAdded);
            }

            var replacement = block.Split('\n').ToList();
            replacement.RemoveAt(replacement.Count - 1); // the block's final newline
            lines.RemoveRange(start, bodyEnd - start);
            lines.InsertRange(start, replacement);
            return new McpConfigEdit(string.Join('\n', lines), McpConfigState.Update);
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return new McpConfigEdit(block, McpConfigState.Add);
        }

        var output = text;
        if (!output.EndsWith('\n'))
        {
            output += newline;
        }

        if (!output.EndsWith(newline + newline, StringComparison.Ordinal))
        {
            output += newline;
        }

        return new McpConfigEdit(output + block, McpConfigState.Add);
    }

    /// <summary>Spaces, tabs and the "\r" of a CRLF line, which Swift's <c>.whitespaces</c> trims too.</summary>
    private static string TrimSpaces(string line) => line.Trim(' ', '\t', '\r');

    private static IEnumerable<string> Normalized(string text) => text.Split('\n')
        .Select(line => line.Replace(" ", "", StringComparison.Ordinal).Replace("\r", "", StringComparison.Ordinal))
        .Where(line => line.Length > 0 && !line.StartsWith('#'));

    private static string TomlString(string value) =>
        "\"" + value.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"";
}
