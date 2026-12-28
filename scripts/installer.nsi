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
!define APP_VER "1.0.4"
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
  StrCpy $R0 "x86"
  ${If} ${IsNativeARM64}
    StrCpy $R0 "arm64"
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
  ${ElseIf} ${IsNativeAMD64}
    StrCpy $R0 "x64"
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
  ${ElseIf} ${RunningX64}
    StrCpy $R0 "x64"
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
  ${Else}
    StrCpy $INSTDIR "$PROGRAMFILES\${APP_DIR}"
  ${EndIf}
FunctionEnd

Section "Install ${APP_NAME}" SecMain
  SectionIn RO

  ; Multi-layer true OS native architecture detection (never confuses 32-bit NSIS process with OS!)
  StrCpy $R0 "x86"
  ${GetNativeMachineArchitecture} $R9
  ReadEnvStr $R1 "PROCESSOR_ARCHITEW6432"
  SetRegView 64
  ReadRegStr $R2 HKLM "SYSTEM\CurrentControlSet\Control\Session Manager\Environment" "PROCESSOR_ARCHITECTURE"

  ${If} ${IsNativeARM64}
    StrCpy $R0 "arm64"
  ${ElseIf} ${IsNativeAMD64}
    StrCpy $R0 "x64"
  ${ElseIf} $R1 == "ARM64"
    StrCpy $R0 "arm64"
  ${ElseIf} $R1 == "AMD64"
    StrCpy $R0 "x64"
  ${ElseIf} $R2 == "ARM64"
    StrCpy $R0 "arm64"
  ${ElseIf} $R2 == "AMD64"
    StrCpy $R0 "x64"
  ${ElseIf} ${RunningX64}
    StrCpy $R0 "x64"
  ${EndIf}

  ; If upgrading from a pre-v1.0.4 install that mistakenly placed x86 binaries, remove stale core\ (keep data\ intact!)
  DetailPrint "Detected TRUE OS architecture: $R0 (nativeMachine=$R9, envWow64=$R1, regArch=$R2)"

  ; Stop running instance cleanly before updating binaries (user data\ is preserved!)
  nsExec::Exec 'taskkill /IM ${APP_EXE} /F'
  RMDir /r "$INSTDIR\core"

  SetOutPath "$INSTDIR"
  File "${ICON_FILE}"

  ; Install complete offline bundle matching TRUE OS architecture:
  ; Avalonia GUI + sing-box 1.14.11 + Xray 26.12.22 + OpenVPN 2.7.10 (+ OpenSSL 3.6.5 + legacy.dll + tapctl + ovpn-dco 2.8.15.0 + TAP-Windows6 9.27.0)
  ; + OpenConnect v9.12 (+ GnuTLS/wintun/vpnc-script-win.js)
  ${If} $R0 == "arm64"
    DetailPrint "Installing native ARM64 build + ARM64 engines & signed drivers..."
    File /r "${STAGE_ARM64}\*.*"
  ${ElseIf} $R0 == "x64"
    DetailPrint "Installing native x64 build + x64 engines & signed drivers..."
    File /r "${STAGE_X64}\*.*"
  ${Else}
    DetailPrint "Installing native x86 (32-bit) build + x86 engines & signed drivers..."
    File /r "${STAGE_X86}\*.*"
  ${EndIf}

  ; Prepare writable data\ directory ONLY (Program Files\IranVPN\ and core\ remain Admins-only!)
  CreateDirectory "$INSTDIR\data"
  nsExec::ExecToLog 'icacls "$INSTDIR\data" /grant *S-1-5-32-545:(OI)(CI)M /T /C /Q'

  ; Check bundled OpenVPN binary
  StrCpy $R4 "MISSING"
  IfFileExists "$INSTDIR\core\openvpn\bin\openvpn.exe" 0 +2
    StrCpy $R4 "OK ($INSTDIR\core\openvpn\bin\openvpn.exe)"

  ; Determine Windows 11 (>= 22000) vs Windows 10 for ovpn-dco driver
  ReadRegStr $R5 HKLM "SOFTWARE\Microsoft\Windows NT\CurrentVersion" "CurrentBuildNumber"
  StrCpy $R6 "Win10"
  ${If} $R5 >= 22000
    StrCpy $R6 "Win11"
  ${EndIf}

  ; Save arch evidence before reusing $R1/$R2
  Push $R1
  Push $R2

  ; Install official Microsoft-signed drivers directly via pnputil.exe (matching TRUE OS arch!)
  ${If} $R0 == "x64"
  ${OrIf} $R0 == "arm64"
    ${DisableX64FSRedirection}
  ${EndIf}

  StrCpy $R1 "skipped"
  StrCpy $R7 "skipped"
  StrCpy $R8 "skipped"
  StrCpy $R2 "no"

  ${If} ${FileExists} "$INSTDIR\core\openvpn\tap-windows6\OemVista.inf"
    DetailPrint "Adding signed TAP-Windows6 9.27.0 ($R0) driver via pnputil..."
    nsExec::ExecToLog '"$WINDIR\System32\pnputil.exe" /add-driver "$INSTDIR\core\openvpn\tap-windows6\OemVista.inf" /install'
    Pop $R1
    DetailPrint "TAP-Windows6 pnputil exit code: $R1"
  ${EndIf}

  ${If} ${FileExists} "$INSTDIR\core\openvpn\ovpn-dco\$R6\ovpn-dco.inf"
    DetailPrint "Adding signed ovpn-dco 2.8.15.0 ($R0/$R6) driver via pnputil..."
    nsExec::ExecToLog '"$WINDIR\System32\pnputil.exe" /add-driver "$INSTDIR\core\openvpn\ovpn-dco\$R6\ovpn-dco.inf" /install'
    Pop $R7
    DetailPrint "ovpn-dco pnputil exit code: $R7"
  ${EndIf}

  ; Create virtual TAP adapter via 3-tier chain (existing -> tapctl root\tap0901 -> tapctl tap0901 -> devcon install)
  IfFileExists "$INSTDIR\core\openvpn\bin\tapctl.exe" 0 try_devcon
  nsExec::ExecToStack '"$INSTDIR\core\openvpn\bin\tapctl.exe" list'
  Pop $0
  Pop $R3
  ${If} $0 == 0
  ${AndIf} $R3 != ""
    StrCpy $R2 "yes (existing)"
    DetailPrint "Existing OpenVPN adapter detected."
    Goto tap_done
  ${EndIf}

  DetailPrint "Creating TAP-Windows6 adapter (root\tap0901)..."
  nsExec::ExecToLog '"$INSTDIR\core\openvpn\bin\tapctl.exe" create --hwid root\tap0901 --name "IranVPN TAP"'
  Pop $0
  ${If} $0 == 0
    StrCpy $R2 "created (tapctl root\tap0901)"
    Goto tap_done
  ${EndIf}

  DetailPrint "Retrying tapctl create (tap0901)..."
  nsExec::ExecToLog '"$INSTDIR\core\openvpn\bin\tapctl.exe" create --hwid tap0901 --name "IranVPN TAP"'
  Pop $0
  ${If} $0 == 0
    StrCpy $R2 "created (tapctl tap0901)"
    Goto tap_done
  ${EndIf}

  try_devcon:
  IfFileExists "$INSTDIR\core\openvpn\tap-windows6\devcon.exe" 0 tap_done
  DetailPrint "Creating TAP-Windows6 adapter via official $R0 devcon.exe..."
  nsExec::ExecToLog '"$INSTDIR\core\openvpn\tap-windows6\devcon.exe" install "$INSTDIR\core\openvpn\tap-windows6\OemVista.inf" tap0901'
  Pop $R8
  DetailPrint "devcon exit code: $R8"
  ${If} $R8 == 0
    StrCpy $R2 "created (devcon)"
  ${EndIf}

  tap_done:
  ${If} $R0 == "x64"
  ${OrIf} $R0 == "arm64"
    ${EnableX64FSRedirection}
  ${EndIf}

  ; Restore saved arch strings for report
  Pop $3 ; regArch
  Pop $4 ; envWow64

  ; Write honest installation diagnostic report inside data\install-report.txt
  FileOpen $9 "$INSTDIR\data\install-report.txt" w
  FileWrite $9 "Iran VPN v${APP_VER} Install Report$\r$\n"
  FileWrite $9 "True OS Arch Selected: $R0 (nativeMachine=$R9, envWow64=$4, regArch=$3)$\r$\n"
  FileWrite $9 "Windows Build: $R5 ($R6)$\r$\n"
  FileWrite $9 "InstallDir: $INSTDIR$\r$\n"
  FileWrite $9 "Bundled OpenVPN exe: $R4$\r$\n"
  FileWrite $9 "TAP-Windows6 9.27.0 pnputil exit code: $R1$\r$\n"
  FileWrite $9 "ovpn-dco 2.8.15.0 pnputil exit code: $R7$\r$\n"
  FileWrite $9 "devcon fallback exit code: $R8$\r$\n"
  FileWrite $9 "TAP/DCO adapter status: $R2$\r$\n"
  FileClose $9

  ${If} $R2 == "no"
    MessageBox MB_OK|MB_ICONEXCLAMATION "Iran VPN installed all $R0 engine binaries (sing-box, Xray, OpenVPN, OpenConnect), but could not create a TAP-Windows6 adapter (pnputil TAP=$R1, DCO=$R7, devcon=$R8).$\r$\n$\r$\nSee: $INSTDIR\data\install-report.txt$\r$\nYou can retry anytime via Settings -> Repair Dependencies."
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
