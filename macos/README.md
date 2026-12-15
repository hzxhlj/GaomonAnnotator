# macOS 版（原生 AppKit）

这是与仓库内 Windows/WinForms 版本并行的 macOS 原生实现。核心批注流程保留：透明置顶画布、鼠标/数位笔绘制、画笔与橡皮、撤销/重做/清屏、颜色和粗细、菜单栏控制、快捷键以及工具栏位置/粗细设置。使用 AppKit，不依赖 Wintab、Win32 或 Windows .NET 桌面组件。

## 构建

需要 macOS 12 或更新版本、Xcode Command Line Tools（提供 `swiftc`）：

```bash
chmod +x macos/build.sh
./macos/build.sh
open macos/build/GaomonAnnotator.app
```

脚本会分别构建 Apple Silicon（arm64）和 Intel（x86_64）版本，并合并为通用二进制，生成 `macos/build/GaomonAnnotator.app`，再进行本机 ad-hoc 签名。GitHub Actions 也会在 macOS runner 上构建同一通用版本；每次推送相关源码后，可在 Actions 的 `Build macOS app` 运行记录中下载 `GaomonAnnotator-macos-universal` ZIP 成品。首次分发给其他用户仍需 Developer ID 签名及 notarization；本仓库不会把 macOS 应用二进制提交进 Git。

## 使用说明

- 菜单栏的铅笔图标可打开工具栏或退出应用。
- 工具栏支持画笔、橡皮、鼠标模式、撤销、重做、清空、六色调色板及 1–40px 粗细调节；工具栏可拖动，位置与画笔粗细保存在 macOS `UserDefaults`。
- 默认开启“落笔绘制”：识别到数位笔进入 proximity 时恢复画笔模式，笔抬起后切回鼠标穿透。不同厂商的 macOS 数位板驱动对 AppKit proximity/pressure 事件支持不一；若驱动不提供这些事件，可关闭自动切换并手动选择画笔模式。未提供 Wintab 专属压力驱动/厂商白名单功能。
- `E` 切换画笔/橡皮，`[` / `]` 调整粗细，`Control + Option + P` 切换鼠标/绘制模式，`Control + Option + Q` 退出。全局快捷键受 macOS 隐私权限与系统策略限制；如系统提示，请在“系统设置 → 隐私与安全性 → 辅助功能”允许应用。应用不录制屏幕，也不申请屏幕录制权限。
- 批注仅保存在当前运行期间，退出应用后画布内容会清除，与 Windows 版一致。

## 平台实现差异

Windows 的 Wintab 原生压感、Gaomon 白名单和 Windows 托盘/分层窗口 API 是平台专属功能，macOS 版使用 AppKit 的数位笔事件和菜单栏状态项实现对应流程。请在目标数位板及其 macOS 驱动上验证压力与 proximity 行为。
