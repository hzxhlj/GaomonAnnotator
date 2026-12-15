import AppKit
import CoreGraphics

/// `--check`：只读诊断，不创建任何窗口（可在 CI 无头环境运行）。
enum Diagnostics {
    static func run() {
        let version = ProcessInfo.processInfo.operatingSystemVersionString
        var systemInfo = utsname()
        uname(&systemInfo)
        let machine = withUnsafePointer(to: &systemInfo.machine) {
            $0.withMemoryRebound(to: CChar.self, capacity: 1) { String(cString: $0) }
        }

        var displayCount: UInt32 = 0
        var displayIDs = [CGDirectDisplayID](repeating: 0, count: 8)
        let status = CGGetActiveDisplayList(8, &displayIDs, &displayCount)
        let displays = (status == .success) ? Int(displayCount) : 0

        let bundleID = Bundle.main.bundleIdentifier ?? "(bare binary)"
        let monitoring = CGPreflightListenEventAccess() ? "granted" : "denied"
        let settings = AppSettings.load()

        print("GaomonAnnotator --check")
        print("OS=\(version) Arch=\(machine)")
        print("BundleId=\(bundleID)")
        print("Displays=\(displays)")
        print("InputMonitoring=\(monitoring)")
        print("Settings: colorIndex=\(settings.penColorIndex) penWidth=\(settings.penWidth) " +
              "eraserWidth=\(settings.eraserWidth) eraserMode=\(settings.eraserMode.rawValue) " +
              "autoPen=\(settings.autoPenSwitch) toolbarCollapsed=\(settings.toolbarCollapsed) " +
              "toolbarOrigin=\(settings.toolbarOrigin.map { "(\($0.x),\($0.y))" } ?? "default")")
    }
}

/// `--self-test`：直接驱动渲染与历史核心（不依赖窗口服务器），
/// 输出与 Windows 版 `--self-test` 同风格的 PASS/FAIL。
enum SelfTest {
    static func run() -> Bool {
        var failures: [String] = []
        func expect(_ condition: @autoclosure () -> Bool, _ message: String) {
            if !condition() {
                failures.append(message)
            }
        }

        // 1) 粗细公式与步长（与 Windows 版一致）
        let wLow = ToolWidth.strokeWidth(tool: .pen, base: 6, pressure: 0)
        let wHigh = ToolWidth.strokeWidth(tool: .pen, base: 6, pressure: 1)
        expect(wLow < wHigh, "pen width grows with pressure")
        expect(abs(ToolWidth.strokeWidth(tool: .pen, base: 6, pressure: 0.55)
                   - 6 * (0.14 + 1.36 * pow(0.55, 0.85))) < 0.01,
               "pen width formula matches Windows")
        expect(ToolWidth.strokeWidth(tool: .eraser, base: 28, pressure: 1)
               > ToolWidth.strokeWidth(tool: .eraser, base: 28, pressure: 0),
               "eraser width grows with pressure")
        expect(ToolWidth.stepped(eraser: false, width: 6, steps: 1) == 7, "pen step at 6px is 1")
        expect(ToolWidth.stepped(eraser: false, width: 30, steps: 1) == 34, "pen step at 30px is 4")
        expect(ToolWidth.stepped(eraser: true, width: 40, steps: -1) == 36, "eraser step at 40px is 4")

        // 2) 新增 / 撤销 / 重做 / 渲染
        let doc = InkDocument()
        doc.size = CGSize(width: 200, height: 200)
        let history = History()
        doc.onCommit = { history.push($0) }

        doc.beginGesture(x: 50, y: 100, pressure: 0.8, tool: .pen,
                         color: AnnotationPalette.colors[0].0, baseWidth: 6, eraserMode: .stroke)
        doc.appendPoint(x: 150, y: 100, pressure: 0.9)
        doc.finishGesture()
        expect(doc.ops.count == 1, "pen stroke committed")
        expect(history.canUndo, "undo available after stroke")

        let inked = inkCoverage(doc)
        expect(inked > 50, "stroke renders ink (coverage=\(inked))")

        history.undo()
        expect(doc.ops.isEmpty, "undo removes stroke")
        expect(inkCoverage(doc) == 0, "undo clears ink")

        history.redo()
        expect(doc.ops.count == 1, "redo restores stroke")
        expect(inkCoverage(doc) > 50, "redo restores ink")

        // 3) 笔迹橡皮（整条擦除）+ 撤销
        doc.beginGesture(x: 100, y: 100, pressure: 0.5, tool: .eraser,
                         color: .white, baseWidth: 40, eraserMode: .stroke)
        doc.finishGesture()
        expect(doc.ops.isEmpty, "stroke eraser removes whole stroke")
        history.undo()
        expect(doc.ops.count == 1, "undo restores stroke-erased stroke")
        history.undo()
        expect(doc.ops.isEmpty, "second undo removes the committed stroke")
        history.redo()
        expect(doc.ops.count == 1, "first redo restores stroke")
        history.redo()
        expect(doc.ops.isEmpty, "second redo re-applies the stroke eraser")

        // 4) 像素橡皮：追加橡皮笔迹、像素减少、撤销恢复
        let doc2 = InkDocument()
        doc2.size = CGSize(width: 200, height: 200)
        let history2 = History()
        doc2.onCommit = { history2.push($0) }
        doc2.beginGesture(x: 50, y: 100, pressure: 0.8, tool: .pen,
                          color: AnnotationPalette.colors[0].0, baseWidth: 8, eraserMode: .stroke)
        doc2.appendPoint(x: 150, y: 100, pressure: 0.8)
        doc2.finishGesture()
        let before = inkCoverage(doc2)
        expect(before > 50, "baseline stroke inked")

        doc2.beginGesture(x: 100, y: 100, pressure: 1, tool: .eraser,
                          color: .white, baseWidth: 40, eraserMode: .pixel)
        doc2.appendPoint(x: 130, y: 100, pressure: 1)
        doc2.finishGesture()
        expect(doc2.ops.count == 2, "pixel eraser adds an eraser op")
        let after = inkCoverage(doc2)
        expect(after < before, "pixel eraser removes ink (\(before) -> \(after))")

        history2.undo()
        expect(doc2.ops.count == 1, "undo removes eraser op")
        expect(inkCoverage(doc2) == before, "undo pixel eraser restores ink")

        // 5) 清屏 + 撤销清屏
        let clearEntry = doc2.makeClearEntry()
        expect(clearEntry != nil, "clear entry created")
        expect(doc2.ops.isEmpty, "clear empties ops")
        expect(inkCoverage(doc2) == 0, "clear empties ink")
        clearEntry?.undo()
        expect(doc2.ops.count == 1, "undo clear restores stroke")
        expect(inkCoverage(doc2) == before, "undo clear restores ink")

        // 6) 命中测试（笔迹橡皮判定）
        let stroke = StrokeAction(tool: .pen, color: .red, baseWidth: 6)
        stroke.points = [StrokePoint(x: 50, y: 100, pressure: 0.8),
                         StrokePoint(x: 150, y: 100, pressure: 0.8)]
        expect(InkDocument.hitsStroke(stroke, px: 100, py: 103, r: 5), "hit near line")
        expect(!InkDocument.hitsStroke(stroke, px: 100, py: 140, r: 5), "miss far from line")
        expect(!InkDocument.hitsStroke(stroke, px: 185, py: 100, r: 5), "miss beyond endpoint")

        // 7) 竖直笔迹的横向范围（位置校验，与 y 轴方向无关）
        let doc3 = InkDocument()
        doc3.size = CGSize(width: 200, height: 200)
        doc3.beginGesture(x: 50, y: 40, pressure: 0.8, tool: .pen,
                          color: AnnotationPalette.colors[0].0, baseWidth: 6, eraserMode: .stroke)
        doc3.appendPoint(x: 50, y: 160, pressure: 0.8)
        doc3.finishGesture()
        if let range = inkedXRange(doc3) {
            expect(range.lowerBound >= 40 && range.upperBound <= 60,
                   "ink confined to x range around 50 (got \(range))")
        } else {
            failures.append("vertical stroke produced no ink")
        }

        if failures.isEmpty {
            print("SelfTest=PASS coverage=\(inked) strokeOps=\(doc.ops.count)")
            return true
        }
        print("SelfTest=FAIL (\(failures.count) failure(s))")
        for failure in failures {
            print("  - \(failure)")
        }
        return false
    }

