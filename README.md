# Astra Search

作者：凛枫 (Linfeng)

Astra Search 是一款本机优先的选区阅读助手。框选屏幕上的文字后，可以在选区旁完成识别、翻译、解答、追问、复制和持续监看；也可以把当前选区交给用户自行配置的云端模型或外部 Agent 处理。

当前版本：**v1.0.0**

- Windows：WPF / .NET 10，支持 Windows 11 x64。
- macOS：Avalonia / .NET 10，当前提供 Apple Silicon（arm64）预览包。
- 项目地址：<https://github.com/ZC-kf/astra-search>
- 更新地址：<https://github.com/ZC-kf/astra-search/releases/latest>
- 问题反馈：<https://github.com/ZC-kf/astra-search/issues>

## 下载

请从 [Releases](https://github.com/ZC-kf/astra-search/releases/latest) 下载最新文件，并核对 `SHA256SUMS.txt`。

| 平台 | 类型 | 文件名 |
| --- | --- | --- |
| Windows | 安装包 | `AstraSearch-Setup-v1.0.0-win-x64.exe` |
| Windows | 源码包 | `AstraSearch-1.0.0-windows-source.zip` |
| macOS | 安装包 | `AstraSearch-Mac-v1.0.0-osx-arm64.zip` |
| macOS | 源码包 | `AstraSearch-1.0.0-macos-source.zip` |

安装包没有代码签名。Windows 首次运行可能出现 SmartScreen“未知发布者”提示；macOS 首次打开需要右键选择“打开”，或按系统提示处理 Gatekeeper。请只从本仓库的 Releases 页面下载。

## 主要能力

- `Ctrl+Shift+F8` 手动框选；按下快捷键后冻结屏幕，松开鼠标后识别选区文字。
- 解答、翻译、复制、保存、追问都在选区附近完成，不强制跳到主窗口。
- 本地 OCR：RapidOCR / Windows OCR；只有用户明确授权时才使用云端视觉模型。
- 持续监看：跟随窗口、固定区域或仅前台观察，发现稳定变化后生成时间线事件。
- 监看任务可独立选择模型与思考强度；小窗优先避开选区，空间不足时放入选区内并自动降低透明度，支持标题栏拖动。
- 多厂商模型配置：DeepSeek、Kimi、GLM、Qwen、SiliconFlow、火山方舟、混元、千帆、MiniMax、OpenAI、OpenRouter、Groq、xAI、Mistral、Claude、Gemini、Azure OpenAI 和自定义 OpenAI 兼容端点。
- 翻译词库：内置多领域词库，支持导入 TSV / CSV / TXT。
- 外部 Agent / MCP：可连接用户自行配置的 CLI Agent 或本机 MCP Server。
- 可选确认式填入：只写用户确认的可写、非密码单行控件，写入后回读。
- 截图、长图、录屏；默认保存到用户指定目录。
- 主题支持白天 / 夜间；首次启动默认使用夜间主题。

## Windows 安装

1. 下载 `AstraSearch-Setup-v1.0.0-win-x64.exe`。
2. 双击运行安装程序，选择默认目录或自定义目录。
3. 安装完成后可以勾选立即启动和开机自启；卸载程序位于安装目录。
4. 首次启动会打开工作台和新手文档。进入“模型与费用”配置自己的 API Key 后，解答、翻译等云端功能才可用。
5. 未配置模型时，框选、本地 OCR、复制、保存、截图和长图仍可使用。

Windows 安装包自带运行时、VC++ 运行库和 OCR 模型，不需要另外安装 .NET。

## macOS 安装

1. 下载 `AstraSearch-Mac-v1.0.0-osx-arm64.zip` 并解压。
2. 将 `Astra Search Mac.app` 拖入“应用程序”目录。
3. 首次打开如遇 Gatekeeper 提示，右键应用选择“打开”；当前包没有 Developer ID 签名和 Apple 公证。
4. 首次使用全局快捷键需要允许“辅助功能”，系统框选需要允许“屏幕录制”。
5. macOS 版目前支持读取选中文字、系统框选、云端解答和联网解释；Windows 版的本地 OCR、持续监看 Agent、MCP、填入和窗口防截屏尚未移植。

macOS 预构建包面向 Apple Silicon。Intel Mac 可以从源码包使用 `osx-x64` 自行构建，构建方法见 [`macos/README.md`](macos/README.md)。

## 隐私与安全

- Astra Search 本身不收集用户隐私信息，不建立账号体系，不建立用户画像，也不向作者或自有服务器上传屏幕内容、个人信息、剪贴板内容、密钥或使用记录。
- 除用户主动框选、监看或授权处理的内容外，程序不会主动读取其他窗口或后台采集隐私信息。
- 设置、任务、用量、词库以及截图/录屏文件保存在本机；Windows 版 API Key 使用 DPAPI 加密，macOS 版使用 Keychain 保存。
- 只有主动使用解答、翻译、云端 OCR、监看分析、外部 Agent/MCP 等功能时，必要内容才会发送给用户自行配置的模型厂家或第三方服务商。第三方服务商的保存、使用、跨境传输和删除规则由其隐私政策决定，作者无法控制。
- 请勿在未经授权的情况下处理他人隐私、敏感个人信息、身份证件、医疗或金融记录、账号密码、密钥，以及受保密义务约束的内容。使用云端模型前，请阅读服务商隐私政策，并自行进行脱敏和最小化上传。
- 本软件不做反检测、进程隐藏、绕过其他软件风控、反抓包规避或凭证注入，也不提供类似能力。

完整的安全边界和报告方式见 [`SECURITY.md`](SECURITY.md)。

## 免责声明

- 本软件仅供个人学习、研究及合法授权范围内的技术交流使用。
- 严禁将本软件用于违法用途；严禁销售、转售、出租、以营利为目的分发；严禁二次开发后销售或变相收费。本软件不得销售。
- 本软件按“现状”提供，不附带任何明示或默示担保。AI 识别、翻译、解答和监看分析可能产生错误、遗漏或不准确内容，不得作为医疗、法律、金融、安全等专业决策的唯一依据。
- 屏幕捕获、持续监看、模拟点击、填入和录屏可能导致误操作、数据丢失、隐私暴露或第三方服务中断。请先在小范围测试，提前备份重要数据，并仅在有合法权限的范围内使用。
- 在适用法律允许的最大范围内，作者不对因使用或无法使用本软件产生的任何直接、间接、附带、特殊或后果性损失承担责任。因使用者自身不当使用、超出授权范围使用、违反法律法规或第三方条款导致的问题，由使用者自行承担，请勿将责任归咎于作者。
- 如果不同意以上条款，请停止使用并删除本软件。

## 从源码构建

Windows 需要 .NET 10 SDK：

```powershell
dotnet build -c Release
dotnet test -c Release --no-build
dotnet run --project src/AstraSearch.Desktop
```

Windows 安装包：

```powershell
powershell -ExecutionPolicy Bypass -File scripts/build-installer.ps1 -Version 1.0.0
```

macOS 需要 macOS 13+ 和 .NET 10 SDK：

```bash
dotnet publish macos/AstraSearchMac/AstraSearchMac.csproj -c Release -r osx-arm64 --self-contained true
```

在 macOS 上也可以使用：

```bash
bash macos/build-macos.sh osx-arm64 1.0.0
```

产物位于 `publish/macos/`。源码包不包含构建产物、开发日志、内部提示词或开发环境配置。

## 更新与反馈

安装程序的更新检查读取：

<https://api.github.com/repos/ZC-kf/astra-search/releases/latest>

发现问题或有功能建议，请到 [Issues](https://github.com/ZC-kf/astra-search/issues) 提交，并附上：

- 操作系统版本和 Astra Search 版本
- 复现步骤
- 脱敏后的截图或日志
- 是否使用云端模型、外部 Agent 或自定义端点

不要在 Issue 中粘贴 API Key、密码、身份证件、真实姓名、住址或其他敏感信息。

## 支持作者

本软件由个人开发者独立维护。若 Astra Search 对你的学习或工作有帮助，欢迎在项目主页添加 Star、提交问题反馈或提出改进建议，也可以在自愿前提下支持后续维护。任何支持均为自愿行为，不影响软件功能或使用许可。

## 许可证

Astra Search 以 **GNU GPL v3.0 or later**（GPL-3.0-or-later）发布，详见 [`LICENSE`](LICENSE)。再分发本程序或衍生作品时，必须保留作者署名和版权声明。

第三方组件、素材和完整许可证文本见 [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) 与 [`LICENSES/`](LICENSES/)。

作者提供的星鲸/银河和星辰/星轨素材随本项目以 GPL-3.0-or-later 分发；版权归凛枫 (Linfeng) 所有。

## 目录结构

```text
src/AstraSearch.Core        状态、上下文、监看去抖、会话与设置
src/AstraSearch.Providers   OpenAI 兼容 / Anthropic / Gemini / Ollama 等客户端
src/AstraSearch.Windows    Windows 原生抓屏、OCR、热键、UIA、DPAPI
src/AstraSearch.Desktop    WPF 主界面、浮窗、托盘与编排
src/AstraSearch.Mcp        stdio MCP 辅助进程
macos/AstraSearchMac       Avalonia macOS 前端与系统集成
installer/AstraSearch.Setup Windows 安装程序
tests/                     xUnit 测试
```
