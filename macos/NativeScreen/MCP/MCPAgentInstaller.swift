import Foundation
import AppKit

#if !APPSTORE
/// Adds Native Screen to an AI agent's MCP config file, so the user does not have to paste anything (ADR-112).
///
/// The edit is spliced into the file's own text: the rest of the file keeps its order, spacing and comments,
/// and the diff shown before writing is exactly what changes.
struct MCPAgent: Identifiable, Hashable {
    enum Format: Hashable {
        /// A JSON (or JSONC) object; the server goes under `containerKey`, built by `entry`.
        case json(containerKey: String, entry: MCPEntryStyle)
        /// Codex's `config.toml`: a `[mcp_servers.<name>]` table.
        case codexTOML
    }

    let id: String
    let name: String
    /// The config file, from the home folder.
    let configPath: String
    let format: Format
    /// The agent's app, for its icon and to tell it is installed. CLI agents borrow their company's app icon.
    let bundleIDs: [String]
    /// Folders or files whose presence means the agent is used on this Mac (CLI agents have no app).
    let presencePaths: [String]
    /// Shown after adding: how the agent picks the server up.
    let afterAdding: AfterAdding

    enum AfterAdding { case restartApp, newSession }

    var configURL: URL {
        URL(fileURLWithPath: NSHomeDirectory()).appendingPathComponent(configPath)
    }

    var configFileName: String { (configPath as NSString).lastPathComponent }

    static let serverName = "nativescreen"

    /// Every agent the popover offers, in display order before sorting by presence.
    static let all: [MCPAgent] = [
        MCPAgent(id: "claude-desktop", name: "Claude Desktop",
                 configPath: "Library/Application Support/Claude/claude_desktop_config.json",
                 format: .json(containerKey: "mcpServers", entry: .commandArgs),
                 bundleIDs: ["com.anthropic.claudefordesktop"], presencePaths: [], afterAdding: .restartApp),
        MCPAgent(id: "claude-code", name: "Claude Code",
                 configPath: ".claude.json",
                 format: .json(containerKey: "mcpServers", entry: .typedStdio),
                 bundleIDs: ["com.anthropic.claudefordesktop"], presencePaths: [".claude.json", ".claude"], afterAdding: .newSession),
        MCPAgent(id: "codex", name: "Codex",
                 configPath: ".codex/config.toml",
                 format: .codexTOML,
                 bundleIDs: ["com.openai.codex", "com.openai.chat"], presencePaths: [".codex"], afterAdding: .newSession),
        MCPAgent(id: "cursor", name: "Cursor",
                 configPath: ".cursor/mcp.json",
                 format: .json(containerKey: "mcpServers", entry: .commandArgs),
                 bundleIDs: ["com.todesktop.230313mzl4w4u92"], presencePaths: [".cursor"], afterAdding: .newSession),
        MCPAgent(id: "vscode", name: "VS Code",
                 configPath: "Library/Application Support/Code/User/mcp.json",
                 format: .json(containerKey: "servers", entry: .typedStdio),
                 bundleIDs: ["com.microsoft.VSCode"], presencePaths: [], afterAdding: .newSession),
        MCPAgent(id: "windsurf", name: "Windsurf",
                 configPath: ".codeium/windsurf/mcp_config.json",
                 format: .json(containerKey: "mcpServers", entry: .commandArgs),
                 bundleIDs: ["com.exafunction.windsurf"], presencePaths: [".codeium/windsurf"], afterAdding: .newSession),
        MCPAgent(id: "gemini-cli", name: "Gemini CLI",
                 configPath: ".gemini/settings.json",
                 format: .json(containerKey: "mcpServers", entry: .commandArgs),
                 bundleIDs: [], presencePaths: [".gemini"], afterAdding: .newSession),
        MCPAgent(id: "kiro", name: "Kiro",
                 configPath: ".kiro/settings/mcp.json",
                 format: .json(containerKey: "mcpServers", entry: .commandArgs),
                 bundleIDs: ["dev.kiro.desktop"], presencePaths: [".kiro"], afterAdding: .newSession),
        MCPAgent(id: "opencode", name: "opencode",
                 configPath: ".config/opencode/opencode.json",
                 format: .json(containerKey: "mcp", entry: .opencode),
                 bundleIDs: ["ai.opencode.desktop"], presencePaths: [".config/opencode"], afterAdding: .newSession),
        MCPAgent(id: "qwen-code", name: "Qwen Code",
                 configPath: ".qwen/settings.json",
                 format: .json(containerKey: "mcpServers", entry: .commandArgs),
                 bundleIDs: [], presencePaths: [".qwen"], afterAdding: .newSession),
        MCPAgent(id: "factory-droid", name: "Factory Droid",
                 configPath: ".factory/mcp.json",
                 format: .json(containerKey: "mcpServers", entry: .typedStdio),
                 bundleIDs: [], presencePaths: [".factory"], afterAdding: .newSession),
        MCPAgent(id: "lm-studio", name: "LM Studio",
                 configPath: ".lmstudio/mcp.json",
                 format: .json(containerKey: "mcpServers", entry: .commandArgs),
                 bundleIDs: ["ai.elementlabs.lmstudio"], presencePaths: [".lmstudio"], afterAdding: .restartApp),
    ]

