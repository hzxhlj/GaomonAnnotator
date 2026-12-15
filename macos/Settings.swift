import AppKit

/// 用户偏好（对应 Windows 版 settings.json；macOS 用 UserDefaults）。
struct AppSettings {
    var toolbarOrigin: NSPoint?
    var toolbarCollapsed = false
    var penColorIndex = 0
    var penWidth: Double = 6
    var eraserWidth: Double = 28
    var eraserMode: EraserMode = .stroke
    var autoPenSwitch = true

    private enum Keys {
        static let toolbarOrigin = "settings.toolbarOrigin"
        static let toolbarCollapsed = "settings.toolbarCollapsed"
        static let penColorIndex = "settings.penColorIndex"
        static let penWidth = "settings.penWidth"
        static let eraserWidth = "settings.eraserWidth"
        static let eraserMode = "settings.eraserMode"
        static let autoPenSwitch = "settings.autoPenSwitch"
    }

    static func load() -> AppSettings {
        let defaults = UserDefaults.standard
        var s = AppSettings()
        if let raw = defaults.string(forKey: Keys.toolbarOrigin) {
            let pt = NSPointFromString(raw)
            if pt.x.isFinite && pt.y.isFinite {
                s.toolbarOrigin = pt
            }
        }
        s.toolbarCollapsed = defaults.bool(forKey: Keys.toolbarCollapsed)
        s.penColorIndex = defaults.object(forKey: Keys.penColorIndex) as? Int ?? 0
        if let w = defaults.object(forKey: Keys.penWidth) as? Double, w.isFinite {
            s.penWidth = w
        }
        if let w = defaults.object(forKey: Keys.eraserWidth) as? Double, w.isFinite {
            s.eraserWidth = w
        }
        if let raw = defaults.string(forKey: Keys.eraserMode), raw == "pixel" {
            s.eraserMode = .pixel
        }
        if defaults.object(forKey: Keys.autoPenSwitch) != nil {
            s.autoPenSwitch = defaults.bool(forKey: Keys.autoPenSwitch)
        }
        return s
    }

    func save() {
        let defaults = UserDefaults.standard
        if let origin = toolbarOrigin {
            defaults.set(NSStringFromPoint(origin), forKey: Keys.toolbarOrigin)
        }
        defaults.set(toolbarCollapsed, forKey: Keys.toolbarCollapsed)
        defaults.set(penColorIndex, forKey: Keys.penColorIndex)
        defaults.set(penWidth, forKey: Keys.penWidth)
        defaults.set(eraserWidth, forKey: Keys.eraserWidth)
        defaults.set(eraserMode == .pixel ? "pixel" : "stroke", forKey: Keys.eraserMode)
        defaults.set(autoPenSwitch, forKey: Keys.autoPenSwitch)
    }
}
