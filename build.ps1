$ErrorActionPreference = "Stop"

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$src = Join-Path $root "src"
$dist = Join-Path $root "dist"
$bundleDir = Join-Path $dist "Biblioteca Tilt Games"

if (!(Test-Path $dist)) {
    New-Item -ItemType Directory -Path $dist | Out-Null
}
if (!(Test-Path $bundleDir)) {
    New-Item -ItemType Directory -Path $bundleDir | Out-Null
}

$csc = Get-ChildItem "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe" -ErrorAction SilentlyContinue
if (!$csc) {
    throw "csc.exe nao encontrado em C:\Windows\Microsoft.NET\Framework64\v4.0.30319"
}

$outExe = Join-Path $bundleDir "BibliotecaTiltGames.exe"
$icoPath = Join-Path $src "app.ico"

$csFiles = @(
    (Join-Path $src "AssemblyInfo.cs"),
    (Join-Path $src "Models.cs"),
    (Join-Path $src "SettingsStore.cs"),
    (Join-Path $src "BencodeParser.cs"),
    (Join-Path $src "NameCleaner.cs"),
    (Join-Path $src "LibraryScanner.cs"),
    (Join-Path $src "PcGameScanner.cs"),
    (Join-Path $src "SteamGridService.cs"),
    (Join-Path $src "GameMetadataService.cs"),
    (Join-Path $src "EmulatorManager.cs"),
    (Join-Path $src "ComponentInstaller.cs"),
    (Join-Path $src "NszConverter.cs"),
    (Join-Path $src "XboxIsoConverter.cs"),
    (Join-Path $src "TorrentEngine.cs"),
    (Join-Path $src "FolderPickerHelper.cs"),
    (Join-Path $src "TrophyOverlay.cs"),
    (Join-Path $src "TrophyService.cs"),
    (Join-Path $src "ApiServer.cs"),
    (Join-Path $src "Program.cs")
)

$resIndex = (Join-Path $src "ui\index.html") + ",LiquidVault.ui.index.html"
$resStyles = (Join-Path $src "ui\styles.css") + ",LiquidVault.ui.styles.css"
$resShells = (Join-Path $src "ui\shells.js") + ",LiquidVault.ui.shells.js"
$resApp = (Join-Path $src "ui\app.js") + ",LiquidVault.ui.app.js"
$resIcon = (Join-Path $src "ui\icon.png") + ",LiquidVault.ui.icon.png"
$resSplashHtml = (Join-Path $src "ui\splash.html") + ",LiquidVault.ui.splash.html"

$assetResources = @()
$assetsDir = Join-Path $src "ui\assets"
if (Test-Path $assetsDir) {
    Get-ChildItem $assetsDir -File | ForEach-Object {
        $assetResources += "/resource:$($_.FullName),LiquidVault.ui.assets.$($_.Name)"
    }
}

$consoleIconResources = @()
$consoleIconsDir = Join-Path $src "ui\console_icons"
if (Test-Path $consoleIconsDir) {
    Get-ChildItem $consoleIconsDir -Filter "*.png" | ForEach-Object {
        $consoleIconResources += "/resource:$($_.FullName),LiquidVault.ui.console_icons.$($_.Name)"
    }
}

$wvLib = Join-Path $root "deps\webview2\lib\net462"
$wvCoreDll = Join-Path $wvLib "Microsoft.Web.WebView2.Core.dll"
$wvWinFormsDll = Join-Path $wvLib "Microsoft.Web.WebView2.WinForms.dll"
$wvLoaderDll = Join-Path $root "deps\webview2\runtimes\win-x64\native\WebView2Loader.dll"

$manifestPath = Join-Path $src "app.manifest"

