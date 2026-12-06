# 实际架构与演进

## 原生视觉组件与本地业务接口

ModuleMark 绘制业务标识，ModuleIcon 创建工具栏与导航图形，页面按语义引用。AppShell 组合客户分页读取、账号目录、本地接收和自动化接口，CrmStore 提供本地实现。翻译和助手沿用各自已有接口。部分既有页面仍用 code-behind 管理交互，后续按业务边界逐页提取可测试的视图模型。


App → AppShell → CustomerCenter / OperationsPage → CrmStore → SQLCipher。本地按 CustomerId 关联身份、业务台账和任务。普通账号处理私聊，专用账号处理群组事件与指定消息元数据。LocalFeed 仅枚举已选本地来源目录。WorkspaceLanguageService 承载已配置的本机模型调用。应用默认进入 V5 独立本地库，--demo 进入独立演示库；原生回归使用随机临时目录。

当前实现为 .NET 10、WinUI 3、Windows App SDK 与 Microsoft.Data.Sqlite。密钥由 Windows DPAPI CurrentUser 封装。历史重建代码使用手写 SQL 和 code-behind。V5 的 MVVM 用例分层、EF Core 和可选同用户认证 IPC 尚需按实际模块接入。WebView2 和独立通信 Worker 保留为冻结方向。数据库写入始终由本地业务层处理。

原重建工程为 Documents/ChatGPT/WS/WS-Nexus，基线 df7acd53ef3bd016dad2ab641c1285de04b3c4c7。本工作副本保留了其已存在的产品源码、设计稿及本地变动，于 00da0a90c898288950c53e5d31983a98ab3a10cb 建立独立快照。历史 0.8.0 位于相邻 WS-Nexus，提交 13c73b48961868d33c32d4a453efecf2042e59e6。知客 source-backup 仅供业务对照。
