import SwiftUI
import AppKit

#if !APPSTORE
/// The editor header's `AI Agents` pill: opens the list of agents Native Screen can add itself to (ADR-112).
/// Not in the App Store build, which has no agent access (ADR-85).
struct AIAgentsHeaderButton: View {
    @State private var isShowingPopover = false
    private var server: MCPServer { MCPServer.shared }

    var body: some View {
        SubToolbarPillButton(
            tooltip: "Connect an AI agent",
            edge: .bottom,
            isActive: isShowingPopover,
            height: 36,
            horizontalPadding: 10,
            cornerRadius: 6,
            action: { isShowingPopover.toggle() }
        ) {
            HStack(spacing: 6) {
                Image(systemName: "sparkles")
                    .font(.system(size: 13.0, weight: .medium))
                    .foregroundStyle(.ink.opacity(0.90))
                    .overlay(alignment: .topTrailing) {
                        // An agent is connected right now.
                        if !server.connectedClients.isEmpty {
                            Circle()
                                .fill(Color.green)
                                .frame(width: 6, height: 6)
                                .offset(x: 3, y: -2)
                        }
                    }
                Text("AI Agents")
                    .font(.system(size: 13.0, weight: .regular))
                    .foregroundStyle(.ink.opacity(0.92))
            }
            .fixedSize()
        }
        .popover(isPresented: $isShowingPopover, arrowEdge: .bottom) {
            AIAgentsPopoverView()
        }
    }
}

/// Every agent as a wrapping grid of chips; picking one shows the change to its config file and adds it.
struct AIAgentsPopoverView: View {
    private struct Row: Identifiable {
        let agent: MCPAgent
        let isPresent: Bool
        let icon: NSImage?
        let isAdded: Bool
        var id: String { agent.id }
    }

    @Environment(\.openSettings) private var openSettings
    @State private var rows: [Row] = []
    @State private var selected: MCPAgent?
    @State private var plan: MCPAgentPlan?
    @State private var errorText: String?
    @State private var didAdd = false
    @Bindable private var settings = AppSettings.shared
    private var server: MCPServer { MCPServer.shared }

    var body: some View {
        Group {
            if let selected {
                detail(selected)
            } else {
                list
            }
        }
        .padding(16)
        .frame(width: 480, alignment: .topLeading)
        .onAppear(perform: reload)
    }

    // MARK: List

    private var list: some View {
        VStack(alignment: .leading, spacing: 12) {
            VStack(alignment: .leading, spacing: 4) {
                Text("Connect an AI agent")
                    .font(.system(size: 13.5, weight: .semibold))
                    .accessibilityAddTraits(.isHeader)
                Text("Let an agent on this Mac record, edit and export your projects.")
                    .font(.system(size: 12))
                    .foregroundStyle(.secondary)
                    .fixedSize(horizontal: false, vertical: true)
            }

            FlowLayoutWrapRow(spacing: 8) {
                ForEach(rows) { row in
                    AgentChip(name: row.agent.name, icon: row.icon, isPresent: row.isPresent, isAdded: row.isAdded) {
                        open(row.agent)
                    }
                }
            }

            Divider()

            HStack(spacing: 8) {
                Text(verbatim: statusText)
                    .font(.system(size: 11.5))
                    .foregroundStyle(.secondary)
                    .lineLimit(2)
                Spacer(minLength: 8)
                Button("Open Settings") {
                    SettingsNavigation.shared.tab = .aiAgents
                    openSettings()
                }
                .buttonStyle(.link)
                .font(.system(size: 11.5))
            }
        }
    }

    private var statusText: String {
        if !settings.aiAgentsEnabled { return "Adding an agent also turns on AI agent access.".localizedUI }
        if server.connectedClients.isEmpty { return "Waiting for an agent to connect".localizedUI }
        return String(format: "Connected: %@".localizedUI, server.connectedClients.joined(separator: ", "))
    }

    // MARK: Detail

