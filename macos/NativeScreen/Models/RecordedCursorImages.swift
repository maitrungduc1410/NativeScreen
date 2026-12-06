import Foundation

/// Cursors the recorder did not recognize, kept as pictures (`spec/02` §3.1, `spec/06` ADR-116).
/// `recording/telemetry/cursor-images.json` lists them; each picture is `recording/telemetry/cursors/<id>.png`, and a
/// cursor sample that shows one has `"c": "image:<id>"`.
public struct RecordedCursorImageIndex: Codable, Equatable, Sendable {
    public struct Entry: Codable, Equatable, Sendable {
        public var id: String
        /// Relative to the telemetry folder.
        public var file: String
        /// The tip, from the picture's top left.
        public var hotspot01: Point01
        /// Size on screen in points, so a recorded cursor keeps its size next to the system arrow (28 x 40 pt).
        public var pointWidth: Double
        public var pointHeight: Double
    }

    public static let fileName = "cursor-images.json"
    public static let folderName = "cursors"
    public static let kindPrefix = "image:"
    /// More would come from an animated cursor (a new picture every frame); past this the recorder writes `arrow`.
    public static let maxImages = 32

    public var version: Int = 1
    public var images: [Entry] = []

    public init() {}

    /// The picture id in a recorded cursor kind, or nil when the kind is not a picture.
    public static func imageId(inKind kind: String) -> String? {
        kind.hasPrefix(kindPrefix) ? String(kind.dropFirst(kindPrefix.count)) : nil
    }
}
