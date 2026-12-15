import AppKit

enum ToolbarAction {
    case pen
    case eraser
    case toggleEraserMode
    case undo
    case redo
    case clear
    case mouse
    case quit
}

// MARK: - 矢量图标（自绘，避免 SF Symbols 版本差异）

enum ToolbarIcons {
    static let pen = make {
        // 笔尖三角（左下）+ 笔杆 + 金属箍线
        let tip = NSBezierPath()
        tip.move(to: CGPoint(x: 2.6, y: 2.6))
        tip.line(to: CGPoint(x: 6.3, y: 4.0))
        tip.line(to: CGPoint(x: 4.0, y: 6.3))
        tip.close()
        tip.fill()

        let shaft = NSBezierPath()
        shaft.move(to: CGPoint(x: 5.1, y: 5.1))
        shaft.line(to: CGPoint(x: 12.2, y: 12.2))
        shaft.lineWidth = 3.0
        shaft.lineCapStyle = .round
        shaft.stroke()

        let band = NSBezierPath()
        band.move(to: CGPoint(x: 11.6, y: 9.4))
        band.line(to: CGPoint(x: 9.4, y: 11.6))
        band.lineWidth = 1.2
        band.stroke()
    }

    static let eraserPixel = eraserIcon(dashed: false)
    static let eraserStroke = eraserIcon(dashed: true)

    private static func eraserIcon(dashed: Bool) -> NSImage {
        make {
            let body = NSBezierPath(roundedRect: CGRect(x: -6.5, y: -3.2, width: 13, height: 6.4),
                                    xRadius: 1.6, yRadius: 1.6)
            let divider = NSBezierPath()
            divider.move(to: CGPoint(x: 1.8, y: -3.2))
            divider.line(to: CGPoint(x: 1.8, y: 3.2))

            let transform = NSAffineTransform()
            transform.translateX(by: 8, yBy: 8)
            transform.rotate(byDegrees: -45)
            body.transform(using: transform)
            divider.transform(using: transform)

            body.lineWidth = 1.3
            divider.lineWidth = 1.1
            if dashed {
                body.setLineDash([3, 2], count: 2, phase: 0)
                divider.setLineDash([2, 2], count: 2, phase: 1)
            }
            body.stroke()
            divider.stroke()
        }
    }

    static let undo = arrow(flip: false)
    static let redo = arrow(flip: true)

    private static func arrow(flip: Bool) -> NSImage {
        make {
            let body = NSBezierPath()
            body.move(to: CGPoint(x: 12.5, y: 12.5))
            body.line(to: CGPoint(x: 12.5, y: 7.5))
            body.appendArc(withCenter: CGPoint(x: 8, y: 7.5), radius: 4.5,
                           startAngle: 0, endAngle: 180, clockwise: true)
            body.line(to: CGPoint(x: 3.5, y: 10.5))
            body.lineWidth = 1.5
            body.lineCapStyle = .round
            body.lineJoinStyle = .round

            let head = NSBezierPath()
            head.move(to: CGPoint(x: 3.5, y: 13.8))
            head.line(to: CGPoint(x: 1.4, y: 9.8))
            head.line(to: CGPoint(x: 5.6, y: 9.8))
            head.close()

            if flip {
                let transform = NSAffineTransform()
                transform.translateX(by: 16, yBy: 0)
                transform.scaleX(by: -1, yBy: 1)
                body.transform(using: transform)
                head.transform(using: transform)
            }
            body.stroke()
            head.fill()
        }
    }

    static let trash = make {
        let lid = NSBezierPath()
        lid.move(to: CGPoint(x: 2.5, y: 13.5))
        lid.line(to: CGPoint(x: 13.5, y: 13.5))
        lid.lineWidth = 1.4
        lid.lineCapStyle = .round
        lid.stroke()

        let handle = NSBezierPath()
        handle.move(to: CGPoint(x: 6, y: 13.5))
        handle.line(to: CGPoint(x: 6, y: 15))
        handle.line(to: CGPoint(x: 10, y: 15))
        handle.line(to: CGPoint(x: 10, y: 13.5))
        handle.lineWidth = 1.3
        handle.stroke()

        let body = NSBezierPath()
        body.move(to: CGPoint(x: 4.5, y: 13.5))
        body.line(to: CGPoint(x: 5.2, y: 3.5))
        body.line(to: CGPoint(x: 10.8, y: 3.5))
        body.line(to: CGPoint(x: 11.5, y: 13.5))
        body.lineWidth = 1.4
        body.lineJoinStyle = .round
        body.stroke()

        for x in [CGFloat(7), CGFloat(9)] {
            let line = NSBezierPath()
            line.move(to: CGPoint(x: x, y: 6))
            line.line(to: CGPoint(x: x, y: 10.5))
            line.lineWidth = 1.1
            line.stroke()
        }
    }

