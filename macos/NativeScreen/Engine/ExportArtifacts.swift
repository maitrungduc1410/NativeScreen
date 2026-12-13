aimport Foundation

/// Scratch folder for one export to file. The export starts writing here as soon as the user clicks Export, while the
/// save panel is still open, and the files move to the chosen path once both are done (spec/06 ADR-119).
struct ExportArtifacts: Sendable {
    /// Parent of every run's folder. Leftovers from a crash or a force quit are removed at launch.
    static var rootDirectory: URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("NativeScreen Export Artifacts", isDirectory: true)
    }

    let directory: URL
    /// Where the exporter writes. `Both` (MP4) also writes `export-hevc.mp4` next to it.
    let primaryURL: URL

    init(fileExtension: String) throws {
        directory = Self.rootDirectory.appendingPathComponent(UUID().uuidString, isDirectory: true)
        try FileManager.default.createDirectory(at: directory, withIntermediateDirectories: true)
        primaryURL = directory.appendingPathComponent("export.\(fileExtension)")
    }

    /// The exporter names the HEVC companion after the primary file: `<name>-hevc.mp4` in the same folder.
    static func companionURL(for primary: URL) -> URL {
        let base = primary.deletingPathExtension().lastPathComponent
        return primary.deletingLastPathComponent().appendingPathComponent("\(base)-hevc.mp4")
    }

    /// Moves what the export wrote to `destination` (and its companion next to it). The save panel already asked
    /// before replacing the file, so an existing one is removed first. `moveItem` renames on the same volume and
    /// copies across volumes, so this runs off the main thread.
    func move(to destination: URL) async throws {
        let moves: [(URL, URL)] = [
            (primaryURL, destination),
            (Self.companionURL(for: primaryURL), Self.companionURL(for: destination)),
        ]
        try await Task.detached(priority: .userInitiated) {
            let fm = FileManager.default
            for (source, target) in moves where fm.fileExists(atPath: source.path) {
                if fm.fileExists(atPath: target.path) {
                    try fm.removeItem(at: target)
                }
                try fm.moveItem(at: source, to: target)
            }
        }.value
    }

    func discard() {
        try? FileManager.default.removeItem(at: directory)
    }

    /// Called once at launch, before any export can start.
    static func removeLeftovers() {
        try? FileManager.default.removeItem(at: rootDirectory)
    }
}
