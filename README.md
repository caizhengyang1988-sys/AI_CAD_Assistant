# AI_CAD_Assistant

Use AI to control CAD

**AI 建模助手 · Windows 前端预览版 v0.2.0**

[下载 Windows x64 运行包](https://github.com/caizhengyang1988-sys/AI_CAD_Assistant/raw/refs/heads/main/dist/AI_CAD_Assistant-win-x64.zip) · [查看源码](src/) · [交互测试](tests/)

独立的中文桌面窗口，可以置顶在 SOLIDWORKS 旁边。本版支持分模型配置 API 地址和密钥，并能连接已启动的 SOLIDWORKS 进程，手动运行已保存的 VBA 宏。聊天仍使用本地演示数据。对话中的“确认”只继续预览，真实的宏调用需要在连接窗口单独确认。

<p>
  <img src="docs/home.png" width="43%" alt="助手首页与建模需求输入区">
  <img src="docs/confirmation.png" width="43%" alt="示例 VBA 和执行前确认">
</p>

## 运行

1. 在 Windows 10 / 11 x64 上下载 [dist/AI_CAD_Assistant-win-x64.zip](dist/AI_CAD_Assistant-win-x64.zip)。若进入 GitHub 文件页面，请点 **Download raw file**。
2. **解压整个 ZIP**，保留同级 DLL、配置文件和 `runtimes` 目录，双击 `AI_CAD_Assistant.exe`。程序默认出现在工作区右下角。
3. 需要 [.NET Framework 4.8 或更高版本](https://dotnet.microsoft.com/download/dotnet-framework/net48) 和 [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/)。运行无需安装开发工具、配置 API Key 或启动 SOLIDWORKS。预览包未做代码签名。
4. 若出现初始化提示，请先检查解压后的文件结构、WebView2 运行时及当前用户对本地应用数据目录的写入权限。安装运行时后重新打开。

## 配置大模型 API

点击输入区的模型名称。点击模型行切换当前模型，点击这一行右侧的扳手只编辑该模型的配置。键盘可用上下键选择模型，右键移至扳手，Enter 打开。

<p>
  <img src="docs/models.png" width="43%" alt="每个模型右侧均有单独的扳手">
  <img src="docs/api.png" width="43%" alt="API 地址、密钥和加密保存说明">
</p>

- **API 地址** 填写服务端的完整 HTTP(S) 地址，例如 `https://api.example.com/v1` 或本机服务的 `http://localhost:8080/v1`。不要把 Key 填入地址。当前不接收含查询参数、用户信息或片段的 URL。
- **API Key** 只用于本机配置。无需鉴权的本地模型可以留空。点击眼睛只能预览本次输入的新值。保存后重开只显示“已配置”，不会把旧密钥发送回页面。保留原地址时留空会沿用旧值，换地址时需重新输入或删除旧密钥。
- “清除配置”需再次点击确认，仅删除当前模型的配置。Windows 程序按模型分别加密保存。浏览器预览不会保存真实密钥。
- 保存时不请求 API，不验证额度或模型可用性。聊天仍由本地示例驱动。

## 连接 SOLIDWORKS 并运行 VBA

<p><img src="docs/connection.png" width="45%" alt="本机 SOLIDWORKS 连接、宏工程、模块和过程设置"></p>

1. 在同一台 Windows 电脑上，先以同一用户和相同权限级别启动 SOLIDWORKS，等待其启动完成。打开助手，点击左下角的 **未连接SOLIDWORKS**，然后点击 **连接**。
2. 助手使用本机 COM 对象 `SldWorks.Application` 附加到运行中的实例，无需填写服务器 IP 或端口。连接成功后显示进程 PID 和内部版本号。若打开了多个实例，请核对 PID 和当前活动文档。此版本使用 COM 返回的实例，不自动启动或关闭 SOLIDWORKS。
3. **浏览** 选择可信的 SOLIDWORKS VBA 宏工程 `.swp`。可点击 **读取入口** 查询无参数入口，或手动填写标准模块名与过程名。例如模块是 `Module1`，无参数过程是 `main`。模块名请以 VBA 工程实际名称为准。可选择运行后卸载宏工程。离线时也能先选择并保存工程。
4. **保存配置** 只保存文件路径和入口设置。连接成功、配置已保存且未被修改时，**运行宏…** 才可用。核对 Windows 确认框中的进程、文件和入口，确认后才调用 `ISldWorks.RunMacro2`。宏可能写入本地文件、修改当前文档，请先审查脚本并备份工作文件。
5. 断开只释放助手持有的 COM 对象。重启助手后仍从未连接开始，已保存的宏配置可复用。若连接失败，先检查软件是否已完全启动、是否存在阻塞操作的对话框、两个进程权限是否一致。不要为此关闭宏安全检查。

### 首次联调

可在 SOLIDWORKS 中新建一个 VBA 宏工程，把标准模块内的示例入口替换成以下代码后保存为 `.swp`。在助手中选中该工程和对应入口，确认运行。弹出下方消息即可验证跨进程调用，不改动零件。

```vb
Public Sub main()
    MsgBox "AI CAD Assistant connected"
End Sub
```

聊天中的 `.bas` 代码预览不能直接作为宏工程运行。真实调用需要已保存的 `.swp` 文件、模块和过程名。详情参阅 SOLIDWORKS 官方文档 [RunMacro2](https://help.solidworks.com/2024/english/api/sldworksapi/SOLIDWORKS.Interop.sldworks~SOLIDWORKS.Interop.sldworks.ISldWorks~RunMacro2.html)、[GetMacroMethods](https://help.solidworks.com/2022/english/api/sldworksapi/SolidWorks.Interop.sldworks~SolidWorks.Interop.sldworks.ISldWorks~GetMacroMethods.html) 和 [swRunMacroOption_e](https://help.solidworks.com/2026/English/api/swconst/SolidWorks.Interop.swconst~SolidWorks.Interop.swconst.swRunMacroOption_e.html)。

## 复现视频中的交互

1. 点击输入区左下角的 **+ → 上传 CAD 文件**，在 Windows 原生文件窗口中选择一个或多个文件。也可以拖入文件。支持 SLDPRT、SLDASM、SLDDRW、STEP、IGES、STL、X_T、DWG 等格式。每条消息最多 12 个附件，点击附件右侧的 × 可移除。
2. 点击 **修改尺寸或特征** 填入视频中的提示词，也可直接输入“请将涡轮叶片的高度增大10%，壁厚减小20%”。点击模型名可切换演示选项，初始选项为 **DeepSeek V4.1 Flash**。
3. 按 Enter 发送。展开步骤查看说明，点击复制按钮可复制示例 VBA。脚本仅含打印示例，确认前可以停止或修改需求。
4. 输入“确认”或点 **确认演示**，观察后续状态。**另存为记录** 导出 UTF-8 文本，**撤销修改** 只改变当前预览状态。
5. 标题栏依次提供新建对话、历史对话、置顶、最小化和关闭。拖动标题栏可以移动窗口，拖动边缘可以调整大小。

| 快捷键 | 用途 |
| --- | --- |
| Enter / Shift + Enter | 发送 / 换行，输入法组词过程中不会触发发送 |
| Ctrl + O | 打开 CAD 文件选择窗口 |
| Ctrl + N / Ctrl + H | 新建对话 / 查看历史 |
| Esc | 关闭弹窗或菜单，无弹层时停止生成 |
| ↑ / ↓ / Enter | 在菜单中选择并确定选项 |

## 数据边界

- 模型配置与 VBA 路径等分别保存在 `%LOCALAPPDATA%\AI_CAD_Assistant\Settings` 下的加密文件中，使用 [Windows DPAPI](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata?view=netframework-4.8) 的当前用户范围。该保护不隔离同一用户身份运行的其他进程。请勿把密钥放在聊天内容、截图或源码中。
- 聊天附件不发起模型请求，不读取 CAD 几何、文件正文或图片内容。附件仅记录文件名、大小和修改时间。文件位置由系统选择器处理，聊天附件不向页面传递绝对路径。单独选择的宏工程会在设置页显示路径。
- 对话、草稿、模型选项及附件元数据存放于当前用户的 WebView2 本地存储，目录位于 `%LOCALAPPDATA%\AI_CAD_Assistant\WebView2`。最多保存 30 个会话，可在历史窗口搜索、恢复或删除。请避免在共享电脑上输入敏感内容。
- 首次打开使用默认选项。后续启动恢复上次会话。新建或切换对话时会停止当前预览。关闭后再次打开，中断的步骤不会自动执行。

## 文件说明

| 路径 | 作用 |
| --- | --- |
| `dist/AI_CAD_Assistant-win-x64.zip` | 便携运行包，包含 EXE、配置、WebView2 SDK 运行库、原生加载器和第三方许可说明 |
| `dist/SHA256SUMS` | 运行包的 SHA-256 校验值 |
| `build.cmd` | 在 Windows 上还原锁定的依赖，编译并生成 ZIP |
| `src/AI_CAD_Assistant.csproj` | .NET Framework 4.8 x64 项目、SDK 引用和界面资源嵌入配置 |
| `src/packages.lock.json` | 锁定 NuGet 包的版本和内容哈希 |
| `src/App.config` | 运行时版本与 DPI 设置 |
| `src/Host/Program.cs` | STA 桌面入口、启动异常提示 |
| `src/Host/AssistantWindow.cs` | 顶层窗口、缩放、拖动、置顶、最小化、WebView2 初始化及消息分发 |
| `src/Host/SettingsController.cs` | 配置请求分发、原生宏选择、运行前二次确认及断线检测 |
| `src/Host/SettingsStore.cs` | 当前用户 DPAPI 加密读写、地址与宏入口校验 |
| `src/Host/SolidWorksBridge.cs` | 专用 STA 线程、COM 连接、VBA 入口读取和已确认的宏调用 |
| `src/Host/FileDialogs.cs` | Windows 文件多选和演示记录另存为 |
| `src/Host/LocalPage.cs` | 从程序集读取内嵌资源，限定页面来源和导航，无需 HTTP 服务 |
| `src/Host/Assistant.ico` | 应用程序、任务栏及原生窗口图标 |
| `src/Host/app.manifest` | 普通用户运行权限、Windows 兼容性与高 DPI 声明 |
| `src/UI/index.html` | 可交互控件、图标符号和弹窗的界面结构 |
| `src/UI/styles.css` | 排版、菜单、代码区、窄窗口与低高度布局 |
| `src/UI/app.js` | 输入、快捷键、附件、对话切换、确认及停止等事件处理 |
| `src/UI/platform.js` | Windows 消息桥与浏览器预览适配，集中管理文件类型 |
| `src/UI/preview.js` | 离线演示提供程序、模型选项、示例代码与步骤事件 |
| `src/UI/render.js` | 附件卡片、对话、工具步骤、代码高亮和结果控件 |
| `src/UI/settings.js` | 模型配置弹窗、连接状态、宏配置及宿主请求与响应 |
| `src/UI/store.js` | 本地会话、草稿、恢复和删除逻辑 |
| `src/UI/brand.svg`、`deepseek.svg`、`part.svg` | 助手、模型选项及 SOLIDWORKS 附件的矢量图标 |
| `tests/settings_smoke.py` | 在普通及窄窗口中测试配置、按模型隔离、连接状态和取消分支 |
| `tests/BridgeSmoke.cs` | 用模拟对象测试 STA、入口筛选、PID 检查和 VBA 参数 |
| `tests/ui_smoke.py` | Chromium 自动化交互测试，所有附件使用临时测试数据 |
| `tests/WindowsSmoke.cs`、`tests/windows-smoke.cmd` | 通过实际桌面窗体测试资源加载、置顶、原生文件对话框和确认流程 |
| `.github/workflows/windows.yml` | Windows 构建和桌面测试，可手动触发 |
| `docs/home.png`、`docs/confirmation.png`、`docs/models.png`、`docs/api.png`、`docs/connection.png` | 本文使用的前端界面预览 |
| `.gitignore`、`.gitattributes` | 忽略本地构建产物，统一文本换行和二进制文件处理 |

## 开发与验证

安装 .NET 10 SDK 后，在仓库根目录运行以下命令。首次构建需要从 NuGet 下载依赖，开发时也可用 Visual Studio 打开项目文件。

```powershell
.\build.cmd
.\tests\windows-smoke.cmd
```

构建目录是 `artifacts\win-x64`。Windows 测试在单独的进程和测试目录中载入编译后的窗体，调起并取消原生打开窗口。测试使用独立目录和临时凭据验证 DPAPI。自动化测试中的 SOLIDWORKS 接口使用模拟对象，不会打开用户的零件。真实 VBA 互操作需要在本机安装 SOLIDWORKS 后按上文联调。

只改界面时，可直接用 Edge 打开 `src/UI/index.html`。浏览器预览隐藏桌面专属的置顶、最小化与关闭按钮，文件选择、复制和文本导出使用浏览器接口。界面测试需要 Python 3.10+ 和 Playwright。

```powershell
python -m pip install playwright
python -m playwright install chromium
python tests/ui_smoke.py
python tests/settings_smoke.py
```

如本地已有 Chromium，可以设置环境变量 `CHROMIUM_PATH` 指向它的可执行文件。浏览器交互测试与 Windows 原生窗口测试相互独立。

## 后续接入方式

当前的 `PreviewProvider.run(request, emit, signal)` 是界面与演示逻辑的分界。请求包含文本、所选模型、附件元数据和待确认方案。步骤、代码片段、待确认方案和结果通过事件更新页面，停止操作通过 `AbortSignal` 传递。

后续模型客户端可在 C# 宿主内按模型读取配置，通过结构化消息返回结果。若让模型提议真实改动，应由宿主绑定任务、目标文档和已审查的宏，再由用户单独确认。当前接口不接收任意脚本文本。