    static let mouse = make {
        let body = NSBezierPath(roundedRect: CGRect(x: 5, y: 2.5, width: 6, height: 11),
                                xRadius: 3, yRadius: 3)
        body.lineWidth = 1.4
        body.stroke()

        let wheel = NSBezierPath()
        wheel.move(to: CGPoint(x: 8, y: 4.8))
        wheel.line(to: CGPoint(x: 8, y: 7.8))
        wheel.lineWidth = 1.4
        wheel.lineCapStyle = .round
        wheel.stroke()
    }

    static let chevronDown = chevron(up: false)
    static let chevronUp = chevron(up: true)

    private static func chevron(up: Bool) -> NSImage {
        make {
            let path = NSBezierPath()
            if up {
                path.move(to: CGPoint(x: 4, y: 9.8))
                path.line(to: CGPoint(x: 8, y: 5.8))
                path.line(to: CGPoint(x: 12, y: 9.8))
            } else {
                path.move(to: CGPoint(x: 4, y: 6.2))
                path.line(to: CGPoint(x: 8, y: 10.2))
                path.line(to: CGPoint(x: 12, y: 6.2))
            }
            path.lineWidth = 1.7
            path.lineCapStyle = .round
            path.lineJoinStyle = .round
            path.stroke()
        }
    }

    static let close = make {
        for (a, b) in [(CGPoint(x: 4.5, y: 4.5), CGPoint(x: 11.5, y: 11.5)),
                       (CGPoint(x: 11.5, y: 4.5), CGPoint(x: 4.5, y: 11.5))] {
            let path = NSBezierPath()
            path.move(to: a)
            path.line(to: b)
            path.lineWidth = 1.7
            path.lineCapStyle = .round
            path.stroke()
        }
    }

    private static func make(_ body: @escaping () -> Void) -> NSImage {
        let image = NSImage(size: NSSize(width: 16, height: 16), flipped: false) { _ in
            NSColor.black.setFill()
            NSColor.black.setStroke()
            body()
            return true
        }
        image.isTemplate = true
        return image
    }
}

// MARK: - 状态胶囊（拖动 / 双击切换鼠标模式）

final class StatusCapsuleView: NSView {
    private let label = NSTextField(labelWithString: "穿透")
    var onDrag: ((NSEvent) -> Void)?
    var onDoubleClick: (() -> Void)?

    init() {
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        wantsLayer = true
        layer?.cornerRadius = 11
        layer?.backgroundColor = NSColor.systemGray.withAlphaComponent(0.9).cgColor

        label.translatesAutoresizingMaskIntoConstraints = false
        label.font = .systemFont(ofSize: 11, weight: .semibold)
        label.textColor = .white
        label.alignment = .center
        addSubview(label)
        NSLayoutConstraint.activate([
            label.centerXAnchor.constraint(equalTo: centerXAnchor),
            label.centerYAnchor.constraint(equalTo: centerYAnchor),
            widthAnchor.constraint(equalToConstant: 74),
            heightAnchor.constraint(equalToConstant: 22)
        ])
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    func setStatus(text: String, color: NSColor) {
        label.stringValue = text
        layer?.backgroundColor = color.cgColor
    }

    override func mouseDown(with event: NSEvent) {
        if event.clickCount >= 2 {
            onDoubleClick?()
        } else {
            onDrag?(event)
        }
    }
}

// MARK: - 色板圆点

final class ColorSwatchView: NSView {
    let index: Int
    private let swatchColor: NSColor
    var onSelect: ((Int) -> Void)?
    var isSelected = false {
        didSet { needsDisplay = true }
    }

