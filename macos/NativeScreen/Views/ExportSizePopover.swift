import SwiftUI

/// The info button behind the video size in the export panel. Its popover explains how the size comes about (ADR-134).
struct ExportSizeInfoButton: View {
    let session: ProjectSession
    let config: HardwareVideoExporter.ExportConfiguration
    let onUseHEVC: () -> Void
    @State private var isShowingPopover = false

    var body: some View {
        InstantTooltipButton(
            tooltip: "How this size is calculated",
            edge: .top,
            isActive: isShowingPopover,
            size: 22,
            cornerRadius: 6,
            action: { isShowingPopover.toggle() }
        ) {
            Image(systemName: "info.circle")
                .font(.system(size: 12.5, weight: .regular))
                .foregroundStyle(.ink.opacity(isShowingPopover ? 0.95 : 0.55))
        }
        .popover(isPresented: $isShowingPopover, arrowEdge: .bottom) {
            ExportSizePopoverView(session: session, config: config, onUseHEVC: onUseHEVC)
        }
    }
}

private struct ExportSizePopoverView: View {
    let session: ProjectSession
    let config: HardwareVideoExporter.ExportConfiguration
    let onUseHEVC: () -> Void

    /// The row under the pointer. Each one has its own picture, no two look the same.
    private enum Part { case recording, crop, aspectRatio, padding, sides, topAndBottom, fullSize, resize, video }
    @State private var hovered: Part?
    @Environment(\.accessibilityReduceMotion) private var reduceMotion

    private let accent = Color(red: 0.44, green: 0.34, blue: 0.98)

    var body: some View {
        let details = config.sizeDetails(for: session)
        VStack(alignment: .leading, spacing: 14) {
            Text("How this size is calculated")
                .font(.system(size: 14, weight: .semibold))
                .foregroundStyle(.ink.opacity(0.96))

            diagram(details, part: hovered)

            // A sum from top to bottom: the recording, what is added around it, the resize, the video.
            VStack(spacing: 0) {
                row("Your recording", pixels(details.recording), part: .recording)
                if details.picture != details.recording {
                    row("After crop", pixels(details.picture), part: .crop)
                }
                row("Aspect ratio", aspectRatioLabel, part: .aspectRatio)
                row("Padding", paddingLabel(details), part: .padding)
                if hasEvenSpace {
                    if spaceBeside(details) > 0 {
                        row("Left and right", twice(spaceBeside(details)), part: .sides, isNested: true)
                    }
                    if spaceAbove(details) > 0 {
                        row("Top and bottom", twice(spaceAbove(details)), part: .topAndBottom, isNested: true)
                    }
                }
                if !details.keepsPixels {
                    row("Full size", pixels(details.fullSize), part: .fullSize)
                    row(details.scale < 1 ? "Reduced to" : "Enlarged to", percent(details.scale), part: .resize)
                }
                Rectangle()
                    .fill(Color.ink.opacity(0.09))
                    .frame(height: 1)
                    .padding(.horizontal, 8)
                    .padding(.vertical, 5)
                row("Final video", pixels(details.output), part: .video, isStrong: true)
            }
            .padding(.horizontal, -8)

            VStack(alignment: .leading, spacing: 8) {
                ForEach(explanation(details), id: \.self) { text in
                    explanationText(text)
                }
                if isLimitedByH264(details) {
                    // Side by side: a taller popover has no room below the button and would cover the panel.
                    HStack(spacing: 12) {
                        explanationText(String(localized: "HEVC allows a larger video, but not every player can open it."))
                            .frame(maxWidth: .infinity, alignment: .leading)
                        UseHEVCButton(accent: accent, action: onUseHEVC)
                    }
                }
            }
        }
        .padding(16)
        .frame(width: 364)
        // The popover's own material shows the dimmed editor behind it, which turns gray in the light appearance.
        // The fill reaches past the content so the arrow gets the same color.
        .background(Color.surface(red: 0.11, green: 0.11, blue: 0.13).padding(-40))
    }

    // MARK: - Picture of the video