    @ViewBuilder
    private func detail(_ agent: MCPAgent) -> some View {
        VStack(alignment: .leading, spacing: 12) {
            HStack(spacing: 10) {
                AgentIcon(name: agent.name, icon: rows.first { $0.id == agent.id }?.icon, size: 28)
                VStack(alignment: .leading, spacing: 2) {
                    Text("Add Native Screen to \(agent.name)")
                        .font(.system(size: 13.5, weight: .semibold))
                        .accessibilityAddTraits(.isHeader)
                    SelectableLabel(text: subtitle(agent), size: 11.5)
                }
            }

            if let plan, !plan.diff.isEmpty {
                DiffView(lines: plan.diff, copyText: plan.snippet)
            }

            if let message = noteText(agent) {
                HStack(alignment: .top, spacing: 6) {
                    Image(systemName: errorText != nil ? "exclamationmark.triangle.fill" : (didAdd || plan?.state == .alreadyAdded ? "checkmark.circle.fill" : "info.circle"))
                        .foregroundStyle(errorText != nil ? Color.orange : (didAdd || plan?.state == .alreadyAdded ? Color.green : Color.secondary))
                        .font(.system(size: 12))
                    Text(verbatim: message)
                        .font(.system(size: 12))
                        .foregroundStyle(errorText != nil ? .primary : .secondary)
                        .fixedSize(horizontal: false, vertical: true)
                }
            }

            HStack {
                Button {
                    back()
                } label: {
                    Label("Back", systemImage: "chevron.left")
                }
                .controlSize(.large)
                Spacer()
                if didAdd || plan?.state == .alreadyAdded {
                    Button("Done") { back() }
                        .controlSize(.large)
                        .keyboardShortcut(.defaultAction)
                } else {
                    Button {
                        add()
                    } label: {
                        Text(verbatim: primaryTitle(agent))
                    }
                    .controlSize(.large)
                    .buttonStyle(.borderedProminent)
                    .tint(Color(red: 0.302, green: 0.184, blue: 0.961))
                    .keyboardShortcut(.defaultAction)
                    .disabled(plan == nil)
                }
            }
        }
    }

    private func subtitle(_ agent: MCPAgent) -> String {
        let path = "~/" + agent.configPath
        if let plan, !plan.fileExists {
            return String(format: "Native Screen will create %@ with this.".localizedUI, path)
        }
        return String(format: "Native Screen will add this to %@.".localizedUI, path)
    }

    private func primaryTitle(_ agent: MCPAgent) -> String {
        let format = plan?.state == .update ? "Update %@" : "Add to %@"
        return String(format: format.localizedUI, agent.configFileName)
    }

    private func noteText(_ agent: MCPAgent) -> String? {
        if let errorText { return errorText }
        if didAdd {
            let format = agent.afterAdding == .restartApp
                ? "Added. Quit and reopen %@ to use Native Screen."
                : "Added. Start a new session in %@ to use Native Screen."
            return String(format: format.localizedUI, agent.name)
        }
        switch plan?.state {
        case .alreadyAdded:
            return String(format: "Native Screen is already in %@.".localizedUI, agent.name)
        case .update:
            return "Native Screen is in this file with another path. Updating points it at this copy of the app.".localizedUI
        default:
            return nil
        }
    }

    // MARK: Actions

    private func reload() {
        let agents = MCPAgent.all
        var built: [Row] = []
        for agent in agents {
            let added = (try? MCPAgentInstaller.plan(for: agent))?.state == .alreadyAdded
            built.append(Row(agent: agent, isPresent: agent.isPresent, icon: agent.icon, isAdded: added))
        }
        // Agents found on this Mac first, keeping the catalog order within each group.
        rows = built.filter(\.isPresent) + built.filter { !$0.isPresent }
    }

    private func open(_ agent: MCPAgent) {
        didAdd = false
        errorText = nil
        do {
            plan = try MCPAgentInstaller.plan(for: agent)
        } catch {
            plan = nil
            errorText = error.localizedDescription
        }
        selected = agent
    }

