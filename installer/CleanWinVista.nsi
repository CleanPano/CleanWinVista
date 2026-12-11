; CleanWinVista - instalador de arquivo único.
; Só empacota a pasta publicada (dist\app) e abre o assistente do próprio app (NovaTaskbar.exe --setup),
; que tem o visual do Dock e os 20 idiomas. Instalação por usuário: sem admin, sem tocar em pastas do sistema.
; Gerar (Linux):   makensis -DVERSION=1.0.10 installer/CleanWinVista.nsi
; Gerar (Windows): makensis /DVERSION=1.0.10 installer\CleanWinVista.nsi
Unicode true
!ifndef VERSION
  !define VERSION "1.0.12"
!endif

Name "CleanWinVista"
OutFile "..\dist\CleanWinVista-Setup-${VERSION}.exe"
Icon "..\src\NovaTaskbar.App\Assets\CleanWinVista.ico"
RequestExecutionLevel user
SilentInstall silent
SetCompressor /SOLID lzma
ManifestDPIAware true

VIProductVersion "${VERSION}.0"
VIAddVersionKey "ProductName" "CleanWinVista"
VIAddVersionKey "FileDescription" "CleanWinVista Setup"
VIAddVersionKey "FileVersion" "${VERSION}"
VIAddVersionKey "ProductVersion" "${VERSION}"
VIAddVersionKey "LegalCopyright" "CleanWinVista"

Section
  InitPluginsDir
  SetOutPath "$PLUGINSDIR\app"
  File /r "..\dist\app\*.*"
  ; CleanPano e MiniWin (opcionais) nao vem embutidos: o assistente baixa a ultima versao do GitHub se o usuario marcar.
  ; O assistente copia desta pasta temporária para o destino escolhido; a pasta some ao terminar.
  ExecWait '"$PLUGINSDIR\app\NovaTaskbar.exe" --setup'
  SetOutPath "$TEMP"
SectionEnd
