import SwiftUI
import AppKit

/// Wrapping text the user can select and copy with ⌘C or the context menu.
///
/// Use it instead of SwiftUI's `.textSelection(.enabled)`. That text's responder is not an `NSText`, so while an
/// editor is open its ⌘C (the key monitor and Edit > Copy, which copy the selected item or the current frame)
/// took the key and the selected text was never copied. A selectable `NSTextField` selects through the window's
/// field editor, an `NSTextView`, which both let through (`spec/06` ADR-112).
struct SelectableLabel: NSViewRepresentable {
    let text: String
    var font: NSFont = .systemFont(ofSize: NSFont.systemFontSize)
    var color: NSColor = .labelColor
    var alignment: NSTextAlignment = .natural

    func makeNSView(context: Context) -> NSTextField {
        let field = NSTextField(wrappingLabelWithString: text)
        field.isSelectable = true
        field.setContentCompressionResistancePriority(.defaultLow, for: .horizontal)
        apply(to: field)
        return field
    }

    func updateNSView(_ field: NSTextField, context: Context) {
        apply(to: field)
    }

    private func apply(to field: NSTextField) {
        if field.stringValue != text { field.stringValue = text }
        field.font = font
        field.textColor = color
        field.alignment = alignment
        field.setAccessibilityValue(text)
    }

    func sizeThatFits(_ proposal: ProposedViewSize, nsView field: NSTextField, context: Context) -> CGSize? {
        let width = proposal.width ?? 400
        field.preferredMaxLayoutWidth = width
        let fitting = field.cell?.cellSize(forBounds: NSRect(x: 0, y: 0, width: width, height: .greatestFiniteMagnitude)) ?? .zero
        return CGSize(width: width, height: ceil(fitting.height))
    }
}
