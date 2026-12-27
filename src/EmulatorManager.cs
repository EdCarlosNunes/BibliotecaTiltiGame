using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace LiquidVault
{
    public class EmulatorStatus
    {
        public string ConsoleKey { get; set; }
        public string DisplayName { get; set; }
        public string ExePath { get; set; }
        public bool IsConfigured { get; set; }
        public bool AutoDetected { get; set; }
        public string SelectedCore { get; set; }
        public string DefaultCore { get; set; }
        public List<string> AvailableCores { get; set; }
    }

    public static class EmulatorManager
    {
        public static readonly string[][] ConsoleDefinitions = new string[][]
        {
            new string[] { "switch", "Nintendo Switch", "eglantine", "Ryujinx", "Eden", "Sudachi", "yuzu" },
            new string[] { "ps3", "PlayStation 3", "rpcs3" },
            new string[] { "ps2", "PlayStation 2", "pcsx2-qt", "pcsx2" },
            new string[] { "ps1", "PlayStation 1", "duckstation-qt-x64-ReleaseLTCG", "duckstation" },
            new string[] { "ps4", "PlayStation 4", "shadPS4" },
            new string[] { "psp", "PSP", "PPSSPPWindows64", "PPSSPPWindows" },
            new string[] { "xbox360", "Xbox 360", "xenia_canary", "xenia" },
            new string[] { "n64", "Nintendo 64", "Project64", "simple64", "RMG" },
            new string[] { "snes", "Super Nintendo", "snes9x-x64", "snes9x", "bsnes" },
            new string[] { "nes", "Nintendo (NES)", "Mesen", "fceux" },
            new string[] { "gba", "Game Boy Advance", "mGBA", "VisualBoyAdvance-M" },
            new string[] { "gb", "Game Boy / GBC", "mGBA", "SameBoy", "BGB" },
            new string[] { "3ds", "Nintendo 3DS", "azahar", "lime3ds", "citra-qt", "citra" },
            new string[] { "nds", "Nintendo DS", "melonDS", "DeSmuME" },
            new string[] { "wii", "Wii / GameCube", "Dolphin", "Cemu" },
            new string[] { "genesis", "Mega Drive / Sega", "blastem", "gens" },
            new string[] { "retroarch", "RetroArch (Fallback)", "retroarch" }
        };

        public static string DetectConsoleKey(string categoryName, string fileFormat)
        {
            string raw = System.Text.RegularExpressions.Regex.Replace((categoryName ?? "").ToLowerInvariant(), "\\s+", " ").Trim();
            string fmt = (fileFormat ?? "").ToLowerInvariant();
            if (raw.Contains("switch") || raw.Contains("nsw") || fmt == "nsp" || fmt == "xci" || fmt == "nsz" || fmt == "xcz") return "switch";
            if (raw.Contains("ps4") || raw.Contains("playstation 4") || raw.Contains("shadps4")) return "ps4";
            if (raw.Contains("ps3") || raw.Contains("playstation 3") || raw.Contains("rpcs3")) return "ps3";
            if (raw.Contains("ps2") || raw.Contains("playstation 2") || raw.Contains("pcsx2")) return "ps2";
            if (raw.Contains("psp") || raw.Contains("ppsspp") || fmt == "cso" || fmt == "pbp") return "psp";
            if (raw.Contains("ps1") || raw.Contains("psx") || raw.Contains("playstation 1") || raw.Equals("playstation")) return "ps1";
            if (raw.Contains("360") || raw.Contains("xenia") || fmt == "xex") return "xbox360";
            if (raw.Contains("n64") || raw.Contains("nintendo 64") || fmt == "z64" || fmt == "v64") return "n64";
            if (raw.Contains("snes") || raw.Contains("super nintendo") || raw.Contains("famicom") || fmt == "sfc" || fmt == "smc") return "snes";
            if (raw.Contains("nintendinho") || raw.Contains("(nes)") || raw.Contains("nintendo entertainment") || raw.Equals("nes") || fmt == "nes") return "nes";
            if (raw.Contains("gba") || raw.Contains("game boy advance") || raw.Contains("gameboy advance") || fmt == "gba") return "gba";
            if (raw.Contains("gbc") || raw.Contains("game boy") || raw.Contains("gameboy") || fmt == "gb" || fmt == "gbc") return "gb";
            if (raw.Contains("3ds") || raw.Contains("citra") || raw.Contains("lime3ds") || raw.Contains("azahar") || fmt == "3ds" || fmt == "cia" || fmt == "cci") return "3ds";
            if (raw.Contains("nds") || raw.Contains("nintendo ds") || fmt == "nds") return "nds";
            if (raw.Contains("wii") || raw.Contains("gamecube") || raw.Contains("dolphin") || fmt == "rvz" || fmt == "wbfs" || fmt == "gcm") return "wii";
            if (raw.Contains("mega drive") || raw.Contains("genesis") || raw.Contains("sega") || fmt == "gen" || fmt == "md") return "genesis";
            return "";
        }

        public static string Find7ZipPath()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(exeDir, "7z.exe"),
                Path.Combine(exeDir, "bin", "7z.exe"),
                Path.Combine(SettingsStore.GetDataDirectory(), "bin", "7z.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "7-Zip", "7z.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "7-Zip", "7z.exe")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return FindInPath("7z.exe") ?? "";
        }

        public static List<EmulatorStatus> GetAllStatuses(AppSettings settings)
        {
            List<EmulatorStatus> list = new List<EmulatorStatus>();
            Dictionary<string, string> configured = (settings != null && settings.EmulatorPaths != null)
                ? settings.EmulatorPaths
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < ConsoleDefinitions.Length; i++)
            {
                string[] def = ConsoleDefinitions[i];
                string key = def[0];
                string label = def[1];

                string path = "";
                bool auto = false;
                if (configured.TryGetValue(key, out path) && !string.IsNullOrEmpty(path) && File.Exists(path))
                {
                    auto = false;
                }
                else
                {
                    path = AutoDetectEmulator(def);
                    auto = !string.IsNullOrEmpty(path);
                }

                string defaultCore = GetRetroArchCoreName(key);
                List<string> coreOptions = GetRetroArchCoreOptions(key);
                // If no dedicated emulator is installed, fall back to RetroArch automatically when RetroArch has a core for this console
                if (string.IsNullOrEmpty(path) && coreOptions.Count > 0)
                {
                    string raPath = GetPathForKey("retroarch", settings);
                    if (!string.IsNullOrEmpty(raPath) && File.Exists(raPath))
                    {
                        path = raPath;
                        auto = true;
                    }
                }
                string selectedCore = defaultCore;
                if (settings != null && settings.RetroArchCoreOverrides != null)
                {
                    string ov;
                    if (settings.RetroArchCoreOverrides.TryGetValue(key, out ov) && !string.IsNullOrEmpty(ov))
                    {
                        selectedCore = ov;
                    }
                }

                list.Add(new EmulatorStatus
                {
                    ConsoleKey = key,
                    DisplayName = label,
                    ExePath = path ?? "",
                    IsConfigured = !string.IsNullOrEmpty(path) && File.Exists(path),
                    AutoDetected = auto,
                    SelectedCore = selectedCore ?? "",
                    DefaultCore = defaultCore ?? "",
                    AvailableCores = coreOptions
                });
            }
            return list;
        }

        public static string ResolveEmulatorForGame(GameItem game, AppSettings settings)
        {
            if (game == null) return "";
            string key = DetectConsoleKey(game.Category, game.FileFormat);
            if (!string.IsNullOrEmpty(key))
            {
                string direct = GetPathForKey(key, settings);
                if (!string.IsNullOrEmpty(direct)) return direct;
                // Only fall back to RetroArch for consoles that RetroArch actually supports
                if (GetRetroArchCoreOptions(key).Count == 0)
                {
                    return "";
                }
            }
            // Fallback to RetroArch if installed/configured
            return GetPathForKey("retroarch", settings);
        }

        private static string GetPathForKey(string key, AppSettings settings)
        {
            if (settings != null && settings.EmulatorPaths != null)
            {
                string p;
                if (settings.EmulatorPaths.TryGetValue(key, out p) && !string.IsNullOrEmpty(p) && File.Exists(p))
                {
                    return p;
                }
            }
            for (int i = 0; i < ConsoleDefinitions.Length; i++)
            {
                if (ConsoleDefinitions[i][0] == key)
                {
                    return AutoDetectEmulator(ConsoleDefinitions[i]);
                }
            }
            return "";
        }

        private static readonly object _cacheLock = new object();
        private static readonly Dictionary<string, string> _autoDetectCache = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static void InvalidateCache()
        {
            lock (_cacheLock)
            {
                _autoDetectCache.Clear();
            }
        }

        private static string AutoDetectEmulator(string[] def)
        {
            string key = def[0];
            lock (_cacheLock)
            {
                string cached;
                if (_autoDetectCache.TryGetValue(key, out cached))
                {
                    if (string.IsNullOrEmpty(cached) || File.Exists(cached))
                    {
                        return cached;
                    }
                }
            }

            string found = AutoDetectEmulatorUncached(def);
            lock (_cacheLock)
            {
                _autoDetectCache[key] = found ?? "";
            }
            return found ?? "";
        }

        private static string AutoDetectEmulatorUncached(string[] def)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pf = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string pf86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);

            string[] searchRoots = new string[]
            {
                Path.Combine(exeDir, "emulators"),
                Path.Combine(SettingsStore.GetDataDirectory(), "emulators"),
                @"C:\RetroArch-Win64",
                @"C:\Emulators",
                pf,
                pf86,
                Path.Combine(localApp, "Programs")
            };

            for (int n = 2; n < def.Length; n++)
            {
                string exeName = def[n] + ".exe";
                string inPath = FindInPath(exeName);
                if (!string.IsNullOrEmpty(inPath)) return inPath;

                for (int r = 0; r < searchRoots.Length; r++)
                {
                    string root = searchRoots[r];
                    if (string.IsNullOrEmpty(root) || !Directory.Exists(root)) continue;

                    string direct = Path.Combine(root, exeName);
                    if (File.Exists(direct)) return direct;

                    string sub = Path.Combine(root, def[n], exeName);
                    if (File.Exists(sub)) return sub;

                    if (def[n].Equals("retroarch", StringComparison.OrdinalIgnoreCase))
                    {
                        string win64Sub = Path.Combine(root, "RetroArch-Win64", exeName);
                        if (File.Exists(win64Sub)) return win64Sub;
                    }

                    // Shallow recursive search (max depth 3) ONLY inside our own emulators\ folders
                    if (r <= 1)
                    {
                        string nested = FindFileShallow(root, exeName, 3);
                        if (!string.IsNullOrEmpty(nested)) return nested;
                    }
                }
            }
            return "";
        }

        private static string FindFileShallow(string dir, string targetFileName, int maxDepth)
        {
            if (maxDepth < 0 || string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
            try
            {
                string direct = Path.Combine(dir, targetFileName);
                if (File.Exists(direct)) return direct;
                if (maxDepth == 0) return null;

                string[] subDirs = Directory.GetDirectories(dir);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    string dName = Path.GetFileName(subDirs[i]).ToLowerInvariant();
                    // Skip huge asset folders that never hold the emulator executable
                    if (dName == "assets" || dName == "shaders" || dName == "overlays" || dName == "autoconfig" ||
                        dName == "cheats" || dName == "cores" || dName == "database" || dName == "info" ||
                        dName == "bios" || dName == "firmware" || dName == "system" || dName == "saves")
                    {
                        continue;
                    }
                    string found = FindFileShallow(subDirs[i], targetFileName, maxDepth - 1);
                    if (!string.IsNullOrEmpty(found)) return found;
                }
            }
            catch { }
            return null;
        }

        public static string GetSupportFolder(string key, AppSettings settings)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            if (key == "switch_keys" || key == "switch")
            {
                return Path.Combine(appData, "Ryujinx", "system");
            }
            if (key == "switch_fw")
            {
                return Path.Combine(SettingsStore.GetDataDirectory(), "firmware", "switch");
            }

            string emuKey = key == "ps3" || key == "ps2" || key == "ps1" || key == "retroarch" ? key : "";
            string exe = !string.IsNullOrEmpty(emuKey) ? GetPathForKey(emuKey, settings) : "";
            string baseDir = !string.IsNullOrEmpty(exe) ? (Path.GetDirectoryName(exe) ?? "") : "";
            if (key == "ps2")
            {
                return !string.IsNullOrEmpty(baseDir) ? Path.Combine(baseDir, "bios") : Path.Combine(SettingsStore.GetDataDirectory(), "emulators", "pcsx2-qt", "bios");
            }
            if (key == "ps1")
            {
                return !string.IsNullOrEmpty(baseDir) ? Path.Combine(baseDir, "bios") : Path.Combine(SettingsStore.GetDataDirectory(), "emulators", "duckstation-qt-x64-ReleaseLTCG", "bios");
            }
            if (key == "ps3")
            {
                return !string.IsNullOrEmpty(baseDir) ? Path.Combine(baseDir, "firmware") : Path.Combine(SettingsStore.GetDataDirectory(), "emulators", "rpcs3", "firmware");
            }
            if (key == "retroarch")
            {
                return !string.IsNullOrEmpty(baseDir) ? Path.Combine(baseDir, "system") : Path.Combine(SettingsStore.GetDataDirectory(), "emulators", "RetroArch-Win64", "system");
            }
            return "";
        }

        public static void ConfigurePs2BiosIni(string biosDir, AppSettings settings)
        {
            try
            {
                if (string.IsNullOrEmpty(biosDir) || !Directory.Exists(biosDir)) return;
                string[] bins = Directory.GetFiles(biosDir, "*.bin", SearchOption.TopDirectoryOnly);
                string bestBios = "";
                for (int i = 0; i < bins.Length; i++)
                {
                    FileInfo fi = new FileInfo(bins[i]);
                    if (fi.Length < 2 * 1024 * 1024) continue;
                    string fn = fi.Name;
                    if (string.IsNullOrEmpty(bestBios) || fn.IndexOf("USA", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        bestBios = fn;
                        if (fn.IndexOf("USA", StringComparison.OrdinalIgnoreCase) >= 0) break;
                    }
                }
                if (string.IsNullOrEmpty(bestBios)) return;

                List<string> iniPaths = new List<string>();
                iniPaths.Add(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "inis", "PCSX2.ini"));
                string ps2Exe = GetPathForKey("ps2", settings);
                if (!string.IsNullOrEmpty(ps2Exe) && File.Exists(ps2Exe))
                {
                    iniPaths.Add(Path.Combine(Path.GetDirectoryName(ps2Exe) ?? "", "inis", "PCSX2.ini"));
                }

                for (int i = 0; i < iniPaths.Count; i++)
                {
                    string iniPath = iniPaths[i];
                    string iniDir = Path.GetDirectoryName(iniPath) ?? "";
                    if (!Directory.Exists(iniDir)) Directory.CreateDirectory(iniDir);
                    if (!File.Exists(iniPath))
                    {
                        File.WriteAllText(iniPath,
                            "[UI]\r\nSetupWizardIncomplete = false\r\n\r\n[Folders]\r\nBios = " + biosDir +
                            "\r\n\r\n[Filenames]\r\nBIOS = " + bestBios + "\r\n",
                            System.Text.Encoding.UTF8);
                        continue;
                    }

                    string[] lines = File.ReadAllLines(iniPath, System.Text.Encoding.UTF8);
                    List<string> outLines = new List<string>();
                    string section = "";
                    bool wroteBiosFolder = false;
                    bool wroteBiosFile = false;
                    for (int l = 0; l < lines.Length; l++)
                    {
                        string line = lines[l];
                        string trimmed = line.Trim();
                        if (trimmed.StartsWith("[") && trimmed.EndsWith("]"))
                        {
                            if (section.Equals("Folders", StringComparison.OrdinalIgnoreCase) && !wroteBiosFolder)
                            {
                                outLines.Add("Bios = " + biosDir);
                                wroteBiosFolder = true;
                            }
                            if (section.Equals("Filenames", StringComparison.OrdinalIgnoreCase) && !wroteBiosFile)
                            {
                                outLines.Add("BIOS = " + bestBios);
                                wroteBiosFile = true;
                            }
                            section = trimmed.Substring(1, trimmed.Length - 2).Trim();
                            outLines.Add(line);
                            continue;
                        }
                        if (section.Equals("Folders", StringComparison.OrdinalIgnoreCase) && trimmed.StartsWith("Bios", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("="))
                        {
                            outLines.Add("Bios = " + biosDir);
                            wroteBiosFolder = true;
                            continue;
                        }
                        if (section.Equals("Filenames", StringComparison.OrdinalIgnoreCase) && trimmed.StartsWith("BIOS", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("="))
                        {
                            outLines.Add("BIOS = " + bestBios);
                            wroteBiosFile = true;
                            continue;
                        }
                        if (section.Equals("UI", StringComparison.OrdinalIgnoreCase) && trimmed.StartsWith("SetupWizardIncomplete", StringComparison.OrdinalIgnoreCase) && trimmed.Contains("="))
                        {
                            outLines.Add("SetupWizardIncomplete = false");
                            continue;
                        }
                        outLines.Add(line);
                    }
                    if (!wroteBiosFolder)
                    {
                        outLines.Add("[Folders]");
                        outLines.Add("Bios = " + biosDir);
                    }
                    if (!wroteBiosFile)
                    {
                        outLines.Add("[Filenames]");
                        outLines.Add("BIOS = " + bestBios);
                    }
                    File.WriteAllLines(iniPath, outLines.ToArray(), System.Text.Encoding.UTF8);
                }
            }
            catch { }
        }

        public static int CountSupportFiles(string folder)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return 0;
            try
            {
                return Directory.GetFiles(folder, "*.*", SearchOption.TopDirectoryOnly).Length;
            }
            catch { return 0; }
        }

        private static string FindInPath(string exeName)
        {
            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = pathEnv.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string d = parts[i].Trim();
                if (string.IsNullOrEmpty(d)) continue;
                try
                {
                    string candidate = Path.Combine(d, exeName);
                    if (File.Exists(candidate)) return candidate;
                }
                catch { }
            }
            return null;
        }

        public static readonly string[] DefaultRetroArchConsoles = new string[]
        {
            "gba", "gb", "snes", "nes", "n64", "ps1", "ps2", "psp", "nds", "3ds", "wii", "genesis"
        };

        public static List<string> GetRetroArchCoreOptions(string consoleKey)
        {
            List<string> opts = new List<string>();
            if (consoleKey == "gba") { opts.Add("mgba_libretro.dll"); opts.Add("vba_next_libretro.dll"); opts.Add("vbam_libretro.dll"); }
            else if (consoleKey == "gb") { opts.Add("gambatte_libretro.dll"); opts.Add("sameboy_libretro.dll"); opts.Add("mgba_libretro.dll"); }
            else if (consoleKey == "snes") { opts.Add("snes9x_libretro.dll"); opts.Add("bsnes_libretro.dll"); opts.Add("snes9x2010_libretro.dll"); }
            else if (consoleKey == "nes") { opts.Add("mesen_libretro.dll"); opts.Add("fceumm_libretro.dll"); opts.Add("nestopia_libretro.dll"); }
            else if (consoleKey == "n64") { opts.Add("mupen64plus_next_libretro.dll"); opts.Add("parallel_n64_libretro.dll"); }
            else if (consoleKey == "ps1") { opts.Add("swanstation_libretro.dll"); opts.Add("pcsx_rearmed_libretro.dll"); opts.Add("mednafen_psx_hw_libretro.dll"); }
            else if (consoleKey == "ps2") { opts.Add("lrps2_libretro.dll"); opts.Add("pcsx2_libretro.dll"); }
            else if (consoleKey == "psp") { opts.Add("ppsspp_libretro.dll"); }
            else if (consoleKey == "nds") { opts.Add("melonds_libretro.dll"); opts.Add("desmume_libretro.dll"); }
            else if (consoleKey == "3ds") { opts.Add("citra_libretro.dll"); }
            else if (consoleKey == "wii") { opts.Add("dolphin_libretro.dll"); }
            else if (consoleKey == "genesis") { opts.Add("genesis_plus_gx_libretro.dll"); opts.Add("picodrive_libretro.dll"); }
            return opts;
        }

        public static string GetRetroArchCoreName(string consoleKey)
        {
            List<string> opts = GetRetroArchCoreOptions(consoleKey);
            return opts.Count > 0 ? opts[0] : "";
        }

        public static string GetSelectedRetroArchCore(string consoleKey, AppSettings settings)
        {
            if (settings != null && settings.RetroArchCoreOverrides != null && !string.IsNullOrEmpty(consoleKey))
            {
                string ov;
                if (settings.RetroArchCoreOverrides.TryGetValue(consoleKey, out ov) && !string.IsNullOrEmpty(ov))
                {
                    return ov;
                }
            }
            return GetRetroArchCoreName(consoleKey);
        }

        public static bool LaunchWithEmulator(string emulatorExe, string gamePath, out string error)
        {
            return LaunchWithEmulator(emulatorExe, gamePath, "", "", out error);
        }

        public static bool LaunchWithEmulator(string emulatorExe, string gamePath, string consoleKey, out string error)
        {
            return LaunchWithEmulator(emulatorExe, gamePath, consoleKey, "", out error);
        }

        public static bool LaunchWithEmulator(string emulatorExe, string gamePath, string consoleKey, string coreOverride, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(emulatorExe) || !File.Exists(emulatorExe))
            {
                if (string.Equals(consoleKey, "switch", StringComparison.OrdinalIgnoreCase))
                {
                    error = "Emulador de Nintendo Switch (Eglantine, Eden, Ryujinx ou Yuzu) nao encontrado. Configure o executavel em Configuracoes > Emuladores.";
                }
                else
                {
                    error = "Emulador nao configurado para este console. Baixe o RetroArch na aba Downloads ou configure em Configuracoes > Emuladores.";
                }
                return false;
            }
            if (string.IsNullOrEmpty(gamePath) || !File.Exists(gamePath))
            {
                error = "Arquivo do jogo nao encontrado.";
                return false;
            }

            try
            {
                string emuDir = Path.GetDirectoryName(emulatorExe) ?? "";
                string exeLower = (Path.GetFileName(emulatorExe) ?? "").ToLowerInvariant();
                string args = "\"" + gamePath + "\"";
                if (exeLower.Contains("retroarch"))
                {
                    string coreDll = !string.IsNullOrEmpty(coreOverride) ? coreOverride : GetRetroArchCoreName(consoleKey);
                    if (!string.IsNullOrEmpty(coreDll))
                    {
                        string corePath = Path.Combine(emuDir, "cores", coreDll);
                        if (File.Exists(corePath))
                        {
                            args = string.Format("-f -L \"{0}\" \"{1}\"", corePath, gamePath);
                        }
                        else
                        {
                            args = string.Format("-f \"{0}\"", gamePath);
                        }
                    }
                    else
                    {
                        args = string.Format("-f \"{0}\"", gamePath);
                    }
                }
                else if (exeLower.Contains("ppsspp"))
                {
                    args = string.Format("\"{0}\" --fullscreen", gamePath);
                }
                else if (exeLower.Contains("pcsx2"))
                {
                    args = string.Format("-fullscreen -- \"{0}\"", gamePath);
                }
                else if (exeLower.Contains("duckstation"))
                {
                    args = string.Format("-fullscreen -- \"{0}\"", gamePath);
                }
                else if (exeLower.Contains("rpcs3"))
                {
                    args = string.Format("--fullscreen \"{0}\"", gamePath);
                }
                else if (exeLower.Contains("xenia"))
                {
                    args = string.Format("\"{0}\" --fullscreen", gamePath);
                }
                else if (exeLower.Contains("ryujinx"))
                {
                    args = string.Format("-f \"{0}\"", gamePath);
                }
                else if (exeLower.Contains("eglantine") || exeLower.Contains("yuzu") || exeLower.Contains("eden") || exeLower.Contains("sudachi"))
                {
                    args = string.Format("-f -g \"{0}\"", gamePath);
                }
                else if (exeLower.Contains("azahar") || exeLower.Contains("lime3ds") || exeLower.Contains("citra"))
                {
                    args = string.Format("-f \"{0}\"", gamePath);
                }
                else if (exeLower.Contains("dolphin"))
                {
                    args = string.Format("-b -e \"{0}\"", gamePath);
                }

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = emulatorExe;
                psi.Arguments = args;
                psi.WorkingDirectory = emuDir;
                psi.UseShellExecute = true;
                Process proc = Process.Start(psi);
                if (proc == null)
                {
                    error = "Nao foi possivel iniciar o emulador (" + Path.GetFileName(emulatorExe) + ").";
                    return false;
                }
                try
                {
                    if (proc.WaitForExit(1200) && proc.ExitCode != 0)
                    {
                        error = string.Format("O emulador {0} fechou imediatamente (codigo {1}). Verifique se as Keys/Firmware/BIOS estao instaladas e se o arquivo do jogo e valido.",
                            Path.GetFileName(emulatorExe), proc.ExitCode);
                        return false;
                    }
                }
                catch { }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static void SyncSwitchSupportToEmulator(string emulatorExe, AppSettings settings)
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string emuDir = !string.IsNullOrEmpty(emulatorExe) && File.Exists(emulatorExe) ? (Path.GetDirectoryName(emulatorExe) ?? "") : "";
            string exeLower = !string.IsNullOrEmpty(emulatorExe) ? (Path.GetFileName(emulatorExe) ?? "").ToLowerInvariant() : "";

            // 1. Collect all available *.keys files across known locations (most recent wins per filename)
            List<string> keySources = new List<string>
            {
                GetSupportFolder("switch_keys", settings),
                Path.Combine(SettingsStore.GetDataDirectory(), "keys", "switch"),
                Path.Combine(userProf, ".switch"),
                Path.Combine(appData, "eglantine", "keys"),
                Path.Combine(appData, "eden", "keys"),
                Path.Combine(appData, "yuzu", "keys"),
                Path.Combine(appData, "sudachi", "keys")
            };
            if (!string.IsNullOrEmpty(emuDir))
            {
                keySources.Add(Path.Combine(emuDir, "user", "keys"));
                keySources.Add(Path.Combine(emuDir, "portable", "system"));
            }

            Dictionary<string, string> bestKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < keySources.Count; i++)
            {
                string dir = keySources[i];
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) continue;
                try
                {
                    string[] files = Directory.GetFiles(dir, "*.keys", SearchOption.TopDirectoryOnly);
                    for (int f = 0; f < files.Length; f++)
                    {
                        string name = Path.GetFileName(files[f]);
                        if (string.IsNullOrEmpty(name)) continue;
                        string existing;
                        if (!bestKeys.TryGetValue(name, out existing))
                        {
                            bestKeys[name] = files[f];
                        }
                        else
                        {
                            FileInfo fiNew = new FileInfo(files[f]);
                            FileInfo fiOld = new FileInfo(existing);
                            if (fiNew.LastWriteTimeUtc > fiOld.LastWriteTimeUtc)
                            {
                                bestKeys[name] = files[f];
                            }
                        }
                    }
                }
                catch { }
            }

            if (bestKeys.Count > 0)
            {
                List<string> keyTargets = new List<string>
                {
                    Path.Combine(userProf, ".switch"),
                    Path.Combine(appData, "Ryujinx", "system"),
                    Path.Combine(appData, "eglantine", "keys"),
                    Path.Combine(appData, "eden", "keys"),
                    Path.Combine(appData, "yuzu", "keys"),
                    Path.Combine(appData, "sudachi", "keys")
                };
                if (!string.IsNullOrEmpty(emuDir))
                {
                    if (exeLower.Contains("ryujinx"))
                    {
                        if (Directory.Exists(Path.Combine(emuDir, "portable")))
                            keyTargets.Add(Path.Combine(emuDir, "portable", "system"));
                    }
                    else if (Directory.Exists(Path.Combine(emuDir, "user")))
                    {
                        keyTargets.Add(Path.Combine(emuDir, "user", "keys"));
                    }
                }

                foreach (KeyValuePair<string, string> kv in bestKeys)
                {
                    for (int t = 0; t < keyTargets.Count; t++)
                    {
                        try
                        {
                            Directory.CreateDirectory(keyTargets[t]);
                            string dest = Path.Combine(keyTargets[t], kv.Key);
                            if (!string.Equals(Path.GetFullPath(kv.Value), Path.GetFullPath(dest), StringComparison.OrdinalIgnoreCase))
                            {
                                File.Copy(kv.Value, dest, true);
                            }
                        }
                        catch { }
                    }
                }
            }

            // 2. Extract Switch Firmware (.zip) into Yuzu/Eden/Eglantine/Sudachi registered NAND if needed
            string fwDir = GetSupportFolder("switch_fw", settings);
            if (!string.IsNullOrEmpty(fwDir) && Directory.Exists(fwDir))
            {
                string newestZip = "";
                DateTime newestTime = DateTime.MinValue;
                try
                {
                    string[] zips = Directory.GetFiles(fwDir, "*.zip", SearchOption.TopDirectoryOnly);
                    for (int z = 0; z < zips.Length; z++)
                    {
                        DateTime wt = File.GetLastWriteTimeUtc(zips[z]);
                        if (wt > newestTime)
                        {
                            newestTime = wt;
                            newestZip = zips[z];
                        }
                    }
                }
                catch { }

                if (!string.IsNullOrEmpty(newestZip) && File.Exists(newestZip))
                {
                    FileInfo zInfo = new FileInfo(newestZip);
                    string sig = Path.GetFileName(newestZip) + "|" + zInfo.Length + "|" + zInfo.LastWriteTimeUtc.Ticks;

                    List<string> nandTargets = new List<string>
                    {
                        Path.Combine(appData, "eglantine", "nand", "system", "Contents", "registered"),
                        Path.Combine(appData, "eden", "nand", "system", "Contents", "registered"),
                        Path.Combine(appData, "yuzu", "nand", "system", "Contents", "registered"),
                        Path.Combine(appData, "sudachi", "nand", "system", "Contents", "registered")
                    };
                    if (!string.IsNullOrEmpty(emuDir) && !exeLower.Contains("ryujinx") && Directory.Exists(Path.Combine(emuDir, "user")))
                    {
                        nandTargets.Add(Path.Combine(emuDir, "user", "nand", "system", "Contents", "registered"));
                    }

                    List<string> dirsToExtract = new List<string>();
                    for (int n = 0; n < nandTargets.Count; n++)
                    {
                        try
                        {
                            string dir = nandTargets[n];
                            string sigFile = Path.Combine(dir, ".tilty_fw_sig.txt");
                            bool alreadySynced = false;
                            if (Directory.Exists(dir) && File.Exists(sigFile))
                            {
                                string oldSig = File.ReadAllText(sigFile, Encoding.UTF8).Trim();
                                if (oldSig == sig && Directory.GetFiles(dir, "*.nca", SearchOption.TopDirectoryOnly).Length > 0)
                                {
                                    alreadySynced = true;
                                }
                            }
                            if (!alreadySynced) dirsToExtract.Add(dir);
                        }
                        catch { }
                    }

                    if (dirsToExtract.Count > 0)
                    {
                        try
                        {
                            using (ZipArchive arch = ZipFile.OpenRead(newestZip))
                            {
                                for (int n = 0; n < dirsToExtract.Count; n++)
                                {
                                    string targetNand = dirsToExtract[n];
                                    try
                                    {
                                        Directory.CreateDirectory(targetNand);
                                        foreach (ZipArchiveEntry entry in arch.Entries)
                                        {
                                            if (string.IsNullOrEmpty(entry.Name)) continue;
                                            string outF = Path.Combine(targetNand, entry.Name);
                                            entry.ExtractToFile(outF, true);
                                        }
                                        File.WriteAllText(Path.Combine(targetNand, ".tilty_fw_sig.txt"), sig, Encoding.UTF8);
                                    }
                                    catch { }
                                }
                            }
                        }
                        catch { }
                    }
                }
            }
        }

        public static void EnsureSwitchGameDirInQtConfig(string emulatorExe, string gamesFolder)
        {
            if (string.IsNullOrEmpty(emulatorExe) || string.IsNullOrEmpty(gamesFolder) || !Directory.Exists(gamesFolder))
                return;

            string exeName = (Path.GetFileNameWithoutExtension(emulatorExe) ?? "").ToLowerInvariant();
            string emuName = "eglantine";
            if (exeName.Contains("yuzu")) emuName = "yuzu";
            else if (exeName.Contains("eden")) emuName = "eden";
            else if (exeName.Contains("sudachi")) emuName = "sudachi";
            else if (!exeName.Contains("eglantine")) return;

            string emuDir = Path.GetDirectoryName(emulatorExe) ?? "";
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            List<string> cfgFiles = new List<string>();
            if (!string.IsNullOrEmpty(emuDir) && Directory.Exists(Path.Combine(emuDir, "user")))
            {
                cfgFiles.Add(Path.Combine(emuDir, "user", "config", "qt-config.ini"));
            }
            cfgFiles.Add(Path.Combine(appData, emuName, "config", "qt-config.ini"));

            string qtPath = Path.GetFullPath(gamesFolder).Replace('\\', '/');

            for (int c = 0; c < cfgFiles.Count; c++)
            {
                try
                {
                    string iniPath = cfgFiles[c];
                    string cfgDir = Path.GetDirectoryName(iniPath);
                    if (!string.IsNullOrEmpty(cfgDir) && !Directory.Exists(cfgDir))
                        Directory.CreateDirectory(cfgDir);

                    List<string> lines = File.Exists(iniPath)
                        ? new List<string>(File.ReadAllLines(iniPath))
                        : new List<string>();

                    bool alreadyHasPath = false;
                    int currentSize = 0;
                    int sizeLineIdx = -1;
                    int uiHeaderIdx = -1;

                    for (int i = 0; i < lines.Count; i++)
                    {
                        string trimmed = lines[i].Trim();
                        if (string.Equals(trimmed, "[UI]", StringComparison.OrdinalIgnoreCase))
                        {
                            uiHeaderIdx = i;
                        }
                        if (trimmed.StartsWith("Paths\\gamedirs\\size=", StringComparison.OrdinalIgnoreCase))
                        {
                            sizeLineIdx = i;
                            int.TryParse(trimmed.Substring("Paths\\gamedirs\\size=".Length), out currentSize);
                        }
                        if (trimmed.IndexOf(qtPath, StringComparison.OrdinalIgnoreCase) >= 0)
                        {
                            alreadyHasPath = true;
                        }
                    }

                    if (alreadyHasPath) continue;

                    int newIdx = currentSize + 1;
                    List<string> addLines = new List<string>
                    {
                        string.Format("Paths\\gamedirs\\{0}\\deep_scan=true", newIdx),
                        string.Format("Paths\\gamedirs\\{0}\\expanded=true", newIdx),
                        string.Format("Paths\\gamedirs\\{0}\\path={1}", newIdx, qtPath)
                    };

                    if (sizeLineIdx >= 0)
                    {
                        lines[sizeLineIdx] = "Paths\\gamedirs\\size=" + newIdx;
                        lines.InsertRange(sizeLineIdx + 1, addLines);
                    }
                    else if (uiHeaderIdx >= 0)
                    {
                        lines.Insert(uiHeaderIdx + 1, "Paths\\gamedirs\\size=" + newIdx);
                        lines.InsertRange(uiHeaderIdx + 2, addLines);
                    }
                    else
                    {
                        lines.Add("[UI]");
                        lines.Add("Paths\\gamedirs\\size=" + newIdx);
                        lines.AddRange(addLines);
                    }

                    File.WriteAllLines(iniPath, lines.ToArray());
                }
                catch { }
            }
        }
    }
}
