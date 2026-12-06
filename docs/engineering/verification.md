# 测试、安全与性能证据

本机于 2026-12-04 对当前仓库 Release 重新执行。原生按钮通过 AutomationPeer 的 Invoke 路径操作真实 WinUI 控件，使用临时 SQLCipher 演示库。验收不涉及生产账号。

| 项目 | 实际观察 | 证明范围 |
|---|---|---|
| 构建与 Roslyn | Release 构建显式 EnableNETAnalyzers=true，0 警告、0 错误 | 当前 SDK 默认分析规则、XAML 编译和程序集输出；非完整安全审计。 |
| 业务与数据 | WorkflowChecks 67 项通过 | 去重、并发身份、账号隔离、回执状态、空字段审核、失败回滚、快照完整性、头像、备份、迁移及清理。逐项名称见同次运行的 workflow.txt。 |
| 原生 UI | 当前构建 24 项断言成功，单独运行的包内安装副本也通过同组 24 项 | 真实控件和对话框的部分操作、草稿、风格、模块切换和宽窄窗口。相同断言不重复计为额外覆盖。 |
| 打包和安装 | 包清单、隔离安装、快捷方式目标、安装副本进程退出 0；包与 DLL 摘要保存在 [本次结果](run-results.json) | 只覆盖当前设备的新安装与启动；已存在用户资料升级、回滚及另一台机器留待复验。 |
| .NET 漏洞公告 | dotnet list WS-Nexus.csproj package --vulnerable --include-transitive --no-restore --source https://api.nuget.org/v3/index.json 退出 0，未列出已知漏洞 | 本次查询的产品依赖树。工具链、原生依赖内部、尚未披露的问题须另外分析。 |
| Gitleaks | 官方 8.30.1；随机生成、永不生效的合成令牌触发 1 条，检测退出码 17。Git 历史 2 个提交，以及按 git ls-files -co --exclude-standard 枚举的 145 个当时可提交文件，各自扫描结果为 0 条。测试输出使用 --redact。 | 工作树扫描使用本地忽略目录内的文件投影，按工具默认规则处理；不覆盖忽略文件、截图 OCR 或设计包内部的全部数据，不能证明不存在秘密或账号越权。 |
| 性能 | dotnet-counters 10.0.750501 附加到独立 WorkflowChecks 进程，按秒采集 System.Runtime，CSV 有 109 条数据，目标最终通过 67 项。WPR 实际列出 Heap、CPU、VirtualAllocation 配置。 | 证明可采样；不是 WinUI 长稳基准。原生堆泄漏、连接池增长、系统句柄和大目录扫描仍无长时曲线。 |

## 重跑

在本仓库的 PowerShell 7 中运行。首次或依赖缓存缺失时先恢复两个项目。所有 UI 验收均写入新建的 bin/engineering-run-* 工作目录。

```powershell
dotnet restore WS-Nexus.csproj
dotnet restore checks/WorkflowChecks.csproj
./tools/Test-EngineeringBaseline.ps1 -CheckPackage
dotnet tool restore
./tools/Test-DocumentationMcp.ps1
```

原始综合验收目录为 bin/engineering-run-411235ada79545a68f51ceec2630a983，包含 workflow.txt、ui/docs/native-ui-results.md、docs/package-check.json 和 results.json。短时 CLR 样本位于 bin/engineering-perf-6bb640ef667243d1a547caa718531c34/counters.csv。首先检查输出是否新生成、断言计数与结尾标志，再读取退出码。单看退出码可能掩盖性能工具无采样目标或 UI 捕获异常。

## 候选测试工具

下列包版本来自当次 NuGet 稳定版本查询；表内候选没有安装或运行。查阅包页面时核对目标框架与许可。