    private func add() {
        guard let plan else { return }
        do {
            try MCPAgentInstaller.apply(plan)
            didAdd = true
            errorText = nil
        } catch {
            errorText = error.localizedDescription
            self.plan = try? MCPAgentInstaller.plan(for: plan.agent)
        }
    }

    private func back() {
        selected = nil
        plan = nil
        errorText = nil
        didAdd = false
        reload()
    }
}

// MARK: - Pieces

private struct AgentChip: View {
    let name: String
    let icon: NSImage?
    let isPresent: Bool
    let isAdded: Bool
    let action: () -> Void
    @State private var isHovering = false

    var body: some View {
        Button(action: action) {
            HStack(spacing: 7) {
                AgentIcon(name: name, icon: icon, size: 20)
                Text(verbatim: name)
                    .font(.system(size: 12.5, weight: .medium))
                    .foregroundStyle(.ink.opacity(isPresent ? 0.95 : 0.6))
                if isAdded {
                    Image(systemName: "checkmark.circle.fill")
                        .font(.system(size: 11))
                        .foregroundStyle(.green)
                }
            }
            .padding(.leading, 6)
            .padding(.trailing, 10)
            .frame(height: 32)
            .background(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .fill(Color.ink.opacity(isHovering ? 0.10 : 0.05))
            )
            .overlay(
                RoundedRectangle(cornerRadius: 8, style: .continuous)
                    .strokeBorder(Color.ink.opacity(0.10))
            )
            .contentShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
        }
        .buttonStyle(.plain)
        .onHover { isHovering = $0 }
        .help(isPresent ? "" : "Not found on this Mac".localizedUI)
        .accessibilityLabel(Text(verbatim: name))
        .accessibilityValue(Text(verbatim: isAdded ? "Added".localizedUI : (isPresent ? "" : "Not found on this Mac".localizedUI)))
    }
}

/// The agent's app icon, or a monogram when its app is not on this Mac (no third-party artwork ships with the app).
private struct AgentIcon: View {
    let name: String
    let icon: NSImage?
    let size: CGFloat

    var body: some View {
        if let icon {
            Image(nsImage: icon)
                .resizable()
                .interpolation(.high)
                .frame(width: size, height: size)
                .accessibilityHidden(true)
        } else {
            RoundedRectangle(cornerRadius: size * 0.24, style: .continuous)
                .fill(color.gradient)
                .frame(width: size * 0.84, height: size * 0.84)
                .overlay(
                    Text(verbatim: String(name.prefix(1)).uppercased())
                        .font(.system(size: size * 0.46, weight: .bold, design: .rounded))
                        .foregroundStyle(.white)
                )
                .frame(width: size, height: size)
                .accessibilityHidden(true)
        }
    }

    private var color: Color {
        let palette: [Color] = [.indigo, .teal, .orange, .pink, .blue, .purple, .green, .brown]
        let sum = name.unicodeScalars.reduce(0) { $0 + Int($1.value) }
        return palette[sum % palette.count]
    }
}

/// Wrapping text that can be selected and copied with ⌘C. SwiftUI's `.textSelection` is not used: its responder
/// is not an `NSText`, so the editor's ⌘C (key monitor and Edit > Copy) copied the current frame instead.
/// A selectable `NSTextField` edits through the field editor, an `NSTextView`, which both let through.
private struct SelectableLabel: NSViewRepresentable {
    let text: String
    let size: CGFloat

    func makeNSView(context: Context) -> NSTextField {
        let field = NSTextField(wrappingLabelWithString: text)
        field.isSelectable = true
        field.font = .systemFont(ofSize: size)
        field.textColor = .secondaryLabelColor
        field.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        return field
    }

    func updateNSView(_ field: NSTextField, context: Context) {
        if field.stringValue != text { field.stringValue = text }
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView field: NSTextField, context: Context) -> CGSize? {
        let width = proposal.width ?? 400
        field.preferredMaxLayoutWidth = width
        let fitting = field.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: width, height: .greatestFiniteMagnitude)) ?? .zero
        return CGSize(width: width, height: ceil(fitting.height))
    }
}

