# Astra Search Mac（独立 macOS 包）

这是 Astra Search 的独立 macOS 版本，不复用 Windows 版的安装目录、设置文件或
`AstraSearch.exe`。Windows 包继续使用 WPF/.NET 10；macOS 包使用独立的
Avalonia/.NET 10 前端和 macOS 系统集成。

## 当前范围

- 独立 macOS 应用包：`Astra Search Mac.app`，Bundle ID
  `com.linfeng.astrasearch.mac`。
- 独立数据目录：`~/Library/Application Support/AstraSearchMac`。
- API Key 写入 macOS Keychain，不写入 `settings.json`。
- 全局快捷键 `⌥⌘A`：在目标应用选中文字后读取选区；首次使用 macOS 会要求
  “辅助功能”权限。
- `框选屏幕`：调用 macOS 原生 `screencapture -i`，截图仅放在临时目录，读取后
  立即删除；首次使用会要求“屏幕录制”权限。
- 云端模型：OpenAI 兼容接口（默认 DeepSeek），支持文字解答和联网解释。
- 网络搜索复用 Windows 版的公开网页检索逻辑；搜索查询脱敏、HTTPS-only、
  来源按公开页面读取。

## 尚未适配

- Windows 版的自定义框选遮罩、悬停 UIA 识别、Windows OCR、监看 Agent、
  MCP、填入、外部 CLI Agent、窗口防截屏等 Windows 专属能力尚未在 macOS
  重新实现。
- 当前图片解答依赖所选模型支持视觉输入；没有本地 Vision OCR 回退。
- 未做 Developer ID 签名和 Apple 公证；Gatekeeper 会提示未知开发者。
- 预构建包目前尚未在真实 Mac 上完成完整运行时验收；全局快捷键、Keychain
  和系统框选需要在目标 Mac 上按权限设置实测。

## 构建

在 Windows 或 macOS 上安装 .NET 10 SDK 后：

```powershell
powershell -ExecutionPolicy Bypass -File macos/build-macos.ps1 -Runtime osx-arm64
```

或：

```bash
dotnet publish macos/AstraSearchMac/AstraSearchMac.csproj -c Release -r osx-arm64 --self-contained true
```

产物在 `publish/macos/`，不会写入 Windows 版的 `publish/win-x64`。

## 运行要求

- macOS 13 或更新版本。
- Apple Silicon：使用 `osx-arm64`；Intel Mac 可改用 `osx-x64`。
- 首次启动需要在系统设置中允许“辅助功能”和“屏幕录制”。
- 未签名包需要在 Finder 中右键“打开”，或由开发者后续用 Developer ID 签名并公证。
