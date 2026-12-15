# 高漫 M5 批注（GaomonAnnotator）

一个 Windows 桌面批注工具：数位板落笔即在屏幕上涂写，抬笔自动切回鼠标穿透，配有自绘的分层窗口工具栏和托盘菜单。基于 .NET 10 / WinForms。

## 功能

- 全屏透明画布批注，笔抬起后自动恢复鼠标穿透；物理鼠标移动时也会自动切换
- Wintab 原生压感（高漫设备需通过托盘菜单加入白名单启用），未检测到位板时自动退化为鼠标批注
- 自绘分层窗口工具栏：画笔 / 橡皮、撤销 / 重做 / 清屏、鼠标模式、收起、退出
- 画笔支持 6 色色板与 1–40px 粗细调节；橡皮支持「笔迹橡皮」（整条擦除）与「常规橡皮」（按像素擦除），8–96px
- 工具栏和二级面板支持直接用笔悬停、点击和拖动，不依赖驱动是否模拟鼠标
- 托盘菜单：显示/隐藏工具栏、落笔自动涂写、鼠标模式、重置工具栏位置、启用原生压感、退出
- 设置保存在 `%LOCALAPPDATA%\GaomonAnnotator\settings.json`

## macOS 版本

仓库另附原生 AppKit 实现，核心批注功能面向 macOS 12+。在 Mac 上安装 Xcode Command Line Tools 后运行 `./macos/build.sh`，生成支持 Apple Silicon 与 Intel 的 `macos/build/GaomonAnnotator.app`；GitHub Actions 也会在每次更新 macOS 源码后构建可下载的 ZIP 成品。构建细节、权限说明与平台差异见 [`macos/README.md`](macos/README.md)。Windows 版仍由根目录的 WinForms 项目构建；两端分别使用原生平台 API。

## 快捷键

| 快捷键 | 功能 |
| --- | --- |
| `E` | 画笔 / 橡皮切换 |
| `Shift + E` | 切换橡皮类型 |
| `[` / `]` | 调整当前工具粗细 |
| `Ctrl + Alt + P` | 切换鼠标模式（笔当鼠标用） |
| `Ctrl + Alt + Q` | 退出 |

## 成品下载

`publish/GaomonAnnotator.exe` 是 x64 自包含单文件版（无需安装 .NET 运行时），直接双击即可运行。

也可以从 [GitHub Release v1.0.0](https://github.com/hzxhlj/GaomonAnnotator/releases/tag/v1.0.0) 下载。

- 大小：51,704,074 字节
- SHA-256：`9bb76f593e2eae40797da08d39691b1457ee8540ebbbdabe0ebb1e0e43028a01`

Windows Defender / SmartScreen 可能会对未签名的单文件 exe 报警，选择「更多信息 → 仍要运行」即可。

## 构建

需要 .NET 10 SDK 和 Windows：

```bash
dotnet build GaomonAnnotator.csproj -c Release
```

生成单文件成品（输出到 `publish/`）：

```bash
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=none -o publish
```

自检（输出位板、压感、白名单状态）：

```bash
dotnet run -- --check
dotnet run -- --self-test
```

## 文件说明

| 文件 | 作用 |
| --- | --- |
| `Program.cs` | 入口、单实例检测、自检 |
| `CanvasForm.cs` | 全屏透明画布、笔输入与涂写/穿透切换 |
| `ToolbarForm.cs` / `ToolFlyoutForm.cs` | 工具栏与二级面板（自绘分层窗口） |
| `LayeredSurface.cs` / `UiPaint.cs` | 分层窗口绘制与共用主题、图标 |
| `WintabInterop.cs` / `NativeMethods.cs` | Wintab 压感与 Win32 API 封装 |
| `GaomonWhitelist.cs` | 高漫设备白名单与原生压感启用 |
| `PointerGate.cs` | 笔/鼠标双来源点击去重 |
| `StrokeModel.cs` | 笔迹数据与撤销/重做历史 |
| `AppSettings.cs` | 设置读写 |
| `TrayController.cs` | 托盘图标与右键菜单 |
| `UI_CHANGES.md` | 界面迭代记录（开发备忘） |

> 本项目为个人工具，按「现状」提供，无担保。
