Unicode true
RequestExecutionLevel user
ManifestDPIAware true
SetCompressor /FINAL zlib
!include "MUI2.nsh"
!include "FileFunc.nsh"
Name "WS Nexus ${RELEASE}"
OutFile "${OUTPUT}"
InstallDir "$LOCALAPPDATA\Programs\WSNexus\${RELEASE}"
Icon "${PAYLOAD}\Assets\WSNexus.ico"
VIProductVersion "${FILEVERSION}"
VIAddVersionKey "ProductName" "WS Nexus"
VIAddVersionKey "FileDescription" "WS Nexus Windows x64 Setup"
VIAddVersionKey "FileVersion" "${RELEASE}"
VIAddVersionKey "LegalCopyright" "WS Nexus contributors"
!define REGKEY "Software\Microsoft\Windows\CurrentVersion\Uninstall\WSNexus-${RELEASE}"
!insertmacro MUI_PAGE_INSTFILES
!insertmacro MUI_UNPAGE_CONFIRM
!insertmacro MUI_UNPAGE_INSTFILES
!insertmacro MUI_LANGUAGE "SimpChinese"
!insertmacro MUI_LANGUAGE "English"

Section
  SetOutPath "$INSTDIR"
  File /r "${PAYLOAD}\*"
  WriteUninstaller "$INSTDIR\Uninstall.exe"
  IfErrors 0 +2
    Abort
  ${GetParameters} $0
  ClearErrors
  ${GetOptions} $0 "/ISOLATED" $1
  IfErrors 0 done
  SetShellVarContext current
  CreateShortcut "$SMPROGRAMS\WS Nexus ${RELEASE}.lnk" "$INSTDIR\WSNexus.exe"
  StrCpy $2 "WS Nexus.lnk"
  IfFileExists "$DESKTOP\$2" 0 createDesktop
  ReadRegStr $3 HKCU "Software\WSNexus\Installer" "DesktopOwner"
  StrCmp $3 "" 0 createDesktop
  StrCpy $2 "WS Nexus ${RELEASE}.lnk"
  createDesktop:
  ClearErrors
  CreateShortcut "$DESKTOP\$2" "$INSTDIR\WSNexus.exe" "" "$INSTDIR\Assets\WSNexus.ico"
  IfErrors 0 +2
    Abort
  WriteRegStr HKCU "${REGKEY}" "DesktopLink" "$2"
  StrCmp $2 "WS Nexus.lnk" 0 +2
    WriteRegStr HKCU "Software\WSNexus\Installer" "DesktopOwner" "$INSTDIR"
  WriteRegStr HKCU "${REGKEY}" "DisplayName" "WS Nexus ${RELEASE}"
  WriteRegStr HKCU "${REGKEY}" "DisplayVersion" "${RELEASE}"
  WriteRegStr HKCU "${REGKEY}" "DisplayIcon" "$INSTDIR\WSNexus.exe"
  WriteRegStr HKCU "${REGKEY}" "InstallLocation" "$INSTDIR"
  WriteRegStr HKCU "${REGKEY}" "UninstallString" '"$INSTDIR\Uninstall.exe"'
  done:
SectionEnd

Section "Uninstall"
  SetShellVarContext current
  ReadRegStr $0 HKCU "${REGKEY}" "InstallLocation"
  StrCmp $0 $INSTDIR 0 keepRegistration
  ReadRegStr $2 HKCU "${REGKEY}" "DesktopLink"
  StrCmp $2 "WS Nexus ${RELEASE}.lnk" 0 +3
    Delete "$DESKTOP\WS Nexus ${RELEASE}.lnk"
    Goto keepDesktop
  ReadRegStr $3 HKCU "Software\WSNexus\Installer" "DesktopOwner"
  StrCmp $3 $INSTDIR 0 keepDesktop
  Delete "$DESKTOP\WS Nexus.lnk"
  DeleteRegValue HKCU "Software\WSNexus\Installer" "DesktopOwner"
  keepDesktop:
  Delete "$SMPROGRAMS\WS Nexus ${RELEASE}.lnk"
  DeleteRegKey HKCU "${REGKEY}"
  keepRegistration:
  !include "${DELETE_LIST}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
