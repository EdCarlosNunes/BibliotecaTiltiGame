@echo off
chcp 65001 >nul
title Instalar Extras - Biblioteca Tilt Games
echo =================================================================
echo   Biblioteca Tilt Games - Instalador de Extras
echo =================================================================
echo.
echo Este script instala (via winget):
echo   1. aria2 (motor interno de downloads torrent)
echo   2. 7-Zip (extracao automatica de .rar e .7z)
echo   3. RetroArch (opcional - emulador universal fallback)
echo.

where winget >nul 2>nul
if %errorlevel% neq 0 (
    echo [ERRO] winget nao encontrado neste Windows.
    echo Instale manualmente:
    echo   - aria2: https://aria2.github.io/
    echo   - 7-Zip: https://www.7-zip.org/
    echo   - RetroArch: https://www.retroarch.com/
    pause
    exit /b 1
)

echo [1/2] Instalando aria2 (motor interno de torrent)...
winget install --id aria2.aria2 -e --source winget --accept-package-agreements --accept-source-agreements
echo.

echo [2/2] Instalando 7-Zip (suporte a .rar e .7z)...
winget install --id 7zip.7zip -e --source winget --accept-package-agreements --accept-source-agreements
echo.

set /p INSTALL_RA="Deseja instalar o RetroArch como emulador fallback? (S/N): "
if /I "%INSTALL_RA%"=="S" (
    echo.
    echo Instalando RetroArch...
    winget install --id Libretro.RetroArch -e --source winget --accept-package-agreements --accept-source-agreements
)

echo.
echo =================================================================
echo   Concluido! Reinicie o Biblioteca Tilt Games para detectar.
echo =================================================================
pause