    static func == (a: MCPAgent, b: MCPAgent) -> Bool { a.id == b.id }
    func hash(into hasher: inout Hasher) { hasher.combine(id) }

    // MARK: - On this Mac

    var appURL: URL? {
        for id in bundleIDs {
            if let url = NSWorkspace.shared.urlForApplication(withBundleIdentifier: id) { return url }
        }
        return nil
    }

    /// The agent's app is installed, or its config folder exists.
    var isPresent: Bool {
        let fm = FileManager.default
        if presencePaths.contains(where: { fm.fileExists(atPath: NSHomeDirectory() + "/" + $0) }) { return true }
        // An app shared with another agent (Claude Code uses Claude's icon) does not mean this agent is used.
        if presencePaths.isEmpty, appURL != nil { return true }
        return fm.fileExists(atPath: configURL.path)
    }

    /// The agent's own app icon when it is installed; nil means the popover draws a monogram.
    var icon: NSImage? {
        guard let url = appURL else { return nil }
        return NSWorkspace.shared.icon(forFile: url.path)
    }
}

/// How one agent writes a stdio server.
enum MCPEntryStyle: Hashable {
    /// `{ "command": ..., "args": [...] }`
    case commandArgs
    /// `{ "type": "stdio", "command": ..., "args": [...] }`
    case typedStdio
    /// `{ "type": "local", "command": [..., ...], "enabled": true }`
    case opencode

    func value(executable: String) -> OrderedJSON {
        switch self {
        case .commandArgs:
            return .object([("command", .string(executable)), ("args", .array([.string("--mcp")]))])
        case .typedStdio:
            return .object([("type", .string("stdio")), ("command", .string(executable)), ("args", .array([.string("--mcp")]))])
        case .opencode:
            return .object([("type", .string("local")), ("command", .array([.string(executable), .string("--mcp")])), ("enabled", .bool(true))])
        }
    }
}

// MARK: - Plan and apply

/// What adding Native Screen to one agent would do to its config file.
struct MCPAgentPlan {
    enum State: Equatable {
        /// Not in the file yet.
        case add
        /// In the file with another command (the app moved, or an older entry).
        case update
        /// Already there, exactly as it would be written.
        case alreadyAdded
    }

    let agent: MCPAgent
    let state: State
    let fileExists: Bool
    let oldText: String
    let newText: String
    /// The changed lines with a little context around them, for the popover.
    let diff: [MCPDiffLine]
    /// The server entry on its own, as a whole file would hold it, for users who paste it themselves.
    let snippet: String
}

enum MCPAgentInstallError: LocalizedError {
    case unreadable(String)
    case notAnObject(String)
    case writeFailed(String)

