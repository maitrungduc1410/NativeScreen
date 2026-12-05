using System.Text;
using NativeScreen.Core;

namespace NativeScreen.App;

/// <summary>What adding the app to one agent would do to its config file (spec/06 ADR-112, MCPAgentPlan).</summary>
/// <param name="Snippet">The server entry on its own, as a whole file would hold it, for users who paste it themselves.</param>
internal sealed record McpAgentPlan(
    McpAgent Agent,
    string Path,
    McpConfigState State,
    bool FileExists,
    string OldText,
    string NewText,
    IReadOnlyList<McpDiffLine> Diff,
    string Snippet);

/// <summary>Plans and writes the edit (spec/06 ADR-112, MCPAgentInstaller). File work: call off the UI thread.</summary>
internal static class McpAgentInstaller
{
    /// <summary>Strict, so a file that is not UTF-8 is left alone. A byte order mark stays in the text and is written back.</summary>
    private static readonly UTF8Encoding Utf8 = new(encoderShouldEmitUTF8Identifier: false, throwOnInvalidBytes: true);

    /// <exception cref="McpAgentInstallException">The file cannot be read or edited; the message is translated.</exception>
    public static McpAgentPlan Plan(McpAgent agent)
    {
        var path = Resolve(agent.ConfigPath());
        var exists = File.Exists(path);
        string oldText;
        try
        {
            oldText = exists ? Utf8.GetString(File.ReadAllBytes(path)) : "";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or DecoderFallbackException)
        {
            throw Unreadable(agent.ConfigFileName);
        }

        // A packaged copy is started through its execution alias, which stays put across updates (spec/06 ADR-81).
        var executable = AppPackage.ClientCommand;
        McpConfigEdit edit;
        string snippet;
        try
        {
            if (agent.JsonStyle is { } style)
            {
                var value = style.Value(executable);
                edit = JsonConfigEditor.Upsert(oldText, agent.ContainerKey, McpAgent.ServerName, value, agent.ConfigFileName);
                snippet = OrderedJson.Object((agent.ContainerKey, OrderedJson.Object((McpAgent.ServerName, value)))).Text("", "  ");
            }
            else
            {
                edit = CodexTomlEditor.Upsert(oldText, McpAgent.ServerName, executable);
                snippet = CodexTomlEditor.Block(McpAgent.ServerName, executable);
            }
        }
        catch (McpConfigException exception)
        {
            throw exception.Kind == McpConfigException.Reason.NotAnObject
                ? new McpAgentInstallException(Loc.F("“%@” in this file is not an object, so Native Screen cannot add itself there.", exception.Subject))
                : Unreadable(exception.Subject);
        }

        return new McpAgentPlan(agent, path, edit.State, exists, oldText, edit.Text, McpDiffLine.Diff(oldText, edit.Text), snippet);
    }

    /// <summary>Writes the planned text, unless the file changed since the plan was made. Turns agent access on.</summary>
    public static void Apply(McpAgentPlan plan)
    {
        var fresh = Plan(plan.Agent);
        if (fresh.OldText != plan.OldText)
        {
            throw new McpAgentInstallException(Loc.T("The file changed while it was shown. Look at the new version and add again.") ?? "");
        }

        if (fresh.State != McpConfigState.AlreadyAdded)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(fresh.Path) ?? ".");
                // Atomic: a temporary file next to it, then swapped in, so an agent reading at that moment sees the old or the new file.
                var temporary = fresh.Path + ".nativescreen-" + Guid.NewGuid().ToString("N")[..8] + ".tmp";
                File.WriteAllBytes(temporary, Utf8.GetBytes(fresh.NewText));
                if (File.Exists(fresh.Path))
                {
                    File.Replace(temporary, fresh.Path, null, ignoreMetadataErrors: true);
                }
                else
                {
                    File.Move(temporary, fresh.Path);
                }
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                throw new McpAgentInstallException(exception.Message);
            }
        }

        var settings = AppSettings.Shared;
        if (!settings.AiAgentsEnabled)
        {
            settings.AiAgentsEnabled = true;
            settings.Save();
        }
    }

    /// <summary>Follows a symbolic link, so a dotfile managed elsewhere stays a link and its target is edited.</summary>
    private static string Resolve(string path)
    {
        try
        {
            return new FileInfo(path).ResolveLinkTarget(returnFinalTarget: true)?.FullName ?? path;
        }
        catch (IOException)
        {
            return path;
        }
    }

    private static McpAgentInstallException Unreadable(string file) =>
        new(Loc.F("%@ could not be read. Fix it or add Native Screen in the agent’s own settings.", file));
}

/// <summary>A translated reason the file was not changed.</summary>
internal sealed class McpAgentInstallException(string message) : Exception(message);
