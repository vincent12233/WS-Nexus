# 工具、Skills 与 MCP 清单

核查日期 2026-12-04。路径以本次 Windows x64 工作站为准。仅对能够运行的工具标注通过。候选版本为查询上游当日的公开记录；不表示已安装。

## 构建和桌面环境

| 工具 | 本机版本、路径与证据 |
|---|---|
| [.NET SDK](https://dotnet.microsoft.com/download) | 11.0.100，MSBuild 18.12.2，C:\Program Files\dotnet。目标 net10.0-windows10.0.22621.0，x64；Microsoft.NETCore.App 和 WindowsDesktop.App 10.0.15 均在，当前构建和运行通过。系统为 NT 10.0.26300。 |
| [Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/) / [Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/) | csproj 目标包 10.0.22621.57；NuGet 实际解析 Windows.SDK.BuildTools 10.0.26100.4654、MSIX 1.7.251221100、WindowsAppSDK 2.6.4。包在 %USERPROFILE%\.nuget\packages。Appx 实查 Microsoft.WindowsAppRuntime.2 x64 2.7.0.0，位于 %ProgramFiles%\WindowsApps。未把 NuGet 构建工具计为完整独立 Windows SDK 安装。 |
| [Visual Studio](https://visualstudio.microsoft.com/) | 注册项、标准目录及 devenv/vswhere 未检出完整 IDE。本轮用现有 CLI 完成 XAML 构建。需要交互式 XAML 调试、Native Heap 调试时再选对应工作负载。 |
| [Git](https://git-scm.com/) / [PowerShell](https://github.com/PowerShell/PowerShell) | CodexPrimaryRuntime.v26-1201-1055-0 包的 dependencies/native/git/cmd/git.exe 为 2.56.0.windows.4，dependencies/native/powershell/pwsh.exe 为 7.6.9；均实际执行。以 Get-Command 重新解析版本化安装路径。 |
| [Node](https://nodejs.org/) | C:\Program Files\nodejs\node.exe 26.13.1，process.release.lts 为 Lithium，用于已有本地设计生成。 |
| [Python](https://www.python.org/) | %LOCALAPPDATA%\Python\pythoncore-3.15-64\python.exe 3.15.2 已执行。WindowsApps 别名在沙箱内不可运行。官方 Skill 校验实际使用 %USERPROFILE%\.cache\codex-runtimes\codex-primary-runtime\dependencies\python\python.exe 3.12.14，PyYAML 6.0.4 位于 bin/engineering-tools/skill-validator。 |
| [WebView2](https://developer.microsoft.com/microsoft-edge/webview2/) | 注册版本 158.0.4370.45，C:\Program Files (x86)\Microsoft\EdgeWebView\Application。当前业务界面采用 WinUI/XAML。 |
| [Lunacy](https://icons8.com/lunacy) | C:\Program Files\Lunacy\Lunacy.exe，注册版本 15.0.0.0。此前本会话在 Lunacy 打开并导出画板；本轮盘点 docs 下 11 份 .sketch，未修改设计。 |
| [WPR / WPA](https://learn.microsoft.com/windows-hardware/test/wpt/) | %WINDIR%\System32\wpr.exe 10.0.26100 实际列出 CPU、Heap、VirtualAllocation 等配置。WPA 桌面分析器未检出。原生堆趋势仍需单独采集。 |
| [dotnet-counters](https://learn.microsoft.com/dotnet/core/diagnostics/dotnet-counters) | 10.0.750501，仓库根 dotnet-tools.json 锁定，dotnet tool restore 可恢复。已附加到独立合成测试进程并导出 System.Runtime 数据。 |
| [Gitleaks](https://github.com/gitleaks/gitleaks/releases/tag/v8.30.1) | 8.30.1，bin/engineering-tools/gitleaks-v8.30.1/gitleaks.exe。官方 zip SHA256 D29144DEFF3A68AA93CED33DDDF84B7FDC26070ADD4AA0F4513094C8332AFC4E 与发布校验文件一致。阳性合成输入命中，历史扫描已运行。 |

下列桌面工具按 PATH、常见路径、卸载项及适用的 Appx 标识核对；未检出时本机版本与路径记为未知，便携版可能位于未枚举目录。

| 可选工具及来源 | 当前选择与使用条件 |
|---|---|
| [Figma Desktop](https://www.figma.com/downloads/)、[Inkscape](https://inkscape.org/)、[Rive](https://rive.app/) | 未检出本机桌面版。Lunacy 可编辑既有设计；在线 Figma 连接器另行验证。动画或跨团队设计协作时再选。 |
| [WinUI 3 Gallery](https://github.com/microsoft/WinUI-Gallery)、[Accessibility Insights](https://accessibilityinsights.io/docs/windows/overview/) | 未检出桌面版。Gallery 官方仓库可查询；原生控件 Invoke 已实测，完整读屏/焦点审核单列。 |
| [DB Browser for SQLite](https://sqlitebrowser.org/)、[Postman](https://www.postman.com/downloads/) | 未检出。使用本工程加密测试库核对真实 SQLCipher 版本；HTTP 文档探针使用 PowerShell。 |
| [Process Explorer](https://learn.microsoft.com/sysinternals/downloads/process-explorer)、[Process Monitor](https://learn.microsoft.com/sysinternals/downloads/procmon)、[PerfView](https://github.com/microsoft/perfview)、[WinDbg](https://learn.microsoft.com/windows-hardware/drivers/debugger/) | 未检出桌面版。句柄泄漏、文件重扫、GC 分配栈和原生转储分别触发相应工具；按需取得诊断数据。 |

## Skills

项目 .agents/skills 中的三个目录均通过 OpenAI quick_validate.py。winui-app 来自 [OpenAI 固定提交](https://github.com/openai/skills/tree/49f948faa9258a0c61caceaf225e179651397431/skills/.curated/winui-app)，保留 Apache 2.0 许可和 16 份参考文档；这里只使用现有工程的控件和验证指引。附带的 config.yaml 会配置开发机，未运行。ws-nexus-data-review 专管账号/身份/事务/AI 来源；ws-nexus-release-verification 专管独立构建、包和资源证据。格式校验与本次流程演练不能证明下一个会话已自动选用；从本仓库开启会话后可按名称调用。

本机用户目录另有 code-review、codebase-design、setup-matt-pocock-skills；.system 中检出 skill-installer、skill-creator、openai-docs、imagegen、create-statusline、review-agent。宿主另提供 UI/UX、设计和电脑操作插件。本次执行官方 installer 列表及安装脚本、creator 校验脚本。ui-workflow-toolkit 在可见宿主目录和工程清单中未检出，来源、版本和兼容性待核。

| 候选来源 | 处理 |
|---|---|
| [UI UX Pro Max](https://github.com/nextlevelbuilder/ui-ux-pro-max-skill)、[Anthropic Skills](https://github.com/anthropics/skills) | 前端设计/风格建议与已有工具有交叉；保留资料入口，不用网页模板替换 XAML。 |
| [Superpowers](https://github.com/obra/superpowers) | systematic-debugging、test-driven-development、verification-before-completion 适合作为工作法；已有独立断言和验收技能，本轮未安装整套流程。 |
| [Microsoft Skills](https://github.com/microsoft/skills)、[OpenAI Skills](https://github.com/openai/skills) | 微软云服务技能按真实接入再选；此次采用 OpenAI WinUI 单项。代码审查、架构已有本机能力；数据库、性能和安全由项目技能、实际工具及验收覆盖。 |

## MCP

项目配置位于 .codex/config.toml。tools/Test-DocumentationMcp.ps1 从本机对固定公开测试输入执行 initialize、tools/list 和 tools/call，检查结果语义；只记录版本、工具名和字符数。三项远端 HTTP 服务无需本机启动子进程。此次协商协议 2025-03-26。当前宿主的 codex mcp list --json 没有列出三个新条目；从本仓库根打开受信的 Codex 会话后再次核对。未修改用户级信任或全局配置。

| 服务与官方来源 | 模式、版本及权限 | 本轮验证与适用边界 |
|---|---|---|
| [Microsoft Learn](https://github.com/MicrosoftDocs/mcp) | 远端 HTTPS 1.0.0；仅公开文档搜索 | microsoft_docs_search 查询 WinUI，返回 23,903 字符。 |
| [Context7](https://github.com/upstash/context7) | 远端 HTTPS 4.9.4；允许库名解析与文档查询 | 无密钥公开查询实测通过，解析 SQLite 再取事务文档，后者 6,745 字符；额度或认证要求随服务变化。 |
| [DeepWiki](https://docs.devin.ai/work-with-devin/deepwiki-mcp) | 远端 HTTPS 4.0.2；仅公开仓库目录 | read_wiki_structure 对 microsoft/WinUI-Gallery 返回 648 字符。不传本地代码。 |
| [GitHub](https://github.com/github/github-mcp-server) | 宿主管理的已授权连接器，服务端构建号未公开；能力取决于安装权限 | search_repositories 命中 microsoft/WinUI-Gallery。仅验证读公开仓库；未使用外部写入。 |
| [Figma](https://developers.figma.com/docs/figma-mcp-server/) | 宿主托管，依账户、席位及文件授权；版本未公开 | whoami 首次未成功，重试成功；未保存账号信息、访问设计文件或验证设计写入。 |
| [Serena](https://github.com/oraios/serena) | 本地 Python/uv 与语言服务器，可读写代码；未装版本未知 | 仓库当前使用 rg、MSBuild、Roslyn；若需跨项目符号重构，再用合成 C# 工程验收查找引用并限制编辑能力。未宣称启动。 |
| [Playwright MCP](https://github.com/microsoft/playwright-mcp)、[Chrome DevTools MCP](https://github.com/ChromeDevTools/chrome-devtools-mcp) | npm 发布查询为 0.0.86、1.15.0。Node 与浏览器，可访问 DOM、网络及浏览器上下文 | 暂无待测网页业务面；不开放真实浏览器配置。后续 WebView/授权页采用隔离的浏览器测试账号，优先选其一。 |
| [Sequential Thinking](https://github.com/modelcontextprotocol/servers/tree/main/src/sequentialthinking) | 本地 Node stdio，npm 2.2.0；处理传入的思考步骤 | 不提供额外工程测量或产品数据，本轮不常驻；未做运行验证。 |
