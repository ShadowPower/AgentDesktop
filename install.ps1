# Scripted installation uses the same per-user NSIS package as interactive setup.
$ErrorActionPreference = 'Stop'
$setup = Join-Path $PSScriptRoot 'dist\AgentDesktop-Setup-x64.exe'
$version = (Get-Content -LiteralPath (Join-Path $PSScriptRoot VERSION) -Raw).Trim()
if (!(Test-Path -LiteralPath $setup) -or (Get-Item -LiteralPath $setup).VersionInfo.ProductVersion -ne $version) {
    & (Join-Path $PSScriptRoot 'build-installer.cmd')
    if ($LASTEXITCODE -ne 0) { throw 'Installer build failed.' }
}
if (Test-Path -LiteralPath "$setup.sha256") {
    $expected = ((Get-Content -LiteralPath "$setup.sha256" -Raw) -split '\s+')[0]
    if ((Get-FileHash -LiteralPath $setup -Algorithm SHA256).Hash -ne $expected) { throw 'Installer checksum mismatch.' }
}
$result = Start-Process -FilePath $setup -ArgumentList '/S' -Wait -PassThru
if ($result.ExitCode -eq 4) { throw 'Quit Agent Desktop from the system tray, then retry.' }
if ($result.ExitCode -ne 0) { throw "Agent Desktop setup failed ($($result.ExitCode))." }
$target = Join-Path $env:LOCALAPPDATA 'Programs\AgentDesktop'
if (($env:Path -split ';') -notcontains $target) { $env:Path += ';' + $target }
Write-Output "Installed $target"
Write-Output 'Open Agent Desktop from your desktop. Run AgentDesktop in a new terminal to list commands.'
