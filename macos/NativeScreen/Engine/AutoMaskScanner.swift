import Accelerate
import AVFoundation
import CoreGraphics
import CoreText
import Foundation
import Vision

/// Where private text and faces are in a recording, for Hide sensitive data and Hide faces (spec/06 ADR-127).
///
/// Scanned once and kept in `assets/private-regions.json`. The compositor covers them while the switch is on. They are not
/// timeline items: a page of settings scrolling by has a hundred of them, and nobody edits those by hand.
nonisolated struct PrivateRegions: Codable, Equatable, Sendable {
    static let currentVersion = 2
    var version = PrivateRegions.currentVersion
    /// The screen video this was read from. Another size means another video.
    var videoBytes: Int
    /// What the text was searched for besides the built-in kinds.
    var phrases: [String] = []
    /// `nil` when not scanned yet.
    var text: [Region]?
    var faces: [Region]?

    /// One line of text, or one face, for as long as it can be seen. What the text says is not stored.
    struct Region: Codable, Equatable, Sendable {
        var startMs: Double
        var endMs: Double
        /// `[ms, x, y, width, height]`, top-left `[0, 1]`, in order. A line of text stays at one point until the next, a
        /// face moves evenly from one to the next.
        var points: [[Double]]

        /// What to cover in the video frame shown at `ms`. A frame of leeway either way, since a decoder may hand out the
        /// frame before or after: more than one box while it moves fast.
        func boxes(at ms: Double) -> [CGRect] {
            let early = ms - 17, late = ms + 17
            guard let first = points.first, late >= startMs, early < endMs else { return [] }
            var low = 0, high = points.count
            while low < high {
                let middle = (low + high) / 2
                if points[middle][0] <= late { low = middle + 1 } else { high = middle }
            }
            guard low > 0 else { return [Self.rect(first)] }
            var index = low - 1
            var boxes = [Self.rect(points[index])]
            while index > 0, points[index][0] > early {
                index -= 1
                let earlier = Self.rect(points[index])
                if boxes[boxes.count - 1].intersects(earlier) {
                    boxes[boxes.count - 1] = boxes[boxes.count - 1].union(earlier)
                } else {
                    boxes.append(earlier)
                }
            }
            return boxes
        }

        /// The circle over a face in the frame shown at `ms`, as its bounding box.
        func circle(at ms: Double) -> CGRect? {
            guard let first = points.first, let last = points.last, ms + 17 >= startMs, ms - 17 < endMs else { return nil }
            guard ms > first[0] else { return Self.rect(first) }
            guard ms < last[0] else { return Self.rect(last) }
            var low = 0, high = points.count - 1
            while high - low > 1 {
                let middle = (low + high) / 2
                if points[middle][0] <= ms { low = middle } else { high = middle }
            }
            let a = points[low], b = points[high], part = (ms - a[0]) / max(0.001, b[0] - a[0])
            return Self.rect(zip(a, b).map { $0 + ($1 - $0) * part })
        }

        private static func rect(_ point: [Double]) -> CGRect {
            CGRect(x: point[1], y: point[2], width: point[3], height: point[4])
        }
    }

    static func boxes(of regions: [Region]?, at ms: Double) -> [CGRect] {
        regions?.flatMap { $0.boxes(at: ms) } ?? []
    }

    static func circles(of regions: [Region]?, at ms: Double) -> [CGRect] {
        regions?.compactMap { $0.circle(at: ms) } ?? []
    }

    /// For a picture that is drawn left to right the other way around.
    static func flipped(_ boxes: [CGRect]) -> [CGRect] {
        boxes.map { CGRect(x: 1 - $0.maxX, y: $0.minY, width: $0.width, height: $0.height) }
    }

    var isValid: Bool {
        version == Self.currentVersion
            && ((text ?? []) + (faces ?? [])).allSatisfy { !$0.points.isEmpty && $0.points.allSatisfy { $0.count == 5 } }
    }
}

