@echo off
chcp 65001 >nul
title Instalar qBittorrent - Biblioteca Tilt Games
echo ========================================================
echo   Instalador automatico do qBittorrent (Opcional)
echo   Necessario apenas se escolher usar qBittorrent externo
echo   (O Biblioteca Tilt Games ja possui motor interno aria2!)
echo ========================================================
echo.

if exist "%ProgramFiles%\qBittorrent\qbittorrent.exe" (
    echo [OK] O qBittorrent ja esta instalado neste computador!
    echo Voce ja pode abrir o "BibliotecaTiltGames.exe".
    pause
    exit /b 0
)
if exist "%ProgramFiles(x86)%\qBittorrent\qbittorrent.exe" (
    echo [OK] O qBittorrent ja esta instalado neste computador!
    echo Voce ja pode abrir o "BibliotecaTiltGames.exe".
    pause
    exit /b 0
)
if exist "%LocalAppData%\Programs\qBittorrent\qbittorrent.exe" (
    echo [OK] O qBittorrent ja esta instalado neste computador!
    echo Voce ja pode abrir o "BibliotecaTiltGames.exe".
    pause
    exit /b 0
)

where winget >nul 2>nul
if %errorlevel%==0 (
    echo Baixando e instalando o qBittorrent oficial via winget...
    echo.
    winget install -e --id qBittorrent.qBittorrent --accept-package-agreements --accept-source-agreements
    if %errorlevel%==0 (
        echo.
        echo [OK] qBittorrent instalado com sucesso!
        echo Agora abra o "BibliotecaTiltGames.exe".
        pause
        exit /b 0
    )
)

echo Nao foi possivel instalar automaticamente pelo winget.
echo Abrindo a pagina oficial do qBittorrent no navegador...
start https://www.qbittorrent.org/download
pause