    init(index: Int, color: NSColor) {
        self.index = index
        self.swatchColor = color
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            widthAnchor.constraint(equalToConstant: 20),
            heightAnchor.constraint(equalToConstant: 20)
        ])
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func draw(_ dirtyRect: NSRect) {
        let circle = NSBezierPath(ovalIn: bounds.insetBy(dx: 3, dy: 3))
        swatchColor.setFill()
        circle.fill()

        let border = NSBezierPath(ovalIn: bounds.insetBy(dx: 3, dy: 3))
        border.lineWidth = 1
        NSColor(white: 0.6, alpha: 0.55).setStroke()
        border.stroke()

        if isSelected {
            let ring = NSBezierPath(ovalIn: bounds.insetBy(dx: 0.5, dy: 0.5))
            ring.lineWidth = 1.6
            NSColor.white.setStroke()
            ring.stroke()
        }
    }

    override func mouseDown(with event: NSEvent) {
        onSelect?(index)
    }
}

// MARK: - 拖动手柄

final class GripView: NSView {
    var onDrag: ((NSEvent) -> Void)?

    init() {
        super.init(frame: .zero)
        translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            widthAnchor.constraint(equalToConstant: 14),
            heightAnchor.constraint(equalToConstant: 24)
        ])
    }

    required init?(coder: NSCoder) { fatalError("init(coder:) has not been implemented") }

    override func draw(_ dirtyRect: NSRect) {
        let dot = NSColor(white: 0.75, alpha: 0.85)
        dot.setFill()
        for col in 0..<2 {
            for row in 0..<3 {
                let rect = CGRect(x: 4 + CGFloat(col) * 5 - 1,
                                  y: 5 + CGFloat(row) * 6 - 1,
                                  width: 2.2, height: 2.2)
                NSBezierPath(ovalIn: rect).fill()
            }
        }
    }

    override func mouseDown(with event: NSEvent) {
        onDrag?(event)
    }
}

// MARK: - 工具栏面板

final class ToolbarPanel: NSPanel {
    var onAction: ((ToolbarAction) -> Void)?
    var onColorSelected: ((Int) -> Void)?
    var onWidthChanged: ((CGFloat) -> Void)?
    var onWidthStepped: ((Int) -> Void)?
    var onCollapsedChanged: ((Bool) -> Void)?
    var onPositionChanged: (() -> Void)?
    var hasInkProvider: (() -> Bool)?

    private let model: AppModel
    private let stack = NSStackView()
    private let capsule = StatusCapsuleView()
    private let grip = GripView()
    private let slider = NSSlider()
    private let valueLabel = NSTextField(labelWithString: "6")
    private let mouseDot = NSView()

    private let penButton: NSButton
    private let eraserButton: NSButton
    private let undoButton: NSButton
    private let redoButton: NSButton
    private let clearButton: NSButton
    private let mouseButton: NSButton
    private let collapseButton: NSButton
    private let quitButton: NSButton

    private var swatches: [ColorSwatchView] = []
    private var separators: [NSView] = []
    /// 收起时隐藏的控件（保留手柄、胶囊和展开按钮）。
    private var expandableControls: [NSView] = []
    private(set) var collapsed = false

    init(model: AppModel) {
        self.model = model
        penButton = NSButton()
        eraserButton = NSButton()
        undoButton = NSButton()
        redoButton = NSButton()
        clearButton = NSButton()
        mouseButton = NSButton()
        collapseButton = NSButton()
        quitButton = NSButton()

        super.init(contentRect: NSRect(x: 0, y: 0, width: 640, height: 48),
                   styleMask: [.borderless, .nonactivatingPanel],
                   backing: .buffered, defer: false)

        isFloatingPanel = true
        level = NSWindow.Level(rawValue: NSWindow.Level.screenSaver.rawValue + 1)
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        isOpaque = false
        backgroundColor = .clear
        hasShadow = true
        isReleasedWhenClosed = false
        hidesOnDeactivate = false
        isExcludedFromWindowsMenu = true

        setUpControls()
    }

    /// AppDelegate 在读完设置后调用；nil 表示用默认位置。
    func applyOrigin(_ origin: NSPoint?) {
        if let origin = origin, origin.x.isFinite, origin.y.isFinite {
            setFrameOrigin(origin)
        } else {
            defaultCenterPosition()
        }
    }

    private func defaultCenterPosition() {
        guard let screen = NSScreen.main else { return }
        let vf = screen.visibleFrame
        setFrameOrigin(NSPoint(x: vf.midX - frame.width / 2, y: vf.minY + 24))
    }

    func resetPosition() {
        defaultCenterPosition()
        onPositionChanged?()
    }

    // MARK: 构建 UI

