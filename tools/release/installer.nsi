; Performative Mail - Windows per-user NSIS installer (Modern UI 2)
;
; Build with:
;   makensis -V2 -DVERSION=v0.1.0 -DVI_VERSION=0.1.0.0 -DSRC=/abs/path/to/windows -DOUT=/abs/path/to/setup.exe tools/release/installer.nsi
;
; Notes:
; - Installs per-user into $LOCALAPPDATA\Programs\PerformativeMail without admin privileges.
; - Re-installing / upgrading over an existing installation removes prior game binaries and the
;   .NET data folder in $INSTDIR before copying the new build.
; - Uninstalling removes only installed program files, shortcuts, and the HKCU uninstall key;
;   it intentionally leaves user profile/save data intact under
;   "%APPDATA%\Godot\app_userdata\Performative Mail".

Unicode True
SetCompressor /SOLID lzma

!ifndef VERSION
  !error "VERSION must be defined (e.g. -DVERSION=v0.1.0)"
!endif
!ifndef SRC
  !error "SRC must be defined (e.g. -DSRC=release-build/windows)"
!endif
!ifndef OUT
  !error "OUT must be defined (e.g. -DOUT=release-build/PerformativeMail-v0.1.0-windows-x86_64-setup.exe)"
!endif
!ifndef VI_VERSION
  !define VI_VERSION "0.0.0.0"
!endif

!include "MUI2.nsh"
!include "FileFunc.nsh"

!define APP_NAME "Performative Mail"
!define APP_EXE "PerformativeMail.exe"
!define APP_PUBLISHER "Performative Mail"
!define UNINST_KEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\PerformativeMail"
!define SM_DIR "$SMPROGRAMS\${APP_NAME}"
!define ICON_FILE "icon.ico"

Name "${APP_NAME} ${VERSION}"
OutFile "${OUT}"
RequestExecutionLevel user
InstallDir "$LOCALAPPDATA\Programs\PerformativeMail"
InstallDirRegKey HKCU "${UNINST_KEY}" "InstallLocation"
BrandingText "${APP_NAME} ${VERSION}"

; Modern UI 2 appearance & behavior
!define MUI_ABORTWARNING
!define MUI_ICON "${ICON_FILE}"
!define MUI_UNICON "${ICON_FILE}"

!define MUI_FINISHPAGE_RUN "$INSTDIR\${APP_EXE}"
!define MUI_FINISHPAGE_RUN_TEXT "Launch ${APP_NAME}"

; Installer pages
!insertmacro MUI_PAGE_WELCOME
!insertmacro MUI_PAGE_COMPONENTS
!insertmacro MUI_PAGE_DIRECTORY
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_PAGE_FINISH

; Uninstaller pages
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_UNPAGE_FINISH

!insertmacro MUI_LANGUAGE "English"

; Version metadata (VIProductVersion requires 4 numeric components a.b.c.d)
VIProductVersion "${VI_VERSION}"
VIFileVersion "${VI_VERSION}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductName" "${APP_NAME}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileDescription" "${APP_NAME} Installer"
VIAddVersionKey /LANG=${LANG_ENGLISH} "FileVersion" "${VERSION}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "ProductVersion" "${VERSION}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "CompanyName" "${APP_PUBLISHER}"
VIAddVersionKey /LANG=${LANG_ENGLISH} "LegalCopyright" "${APP_PUBLISHER}"

