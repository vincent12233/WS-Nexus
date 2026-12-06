# 产品与设计参考库

2026-12-04 核对。版本口径为在线文档访问快照，未安装的参考产品没有本机版本。第三列是对 WS Nexus 的设计建议。设计讨论使用合成资料；商业案例只保留来源链接。

## 产品功能

| 官方来源 | 观察方向 | 项目中的使用方式 |
|---|---|---|
| [WhatsApp Desktop](https://www.whatsapp.com/download) | 桌面会话与消息上下文 | 切换账号时同时更新会话标题和草稿归属；不从桌面客户端提取历史。 |
| [Telegram Desktop](https://desktop.telegram.org/) | 会话与媒体阅读 | 通过列表返回同一选中消息，检验长消息滚动位置。 |
| [Chatwoot](https://www.chatwoot.com/features/shared-inbox) | 共享收件箱、会话指派 | 从消息定位客户和跟进人，团队角色在后端落实前仅作为参考。 |
| [respond.io](https://respond.io/help/inbox) | 收件箱处理流程 | 将待回复与已处理分开，失败时保留草稿。 |
| [Front](https://front.com/assets/resources/downloads/Shared-Inbox-Management.pdf) | 团队对话的责任归属 | 发生人员交接时展示负责人及处理时间。 |
| [Intercom](https://www.intercom.com/help/en/) | 对话关联客户资料 | 保留右侧上下文，不把 AI 回复自动视为事实。 |
| [HubSpot CRM](https://developers.hubspot.com/docs/api-reference/crm-contacts-v3/guide) | 联系人标识、属性和关联 | 区分来源身份与稳定客户，VIP 作为同一主档的标签视图。 |
| [Twenty](https://docs.twenty.com/) | 记录、视图、字段 | 按表定义固定客户/业务列，选择一行后保持筛选上下文。 |
| [Attio](https://attio.com/help) | 记录和属性视图 | 把证据、候选值、人工值分层，显示更改范围。 |
| [EspoCRM](https://docs.espocrm.com/user-guide/activities-and-calendar/) | 活动、日历与客户关系 | 跟进到期与业务台账使用不同状态。 |
| [Linear](https://linear.app/docs/creating-issues) | 选中事项后的键盘/上下文命令 | 检查打开详情、返回和焦点恢复是否作用于同一行。 |
| [Raycast](https://manual.raycast.com/) | 命令搜索和键盘导航 | 命令提示列出当前账号和目标，危险动作单独确认。 |
| [Notion](https://www.notion.com/help/views-filters-and-sorts) | 同一资料的多个筛选视图 | 七分类共享主档，台账按登记而非重复建客户。 |
| [Arc](https://resources.arc.net/) | 空间和侧边导航 | 研究账号上下文的视觉提示，保留现有三套布局。 |
| [Microsoft PowerToys](https://learn.microsoft.com/windows/powertoys/) | Windows 工具入口和快捷键 | 核查全局与应用快捷键冲突，提供等效菜单入口。 |

## 设计与图标

| 官方资源 | 用途 | 适用范围和限制 |
|---|---|---|
| [Fluent 2](https://fluent2.microsoft.design/) | 状态、层级、焦点 | 优先用 WinUI 主题资源验证高对比度。 |
| [WinUI 3 Gallery](https://github.com/microsoft/WinUI-Gallery) | 原生控件样例 | 只为已确认需求查对应 XAML 和键盘模式。 |
| [Windows Community Toolkit](https://github.com/CommunityToolkit/Windows) | 原生控件补充 | 现有控件有缺口才评估按包引入。 |
| [Mobbin](https://mobbin.com/) | 成熟产品屏幕检索 | 账户或订阅限制时保留链接。 |
| [Refero](https://refero.design/) | 界面模式索引 | 用来比较信息密度。 |
| [Page Flows](https://pageflows.com/) | 多步骤流程索引 | 本轮页面抓取未成功；保留待查入口。 |
| [Dribbble](https://dribbble.com/) | 视觉探索 | 仅比较层级，展示稿不作为行为规范。 |
| [Behance](https://www.behance.net/) | 案例作品集 | 本轮页面抓取未成功；素材授权单独核实。 |
| [Fluent UI System Icons](https://github.com/microsoft/fluentui-system-icons) | 原生语义图标候选 | 同一动作复用语义；核对仓库许可并保留归属。 |
| [Lucide](https://lucide.dev/) | 线性图标备选 | 统一网格、笔宽和文本替代，避免多套混用。 |
| [Phosphor](https://phosphoricons.com/) | 多字重图标备选 | 可对比选中形态，逐项核对许可。 |
| [Tabler Icons](https://tabler.io/icons) | 线性图标备选 | 先对照已有图标的可识别性。 |
| [Iconify](https://iconify.design/) | 图标聚合检索 | 许可按具体上游图标集判定。 |
| [Rive](https://rive.app/) | 交互动画编辑 | 仅在状态转移需要时试验，验证减少动态效果。 |
| [LottieFiles](https://lottiefiles.com/) | 动画格式及样例 | 按单个动画权属核验，测原生运行成本。 |

## 设计验收

普通私聊验证账号、当前客户、证据与草稿的一致性。专用群验证未知号码和未知回执的表现。客户中心核对七分类、四组已确认表头及横向溢出。顶部布局、侧边布局及对应深色外观分别验证，须保留键盘可达性、选中对象、列表位置和可读对比度。参见[已确认的业务字段](../design/proposals/客户运营方案/WS%20客户运营方案.md)。
