# Agent Desktop

让 AI 在 Windows 后台桌面里操作浏览器和桌面应用。你可以继续使用主桌面的鼠标和键盘，也可以打开管理器查看实时画面、接手操作。

> 在后台打开百度新闻，读一篇科技报道，用中文把摘要写进记事本。

## 快速开始

需要 Windows 10 或更高版本的 x64 系统、.NET Framework 4.8，以及可用的 Windows 子会话、远程桌面 ActiveX 控件和任务计划程序。

1. 运行 `AgentDesktop-Setup-x64.exe`。安装器会创建桌面快捷方式，将 `AgentDesktop` 加入用户 PATH，并安装 [Codex Skill](skills/windows-agent-desktop/SKILL.md)。当前安装包未签名。
2. 从桌面打开 **Agent Desktop**，确认管理员权限请求。首次使用时点击「启用功能」，再点击「连接桌面」，输入当前 Windows 账户密码。Windows Hello PIN 无法替代账户密码。
3. 重新打开 Codex，直接说「用 AgentDesktop 打开记事本」或「在后台打开浏览器」。也可以在新开的普通终端运行 `AgentDesktop` 查看命令，或把 `AgentDesktop mcp` 注册为 MCP Server。

关闭管理器窗口后，程序会留在系统托盘。密码只在管理器运行期间保存在内存中，从托盘退出后清除。**断开连接**会保留应用，**注销**会关闭子桌面中的应用，未保存的内容可能丢失。

## MCP Server

`AgentDesktop.exe` 内置零依赖 stdio MCP Server，支持 Codex、Claude Code、Claude Desktop、Cursor、VS Code 等 MCP 客户端直接调用，并将截图作为原生 `image/png` 图像块返回。

**一键写入客户端配置**（自动检测本机已安装客户端并填入 `AgentDesktop.exe` 绝对路径，保留原有其他 MCP 配置）：

```powershell
AgentDesktop mcp install
# 或指定单个客户端：codex / claude-code / claude-desktop / cursor / vscode
AgentDesktop mcp install codex
# 仅预览配置片段不改文件 / 移除配置
AgentDesktop mcp config
AgentDesktop mcp uninstall
```

也可以手动配置（详见 [MCP Server 配置指南](docs/MCP.md)）：

```json
{
  "mcpServers": {
    "agent-desktop": {
      "command": "AgentDesktop.exe",
      "args": ["mcp"]
    }
  }
}
```

- 传入 `["mcp", "--norm1000"]`（或 `AgentDesktop mcp install --norm1000`）可默认使用 `0..1000` 归一化坐标。
- 提供 `desktop_computer`（兼容 OpenAI / Anthropic / Gemini Computer Use 动作格式）、`desktop_observe`、`desktop_screenshot`、`desktop_control`、`desktop_batch`、`desktop_clipboard` 等 15 个工具。
- 每次工具调用结束后释放管理器管道，不阻塞终端里的单次 CLI 命令，同时子桌面 Worker 保持常驻。
- 各客户端完整配置示例、命令行自检和常见问题见 [MCP Server 配置指南](docs/MCP.md)。

## 命令行

在主桌面的 PowerShell 中启动子桌面的浏览器，确认前台应用，再查看屏幕尺寸和可点击控件。

```powershell
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
AgentDesktop run msedge.exe https://news.baidu.com/
AgentDesktop wait msedge 8000
AgentDesktop info
$file = Join-Path $env:TEMP ("desktop-" + [guid]::NewGuid() + ".png")
$view = AgentDesktop observe $file desktop | ConvertFrom-Json
$view.nodes | Where-Object id | Format-Table id, role, name, value, x, y
```

`run` 接受程序名或绝对路径，返回子会话 ID、初始 PID 和进程名。用 `wait` 或 `windows` 确认窗口已出现。参数规则见 `AgentDesktop run --help`。

`observe` 和 `screenshot` 默认以桌面物理像素为坐标（左上角为 `(0, 0)`），加 `--norm1000` 可改用 `0..1000` 归一化坐标。支持 `--region X,Y,W,H` 局部裁切、`--max-width N` 等比缩放和 `--overwrite` 覆盖已有文件。`observe` 节点包含 `automationId`、`focused`、`value`（密码框脱敏）、`checked` 和 `selected`，可用 `click-id`、`double-id`、`right-id`、`focus-id`、`type-id` 操作控件。

| 用途 | 命令示例 |
| --- | --- |
| 查看单条命令的用法 | `AgentDesktop click --help` |
| 启动记事本 | `AgentDesktop run notepad.exe` |
| 局部裁切截屏 | `AgentDesktop screenshot crop.png --region 100,100,400,300 --overwrite` |
| 修饰键点击 / 三击 / 中键 | `AgentDesktop click 25 175 --modifiers Ctrl` / `triple 25 175` / `middle 25 175` |
| 垂直与水平滚动 | `AgentDesktop scroll 600 420 --direction down --amount 3` / `hscroll 600 420 240` |
| 发送组合键（兼容 Web/X11 键名） | `AgentDesktop key Ctrl+L` / `AgentDesktop key ArrowDown` |
| 直接输入中文或从 stdin 读取 | `AgentDesktop text "你好，世界"` / `"多行文本" \| AgentDesktop type --stdin` |
| 读写隔离的子桌面剪贴板 | `AgentDesktop clipboard` / `AgentDesktop clipboard "文本"` |
| 向已校验控件输入文本 | `AgentDesktop type-id 4-ef0dff82b1-95 "搜索词" --clear` |
| 批量执行动作并截屏 | `AgentDesktop batch '[{"op":"click","x":100,"y":100},{"op":"sleep","duration":200}]' --screenshot --out after.png` |
| 统一 Computer Use 动作入口 | `AgentDesktop computer left_click --x 25 --y 175` |
| 启动 stdio MCP Server | `AgentDesktop mcp` |
| 获取机器可读的命令说明 | `AgentDesktop schema` |
| 查看 JSON Lines 长连接协议 | `AgentDesktop attach --help` |

## 使用限制

- 一次只能连接一个子桌面。主、子桌面共享当前账户的文件和应用配置。单实例应用可能把请求交给已有窗口。
- 「允许操作」只控制预览区的手动输入。普通 CLI 无需逐次确认 UAC。操作管理员窗口时，请使用管理器预览或管理员终端。
- 独占全屏和受保护的应用可能限制截图或键鼠输入。

## 从源码构建

在 Windows 上，从项目根目录运行以下脚本。版本号由 [VERSION](VERSION) 指定。

- `build.cmd` 编译程序，输出到 `bin/`。
- `build-installer.cmd` 编译并打包，输出安装包和 SHA-256 校验文件到 `dist/`。需要 NSIS 3.x。

安装并连接桌面后，在新开的普通 PowerShell 中运行 `.\tests\installed.ps1 -Connected`，检查安装、程序启动权限、截图和控件坐标。单独验证 `run` 可执行 [tests/run.ps1](tests/run.ps1)。

图标来自 [Lucide](ui/LUCIDE-LICENSE.txt)。