    /// The video as a frame with the recording in it, in the real proportions. The size before the resize and the final
    /// one share a scale, so the resize is visible.
    private func diagram(_ details: HardwareVideoExporter.ExportSizeDetails, part: Part?) -> some View {
        let box = CGSize(width: 332, height: 100)
        let full = CGSize(width: details.fullSize.width, height: details.fullSize.height)
        let output = CGSize(width: details.output.width, height: details.output.height)
        let unit = min(box.width / max(full.width, output.width), box.height / max(full.height, output.height))
        let fullFrame = CGSize(width: full.width * unit, height: full.height * unit)
        let outputFrame = CGSize(width: output.width * unit, height: output.height * unit)

        // Before the crop there is only the recording.
        let isUncropped = part == .recording && details.picture != details.recording
        let frame: CGSize
        if isUncropped {
            let recording = CGSize(width: details.recording.width, height: details.recording.height)
            let fit = min(box.width / recording.width, box.height / recording.height)
            frame = CGSize(width: recording.width * fit, height: recording.height * fit)
        } else {
            switch part {
            case .resize, .video: frame = outputFrame
            case .fullSize: frame = fullFrame
            default: frame = details.scale < 1 ? fullFrame : outputFrame
            }
        }
        // The layout counts from the bottom.
        let screen = details.screenRect
        let unclipped = isUncropped ? CGRect(origin: .zero, size: frame) : CGRect(
            x: screen.minX / output.width * frame.width,
            y: (output.height - screen.maxY) / output.height * frame.height,
            width: screen.width / output.width * frame.width,
            height: screen.height / output.height * frame.height
        )
        // A camera picture that fills the canvas can be larger than the video.
        let inner = unclipped.intersection(CGRect(origin: .zero, size: frame))

        let isRecordingLit = part == .recording || part == .crop || part == .fullSize
        let isSpaceLit = part == .padding || part == .fullSize
        // The final video is one piece, the ratio is only an outline.
        let showsRecording = part != .video && part != .aspectRatio
        let labelArea = showsRecording && part != .fullSize ? inner : CGRect(origin: .zero, size: frame)
        let labelCenter = CGSize(width: labelArea.midX - frame.width / 2, height: labelArea.midY - frame.height / 2)
        let takenWidth = part == .resize ? max(frame.width, fullFrame.width) : frame.width
        let widthBeside = (box.width - takenWidth) / 2 - 12

        return ZStack {
            ZStack(alignment: .topLeading) {
                Rectangle()
                    .fill(accent.opacity(part == .aspectRatio ? 0.06 : part == .video ? 0.85 : isSpaceLit ? 0.70 : 0.20))
                Path { path in
                    if part == .sides {
                        path.addRect(CGRect(x: 0, y: 0, width: inner.minX, height: frame.height))
                        path.addRect(CGRect(x: inner.maxX, y: 0, width: frame.width - inner.maxX, height: frame.height))
                    } else if part == .topAndBottom {
                        path.addRect(CGRect(x: 0, y: 0, width: frame.width, height: inner.minY))
                        path.addRect(CGRect(x: 0, y: inner.maxY, width: frame.width, height: frame.height - inner.maxY))
                    }
                }
                .fill(accent.opacity(0.70))
                RoundedRectangle(cornerRadius: 3, style: .continuous)
                    .fill(Color.surface(red: 0.27, green: 0.26, blue: 0.36))
                    .overlay {
                        RoundedRectangle(cornerRadius: 3, style: .continuous)
                            .fill(accent.opacity(isRecordingLit ? 0.70 : 0))
                    }
                    .frame(width: inner.width, height: inner.height)
                    .offset(x: inner.minX, y: inner.minY)
                    .opacity(showsRecording ? 1 : 0)
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .strokeBorder(accent.opacity(part == .aspectRatio ? 1 : 0.80), lineWidth: part == .aspectRatio ? 2 : 1)
            }
            .frame(width: frame.width, height: frame.height)
            .clipShape(RoundedRectangle(cornerRadius: 5, style: .continuous))

            if part == .resize {
                RoundedRectangle(cornerRadius: 5, style: .continuous)
                    .strokeBorder(Color.ink.opacity(0.60), style: StrokeStyle(lineWidth: 1, dash: [4, 3]))
                    .frame(width: fullFrame.width, height: fullFrame.height)
            }

            // Measures the real text, so it holds for every language: inside, inside with the title on two lines,
            // else on the right.
            ViewThatFits(in: [.horizontal, .vertical]) {
                ForEach([false, true], id: \.self) { breaksTitle in
                    diagramLabel(details, part: part, alignment: .center, breaksTitle: breaksTitle)
                        .multilineTextAlignment(.center)
                        .foregroundStyle(isRecordingLit || part == .video ? Color.white : Color.ink.opacity(0.90))
                }
                Color.clear
                    .frame(width: 1, height: 1)
                    .overlay {
                        // A narrow recording in a wide video has no room on the right either.
                        let isBeside = widthBeside >= 60
                        diagramLabel(details, part: part, alignment: isBeside ? .leading : .center)
                            .minimumScaleFactor(0.7)
                            .multilineTextAlignment(isBeside ? .leading : .center)
                            .foregroundStyle(Color.ink.opacity(0.90))
                            .frame(width: isBeside ? widthBeside : max(1, frame.width - 8), height: box.height,
                                   alignment: isBeside ? .leading : .center)
                            .offset(x: (isBeside ? (box.width + takenWidth) / 4 + 6 : 0) - labelCenter.width,
                                    y: -labelCenter.height)
                    }
            }
            .frame(width: max(1, labelArea.width - 12), height: max(1, labelArea.height - 4))
            .offset(labelCenter)
            .animation(nil, value: hovered)
        }
        .frame(width: box.width, height: box.height)
        // The video itself is never mirrored, also not in a right-to-left language.
        .environment(\.layoutDirection, .leftToRight)
        .animation(reduceMotion ? nil : .easeOut(duration: 0.18), value: hovered)
        .accessibilityHidden(true)
    }

