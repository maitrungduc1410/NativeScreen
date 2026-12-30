import AppKit
import Foundation
import CoreGraphics
import CoreImage
import CoreVideo
import ImageIO
import UniformTypeIdentifiers

/// Opt-in CLI checks with synthetic inputs, including real GPU rasterization. Never runs in the editor.
@MainActor
enum MotionRegressionChecks {
    static func run(to root: URL) throws {
        try FileManager.default.createDirectory(at: root, withIntermediateDirectories: true)
        var passed: [String] = []
        func check(_ name: String, _ condition: @autoclosure () -> Bool) throws {
            guard condition() else { throw failure(name) }
            passed.append(name)
        }
        let size = MotionPointSize.reference
        // Accepted tip error at clicks and drags: 0.75 x 2 points (ADR-87).
        let anchorBudget = CursorPathPlanner.Tolerance.click * CursorPathPlanner.Settings.standard.acceptedErrorRatio + 1e-6
        func solver(_ doc: ProjectDocument, _ cursor: [CursorSampleEvent], _ clicks: [ClickEvent] = [],
                    pointSize: MotionPointSize? = nil) -> PlaybackTrajectorySolver {
            PlaybackTrajectorySolver(durationMs: 12000, cursorEvents: cursor, clickEvents: clicks,
                                     document: doc, pointSize: pointSize ?? size)
        }
        func document() -> ProjectDocument {
            var doc = ProjectDocument(name: "Motion checks")
            doc.timeline.slices = [ClipSlice(sourceStartMs: 0, sourceEndMs: 12000)]
            doc.cursor.stopMovementInLastPartMs = 0
            doc.camera.enabled = false
            return doc
        }
        let stationary = [CursorSampleEvent(t: 0, x: 0.7, y: 0.4), CursorSampleEvent(t: 12000, x: 0.7, y: 0.4)]
        var cropDoc = document()
        cropDoc.canvas.cropRect01 = Rect01(x: 0.25, y: 0.2, width: 0.5, height: 0.6)
        cropDoc.timeline.zooms = [ZoomBlock(sourceStartMs: 500, sourceEndMs: 4000, scale: 2,
                                           mode: .manual, manualCenter01: Point01(x: 0.5, y: 0.4), instantAnimation: true)]
        let cropped = solver(cropDoc, stationary).evaluate(atTimelineMs: 1000)
        try check("crop keeps original cursor coordinates", abs(cropped.cursor.position01.x - 0.7) < 1e-9)
        try check("crop remaps drawn cursor to 0.9", abs(MotionGeometry.cropped(cropped.cursor.position01, by: cropDoc.canvas.cropRect01).x - 0.9) < 1e-9)
        try check("crop remaps manual focus", abs(cropped.camera.center01.y - 1.0 / 3.0) < 1e-9)
        try check("crop preserves outside coordinates", MotionGeometry.cropped(Point01(x: 0.1, y: 0.1), by: cropDoc.canvas.cropRect01).x < 0)
        cropDoc.timeline.zooms[0].presentation = .loupe
        cropDoc.timeline.zooms[0].manualCenter01.x = 0.7
        let cropLoupe = solver(cropDoc, stationary).evaluate(atTimelineMs: 1000).camera
        try check("crop remaps independent loupe focus", abs(cropLoupe.loupeCenter01.x - 0.9) < 1e-9)
        // Hide sensitive data (ADR-127): one region per line of text, which follows the line when it moves.
        typealias Scan = AutoMaskScanner
        func line(_ text: String, _ y: Double) -> Scan.Hit { Scan.Hit(text: text, box: CGRect(x: 0.18, y: y, width: 0.1, height: 0.025)) }
        let rows = [line("+1 415-555-0132", 0.118), line("+1 212-555-0187", 0.142), line("sk-test-2345-6789", 0.166)]
        let still = Scan.regions(from: (0...8).map { Scan.Sample(ms: Double($0) * 1000, hits: rows) }, durationMs: 8000)
        try check("lines of a code editor get a region each", still.count == 3 && still.allSatisfy { $0.startMs == 0 && $0.endMs == 8000 && $0.points.count == 1 && $0.points[0][4] < 0.03 })
        let skipped = Scan.regions(from: [0.0, 200, 400, 1000].map { Scan.Sample(ms: $0, hits: $0 == 200 ? [rows[0]] : rows) }, durationMs: 1000)
        try check("a line skipped once stays covered", skipped.count == 3 && skipped.allSatisfy { $0.startMs == 0 && $0.endMs == 1000 })
        // A scroll by exactly one line puts every line where another one was.
        let below = rows.map { line($0.text, $0.box.minY + 0.024) }
        let scrolled = Scan.regions(from: [Scan.Sample(ms: 0, hits: rows), Scan.Sample(ms: 1000, hits: rows),
                                           Scan.Sample(ms: 1017, hits: below), Scan.Sample(ms: 3000, hits: below)], durationMs: 3000)
        try check("a region follows its line", scrolled.count == 3 && scrolled.allSatisfy { $0.points.count == 2 && $0.points[1][0] == 1017 && abs($0.points[1][2] - $0.points[0][2] - 0.024) < 1e-6 })
        try check("both places are covered around a move", PrivateRegions.boxes(of: scrolled, at: 500).allSatisfy { $0.height < 0.03 }
            && PrivateRegions.boxes(of: [scrolled[0]], at: 1010).contains { $0.minY < 0.12 && $0.maxY > 0.16 }
            && PrivateRegions.boxes(of: [scrolled[0]], at: 2000).allSatisfy { $0.minY > 0.14 })
        let gone = Scan.regions(from: [Scan.Sample(ms: 0, hits: rows), Scan.Sample(ms: 1000, hits: rows), Scan.Sample(ms: 1016, hits: []),
                                       Scan.Sample(ms: 4000, hits: [])], durationMs: 4000)
        try check("regions end when the text is gone", gone.count == 3 && gone.allSatisfy { $0.endMs == 1016 } && PrivateRegions.boxes(of: gone, at: 1050).isEmpty)
        // Hide faces: a measured face shakes by a few pixels, its cover must not.
        typealias Faces = FaceMaskScanner
        func face(_ x: Double, _ y: Double, _ size: Double = 0.1) -> CGRect { CGRect(x: x - size / 3.2, y: y - size / 2, width: size / 1.6, height: size) }
        func shake(_ index: Int) -> Double { [0.003, -0.002, 0.001, -0.003, 0.002][index % 5] }
        func centers(_ region: Faces.Region, _ times: [Double]) -> [Double] { times.compactMap { region.circle(at: $0).map { Double($0.midX) } } }
        let walk = Faces.regions(from: (0...50).map { Faces.Sample(ms: Double($0) * 80, faces: [face(0.2 + Double($0) * 0.008 + shake($0), 0.4, 0.1 + shake($0 + 2))]) },
                                 cuts: [], aspect: 1.6, durationMs: 4000)
        try check("one face is one path", walk.count == 1 && walk[0].startMs == 0 && walk[0].endMs == 4000)
        let frames = stride(from: 200.0, through: 3800, by: 1000 / 60).map { $0 }, path = centers(walk[0], frames)
        let steps = zip(path.dropFirst(), path).map { $0 - $1 }
        try check("a cover glides", steps.allSatisfy { abs($0 - 0.008 / 80 * 1000 / 60) < 0.0007 })
        try check("a cover does not lag behind", zip(path, frames).allSatisfy { abs($0 - (0.2 + $1 / 80 * 0.008)) < 0.0025 })
        let circle = walk[0].circle(at: 2000)!
        try check("a face is covered by a circle around it", abs(circle.width * 1.6 - circle.height) < 1e-4 && circle.height > 0.14)
        // A camera-only recording without Mirror is drawn flipped, and its covers with it.
        let turned = PrivateRegions.flipped([circle])[0]
        try check("a flipped picture flips its covers", abs(turned.midX - (1 - circle.midX)) < 1e-9 && turned.minY == circle.minY && turned.width == circle.width && turned.height == circle.height)
        let photo = Faces.regions(from: (0...20).map { Faces.Sample(ms: Double($0) * 80, faces: [face(0.5 + shake($0) / 3, 0.5)]) }, cuts: [], aspect: 1.6, durationMs: 5000)
        try check("a photo gets a still cover", photo.count == 1 && photo[0].points.count == 1 && photo[0].endMs == 5000)
        // The film cuts at 850 ms: another face, near the first one.
        let everywhere = [Bool](repeating: true, count: AutoMaskScanner.Trace.cutColumns * AutoMaskScanner.Trace.cutRows)
        let film = Faces.regions(from: (0...20).map { Faces.Sample(ms: Double($0) * 80, faces: [$0 <= 10 ? face(0.4, 0.4) : face(0.44, 0.42)]) },
                                 cuts: [Faces.Cut(ms: 850, parts: everywhere)], aspect: 1.6, durationMs: 1600)
        try check("a cut ends a cover", film.count == 2 && film[0].endMs == 850 && film[1].startMs == 850
            && abs(film[0].circle(at: 840)!.midX - 0.4) < 0.001 && abs(film[1].circle(at: 860)!.midX - 0.44) < 0.001)
        let away = Faces.regions(from: (0...20).map { Faces.Sample(ms: Double($0) * 80, faces: (6...12).contains($0) ? [] : [face(0.4, 0.4)]) }, cuts: [], aspect: 1.6, durationMs: 1600)
        try check("a face that turns away stays covered", away.count == 1 && away[0].startMs == 0 && away[0].endMs == 1600)
        let blink = Faces.regions(from: (0...20).map { Faces.Sample(ms: Double($0) * 80, faces: $0 == 5 ? [face(0.4, 0.4)] : []) }, cuts: [], aspect: 1.6, durationMs: 1600)
        try check("something that looked like a face once is not covered", blink.isEmpty)

        func secrets(_ text: String, _ phrases: [String] = []) -> [String] {
            Scan.privateRanges(in: text, customPhrases: phrases).map { (text as NSString).substring(with: $0) }
        }
        let expected: [(String, [String])] = [
            ("DB_PASSWORD=rootpass", ["rootpass"]), ("CLIENT SECRET=someotherthing", ["someotherthing"]),
            ("SUPERUSER_PASS-9540H0XmogEf", ["9540H0XmogEf"]), ("\"apiKey\": \"a1b2c3d4\",", ["a1b2c3d4"]),
            ("password: hunter22", ["hunter22"]), ("Authorization: Bearer abcdef123456.xyz", ["abcdef123456.xyz"]),
            ("postgres://admin:s3cret@localhost/app", ["s3cret"]), ("sk_live_abcdefgh12345678", ["sk_live_abcdefgh12345678"]),
            ("TEST_CARD= 4242 •4242 •4242 4242", ["4242 •4242 •4242 4242"]), ("SALES_PHONE=+1 •212-555-0187", ["+1 •212-555-0187"]),
            ("mail john.doe@example.com now", ["john.doe@example.com"]),
            ("REDIS_PASSWORD=null", []), ("YOUTUBE_API_KEY=", []), ("TOKEN_REFRESH_INTERVAL=60000", []), ("max_tokens=4096", []),
            ("let token = readToken()", []), ("secret: process.env.SECRET", []), ("password: string", []), ("compass: north-east", []),
            ("if token == expected", []), ("PORT=8088", []),
        ]
        for (text, found) in expected { try check("private text in \(text)", secrets(text) == found) }
        try check("custom phrases ignore case and accents", secrets("Gửi cho JOSÉ Pérez", ["josé perez"]) == ["JOSÉ Pérez"])

        cropDoc.timeline.isZoomTrackHidden = true
        let hiddenZoom = solver(cropDoc, stationary).evaluate(atTimelineMs: 1000).camera
        try check("hidden zoom track disables screen and lens", hiddenZoom.scale == 1 && hiddenZoom.loupePresence01 == 0)

        // Issue #9: a zoom at 100% moved the picture toward the cursor and showed the background.
        for mode in [ZoomMode.followCursor, .manual] {
            for isInstant in [false, true] {
                var restDoc = document()
                restDoc.timeline.zooms = [ZoomBlock(sourceStartMs: 500, sourceEndMs: 4000, scale: 1, mode: mode,
                                                    manualCenter01: Point01(x: 0.7, y: 0.4), instantAnimation: isInstant)]
                let rest = solver(restDoc, stationary)
                let isStill = stride(from: 0.0, through: 6000, by: 50).allSatisfy {
                    let camera = rest.evaluate(atTimelineMs: $0).camera
                    return camera.scale == 1 && abs(camera.center01.x - 0.5) < 1e-9 && abs(camera.center01.y - 0.5) < 1e-9
                }
                try check("a zoom at 100% keeps the picture in place (\(mode), instant \(isInstant))", isStill)
            }
        }

        let cursor = (0...720).map { i in
            CursorSampleEvent(t: Double(i) * 1000 / 120, x: 0.1 + Double(i) / 900, y: 0.3 + Double(i) / 1800)
        }
        let clicks = [ClickEvent(t: 1003.5, type: "down", x: 0.2338, y: 0.3669),
                      ClickEvent(t: 2309.1, type: "up", x: 0.4079, y: 0.45395)]
        var interactionDoc = document()
        interactionDoc.cursor.removeShakeThresholdPx = 8
        let interaction = solver(interactionDoc, cursor, clicks)
        for click in clicks {
            let tip = interaction.evaluate(atTimelineMs: click.t).cursor.position01
            try check("tip reaches \(click.type) within planner tolerance at fractional timestamp", size.distance(tip, Point01(x: click.x, y: click.y)) <= anchorBudget)
        }
        var worstDragError = 0.0
        for t in stride(from: 1020.3, through: 2290.0, by: 7.13) {
            let raw = CursorTelemetry.sample(cursor, at: t)
            let tip = interaction.evaluate(atTimelineMs: t).cursor.position01
            worstDragError = max(worstDragError, size.distance(tip, Point01(x: raw.x, y: raw.y)))
        }
        try check("drag error within planner tolerance", worstDragError <= anchorBudget)
        let wave = interaction.evaluate(atTimelineMs: 1100).cursor.clickWaves.last
        try check("click wave stays on down anchor", wave?.position01 == Point01(x: clicks[0].x, y: clicks[0].y))
        interactionDoc.cursor.smoothMovementEnabled = false
        interactionDoc.cursor.removeShakeThresholdPx = 0
        let direct = solver(interactionDoc, cursor).evaluate(atTimelineMs: 1500).cursor.position01
        try check("disabled smoothing keeps raw position", abs(direct.x - 0.3) < 1e-9)
        var slowDoc = interactionDoc
        slowDoc.timeline.slices[0].speed = 0.25
        let sixtyHz = (0...60).map { i in CursorSampleEvent(t: Double(i) * 1000 / 60, x: 0.2 + Double(i) / 300, y: 0.5) }
        let slowTip = solver(slowDoc, sixtyHz).evaluate(atTimelineMs: 501).cursor.position01.x
        try check("slow 60 Hz footage does not become stationary holds", abs(slowTip - (0.2 + 125.25 / 5000)) < 1e-9)
        var narrowDoc = document()
        narrowDoc.cursor.smoothMovementEnabled = false
        narrowDoc.cursor.removeShakeThresholdPx = 4
        let smallMove = [CursorSampleEvent(t: 0, x: 0.5, y: 0.5), CursorSampleEvent(t: 100, x: 0.503, y: 0.5)]
        let small = solver(narrowDoc, smallMove, pointSize: MotionPointSize(width: 800, height: 600))
        let large = solver(narrowDoc, smallMove, pointSize: MotionPointSize(width: 3200, height: 1800))
        try check("shake threshold measures capture points", small.evaluate(atTimelineMs: 500).cursor.position01.x == 0.5
                  && large.evaluate(atTimelineMs: 500).cursor.position01.x == 0.503)
        narrowDoc.cursor.removeShakeThresholdPx = 0
        narrowDoc.cursor.rotationMode = .follow
        narrowDoc.cursor.velocityRotationEnabled = true
        let diagonal = (0...240).map { i in CursorSampleEvent(t: Double(i) * 1000 / 120, x: 0.2 + Double(i) / 1200, y: 0.2 + Double(i) / 1200) }
        let bearing = solver(narrowDoc, diagonal, pointSize: MotionPointSize(width: 1600, height: 800)).evaluate(atTimelineMs: 1200).cursor.rotationRadians
        let expectedBearing = -atan(0.5) - .pi * 0.75 - narrowDoc.cursor.baseRotationDegrees * .pi / 180
        try check("follow heading uses physical aspect ratio", abs(bearing - expectedBearing) < 0.001)

        var one = document()
        one.timeline.zooms = [ZoomBlock(sourceStartMs: 1000, sourceEndMs: 3000, scale: 2, mode: .manual)]
        var two = one
        two.timeline.slices[0].speed = 2
        let a = solver(one, stationary).evaluate(atTimelineMs: 1300).camera
        let b = solver(two, stationary).evaluate(atTimelineMs: 800).camera
        try check("zoom spring response uses playback milliseconds", abs(a.scale - b.scale) < 1e-9)
        let late = solver(one, stationary).evaluate(atTimelineMs: 2999).camera.scale
        let after = solver(one, stationary).evaluate(atTimelineMs: 3200).camera.scale
        try check("zoom exit starts after item end", late > 1.99 && after < late && after > 1)
        var cutDoc = document()
        cutDoc.timeline.slices = [ClipSlice(sourceStartMs: 0, sourceEndMs: 1003.5), ClipSlice(sourceStartMs: 6000, sourceEndMs: 9000)]
        cutDoc.timeline.zooms = [ZoomBlock(sourceStartMs: 5000, sourceEndMs: 8000, scale: 3, mode: .manual, manualCenter01: Point01(x: 0.7, y: 0.3))]
        let cutCursor = [CursorSampleEvent(t: 0, x: 0.1, y: 0.2), CursorSampleEvent(t: 5999, x: 0.8, y: 0.6), CursorSampleEvent(t: 12000, x: 0.8, y: 0.6)]
        let cut = solver(cutDoc, cutCursor)
        let cutState = cut.evaluate(atTimelineMs: 1003.5)
        try check("cut resets cursor without interpolation across boundary", cutState.cursor.position01.x == 0.8)
        try check("cut initializes active zoom without discarded history", cutState.camera.scale == 3)
        try check("cut boundary maps to incoming slice", NLETimeMapper(slices: cutDoc.timeline.slices).sourceTime(forTimelineMs: 1003.5).sourceMs == 6000)
        try check("motion blur cannot cross a cut", !cut.isSameRun(1003.5, 1000))
        cutDoc.timeline.slices = [ClipSlice(sourceStartMs: 0, sourceEndMs: 3000, speed: 1), ClipSlice(sourceStartMs: 3000, sourceEndMs: 6000, speed: 2)]
        let continuous = solver(cutDoc, cursor)
        try check("source-contiguous speed changes share motion history", continuous.isSameRun(3001, 2999))
        cutDoc.timeline.slices = [ClipSlice(sourceStartMs: 0, sourceEndMs: 1000), ClipSlice(sourceStartMs: 0, sourceEndMs: 1000, hideCursor: true)]
        let repeated = solver(cutDoc, cursor)
        try check("reused source ranges get separate trajectories", !repeated.isSameRun(1100, 100))
        let repeatedMap = NLETimeMapper(slices: cutDoc.timeline.slices)
        try check("final frame retains last source occurrence", repeatedMap.timelineTime(forSourceMs: 1000, withinSliceAtTimelineMs: 2000) == 2000)
        var heldDoc = document()
        heldDoc.timeline.slices = [ClipSlice(sourceStartMs: 1500, sourceEndMs: 3000)]
        let held = solver(heldDoc, cursor, clicks).evaluate(atTimelineMs: 30.5).cursor
        let heldRaw = CursorTelemetry.sample(cursor, at: 1530.5)
        try check("drag held through trim stays within planner tolerance", size.distance(held.position01, Point01(x: heldRaw.x, y: heldRaw.y)) <= anchorBudget)
        try check("trimmed drag does not synthesize a click ripple", held.clickWaves.isEmpty)

        // Recordings from before the first-frame epoch: telemetry runs late by the startup delay.
        try check("current recordings keep their clock", LegacyTelemetryEpoch.offsetMs(
            cursor: [CursorSampleEvent(t: 0, x: 0.5, y: 0.5), CursorSampleEvent(t: 12000, x: 0.5, y: 0.5)],
            clicks: [], keys: [], durationMs: 11990) == 0)
        let legacyCursor = [CursorSampleEvent(t: 1319, x: 0.2, y: 0.2), CursorSampleEvent(t: 1400, x: 0.3, y: 0.2),
                            CursorSampleEvent(t: 13079, x: 0.4, y: 0.4)]
        let legacyClicks = [ClickEvent(t: 1200, type: "down", x: 0.2, y: 0.2), ClickEvent(t: 6137, type: "down", x: 0.3, y: 0.2)]
        let legacyOffset = LegacyTelemetryEpoch.offsetMs(cursor: legacyCursor, clicks: legacyClicks, keys: [], durationMs: 11803)
        try check("legacy telemetry offset is how far events run past the video", abs(legacyOffset - 1276) < 1e-9)
        let legacy = LegacyTelemetryEpoch.corrected(cursor: legacyCursor, clicks: legacyClicks, keys: [], offsetMs: legacyOffset)
        try check("legacy correction drops events from before capture", legacy.clicks.count == 1 && abs(legacy.clicks[0].t - 4861) < 1e-9)
        try check("legacy correction keeps every cursor sample on the video clock", legacy.cursor.count == 3 && abs(legacy.cursor[0].t - 43) < 1e-9)
        let farClick = CursorTelemetry.insertingClicks([ClickEvent(t: 50, type: "down", x: 0.9, y: 0.9)],
            into: [CursorSampleEvent(t: 0, x: 0.1, y: 0.1), CursorSampleEvent(t: 100, x: 0.1, y: 0.1)], holdPauses: false, pointSize: size)
        try check("a click far from the recorded cursor does not move the path", farClick.allSatisfy { $0.x == 0.1 })
        let warpClick = CursorTelemetry.insertingClicks([ClickEvent(t: 50, type: "up", x: 0.1, y: 0.1)],
            into: [CursorSampleEvent(t: 45, x: 0.1, y: 0.1), CursorSampleEvent(t: 57, x: 0.6, y: 0.6)], holdPauses: false, pointSize: size)
        try check("a click just before a cursor warp keeps its position", warpClick.contains { $0.t == 50 && $0.x == 0.1 })

        // Right-to-left captions put the first word on the right, in every reveal style.
        func captionWords(_ text: String, _ style: CaptionStyle, at t: Double) -> [CaptionLineLayout.DrawnWord] {
            var captions = ProjectDocument(name: "Captions").captions
            let track = CaptionTrack(name: "Captions", style: style)
            captions.captionTracks = [track]
            captions.captionBlocks = [CaptionBlock(trackId: track.id, sourceStartMs: 0, sourceEndMs: 2000, customText: text)]
            return CaptionLineLayout.frames(in: captions, at: t, stageSize: CGSize(width: 1280, height: 720)).first?.words ?? []
        }
        let arabic = "مرحبا بكم في التطبيق"
        try check("caption direction comes from the first strong letter",
                  CaptionLineLayout.isRightToLeft(arabic) && CaptionLineLayout.isRightToLeft("2026 שלום")
                  && !CaptionLineLayout.isRightToLeft("Hello مرحبا") && !CaptionLineLayout.isRightToLeft("123"))
        for (name, style) in [("line", CaptionStyle()), ("full line", CaptionStyle(lineGrowth: .fullLine)),
                              ("slide in", CaptionStyle(wordAnimation: .slideIn)), ("fade in", CaptionStyle(wordAnimation: .fadeIn))] {
            let rtl = captionWords(arabic, style, at: 1990)
            let ltr = captionWords("Welcome to the app", style, at: 1990)
            try check("right-to-left caption (\(name)) reads from the right",
                      rtl.count == 4 && zip(rtl, rtl.dropFirst()).allSatisfy { $0.rect.minX > $1.rect.maxX })
            try check("left-to-right caption (\(name)) still reads from the left",
                      ltr.count == 4 && zip(ltr, ltr.dropFirst()).allSatisfy { $0.rect.maxX < $1.rect.minX })
        }
        let firstWordOnly = captionWords(arabic, CaptionStyle(), at: 100)
        let fullLine = captionWords(arabic, CaptionStyle(), at: 1990)
        try check("right-to-left caption grows from the right edge",
                  firstWordOnly.count == 1 && abs(firstWordOnly[0].rect.maxX - fullLine[0].rect.maxX) < 0.5)

        // A fast flick that ends on a click: the tip must arrive on time without a snap, and keep the spring's glide.
        func ease(_ u: Double) -> Double { u * u * (3 - 2 * u) }
        let flick = (0...480).map { i -> CursorSampleEvent in
            let t = Double(i) * 1000 / 120
            let u = max(0, min(1, (t - 500) / 150))
            return CursorSampleEvent(t: t, x: 0.2 + 0.5 * ease(u), y: 0.3 + 0.2 * ease(u))
        }
        var flickDoc = document()
        flickDoc.cursor.removeShakeThresholdPx = 0
        for (syncHovers, gap) in [(true, 0.0), (false, 0.0), (true, 80.0)] {
            flickDoc.cursor.keepInSyncWithHovers = syncHovers
            let clickMs = 650 + gap
            let flickSolver = solver(flickDoc, flick, [ClickEvent(t: clickMs, type: "down", x: 0.7, y: 0.5),
                                                       ClickEvent(t: clickMs + 80, type: "up", x: 0.7, y: 0.5)])
            let label = "hover sync \(syncHovers), click \(Int(gap)) ms after the flick"
            try check("\(label): tip reaches the click", size.distance(flickSolver.evaluate(atTimelineMs: clickMs).cursor.position01, Point01(x: 0.7, y: 0.5)) <= anchorBudget)
            var previous = flickSolver.evaluate(atTimelineMs: 0).cursor.position01
            var previousSpeed = 0.0, worstJump = 0.0, peakSpeed = 0.0, rawPeak = 0.0
            var previousRaw = CursorTelemetry.sample(flick, at: 0)
            for frame in 1...150 {
                let t = Double(frame) * 1000 / 60
                let p = flickSolver.evaluate(atTimelineMs: t).cursor.position01
                let raw = CursorTelemetry.sample(flick, at: t)
                let speed = size.distance(p, previous) / (1000 / 60)
                if frame > 1 { worstJump = max(worstJump, abs(speed - previousSpeed)) }
                peakSpeed = max(peakSpeed, speed)
                rawPeak = max(rawPeak, size.distance(Point01(x: raw.x, y: raw.y), Point01(x: previousRaw.x, y: previousRaw.y)) / (1000 / 60))
                previous = p; previousSpeed = speed; previousRaw = raw
            }
            try check("\(label): no frame-to-frame speed jump", worstJump < 0.25 * rawPeak)
            try check("\(label): keeps the spring glide", peakSpeed < 0.75 * rawPeak)
        }

        var loupeDoc = document()
        loupeDoc.timeline.zooms = [ZoomBlock(sourceStartMs: 0, sourceEndMs: 4000, scale: 2.4, mode: .followCursor, presentation: .loupe, instantAnimation: true)]
        let jitter = (0...240).map { i in CursorSampleEvent(t: Double(i) * 1000 / 120, x: 0.5 + sin(Double(i) * 0.15) * 0.02, y: 0.5) }
        let loupe = solver(loupeDoc, jitter)
        let centers = stride(from: 500.0, through: 1800, by: 20).map { loupe.evaluate(atTimelineMs: $0).camera.loupeCenter01.x }
        try check("loupe holds grouped focus with decorative drift only", (centers.max()! - centers.min()!) < 0.006)
        let independent = loupe.evaluate(atTimelineMs: 1000).camera
        try check("loupe and screen camera have independent centers", independent.center01 == .center && independent.loupeCenter01 != .center)
        loupeDoc.timeline.zooms = [ZoomBlock(sourceStartMs: 0, sourceEndMs: 2000, scale: 3, mode: .manual, manualCenter01: Point01(x: 0.7, y: 0.4)),
                                   ZoomBlock(sourceStartMs: 2000, sourceEndMs: 4000, scale: 2.4, mode: .manual, presentation: .loupe, manualCenter01: Point01(x: 0.2, y: 0.6))]
        let transition = solver(loupeDoc, stationary)
        let beforeTransition = transition.evaluate(atTimelineMs: 1999).camera
        let inTransition = transition.evaluate(atTimelineMs: 2001).camera
        try check("screen to loupe does not snap screen camera", inTransition.scale > 2.9 && abs(inTransition.center01.x - beforeTransition.center01.x) < 0.01)
        let prewarmError = abs(beforeTransition.loupeCenter01.x - 0.2)
        try check("invisible loupe prewarms during preceding screen zoom", beforeTransition.loupePresence01 <= 0.005 && prewarmError < 0.05)
        let merged = AutoZoomClusterGenerator.generateZooms(clicks: [ClickEvent(t: 1000, type: "down", x: 0.2, y: 0.3), ClickEvent(t: 6000, type: "down", x: 0.8, y: 0.7)], keys: [], durationMs: 12000)
        try check("nearby auto zoom intervals merge", merged.count == 1 && merged[0].sourceStartMs == 700 && merged[0].sourceEndMs == 8500)
        let separated = AutoZoomClusterGenerator.generateZooms(clicks: [ClickEvent(t: 1000, type: "down", x: 0.2, y: 0.3), ClickEvent(t: 6300, type: "down", x: 0.8, y: 0.7)], keys: [], durationMs: 12000)
        try check("merge interval threshold is strict", separated.count == 2)
        let typing = AutoZoomClusterGenerator.generateZooms(clicks: [ClickEvent(t: 1000, type: "down", x: 0.2, y: 0.3)],
            keys: [KeyStrokeEvent(t: 4000, kind: "typing"), KeyStrokeEvent(t: 6000, kind: "typing")], durationMs: 12000)
        try check("auto zoom retains chained typing hold", typing.count == 1 && typing[0].sourceEndMs == 7500)

        guard let compositor = MetalFrameCompositor(), EffectKernels.shared.lensPipeline != nil else { throw failure("GPU lens pipeline unavailable") }
        let white = CIImage(color: .white).cropped(to: CGRect(x: 0, y: 0, width: 3840, height: 2160))
        var renderDoc = document()
        renderDoc.canvas.paddingRatio = 0
        renderDoc.frameStyle.borderRadius = 0
        renderDoc.frameStyle.inset.enabled = false
        renderDoc.frameStyle.shadow.enabled = false
        renderDoc.cursor.hidden = true
        renderDoc.background.type = .solid
        renderDoc.background.solidColor = "#000000"
        renderDoc.timeline.zooms = [ZoomBlock(sourceStartMs: 0, sourceEndMs: 4000, scale: 3, mode: .manual, presentation: .loupe, instantAnimation: true)]
        let session = try makeSession(renderDoc, cursor: stationary, size: PixelDimensions(width: 3840, height: 2160), root: root.appendingPathComponent("render.nativescreen"))
        let canvas = CGSize(width: 1280, height: 720)
        let stripes = try stripeImage()
        let exportFrame = compositor.composeFrame(sourceVideoFrame: stripes, sourceTimeMs: 1000, timelineTimeMs: 1000, session: session, outputSize: canvas)
        let exportImage = try raster(exportFrame, compositor: compositor, size: canvas)
        try writePNG(exportImage, to: root.appendingPathComponent("loupe-export.png"))
        let pixels = rgba(exportImage)
        let row = (610..<670).map { Int(pixels[(360 * 1280 + $0) * 4]) }
        let contrast = row.max()! - row.min()!
        try check("loupe retains source-pixel stripe contrast", contrast > 180)
        let previewFrame = compositor.composeFrame(sourceVideoFrame: stripes, sourceTimeMs: 1000, timelineTimeMs: 1000, session: session, outputSize: canvas, isRealtimePreview: true)
        let previewImage = try raster(previewFrame, compositor: compositor, size: canvas)
        try writePNG(previewImage, to: root.appendingPathComponent("loupe-preview.png"))
        try check("paused preview and export have identical lens pixels", rgba(previewImage) == pixels)
        session.mutate { doc in
            doc.timeline.maskTracks = [MaskTrack(name: "Privacy", items: [MaskItem(sourceStartMs: 0, sourceEndMs: 4000, type: .blur, style: .solid, intensity: 1,
                                                                                 keyframes: [MaskKeyframe(sourceMs: 0, rect01: .full)])])]
        }
        let masked = try raster(compositor.composeFrame(sourceVideoFrame: white, sourceTimeMs: 1000, timelineTimeMs: 1000, session: session, outputSize: canvas), compositor: compositor, size: canvas)
        try check("sharp loupe cannot bypass privacy masks", rgba(masked)[(360 * 1280 + 640) * 4] < 40)
        session.mutate { doc in doc.timeline.zooms.removeAll(); doc.timeline.maskTracks.removeAll(); doc.cursor.hidden = false; doc.cursor.smoothMovementEnabled = false
            doc.canvas.cropRect01 = Rect01(x: 0.25, y: 0.2, width: 0.5, height: 0.6)
            doc.cursor.customPointer = CustomCursorImage(imagePath: "assets/pointer.png", hotspot01: .center)
        }
        let red = try raster(CIImage(color: CIColor(red: 1, green: 0, blue: 0)).cropped(to: CGRect(x: 0, y: 0, width: 64, height: 64)), compositor: compositor, size: CGSize(width: 64, height: 64))
        try writePNG(red, to: session.packageURL.appendingPathComponent("assets/pointer.png"))
        let cropFrame = try raster(compositor.composeFrame(sourceVideoFrame: white, sourceTimeMs: 1000, timelineTimeMs: 1000, session: session, outputSize: canvas), compositor: compositor, size: canvas)
        try writePNG(cropFrame, to: root.appendingPathComponent("crop-cursor.png"))
        let cropSize = CGSize(width: 1920, height: 1296)
        let stage = MetalFrameCompositor.resolvedStageLayout(session: session, sourceTimeMs: 1000, canvasRect: CGRect(origin: .zero, size: canvas), screenSourceSize: cropSize, zoomScale: 1)
        let target = MotionGeometry.cropped(Point01(x: 0.7, y: 0.4), by: session.document.canvas.cropRect01)
        let x = Int(stage.screenRect.minX + CGFloat(target.x) * stage.screenRect.width)
        let y = Int(canvas.height - (stage.screenRect.minY + CGFloat(1 - target.y) * stage.screenRect.height))
        let cropPixels = rgba(cropFrame)
        try check("GPU draws crop-relative cursor at expected point", cropPixels[(y * 1280 + x) * 4] > 200 && cropPixels[(y * 1280 + x) * 4 + 1] < 30)
        session.mutate { $0.timeline.zooms = [ZoomBlock(sourceStartMs: 0, sourceEndMs: 4000, scale: 2, mode: .manual, manualCenter01: Point01(x: 0.5, y: 0.4), instantAnimation: true)] }
        let cropCamera = session.trajectorySolver.evaluate(atTimelineMs: 1000).camera.center01.y
        session.mutate { $0.canvas.cropRect01 = .full }
        let fullCamera = session.trajectorySolver.evaluate(atTimelineMs: 1000).camera.center01.y
        try check("crop edit invalidates camera trajectory", abs(cropCamera - fullCamera) > 0.05)
        try checkCroppedExportSize(root: root, compositor: compositor, check: check)
        try checkOriginalExportSize(root: root, compositor: compositor, check: check)
        try checkRecordingShortcuts(check: check)
        session.mutate { doc in
            doc.timeline.zooms.removeAll()
            doc.timeline.slices = [ClipSlice(sourceStartMs: 0, sourceEndMs: 2000),
                                   ClipSlice(sourceStartMs: 0, sourceEndMs: 2000, hideCursor: true)]
        }
        let visibleRepeated = try raster(compositor.composeFrame(sourceVideoFrame: white, sourceTimeMs: 500, timelineTimeMs: 500, session: session, outputSize: canvas), compositor: compositor, size: canvas)
        let hiddenRepeated = try raster(compositor.composeFrame(sourceVideoFrame: white, sourceTimeMs: 500, timelineTimeMs: 2500, session: session, outputSize: canvas), compositor: compositor, size: canvas)
        let repeatedPixel = (288 * 1280 + 896) * 4
        try check("GPU shows cursor in first source occurrence", rgba(visibleRepeated)[repeatedPixel + 1] < 30)
        try check("GPU hides cursor in reused source slice", rgba(hiddenRepeated)[repeatedPixel + 1] > 240)
        try check("slice edit invalidates playback trajectories", session.timeMapper.totalTimelineDurationMs == 4000
                  && !session.trajectorySolver.isSameRun(500, 2500))
        try check("rendering leaves raw telemetry unchanged", session.cursorEvents == stationary)
        // An Arabic caption, to look at: words read from the right.
        let captionTimelineMs = session.timeMapper.totalTimelineDurationMs - 20
        let captionSourceMs = session.timeMapper.sourceTime(forTimelineMs: captionTimelineMs).sourceMs
        session.mutate { doc in
            let track = CaptionTrack(name: "Captions")
            doc.captions.enabled = true
            doc.captions.captionTracks = [track]
            doc.captions.captionBlocks = [CaptionBlock(trackId: track.id, sourceStartMs: max(0, captionSourceMs - 600),
                                                       sourceEndMs: captionSourceMs + 10, customText: arabic)]
        }
        let captionImage = try raster(compositor.composeFrame(sourceVideoFrame: white, sourceTimeMs: captionSourceMs, timelineTimeMs: captionTimelineMs, session: session, outputSize: canvas, includeShortcutOverlay: true), compositor: compositor, size: canvas)
        if let destination = CGImageDestinationCreateWithURL(root.appendingPathComponent("caption-rtl.png") as CFURL, UTType.png.identifier as CFString, 1, nil) {
            CGImageDestinationAddImage(destination, captionImage, nil)
            CGImageDestinationFinalize(destination)
        }
        // Live drawing strokes hold the cursor to the pen (ADR-102), the cases of Windows' LiveDrawingCursorTests.
        var penCursor: [CursorSampleEvent] = []
        var penPoints: [[Double]] = []
        var penT = 0.0
        while penT <= 12000 {
            let progress = min(1, max(0, (penT - 1000) / 600))
            let x = 0.2 + 0.6 * progress
            penCursor.append(CursorSampleEvent(t: penT, x: x, y: 0.5, c: "arrow"))
            if penT >= 1000 && penT <= 1600 { penPoints.append([x, 0.5, penT - 1000]) }
            penT += 16
        }
        let strokeClicks = CursorTelemetry.withDrawingStrokes([], drawings: [
            .stroke(t: 1000, tool: .pen, color: "#FF3B30", points: penPoints, fadeAfterMs: 3000),
        ])
        try check("a live drawing stroke becomes drawStart and drawEnd",
                  strokeClicks.map(\.type) == [CursorTelemetry.drawStart, CursorTelemetry.drawEnd])
        func penLag(_ trajectory: PlaybackTrajectorySolver) -> Double {
            penPoints.map { abs(trajectory.evaluate(atSourceMs: 1000 + $0[2]).cursor.position01.x - $0[0]) }.max() ?? 0
        }
        let freePenLag = penLag(solver(document(), penCursor))
        let heldPenLag = penLag(solver(document(), penCursor, strokeClicks))
        fputs("live drawing pen lag: free \(freePenLag), held \(heldPenLag)\n", stderr)
        try check("without the stroke the cursor trails the pen", freePenLag > 0.02)
        try check("the cursor stays on the line being drawn", heldPenLag < 0.005)
        let shortStroke = CursorTelemetry.withDrawingStrokes([], drawings: [
            .stroke(t: 500, tool: .pen, color: "#FF3B30", points: [[0.3, 0.3, 0], [0.4, 0.4, 300]], fadeAfterMs: nil),
        ])
        try check("drawing does not press the cursor in", SpringTrajectorySolver.buttonPresses(from: shortStroke).isEmpty
                  && !shortStroke.contains { $0.type == "down" })
        let strokeSpans = CursorTelemetry.heldIntervals(shortStroke, endMs: 4000)
        try check("a stroke is a held span", strokeSpans.count == 1 && strokeSpans[0].start == 500 && strokeSpans[0].end == 800)

        // Hover highlights read from the video (ADR-108): a menu item lighting up under the cursor is found on the
        // frame it shows, content scrolling under the cursor and a click's own effect are not.
        let hoverPoints = MotionPointSize(width: 400, height: 300)
        func hoverFrame(_ t: Double, luma: (Int, Int) -> UInt8, cb: (Int, Int) -> UInt8 = { _, _ in 128 }) -> HoverChangeDetector.Frame? {
            var buffer: CVPixelBuffer?
            CVPixelBufferCreate(nil, 800, 600, kCVPixelFormatType_420YpCbCr8BiPlanarVideoRange, nil, &buffer)
            guard let buffer else { return nil }
            CVPixelBufferLockBaseAddress(buffer, [])
            let yRow = CVPixelBufferGetBytesPerRowOfPlane(buffer, 0), cRow = CVPixelBufferGetBytesPerRowOfPlane(buffer, 1)
            let yBase = CVPixelBufferGetBaseAddressOfPlane(buffer, 0)!.assumingMemoryBound(to: UInt8.self)
            let cBase = CVPixelBufferGetBaseAddressOfPlane(buffer, 1)!.assumingMemoryBound(to: UInt8.self)
            for py in 0..<600 { for px in 0..<800 { yBase[py * yRow + px] = luma(px / 2, py / 2) } }
            for cy in 0..<300 { for cx in 0..<400 { cBase[cy * cRow + cx * 2] = cb(cx, cy); cBase[cy * cRow + cx * 2 + 1] = 128 } }
            CVPixelBufferUnlockBaseAddress(buffer, [])
            return HoverChangeDetector.Frame(pixels: buffer, timeMs: t, pointSize: hoverPoints)
        }
        let sweep = stride(from: 0.0, through: 1200, by: 8).map { CursorSampleEvent(t: $0, x: (100 + 0.2 * $0) / 400, y: 0.5) }
        func band(_ t: Double) -> (Int, Int) -> UInt8 {
            { x, y in t >= 400 && x >= 170 && x <= 330 && y >= 138 && y <= 162 ? 120 : 60 }
        }
        func detect(clicks: [ClickEvent], luma: @escaping (Double) -> (Int, Int) -> UInt8) -> [Double] {
            var detector = HoverChangeDetector.Detector(
                path: .init(cursor: sweep, clicks: clicks, pointSize: hoverPoints), settings: .standard)
            var found: [Double] = []
            for i in 0...60 {
                let t = Double(i) * 1000 / 60
                if let frame = hoverFrame(t, luma: luma(t)), let change = detector.add(frame) { found.append(change) }
            }
            return found
        }
        let highlight = detect(clicks: [], luma: band)
        // Frames until the reference catches up (120 ms) still show the change, so it is found again 50 ms apart.
        try check("a highlight under the cursor is found on the frame it shows",
                  (400...417).contains(highlight.first ?? 0) && highlight.allSatisfy { $0 <= 400 + 120 })
        try check("a highlight from a click is not a hover", detect(clicks: [ClickEvent(t: 450, type: "down", x: 0.45, y: 0.5)], luma: band).isEmpty)
        let scrolling: (Double) -> (Int, Int) -> UInt8 = { t in { _, y in ((y + Int(t * 0.12)) / 6) % 2 == 0 ? 40 : 160 } }
        let wheel = stride(from: 0.0, through: 1000, by: 16).map { ClickEvent(t: $0, type: "scroll", x: 0.5, y: 0.5) }
        try check("content scrolling under the cursor is not a hover", detect(clicks: wheel, luma: scrolling).isEmpty)
        // Sweeping down a menu: the highlight steps one 22 pt row at a time. Each step is a change, though the old
        // row is just above the cursor and a one-row shift of the picture would line the highlight up.
        let menuSweep = stride(from: 0.0, through: 1200, by: 8).map { CursorSampleEvent(t: $0, x: 0.5, y: (60 + 0.25 * max(0, min($0 - 300, 900))) / 300) }
        func menuRow(_ t: Double) -> Int { Int((60 + 0.25 * max(0, min(t - 300, 900)) - 50) / 22) }
        var menuDetector = HoverChangeDetector.Detector(
            path: .init(cursor: menuSweep, clicks: [], pointSize: hoverPoints), settings: .standard)
        var menuFound: [Double] = []
        var rowEntries: [Double] = []
        for i in 0...90 {
            let t = Double(i) * 1000 / 60
            if i > 0 && menuRow(t) != menuRow(Double(i - 1) * 1000 / 60) { rowEntries.append(t) }
            let lit = menuRow(t)
            let frame = hoverFrame(t, luma: { x, y in
                let row = (y - 50) / 22
                let text = x > 150 && x < 150 + 20 + row * 9 && (y - 50) % 22 > 7 && (y - 50) % 22 < 15 && x % 3 == 0
                return y >= 50 && row == lit && x > 100 && x < 300 ? (text ? 230 : 120) : (text ? 200 : 60)
            })
            if let frame, let change = menuDetector.add(frame) { menuFound.append(change) }
        }
        let caught = rowEntries.filter { entry in menuFound.contains { $0 >= entry && $0 <= entry + 17 } }
        fputs("menu sweep: \(caught.count) of \(rowEntries.count) row changes found\n", stderr)
        try check("every row a menu sweep lights is found", rowEntries.count >= 8 && caught.count == rowEntries.count)
        let probe = HoverChangeDetector.Detector(path: .init(cursor: sweep, clicks: [], pointSize: hoverPoints), settings: .standard)
        if let a = hoverFrame(0, luma: scrolling(0)), let b = hoverFrame(120, luma: scrolling(120)),
           let c = hoverFrame(300, luma: band(300)), let d = hoverFrame(420, luma: band(420)) {
            try check("scrolling explains a shifted picture", probe.isExplainedByScrolling(from: a, to: b, 200, 150))
            try check("scrolling does not explain a highlight", !probe.isExplainedByScrolling(from: c, to: d, 184, 150))
        } else {
            try check("hover test frames are made", false)
        }
        var hoverDoc = document()
        hoverDoc.cursor.removeShakeThresholdPx = 0
        hoverDoc.cursor.keepInSyncWithHovers = true
        func hoverError(_ hovers: [Double]) -> Double {
            let trajectory = PlaybackTrajectorySolver(durationMs: 12000, cursorEvents: sweep, clickEvents: [],
                                                      hoverChangeTimesMs: hovers, document: hoverDoc, pointSize: hoverPoints)
            return hoverPoints.distance(trajectory.evaluate(atTimelineMs: highlight.first ?? 400).cursor.position01,
                                        Point01(x: 180 / 400.0, y: 0.5))
        }
        let syncedHover = hoverError(highlight), unsyncedHover = hoverError([])
        fputs("hover tip error: synced \(syncedHover) pt, unsynced \(unsyncedHover) pt\n", stderr)
        try check("the tip is on the highlight when it shows",
                  syncedHover <= CursorPathPlanner.Tolerance.hover * CursorPathPlanner.Settings.standard.acceptedErrorRatio + 0.5
                  && unsyncedHover > CursorPathPlanner.Tolerance.hover)

        let report: [String: Any] = ["passed": passed.count, "checks": passed, "worstDragErrorPt": worstDragError,
                                   "lensStripeContrast255": contrast, "prewarmCenterError01": prewarmError]
        let data = try JSONSerialization.data(withJSONObject: report, options: [.prettyPrinted, .sortedKeys])
        try data.write(to: root.appendingPathComponent("report.json"))
        fputs("motion checks: \(passed.count) passed, drag error \(worstDragError) pt, lens contrast \(contrast)/255\n", stderr)
    }

