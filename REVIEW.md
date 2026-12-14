# Agent Desktop 0.1.0 验证记录

## 已验证

- 使用 .NET Framework 4.8 引用程序集交叉编译 x64 程序，生成 NSIS 安装包。核对了文件版本、三种语言各 255 条资源、安装包 SHA-256 和解包文件内容。随包 Skill 通过格式检查。
- 在隔离的 Wine 环境中检查了 7 种区域设置下的 39 个命令帮助、`schema` 和启动历史。未连接管理器时，直接调用安装包中的 CLI 返回连接错误。
- 在同一 Wine 桌面中，通过测试程序调用已编译的命令解析、管理器校验和 Worker 执行逻辑。用 `run notepad` 启动记事本，`wait` 和 `windows` 返回的前台 PID 与启动结果一致。错误的会话、前台 PID 和程序名均被拒绝。
- 通过绝对路径、App Paths 和 PATH 启动 [测试程序](tests/RunProbe.cs)，核对进程 ID、工作目录和完整参数。另用 `CommandLineToArgvW` 校验了 2,000 组随机参数，覆盖空字符串、中文、空格、引号和反斜杠。

## Windows 子会话验证

本次构建期间 Windows 10 虚拟机处于关机状态。真实子会话中的进程归属和普通权限传递仍待验证。安装包未签名。

在 Windows 安装并连接桌面后，从项目目录的新普通 PowerShell 运行以下测试。

```powershell
.\tests\installed.ps1 -Connected
```

其中的 [run.ps1](tests/run.ps1) 会编译临时测试程序，分别通过单次命令和 `attach` 启动，检查子会话 ID、PID、权限、工作目录及参数。测试程序自行退出，脚本清理临时文件。