    /// Repeats the value of the row, so the picture says what it shows.
    private func diagramLabel(_ details: HardwareVideoExporter.ExportSizeDetails, part: Part?, alignment: HorizontalAlignment,
                              breaksTitle: Bool = false) -> some View {
        let title: String?
        let value: String?
        switch part {
        case .recording: (title, value) = ("Your recording", pixels(details.recording))
        case .crop: (title, value) = ("After crop", pixels(details.picture))
        case .aspectRatio: (title, value) = (nil, aspectRatioLabel)
        case .fullSize: (title, value) = ("Full size", pixels(details.fullSize))
        case .resize: (title, value) = (nil, percent(details.scale))
        case .video: (title, value) = ("Final video", pixels(details.output))
        case .padding, .sides, .topAndBottom: (title, value) = ("Your recording", nil)
        case nil: (title, value) = ("Your recording", details.keepsPixels ? nil : percent(details.scale))
        }
        return VStack(alignment: alignment, spacing: 2) {
            if let title {
                Text(verbatim: breaksTitle ? title.localizedUI.brokenInTwo : title.localizedUI).lineLimit(2)
            }
            if let value { Text(verbatim: value).monospacedDigit().lineLimit(1) }
        }
        .font(.system(size: 12.5, weight: .medium))
    }

    private func row(_ title: String, _ value: String, part: Part, isStrong: Bool = false, isNested: Bool = false) -> some View {
        SizeRow(title: title.localizedUI, value: value, isStrong: isStrong, isNested: isNested) { isHovering in
            // The pointer enters the next row before it leaves this one.
            if isHovering { hovered = part } else if hovered == part { hovered = nil }
        }
    }

    // MARK: - Texts

    private func explanationText(_ text: String) -> some View {
        Text(verbatim: text)
            .font(.system(size: 12.5, weight: .regular))
            .foregroundStyle(.ink.opacity(0.62))
            .lineSpacing(2)
            .fixedSize(horizontal: false, vertical: true)
    }

    private func isLimitedByH264(_ details: HardwareVideoExporter.ExportSizeDetails) -> Bool {
        guard case .limited = details.rule else { return false }
        return config.format == .mp4 && config.mp4Codec != .h265
    }

    private func explanation(_ details: HardwareVideoExporter.ExportSizeDetails) -> [String] {
        let resolution = HardwareVideoExporter.ExportConfiguration.resolutionLabel(forHeight: config.resolutionHeight)
        switch details.rule {
        case .keptOwnSize(let chosen):
            let growth = Double(chosen.height) / Double(details.picture.height) - 1
            return [
                String(localized: "The recording is only slightly smaller than \(resolution), so it keeps its own size."),
                String(localized: "Filling \(resolution) would enlarge it by \(percent(growth)) and make text a little soft.")
            ]
        case .limited:
            let format = isLimitedByH264(details) ? "H.264" : config.format.label
            return [String(localized: "The full size has more pixels than \(format) allows, so the whole video is reduced to \(percent(details.scale)), including your recording.")]
        case .chosen:
            break
        }
        if details.keepsPixels {
            var texts = [String(localized: "Every pixel of your recording is kept, so text stays as sharp as it was recorded.")]
            if details.output.width > details.picture.width || details.output.height > details.picture.height {
                texts.append(String(localized: "The space around the recording is added to it, so the video is larger than the recording."))
            }
            return texts
        }
        let result = details.scale > 1
            ? String(localized: "To fill \(resolution), the recording is enlarged to \(percent(details.scale)). Text can look a little soft.")
            : String(localized: "To fit into \(resolution), the recording is reduced to \(percent(details.scale)). Small text can look less sharp.")
        return [result, String(localized: "Choose Original to keep every pixel of your recording.")]
    }

