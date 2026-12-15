import AppKit

protocol AppModelDelegate: AnyObject {
    func appModel(_ model: AppModel, didChangeMode mode: InteractionMode)
    /// 锁定穿透 / 清屏 / 撤销前，要求所有画布结束进行中的手势。
    func appModelDidRequestFinishGestures(_ model: AppModel)
}

/// 全局状态中枢：工具、颜色、粗细、模式与自动切换逻辑。
/// 画布与工具栏都持有它；模式切换通过 delegate 应用到窗口。
final class AppModel {
    weak var delegate: AppModelDelegate?
    /// 任何 UI 可见状态变化时触发（工具栏刷新、光标刷新、设置防抖保存）。
    var onStateChanged: (() -> Void)?

    let history = History()

    private(set) var tool: AnnotationTool = .pen
    private(set) var penColorIndex = 0
    private(set) var penWidth: CGFloat = 6
    private(set) var eraserWidth: CGFloat = 28
    private(set) var eraserMode: EraserMode = .stroke
    private(set) var autoPen = true
    private(set) var mouseLock = false
    private(set) var manualDrawing = false
    private(set) var mode: InteractionMode = .passThrough

    var penColor: NSColor { AnnotationPalette.colors[penColorIndex].0 }

    var currentToolWidth: CGFloat {
        tool == .eraser ? eraserWidth : penWidth
    }

    // MARK: 笔 / 指针活动（驱动自动切换）

    /// 最近一次数位笔（proximity / 落笔 / 拖动）活动的时间戳（单调时钟）。
    private(set) var lastTabletActivity: TimeInterval = 0
    /// 当前有手势按住（笔尖或鼠标键）。
    private(set) var pointerDown = false
    /// 笔在数位板感应区内。
    private(set) var penNear = false

    private var idleItem: DispatchWorkItem?

    private func now() -> TimeInterval { ProcessInfo.processInfo.systemUptime }

    /// 数位笔事件（proximity 或落笔/拖动）。全局监视器和画布本地事件都会调用。
    func noteTabletActivity(enteringProximity: Bool? = nil, down: Bool? = nil) {
        lastTabletActivity = now()
        if enteringProximity == nil || down != nil {
            // 有落笔或移动就说明笔在感应区内（驱动不报 proximity 时兜底）。
            penNear = true
        }
        if let entering = enteringProximity {
            penNear = entering
            if entering {
                idleItem?.cancel()
                // 笔回到感应区：恢复自动切换（Windows 版 proximity-in 清除手动涂写）。
                if autoPen && !mouseLock {
                    manualDrawing = false
                }
            } else {
                scheduleIdleCheck()
            }
        }
        if let down = down {
            pointerDown = down
        }

        // 自动切换：笔活动（proximity 进入、落笔或移动）→ 进入涂写。
        if autoPen && !mouseLock && mode == .passThrough,
           enteringProximity != false, down != false {
            manualDrawing = false
            setMode(.drawing)
        }
        if mode == .drawing && autoPen && !manualDrawing {
            scheduleIdleCheck()
        }
    }

    /// 手势按住 / 抬起（鼠标回退也算）。
    func notePointerState(down: Bool) {
        pointerDown = down
        if mode == .drawing && autoPen && !manualDrawing {
            scheduleIdleCheck()
        }
    }

    /// 物理鼠标 / 触控板活动：在自动涂写模式下切回穿透
    /// （Windows 版低级鼠标钩子的行为；需自动切换开启且非手动涂写）。
    func notePhysicalMouse() {
        guard mode == .drawing, autoPen, !mouseLock, !manualDrawing, !pointerDown else { return }
        // 给「驱动以鼠标模拟笔」的场景留 0.45s 宽限期，避免抬笔重定位就被切走。
        guard now() - lastTabletActivity > 0.45 else { return }
        setMode(.passThrough)
    }

    private func scheduleIdleCheck() {
        idleItem?.cancel()
        let item = DispatchWorkItem { [weak self] in self?.idleTick() }
        idleItem = item
        DispatchQueue.main.asyncAfter(deadline: .now() + 0.16, execute: item)
    }

    private func idleTick() {
        guard mode == .drawing, !mouseLock else { return }
        if pointerDown {
            scheduleIdleCheck()
            return
        }
        guard now() - lastTabletActivity >= 0.15 else {
            scheduleIdleCheck()
            return
        }
        // 手动涂写保持到用户主动退出（与 Windows 版一致）。
        if autoPen && !manualDrawing {
            setMode(.passThrough)
        }
    }

