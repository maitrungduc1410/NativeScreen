using Microsoft.Win32;
using NativeScreen.Core;

namespace NativeScreen.App;

/// <summary>
/// An AI agent the editor's AI Agents flyout can add the app to (spec/06 ADR-112, MCPAgent in MCPAgentInstaller.swift): same
/// agents, order, keys and entry shapes as macOS, with the Windows config paths.
/// </summary>
/// <param name="JsonStyle">How the entry is written; null for Codex's TOML.</param>
/// <param name="ContainerKey">The JSON object the server goes under.</param>
/// <param name="PresencePaths">Folders or files under the user's profile whose presence means the agent is used here.</param>
/// <param name="AppNames">Start of the agent's app's display name in the uninstall list, for its icon (CLI agents borrow their company's app).</param>
/// <param name="PackageNames">Start of the app's MSIX package name, for agents installed from the Store.</param>
/// <param name="RestartApp">Shown after adding: quit and reopen the app, rather than start a new session.</param>
internal sealed record McpAgent(
    string Id,
    string Name,
    Func<string> ConfigPath,
    McpEntryStyle? JsonStyle,
    string ContainerKey,
    string[] PresencePaths,
    string[] AppNames,
    string[] PackageNames,
    bool RestartApp)
{
    public const string ServerName = "nativescreen";

    /// <summary>NS_AGENT_HOME=&lt;folder&gt; stands in for the user's profile (with AppData under it), so the flyout can be tried without touching real agent configs.</summary>
    private static readonly string? TestHome = Environment.GetEnvironmentVariable("NS_AGENT_HOME") is { Length: > 0 } folder ? Path.GetFullPath(folder) : null;

    private static readonly string Home = TestHome ?? Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
    private static readonly string Roaming = TestHome is null ? Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData) : Path.Combine(TestHome, @"AppData\Roaming");
    private static readonly string Local = TestHome is null ? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) : Path.Combine(TestHome, @"AppData\Local");

    /// <summary>Every agent the flyout offers, in display order before sorting by presence.</summary>
    public static readonly McpAgent[] All =
    [
        new("claude-desktop", "Claude Desktop", ClaudeDesktopConfig, McpEntryStyle.CommandArgs, "mcpServers", [], ["Claude"], ["Claude"], true),
        new("claude-code", "Claude Code", () => InHome(".claude.json"), McpEntryStyle.TypedStdio, "mcpServers", [".claude.json", ".claude"], ["Claude"], ["Claude"], false),
        new("codex", "Codex", () => InHome(@".codex\config.toml"), null, "", [".codex"], ["Codex", "ChatGPT"], ["OpenAI.Codex", "OpenAI.ChatGPT"], false),
        new("cursor", "Cursor", () => InHome(@".cursor\mcp.json"), McpEntryStyle.CommandArgs, "mcpServers", [".cursor"], ["Cursor"], [], false),
        new("vscode", "VS Code", () => Path.Combine(Roaming, @"Code\User\mcp.json"), McpEntryStyle.TypedStdio, "servers", [], ["Microsoft Visual Studio Code"], [], false),
        new("windsurf", "Windsurf", () => InHome(@".codeium\windsurf\mcp_config.json"), McpEntryStyle.CommandArgs, "mcpServers", [@".codeium\windsurf"], ["Windsurf"], [], false),
        new("gemini-cli", "Gemini CLI", () => InHome(@".gemini\settings.json"), McpEntryStyle.CommandArgs, "mcpServers", [".gemini"], [], [], false),
        new("kiro", "Kiro", () => InHome(@".kiro\settings\mcp.json"), McpEntryStyle.CommandArgs, "mcpServers", [".kiro"], ["Kiro"], [], false),
        new("opencode", "opencode", () => InHome(@".config\opencode\opencode.json"), McpEntryStyle.Opencode, "mcp", [@".config\opencode"], ["opencode"], [], false),
        new("qwen-code", "Qwen Code", () => InHome(@".qwen\settings.json"), McpEntryStyle.CommandArgs, "mcpServers", [".qwen"], [], [], false),
        new("factory-droid", "Factory Droid", () => InHome(@".factory\mcp.json"), McpEntryStyle.TypedStdio, "mcpServers", [".factory"], [], [], false),
        new("lm-studio", "LM Studio", () => InHome(@".lmstudio\mcp.json"), McpEntryStyle.CommandArgs, "mcpServers", [".lmstudio"], ["LM Studio"], [], true)
    ];

    public string ConfigFileName => System.IO.Path.GetFileName(ConfigPath());

    /// <summary>
    /// The Store build cannot write under AppData: Windows sends a packaged app's writes there to the package's private copy
    /// (a new file) or keeps the real file unchanged, so the agent would never see the entry (spec/06 ADR-112). Those agents
    /// get the diff and the copy button instead.
    /// </summary>
    public bool CanWrite
    {
        get
        {
            if (!AppPackage.IsPackaged)
            {
                return true;
            }

            var path = ConfigPath();
            return !IsUnder(path, Roaming) && !IsUnder(path, Local);
        }
    }

    /// <summary>The agent's config folder exists, or (for agents with none) its app is installed, or its config file exists.</summary>
    public bool IsPresent(InstalledApps apps)
    {
        if (PresencePaths.Any(path => Path.Exists(InHome(path))))
        {
            return true;
        }

        // An app shared with another agent (Claude Code uses Claude's icon) does not mean this agent is used.
        return (PresencePaths.Length == 0 && apps.Find(this) is not null) || File.Exists(ConfigPath());
    }

    private static string InHome(string relative) => Path.Combine(Home, relative);

    private static bool IsUnder(string path, string folder) =>
        path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Newer Claude Desktop builds keep all their data, the config included, in <c>%LOCALAPPDATA%\Claude-Data\claude_&lt;publisher id&gt;</c>
    /// and leave the old folder behind (its "Edit config" opens the new file). Older Store builds read the config through their
    /// package's private copy of AppData, so that one is used when it exists, otherwise the real one.
    /// </summary>
    private static string ClaudeDesktopConfig()
    {
        if (FirstFolder(Path.Combine(Local, "Claude-Data"), "claude_*") is { } data)
        {
            return Path.Combine(data, "claude_desktop_config.json");
        }

        var real = Path.Combine(Roaming, @"Claude\claude_desktop_config.json");
        var package = FirstFolder(Path.Combine(Local, "Packages"), "Claude_*");

        if (package is null)
        {
            return real;
        }

        var packaged = Path.Combine(package, @"LocalCache\Roaming\Claude\claude_desktop_config.json");
        return File.Exists(packaged) || !File.Exists(real) ? packaged : real;
    }

    private static string? FirstFolder(string parent, string pattern)
    {
        try
        {
            return Directory.EnumerateDirectories(parent, pattern).FirstOrDefault();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The apps that give the agents their icons, read once per flyout opening, off the UI thread.</summary>
    internal sealed class InstalledApps
    {
        private readonly List<(string Name, string Icon)> desktop = [];
        private readonly List<(string Name, Uri Logo)> packages = [];

        public static InstalledApps Read()
        {
            var apps = new InstalledApps();
            foreach (var (hive, key) in new[]
            {
                (Registry.CurrentUser, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"Software\Microsoft\Windows\CurrentVersion\Uninstall"),
                (Registry.LocalMachine, @"Software\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall")
            })
            {
                using var uninstall = hive.OpenSubKey(key);
                foreach (var name in uninstall?.GetSubKeyNames() ?? [])
                {
                    using var entry = uninstall?.OpenSubKey(name);
                    if (entry?.GetValue("DisplayName") is string display && entry.GetValue("DisplayIcon") is string icon
                        && IconFile(icon) is { } file)
                    {
                        apps.desktop.Add((display, file));
                    }
                }
            }

            try
            {
                // May be refused in a packaged copy without the package query capability; the icons then fall back to letters.
                foreach (var package in new Windows.Management.Deployment.PackageManager().FindPackagesForUser(string.Empty))
                {
                    try
                    {
                        apps.packages.Add((package.Id.Name, package.Logo));
                    }
                    catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or ArgumentException or UnauthorizedAccessException)
                    {
                    }
                }
            }
            catch (Exception exception) when (exception is System.Runtime.InteropServices.COMException or UnauthorizedAccessException)
            {
            }

            return apps;
        }

        /// <summary>An exe or icon file for the agent's app, or a package logo; null when its app is not installed.</summary>
        public object? Find(McpAgent agent)
        {
            foreach (var name in agent.AppNames)
            {
                foreach (var (display, icon) in desktop)
                {
                    if (display.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    {
                        return icon;
                    }
                }
            }

            foreach (var name in agent.PackageNames)
            {
                foreach (var (id, logo) in packages)
                {
                    if (id.StartsWith(name, StringComparison.OrdinalIgnoreCase))
                    {
                        return logo;
                    }
                }
            }

            return null;
        }

        /// <summary>"C:\App\app.exe,0" or a quoted path, to the file itself.</summary>
        private static string? IconFile(string displayIcon)
        {
            var path = displayIcon.Trim();
            var comma = path.LastIndexOf(',');
            if (comma > 0 && int.TryParse(path[(comma + 1)..], out _))
            {
                path = path[..comma];
            }

            path = path.Trim().Trim('"');
            return File.Exists(path) ? path : null;
        }
    }
}
