// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) 2026 凛枫 (Linfeng)
// This file is part of Astra Search.
// Astra Search is free software: you can redistribute it and/or modify it
// under the terms of the GNU General Public License as published by the Free
// Software Foundation, either version 3 of the License, or (at your option)
// any later version.
// Distribution of this program or derivative works must retain this copyright
// and author attribution notice.
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace AstraSearch.Desktop.Dialogs;

/// <summary>
/// Offline, in-app documentation reader. It intentionally keeps the same
/// visual language as the settings surface so the help entry from About does
/// not feel like a separate application.
/// </summary>
public enum DocsMode { Usage, Technical, Licenses }

public partial class DocsWindow : Window
{
    public sealed record DocImage(string Resource, string Caption);
    public sealed record DocSection(string Title, string Lead, string Body, DocImage[]? Images = null);

    private static readonly DocSection[] UsageSections =
    [
        new(
            "免责声明与风险提示",
            "请在使用前完整阅读本页。继续使用即表示你已理解并同意以下条款。",
            """
            ## 使用范围
            - 本软件仅供个人学习、研究及合法授权范围内的技术交流使用。
            - 严禁将本软件用于任何违法用途；严禁销售、转售、出租、以营利为目的分发；严禁二次开发后销售或变相收费。本软件不得销售。
            - 使用本软件即表示你已理解并同意以上条款。如不同意，请立即停止使用并删除本软件。

            ## 风险提示
            - 本软件按“现状”提供，不附带任何明示或默示担保，包括但不限于适销性、特定用途适用性和不侵权保证。
            - AI 识别、翻译、解答和监看分析可能产生错误、遗漏或不准确内容，不得作为医疗、法律、金融、安全等专业决策的唯一依据；重要内容请人工复核。
            - 屏幕捕获、持续监看、模拟点击、填入和录屏可能导致误操作、数据丢失、隐私暴露或第三方服务中断。请先在小范围测试，提前备份重要数据，并仅在你拥有合法权限的范围内使用。
            - 你应自行确认目标软件的服务条款、单位制度和当地法律法规。因违反规定产生的后果由使用者承担。
            - 使用云端模型、外部 Agent 或 MCP 工具会产生费用、网络请求和第三方数据处理风险；请自行评估，并设置预算与访问权限。

            ## 责任限制
            - 在适用法律允许的最大范围内，作者不对因使用或无法使用本软件而产生的任何直接、间接、附带、特殊或后果性损失承担责任，包括但不限于数据丢失、业务中断、费用支出、账号受限、名誉损害或法律责任。
            - 因使用者自身不当使用、超出授权范围使用、违反法律法规或第三方条款导致的问题，由使用者自行承担；请勿将责任归咎于作者。
            - 本软件不是杀毒软件、匿名工具或安全审计工具，不能替代专业安全评估。

            ## 隐私说明
            - 本软件不会主动获取、收集或留存任何与当前操作无关的用户隐私信息；采用本机优先设计，不建立账号体系，不向作者或自有服务器回传你的个人信息、屏幕内容、剪贴板内容、密钥或使用记录。
            - 除你主动框选、监看或授权处理的内容外，本软件不会主动读取其他窗口或后台采集隐私信息。
            - 应用设置、任务、用量、词库以及截图和录屏文件保存在本机；API Key 使用 Windows DPAPI 加密，只有当前 Windows 用户可解密。
            - 当你主动使用解答、翻译、云端 OCR、监看分析、外部 Agent、MCP 或更新检查时，完成该功能所需的选区截图、OCR 文本、提示词、上下文和请求参数，可能会发送给你自行配置的模型厂家或第三方服务商。该等数据的上传、保存、使用、跨境传输和删除规则由相应服务商决定，作者无法控制，也不对其隐私保护水平作出承诺。
            - 请勿在未经授权的情况下处理他人隐私、敏感个人信息、身份证件、医疗或金融记录、账号密码、密钥，以及受保密义务约束的内容。使用第三方模型前，请阅读其隐私政策，并自行采取脱敏、最小化上传和访问控制措施。
            - 如你不接受上述风险或隐私处理方式，请停止使用本软件。

            ## 支持作者
            本软件由个人开发者独立维护。若 Astra Search 对你的学习或工作有帮助，欢迎在项目主页添加 Star、提交问题反馈或提出改进建议，也可以在自愿前提下支持后续维护。任何支持均为自愿行为，不影响软件功能或使用许可。
            """
        ),
        new(
            "功能总览与注意事项",
            "先了解每个入口能做什么，再决定何时使用。",
            """
            ## 能看到什么
            - 框选：按设置中的手动快捷键，在屏幕任意位置拖出一个区域。
            - 解答：理解选区内容，给出结论、步骤或解释。
            - 翻译：按整句上下文翻译，并尽量保持原文行位置。
            - 追问：解答完成后，围绕同一选区继续提问；答案追加在原答案下方。
            - 复制：复制原文，或右键选择复制当前视图/原图/答案图片。
            - 保存：把当前视图、原图、答案或导出内容保存为文件。
            - 持续监看：持续观察固定区域或跟随窗口，发现变化后给出提示。
            - 翻译词库：为专业词指定固定译法，减少术语前后不一致。
            - 截图、长图与录屏：保存纯目标画面，或记录一段区域操作；保存目录可在“常规 → 截图与录屏”统一设置。
            - 外部 Agent：让 Hermes、Claude Code 等外部工具通过 MCP 调用 Astra，或让 Astra 调用外部 MCP 工具。

            ## 使用前注意
            - 所有 AI 功能都使用“模型与费用”里的当前云端模型；没有配置 Key 时会明确提示。
            - 本地 OCR 不上传图片；云端 OCR 只有在你勾选图片授权后才会发送选区截图。
            - 第一次使用某个云端模型或改变端点/模型/Key 后，可能需要重新确认授权。
            - 快捷键和组合触发可以全部关闭；此时仍可从工作台点击“开始框选”。
            - 填入功能只写白名单输入框，不按回车、不点击目标应用按钮；写入后会回读校验。
            - 如果内容包含敏感信息，发送前先确认选区和图片授权范围。

            ## 结果怎么选
            - 叠加：最直观，适合短答案和行内翻译。
            - 对照：保留原图副本，适合核对译文与原句。
            - 小窗：适合长答案，不遮挡原选区。
            """,
            [
                new DocImage("01-home.png", "图 1 · 工作台：当前快捷键、模型状态、最近选区和开始框选都在第一屏。")
            ]),

        new(
            "快速开始",
            "从框选到拿到答案，通常只需要三个动作。",
            """
            ## 1. 启动与框选
            - 启动 Astra Search 后，程序默认驻留在系统托盘，不占用主窗口。
            - 按你设置的快捷键（默认 Ctrl+Shift+F8）进入框选模式；屏幕会先定格，再用鼠标拖出一个区域。
            - 松开鼠标后，选区旁会出现功能条。识别结果、答案和翻译都留在选区附近。
            - 按 Esc 随时退出框选、答案或翻译叠加。

            ## 2. 看结果
            - 解答：功能条上的“解答”会在选区外生成答案卡片；答案较长时卡片可滚动。
            - 翻译：功能条上的“翻译”会把译文放回选区，尽量按原文行位置和字号显示。
            - 复制：先复制选区文字，或右键“复制”选择图片。
            - 追问：解答完成后，“解答”会变成“追问”，在原答案下继续追加。

            ## 3. 托盘与退出
            - 单击托盘图标可以打开工作台；关闭主窗口默认只是隐藏到托盘。
            - 托盘菜单可以切换默认结果呈现、打开设置和退出程序。
            """,
            [
                new DocImage("11-selection-toolbar.png", "图 2 · 真实框选后的功能条；截图来自 Astra 的实际选区流程。")
            ]),

        new(
            "第一次打开与初始化",
            "安装完成后，照这个顺序做一次，就能把 Astra 配到可用状态。",
            """
            ## 先读这一页
            - 第一次启动 Astra 会直接打开工作台，同时打开本新手文档；关闭文档不会弹出任何教学遮罩，也不会锁住界面。
            - 以后可在“设置 → 关于 → 新手文档”重复打开。文档离线随软件提供，不依赖浏览器。
            - 建议顺序：确认界面 → 配置模型 → 选择识别方式 → 设置快捷键 → 做一次真实框选 → 再按需开启进阶功能。

            ## 1. 认识三个入口
            - 工作台：显示当前快捷键、当前模型、最近选区和“开始框选”。没有配置模型时也能使用本地框选、OCR、复制和保存。
            - 应用设置：左侧 01–07 页分别管理常规、外观、模型、外部 Agent、识别与隐私、翻译词库和关于。
            - 系统托盘：关闭工作台只会隐藏到托盘，Astra 仍在后台；托盘菜单可以重新打开、切换结果呈现或退出。

            ## 2. 配置模型（需要云端解答/翻译时）
            1. 打开“应用设置 → 模型与费用”。
            2. 点右上角“添加模型”，选择服务商并填写名称、Base URL 和 API Key；官方服务商通常只需 Key。
            3. 程序会检测连通性；失败不会保存。通过后勾选这个 Key 下要用的模型并保存。
            4. 在上方“配置”选择这个 Key，在“默认模型”选择模型，点“应用配置”。每个 Key 会独立保存默认模型和思考程度。
            - 没有 Key 时，顶部显示“未配置模型”，功能栏不会显示任何厂商模型；此时仍可先练习本地框选。
            - Key 使用 Windows DPAPI 保存在本机，不会上传；只在请求时作为认证头发给当前端点。

            ## 3. 选择识别方式
            - “识别与隐私 → 识别引擎”可选 RapidOCR、Windows OCR 或当前视觉模型。
            - RapidOCR 为本地 PP-OCRv5 中文模型，不上传图片；Windows OCR 使用系统语言包；云端视觉模型会发送选区截图，必须先在同意区域勾选图片授权。
            - 日常屏幕文字先用 RapidOCR；极小字、复杂排版或图片文字再尝试 Windows OCR / 云视觉。

            ## 4. 设置快捷键并做第一次框选
            1. 在“常规 → 快捷键”点击快捷键输入框，直接按下组合键；提示冲突就换一个。
            2. 回到工作台，按快捷键，或点“开始框选”。
            3. 屏幕定格后拖出矩形，松开鼠标；选区旁出现功能条。
            4. 先点“复制”验证本地 OCR；配置了模型后再试“解答/搜索”“翻译”和“保存”。
            - 框选、功能条和结果窗口都可以用 Esc 退出；遇到问题先看文档最后的“故障排查”。

            ## 5. 完成检查
            - 工作台显示当前快捷键和模型状态；没有模型时应显示“未配置模型”，不是某个厂商名。
            - “识别与隐私”显示当前识别路径；本机 OCR 不应要求上传图片。
            - 功能栏按钮点击后应有真实响应；无 Key 时云端按钮会提示先配置模型，不会假装成功。
            """,
            [
                new DocImage("02-settings-models.png", "图 3 · 模型与费用：没有 Key 时显示“未配置模型”，从这里添加第一个模型。"),
                new DocImage("08-about.png", "图 4 · 关于页：在“内置文档”卡片打开本手册，可随时重复阅读。")
            ]),
        new(
            "框选与结果排版",
            "结果为什么出现在这里，以及怎样调整。",
            """
            ## 三种结果呈现
            ### 叠加
            翻译会直接覆盖在冻结画面的原文位置；解答会优先放在选区左侧，放不下时依次尝试下方、上方和右侧。叠加模式最适合一边看原文一边看结果。

            ### 对照
            翻译会在选区下方复制一份画面，把译文画在副本上；原始选区保持不动。适合核对原文和译文的对应关系。

            ### 小窗
            结果放在独立小窗中，不改变选区。适合答案较长或需要保留原始画面时使用。

            默认模式在“设置 → 常规 → 默认结果呈现”中修改；托盘菜单的“结果呈现”也可以临时切换。

            ## 译文排版
            - 译文优先按 OCR 的原文行定位；一行原文对应一行译文，避免额外换行。
            - 字号由原文行高换算；如果译文比原文长，会缩小字号以保持在同一行内，不越过选区边界。
            - 模型没有返回可靠行坐标时，会退回整块译文；此时无法保证逐行位置，但仍会限制在选区内。

            ## 选区调整
            框选完成后可以拖动选区边缘的八个手柄调整大小；调整后会重新识别并刷新结果。小窗模式下需要先切换到叠加或对照，才能拖动手柄。
            """,
            [
                new DocImage("11-selection-toolbar.png", "图 5 · 选区调整手柄和功能条；小窗、叠加和对照在“常规”里切换。"), new DocImage("10-result.png", "图 6 · 选区结果页；每次识别和模型结果会保留在当前会话中。")
            ]),

        new(
            "模型、识别与费用",
            "当前模型是谁、每个功能用了谁，以及 OCR 走哪条路径。",
            """
            ## 当前配置与默认模型
            打开“设置 → 模型与费用”。页面顶部会显示当前模型、服务商、端点和 Key 状态。

            翻译、解答、追问、持续监看和“云端 OCR”全部使用这里的当前模型。它们不会回退到内置模型，也不会隐式调用本地模型。没有配置 Key 时，相关操作会明确提示先完成模型设置。

            ## 已配置模型
            “API KEY 管理”列表会按 Key 名称显示已保存的 Key 和模型数量：
            - “当前”表示这个 Key 的模型正在被所有 AI 功能使用。
            - 右侧只读预览显示名称、Base URL、当前模型和已保存模型；点击“编辑模型”可以修改这些配置。
            - “删除模型”会移除该 Key 的模型，并在删除当前 Key 时切换到下一个可用 Key。
            - “已保存”表示 Key 已保存在本机，但尚未设为当前。
            - 没有已保存 Key 时列表显示空状态；点击右上角“添加模型”开始配置。
            选中一个 Key 后，右侧可以点击“编辑模型”重新选择模型；保存后点击“设为当前”即可切换。

            ## 本地 OCR 与云端 OCR
            “设置 → 识别与隐私”显示当前的识别路径：
            - RapidOCR：本地运行 PP-OCRv5 中文模型，不上传图片，适合大多数屏幕文字。
            - Windows OCR：使用系统语言包，本地运行；可在同一页面填写 OCR 语言。
            - 当前视觉模型：把选区截图发送给当前模型，需要先勾选允许上传图片；适合复杂排版或图片中的文字。

            本地 OCR 不消耗模型 Token；云端 OCR 会按当前模型计费，并且只在明确授权后发送图片。

            ## 费用
            功能条显示“今日已用”；每次请求先显示估算 Token，再累加本次费用。价格来自 models.dev 模型目录与实时汇率，实际账单以厂商为准。可在“模型与费用”中修改显示币种和汇率。
            """,
            [
                new DocImage("02-settings-models.png", "图 7 · 模型与费用页；上方是当前配置，下方是功能分配。"),
                new DocImage("03-settings-recognition.png", "图 8 · 识别与隐私页；本地 OCR 不上传图片。")
            ]),

        new(
            "翻译与词库",
            "整句理解、逐行落地，以及专业词一致性。",
            """
            ## 翻译方式
            翻译不是逐字替换。请求会先让模型理解整句和完整选区上下文，再把译文按原文 OCR 行分配回对应位置。这样可以避免把固定搭配、从句和语气拆成生硬的词块。

            目标语言支持简体中文、繁體中文、English、日本語、한국어、Français、Deutsch、Español、Русский、العربية。可以在功能条的翻译按钮上右键选择，或在“设置 → 常规 → 翻译”中设置自动目标。

            ## 词库
            “设置 → 翻译词库”可以开关内置词库，也可以导入自己的 TSV / CSV / TXT：
            - 两列文件按“原文、译文”读取，用于中文或英文目标。
            - 三/四列文件可以声明原文语言和目标语言，例如 `source → target → source_lang → target_lang`，因此可以用于日语、韩语、法语、德语、西班牙语、俄语和阿拉伯语。
            - 专业词命中后，只把相关术语作为上下文发送给当前模型，不会把整个大词库塞进请求。
            - 内置词库包括 ECDICT 英汉、MeSpEn 医学、化学、日常表达、计算机、网络、文书、研究、法律、金融、科学和多国语言表；全部随软件本地分发。

            如果某个专业词翻译不稳定，优先在自定义词库中补充该词的固定译法，再重新翻译。
            """,
            [
                new DocImage("07-settings-glossary.png", "图 9 · 翻译词库页；内置词库和自定义 TSV/CSV 都在这里管理。")
            ]),

        new(
            "快捷键与组合触发",
            "所有快捷键都可以点击后直接按键设置。",
            """
            ## 普通快捷键
            可配置手动框选、自动解答、自动翻译和持续监看四个动作。点击快捷键输入框后直接按下组合键，程序会立即填入并尝试应用；组合键被系统占用时会显示“热键冲突”。

            每个动作右侧都有独立开关。快捷键和组合触发是两条独立入口，可以分别关闭，也可以全部关闭；全部关闭后仍可从工作台点击“开始框选”。

            ## 组合触发
            组合触发的形式是：按住一个键，在两秒内连点另一个键三下。四个动作各自有独立的按住键、连点键和开关。

            点击按住键/连点键输入框后按一次单键即可设置；Esc 取消。默认组合为：
            - 手动框选：Ctrl + Space ×3
            - 自动解答：Ctrl + F8 ×3
            - 自动翻译：Ctrl + F9 ×3
            - 持续监看：Ctrl + F7 ×3
            默认全部关闭，需要时在设置中逐项开启。

            ## 填入确认键
            “填入确认键”只服务于“把答案填入其他软件”的流程，不是常驻全局热键：开始填入后按一次锁定目标输入框，再按一次确认写入并回读。平时不注册，不占用系统热键。
            """,
            [
                new DocImage("04-general-shortcuts.png", "图 10 · 常规页的快捷键区；点击输入框后直接按组合键即可录制。")
            ]),

        new(
            "外观、光标与软件图标",
            "让框选光标、选区线和软件图标保持同一套视觉。",
            """
            ## 光标样式
            打开“应用设置 → 外观”。光标可选“准星”和“星辰”：
            - 准星：白臂黑边、中心朱砂点，适合精确框选。
            - 星辰：紫蓝星芒和光环，适合夜间和展示。
            - 选择后会立即保存；下一次框选和软件图标都会使用对应样式。

            ## 软件图标联动
            - 工作台左上角品牌图标、窗口标题栏/任务栏图标和系统托盘图标会随光标样式切换。
            - 准星使用准星图标；星辰使用星辰图标；夜间主题使用对应的夜间版本。
            - 如果只改了光标而发现图标没变，请关掉旧进程后重启一次；确认没有同时运行两个 Astra 实例。

            ## 选区线
            - “选区线”可选自动、实线、墨线和虚线；自动会跟随当前白天/夜晚主题。
            - 下方的选区外遮罩可以分别设置普通框选和持续监看的颜色、不透明度和模糊。
            - 修改后建议点“试一次框选”，同时检查光标、选区线、功能条和任务栏图标是否一致。
            """,
            [new DocImage("12-cursor-page.png", "图 11 · 光标与选区：准星/星辰选项、实时预览和选区线。选择后软件图标也会同步切换。"), new DocImage("14-star-icon.png", "图 12 · 选择“星辰”后的实际界面：左上角品牌图标、任务栏图标和托盘图标使用星辰版本。")]),

        new(
            "持续监看与外部 Agent",
            "让 Astra 持续看一个区域，或把能力接给外部 Harness。",
            """
            ## 持续监看看什么
            持续监看适合“需要一直盯着、但我还要做别的事”的场景，例如：
            - 等安装、渲染、导出、下载或排队进度结束，完成后提醒你。
            - 盯住聊天、工单、后台或监控面板，出现新消息、报错或状态变化时记录并提示。
            - 跟随一个窗口的固定区域，持续解释变化内容，不反复手动框选。
            - 在明确授权的范围内，让监看 Agent 按目标执行填入、点击或滚动，并在每一步后回读结果。

            监看不是后台偷拍：只有你创建并启动任务、选定区域后才会采样；停止、暂停或关闭小窗都会结束当前运行。

            ## 创建一个监看任务
            1. 打开“持续监看”，点“新建监看”，按提示框选要观察的区域；也可以从已有任务点“重新绑定”更换来源。
            2. 在任务编辑器中填写名称和目标。目标要写成可判断的结果，例如“出现‘已完成’时提醒我”，不要只写“看着它”。
            3. 选择观察方式：跟随来源窗口、固定屏幕区域或整屏；窗口移动时，跟随模式会自动更新区域。
            4. 选择监看模式：只观察、回答、翻译、总结、提醒或执行动作。只观察不会主动调用模型分析，适合先确认区域。
            5. 设置检查间隔、稳定等待、最大轮数、上下文预算和冷却时间。间隔太短会增加费用，太长可能错过短暂状态。
            6. 按需开启截图、控件树、后台模式、多 Agent、技能和外部 Agent。第一次使用建议先用默认值跑一次短任务。
            7. 保存后回到任务库点“开始”；正在运行的任务会出现在顶部的 CURRENT RUN 卡片中。

            ## 模型与思考强度
            - 监看任务可以使用独立模型：在任务编辑器的“模型与思考”中选择模型配置、模型和思考强度；选择“跟随当前模型”时使用设置里的全局模型。
            - 运行中也可以点 CURRENT RUN 卡片或监看小窗上的“模型与思考”随时调整；改动从下一轮分析开始生效，不影响其它页面。
            - 独立模型只影响这个监看任务。解答、翻译和云端 OCR 仍使用“设置 → 模型与费用”里的当前模型。
            - 思考强度越高，通常越擅长复杂判断，但响应更慢、费用更高；简单进度提示用低档，复杂界面分析再用高档。
            - 监看任务使用独立模型时，默认不会复用全局模型的截图授权；需要视觉输入时，请选择全局模型或在设置中重新授权，避免把截图发到你没有确认过的模型。

            ## 运行中怎么干预
            - 小窗顶部的“暂停/继续”可以保留任务和区域，暂时停止采样与分析；“停止”会结束本次运行。
            - 时间线按时间倒序显示每次观察、判断、动作和错误；展开“思考步骤”可以看模型为什么这样做。
            - 底部输入框可以围绕当前画面继续对话，也可以下达“点哪里、填什么、再检查一次”之类的短指令；高风险操作仍受任务开关限制。
            - “立即分析”只处理当前待处理的事件，不改变检查间隔；“截图”“长图”“录屏”保存的是目标区域画面，会先隐藏 Astra 自己的窗口。
            - 达到最大轮数、预算上限或连续错误时，任务会自动停下并保留原因，不会无限重试。

            ## 监看小窗与选区
            - 小窗会优先放在选区右侧、左侧、下方或上方；只有四周都放不下时，才放进选区内部，并自动降低不透明度。
            - 小窗可以拖动标题栏移动。你拖动后，区域更新不会强行把它拉回原位；需要重新自动摆放时，停止后重新开始即可。
            - 执行模拟点击、填入或滚动时，小窗会临时点击穿透，避免挡住目标控件或吞掉动作；动作完成后再恢复交互。
            - 监看区域边框和小窗不会出现在目标区域截图里，也不会改变来源窗口的焦点。

            ## 任务库与结果
            - 任务保存后可以复用、编辑、重新绑定或删除；删除正在运行的任务会先停止监看。
            - 本次运行的时间线只保存在当前会话中，不持久化原始 OCR 正文；需要留档时使用截图、长图或录屏。
            - 每个任务卡片会显示模式、来源窗口、模型和思考强度，方便在开始前确认配置。

            ## 外部 Agent / MCP
            “设置 → 外部 Agent”提供 Hermes、Claude Code 等 Harness 的快捷连接；Astra 既可以把监看能力作为 MCP Server 暴露，也可以作为 MCP Client 调用用户配置的本机 stdio 工具。

            外部工具的参数、命令和工作目录只保存在本机；启动前应确认命令来源可信。外部 Agent 的连接状态、当前选中的 Agent 和可用能力会显示在功能栏和设置页；没有选择 Agent 时，功能栏只显示中性的“Agent”，不会假装已经连接。
            """,
            [
                new DocImage("09-watch.png", "图 13 · 持续监看主页；CURRENT RUN、任务库和模型入口都在这里。"),
                new DocImage("15-watch-editor.png", "图 14 · 监看任务编辑器：目标、来源、模式和模型/思考强度。"),
                new DocImage("16-watch-panel.png", "图 15 · 监看小窗：状态、模型、时间线、对话与截图/录屏入口。"),
                new DocImage("17-watch-model.png", "图 16 · 运行中调整模型与思考强度；只影响当前监看任务。"),
                new DocImage("06-settings-agent.png", "图 17 · 外部 Agent 页；可连接本机 Harness 或配置 MCP。")
            ]),

        new(
            "截图、长图与录屏",
            "保存纯目标画面，而不是 Astra 自己的界面。",
            """
            ## 保存目录
            “设置 → 常规 → 截图与录屏”可以设置统一目录。普通截图、长图、Agent 截图、手动/Agent 录屏，以及图片编辑器的“另存为”都会使用这个目录；留空时回退到 `%LOCALAPPDATA%\AstraSearch\watch-captures`。路径会先做创建和写盘探测。

            ## 普通截图
            监看面板的“截图”会在隐藏 Astra 全部窗口后截取当前监看区域，保存 `shot-*.png`，不包含 Astra 面板、功能条或点击反馈动效。

            ## 长图
            “长图”通过 UIA `ScrollPattern` 或窗口消息滚动，逐帧截取并按垂直重叠拼接。它是 best-effort：嵌套滚动容器、滚动动画、粘性页头可能需要再次点击“长图”继续。

            ## 录屏
            “录屏”按钮开始/停止 MP4 录制，使用本机 ffmpeg `gdigrab`，不阻塞监看和 Agent 动作。若 ffmpeg 不在应用目录或 PATH，录屏会提示缺少依赖。

            ## 虚拟操控
            监看 Agent 的点击、输入和滚动优先走 UI Automation，不支持时回退窗口消息；不会移动用户的物理鼠标，也不使用全局键盘注入。截图前会隐藏 Astra 的反馈动效。
            """,
            [
                new DocImage("01-home.png", "图 18 · 工作台：当前快捷键、模型状态、最近选区和开始框选都在第一屏。")
            ]),

        new(
            "隐私、安全与限制",
            "本机优先；只有你主动使用云端功能时，必要内容才会发给你自行接入的服务商。",
            """
            ## 本机优先与不收集
            - 本软件不会主动获取、收集或留存任何与当前操作无关的用户隐私信息，不建立账号体系，不在后台采集用户隐私，不建立用户画像，也不向作者或自有服务器回传屏幕内容、个人信息、剪贴板内容、密钥或使用记录。
            - 除你主动框选、监看或授权处理的内容外，本软件不会主动读取其他窗口或后台采集隐私信息。
            - 设置、任务、用量、词库以及截图和录屏文件保存在本机；API Key 使用 Windows DPAPI 加密，只有当前 Windows 用户可解密。
            - 本地 OCR、复制、保存、截图和长图可以在完全离线的状态下使用，不经过作者服务器。

            ## 第三方模型与外部服务
            - 只有当你主动使用解答、翻译、云端 OCR、监看分析、外部 Agent、MCP 或更新检查时，程序才会发起对应的网络请求。
            - 可能涉及上传的隐私信息，仅限完成该功能所必需的选区截图、OCR 文本、提示词、上下文和请求参数；接收方是你自行配置的模型厂家或第三方服务商，而不是本软件作者。
            - 第三方服务商的数据保存、使用、跨境传输和删除规则由其隐私政策决定；作者无法控制，也不对其隐私保护水平作出承诺。请在使用前阅读对应服务商的条款，并对敏感内容做脱敏或避免发送。
            - 请勿在未经授权的情况下处理他人隐私、敏感个人信息、身份证件、医疗或金融记录、账号密码、密钥，以及受保密义务约束的内容。

            ## 明确限制
            - 当前版本不支持跨屏矩形、旋转屏、HDR 色彩管理和 ARM64。
            - OCR 对极小字、强反光、低对比度和艺术字体可能识别不准；可在识别设置中切换 Windows OCR 或当前视觉模型。
            - 译文无法保证与原文每个字符宽度完全一致；程序优先保证行结构和选区边界。
            - 不同厂商的模型能力不同；图片输入、思考程度和价格参数以厂商实际支持为准。

            ## 安全边界
            Astra Search 不会实现反检测、进程隐藏、绕过其他软件风控或反抓包规避。请只在你有权处理的屏幕内容上使用。本软件不是杀毒软件、匿名工具或安全审计工具，不能替代专业安全评估。
            """
        ),
        new(
            "故障排查",
            "遇到问题时按顺序检查。",
            """
            ## 框选后没有文字
            1. 确认选区确实包含文字，并稍微扩大选区。
            2. 在“识别与隐私”切换到 Windows OCR 或当前视觉模型（云端 OCR 需要授权上传图片）。
            3. 检查文本是否过小、过淡或被遮挡。

            ## 翻译/解答没有结果
            1. 打开“模型与费用”，确认顶部显示当前模型且 Key 状态为“Key 已保存”。
            2. 点击“测试连接”；检查 Base URL、模型 ID 和网络。
            3. 如果厂商返回 401/403，重新保存 Key；Key 只保存在本机，不会显示在日志里。
            4. 检查今日费用与模型价格是否配置正确。

            ## 快捷键无效
            - 点击输入框重新录制组合键；如果提示“热键冲突”，换一个组合。
            - 确认该动作的快捷键或组合触发已经开启；如果全部关闭，可回到主界面工作台操作。
            - 某些全屏游戏或安全软件会占用/拦截全局热键；先退出冲突程序再试。

            ## 译文重叠或超出选区
            - 确认模型返回了 sourceLineIds；没有行坐标时会退回整块译文。
            - 在“模型与费用”里重新测试模型连接；部分模型不遵守 JSON/行号格式。
            - 如果某个词翻译异常，先在“翻译词库”里补充固定译法。

            ## 需要反馈时
            请附上 Astra Search 版本、Windows 版本、操作步骤、截图（先移除敏感内容）和脱敏日志。设置 → 关于 → 本机数据 可以查看数据目录路径。
            """,
            [
                new DocImage("03-settings-recognition.png", "图 20 · 识别与隐私：云 OCR 授权和捕获保护都在这里。")
            ]),

    ];