    private var aspectRatioLabel: String {
        let canvas = session.document.canvas
        switch canvas.aspectRatioMode {
        case .auto: return "Auto".localizedUI
        case .preset: return canvas.aspectRatioPreset.rawValue
        case .custom: return "\(canvas.customAspectRatio.width.formatted()):\(canvas.customAspectRatio.height.formatted())"
        }
    }

    /// In a split screen or a device frame the space around the recording is not the same on both sides.
    private var hasEvenSpace: Bool {
        let camera = session.document.camera
        let isSplit = camera.enabled && session.hasRecordedCamera && camera.layoutMode == .splitScreen
        return !isSplit && !session.usesDeviceMockup
    }

    /// What is added on each side, in pixels of the recording, before any resize.
    private func spaceBeside(_ details: HardwareVideoExporter.ExportSizeDetails) -> Double {
        Double(details.fullSize.width - details.picture.width) / 2
    }

    private func spaceAbove(_ details: HardwareVideoExporter.ExportSizeDetails) -> Double {
        Double(details.fullSize.height - details.picture.height) / 2
    }

    private func twice(_ space: Double) -> String {
        "2 × \(space.formatted(.number.precision(.fractionLength(0...1))))px"
    }

    private func paddingLabel(_ details: HardwareVideoExporter.ExportSizeDetails) -> String {
        let fillsCanvas = session.isCameraOnlyRecording && session.document.camera.cameraOnlyFraming.fillsCanvas
        let ratio = fillsCanvas ? 0 : session.document.canvas.paddingRatio
        let shorter = Double(min(details.picture.width, details.picture.height))
        // A recording turned against the aspect ratio gets its padding from the longer side.
        guard ratio > 0.0005, hasEvenSpace,
              abs(min(spaceBeside(details), spaceAbove(details)) - shorter * ratio) < 1.5 else { return percent(ratio) }
        return String(localized: "\(percent(ratio)) of the shorter side")
    }

    private func pixels(_ size: PixelDimensions) -> String {
        "\(size.width.formatted()) × \(size.height.formatted())"
    }

    private func percent(_ value: Double) -> String {
        value.formatted(.percent.precision(.fractionLength(0)).rounded(rule: .toNearestOrAwayFromZero))
    }
}

private extension String {
    /// The text with a line break at the space closest to its middle.
    var brokenInTwo: String {
        let middle = Double(count) / 2
        let spaces = indices.filter { self[$0] == " " }
        guard let space = spaces.min(by: {
            abs(Double(distance(from: startIndex, to: $0)) - middle) < abs(Double(distance(from: startIndex, to: $1)) - middle)
        }) else { return self }
        return self[..<space] + "\n" + self[index(after: space)...]
    }
}

/// Changes the codec from inside the popover, which then shows the new sum.
private struct UseHEVCButton: View {
    let accent: Color
    let action: () -> Void
    @State private var isHovering = false

    var body: some View {
        Button(action: action) {
            Text("Use HEVC")
                .font(.system(size: 12.5, weight: .medium))
                .fixedSize()
                .foregroundStyle(.ink.opacity(0.96))
                .padding(.horizontal, 12)
                .frame(height: 30)
                .background(
                    RoundedRectangle(cornerRadius: 7, style: .continuous)
                        .fill(accent.opacity(isHovering ? 0.42 : 0.26))
                )
                .overlay(
                    RoundedRectangle(cornerRadius: 7, style: .continuous)
                        .strokeBorder(accent.opacity(0.80), lineWidth: 1)
                )
                .contentShape(Rectangle())
        }
        .buttonStyle(.plain)
        .onHover { isHovering = $0 }
    }
}

private struct SizeRow: View {
    let title: String
    let value: String
    let isStrong: Bool
    let isNested: Bool
    let onHover: (Bool) -> Void
    @State private var isHovering = false

    var body: some View {
        HStack(alignment: .firstTextBaseline, spacing: 12) {
            Text(verbatim: title)
                .foregroundStyle(.ink.opacity(isStrong || isHovering ? 0.96 : 0.55))
                .fixedSize(horizontal: false, vertical: true)
                .padding(.leading, isNested ? 14 : 0)
            Spacer(minLength: 0)
            Text(verbatim: value)
                .monospacedDigit()
                .foregroundStyle(.ink.opacity(isStrong || isHovering ? 0.96 : 0.88))
                .fixedSize()
        }
        .font(.system(size: 12.5, weight: isStrong ? .semibold : .regular))
        .padding(.horizontal, 8)
        .padding(.vertical, 4)
        .background(
            RoundedRectangle(cornerRadius: 6, style: .continuous)
                .fill(Color.ink.opacity(isHovering ? 0.07 : 0))
        )
        .contentShape(Rectangle())
        .onHover { isHovering = $0; onHover($0) }
        .accessibilityElement(children: .combine)
    }
}
