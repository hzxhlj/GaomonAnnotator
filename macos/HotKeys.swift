import AppKit
import Carbon

/// 全局热键（Carbon RegisterEventHotKey）：无需辅助功能 / 输入监控授权即可用。
/// 对应 Windows 版的 RegisterHotKey(Ctrl+Alt+Q / Ctrl+Alt+P)。
final class GlobalHotKeys {
    static let quitID: UInt32 = 1
    static let toggleMouseID: UInt32 = 2

    private let signature: OSType = 0x47414D43 // 'GAMC'
    private var refs: [UInt32: EventHotKeyRef] = [:]
    private var handlerRef: EventHandlerRef?
    private(set) var registered = false

    /// 注册成功后由 AppDelegate 分发；失败时调用方回退到全局按键监视器。
    var onHotKey: ((UInt32) -> Void)?

    func register() {
        var eventType = EventTypeSpec(eventClass: OSType(kEventClassKeyboard),
                                      eventKind: UInt32(kEventHotKeyPressed))
        let callback: EventHandlerUPP = { _, event, userData in
            guard let event = event, let userData = userData else { return noErr }
            let controller = Unmanaged<GlobalHotKeys>.fromOpaque(userData).takeUnretainedValue()
            var hotKeyID = EventHotKeyID()
            let status = GetEventParameter(event,
                                           EventParamName(kEventParamDirectObject),
                                           EventParamType(typeEventHotKeyID),
                                           nil,
                                           MemoryLayout<EventHotKeyID>.size,
                                           nil,
                                           &hotKeyID)
            if status == noErr {
                controller.onHotKey?(hotKeyID.id)
            }
            return noErr
        }

        let installStatus = InstallEventHandler(GetApplicationEventTarget(),
                                               callback,
                                               1,
                                               &eventType,
                                               Unmanaged.passUnretained(self).toOpaque(),
                                               &handlerRef)
        guard installStatus == noErr else { return }

        let quitOK = addHotKey(id: GlobalHotKeys.quitID,
                               keyCode: UInt32(kVK_ANSI_Q),
                               modifiers: UInt32(controlKey | optionKey))
        let toggleOK = addHotKey(id: GlobalHotKeys.toggleMouseID,
                                 keyCode: UInt32(kVK_ANSI_P),
                                 modifiers: UInt32(controlKey | optionKey))
        registered = quitOK && toggleOK
        if !registered {
            unregister()
        }
    }

    private func addHotKey(id: UInt32, keyCode: UInt32, modifiers: UInt32) -> Bool {
        var ref: EventHotKeyRef?
        let spec = EventHotKeyID(signature: signature, id: id)
        let status = RegisterEventHotKey(keyCode, modifiers, spec,
                                         GetApplicationEventTarget(), 0, &ref)
        guard status == noErr, let ref = ref else { return false }
        refs[id] = ref
        return true
    }

    func unregister() {
        for (_, ref) in refs {
            UnregisterEventHotKey(ref)
        }
        refs.removeAll()
        if let handlerRef = handlerRef {
            RemoveEventHandler(handlerRef)
            self.handlerRef = nil
        }
        registered = false
    }

    deinit {
        unregister()
    }
}
