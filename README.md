# AI 建模助手 · AI_CAD_Assistant

**Windows x64 · v0.11.0 · DeepSeek Harness 0.3.0-rc.2 与本机 CAD MCP**

[下载 Windows 运行包](https://github.com/caizhengyang1988-sys/AI_CAD_Assistant/raw/refs/heads/main/dist/AI_CAD_Assistant-win-x64.zip) · [使用与验收指南](docs/Harness-Guide.md) · [SOLIDWORKS 连接说明](docs/SOLIDWORKS-Guide.pdf) · [校验值](dist/SHA256SUMS) · [源码](src/) · [自动化测试](tests/)

输入产品描述，助手调用所选大模型分解部件、估算缺失尺寸、安排特征顺序，生成可旋转的概念预览和 SWBasic 脚本。可以先预览再运行，也可以直接选择建模运行，在 SOLIDWORKS 中创建一个未保存的多实体零件。普通聊天、Markdown、联网搜索和手选脚本仍有独立入口。

<p>
  <img src="docs/home.png" width="43%" alt="AI 建模助手首页与三种消息模式">
  <img src="docs/harness.png" width="43%" alt="使用模拟模型响应绘制的办公椅方案与任务卡">
</p>

上图由自动化测试数据生成。产品名称不决定脚本，示例只提供提示词。九份模拟模型响应放在 tests/Plans，仅用于开发测试，不随程序分发。实际造型和规划质量取决于大模型与几何操作的适用范围。

## 0.11.0 更新说明

完全退出旧版，将整个 ZIP 解压到新目录，启动该目录下的 AI_CAD_Assistant.exe。核对左上角版本为 **v0.11.0**。旧目录和旧快捷方式仍会打开原来的版本。模型配置和任务记录沿用当前 Windows 账户的数据。

本版重点改进首次规划、工具调用前校验和参考图输入。

- **字段预检**。每个任务读取本机 MCP 的 `tools/list`，核对工具、参数和枚举。规划器按当前阶段收到从同一份字段定义生成的约束。宿主在调用前检查嵌套设计及几何数据，合并反馈多处字段问题。可无歧义转换的坐标、尺寸别名在本地处理。
- **尺度与接触**。设计可声明总外廓、支撑关系，几何可直接引用已有特征的接触面。发现数量不足、悬空或外廓偏差过大时，先反馈所在步骤、位置范围和可确定的方向间距，跳过该草案的 MCP 编译和模型复核。明确要求分立的布局保留分立。
- **参考图**。选“仅生成”或“建模运行”，点击“参考图”，可单独输入关键词联网搜图，或选择本机图片。确认后发送需求，视觉模型在需求分解阶段参考图像，文字尺寸优先。查图与图片输入均由用户主动选择。详见[随包指南](docs/Harness-Guide.md)。

本版集成 [DeepSeek Harness dsh-v0.3.0-rc.2](https://github.com/deepseek-ai/deepseek-harness/releases/tag/dsh-v0.3.0-rc.2)。启动建模后，可在 **思考与执行详情** 中核对 DSH 与 MCP 协议版本。官方 API 继续用 `deepseek-flash` 调用 V4.1-Flash-1214，支持几何四视图复核。Pro 保留 `deepseek-v4-pro`，自动使用文本复核。具体模型映射取决于[服务商当前部署](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)。

| 组件 | v0.11.0 版本与兼容性 |
| --- | --- |
| 内嵌 DSH | 18 个嵌入模块沿用 0.3.0-rc.2。每个任务独占内存会话，工具串行执行。测试检查 15 项 CAD 技能的注册、分阶段加载与修订期间的可用性 |
| 本机 CAD MCP | 沿用 [2026-07-28](https://modelcontextprotocol.io/specification/2026-07-28/basic/versioning) 协议。官方客户端 2.5.0 分别按旧版、自动协商、指定新版三种方式调用全部 5 个工具。保留 2024-11-05 至 2025-11-25 四版旧握手 |
| 运行时依赖 | Cordis 4.2.0、Timer 1.3.0、Cosmokit 1.10.0、Schemastery 3.20.0。继续通过 npm overrides 使用 Zod 4.6.7，覆盖 DSH 声明的 4.6.6 |
| 界面与构建 | WebView2 SDK 1.0.4402.50、Marked 18.4.1、Earcut 3.2.4、esbuild 0.28.2。WebView2 Evergreen Runtime 由 Windows 单独维护 |

rc.2 提供的电脑操作插件及 `cua-mcp` 模板不在 CAD 助手的工具清单内。MCP 仅提供本地查询、计算、校验与脚本预览，执行仍由桌面端按当前权限单次派发。

### 建模过程与重试

建模时，**最新结果** 会显示最近完成的步骤、部件或校验问题。遇到重试、计时和新请求，这条结果会留在原位。通过校验的局部特征、分组或完整方案可立即拖动旋转。当前示意仅供观察，完整方案仍须通过原有校验和权限检查。

<p><img src="docs/progress.png" width="420" alt="仅生成模式下的最新几何示意，来自办公椅自动化测试"></p>

上图使用模拟响应展示运行中的界面。点击 **思考与执行详情** 可按顺序回看本次任务从第一步开始的记录。

保留 v0.9.1 的固定等待。建模计划校验失败、几何需要修改、复核响应不完整或连接暂时失败时，每次重试前均固定等待 **2 秒**。正常推进到下一步时不加等待。“思考与执行详情”分别显示本地等待和模型请求耗时。整轮时间还包括网络、模型生成、截图和校验耗时。

## 规划出错后会怎样

- 建模时点 **思考与执行详情** 查看当前阶段、请求次数、校验和修订。若要看模型提供的思考文本，在模型扳手的 **高级选项 → DeepSeek 思考模式** 选择开启并保存。原有设置沿用，预设默认关闭思考。模型未返回此字段时只展示可核对的步骤。
- 官方 DeepSeek Chat Completions 建模请求使用 [JSON Output](https://api-docs.deepseek.com/zh-cn/guides/json_mode/)。程序会规范尾逗号和部分公式引号，按依赖排序参数，支持无圆角矩形的平面旋转、阵列逐项坐标和复用相同部件。不会补猜缺少的坐标、忽略相互冲突的部件或绕过校验。
- 出错时可只替换出错步骤。连续不完整的输出会触发分部件规划，逐组检查并保留进度。合并结果须重新通过 MCP、编译摘要、空间检查和已选的复核流程。
- **可恢复的规划错误持续自动修订，期间会产生 API 费用。** 若持续出现相同错误或限流，请暂停检查，以免重复计费。点 **暂停** 可阻止后续模型请求，当前请求仍可完成。点 **继续** 恢复。点 **停止** 或按 Esc 取消，已有可保留的未通过几何时保存为草案。鉴权失败、余额不足、配置或本地运行时异常需要先处理。SOLIDWORKS 不会因此重复派发。
- 思考文本取自接口返回的显示字段，当前窗口中可展开查看本次任务各轮返回的显示内容。关闭窗口后不保留。不进入对话持久化、任务数据库、复制诊断或后续规划请求。详见 [DeepSeek 思考模式](https://api-docs.deepseek.com/zh-cn/guides/thinking_mode/)。

## 如何发现缺件和错位

升级后，在 **任务记录** 里打开 0.7 版未执行的方案，选择原模型，点 **复核此方案**。程序会读取原有几何和需求，创建一条新的预览记录，保留旧版结果。复核不会调用 SOLIDWORKS。

每次生成方案后，助手先检查部件数量、空间连通性及可确定的分离间距。它使用与预览相同的几何单独绘制四个方向，按配置请模型核对关键部件是否齐全、位置是否合理。问题会反馈给规划器，每次修订都重新检查。停止时有可保留的方案或复核遇到不可自动处理的错误时以 **待修订** 草案显示，不提供可执行宏。点 **带入问题重新规划** 可将检查结果加入下一次需求。建模前复核独立于执行后的实机回读。

模型扳手菜单中的 **建模前几何复核** 默认自动匹配。官方 DeepSeek Flash 的 Chat Completions 或 Responses 接口使用图片，其余配置自动使用文本。也可明确选用多视图、仅参数或本机检查。复核图像仅含程序重新绘制的几何和视角标签，不截屏桌面、其他应用、聊天记录或密钥。模型复核及返工可能增加费用。参见 [DeepSeek 图像理解](https://api-docs.deepseek.com/guides/vision/) 和 [模型能力表](https://api-docs.deepseek.com/zh-cn/quick_start/pricing/)。

**以下是自动化回归测试中由实际预览渲染器生成的四视图。** 左图模拟问题，右图使用测试替身给出的修订方案。测试验证复核流程和画面变化，不衡量在线模型的生成成功率。

| 刻意注入异常的方案 | 按模拟反馈修订后 |
| --- | --- |
| ![滚轮脱离，靠背偏移](docs/chair-before.png) | ![滚轮与底座连接，靠背归位](docs/chair-after.png) |
| ![缺少主翼，发动机悬空](docs/plane-before.png) | ![恢复主翼，解决短舱悬空](docs/plane-after.png) |

## 两分钟试用

1. 点模型旁的扳手，填写 API 地址、模型 ID 和 Key，测试后保存。聊天、仅生成和建模运行都需要有效配置。未配置时会提示并保留草稿，程序没有离线规划或按物品名称匹配脚本的路径。
2. 选 **仅生成**，试试“生成一个带两层托盘和提手的工具架，宽 350 mm，其余尺寸自行估计”。首次试用无需打开 SOLIDWORKS。
3. 拖动预览旋转，展开 **需求分析**、**设计参数** 和 **建模计划**，检查指定值、估算值、关联公式和部件依赖。修改参数后点 **按修改值重新规划** 并发送，重新检查结果。
4. 点 **准备运行**，保留自动填写的文字并发送，复用已审阅的几何步骤。也可直接用 **建模运行** 发起新任务。左下角连接 SOLIDWORKS，右下角管理权限。默认 **执行前确认**。完全访问会跳过逐次执行确认，包括自动修订件。
5. 打开任务卡核验明细。确认模型满足要求后手动保存。结果不明时先从任务记录进行只读核对，防止重复运行。

## 从需求到新零件

[DeepSeek Harness](https://github.com/deepseek-ai/deepseek-harness) 0.3.0-rc.2 的核心模块、技能注册表与 CAD 适配器已嵌入 EXE。每次规划在独立的 WebView2 Worker 中运行。Windows 端无需安装 Node.js、Python、npm 或 DSH CLI。

| 环节 | 处理方式 | 可检查的结果 |
| --- | --- | --- |
| 需求与设计 | DSH 加载需求分析、产品分解和尺寸估算技能。模型选择专业方法，建立带依赖的部件和参数表 | 假设、尺寸来源、公式、部件顺序、允许搭接关系 |
| 特征规划 | 按设计加载草图、实体、多实体定位和检查等方法，模型提出特征、轮廓、位置、颜色和阵列 | 矩形、圆柱、圆管、多边形拉伸、放样、旋转、圆截面扫描和拉伸切除 |
| MCP 与脚本 | 本机子进程校验方案，桌面端对照校验后将许可的操作编译为 SWBasic | 任务过程、几何示意、脚本行索引和 SHA-256 |
| 执行与核验 | 桌面端检查权限、脚本和进程，经 COM 单次派发，并独立回读 | 新文档、特征和实体数、重建状态、尺寸、体积和未声明干涉等适用项 |

本版可用于多种概念外形。采用标准基准面和可组合的参数化几何步骤，展开后最多 128 步。截图和预览不代表实机成形，独立切除不在示意图中扣除。放样、扫描和切除形状仍需人工复核。当前范围为新零件，不生成装配配合，不修改既有零件，不解析附件几何。具体限制见 [使用与验收指南](docs/Harness-Guide.md)。

### 运行时与工具

- 15 项内置技能由 DSH 注册和按阶段加载。两阶段通常各调用模型一次，开启模型复核后另有一次审查。参数校验和几何复核反复失败时改为分部件生成，模型请求采用单次超时。模型可查询本地知识和计算表达式。密钥保留在桌面端，建模不拼接聊天历史。未点击联网搜图时，不向图片服务发送信息。
- 通过标准输入输出启动同一程序的 `--cad-mcp` 模式。提供 `kb.lookup`、`geometry.calculate`、`design.review`、`plan.validate`、`script.preview`。只返回数据或脚本文本，不提供任意代码执行、文件写入或 COM 写操作。已移植 [solidworks-mcp-server](https://github.com/AvishakeAdhikary/solidworks-mcp-server) 的部分特征调用方式，未启动第三方 Python 服务。
- 仅桌面宿主可授权和派发。首次实测明确失败时，程序最多规划一次新修订，按当前权限重新授权并保留原文档。若执行状态不明，仅允许核对或人工结束，不重发。历史任务详情使用 Windows DPAPI 加密，WebView2 会话会缓存任务卡。删除对话不会清除独立的派发记录。
- 核心模块、版本和许可见 [DSH-NOTICES.txt](src/DSH-NOTICES.txt) 和 [CAD-THIRD-PARTY.txt](src/CAD-THIRD-PARTY.txt)。程序未内置通用终端、文件系统工具或插件市场。运行时、摘要、阶段顺序或通信异常时，任务会停止。

## 运行

1. 在 Windows 10 / 11 x64 上下载 [dist/AI_CAD_Assistant-win-x64.zip](dist/AI_CAD_Assistant-win-x64.zip)。若进入 GitHub 文件页面，请点 **Download raw file**。
2. **解压整个 ZIP**，保留同级 DLL、配置文件和 `runtimes` 目录，双击 `AI_CAD_Assistant.exe`。程序默认出现在工作区右下角。
3. 需要 [.NET Framework 4.8 或更高版本](https://dotnet.microsoft.com/download/dotnet-framework/net48) 和 [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。启动窗口无需开发工具或 SOLIDWORKS。发送消息需要配置模型 API 地址与密钥。运行包未做代码签名。
4. 若出现初始化提示，请先检查解压后的文件结构、WebView2 运行时及当前用户对本地应用数据目录的写入权限。安装运行时后重新打开。

## 快速测试 SOLIDWORKS 脚本

[图文说明书 PDF](docs/SOLIDWORKS-Guide.pdf) · [正方体示例源码](examples/Cube10mm.swb) · [直接下载 Cube10mm.swb](https://github.com/caizhengyang1988-sys/AI_CAD_Assistant/raw/refs/heads/main/examples/Cube10mm.swb)

脚本和说明书均在 ZIP 内。运行本地脚本无需模型或 API Key。需要本机的 SOLIDWORKS 和 VBA 组件。以下操作以 2023 版为例。

1. 启动 SOLIDWORKS，在 **工具 → 选项 → 系统选项 → 默认模板** 中确认零件模板为可用的空白 `.prtdot` 文件。建议首次测试只打开一个 SOLIDWORKS 进程。
2. 启动助手，保留右下角的 **执行前确认**。点击首页第一项 **运行SOLIDWORKS脚本**，选择 `examples/Cube10mm.swb` 后点 **打开**。已有对话时可从加号菜单进入。
3. 未连接时会弹出连接窗口并保留选择，点击 **连接并继续**。失败可在同一窗口重试，取消后不会自动运行。也可事先通过左下角 **未连接SOLIDWORKS** → **连接** 完成配置。无须为此示例填写模块名、入口或保存宏工程。
4. 核对原生确认框中的目标进程、脚本和入口，点 **是**。助手通过 COM 调用 SOLIDWORKS 的 `RunMacro2`，在助手窗口显示调用结果。请同时检查主程序是否有脚本提示。
5. 成功时新建未保存零件，自动在第一个基准面绘制 10 mm × 10 mm 的矩形，并拉伸凸台 10 mm 后以等轴测图显示。用 **评估 → 测量** 检查三条相互垂直的边，在 **质量属性** 中检查体积是否为 **1,000 mm³**。每次运行都创建新零件，原有文档不变。

<p>
  <img src="docs/script-connection.png" width="43%" alt="选取文件后等待连接的窗口">
</p>

### 支持的脚本与入口

- `.swb` 为 SWBasic 文本脚本。请使用无参数 `Sub main()` 和后期绑定。助手在独立临时目录中使用副本，以避免格式转换时覆盖同名 VBA 工程。脚本的相对文件路径可能随工作目录变化。若有同目录资源依赖，建议使用 `.swp` 工程。
- `.swp` 是 SOLIDWORKS VBA 宏工程。临时运行不覆盖已保存的宏配置。助手优先选唯一的 `main`，否则选择唯一的无参数入口。多个候选且没有唯一的 `main` 时会弹出选择框。未能枚举入口时，文本脚本尝试默认模块的 `main`，工程文件可在左下角手动指定模块和过程。
- 手选入口只运行本机选择的文件。普通聊天中的附件和代码块不能触发运行。独立建模入口仅派发本机校验生成的任务脚本。取消、连接中断或执行出错时不会自动重跑，先检查目标文档再决定是否重试。
- 如果 SOLIDWORKS 无法加载 `.swb`，请核对 VBA 组件和宏安全策略。也可以在 SOLIDWORKS 中选择 **工具 → 宏 → 新建**，新建 `.swp`，将标准模块里的原始内容完整替换为示例源代码，保存后再用助手选择该工程。更改扩展名无法转换工程格式。

## 第一次测试 DeepSeek

1. 点击首页 **配置当前模型**，或展开输入框下方的模型菜单，点击对应行的扳手。点击模型名称切换模型，扳手仅编辑该行。
2. 使用官方服务时，保留预填的模型 ID、地址和接口格式，在 **API Key** 中粘贴该模型的密钥。两个预设分别保存配置。
3. 点击 **测试连接**。程序使用当前表单向服务发送一条短消息，检查能否收到正文并显示往返时间。测试不启用搜索，不提交历史、附件或自定义系统提示词，不会自动保存配置。调用会消耗服务商额度。
4. 点击 **保存**。在主界面输入“请记住编号 A37”，再追问“刚才的编号是什么？”，即可检查聊天及同一模型的上下文。按 Enter 发送，Shift + Enter 换行。
5. 出现错误时可直接从消息下方进入配置。检查实际请求地址和模型 ID，保存后点击 **重试**。HTTP 401 通常需要检查密钥和鉴权方式，404 检查路径和模型，429 检查频率与配额。

| 菜单预设 | API 模型 ID | 默认请求地址 |
| --- | --- | --- |
| DeepSeek V4.1 Flash | `deepseek-flash` | `https://api.deepseek.com/chat/completions` |
| DeepSeek V4 Pro | `deepseek-v4-pro` | `https://api.deepseek.com/chat/completions` |

两个预设使用 Chat Completions 和 Bearer 鉴权，默认开启流式回复，关闭思考模式。模型标识见 [DeepSeek 首次调用 API](https://api-docs.deepseek.com/zh-cn/)。通过第三方网关或私有化部署时，请以实际服务的模型 ID 为准。

<p>
  <img src="docs/models.png" width="43%" alt="两个预设、扳手和新增入口">
  <img src="docs/api.png" width="43%" alt="模型名称、图标、模型 ID、API 地址和测试连接">
</p>

## 联网搜索

点击模型右侧的扳手，在 API Key 下方设置 **允许联网搜索**，再点击 **保存**。每个模型单独保存。预设、新增模型和未保存过该项的旧配置默认开启。关闭后，助手不再声明搜索工具或发起单独的搜索请求，普通聊天仍需访问配置的模型服务。

**验证方法**　选择 DeepSeek V4.1 Flash，在聊天框中发送“请联网搜索 DeepSeek API 官方文档最近一次更新的日期和内容，并给出来源”。展开回答下方的 **引用来源** 或 **搜索结果**，点击某一条可复制网址。前者是模型给出的引用，后者是搜索接口返回的候选资料。若本轮没有收到搜索记录或来源，界面会提示“本次未调用搜索”。模型自己在回答里写的网址不会触发联网状态。

<p>
  <img src="docs/search.png" width="43%" alt="搜索结果和可复制的来源，界面测试示例">
  <img src="docs/brands.png" width="43%" alt="模型图标选择">
</p>

| 模型或接口 | 助手如何请求搜索 |
| --- | --- |
| DeepSeek V4.1 Flash | 使用 [DeepSeek 联网工具](https://api-docs.deepseek.com/zh-cn/guides/web_tools/)，由模型决定是否搜索。推荐使用预设的 `deepseek-flash` 和官方地址。 |
| DeepSeek V4 Pro | 使用官方 HTTPS 地址、Chat Completions 和自动或 Bearer 鉴权时，模型可请求一次搜索。助手用相同密钥调用 [DeepSeek Search API](https://api-docs.deepseek.com/zh-cn/guides/search/)，将最多 6 条标题、链接和摘要交给模型作答。不会把第三方网关密钥转发给 DeepSeek。 |
| OpenAI Responses、Anthropic Messages、Gemini | 分别请求 `web_search`、`web_search_20250305`、`googleSearch`。实际能力取决于所选模型、接口与账户权限。 |
| 其他 Chat Completions 兼容接口 | 没有匹配的工具时仅发送文字，配置窗口会提示。支持 DeepSeek 原生联网工具且使用 Flash 模型 ID 的网关可转发该声明。 |

搜索词可能包含对话中的信息。处理敏感内容时，请先核对服务地址和联网设置。搜索及后续回答可能额外计费。若第三方服务对搜索工具返回 HTTP 400，可关闭开关后重新发送。**测试连接** 只验证普通对话，不能用于判断搜索能力。

## 新增与编辑模型

- 菜单最下方点 **新增**，填写显示名称、模型 ID、接口格式和地址。保存后自动选中新模型。显示名称仅用于界面，模型 ID 用于实际请求。
- 点击显示名称左侧的图标，可选 6 个品牌图标、7 个通用图标或上传不超过 2 MB 的 PNG、JPG、WebP。自定义图标在本机等比缩放到 96 × 96，保存后菜单和输入区同步更新。
- 配置页下方显示实际请求 URL。可填基础地址，如 `http://localhost:8080/v1`，也可勾选 **完整地址** 直接给出网关请求路径。地址不接受查询参数、账号密码或片段。公网请使用 HTTPS。为保护密钥，客户端不自动跟随重定向。
- 重开时只显示密钥状态，眼睛按钮仅显示本次新输入的值。地址不变时留空表示沿用，改地址时需重新输入密钥或勾选删除原密钥。预设可以重置，自建模型可以删除，均需要二次点击确认。
- 从 v0.2 升级后会沿用同一 Windows 用户保存的配置。原有 Qwen3 和本地模型仅在之前保存过配置时作为自建项保留。请核对部署使用的模型 ID。旧版演示对话可查看，演示内容不会发送给模型。

品牌图标来自各家官网，已嵌入程序，显示时无需联网。图标仅用于辨识选项，更换图标不会改变 API、模型 ID 或帐号。图标与商标归各自权利人所有。

[DeepSeek](https://www.deepseek.com/favicon.ico) · [GLM](https://chatglm.cn/favicon.ico) · [MiniMax](https://www.minimax.io/favicon.ico) · [Kimi](https://www.kimi.com/favicon-light.ico) · [GPT / ChatGPT](https://chatgpt.com/cdn/assets/startup-v2/optimized/assets/favicon-48x48.7d42b2e65f.png) · [Claude](https://claude.com/icon.png)

### 高级选项

接口配置参考了 [CC Switch](https://github.com/farion1231/cc-switch) 的多服务商管理方式。以下路径以只填服务根地址时为例。

| 接口格式 | 自动构建的路径 | 自动鉴权 |
| --- | --- | --- |
| OpenAI Chat Completions | `/v1/chat/completions`，DeepSeek 官方为 `/chat/completions` | Bearer |
| OpenAI Responses | `/v1/responses` | Bearer |
| Anthropic Messages | `/v1/messages` | x-api-key |
| Google Gemini | `/v1beta/models/{模型 ID}:generateContent`，流式用 `streamGenerateContent` | x-goog-api-key |

可手动覆盖鉴权方式，支持 Bearer、x-api-key、api-key、x-goog-api-key。使用本地服务也需配置密钥。Gemini 流式请求会自动附加 `alt=sse`。

- 可选温度、Top P、最大输出 Token、超时、系统提示词和流式开关。采样参数留空时不发送。Anthropic 未填写最大输出时用 4096。超时默认 120 秒，范围 5 至 1800 秒。
- 对支持 DeepSeek 思考参数的 Chat Completions 服务，可选择关闭或不同推理强度。明确开启时省略温度与 Top P。通用兼容接口建议使用“跟随服务端”以省略 DeepSeek 扩展字段。
- 若网关不支持流式传输，可关闭流式回复再试。确认接口可用后还应在主界面测试一次，核对所选服务能否处理系统提示词和多轮消息。

## Markdown 回复

模型生成的标题、表格和代码块会随文字逐步排版。打开旧会话也会按新格式显示，无需重新提问。同一台电脑、同一 Windows 账户可继续使用 v0.3.x 的模型配置和聊天记录。

<p><img src="docs/markdown.png" width="48%" alt="Markdown 示例，包含中文标题、表格、列表和行内代码"></p>

- 支持一至六级标题、粗体、斜体、删除线、列表与任务清单、引用、分隔线、行内代码和围栏代码块。
- 表格支持左、右、居中对齐。宽表可在表格区域左右滚动，也可聚焦表格后按方向键。代码块可独立滚动并复制。
- 输入的提示词按原文显示。复制整条回复、导出对话以及后续追问时保留模型返回的 Markdown 源文。
- 使用内置的 Marked 词法分析器在本地解析。回复中的原始 HTML 按文本显示，允许换行标签。外链和远程图片不自动打开或加载，点击链接文字可复制 HTTP(S) 地址。

可以在主界面发送“请使用二级标题和三列表格比较 SLDPRT、STEP 和 STL，再用列表给出两条选择建议”，检查显示效果。上图为排版测试示例。

## 对话与数据

- 同一会话仅携带同一模型配置下最近的完整问答，最多 32 轮，连同当前消息限制在 14 万个字符内。新建会话、切换模型或改换服务地址、模型 ID、协议时，新目标不会收到旧目标的问答。中断、报错和演示内容不作为后续上下文。
- 回复可复制，最后一条回复旁的保存图标可导出本地对话文本。停止生成会保留已显示的文字，服务商可能已经计费。
- 点击 **+** 或拖入文件可保留本地附件标记。支持 SLDPRT、SLDASM、STEP、IGES、STL、X_T、DWG 等格式，每条最多 12 个。聊天只发送文字，附件名、路径、内容和图标均不作为附件提交。
- 文字消息会发给当前模型服务。请遵守单位的数据使用要求，勿在消息、系统提示词、截图或源码中放入 API Key。

| 快捷键 | 用途 |
| --- | --- |
| Enter / Shift + Enter | 发送 / 换行，输入法组词过程中不会触发发送 |
| Ctrl + O | 打开 CAD 文件选择窗口 |
| Ctrl + N / Ctrl + H | 新建对话 / 查看历史 |
| Esc | 关闭弹窗或菜单，无弹层时停止生成 |
| ↑ / ↓ / Enter | 在菜单中选择并确定选项 |

## 数据边界

- 模型配置、执行权限与 VBA 路径等分别保存在 `%LOCALAPPDATA%\AI_CAD_Assistant\Settings` 下的加密文件中，使用 [Windows DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata?view=netframework-4.8) 的当前用户范围。该保护不隔离同一用户身份运行的其他进程。请勿把密钥放在聊天内容、截图或源码中。
- 聊天附件不发起模型请求，不读取 CAD 几何、文件正文或图片内容。附件仅记录文件名、大小和修改时间。文件位置由系统选择器处理，聊天附件不向页面传递绝对路径。单独选择的宏工程会在设置页显示路径。
- 对话、草稿、所选模型的编号及附件元数据存放于当前用户的 WebView2 本地存储，目录位于 `%LOCALAPPDATA%\AI_CAD_Assistant\WebView2`。对话记录未做单独加密，最多保存 30 个会话，可在历史窗口搜索、恢复或删除。请避免在共享电脑上输入敏感内容。
- 首次打开使用默认选项。后续启动恢复上次会话。新建或切换对话时会停止当前回复。关闭后再次打开，中断的步骤不会自动执行。

## 执行权限

点击右下角的盾牌或锁形图标，选择对所有模型生效的权限。设置按当前 Windows 用户保存，重启后仍有效。配置缺失或无法读取时回到 **执行前确认**。

- **执行前确认**（默认）每次运行宏都弹出原生确认框，列明 SOLIDWORKS 进程、宏文件、模块和过程。取消或关闭确认框即放弃本次运行。
- **允许完全访问** 会跳过助手的逐次确认。在快捷入口选择脚本后即运行，未连接时点 **连接并运行** 后执行。保存的宏配置窗口中，按钮变为 **直接运行宏**。代码可修改文档和本地文件，请仅对可信代码开启。可随时切回执行前确认。

自动建模、脚本快捷入口和已保存的宏共用授权逻辑。两种模式都保留宏路径、入口及进程校验，也都不会自动运行聊天中的代码。新接入的代码执行入口应统一调用 `ExecutionPolicy.Authorize`。执行权限与联网搜索开关相互独立。

## 连接 SOLIDWORKS 并保存常用 VBA 宏

<p><img src="docs/permissions.png" width="43%" alt="全局权限选择"><img src="docs/connection.png" width="43%" alt="本机 SOLIDWORKS 连接、宏工程、模块和过程设置"></p>

1. 在同一台 Windows 电脑上，先以同一用户和相同权限级别启动 SOLIDWORKS，等待其启动完成。打开助手，点击左下角的 **未连接SOLIDWORKS**，然后点击 **连接**。
2. 助手使用本机 COM 对象 `SldWorks.Application` 附加到运行中的实例，无需填写服务器 IP 或端口。连接成功后显示进程 PID 和内部版本号。若打开了多个实例，请核对 PID 和当前活动文档。此版本使用 COM 返回的实例，不自动启动或关闭 SOLIDWORKS。
3. **浏览** 选择可信的 SOLIDWORKS VBA 宏工程 `.swp`。可点击 **读取入口** 查询无参数入口，或手动填写标准模块名与过程名。例如模块是 `Module1`，无参数过程是 `main`。模块名请以 VBA 工程实际名称为准。可选择运行后卸载宏工程。离线时也能先选择并保存工程。
4. **保存配置** 只保存文件路径和入口设置。连接成功、配置已保存且未被修改时，运行按钮才可用。默认模式下核对 Windows 确认框中的进程、文件和入口，选择“是”后调用 `ISldWorks.RunMacro2`。完全访问模式下跳过该确认框。宏可能写入本地文件、修改当前文档，请先审查脚本并备份工作文件。
5. 断开只释放助手持有的 COM 对象。重启助手后仍从未连接开始，已保存的宏配置可复用。若连接失败，先检查软件是否已完全启动、是否存在阻塞操作的对话框、两个进程权限是否一致。不要为此关闭宏安全检查。

### 可选的 VBA 工程测试

可在 SOLIDWORKS 中新建一个 VBA 宏工程，把标准模块内的示例入口替换成以下代码后保存为 `.swp`。在助手中选中该工程和对应入口，确认运行。弹出下方消息即可验证跨进程调用，不改动零件。

```vb
Public Sub main()
    MsgBox "AI CAD Assistant connected"
End Sub
```

聊天中出现的代码只作文本显示。脚本由用户从本机文件窗口选取。详情参阅 SOLIDWORKS 官方文档 [RunMacro2](https://help.solidworks.com/2024/english/api/sldworksapi/SOLIDWORKS.Interop.sldworks~SOLIDWORKS.Interop.sldworks.ISldWorks~RunMacro2.html)、[GetMacroMethods](https://help.solidworks.com/2022/english/api/sldworksapi/SolidWorks.Interop.sldworks~SolidWorks.Interop.sldworks.ISldWorks~GetMacroMethods.html) 和 [swRunMacroOption_e](https://help.solidworks.com/2026/English/api/swconst/SolidWorks.Interop.swconst~SolidWorks.Interop.swconst.swRunMacroOption_e.html)。

## 文件说明

| 路径 | 作用 |
| --- | --- |
| `AGENTS.md` | 主分支交付和运行包核对约定 |
| `docs/progress.png`、`tests/recovery_smoke.py` | 建模进度实测截图及折叠、展开、实时示意和小窗口测试 |
| `docs/Harness-Guide.md`、`docs/harness.png` | 建模使用、验收与数据边界，任务卡示例 |
| `src/Harness/PlanContract.cs`、`tests/Harness/PlanningTests.cs` | 设计与特征的字段定义、规划前检查、贴面位置与重新估算测试 |
| `src/Harness/ReferenceImages.cs`、`src/UI/reference.js` | 公开图片检索、来源限制、选图和单次任务的图像处理 |
| `tests/Harness/ImageTests.cs`、`tests/reference_smoke.py` | 匿名请求、主机限制、选图、缩放、模型切换与存储隔离测试 |
| `src/UI/preview.js`、`earcut.min.js` | 近似几何网格、带孔轮廓三角化、深度缓冲与旋转交互 |
| `runtime/skills.mjs` | 通用规划、参数、专业设计和核验方法 |
| `src/Harness/CadMcp.cs` | 本机 MCP 客户端、工具清单和调用接口 |
| `src/Harness/SpatialAudit.cs` | 预览阶段的实体范围、投影、连通分组、部件最少数量和间距检查 |
| `src/Harness/PreviewReview.cs` | 多视图或文本审查、结论校验和各轮问题记录 |
| `tests/Harness/ReviewTests.cs`、`tests/review_smoke.py` | 断开、错位、缺件、四视图、连续复核、草案隔离和再次复核的回归测试 |
| `docs/chair-*.png`、`docs/plane-*.png` | 回归测试中按修订前后几何渲染的四视图 |
| `src/Harness/Formula.cs` | 有限算术与参数表达式求值 |
| `src/Harness/ConceptScript.cs` | 多实体计划编译、基准和坐标转换、特征标记 |
| `src/Harness/ConceptInspection.cs` | 多实体尺寸、体积、重建与干涉核验 |
| `src/CAD-THIRD-PARTY.txt` | 几何工具和预览依赖的许可说明 |
| `tests/Plans/*.json` | 仅测试用的两阶段模拟响应 |
| `src/UI/cad.js` | 模式选择、任务进度、脚本导出、比较和恢复 |
| `runtime/worker.mjs`、`host-api.mjs` | 官方 DSH 组件注册、CAD 模型适配器、工具、串行环境适配 |
| `runtime/package.json`、`package-lock.json`、`build.mjs` | 依赖锁定、浏览器打包、生成摘要与许可 |
| `src/UI/dsh-runtime.js`、`dsh.js` | 预构建运行时和 Worker 消息桥，随 EXE 部署 |
| `src/Harness/PlanRecovery.cs` | JSON 修复、局部替换、分组进度、复核反馈与重试策略 |
| `tests/Harness/RecoveryTests.cs`、`tests/recovery_smoke.py` | 故障注入、长程恢复、可见性、暂停与取消 |
| `src/Harness/DshSession.cs`、`src/DSH-NOTICES.txt` | 桌面端协议、超时与步骤校验，运行时清单及许可 |
| `src/Harness/PartPlan.cs`、`PlanValidator.cs` | 设计与特征数据结构、部件依赖、轮廓、阵列和尺寸校验 |
| `src/Harness/PartScript.cs` | 旧任务兼容、脚本摘要、临时文件保护与步骤索引 |
| `tests/mcp/` | 官方 MCP 客户端兼容性测试及独立锁文件。仅用于开发和 Windows CI，运行包不包含这些依赖 |
| `tests/Harness/McpTests.cs` | MCP 能力发现、版本协商、工具边界及标准输入输出测试 |
| `src/Harness/CadKnowledge.cs` | 本地接口资料、几何知识和只读 MCP 标准输入输出服务 |
| `src/Harness/CadTasks.cs`、`TaskLedger.cs` | 编排、授权、互斥、SQLite 派发记录及异常恢复 |
| `src/Harness/PartBridge.cs`、`PartInspection.cs` | COM 现场指纹、单次派发、特征与解析几何回读 |
| `src/Host/CadDialogs.cs` | 原生确认窗口、导出和人工结束 |
| `tests/Harness/`、`tests/ScriptCheck/`、`tests/check_scripts.py` | C# 任务与模拟服务集成、转换后 VB 调用测试。Compat.cs 只在 Linux 测试时替代 Windows 专用组件 |
| `runtime/test.mjs`、`tests/worker-fixture.mjs` | 对预构建 DSH 执行独立测试、与 C# 任务服务联测 |
| `tests/cad_smoke.py`、`tests/dsh_smoke.py`、`tests/dsh-probe.mjs` | 任务卡、Chromium Worker 和可选外部 SDK 兼容性探针 |
| `dist/AI_CAD_Assistant-win-x64.zip` | 便携运行包，包含 EXE、配置、WebView2 SDK 运行库、原生加载器和第三方许可说明 |
| `examples/Cube10mm.swb` | 通过草图和拉伸凸台创建边长 10 mm 的立方体，检查体积 |
| `docs/SOLIDWORKS-Guide.pdf` | 连接设置、运行步骤、结果核验和故障排查图文说明书 |
| `dist/SHA256SUMS` | 运行包的 SHA-256 校验值 |
| `build.cmd` | 在 Windows 上还原锁定的依赖，编译并生成 ZIP |
| `src/AI_CAD_Assistant.csproj` | .NET Framework 4.8 x64 项目、SDK 引用和界面资源嵌入配置 |
| `src/packages.lock.json` | 锁定 NuGet 包的版本和内容哈希 |
| `src/App.config` | 运行时版本与 DPI 设置 |
| `src/Host/Program.cs` | STA 桌面入口、启动异常提示 |
| `src/Host/AssistantWindow.cs` | 顶层窗口、缩放、拖动、置顶、最小化、WebView2 初始化及消息分发 |
| `src/Host/ModelProfile.cs` | 模型预设、参数范围、地址及密钥校验 |
| `src/Host/ChatController.cs` | HTTP 请求、超时与取消、流式解析和错误提示 |
| `src/Host/ChatProtocol.cs` | 按接口构造地址、鉴权头、请求体并提取回复正文 |
| `src/Host/WebSearch.cs` | 选择联网工具、解析结果与引用、处理 Pro 搜索请求及工具回复 |
| `src/Host/ExecutionPolicy.cs` | 执行前确认与完全访问的统一权限检查 |
| `src/Host/ScriptSelection.cs` | Windows 文件选择、单次运行、文件变更校验、SWBasic 临时副本和宏入口选择 |
| `src/Host/SettingsController.cs` | 配置请求分发、原生宏选择、执行权限切换与检查及断线检测 |
| `src/Host/SettingsStore.cs` | 当前用户 DPAPI 加密读写、地址与宏入口校验 |
| `src/Host/SolidWorksBridge.cs` | 专用 STA 线程、COM 连接、VBA 入口读取和经授权的宏调用 |
| `src/Host/FileDialogs.cs` | Windows 文件多选和对话记录另存为 |
| `src/Host/LocalPage.cs` | 从程序集读取内嵌资源，限定页面来源和导航，无需 HTTP 服务 |
| `src/Host/Assistant.ico` | 应用程序、任务栏及原生窗口图标 |
| `src/Host/app.manifest` | 普通用户运行权限、Windows 兼容性与高 DPI 声明 |
| `src/UI/index.html` | 可交互控件、图标符号和弹窗的界面结构 |
| `src/UI/styles.css` | 排版、菜单、代码区、窄窗口与低高度布局 |
| `src/UI/app.js` | 输入、快捷键、附件、对话切换、重试及停止等事件处理 |
| `src/UI/platform.js` | Windows 消息桥与浏览器预览适配，集中管理文件类型 |
| `src/UI/models.js` | 模型列表、表单、图标、地址预览与测试连接 |
| `src/UI/chat.js` | 上下文筛选、流式事件和取消操作 |
| `src/UI/render.js` | 附件、对话、搜索来源与消息操作按钮 |
| `src/UI/markdown.js` | 按词法单元构造回复内容，保留流式表格与代码块的滚动位置 |
| `src/UI/marked.umd.js`、`src/Marked-LICENSE.md` | 内置 [Marked](https://github.com/markedjs/marked) 18.4.1 和随包分发的许可文件 |
| `src/UI/settings.js` | Windows 配置消息、连接状态、脚本选择与连接后继续、宏配置及宿主请求与响应 |
| `src/UI/store.js` | 本地会话、草稿、恢复和删除逻辑 |
| `src/UI/brand.svg`、`part.svg` | 助手及 SOLIDWORKS 附件的矢量图标 |
| `src/UI/` 下的 `deepseek.ico`、`glm.ico`、`minimax.ico`、`kimi.ico`、`gpt.png`、`claude.png` | 随程序嵌入的品牌图标 |
| `tests/settings_smoke.py` | 在普通及窄窗口中测试配置、按模型隔离、连接状态和取消分支 |
| `tests/BridgeSmoke.cs` | 验证执行权限、Pro 搜索请求和结果回传，并用模拟对象测试 STA、入口筛选、PID 检查、脚本完整性、授权取消、错误处理和 VBA 参数 |
| `tests/markdown_smoke.py` | 标题、表格、流式分片、窄窗口、原文复制、历史恢复和停用外部内容的测试 |
| `tests/ui_smoke.py` | Chromium 自动化交互测试，所有附件使用临时测试数据 |
| `tests/WindowsSmoke.cs`、`tests/windows-smoke.cmd` | 通过实际桌面窗体测试资源加载、置顶、原生文件对话框和本机模拟 API 的四种协议、鉴权、流式回复、上下文、搜索开关、图标和权限切换 |
| `.github/workflows/windows.yml` | Windows 构建和桌面测试，可手动触发 |
| `docs/home.png`、`docs/chat.png`、`docs/markdown.png`、`docs/models.png`、`docs/api.png`、`docs/connection.png`、`docs/brands.png`、`docs/permissions.png`、`docs/search.png`、`docs/script-connection.png` | 本文使用的前端界面预览 |
| `.gitignore`、`.gitattributes` | 忽略本地构建产物，统一文本换行和二进制文件处理 |

## 开发与验证

构建使用 .NET 10 SDK 和仓库内预构建的运行时。建议使用 Node.js 24.22.3 或更高的 24.x 运行开发测试。在仓库根目录运行以下命令。首次构建需要从 NuGet 下载依赖，开发时也可用 Visual Studio 打开项目文件。

```powershell
.\build.cmd
.\tests\windows-smoke.cmd
```

构建目录是 `artifacts\win-x64`。Windows 测试在单独的进程和测试目录中载入编译后的窗体，调起并取消原生打开窗口。测试使用临时凭据、独立用户数据目录和仅绑定本机回环地址的 HTTP 服务验证 DPAPI、请求头、协议、SSE、上下文及错误处理。主分支 CI 对已提交 ZIP 核对校验值、程序版本及内嵌界面文件，并在解压目录中重复测试。版本不符会阻止测试通过。测试不会调用付费账号。自动化测试中的 SOLIDWORKS 接口使用模拟对象，不会打开用户的零件。真实 VBA 互操作需要在本机安装 SOLIDWORKS 后按上文联调。

浏览器预览不持久化模型设置和密钥，不会调用模型。仅检查布局时，可用 Edge 打开 `src/UI/index.html`。浏览器预览隐藏桌面专属的置顶、最小化与关闭按钮，文件选择、复制和文本导出使用浏览器接口。界面测试需要 Python 3.10+ 和 Playwright。

```powershell
python -m pip install playwright
python -m playwright install chromium
python tests/ui_smoke.py
python tests/markdown_smoke.py
python tests/settings_smoke.py
dotnet run --project tests/Harness -- --fixtures artifacts/harness
python tests/cad_smoke.py
python tests/review_smoke.py
python tests/recovery_smoke.py
python tests/dsh_smoke.py
python tests/check_scripts.py
```

如本地已有 Chromium，可以设置环境变量 `CHROMIUM_PATH` 指向它的可执行文件。浏览器交互测试与 Windows 原生窗口测试相互独立。


### 验证 MCP 兼容性

从仓库根目录运行。Windows 主分支测试会对实际提交的 ZIP 解压后执行同一项检查。三个模式都会核对工具列表、计量单位、公式、设计、几何和预览脚本摘要，再检查非法输入后的恢复。测试只返回脚本文本，不连接 SOLIDWORKS。

```powershell
npm --prefix tests/mcp ci --ignore-scripts
node tests/mcp/compat.mjs artifacts/win-x64/AI_CAD_Assistant.exe
```

Linux 可在 `dotnet build tests/Harness -c Release` 后将上面第二行的 EXE 路径换为 `tests/Harness/bin/Release/net10.0/Harness.dll`。

### 重建或检查 DSH

修改 DSH、适配器、Marked 或 Earcut 后需要重建。提交时一并更新生成的脚本和许可文件。只检查当前产物是否与源码一致时，可跳过 `node build.mjs`，直接运行带 `--check` 的命令。

```powershell
cd runtime
npm ci --ignore-scripts
node build.mjs
node build.mjs --check
node test.mjs
cd ..
```

可选外部 CLI 握手测试需要 Node.js `^24.22.3 || >=26.13.1`，在隔离开发目录安装固定版 @deepseek-ai/dsh@0.3.0-rc.2 后执行 `node tests/dsh-probe.mjs <该包的绝对目录>`。探针仅发 initialize 和 shutdown，不运行用户任务。测试与运行包相互独立。真实 SOLIDWORKS 的成形成功率需单独测量。
