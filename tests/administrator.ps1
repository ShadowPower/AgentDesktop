# Run in an elevated Windows PowerShell terminal with Task Manager in the foreground
# on the connected Win10 child desktop. Only tab selection and pointer position change.
[CmdletBinding()]
param([string]$EvidenceDirectory)
$ErrorActionPreference = 'Stop'
$ad = Join-Path $env:LOCALAPPDATA 'Programs\AgentDesktop\AgentDesktop.exe'
$originalEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)

function Read-Desktop {
    $info = & $ad info | ConvertFrom-Json
    if (!$info.ok -or $info.process -ne 'Taskmgr' -or !$info.workerElevated -or
        $info.foregroundElevated -ne $true -or $info.inputRestricted) {
        throw "Expected elevated Task Manager and DesktopWorker. Received $($info | ConvertTo-Json -Compress)"
    }
    return $info
}

function Read-View([string]$step) {
    $current = Read-Desktop
    if ($current.session -ne $initial.session -or $current.pid -ne $initial.pid) { throw 'Target changed.' }
    if ($EvidenceDirectory) {
        $screen = Join-Path $EvidenceDirectory ($step + '.png')
        $view = & $ad observe $screen | ConvertFrom-Json
    } else {
        $view = & $ad tree | ConvertFrom-Json
    }
    if (!$view.ok -or $view.session -ne $initial.session) { throw 'Failed to observe Task Manager.' }
    return $view
}

try {
    $initial = Read-Desktop
    $initial | ConvertTo-Json -Compress
    $before = Read-View 'admin-before'
    $tabs = @($before.nodes | Where-Object { $_.role -eq 'TabItem' })
    $tabs | Format-Table name,x,y,id
    $performance = $tabs | Where-Object { $_.name -in '性能','效能','Performance' } | Select-Object -First 1
    if (!$performance.id) { throw 'Task Manager needs to be in the detailed view with the Performance tab visible.' }
    $result = & $ad move $performance.x $performance.y $initial.session | ConvertFrom-Json
    $moved = Read-Desktop
    if (!$result.ok -or $moved.mouseX -ne $performance.x -or $moved.mouseY -ne $performance.y) { throw 'Pointer mismatch.' }
    Write-Output "PASS mouse moved to $($moved.mouseX), $($moved.mouseY)"
    $clicked = & $ad click-id $performance.id | ConvertFrom-Json
    if (!$clicked.ok) { throw "Click failed $($clicked.error)" }
    Start-Sleep -Milliseconds 950
    $after = Read-View 'admin-performance'
    $metrics = @($after.nodes | Where-Object { $_.name -match 'CPU|处理器|處理器' })
    Write-Output "Click returned $($clicked.x), $($clicked.y), $($after.nodes.Count) nodes, $($metrics.Count) CPU items"
    $key = & $ad key Ctrl+Shift+Tab | ConvertFrom-Json
    if (!$key.ok) { throw "Key failed $($key.error)" }
    Start-Sleep -Milliseconds 750
    $back = Read-View 'admin-return'
    $tabContent = @($after.nodes | Where-Object role -ne 'TabItem' | Select-Object -ExpandProperty name)
    $returnContent = @($back.nodes | Where-Object role -ne 'TabItem' | Select-Object -ExpandProperty name)
    if (!$metrics.Count -or !(Compare-Object $tabContent $returnContent)) { throw 'Tab change not observed.' }
    Write-Output "PASS Performance tab and Ctrl+Shift+Tab, $($back.nodes.Count) nodes after returning"
} finally {
    if ($initial -and $initial.session -gt 0) {
        & $ad move $initial.mouseX $initial.mouseY $initial.session | Out-Null
    }
    [Console]::OutputEncoding = $originalEncoding
}
