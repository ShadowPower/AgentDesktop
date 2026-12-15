# MCP Server 配置指南

`AgentDesktop.exe` 内置零依赖 stdio MCP Server（JSON-RPC 2.0），可以直接接入 Codex、Claude Code、Claude Desktop、Cursor、VS Code 等支持 MCP 的客户端。截图和界面观察结果会以原生 `image/png` 图像块返回，客户端模型不需要再额外调用读图工具或处理临时文件。

---

## 前置条件

1. 已安装或构建 `AgentDesktop`（默认安装路径为 `%LOCALAPPDATA%\Programs\AgentDesktop\AgentDesktop.exe`）。
2. 已从桌面打开 **Agent Desktop** 管理器并点击「连接桌面」。如果未连接，MCP 工具调用会返回连接错误，但 MCP Server 进程本身可以正常启动和列出工具。
3. 确认命令行能找到 `AgentDesktop.exe`（在新建 PowerShell 中运行 `Get-Command AgentDesktop.exe`）。如果宿主客户端没有加载最新用户 `PATH`，下面的配置可以直接改用绝对路径，例如：
   `C:\\Users\\<你的用户名>\\AppData\\Local\\Programs\\AgentDesktop\\AgentDesktop.exe`

---

## 一键自动配置（推荐）

`AgentDesktop.exe` 内置了配置助手，自动填入当前 `AgentDesktop.exe` 的绝对路径，并使用原子替换写入文件，不会改动已有的其他 MCP 服务器配置：

```powershell
# 自动检测本机已安装的客户端并写入配置（Codex / Claude Code / Claude Desktop / Cursor / VS Code）
AgentDesktop mcp install

# 只配置指定客户端
AgentDesktop mcp install codex
AgentDesktop mcp install claude-code
AgentDesktop mcp install claude-desktop
AgentDesktop mcp install cursor
AgentDesktop mcp install vscode

# 写入项目级配置（.mcp.json / .cursor/mcp.json / .vscode/mcp.json）
AgentDesktop mcp install vscode --workspace C:\path\to\project

# 默认启用 0..1000 归一化坐标
AgentDesktop mcp install codex --norm1000

# 仅打印带真实绝对路径的配置片段，不修改任何文件
AgentDesktop mcp config
AgentDesktop mcp config claude-desktop

# 卸载时仅移除 agent-desktop 条目，保留其他配置
AgentDesktop mcp uninstall
AgentDesktop mcp uninstall codex
```

支持的目标值：`auto`（默认，仅更新本机已有配置目录的客户端）、`all`、`codex`、`claude-code`、`claude-desktop`、`cursor`、`vscode`。写入完成后重启对应客户端生效。

---

## 启动参数

| 参数 | 行为 |
| --- | --- |
| `AgentDesktop.exe mcp` | 默认模式，所有坐标按子桌面物理像素解释（左上角 `(0, 0)`，默认分辨率 `1280x720`）。 |
| `AgentDesktop.exe mcp --norm1000` | 默认按 `0..1000` 归一化网格解释坐标，适合习惯归一化坐标的视觉模型；单次调用仍可通过 `coordSpace: "pixel"` 覆盖。 |
| `AgentDesktop.exe mcp --coord-space pixel` | 显式指定物理像素坐标，效果同默认模式。 |

---

## 各客户端配置方式

### 1. Codex CLI / Codex App

**方式 A：命令行添加**

```powershell
codex mcp add agent-desktop -- AgentDesktop.exe mcp
```

使用 0..1000 归一化坐标时：

```powershell
codex mcp add agent-desktop -- AgentDesktop.exe mcp --norm1000
```

**方式 B：编辑 `%USERPROFILE%\.codex\config.toml`**

```toml
[mcp_servers.agent_desktop]
command = "AgentDesktop.exe"
args = ["mcp"]
```

如果 `AgentDesktop.exe` 不在 Codex 启动时的 `PATH` 中，把 `command` 写成绝对路径（TOML 单引号字面量不需要转义反斜杠）：

```toml
[mcp_servers.agent_desktop]
command = 'C:\Users\<用户名>\AppData\Local\Programs\AgentDesktop\AgentDesktop.exe'
args = ["mcp"]
```

---

### 2. Claude Code

**方式 A：命令行添加**

```powershell
claude mcp add --transport stdio agent-desktop -- AgentDesktop.exe mcp
```

**方式 B：项目根目录 `.mcp.json`**

```json
{
  "mcpServers": {
    "agent-desktop": {
      "type": "stdio",
      "command": "AgentDesktop.exe",
      "args": ["mcp"]
    }
  }
}
```

---

### 3. Claude Desktop

编辑 `%APPDATA%\Claude\claude_desktop_config.json`，在 `mcpServers` 下加入一项，保存后重启 Claude Desktop：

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

如果 Claude Desktop 提示找不到程序，把 `command` 改为完整路径（JSON 中反斜杠需双写）：

```json
{
  "mcpServers": {
    "agent-desktop": {
      "command": "C:\\Users\\<用户名>\\AppData\\Local\\Programs\\AgentDesktop\\AgentDesktop.exe",
      "args": ["mcp"]
    }
  }
}
```

---

### 4. Cursor

编辑项目内 `.cursor/mcp.json` 或全局 `%USERPROFILE%\.cursor\mcp.json`：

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

---

### 5. VS Code（Copilot Chat MCP）