    private static func makeSession(_ document: ProjectDocument, cursor: [CursorSampleEvent], size: PixelDimensions, root: URL) throws -> ProjectSession {
        let fm = FileManager.default
        try fm.createDirectory(at: root.appendingPathComponent("recording/telemetry"), withIntermediateDirectories: true)
        try fm.createDirectory(at: root.appendingPathComponent("assets"), withIntermediateDirectories: true)
        let encoder = JSONEncoder()
        try encoder.encode(document).write(to: root.appendingPathComponent("project.json"))
        let metadata = RecordingMetadata(createdAt: "2026-01-01T00:00:00Z", durationMs: 12000,
            captureTarget: CaptureTargetMetadata(mode: .display, displayId: 1,
                logicalBounds: LogicalBounds(x: 0, y: 0, width: Double(size.width), height: Double(size.height)), pixelSize: size),
            tracks: RecordingTracksMetadata())
        try encoder.encode(metadata).write(to: root.appendingPathComponent("recording/metadata.json"))
        var telemetry = Data()
        for event in cursor { telemetry.append(try encoder.encode(event)); telemetry.append(10) }
        try telemetry.write(to: root.appendingPathComponent("recording/telemetry/cursor.jsonl"))
        try Data().write(to: root.appendingPathComponent("recording/telemetry/clicks.jsonl"))
        try Data().write(to: root.appendingPathComponent("recording/telemetry/keys.jsonl"))
        return try ProjectSession.load(from: root)
    }

