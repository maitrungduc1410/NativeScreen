import AppKit
import Carbon.HIToolbox

/// System-wide keys that finish and pause a recording. They are held only while a recording runs, because no other app
/// gets them meanwhile. Hot keys need no permission and work in the sandbox, unlike a key monitor (ADR-133).
@MainActor
final class RecordingShortcuts {
    enum Action: UInt32, CaseIterable {
        case finish = 1, pause

        var letter: String { self == .finish ? "f" : "p" }
        /// As in Settings and in the tooltips of the recording bar.
        var keys: String { "⌃ ⇧ \(letter.uppercased())" }
    }

    static let shared = RecordingShortcuts()

    private var hotKeys: [Action: (ref: EventHotKeyRef, keyCode: UInt16)] = [:]
    private var eventHandler: EventHandlerRef?
    private var perform: ((Action) -> Void)?

    func register(perform: @escaping (Action) -> Void) {
        self.perform = perform
        installHandler()
        for action in Action.allCases where hotKeys[action] == nil {
            guard let keyCode = Self.keyCode(for: action.letter) else { continue }
            var ref: EventHotKeyRef?
            let status = RegisterEventHotKey(
                UInt32(keyCode), UInt32(controlKey | shiftKey),
                EventHotKeyID(signature: 0x4E53_524B, id: action.rawValue), // "NSRK"
                GetEventDispatcherTarget(), OptionBits(kEventHotKeyExclusive), &ref
            )
            if status == noErr, let ref {
                hotKeys[action] = (ref, keyCode)
            } else {
                CrashLog.note("recording shortcut \(action.keys) is taken, status \(status)")
            }
        }
    }

    func unregister() {
        for hotKey in hotKeys.values { UnregisterEventHotKey(hotKey.ref) }
        hotKeys.removeAll()
        perform = nil
    }

    /// A tooltip with its keys, or without them when another app has them.
    func tooltip(_ title: String, _ action: Action) -> String {
        hotKeys[action] == nil ? title : "\(title.localizedUI) (\(action.keys))"
    }

    /// These keys control the recording and are not part of it, so they get no keycap.
    func owns(_ event: NSEvent) -> Bool {
        event.modifierFlags.intersection([.command, .option, .control, .shift]) == [.control, .shift]
            && hotKeys.values.contains { $0.keyCode == event.keyCode }
    }

    fileprivate func pressed(_ id: UInt32) {
        // The discard question is open: it decides what happens to the recording.
        guard NSApp.modalWindow == nil, let action = Action(rawValue: id) else { return }
        perform?(action)
    }

    private func installHandler() {
        guard eventHandler == nil else { return }
        var type = EventTypeSpec(eventClass: OSType(kEventClassKeyboard), eventKind: UInt32(kEventHotKeyPressed))
        InstallEventHandler(GetEventDispatcherTarget(), hotKeyPressed, 1, &type, nil, &eventHandler)
    }

    /// The key that types `letter` in the current layout (P is elsewhere on Dvorak). Layouts without Latin letters use
    /// the Latin one the system pairs with them.
    static func keyCode(for letter: String) -> UInt16? {
        guard let source = TISCopyCurrentASCIICapableKeyboardLayoutInputSource()?.takeRetainedValue(),
              let property = TISGetInputSourceProperty(source, kTISPropertyUnicodeKeyLayoutData) else { return nil }
        let data = Unmanaged<CFData>.fromOpaque(property).takeUnretainedValue() as Data
        return data.withUnsafeBytes { bytes in
            guard let layout = bytes.bindMemory(to: UCKeyboardLayout.self).baseAddress else { return nil }
            return (UInt16(0)..<UInt16(50)).first { code in
                var deadKeys: UInt32 = 0
                var length = 0
                var characters = [UniChar](repeating: 0, count: 4)
                let status = UCKeyTranslate(
                    layout, code, UInt16(kUCKeyActionDown), 0, UInt32(LMGetKbdType()),
                    OptionBits(kUCKeyTranslateNoDeadKeysMask), &deadKeys, characters.count, &length, &characters
                )
                return status == noErr && String(utf16CodeUnits: characters, count: length) == letter
            }
        }
    }
}

/// Runs on the main thread, like all Carbon events.
nonisolated private func hotKeyPressed(
    call: EventHandlerCallRef?, event: EventRef?, userData: UnsafeMutableRawPointer?
) -> OSStatus {
    var id = EventHotKeyID()
    let status = GetEventParameter(
        event, EventParamName(kEventParamDirectObject), EventParamType(typeEventHotKeyID),
        nil, MemoryLayout<EventHotKeyID>.size, nil, &id
    )
    guard status == noErr, id.signature == 0x4E53_524B else { return OSStatus(eventNotHandledErr) }
    let pressed = id.id
    MainActor.assumeIsolated { RecordingShortcuts.shared.pressed(pressed) }
    return noErr
}