    private static readonly DocSection[] TechnicalSections =
    [
        new(
            "技术栈总览",
            "Astra Search 是一款本机优先的 Windows 桌面应用：界面、识别和存储都在本机完成，只有在你配置并授权后才调用云端模型。",
            """
            ## 应用形态
            - 桌面界面使用 .NET 10 + WPF（C#），以原生 Windows 窗口呈现工作台、框选功能条、结果层和监看小窗。
            - 常驻托盘，主窗口关闭后仍可响应全局快捷键；单实例运行，避免重复注册热键和重复监听。
            - 采用 本机优先 的结构：没有配置模型时，仍可完成框选、本地 OCR、复制、保存、截图和长图等不依赖云端的功能。

            ## 使用的系统能力
            - Win32 / DWM：全局热键、窗口层级、显示器工作区、捕获保护、点击穿透和窗口定位。
            - Windows UI Automation：读取控件树、定位可交互元素、把填入或点击动作限定在可访问控件上。
            - GDI / Windows Graphics Capture：冻结屏幕帧、捕获选区、长图拼接和录屏帧来源。
            - Windows DPAPI：加密保存 API Key 等本机秘密，只有当前 Windows 用户能解密。
            - Windows.Media.Ocr：可选的系统本地 OCR；不依赖网络，不需要把图片发给模型。
            - RapidOCR + ONNX Runtime：随软件提供的本地 OCR 引擎，离线运行，适合中文屏幕文字。
            - SkiaSharp：结果层绘制、图片缩放与 PDF 排版，使用 MIT 许可的图形组件。
            - MCP（Model Context Protocol）：与外部 Agent 或本地工具交换能力，不必把 Astra 的能力写死在某一个模型厂商里。

            ## 数据与网络
            - 设置、任务和用量保存在本机应用数据目录；不上传遥测，不建立后台统计通道。
            - 只有选择云端 OCR、翻译、解答、监看分析或更新检查时，才会发起对应的 HTTPS 请求。
            - 请求只带完成当前任务所需的内容；API Key 通过认证头传递，不写入日志、不拼接到 URL。
            """
        ),
        new(
            "选区捕捉与文字识别",
            "框选不是简单的截图：Astra 先冻结屏幕，再在冻结帧上决定识别范围和文字锚点。",
            """
            ## 捕捉流程
            - 按下框选快捷键后，程序先取得当前屏幕的冻结帧，再显示可选择区域的覆盖层；这样拖选时目标画面不会继续变化。
            - 坐标按每个显示器的 DPI 换算，支持不同缩放比例的屏幕；选区最终以物理像素保存，避免高 DPI 下文字被二次缩放。
            - 选区旁的功能条只承接操作，不改变源窗口焦点；选择结果模式后，答案或译文在源窗口旁边绘制。

            ## 三种识别方式
            - RapidOCR：本地 ONNX 推理，适合普通屏幕文字和中文小字；不上传图片，速度受 CPU/GPU 影响。
            - Windows OCR：调用系统 OCR 和已安装的语言包，资源占用低；不发送图片，但需要系统语言支持。
            - 当前视觉模型：把选区截图和提示词一起发给模型，适合复杂排版、表格、界面文字和图片中的文字；需要图片授权并产生模型费用。

            ## 文字锚点与排版
            - OCR 会返回文字行、词块和坐标；Astra 用这些锚点把译文放回原行附近，而不是把整段译文堆在选区中央。
            - 识别结果会做基本的断行合并、标点规范化和空白清理；保留原始行坐标用于对照显示。
            - 选区包含多栏、图标或表格时，自动排版只能近似还原；复杂版式建议切换到“对照”或“小窗”结果模式。

            ## 结果层的呈现
            - 叠加：直接在选区上绘制译文或短答案，适合行内阅读。
            - 对照：保留原图副本，原文和译文并排核对。
            - 小窗：长答案、连续追问或不便遮挡的内容放在独立窗口中显示。

            结果层使用独立透明窗口，不写入源应用；关闭结果层不会修改源窗口的内容或滚动位置。
            """
        ),
        new(
            "模型与请求链路",
            "Astra 把模型厂商差异收在一个统一层里：配置、鉴权、请求、流式响应和费用估算都走同一套路径。",
            """
            ## 服务商适配
            - 支持 OpenAI 兼容接口、Anthropic Messages 和 Google Gemini 等常见协议；官方服务商通常只需要 API Key。
            - 每个 Key 配置独立保存端点、模型列表、默认模型和思考强度；切换配置不会把不同厂商的 Key 混用。
            - 模型列表由服务商接口或内置目录提供；模型请求失败时显示具体错误，不会静默切换到另一个厂商或另一个模型。

            ## 请求方式
            - 文本、翻译、追问和监看分析都以流式响应读取；界面先显示已到达的内容，完成后再做费用和上下文统计。
            - 视觉请求会把选区截图作为图像内容发送；文本请求只发送识别后的文字。
            - 回答的上下文只保留当前会话需要的内容；长对话会按预算压缩，避免无限增长。
            - 思考强度通过服务商支持的推理参数传递；不同模型支持的档位不同，界面会显示当前可用范围。

            ## 鉴权与授权
            - API Key 使用 Windows DPAPI（CurrentUser） 加密，保存在当前用户的应用数据中；Astra 不会把 Key 写入普通文本日志。
            - 图片授权绑定当前服务商、端点和模型；更换端点、模型或服务商后需要重新授权，避免把截图发送到你没有确认过的目标。
            - 请求通过 HTTPS 发送；本地 OCR、复制和截图不经过网络。

            ## 失败处理
            - 连接失败、鉴权失败、额度不足、上下文过长和内容被拒绝会分开提示，并保留可重试的操作。
            - 超时不会无限阻塞界面；正在生成的请求可以取消，已生成的内容仍会保留在当前结果中。
            - 更新检查与模型请求相互独立；更新不会上传设置、Key 或任何选区内容。
            """
        ),
        new(
            "翻译、词库与结果排版",
            "翻译按整句理解，专业词按词库固定，最后再根据屏幕坐标排版。",
            """
            ## 上下文翻译
            - 翻译请求会把选区文字作为整段上下文处理，而不是逐词替换；这样能减少语序、代词和术语错误。
            - 源语言可以自动判断，也可以指定；目标语言来自当前设置，默认跟随系统语言。
            - 专业词库按原文精确匹配，命中后把固定译法注入提示词；词库开关、导入和删除都在本机完成。

            ## 版式还原
            - 每行文字尽量回到原始行的位置和宽度；行高、字号和换行由当前主题与结果模式决定。
            - 译文长于原文时优先换行或扩大行距，不覆盖相邻段落；无法安全放置的句子进入小窗或对照视图。
            - 叠加层默认避开选区边缘，减少对源内容的遮挡；可以切换到不遮挡原文的显示方式。

            ## 可读性
            - 主题字体、字号、行距和背景都遵循当前外观设置；夜间主题使用低亮度配色。
            - 复制和导出保留原文、译文或两者；保存的图片和 PDF 不包含 Astra 自己的界面控件。
            """
        ),
        new(
            "持续监看的实现",
            "持续监看把“看屏幕”拆成采样、稳定判断、模型分析和可选动作四步；每一步都可以单独关闭或限制。",
            """
            ## 采样与稳定判断
            - 支持固定矩形区域、跟随来源窗口和整屏监看；固定区域坐标保存在任务中，跟随模式会随窗口移动更新区域。
            - 采样会先比较画面指纹，只有画面稳定或发生明显变化时才进入识别，避免同一帧重复消耗模型费用。
            - 本地 OCR 与控件树可以提供文字和界面结构；启用后台模式时尽量从窗口内容取图，不抢占前台焦点。

            ## 模型分析
            - 监看任务可以单独选择模型和思考强度；没有选择时跟随全局模型，不会影响解答、翻译和云端 OCR 的全局选择。
            - 多 Agent 模式把“观察、判断、执行”拆成受控的子任务；每个子任务只拿到当前目标所需的内容。
            - 技能、上下文预算、最大轮数和冷却时间都可以在任务中限制；达到限制后停止自动分析并保留记录。

            ## 动作与安全
            - 点击、填入和快捷键动作优先通过 UI Automation 定位控件；找不到控件时不会凭坐标猜测并盲目点击。
            - 执行动作的瞬间，监看小窗会临时点击穿透，避免小窗挡住目标控件或吞掉模拟点击。
            - 高风险动作可以在任务中关闭；关闭后只观察和提示，不操作来源应用。

            ## 监看小窗
            - 小窗优先放在选区外；右侧、左侧、下方、上方都放不下时，才放在选区内部，并自动降低不透明度。
            - 小窗支持拖动标题栏改变位置；用户拖动后，后续区域更新不会强行把它拉回原位。
            - 小窗和区域边框不参与源窗口截图；执行动作期间小窗不会拦截点击。
            """
        ),
        new(
            "隐私与安全边界",
            "Astra 的目标是让屏幕内容留在你能控制的范围内，但它不是杀毒软件，也不是匿名工具。",
            """
            ## 本机数据
            - 设置、任务、用量、词库和截图保存位置都在本机应用数据目录；可以在此查看、清理或备份。
            - API Key 使用 DPAPI 加密；诊断日志只记录事件、耗时和长度，不记录选区正文。
            - 默认不开启遥测、不上传使用统计、不在后台建立远程连接。

            ## 窗口保护
            - 默认对 Astra 自己的窗口启用 WDA_EXCLUDEFROMCAPTURE，普通屏幕截图、录屏和 Windows Recall 不会包含 Astra 的结果层。
            - 这不能阻止相机拍摄、外接采集卡、管理员级读取进程内存，也不能让 Astra 对其它程序“隐身”。
            - Astra 不做进程隐藏、反调试、反抓包、绕过登录或规避其它软件的风控；这些不属于本软件的设计目标。

            ## 云端边界
            - 云端 OCR、翻译、解答和监看分析会把对应内容发送到你选择的模型端点；发送前请确认选区不含你不愿外发的信息。
            - 本地 OCR、复制、保存、截图和长图可以在完全离线的状态下使用。
            - 第三方模型服务的数据处理规则由该服务商决定，Astra 只能控制自己发出的内容，不能替服务商承诺不留存。
            """
        ),
        new(
            "兼容性与已知限制",
            "了解哪些场景是强项、哪些只能近似处理，能减少误判和无效操作。",
            """
            ## 运行环境
            - 目标平台为 Windows 10 2004 及以上、x64；界面按 100%–200% DPI 适配，支持多显示器。
            - 需要 .NET 10 桌面运行时；安装程序会检测并提示缺失组件，不会静默安装未知来源的运行库。
            - Windows OCR 需要系统安装对应语言包；RapidOCR 模型随软件提供，不依赖网络下载。

            ## 识别与监看
            - OCR 对清晰屏幕文字的准确率最高；艺术字、低对比度、动态模糊、3D 场景和图片中的复杂排版需要视觉模型。
            - 受 DRM、独占全屏、硬件加速或窗口遮挡影响，某些窗口可能无法捕获；可以尝试切换识别方式或窗口模式。
            - 监看动作依赖目标应用的 UI Automation 可访问性；自绘控件、游戏画面和无障碍信息缺失的界面可能只能观察，不能精确操作。
            - 监看会消耗 API 额度和本机资源；长时间运行时建议设置预算、轮数上限和冷却时间。

            ## 结果呈现
            - 叠加层需要与源窗口共存；极窄选区、跨屏选区和被其它置顶窗口覆盖的区域可能无法完整显示，改用小窗或对照模式更稳妥。
            - 翻译排版是近似还原，不保证像素级对齐；原文和译文长度差异很大时会自动换行或改为小窗。
            - 长图、录屏和截图只保存 Astra 能捕获到的画面；受保护窗口可能显示为空白。

            ## 不包括的能力
            - 不做反检测、进程隐藏、绕过他人风控、破解登录、注入凭证或规避系统安全确认。
            - 不承诺识别结果绝对正确；重要内容请保留原文并人工复核。
            """
        )
    ];

