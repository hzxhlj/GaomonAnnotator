import AppKit

/// 文档 = 有序笔迹列表 + 手势状态 + 位图缓存。
/// 不依赖窗口 / NSView，可在 --self-test 里直接驱动。
final class InkDocument {
    /// 逻辑尺寸（pt）。缓存位图按 size × scale 生成。
    var size: CGSize = .zero

    /// 已提交的笔迹（含橡皮笔迹），按时间顺序。
    private(set) var ops: [StrokeAction] = []

    /// 进行中的手势笔迹（画笔或像素橡皮在 begin 时就放进 ops；
    /// 笔迹橡皮不进 ops，只负责移除）。
    private(set) var activeGesture: StrokeAction?
    private(set) var activeIsStrokeErase = false
    private var activeEraseRadius: CGFloat = 0
    private var removedDuringErase: [(index: Int, stroke: StrokeAction)] = []

    var onCommit: ((HistoryEntry) -> Void)?
    var onChange: (() -> Void)?

    private var cache: NSImage?
    private var cacheDirty = true
    private var cachedScale: CGFloat = 0

    var hasInk: Bool { !ops.isEmpty }

    // MARK: 手势

    func beginGesture(x: CGFloat, y: CGFloat, pressure: CGFloat, tool: AnnotationTool,
                      color: NSColor, baseWidth: CGFloat, eraserMode: EraserMode) {
        if activeGesture != nil {
            finishGesture()
        }

        let stroke = StrokeAction(tool: tool, color: color, baseWidth: baseWidth)
        stroke.points.append(StrokePoint(x: x, y: y, pressure: pressure))
        activeGesture = stroke
        activeIsStrokeErase = (tool == .eraser && eraserMode == .stroke)
        removedDuringErase = []

        if activeIsStrokeErase {
            activeEraseRadius = max(3, baseWidth * 0.5)
            eraseAlong(x0: x, y0: y, x1: x, y1: y)
        } else {
            ops.append(stroke)
        }
        onChange?()
    }

    func appendPoint(x: CGFloat, y: CGFloat, pressure: CGFloat) {
        guard let active = activeGesture, let prev = active.points.last else { return }
        let dx = x - prev.x
        let dy = y - prev.y
        // 与 Windows 版一致的去抖：位移太小且压力没变就丢弃。
        if dx * dx + dy * dy < 0.35 && abs(pressure - prev.pressure) < 0.02 {
            return
        }
        active.points.append(StrokePoint(x: x, y: y, pressure: pressure))
        if activeIsStrokeErase {
            eraseAlong(x0: prev.x, y0: prev.y, x1: x, y1: y)
        }
        onChange?()
    }

    func finishGesture() {
        guard let active = activeGesture else { return }
        activeGesture = nil

        if activeIsStrokeErase {
            activeIsStrokeErase = false
            let removed = removedDuringErase
            removedDuringErase = []
            guard !removed.isEmpty else {
                onChange?()
                return
            }
            let entry = HistoryEntry(
                undo: { [weak self] in
                    guard let self = self else { return }
                    for pair in removed.reversed() {
                        self.ops.insert(pair.stroke, at: min(pair.index, self.ops.count))
                    }
                    self.cacheDirty = true
                    self.onChange?()
                },
                redo: { [weak self] in
                    guard let self = self else { return }
                    for pair in removed {
                        self.ops.removeAll { $0 === pair.stroke }
                    }
                    self.cacheDirty = true
                    self.onChange?()
                }
            )
            onCommit?(entry)
            onChange?()
            return
        }

        // 画笔 / 像素橡皮：begin 时已进 ops，提交历史即可。
        guard !active.points.isEmpty else {
            ops.removeAll { $0 === active }
            cacheDirty = true
            onChange?()
            return
        }
        let index = ops.firstIndex(where: { $0 === active }) ?? (ops.count - 1)
        let entry = HistoryEntry(
            undo: { [weak self] in
                guard let self = self else { return }
                self.ops.removeAll { $0 === active }
                self.cacheDirty = true
                self.onChange?()
            },
            redo: { [weak self] in
                guard let self = self else { return }
                self.ops.insert(active, at: min(index, self.ops.count))
                self.cacheDirty = true
                self.onChange?()
            }
        )
        cacheDirty = true
        onCommit?(entry)
        onChange?()
    }