    /// The recording keys are held only during a recording and never become a keycap (ADR-133).
    private static func checkRecordingShortcuts(check: (String, @autoclosure () -> Bool) throws -> Void) throws {
        let shortcuts = RecordingShortcuts.shared
        func press(_ letter: String, _ flags: NSEvent.ModifierFlags) -> NSEvent? {
            guard let code = RecordingShortcuts.keyCode(for: letter) else { return nil }
            return NSEvent.keyEvent(
                with: .keyDown, location: .zero, modifierFlags: flags, timestamp: 0, windowNumber: 0, context: nil,
                characters: letter, charactersIgnoringModifiers: letter, isARepeat: false, keyCode: code
            )
        }
        guard let finish = press("f", [.control, .shift]), let pause = press("p", [.control, .shift, .capsLock]),
              let other = press("k", [.control, .shift]), let withCommand = press("f", [.control, .shift, .command]) else {
            return try check("recording keys exist in the keyboard layout", false)
        }
        try check("recording keys are free without a recording", !shortcuts.owns(finish))
        for _ in 0..<2 { // The second round fails when the first did not release them.
            shortcuts.register { _ in }
            defer { shortcuts.unregister() }
            try check("recording keys get no keycap", shortcuts.owns(finish) && shortcuts.owns(pause))
            try check("other shortcuts keep their keycap", !shortcuts.owns(other) && !shortcuts.owns(withCommand))
            try check("a recording tooltip names its keys", shortcuts.tooltip("Finish recording", .finish).hasSuffix("(⌃ ⇧ F)"))
        }
        try check("recording keys are released with the recording", !shortcuts.owns(finish))
    }

