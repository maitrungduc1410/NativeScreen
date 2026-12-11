import SwiftUI

/// Shared look for the capture pickers (window, display, area, camera): a wide, quiet start button, a small pill for
/// secondary actions, and an app icon that sways gently. Sizes are in points.
enum CapturePickerStyle {
    static let accent = Color(red: 0.369, green: 0.286, blue: 0.929)   // #5E49ED
    static let buttonCornerRadius: CGFloat = 6
    static let pillCornerRadius: CGFloat = 5
    /// Dark navy shadow that keeps white text readable on light windows.
    static let textShadow = Color(red: 0.0, green: 0.0, blue: 0.2).opacity(0.55)
}

/// The big start button: wide and tall, regular-weight text with a soft shadow.
struct CaptureStartButton: View {
    let title: LocalizedStringKey
    var isDisabled = false
    let action: () -> Void

    var body: some View {
        Button(action: action) {
            HStack(spacing: 9) {
                Image(systemName: "record.circle")
                    .font(.system(size: 16, weight: .regular))
                Text(title)
                    .font(.system(size: 13, weight: .regular))
                    .lineLimit(1)
            }
            .foregroundStyle(.white)
            .shadow(color: CapturePickerStyle.textShadow, radius: 2, y: 1)
            .padding(.horizontal, 26)
            .frame(minWidth: 162, minHeight: 40)
            .background(CapturePickerStyle.accent, in: RoundedRectangle(cornerRadius: CapturePickerStyle.buttonCornerRadius, style: .continuous))
            .shadow(color: .black.opacity(0.25), radius: 3, y: 1)
            .contentShape(RoundedRectangle(cornerRadius: CapturePickerStyle.buttonCornerRadius, style: .continuous))
        }
        .buttonStyle(.plain)
        .disabled(isDisabled)
        .opacity(isDisabled ? 0.5 : 1)
    }
}

/// Small translucent pill, for actions next to the size label (Resize, area presets).
struct CapturePickerPill<Label: View>: View {
    @ViewBuilder let label: () -> Label

    var body: some View {
        label()
            .font(.system(size: 12, weight: .regular))
            .foregroundStyle(.white)
            .padding(.horizontal, 8)
            .padding(.vertical, 3)
            .background(.white.opacity(0.14), in: RoundedRectangle(cornerRadius: CapturePickerStyle.pillCornerRadius, style: .continuous))
    }
}

/// App icon that rocks slowly left and right (a few degrees), so the picked window feels alive.
struct SwayingAppIcon: View {
    let image: NSImage
    var size: CGFloat = 84

    @Environment(\.accessibilityReduceMotion) private var reduceMotion
    @Environment(\.displayScale) private var displayScale

    /// The icon drawn at the pixel size it is shown at. `NSRunningApplication.icon` is 32 pt, and letting SwiftUI
    /// scale that up picks a small bitmap and looks soft.
    private var sharpIcon: NSImage {
        let pixels = size * max(displayScale, 1)
        var rect = CGRect(x: 0, y: 0, width: pixels, height: pixels)
        guard let cg = image.cgImage(forProposedRect: &rect, context: nil, hints: nil) else { return image }
        return NSImage(cgImage: cg, size: NSSize(width: size, height: size))
    }

    var body: some View {
        TimelineView(.animation(paused: reduceMotion)) { context in
            let t = context.date.timeIntervalSinceReferenceDate
            // One full sway every 2.4 s, 4 degrees each way.
            let angle = reduceMotion ? 0 : sin(t * 2 * .pi / 2.4) * 4
            Image(nsImage: sharpIcon)
                .resizable()
                .interpolation(.high)
                .frame(width: size, height: size)
                .shadow(color: CapturePickerStyle.textShadow, radius: 6, y: 2)
                .rotationEffect(.degrees(angle), anchor: .bottom)
        }
        .frame(width: size, height: size)
        .accessibilityHidden(true)
    }
}