    var errorDescription: String? {
        switch self {
        case .unreadable(let file):
            return String(format: "%@ could not be read. Fix it or add Native Screen in the agent’s own settings.".localizedUI, file)
        case .notAnObject(let key):
            return String(format: "“%@” in this file is not an object, so Native Screen cannot add itself there.".localizedUI, key)
        case .writeFailed(let reason):
            return reason
        }
    }
}

enum MCPAgentInstaller {
    /// The executable agents start with `--mcp`, inside the app bundle so it moves and updates with the app.
    static var executablePath: String {
        Bundle.main.executablePath ?? "/Applications/Native Screen.app/Contents/MacOS/Native Screen"
    }

    static func plan(for agent: MCPAgent) throws -> MCPAgentPlan {
        let url = agent.configURL.resolvingSymlinksInPath()
        let exists = FileManager.default.fileExists(atPath: url.path)
        let oldText: String
        if exists {
            guard let data = FileManager.default.contents(atPath: url.path),
                  let text = String(data: data, encoding: .utf8) else {
                throw MCPAgentInstallError.unreadable(agent.configFileName)
            }
            oldText = text
        } else {
            oldText = ""
        }

        let exe = executablePath
        let edit: (text: String, state: MCPAgentPlan.State)
        let snippet: String
        switch agent.format {
        case .json(let containerKey, let style):
            edit = try JSONConfigEditor.upsert(
                in: oldText,
                containerKey: containerKey,
                name: MCPAgent.serverName,
                value: style.value(executable: exe),
                fileName: agent.configFileName
            )
            snippet = OrderedJSON.object([(containerKey, .object([(MCPAgent.serverName, style.value(executable: exe))]))])
                .text(indent: "", unit: "  ")
        case .codexTOML:
            edit = CodexTOMLEditor.upsert(in: oldText, name: MCPAgent.serverName, executable: exe)
            snippet = CodexTOMLEditor.block(name: MCPAgent.serverName, executable: exe)
        }
        return MCPAgentPlan(
            agent: agent,
            state: edit.state,
            fileExists: exists,
            oldText: oldText,
            newText: edit.text,
            diff: MCPDiffLine.diff(old: oldText, new: edit.text),
            snippet: snippet
        )
    }

    /// Writes the planned text, unless the file changed since the plan was made. Turns agent access on.
    static func apply(_ plan: MCPAgentPlan) throws {
        let fresh = try self.plan(for: plan.agent)
        guard fresh.oldText == plan.oldText else {
            throw MCPAgentInstallError.writeFailed("The file changed while it was shown. Look at the new version and add again.".localizedUI)
        }
        if fresh.state != .alreadyAdded {
            let url = plan.agent.configURL.resolvingSymlinksInPath()
            do {
                try FileManager.default.createDirectory(at: url.deletingLastPathComponent(), withIntermediateDirectories: true)
                try Data(fresh.newText.utf8).write(to: url, options: .atomic)
            } catch {
                throw MCPAgentInstallError.writeFailed(error.localizedDescription)
            }
        }
        if !AppSettings.shared.aiAgentsEnabled {
            AppSettings.shared.aiAgentsEnabled = true
        }
    }
}

// MARK: - JSON written in a fixed key order

