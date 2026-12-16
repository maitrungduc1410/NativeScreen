import Foundation
import Darwin

/// `NativeScreen --mcp`: what MCP clients run. It never starts AppKit; it connects to the running app's socket
/// (`MCPServer.socketPath`) and copies bytes both ways until either side closes. When the app is not running it answers
/// the handshake and the tool list itself, and opens the app only when the agent calls a tool: clients start every
/// configured server when a session opens, and that must not open the app (spec/06 ADR-121). Nothing else may be written
/// to stdout, which carries the protocol.
nonisolated enum MCPStdioBridge {
    private static let notStartedMessage = "Native Screen did not start its AI agent server. Open Native Screen and check Settings > AI Agents."

    static func run() -> Never {
        signal(SIGPIPE, SIG_IGN)

        let fd = connectToApp()
        if fd < 0 {
            let enabled = UserDefaults.standard.bool(forKey: MCPServer.enabledDefaultsKey)
            guard enabled else {
                failFirstRequest("AI agent access is turned off. In Native Screen, open Settings > AI Agents and turn on “Allow AI agents to control Native Screen”.")
            }
            answerUntilCalled()
        }

        let socketFD = fd
        // stdin -> app
        Thread.detachNewThread {
            var chunk = [UInt8](repeating: 0, count: 65_536)
            while true {
                let n = read(STDIN_FILENO, &chunk, chunk.count)
                if n <= 0 { exit(0) }
                if !writeAll(socketFD, chunk, n) { exit(0) }
            }
        }
        // app -> stdout
        var chunk = [UInt8](repeating: 0, count: 65_536)
        while true {
            let n = read(socketFD, &chunk, chunk.count)
            if n <= 0 {
                fputs("Native Screen closed the connection.\n", stderr)
                exit(0)
            }
            if !writeAll(STDOUT_FILENO, chunk, n) { exit(0) }
        }
    }

    private static func connectToApp() -> Int32 {
        guard var addr = MCPServer.unixAddress(MCPServer.socketPath) else { return -1 }
        let fd = socket(AF_UNIX, SOCK_STREAM, 0)
        guard fd >= 0 else { return -1 }
        var on: Int32 = 1
        setsockopt(fd, SOL_SOCKET, SO_NOSIGPIPE, &on, socklen_t(MemoryLayout<Int32>.size))
        let result = withUnsafePointer(to: &addr) {
            $0.withMemoryRebound(to: sockaddr.self, capacity: 1) {
                connect(fd, $0, socklen_t(MemoryLayout<sockaddr_un>.size))
            }
        }
        if result != 0 {
            close(fd)
            return -1
        }
        return fd
    }

    /// Answers the client from `MCPHandshake` until it calls a tool, then opens the app, replays the handshake to it and
    /// forwards that call and everything after it.
    private static func answerUntilCalled() -> Never {
        let (instructions, tools) = MCPHandshake.loadTools()
        var handshake = MCPHandshake(instructions: instructions, tools: tools, version: MCPServer.appVersion)
        let stdin = LineReader(fd: STDIN_FILENO)
        while let line = stdin.next() {
            let text = String(decoding: line, as: UTF8.self)
            if text.allSatisfy(\.isWhitespace) { continue }
            let (needsApp, reply) = handshake.answer(text)
            guard needsApp else {
                if let reply { writeLine(STDOUT_FILENO, Data(reply.utf8)) }
                continue
            }
            // The user or another client may have opened the app meanwhile.
            var fd = connectToApp()
            if fd < 0 { fd = launchAndConnect() }
            guard fd >= 0 else {
                writeLine(STDOUT_FILENO, Data(MCPHandshake.toolFailure(id: MCPHandshake.id(of: text), message: notStartedMessage).utf8))
                continue
            }
            forward(stdin: stdin, socketFD: fd, first: handshake.replay().map { Data($0.utf8) } + [line])
        }
        exit(0)
    }

    private static func launchAndConnect() -> Int32 {
        launchApp()
        var fd: Int32 = -1
        let deadline = Date().addingTimeInterval(20)
        while fd < 0 && Date() < deadline {
            usleep(250_000)
            fd = connectToApp()
        }
        return fd
    }

    /// Line by line, so the app's answer to the replayed `initialize` can be dropped.
    private static func forward(stdin: LineReader, socketFD: Int32, first: [Data]) -> Never {
        Thread.detachNewThread {
            for line in first where !writeLine(socketFD, line) { exit(0) }
            while let line = stdin.next() {
                if !writeLine(socketFD, line) { exit(0) }
            }
            exit(0)
        }
        let fromApp = LineReader(fd: socketFD)
        var dropped = false
        while let line = fromApp.next() {
            if !dropped, MCPHandshake.isReplayReply(String(decoding: line, as: UTF8.self)) {
                dropped = true
                continue
            }
            if !writeLine(STDOUT_FILENO, line) { exit(0) }
        }
        fputs("Native Screen closed the connection.\n", stderr)
        exit(0)
    }

    @discardableResult
    private static func writeLine(_ fd: Int32, _ line: Data) -> Bool {
        var bytes = [UInt8](line)
        bytes.append(0x0A)
        return writeAll(fd, bytes, bytes.count)
    }

    /// Opens the app bundle this executable belongs to, in the background, only for a tool call.
    private static func launchApp() {
        let process = Process()
        process.executableURL = URL(fileURLWithPath: "/usr/bin/open")
        process.arguments = ["-g", Bundle.main.bundlePath]
        process.standardOutput = FileHandle.nullDevice
        process.standardError = FileHandle.nullDevice
        try? process.run()
        process.waitUntilExit()
    }

    private static func writeAll(_ fd: Int32, _ bytes: [UInt8], _ count: Int) -> Bool {
        var offset = 0
        while offset < count {
            let written = bytes.withUnsafeBytes { write(fd, $0.baseAddress! + offset, count - offset) }
            if written <= 0 { return false }
            offset += written
        }
        return true
    }

    /// Answers the client's first request (normally `initialize`) with the reason, so it shows up in the client.
    private static func failFirstRequest(_ message: String) -> Never {
        fputs(message + "\n", stderr)
        var id: Any = NSNull()
        if let line = readLine(),
           let object = try? JSONSerialization.jsonObject(with: Data(line.utf8)) as? [String: Any],
           let requestId = object["id"] {
            id = requestId
        }
        let response: [String: Any] = ["jsonrpc": "2.0", "id": id, "error": ["code": -32000, "message": message]]
        if var data = try? JSONSerialization.data(withJSONObject: response) {
            data.append(0x0A)
            FileHandle.standardOutput.write(data)
        }
        exit(1)
    }
}

