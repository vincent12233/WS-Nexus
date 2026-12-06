# 单群目录验证

本机组件只接收指定群名和 WhatsApp 群 JID。WinUI 在校验身份的独立普通工作区内启动，用「专用 A」接收目录。群组页面显示连接状态。

1. 构建原生项目及 Host/GroupHost.csproj。运行 Register-Host.ps1，传入 GroupHost.exe 路径，登记当前 Windows 用户的 Chrome Native Messaging 主机。
2. 在测试账号所在的 Chrome 配置中从扩展程序页面加载 Extension 目录。已有 WhatsApp Web 标签页需要刷新。安装后的脚本仅在该站点顶层页面运行。
3. 用 Start-TestGroup.ps1 指定 WS Nexus 程序和一个准确群名，启动独立窗口。首次启动创建空隔离库，返回工作区目录和身份。再次打开同一库时，使用原程序并传入 --web-group-session --qa-workspace "<工作区目录>" --qa-id <身份>。
4. 登录后查找同名目录行的群标识，或利用群元数据名称索引精确查询主键。混合目录只有在组合索引同时限定群类型与指定群名时才参与检索。查询只返回键，界面分别报告缺少索引、查无编号及编号冲突。只接受标准群 JID。同名冲突、没有稳定编号或页面结构不支持时等待核实。
5. 运行 Test-Catalog.mjs 检查目录匹配。Test-Host.mjs 在群名为 WSNexus synthetic bridge test 的隔离会话中验证本机协议。真实浏览器交付需要独立验证。

关闭隔离窗口可停止接收。可在 Chrome 扩展程序中移除该连接器。主机注册表项位于当前用户 Software\Google\Chrome\NativeMessagingHosts\com.wsnexus.groupcatalog。
