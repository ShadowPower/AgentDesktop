# Offline regression tests. No login, registry changes or desktop input.
[CmdletBinding()]
param([string]$Directory)
if (!$Directory) { $Directory = Join-Path $PSScriptRoot '..\bin' }
$ErrorActionPreference = 'Stop'
$Directory = (Resolve-Path $Directory).Path
$cli = [Reflection.Assembly]::LoadFile("$Directory\AgentDesktop.exe")
$worker = [Reflection.Assembly]::LoadFile("$Directory\DesktopWorker.exe")
$setup = [Reflection.Assembly]::LoadFile("$Directory\Integration.exe")
$static = [Reflection.BindingFlags]'Static,NonPublic'
$parse = $cli.GetType('Commands').GetMethod('Parse', $static)
function Parse-Command([string[]]$Arguments) {
    $values = [object[]]::new(2)
    $values[0] = $Arguments
    $parse.Invoke($null,$values)
}
function Expect-Failure([scriptblock]$Test) {
    try { $null = & $Test } catch { return }
    throw "Expected failure in $Test"
}
$parsed = Parse-Command @('text','--','--help','--pid','42','--session','7')
if ($parsed['text'] -cne '--help' -or $parsed['pid'] -ne 42 -or $parsed['session'] -ne 7) { throw 'Literal or guards lost' }
Expect-Failure { Parse-Command @('click','1','2','7','--session','7') }
Expect-Failure { Parse-Command @('key','A','--pid','0') }
Expect-Failure { Parse-Command @('find-color','ffffff','0','100','100','10') }
Expect-Failure { Parse-Command @('logoff','5') }
$parsed = Parse-Command @('run','C:\My Apps\tool.exe','file name','--pid','42','--session','7','--','--pid','123','--help','')
if ($parsed['program'] -cne 'C:\My Apps\tool.exe' -or $parsed['pid'] -ne 42 -or $parsed['session'] -ne 7 -or
    ($parsed['args'] -join '|') -cne 'file name|--pid|123|--help|') { throw 'Program arguments or guards lost' }