/// Newline-delimited reads from a file descriptor. One reader per descriptor: it keeps what it read past the last line.
private nonisolated final class LineReader: @unchecked Sendable {
    private let fd: Int32
    private var buffer = [UInt8]()
    private var start = 0
    /// Bytes after `start` already searched for a newline, so a large line (a rendered frame) is scanned once.
    private var scanned = 0
    private var chunk = [UInt8](repeating: 0, count: 65_536)

    init(fd: Int32) { self.fd = fd }

    /// The next line without its newline (and without a trailing `\r`), or nil at end of input.
    func next() -> Data? {
        while true {
            if let newline = buffer[(start + scanned)...].firstIndex(of: 0x0A) {
                var end = newline
                if end > start, buffer[end - 1] == 0x0D { end -= 1 }
                let line = Data(buffer[start..<end])
                start = newline + 1
                scanned = 0
                if start == buffer.count {
                    buffer.removeAll(keepingCapacity: true)
                    start = 0
                } else if start > 1 << 20 {
                    buffer.removeFirst(start)
                    start = 0
                }
                return line
            }
            scanned = buffer.count - start
            let n = read(fd, &chunk, chunk.count)
            if n <= 0 {
                guard start < buffer.count else { return nil }
                let line = Data(buffer[start...])
                buffer.removeAll()
                start = 0
                scanned = 0
                return line
            }
            buffer.append(contentsOf: chunk[0..<n])
        }
    }
}
