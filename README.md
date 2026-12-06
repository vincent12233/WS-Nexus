# WS Nexus

## Windows 桌面发行与更新

安装包统一命名为 `WS Nexus.exe`。双击桌面快捷方式后，可在工作区入口或「设置 → 关于软件」检查更新。运行中的客户端会在启动后及每四小时检查一次，有新版时由用户决定何时下载安装、何时重启。

本机使用 `C:\WS-Nexus-Releases\stable.json` 指向已发布的签名版本，安装包放在同目录下以版本号命名的子目录（如 `C:\WS-Nexus-Releases\1.0.11`）。1.0.10 及更早版本读取 D 盘镜像，这些版本需手动安装一次 1.0.11 或连接 GitHub 更新源。其他电脑可在「检查更新 → 私有仓库访问设置」保存仅有 WS-Nexus 仓库 Contents 读取权限的 GitHub 令牌。令牌使用 Windows 当前用户 DPAPI 加密。

后续发行时递增 `WS-Nexus.csproj` 的三段式 Version，执行 Release x64 自包含发布（WindowsAppSDKSelfContained=true），然后用 `packaging/New-ExeInstaller.ps1` 打包到以版本号命名的目录。将对应源码提交推送到私有仓库后，运行 `packaging/Publish-DesktopRelease.ps1 -PackageDirectory <版本目录> -SourceCommit <GitHub提交SHA> -Notes <更新说明>`。维护者在发布进程中提供 GH_TOKEN，签名私钥留在本机证书库。脚本校验远端文件后一并更新 GitHub 正式发行版和本机更新索引。请为签名密钥轮换预留一个由旧密钥签署的客户端过渡版本。

## 查看当前图标与界面

直接启动 Release x64 的 WSNexus.exe，在「打开工作区」中选择「本地工作区」。初始入口主题为 Chromatic Pro，成功进入后会沿用上次选择。客户主档、侧栏、工具栏及通知所用的矢量资源和可编辑稿见 [设计系统入口](DESIGN_SYSTEM.md)。


## 当前 V5 开发入口

本工作副本执行 [V5 完整总纲](PRODUCT-REQUIREMENTS.md)。阶段状态以 [唯一任务清单](CURRENT-TASKS.md) 为准。历史记录描述相应版本的结果。V5 数据仅使用独立目录，真实通信及商业发布冻结。

### 启动本地开发版

Release x64 可执行文件位于 `bin/x64/Release/net10.0-windows10.0.22621.0/win-x64/WSNexus.exe`。直接运行进入独立本地库，加 `--demo` 打开双账号合成演示。两个工作区可从右上角“更多”互相打开。已构建的本机包位于 `bin/packages/`。本版在当前 Windows 设备验证，目标设备需具备匹配的 .NET 10 与 Windows App SDK 运行时。

- [V5 可编辑画板](docs/design/v5/WS-Nexus-V5.sketch) 与 [交互原型](docs/design/v5/appearance.html)
- [客户主档实际窗口](docs/design/v5/chromatic-pro-customers.png) 与 [系统设置](docs/design/v5/chromatic-pro-settings.png)
- [业务回归](docs/v5-evidence/workflow.txt)、[原生回归](docs/v5-evidence/native-ui.md)、[独立安装验证](docs/v5-evidence/install/package-check.json)



Windows x64 原生客户运营工作台。启动后进入带有明确标记的本地演示工作区。九位合成客户、两组群数据和三条私聊用于演练。正式平台接入保持冻结。

## 打开与安装

本机可直接运行 `bin\LocalRelease\WSNexus.exe`，保留同目录依赖。分发包位于 `bin\packages\WS-Nexus-win-x64-*.zip`。解压后可直接运行 `app\WSNexus.exe`，或用 PowerShell 执行同级 `Install-WSNexus.ps1` 安装到当前用户的 Programs 目录并建立开始菜单快捷方式。包内有逐文件校验清单。运行需要 x64 .NET 10 与项目版本匹配的 Windows App Runtime。

## 在演示工作区操作

1. 从客户运营中心查看主档案、热聊、VIP、跟票、报名、开户、入金。VIP 是主档标签。四项业务分别登记日期、状态和内容，支持一人多笔。客户详情可编辑资料、导入获准头像、安排跟进及进入关联私聊。
2. 打开专用 WS，选择账号后登记进群事件。相同国际号码会匹配同一主档。使用“通知”处理提醒，使用“阅读统计”查看指定账号、群及消息的回执。仅有来源身份时进入“身份核对”。
3. 打开普通 WS，选择普通 A 和林澈的会话，选中询问周三安排的英文消息。点击“翻译”可对照示例译文。“回复建议”可写入可编辑草稿。“会话摘要”限定本账号与对方最近 20 条私聊。切换风格后仍保留草稿。
4. 在 AI 智能中心核对候选字段及原消息，可采纳、修订或拒绝。已有人工作业的字段受保护。在“系统管理 → 模型与语言”分别填写本机已安装的翻译与助手模型名称。留空时仅提供指定示例的固定演示结果。
5. 在采集任务指定本地 JSON 目录后，可接收初次历史与新增文件，暂停、恢复、取消、重试及查看已提交批次。文件格式见架构文档。在数据中心可预览和导入主档表格、补全空字段、封存或恢复客户、按账号和日期清理私聊正文。加密备份页可创建本机副本，或以独立口令导出与恢复换机包。

## 开发与验证

本机确认 Windows NT 10.0.26300 x64，SDK 11.0.100、.NET 10.0.15、WinUI 3 / Windows App SDK 2.6.4。Windows 目标为 10.0.22621.0。使用 PowerShell 7 在本目录执行。

```powershell
dotnet restore .\WS-Nexus.csproj
dotnet build .\WS-Nexus.csproj -c Release --no-restore -o .\bin\LocalRelease
dotnet run --project .\checks\WorkflowChecks.csproj -c Release
.\bin\LocalRelease\WSNexus.exe
```

原生操作回归参数为 `--ui-check`。设计导出参数为 `--design-preview`。两者都从工程根目录启动，使用独立临时数据库。打包执行 `.\packaging\New-Package.ps1`。正式演示资料位于 `%LOCALAPPDATA%\WSNexus\DemoWorkspace`。SQLCipher 密钥由当前 Windows 用户的 DPAPI 保护。

## 交付索引

[知客 43 项核对](docs/知客功能逐项核对.md) · [完整需求](docs/requirements.md) · [工程与配置](docs/architecture.md) · [平台能力表](docs/platform-capabilities.md) · [设计与九张预览](docs/design/README.md) · [验收结果](docs/acceptance.md) · [待复验事项](docs/open-items.md)

功能参考来自[知客产品与审计矩阵](https://github.com/vincent12233/zhike-6.1.0-source-backup/blob/2fa54cba3cd9125c2676de9f7e67739b4a56a7a6/docs/audit/v3-requirements-status.md)。WS Nexus 在本地新工程中独立实现。