    /// 渲染文档并统计不透明像素数。
    private static func inkCoverage(_ doc: InkDocument) -> Int {
        guard let image = doc.makeImage(scale: 1),
              let tiff = image.tiffRepresentation,
              let rep = NSBitmapImageRep(data: tiff) else {
            return -1
        }
        let rawData: UnsafeMutablePointer<UInt8>? = rep.bitmapData
        guard let data = rawData else { return -1 }
        let spp = rep.samplesPerPixel
        guard spp >= 4 else { return -1 }
        let alphaOffset = rep.bitmapFormat.contains(.alphaFirst) ? 0 : 3

        var count = 0
        let width = rep.pixelsWide
        let height = rep.pixelsHigh
        let rowStride = rep.bytesPerRow
        for y in 0..<height {
            for x in 0..<width {
                if data[y * rowStride + x * spp + alphaOffset] > 8 {
                    count += 1
                }
            }
        }
        return count
    }

    /// 渲染文档并返回着墨像素的横向范围。
    private static func inkedXRange(_ doc: InkDocument) -> ClosedRange<Int>? {
        guard let image = doc.makeImage(scale: 1),
              let tiff = image.tiffRepresentation,
              let rep = NSBitmapImageRep(data: tiff) else {
            return nil
        }
        let rawData: UnsafeMutablePointer<UInt8>? = rep.bitmapData
        guard let data = rawData else { return nil }
        let spp = rep.samplesPerPixel
        guard spp >= 4 else { return nil }
        let alphaOffset = rep.bitmapFormat.contains(.alphaFirst) ? 0 : 3

        var minX = Int.max
        var maxX = Int.min
        let width = rep.pixelsWide
        let height = rep.pixelsHigh
        let rowStride = rep.bytesPerRow
        for y in 0..<height {
            for x in 0..<width {
                if data[y * rowStride + x * spp + alphaOffset] > 8 {
                    minX = min(minX, x)
                    maxX = max(maxX, x)
                }
            }
        }
        guard minX <= maxX else { return nil }
        return minX...maxX
    }
}