/// The diff as one read-only text view, so lines can be selected across and copied (⌘C or the context menu),
/// with a button that copies the server entry on its own.
private struct DiffView: View {
    let lines: [MCPDiffLine]
    let copyText: String
    @State private var didCopy = false
    @State private var resetTask: Task<Void, Never>?

    var body: some View {
        DiffTextRepresentable(lines: lines)
            .background(RoundedRectangle(cornerRadius: 8, style: .continuous).fill(Color.ink.opacity(0.05)))
            .overlay(RoundedRectangle(cornerRadius: 8, style: .continuous).strokeBorder(Color.ink.opacity(0.08)))
            .clipShape(RoundedRectangle(cornerRadius: 8, style: .continuous))
            .overlay(alignment: .topTrailing) {
                InstantTooltipButton(
                    tooltip: didCopy ? "Copied" : "Click to copy",
                    edge: .top,
                    size: 26,
                    cornerRadius: 6
                ) {
                    copy()
                } label: {
                    Image(systemName: didCopy ? "checkmark" : "doc.on.doc")
                        .font(.system(size: 12, weight: .medium))
                        .foregroundStyle(didCopy ? Color.green : Color.ink.opacity(0.75))
                        .contentTransition(.symbolEffect(.replace))
                }
                .background(
                    RoundedRectangle(cornerRadius: 6, style: .continuous)
                        .fill(.regularMaterial)
                )
                .padding(6)
            }
    }

    private func copy() {
        let pasteboard = NSPasteboard.general
        pasteboard.clearContents()
        pasteboard.setString(copyText, forType: .string)
        withAnimation(.easeOut(duration: 0.15)) { didCopy = true }
        AccessibilityNotification.Announcement("Copied".localizedUI).post()
        resetTask?.cancel()
        resetTask = Task { @MainActor in
            try? await Task.sleep(for: .seconds(2))
            guard !Task.isCancelled else { return }
            withAnimation(.easeOut(duration: 0.15)) { didCopy = false }
        }
    }
}

/// Wraps `DiffTextView` and sizes it to its text, up to `maxHeight`, scrolling past that.
private struct DiffTextRepresentable: NSViewRepresentable {
    let lines: [MCPDiffLine]
    var maxHeight: CGFloat = 280

    func makeNSView(context: Context) -> NSScrollView {
        let scroll = NSScrollView()
        scroll.drawsBackground = false
        scroll.hasVerticalScroller = true
        scroll.hasHorizontalScroller = false
        scroll.autohidesScrollers = true
        scroll.borderType = .noBorder

        let textView = DiffTextView(frame: .zero)
        textView.isEditable = false
        textView.isSelectable = true
        textView.isRichText = false
        textView.drawsBackground = false
        textView.textContainerInset = NSSize(width: 0, height: 6)
        textView.textContainer?.lineFragmentPadding = 0
        textView.textContainer?.widthTracksTextView = true
        textView.isVerticallyResizable = true
        textView.isHorizontallyResizable = false
        textView.autoresizingMask = [.width]
        textView.setAccessibilityLabel("Changes to the file".localizedUI)
        scroll.documentView = textView
        return scroll
    }

    func updateNSView(_ scroll: NSScrollView, context: Context) {
        guard let textView = scroll.documentView as? DiffTextView, textView.lines != lines else { return }
        textView.lines = lines
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView scroll: NSScrollView, context: Context) -> CGSize? {
        guard let textView = scroll.documentView as? DiffTextView,
              let container = textView.textContainer, let layout = textView.layoutManager else { return nil }
        let width = proposal.width ?? 448
        container.containerSize = NSSize(width: width, height: .greatestFiniteMagnitude)
        layout.ensureLayout(for: container)
        let height = layout.usedRect(for: container).height + textView.textContainerInset.height * 2
        return CGSize(width: width, height: min(maxHeight, ceil(height)))
    }
}

