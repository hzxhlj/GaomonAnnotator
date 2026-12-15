import AppKit

private enum ToolMode { case pen, eraser, mouse }

private struct InkStroke {
    var points: [CGPoint]
    var color: NSColor
    var width: CGFloat
}

private final class AnnotationCanvas: NSView {
    var onStrokeEnded: ((Bool) -> Void)?
    var mode: ToolMode = .pen { didSet { window?.ignoresMouseEvents = mode == .mouse } }
    var inkColor = NSColor.systemRed
    var inkWidth: CGFloat = 4
    private(set) var strokes: [InkStroke] = []
    private var undone: [InkStroke] = []
    private var active: InkStroke?

    override var isOpaque: Bool { false }
    override var acceptsFirstResponder: Bool { true }

    override func draw(_ dirtyRect: NSRect) {
        super.draw(dirtyRect)
        NSColor.clear.setFill()
        dirtyRect.fill()
        for stroke in strokes { draw(stroke) }
        if let active { draw(active) }
    }

    private func draw(_ stroke: InkStroke) {
        guard let first = stroke.points.first else { return }
        stroke.color.setStroke()
        let path = NSBezierPath()
        path.lineCapStyle = .round
        path.lineJoinStyle = .round
        path.lineWidth = stroke.width
        path.move(to: first)
        for point in stroke.points.dropFirst() { path.line(to: point) }
        if stroke.points.count == 1 {
            path.appendOval(in: NSRect(x: first.x - stroke.width / 2, y: first.y - stroke.width / 2,
                                       width: stroke.width, height: stroke.width))
            stroke.color.setFill()
            path.fill()
        } else {
            path.stroke()
        }
    }

    private func localPoint(_ event: NSEvent) -> CGPoint { convert(event.locationInWindow, from: nil) }
    private func pressure(_ event: NSEvent) -> CGFloat {
        guard event.pointingDeviceType == .pen, event.pressure > 0 else { return 1 }
        return max(0.12, min(1.5, CGFloat(event.pressure)))
    }

    override func mouseDown(with event: NSEvent) {
        guard mode != .mouse else { return }
        if mode == .eraser { erase(at: localPoint(event)); return }
        active = InkStroke(points: [localPoint(event)], color: inkColor,
                           width: max(1, inkWidth * pressure(event)))
        needsDisplay = true
    }

    override func mouseDragged(with event: NSEvent) {
        guard mode == .pen, active != nil else { return }
        active?.points.append(localPoint(event))
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        guard let stroke = active else { return }
        active = nil
        strokes.append(stroke)
        undone.removeAll()
        needsDisplay = true
        onStrokeEnded?(event.pointingDeviceType == .pen)
    }

    private func erase(at point: CGPoint) {
        let radius = max(8, inkWidth * 2)
        let index = strokes.lastIndex { stroke in
            stroke.points.contains { hypot($0.x - point.x, $0.y - point.y) <= radius + stroke.width / 2 }
        }
        if let index {
            undone.append(strokes.remove(at: index))
            needsDisplay = true
        }
    }

    func undo() { if let item = strokes.popLast() { undone.append(item); needsDisplay = true } }
    func redo() { if let item = undone.popLast() { strokes.append(item); needsDisplay = true } }
    func clear() { guard !strokes.isEmpty else { return }; undone.append(contentsOf: strokes); strokes.removeAll(); needsDisplay = true }
    func setInteractive(_ enabled: Bool) { mode = enabled ? .pen : .mouse }
}

private final class CanvasWindow: NSWindow {
    init(screen: NSScreen, canvas: AnnotationCanvas) {
        super.init(contentRect: screen.frame, styleMask: .borderless, backing: .buffered, defer: false, screen: screen)
        isReleasedWhenClosed = false
        backgroundColor = .clear
        isOpaque = false
        hasShadow = false
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        ignoresMouseEvents = false
        contentView = canvas
        setFrame(screen.frame, display: true)
    }
    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}

private final class FloatingToolbar: NSPanel {
    var onAction: ((String) -> Void)?
    var onColor: ((NSColor) -> Void)?
    var onSize: ((CGFloat) -> Void)?
    var onAutoPen: ((Bool) -> Void)?
    private let sizeSlider = NSSlider(value: 4, minValue: 1, maxValue: 40, target: nil, action: nil)
    private let autoButton = NSButton(checkboxWithTitle: "落笔绘制", target: nil, action: nil)