/// A JSON value whose object keys keep the order they were given, for text the user reads in a diff.
indirect enum OrderedJSON: Equatable {
    case string(String)
    case bool(Bool)
    case array([OrderedJSON])
    case object([(String, OrderedJSON)])

    static func == (a: OrderedJSON, b: OrderedJSON) -> Bool {
        switch (a, b) {
        case (.string(let x), .string(let y)): return x == y
        case (.bool(let x), .bool(let y)): return x == y
        case (.array(let x), .array(let y)): return x == y
        case (.object(let x), .object(let y)):
            return x.count == y.count && zip(x, y).allSatisfy { $0.0 == $1.0 && $0.1 == $1.1 }
        default: return false
        }
    }

    /// Pretty text. Arrays of plain values stay on one line; `indent` is the indentation of the line the value starts on.
    func text(indent: String, unit: String) -> String {
        switch self {
        case .string(let s): return Self.quote(s)
        case .bool(let b): return b ? "true" : "false"
        case .array(let items):
            if items.allSatisfy({ if case .object = $0 { return false } else if case .array = $0 { return false } else { return true } }) {
                return "[" + items.map { $0.text(indent: indent, unit: unit) }.joined(separator: ", ") + "]"
            }
            let inner = indent + unit
            return "[\n" + items.map { inner + $0.text(indent: inner, unit: unit) }.joined(separator: ",\n") + "\n" + indent + "]"
        case .object(let members):
            if members.isEmpty { return "{}" }
            let inner = indent + unit
            return "{\n" + members.map { inner + Self.quote($0.0) + ": " + $0.1.text(indent: inner, unit: unit) }.joined(separator: ",\n") + "\n" + indent + "}"
        }
    }

    /// Reads a value parsed by `JSONSerialization`, ignoring key order (used to compare with what is in the file).
    init?(foundation value: Any) {
        switch value {
        case let s as String: self = .string(s)
        case let n as NSNumber where CFGetTypeID(n) == CFBooleanGetTypeID(): self = .bool(n.boolValue)
        case let a as [Any]:
            var items: [OrderedJSON] = []
            for item in a {
                guard let v = OrderedJSON(foundation: item) else { return nil }
                items.append(v)
            }
            self = .array(items)
        case let d as [String: Any]:
            var members: [(String, OrderedJSON)] = []
            for key in d.keys.sorted() {
                guard let v = OrderedJSON(foundation: d[key]!) else { return nil }
                members.append((key, v))
            }
            self = .object(members)
        default: return nil
        }
    }

    var sortedKeys: OrderedJSON {
        switch self {
        case .array(let items): return .array(items.map(\.sortedKeys))
        case .object(let members): return .object(members.map { ($0.0, $0.1.sortedKeys) }.sorted { $0.0 < $1.0 })
        default: return self
        }
    }

    static func quote(_ s: String) -> String {
        var out = "\""
        for scalar in s.unicodeScalars {
            switch scalar {
            case "\"": out += "\\\""
            case "\\": out += "\\\\"
            case "\n": out += "\\n"
            case "\r": out += "\\r"
            case "\t": out += "\\t"
            case let c where c.value < 0x20: out += String(format: "\\u%04x", c.value)
            default: out.unicodeScalars.append(scalar)
            }
        }
        return out + "\""
    }
}

// MARK: - JSON(C) with byte ranges

/// Reads JSON, plus the comments and trailing commas editors allow (JSONC), keeping where every value sits,
/// so a member can be inserted or replaced without rewriting the rest of the file.
struct JSONSpanParser {
    struct Member {
        let key: String
        /// The whole member line's start: the key's opening quote.
        let keyStart: Int
        let value: Node
    }

    struct Node {
        enum Kind { case object, array, string, other }
        let kind: Kind
        let range: Range<Int>
        let members: [Member]

        func member(_ key: String) -> Member? { members.last { $0.key == key } }
    }

    struct Failure: Error {}

    private let bytes: [UInt8]
    /// Where reading stopped.
    private(set) var i = 0

    init(_ bytes: [UInt8]) { self.bytes = bytes }

    /// The top-level value, or nil when the text is only whitespace and comments.
    static func parseDocument(_ bytes: [UInt8]) throws -> Node? {
        var parser = JSONSpanParser(bytes)
        parser.skipTrivia()
        if parser.i >= bytes.count { return nil }
        let node = try parser.value()
        parser.skipTrivia()
        guard parser.i == bytes.count else { throw Failure() }
        return node
    }

    /// Skips whitespace, `// line` and `/* block */` comments.
    mutating func skipTrivia() {
        while i < bytes.count {
            let c = bytes[i]
            if c == 0x20 || c == 0x09 || c == 0x0A || c == 0x0D {
                i += 1
            } else if c == 0x2F, i + 1 < bytes.count, bytes[i + 1] == 0x2F {
                while i < bytes.count, bytes[i] != 0x0A { i += 1 }
            } else if c == 0x2F, i + 1 < bytes.count, bytes[i + 1] == 0x2A {
                i += 2
                while i + 1 < bytes.count, !(bytes[i] == 0x2A && bytes[i + 1] == 0x2F) { i += 1 }
                i = min(bytes.count, i + 2)
            } else if c == 0xEF, i + 2 < bytes.count, bytes[i + 1] == 0xBB, bytes[i + 2] == 0xBF {
                i += 3 // byte order mark
            } else {
                return
            }
        }
    }

