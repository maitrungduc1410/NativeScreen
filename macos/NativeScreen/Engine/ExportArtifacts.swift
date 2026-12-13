import AVFoundation
import Foundation

/// Scratch folder for one export to file. The export starts writing here as soon as the user clicks Export, while the
/// save panel is still open, and the files move to the chosen path once both are done (spec/06 ADR-119).
struct ExportArtifacts: Sendable {
    /// Parent of every run's folder. Leftovers from a crash or a force quit are removed at launch. Each folder name
    /// starts with the process ID, because two copies of the app (say a build from Xcode next to the installed one)
    /// share `$TMPDIR` and must not delete each other's running exports.
    static var rootDirectory: URL {
        FileManager.default.temporaryDirectory.appendingPathComponent("NativeScreen Export Artifacts", isDirectory: true)
    }

    let directory: URL
    /// Where the exporter writes. `Both` (MP4) also writes `export-hevc.mp4` next to it.
    let primaryURL: URL

    init(fileExtension: String) throws {
        directory = Self.rootDirectory.appendingPathComponent("\(getpid())-\(UUID().uuidString)", isDirectory: true)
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

    /// True when `url` is on the same volume as the scratch folder, nil when either volume can't be read (the sandbox
    /// may not let us look at the picked folder).
    func isOnSameVolume(as url: URL) -> Bool? {
        let key: Set<URLResourceKey> = [.volumeIdentifierKey]
        guard let here = try? directory.resourceValues(forKeys: key).volumeIdentifier as? NSObject,
              let there = try? url.deletingLastPathComponent().resourceValues(forKeys: key).volumeIdentifier as? NSObject
        else { return nil }
        return here.isEqual(there)
    }

    /// The scratch folder sits on the startup disk, which may be full while the picked disk is not.
    static func isOutOfSpace(_ error: Error) -> Bool {
        let ns = error as NSError
        switch (ns.domain, ns.code) {
        case (NSCocoaErrorDomain, NSFileWriteOutOfSpaceError),
             (NSPOSIXErrorDomain, Int(ENOSPC)),
             (AVFoundationErrorDomain, AVError.Code.diskFull.rawValue):
            return true
        default:
            guard let underlying = ns.userInfo[NSUnderlyingErrorKey] as? Error else { return false }
            return isOutOfSpace(underlying)
        }
    }

    func discard() {
        try? FileManager.default.removeItem(at: directory)
    }

    /// Called once at launch, before any export can start. Deletes the folders of processes that are gone.
    static func removeLeftovers() {
        let fm = FileManager.default
        guard let folders = try? fm.contentsOfDirectory(at: rootDirectory, includingPropertiesForKeys: nil) else { return }
        for folder in folders {
            let prefix = folder.lastPathComponent.split(separator: "-", maxSplits: 1).first.map(String.init) ?? ""
            if let pid = pid_t(prefix), pid != getpid(), kill(pid, 0) == 0 || errno == EPERM { continue }
            try? fm.removeItem(at: folder)
        }
    }
}
