# WS Nexus 设计入口

## 整窗布局确认

- **Chromatic Pro 顶部版已定稿**。九个业务模块横排，全局搜索与账号工具在上方，风格切换在页面位置栏右侧。[系统设置整窗基准](<proposals/整窗基准/WS Nexus 系统设置.sketch>)
- **Fluent Aurora 侧边版已定稿**。相同九个模块纵排于 180 像素宽的左栏，系统设置保留双栏内容区。[侧边版定稿](<proposals/侧边布局/Fluent Aurora 侧边布局.sketch>)
- **Midnight Intelligence 深色外观**。深色分别应用于已定稿的顶部与侧边布局，两张系统设置画板保留各自的导航、文字与控件位置。[深色双布局审阅稿](<proposals/深色双布局/Midnight Intelligence 深色双布局.sketch>)

## 主档案运行预览

主档案沿用 Lunacy 定稿的七分类、客户名册与右侧资料卡。宽窗并排，窄窗点选客户后打开资料卡。名册可横向滚动查看完整 16 列。选择 Midnight Intelligence 会沿用上一次亮色布局，再点月亮可返回对应亮色。以下为同一份本地演示库的原生截图。

| 布局 | 亮色 | 深色 |
|---|---|---|
| 顶部 | [Chromatic Pro](主档案16列验收/chromatic-pro-left.png) | [顶部深色](主档案16列验收/midnight-intelligence-left.png) |
| 侧边 | [Fluent Aurora](主档案16列验收/fluent-aurora-left.png) | [侧边深色](主档案16列验收/midnight-sidebar-left.png) |

## 早期运行版本与预览

在 Lunacy 选择“打开本地文件”，载入 [WS-Nexus.sketch](WS-Nexus.sketch)。设计文件含三个页面、九个画板，文字和形状可独立选择。每个画板另有 SVG 图层版本和直接从原生窗口渲染的 PNG 对照图。SVG 与 Sketch 是布局交接稿，原生控件的焦点框、动画、滚动裁切和字体回退以 PNG 和运行程序为准。[Lunacy 文件支持](https://lunacy.docs.icons8.com/interface/)

|风格|工作方式|聊天|群组|客户|
|---|---|---|---|---|
|Fluent Aurora|侧边主导航；左选会话或群，右读原文、译文或成员关系|[预览](fluent-aurora-chat.png) · [图层](fluent-aurora-chat.svg)|[预览](fluent-aurora-groups.png) · [图层](fluent-aurora-groups.svg)|[预览](fluent-aurora-customers.png) · [图层](fluent-aurora-customers.svg)|
|Chromatic Pro|顶部主导航；宽列表在上，详情和草稿在下；适合横向扫描台账|[预览](chromatic-pro-chat.png) · [图层](chromatic-pro-chat.svg)|[预览](chromatic-pro-groups.png) · [图层](chromatic-pro-groups.svg)|[预览](chromatic-pro-customers.png) · [图层](chromatic-pro-customers.svg)|
|Midnight Intelligence|深色紧凑主导航；业务数据与审阅区并排，宽屏客户档案内嵌|[预览](midnight-intelligence-chat.png) · [图层](midnight-intelligence-chat.svg)|[预览](midnight-intelligence-groups.png) · [图层](midnight-intelligence-groups.svg)|[预览](midnight-intelligence-customers.png) · [图层](midnight-intelligence-customers.svg)|

已用 Lunacy 15.0.0.0 实际打开三个页面并切换画板。聊天画板中的“复制译文”可独立选择，属性面板显示 Segoe UI、14 号及文字边界。静态总览见 [九张运行界面](overview.png)。

## 组件与状态

应用采用 WinUI 3 NavigationView、CommandBar、ListView、InfoBar、PersonPicture 和 ContentDialog。标题约 24–30 DIP，表格内容 13–14 DIP。系统正文使用 Windows 字体回退，图标采用系统 SymbolIcon、Segoe Fluent Icons 及主题化分类底色。搜索无结果、原图缺失、模型未配置、回执未知和确认保存均有独立表现。七个分类标签保留文字、数量及程序化名称。

|图标语义|Windows 原生资源|
|---|---|
|聊天、回复草稿|Message、Comment|
|群组、成员、客户|People、Contact、PersonPicture|
|翻译、目标语言|World、Setting|
|AI 助手|FontIcon E945|
|采集、任务、通知|Sync、Calendar、Flag|
|导入、存储、设置|Import、Save、Setting|

## 客户分类布局

七个分类排列在客户运营中心标题下方。内容区达到 920 个有效像素时七项等宽；640 至 919 时分四项和三项两排，各排填满；低于 640 时由同一选择器切换分类。宽度按侧栏和详情面板占位后的实际可用空间计算。[当前分类栏实拍](chromatic-pro-categories.png)

## 重新导出

从项目目录运行 `bin\LocalRelease\WSNexus.exe --design-preview`。导出器在独立临时库载入同一组合成消息、群组及主档，用控件完成翻译、编辑草稿和主题切换。PNG 由 WinUI RenderTargetBitmap 生成。SVG 保存已布局的可编辑文本和形状，Sketch 文件再将它们组织为三页九个画板。原生源码的视觉入口为 AppShell、CustomerCenter、OperationsPage 和 OperationsReader。