    /// A cropped recording exports at its own size when that is close to the chosen one, with its pixels unchanged (ADR-132),
    /// and the timeline's zooms and shortcuts can be removed at once.
    private static func checkCroppedExportSize(root: URL, compositor: MetalFrameCompositor,
                                               check: (String, @autoclosure () -> Bool) throws -> Void) throws {
        let slop = Rect01(x: 0, y: 0, width: 1, height: 1040.4 / 1080).snappedToPixels(width: 1920, height: 1080)
        try check("a crop snaps to whole even pixels", abs(slop.height * 1080 - 1040) < 0.0001 && slop.width == 1 && slop.x.sign == .plus)
        let inner = Rect01(x: 10.4 / 1920, y: 20.6 / 1080, width: 1801.2 / 1920, height: 901.9 / 1080).snappedToPixels(width: 1920, height: 1080)
        try check("a snapped crop stays inside what was picked",
                  abs(inner.x * 1920 - 11) < 0.0001 && abs(inner.width * 1920 - 1800) < 0.0001
                  && abs(inner.y * 1080 - 21) < 0.0001 && abs(inner.height * 1080 - 900) < 0.0001)
        let again = inner.snappedToPixels(width: 1920, height: 1080)
        try check("snapping twice changes nothing", abs(again.x - inner.x) < 1e-9 && abs(again.y - inner.y) < 1e-9
                  && abs(again.width - inner.width) < 1e-9 && abs(again.height - inner.height) < 1e-9)

        var document = ProjectDocument(name: "Crop size")
        document.canvas.aspectRatioMode = .auto
        document.canvas.paddingRatio = 0
        document.canvas.cropRect01 = Rect01(x: 0, y: 7.5 / 1080, width: 1, height: 1040.7 / 1080)
        document.frameStyle.borderRadius = 0
        document.frameStyle.shadow.enabled = false
        document.frameStyle.inset.enabled = false
        document.cursor.hidden = true
        document.timeline.slices = [ClipSlice(sourceStartMs: 0, sourceEndMs: 4000)]
        document.timeline.zooms = [ZoomBlock(sourceStartMs: 2000, sourceEndMs: 3000, scale: 2)]
        let session = try makeSession(document, cursor: [], size: PixelDimensions(width: 1920, height: 1080), root: root.appendingPathComponent("crop-size"))
        func size(_ height: Int) -> [Int] {
            var config = HardwareVideoExporter.ExportConfiguration()
            config.resolutionHeight = height
            let result = config.outputPixelSize(for: session)
            return [result.width, result.height]
        }
        try check("a crop close to 1080p keeps its own size", size(1080) == [1920, 1040])
        try check("other resolutions are unchanged", size(2160)[1] == 2160 && size(720)[1] == 720)

        // One-pixel stripes in both directions: any resampling turns them gray.
        let width = 1920, height = 1080
        var bytes = [UInt8](repeating: 255, count: width * height * 4)
        for y in 0..<height {
            for x in 0..<width where (x + y) % 2 == 0 {
                let index = (y * width + x) * 4
                bytes[index] = 0; bytes[index + 1] = 0; bytes[index + 2] = 0
            }
        }
        let pattern = CIImage(bitmapData: Data(bytes), bytesPerRow: width * 4, size: CGSize(width: width, height: height),
                              format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB))
        func grayPixels(_ size: CGSize) throws -> Int {
            let frame = try raster(compositor.composeFrame(sourceVideoFrame: pattern, sourceTimeMs: 100, timelineTimeMs: 100,
                                                           session: session, outputSize: size), compositor: compositor, size: size)
            let pixels = rgba(frame)
            return stride(from: 0, to: pixels.count, by: 4).reduce(0) { $0 + (pixels[$1] > 8 && pixels[$1] < 247 ? 1 : 0) }
        }
        let own = try grayPixels(CGSize(width: 1920, height: 1040)), enlarged = try grayPixels(CGSize(width: 1994, height: 1080))
        fputs("cropped export: \(own) gray pixels at its own size, \(enlarged) when enlarged to 1080p\n", stderr)
        try check("a cropped export at its own size keeps every pixel", own == 0 && enlarged > 100_000)