    // MARK: 模式切换

    private func setMode(_ next: InteractionMode) {
        guard next != mode else { return }
        mode = next
        delegate?.appModel(self, didChangeMode: next)
        notify()
    }

    /// 工具栏画笔 / 橡皮按钮（Windows 版 ActivateDrawingTool）。
    func activateTool(_ next: AnnotationTool) {
        if tool != next {
            delegate?.appModelDidRequestFinishGestures(self)
        }
        tool = next
        let penNearby = penNear && (now() - lastTabletActivity < 0.15)
        if penNearby {
            mouseLock = false
            manualDrawing = false
            setMode(.drawing)
        } else if mouseLock || mode != .drawing {
            mouseLock = false
            manualDrawing = true
            setMode(.drawing)
        }
        notify()
    }

    /// 工具栏鼠标按钮 / Control+Option+P（Windows 版 ToggleLockPassThrough）。
    func toggleMouseMode() {
        mouseLock.toggle()
        if mouseLock {
            manualDrawing = false
            delegate?.appModelDidRequestFinishGestures(self)
            setMode(.passThrough)
        } else if autoPen && penNear && now() - lastTabletActivity < 0.15 {
            setMode(.drawing)
        }
        notify()
    }

    // MARK: 工具属性

    func setTool(_ next: AnnotationTool) {
        guard next != tool else { return }
        delegate?.appModelDidRequestFinishGestures(self)
        tool = next
        notify()
    }

    func setPenColor(index: Int) {
        let clamped = min(max(index, 0), AnnotationPalette.colors.count - 1)
        guard clamped != penColorIndex || tool != .pen else { return }
        penColorIndex = clamped
        if tool != .pen {
            delegate?.appModelDidRequestFinishGestures(self)
            tool = .pen
        }
        notify()
    }

    func setPenWidth(_ width: CGFloat) {
        let w = ToolWidth.clampPen(width)
        guard w != penWidth else { return }
        penWidth = w
        notify()
    }

    func setEraserWidth(_ width: CGFloat) {
        let w = ToolWidth.clampEraser(width)
        guard w != eraserWidth else { return }
        eraserWidth = w
        notify()
    }

    /// Shift+E：切换橡皮类型并切到橡皮工具（Windows 版 SetEraserMode）。
    func toggleEraserMode() {
        delegate?.appModelDidRequestFinishGestures(self)
        eraserMode = (eraserMode == .stroke) ? .pixel : .stroke
        tool = .eraser
        notify()
    }

    func setEraserMode(_ mode: EraserMode) {
        guard mode != eraserMode else { return }
        delegate?.appModelDidRequestFinishGestures(self)
        eraserMode = mode
        tool = .eraser
        notify()
    }

    /// [ / ]：按当前工具自适应步长调整粗细。
    func adjustToolWidth(steps: Int) {
        guard steps != 0 else { return }
        let eraser = (tool == .eraser)
        let current = eraser ? eraserWidth : penWidth
        let next = ToolWidth.stepped(eraser: eraser, width: current, steps: steps)
        if eraser {
            setEraserWidth(next)
        } else {
            setPenWidth(next)
        }
    }

    func setAutoPen(_ on: Bool) {
        guard on != autoPen else { return }
        autoPen = on
        if !on {
            // 关闭自动切换：回到穿透，由用户手动进入涂写。
            delegate?.appModelDidRequestFinishGestures(self)
            manualDrawing = false
            setMode(.passThrough)
        }
        notify()
    }

    // MARK: 设置读写

    func apply(settings: AppSettings) {
        penColorIndex = min(max(settings.penColorIndex, 0), AnnotationPalette.colors.count - 1)
        penWidth = ToolWidth.clampPen(CGFloat(settings.penWidth))
        eraserWidth = ToolWidth.clampEraser(CGFloat(settings.eraserWidth))
        if settings.eraserMode == .pixel { eraserMode = .pixel } else { eraserMode = .stroke }
        autoPen = settings.autoPenSwitch
        tool = .pen
        notify()
    }

    func capture(into settings: inout AppSettings) {
        settings.penColorIndex = penColorIndex
        settings.penWidth = Double(penWidth)
        settings.eraserWidth = Double(eraserWidth)
        settings.eraserMode = eraserMode
        settings.autoPenSwitch = autoPen
    }

    func notify() {
        onStateChanged?()
    }
}
