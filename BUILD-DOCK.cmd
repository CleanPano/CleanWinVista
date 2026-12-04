@echo off
REM CleanWinVista - compila, testa e abre o Dock (duplo clique). Log em docs\build-dock.log
cd /d "%~dp0"
echo [CleanWinVista] Compilando... (pode levar alguns minutos)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\build.ps1" -Run > "%~dp0docs\build-dock.log" 2>&1
echo FIM (codigo %errorlevel%) >> "%~dp0docs\build-dock.log"
type "%~dp0docs\build-dock.log" | more
pause