    private func setUpControls() {
        let shell = NSVisualEffectView(frame: NSRect(x: 0, y: 0, width: 640, height: 48))
        shell.material = .hudWindow
        shell.blendingMode = .behindWindow
        shell.state = .active
        shell.autoresizingMask = [.width, .height]
        shell.wantsLayer = true
        shell.layer?.cornerRadius = 14
        shell.layer?.masksToBounds = true

        stack.orientation = .horizontal
        stack.alignment = .centerY
        stack.distribution = .gravityAreas
        stack.spacing = 6
        stack.translatesAutoresizingMaskIntoConstraints = false
        shell.addSubview(stack)
        NSLayoutConstraint.activate([
            stack.leadingAnchor.constraint(equalTo: shell.leadingAnchor, constant: 10),
            stack.trailingAnchor.constraint(equalTo: shell.trailingAnchor, constant: -10),
            stack.centerYAnchor.constraint(equalTo: shell.centerYAnchor)
        ])
        contentView = shell

        configureButton(penButton, icon: ToolbarIcons.pen, tip: "画笔（E）", action: #selector(penClicked(_:)), toggle: true)
        configureButton(eraserButton, icon: ToolbarIcons.eraserPixel,
                       tip: "橡皮（E 切换；Shift+E 或 Option+点按换类型）",
                       action: #selector(eraserClicked(_:)), toggle: true)
        configureButton(undoButton, icon: ToolbarIcons.undo, tip: "撤销（⌘Z）", action: #selector(undoClicked(_:)))
        configureButton(redoButton, icon: ToolbarIcons.redo, tip: "重做（⇧⌘Z）", action: #selector(redoClicked(_:)))
        configureButton(clearButton, icon: ToolbarIcons.trash, tip: "清屏（Delete）", action: #selector(clearClicked(_:)))
        configureButton(mouseButton, icon: ToolbarIcons.mouse,
                       tip: "鼠标模式：笔当鼠标用（Control+Option+P）",
                       action: #selector(mouseClicked(_:)), toggle: true)
        configureButton(collapseButton, icon: ToolbarIcons.chevronDown, tip: "收起工具栏", action: #selector(collapseClicked(_:)))
        configureButton(quitButton, icon: ToolbarIcons.close, tip: "退出（Control+Option+Q）", action: #selector(quitClicked(_:)))

        // 鼠标模式琥珀色小圆点
        mouseDot.translatesAutoresizingMaskIntoConstraints = false
        mouseDot.wantsLayer = true
        mouseDot.layer?.cornerRadius = 3.5
        mouseDot.layer?.backgroundColor = NSColor.systemOrange.cgColor
        NSLayoutConstraint.activate([
            mouseDot.widthAnchor.constraint(equalToConstant: 7),
            mouseDot.heightAnchor.constraint(equalToConstant: 7)
        ])

        capsule.onDrag = { [weak self] event in self?.dragWindow(with: event) }
        capsule.onDoubleClick = { [weak self] in self?.onAction?(.mouse) }
        grip.onDrag = { [weak self] event in self?.dragWindow(with: event) }

        slider.translatesAutoresizingMaskIntoConstraints = false
        slider.minValue = Double(ToolWidth.penMin)
        slider.maxValue = Double(ToolWidth.penMax)
        slider.isContinuous = true
        slider.target = self
        slider.action = #selector(sliderChanged(_:))
        slider.toolTip = "当前工具粗细"
        NSLayoutConstraint.activate([
            slider.widthAnchor.constraint(equalToConstant: 96),
            slider.heightAnchor.constraint(equalToConstant: 20)
        ])

        valueLabel.translatesAutoresizingMaskIntoConstraints = false
        valueLabel.font = .monospacedDigitSystemFont(ofSize: 11, weight: .medium)
        valueLabel.textColor = .white
        valueLabel.alignment = .right
        NSLayoutConstraint.activate([
            valueLabel.widthAnchor.constraint(equalToConstant: 26)
        ])

        stack.addArrangedSubview(grip)
        stack.addArrangedSubview(capsule)
        addSeparator()
        stack.addArrangedSubview(penButton)
        stack.addArrangedSubview(eraserButton)
        addSeparator()
        stack.addArrangedSubview(undoButton)
        stack.addArrangedSubview(redoButton)
        stack.addArrangedSubview(clearButton)
        addSeparator()
        // 鼠标按钮外层包一个容器用来放琥珀圆点
        let mouseHolder = NSView()
        mouseHolder.translatesAutoresizingMaskIntoConstraints = false
        mouseButton.translatesAutoresizingMaskIntoConstraints = false
        mouseDot.translatesAutoresizingMaskIntoConstraints = false
        mouseHolder.addSubview(mouseButton)
        mouseHolder.addSubview(mouseDot)
        NSLayoutConstraint.activate([
            mouseHolder.widthAnchor.constraint(equalToConstant: 32),
            mouseHolder.heightAnchor.constraint(equalToConstant: 26),
            mouseButton.leadingAnchor.constraint(equalTo: mouseHolder.leadingAnchor),
            mouseButton.trailingAnchor.constraint(equalTo: mouseHolder.trailingAnchor),
            mouseButton.topAnchor.constraint(equalTo: mouseHolder.topAnchor),
            mouseButton.bottomAnchor.constraint(equalTo: mouseHolder.bottomAnchor),
            mouseDot.trailingAnchor.constraint(equalTo: mouseHolder.trailingAnchor, constant: -2),
            mouseDot.bottomAnchor.constraint(equalTo: mouseHolder.bottomAnchor, constant: -2)
        ])
        stack.addArrangedSubview(mouseHolder)
        stack.addArrangedSubview(collapseButton)
        stack.addArrangedSubview(quitButton)
        expandableControls.append(contentsOf: [penButton, eraserButton, undoButton, redoButton,
                                               clearButton, mouseHolder, quitButton])
        addSeparator()

        for (index, pair) in AnnotationPalette.colors.enumerated() {
            let swatch = ColorSwatchView(index: index, color: pair.0)
            swatch.onSelect = { [weak self] idx in self?.onColorSelected?(idx) }
            swatches.append(swatch)
            stack.addArrangedSubview(swatch)
            expandableControls.append(swatch)
        }
        addSeparator()
        stack.addArrangedSubview(slider)
        stack.addArrangedSubview(valueLabel)
        expandableControls.append(contentsOf: [slider, valueLabel])
    }

    private func addSeparator() {
        let separator = NSView()
        separator.translatesAutoresizingMaskIntoConstraints = false
        separator.wantsLayer = true
        separator.layer?.backgroundColor = NSColor(white: 1, alpha: 0.18).cgColor
        NSLayoutConstraint.activate([
            separator.widthAnchor.constraint(equalToConstant: 1),
            separator.heightAnchor.constraint(equalToConstant: 20)
        ])
        stack.addArrangedSubview(separator)
        separators.append(separator)
        expandableControls.append(separator)
    }

    private func configureButton(_ button: NSButton, icon: NSImage, tip: String,
                                 action: Selector, toggle: Bool = false) {
        button.image = icon
        button.target = self
        button.action = action
        button.bezelStyle = .rounded
        button.imageScaling = .scaleProportionallyDown
        button.toolTip = tip
        button.setButtonType(toggle ? .toggle : .momentaryPushIn)
        button.translatesAutoresizingMaskIntoConstraints = false
        NSLayoutConstraint.activate([
            button.widthAnchor.constraint(equalToConstant: 32),
            button.heightAnchor.constraint(equalToConstant: 26)
        ])
    }

    // MARK: 动作

    private func isOptionClick() -> Bool {
        NSApp.currentEvent?.modifierFlags.contains(.option) == true
    }

    @objc private func penClicked(_ sender: NSButton) { onAction?(.pen) }

    @objc private func eraserClicked(_ sender: NSButton) {
        if isOptionClick() {
            onAction?(.toggleEraserMode)
        } else {
            onAction?(.eraser)
        }
    }

    @objc private func undoClicked(_ sender: NSButton) { onAction?(.undo) }
    @objc private func redoClicked(_ sender: NSButton) { onAction?(.redo) }
    @objc private func clearClicked(_ sender: NSButton) { onAction?(.clear) }
    @objc private func mouseClicked(_ sender: NSButton) { onAction?(.mouse) }
    @objc private func quitClicked(_ sender: NSButton) { onAction?(.quit) }

    @objc private func collapseClicked(_ sender: NSButton) {
        setCollapsed(!collapsed, notify: true)
    }

    @objc private func sliderChanged(_ sender: NSSlider) {
        onWidthChanged?(CGFloat(sender.doubleValue))
    }

    override func scrollWheel(with event: NSEvent) {
        let delta = event.hasPreciseScrollingDeltas ? event.scrollingDeltaY : (event.scrollingDeltaY > 0 ? 1 : -1)
        guard abs(delta) > 0.01 else { return }
        onWidthStepped?(delta > 0 ? 1 : -1)
    }

    // MARK: 拖动

    private func dragWindow(with event: NSEvent) {
        guard let window = window else { return }
        let startLocation = NSEvent.mouseLocation
        let startOrigin = window.frame.origin
        let size = window.frame.size
        NSCursor.closedHand.set()
        defer { NSCursor.arrow.set() }

        while true {
            guard let next = NSApp.nextEvent(matching: [.leftMouseDragged, .leftMouseUp],
                                             until: .distantFuture,
                                             inMode: .eventTracking,
                                             dequeue: true) else { break }
            if next.type == .leftMouseUp { break }
            let location = NSEvent.mouseLocation
            var origin = NSPoint(x: startOrigin.x + (location.x - startLocation.x),
                                 y: startOrigin.y + (location.y - startLocation.y))
            origin = clampToScreens(origin, size: size)
            window.setFrameOrigin(origin)
        }
        onPositionChanged?()
    }

    private func clampToScreens(_ origin: NSPoint, size: NSSize) -> NSPoint {
        let screens = NSScreen.screens
        guard !screens.isEmpty else { return origin }
        var union = screens[0].visibleFrame
        for screen in screens.dropFirst() {
            union = union.union(screen.visibleFrame)
        }
        let x = min(max(origin.x, union.minX), max(union.maxX - size.width, union.minX))
        let y = min(max(origin.y, union.minY), max(union.maxY - size.height, union.minY))
        return NSPoint(x: x, y: y)
    }

    // MARK: 收起 / 展开

    func setCollapsed(_ value: Bool, notify: Bool) {
        guard value != collapsed else { return }
        collapsed = value
        for control in expandableControls {
            control.isHidden = value
        }
        collapseButton.image = value ? ToolbarIcons.chevronUp : ToolbarIcons.chevronDown
        collapseButton.toolTip = value ? "展开工具栏" : "收起工具栏"
        relayoutToFit()
        if notify {
            onCollapsedChanged?(value)
        }
    }

    private func relayoutToFit() {
        guard let shell = contentView else { return }
        shell.layoutSubtreeIfNeeded()
        let fitting = stack.fittingSize
        if fitting.width > 0, fitting.height > 0 {
            setContentSize(NSSize(width: fitting.width + 20, height: fitting.height + 14))
        }
    }

    // MARK: 刷新

    func refresh() {
        let drawing = (model.mode == .drawing)
        penButton.state = (drawing && model.tool == .pen) ? .on : .off
        eraserButton.state = (drawing && model.tool == .eraser) ? .on : .off
        mouseButton.state = (!drawing || model.mouseLock) ? .on : .off
        mouseDot.isHidden = !model.mouseLock

        undoButton.isEnabled = model.history.canUndo
        redoButton.isEnabled = model.history.canRedo
        clearButton.isEnabled = hasInkProvider?() ?? false

        let eraser = (model.tool == .eraser)
        let minV = Double(eraser ? ToolWidth.eraserMin : ToolWidth.penMin)
        let maxV = Double(eraser ? ToolWidth.eraserMax : ToolWidth.penMax)
        if slider.minValue != minV || slider.maxValue != maxV {
            slider.minValue = minV
            slider.maxValue = maxV
        }
        let width = eraser ? model.eraserWidth : model.penWidth
        if abs(slider.doubleValue - Double(width)) > 0.001 {
            slider.doubleValue = Double(width)
        }
        valueLabel.stringValue = "\(Int(width.rounded()))"

        eraserButton.image = (model.eraserMode == .stroke) ? ToolbarIcons.eraserStroke : ToolbarIcons.eraserPixel

        if model.mouseLock {
            capsule.setStatus(text: "鼠标模式", color: NSColor.systemOrange.withAlphaComponent(0.92))
        } else if drawing {
            capsule.setStatus(text: "涂写", color: NSColor.systemGreen.withAlphaComponent(0.9))
        } else {
            capsule.setStatus(text: "穿透", color: NSColor.systemGray.withAlphaComponent(0.9))
        }

        for swatch in swatches {
            swatch.isSelected = (swatch.index == model.penColorIndex)
        }
    }
}
