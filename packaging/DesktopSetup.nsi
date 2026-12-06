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
  Delete "$SMPROGRAMS\WS Nexus ${RELEASE}.lnk"
  DeleteRegKey HKCU "${REGKEY}"
  keepRegistration:
  !include "${DELETE_LIST}"
  Delete "$INSTDIR\Uninstall.exe"
  RMDir "$INSTDIR"
SectionEnd