    // MARK: 清屏

    /// 清空文档并返回可撤销的历史条目；空文档返回 nil。
    func makeClearEntry() -> HistoryEntry? {
        guard !ops.isEmpty else { return nil }
        let snapshot = ops
        ops = []
        cacheDirty = true
        onChange?()
        return HistoryEntry(
            undo: { [weak self] in
                guard let self = self else { return }
                self.ops = snapshot
                self.cacheDirty = true
                self.onChange?()
            },
            redo: { [weak self] in
                guard let self = self else { return }
                self.ops = []
                self.cacheDirty = true
                self.onChange?()
            }
        )
    }

    // MARK: 笔迹橡皮（整条擦除）

    /// 从 (x0,y0) 到 (x1,y1) 移除所有被碰到的画笔笔迹（Windows 版 EraseStrokesAlong）。
    func eraseAlong(x0: CGFloat, y0: CGFloat, x1: CGFloat, y1: CGFloat) {
        guard !ops.isEmpty else { return }
        let r = activeEraseRadius
        let dx = x1 - x0
        let dy = y1 - y0
        let len = sqrt(dx * dx + dy * dy)
        let samples = max(1, Int(ceil(len / max(2, r * 0.5))))

        var removedAny = false
        var i = ops.count - 1
        while i >= 0 {
            let stroke = ops[i]
            guard stroke.tool == .pen, !stroke.points.isEmpty else {
                i -= 1
                continue
            }
            var hit = false
            var k = 0
            while k <= samples && !hit {
                let t = CGFloat(k) / CGFloat(samples)
                hit = InkDocument.hitsStroke(stroke, px: x0 + dx * t, py: y0 + dy * t, r: r)
                k += 1
            }
            if hit {
                removedDuringErase.append((index: i, stroke: stroke))
                ops.remove(at: i)
                cacheDirty = true
                removedAny = true
            }
            i -= 1
        }
        if removedAny {
            onChange?()
        }
    }

    /// 笔迹命中测试（Windows 版 HitsStroke / DistSqToSegment）。
    static func hitsStroke(_ stroke: StrokeAction, px: CGFloat, py: CGFloat, r: CGFloat) -> Bool {
        let b = stroke.pointBounds
        guard b != .null else { return false }
        let pad = r + stroke.baseWidth * 0.75 + 1
        if px < b.minX - pad || px > b.maxX + pad || py < b.minY - pad || py > b.maxY + pad {
            return false
        }

        let pts = stroke.points
        if pts.count == 1 {
            let h = ToolWidth.strokeWidth(tool: stroke.tool, base: stroke.baseWidth,
                                          pressure: pts[0].pressure) * 0.5 + r
            let ddx = px - pts[0].x
            let ddy = py - pts[0].y
            return ddx * ddx + ddy * ddy <= h * h
        }

        for i in 1..<pts.count {
            let a = pts[i - 1]
            let c = pts[i]
            let ha = ToolWidth.strokeWidth(tool: stroke.tool, base: stroke.baseWidth, pressure: a.pressure)
            let hc = ToolWidth.strokeWidth(tool: stroke.tool, base: stroke.baseWidth, pressure: c.pressure)
            let h = max(ha, hc) * 0.5 + r
            if distSqToSegment(px, py, ax: a.x, ay: a.y, bx: c.x, by: c.y) <= h * h {
                return true
            }
        }
        return false
    }

    private static func distSqToSegment(_ px: CGFloat, _ py: CGFloat,
                                        ax: CGFloat, ay: CGFloat, bx: CGFloat, by: CGFloat) -> CGFloat {
        let vx = bx - ax
        let vy = by - ay
        let len2 = vx * vx + vy * vy
        var t: CGFloat = 0
        if len2 > 1e-6 {
            t = min(max(((px - ax) * vx + (py - ay) * vy) / len2, 0), 1)
        }
        let qx = ax + vx * t - px
        let qy = ay + vy * t - py
        return qx * qx + qy * qy
    }

    // MARK: 渲染

