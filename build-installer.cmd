@echo off
setlocal
cd /d "%~dp0"
call build.cmd
if errorlevel 1 exit /b 1
call installer\build-support.cmd
if errorlevel 1 exit /b 1
if not exist dist mkdir dist
set "NSIS=makensis.exe"
if exist "%ProgramFiles%\NSIS\makensis.exe" set "NSIS=%ProgramFiles%\NSIS\makensis.exe"
if exist "%ProgramFiles(x86)%\NSIS\makensis.exe" set "NSIS=%ProgramFiles(x86)%\NSIS\makensis.exe"
"%NSIS%" /INPUTCHARSET UTF8 installer\AgentDesktop.nsi
if errorlevel 1 exit /b 1
powershell.exe -NoProfile -NonInteractive -Command "$ErrorActionPreference='Stop'; $file=Get-Item -LiteralPath 'dist\AgentDesktop-Setup-x64.exe'; $hash=(Get-FileHash -Algorithm SHA256 $file.FullName).Hash.ToLowerInvariant(); Set-Content -LiteralPath ($file.FullName+'.sha256') -Value ($hash+'  '+$file.Name) -Encoding Ascii"
exit /b %errorlevel%
