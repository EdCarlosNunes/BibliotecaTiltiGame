using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace LiquidVault
{
    public class ComponentInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Category { get; set; }
        public string Description { get; set; }
        public string Benefit { get; set; }
        public string SizeHint { get; set; }
        public string Status { get; set; }
        public double Progress { get; set; }
        public bool IsInstalled { get; set; }
        public string InstalledPath { get; set; }
        public string ErrorMessage { get; set; }
    }

    public class ComponentInstaller
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 16777216 };
        private readonly object _lock = new object();
        private readonly Dictionary<string, ComponentInfo> _states = new Dictionary<string, ComponentInfo>(StringComparer.OrdinalIgnoreCase);

        public ComponentInstaller()
        {
            RegisterDefault("aria2", "Motor Interno de Torrent (aria2)", "Downloads",
                "Baixa arquivos .torrent diretamente dentro do Biblioteca Torrent Tilty, com barra de progresso, pausa e velocidade em tempo real.",
                "Elimina a necessidade de instalar ou abrir o qBittorrent separadamente.",
                "~5 MB");

            RegisterDefault("7zip", "Extrator Universal (7-Zip)", "Arquivos",
                "Permite extrair automaticamente jogos compactados em .RAR e .7Z logo após o download (arquivos .ZIP já funcionam nativamente).",
                "Baixe e descompacte ROMs e ISOs em 1 clique sem instalar programas extras.",
                "~2 MB");

            RegisterDefault("retroarch", "RetroArch (Emulador Universal)", "Emuladores",
                "Emulador portátil gratuito para consoles retrô (SNES, NES, N64, GBA, GB/GBC, PS1, Mega Drive, NDS e mais). Instalado em modo portátil na pasta do app.",
                "Clique em Jogar no Emulador para abrir seus jogos retrô direto sem configurar nada fora do app.",
                "~260 MB");

            RegisterDefault("rpcs3", "RPCS3 (PlayStation 3)", "Emuladores HD",
                "Emulador oficial de código aberto de PlayStation 3 para Windows x64, extraído pronto para uso. (Requer firmware oficial da Sony .PUP na 1ª abertura.)",
                "Roda seus jogos de PS3 com 1 clique pelo botão Emulador Externo.",
                "~100 MB");

            RegisterDefault("xenia", "Xenia Canary (Xbox 360)", "Emuladores HD",
                "Melhor emulador de Xbox 360 para Windows x64, portátil e já pronto para iniciar arquivos .ISO / .XEX.",
                "Jogue sua biblioteca de Xbox 360 direto da interface do Tilty.",
                "~25 MB");

            RegisterDefault("pcsx2", "PCSX2 (PlayStation 2)", "Emuladores HD",
                "Emulador de referência para PlayStation 2 em alta definição (Qt portátil). (Pode exigir arquivo BIOS do PS2 na 1ª configuração.)",
                "Abre seus jogos de PS2 automaticamente com 1 clique.",
                "~45 MB");

            RegisterDefault("duckstation", "DuckStation (PlayStation 1)", "Emuladores HD",
                "Emulador rápido e preciso de PlayStation 1 com upscaling em HD. (Pode exigir arquivo BIOS de PS1.)",
                "Ideal para rodar jogos de PS1 com gráficos melhorados.",
                "~35 MB");

            RegisterDefault("ppsspp", "PPSSPP (PSP)", "Emuladores HD",
                "Emulador oficial de PlayStation Portable (PSP) rápido e sem necessidade de BIOS.",
                "Roda arquivos .ISO e .CSO de PSP direto na hora.",
                "~25 MB");
        }

        private void RegisterDefault(string id, string name, string category, string desc, string benefit, string sizeHint)
        {
            _states[id] = new ComponentInfo
            {
                Id = id,
                Name = name,
                Category = category,
                Description = desc,
                Benefit = benefit,
                SizeHint = sizeHint,
                Status = "not_installed",
                Progress = 0,
                IsInstalled = false,
                InstalledPath = "",
                ErrorMessage = ""
            };
        }

        public List<ComponentInfo> GetComponents(AppSettings settings)
        {
            List<ComponentInfo> list = new List<ComponentInfo>();
            string[] order = new string[] { "aria2", "7zip", "retroarch", "rpcs3", "xenia", "pcsx2", "duckstation", "ppsspp" };
            List<EmulatorStatus> emuStatuses = EmulatorManager.GetAllStatuses(settings);
            Dictionary<string, string> emuMap = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int e = 0; e < emuStatuses.Count; e++)
            {
                if (emuStatuses[e].IsConfigured)
                {
                    emuMap[emuStatuses[e].ConsoleKey] = emuStatuses[e].ExePath;
                }
            }
            string ariaPath = TorrentEngine.FindAria2Path() ?? "";
            string szPath = EmulatorManager.Find7ZipPath() ?? "";

            lock (_lock)
            {
                for (int i = 0; i < order.Length; i++)
                {
                    ComponentInfo info = _states[order[i]];
                    string detected = "";
                    if (info.Id == "aria2") detected = ariaPath;
                    else if (info.Id == "7zip") detected = szPath;
                    else
                    {
                        string matchKey = MapComponentToConsoleKey(info.Id);
                        emuMap.TryGetValue(matchKey, out detected);
                    }
                    bool installed = !string.IsNullOrEmpty(detected) && File.Exists(detected);
                    info.IsInstalled = installed;
                    info.InstalledPath = detected ?? "";

                    if (info.Status != "downloading" && info.Status != "extracting" && info.Status != "error")
                    {
                        info.Status = installed ? "installed" : "not_installed";
                        info.Progress = installed ? 100.0 : 0.0;
                    }
                    else if (installed && info.Status != "downloading" && info.Status != "extracting")
                    {
                        info.Status = "installed";
                        info.Progress = 100.0;
                    }

                    list.Add(new ComponentInfo
                    {
                        Id = info.Id,
                        Name = info.Name,
                        Category = info.Category,
                        Description = info.Description,
                        Benefit = info.Benefit,
                        SizeHint = info.SizeHint,
                        Status = info.Status,
                        Progress = info.Progress,
                        IsInstalled = info.IsInstalled,
                        InstalledPath = info.InstalledPath,
                        ErrorMessage = info.ErrorMessage
                    });
                }
            }
            return list;
        }

        public static string MapComponentToConsoleKey(string id)
        {
            if (id == "rpcs3") return "ps3";
            if (id == "ppsspp") return "psp";
            if (id == "xenia") return "xbox360";
            if (id == "duckstation") return "ps1";
            if (id == "pcsx2") return "ps2";
            return id;
        }

        public static string DetectComponentPath(string id)
        {
            if (id == "aria2") return TorrentEngine.FindAria2Path() ?? "";
            if (id == "7zip") return EmulatorManager.Find7ZipPath() ?? "";
            if (id == "retroarch" || id == "rpcs3" || id == "xenia" || id == "pcsx2" || id == "duckstation" || id == "ppsspp")
            {
                string matchKey = MapComponentToConsoleKey(id);
                List<EmulatorStatus> statuses = EmulatorManager.GetAllStatuses(null);
                for (int i = 0; i < statuses.Count; i++)
                {
                    if (statuses[i].ConsoleKey == matchKey && statuses[i].IsConfigured)
                    {
                        return statuses[i].ExePath;
                    }
                }
                return "";
            }
            return "";
        }

        public static List<Dictionary<string, object>> GetRetroArchCoreCatalog()
        {
            string raExe = DetectComponentPath("retroarch");
            string coresDir = (!string.IsNullOrEmpty(raExe) && File.Exists(raExe))
                ? Path.Combine(Path.GetDirectoryName(raExe) ?? "", "cores")
                : "";

            string[][] defs = new string[][]
            {
                new string[] { "wii", "GameCube / Nintendo Wii", "dolphin_libretro.dll" },
                new string[] { "psp", "PlayStation Portable (PSP)", "ppsspp_libretro.dll" },
                new string[] { "3ds", "Nintendo 3DS", "citra_libretro.dll" },
                new string[] { "nds", "Nintendo DS", "melonds_libretro.dll" },
                new string[] { "ps2", "PlayStation 2", "pcsx2_libretro.dll" },
                new string[] { "ps1", "PlayStation 1", "swanstation_libretro.dll" },
                new string[] { "gba", "Game Boy Advance (GBA)", "mgba_libretro.dll" },
                new string[] { "genesis", "Mega Drive / Sega Genesis", "genesis_plus_gx_libretro.dll" },
                new string[] { "n64", "Nintendo 64", "mupen64plus_next_libretro.dll" },
                new string[] { "snes", "Super Nintendo (SNES)", "snes9x_libretro.dll" },
                new string[] { "nes", "Nintendo (NES)", "nestopia_libretro.dll" },
                new string[] { "gb", "Game Boy / Color", "gambatte_libretro.dll" }
            };

            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            for (int i = 0; i < defs.Length; i++)
            {
                string dll = defs[i][2];
                bool installed = !string.IsNullOrEmpty(coresDir) && File.Exists(Path.Combine(coresDir, dll));
                list.Add(new Dictionary<string, object>
                {
                    { "consoleKey", defs[i][0] },
                    { "label", defs[i][1] },
                    { "coreDll", dll },
                    { "installed", installed },
                    { "hasRetroArch", !string.IsNullOrEmpty(raExe) && File.Exists(raExe) }
                });
            }
            return list;
        }

        public bool StartInstall(string id, Action onFinished)
        {
            lock (_lock)
            {
                ComponentInfo info;
                if (!_states.TryGetValue(id, out info)) return false;
                if (info.Status == "downloading" || info.Status == "extracting") return false;
                info.Status = "downloading";
                info.Progress = 2;
                info.ErrorMessage = "";
            }

            Thread t = new Thread((ThreadStart)delegate
            {
                try
                {
                    EnableTls12();
                    if (id == "aria2") InstallAria2();
                    else if (id == "7zip") Install7Zip();
                    else if (id == "retroarch") InstallRetroArch();
                    else if (id == "rpcs3") InstallFromGitHubArchive("rpcs3", "https://api.github.com/repos/RPCS3/rpcs3-binaries-win/releases/latest", "win64", ".7z", "rpcs3", new string[] { "symbols", "arm64", "aarch64", "debug" });
                    else if (id == "xenia") InstallFromGitHubArchive("xenia", "https://api.github.com/repos/xenia-canary/xenia-canary-releases/releases/latest", "windows", ".zip", "xenia_canary", new string[] { "symbols", "arm64", "pdb" });
                    else if (id == "pcsx2") InstallFromGitHubArchive("pcsx2", "https://api.github.com/repos/PCSX2/pcsx2/releases/latest", "windows-x64-Qt", ".7z", "pcsx2-qt", new string[] { "symbols", "pdb", "arm64", "debug" });
                    else if (id == "duckstation") InstallFromGitHubArchive("duckstation", "https://api.github.com/repos/stenzek/duckstation/releases/latest", "windows-x64-release", ".zip", "duckstation-qt-x64-ReleaseLTCG", new string[] { "symbols", "arm64", "pdb" });
                    else if (id == "ppsspp") InstallFromGitHubArchive("ppsspp", "https://api.github.com/repos/hrydgard/ppsspp/releases/latest", "windows", ".zip", "PPSSPPWindows64", new string[] { "arm64", "arm", "symbols", "pdb", "uwp", "android" });

                    EmulatorManager.InvalidateCache();
                    lock (_lock)
                    {
                        ComponentInfo info = _states[id];
                        string p = DetectComponentPath(id);
                        info.IsInstalled = !string.IsNullOrEmpty(p) && File.Exists(p);
                        info.InstalledPath = p ?? "";
                        info.Progress = 100;
                        info.Status = info.IsInstalled ? "installed" : "error";
                        if (!info.IsInstalled && string.IsNullOrEmpty(info.ErrorMessage))
                        {
                            info.ErrorMessage = "Arquivos extraídos, mas executável principal não foi encontrado.";
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (_lock)
                    {
                        ComponentInfo info = _states[id];
                        info.Status = "error";
                        info.ErrorMessage = ex.Message;
                    }
                }
                finally
                {
                    if (onFinished != null) onFinished();
                }
            });
            t.IsBackground = true;
            t.Start();
            return true;
        }

        public void StartInstallAllMissing(Action onFinished)
        {
            string[] ids = new string[] { "aria2", "7zip", "retroarch" };
            for (int i = 0; i < ids.Length; i++)
            {
                if (string.IsNullOrEmpty(DetectComponentPath(ids[i])))
                {
                    StartInstall(ids[i], onFinished);
                }
            }
        }

        private void UpdateState(string id, string status, double progress)
        {
            lock (_lock)
            {
                ComponentInfo info;
                if (_states.TryGetValue(id, out info))
                {
                    info.Status = status;
                    info.Progress = progress;
                }
            }
        }

        private string GetBinDir()
        {
            string dir = Path.Combine(SettingsStore.GetDataDirectory(), "bin");
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            return dir;
        }

        private void InstallAria2()
        {
            string url = ResolveGitHubAssetUrl(
                "https://api.github.com/repos/aria2/aria2/releases/latest",
                "win-64bit",
                ".zip",
                "https://github.com/aria2/aria2/releases/download/release-1.37.0/aria2-1.37.0-win-64bit-build1.zip"
            );

            string tempZip = Path.Combine(Path.GetTempPath(), "tilty_aria2_" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                DownloadFileWithProgress(url, tempZip, "aria2", 5, 85);
                UpdateState("aria2", "extracting", 88);

                string binDir = GetBinDir();
                string targetExe = Path.Combine(binDir, "aria2c.exe");
                bool found = false;

                using (ZipArchive arch = ZipFile.OpenRead(tempZip))
                {
                    foreach (ZipArchiveEntry entry in arch.Entries)
                    {
                        if (string.Equals(entry.Name, "aria2c.exe", StringComparison.OrdinalIgnoreCase))
                        {
                            using (Stream src = entry.Open())
                            using (FileStream dst = new FileStream(targetExe, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                src.CopyTo(dst);
                            }
                            found = true;
                            break;
                        }
                    }
                }
                if (!found) throw new Exception("aria2c.exe não encontrado dentro do pacote baixado.");
            }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            }
        }

        private void Install7Zip()
        {
            string binDir = GetBinDir();
            string temp7zr = Path.Combine(Path.GetTempPath(), "tilty_7zr_" + Guid.NewGuid().ToString("N") + ".exe");
            string tempFull = Path.Combine(Path.GetTempPath(), "tilty_7zfull_" + Guid.NewGuid().ToString("N") + ".exe");
            string extractDir = Path.Combine(Path.GetTempPath(), "tilty_7zext_" + Guid.NewGuid().ToString("N"));
            try
            {
                DownloadFileWithProgress("https://www.7-zip.org/a/7zr.exe", temp7zr, "7zip", 5, 35);
                try
                {
                    DownloadFileWithProgress("https://www.7-zip.org/a/7z2409-x64.exe", tempFull, "7zip", 35, 82);
                    UpdateState("7zip", "extracting", 86);
                    Directory.CreateDirectory(extractDir);

                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = temp7zr;
                    psi.Arguments = string.Format("x -y -o\"{0}\" \"{1}\"", extractDir, tempFull);
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    using (Process p = Process.Start(psi))
                    {
                        if (p != null) p.WaitForExit(30000);
                    }

                    string exeOut = Path.Combine(extractDir, "7z.exe");
                    string dllOut = Path.Combine(extractDir, "7z.dll");
                    if (File.Exists(exeOut))
                    {
                        File.Copy(exeOut, Path.Combine(binDir, "7z.exe"), true);
                        if (File.Exists(dllOut)) File.Copy(dllOut, Path.Combine(binDir, "7z.dll"), true);
                        return;
                    }
                }
                catch { }

                // Fallback: save standalone 7zr.exe as 7z.exe (handles .7z extraction)
                UpdateState("7zip", "extracting", 90);
                File.Copy(temp7zr, Path.Combine(binDir, "7z.exe"), true);
            }
            finally
            {
                try { if (File.Exists(temp7zr)) File.Delete(temp7zr); } catch { }
                try { if (File.Exists(tempFull)) File.Delete(tempFull); } catch { }
                try { if (Directory.Exists(extractDir)) Directory.Delete(extractDir, true); } catch { }
            }
        }

        private void InstallRetroArch()
        {
            string szPath = EmulatorManager.Find7ZipPath();
            if (string.IsNullOrEmpty(szPath) || !File.Exists(szPath))
            {
                // Auto-install 7zip first so we can extract RetroArch.7z without admin privileges
                Install7Zip();
                szPath = EmulatorManager.Find7ZipPath();
                if (string.IsNullOrEmpty(szPath) || !File.Exists(szPath))
                {
                    throw new Exception("7-Zip necessário para extrair o RetroArch portátil.");
                }
            }

            string emuRoot = Path.Combine(SettingsStore.GetDataDirectory(), "emulators");
            if (!Directory.Exists(emuRoot)) Directory.CreateDirectory(emuRoot);
            string raUrl = "https://buildbot.libretro.com/stable/1.20.0/windows/x86_64/RetroArch.7z";
            string temp7z = Path.Combine(Path.GetTempPath(), "tilty_ra_" + Guid.NewGuid().ToString("N") + ".7z");
            try
            {
                DownloadFileWithProgress(raUrl, temp7z, "retroarch", 5, 82);
                UpdateState("retroarch", "extracting", 86);

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = szPath;
                psi.Arguments = string.Format("x -y -o\"{0}\" \"{1}\"", emuRoot, temp7z);
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                using (Process p = Process.Start(psi))
                {
                    if (p == null) throw new Exception("Falha ao iniciar o extrator para o RetroArch.");
                    while (!p.WaitForExit(450))
                    {
                        double cur;
                        lock (_lock) { cur = _states["retroarch"].Progress; }
                        UpdateState("retroarch", "extracting", Math.Min(88, cur + 0.8));
                    }
                    if (p.ExitCode != 0) throw new Exception("Falha ao extrair RetroArch.7z (código " + p.ExitCode + ").");
                }

                // Pre-download default libretro cores for each retro console so Jogar works in 1 click
                string raExe = DetectComponentPath("retroarch");
                if (!string.IsNullOrEmpty(raExe))
                {
                    string[] consoles = EmulatorManager.DefaultRetroArchConsoles;
                    for (int i = 0; i < consoles.Length; i++)
                    {
                        string coreDll = EmulatorManager.GetRetroArchCoreName(consoles[i]);
                        double pct = 89.0 + (((i + 1) * 1.0 / consoles.Length) * 10.0);
                        UpdateState("retroarch", "extracting", pct);
                        try { EnsureRetroArchCore(raExe, coreDll); } catch { }
                    }
                }
            }
            finally
            {
                try { if (File.Exists(temp7z)) File.Delete(temp7z); } catch { }
            }
        }

        public static bool EnsureRetroArchCore(string retroArchExe, string coreDll)
        {
            if (string.IsNullOrEmpty(retroArchExe) || string.IsNullOrEmpty(coreDll) || !File.Exists(retroArchExe))
                return false;

            string raDir = Path.GetDirectoryName(retroArchExe) ?? "";
            string coresDir = Path.Combine(raDir, "cores");
            if (!Directory.Exists(coresDir)) Directory.CreateDirectory(coresDir);

            string targetDll = Path.Combine(coresDir, coreDll);
            if (File.Exists(targetDll)) return true;

            EnableTls12();
            string url = "https://buildbot.libretro.com/nightly/windows/x86_64/latest/" + coreDll + ".zip";
            string tempZip = Path.Combine(Path.GetTempPath(), "tilty_core_" + Guid.NewGuid().ToString("N") + ".zip");
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.UserAgent = "BibliotecaTorrentTilty/1.0";
                req.AllowAutoRedirect = true;
                req.Timeout = 25000;
                req.ReadWriteTimeout = 25000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (Stream src = resp.GetResponseStream())
                using (FileStream dst = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    src.CopyTo(dst);
                }

                using (ZipArchive arch = ZipFile.OpenRead(tempZip))
                {
                    foreach (ZipArchiveEntry entry in arch.Entries)
                    {
                        if (string.Equals(entry.Name, coreDll, StringComparison.OrdinalIgnoreCase) ||
                            entry.Name.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                        {
                            using (Stream src = entry.Open())
                            using (FileStream dst = new FileStream(targetDll, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                src.CopyTo(dst);
                            }
                            return true;
                        }
                    }
                }
            }
            catch { }
            finally
            {
                try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
            }
            return File.Exists(targetDll);
        }

        private void InstallFromGitHubArchive(string compId, string apiUrl, string mustContain, string ext, string folderName, string[] mustNotContain)
        {
            string url = ResolveGitHubAssetUrl(apiUrl, mustContain, ext, "", mustNotContain);
            if (string.IsNullOrEmpty(url) && compId == "ppsspp")
            {
                // Official PPSSPP x64 Windows portable fallback
                url = "https://www.ppsspp.org/files/1_18_1/ppsspp_win.zip";
            }
            if (string.IsNullOrEmpty(url))
            {
                throw new Exception("Não foi possível localizar o pacote oficial mais recente de " + compId + " no GitHub.");
            }

            bool is7z = url.EndsWith(".7z", StringComparison.OrdinalIgnoreCase);
            if (is7z)
            {
                string szPath = EmulatorManager.Find7ZipPath();
                if (string.IsNullOrEmpty(szPath) || !File.Exists(szPath))
                {
                    Install7Zip();
                }
            }

            string emuRoot = Path.Combine(SettingsStore.GetDataDirectory(), "emulators", folderName);
            if (!Directory.Exists(emuRoot)) Directory.CreateDirectory(emuRoot);
            string tempFile = Path.Combine(Path.GetTempPath(), "tilty_" + compId + "_" + Guid.NewGuid().ToString("N") + (is7z ? ".7z" : ".zip"));
            try
            {
                DownloadFileWithProgress(url, tempFile, compId, 5, 82);
                UpdateState(compId, "extracting", 86);

                if (is7z)
                {
                    string szPath = EmulatorManager.Find7ZipPath();
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = szPath;
                    psi.Arguments = string.Format("x -y -o\"{0}\" \"{1}\"", emuRoot, tempFile);
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    using (Process p = Process.Start(psi))
                    {
                        if (p == null) throw new Exception("Falha ao iniciar o 7-Zip para extrair " + compId + ".");
                        while (!p.WaitForExit(450))
                        {
                            double cur;
                            lock (_lock) { cur = _states[compId].Progress; }
                            UpdateState(compId, "extracting", Math.Min(97, cur + 1.0));
                        }
                        if (p.ExitCode != 0) throw new Exception("Falha ao extrair " + compId + " (código " + p.ExitCode + ").");
                    }
                }
                else
                {
                    using (ZipArchive arch = ZipFile.OpenRead(tempFile))
                    {
                        string fullRoot = Path.GetFullPath(emuRoot);
                        foreach (ZipArchiveEntry entry in arch.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            string fullOut = Path.GetFullPath(Path.Combine(emuRoot, entry.FullName));
                            if (!fullOut.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
                            string parent = Path.GetDirectoryName(fullOut);
                            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                                Directory.CreateDirectory(parent);
                            entry.ExtractToFile(fullOut, true);
                        }
                    }
                }
            }
            finally
            {
                try { if (File.Exists(tempFile)) File.Delete(tempFile); } catch { }
            }
        }

        private string ResolveGitHubAssetUrl(string apiUrl, string mustContain, string ext, string fallback)
        {
            return ResolveGitHubAssetUrl(apiUrl, mustContain, ext, fallback, null);
        }

        private string ResolveGitHubAssetUrl(string apiUrl, string mustContain, string ext, string fallback, string[] mustNotContain)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(apiUrl);
                req.UserAgent = "BibliotecaTorrentTilty/1.0";
                req.Timeout = 10000;
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                {
                    Dictionary<string, object> obj = Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    if (obj != null && obj.ContainsKey("assets"))
                    {
                        System.Collections.ArrayList assets = obj["assets"] as System.Collections.ArrayList;
                        if (assets != null)
                        {
                            foreach (object item in assets)
                            {
                                Dictionary<string, object> asset = item as Dictionary<string, object>;
                                if (asset == null) continue;
                                string name = asset.ContainsKey("name") ? asset["name"].ToString() : "";
                                string dlUrl = asset.ContainsKey("browser_download_url") ? asset["browser_download_url"].ToString() : "";
                                if (name.IndexOf(mustContain, StringComparison.OrdinalIgnoreCase) < 0 ||
                                    !name.EndsWith(ext, StringComparison.OrdinalIgnoreCase) ||
                                    string.IsNullOrEmpty(dlUrl))
                                {
                                    continue;
                                }
                                bool excluded = false;
                                if (mustNotContain != null)
                                {
                                    for (int x = 0; x < mustNotContain.Length; x++)
                                    {
                                        if (name.IndexOf(mustNotContain[x], StringComparison.OrdinalIgnoreCase) >= 0)
                                        {
                                            excluded = true;
                                            break;
                                        }
                                    }
                                }
                                if (!excluded) return dlUrl;
                            }
                        }
                    }
                }
            }
            catch { }
            return fallback;
        }

        private void DownloadFileWithProgress(string url, string destPath, string compId, double startPct, double endPct)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "BibliotecaTorrentTilty/1.0";
            req.AllowAutoRedirect = true;
            req.Proxy = null;
            req.Timeout = 30000;
            req.ReadWriteTimeout = 30000;

            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            {
                long total = resp.ContentLength;
                long downloaded = 0;
                byte[] buf = new byte[524288];

                using (Stream src = resp.GetResponseStream())
                using (FileStream dst = new FileStream(destPath, FileMode.Create, FileAccess.Write, FileShare.None))
                {
                    int r;
                    while ((r = src.Read(buf, 0, buf.Length)) > 0)
                    {
                        dst.Write(buf, 0, r);
                        downloaded += r;
                        if (total > 0)
                        {
                            double pct = startPct + ((downloaded * 1.0 / total) * (endPct - startPct));
                            UpdateState(compId, "downloading", Math.Min(endPct, pct));
                        }
                    }
                }
            }
        }

        private static void EnableTls12()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | (SecurityProtocolType)768 | ServicePointManager.SecurityProtocol;
            }
            catch { }
        }
    }
}
