# Run against a connected manager. The test application writes a report and exits.
[CmdletBinding()]
param([string]$Cli = 'AgentDesktop.exe')
$ErrorActionPreference = 'Stop'
$root = Join-Path $env:TEMP ('Agent Desktop 测试 ' + [Guid]::NewGuid().ToString('N'))
$probe = Join-Path $root 'Run Probe.exe'
$encoding = [Console]::OutputEncoding
$previousOutput = $OutputEncoding
function Assert-Launch($Reply, [string]$Report, [string[]]$Expected) {
    if (!$Reply.ok -or $Reply.session -ne $info.session -or $Reply.process -ne 'Run Probe' -or $Reply.pid -le 0) {
        throw "Invalid launch response $($Reply | ConvertTo-Json -Compress)"
    }
    for ($i = 0; $i -lt 100 -and !(Test-Path -LiteralPath $Report); $i++) { Start-Sleep -Milliseconds 100 }
    $actual = [IO.File]::ReadAllText($Report) | ConvertFrom-Json
    if ($actual.session -ne $info.session -or $actual.pid -ne $Reply.pid -or $actual.elevated -ne $elevated) {
        throw 'Wrong session, PID or elevation'
    }
    if ($actual.directory -ne $env:USERPROFILE -or $actual.args.Count -ne $Expected.Count) {
        throw 'Unexpected working directory or argument count'
    }
    for ($i = 0; $i -lt $Expected.Count; $i++) {
        if ($actual.args[$i] -cne $Expected[$i]) { throw "Argument $i changed" }
    }
}
try {
    $OutputEncoding = [Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
    $status = & $Cli status | ConvertFrom-Json
    $info = & $Cli info | ConvertFrom-Json
    $identity = [Security.Principal.WindowsIdentity]::GetCurrent()
    try { $elevated = [Security.Principal.WindowsPrincipal]::new($identity).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator) }
    finally { $identity.Dispose() }
    if (!$status.ok -or !$info.ok -or $info.session -ne $status.child -or $info.session -eq $status.session -or
        $info.workerElevated -ne $elevated) { throw 'Unexpected child desktop or worker permission level' }

    $null = New-Item -ItemType Directory -Path $root
    & "$env:SystemRoot\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /target:winexe /platform:x64 /r:System.Web.Extensions.dll "/out:$probe" "$PSScriptRoot\RunProbe.cs"
    if ($LASTEXITCODE) { throw 'Probe build failed' }
    $blocked = Join-Path $root 'blocked.json'
    $result = & $Cli run $probe $blocked --session $status.session | ConvertFrom-Json
    if ($LASTEXITCODE -ne 2 -or $result.code -ne 'stale_session') { throw 'Wrong session accepted' }
    $result = & $Cli run $probe $blocked --pid 2147483647 | ConvertFrom-Json
    if ($LASTEXITCODE -ne 2 -or $result.code -ne 'foreground_changed') { throw 'Wrong PID accepted' }
    $result = & $Cli run (Join-Path $root 'absent.exe') | ConvertFrom-Json
    if ($LASTEXITCODE -ne 2 -or $result.code -ne 'program_not_found') { throw 'Missing executable accepted' }

    $report = Join-Path $root 'cli.json'
    $values = @('中文 参数','--pid','123','--session','456','--help','a&b','https://example.org/')
    $arguments = @('run',$probe,$report,'--session',$info.session,'--') + $values
    $reply = & $Cli @arguments | ConvertFrom-Json
    Assert-Launch $reply $report $values

    $report = Join-Path $root 'attach.json'
    $values = @('','a"b','C:\My Files\','a\\"b','边界','--','--pid','0','%TEMP%')
    $request = @{ op = 'run'; program = $probe; session = $info.session; args = @($report) + $values }
    $responses = @($request | ConvertTo-Json -Compress | & $Cli attach | ForEach-Object { $_ | ConvertFrom-Json })
    if ($responses.Count -ne 2 -or !$responses[0].ready) { throw 'Expected ready and one reply' }
    Assert-Launch $responses[1] $report $values
    if (Test-Path -LiteralPath $blocked) { throw 'A guarded request launched the probe' }
    Write-Output "PASS run, attach, arguments, guards, PID, child $($info.session), elevated=$elevated"
} finally {
    [Console]::OutputEncoding = $encoding
    $OutputEncoding = $previousOutput
    # The report is written just before process exit. Allow Windows to release the image.
    for ($i = 0; $i -lt 50 -and (Test-Path -LiteralPath $probe); $i++) {
        Remove-Item -LiteralPath $probe -ErrorAction SilentlyContinue
        if (Test-Path -LiteralPath $probe) { Start-Sleep -Milliseconds 100 }
    }
    if (Test-Path -LiteralPath $root) { Remove-Item -LiteralPath $root -Recurse -Force }
}