    init() {
        super.init(contentRect: NSRect(x: 0, y: 0, width: 540, height: 54),
                   styleMask: [.borderless, .nonactivatingPanel], backing: .buffered, defer: false)
        isFloatingPanel = true
        level = .screenSaver
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary]
        isOpaque = false
        backgroundColor = .clear
        hasShadow = true
        setupControls()
        if let saved = UserDefaults.standard.string(forKey: "toolbarOrigin") {
            setFrameOrigin(NSPointFromString(saved))
        } else if let screen = NSScreen.main {
            setFrameOrigin(NSPoint(x: screen.visibleFrame.midX - frame.width / 2, y: screen.visibleFrame.minY + 28))
        }
    }

    private func setupControls() {
        let shell = NSVisualEffectView(frame: NSRect(x: 0, y: 0, width: 540, height: 54))
        shell.material = .hudWindow
        shell.blendingMode = .behindWindow
        shell.state = .active
        shell.wantsLayer = true
        shell.layer?.cornerRadius = 15
        let stack = NSStackView()
        stack.orientation = .horizontal
        stack.alignment = .centerY
        stack.distribution = .gravityAreas
        stack.spacing = 5
        stack.translatesAutoresizingMaskIntoConstraints = false
        shell.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: shell.leadingAnchor, constant: 12),
            stack.trailingAnchor.constraint(equalTo: shell.trailingAnchor, constant: -12),
            stack.centerYAnchor.constraint(equalTo: shell.centerYAnchor)
        ])
        for (title, action) in [("✎", "pen"), ("⌫", "eraser"), ("↖", "mouse"), ("↶", "undo"), ("↷", "redo"), ("清空", "clear")] {
            let button = NSButton(title: title, target: self, action: #selector(buttonPressed(_:)))
            button.identifier = NSUserInterfaceItemIdentifier(action)
            button.bezelStyle = .rounded
            button.setButtonType(.momentaryPushIn)
            button.toolTip = action
            stack.addArrangedSubview(button)
        }
        let colors: [NSColor] = [.systemRed, .systemBlue, .systemGreen, .systemYellow, .white, .black]
        for (idx, color) in colors.enumerated() {
            let button = NSButton(title: "●", target: self, action: #selector(colorPressed(_:)))
            button.identifier = NSUserInterfaceItemIdentifier("color\(idx)")
            button.contentTintColor = color
            button.bezelStyle = .inline
            button.font = .systemFont(ofSize: 16)
            stack.addArrangedSubview(button)
        }
        sizeSlider.widthAnchor.constraint(equalToConstant: 78).isActive = true
        sizeSlider.target = self
        sizeSlider.action = #selector(sizeChanged(_:))
        sizeSlider.toolTip = "画笔粗细"
        stack.addArrangedSubview(sizeSlider)
        autoButton.state = .on
        autoButton.target = self
        autoButton.action = #selector(autoChanged(_:))
        autoButton.toolTip = "数位笔落笔时自动切换到绘制模式"
        stack.addArrangedSubview(autoButton)
        contentView = shell
    }

    @objc private func buttonPressed(_ sender: NSButton) { onAction?(sender.identifier?.rawValue ?? "") }
    @objc private func colorPressed(_ sender: NSButton) {
        let palette: [NSColor] = [.systemRed, .systemBlue, .systemGreen, .systemYellow, .white, .black]
        guard let raw = sender.identifier?.rawValue, let index = Int(raw.replacingOccurrences(of: "color", with: "")) else { return }
        onColor?(palette[index])
    }
    @objc private func sizeChanged(_ sender: NSSlider) { onSize?(CGFloat(sender.doubleValue)) }
    @objc private func autoChanged(_ sender: NSButton) { onAutoPen?(sender.state == .on) }

    override func close() {
        let point = frame.origin
        UserDefaults.standard.set(NSStringFromPoint(point), forKey: "toolbarOrigin")
        super.close()
    }
    func savePosition() { UserDefaults.standard.set(NSStringFromPoint(frame.origin), forKey: "toolbarOrigin") }
    func setAutoPenEnabled(_ enabled: Bool) { autoButton.state = enabled ? .on : .off }
    func setInkWidth(_ width: CGFloat) { sizeSlider.doubleValue = Double(width) }
}

private final class AppDelegate: NSObject, NSApplicationDelegate {
    private var canvases: [AnnotationCanvas] = []
    private var windows: [CanvasWindow] = []
    private var toolbar: FloatingToolbar!
    private var statusItem: NSStatusItem!
    private var globalKeyMonitor: Any?
    private var localKeyMonitor: Any?
    private var proximityMonitor: Any?
    private var autoPen = true
    private var currentMode: ToolMode = .pen
    private var activeColor = NSColor.systemRed
    private var activeWidth: CGFloat = 4

    func applicationDidFinishLaunching(_ notification: Notification) {
        NSApp.setActivationPolicy(.accessory)
        for screen in NSScreen.screens {
            let canvas = AnnotationCanvas(frame: NSRect(origin: .zero, size: screen.frame.size))
            canvas.inkColor = activeColor
            canvas.inkWidth = activeWidth
            canvas.onStrokeEnded = { [weak self] wasPen in
                guard let self, wasPen, self.autoPen else { return }
                self.setMode(.mouse)
            }
            let window = CanvasWindow(screen: screen, canvas: canvas)
            canvases.append(canvas)
            windows.append(window)
            window.orderFrontRegardless()
        }
        toolbar = FloatingToolbar()
        toolbar.onAction = { [weak self] in self?.perform($0) }
        toolbar.onColor = { [weak self] color in self?.setColor(color) }
        toolbar.onSize = { [weak self] size in self?.setSize(size) }
        toolbar.onAutoPen = { [weak self] enabled in
            self?.autoPen = enabled
            UserDefaults.standard.set(enabled, forKey: "autoPen")
        }
        toolbar.orderFrontRegardless()
        setupStatusItem()
        setupEventMonitors()
        applySavedSettings()
    }

