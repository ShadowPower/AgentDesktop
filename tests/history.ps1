# Render the packaged template off screen. Does not start or connect the manager.
param([string]$Directory = (Join-Path $PSScriptRoot '..\bin'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework
$assembly = [Reflection.Assembly]::LoadFile((Resolve-Path "$Directory\DesktopManager.exe").Path)
$stream = $assembly.GetManifestResourceStream('Manager.xaml')
try { $window = [Windows.Markup.XamlReader]::Load($stream) } finally { $stream.Dispose() }
$list = $window.FindName('History')
$list.FontFamily = [Windows.Media.FontFamily]::new($assembly.GetType('Language').GetProperty('Font').GetValue($null))
$sample = @('移动鼠标到 25, 175','查找控件 这是一个比较长的操作名称，用于验证文字可以自动换行显示','按下 Ctrl+Shift','ABCDEFGHIJKLMNOPQRSTUVWXYZ0123456789ABCDEFGHIJKLMNOPQRSTUVWXYZ','读取桌面信息')
foreach ($item in ($sample * 8)) {
    $null = $list.Items.Add([pscustomobject]@{Operation=$item; Time='17:40:25'; Details=$item; Color='#0B795F'; Mark='M1.5 6 L4.5 9 L10.5 3'})
}
$window.Content.Measure([Windows.Size]::new(1200,550))
$window.Content.Arrange([Windows.Rect]::new(0,0,1200,550))
$window.Content.UpdateLayout()
$heights = @(foreach ($i in 0..4) { $list.ItemContainerGenerator.ContainerFromIndex($i).ActualHeight })
if ($heights.Count -ne 5 -or $heights[0] -ne 24 -or $heights[2] -ne 24 -or $heights[4] -ne 24 -or
    $heights[1] -le $heights[0] -or $heights[3] -le $heights[0]) {throw "Unexpected row heights $heights"}
Write-Output "PASS short, long, shortcut, unbroken text, short. Heights $heights"