    private static readonly DocSection[] LicenseSections =
    [
        new(
            "许可证与作者署名",
            "Astra Search 以自由软件方式发布，分发时必须保留作者与许可证信息。",
            """
            ## 软件许可证
            Astra Search 的源代码采用 GNU General Public License v3.0 or later（GPL-3.0-or-later）发布。你可以在许可证允许的范围内使用、研究、修改和再分发本软件。

            分发本程序或其衍生作品时，必须：
            - 保留本程序的版权声明、许可证文本和作者署名；
            - 在修改过的文件中明确标注修改；
            - 不删除或隐藏原作者信息；
            - 不暗示原作者为你的修改或衍生作品背书。

            ## 作者
            作者：凛枫 (Linfeng)
            版权：Copyright (C) 2026 凛枫 (Linfeng)

            ## 完整文本
            完整许可证文本随安装目录的 `LICENSE` 提供；分发说明见 `NOTICE.md`。如对许可证有疑问，请以许可证原文为准。
            """),

        new(
            "第三方组件",
            "Astra Search 使用了多个开源运行时、库和模型，它们分别遵循自己的许可证。",
            """
            ## 主要组件
            - .NET / WPF：MIT License
            - RapidOcrNet：Apache License 2.0
            - PP-OCRv5 模型：Apache License 2.0
            - ONNX Runtime：MIT License
            - ModelContextProtocol：Apache License 2.0
            - SkiaSharp：MIT License
            - 其他 NuGet 依赖：以各项目随包提供的许可证为准

            ## 说明
            这些组件的版权归各自作者和贡献者所有。Astra Search 与任何模型厂商、运行时厂商均无隶属关系；第三方名称和商标归其各自权利人所有。

            完整版本、许可证和版权信息见安装目录的 `THIRD-PARTY-NOTICES.md`。
            """),

        new(
            "词库、模型与素材",
            "内置词库和视觉素材的来源、授权与使用边界。",
            """
            ## 词库
            - ECDICT：MIT License
            - MeSpEn Glossaries：CC BY 4.0
            - 项目原创整理的专业词库：随本项目以 GPL-3.0-or-later 分发

            词库只保存在本机，按当前翻译方向匹配相关术语；不会因为使用词库而把整本词典发送给模型。

            ## 模型与素材
            随包提供的 OCR 模型遵循其上游许可证。界面中的星鲸、银河、星轨等视觉素材为作者提供，Copyright (C) 2026 凛枫 (Linfeng)，按 GPL-3.0-or-later 随本软件分发；再分发或提取使用时必须保留作者署名和许可证说明。完整信息见安装目录的 `THIRD-PARTY-NOTICES.md`。

            ## 致谢
            感谢上述开源项目、模型、词库和素材的作者与贡献者。没有这些工作，Astra Search 无法以现在的形态提供本地识别、翻译和桌面体验。
            """),

        new(
            "分发与获取源代码",
            "再分发安装包或修改版时的最低要求。",
            """
            ## 分发安装包
            分发 Astra Search 安装包时，应同时保留：
            - `LICENSE`
            - `NOTICE.md`
            - `THIRD-PARTY-NOTICES.md`
            - 本说明中列出的作者与版权信息

            ## 修改版
            如果你修改并分发本软件，必须保留 GPL-3.0-or-later 许可证，明确标注修改，并提供对应的完整源代码。不得删除原作者署名，也不得暗示原作者为修改版背书。

            ## 获取源代码
            本项目采用 GPL-3.0-or-later 发布，源代码仓库：https://github.com/ZC-kf/astra-search 。发布页同时提供安装包和源码包。
            """)
    ];

