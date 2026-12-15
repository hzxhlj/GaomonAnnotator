# macOS 版（原生 AppKit）

这是仓库内 Windows/WinForms 版本的 macOS 对应实现，纯原生 AppKit（Swift），
不依赖 Wintab、Win32 或 .NET。目标系统 macOS 12+，构建产物为 arm64 + x86_64 通用二进制。

## 功能对照

| Windows 版 | macOS 版 |
| --- | --- |
| 全屏透明分层画布 + 鼠标穿透 | 每块屏幕一个透明置顶 `NSWindow`，按模式切换 `ignoresMouseEvents` |
| Wintab 原生压感（白名单） | `NSEvent.pressure` 笔压（变宽笔迹）；驱动不报笔压时退化为固定压力 |
| 笔靠近板子自动进入涂写、抬笔自动穿透 | 全局 `tabletProximity` / 笔事件监视（需「输入监控」授权）+ 150ms 空闲防抖 |
| 物理鼠标移动自动切回穿透 | 全局/本地鼠标事件监视（自动切换开启时生效，抬笔后留 0.45s 宽限期） |
| 画笔 6 色、1–40px，`[` `]` 自适应步长 | 同一套色板与步长规则（`ToolWidth`，与 `CanvasForm.cs` 一致） |
| 橡皮：笔迹橡皮 / 常规橡皮，8–96px | 同两种模式（`Shift+E` 或 Option+点按橡皮按钮切换），同一套步长 |
| 操作历史（新增 / 清屏 / 笔迹橡皮） | 同样的三类历史条目，撤销恢复原层级；跨屏清屏合并为一条 |
| 自绘工具栏 + 二级面板 | 单条浮动工具栏：状态胶囊、画笔/橡皮、撤销/重做/清屏、鼠标模式、收起/退出、色板与粗细滑块 |
| 托盘菜单 | 菜单栏铅笔图标：工具栏显隐、落笔自动涂写、鼠标模式、撤销/重做/清屏、重置位置、输入监控授权、退出 |
| 快捷键 | 见下表（Carbon 全局热键 + 应用内按键监视） |
| settings.json | macOS `UserDefaults`（工具栏位置/收起、色号、笔宽、橡皮宽与模式、自动切换） |
| 单实例互斥量 | 按 Bundle ID 检测，第二个实例弹提示后退出 |
| `--check` / `--self-test` | 同名命令行诊断与自检（CI 里冒烟测试） |

## 快捷键

| 快捷键 | 功能 |
| --- | --- |
| `E` | 画笔 / 橡皮切换 |
| `Shift + E` | 切换橡皮类型（笔迹 / 像素） |
| `[` / `]` | 按当前工具自适应步长调粗细 |
| `1`–`6` | 切换色板颜色 |
| `Control + Option + P` | 切换鼠标模式（全局，Carbon 热键） |
| `Control + Option + Q` | 退出（全局，Carbon 热键） |
| `Command + Z` / `Command + Shift + Z`、`Command + Y` | 撤销 / 重做 |
| `Delete` | 清屏 |
| 鼠标滚轮（工具栏上） | 快速调粗细 |

## 构建

### GitHub Actions（推荐）

- 推送 `macos/**` 或 README 的改动会触发 `Build macOS app` 工作流，
  在 `macos-15-intel` runner 上产出 `GaomonAnnotator-macos-universal` 构建工件（ZIP，保留 30 天）。
- 工作流会先跑 `--check` 与 `--self-test` 冒烟测试，再打包上传。
- 推送 `v*` 标签会触发 `Release macOS app`：构建并把 ZIP 附加到对应的 GitHub Release。

### 本机构建

需要 macOS 12+ 与 Xcode Command Line Tools（提供 `swiftc`）：

```bash
chmod +x macos/build.sh
./macos/build.sh
open macos/build/GaomonAnnotator.app
```

脚本分别编译 arm64 与 x86_64，`lipo` 合并为通用二进制，组装 `.app` 并做 ad-hoc 签名。
首次分发给其他用户仍需 Developer ID 签名与 notarization；本仓库不把 macOS 应用二进制提交进 Git。

## 使用说明

- 菜单栏的铅笔图标：工具栏显隐、落笔自动涂写、鼠标模式、撤销/重做/清屏、重置工具栏位置、退出。
- 工具栏：状态胶囊（穿透 / 涂写 / 鼠标模式）可拖动，双击切换鼠标模式；色板选中带白色外环；
  粗细滑块随当前工具切换量程（画笔 1–40、橡皮 8–96）；收起后只剩胶囊与展开按钮，位置会被记住。
- 默认开启「落笔自动涂写」：笔进入感应区或落笔即捕获屏幕开始涂写，抬笔 / 笔离开约 150ms 后自动恢复穿透；
  涂写中移动物理鼠标（或滚动滚轮）也会切回穿透。关闭自动切换后用工具栏画笔按钮手动进入涂写。
- 批注仅保存在当前运行期间，退出即清除，与 Windows 版一致。

### 权限

- **输入监控**（系统设置 → 隐私与安全性 → 输入监控）：自动落笔切换依赖全局笔 / 鼠标事件监视。
  首次启动（自动切换开启时）系统会弹一次授权提示；也可从菜单栏菜单重新触发。
  未授权时自动切换不生效，但仍可用工具栏画笔按钮手动进入涂写模式。
- **全局热键**（Control+Option+P / Q）走 Carbon `RegisterEventHotKey`，无需额外授权。
- 本应用不录制屏幕、不申请屏幕录制或辅助功能权限。

### 平台差异与已知限制

- Windows 的 Wintab 原生压感、高漫白名单与「启用原生压感」是平台专属功能；
  macOS 版读取 `NSEvent` 笔压，效果取决于数位板 macOS 驱动是否上报 tablet / proximity 事件。
- 驱动完全以鼠标模拟笔（不报 tablet 事件）时：自动落笔无法识别，笔第一次落下的点击可能漏到下层窗口；
  此时关闭「落笔自动涂写」，用工具栏画笔按钮进入涂写即可正常批注。
- 像素橡皮在 macOS 版以「橡皮笔迹」入历史（可撤销），与 Windows 版按位破坏式擦除略有差异、行为更合理。

## 文件说明

| 文件 | 作用 |
| --- | --- |
| `macos/main.swift` | 入口、`--check` / `--self-test`、单实例检测 |
| `macos/AppDelegate.swift` | 窗口 / 工具栏 / 菜单组装、模式切换与焦点还原、事件监视、快捷键 |
| `macos/AppModel.swift` | 全局状态与自动切换状态机（对应 `CanvasForm.cs` 的模式逻辑） |
| `macos/InkDocument.swift` | 笔迹文档、手势、笔迹 / 像素橡皮、操作历史、位图渲染 |
| `macos/CanvasView.swift` | 画布视图：笔 / 鼠标输入、笔压、笔刷圆环光标 |
| `macos/OverlayWindow.swift` | 全屏透明置顶画布窗口 |
| `macos/ToolbarPanel.swift` | 浮动工具栏、矢量图标、状态胶囊、色板与滑块 |
| `macos/HotKeys.swift` | Carbon 全局热键 |
| `macos/Model.swift` / `macos/Settings.swift` | 笔迹模型、色板、粗细规则、历史、UserDefaults |
| `macos/SelfTest.swift` | `--check` / `--self-test` 诊断与自检 |
