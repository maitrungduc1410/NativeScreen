namespace NativeScreen.Core;

/// <summary>What adding the app to an agent's config file does (spec/06 ADR-112, MCPAgentPlan.State).</summary>
public enum McpConfigState
{
    /// <summary>Not in the file yet.</summary>
    Add,

    /// <summary>In the file with another command (the app moved, or an older entry).</summary>
    Update,

    /// <summary>Already there, exactly as it would be written.</summary>
    AlreadyAdded
}

/// <summary>The file's new text and what changed.</summary>
public readonly record struct McpConfigEdit(string Text, McpConfigState State);

/// <summary>Why a config file is left alone. The app turns it into a translated message.</summary>
public sealed class McpConfigException(McpConfigException.Reason kind, string subject) : Exception(subject)
{
    public enum Reason
    {
        /// <summary>The file does not parse (or is not UTF-8); <see cref="Subject"/> is the file name.</summary>
        Unreadable,

        /// <summary>The server key holds something other than an object; <see cref="Subject"/> is the key.</summary>
        NotAnObject
    }

    public Reason Kind { get; } = kind;

    public string Subject { get; } = subject;
}
