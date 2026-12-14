@echo off
setlocal
cd /d "%~dp0.."
if not exist bin mkdir bin
"%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe" /nologo /platform:x64 /optimize+ /target:winexe /out:bin\Integration.exe bin\Version.g.cs installer\Integration.cs
exit /b %errorlevel%