    private mutating func value() throws -> Node {
        guard i < bytes.count else { throw Failure() }
        switch bytes[i] {
        case UInt8(ascii: "{"): return try object()
        case UInt8(ascii: "["): return try array()
        case UInt8(ascii: "\""):
            let start = i
            _ = try string()
            return Node(kind: .string, range: start..<i, members: [])
        default:
            let start = i
            while i < bytes.count {
                let c = bytes[i]
                if c == UInt8(ascii: ",") || c == UInt8(ascii: "}") || c == UInt8(ascii: "]") || c == 0x20 || c == 0x09 || c == 0x0A || c == 0x0D || c == UInt8(ascii: "/") { break }
                i += 1
            }
            guard i > start else { throw Failure() }
            return Node(kind: .other, range: start..<i, members: [])
        }
    }

    private mutating func string() throws -> String {
        let start = i
        i += 1
        while i < bytes.count {
            if bytes[i] == UInt8(ascii: "\\") { i += 2; continue }
            if bytes[i] == UInt8(ascii: "\"") {
                i += 1
                let raw = Data(bytes[start..<i])
                guard let decoded = try? JSONSerialization.jsonObject(with: raw, options: .fragmentsAllowed) as? String else { throw Failure() }
                return decoded
            }
            i += 1
        }
        throw Failure()
    }

    private mutating func object() throws -> Node {
        let start = i
        i += 1
        var members: [Member] = []
        while true {
            skipTrivia()
            guard i < bytes.count else { throw Failure() }
            if bytes[i] == UInt8(ascii: "}") { i += 1; break }
            guard bytes[i] == UInt8(ascii: "\"") else { throw Failure() }
            let keyStart = i
            let key = try string()
            skipTrivia()
            guard i < bytes.count, bytes[i] == UInt8(ascii: ":") else { throw Failure() }
            i += 1
            skipTrivia()
            let v = try value()
            members.append(Member(key: key, keyStart: keyStart, value: v))
            skipTrivia()
            guard i < bytes.count else { throw Failure() }
            if bytes[i] == UInt8(ascii: ",") { i += 1; continue }
            if bytes[i] == UInt8(ascii: "}") { i += 1; break }
            throw Failure()
        }
        return Node(kind: .object, range: start..<i, members: members)
    }

    private mutating func array() throws -> Node {
        let start = i
        i += 1
        while true {
            skipTrivia()
            guard i < bytes.count else { throw Failure() }
            if bytes[i] == UInt8(ascii: "]") { i += 1; break }
            _ = try value()
            skipTrivia()
            guard i < bytes.count else { throw Failure() }
            if bytes[i] == UInt8(ascii: ",") { i += 1; continue }
            if bytes[i] == UInt8(ascii: "]") { i += 1; break }
            throw Failure()
        }
        return Node(kind: .array, range: start..<i, members: [])
    }
}

