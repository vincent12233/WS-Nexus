# 工程结构与运行

Windows x64 原生 XAML 和 WinUI 3 提供 NavigationView、ContentDialog、PersonPicture、UI Automation 与窗口绑定的文件选择器。项目目标为 net10.0-windows10.0.22621.0，Windows App SDK 2.6.4。桌面窗口、XAML 资源及本地业务服务在同一进程中运行。

|职责|入口|约束|
|---|---|---|
|进程与风格|App、AppShell、CustomerCenter|默认从演示工作区进入，七分类始终属于客户运营中心|
|工作区与表单|OperationsPage、OperationsReader、OperationsMonitoring、WorkspaceForms|作用域按账号、群或号码传给业务层；普通会话草稿独立于界面主题|
|可信身份|CrmIdentity、CrmEvents|标准号码使用明确的国际格式，平台标识可先保留；号码冲突待核对|
|主档及台账|CrmStore、CrmOperations|唯一 phone 与客户主键分离。VIP 是标记，四种登记共享主档，可独立多次登记|
|群组、事件、通知|member、member_event、member_notice、receipt|账号与稳定群号共同限定关系，账号、群号、事件号唯一。历史事件保留，当前关系按事件时间更新|
|本地任务|LocalFeed、CrmFeed、feed_state、ingest_file|已选择目录由单一账号接收。完整文件批次、业务写入与 SHA-256 游标在同一事务提交；失败可重试|
|私聊和助手|message、model_output、suggestion、draft、LocalModel|消息按账号、标准号码、来源编号去重；翻译按消息、语言和模型保存；采纳建议只写空字段|
|资料安全|Microsoft.Data.Sqlite.Core 10.0.0、SQLCipher 2.1.11、ProtectedData 10.0.0|每个 Windows 用户的演示库采用独立随机密钥，DPAPI CurrentUser 保护。还原前校验并生成安全副本|
|表格|WorkspaceFiles、ExcelDataReader 3.8.0|支持 CSV/TSV 及 Excel 导入预览。主档导出为 CSV，含公式前缀的内容转义|
|设计与自动化|DesignExport、NativeWorkflowChecks、checks|演示导出和界面回归在独立临时库运行|

## 本地接收格式

在采集任务选定账号后选择一个本地文件夹。新建或复制完整的 UTF-8 JSON 数组文件，可先写临时扩展名再改为 .json。程序运行期间约每八秒扫描。每个文件最多 16 MB。建议按时间命名，便于运维核查。失败可修正文件后重试。

普通账号接收私聊示例。

```json
[{"id":"m-01","phone":"+14155550180","body":"城市：成都","direction":"收件","at":"2026-12-01T09:00:00Z"}]
```

专用账号接收稳定群号、事件编号、成员标识和可核实号码。缺少号码时可只提供成员标识。回执的 id 为指定群消息标识。

```json
[
  {"type":"进群","group":"SG-DEMO","id":"evt-1","member":"person-1","phone":"+14155550180","at":"2026-12-01T09:00:00Z"},
  {"type":"回执","group":"SG-DEMO","id":"announcement-1","phone":"+14155550180","status":"已读","at":"2026-12-01T09:10:00Z"}
]
```

专用目录还支持不带正文的群目录与成员快照。例如，在同一账号目录内提交以下两个来源事件。

```json
[
  {"type":"群目录","group":"SG-DEMO","title":"周三交流","at":"2026-12-01T09:00:00Z"},
  {"type":"成员快照","group":"SG-DEMO","id":"snapshot-1","complete":true,"count":1,"members":[{"phone":"+14155550180"}],"at":"2026-12-01T10:00:00Z"}
]
```

完整快照需要来源总数与去重名单一致，部分名单只更新可见成员。处理账号和群分别定位，群改名保留既有成员关系。

资料库版本为 3，支持从项目 v2 升级及还原 v2 备份。口令换机包使用独立密钥，恢复时重新用目标 Windows 用户的库密钥加密，账号目录须重新绑定。数据中心的私聊保留操作在执行前重新检查预览范围，清理保留事件标识以阻止旧批次恢复正文。已有备份按创建时的状态保存。

群身份使用稳定群号，名称可在群组设置中修改。专用目录拒收额外正文字段。群级提醒开关作用于后续处理的事件，包括补采。重复事件只产生一次提醒。本机模型通过固定 127.0.0.1:11434 调用，禁止代理及重定向。[Ollama Chat API](https://docs.ollama.com/api/chat)

