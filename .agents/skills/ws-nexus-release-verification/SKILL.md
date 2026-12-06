---
name: ws-nexus-release-verification
description: 在 WS Nexus 发布或性能复验时，对同一 WinUI 构建核验本地工作流、按钮、安装证据和资源趋势。
---

从仓库根目录读取 csproj、checks、packaging 及 docs/open-items.md。记录提交、未提交边界与 Release 输出路径。测试只用独立工作目录与合成库。

1. 构建 Release，运行 checks/WorkflowChecks.csproj。使用新工作目录启动刚生成的 WSNexus.exe --ui-check。检查 docs/native-ui-results.md 的断言、退出码及 docs/design/preview-error.txt；不要把工作目录指向设计稿目录。
2. 性能调查先从同一操作的重复采样开始。dotnet tool restore 后用 dotnet-counters collect 收集 System.Runtime；同时采样目标进程的私有字节或工作集。区分启动、稳定、恢复阶段，注明时长、样本及原生内存尚未覆盖的部分。
3. 需要包验证时使用 packaging/New-Package.ps1 的明确 BuildFolder；在隔离目录验证 manifest、快捷方式与安装副本的原生控件。Test-Package.ps1 会写入 docs 下两份验收文件；保护已有修改，需隔离时复制脚本与包到临时验证树。
4. 将构建、数据断言、原生按钮、性能观察和平台接入分别判定。只有当前运行生成且内容完整的证据计入该次验收；长测或第二设备未执行时列出解除条件。
