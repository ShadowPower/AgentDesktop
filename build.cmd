@echo off
setlocal
cd /d "%~dp0"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Requires 64-bit Windows with .NET Framework 4.8.
  exit /b 1
)
if not exist bin mkdir bin
"%CSC%" /nologo /r:System.Xml.Linq.dll /r:System.Xml.dll /out:bin\BuildResources.exe tools\BuildResources.cs
if errorlevel 1 exit /b 1
bin\BuildResources.exe
if errorlevel 1 exit /b 1
set "RESOURCES=/resource:bin\Strings.en.resources,Strings.en.resources /resource:bin\Strings.zh-Hans.resources,Strings.zh-Hans.resources /resource:bin\Strings.zh-Hant.resources,Strings.zh-Hant.resources"
set "COMMON=bin\Version.g.cs bin\Strings.g.cs src\Language.cs src\Session.cs src\Privileges.cs"
set "FLAGS=/nologo /platform:x64 /optimize+ /r:System.Core.dll /r:System.Xml.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll /r:Microsoft.CSharp.dll"
"%CSC%" %FLAGS% %RESOURCES% /lib:"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF" /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /target:exe /out:bin\AgentDesktop.exe %COMMON% src\Broker.cs src\ChildLauncher.cs src\RdpHost.cs src\Login.cs src\Commands.cs src\Help.cs src\Catalog.cs src\RequestLines.cs src\Wallpaper.cs src\McpServer.cs src\McpSetup.cs
if errorlevel 1 exit /b 1
"%CSC%" %FLAGS% %RESOURCES% /lib:"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF" /r:WindowsBase.dll /r:UIAutomationClient.dll /r:UIAutomationTypes.dll /target:winexe /out:bin\DesktopWorker.exe %COMMON% src\Worker.cs src\Pixels.cs src\ChildPointer.cs src\PointerShape.cs src\Input.cs src\ChildAutomation.cs src\ChildClipboard.cs src\FrameStream.cs src\Audio.cs src\ChildWindows.cs src\ChildProcess.cs
if errorlevel 1 exit /b 1
"%CSC%" %FLAGS% %RESOURCES% /lib:"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\WPF" /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:System.Xaml.dll /target:winexe /win32manifest:bin\Manager.manifest /win32icon:ui\icon.ico /resource:ui\Manager.xaml,Manager.xaml /out:bin\DesktopManager.exe %COMMON% src\DesktopClient.cs src\Catalog.cs src\RequestLines.cs src\ChildLauncher.cs src\StandardChannel.cs src\History.cs src\Manager.cs src\Login.cs src\Wallpaper.cs src\PreviewChannel.cs src\PreviewInput.cs src\PointerShape.cs
if errorlevel 1 exit /b 1
echo Built DesktopManager, AgentDesktop and DesktopWorker in bin
