import AppKit

/// 全屏透明画布：接收笔 / 鼠标输入，转发给 InkDocument 渲染，
/// 并把笔活动上报给 AppModel 驱动自动穿透切换。
final class CanvasView: NSView {
    weak var model: AppModel?
    let document = InkDocument()

    private var cursorCache: NSCursor?
    private var cursorKey = ""

    override init(frame frameRect: NSRect) {
        super.init(frame: frameRect)
        commonInit()
    }

    required init?(coder: NSCoder) {
        super.init(coder: coder)
        commonInit()
    }

    private func commonInit() {
        wantsLayer = true
        document.onChange = { [weak self] in
            self?.needsDisplay = true
        }
        document.onCommit = { [weak self] entry in
            self?.model?.history.push(entry)
        }
    }

    override var isOpaque: Bool { false }
    override var acceptsFirstResponder: Bool { true }
    override var mouseDownCanMoveWindow: Bool { false }

    // MARK: 输入

    private func isPenEvent(_ event: NSEvent) -> Bool {
        event.pointingDeviceType == .pen || event.pointingDeviceType == .eraser
    }

    private func pressure(of event: NSEvent, pen: Bool) -> CGFloat {
        guard pen, event.pressure > 0 else { return ToolWidth.mouseFallbackPressure }
        return CGFloat(min(max(event.pressure, 0.02), 1))
    }

    override func mouseDown(with event: NSEvent) {
        guard let model = model, model.mode == .drawing else { return }
        let point = convert(event.locationInWindow, from: nil)
        let pen = isPenEvent(event)
        let tool: AnnotationTool = (event.pointingDeviceType == .eraser) ? .eraser : model.tool

        if pen {
            model.noteTabletActivity(down: true)
        } else {
            model.notePointerState(down: true)
            model.notePhysicalMouse()
        }

        document.beginGesture(x: point.x, y: point.y,
                              pressure: pressure(of: event, pen: pen),
                              tool: tool,
                              color: model.penColor,
                              baseWidth: (tool == .eraser) ? model.eraserWidth : model.penWidth,
                              eraserMode: model.eraserMode)
        needsDisplay = true
    }

    override func mouseDragged(with event: NSEvent) {
        guard let model = model, model.mode == .drawing, document.activeGesture != nil else { return }
        let point = convert(event.locationInWindow, from: nil)
        let pen = isPenEvent(event)
        if pen {
            model.noteTabletActivity(down: true)
        } else {
            model.notePointerState(down: true)
        }
        document.appendPoint(x: point.x, y: point.y, pressure: pressure(of: event, pen: pen))
        needsDisplay = true
    }

    override func mouseUp(with event: NSEvent) {
        guard let model = model else { return }
        let pen = isPenEvent(event)
        document.finishGesture()
        if pen {
            model.noteTabletActivity(enteringProximity: nil, down: false)
        } else {
            model.notePointerState(down: false)
        }
        needsDisplay = true
    }

    /// 悬停移动：物理鼠标在涂写模式下移动会切回穿透（等价于 Windows 钩子）。
    override func mouseMoved(with event: NSEvent) {
        guard let model = model, model.mode == .drawing else { return }
        if isPenEvent(event) {
            model.noteTabletActivity()
        } else {
            model.notePhysicalMouse()
        }
    }

    override func scrollWheel(with event: NSEvent) {
        guard let model = model, model.mode == .drawing else { return }
        if isPenEvent(event) {
            model.noteTabletActivity()
        } else {
            model.notePhysicalMouse()
        }
    }

    /// 笔压变化（拖动中）。
    override func pressureChange(with event: NSEvent) {
        guard let model = model, model.mode == .drawing,
              document.activeGesture != nil, isPenEvent(event) else { return }
        let point = convert(event.locationInWindow, from: nil)
        model.noteTabletActivity(down: true)
        document.appendPoint(x: point.x, y: point.y, pressure: pressure(of: event, pen: true))
        needsDisplay = true
    }

    // MARK: 状态

    var hasInk: Bool { document.hasInk }

    /// 结束进行中的手势（撤销 / 清屏 / 锁定穿透前调用）。
    func finishGesture() {
        guard document.activeGesture != nil else { return }
        document.finishGesture()
        needsDisplay = true
    }

    // MARK: 绘制

    override func draw(_ dirtyRect: NSRect) {
        NSColor.clear.setFill()
        NSBezierPath(rect: bounds).fill()
        guard let ctx = NSGraphicsContext.current else { return }
        document.size = bounds.size
        let scale = window?.backingScaleFactor ?? NSScreen.main?.backingScaleFactor ?? 2
        document.draw(into: ctx, scale: scale)
    }

    // MARK: 光标（按真实笔刷尺寸画的圆环，对应 ToolCursorFactory）

    /// 使缓存的笔刷圆环光标失效（下次绘制时按新参数重建）。
    func refreshCursor() {
        window?.invalidateCursorRects(for: self)
    }

    override func resetCursorRects() {
        addCursorRect(bounds, cursor: currentCursor())
    }

    private func currentCursor() -> NSCursor {
        guard let model = model else { return .crosshair }
        let eraser = (model.tool == .eraser)
        let diameter = eraser ? model.eraserWidth : model.penWidth
        let key = "\(eraser)\(model.eraserMode.rawValue)\(diameter)\(model.penColorIndex)"
        if let cached = cursorCache, cursorKey == key {
            return cached
        }
        let cursor = CanvasView.makeRingCursor(eraser: eraser,
                                              strokeEraser: eraser && model.eraserMode == .stroke,
                                              diameter: diameter,
                                              color: model.penColor)
        cursorCache = cursor
        cursorKey = key
        return cursor
    }

    private static func makeRingCursor(eraser: Bool, strokeEraser: Bool,
                                       diameter: CGFloat, color: NSColor) -> NSCursor {
        let d = max(diameter, 6)
        let side = min(max(ceil(d) + 8, 32), 256)
        let ringColor = eraser ? NSColor.white : color
        let rgb = ringColor.usingColorSpace(.sRGB) ?? NSColor.white
        // 对比描边：亮环配暗晕、暗环配亮晕。
        let luminance = rgb.redComponent * 0.299 + rgb.greenComponent * 0.587
            + rgb.blueComponent * 0.114
        let halo = luminance < 0.35
            ? NSColor(white: 1, alpha: 0.78)
            : NSColor(white: 0, alpha: 0.67)

        let image = NSImage(size: NSSize(width: side, height: side), flipped: false) { rect in
            let c = NSPoint(x: rect.midX, y: rect.midY)
            let r = d * 0.5

            let haloPath = NSBezierPath(ovalIn: CGRect(x: c.x - r, y: c.y - r, width: d, height: d))
            haloPath.lineWidth = 3
            halo.setStroke()
            haloPath.stroke()

            let ring = NSBezierPath(ovalIn: CGRect(x: c.x - r, y: c.y - r, width: d, height: d))
            ring.lineWidth = 1.4
            if strokeEraser {
                ring.setLineDash([3, 2], count: 2, phase: 0)
            }
            ringColor.setStroke()
            ring.stroke()

            let dotHalo = NSBezierPath(ovalIn: CGRect(x: c.x - 2, y: c.y - 2, width: 4, height: 4))
            halo.setFill()
            dotHalo.fill()

            let dot = NSBezierPath(ovalIn: CGRect(x: c.x - 1.2, y: c.y - 1.2, width: 2.4, height: 2.4))
            ringColor.setFill()
            dot.fill()
            return true
        }
        return NSCursor(image: image, hotSpot: NSPoint(x: side * 0.5, y: side * 0.5))
    }
}
