import SwiftUI
import AppKit

/// `Native Screen > Settings...` (⌘,). Native toolbar tabs; only options the app actually supports.
/// The Settings tab being shown; also lets other parts of the app open Settings on a given tab.
@Observable
@MainActor
final class SettingsNavigation {
    static let shared = SettingsNavigation()
    enum Tab: String, CaseIterable { case general, recording, editing, quickExport, shortcuts, aiAgents }
    var tab: Tab = .general
}

struct SettingsView: View {
    @Bindable private var navigation = SettingsNavigation.shared
    /// The window height follows this, animated between tabs; `nil` until the first tab has been measured.
    @State private var height: CGFloat?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    var body: some View {
        TabView(selection: $navigation.tab) {
            GeneralSettingsTab()
                .tabItem { Label("General", systemImage: "gearshape") }
                .tag(SettingsNavigation.Tab.general)
            RecordingSettingsTab()
                .tabItem { Label("Recording", systemImage: "record.circle") }
                .tag(SettingsNavigation.Tab.recording)
            EditingSettingsTab()
                .tabItem { Label("Editing", systemImage: "pencil.and.outline") }
                .tag(SettingsNavigation.Tab.editing)
            QuickExportSettingsTab()
                .tabItem { Label("Quick export", systemImage: "square.and.arrow.up") }
                .tag(SettingsNavigation.Tab.quickExport)
            ShortcutsSettingsTab()
                .tabItem { Label("Shortcuts", systemImage: "command.circle") }
                .tag(SettingsNavigation.Tab.shortcuts)
            #if !APPSTORE
            AIAgentsSettingsTab()
                .tabItem { Label("AI Agents", systemImage: "sparkles") }
                .tag(SettingsNavigation.Tab.aiAgents)
            #endif
        }
        .frame(width: 720, height: height, alignment: .top)
        .onPreferenceChange(SettingsTabHeightKey.self) { measured in
            guard measured > 0, abs(measured - (height ?? 0)) > 0.5 else { return }
            if height == nil || reduceMotion {
                height = measured
            } else {
                withAnimation(.smooth(duration: 0.28)) { height = measured }
            }
        }
    }
}

/// Natural height of the tab being shown, measured apart from the window's current height.
private struct SettingsTabHeightKey: PreferenceKey {
    static let defaultValue: CGFloat = 0
    static func reduce(value: inout CGFloat, nextValue: () -> CGFloat) {
        value = max(value, nextValue())
    }
}


// MARK: - Building blocks

/// Title + explanation on the left, control on the right.
private struct SettingsRow<Control: View>: View {
    let title: String
    var description: String?
    /// The row's title names its single control (a switch or picker with a hidden label) for VoiceOver.
    /// Off for rows with several buttons, which have their own titles.
    var titleLabelsControl = true
    @ViewBuilder let control: Control