/// Finds private text for `PrivateRegions` (faces: `FaceMaskScanner`). The video is decoded once, in order. Text recognition is slow, so it reads a frame only when the
/// picture changed, and the frames between two reads are followed by how far the lines moved. Where that fails, a frame in
/// between is read too.
nonisolated enum AutoMaskScanner {
    typealias Region = PrivateRegions.Region

    /// One line found in one frame. `box` is top-left `[0, 1]`.
    struct Hit: Equatable, Sendable {
        var text: String
        var box: CGRect
    }

    /// What was found at one moment. Two samples in a row bound a stretch in which nothing else was seen.
    struct Sample: Sendable {
        var ms: Double
        var hits: [Hit]
    }

    // MARK: - Regions from samples (pure)

    /// How long something may go unread before its region ends.
    private static let maxGapMs = 300.0

    private struct Chain {
        var text: String
        var points: [(ms: Double, box: CGRect)]
        var endMs: Double?
    }

    static func regions(from samples: [Sample], durationMs: Double) -> [Region] {
        var chains: [Chain] = []
        var open: [Int] = []
        for sample in samples {
            open.removeAll { chain in chains[chain].endMs.map { sample.ms - $0 > maxGapMs } ?? false }
            var pairs: [(chain: Int, hit: Int, cost: Double)] = []
            for (h, hit) in sample.hits.enumerated() {
                for c in open {
                    guard let last = chains[c].points.last else { continue }
                    let sameText = isSameText(chains[c].text, hit.text)
                    guard sameText || isSameSpot(last.box, hit.box) else { continue }
                    let distance = hypot(last.box.midX - hit.box.midX, last.box.midY - hit.box.midY)
                    // The same text wins over the same place: after a scroll by one line, each line sits where another was.
                    pairs.append((c, h, distance + (sameText ? 0 : 10)))
                }
            }
            var usedChains = Set<Int>(), usedHits = Set<Int>()
            for pair in pairs.sorted(by: { $0.cost < $1.cost }) where !usedChains.contains(pair.chain) && !usedHits.contains(pair.hit) {
                usedChains.insert(pair.chain)
                usedHits.insert(pair.hit)
                chains[pair.chain].points.append((sample.ms, sample.hits[pair.hit].box))
                chains[pair.chain].text = sample.hits[pair.hit].text
                chains[pair.chain].endMs = nil
            }
            // Covered until the first sample without it.
            for c in open where !usedChains.contains(c) && chains[c].endMs == nil { chains[c].endMs = sample.ms }
            for (h, hit) in sample.hits.enumerated() where !usedHits.contains(h) {
                chains.append(Chain(text: hit.text, points: [(sample.ms, hit.box)]))
                open.append(chains.count - 1)
            }
        }
        return chains.compactMap { chain in
            guard let first = chain.points.first else { return nil }
            let end = chain.endMs ?? durationMs
            guard end > first.ms else { return nil }
            var kept: [(ms: Double, box: CGRect)] = []
            for point in chain.points {
                guard let last = kept.last else { kept.append(point); continue }
                // Two reads of a line that did not move differ by a pixel or two. One box over both keeps the cover still.
                if abs(last.box.midY - point.box.midY) < 0.0025, isSameSpot(last.box, point.box),
                   abs(last.box.minX - point.box.minX) < 0.01, abs(last.box.maxX - point.box.maxX) < 0.01 {
                    let joined = last.box.union(point.box)
                    if joined.height <= point.box.height * 1.35 {
                        kept[kept.count - 1].box = joined
                        continue
                    }
                }
                kept.append(point)
            }
            return Region(startMs: first.ms, endMs: end, points: kept.map { point in
                [point.ms.rounded(), rounded(point.box.minX), rounded(point.box.minY), rounded(point.box.width), rounded(point.box.height)]
            })
        }
    }

    private static func rounded(_ value: CGFloat) -> Double { (Double(value) * 100_000).rounded() / 100_000 }

    /// On the same line (or the same face), give or take what recognition shifts a box by. Lines of a code editor are
    /// about 0.024 of the frame apart, so "near" has to be measured in box heights, not in shares of the frame.
    static func isSameSpot(_ a: CGRect, _ b: CGRect) -> Bool {
        let overlap = min(a.maxX, b.maxX) - max(a.minX, b.minX)
        return abs(a.midY - b.midY) <= min(a.height, b.height) * 0.3 && overlap >= min(a.width, b.width) * 0.6
    }

    /// The same text with a few characters read differently.
    static func isSameText(_ a: String, _ b: String) -> Bool {
        let x = Array(a.lowercased().filter { $0.isLetter || $0.isNumber }.prefix(80))
        let y = Array(b.lowercased().filter { $0.isLetter || $0.isNumber }.prefix(80))
        if x == y { return true }
        let longest = max(x.count, y.count)
        guard longest > 0, min(x.count, y.count) * 4 >= longest * 3 else { return false }
        var row = Array(0...y.count)
        for i in x.indices {
            var diagonal = row[0]
            row[0] = i + 1
            for j in y.indices {
                let above = row[j + 1]
                row[j + 1] = min(above + 1, row[j] + 1, diagonal + (x[i] == y[j] ? 0 : 1))
                diagonal = above
            }
        }
        return row[y.count] * 5 <= longest
    }

    // MARK: - What counts as private (pure)

    /// `NAME=value` and `name: value` where the name ends in a word for a secret. Group 1 is the separator, 2 the value.
    private static let namedSecret = try! NSRegularExpression(
        pattern: "(?:(?<![A-Za-z])pass|(?-i:Pass)|password|passwd|passphrase|passcode|pwd|secret|token|credentials?"
            + "|(?:api|access|secret|private|auth|encryption|signing|master)[ _-]?key(?:[ _-]?id)?)"
            + "[\"'`]?\\s*(:=|=>|=(?!=)|:(?!:))\\s*[\"'`]?([^\\s\"'`,;]+)",
        options: [.caseInsensitive])

    /// The same for `UPPER_CASE` names with the `=` read as a dash, which recognition does now and then.
    private static let namedSecretWithDash = try! NSRegularExpression(
        pattern: "\\b[A-Z0-9]+_(?:[A-Z0-9]+_)*(?:PASS|PASSWORD|PWD|SECRET|TOKEN|KEY)([-–—])([^\\s\"'`,;]{6,})")

    /// Values that say a secret is missing, or that name a type or a variable instead of holding one.
    private static let plainValues: Set<String> = [
        "null", "nil", "none", "undefined", "true", "false", "string", "str", "text", "number", "int", "bool", "boolean",
        "any", "object", "required", "optional",
    ]

    /// Patterns whose last group, or whole match without groups, is private.
    private static let patterns: [NSRegularExpression] = [
        // Email addresses
        "[A-Z0-9._%+-]+@[A-Z0-9.-]+\\.[A-Z]{2,}",
        // OpenAI / Anthropic / Stripe / GitHub / GitLab / Google / AWS / Slack keys and tokens, JSON web tokens
        "\\b(?:sk-[a-zA-Z0-9_-]{12,}|[prs]k_(?:live|test)_[a-zA-Z0-9]{12,}|whsec_[a-zA-Z0-9]{12,}"
            + "|gh[pousr]_[A-Za-z0-9_]{16,}|github_pat_[A-Za-z0-9_]{20,}|glpat-[A-Za-z0-9_-]{16,}"
            + "|AIza[0-9A-Za-z\\-_]{25,}|A[KS]IA[0-9A-Z]{16}|xox[baprs]-[0-9a-zA-Z-]{10,}"
            + "|eyJ[A-Za-z0-9_-]{16,}\\.[A-Za-z0-9_-]{16,}(?:\\.[A-Za-z0-9_-]+)?)",
        "\\bBearer\\s+([A-Za-z0-9._~+/=-]{12,})",
        // The password in scheme://user:password@host
        "://[^\\s:/@]+:([^\\s/@]+)@",
        // Card numbers (13 to 19 digits, with spaces or dashes). Editors draw spaces in a selection as dots.
        "\\b(?:\\d[ •·-]*?){13,19}\\b",
        // Phone numbers
        "(?:\\+?\\d{1,3}[\\s.•·-]{0,2})?\\(?\\d{3}\\)?[\\s.•·-]{1,2}\\d{3}[\\s.•·-]{1,2}\\d{4}\\b",
    ].map { try! NSRegularExpression(pattern: $0, options: [.caseInsensitive]) }

    /// The private parts of one line, in UTF-16 units, in order and without overlaps.
    static func privateRanges(in line: String, customPhrases: [String]) -> [NSRange] {
        let text = line as NSString
        let whole = NSRange(location: 0, length: text.length)
        var found: [NSRange] = []
        for phrase in customPhrases where !phrase.isEmpty {
            var rest = whole
            while rest.length > 0 {
                let match = text.range(of: phrase, options: [.caseInsensitive, .diacriticInsensitive], range: rest)
                guard match.location != NSNotFound, match.length > 0 else { break }
                found.append(match)
                rest = NSRange(location: NSMaxRange(match), length: text.length - NSMaxRange(match))
            }
        }
        for pattern in patterns {
            for match in pattern.matches(in: line, range: whole) {
                found.append(match.range(at: match.numberOfRanges - 1))
            }
        }
        for match in namedSecret.matches(in: line, range: whole) + namedSecretWithDash.matches(in: line, range: whole) {
            let value = text.substring(with: match.range(at: 2))
            if isSecretValue(value, afterColon: text.substring(with: match.range(at: 1)) == ":") {
                found.append(match.range(at: 2))
            }
        }
        var merged: [NSRange] = []
        for range in found.filter({ $0.location != NSNotFound && $0.length > 0 }).sorted(by: { $0.location < $1.location }) {
            if let last = merged.last, range.location <= NSMaxRange(last) {
                merged[merged.count - 1] = NSUnionRange(last, range)
            } else {
                merged.append(range)
            }
        }
        return merged
    }

    private static func isSecretValue(_ value: String, afterColon: Bool) -> Bool {
        let word = value.lowercased().trimmingCharacters(in: CharacterSet(charactersIn: "?!.)}]>"))
        guard word.count >= (afterColon ? 5 : 3), !plainValues.contains(word) else { return false }
        // `token = readToken()`, `secret: process.env.SECRET`, `$TOKEN`, `<your token>` hold no secret.
        if value.contains("(") || value.hasPrefix("$") || value.hasPrefix("<") || value.hasPrefix("{") { return false }
        return !["process.env", "import.meta", "os.environ", "env."].contains { word.hasPrefix($0) }
    }

    /// Whether a value found once is worth looking for everywhere else in the recording. Common words are not.
    static func isDistinctive(_ value: String) -> Bool {
        value.count >= 8 && value.contains(where: \.isNumber) && value.contains(where: \.isLetter)
    }

    // MARK: - Reading a frame

    /// The parts of the frame that are read one by one, top-left `[0, 1]`. Recognition shrinks what it is given, and in a
    /// whole Retina screen it finds nothing at all in 12 pt text. They overlap, so a line on an edge is whole in one.
    private static let tiles: [CGRect] = [0, 0.47].flatMap { y in [0, 0.4].map { x in CGRect(x: x, y: y, width: 0.6, height: 0.53) } }

    /// Recognized words, with boxes in the whole frame, top-left `[0, 1]`.
    private struct Piece {
        let words: VNRecognizedText
        let box: CGRect
        let tile: CGRect

        init?(_ observation: VNRecognizedTextObservation, in tile: CGRect) {
            guard let words = observation.topCandidates(1).first else { return nil }
            self.words = words
            self.tile = tile
            box = Piece.frameBox(observation.boundingBox, in: tile)
        }

        /// Vision counts from the bottom left of the part it reads.
        private static func frameBox(_ box: CGRect, in tile: CGRect) -> CGRect {
            CGRect(x: tile.minX + box.minX * tile.width, y: tile.minY + (1 - box.maxY) * tile.height,
                   width: box.width * tile.width, height: box.height * tile.height)
        }

        func box(of range: Range<String.Index>) -> CGRect? {
            (try? words.boundingBox(for: range)).map { Piece.frameBox($0.boundingBox, in: tile) }
        }
    }

    static func privateText(in frame: Frame, customPhrases: [String]) async -> [Hit] {
        await onVisionQueue { findPrivateText(in: frame, customPhrases: customPhrases) }
    }

    private static let visionQueue = DispatchQueue(label: "com.dmai.NativeScreen.private-regions", qos: .default, attributes: .concurrent)

    /// Vision blocks its caller while threads of its own do the work. Off Swift's few shared threads that holds up nobody
    /// else, and at default priority nothing urgent waits for those threads.
    static func onVisionQueue<Found: Sendable>(_ work: @escaping @Sendable () -> Found) async -> Found {
        await withCheckedContinuation { continuation in
            visionQueue.async { continuation.resume(returning: autoreleasepool(invoking: work)) }
        }
    }

    private static func findPrivateText(in frame: Frame, customPhrases: [String]) -> [Hit] {
        let aspect = frame.aspect
        let handler = VNImageRequestHandler(cvPixelBuffer: frame.buffer, orientation: frame.orientation)
        let parts = tiles.map { tile -> [Piece] in
            let request = VNRecognizeTextRequest()
            // The fast level misreads code ("@" as "Q", "_" as a space) and skips a different line on every frame.
            request.recognitionLevel = .accurate
            request.usesLanguageCorrection = false
            request.regionOfInterest = CGRect(x: tile.minX, y: 1 - tile.maxY, width: tile.width, height: tile.height)
            try? handler.perform([request])
            return (request.results ?? []).compactMap { Piece($0, in: tile) }
        }

        var hits: [Hit] = []
        for (index, pieces) in parts.enumerated() {
            for var hit in privateText(in: pieces, aspect: aspect, customPhrases: customPhrases) {
                // A long value cut off by the edge between left and right goes on in the part beside it.
                let edge = tiles[index].maxX
                if edge < 1, hit.box.maxX > edge - 0.01, let rest = parts[index + 1].lazy.compactMap({ word(at: edge, near: hit.box, in: $0) }).first {
                    hit.box = hit.box.union(rest)
                }
                // A little room beside the letters. Above and below there is none to spare: the next line starts there.
                hit.box = hit.box.insetBy(dx: -0.003, dy: -0.001).intersection(CGRect(x: 0, y: 0, width: 1, height: 1))
                guard !hit.box.isNull else { continue }
                if let twin = hits.firstIndex(where: { isSameSpot($0.box, hit.box) }) {
                    hits[twin].box = hits[twin].box.union(hit.box)
                    if hit.text.count > hits[twin].text.count { hits[twin].text = hit.text }
                } else {
                    hits.append(hit)
                }
            }
        }
        // Recognition measures some lines lower than their letters. Lines of about the same size get the same height.
        let heights = hits.map(\.box.height).sorted()
        if let usual = heights.isEmpty ? nil : heights[heights.count / 2] {
            for index in hits.indices where hits[index].box.height < usual && hits[index].box.height > usual * 0.6 {
                hits[index].box = hits[index].box.insetBy(dx: 0, dy: (hits[index].box.height - usual) / 2)
                    .intersection(CGRect(x: 0, y: 0, width: 1, height: 1))
            }
        }
        return hits
    }

    /// The word of `piece` that lies across `x`, if `piece` is on the line of `box`.
    private static func word(at x: CGFloat, near box: CGRect, in piece: Piece) -> CGRect? {
        guard abs(piece.box.midY - box.midY) < min(piece.box.height, box.height) * 0.4, piece.box.minX < x, piece.box.maxX > x else { return nil }
        for word in piece.words.string.split(whereSeparator: \.isWhitespace) {
            if let found = piece.box(of: word.startIndex..<word.endIndex), found.minX < x, found.maxX > x { return found }
        }
        return nil
    }

    private static func privateText(in found: [Piece], aspect: CGFloat, customPhrases: [String]) -> [Hit] {
        // Recognition can split one line in two, at a text cursor for example. Pieces next to each other are read as one.
        var lines: [[Piece]] = []
        for piece in found.sorted(by: { $0.box.minX < $1.box.minX }) {
            if let line = lines.firstIndex(where: { line in
                guard let last = line.last?.box else { return false }
                let gap = (piece.box.minX - last.maxX) * aspect
                return abs(piece.box.midY - last.midY) < min(piece.box.height, last.height) * 0.4
                    && gap > -last.height * 0.5 && gap < last.height * 1.2
            }) {
                lines[line].append(piece)
            } else {
                lines.append([piece])
            }
        }

        var hits: [Hit] = []
        for line in lines {
            var text = ""
            var parts: [(range: NSRange, piece: Piece)] = []
            for piece in line {
                if let last = parts.last?.piece.box, (piece.box.minX - last.maxX) * aspect > last.height * 0.45 { text += " " }
                parts.append((NSRange(location: text.utf16.count, length: piece.words.string.utf16.count), piece))
                text += piece.words.string
            }
            for range in privateRanges(in: text, customPhrases: customPhrases) {
                var box = CGRect.null
                for (whole, piece) in parts {
                    guard let part = range.intersection(whole), part.length > 0,
                          let words = Range(NSRange(location: part.location - whole.location, length: part.length), in: piece.words.string)
                    else { continue }
                    box = box.union(self.box(of: words, in: piece) ?? piece.box)
                }
                if !box.isNull { hits.append(Hit(text: (text as NSString).substring(with: range), box: box)) }
            }
        }
        return hits
    }

    /// Recognition only knows where whole words are, and `API_KEY=value` is one word to it. The part before the value is
    /// cut off by its share of the word's width, in a fixed-width and in a proportional font, whichever keeps more.
    private static func box(of range: Range<String.Index>, in piece: Piece) -> CGRect? {
        let text = piece.words.string
        let start = text[..<range.lowerBound].lastIndex(where: \.isWhitespace).map { text.index(after: $0) } ?? text.startIndex
        let end = text[range.upperBound...].firstIndex(where: \.isWhitespace) ?? text.endIndex
        guard var box = piece.box(of: start..<end) else { return nil }
        let word = String(text[start..<end]), before = String(text[start..<range.lowerBound]), after = String(text[range.upperBound..<end])
        let length = CGFloat(word.count), width = textWidth(word)
        guard length > 0, width > 0 else { return box }
        // One character of room, since letters are not all as wide as the font guess says.
        let room = 1 / length
        let left = before.isEmpty ? 0 : max(0, min(CGFloat(before.count) / length, textWidth(before) / width) - room)
        let right = after.isEmpty ? 0 : max(0, min(CGFloat(after.count) / length, textWidth(after) / width) - room)
        box.origin.x += box.width * left
        box.size.width *= max(0, 1 - left - right)
        return box
    }

    private static func textWidth(_ text: String) -> CGFloat {
        let font = CTFontCreateUIFontForLanguage(.system, 20, nil) ?? CTFontCreateWithName("Helvetica" as CFString, 20, nil)
        let line = CTLineCreateWithAttributedString(NSAttributedString(string: text, attributes: [.init(kCTFontAttributeName as String): font]))
        return CTLineGetTypographicBounds(line, nil, nil, nil)
    }

    // MARK: - Following lines between two reads

    /// A small stand-in for a frame that is cheap to keep for every frame: for each pixel row, how much the brightness
    /// changes along it in `bands` parts of its width. A line of text has the same numbers wherever it is scrolled to, also
    /// when it is selected. Written with Accelerate so a debug build scans at a bearable speed too.
    struct Trace {
        static let bands = 48
        private static let columns = bands * 9
        private(set) var rows = 0
        /// `rows` x `bands`.
        private var detail: [Float] = []
        /// Brightness at every eighth row.
        private var grid: [Float] = []
        private static let gridStep = 8

        init() {}

        init(of buffer: CVPixelBuffer) {
            CVPixelBufferLockBaseAddress(buffer, .readOnly)
            defer { CVPixelBufferUnlockBaseAddress(buffer, .readOnly) }
            guard let base = CVPixelBufferGetBaseAddressOfPlane(buffer, 0)?.assumingMemoryBound(to: UInt8.self) else { return }
            let width = CVPixelBufferGetWidthOfPlane(buffer, 0), height = CVPixelBufferGetHeightOfPlane(buffer, 0)
            let rowBytes = CVPixelBufferGetBytesPerRowOfPlane(buffer, 0)
            let columns = Self.columns, bands = Self.bands, step = Self.gridStep
            let stride = width / columns
            guard stride > 0 else { return }
            rows = height
            detail = [Float](repeating: 0, count: height * bands)
            grid = [Float](repeating: 0, count: (height + step - 1) / step * columns)
            let ones = [Float](repeating: 1, count: 9)
            var luma = [Float](repeating: 0, count: columns), change = luma
            detail.withUnsafeMutableBufferPointer { detail in
                grid.withUnsafeMutableBufferPointer { grid in
                    luma.withUnsafeMutableBufferPointer { luma in
                        change.withUnsafeMutableBufferPointer { change in
                            for row in 0..<height {
                                vDSP_vfltu8(base + row * rowBytes, vDSP_Stride(stride), luma.baseAddress!, 1, vDSP_Length(columns))
                                vDSP_vsub(luma.baseAddress!, 1, luma.baseAddress! + 1, 1, change.baseAddress!, 1, vDSP_Length(columns - 1))
                                vDSP_vabs(change.baseAddress!, 1, change.baseAddress!, 1, vDSP_Length(columns))
                                vDSP_desamp(change.baseAddress!, 9, ones, detail.baseAddress! + row * bands, vDSP_Length(bands), 9)
                                if row % step == 0 {
                                    (grid.baseAddress! + row / step * columns).update(from: luma.baseAddress!, count: columns)
                                }
                            }
                        }
                    }
                }
            }
        }

        /// The share of points whose brightness changed. 1 for another size.
        func change(from old: Trace) -> Double {
            guard rows > 0, old.grid.count == grid.count else { return 1 }
            var difference = [Float](repeating: 0, count: grid.count)
            vDSP_vsub(old.grid, 1, grid, 1, &difference, 1, vDSP_Length(grid.count))
            vDSP_vabs(difference, 1, &difference, 1, vDSP_Length(grid.count))
            // +1 above the limit, -1 below.
            var limit: Float = 14, one: Float = 1, sum: Float = 0
            vDSP_vlim(difference, 1, &limit, &one, &difference, 1, vDSP_Length(grid.count))
            vDSP_sve(difference, 1, &sum, vDSP_Length(grid.count))
            return (Double(sum) / Double(grid.count) + 1) / 2
        }

        /// Where the picture was replaced rather than moved: a cut in a film, or another page. One flag for each of
        /// `cutColumns` x `cutRows` parts of the frame. `nil` when nowhere.
        func cuts(from old: Trace) -> [Bool]? {
            guard rows > 0, old.grid.count == grid.count else { return [Bool](repeating: true, count: Self.cutColumns * Self.cutRows) }
            let gridRows = grid.count / Self.columns
            var sums = [Float](repeating: 0, count: Self.cutColumns * Self.cutRows), counts = sums
            let width = Self.columns / Self.cutColumns
            var scratch = [Float](repeating: 0, count: width)
            grid.withUnsafeBufferPointer { new in
                old.grid.withUnsafeBufferPointer { old in
                    for row in 0..<gridRows {
                        let part = row * Self.cutRows / gridRows * Self.cutColumns
                        for column in 0..<Self.cutColumns {
                            let start = row * Self.columns + column * width
                            var sum: Float = 0
                            vDSP_vsub(old.baseAddress! + start, 1, new.baseAddress! + start, 1, &scratch, 1, vDSP_Length(width))
                            vDSP_svemg(scratch, 1, &sum, vDSP_Length(width))
                            sums[part + column] += sum
                            counts[part + column] += Float(width)
                        }
                    }
                }
            }
            let flags = zip(sums, counts).map { $0 / max(1, $1) > 16 }
            return flags.contains(true) ? flags : nil
        }

        static let cutColumns = 16, cutRows = 12

        func isChanged(from old: Trace) -> Bool { change(from: old) * Double(max(1, grid.count)) >= 2.5 }

        /// How different the rows `range` of `old` are from the rows `shift` further down here, 0 (same) to 1.
        func difference(from old: Trace, rows range: Range<Int>, bands: ClosedRange<Int>, shift: Int) -> Float {
            guard range.lowerBound >= 0, range.upperBound <= old.rows,
                  range.lowerBound + shift >= 0, range.upperBound + shift <= rows, !range.isEmpty else { return 1 }
            let count = vDSP_Length(range.count)
            var changed: Float = 0, total: Float = 0
            var scratch = [Float](repeating: 0, count: range.count)
            detail.withUnsafeBufferPointer { new in
                old.detail.withUnsafeBufferPointer { old in
                    for band in bands {
                        let a = old.baseAddress! + range.lowerBound * Self.bands + band
                        let b = new.baseAddress! + (range.lowerBound + shift) * Self.bands + band
                        var part: Float = 0
                        vDSP_vsub(a, Self.bands, b, Self.bands, &scratch, 1, count)
                        vDSP_svemg(scratch, 1, &part, count)
                        changed += part
                        vDSP_svemg(a, Self.bands, &part, count)
                        total += part
                        vDSP_svemg(b, Self.bands, &part, count)
                        total += part
                    }
                }
            }
            // Next to nothing there: a blank line says nothing about where it went.
            guard total > Float(range.count * bands.count) * 2 else { return 1 }
            return changed / total
        }
    }

    /// Follows one box from a read frame through the frames after (or before) it.
    private struct Follower {
        let hit: Hit
        private let origin: Trace
        private let line: Range<Int>
        private let above: Range<Int>
        private let below: Range<Int>
        private let bands: ClosedRange<Int>
        private(set) var shift = 0
        private var lastSeenShift = 0

        /// Same line, allowing for the blur of a fraction of a pixel in a smooth scroll.
        private static let same: Float = 0.22

        init?(_ hit: Hit, in trace: Trace) {
            guard trace.rows > 0 else { return nil }
            let rows = CGFloat(trace.rows)
            let top = max(0, Int(hit.box.minY * rows)), bottom = min(trace.rows, Int(hit.box.maxY * rows))
            guard bottom - top >= 4 else { return nil }
            let reach = (bottom - top) * 3
            self.hit = hit
            origin = trace
            line = top..<bottom
            above = max(0, top - reach)..<top
            below = bottom..<min(trace.rows, bottom + reach)
            // The start of the line helps to tell neighbors apart.
            let first = max(0, Int((hit.box.minX - 0.04) * CGFloat(Trace.bands)))
            bands = first...max(first, min(Trace.bands - 1, Int(hit.box.maxX * CGFloat(Trace.bands))))
        }

        /// The box in `trace`, the next frame. `nil` when the line is not there. `guess` is how far another line moved.
        mutating func move(to trace: Trace, guess: Int?) -> CGRect? {
            var candidates = [shift, 0]
            if let guess { candidates.insert(guess, at: 0) }
            for start in candidates {
                if let found = best(in: trace, around: start, reach: 3) { return settle(found) }
            }
            // Up to a third of the picture in one frame: a fast wheel or a trackpad flick.
            if let found = best(in: trace, around: shift, reach: trace.rows / 3) { return settle(found) }
            return nil
        }

        /// The line itself is there, not only its neighbors.
        func isVisible(in trace: Trace) -> Bool {
            trace.difference(from: origin, rows: line, bands: bands, shift: shift) < Self.same * 1.5
        }

        private mutating func settle(_ found: (shift: Int, sawLine: Bool)) -> CGRect? {
            shift = found.shift
            if found.sawLine {
                lastSeenShift = shift
            } else if abs(shift - lastSeenShift) > line.count {
                // Only the lines next to it have been seen for more than its own height: it is behind an edge by now.
                return nil
            }
            let box = hit.box.offsetBy(dx: 0, dy: CGFloat(shift) / CGFloat(trace.rows)).intersection(CGRect(x: 0, y: 0, width: 1, height: 1))
            return box.isNull || box.height <= 0 ? nil : box
        }

        private var trace: Trace { origin }

        private func best(in trace: Trace, around start: Int, reach: Int) -> (shift: Int, sawLine: Bool)? {
            var best: (score: Float, shift: Int, sawLine: Bool)?
            for offset in 0...reach {
                for shift in offset == 0 ? [start] : [start + offset, start - offset] {
                    let own = trace.difference(from: origin, rows: line, bands: bands, shift: shift)
                    let sawLine = own < Self.same
                    // Half of a line can already be behind an edge, so then a side has to match closely.
                    guard sawLine || reach <= 3 else { continue }
                    let side = min(trace.difference(from: origin, rows: above, bands: bands, shift: shift),
                                   trace.difference(from: origin, rows: below, bands: bands, shift: shift))
                    guard sawLine ? side < 0.45 || own < Self.same * 0.4 : side < Self.same * 0.7 else { continue }
                    let score = sawLine ? own : 1 + side
                    if score < best?.score ?? .infinity { best = (score, shift, sawLine) }
                }
                if let best, best.score < 0.02 { break }
            }
            return best.map { ($0.shift, $0.sawLine) }
        }
    }

    // MARK: - Reading the video

    /// A decoded frame. The buffer is only read, which is what makes passing it between threads safe.
    struct Frame: @unchecked Sendable {
        let buffer: CVPixelBuffer
        let orientation: CGImagePropertyOrientation
        let ms: Double

        var aspect: CGFloat {
            let ratio = CGFloat(CVPixelBufferGetWidth(buffer)) / CGFloat(max(1, CVPixelBufferGetHeight(buffer)))
            return [.left, .right, .leftMirrored, .rightMirrored].contains(orientation) ? 1 / ratio : ratio
        }
    }

    /// Changed frames closer together than this are followed, never read.
    private static let minReadGapMs = 60.0
    /// While the picture keeps changing, at least one frame is read this often.
    private static let maxWindowMs = 500.0

    private struct Seen {
        var ms: Double
        var trace: Trace
        /// Kept for the frames that may be read.
        var frame: Frame?
        /// The last moment the picture still looked like this frame.
        var untilMs: Double
        var hits: [Hit] = []
    }

    /// `find` reads one frame. It is also given the distinctive texts found so far, to recognize them where the text
    /// around them was misread. `progress` gets the share done and what was found up to there, every second or two, and
    /// returns whether to go on.
    @concurrent static func scan(videoURL: URL, durationMs: Double,
                                 find: @Sendable (Frame, _ known: Set<String>) async -> [Hit],
                                 progress: @Sendable (Double, [Region]) async -> Bool = { _, _ in true }) async -> [Region]? {
        guard let (reader, output, orientation) = await openVideo(videoURL) else { return nil }
        defer { reader.cancelReading() }

        var samples: [Sample] = []
        // `window[0]` is the last frame of the window before, already read.
        var window: [Seen] = []
        var known = Set<String>()
        var reported = ContinuousClock.now

        while !Task.isCancelled, let sampleBuffer = output.copyNextSampleBuffer() {
            guard let buffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { continue }
            let ms = CMSampleBufferGetPresentationTimeStamp(sampleBuffer).seconds * 1000
            let trace = Trace(of: buffer)
            if let last = window.last, !trace.isChanged(from: last.trace) {
                window[window.count - 1].untilMs = ms
                // It may have been too close to the one before to be kept, and is what the picture settled on.
                if last.frame == nil, window.count > 1 { window[window.count - 1].frame = Frame(buffer: buffer, orientation: orientation, ms: last.ms) }
            } else {
                let lastRead = window.last(where: { $0.frame != nil })?.ms ?? -.infinity
                let frame = ms - lastRead >= minReadGapMs ? Frame(buffer: buffer, orientation: orientation, ms: ms) : nil
                window.append(Seen(ms: ms, trace: trace, frame: frame, untilMs: ms))
            }
            if window.count == 1 || (window.count > 1 && ms - window[1].ms >= maxWindowMs && window[window.count - 1].frame != nil) {
                await finishWindow()
                if ContinuousClock.now - reported > .seconds(1.5) {
                    reported = .now
                    guard await progress(min(1, ms / max(1, durationMs)), regions(from: samples, durationMs: ms)) else { return nil }
                }
            }
        }
        guard !Task.isCancelled, reader.status != .failed else { return nil }
        if window.count > 1, window[window.count - 1].frame == nil, let index = window.lastIndex(where: { $0.frame != nil }), index > 0 {
            // The video ended on a frame that was not kept. The last kept one stands for it.
            window[window.count - 1].frame = window[index].frame
        }
        await finishWindow()
        return regions(from: samples, durationMs: max(durationMs, samples.last?.ms ?? 0))

        func finishWindow() async {
            guard let last = window.indices.last else { return }
            if samples.isEmpty {
                await look(at: 0)
                record(window[0])
            }
            if last > 0 {
                await look(at: last)
                await connect(0, last)
                // What the first read of a line missed was there all the time the picture before stood still.
                if let held = samples.lastIndex(where: { $0.ms <= window[0].ms }), window[0].hits.count > samples[held].hits.count {
                    let before = samples[held].hits
                    for index in held..<samples.count where samples[index].hits == before { samples[index].hits = window[0].hits }
                }
                for seen in window.dropFirst() { record(seen) }
            } else if let first = window.first {
                hold(first)
            }
            window = [window[last]]
            window[0].frame = nil
        }

        func record(_ seen: Seen) {
            samples.append(Sample(ms: seen.ms, hits: seen.hits))
            hold(seen)
        }

        func hold(_ seen: Seen) {
            if let last = samples.last, seen.untilMs > last.ms { samples.append(Sample(ms: seen.untilMs, hits: seen.hits)) }
        }

        func look(at index: Int) async {
            guard let frame = window[index].frame else { return }
            window[index].hits = await find(frame, known)
            known.formUnion(window[index].hits.map(\.text).filter(isDistinctive))
        }

        /// Fills in the frames between two that were read.
        func connect(_ low: Int, _ high: Int) async {
            guard !Task.isCancelled else { return }
            let ahead = follow(from: low, to: high), back = follow(from: high, to: low)
            let between = (low + 1)..<max(low + 1, high)

            // Frames about which neither end says anything, and that look like neither.
            let isKnown = { (index: Int) -> Bool in
                if ahead.contains(where: { $0.boxes[index] != nil }) || back.contains(where: { $0.boxes[index] != nil }) { return true }
                return window[index].trace.change(from: window[low].trace) < 0.01 || window[index].trace.change(from: window[high].trace) < 0.01
            }
            // Something can come in and leave again between the two when the page moved a long way.
            let moved = (ahead + back).map { abs($0.shift) }.max() ?? 0
            let isBlind = ahead.isEmpty && back.isEmpty
            let unknown = between.filter { !isKnown($0) }
            if moved > 0.3 || !unknown.isEmpty, !isBlind || window[high].ms - window[low].ms > 250 {
                let target = moved > 0.3 || unknown.isEmpty ? (low + high) / 2 : unknown[unknown.count / 2]
                if let middle = between.filter({ window[$0].frame != nil }).min(by: { abs($0 - target) < abs($1 - target) }) {
                    await look(at: middle)
                    await connect(low, middle)
                    await connect(middle, high)
                    return
                }
            }

            // A line one of the two reads missed, though it can be seen there.
            for path in ahead where path.isVisibleAtEnd {
                if let box = path.boxes[high] { add(Hit(text: path.hit.text, box: box), at: high) }
            }
            for path in back where path.isVisibleAtEnd {
                if let box = path.boxes[low] { add(Hit(text: path.hit.text, box: box), at: low) }
            }
            for index in between {
                for path in ahead + back {
                    if let box = path.boxes[index] { add(Hit(text: path.hit.text, box: box), at: index) }
                }
                // Lost on the way but there at both ends (moved sideways, say): somewhere between the two places.
                for path in ahead where path.boxes[high] == nil {
                    guard let twin = back.first(where: { $0.boxes[low] == nil && isSameText($0.hit.text, path.hit.text) }) else { continue }
                    if path.boxes[index] == nil, twin.boxes[index] == nil {
                        add(Hit(text: path.hit.text, box: path.hit.box.union(twin.hit.box)), at: index)
                    }
                }
            }
        }

        func add(_ hit: Hit, at index: Int) {
            if let twin = window[index].hits.firstIndex(where: { isSameSpot($0.box, hit.box) }) {
                if window[index].frame == nil { window[index].hits[twin].box = window[index].hits[twin].box.union(hit.box) }
            } else {
                window[index].hits.append(hit)
            }
        }

        struct Path {
            var hit: Hit
            var boxes: [Int: CGRect] = [:]
            /// How far it went, in shares of the height.
            var shift = 0.0
            var isVisibleAtEnd = false
        }

        func follow(from start: Int, to end: Int) -> [Path] {
            let steps = start < end ? Array((start + 1)...end) : Array((end..<start).reversed())
            var paths = window[start].hits.map { Path(hit: $0) }
            var followers = window[start].hits.map { Follower($0, in: window[start].trace) }
            for step in steps {
                var guess: Int?
                for index in paths.indices {
                    guard var follower = followers[index] else { continue }
                    if let box = follower.move(to: window[step].trace, guess: guess) {
                        paths[index].boxes[step] = box
                        paths[index].shift = Double(follower.shift) / Double(max(1, window[step].trace.rows))
                        if step == end { paths[index].isVisibleAtEnd = follower.isVisible(in: window[step].trace) }
                        guess = follower.shift
                        followers[index] = follower
                    } else {
                        followers[index] = nil
                    }
                }
            }
            return paths
        }
    }

    /// Starts decoding from the beginning, in order.
    static func openVideo(_ url: URL) async -> (AVAssetReader, AVAssetReaderTrackOutput, CGImagePropertyOrientation)? {
        let asset = AVURLAsset(url: url)
        guard let track = try? await asset.loadTracks(withMediaType: .video).first,
              let transform = try? await track.load(.preferredTransform),
              let reader = try? AVAssetReader(asset: asset) else { return nil }
        let output = AVAssetReaderTrackOutput(track: track, outputSettings: [
            kCVPixelBufferPixelFormatTypeKey as String: kCVPixelFormatType_420YpCbCr8BiPlanarFullRange,
        ])
        output.alwaysCopiesSampleData = false
        guard reader.canAdd(output) else { return nil }
        reader.add(output)
        guard reader.startReading() else { return nil }
        return (reader, output, orientation(of: transform))
    }

    private static func orientation(of transform: CGAffineTransform) -> CGImagePropertyOrientation {
        switch (transform.a.rounded(), transform.b.rounded(), transform.c.rounded(), transform.d.rounded()) {
        case (0, 1, -1, 0): return .right
        case (0, -1, 1, 0): return .left
        case (-1, 0, 0, -1): return .down
        case (-1, 0, 0, 1): return .upMirrored
        case (1, 0, 0, -1): return .downMirrored
        default: return .up
        }
    }
}
