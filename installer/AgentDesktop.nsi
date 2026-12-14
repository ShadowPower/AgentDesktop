Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /SOLID lzma
!include "MUI2.nsh"
!include "LogicLib.nsh"
!include "x64.nsh"
!include "WinVer.nsh"
!include "WinMessages.nsh"

!include "WordFunc.nsh"
!include "LangFile.nsh"
!define /file VERSION "..\VERSION"
Var InstalledVersion
Var WelcomeText
!define UNINSTALL "Software\Microsoft\Windows\CurrentVersion\Uninstall\AgentDesktop"
!define TARGET "$LOCALAPPDATA\Programs\AgentDesktop"
Name "Agent Desktop"
OutFile "..\dist\AgentDesktop-Setup-x64.exe"
InstallDir "${TARGET}"
BrandingText "Agent Desktop  ${VERSION}"
VIProductVersion "${VERSION}.0"
VIAddVersionKey /LANG=1033 "ProductName" "Agent Desktop"
VIAddVersionKey /LANG=1033 "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "FileDescription" "Agent Desktop Setup"
VIAddVersionKey /LANG=1033 "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=1033 "LegalCopyright" "Agent Desktop"

!define MUI_ICON "..\ui\icon.ico"
!define MUI_UNICON "..\ui\icon.ico"
!define MUI_WELCOMEPAGE_TEXT "$WelcomeText"
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_INSTFILES
!define MUI_FINISHPAGE_TEXT "$(Ready)"
!define MUI_FINISHPAGE_RUN
!define MUI_FINISHPAGE_RUN_FUNCTION LaunchManager
!insertmacro MUI_PAGE_FINISH
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "English"
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "TradChinese"

!insertmacro LANGFILE_INCLUDE "languages\English.nsh"
!insertmacro LANGFILE_INCLUDE "languages\SimpChinese.nsh"
!insertmacro LANGFILE_INCLUDE "languages\TradChinese.nsh"

!macro InitSetup
  SetShellVarContext current
  SetRegView 64
  ; The integration helper always uses LocalApplicationData. Keep the shortcut
  ; and uninstall paths consistent even if setup is invoked with /D=.
  StrCpy $INSTDIR "${TARGET}"
  ; Map Windows Chinese UI language variants explicitly, including HK and Macau.
  System::Call 'kernel32::GetUserDefaultUILanguage() i.r0'
  IntOp $0 $0 & 0xffff
  ${If} $0 == 1028
  ${OrIf} $0 == 3076
  ${OrIf} $0 == 5124
  ${OrIf} $0 == 31748
    StrCpy $LANGUAGE ${LANG_TRADCHINESE}
  ${ElseIf} $0 == 2052
  ${OrIf} $0 == 4100
  ${OrIf} $0 == 4
    StrCpy $LANGUAGE ${LANG_SIMPCHINESE}
  ${Else}
    StrCpy $LANGUAGE ${LANG_ENGLISH}
  ${EndIf}
  ; Block a second install or uninstall in this session.
  System::Call 'kernel32::CreateMutexW(p 0, i 0, w "Local\AgentDesktop.Setup") p.r0 ?e'
  Pop $1
  ${If} $0 == 0
  ${OrIf} $1 == 183
    MessageBox MB_ICONEXCLAMATION|MB_OK "$(Concurrent)" /SD IDOK
    SetErrorLevel 6
    Abort
  ${EndIf}
!macroend

Function LaunchManager
  ExecShell "open" "$INSTDIR\DesktopManager.exe"
FunctionEnd

Function .onInit
  !insertmacro InitSetup
  ReadRegDWORD $0 HKLM "SOFTWARE\Microsoft\NET Framework Setup\NDP\v4\Full" "Release"
  ${IfNot} ${RunningX64}
  ${OrIfNot} ${AtLeastWin10}
  ${OrIf} $0 < 528040
    MessageBox MB_ICONSTOP|MB_OK "$(Requirements)" /SD IDOK
    SetErrorLevel 3
    Abort
  ${EndIf}
  StrCpy $WelcomeText "$(About)"
  ReadRegStr $InstalledVersion HKCU "${UNINSTALL}" "DisplayVersion"
  ${If} $InstalledVersion != ""
    ${VersionCompare} "$InstalledVersion" "${VERSION}" $0
    ${If} $0 == 1
      MessageBox MB_ICONSTOP|MB_OK "$(NewerVersion)" /SD IDOK
      SetErrorLevel 5
      Abort
    ${ElseIf} $0 == 0
      StrCpy $WelcomeText "$(Repair)$\r$\n$\r$\n$(KeepSession)"
    ${Else}
      StrCpy $WelcomeText "$(Upgrade)$\r$\n$\r$\n$(KeepSession)"
    ${EndIf}
  ${EndIf}