    func applicationWillTerminate(_ notification: Notification) { toolbar?.savePosition() }
    func applicationShouldTerminateAfterLastWindowClosed(_ sender: NSApplication) -> Bool { false }

    private func perform(_ action: String) {
        switch action {
        case "pen": setMode(.pen)
        case "eraser": setMode(.eraser)
        case "mouse": setMode(.mouse)
        case "undo": canvases.forEach { $0.undo() }
        case "redo": canvases.forEach { $0.redo() }
        case "clear": canvases.forEach { $0.clear() }
        default: break
        }
    }

    private func setMode(_ mode: ToolMode) {
        currentMode = mode
        canvases.forEach { $0.mode = mode }
        UserDefaults.standard.set(mode == .mouse, forKey: "mouseMode")
    }
    private func setColor(_ color: NSColor) {
        activeColor = color
        canvases.forEach { $0.inkColor = color }
    }
    private func setSize(_ size: CGFloat) {
        activeWidth = min(40, max(1, size))
        canvases.forEach { $0.inkWidth = activeWidth }
        toolbar?.setInkWidth(activeWidth)
        UserDefaults.standard.set(Double(activeWidth), forKey: "inkWidth")
    }

    private func setupStatusItem() {
        statusItem = NSStatusBar.system.statusItem(withLength: NSStatusItem.squareLength)
        statusItem.button?.title = "✎"
        let menu = NSMenu()
        menu.addItem(withTitle: "显示 / 隐藏工具栏", action: #selector(toggleToolbar), keyEquivalent: "")
        menu.addItem(withTitle: "画笔模式", action: #selector(selectPen), keyEquivalent: "")
        menu.addItem(withTitle: "鼠标模式", action: #selector(selectMouse), keyEquivalent: "")
        menu.addItem(NSMenuItem.separator())
        menu.addItem(withTitle: "撤销", action: #selector(undo), keyEquivalent: "z")
        menu.addItem(withTitle: "重做", action: #selector(redo), keyEquivalent: "Z")
        menu.addItem(withTitle: "清空画布", action: #selector(clear), keyEquivalent: "")
        menu.addItem(NSMenuItem.separator())
        menu.addItem(withTitle: "退出", action: #selector(quit), keyEquivalent: "q")
        menu.items.forEach { $0.target = self }
        statusItem.menu = menu
    }

    @objc private func toggleToolbar() { toolbar.isVisible ? toolbar.orderOut(nil) : toolbar.orderFrontRegardless() }
    @objc private func selectPen() { setMode(.pen) }
    @objc private func selectMouse() { setMode(.mouse) }
    @objc private func undo() { perform("undo") }
    @objc private func redo() { perform("redo") }
    @objc private func clear() { perform("clear") }
    @objc private func quit() { NSApp.terminate(nil) }

    private func setupEventMonitors() {
        let handleKey: (NSEvent) -> NSEvent? = { [weak self] event in
            guard let self, event.type == .keyDown else { return event }
            let key = event.charactersIgnoringModifiers?.lowercased() ?? ""
            let flags = event.modifierFlags.intersection(.deviceIndependentFlagsMask)
            if flags.contains([.control, .option]), key == "p" { self.setMode(self.currentMode == .mouse ? .pen : .mouse); return nil }
            if flags.contains([.control, .option]), key == "q" { NSApp.terminate(nil); return nil }
            if flags.isEmpty {
                if key == "e" { self.setMode(self.currentMode == .eraser ? .pen : .eraser); return nil }
                if key == "[" { self.setSize(max(1, self.activeWidth - 1)); return nil }
                if key == "]" { self.setSize(min(40, self.activeWidth + 1)); return nil }
            }
            if flags.contains(.shift), key == "e" { self.setMode(self.currentMode == .eraser ? .pen : .eraser); return nil }
            return event
        }
        localKeyMonitor = NSEvent.addLocalMonitorForEvents(matching: .keyDown, handler: handleKey)
        globalKeyMonitor = NSEvent.addGlobalMonitorForEvents(matching: .keyDown) { event in _ = handleKey(event) }
        proximityMonitor = NSEvent.addGlobalMonitorForEvents(matching: .tabletProximity) { [weak self] event in
            guard let self, self.autoPen, event.pointingDeviceType == .pen,
                  event.isEnteringProximity else { return }
            self.setMode(.pen)
        }
    }

    private func applySavedSettings() {
        autoPen = UserDefaults.standard.object(forKey: "autoPen") as? Bool ?? true
        toolbar.setAutoPenEnabled(autoPen)
        let width = UserDefaults.standard.double(forKey: "inkWidth")
        if width > 0 { setSize(CGFloat(min(40, max(1, width)))) }
        if UserDefaults.standard.bool(forKey: "mouseMode") { setMode(.mouse) }
    }
}

let application = NSApplication.shared
let delegate = AppDelegate()
application.delegate = delegate
application.run()