enum JSONConfigEditor {
    /// Puts `name: value` inside the top-level `containerKey` object, creating what is missing.
    static func upsert(
        in text: String,
        containerKey: String,
        name: String,
        value: OrderedJSON,
        fileName: String
    ) throws -> (text: String, state: MCPAgentPlan.State) {
        let bytes = Array(text.utf8)
        let root: JSONSpanParser.Node?
        do {
            root = try JSONSpanParser.parseDocument(bytes)
        } catch {
            throw MCPAgentInstallError.unreadable(fileName)
        }

        guard let root else {
            // Missing or empty file.
            let unit = "  "
            let body = OrderedJSON.object([(containerKey, .object([(name, value)]))]).text(indent: "", unit: unit)
            return (body + "\n", .add)
        }
        guard root.kind == .object else { throw MCPAgentInstallError.unreadable(fileName) }
        let unit = indentUnit(bytes, root: root)

        if let container = root.member(containerKey) {
            guard container.value.kind == .object else { throw MCPAgentInstallError.notAnObject(containerKey) }
            let containerIndent = lineIndent(bytes, at: container.keyStart)
            let memberIndent = containerIndent + unit
            if let existing = container.value.member(name) {
                let currentText = String(decoding: bytes[existing.value.range], as: UTF8.self)
                if let parsed = try? JSONSerialization.jsonObject(with: Data(currentText.utf8)),
                   OrderedJSON(foundation: parsed)?.sortedKeys == value.sortedKeys {
                    return (text, .alreadyAdded)
                }
                let replacement = value.text(indent: lineIndent(bytes, at: existing.keyStart), unit: unit)
                return (splice(bytes, existing.value.range, replacement), .update)
            }
            let member = OrderedJSON.quote(name) + ": " + value.text(indent: memberIndent, unit: unit)
            return (insert(member, into: container.value, bytes: bytes, memberIndent: memberIndent, closingIndent: containerIndent), .add)
        }

        let rootIndent = lineIndent(bytes, at: root.range.lowerBound)
        let memberIndent = rootIndent + unit
        let member = OrderedJSON.quote(containerKey) + ": "
            + OrderedJSON.object([(name, value)]).text(indent: memberIndent, unit: unit)
        return (insert(member, into: root, bytes: bytes, memberIndent: memberIndent, closingIndent: rootIndent), .add)
    }

    /// Adds `member` as the last member of `object`.
    private static func insert(_ member: String, into object: JSONSpanParser.Node, bytes: [UInt8], memberIndent: String, closingIndent: String) -> String {
        guard let last = object.members.last else {
            let inside = "\n" + memberIndent + member + "\n" + closingIndent
            return splice(bytes, (object.range.lowerBound + 1)..<(object.range.upperBound - 1), inside)
        }
        // After a trailing comma (JSONC), add after it and end with one of our own, as the file does.
        var scan = JSONSpanParser(Array(bytes[last.value.range.upperBound..<object.range.upperBound]))
        scan.skipTrivia()
        let next = last.value.range.upperBound + scan.i
        if next < object.range.upperBound, bytes[next] == UInt8(ascii: ",") {
            return splice(bytes, (next + 1)..<(next + 1), "\n" + memberIndent + member + ",")
        }
        let at = last.value.range.upperBound
        return splice(bytes, at..<at, ",\n" + memberIndent + member)
    }

    private static func splice(_ bytes: [UInt8], _ range: Range<Int>, _ replacement: String) -> String {
        var out = Array(bytes[..<range.lowerBound])
        out.append(contentsOf: Array(replacement.utf8))
        out.append(contentsOf: bytes[range.upperBound...])
        return String(decoding: out, as: UTF8.self)
    }

    /// The whitespace at the start of the line holding `offset`.
    private static func lineIndent(_ bytes: [UInt8], at offset: Int) -> String {
        var start = offset
        while start > 0, bytes[start - 1] != 0x0A { start -= 1 }
        var end = start
        while end < bytes.count, bytes[end] == 0x20 || bytes[end] == 0x09 { end += 1 }
        return String(decoding: bytes[start..<end], as: UTF8.self)
    }

    /// The file's indentation step, from its first top-level member; two spaces when it has none.
    private static func indentUnit(_ bytes: [UInt8], root: JSONSpanParser.Node) -> String {
        guard let first = root.members.first else { return "  " }
        let memberIndent = lineIndent(bytes, at: first.keyStart)
        let rootIndent = lineIndent(bytes, at: root.range.lowerBound)
        guard memberIndent.count > rootIndent.count, memberIndent.hasPrefix(rootIndent) else { return "  " }
        // Members on the root's own line (a one-line file) give no step.
        var lineStart = first.keyStart
        while lineStart > 0, bytes[lineStart - 1] != 0x0A { lineStart -= 1 }
        if lineStart <= root.range.lowerBound { return "  " }
        return String(memberIndent.dropFirst(rootIndent.count))
    }
}