Expect-Failure { Parse-Command @('run') }
Expect-Failure { Parse-Command @('run',' ') }
Expect-Failure { Parse-Command @('run','app','--session') }
Expect-Failure { Parse-Command @('run','app','--pid','1','--pid','2') }
Expect-Failure { Parse-Command @('run','app',("bad" + [char]0)) }
Expect-Failure { Parse-Command @('key','A','B','C','D','E','F','G','H','I') }
$validate = $cli.GetType('Catalog').GetMethod('ValidRequest')
$parsed['args'] = @()
if (!$validate.Invoke($null,(,$parsed))) { throw 'Empty program argument list rejected' }
$parsed['args'] = @('valid',12)
if ($validate.Invoke($null,(,$parsed))) { throw 'Invalid program argument accepted' }
$parsed['args'] = @('valid')
$parsed['elevated'] = $true
if ($validate.Invoke($null,(,$parsed))) { throw 'Unexpected privilege option accepted' }
$quote = $worker.GetType('ChildProcess').GetMethod('Arguments', $static)
$values = [string[]]@('plain','','x y','a"b','C:\My Files\')
if ($quote.Invoke($null,(,$values)) -cne 'plain "" "x y" "a\"b" "C:\My Files\\"') { throw 'Bad Windows quoting' }
Write-Output 'PASS run arguments, guards, schema validation and Windows quoting'
$code = $worker.GetType('Input').GetMethod('KeyCode')
if ($code.Invoke($null,@('0')) -ne 48 -or $code.Invoke($null,@('Ctrl')) -ne 17) { throw 'Invalid key name parsing' }
if ($code.Invoke($null,@('ArrowDown')) -ne 40 -or $code.Invoke($null,@('Page_Down')) -ne 34 -or
    $code.Invoke($null,@('Control_L')) -ne 162 -or $code.Invoke($null,@('Alt_L')) -ne 164 -or
    $code.Invoke($null,@('Super')) -ne 91 -or
    $code.Invoke($null,@(',')) -ne 188 -or $code.Invoke($null,@('.')) -ne 190 -or $code.Invoke($null,@('/')) -ne 191) {
    throw 'Cross-tool key alias parsing failed'
}
Expect-Failure { $code.Invoke($null,@('A,B')) }
Expect-Failure { $code.Invoke($null,@('27')) }
Write-Output 'PASS guarded commands, literal text, invalid inputs and key names'

# New commands, flags, batch, computer-use compatibility, and MCP protocol offline checks.
$parsed = Parse-Command @('click','25','175','--button','middle','--count','2','--modifiers','Ctrl+Shift','--norm1000')
if ($parsed['button'] -cne 'middle' -or $parsed['count'] -ne 2 -or $parsed['coordSpace'] -cne 'norm1000') { throw 'Click options lost' }
$parsed = Parse-Command @('scroll','600','420','--direction','left','--amount','4')
if ($parsed['direction'] -cne 'left' -or $parsed['amount'] -ne 4) { throw 'Scroll direction options lost' }
$parsed = Parse-Command @('screenshot','crop.png','--region','10,20,300,200','--max-width','640','--norm1000')
if ($parsed['region'].Count -ne 4 -or $parsed['maxWidth'] -ne 640 -or $parsed['coordSpace'] -cne 'norm1000') { throw 'Screenshot options lost' }
$parsed = Parse-Command @('type','--','--help','--pid','42')
if ($parsed['op'] -cne 'text' -or $parsed['text'] -cne '--help' -or $parsed['pid'] -ne 42) { throw 'Type alias failed' }
$parsed = Parse-Command @('clipboard','--clear')
if ($parsed['op'] -cne 'clipboard' -or !$parsed['clear']) { throw 'Clipboard clear failed' }
$parsed = Parse-Command @('type-id','4-abc-1','hello','--clear')
if ($parsed['op'] -cne 'type-id' -or !$parsed['clear'] -or $parsed['text'] -cne 'hello') { throw 'type-id failed' }
$parsed = Parse-Command @('sleep','250')
if ($parsed['op'] -cne 'sleep' -or $parsed['duration'] -ne 250) { throw 'sleep failed' }
$parsed = Parse-Command @('sleep','--timeout','300')
if ($parsed['op'] -cne 'sleep' -or $parsed['timeout'] -ne 300) { throw 'sleep --timeout failed' }
$parsed = Parse-Command @('observe','--out','view.png','desktop')
if ($parsed['op'] -cne 'observe' -or !$parsed['desktop']) { throw 'observe --out desktop failed' }
$waitPixelCoord = [Collections.Generic.Dictionary[string,object]]::new()
$waitPixelCoord['op'] = 'wait-pixel'; $waitPixelCoord['coordinate'] = @(10, 20); $waitPixelCoord['rgb'] = '27D8A0'
if (!$validate.Invoke($null,(,$waitPixelCoord))) { throw 'wait-pixel coordinate rejected' }
$parsed = Parse-Command @('batch','[{"op":"move","x":10,"y":20},{"op":"sleep","duration":50}]','--screenshot','--max-width','800')
if ($parsed['op'] -cne 'batch' -or $parsed['actions'].Count -ne 2 -or !$parsed['screenshot'] -or $parsed['maxWidth'] -ne 800) { throw 'batch failed' }
$parsed = Parse-Command @('computer','left_click','--x','500','--y','500','--norm1000')
if ($parsed['op'] -cne 'computer' -or $parsed['action'] -cne 'left_click' -or $parsed['coordSpace'] -cne 'norm1000') { throw 'computer failed' }
Expect-Failure { Parse-Command @('batch','[{"op":"batch","actions":[{"op":"info"}]}]') }
Expect-Failure { Parse-Command @('batch','[{"op":"info","elevated":true}]') }
Expect-Failure { Parse-Command @('computer','left_click','--coord-space','bogus') }
Expect-Failure { Parse-Command @('scroll','10','20','--direction','diagonal') }

$mcp = $cli.GetType('McpServer').GetMethod('HandleMessage', $static)
$initReq = [Collections.Generic.Dictionary[string,object]]::new()
$initReq['jsonrpc'] = '2.0'; $initReq['id'] = 1; $initReq['method'] = 'initialize'
$initRes = $mcp.Invoke($null, @($initReq, 'norm1000'))
if ($initRes['id'] -ne 1 -or $initRes['result']['serverInfo']['name'] -cne 'agent-desktop') { throw 'MCP initialize failed' }
$listReq = [Collections.Generic.Dictionary[string,object]]::new()
$listReq['jsonrpc'] = '2.0'; $listReq['id'] = 2; $listReq['method'] = 'tools/list'
$listRes = $mcp.Invoke($null, @($listReq, $null))
if ($listRes['result']['tools'].Count -lt 15) { throw 'MCP tools/list incomplete' }
$notifReq = [Collections.Generic.Dictionary[string,object]]::new()
$notifReq['jsonrpc'] = '2.0'; $notifReq['method'] = 'notifications/initialized'
if ($null -ne $mcp.Invoke($null, @($notifReq, $null))) { throw 'MCP notification emitted reply' }

# Offline McpSetup tests in a temporary directory (never touches real user configs).
$mcpSetup = $cli.GetType('McpSetup').GetMethod('Configure', $static)
$mcpRoot = Join-Path $env:TEMP ('mcp-setup-' + [Guid]::NewGuid().ToString('N'))
try {
    $null = New-Item -ItemType Directory -Path $mcpRoot -Force
    $codexPath = Join-Path $mcpRoot 'codex\config.toml'
    $claudePath = Join-Path $mcpRoot 'claude\claude_desktop_config.json'
    $vscodePath = Join-Path $mcpRoot 'vscode\mcp.json'
    $null = New-Item -ItemType Directory -Path (Split-Path $codexPath) -Force
    $null = New-Item -ItemType Directory -Path (Split-Path $claudePath) -Force
    [IO.File]::WriteAllText($codexPath, "model = `"o3`"`n`n[mcp_servers.agent_desktop] # managed`ncommand = `"old.exe`"`n`n[mcp_servers.agent_desktop.env]`nFOO = `"bar`"`n`n[mcp_servers.other] # keep me`ncommand = `"other.exe`"`n")
    [IO.File]::WriteAllText($claudePath, '{"mcpServers":{"other":{"command":"other.exe"}},"theme":"dark"}')
    $overrides = [Collections.Generic.Dictionary[string,string]]::new()
    $overrides['codex'] = $codexPath
    $overrides['claude-desktop'] = $claudePath
    $overrides['vscode'] = $vscodePath
    $exePath = 'C:\Tools\AgentDesktop.exe'

    $res = $mcpSetup.Invoke($null, @('install', 'codex', 'norm1000', $null, $exePath, $overrides))
    $toml = [IO.File]::ReadAllText($codexPath)
    if ($toml -notmatch '\[mcp_servers\.other\] # keep me' -or $toml -notmatch '\[mcp_servers\.agent_desktop\]' -or
        $toml -match 'agent_desktop\.env' -or $toml -notmatch '--norm1000') {
        throw 'Codex TOML install failed'
    }
    $res = $mcpSetup.Invoke($null, @('install', 'claude-desktop', $null, $null, $exePath, $overrides))
    $res2 = $mcpSetup.Invoke($null, @('install', 'claude-desktop', $null, $null, $exePath, $overrides))
    if ($res2['clients'][0].changed) { throw 'Idempotent JSON install reported changed=true' }
    $claudeJson = [IO.File]::ReadAllText($claudePath) | ConvertFrom-Json
    if ($claudeJson.theme -cne 'dark' -or $claudeJson.mcpServers.other.command -cne 'other.exe' -or
        $claudeJson.mcpServers.'agent-desktop'.command -cne $exePath) {
        throw 'Claude Desktop JSON merge failed'
    }
    $res = $mcpSetup.Invoke($null, @('install', 'vscode', $null, $null, $exePath, $overrides))
    $vscodeJson = [IO.File]::ReadAllText($vscodePath) | ConvertFrom-Json
    if ($vscodeJson.servers.'agent-desktop'.type -cne 'stdio' -or $vscodeJson.servers.'agent-desktop'.command -cne $exePath) {
        throw 'VS Code JSON install failed'
    }
    $null = $mcpSetup.Invoke($null, @('uninstall', 'codex', $null, $null, $exePath, $overrides))
    $tomlAfter = [IO.File]::ReadAllText($codexPath)
    if ($tomlAfter -match 'agent_desktop' -or $tomlAfter -notmatch '\[mcp_servers\.other\] # keep me') { throw 'Codex TOML uninstall failed' }
    $null = $mcpSetup.Invoke($null, @('uninstall', 'claude-desktop', $null, $null, $exePath, $overrides))
    $claudeAfter = [IO.File]::ReadAllText($claudePath) | ConvertFrom-Json
    if ($null -ne $claudeAfter.mcpServers.'agent-desktop' -or $claudeAfter.mcpServers.other.command -cne 'other.exe') {
        throw 'Claude Desktop JSON uninstall failed'
    }
} finally {
    if (Test-Path -LiteralPath $mcpRoot) { Remove-Item -LiteralPath $mcpRoot -Recurse -Force }
}
Write-Output 'PASS new CLI flags, batch, computer-use compatibility, offline MCP and MCP setup checks'

$long = 'x'*65536
$reader = [IO.StringReader]::new(('z'*4095) + [char]13 + [char]10 + $long + [char]10 + $long + 'x' + [char]13 + 'last')
$lines = [Activator]::CreateInstance($cli.GetType('RequestLines'),@($reader))
if ($lines.Next().Result.Length -ne 4095) { throw 'CR at buffer boundary' }
if ($lines.Next().Result.Length -ne 65536 -or $lines.TooLong) { throw 'Valid length rejected' }
$null = $lines.Next().Result
if (!$lines.TooLong) { throw 'Oversized request accepted' }
if ($lines.Next().Result -cne 'last' -or $lines.TooLong -or $null -ne $lines.Next().Result) { throw 'Bad recovery after oversized request' }
Write-Output 'PASS CRLF boundaries, 65536 character limit, drain and EOF'

# The installer helper receives sandboxed paths and a fake PATH callback.
$root = Join-Path $env:TEMP ([Guid]::NewGuid().ToString('N'))
$payload = Join-Path $root 'payload'
$target = Join-Path $root 'target'
$method = $setup.GetType('Integration').GetMethod('InstallFiles', $static)
$files = @('DesktopManager.exe','DesktopWorker.exe','AgentDesktop.exe','LUCIDE-LICENSE.txt','Uninstall.exe',
    'skills\windows-agent-desktop\SKILL.md','skills\windows-agent-desktop\agents\openai.yaml')
try {
    foreach ($dir in $payload,$target) {
        $null = New-Item -ItemType Directory -Path "$dir\skills\windows-agent-desktop\agents" -Force
    }
    foreach ($file in $files) {
        if ($file -in $files[0..2]) { Copy-Item "$Directory\$file" "$payload\$file" }
        else { [IO.File]::WriteAllText("$payload\$file",'new') }
        if ($file -ne 'Uninstall.exe') { [IO.File]::WriteAllText("$target\$file","previous $file") }
    }
    function Assert-Rollback {
        foreach ($file in $files) {
            if ($file -eq 'Uninstall.exe') {
                if (Test-Path "$target\$file") { throw 'Unexpected new uninstaller' }
            } elseif ([IO.File]::ReadAllText("$target\$file") -cne "previous $file") { throw "Rollback missed $file" }
        }
        if (Get-ChildItem $target -Filter '.setup-*' -Force) { throw 'Staging directory remained' }
    }
    $fail = [Action]{ $script:called = $true; throw 'Simulated PATH failure' }
    $success = [Action]{}
    $script:called = $false
    Expect-Failure { $method.Invoke($null,@($payload.ToString(),$target.ToString(),$fail)) }
    if (!$script:called) { throw 'Did not reach PATH update' }
    Assert-Rollback
    $lock = [IO.File]::Open("$target\$($files[-1])",'Open','Read','None')
    try { Expect-Failure { $method.Invoke($null,@($payload.ToString(),$target.ToString(),$success)) } }
    finally { $lock.Dispose() }
    Assert-Rollback
    $method.Invoke($null,@($payload.ToString(),$target.ToString(),$success))
    foreach ($file in $files) {
        if ((Get-FileHash "$payload\$file").Hash -ne (Get-FileHash "$target\$file").Hash) { throw "Install missed $file" }
    }
    Write-Output 'PASS rollback after PATH failure, rollback with a locked file, subsequent install'
} finally {
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
