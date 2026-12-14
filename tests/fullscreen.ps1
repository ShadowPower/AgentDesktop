# Run in the interactive parent with this folder's fullscreen.html open in Edge
# on the connected child. F11 and reload the test first. No real game needed.
[CmdletBinding()]
param([string]$EvidenceDirectory)
$ErrorActionPreference = 'Stop'
$ad = Join-Path $env:LOCALAPPDATA 'Programs\AgentDesktop\AgentDesktop.exe'
$originalEncoding = [Console]::OutputEncoding
[Console]::OutputEncoding = [Text.UTF8Encoding]::new($false)
function Send-Action {
    $result = & $ad @args --session $initial.session --pid $initial.pid | ConvertFrom-Json
    if ($LASTEXITCODE -ne 0 -or !$result.ok) { throw "Failed $args ($($result.code)) $($result.error)" }
    $result
}
function Confirm-Color([string]$rgb) {
    $result = Send-Action wait-pixel $target.x $target.y $rgb 3 2000
    "PASS $rgb, actual $($result.rgb), $($result.elapsedMs) ms"
}
try {
    $initial = & $ad info | ConvertFrom-Json
    $windows = & $ad windows | ConvertFrom-Json
    $window = $windows.windows | Where-Object { $_.active -and $_.pid -eq $initial.pid }
    if (!$initial.ok -or $initial.process -ne 'msedge' -or $window.title -notlike '*Agent Desktop Canvas Test*' -or
        $initial.workerElevated -or $initial.inputRestricted) { throw 'Expected canvas in foreground Edge and standard worker' }
    $target = Send-Action find-color 27D8A0 3
    $expectedX = [Math]::Round($initial.width * .71)
    $expectedY = [Math]::Round($initial.height * .46)
    if ($target.count -lt 3000 -or [Math]::Abs($target.x-$expectedX) -gt 2 -or [Math]::Abs($target.y-$expectedY) -gt 2) {
        throw "Check F11 and reload the page. Unexpected target $($target | ConvertTo-Json -Compress)"
    }
    $target | ConvertTo-Json -Compress
    $region = Send-Action find-color 27D8A0 3 ($target.x-40) ($target.y-40) 81 81
    if ($region.x -ne $target.x -or $region.y -ne $target.y) { throw 'Region changed coordinates' }
    $sample = Send-Action pixel $target.x $target.y
    $timeout = & $ad wait-pixel $target.x $target.y FFFFFF 0 100 --pid $initial.pid | ConvertFrom-Json
    if ($LASTEXITCODE -ne 2 -or $timeout.code -ne 'timeout' -or $timeout.rgb -ne $sample.rgb) { throw 'Unexpected wait result' }
    if ($EvidenceDirectory) {
        Add-Type -AssemblyName System.Drawing
        $image = Send-Action screenshot (Join-Path $EvidenceDirectory 'canvas-before.png')
        $bitmap = [Drawing.Bitmap]::FromFile($image.file)
        try {
            $rgb = $bitmap.GetPixel($target.x,$target.y).Name.Substring(2)
            if ($sample.rgb -ne $rgb -or $bitmap.Width -ne $initial.width -or $bitmap.Height -ne $initial.height) {
                throw 'Screenshot and screen pixel mismatch'
            }
            "PASS $($bitmap.Width)x$($bitmap.Height), PNG pixel $rgb, sample $($sample.rgb)"
        } finally { $bitmap.Dispose() }
    }
    Send-Action click $target.x $target.y
    Confirm-Color FF7361
    Send-Action move-by 35 24
    Confirm-Color F2B53F
    Send-Action scan Shift+W 350
    Confirm-Color 38A5FA
    Send-Action hold Space 250
    Confirm-Color 9686FF
    if ($EvidenceDirectory) { Send-Action screenshot (Join-Path $EvidenceDirectory 'canvas-after.png') }
    "PASS fullscreen input and visual feedback, standard worker, child $($initial.session)"
} finally { [Console]::OutputEncoding = $originalEncoding }