        session.mutate { $0.canvas.cropRect01 = Rect01(x: 0, y: 0, width: 1, height: 900.0 / 1080) }
        try check("a much smaller crop still fills the chosen resolution", size(1080)[1] == 1080)
        session.mutate { $0.canvas.cropRect01 = Rect01(x: 0, y: 0, width: 1, height: 1040.4 / 1080); $0.canvas.paddingRatio = 0.1 }
        try check("padding keeps the chosen resolution", size(1080)[1] == 1080)
        session.mutate { $0.canvas.paddingRatio = 0; $0.canvas.aspectRatioMode = .preset }
        try check("a fixed aspect ratio keeps the chosen resolution", size(1080) == [1920, 1080])

        let zoomId = session.document.timeline.zooms[0].id
        session.selectZoom(zoomId)
        session.deleteAllZooms()
        try check("remove all zooms clears the track and the selection", session.document.timeline.zooms.isEmpty && session.selectedZoomId == nil)

        // Recorded shortcuts are found again on every load, so they must stay deleted after one.
        let keys = [KeyStrokeEvent(t: 600, kind: "shortcut", modifiers: ["Cmd"], key: "K"),
                    KeyStrokeEvent(t: 3200, kind: "shortcut", modifiers: ["Cmd"], key: "S")]
        func withShortcuts(_ document: ProjectDocument) -> ProjectSession {
            ProjectSession(packageURL: session.packageURL, document: document, metadata: session.metadata, keyEvents: keys)
        }
        let typed = withShortcuts(session.document)
        let found = typed.detectedShortcutClusters.count
        typed.deleteAllShortcuts()
        try check("remove all shortcuts clears the timeline", found == 2 && typed.detectedShortcutClusters.isEmpty
                  && typed.document.captions.shortcutTracks.isEmpty)
        try check("removed shortcuts stay removed after a reload", withShortcuts(typed.document).detectedShortcutClusters.isEmpty)
        typed.undo()
        try check("one undo brings all shortcuts back", typed.detectedShortcutClusters.count == 2)
    }

    /// Original keeps every recorded pixel, whatever is around the recording, and the size in the panel is the size of the file (ADR-134).
    private static func checkOriginalExportSize(root: URL, compositor: MetalFrameCompositor,
                                                check: (String, @autoclosure () -> Bool) throws -> Void) throws {
        var document = ProjectDocument(name: "Original size")
        document.background.type = .solid
        document.background.solidColor = "#000000"
        document.frameStyle.borderRadius = 0
        document.frameStyle.shadow.enabled = false
        document.frameStyle.inset.enabled = false
        document.cursor.hidden = true
        document.timeline.slices = [ClipSlice(sourceStartMs: 0, sourceEndMs: 4000)]
        let small = PixelDimensions(width: 1920, height: 1080), large = PixelDimensions(width: 3840, height: 2160)
        let loaded = try makeSession(document, cursor: [], size: small, root: root.appendingPathComponent("original-size"))

        func session(_ size: PixelDimensions, camera: Bool = false, cameraOnly: Bool = false, _ edit: (inout ProjectDocument) -> Void) -> ProjectSession {
            var edited = document
            edit(&edited)
            var metadata = loaded.metadata
            metadata.captureTarget.pixelSize = size
            if camera { metadata.tracks.webcamVideo = "webcam.mov" }
            if cameraOnly { metadata.captureTarget.mode = .camera }
            return ProjectSession(packageURL: loaded.packageURL, document: edited, metadata: metadata)
        }
        func details(_ session: ProjectSession, _ edit: (inout HardwareVideoExporter.ExportConfiguration) -> Void = { _ in })
            -> HardwareVideoExporter.ExportSizeDetails {
            var config = HardwareVideoExporter.ExportConfiguration()
            config.resolutionHeight = HardwareVideoExporter.ExportConfiguration.originalSize
            edit(&config)
            config.normalizeForConstraints()
            return config.sizeDetails(for: session)
        }
        func checkerboard(_ size: PixelDimensions) -> CIImage {
            var bytes = [UInt8](repeating: 255, count: size.width * size.height * 4)
            for y in 0..<size.height {
                for x in stride(from: y % 2, to: size.width, by: 2) {
                    let index = (y * size.width + x) * 4
                    bytes[index] = 0; bytes[index + 1] = 0; bytes[index + 2] = 0
                }
            }
            return CIImage(bitmapData: Data(bytes), bytesPerRow: size.width * 4, size: CGSize(width: size.width, height: size.height),
                           format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB))
        }
        let pattern = checkerboard(small)
        /// Gray pixels inside the recording: any resampling of the checkerboard makes some. Half of the others must be white.
        func isCopied(_ session: ProjectSession) throws -> Bool {
            let info = details(session)
            let size = CGSize(width: info.output.width, height: info.output.height)
            let pixels = rgba(try raster(compositor.composeFrame(sourceVideoFrame: pattern, sourceTimeMs: 100, timelineTimeMs: 100,
                                                                 session: session, outputSize: size), compositor: compositor, size: size))
            var gray = 0, white = 0
            for y in Int(size.height - info.screenRect.maxY)..<Int(size.height - info.screenRect.minY) {
                for x in Int(info.screenRect.minX)..<Int(info.screenRect.maxX) {
                    let value = pixels[(y * info.output.width + x) * 4]
                    if value > 247 { white += 1 } else if value > 8 { gray += 1 }
                }
            }
            return gray == 0 && white * 2 == info.picture.width * info.picture.height
        }
        func rows(_ from: Double, _ count: Double) -> Rect01 { Rect01(x: 0, y: from / 1080, width: 1, height: count / 1080) }

        typealias Case = (name: String, camera: Bool, size: [Int]?, edit: (inout ProjectDocument) -> Void)
        let cases: [Case] = [
            ("full screen", false, [1920, 1080], { $0.canvas.aspectRatioMode = .auto; $0.canvas.paddingRatio = 0 }),
            ("a crop of 960 rows", false, [1920, 960], { $0.canvas.aspectRatioMode = .auto; $0.canvas.paddingRatio = 0; $0.canvas.cropRect01 = rows(60, 960) }),
            ("a small crop", false, [600, 400], {
                $0.canvas.aspectRatioMode = .auto; $0.canvas.paddingRatio = 0
                $0.canvas.cropRect01 = Rect01(x: 100.0 / 1920, y: 100.0 / 1080, width: 600.0 / 1920, height: 400.0 / 1080)
            }),
            ("10 % padding, 16:9", false, [2304, 1296], { $0.canvas.paddingRatio = 0.1 }),
            ("a crop with 10 % padding", false, [2112, 1152], { $0.canvas.aspectRatioMode = .auto; $0.canvas.paddingRatio = 0.1; $0.canvas.cropRect01 = rows(60, 960) }),
            ("a crop in 16:9", false, [1920, 1080], { $0.canvas.paddingRatio = 0; $0.canvas.cropRect01 = rows(0, 960) }),
            ("7 % padding in 9:16", false, nil, { $0.canvas.aspectRatioPreset = .vertical9x16; $0.canvas.paddingRatio = 0.07 }),
            ("7 % padding in 4:3", false, nil, { $0.canvas.aspectRatioPreset = .classic4x3; $0.canvas.paddingRatio = 0.07 }),
            ("split screen", true, nil, { $0.camera.enabled = true; $0.camera.layoutMode = .splitScreen; $0.canvas.paddingRatio = 0.07 })
        ]
        for item in cases {
            let project = session(small, camera: item.camera, item.edit)
            let info = details(project)
            fputs("original size, \(item.name): \(info.output.width)x\(info.output.height)\n", stderr)
            if let size = item.size {
                try check("original size: \(item.name)", [info.output.width, info.output.height] == size && info.rule == .chosen)
            }
            let copied = try isCopied(project)
            try check("original size keeps every pixel: \(item.name)", info.keepsPixels && copied)
        }
        let framed = details(session(small) { $0.frameStyle.deviceMockup.enabled = true; $0.canvas.paddingRatio = 0 })
        try check("original size leaves room for a device frame", framed.keepsPixels && framed.output.height > 1080)

        // A camera-only picture that fills the canvas has no padding around it.
        for framing in [CameraOnlyFraming.fullFrame, .cutout] {
            let filling = session(small, cameraOnly: true) { $0.camera.cameraOnlyFraming = framing; $0.canvas.paddingRatio = 0.1 }
            let info = details(filling)
            try check("original size of a camera that fills the canvas (\(framing.rawValue))", info.output == small && info.keepsPixels)
            if framing == .fullFrame {
                let copied = try isCopied(filling)
                try check("original size keeps every pixel of a camera that fills the canvas", copied)
            }
        }
        let vertical = details(session(small, cameraOnly: true) {
            $0.camera.cameraOnlyFraming = .fullFrame; $0.canvas.aspectRatioPreset = .vertical9x16; $0.canvas.paddingRatio = 0.1
        })
        try check("original size of a camera that fills a vertical video", vertical.output == PixelDimensions(width: 608, height: 1080) && vertical.keepsPixels)
        let framedCamera = details(session(small, cameraOnly: true) { $0.camera.cameraOnlyFraming = .framed; $0.canvas.paddingRatio = 0.1 })
        try check("original size of a framed camera has padding", framedCamera.output == PixelDimensions(width: 2304, height: 1296))

        // Level 5.2 allows 36864 started blocks of 16x16. By pixels alone this was 3754x2512, 36895 blocks.
        let macBook = details(session(PixelDimensions(width: 3456, height: 2170)) { $0.canvas.aspectRatioMode = .auto; $0.canvas.paddingRatio = 0.1 })
        try check("H.264 is limited by blocks", macBook.output == PixelDimensions(width: 3744, height: 2506)
            && macBook.rule == .limited(from: PixelDimensions(width: 3890, height: 2604)))

        let padded = session(large) { $0.canvas.paddingRatio = 0.1 }
        let full = PixelDimensions(width: 4608, height: 2592)
        let h264 = details(padded), hevc = details(padded) { $0.mp4Codec = .h265 }, gif = details(padded) { $0.format = .gif }
        try check("original size stays inside H.264", h264.rule == .limited(from: full) && h264.output == PixelDimensions(width: 4096, height: 2304))
        try check("HEVC keeps the full original size", hevc.rule == .chosen && hevc.output == full)
        try check("an original size GIF stays inside 1080p", gif.rule == .limited(from: full) && gif.output == PixelDimensions(width: 1920, height: 1080))
        try check("an ultrawide recording is not reduced", details(session(PixelDimensions(width: 5120, height: 1440)) {
            $0.canvas.aspectRatioMode = .auto; $0.canvas.paddingRatio = 0
        }).output == PixelDimensions(width: 5120, height: 1440))

        let close = session(small) { $0.canvas.aspectRatioMode = .auto; $0.canvas.paddingRatio = 0; $0.canvas.cropRect01 = rows(0, 1040) }
        try check("the panel names the size a close crop would have had",
                  details(close) { $0.resolutionHeight = 1080 }.rule == .keptOwnSize(insteadOf: PixelDimensions(width: 1994, height: 1080)))
        var web = HardwareVideoExporter.ExportConfiguration()
        web.resolutionHeight = HardwareVideoExporter.ExportConfiguration.originalSize
        web.compression = .web
        web.normalizeForConstraints()
        let stored = try JSONDecoder().decode(HardwareVideoExporter.ExportConfiguration.self, from: JSONEncoder().encode(web))
        try check("original size is kept with every compression and in the settings", web.isOriginalSize && stored == web)
    }

    private static func stripeImage() throws -> CIImage {
        let width = 3840, height = 2160
        var bytes = [UInt8](repeating: 255, count: width * height * 4)
        for y in 0..<height {
            for x in stride(from: 0, to: width, by: 2) {
                let index = (y * width + x) * 4
                bytes[index] = 0; bytes[index + 1] = 0; bytes[index + 2] = 0
            }
        }
        return CIImage(bitmapData: Data(bytes), bytesPerRow: width * 4, size: CGSize(width: width, height: height), format: .RGBA8, colorSpace: CGColorSpace(name: CGColorSpace.sRGB))
    }

    private static func raster(_ image: CIImage, compositor: MetalFrameCompositor, size: CGSize) throws -> CGImage {
        guard let result = compositor.ciContext.createCGImage(image, from: CGRect(origin: .zero, size: size)) else { throw failure("GPU rasterization") }
        return result
    }

    private static func rgba(_ image: CGImage) -> [UInt8] {
        var bytes = [UInt8](repeating: 0, count: image.width * image.height * 4)
        bytes.withUnsafeMutableBytes { storage in
            let context = CGContext(data: storage.baseAddress, width: image.width, height: image.height, bitsPerComponent: 8,
                bytesPerRow: image.width * 4, space: CGColorSpace(name: CGColorSpace.sRGB)!, bitmapInfo: CGImageAlphaInfo.premultipliedLast.rawValue)!
            context.draw(image, in: CGRect(x: 0, y: 0, width: image.width, height: image.height))
        }
        return bytes
    }

    private static func writePNG(_ image: CGImage, to url: URL) throws {
        guard let dest = CGImageDestinationCreateWithURL(url as CFURL, UTType.png.identifier as CFString, 1, nil) else { throw failure("PNG destination") }
        CGImageDestinationAddImage(dest, image, nil)
        guard CGImageDestinationFinalize(dest) else { throw failure("PNG output") }
    }

    private static func failure(_ name: String) -> NSError { NSError(domain: "NativeScreen.MotionChecks", code: 1, userInfo: [NSLocalizedDescriptionKey: name]) }
}