    public DocsWindow(DocsMode mode = DocsMode.Usage)
    {
        InitializeComponent();
        UiMotion.PrepareWindow(this);
        var sections = mode switch
        {
            DocsMode.Technical => TechnicalSections,
            DocsMode.Licenses => LicenseSections,
            _ => UsageSections
        };
        DocList.ItemsSource = sections;
        DocList.SelectedIndex = 0;
        DocsHeaderKicker.Text = mode switch
        {
            DocsMode.Technical => "DOCS / 技术文档",
            DocsMode.Licenses => "LEGAL / 开源与致谢",
            _ => "GUIDE / 新手文档"
        };
        DocsHeaderSubtitle.Text = mode switch
        {
            DocsMode.Technical => "Astra Search 技术栈与运行原理",
            DocsMode.Licenses => "许可证、第三方组件与署名",
            _ => "从第一次打开到进阶用法"
        };
        Title = mode switch
        {
            DocsMode.Technical => "Astra Search · 技术文档",
            DocsMode.Licenses => "Astra Search · 开源与致谢",
            _ => "Astra Search · 新手文档"
        };
    }

    private void DocList_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (DocList.SelectedItem is not DocSection section)
        {
            return;
        }

        DocTitle.Text = section.Title;
        DocLead.Text = section.Lead;
        DocBody.Children.Clear();
        RenderBody(DocBody, section.Body);
        if (section.Images is { Length: > 0 })
        {
            DocBody.Children.Add(new TextBlock
            {
                Text = "界面截图",
                FontSize = 14,
                FontWeight = FontWeights.SemiBold,
                Foreground = (Brush)FindResource("MutedBrush"),
                Margin = new Thickness(0, 20, 0, 0)
            });
            foreach (var image in section.Images)
            {
                AddDocImage(DocBody, image);
            }
        }
        DocScroll.ScrollToTop();
    }

    private void AddDocImage(Panel panel, DocImage image)
    {
        var source = new System.Windows.Media.Imaging.BitmapImage();
        try
        {
            source.BeginInit();
            source.UriSource = new Uri("pack://application:,,,/Assets/Docs/" + image.Resource, UriKind.Absolute);
            source.CacheOption = System.Windows.Media.Imaging.BitmapCacheOption.OnLoad;
            source.EndInit();
            source.Freeze();
        }
        catch
        {
            return;
        }

        var card = new Border
        {
            Margin = new Thickness(0, 14, 0, 4),
            Padding = new Thickness(10),
            CornerRadius = new CornerRadius(4),
            BorderThickness = new Thickness(1),
            BorderBrush = (Brush)FindResource("StrokeBrush"),
            Background = (Brush)FindResource("RailBrush")
        };
        var stack = new StackPanel();
        stack.Children.Add(new Image
        {
            Source = source,
            Stretch = Stretch.Uniform,
            MaxHeight = 420,
            HorizontalAlignment = HorizontalAlignment.Center
        });
        stack.Children.Add(new TextBlock
        {
            Text = image.Caption,
            Margin = new Thickness(4, 8, 4, 0),
            FontSize = 11,
            TextWrapping = TextWrapping.Wrap,
            Foreground = (Brush)FindResource("DimBrush")
        });
        card.Child = stack;
        panel.Children.Add(card);
    }

    private void AddDocRow(Panel panel, string marker, string text, bool numbered = false)
    {
        var row = new Grid { Margin = new Thickness(0, 3, 0, 3) };
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(numbered ? 26 : 16) });
        row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
        row.Children.Add(new TextBlock
        {
            Text = numbered ? marker + "." : marker,
            Foreground = (Brush)FindResource("AccentBrush"),
            FontSize = 13,
            FontWeight = numbered ? FontWeights.SemiBold : FontWeights.Normal,
            VerticalAlignment = VerticalAlignment.Top,
            Margin = new Thickness(0, 1, 0, 0)
        });
        var body = new TextBlock
        {
            Text = text,
            TextWrapping = TextWrapping.Wrap,
            LineHeight = 22,
            Foreground = (Brush)FindResource("MutedBrush")
        };
        Grid.SetColumn(body, 1);
        row.Children.Add(body);
        panel.Children.Add(row);
    }

    private void RenderBody(Panel panel, string body)
    {
        foreach (var rawLine in body.Replace("\r\n", "\n").Split('\n'))
        {
            var line = rawLine.TrimEnd();
            if (string.IsNullOrWhiteSpace(line))
            {
                panel.Children.Add(new Border { Height = 8 });
                continue;
            }

            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = line[3..],
                    FontSize = 17,
                    FontWeight = FontWeights.SemiBold,
                    Margin = new Thickness(0, 18, 0, 7)
                });
                continue;
            }

            if (line.StartsWith("### ", StringComparison.Ordinal))
            {
                panel.Children.Add(new TextBlock
                {
                    Text = line[4..],
                    FontSize = 14,
                    FontWeight = FontWeights.SemiBold,
                    Foreground = (Brush)FindResource("AccentBrush"),
                    Margin = new Thickness(0, 12, 0, 5)
                });
                continue;
            }

            if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                AddDocRow(panel, "•", line[2..]);
                continue;
            }

            var numbered = System.Text.RegularExpressions.Regex.Match(line, @"^(\d+)\.\s+(.*)$");
            if (numbered.Success)
            {
                AddDocRow(panel, numbered.Groups[1].Value, numbered.Groups[2].Value, numbered: true);
                continue;
            }

            if (line.StartsWith("> ", StringComparison.Ordinal))
            {
                var note = new Border
                {
                    Margin = new Thickness(0, 8, 0, 6),
                    Padding = new Thickness(12, 10, 12, 10),
                    BorderThickness = new Thickness(2, 0, 0, 0),
                    BorderBrush = (Brush)FindResource("AccentBrush"),
                    Background = (Brush)FindResource("RailBrush")
                };
                note.Child = new TextBlock
                {
                    Text = line[2..],
                    TextWrapping = TextWrapping.Wrap,
                    LineHeight = 21,
                    Foreground = (Brush)FindResource("MutedBrush")
                };
                panel.Children.Add(note);
                continue;
            }

            panel.Children.Add(new TextBlock
            {
                Text = line,
                TextWrapping = TextWrapping.Wrap,
                LineHeight = 22,
                Foreground = (Brush)FindResource("MutedBrush")
            });
        }
    }

    private void Header_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.LeftButton == MouseButtonState.Pressed)
        {
            DragMove();
        }
    }

    private void Cancel_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            Close();
        }
    }
}