| 工具 | 采用条件与边界 |
|---|---|
| [xUnit](https://xunit.net/) | 现有 console 断言已可自动执行；需要分类、并行隔离、测试发现时再迁移小组用例。NuGet xunit 2.9.3 是旧包名，v3 另查 xunit.v3。 |
| [FlaUI.UIA3 5.0.0](https://github.com/FlaUI/FlaUI) / [Appium Windows Driver](https://github.com/appium/appium-windows-driver) | 现有为进程内 Invoke；需要进程外 UIA 定位、系统文件选择器时优先小规模 FlaUI 试验。Appium.WebDriver 9.1.0 是客户端包，驱动与 Windows 服务需分别验证。 |
| [Microsoft.Playwright 1.65.2](https://playwright.dev/dotnet/) / [WireMock.Net 2.35.0](https://github.com/WireMock-Net/WireMock.Net) | 前者仅适用于真实浏览器界面；后者适合未来离线构造超时、取消、重投和 429。两者都不能代替 WhatsApp 平台证据。 |
| [Verify 33.8.0](https://github.com/VerifyTests/Verify) / [Stryker.NET 5.2.0](https://stryker-mutator.io/docs/stryker-net/introduction/) | 稳定 DPI、字体、语言和基准图后进行快照比较；对去重和证据保护的关键分支才做变异测试。 |
| [BenchmarkDotNet 0.15.8](https://benchmarkdotnet.org/) / [NBomber 6.7.1](https://nbomber.com/) | 分别用于微基准和有状态负载。先确定可重现批量输入与速度目标，随后单独测锁争用、队列滞后和资源回落。 |
| [Accessibility Insights](https://accessibilityinsights.io/) / [Roslyn](https://learn.microsoft.com/dotnet/fundamentals/code-analysis/overview) | 前者用于读屏、名称、焦点和高对比度的人工/自动结合检查；后者已随当前 SDK 真实运行。 |

## 安全工具取舍

[Semgrep](https://semgrep.dev/docs/) 与 [Trivy](https://trivy.dev/) 本机 PATH 未检出，未配置仓库上传。本轮选用已验证的 Gitleaks、Roslyn 和 NuGet 公告。后续如引入容器或需要 SBOM，再用 Trivy 对离线制品做受控扫描；若引入 Semgrep，先用合成 C# 样本验证目标规则的语言覆盖、误报和数据出口。[GitHub code scanning](https://docs.github.com/code-security/code-scanning) 需授权的远端仓库及符合条件的许可，当前无远端。检测真实秘密时只记录规则、位置和处置状态，不在报告中附值。文件名忽略规则不能识别改名后的敏感文档；暂存前人工检查数据来源。

## 运行条件和回归空白

原生回归未穷举所有按钮。需要独立测试跨账号异步返回、重复点击与取消、跨进程文件选择、125%–200% DPI、Narrator、高对比度和升级原有资料库。建议用固定生成种子的普通/专用双账号负载做过夜测试，记录采样区间及暂停/恢复后的资源变化。持久恢复验证以合成输入对账，真实断线补偿另需平台游标或可核对快照。
## 跨账号导入复测

2026-12-04。原生验收调用「导入历史」按钮，用固定的合成 CSV 替代系统选文件。真实解析器读出第一条记录后暂停，通过 WinUI 账号选择器切换账号，再读取第二条记录。操作原生确认或取消按钮后，按该次专属消息编号分别查询两个账号的 SQLCipher 记录数。每次测试使用独立消息编号；界面保留切换后的账号。

| 构建与操作 | 确认框目标 | 普通 A | 普通 B |
|---|---|---:|---:|
| 修复前，A→B 确认 | 普通 B | 0 | 2 |
| 修复后，A→B 确认 | 普通 A | 2 | 0 |
| 修复后，B→A 确认 | 普通 B | 0 | 2 |
| 修复后，A→B 取消 | 普通 A | 0 | 0 |

修复后 Release 为 0 警告、0 错误，67 项数据检查与 27 项原生断言全部通过。原始记录位于 bin/import-red-de0e1d95eb594adcb87fc3c155e4d71b/docs/native-ui-results.md 和 bin/engineering-run-b6ae0c56103d49b885a8aa7be05250c0/ui/docs/native-ui-results.md。使用 tools/Test-EngineeringBaseline.ps1 可复跑。真实 WS 接入保持冻结。
