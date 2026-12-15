# Each process must initialize the application's locale independently.
param(
    [string]$Directory = (Join-Path $PSScriptRoot '..\bin'),
    [string]$Culture
)
$ErrorActionPreference = 'Stop'
if (!$Culture) {
    foreach ($name in 'zh-CN','zh-SG','zh-TW','zh-HK','zh-MO','en-US','de-DE') {
        & "$PSHOME\powershell.exe" -NoProfile -ExecutionPolicy RemoteSigned -File $PSCommandPath -Directory $Directory -Culture $name
        if ($LASTEXITCODE) { throw "Failed language test $name" }
    }
    return
}
[Threading.Thread]::CurrentThread.CurrentUICulture = [Globalization.CultureInfo]::new($Culture)
$expected = switch ($Culture) {
    {$_ -in 'zh-CN','zh-SG'} { @('移动鼠标并悬停','移动鼠标到 25, 175','密码错误，请重新输入','在子桌面启动程序','启动 tool.exe') }
    {$_ -in 'zh-TW','zh-HK','zh-MO'} { @('移動滑鼠並停留','移動滑鼠到 25, 175','密碼錯誤，請重新輸入','在子桌面啟動程式','啟動 tool.exe') }
    default { @('Move and hover','Move mouse to 25, 175','Incorrect password. Please try again.','Start a program on the child desktop','Start tool.exe') }
}
$cli = [Reflection.Assembly]::LoadFile((Resolve-Path "$Directory\AgentDesktop.exe").Path)
$manager = [Reflection.Assembly]::LoadFile((Resolve-Path "$Directory\DesktopManager.exe").Path)
function Read-Help([string[]]$arguments) {
    $writer = [IO.StringWriter]::new()
    $parameters = [object[]]::new(2)
    $parameters[0] = $arguments
    $parameters[1] = $writer
    if (!$cli.GetType('Help').GetMethod('Show').Invoke($null,$parameters)) { throw 'Unhandled help request' }
    return $writer.ToString()
}
$index = Read-Help @()
$topics = [regex]::Matches($index,'(?m)^  ([a-z-]+)\s+')
if ($topics.Count -lt 52 -or $index -notmatch '(?m)^  run\s+' -or $index -notmatch '(?m)^  mcp\s+') { throw 'Missing help index' }
foreach ($match in $topics) {
    $topic = $match.Groups[1].Value
    $page = Read-Help @('help',$topic)
    if ($page -cne (Read-Help @($topic,'--help')) -or !$page.Contains("AgentDesktop $topic")) { throw "Invalid page $topic" }
    if ($topic -eq 'move' -and ($page -split '\r?\n')[0] -cne $expected[0]) { throw "Unexpected title $page" }
    if ($topic -eq 'run' -and ($page -split '\r?\n')[0] -cne $expected[3]) { throw "Unexpected title $page" }
}
$command = [Collections.Generic.Dictionary[string,object]]::new()
$command['op'] = 'move'
$command['x'] = 25
$command['y'] = 175
$summary = $manager.GetType('History').GetMethod('Format').Invoke($null, (,$command))
if ($summary -cne $expected[1]) { throw "Unexpected history $summary" }
$command.Clear()
$command['op'] = 'run'
$command['program'] = 'C:\Private Folder\tool.exe'
$command['args'] = @('private argument')
$summary = $manager.GetType('History').GetMethod('Format').Invoke($null, (,$command))
if ($summary -cne $expected[4]) { throw "Unexpected launch history $summary" }
$passwordError = $manager.GetType('Strings').GetProperty('IncorrectPassword').GetValue($null)
if ($passwordError -cne $expected[2]) { throw "Unexpected message $passwordError" }
Write-Output "PASS $Culture, $($topics.Count) help pages, localized history and password error"
