import AppKit
import CoreGraphics

/// 应用入口协调器：创建画布与工具栏、分发动作、
/// 管理模式切换（含焦点抢占 / 还原）、全局事件监视与状态菜单。
final class AppDelegate: NSObject, NSApplicationDelegate, AppModelDelegate, NSMenuDelegate {
    let model = AppModel()

    private var canvasWindows: [OverlayWindow] = []
    private var canvases: [CanvasView] = []
    private var toolbar: ToolbarPanel!
    private var settings = AppSettings.load()

    private var statusItem: NSStatusItem!
    private var statusMenu: NSMenu!
    private var itemToolbar: NSMenuItem!
    private var itemAutoPen: NSMenuItem!
    private var itemMouse: NSMenuItem!
    private var itemUndo: NSMenuItem!
    private var itemRedo: NSMenuItem!
    private var itemClear: NSMenuItem!
    private var itemPermission: NSMenuItem!

    private var hotKeys: GlobalHotKeys?
    private var hotKeysRegistered = false
    private var localKeyMonitor: Any?
    private var globalKeyMonitor: Any?
    private var globalInputMonitor: Any?
    private var localProximityMonitor: Any?

    private var previousFront: NSRunningApplication?
    private var saveWork: DispatchWorkItem?

    // MARK: 生命周期

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)

        model.delegate = self
        model.apply(settings: settings)
        model.onStateChanged = { [weak self] in self?.stateChanged() }
        model.history.onChanged = { [weak self] in self?.stateChanged() }

        for screen in NSScreen.screens {
            let window = OverlayWindow(screen: screen)
            let view = CanvasView(frame: CGRect(origin: .zero, size: screen.frame.size))
            view.model = model
            window.contentView = view
            canvasWindows.append(window)
            canvases.append(view)
            window.orderFrontRegardless()
        }

        toolbar = ToolbarPanel(model: model)
        toolbar.onAction = { [weak self] action in self?.performToolbar(action) }
        toolbar.onColorSelected = { [weak self] index in self?.model.setPenColor(index: index) }
        toolbar.onWidthChanged = { [weak self] width in
            guard let self = self else { return }
            if self.model.tool == .eraser {
                self.model.setEraserWidth(width)
            } else {
                self.model.setPenWidth(width)
            }
        }
        toolbar.onWidthStepped = { [weak self] steps in self?.model.adjustToolWidth(steps: steps) }
        toolbar.onCollapsedChanged = { [weak self] _ in self?.scheduleSave() }
        toolbar.onPositionChanged = { [weak self] in self?.scheduleSave() }
        toolbar.hasInkProvider = { [weak self] () -> Bool in
            guard let self = self else { return false }
            return self.canvases.contains { $0.hasInk }
        }
        toolbar.applyOrigin(settings.toolbarOrigin)
        toolbar.setCollapsed(settings.toolbarCollapsed, notify: false)
        toolbar.orderFrontRegardless()

        setUpStatusItem()
        setUpMonitors()
        setUpHotKeys()

        stateChanged()

        // 自动落笔需要「输入监控」授权（macOS 10.15+）；系统只在首次弹一次提示。
        if model.autoPen && !CGPreflightListenEventAccess() {
            CGRequestListenEventAccess()
        }
    }

    func applicationWillTerminate(_ notification: Notification) {
        saveSettings()
        hotKeys?.unregister()
        if let monitor = localKeyMonitor { NSEvent.removeMonitor(monitor) }
        if let monitor = globalKeyMonitor { NSEvent.removeMonitor(monitor) }
        if let monitor = globalInputMonitor { NSEvent.removeMonitor(monitor) }
        if let monitor = localProximityMonitor { NSEvent.removeMonitor(monitor) }
    }

    func applicationDidBecomeActive(_ notification: Notification) {
        // 画布激活会盖到工具栏上面，重新把工具栏顶上去（Windows 版 RaiseOverlays）。
        for window in canvasWindows {
            window.orderFrontRegardless()
        }
        toolbar?.orderFrontRegardless()
    }

    // MARK: AppModelDelegate

    func appModel(_ model: AppModel, didChangeMode mode: InteractionMode) {
        switch mode {
        case .drawing:
            if let front = NSWorkspace.shared.frontmostApplication,
               front.processIdentifier != getpid() {
                previousFront = front
            }
            for window in canvasWindows {
                window.ignoresMouseEvents = false
                window.orderFrontRegardless()
            }
            NSApp.activate(ignoringOtherApps: true)
            canvasWindows.first?.makeKey()
            toolbar?.orderFrontRegardless()
        case .passThrough:
            for window in canvasWindows {
                window.ignoresMouseEvents = true
            }
            toolbar?.orderFrontRegardless()
            // 还原进入涂写前的前台应用（仅当我们仍是前台时，避免打断用户新切换的窗口）。
            if let previous = previousFront,
               previous.isActive,
               NSWorkspace.shared.frontmostApplication?.processIdentifier == getpid() {
                previous.activate(options: [])
            }
            previousFront = nil
        }
    }

    func appModelDidRequestFinishGestures(_ model: AppModel) {
        finishAllGestures()
    }

    private func finishAllGestures() {
        for canvas in canvases {
            canvas.finishGesture()
        }
    }

    // MARK: 工具栏动作

    private func performToolbar(_ action: ToolbarAction) {
        switch action {
        case .pen:
            model.activateTool(.pen)
        case .eraser:
            model.activateTool(.eraser)
        case .toggleEraserMode:
            model.toggleEraserMode()
        case .undo:
            undo()
        case .redo:
            redo()
        case .clear:
            clearAll()
        case .mouse:
            model.toggleMouseMode()
        case .quit:
            quit()
        }
    }

    func undo() {
        finishAllGestures()
        model.history.undo()
    }

    func redo() {
        finishAllGestures()
        model.history.redo()
    }

    func clearAll() {
        finishAllGestures()
        let entries = canvases.compactMap { $0.document.makeClearEntry() }
        guard !entries.isEmpty else { return }
        model.history.push(entries.count == 1 ? entries[0] : HistoryEntry.combine(entries))
    }

    func quit() {
        saveSettings()
        NSApp.terminate(nil)
    }

    // MARK: 状态刷新与设置保存

    private func stateChanged() {
        toolbar?.refresh()
        for canvas in canvases {
            canvas.refreshCursor()
        }
        scheduleSave()
    }

    private func scheduleSave() {
        saveWork?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.saveSettings() }
        saveWork = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.5, execute: item)
    }

    private func saveSettings() {
        saveWork?.cancel()
        saveWork = nil
        model.capture(into: settings)
        if let toolbar = toolbar {
            settings.toolbarOrigin = toolbar.frame.origin
            settings.toolbarCollapsed = toolbar.collapsed
        }
        settings.save()
    }

    // MARK: 快捷键

    private func handleKey(_ event: NSEvent, local: Bool) -> NSEvent? {
        guard event.type == .keyDown else { return event }
        let key = event.charactersIgnoringModifiers?.lowercased() ?? ""
        let mods = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
        let control = mods.contains(.control)
        let option = mods.contains(.option)
        let command = mods.contains(.command)
        let shift = mods.contains(.shift)

        // Control+Option 组合：Carbon 注册成功时只走热键（避免双触发）；
        // 注册失败时由监视器兜底。
        if control && option && !command && !shift {
            if !hotKeysRegistered {
                if key == "p" {
                    model.toggleMouseMode()
                } else if key == "q" {
                    quit()
                }
            }
            return nil
        }

        // 其余快捷键只在本应用激活时生效（避免误伤其它应用的输入）。
        guard local, !control, !option else { return event }

        if command {
            switch key {
            case "z":
                if shift { redo() } else { undo() }
                return nil
            case "y":
                redo()
                return nil
            case "q":
                quit()
                return nil
            default:
                return event
            }
        }

        switch key {
        case "e":
            if shift {
                model.toggleEraserMode()
            } else {
                model.setTool(model.tool == .eraser ? .pen : .eraser)
            }
            return nil
        case "b", "p":
            model.setTool(.pen)
            return nil
        case "[":
            model.adjustToolWidth(steps: -1)
            return nil
        case "]":
            model.adjustToolWidth(steps: 1)
            return nil
        case "1", "2", "3", "4", "5", "6":
            if let value = Int(key) {
                model.setPenColor(index: value - 1)
            }
            return nil
        case "\u{7f}", "\u{8}":
            clearAll()
            return nil
        default:
            return event
        }
    }

    private func setUpHotKeys() {
        let hotKeys = GlobalHotKeys()
        hotKeys.onHotKey = { [weak self] id in
            guard let self = self else { return }
            if id == GlobalHotKeys.quitID {
                self.quit()
            } else if id == GlobalHotKeys.toggleMouseID {
                self.model.toggleMouseMode()
            }
        }
        hotKeys.register()
        self.hotKeys = hotKeys
        hotKeysRegistered = hotKeys.registered
    }

    // MARK: 事件监视

    private func setUpMonitors() {
        localKeyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self = self else { return event }
            return self.handleKey(event, local: true)
        }

        globalKeyMonitor = NSEvent.addGlobalMonitorForEvents(matching: .keyDown) { [weak self] event in
            guard let self = self else { return }
            _ = self.handleKey(event, local: false)
        }

        // 穿透模式下，别的应用收到的笔 / 鼠标事件：驱动自动切换。
        let inputMask: NSEvent.EventTypeMask = [
            .tabletProximity, .leftMouseDown, .leftMouseUp, .leftMouseDragged,
            .mouseMoved, .scrollWheel, .rightMouseDown, .middleMouseDown
        ]
        globalInputMonitor = NSEvent.addGlobalMonitorForEvents(matching: inputMask) { [weak self] event in
            guard let self = self else { return }
            self.handleGlobalInput(event)
        }

        // 本应用前台时的笔 proximity（笔离开板子收笔）。
        localProximityMonitor = NSEvent.addLocalMonitorForEvents(matching: .tabletProximity) { [weak self] event in
            guard let self = self else { return event }
            if event.pointingDeviceType == .pen || event.pointingDeviceType == .eraser {
                self.model.noteTabletActivity(enteringProximity: event.isEnteringProximity)
                if !event.isEnteringProximity {
                    self.finishAllGestures()
                }
            }
            return event
        }
    }

    private func handleGlobalInput(_ event: NSEvent) {
        if event.type == .tabletProximity || event.subtype == .tabletProximity {
            model.noteTabletActivity(enteringProximity: event.isEnteringProximity)
            if !event.isEnteringProximity {
                finishAllGestures()
            }
            return
        }

        let penLike: Bool
        switch event.subtype {
        case .tabletPoint:
            penLike = true
        case .mouse:
            penLike = (event.pointingDeviceType == .pen || event.pointingDeviceType == .eraser)
        default:
            penLike = (event.pointingDeviceType == .pen || event.pointingDeviceType == .eraser)
        }

        if penLike {
            switch event.type {
            case .leftMouseDown:
                model.noteTabletActivity(down: true)
            case .leftMouseUp:
                model.noteTabletActivity(down: false)
            default:
                model.noteTabletActivity()
            }
            return
        }

        switch event.type {
        case .mouseMoved, .leftMouseDown, .leftMouseDragged, .rightMouseDown,
             .middleMouseDown, .scrollWheel:
            model.notePhysicalMouse()
        default:
            break
        }
    }

    // MARK: 菜单栏图标

    private func setUpStatusItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        if let button = statusItem.button {
            let symbol = NSImage(systemSymbolName: "pencil.and.outline",
                                 accessibilityDescription: "高漫批注")
            if let symbol = symbol {
                button.image = symbol
            } else {
                button.title = "✎"
            }
            button.toolTip = "高漫批注"
        }

        let menu = NSMenu()
        menu.delegate = self

        itemToolbar = menu.addItem(withTitle: "显示工具栏", action: #selector(menuToggleToolbar), keyEquivalent: "")
        itemAutoPen = menu.addItem(withTitle: "落笔自动涂写", action: #selector(menuToggleAutoPen), keyEquivalent: "")
        itemMouse = menu.addItem(withTitle: "鼠标模式", action: #selector(menuToggleMouse), keyEquivalent: "")
        menu.addItem(.separator())
        itemUndo = menu.addItem(withTitle: "撤销", action: #selector(menuUndo), keyEquivalent: "")
        itemRedo = menu.addItem(withTitle: "重做", action: #selector(menuRedo), keyEquivalent: "")
        itemClear = menu.addItem(withTitle: "清空画布", action: #selector(menuClear), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: "重置工具栏位置", action: #selector(menuResetToolbar), keyEquivalent: "")
        itemPermission = menu.addItem(withTitle: "允许输入监控（自动落笔需要）",
                                      action: #selector(menuGrantPermission), keyEquivalent: "")
        menu.addItem(.separator())
        menu.addItem(withTitle: "退出", action: #selector(menuQuit), keyEquivalent: "")

        for item in menu.items {
            item.target = self
        }

        statusMenu = menu
        statusItem.menu = menu
    }

    func menuNeedsUpdate(_ menu: NSMenu) {
        guard menu === statusMenu else { return }
        itemToolbar.title = toolbar.isVisible ? "隐藏工具栏" : "显示工具栏"
        itemAutoPen.state = model.autoPen ? .on : .off
        itemMouse.state = model.mouseLock ? .on : .off
        itemUndo.isEnabled = model.history.canUndo
        itemRedo.isEnabled = model.history.canRedo
        itemClear.isEnabled = canvases.contains { $0.hasInk }
        itemPermission.isHidden = CGPreflightListenEventAccess()
    }

    @objc private func menuToggleToolbar() {
        if toolbar.isVisible {
            toolbar.orderOut(nil)
        } else {
            toolbar.orderFrontRegardless()
        }
        scheduleSave()
    }

    @objc private func menuToggleAutoPen() {
        model.setAutoPen(!model.autoPen)
        if model.autoPen && !CGPreflightListenEventAccess() {
            CGRequestListenEventAccess()
        }
    }

    @objc private func menuToggleMouse() {
        model.toggleMouseMode()
    }

    @objc private func menuUndo() { undo() }
    @objc private func menuRedo() { redo() }
    @objc private func menuClear() { clearAll() }

    @objc private func menuResetToolbar() {
        toolbar.resetPosition()
    }

    @objc private func menuGrantPermission() {
        CGRequestListenEventAccess()
    }

    @objc private func menuQuit() {
        quit()
    }
}