// MARK: - Codex config.toml

enum CodexTOMLEditor {
    /// The `[mcp_servers.<name>]` table, ending with a newline.
    static func block(name: String, executable: String) -> String {
        "[mcp_servers.\(name)]\ncommand = \(tomlString(executable))\nargs = [\"--mcp\"]\n"
    }

    static func upsert(in text: String, name: String, executable: String) -> (text: String, state: MCPAgentPlan.State) {
        let block = block(name: name, executable: executable)
        var lines = text.components(separatedBy: "\n")
        let headers: Set<String> = ["[mcp_servers.\(name)]", "[mcp_servers.\"\(name)\"]"]

        if let start = lines.firstIndex(where: { headers.contains($0.trimmingCharacters(in: .whitespaces)) }) {
            var end = start + 1
            while end < lines.count, !lines[end].trimmingCharacters(in: .whitespaces).hasPrefix("[") { end += 1 }
            // Keep blank lines before the next table where they were.
            var bodyEnd = end
            while bodyEnd > start + 1, lines[bodyEnd - 1].trimmingCharacters(in: .whitespaces).isEmpty { bodyEnd -= 1 }
            let current = lines[start..<bodyEnd].joined(separator: "\n") + "\n"
            if normalized(current) == normalized(block) { return (text, .alreadyAdded) }
            var replacement = block.components(separatedBy: "\n")
            replacement.removeLast() // the block's final newline
            lines.replaceSubrange(start..<bodyEnd, with: replacement)
            return (lines.joined(separator: "\n"), .update)
        }

        if text.trimmingCharacters(in: .whitespacesAndNewlines).isEmpty { return (block, .add) }
        var out = text
        if !out.hasSuffix("\n") { out += "\n" }
        if !out.hasSuffix("\n\n") { out += "\n" }
        return (out + block, .add)
    }

    private static func normalized(_ s: String) -> [String] {
        s.components(separatedBy: "\n")
            .map { $0.replacingOccurrences(of: " ", with: "") }
            .filter { !$0.isEmpty && !$0.hasPrefix("#") }
    }

    private static func tomlString(_ s: String) -> String {
        "\"" + s.replacingOccurrences(of: "\\", with: "\\\\").replacingOccurrences(of: "\"", with: "\\\"") + "\""
    }
}

// MARK: - Diff

/// One line of the diff the popover shows before writing.
struct MCPDiffLine: Identifiable, Equatable {
    enum Kind { case context, added, removed, gap }
    let id: Int
    let kind: Kind
    let text: String

    /// The edit is a single splice, so the changed lines are what is left between the common first and last lines.
    static func diff(old: String, new: String, context: Int = 4) -> [MCPDiffLine] {
        let a = old.isEmpty ? [] : old.components(separatedBy: "\n")
        let b = new.components(separatedBy: "\n")
        var prefix = 0
        while prefix < a.count, prefix < b.count, a[prefix] == b[prefix] { prefix += 1 }
        var suffix = 0
        while suffix < a.count - prefix, suffix < b.count - prefix, a[a.count - 1 - suffix] == b[b.count - 1 - suffix] { suffix += 1 }

        var lines: [(Kind, String)] = []
        let before = max(0, prefix - context)
        if before > 0 { lines.append((.gap, "")) }
        for k in before..<prefix { lines.append((.context, a[k])) }
        for k in prefix..<(a.count - suffix) { lines.append((.removed, a[k])) }
        for k in prefix..<(b.count - suffix) { lines.append((.added, b[k])) }
        let afterEnd = min(a.count, a.count - suffix + context)
        for k in (a.count - suffix)..<afterEnd { lines.append((.context, a[k])) }
        if a[afterEnd...].contains(where: { !$0.isEmpty }) { lines.append((.gap, "")) }
        // A file that ends with a newline leaves an empty last line: not worth a row.
        while let last = lines.last, last.0 != .gap, last.1.isEmpty { lines.removeLast() }
        return lines.enumerated().map { MCPDiffLine(id: $0.offset, kind: $0.element.0, text: $0.element.1) }
    }
}
#endif
