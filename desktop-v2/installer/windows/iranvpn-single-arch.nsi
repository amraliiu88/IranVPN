; Iran VPN v2.0.0 — Pure Single-Architecture Graphical Windows Installer
; Zero CMD window, zero browser UI, ZERO msiexec 1603!
; Built separately for x64, arm64, and x86 so a 32-bit binary can NEVER be placed on 64-bit Windows.

Unicode True
!include "MUI2.nsh"
!include "x64.nsh"
!include "LogicLib.nsh"

!define APP_NAME "Iran VPN"
!define APP_DIR "IranVPN"
!define APP_EXE "IranVPN.exe"
!define APP_VER "2.0.0"
!define APP_PUBLISHER "Amirali Jebelli"
!define APP_URL "https://github.com/amraliiu88/IranVPN"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\IranVPN"

Name "${APP_NAME} ${APP_VER} (${ARCH_LABEL})"
OutFile "${OUT_FILE}"
!if "${TARGET_ARCH}" == "x86"
  InstallDir "$PROGRAMFILES\${APP_DIR}"
!else
  InstallDir "$PROGRAMFILES64\${APP_DIR}"
!endif
RequestExecutionLevel admin
SetCompressor /SOLID lzma
SetCompressorDictSize 32

!define MUI_ICON "${ICON_FILE}"
!define MUI_UNICON "${ICON_FILE}"
!define MUI_ABORTWARNING
!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Launch ${APP_NAME} ${APP_VER}"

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
  ${ElseIf} ${IsNativeAMD64}
    StrCpy $R0 "x64"
  ${ElseIf} ${RunningX64}
    StrCpy $R0 "x64"
  ${EndIf}

  ; Strictly block architecture mismatches BEFORE modifying the system!
  !if "${TARGET_ARCH}" == "x64"
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
    ${If} $R0 == "x86"
      MessageBox MB_OK|MB_ICONSTOP "This is the 64-bit (x64) installer of Iran VPN, but this PC runs 32-bit Windows (x86). Please download IranVPN-Windows-x86-Setup.exe instead."
      Abort
    ${EndIf}
  !else if "${TARGET_ARCH}" == "arm64"
    SetRegView 64
    StrCpy $INSTDIR "$PROGRAMFILES64\${APP_DIR}"
    ${If} $R0 != "arm64"
      MessageBox MB_OK|MB_ICONSTOP "This is the Windows ARM64 installer of Iran VPN, but this PC reports architecture '$R0'. Please download IranVPN-Windows-x64-Setup.exe or IranVPN-Windows-x86-Setup.exe instead."
      Abort
    ${EndIf}
  !else
    ${If} $R0 != "x86"
      MessageBox MB_OK|MB_ICONSTOP "This is the 32-bit (x86) installer of Iran VPN, but this PC runs 64-bit Windows ($R0). Installing 32-bit VPN drivers on 64-bit Windows is blocked to prevent error 1603. Please download IranVPN-Windows-$R0-Setup.exe instead."
      Abort
    ${EndIf}
    StrCpy $INSTDIR "$PROGRAMFILES\${APP_DIR}"
  !endif
FunctionEnd