    var body: some View {
        HStack(alignment: .center, spacing: 24) {
            VStack(alignment: .leading, spacing: 4) {
                Text(title.localizedUI)
                    .font(.system(size: 13, weight: .medium))
                if let description {
                    Text(description.localizedUI)
                        .font(.system(size: 12))
                        .foregroundStyle(.secondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }
            .frame(maxWidth: .infinity, alignment: .leading)
            .accessibilityElement(children: .combine)
            if titleLabelsControl {
                control
                    .accessibilityLabel(Text(title.localizedUI))
            } else {
                control
            }
        }
        .padding(.vertical, 10)
    }
}

private struct SettingsPage<Content: View>: View {
    @ViewBuilder let content: Content

    var body: some View {
        VStack(alignment: .leading, spacing: 0) {
            content
        }
        .padding(.horizontal, 28)
        .padding(.vertical, 20)
        // Its own height, whatever the window's is now, so `SettingsView` can animate the window to it.
        .fixedSize(horizontal: false, vertical: true)
        .background(GeometryReader { proxy in
            Color.clear.preference(key: SettingsTabHeightKey.self, value: proxy.size.height)
        })
        .frame(maxHeight: .infinity, alignment: .top)
    }
}

private struct DirectoryRow: View {
    let title: String
    let path: String
    let onChoose: (URL) -> Void

    var body: some View {
        // An empty path is the App Store build before the user has picked a folder.
        SettingsRow(title: title, description: path.isEmpty ? "Not chosen yet" : (path as NSString).abbreviatingWithTildeInPath, titleLabelsControl: false) {
            HStack(spacing: 8) {
                Button("Show in Finder") {
                    NSWorkspace.shared.activateFileViewerSelecting([URL(fileURLWithPath: path)])
                }
                .disabled(path.isEmpty)
                Button("Change directory...") {
                    let panel = NSOpenPanel()
                    panel.canChooseDirectories = true
                    panel.canChooseFiles = false
                    panel.canCreateDirectories = true
                    panel.directoryURL = path.isEmpty
                        ? SandboxAccess.realHomeDirectory.appendingPathComponent("Movies", isDirectory: true)
                        : URL(fileURLWithPath: path)
                    panel.prompt = String(localized: "Choose")
                    if panel.runModal() == .OK, let url = panel.url {
                        onChoose(url)
                    }
                }
            }
        }
    }
}

// MARK: - General

private struct GeneralSettingsTab: View {
    @Bindable private var settings = AppSettings.shared
    @Bindable private var updater = AppUpdater.shared
    @State private var isConfirmingReset = false
    @State private var language = AppLanguage.current

    var body: some View {
        SettingsPage {
            SettingsRow(
                title: "Start Native Screen at login",
                description: "Automatically start Native Screen when you log in to your Mac."
            ) {
                Toggle("", isOn: $settings.launchAtLogin)
                    .toggleStyle(.switch)
                    .labelsHidden()
            }

            SettingsRow(
                title: "Appearance",
                description: "Light, dark, or follow the system setting. Also available in the command menu (⌘K)."
            ) {
                SlidingSegmentedControl(
                    selection: $settings.appearance,
                    options: AppSettings.Appearance.allCases.map { ($0, $0.title) }
                )
            }

            SettingsRow(
                title: "Language",
                description: "Language for Native Screen only. System follows the language order in System Settings."
            ) {
                Picker("", selection: Binding(
                    get: { language },
                    set: { newValue in
                        language = newValue
                        AppLanguage.choose(newValue)
                    }
                )) {
                    Text(AppLanguage.system.title).tag(AppLanguage.system)
                    Divider()
                    ForEach(AppLanguage.allCases.filter { $0 != .system }) { Text(verbatim: $0.title).tag($0) }
                }
                .labelsHidden()
                .fixedSize()
            }

            if language != AppLanguage.atLaunch {
                SettingsRow(title: "Restart Native Screen to use the new language.") {
                    Button("Restart Now") { AppLanguage.relaunch() }
                }
            }

            if AppUpdater.shared.isAvailable {
                SettingsRow(
                    title: "Check for updates automatically",
                    description: "Native Screen checks GitHub for a new version once a day and asks before installing it."
                ) {
                    Toggle("", isOn: $updater.automaticallyChecksForUpdates)
                        .toggleStyle(.switch)
                        .labelsHidden()
                }
            }

            #if APPSTORE
            SettingsRow(
                title: "Rate Native Screen",
                description: "If Native Screen helps you, a rating helps other people find it more easily.",
                titleLabelsControl: false
            ) {
                Button("Rate on the App Store") { ReviewPrompt.openStorePage() }
            }
            #endif

            SettingsRow(title: "Troubleshooting", description: CrashReports.lastCrashText, titleLabelsControl: false) {
                HStack(spacing: 8) {
                    Button("Open log folder") { CrashReports.openLogFolder() }
                    Button("Copy crash report") { CrashReports.copyNewest() }
                        .disabled(CrashLog.newestCrash() == nil)
                }
            }

            Divider().padding(.vertical, 8)

            Button(role: .destructive) {
                isConfirmingReset = true
            } label: {
                Text("Reset preferences")
                    .frame(maxWidth: .infinity)
            }
            .controlSize(.large)
            .confirmationDialog(
                "Reset all preferences?",
                isPresented: $isConfirmingReset
            ) {
                Button("Reset", role: .destructive) {
                    AppSettings.shared.resetAllPreferences()
                }
            } message: {
                Text("Settings return to their defaults. Your projects and presets are not deleted.")
            }

            SelectableLabel(text: Self.versionText, font: .systemFont(ofSize: 11), color: .secondaryLabelColor, alignment: .center)
                .frame(maxWidth: .infinity)
                .padding(.top, 4)
        }
    }

    /// "Version 1.0.9 (57, GitHub)": the build number, then where this copy came from, so a report names the build.
    /// Same text as Windows (`AppVersionText`). The channel names are not translated.
    private static var versionText: String {
        let info = Bundle.main.infoDictionary ?? [:]
        let version = info["CFBundleShortVersionString"] as? String ?? "?"
        #if DEBUG
        let channel = "Debug"
        #elseif APPSTORE
        let channel = "App Store"
        #else
        let channel = "GitHub"
        #endif
        let build = (info["CFBundleVersion"] as? String).flatMap { Int($0) }.flatMap { $0 > 0 ? "\($0), " : nil } ?? ""
        return "\(String(localized: "Version")) \(version) (\(build)\(channel))"
    }
}

// MARK: - Recording

private struct RecordingSettingsTab: View {
    @Bindable private var settings = AppSettings.shared
    @Bindable private var recorder = RecordingCoordinator.shared

    var body: some View {
        SettingsPage {
            DirectoryRow(title: "Save new projects to", path: settings.projectsDirectoryPath) { url in
                settings.projectsDirectoryPath = url.path
            }

            SettingsRow(title: "Countdown", description: "Time before the recording starts.") {
                SlidingSegmentedControl(
                    selection: $recorder.countdownOption,
                    options: RecordingCountdownOption.allCases.map { ($0, $0.label) }
                )
            }

            SettingsRow(
                title: "Highlight recorded area during recording",
                description: "The part of the screen that is not being recorded is slightly dimmed."
            ) {
                Toggle("", isOn: $recorder.highlightRecordedArea).toggleStyle(.switch).labelsHidden()
            }

            SettingsRow(title: "Hide desktop icons while recording") {
                Toggle("", isOn: $recorder.hideDesktopIcons).toggleStyle(.switch).labelsHidden()
            }

            SettingsRow(
                title: "Hide Dock icon while recording",
                description: "The app stays reachable from the recording bar and the menu bar icon."
            ) {
                Toggle("", isOn: $recorder.hideDockIcon).toggleStyle(.switch).labelsHidden()
            }

            SettingsRow(
                title: "Create zooms automatically",
                description: "Analyze clicks and typing during the recording and add zooms to every new project."
            ) {
                Toggle("", isOn: $recorder.autoCreateZooms).toggleStyle(.switch).labelsHidden()
            }

            SettingsRow(title: "After recording", description: "What happens when you stop a recording.") {
                Picker("", selection: $recorder.afterRecordingAction) {
                    ForEach(RecordingCoordinator.AfterRecordingAction.allCases) { Text($0.title).tag($0) }
                }
                .labelsHidden()
                .fixedSize()
            }

            SettingsRow(
                title: "Maximum camera resolution",
                description: "Highest resolution the camera is recorded at, if supported. Higher resolutions look better but use more resources while recording."
            ) {
                SlidingSegmentedControl(
                    selection: $recorder.cameraMaxResolution,
                    options: CameraMaxResolutionOption.allCases.map { ($0, $0.rawValue) }
                )
            }
        }
    }
}

// MARK: - Editing

private struct EditingSettingsTab: View {
    @Bindable private var settings = AppSettings.shared

    var body: some View {
        SettingsPage {
            SettingsRow(
                title: "Use last project settings as default for new recordings",
                description: "New projects start with the style of the last project you edited. A preset marked as default is used instead when there is one."
            ) {
                Toggle("", isOn: $settings.useLastProjectSettings).toggleStyle(.switch).labelsHidden()
            }

            SettingsRow(
                title: "Use autosave",
                description: "Save project changes automatically. When off, save with ⌘S; closing a project with unsaved changes asks first."
            ) {
                Toggle("", isOn: $settings.autosaveEnabled).toggleStyle(.switch).labelsHidden()
            }

            DirectoryRow(title: "Save presets in", path: settings.presetsDirectoryPath) { url in
                settings.presetsDirectoryPath = url.path
            }
        }
    }
}

// MARK: - AI agents

/// Turns the MCP server on and gives the line to paste into each client (ADR-52).
private struct AIAgentsSettingsTab: View {
    @Bindable private var settings = AppSettings.shared
    private var server: MCPServer { MCPServer.shared }
    @State private var copiedClient: String?

    /// The executable MCP clients run with `--mcp`. Inside the app bundle, so it moves and updates with the app.
    private var executablePath: String {
        Bundle.main.executablePath ?? "/Applications/Native Screen.app/Contents/MacOS/Native Screen"
    }

    private var clients: [(id: String, title: String, text: String)] {
        let exe = executablePath
        let json = """
        {
          "mcpServers": {
            "nativescreen": {
              "command": "\(exe)",
              "args": ["--mcp"]
            }
          }
        }
        """
        return [
            ("claude-code", "Claude Code", "claude mcp add nativescreen -- \"\(exe)\" --mcp"),
            ("codex", "Codex", "codex mcp add nativescreen -- \"\(exe)\" --mcp"),
            ("json", "Claude Desktop, Cursor and other apps", json),
        ]
    }

    private var statusText: String {
        if !settings.aiAgentsEnabled { return "Off".localizedUI }
        if let error = server.lastError { return error }
        if server.connectedClients.isEmpty { return "Waiting for an agent to connect".localizedUI }
        return String(format: "Connected: %@".localizedUI, server.connectedClients.joined(separator: ", "))
    }

    var body: some View {
        SettingsPage {
            SettingsRow(
                title: "Allow AI agents to control Native Screen",
                description: "Claude, Codex, Cursor and other MCP apps can record, edit, change settings and export for you. They connect on this Mac only."
            ) {
                Toggle("", isOn: $settings.aiAgentsEnabled).toggleStyle(.switch).labelsHidden()
            }

            SettingsRow(title: "Status", titleLabelsControl: false) {
                Text(verbatim: statusText)
                    .font(.system(size: 12.5))
                    .foregroundStyle(.secondary)
                    .multilineTextAlignment(.trailing)
            }

            Divider().padding(.vertical, 6)

            Text("Connect an agent")
                .font(.system(size: 13, weight: .semibold))
                .padding(.top, 4)
                .accessibilityAddTraits(.isHeader)
            Text("Paste this in the agent’s terminal or settings. The agent starts Native Screen when it needs it.")
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
                .padding(.bottom, 4)

            ForEach(clients, id: \.id) { client in
                VStack(alignment: .leading, spacing: 6) {
                    HStack {
                        Text(client.title.localizedUI)
                            .font(.system(size: 13, weight: .medium))
                        Spacer()
                        Button((copiedClient == client.id ? "Copied" : "Copy").localizedUI) {
                            let pb = NSPasteboard.general
                            pb.clearContents()
                            pb.setString(client.text, forType: .string)
                            copiedClient = client.id
                        }
                        .accessibilityLabel(Text(String(format: "Copy %@".localizedUI, client.title.localizedUI)))
                    }
                    SelectableLabel(text: client.text, font: .monospacedSystemFont(ofSize: 11.5, weight: .regular))
                        .padding(8)
                        .frame(maxWidth: .infinity, alignment: .leading)
                        .background(RoundedRectangle(cornerRadius: 6).fill(Color.primary.opacity(0.06)))
                }
                .padding(.vertical, 6)
            }

            Text("Every edit an agent makes shows in the editor and can be undone with ⌘Z. Recording shows the recording bar and its countdown. A deleted project goes to the Trash.")
                .font(.system(size: 11.5))
                .foregroundStyle(.secondary)
                .fixedSize(horizontal: false, vertical: true)
                .padding(.top, 8)
        }
    }
}

// MARK: - Quick export

private struct QuickExportSettingsTab: View {
    @Bindable private var settings = AppSettings.shared

    private var config: Binding<HardwareVideoExporter.ExportConfiguration> {
        Binding(
            get: { settings.quickExportConfig },
            set: { newValue in
                var normalized = newValue
                normalized.normalizeForConstraints()
                settings.quickExportConfig = normalized
            }
        )
    }

    var body: some View {
        SettingsPage {
            Text("Used by Quick export to clipboard (⌥⌘C), Quick export to file (⌥⌘S), and the Export actions after recording.")
                .font(.system(size: 12))
                .foregroundStyle(.secondary)
                .padding(.bottom, 6)

            SettingsRow(title: "Format") {
                SlidingSegmentedControl(
                    selection: config.format,
                    options: HardwareVideoExporter.ExportFormat.allCases.map { ($0, $0.label) }
                )
            }

            SettingsRow(title: "Frame rate") {
                Picker("", selection: config.fps) {
                    ForEach(config.wrappedValue.format.allowedFPSModes, id: \.self) { Text("\($0) FPS").tag($0) }
                }
                .labelsHidden()
                .fixedSize()
            }

            SettingsRow(title: "Resolution") {
                SlidingSegmentedControl(
                    selection: config.resolutionHeight,
                    options: config.wrappedValue.resolutionChoices.filter(config.wrappedValue.isResolutionEnabled).map {
                        ($0, HardwareVideoExporter.ExportConfiguration.resolutionLabel(forHeight: $0))
                    }
                )
            }

            switch config.wrappedValue.format {
            case .mp4:
                SettingsRow(title: "Compression", description: config.wrappedValue.compression.descriptionText) {
                    SlidingSegmentedControl(
                        selection: config.compression,
                        options: HardwareVideoExporter.ExportCompression.allCases.map { ($0, $0.label) }
                    )
                }
                SettingsRow(title: "Codec", description: config.wrappedValue.mp4Codec.descriptionText) {
                    Picker("", selection: config.mp4Codec) {
                        ForEach(HardwareVideoExporter.MP4CodecOption.allCases) { Text($0.label).tag($0) }
                    }
                    .labelsHidden()
                    .fixedSize()
                }
            case .prores:
                SettingsRow(title: "ProRes profile", description: config.wrappedValue.proResProfile.descriptionText) {
                    Picker("", selection: config.proResProfile) {
                        ForEach(HardwareVideoExporter.ProResProfileOption.allCases) { Text($0.label).tag($0) }
                    }
                    .labelsHidden()
                    .fixedSize()
                }
            case .gif:
                SettingsRow(title: "High quality") {
                    Toggle("", isOn: config.gifHighQuality).toggleStyle(.switch).labelsHidden()
                }
                SettingsRow(title: "Disable loop") {
                    Toggle("", isOn: config.gifDisableLoop).toggleStyle(.switch).labelsHidden()
                }
            }
        }
        .animation(.easeOut(duration: 0.15), value: settings.quickExportConfig.format)
    }
}

// MARK: - Shortcuts

/// Read-only reference of the keyboard shortcuts the app supports (they are not customizable yet).
private struct ShortcutsSettingsTab: View {
    private enum Section: String, CaseIterable, Identifiable {
        case recording = "Recording"
        case editing = "Editing"
        var id: String { rawValue }
    }

    private struct Shortcut: Identifiable {
        let icon: String
        let title: String
        let keys: String
        var id: String { title }
    }

    @State private var section: Section = .recording

    private let recordingShortcuts: [Shortcut] = [
        Shortcut(icon: "record.circle", title: "New recording", keys: "⌃ ⌘ ↩"),
        Shortcut(icon: "rectangle.inset.bottomleft.filled", title: "Record entire display", keys: "⌥ ⌘ 3"),
        Shortcut(icon: "macwindow", title: "Record single window", keys: "⌥ ⌘ 4"),
        Shortcut(icon: "rectangle.dashed", title: "Record area", keys: "⌥ ⌘ 5"),
        Shortcut(icon: "record.circle", title: "Show / hide recording widget", keys: "⌥ ⌘ '"),
        Shortcut(icon: "stop.circle", title: "Finish recording", keys: RecordingShortcuts.Action.finish.keys),
        Shortcut(icon: "pause.circle", title: "Pause recording", keys: RecordingShortcuts.Action.pause.keys)
    ]

    private let editingShortcuts: [Shortcut] = [
        Shortcut(icon: "playpause", title: "Play or pause", keys: "Space"),
        Shortcut(icon: "scissors", title: "Split clip at playhead", keys: "C"),
        Shortcut(icon: "scissors", title: "Split mode (hold)", keys: "⌥"),
        Shortcut(icon: "arrow.left.and.right", title: "Previous / next frame", keys: "← →"),
        Shortcut(icon: "arrow.left.and.right", title: "Jump back 2s / forward 1s", keys: "⇧ ← →"),
        Shortcut(icon: "backward.end", title: "Go to start / end", keys: "⌘ ← →"),
        Shortcut(icon: "trash", title: "Delete selected item", keys: "⌫"),
        Shortcut(icon: "doc.on.doc", title: "Copy / cut / paste zoom or mask", keys: "⌘ C  ⌘ X  ⌘ V"),
        Shortcut(icon: "plus.square.on.square", title: "Duplicate zoom", keys: "⌘ D"),
        Shortcut(icon: "eye.slash", title: "Hide or show camera", keys: "H"),
        Shortcut(icon: "plus.magnifyingglass", title: "Zoom timeline in / out", keys: "⌘ +  ⌘ −"),
        Shortcut(icon: "command", title: "Command menu", keys: "⌘ K"),
        Shortcut(icon: "sidebar.right", title: "Sidebar tabs", keys: "⌘ 1 ... ⌘ 0"),
        Shortcut(icon: "arrow.uturn.backward", title: "Undo / redo", keys: "⌘ Z  ⇧ ⌘ Z"),
        Shortcut(icon: "square.and.arrow.down", title: "Save", keys: "⌘ S"),
        Shortcut(icon: "square.and.arrow.up", title: "Export", keys: "⇧ ⌘ E"),
        Shortcut(icon: "doc.on.clipboard", title: "Quick export to clipboard", keys: "⌥ ⌘ C"),
        Shortcut(icon: "square.and.arrow.up", title: "Quick export to file", keys: "⌥ ⌘ S")
    ]

    var body: some View {
        SettingsPage {
            SlidingSegmentedControl(
                selection: $section,
                options: Section.allCases.map { ($0, $0.rawValue.localizedUI) }
            )
            .accessibilityLabel(Text("Shortcuts"))
            .frame(maxWidth: .infinity)
            .padding(.bottom, 8)

            ForEach(section == .recording ? recordingShortcuts : editingShortcuts) { shortcut in
                HStack(spacing: 12) {
                    Image(systemName: shortcut.icon)
                        .frame(width: 20)
                        .foregroundStyle(.secondary)
                        .accessibilityHidden(true)
                    Text(shortcut.title.localizedUI)
                        .font(.system(size: 13))
                    Spacer()
                    Text(shortcut.keys)
                        .font(.system(size: 12.5, weight: .medium).monospaced())
                        .padding(.horizontal, 10)
                        .padding(.vertical, 4)
                        .background(RoundedRectangle(cornerRadius: 6).fill(Color.primary.opacity(0.07)))
                        .overlay(RoundedRectangle(cornerRadius: 6).strokeBorder(Color.primary.opacity(0.10)))
                }
                .padding(.vertical, 6)
                .accessibilityElement(children: .combine)
            }

            Text(section == .recording
                 ? "Recording shortcuts work while Native Screen is the active app."
                 : "Editing shortcuts work in a project window.")
                .font(.system(size: 11.5))
                .foregroundStyle(.secondary)
                .padding(.top, 10)
            if section == .recording {
                Text("Finish and pause also work in other apps during a recording.")
                    .font(.system(size: 11.5))
                    .foregroundStyle(.secondary)
            }
        }
    }
}
