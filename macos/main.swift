import AppKit

let arguments = CommandLine.arguments

if arguments.contains("--check") {
    Diagnostics.run()
    exit(0)
}

if arguments.contains("--self-test") {
    exit(SelfTest.run() ? 0 : 1)
}

// 单实例：同一 .app 只允许跑一个（对应 Windows 版互斥量）。
if let bundleID = Bundle.main.bundleIdentifier,
   NSRunningApplication.runningApplications(withBundleIdentifier: bundleID).count > 1 {
    _ = NSApplication.shared
    let alert = NSAlert()
    alert.messageText = "高漫批注已经在运行了"
    alert.informativeText = "可按 Control+Option+Q 退出，或点菜单栏的铅笔图标打开菜单。"
    alert.alertStyle = .informational
    alert.runModal()
    exit(0)
}

let application = NSApplication.shared
let delegate = AppDelegate()
application.delegate = delegate
application.setActivationPolicy(.accessory)
application.run()