Section "Install ${APP_NAME}" SecMain
  SectionIn RO

  ; Cleanly stop running instance before updating binaries (user data\ is preserved 100%!)
  DetailPrint "Installing Iran VPN v${APP_VER} pure ${TARGET_ARCH} build..."
  nsExec::Exec 'taskkill /IM ${APP_EXE} /F'
  nsExec::Exec 'taskkill /IM sing-box.exe /F'
  nsExec::Exec 'taskkill /IM xray.exe /F'
  RMDir /r "$INSTDIR\core"

  SetOutPath "$INSTDIR"
  File "${ICON_FILE}"
  File /r "${STAGE_DIR}\*.*"

  ; Grant standard-user Modify ACL ONLY on data\ (keep binaries & core\ Admins-only!)
  CreateDirectory "$INSTDIR\data"
  nsExec::ExecToLog 'icacls "$INSTDIR\data" /grant *S-1-5-32-545:(OI)(CI)M /T /C /Q'

  ; Determine Windows 11 (>= 22000) vs Windows 10 for optional ovpn-dco driver
  ReadRegStr $R5 HKLM "SOFTWARE\Microsoft\Windows NT\CurrentVersion" "CurrentBuildNumber"
  StrCpy $R6 "Win10"
  ${If} $R5 >= 22000
    StrCpy $R6 "Win11"
  ${EndIf}

  ; Disable WOW64 FS redirection on 64-bit Windows so pnputil runs from real System32!
  !if "${TARGET_ARCH}" != "x86"
    ${DisableX64FSRedirection}
  !endif

  StrCpy $R1 "skipped"
  StrCpy $R7 "skipped"
  StrCpy $R8 "skipped"
  StrCpy $R2 "not_created"

  ${If} ${FileExists} "$INSTDIR\core\openvpn\tap-windows6\OemVista.inf"
    DetailPrint "Installing optional Microsoft-signed TAP-Windows6 9.27.0 (${TARGET_ARCH}) via pnputil..."
    nsExec::ExecToLog '"$WINDIR\System32\pnputil.exe" /add-driver "$INSTDIR\core\openvpn\tap-windows6\OemVista.inf" /install'
    Pop $R1
    DetailPrint "TAP-Windows6 pnputil exit code: $R1"
  ${EndIf}

  ${If} ${FileExists} "$INSTDIR\core\openvpn\ovpn-dco\$R6\ovpn-dco.inf"
    DetailPrint "Installing optional Microsoft-signed ovpn-dco 2.8.15.0 (${TARGET_ARCH}/$R6) via pnputil..."
    nsExec::ExecToLog '"$WINDIR\System32\pnputil.exe" /add-driver "$INSTDIR\core\openvpn\ovpn-dco\$R6\ovpn-dco.inf" /install'
    Pop $R7
    DetailPrint "ovpn-dco pnputil exit code: $R7"
  ${EndIf}

  IfFileExists "$INSTDIR\core\openvpn\bin\tapctl.exe" 0 try_devcon
  nsExec::ExecToStack '"$INSTDIR\core\openvpn\bin\tapctl.exe" list'
  Pop $0
  Pop $R3
  ${If} $0 == 0
  ${AndIf} $R3 != ""
    StrCpy $R2 "existing_ok"
    Goto tap_done
  ${EndIf}

  nsExec::ExecToLog '"$INSTDIR\core\openvpn\bin\tapctl.exe" create --hwid root\tap0901 --name "IranVPN TAP"'
  Pop $0
  ${If} $0 == 0
    StrCpy $R2 "created_tapctl_root"
    Goto tap_done
  ${EndIf}

  nsExec::ExecToLog '"$INSTDIR\core\openvpn\bin\tapctl.exe" create --hwid tap0901 --name "IranVPN TAP"'
  Pop $0
  ${If} $0 == 0
    StrCpy $R2 "created_tapctl_legacy"
    Goto tap_done
  ${EndIf}

  try_devcon:
  IfFileExists "$INSTDIR\core\openvpn\tap-windows6\devcon.exe" 0 tap_done
  nsExec::ExecToLog '"$INSTDIR\core\openvpn\tap-windows6\devcon.exe" install "$INSTDIR\core\openvpn\tap-windows6\OemVista.inf" tap0901'
  Pop $R8
  ${If} $R8 == 0
    StrCpy $R2 "created_devcon"
  ${EndIf}

  tap_done:
  !if "${TARGET_ARCH}" != "x86"
    ${EnableX64FSRedirection}
  !endif

  ; Post-install real dependency & PE header verification inside installed folder!
  DetailPrint "Running post-install engine & PE header verification..."
  nsExec::ExecToLog '"$INSTDIR\${APP_EXE}" --write-dep-report'
  Pop $R9

  ; Write honest diagnostic report (never hides exit codes!)
  FileOpen $9 "$INSTDIR\data\install-report.txt" w
  FileWrite $9 "Iran VPN v${APP_VER} Install Report$\r$\n"
  FileWrite $9 "Installer Target Arch: ${TARGET_ARCH} (pure single-arch, ZERO msiexec)$\r$\n"
  FileWrite $9 "Detected OS Arch: $R0$\r$\n"
  FileWrite $9 "Windows Build: $R5 ($R6)$\r$\n"
  FileWrite $9 "InstallDir: $INSTDIR$\r$\n"
  FileWrite $9 "Default OpenVPN Engine: sing-box 1.14.11 built-in openvpn-client (NO TAP/DCO required!)$\r$\n"
  FileWrite $9 "Optional TAP-Windows6 9.27.0 pnputil exit code: $R1$\r$\n"
  FileWrite $9 "Optional ovpn-dco 2.8.15.0 pnputil exit code: $R7$\r$\n"
  FileWrite $9 "Optional devcon fallback exit code: $R8$\r$\n"
  FileWrite $9 "Optional TAP/DCO adapter status: $R2$\r$\n"
  FileWrite $9 "Post-install --write-dep-report exit code: $R9$\r$\n"
  FileClose $9

  ; Start Menu & Desktop shortcuts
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

  ; Preserve user data\ directory across uninstalls/upgrades!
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
