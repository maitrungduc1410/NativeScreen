using System.Text.Json;

namespace NativeScreen.Core;

/// <summary>
/// Puts the app's server into an agent's JSON (or JSONC) config by splicing the file's own text, so key order, indentation,
/// comments and line endings stay as they were and the diff is only the new entry (spec/06 ADR-112, JSONConfigEditor in
/// MCPAgentInstaller.swift).
/// </summary>
public static class JsonConfigEditor
{
    private static readonly JsonDocumentOptions Lenient = new() { CommentHandling = JsonCommentHandling.Skip, AllowTrailingCommas = true };

    /// <summary>Puts <c>name: value</c> inside the top-level <paramref name="containerKey"/> object, creating what is missing.</summary>
    /// <exception cref="McpConfigException">The file does not parse, or the container is not an object.</exception>
    public static McpConfigEdit Upsert(string text, string containerKey, string name, OrderedJson value, string fileName)
    {
        JsonSpanParser.Node? root;
        try
        {
            root = JsonSpanParser.ParseDocument(text);
        }
        catch (JsonSpanParser.Failure)
        {
            throw new McpConfigException(McpConfigException.Reason.Unreadable, fileName);
        }

        var newline = NewlineOf(text);
        if (root is null)
        {
            // Missing or empty file.
            var body = OrderedJson.Object((containerKey, OrderedJson.Object((name, value)))).Text("", "  ", newline);
            return new McpConfigEdit(body + newline, McpConfigState.Add);
        }

        if (root.Kind != JsonSpanParser.Kind.Object)
        {
            throw new McpConfigException(McpConfigException.Reason.Unreadable, fileName);
        }

        var unit = IndentUnit(text, root);
        if (root.Find(containerKey) is { } container)
        {
            if (container.Value.Kind != JsonSpanParser.Kind.Object)
            {
                throw new McpConfigException(McpConfigException.Reason.NotAnObject, containerKey);
            }

            var containerIndent = LineIndent(text, container.KeyStart);
            var memberIndent = containerIndent + unit;
            if (container.Value.Find(name) is { } existing)
            {
                if (Matches(text[existing.Value.Start..existing.Value.End], value))
                {
                    return new McpConfigEdit(text, McpConfigState.AlreadyAdded);
                }

                var replacement = value.Text(LineIndent(text, existing.KeyStart), unit, newline);
                return new McpConfigEdit(Splice(text, existing.Value.Start, existing.Value.End, replacement), McpConfigState.Update);
            }

            var member = OrderedJson.Quote(name) + ": " + value.Text(memberIndent, unit, newline);
            return new McpConfigEdit(Insert(member, container.Value, text, memberIndent, containerIndent, newline), McpConfigState.Add);
        }

        var rootIndent = LineIndent(text, root.Start);
        var rootMemberIndent = rootIndent + unit;
        var containerMember = OrderedJson.Quote(containerKey) + ": " + OrderedJson.Object((name, value)).Text(rootMemberIndent, unit, newline);
        return new McpConfigEdit(Insert(containerMember, root, text, rootMemberIndent, rootIndent, newline), McpConfigState.Add);
    }

    /// <summary>"\r\n" when the file already uses it, so a CRLF file does not get mixed line endings.</summary>
    public static string NewlineOf(string text) => text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";

    /// <summary>The value in the file equals <paramref name="value"/>, key order ignored.</summary>
    private static bool Matches(string valueText, OrderedJson value)
    {
        try
        {
            using var document = JsonDocument.Parse(valueText, Lenient);
            return OrderedJson.From(document.RootElement)?.SortedKeys() == value.SortedKeys();
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>Adds <paramref name="member"/> as the last member of <paramref name="node"/>.</summary>
    private static string Insert(string member, JsonSpanParser.Node node, string text, string memberIndent, string closingIndent, string newline)
    {
        if (node.Members.Count == 0)
        {
            return Splice(text, node.Start + 1, node.End - 1, newline + memberIndent + member + newline + closingIndent);
        }

        // After a trailing comma (JSONC), add after it and end with one of our own, as the file does.
        var last = node.Members[^1];
        var next = JsonSpanParser.SkipTriviaFrom(text[..node.End], last.Value.End);
        if (next < node.End && text[next] == ',')
        {
            return Splice(text, next + 1, next + 1, newline + memberIndent + member + ",");
        }

        return Splice(text, last.Value.End, last.Value.End, "," + newline + memberIndent + member);
    }

    private static string Splice(string text, int start, int end, string replacement) => string.Concat(text.AsSpan(0, start), replacement, text.AsSpan(end));

    /// <summary>The whitespace at the start of the line holding <paramref name="offset"/>.</summary>
    private static string LineIndent(string text, int offset)
    {
        var start = offset;
        while (start > 0 && text[start - 1] != '\n')
        {
            start--;
        }

        var end = start;
        while (end < text.Length && text[end] is ' ' or '\t')
        {
            end++;
        }

        return text[start..end];
    }

    /// <summary>The file's indentation step, from its first top-level member; two spaces when it has none.</summary>
    private static string IndentUnit(string text, JsonSpanParser.Node root)
    {
        if (root.Members.Count == 0)
        {
            return "  ";
        }

        var first = root.Members[0];
        var memberIndent = LineIndent(text, first.KeyStart);
        var rootIndent = LineIndent(text, root.Start);
        if (memberIndent.Length <= rootIndent.Length || !memberIndent.StartsWith(rootIndent, StringComparison.Ordinal))
        {
            return "  ";
        }

        // Members on the root's own line (a one-line file) give no step.
        var lineStart = first.KeyStart;
        while (lineStart > 0 && text[lineStart - 1] != '\n')
        {
            lineStart--;
        }

        return lineStart <= root.Start ? "  " : memberIndent[rootIndent.Length..];
    }
}
