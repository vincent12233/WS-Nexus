# WS Nexus 原生设计系统

[原有布局、主题与桌面规则](DESIGN-SYSTEM.md) · [界面与图标决策](docs/decisions/0001-native-icon-system.md)

## 绘制与应用

业务图形采用 24 × 24 矢量画布，外轮廓使用 1.65 单位圆角线，细节使用 1.8 单位线。底形按前景色 14% 的透明度绘制。色彩来自 Themes/ModuleIcons.xaml 的主题资源。工具栏使用 Fluent 线性图标，选中和可切换业务标记同时改变形状或填充。按钮提供可访问名称。Windows 窗口管理与原生控件的系统标记遵循平台行为。

一级导航使用九个业务中心。表格最右两列承载热聊火焰与 VIP 皇冠，主档详情与列表共享标记状态。客户记录区承载同一客户的四类快捷登记。三套主题使用相同的命令与数据入口。

## 本地设计源

- [Lunacy 原生分层图标库](<docs/design/icon-system/WS Nexus Icon Library.free>)
- [完整画板与可复用组件](<docs/design/icon-system/WS Nexus Design System.sketch>)
- [可缩放图标总览](<docs/design/icon-system/WS Nexus Icons.svg>)
- [Fluent UI System Icons 的 MIT 许可](Assets/Fluent-System-Icons-LICENSE.txt)

65 个图标组件含 20 个项目业务与提醒图形、45 个 Fluent 工具图形。设计文件含浅深色共享色板。Chromatic Pro 默认顶部导航，Fluent Aurora 默认侧栏，用户可自行调整。Midnight Intelligence 用深色面板与提亮的前景色保持识别度。
