# 原生、数据与后台工程决策

2026-12-04。版本以 [工具清单](toolchain.md) 的项目解析值为准。以下候选组件只有在出现对应约束时才进入试验分支。

## 原生桌面

| 能力 | 当前入口与决策 | 验收方式 |
|---|---|---|
| WinUI 3、XAML、窗口和 Composition | AppShell.xaml 与 OperationsPage.xaml 保留单窗口、账号选择、导航及控件事件。窗口大小通过 AppWindow 管理；动画需要减少动态效果选项，当前不增加 Composition 层。[Windows App SDK](https://learn.microsoft.com/windows/apps/windows-app-sdk/) | 同一原生窗口切换主题与宽度，查看选中客户、译文及草稿是否保留。 |
| MVVM、Community Toolkit | 可从复用且难以测试的命令抽离 ViewModel；现有 CrmStore 与展示层已有分工。优先复用原生控件，再评估包依赖。[MVVM Toolkit](https://learn.microsoft.com/dotnet/communitytoolkit/mvvm/) · [Windows Community Toolkit](https://github.com/CommunityToolkit/Windows) | 保留原入口、命令可用条件和状态反馈。 |
| 虚拟化与异步界面 | ListView 依赖有限测量空间；虚拟化不能消除一次性 SQL 查询和材料化全部行的开销。先测打开名册、连续滚动和重复扫描耗时，再决定数据库分页或增量加载。[WinUI 列表优化](https://learn.microsoft.com/windows/apps/develop/performance/optimize-gridview-and-listview) | 用合成大列表记录首屏、滚动、内存和输入响应，后台完成时核对原账号。 |
| 高 DPI、字体、键盘 | 核对 100/125/150/200% 下中文、英文、长号码、金额；窄窗检查分类选择器和表格溢出。Tab 经过可操作控件，返回详情后恢复行焦点。焦点、选中、禁用均能通过文字或形态区别。[键盘交互](https://learn.microsoft.com/windows/apps/design/input/keyboard-interactions) | 既有宽窄断言与真实 DPI/Narrator 分开；后两项待验。 |

## 数据通路

1. **源与账号。** LocalFeed 每 8 秒触发一次，working 避免同一实例重入。Scan 在线程池枚举目录，CrmFeed.ProcessFeed 在 16 MB 上限内读取、计算摘要、解析并提交。选目录时防止两个账号共享同一路径。普通私聊与专用群使用不同事件模型。
2. **一致性。** 已有事务再次核对账号、目录和接收状态，并将数据与已处理摘要一并提交。重放、批次回滚和重启是当前合成测试的核心。未来真实 webhook 的去重键应使用平台实际返回的范围；缺事件或缺身份分别进入覆盖不明和待核实。
3. **持久化。** SQLCipher 由 Microsoft.Data.Sqlite.Core 接入，参数绑定、外键、版本迁移和 CurrentUser DPAPI 密钥构成当前边界。已有 schema v2 升 v3、恢复旧版备份测试。连接并发、读写锁和恢复文件应在同一数据量下测量。[SQLCipher](https://www.zetetic.net/sqlcipher/) · [SQLite 事务](https://sqlite.org/lang_transaction.html) · [DPAPI](https://learn.microsoft.com/dotnet/api/system.security.cryptography.protecteddata)
4. **WAL 决策。** WAL 的读者快照、单写者和 checkpoint 会改变资源与备份行为。本轮保留原设置；试验时覆盖活跃读者、未 checkpoint 写入、备份、崩溃后恢复与 sidecar 权限。仅复制打开的主文件不足以证明取得一致快照。[SQLite WAL](https://www.sqlite.org/wal.html)
5. **客户与 AI。** 全局客户身份与各账号的群关系、原消息归属分开保存。保留原始及标准号码；国内写法须有可信地区依据再规范化。[libphonenumber](https://github.com/google/libphonenumber) 供后续对照。AI 只提取有原话依据的候选，核对编辑后原文和旧值，冲突交人工。归档和清理要保护待审核证据。本地模型走 127.0.0.1；示例译文不足以证明模型质量。[已确认字段](../design/proposals/客户运营方案/WS%20客户运营方案.md)

## 后台技术选型与触发条件

| 候选 | 使用条件及约束 |
|---|---|
| [.NET Worker / Hosting](https://learn.microsoft.com/dotnet/core/extensions/workers) 与 [DI](https://learn.microsoft.com/dotnet/core/extensions/dependency-injection) | 需要脱离窗口独立运行时引入宿主；明确停止与清空队列、用户身份及 DPAPI 密钥边界。当前任务随窗口生命周期。 |
| [System.Threading.Channels](https://learn.microsoft.com/dotnet/core/extensions/channels) | 实测生产速度超过消费速度后使用有界队列与背压。队列不是持久游标，进程退出后以数据库为准。 |
| [Polly](https://www.pollydocs.org/) | 仅重试瞬时外部错误，遵守服务端限制，给副作用操作设置幂等标识；认证失败进入重新授权。 |
| [Quartz.NET](https://www.quartz-scheduler.net/) | 跨重启定时任务出现明确需求时验证持久作业与错过触发的语义；账户切换和停用要取消投递。 |
| [Stateless](https://github.com/dotnet-state-machine/stateless) | 当状态迁移变得难以枚举时引入，数据库仍记录状态与版本；当前用已有接收状态字段。 |
| [Named Pipes](https://learn.microsoft.com/dotnet/standard/io/pipe-operations) | 分离工作进程后才需要 IPC。约束同用户 ACL、协议版本、超时和消息大小。 |
| [Serilog](https://serilog.net/) 与 [OpenTelemetry .NET](https://opentelemetry.io/docs/languages/dotnet/) | 先用合成数据和本地输出，记录耗时、类别、错误码和计数。禁记正文、令牌、密钥、完整号码与原图；对指标避免高基数身份标签。引入外部导出需单独授权。 |

## 性能与安全验收

候选版本快照来自 nuget.org 稳定版索引。CommunityToolkit.Mvvm 8.4.2、Polly 8.9.1、Quartz 4.9.2、Stateless 5.21.0、libphonenumber-csharp 9.0.44、Serilog 4.4.2、OpenTelemetry 1.21.0、Microsoft.Extensions.Hosting 和 DependencyInjection 均为 11.0.0。上述包均未加入产品清单。引入前需验证 net10 目标兼容性；Channels 与 NamedPipeServerStream 可先使用框架自带 API。

短测记录 CLR 指标可用性。长测应固定构建、输入频率、文件规模和操作序列，分别记录托管堆、私有字节、句柄、UI 卡顿、磁盘读写和空闲后的回落趋势。必要时用 WPR/WPA 区分托管、原生和图形分配。诊断资料保存在忽略目录；真实工作库、密钥、备份、转储和聊天材料留在授权边界内。过期数据依应用的清理/恢复流程处理，权限模型与第二设备恢复各自验收。