/// Read-only diff text. The `+`/`−` markers and the line colors are drawn beside and behind the text,
/// so a selection copies the file's own lines and nothing else.
private final class DiffTextView: NSTextView {
    static let kindKey = NSAttributedString.Key("NativeScreenDiffKind")
    private static let gutter: CGFloat = 22
    private static let font = NSFont.monospacedSystemFont(ofSize: 11, weight: .regular)

    var lines: [MCPDiffLine] = [] {
        didSet { rebuild() }
    }

    private func rebuild() {
        let paragraph = NSMutableParagraphStyle()
        paragraph.firstLineHeadIndent = Self.gutter
        paragraph.headIndent = Self.gutter
        paragraph.tailIndent = -10
        paragraph.lineSpacing = 2

        let text = NSMutableAttributedString()
        for (index, line) in lines.enumerated() {
            let isLast = index == lines.count - 1
            let body = (line.kind == .gap ? "⋯" : line.text) + (isLast ? "" : "\n")
            text.append(NSAttributedString(string: body, attributes: [
                .font: Self.font,
                .foregroundColor: Self.foreground(line.kind),
                .paragraphStyle: paragraph,
                Self.kindKey: line.kind,
            ]))
        }
        textStorage?.setAttributedString(text)
        setSelectedRange(NSRange(location: 0, length: 0))
        needsDisplay = true
    }

    private static func foreground(_ kind: MCPDiffLine.Kind) -> NSColor {
        switch kind {
        case .added: return .systemGreen
        case .removed: return .systemRed
        case .gap: return .tertiaryLabelColor
        case .context: return .secondaryLabelColor
        }
    }

    override func drawBackground(in rect: NSRect) {
        super.drawBackground(in: rect)
        guard let layout = layoutManager, let storage = textStorage else { return }
        let origin = textContainerOrigin
        let full = NSRange(location: 0, length: storage.length)
        let markerAttributes: [NSAttributedString.Key: Any] = [.font: Self.font]

        storage.enumerateAttribute(Self.kindKey, in: full) { value, range, _ in
            guard let kind = value as? MCPDiffLine.Kind, kind == .added || kind == .removed else { return }
            let color: NSColor = kind == .added ? .systemGreen : .systemRed
            // One run can hold several lines of the same kind: paint and mark each one.
            (storage.string as NSString).enumerateSubstrings(in: range, options: [.byParagraphs, .substringNotRequired]) { _, lineRange, enclosing, _ in
                let glyphs = layout.glyphRange(forCharacterRange: enclosing.length > 0 ? enclosing : lineRange, actualCharacterRange: nil)
                var lineRect = NSRect.null
                layout.enumerateLineFragments(forGlyphRange: glyphs) { fragment, _, _, _, _ in
                    lineRect = lineRect.union(fragment)
                }
                if lineRect.isNull {
                    lineRect = layout.extraLineFragmentRect
                }
                guard !lineRect.isNull else { return }
                let band = NSRect(x: 0, y: lineRect.minY + origin.y, width: self.bounds.width, height: lineRect.height)
                color.withAlphaComponent(0.12).setFill()
                band.fill()
                let marker = NSAttributedString(string: kind == .added ? "+" : "−", attributes: markerAttributes.merging([.foregroundColor: color]) { $1 })
                marker.draw(at: NSPoint(x: 10, y: band.minY))
            }
        }
    }

    // Plain text only: copying gives the file's lines without colors.
    override func writeSelection(to pboard: NSPasteboard, type: NSPasteboard.PasteboardType) -> Bool {
        guard let storage = textStorage else { return false }
        let selected = selectedRanges.map { (storage.string as NSString).substring(with: $0.rangeValue) }.joined(separator: "\n")
        pboard.clearContents()
        return pboard.setString(selected, forType: .string)
    }

    override var writablePasteboardTypes: [NSPasteboard.PasteboardType] { [.string] }
}

#endif
