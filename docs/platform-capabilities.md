# WhatsApp 接入能力

核查日期为 2026-12-04。本工程交付 Windows x64 原生客户端，直接进入单独的演示资料库。正式连接继续冻结。没有执行 Meta 登录、订阅、发送或真实联系人信息查询。下表的字段来自文档示例，所有行的真实返回字段均为空。

|功能|接入方式与条件|官方依据|文档字段或范围|实测状态|应用表现和证据|
|---|---|---|---|---|---|
|企业授权|WhatsApp Business Platform，企业账号、Meta 应用、资产授权和受支持的注册流程。接入需要受控的服务端回调与证书|[平台入口](https://developers.facebook.com/documentation/business-messaging/whatsapp/overview/)、[Embedded Signup](https://developers.facebook.com/documentation/business-messaging/whatsapp/embedded-signup/overview/)|WABA、业务电话号码 ID，最终权限随授权资产核对|官方文档支持，待实测|设置显示冻结状态，本地账号仅隔离演示输入|
|私聊收件|Cloud API 订阅企业号码的消息 webhook|[消息 webhook](https://developers.facebook.com/documentation/business-messaging/whatsapp/webhooks/reference/messages/)|消息 ID、时间、发送方及消息类型对应的内容|官方文档支持，待实测|普通 WS 展示本地批次、会话、原文和译文|
|私聊历史|满足地区、版本和账号资格的 Business App Coexistence，用户授权同步|[共存模式](https://developers.facebook.com/documentation/business-messaging/whatsapp/embedded-signup/onboarding-business-app-users/)|按文档，最近六个月的一对一聊天可同步，实际范围由账号和交付结果确定|官方文档支持，待实测|本地历史导入记录实际覆盖的时间，真实历史回填未启用|
|个人群历史|Business App 共存模式|[功能比较](https://developers.facebook.com/documentation/business-messaging/whatsapp/embedded-signup/onboarding-business-app-users/)|该接入方式不提供群聊历史同步|当前接入方式不支持|专用群只接收关系、元数据与指定消息回执|
|群目录和群管理|Groups API，需 Official Business Account。文档排除共存号码及 Multi-solution Conversations 号码|[群组概览和限制](https://developers.facebook.com/documentation/business-messaging/whatsapp/groups/)|业务管理群的稳定标识、群信息、活跃群列表|官方文档支持，待实测|专用 WS 按账号及稳定群号展示；本地更名保留关联|
|进群、退群、无号码身份|具备群资格并订阅 group_participants_update|[群组 webhook](https://developers.facebook.com/documentation/business-messaging/whatsapp/groups/webhooks/)|成员增减类型、user_id、可选 wa_id、事件时间，移除可能部分失败|官方文档支持，待实测|重复投递幂等、无号码暂存、核实后关联、冲突进入核对；见 WorkflowChecks|
|离线期间事件补齐|需核对订阅交付、可恢复游标、时间覆盖及快照完整性|[群组 webhook](https://developers.facebook.com/documentation/business-messaging/whatsapp/groups/webhooks/)|平台缺口和账号实际返回时段待确认|待确认|文件批次可重放，未据部分名单推断退群|
|指定群消息已读与送达|具备群资格，对业务发出的具体群消息接收状态通知|[群消息状态](https://developers.facebook.com/documentation/business-messaging/whatsapp/groups/groups-messaging/)|聚合 webhook 对应单群、单消息及单状态，可能包含多条状态对象|官方文档支持，待实测|按账号、群号及消息标识查询本地回执，缺回执状态未知|
|成员高清头像|需获得受支持的授权头像来源，区别于企业自身业务头像|[平台概览](https://developers.facebook.com/documentation/business-messaging/whatsapp/overview/)|未取得可普遍读取任意成员原图的官方字段或返回值|待确认|本地获准图片保留原字节、来源文件、尺寸、更新时间，可查看原图|
|发件|授权的 enterprise phone number、消息权限、服务窗口或获批模板及相应条件|[平台发送示例](https://developers.facebook.com/documentation/business-messaging/whatsapp/overview/)、[客户服务窗口](https://developers.facebook.com/documentation/business-messaging/whatsapp/embedded-signup/onboarding-business-app-users/)|消息 ID、后续发送或失败状态|官方文档支持，待实测|可编辑和复制草稿，正式发送冻结|
|本地运营流程|演示账号、合成事件或用户选择的本地输入|本工程 checks 和原生操作记录|见本地数据模型和验收报告|仅演示模式已验证|见 [验收记录](acceptance.md)|

复验需要明确允许真实测试、测试企业及号码、Meta 应用和权限、接收 webhook 的 HTTPS 服务、符合目标地区及群资格的账号，以及受试联系人同意。交付物中没有真实平台密钥或 OAuth 客户端密钥。

## 工程准备阶段复核

2026-12-04 复核官方文档。共存授权包含是否分享历史的选择；文档对一对一消息列出最近六个月的可同步范围，群聊不在这条历史通路内。验收时记录授权选择、实际收到的首末时间、缺口和取消授权后的处理。[Meta 共存模式](https://developers.facebook.com/documentation/business-messaging/whatsapp/embedded-signup/onboarding-business-app-users/)

Groups API 面向具备 Official Business Account 资格的受支持企业号码；官方页面列出每群最多 8 名参与者，并排除 Business App 共存号码。真实大群或既有个人群不能按这个接口承诺覆盖。群参与者事件需要按稳定群标识及实际收到的成员字段处理。当前所有此类平台能力均未用真实账号验收。[Groups API](https://developers.facebook.com/documentation/business-messaging/whatsapp/groups/) · [群事件字段](https://developers.facebook.com/documentation/business-messaging/whatsapp/groups/webhooks/)
