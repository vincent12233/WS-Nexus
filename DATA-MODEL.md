# 客户业务数据

| 领域 | 当前对象 | 关键语义 |
|---|---|---|
| 主档案 | customer、customer_ops、identity_map | 稳定客户 ID、原始号码和标准号码，人工维护资料优先 |
| 分类 | customer 的 active / vip、entry | 热聊和 VIP 属于同一客户；四种业务台账以类型和记录号独立保存 |
| 群组 | member、member_event、snapshot_event、group_observation | 同一客户可属于多个群；不完整名册无法证明退出 |
| 沟通 | message、draft、model_output、suggestion | 账号、消息或会话确定归属，保留原文、建议与审核状态 |
| 运营 | task、history、audit、tracked、member_notice | 主档、群关系、跟进、阅读和事件明细关联 |
| 本地自动化 | local_rule、rule_run | 规则保存匹配条件、跟进标题、期限和启用状态。每个规则与客户的组合仅对应一条执行记录和跟进任务。 |
| 资料与保护 | avatar、archived、excluded、preference | 原图保存在加密库，工作区可备份，排除来源和封存分别处理 |

金额当前使用整数最小货币单位与币种；扩展精度须覆盖币种差异并保留历史金额。账号内通信与统一 CRM 客户可见范围须分别核验。架构变更先覆盖已有数据库、加密备份及失败回退，避免以新库成功替代升级验证。

## P15 工作区与来源

版本 8 使用 workspace_origin 区分普通与演示工作区。disabled_account 保存停用状态，pending_departure 保留先到达的退出事件，legacy_receipt 保留无法确认追踪登记的历史回执供核对。工作区来源、账号权限及指定消息登记均在本地数据服务校验。
