import AppKit

/// 无边框全屏画布窗口：置顶、可加入所有空间、按模式切换鼠标穿透。
final class OverlayWindow: NSWindow {
    init(screen: NSScreen) {
        super.init(contentRect: screen.frame, styleMask: [.borderless],
                   backing: .buffered, defer: false)
        isReleasedWhenClosed = false
        backgroundColor = .clear
        isOpaque = false
        hasShadow = false
        // 等价于 Windows 的 TOPMOST；工具栏再高一级。
        level = NSWindow.Level(rawValue: NSWindow.Level.screenSaver.rawValue)
        collectionBehavior = [.canJoinAllSpaces, .fullScreenAuxiliary, .stationary, .ignoresCycle]
        isExcludedFromWindowsMenu = true
        animationBehavior = .none
        hidesOnDeactivate = false
        // 初始穿透，进入涂写模式时由 AppDelegate 关闭。
        ignoresMouseEvents = true
    }

    override var canBecomeKey: Bool { true }
    override var canBecomeMain: Bool { false }
}