Section "${APP_NAME} (required)" SecMain
  SectionIn RO
  SetShellVarContext current
  SetOutPath "$INSTDIR"

  ; Re-install / upgrade: remove old game files in $INSTDIR only (never touches user save data
  ; under "%APPDATA%\Godot\app_userdata\Performative Mail" or unrelated files in custom folders).
  Delete "$INSTDIR\${APP_EXE}"
  Delete "$INSTDIR\PerformativeMail.pck"
  Delete "$INSTDIR\PerformativeMail.console.exe"
  Delete "$INSTDIR\PLAY.txt"
  Delete "$INSTDIR\icon.ico"
  Delete "$INSTDIR\uninst.exe"
  RMDir /r "$INSTDIR\data_PerformativeMail_windows_x86_64"

  SetOverwrite on
  File /r "${SRC}/*"
  ; Bundle icon.ico alongside the binary so shortcuts and Add/Remove Programs display our icon
  ; even though the exported exe uses application/modify_resources=false (no rcedit on Linux).
  File "${ICON_FILE}"

  WriteUninstaller "$INSTDIR\uninst.exe"

  ; Start Menu shortcuts (keep SetOutPath "$INSTDIR" so shortcut working dir is $INSTDIR)
  CreateDirectory "${SM_DIR}"
  SetOutPath "$INSTDIR"
  CreateShortcut "${SM_DIR}\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\icon.ico" 0
  CreateShortcut "${SM_DIR}\Uninstall ${APP_NAME}.lnk" "$INSTDIR\uninst.exe" "" "$INSTDIR\icon.ico" 0

  ; HKCU Uninstall entry (Add or Remove Programs, per-user)
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayName" "${APP_NAME}"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayVersion" "${VERSION}"
  WriteRegStr HKCU "${UNINST_KEY}" "Publisher" "${APP_PUBLISHER}"
  WriteRegStr HKCU "${UNINST_KEY}" "DisplayIcon" "$INSTDIR\icon.ico"
  WriteRegStr HKCU "${UNINST_KEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${UNINST_KEY}" "UninstallString" '"$INSTDIR\uninst.exe"'
  WriteRegStr HKCU "${UNINST_KEY}" "QuietUninstallString" '"$INSTDIR\uninst.exe" /S'
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoModify" 1
  WriteRegDWORD HKCU "${UNINST_KEY}" "NoRepair" 1

  ${GetSize} "$INSTDIR" "/S=0K" $0 $1 $2
  IntFmt $0 "0x%08X" $0
  WriteRegDWORD HKCU "${UNINST_KEY}" "EstimatedSize" "$0"
SectionEnd

Section "Desktop Shortcut" SecDesktop
  SetShellVarContext current
  SetOutPath "$INSTDIR"
  CreateShortcut "$DESKTOP\${APP_NAME}.lnk" "$INSTDIR\${APP_EXE}" "" "$INSTDIR\icon.ico" 0
SectionEnd

!insertmacro MUI_FUNCTION_DESCRIPTION_BEGIN
  !insertmacro MUI_DESCRIPTION_TEXT ${SecMain} "Install ${APP_NAME}, game data, and Start Menu shortcuts."
  !insertmacro MUI_DESCRIPTION_TEXT ${SecDesktop} "Create a ${APP_NAME} shortcut on your Desktop."
!insertmacro MUI_FUNCTION_DESCRIPTION_END

Section "Uninstall"
  SetShellVarContext current

  ; Remove Start Menu and Desktop shortcuts
  Delete "${SM_DIR}\${APP_NAME}.lnk"
  Delete "${SM_DIR}\Uninstall ${APP_NAME}.lnk"
  RMDir "${SM_DIR}"
  Delete "$DESKTOP\${APP_NAME}.lnk"

  ; Remove installed program files only.
  ; Intentionally does NOT delete user save/profile/settings data, which Godot stores under
  ; "%APPDATA%\Godot\app_userdata\Performative Mail".
  Delete "$INSTDIR\${APP_EXE}"
  Delete "$INSTDIR\PerformativeMail.pck"
  Delete "$INSTDIR\PerformativeMail.console.exe"
  Delete "$INSTDIR\PLAY.txt"
  Delete "$INSTDIR\icon.ico"
  Delete "$INSTDIR\uninst.exe"
  RMDir /r "$INSTDIR\data_PerformativeMail_windows_x86_64"
  RMDir "$INSTDIR"

  ; Remove HKCU Uninstall registry key
  DeleteRegKey HKCU "${UNINST_KEY}"
SectionEnd