    /// 把缓存与进行中的手势画进给定上下文（AppKit 坐标，原点左下）。
    func draw(into ctx: NSGraphicsContext, scale: CGFloat) {
        ensureCache(scale: scale)
        if let cache = cache {
            cache.draw(in: CGRect(origin: .zero, size: size))
        }
        guard let active = activeGesture else { return }
        if activeIsStrokeErase {
            return // 笔迹橡皮只移除笔迹，无可见笔画
        }
        let previous = ctx.compositingOperation
        ctx.compositingOperation = (active.tool == .eraser) ? .destinationOut : .sourceOver
        InkDocument.drawStroke(active, in: ctx)
        ctx.compositingOperation = previous
    }

    /// 自检用：渲染出一张位图。
    func makeImage(scale: CGFloat) -> NSImage? {
        ensureCache(scale: scale)
        return cache
    }

    private func ensureCache(scale: CGFloat) {
        guard size.width > 0, size.height > 0 else { return }
        if !cacheDirty, let cache = cache, cachedScale == scale, cache.size == size {
            return
        }

        let pxWide = max(1, Int(size.width * scale))
        let pxHigh = max(1, Int(size.height * scale))
        guard let rep = NSBitmapImageRep(bitmapDataPlanes: nil, pixelsWide: pxWide, pixelsHigh: pxHigh,
                                         bitsPerSample: 8, samplesPerPixel: 4, hasAlpha: true,
                                         isPlanar: false, colorSpaceName: .deviceRGB,
                                         bytesPerRow: 0, bitsPerPixel: 0) else {
            cache = nil
            return
        }
        rep.size = size
        guard let ctx = NSGraphicsContext(bitmapImageRep: rep) else {
            cache = nil
            return
        }

        NSGraphicsContext.saveGraphicsState()
        NSGraphicsContext.current = ctx
        for stroke in ops {
            ctx.compositingOperation = (stroke.tool == .eraser) ? .destinationOut : .sourceOver
            InkDocument.drawStroke(stroke, in: ctx)
        }
        ctx.compositingOperation = .sourceOver
        NSGraphicsContext.restoreGraphicsState()

        let image = NSImage(size: size)
        image.addRepresentation(rep)
        cache = image
        cacheDirty = false
        cachedScale = scale
    }

    /// 画一条笔迹：首点圆点 + 逐段变宽四边形与端点圆（Windows 版绘制模型）。
    static func drawStroke(_ stroke: StrokeAction, in ctx: NSGraphicsContext) {
        guard let first = stroke.points.first else { return }
        let color = stroke.tool == .pen ? stroke.color : NSColor.black
        color.setFill()
        color.setStroke()

        // 首点
        let w0 = ToolWidth.strokeWidth(tool: stroke.tool, base: stroke.baseWidth, pressure: first.pressure)
        let r0 = w0 * 0.5
        NSBezierPath(ovalIn: CGRect(x: first.x - r0, y: first.y - r0, width: w0, height: w0)).fill()

        guard stroke.points.count > 1 else { return }
        for i in 1..<stroke.points.count {
            let a = stroke.points[i - 1]
            let b = stroke.points[i]
            let wa = ToolWidth.strokeWidth(tool: stroke.tool, base: stroke.baseWidth, pressure: a.pressure)
            let wb = ToolWidth.strokeWidth(tool: stroke.tool, base: stroke.baseWidth, pressure: b.pressure)
            let ra = wa * 0.5
            let rb = wb * 0.5

            let dx = b.x - a.x
            let dy = b.y - a.y
            let dist = sqrt(dx * dx + dy * dy)
            if dist > 0.01 && dist > abs(ra - rb) * 0.5 {
                let nx = -dy / dist
                let ny = dx / dist
                let quad = NSBezierPath()
                quad.move(to: CGPoint(x: a.x + nx * ra, y: a.y + ny * ra))
                quad.line(to: CGPoint(x: b.x + nx * rb, y: b.y + ny * rb))
                quad.line(to: CGPoint(x: b.x - nx * rb, y: b.y - ny * rb))
                quad.line(to: CGPoint(x: a.x - nx * ra, y: a.y - ny * ra))
                quad.close()
                quad.fill()
            }
            NSBezierPath(ovalIn: CGRect(x: b.x - rb, y: b.y - rb, width: wb, height: wb)).fill()
        }
    }
}
