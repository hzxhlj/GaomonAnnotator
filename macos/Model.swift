import AppKit

// MARK: - 基础枚举（对应 Windows 版 StrokeModel.cs）

enum AnnotationTool {
    case pen
    case eraser
}

/// 橡皮行为：stroke 整条擦除，pixel 按像素擦除。
enum EraserMode: String {
    case pixel
    case stroke
}

enum InteractionMode {
    case passThrough // 抬笔 / 穿透：鼠标控制桌面
    case drawing     // 涂写：画布捕获笔和鼠标
}

struct StrokePoint {
    var x: CGFloat
    var y: CGFloat
    var pressure: CGFloat
}

/// 一条笔迹（画笔或橡皮）。橡皮笔迹按时间顺序混在文档里，
/// 渲染时用 destinationOut 合成擦掉下方像素 —— 与 Windows 版
/// 「橡皮笔迹入历史、按序重放」的模型一致。
final class StrokeAction {
    let tool: AnnotationTool
    let color: NSColor
    let baseWidth: CGFloat
    var points: [StrokePoint] = []

    private var cachedBounds: CGRect = .null
    private var cachedCount = -1

    init(tool: AnnotationTool, color: NSColor, baseWidth: CGFloat) {
        self.tool = tool
        self.color = color
        self.baseWidth = baseWidth
    }

    /// 中线点的包围盒（缓存，直到点数变化）。
    var pointBounds: CGRect {
        if cachedCount == points.count { return cachedBounds }
        if points.isEmpty {
            cachedBounds = .null
        } else {
            var minX = CGFloat.greatestFiniteMagnitude
            var minY = CGFloat.greatestFiniteMagnitude
            var maxX = -CGFloat.greatestFiniteMagnitude
            var maxY = -CGFloat.greatestFiniteMagnitude
            for p in points {
                if p.x < minX { minX = p.x }
                if p.y < minY { minY = p.y }
                if p.x > maxX { maxX = p.x }
                if p.y > maxY { maxY = p.y }
            }
            cachedBounds = CGRect(x: minX, y: minY, width: maxX - minX, height: maxY - minY)
        }
        cachedCount = points.count
        return cachedBounds
    }
}

// MARK: - 色板（对应 Windows 版 AnnotationPalette）

enum AnnotationPalette {
    static let colors: [(NSColor, String)] = [
        (NSColor(srgbRed: 239.0 / 255.0, green: 68.0 / 255.0, blue: 68.0 / 255.0, alpha: 1), "红"),
        (NSColor(srgbRed: 245.0 / 255.0, green: 158.0 / 255.0, blue: 11.0 / 255.0, alpha: 1), "橙"),
        (NSColor(srgbRed: 34.0 / 255.0, green: 197.0 / 255.0, blue: 94.0 / 255.0, alpha: 1), "绿"),
        (NSColor(srgbRed: 59.0 / 255.0, green: 130.0 / 255.0, blue: 246.0 / 255.0, alpha: 1), "蓝"),
        (NSColor(srgbRed: 248.0 / 255.0, green: 250.0 / 255.0, blue: 252.0 / 255.0, alpha: 1), "白"),
        (NSColor(srgbRed: 17.0 / 255.0, green: 24.0 / 255.0, blue: 39.0 / 255.0, alpha: 1), "黑")
    ]
}

// MARK: - 粗细规则（对应 Windows 版 CanvasForm 的 WidthStep / ComputeStrokeWidth）

enum ToolWidth {
    static let penMin: CGFloat = 1
    static let penMax: CGFloat = 40
    static let penStep: CGFloat = 1
    static let eraserMin: CGFloat = 8
    static let eraserMax: CGFloat = 96
    static let eraserStep: CGFloat = 2

    /// 鼠标回退时使用的固定压力，与 Windows 版一致。
    static let mouseFallbackPressure: CGFloat = 0.55

    static func strokeWidth(tool: AnnotationTool, base: CGFloat, pressure: CGFloat) -> CGFloat {
        let p = min(max(pressure, 0), 1)
        if tool == .eraser {
            return base * (0.45 + 0.85 * p)
        }
        return max(1.0, base * (0.14 + 1.36 * CGFloat(pow(Double(p), 0.85))))
    }

    /// 自适应步长：画笔 8px 以下 1px、8–20px 2px、20px 以上 4px；
    /// 橡皮 32px 以下 4px、以上 8px。
    static func step(eraser: Bool, width: CGFloat) -> CGFloat {
        if eraser {
            return width < 32 ? 4 : 8
        }
        if width < 8 { return 1 }
        if width < 20 { return 2 }
        return 4
    }

    static func stepped(eraser: Bool, width: CGFloat, steps: Int) -> CGFloat {
        var w = width
        let count = abs(steps)
        for _ in 0..<count {
            if steps > 0 {
                w += step(eraser: eraser, width: w)
            } else {
                w -= step(eraser: eraser, width: w - 0.01)
            }
        }
        return w
    }

    static func clampPen(_ w: CGFloat) -> CGFloat { min(max(w, penMin), penMax) }
    static func clampEraser(_ w: CGFloat) -> CGFloat { min(max(w, eraserMin), eraserMax) }
}

// MARK: - 操作历史（对应 Windows 版 HistoryOp）

final class HistoryEntry {
    private let undoBlock: () -> Void
    private let redoBlock: () -> Void

    init(undo: @escaping () -> Void, redo: @escaping () -> Void) {
        self.undoBlock = undo
        self.redoBlock = redo
    }

    func undo() { undoBlock() }
    func redo() { redoBlock() }

    /// 把多个画布的操作合成一个（清屏跨屏时用）。
    static func combine(_ entries: [HistoryEntry]) -> HistoryEntry {
        HistoryEntry(
            undo: { for e in entries.reversed() { e.undo() } },
            redo: { for e in entries { e.redo() } }
        )
    }
}

final class History {
    private(set) var undoStack: [HistoryEntry] = []
    private(set) var redoStack: [HistoryEntry] = []
    var onChanged: (() -> Void)?

    var canUndo: Bool { !undoStack.isEmpty }
    var canRedo: Bool { !redoStack.isEmpty }

    func push(_ entry: HistoryEntry) {
        undoStack.append(entry)
        redoStack.removeAll()
        onChanged?()
    }

    func undo() {
        guard let entry = undoStack.popLast() else { return }
        entry.undo()
        redoStack.append(entry)
        onChanged?()
    }

    func redo() {
        guard let entry = redoStack.popLast() else { return }
        entry.redo()
        undoStack.append(entry)
        onChanged?()
    }
}
