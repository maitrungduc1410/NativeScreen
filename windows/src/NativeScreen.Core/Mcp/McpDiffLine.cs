namespace NativeScreen.Core;

/// <summary>One line of the diff shown before a config file is written (spec/06 ADR-112, MCPDiffLine in MCPAgentInstaller.swift).</summary>
public sealed record McpDiffLine(McpDiffLine.Kind LineKind, string Text)
{
    public enum Kind
    {
        Context,
        Added,
        Removed,
        Gap
    }

    /// <summary>
    /// The edit is a single splice, so the changed lines are what is left between the common first and last lines: linear in
    /// the file's size, which matters for a large <c>.claude.json</c>. A CRLF file's "\r" is not shown.
    /// </summary>
    public static IReadOnlyList<McpDiffLine> Diff(string oldText, string newText, int context = 4)
    {
        var a = oldText.Length == 0 ? [] : oldText.Split('\n');
        var b = newText.Split('\n');
        var prefix = 0;
        while (prefix < a.Length && prefix < b.Length && a[prefix] == b[prefix])
        {
            prefix++;
        }

        var suffix = 0;
        while (suffix < a.Length - prefix && suffix < b.Length - prefix && a[a.Length - 1 - suffix] == b[b.Length - 1 - suffix])
        {
            suffix++;
        }

        var lines = new List<McpDiffLine>();
        var before = Math.Max(0, prefix - context);
        if (before > 0)
        {
            lines.Add(new McpDiffLine(Kind.Gap, ""));
        }

        for (var k = before; k < prefix; k++)
        {
            lines.Add(new McpDiffLine(Kind.Context, Shown(a[k])));
        }

        for (var k = prefix; k < a.Length - suffix; k++)
        {
            lines.Add(new McpDiffLine(Kind.Removed, Shown(a[k])));
        }

        for (var k = prefix; k < b.Length - suffix; k++)
        {
            lines.Add(new McpDiffLine(Kind.Added, Shown(b[k])));
        }

        var afterEnd = Math.Min(a.Length, a.Length - suffix + context);
        for (var k = a.Length - suffix; k < afterEnd; k++)
        {
            lines.Add(new McpDiffLine(Kind.Context, Shown(a[k])));
        }

        for (var k = afterEnd; k < a.Length; k++)
        {
            if (Shown(a[k]).Length > 0)
            {
                lines.Add(new McpDiffLine(Kind.Gap, ""));
                break;
            }
        }

        // A file that ends with a newline leaves an empty last line: not worth a row.
        while (lines.Count > 0 && lines[^1].LineKind != Kind.Gap && lines[^1].Text.Length == 0)
        {
            lines.RemoveAt(lines.Count - 1);
        }

        return lines;
    }

    private static string Shown(string line) => line.TrimEnd('\r');
}
