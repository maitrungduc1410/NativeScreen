import Foundation

/// What the `--mcp` bridge answers while the app is not running (spec/06 ADR-121). Clients start every configured server
/// when a session opens and ask only for the handshake and the tool list, so the bridge answers those from
/// `MCPTools.json` and opens the app at the first `tools/call`. Before forwarding that call it replays the client's
/// `initialize` under `replayId`, so the app knows the client, and drops the app's answer to it.
nonisolated struct MCPHandshake {
    static let supportedProtocolVersions = ["2025-06-18", "2025-03-26", "2024-11-05"]

    /// The id of the replayed `initialize`; the app's reply with this id is not passed to the client.
    static let replayId = "nativescreen-bridge-initialize"

    let instructions: String
    let tools: [[String: Any]]
    let version: String

    private var initialize: [String: Any]?
    private var initialized = false

    init(instructions: String, tools: [[String: Any]], version: String) {
        self.instructions = instructions
        self.tools = tools
        self.version = version
    }

    /// The instructions and tool list from `MCPTools.json` in the app bundle; the app's toolbox reads them too.
    static func loadTools() -> (instructions: String, definitions: [[String: Any]]) {
        guard let url = Bundle.main.url(forResource: "MCPTools", withExtension: "json"),
              let data = try? Data(contentsOf: url),
              let root = try? JSONSerialization.jsonObject(with: data) as? [String: Any]
        else { return ("", []) }
        let shared = root["definitions"] as? [String: Any] ?? [:]
        let tools = root["tools"] as? [[String: Any]] ?? []
        // Clients do not resolve `$ref` across files, so shared definitions are inlined here.
        return (
            root["instructions"] as? String ?? "",
            tools.map { inlineRefs($0, definitions: shared) as? [String: Any] ?? $0 }
        )
    }

    private static func inlineRefs(_ value: Any, definitions: [String: Any]) -> Any {
        if let object = value as? [String: Any] {
            if let ref = object["$ref"] as? String, ref.hasPrefix("#/definitions/"),
               let resolved = definitions[String(ref.dropFirst("#/definitions/".count))] {
                return resolved
            }
            return object.mapValues { inlineRefs($0, definitions: definitions) }
        }
        if let array = value as? [Any] {
            return array.map { inlineRefs($0, definitions: definitions) }
        }
        return value
    }

    /// The `initialize` result; the app's server sends the same one.
    static func initializeResult(params: [String: Any], instructions: String, version: String) -> [String: Any] {
        let requested = params["protocolVersion"] as? String ?? supportedProtocolVersions[0]
        return [
            "protocolVersion": supportedProtocolVersions.contains(requested) ? requested : supportedProtocolVersions[0],
            "capabilities": ["tools": ["listChanged": false]],
            "serverInfo": ["name": "nativescreen", "title": "Native Screen", "version": version],
            "instructions": instructions,
        ]
    }

    /// The reply to one line from the client, or `needsApp` when only the app can answer it (a tool call or a batch).
    /// A notification gets no reply (`reply` is nil).
    mutating func answer(_ line: String) -> (needsApp: Bool, reply: String?) {
        guard let node = try? JSONSerialization.jsonObject(with: Data(line.utf8), options: [.fragmentsAllowed]) else {
            return (false, Self.error(id: nil, code: -32700, message: "Parse error"))
        }
        guard let request = node as? [String: Any] else { return (node is [Any], nil) }
        guard let method = request["method"] as? String else { return (false, nil) }

        let id = request["id"]
        let params = request["params"] as? [String: Any] ?? [:]
        switch method {
        case "initialize":
            initialize = request
            return (false, Self.result(id: id, Self.initializeResult(params: params, instructions: instructions, version: version)))
        case "notifications/initialized":
            initialized = true
            return (false, nil)
        case "ping":
            return (false, Self.result(id: id, [:]))
        case "tools/list":
            return (false, Self.result(id: id, ["tools": tools]))
        case "resources/list":
            return (false, Self.result(id: id, ["resources": [Any]()]))
        case "prompts/list":
            return (false, Self.result(id: id, ["prompts": [Any]()]))
        case "tools/call":
            return (true, nil)
        default:
            return (false, id == nil ? nil : Self.error(id: id, code: -32601, message: "Method not found: \(method)"))
        }
    }

    /// The lines to send the app before the call that opened it.
    func replay() -> [String] {
        guard var request = initialize else { return [] }
        request["id"] = Self.replayId
        var lines = [Self.line(request)]
        if initialized {
            lines.append(Self.line(["jsonrpc": "2.0", "method": "notifications/initialized"]))
        }
        return lines
    }

    /// Whether a line from the app answers the replayed `initialize`. Checked on the text first: the app's other lines
    /// can be large (rendered frames), and only this one carries the id.
    static func isReplayReply(_ line: String) -> Bool {
        guard line.contains(replayId),
              let message = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any]
        else { return false }
        return message["id"] as? String == replayId
    }

    /// The id of a request line, so a reply can name it; nil when there is none.
    static func id(of line: String) -> Any? {
        (try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any])?["id"]
    }

    /// A tool result the agent reads as a failure, for a call the bridge could not pass on.
    static func toolFailure(id: Any?, message: String) -> String {
        result(id: id, ["content": [["type": "text", "text": message]], "isError": true])
    }

    static func error(id: Any?, code: Int, message: String) -> String {
        line(["jsonrpc": "2.0", "id": id ?? NSNull(), "error": ["code": code, "message": message]])
    }

    private static func result(id: Any?, _ result: [String: Any]) -> String {
        line(["jsonrpc": "2.0", "id": id ?? NSNull(), "result": result])
    }

    private static func line(_ object: [String: Any]) -> String {
        guard let data = try? JSONSerialization.data(withJSONObject: object, options: [.withoutEscapingSlashes]) else { return "{}" }
        return String(decoding: data, as: UTF8.self)
    }
}