在工作区 `.vscode/mcp.json` 中添加：

```json
{
  "servers": {
    "agent-desktop": {
      "type": "stdio",
      "command": "AgentDesktop.exe",
      "args": ["mcp"]
    }
  }
}
```

---

## 自检 MCP Server

无需启动 AI 客户端，可以在 PowerShell 中直接验证握手和工具列表（不需要连接子桌面）：

```powershell
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
@(
  '{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-03-26","capabilities":{},"clientInfo":{"name":"test","version":"1.0"}}}'
  '{"jsonrpc":"2.0","id":2,"method":"tools/list"}'
) | AgentDesktop.exe mcp
```

正常情况下会输出两行 JSON：

1. `id: 1` 的 `result.serverInfo.name` 为 `"agent-desktop"`。
2. `id: 2` 的 `result.tools` 包含 15 个工具定义。

如果已经连接子桌面，可以再发一条 `desktop_info` 验证完整调用：

```powershell
'{"jsonrpc":"2.0","id":3,"method":"tools/call","params":{"name":"desktop_info","arguments":{}}}' | AgentDesktop.exe mcp
```

---

## 暴露的工具清单（15 个）

| 工具名 | 用途 |
| --- | --- |
| `desktop_computer` | 统一入口，兼容 OpenAI / Anthropic / Gemini 动作名（`screenshot`、`zoom`、`left_click`、`double_click`、`triple_click`、`right_click`、`middle_click`、`move`、`drag`、`scroll`、`type`、`keypress`、`hold_key`、`wait`、`cursor_position` 及 `actions[]` 批量执行）。 |
| `desktop_info` | 读取子会话 ID、屏幕分辨率、光标位置、前台进程/PID、权限状态及 `inputRestricted`。 |
| `desktop_screenshot` | 截取全屏或局部区域（`region`），支持 `maxWidth`/`maxHeight` 等比缩放，返回 PNG 图像块。 |
| `desktop_observe` | 同时返回 PNG 图像块与 UI Automation 控件树（含 `id`、`role`、`name`、`automationId`、`focused`、`value`、`checked`、`selected`、`bounds`、`x`、`y`）。 |
| `desktop_tree` | 读取/按名称和角色过滤 UIA 树，或传入 `x`、`y` 检查单个像素下的控件（不截屏）。 |
| `desktop_control` | 按已校验的控件 `id` 执行 `click`、`double`、`right`、`focus`、`type`（可选 `clear` 清空）。 |
| `desktop_click` | 鼠标 `click`、`double`、`triple`、`right`、`middle`、`move`、`move_by`、`press`、`lift`，支持修饰键点击（`modifiers`）。 |
| `desktop_drag` | 两点拖拽（`x,y,endX,endY`）或多点路径拖拽（`path`）。 |
| `desktop_scroll` | 在 `(x, y)` 执行垂直或水平滚动，支持 `direction`+`amount` 或原始 `delta`/`deltaX`。 |
| `desktop_keyboard` | Unicode 文本输入（`text`）、组合键（`key`）、持续按键（`keydown`/`keyup`/`hold`）、硬件扫描码（`scan`）与释放全部按键（`release`）。兼容 Windows、Web（`ArrowDown`）和 X11（`Page_Down`、`Control_L`、`Super`）键名。 |
| `desktop_batch` | 按顺序执行 1–16 个动作，遇错即停，可选结束时附带 `screenshot` 或 `observe`。 |
| `desktop_run` | 在子桌面启动程序（传 `program` 与 `args[]`，不做 shell 展开）。 |
| `desktop_windows` | 列出窗口（`list`）、切换焦点（`focus`）、等待进程进入前台（`wait`）或纯等待毫秒（`sleep`）。 |
| `desktop_clipboard` | 读、写或清空隔离的子桌面剪贴板，不影响主桌面剪贴板。 |
| `desktop_pixel` | 取单点像素（`sample`）、区域找色（`find_color`）或等待像素变色（`wait_pixel`），适合 Canvas 和全屏应用。 |

---

## 常见问题

1. **提示找不到 `AgentDesktop.exe`**：安装器更新的是用户级 `PATH`，已打开的桌面应用不会自动刷新环境变量。重启对应客户端，或把配置中的 `command` 改为完整路径 `%LOCALAPPDATA%\Programs\AgentDesktop\AgentDesktop.exe` 展开后的实际路径。
2. **工具返回连接错误（`ErrorConnect`）**：先在桌面打开 **Agent Desktop** 管理器并点击「连接桌面」。连接恢复后无需重启 MCP Server，下一次工具调用会自动连接。
3. **返回 `input_restricted`**：当前子桌面处于前台的是管理员权限窗口，而 MCP Server 运行在普通用户权限下。请在管理器预览区手动操作，或以管理员身份启动宿主客户端。
4. **CLI 和 MCP 能否同时使用**：可以。MCP Server 仅在每次 `tools/call` 执行期间连接管理器管道，调用结束即释放，空闲时不会阻塞终端里的单次 `AgentDesktop` 命令；只有长时间占用管道的 `AgentDesktop attach` 才会与 MCP 并发冲突。
5. **同时安装了 Skill 和 MCP 会冲突吗**：不会。在同时配置了 MCP 和 Codex Skill 的环境里，[SKILL.md](../skills/windows-agent-desktop/SKILL.md) 已注明优先使用 MCP 工具，无 MCP 时回退到 CLI。
