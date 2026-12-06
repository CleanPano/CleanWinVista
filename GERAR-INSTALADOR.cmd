@echo off
REM CleanWinVista - compila, testa, publica e gera o instalador (duplo clique). Log em docs\build-installer.log
cd /d "%~dp0"
echo [CleanWinVista] Gerando o instalador... (pode levar alguns minutos)
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\next.ps1" > "%~dp0docs\build-installer.log" 2>&1
echo FIM (codigo %errorlevel%) >> "%~dp0docs\build-installer.log"
findstr /R "_EXIT= PRI_OK ERRO NSIS=" "%~dp0docs\build-installer.log"
dir /b "%~dp0dist\CleanWinVista-Setup-*.exe"
pause
