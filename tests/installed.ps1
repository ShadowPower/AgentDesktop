# Run in a freshly opened PowerShell, outside the installation folder.
[CmdletBinding()]
param([switch]$Connected)
$ErrorActionPreference = 'Stop'
$dir = Join-Path $env:LOCALAPPDATA 'Programs\AgentDesktop'
$exe = (Get-Command AgentDesktop -CommandType Application).Source
if ($exe -ne (Join-Path $dir 'AgentDesktop.exe')) { throw "Unexpected CLI path $exe" }
$shell = New-Object -ComObject WScript.Shell
foreach ($folder in 'DesktopDirectory','Programs') {
    $link = Join-Path ([Environment]::GetFolderPath($folder)) 'Agent Desktop.lnk'
    if (!(Test-Path -LiteralPath $link) -or $shell.CreateShortcut($link).TargetPath -ne (Join-Path $dir 'DesktopManager.exe')) {
        throw "Invalid shortcut $link"
    }
}
if (!(Test-Path -LiteralPath "$dir\skills\windows-agent-desktop\SKILL.md")) { throw 'Missing skill' }
$encoding = [Console]::OutputEncoding
try {
    [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $index = AgentDesktop
    if ($LASTEXITCODE -ne 0 -or !($index -match 'AgentDesktop <command> --help')) { throw 'Empty command index' }
    $commands = @(foreach ($line in $index) { if ($line -match '^  ([a-z-]+)\s+') { $Matches[1] } })
    if ($commands.Count -lt 52 -or 'run' -notin $commands -or 'mcp' -notin $commands -or 'batch' -notin $commands -or 'computer' -notin $commands) { throw "Incomplete index ($($commands.Count))" }
    foreach ($command in $commands) {
        $page = AgentDesktop $command --help
        if ($LASTEXITCODE -ne 0 -or !($page -match "^  AgentDesktop $command( |$)")) { throw "Missing help for $command" }
    }
    $schema = AgentDesktop schema | ConvertFrom-Json
    if (!$schema.ok -or $schema.commands.Count -ne $commands.Count) { throw 'Incomplete schema' }
    foreach ($entry in $schema.commands) {
        if ($entry.name -notin $commands -or !$entry.examples.Count -or !$entry.details.Count -or !$entry.returns.Count) {
            throw "Invalid schema entry $($entry.name)"
        }
        if ($null -ne $entry.requests -and $entry.requests.Count -ne $entry.examples.Count) { throw 'Example mismatch' }
    }
    $session = AgentDesktop status | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or $session.session -lt 1) { throw 'No parent session' }
    Write-Output "PASS shortcuts, bundled skill, $exe, $($commands.Count) help pages, parent session $($session.session)"
    if ($Connected) {
        $info = AgentDesktop info | ConvertFrom-Json
        if (!$info.ok -or $info.session -ne $session.child -or $info.session -eq $session.session) { throw 'Unexpected desktop' }
        $guard = AgentDesktop info --session $session.session | ConvertFrom-Json
        if ($LASTEXITCODE -ne 2 -or $guard.code -ne 'stale_session') { throw 'Session guard failed' }
        $guard = AgentDesktop info --pid 2147483647 | ConvertFrom-Json
        if ($LASTEXITCODE -ne 2 -or $guard.code -ne 'foreground_changed') { throw 'PID guard failed' }
        $invalid = AgentDesktop pixel $info.width 0 | ConvertFrom-Json
        if ($LASTEXITCODE -ne 2 -or $invalid.ok) { throw 'Pixel outside screen accepted' }
        $stream = @('{"op":"info"}','{"op":"info","pdi":1}','{"op":"logoff"}',('x'*65537),'{"op":"pixel","x":0,"y":0}') |
            AgentDesktop attach | ForEach-Object { $_ | ConvertFrom-Json }
        if ($LASTEXITCODE -or $stream.Count -ne 6 -or !$stream[0].ready -or !$stream[1].ok -or
            $stream[2].code -ne 'invalid_request' -or $stream[3].ok -or
            $stream[4].code -ne 'request_too_large' -or $stream[5].rgb -notmatch '^[0-9A-F]{6}$') {
            throw 'Stream validation or recovery failed'
        }
        Write-Output 'PASS schema, session and PID guards, coordinate bounds, JSON Lines validation and recovery'
        & "$PSScriptRoot\run.ps1" -Cli $exe
        Add-Type -AssemblyName System.Drawing
        $file = Join-Path $env:TEMP ([Guid]::NewGuid().ToString('N') + '.png')
        try {
            $view = AgentDesktop observe $file desktop | ConvertFrom-Json
            if (!$view.ok -or $view.session -ne $info.session) { throw 'Observation failed' }
            $image = [Drawing.Image]::FromFile($file)
            try {
                if ($image.Width -ne $info.width -or $image.Height -ne $info.height) { throw 'Scaled PNG' }
                foreach ($node in $view.nodes) {
                    if (!$node.id) { continue }
                    if ($node.x -lt 0 -or $node.x -ge $image.Width -or $node.y -lt 0 -or $node.y -ge $image.Height) {
                        throw 'Out-of-bounds target'
                    }
                }
                Write-Output "PASS child $($info.session), native PNG $($image.Width)x$($image.Height), $($view.nodes.Count) UIA nodes"
            } finally { $image.Dispose() }
        } finally { if (Test-Path -LiteralPath $file) { Remove-Item -LiteralPath $file } }
    }
} finally { [Console]::OutputEncoding = $encoding }