FunctionEnd

Function un.onInit
  !insertmacro InitSetup
FunctionEnd

!macro Fail
  MessageBox MB_ICONSTOP|MB_OK "$(Failed)" /SD IDOK
  SetErrorLevel 1
  Abort
!macroend

!macro CheckFiles
  InitPluginsDir
  File /oname=$PLUGINSDIR\Integration.exe "..\bin\Integration.exe"
  check:
  ClearErrors
  ExecWait '"$PLUGINSDIR\Integration.exe" check' $0
  ${If} ${Errors}
    !insertmacro Fail
  ${ElseIf} $0 != 0
    MessageBox MB_RETRYCANCEL|MB_ICONEXCLAMATION "$(InUse)" /SD IDCANCEL IDRETRY check
    SetErrorLevel 4
    Abort
  ${EndIf}
!macroend

!macro Integrate mode
  ClearErrors
  ExecWait '"$PLUGINSDIR\Integration.exe" ${mode}' $0
  ${If} ${Errors}
    !insertmacro Fail
  ${ElseIf} $0 == 2
    MessageBox MB_OK|MB_ICONEXCLAMATION "$(SkillError)" /SD IDOK
  ${ElseIf} $0 != 0
    !insertmacro Fail
  ${EndIf}
  SendMessage ${HWND_BROADCAST} ${WM_SETTINGCHANGE} 0 "STR:Environment" /TIMEOUT=2000
!macroend

Section "Agent Desktop"
  !insertmacro CheckFiles
  SetOutPath "$PLUGINSDIR\payload"
  File "..\bin\DesktopManager.exe"
  File "..\bin\DesktopWorker.exe"
  File "..\bin\AgentDesktop.exe"
  File "..\ui\LUCIDE-LICENSE.txt"
  SetOutPath "$PLUGINSDIR\payload\skills\windows-agent-desktop"
  File "..\skills\windows-agent-desktop\SKILL.md"
  SetOutPath "$PLUGINSDIR\payload\skills\windows-agent-desktop\agents"
  File "..\skills\windows-agent-desktop\agents\openai.yaml"
  SetOutPath "$PLUGINSDIR\payload"
  WriteUninstaller "$PLUGINSDIR\payload\Uninstall.exe"
  ${If} ${Errors}
    !insertmacro Fail
  ${EndIf}
  !insertmacro Integrate install
  ClearErrors
  SetOutPath "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayName" "Agent Desktop"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINSTALL}" "DisplayIcon" "$INSTDIR\DesktopManager.exe,0"
  WriteRegStr HKCU "${UNINSTALL}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINSTALL}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegStr HKCU "${UNINSTALL}" "QuietUninstallString" '"$INSTDIR\Uninstall.exe" /S'
  WriteRegDWORD HKCU "${UNINSTALL}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINSTALL}" "NoRepair" 1
  CreateShortcut "$DESKTOP\Agent Desktop.lnk" "$INSTDIR\DesktopManager.exe"
  CreateShortcut "$SMPROGRAMS\Agent Desktop.lnk" "$INSTDIR\DesktopManager.exe"
  ${If} ${Errors}
    !insertmacro Fail
  ${EndIf}
SectionEnd

Section "Uninstall"
  !insertmacro CheckFiles
  !insertmacro Integrate remove
  Delete "$DESKTOP\Agent Desktop.lnk"
  Delete "$SMPROGRAMS\Agent Desktop.lnk"
  Delete "$INSTDIR\DesktopManager.exe"
  Delete "$INSTDIR\DesktopWorker.exe"
  Delete "$INSTDIR\AgentDesktop.exe"
  Delete "$INSTDIR\LUCIDE-LICENSE.txt"
  Delete "$INSTDIR\skills\windows-agent-desktop\agents\openai.yaml"
  Delete "$INSTDIR\skills\windows-agent-desktop\SKILL.md"
  RMDir "$INSTDIR\skills\windows-agent-desktop\agents"
  RMDir "$INSTDIR\skills\windows-agent-desktop"
  RMDir "$INSTDIR\skills"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
  DeleteRegKey HKCU "${UNINSTALL}"
  DeleteRegKey /ifempty HKCU "Software\AgentDesktop"
SectionEnd
