; Iran VPN — Graphical Native Windows Installer (x64 + x86 + ARM64 unified)
; Built with NSIS 3.09 (MUI2). Zero CMD window, zero browser UI.
; Installs into C:\Program Files\IranVPN\, stores configs in C:\Program Files\IranVPN\data\

Unicode True
!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"

!define APP_NAME "Iran VPN"
!define APP_DIR "IranVPN"
!define APP_EXE "IranVPN.exe"
!define APP_VER "1.0.2"
!define APP_PUBLISHER "Amirali Jebelli"
!define APP_URL "https://github.com/amraliiu88/IranVPN"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\IranVPN"

Name "${APP_NAME} ${APP_VER}"
OutFile "${OUT_FILE}"
InstallDir "$PROGRAMFILES64\${APP_DIR}"
RequestExecutionLevel admin
SetCompressor /SOLID lzma
SetCompressorDictSize 32

!define MUI_ICON "${ICON_FILE}"
!define MUI_UNICON "${ICON_FILE}"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Launch ${APP_NAME}"

!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES

!insertmacro MUI_LANGUAGE "English"

Function .onInit
  StrCpy $1 0
  StrCpy $2 0
  ; Choose proper Program Files root (Program Files for 64-bit / ARM64, Program Files (x86) only on 32-bit OS)
  ${If} ${RunningX64}
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
  ${Else}
    ; Also check ARM64 Windows via IsWow64Process2
    System::Call 'kernel32::GetCurrentProcess() p.r0'
    System::Call 'kernel32::IsWow64Process2(p r0, *i 0 r1, *i 0 r2) i.r3'
    IntOp $2 $2 & 0xFFFF
    ${If} $3 != 0
    ${AndIf} $2 == 0xAA64
      SetRegView 64
      StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
    ${Else}
      StrCpy $INSTDIR "$PROGRAMFILES\${APP_DIR}"
    ${EndIf}
  ${EndIf}
FunctionEnd

Section "Install ${APP_NAME}" SecMain
  SectionIn RO

  ; Detect true native CPU architecture: ARM64 (0xAA64), x64 (0x8664), or x86
  StrCpy $R0 "x86"
  StrCpy $1 0
  StrCpy $2 0
  System::Call 'kernel32::GetCurrentProcess() p.r0'
  System::Call 'kernel32::IsWow64Process2(p r0, *i 0 r1, *i 0 r2) i.r3'
  IntOp $2 $2 & 0xFFFF
  ${If} $3 != 0
    ${If} $2 == 0xAA64
      StrCpy $R0 "arm64"
    ${ElseIf} $2 == 0x8664
      StrCpy $R0 "x64"
    ${EndIf}
  ${ElseIf} ${RunningX64}
    StrCpy $R0 "x64"
  ${EndIf}

  DetailPrint "Detected Windows architecture: $R0"

  ; Terminate any running instance quietly before updating
  nsExec::Exec 'taskkill /IM ${APP_EXE} /F'

  SetOutPath "$INSTDIR"
  File "${ICON_FILE}"

  ${If} $R0 == "arm64"
    DetailPrint "Installing native ARM64 build..."
    File /r "${STAGE_ARM64}\*.*"
  ${ElseIf} $R0 == "x64"
    DetailPrint "Installing native x64 build..."
    File /r "${STAGE_X64}\*.*"
  ${Else}
    DetailPrint "Installing native x86 (32-bit) build..."
    File /r "${STAGE_X86}\*.*"
  ${EndIf}

  ; Install official signed OpenVPN 2.7.10 engine + TAP-Windows6 driver silently if absent
  ; (No OpenVPN GUI shortcut, no background service, no tray clutter)
  IfFileExists "$PROGRAMFILES64\OpenVPN\bin\openvpn.exe" ovpn_done 0
  IfFileExists "$PROGRAMFILES\OpenVPN\bin\openvpn.exe" ovpn_done 0
  DetailPrint "Installing bundled official OpenVPN 2.7.10 runtime & TAP-Windows6 driver..."
  InitPluginsDir
  SetOutPath "$PLUGINSDIR"
  ${If} $R0 == "arm64"
    File "/oname=$PLUGINSDIR\openvpn-setup.msi" "${OVPN_MSI_ARM64}"
  ${ElseIf} $R0 == "x64"
    File "/oname=$PLUGINSDIR\openvpn-setup.msi" "${OVPN_MSI_X64}"
  ${Else}
    File "/oname=$PLUGINSDIR\openvpn-setup.msi" "${OVPN_MSI_X86}"
  ${EndIf}
  nsExec::ExecToLog 'msiexec /i "$PLUGINSDIR\openvpn-setup.msi" ADDLOCAL=OpenVPN,Drivers,Drivers.TAPWindows6 /qn /norestart'
  Pop $R1
  Delete "$PLUGINSDIR\openvpn-setup.msi"
  DetailPrint "OpenVPN runtime setup exited with code $R1 (0 or 3010 = OK)"
  ovpn_done:
  SetOutPath "$INSTDIR"

  ; Create self-contained configs/data folder inside Program Files\IranVPN\data\
  ; Grant BUILTIN\Users (locale-independent SID *S-1-5-32-545) Modify access
  CreateDirectory "$INSTDIR\data"
  nsExec::ExecToLog 'icacls "$INSTDIR\data" /grant *S-1-5-32-545:(OI)(CI)M /T /C /Q'

  ; Create Start Menu & Desktop shortcuts (pinnable to Taskbar & Start Menu)
  CreateDirectory "$SMPROGRAMS\${APP_NAME}"
  CreateShortCut "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\IranVPN.ico" 0
  CreateShortCut "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk" "$INSTDIR\Uninstall.exe" "" "$INSTDIR\IranVPN.ico" 0
  CreateShortCut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\IranVPN.ico" 0

  WriteUninstaller "$INSTDIR\Uninstall.exe"

  WriteRegStr HKLM "${UNINST_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayVersion" "${APP_VER}"
  WriteRegStr HKLM "${UNINST_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKLM "${UNINST_KEY}" "URLInfoAbout" "${APP_URL}"
  WriteRegStr HKLM "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\IranVPN.ico"
  WriteRegStr HKLM "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKLM "${UNINST_KEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKLM "${UNINST_KEY}" "NoRepair" 1
SectionEnd

Section "Uninstall"
  nsExec::Exec 'taskkill /IM ${APP_EXE} /F'
  Delete "$DESKTOP\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\${APP_NAME}.lnk"
  Delete "$SMPROGRAMS\${APP_NAME}\Uninstall ${APP_NAME}.lnk"
  RMDir "$SMPROGRAMS\${APP_NAME}"

  ; Remove application binaries (keep data\ intact only if user wants backup? Clean uninstall removes all except prompt-safe)
  RMDir /r "$INSTDIR\core"
  Delete "$INSTDIR\${APP_EXE}"
  Delete "$INSTDIR\*.dll"
  Delete "$INSTDIR\*.pdb"
  Delete "$INSTDIR\*.json"
  Delete "$INSTDIR\IranVPN.ico"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"

  DeleteRegKey HKLM "${UNINST_KEY}"
SectionEnd