& $csc.FullName `
    /nologo `
    /platform:x64 `
    /target:winexe `
    /optimize+ `
    "/win32icon:$icoPath" `
    "/win32manifest:$manifestPath" `
    "/out:$outExe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    /r:System.Web.Extensions.dll `
    /r:System.Xml.dll `
    /r:System.IO.Compression.dll `
    /r:System.IO.Compression.FileSystem.dll `
    "/r:$wvCoreDll" `
    "/r:$wvWinFormsDll" `
    "/resource:$resIndex" `
    "/resource:$resStyles" `
    "/resource:$resShells" `
    "/resource:$resApp" `
    "/resource:$resIcon" `
    "/resource:$resSplashHtml" `
    $assetResources `
    $consoleIconResources `
    $csFiles

if ($LASTEXITCODE -ne 0) {
    throw "Falha na compilacao (exit code $LASTEXITCODE)"
}

Copy-Item $wvCoreDll (Join-Path $bundleDir "Microsoft.Web.WebView2.Core.dll") -Force
Copy-Item $wvWinFormsDll (Join-Path $bundleDir "Microsoft.Web.WebView2.WinForms.dll") -Force
Copy-Item $wvLoaderDll (Join-Path $bundleDir "WebView2Loader.dll") -Force
Copy-Item (Join-Path $src "Instalar_qBittorrent.bat") (Join-Path $bundleDir "1_Instalar_qBittorrent.bat") -Force
Copy-Item (Join-Path $src "Instalar_Extras.bat") (Join-Path $bundleDir "2_Instalar_Extras.bat") -Force
Copy-Item (Join-Path $src "LEIA-ME.txt") (Join-Path $bundleDir "LEIA-ME.txt") -Force

$bundleBin = Join-Path $bundleDir "bin"
if (!(Test-Path $bundleBin)) { New-Item -ItemType Directory -Path $bundleBin | Out-Null }
$nszZipSrc = Join-Path $src "nsz_portable.zip"
if (Test-Path $nszZipSrc) {
    Copy-Item $nszZipSrc (Join-Path $bundleBin "nsz_portable.zip") -Force
}
$bundledBinSrc = Join-Path $src "bundled_bin"
if (Test-Path $bundledBinSrc) {
    Get-ChildItem $bundledBinSrc -File | ForEach-Object {
        Copy-Item $_.FullName (Join-Path $bundleBin $_.Name) -Force
    }
}

$stageDir = Join-Path $dist "_stage_zip"
$stageInner = Join-Path $stageDir "Biblioteca Tilt Games"
if (Test-Path $stageDir) {
    Remove-Item $stageDir -Recurse -Force
}
New-Item -ItemType Directory -Path $stageInner | Out-Null
Copy-Item $outExe (Join-Path $stageInner "BibliotecaTiltGames.exe") -Force
Copy-Item $wvCoreDll (Join-Path $stageInner "Microsoft.Web.WebView2.Core.dll") -Force
Copy-Item $wvWinFormsDll (Join-Path $stageInner "Microsoft.Web.WebView2.WinForms.dll") -Force
Copy-Item $wvLoaderDll (Join-Path $stageInner "WebView2Loader.dll") -Force
Copy-Item (Join-Path $bundleDir "1_Instalar_qBittorrent.bat") (Join-Path $stageInner "1_Instalar_qBittorrent.bat") -Force
Copy-Item (Join-Path $bundleDir "2_Instalar_Extras.bat") (Join-Path $stageInner "2_Instalar_Extras.bat") -Force
Copy-Item (Join-Path $bundleDir "LEIA-ME.txt") (Join-Path $stageInner "LEIA-ME.txt") -Force
if (Test-Path $nszZipSrc) {
    $stageBin = Join-Path $stageInner "bin"
    New-Item -ItemType Directory -Path $stageBin | Out-Null
    Copy-Item $nszZipSrc (Join-Path $stageBin "nsz_portable.zip") -Force
}
if (Test-Path $bundledBinSrc) {
    $stageBin = Join-Path $stageInner "bin"
    if (!(Test-Path $stageBin)) { New-Item -ItemType Directory -Path $stageBin | Out-Null }
    Get-ChildItem $bundledBinSrc -File | ForEach-Object {
        Copy-Item $_.FullName (Join-Path $stageBin $_.Name) -Force
    }
}

$zipPath = Join-Path $dist "BibliotecaTiltGames.zip"
if (Test-Path $zipPath) {
    Remove-Item $zipPath -Force
}
Add-Type -AssemblyName System.IO.Compression.FileSystem
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageDir, $zipPath, [System.IO.Compression.CompressionLevel]::Optimal, $false)

# Build standalone Windows Installer Setup_BibliotecaTiltGames.exe
$payloadZip = Join-Path $dist "_setup_payload.zip"
if (Test-Path $payloadZip) {
    Remove-Item $payloadZip -Force
}
[System.IO.Compression.ZipFile]::CreateFromDirectory($stageInner, $payloadZip, [System.IO.Compression.CompressionLevel]::Optimal, $false)
Remove-Item $stageDir -Recurse -Force

$setupExe = Join-Path $dist "Setup_BibliotecaTiltGames.exe"
$installerCs = Join-Path $src "InstallerProgram.cs"
$setupAsmInfo = Join-Path $src "SetupAssemblyInfo.cs"
$resPayload = $payloadZip + ",TiltySetup.payload.zip"
$resSetupIcon = (Join-Path $src "ui\icon.png") + ",TiltySetup.icon.png"

& $csc.FullName `
    /nologo `
    /target:winexe `
    /optimize+ `
    "/win32icon:$icoPath" `
    "/win32manifest:$manifestPath" `
    "/out:$setupExe" `
    /r:System.dll `
    /r:System.Core.dll `
    /r:System.Windows.Forms.dll `
    /r:System.Drawing.dll `
    /r:System.IO.Compression.dll `
    /r:System.IO.Compression.FileSystem.dll `
    "/resource:$resPayload" `
    "/resource:$resSetupIcon" `
    $setupAsmInfo `
    $installerCs

Remove-Item $payloadZip -Force -ErrorAction SilentlyContinue

if ($LASTEXITCODE -ne 0) {
    throw "Falha ao compilar o instalador (exit code $LASTEXITCODE)"
}

# Prepare full offline installer folder dist\Instalador_BibliotecaTiltGames (Setup + emulators.7z + Jogos.zip)
$fullInstDir = Join-Path $dist "Instalador_BibliotecaTiltGames"
if (!(Test-Path $fullInstDir)) { New-Item -ItemType Directory -Path $fullInstDir | Out-Null }
Copy-Item $setupExe (Join-Path $fullInstDir "Setup_BibliotecaTiltGames.exe") -Force

$jogosZipSrc = Join-Path $src "Jogos.zip"
if ((Test-Path $jogosZipSrc) -and !(Test-Path (Join-Path $fullInstDir "Jogos.zip"))) {
    Write-Host "Copiando Jogos.zip para Instalador_BibliotecaTiltGames..."
    Copy-Item $jogosZipSrc (Join-Path $fullInstDir "Jogos.zip") -Force
}

$bundledEmuSrc = Join-Path $src "bundled_emulators"
$sevenZipTool = Join-Path $bundledBinSrc "7z.exe"
$emu7zOut = Join-Path $fullInstDir "emulators.7z"
if ((Test-Path $bundledEmuSrc) -and (Test-Path $sevenZipTool) -and !(Test-Path $emu7zOut)) {
    Write-Host "Compactando emuladores para emulators.7z..."
    & $sevenZipTool a -t7z -mx=3 $emu7zOut "$bundledEmuSrc\*" | Out-Null
}

Write-Host "Build concluido com sucesso:" $outExe
Write-Host "Pacote ZIP pronto para enviar:" $zipPath
Write-Host "Instalador Windows pronto:" $setupExe
Write-Host "Pasta Instalador Completo (com Jogos.zip + emulators.7z):" $fullInstDir
