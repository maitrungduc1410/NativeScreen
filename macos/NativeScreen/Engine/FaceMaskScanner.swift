import AVFoundation
import CoreGraphics
import Foundation
import Vision

/// Finds the faces in a recording for Hide faces (spec/06 ADR-127) and turns them into circles that glide.
///
/// A face is measured several times a second, and each measure is off by a few pixels. Drawn as they are, the cover
/// shakes and jumps. So the whole path of a face is collected first, then smoothed looking both ahead and back, which does
/// not lag behind the face. A cut in a film ends every path at that frame, so nothing slides from one shot into the next.
nonisolated enum FaceMaskScanner {
    typealias Region = PrivateRegions.Region
    typealias Trace = AutoMaskScanner.Trace

    /// The faces of one frame, top-left `[0, 1]`.
    struct Sample: Sendable {
        var ms: Double
        var faces: [CGRect]
    }

    /// A moment at which parts of the picture were replaced (`Trace.cuts`).
    struct Cut: Sendable {
        var ms: Double
        var parts: [Bool]

        /// Whether the picture around `box` was replaced.
        func hits(_ box: CGRect) -> Bool {
            let area = box.insetBy(dx: -box.width * 0.25, dy: -box.height * 0.25)
            let columns = Trace.cutColumns, rows = Trace.cutRows
            let left = max(0, min(columns - 1, Int(area.minX * CGFloat(columns)))), right = max(left, min(columns - 1, Int(area.maxX * CGFloat(columns))))
            let top = max(0, min(rows - 1, Int(area.minY * CGFloat(rows)))), bottom = max(top, min(rows - 1, Int(area.maxY * CGFloat(rows))))
            var changed = 0
            for row in top...bottom {
                for column in left...right where parts[row * columns + column] { changed += 1 }
            }
            return changed * 2 > (right - left + 1) * (bottom - top + 1)
        }
    }

    // MARK: - Paths (pure)

    /// How long a face may go unseen (turned away, behind a hand) and still be the same one.
    private static let maxGapMs = 1000.0
    /// How far back from the first and on from the last sight a face is covered when no cut is that close.
    private static let marginMs = 250.0
    /// A cut this close to the first or last sight is where the face came or went.
    private static let maxCutMs = 700.0

    private struct Path {
        var points: [(ms: Double, box: CGRect)]
        /// Reads without it since it was last seen.
        var misses = 0
        var isOpen = true
    }

    /// `aspect` is width / height of the picture. Samples are in order. The last one holds until `durationMs`.
    static func regions(from samples: [Sample], cuts: [Cut], aspect: Double, durationMs: Double) -> [Region] {
        var paths: [Path] = []
        var nextCut = 0
        for sample in samples {
            while nextCut < cuts.count, cuts[nextCut].ms <= sample.ms {
                for index in paths.indices where paths[index].isOpen && cuts[nextCut].ms > paths[index].points.last!.ms {
                    if cuts[nextCut].hits(paths[index].points.last!.box) { paths[index].isOpen = false }
                }
                nextCut += 1
            }
            var pairs: [(path: Int, face: Int, cost: Double)] = []
            for (index, path) in paths.enumerated() where path.isOpen {
                let last = path.points.last!
                if sample.ms - last.ms > maxGapMs { paths[index].isOpen = false; continue }
                for (face, box) in sample.faces.enumerated() {
                    let size = max(last.box.height, box.height)
                    let distance = hypot((last.box.midX - box.midX) * aspect, last.box.midY - box.midY) / size
                    if distance < 0.8, min(last.box.height, box.height) > size * 0.6 { pairs.append((index, face, distance)) }
                }
            }
            var usedPaths = Set<Int>(), usedFaces = Set<Int>()
            for pair in pairs.sorted(by: { $0.cost < $1.cost }) where !usedPaths.contains(pair.path) && !usedFaces.contains(pair.face) {
                usedPaths.insert(pair.path)
                usedFaces.insert(pair.face)
                paths[pair.path].points.append((sample.ms, sample.faces[pair.face]))
                paths[pair.path].misses = 0
            }
            for index in paths.indices where paths[index].isOpen && !usedPaths.contains(index) {
                paths[index].misses += 1
                // Seen once and not again in the same shot: a pattern that looked like a face.
                if paths[index].points.count == 1, paths[index].misses >= 3 { paths[index].isOpen = false }
            }
            for (face, box) in sample.faces.enumerated() where !usedFaces.contains(face) {
                paths.append(Path(points: [(sample.ms, box)]))
            }
        }
        let lastMs = samples.last?.ms ?? 0
        return paths.compactMap { path in
            if path.points.count == 1, path.misses >= 3 { return nil }
            let first = path.points.first!, last = path.points.last!
            let before = cuts.last { $0.ms <= first.ms && $0.hits(first.box) }?.ms ?? 0
            let after = cuts.first { $0.ms > last.ms && $0.hits(last.box) }?.ms ?? durationMs
            let start = first.ms - before <= maxCutMs ? before : first.ms - marginMs
            let end = last.ms >= lastMs || after - last.ms <= maxCutMs ? after : last.ms + marginMs
            return Region(startMs: start.rounded(), endMs: end.rounded(), points: circles(along: path.points, aspect: aspect))
        }
    }

    /// The circles over a face, as few as describe the smoothed path.
    private static func circles(along path: [(ms: Double, box: CGRect)], aspect: Double) -> [[Double]] {
        func circle(_ ms: Double, _ x: Double, _ y: Double, _ height: Double) -> [Double] {
            [ms.rounded(), x - height / aspect / 2, y - height / 2, height / aspect, height]
        }
        // Around the head, not only from the brows to the chin. A little higher than the middle for the same reason.
        let faces = path.map { point -> (ms: Double, x: Double, y: Double, size: Double) in
            let size = max(point.box.width * aspect, point.box.height)
            return (point.ms, point.box.midX, point.box.midY - size * 0.05, size * 1.6)
        }
        let xs = faces.map(\.x).sorted(), ys = faces.map(\.y).sorted(), sizes = faces.map(\.size).sorted()
        let usual = sizes[sizes.count / 2]
        // An avatar or a photo does not move. Only the measures do.
        if (xs.last! - xs.first!) * aspect < usual * 0.06, ys.last! - ys.first! < usual * 0.06, sizes.last! < usual * 1.15 {
            return [circle(faces[0].ms, xs[xs.count / 2], ys[ys.count / 2], usual * 1.03)].map { $0.map(rounded) }
        }

        // Every 1/30 s: the position from about the nearest 0.3 s, the size from about 1.5 s, since a cover that grows and
        // shrinks is more noticeable than one that is a bit too large. Weights fade out on both sides alike.
        let start = faces[0].ms, end = faces.last!.ms
        var points: [[Double]] = []
        var from = 0
        for step in 0...max(1, Int(((end - start) / 33.3).rounded(.up))) {
            let ms = min(end, start + Double(step) * 33.3)
            while from < faces.count - 1, faces[from].ms < ms - 1500 { from += 1 }
            var x = 0.0, y = 0.0, size = 0.0, near = 0.0, wide = 0.0
            // A straight line through the neighbors instead of their average: at either end of the path all neighbors are on
            // one side, and an average would stay behind there.
            var slopeX = 0.0, slopeY = 0.0, offset = 0.0, spread = 0.0
            for face in faces[from...] {
                let away = face.ms - ms
                if away > 1500 { break }
                let weight = exp(-away * away / (2 * 130 * 130)) + 1e-9
                near += weight; offset += weight * away; spread += weight * away * away
                x += weight * face.x; y += weight * face.y
                slopeX += weight * away * face.x; slopeY += weight * away * face.y
                let slow = exp(-away * away / (2 * 500 * 500))
                wide += slow; size += slow * face.size
            }
            let determinant = near * spread - offset * offset
            if determinant > near * near * 100 {
                x = (spread * x - offset * slopeX) / determinant
                y = (spread * y - offset * slopeY) / determinant
            } else {
                x /= near; y /= near
            }
            points.append(circle(ms, x, y, wide > 0 ? size / wide : usual))
        }
        return thinned(points).map { $0.map(rounded) }
    }

    /// Leaves out the points that lie on the way between their neighbors anyway.
    private static func thinned(_ points: [[Double]]) -> [[Double]] {
        guard points.count > 2 else { return points }
        var kept = [points[0]]
        var anchor = 0
        for index in 2..<points.count {
            let isStraight = index - anchor < 60 && (anchor + 1..<index).allSatisfy { middle in
                let part = (points[middle][0] - points[anchor][0]) / max(1, points[index][0] - points[anchor][0])
                return (1...4).allSatisfy { abs(points[anchor][$0] + (points[index][$0] - points[anchor][$0]) * part - points[middle][$0]) < 0.00012 }
            }
            if !isStraight {
                kept.append(points[index - 1])
                anchor = index - 1
            }
        }
        kept.append(points[points.count - 1])
        return kept
    }

    private static func rounded(_ value: Double) -> Double { (value * 100_000).rounded() / 100_000 }

    // MARK: - Reading the video

    /// A changing picture is read this often. In between, the path is smooth enough to go without.
    private static let readGapMs = 80.0

    @concurrent static func scan(videoURL: URL, durationMs: Double,
                                 progress: @Sendable (Double, [Region]) async -> Bool = { _, _ in true }) async -> [Region]? {
        guard let (reader, output, orientation) = await AutoMaskScanner.openVideo(videoURL) else { return nil }
        defer { reader.cancelReading() }
        var samples: [Sample] = [], cuts: [Cut] = []
        var waiting: [AutoMaskScanner.Frame] = []
        var previous: Trace?, lastRead: (ms: Double, trace: Trace)?
        // The newest frame that was too soon to read. Read later if the picture stops there.
        var skipped: AutoMaskScanner.Frame?
        var aspect = 1.0, reported = ContinuousClock.now

        while !Task.isCancelled, let sampleBuffer = output.copyNextSampleBuffer() {
            guard let buffer = CMSampleBufferGetImageBuffer(sampleBuffer) else { continue }
            let ms = CMSampleBufferGetPresentationTimeStamp(sampleBuffer).seconds * 1000
            let frame = AutoMaskScanner.Frame(buffer: buffer, orientation: orientation, ms: ms)
            let trace = Trace(of: buffer)
            aspect = Double(frame.aspect)
            var isCut = previous == nil
            if let previous, let parts = trace.cuts(from: previous) {
                cuts.append(Cut(ms: ms, parts: parts))
                isCut = true
            }
            previous = trace
            if isCut || (lastRead.map { ms - $0.ms >= readGapMs && trace.isChanged(from: $0.trace) } ?? true) {
                // The last picture before a cut, so a path reaches up to it.
                if isCut, let skipped { waiting.append(skipped) }
                waiting.append(frame)
                lastRead = (ms, trace)
                skipped = nil
            } else if let lastRead, trace.isChanged(from: lastRead.trace) {
                skipped = frame
            }
            if waiting.count >= 4 {
                await readWaiting()
                if ContinuousClock.now - reported > .seconds(1.5) {
                    reported = .now
                    let found = regions(from: samples, cuts: cuts, aspect: aspect, durationMs: ms)
                    guard await progress(min(1, ms / max(1, durationMs)), found) else { return nil }
                }
            }
        }
        guard !Task.isCancelled, reader.status != .failed else { return nil }
        if let skipped { waiting.append(skipped) }
        await readWaiting()
        return regions(from: samples, cuts: cuts, aspect: aspect, durationMs: max(durationMs, samples.last?.ms ?? 0))

        func readWaiting() async {
            let read = await withTaskGroup(of: Sample.self) { group in
                for frame in waiting { group.addTask { Sample(ms: frame.ms, faces: await faces(in: frame)) } }
                return await group.reduce(into: []) { $0.append($1) }
            }
            samples += read.sorted { $0.ms < $1.ms }
            waiting = []
        }
    }

    /// The whole frame for large faces, then six overlapping parts for avatars and people far away, which are too few
    /// pixels once Vision has scaled a whole screen down.
    static func faces(in frame: AutoMaskScanner.Frame) async -> [CGRect] {
        await AutoMaskScanner.onVisionQueue { findFaces(in: frame) }
    }

    private static func findFaces(in frame: AutoMaskScanner.Frame) -> [CGRect] {
        let handler = VNImageRequestHandler(cvPixelBuffer: frame.buffer, orientation: frame.orientation)
        let areas = [CGRect(x: 0, y: 0, width: 1, height: 1)] + [0, 0.3, 0.6].flatMap { x in [0, 0.45].map { CGRect(x: x, y: $0, width: 0.4, height: 0.55) } }
        let requests = areas.map { area -> VNDetectFaceRectanglesRequest in
            let request = VNDetectFaceRectanglesRequest()
            request.regionOfInterest = area
            return request
        }
        try? handler.perform(requests)
        var found: [CGRect] = []
        for (area, request) in zip(areas, requests) {
            for face in request.results ?? [] where face.confidence > 0.4 {
                // Of the whole frame, unlike the boxes of recognized text, which are of the region.
                let box = face.boundingBox
                // Cut off by the edge of a part: the whole frame or the part beside it has it in full.
                let isCutOff = area.width < 1 && ((area.minX > 0 && box.minX < area.minX + 0.008) || (area.maxX < 1 && box.maxX > area.maxX - 0.008)
                    || (area.minY > 0 && box.minY < area.minY + 0.011) || (area.maxY < 1 && box.maxY > area.maxY - 0.011))
                let flipped = CGRect(x: box.minX, y: 1 - box.maxY, width: box.width, height: box.height)
                let isKnown = found.contains { other in
                    let shared = other.intersection(flipped)
                    return !shared.isNull && shared.width * shared.height > min(other.width * other.height, flipped.width * flipped.height) * 0.4
                }
                if !isCutOff, !isKnown { found.append(flipped) }
            }
        }
        return found
    }
}
