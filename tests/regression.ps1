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
Expect-Failure { $code.Invoke($null,@('A,B')) }
Expect-Failure { $code.Invoke($null,@('27')) }
Write-Output 'PASS guarded commands, literal text, invalid inputs and key names'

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
