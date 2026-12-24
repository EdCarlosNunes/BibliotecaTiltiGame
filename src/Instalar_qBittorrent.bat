@echo off
title Instalar qBittorrent - Biblioteca Torrent Tilty
echo ========================================================
echo   Instalador automatico do qBittorrent
echo   Necessario apenas para baixar arquivos .torrent
echo ========================================================
echo.

if exist "%ProgramFiles%\qBittorrent\qbittorrent.exe" (
    echo [OK] O qBittorrent ja esta instalado neste computador!
    echo Voce ja pode abrir o "Biblioteca Torrent Tilty.exe".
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
        echo Agora abra o "Biblioteca Torrent Tilty.exe".
        pause
        exit /b 0
    )
)

echo Nao foi possivel instalar automaticamente pelo winget.
echo Abrindo a pagina oficial do qBittorrent no navegador...
start https://www.qbittorrent.org/download
pause
