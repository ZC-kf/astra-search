# 变更记录

## v1.0.0

首个公开版本。

### Windows

- 全局快捷键框选、冻结画面、本地 RapidOCR / Windows OCR。
- 选区旁的解答、翻译、复制、追问、保存与持续监看。
- 多厂商 OpenAI 兼容模型、Anthropic、Gemini 等提供方配置。
- 监看任务独立模型与思考强度；小窗避让选区、半透明和拖动。
- 截图、长图、录屏、翻译词库、确认式填入与 MCP / 外部 Agent 联动。
- Windows DPAPI 密钥保护与默认窗口捕获保护。

### macOS

- 独立 Avalonia 预览版：读取选中文字、系统框选、云端解答和联网解释。
- Keychain 保存 API Key。
- 配置辅助功能与屏幕录制权限后可用的系统集成。

### 隐私与安装

- 不建立账号、不收集遥测，不向作者或自有服务器回传屏幕内容和使用记录。
- 只有主动使用云端功能时，必要内容才会发送给用户自行配置的模型厂家或第三方服务商。
- Windows 安装器使用独立安装目录和卸载程序；macOS 包为未签名应用包。
- 首次启动默认夜间主题，内置新手文档和正式免责声明。

### 已知限制

- Windows 版当前不支持跨屏矩形、旋转屏、HDR 色彩管理和 ARM64。
- macOS 预构建包面向 Apple Silicon，未做 Developer ID 签名和 Apple 公证；Windows 专属的 OCR、监看 Agent、MCP、填入和窗口防截屏尚未移植。
- 模型识别、翻译和生成内容可能有误，重要信息请人工复核。

完整的运行要求和隐私边界请阅读 [`README.md`](README.md) 与 [`SECURITY.md`](SECURITY.md)。
