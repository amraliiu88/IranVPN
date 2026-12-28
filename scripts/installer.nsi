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
!define APP_VER "1.0.3"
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
  ${If} ${RunningX64}
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
  ${Else}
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

  ; Stop running instance cleanly before updating binaries (user data\ is preserved!)
  nsExec::Exec 'taskkill /IM ${APP_EXE} /F'

  SetOutPath "$INSTDIR"
  File "${ICON_FILE}"

  ; Install complete offline bundle: Avalonia GUI + sing-box 1.14.11 + Xray 26.12.22
  ; + OpenVPN 2.7.10 (exe + OpenSSL DLLs + legacy.dll + tapctl + ovpn-dco)
  ; + OpenConnect v9.12 (+ GnuTLS/wintun/vpnc-script-win.js)
  ; + official signed OpenVPN MSI in core\installers\ for offline driver install & repair
  ${If} $R0 == "arm64"
    DetailPrint "Installing native ARM64 build + all offline engines..."
    File /r "${STAGE_ARM64}\*.*"
  ${ElseIf} $R0 == "x64"
    DetailPrint "Installing native x64 build + all offline engines..."
    File /r "${STAGE_X64}\*.*"
  ${Else}
    DetailPrint "Installing native x86 (32-bit) build + all offline engines..."
    File /r "${STAGE_X86}\*.*"
  ${EndIf}

  ; Prepare writable data\ directory ONLY (Program Files\IranVPN\ and core\ remain Admins-only!)
  CreateDirectory "$INSTDIR\data"
  nsExec::ExecToLog 'icacls "$INSTDIR\data" /grant *S-1-5-32-545:(OI)(CI)M /T /C /Q'

  ; Check bundled OpenVPN binary
  StrCpy $R4 "MISSING"
  IfFileExists "$INSTDIR\core\openvpn\bin\openvpn.exe" 0 +2
    StrCpy $R4 "OK ($INSTDIR\core\openvpn\bin\openvpn.exe)"

  ; Install official signed OpenVPN 2.7.10 kernel drivers (TAP-Windows6 / ovpn-dco) offline
  ; Disable WOW64 FS redirection so native 64-bit msiexec.exe runs on x64 & ARM64 Windows!
  StrCpy $R1 "skipped"
  StrCpy $R2 "no"
  StrCpy $R3 "none"
  IfFileExists "$INSTDIR\core\installers\openvpn-setup.msi" 0 ovpn_msi_missing

  ${If} $R0 == "x64"
  ${OrIf} $R0 == "arm64"
    ${DisableX64FSRedirection}
  ${EndIf}

  DetailPrint "Installing signed OpenVPN 2.7.10 drivers via native msiexec (logged)..."
  nsExec::ExecToLog '"$WINDIR\System32\msiexec.exe" /i "$INSTDIR\core\installers\openvpn-setup.msi" /qn /norestart AUTOSTART=no ADDLOCAL=OpenVPN,Drivers,Drivers.TAPWindows6 /l*v "$INSTDIR\data\openvpn-msi.log"'
  Pop $R1
  DetailPrint "OpenVPN MSI attempt 1 exit code: $R1"

  ; OpenVPN 2.7 silent fallback: retry without explicit ADDLOCAL if exit code is not 0 or 3010
  ${If} $R1 != 0
  ${AndIf} $R1 != 3010
    DetailPrint "Retrying official OpenVPN 2.7.10 MSI without ADDLOCAL..."
    nsExec::ExecToLog '"$WINDIR\System32\msiexec.exe" /i "$INSTDIR\core\installers\openvpn-setup.msi" /qn /norestart AUTOSTART=no /l*v "$INSTDIR\data\openvpn-msi-retry.log"'
    Pop $R1
    DetailPrint "OpenVPN MSI attempt 2 exit code: $R1"
  ${EndIf}

  ${If} $R0 == "x64"
  ${OrIf} $R0 == "arm64"
    ${EnableX64FSRedirection}
  ${EndIf}

  ovpn_msi_missing:

  ; Verify virtual adapter via bundled tapctl.exe and create one if missing
  IfFileExists "$INSTDIR\core\openvpn\bin\tapctl.exe" 0 tap_done
  nsExec::ExecToStack '"$INSTDIR\core\openvpn\bin\tapctl.exe" list'
  Pop $0
  Pop $R3
  ${If} $0 == 0
  ${AndIf} $R3 != ""
    StrCpy $R2 "yes"
    DetailPrint "OpenVPN adapter(s) detected."
  ${Else}
    DetailPrint "No OpenVPN adapter detected; creating TAP-Windows6 adapter..."
    nsExec::ExecToLog '"$INSTDIR\core\openvpn\bin\tapctl.exe" create --hwid tap0901 --name "IranVPN TAP"'
    Pop $0
    ${If} $0 == 0
      StrCpy $R2 "created"
      DetailPrint "Created TAP-Windows6 adapter 'IranVPN TAP'."
    ${Else}
      DetailPrint "tapctl create exited with code $0"
    ${EndIf}
  ${EndIf}
  tap_done:

  ; Write honest installation diagnostic report inside data\install-report.txt
  FileOpen $9 "$INSTDIR\data\install-report.txt" w
  FileWrite $9 "Iran VPN v${APP_VER} Install Report$\r$\n"
  FileWrite $9 "Arch: $R0$\r$\n"
  FileWrite $9 "InstallDir: $INSTDIR$\r$\n"
  FileWrite $9 "Bundled OpenVPN exe: $R4$\r$\n"
  FileWrite $9 "OpenVPN MSI exit code: $R1 (0 or 3010 = OK)$\r$\n"
  FileWrite $9 "TAP/DCO adapter status: $R2$\r$\n"
  FileWrite $9 "MSI log: $INSTDIR\data\openvpn-msi.log$\r$\n"
  FileClose $9

  ; Never silently hide a failed OpenVPN driver install when no adapter exists
  ${If} $R2 == "no"
    MessageBox MB_OK|MB_ICONEXCLAMATION "Iran VPN installed all engine binaries (sing-box, Xray, OpenVPN, OpenConnect), but the signed OpenVPN TAP/DCO driver did not report an active adapter (MSI code: $R1).$\r$\n$\r$\nSee: $INSTDIR\data\openvpn-msi.log$\r$\nYou can retry anytime via Settings -> Repair Dependencies."
  ${EndIf}

  ; Start Menu & Desktop shortcuts (pinnable to Taskbar & Start Menu)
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

  ; Remove app binaries & bundled engines (preserves user data\ configs!)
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
