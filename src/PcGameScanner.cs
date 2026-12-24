using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;
using System.Xml;
using Microsoft.Win32;

namespace LiquidVault
{
    public static class PcGameScanner
    {
        private static readonly string[] ImageExts = new string[] { ".jpg", ".jpeg", ".png", ".webp" };

        private static readonly HashSet<string> IgnoredSteamAppIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "228980",  // Steamworks Common Redistributables
            "250820",  // SteamVR
            "1070560", // Steam Linux Runtime
            "1391110", // Steam Linux Runtime - Soldier
            "1628350", // Steam Linux Runtime - Sniper
            "1493710", // Proton Experimental
            "2180100", // Proton Hotfix
            "1826330", // Proton EasyAntiCheat Runtime
            "1161040", // Proton BattlEye Runtime
            "480"      // Spacewar
        };

        private static readonly string[] IgnoredExeTokens = new string[]
        {
            "unins", "setup", "install", "redist", "vcredist", "dxsetup", "dotnet",
            "crashhandler", "crashreport", "unitycrashhandler", "ueprereq", "easyanticheat",
            "battleye", "pbsvc", "punkbuster", "launcher_helper", "updater", "patcher",
            "configurator", "settings", "benchmark", "dedicatedserver", "server"
        };

        private static string _cachedSteamRoot = null;

        public static List<InstalledGameItem> ScanAll(AppSettings settings)
        {
            List<InstalledGameItem> raw = new List<InstalledGameItem>();

            try { ScanSteam(raw); } catch { }
            try { ScanEpic(raw); } catch { }
            try { ScanXbox(raw); } catch { }
            try { ScanGog(raw); } catch { }
            try { ScanUbisoft(raw); } catch { }
            try { ScanEa(raw); } catch { }
            try { ScanRiot(raw); } catch { }
            if (settings != null)
            {
                try { ScanCustomFolders(raw, settings.PcGameFolders); } catch { }
                try { AddManualGames(raw, settings.PcManualGames); } catch { }
            }

            Dictionary<string, InstalledGameItem> byId = new Dictionary<string, InstalledGameItem>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> hidden = new HashSet<string>(settings != null && settings.PcHiddenIds != null ? settings.PcHiddenIds : new List<string>(), StringComparer.OrdinalIgnoreCase);
            HashSet<string> favorites = new HashSet<string>(settings != null && settings.PcFavoriteIds != null ? settings.PcFavoriteIds : new List<string>(), StringComparer.OrdinalIgnoreCase);
            CoverOverrideMap overrides = SettingsStore.LoadCoverOverrides();

            for (int i = 0; i < raw.Count; i++)
            {
                InstalledGameItem g = raw[i];
                if (string.IsNullOrEmpty(g.Id) || string.IsNullOrEmpty(g.Name)) continue;
                if (hidden.Contains(g.Id)) continue;
                if (byId.ContainsKey(g.Id)) continue;

                g.SafeId = "pc_" + LibraryScanner.MakeId(g.Id);
                g.OriginalName = g.Name;
                g.OsLabel = "Windows";

                if (settings != null && settings.PcCustomNames != null)
                {
                    string customName;
                    if (settings.PcCustomNames.TryGetValue(g.Id, out customName) && !string.IsNullOrEmpty(customName))
                    {
                        g.Name = customName;
                    }
                }

                g.IsFavorite = favorites.Contains(g.Id);
                if (settings != null && settings.PcLastPlayedTicks != null)
                {
                    long ticks;
                    if (settings.PcLastPlayedTicks.TryGetValue(g.Id, out ticks))
                    {
                        g.LastPlayedTicks = ticks;
                    }
                }

                ResolveCover(g, overrides);
                byId[g.Id] = g;
            }

            return new List<InstalledGameItem>(byId.Values);
        }

        public static void ResolveCover(InstalledGameItem g, CoverOverrideMap overrides)
        {
            if (g == null) return;
            string path = FindCoverFilePath(g, overrides);
            if (!string.IsNullOrEmpty(path) && File.Exists(path))
            {
                g.HasCover = true;
                g.CoverUrl = "/api/pc-cover?id=" + Uri.EscapeDataString(g.SafeId) + "&t=" + File.GetLastWriteTimeUtc(path).Ticks;
            }
            else
            {
                g.HasCover = false;
                g.CoverUrl = "";
            }
        }

        public static string FindCoverFilePath(InstalledGameItem g, CoverOverrideMap overrides)
        {
            if (g == null) return null;

            // 1. Explicit override in covers_map.json
            string mappedFile;
            if (overrides != null && overrides.Covers != null && overrides.Covers.TryGetValue(g.SafeId, out mappedFile))
            {
                if (File.Exists(mappedFile)) return mappedFile;
            }

            // 2. Cached cover in covers directory
            string coversDir = SettingsStore.GetCoversDirectory();
            for (int i = 0; i < ImageExts.Length; i++)
            {
                string cached = Path.Combine(coversDir, g.SafeId + ImageExts[i]);
                if (File.Exists(cached)) return cached;
            }

            // 3. Steam local librarycache (vertical 600x900)
            if (string.Equals(g.Platform, "Steam", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(g.AppId))
            {
                string steamRoot = GetSteamRootCached();
                if (!string.IsNullOrEmpty(steamRoot))
                {
                    string cacheDir = Path.Combine(steamRoot, "appcache", "librarycache");
                    if (Directory.Exists(cacheDir))
                    {
                        string appDir = Path.Combine(cacheDir, g.AppId);
                        string[] direct = new string[]
                        {
                            Path.Combine(appDir, "library_600x900.jpg"),
                            Path.Combine(appDir, "library_600x900_2x.jpg"),
                            Path.Combine(appDir, "library_capsule.jpg"),
                            Path.Combine(cacheDir, g.AppId + "_library_600x900.jpg"),
                            Path.Combine(cacheDir, g.AppId + "_library_capsule.jpg")
                        };
                        for (int i = 0; i < direct.Length; i++)
                        {
                            if (File.Exists(direct[i])) return direct[i];
                        }
                    }
                }
            }

            // 4. Local cover image inside InstallDir
            if (!string.IsNullOrEmpty(g.InstallDir) && Directory.Exists(g.InstallDir))
            {
                string[] common = new string[] { "cover", "poster", "folder", "boxart" };
                for (int c = 0; c < common.Length; c++)
                {
                    for (int i = 0; i < ImageExts.Length; i++)
                    {
                        string p = Path.Combine(g.InstallDir, common[c] + ImageExts[i]);
                        if (File.Exists(p)) return p;
                    }
                }
            }

            return null;
        }

        private static string GetSteamRootCached()
        {
            if (_cachedSteamRoot == null)
            {
                _cachedSteamRoot = GetSteamRoot() ?? "";
            }
            return _cachedSteamRoot;
        }

        public static string GetSteamRoot()
        {
            List<string> candidates = new List<string>();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("SteamPath");
                        if (v != null) candidates.Add(v.ToString().Replace('/', '\\'));
                    }
                }
            }
            catch { }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\WOW6432Node\Valve\Steam"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("InstallPath");
                        if (v != null) candidates.Add(v.ToString());
                    }
                }
            }
            catch { }
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Valve\Steam"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("InstallPath");
                        if (v != null) candidates.Add(v.ToString());
                    }
                }
            }
            catch { }

            candidates.Add(@"C:\Program Files (x86)\Steam");
            candidates.Add(@"C:\Program Files\Steam");

            for (int i = 0; i < candidates.Count; i++)
            {
                string p = candidates[i];
                if (!string.IsNullOrEmpty(p) && Directory.Exists(Path.Combine(p, "steamapps")))
                {
                    return p;
                }
            }
            return "";
        }

        private static void ScanSteam(List<InstalledGameItem> list)
        {
            string steamRoot = GetSteamRoot();
            if (string.IsNullOrEmpty(steamRoot)) return;

            HashSet<string> libraries = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            libraries.Add(steamRoot);

            string libVdf = Path.Combine(steamRoot, "steamapps", "libraryfolders.vdf");
            if (File.Exists(libVdf))
            {
                string content = File.ReadAllText(libVdf, Encoding.UTF8);
                MatchCollection matches = Regex.Matches(content, "\"path\"\\s+\"([^\"]+)\"", RegexOptions.IgnoreCase);
                for (int i = 0; i < matches.Count; i++)
                {
                    string rawPath = matches[i].Groups[1].Value.Replace("\\\\", "\\").Trim();
                    if (!string.IsNullOrEmpty(rawPath) && Directory.Exists(rawPath))
                    {
                        libraries.Add(rawPath);
                    }
                }
            }

            foreach (string lib in libraries)
            {
                string steamapps = Path.Combine(lib, "steamapps");
                if (!Directory.Exists(steamapps)) continue;

                string[] acfs = Directory.GetFiles(steamapps, "appmanifest_*.acf");
                for (int i = 0; i < acfs.Length; i++)
                {
                    try
                    {
                        string text = File.ReadAllText(acfs[i], Encoding.UTF8);
                        string appId = ExtractVdfValue(text, "appid");
                        string name = ExtractVdfValue(text, "name");
                        string installDirName = ExtractVdfValue(text, "installdir");

                        if (string.IsNullOrEmpty(appId) || string.IsNullOrEmpty(name)) continue;
                        if (IgnoredSteamAppIds.Contains(appId)) continue;
                        if (IsIgnoredSteamToolName(name)) continue;

                        string fullInstallDir = !string.IsNullOrEmpty(installDirName)
                            ? Path.Combine(steamapps, "common", installDirName)
                            : "";

                        if (!string.IsNullOrEmpty(fullInstallDir) && !Directory.Exists(fullInstallDir))
                        {
                            continue;
                        }

                        InstalledGameItem g = new InstalledGameItem();
                        g.Id = "steam:" + appId;
                        g.AppId = appId;
                        g.Name = name;
                        g.Platform = "Steam";
                        g.LaunchCommand = "steam://rungameid/" + appId;
                        g.InstallDir = fullInstallDir;
                        g.ExePath = FindBestExeInFolder(fullInstallDir, name);
                        list.Add(g);
                    }
                    catch { }
                }
            }

            string userDataDir = Path.Combine(steamRoot, "userdata");
            if (Directory.Exists(userDataDir))
            {
                string[] userDirs = Directory.GetDirectories(userDataDir);
                for (int i = 0; i < userDirs.Length; i++)
                {
                    string scPath = Path.Combine(userDirs[i], "config", "shortcuts.vdf");
                    if (File.Exists(scPath))
                    {
                        try { ParseSteamShortcutsVdf(scPath, list); } catch { }
                    }
                }
            }
        }

        private static bool IsIgnoredSteamToolName(string name)
        {
            string lower = name.ToLowerInvariant();
            if (lower.StartsWith("proton ") || lower.Contains("steam linux runtime") ||
                lower.Contains("steamworks common") || lower.Contains("redistributable") ||
                lower.EndsWith(" soundtrack") || lower.EndsWith(" - soundtrack") ||
                lower.EndsWith(" dedicated server") || lower.Contains("mod tools") ||
                lower.Contains("lossless scaling") || lower.Contains("wallpaper engine") ||
                lower.Contains("borderless gaming") || lower.Contains("3dmark") ||
                lower.Contains("pcmark") || lower.Contains("vrmark") ||
                lower.Contains("fps monitor") || lower.Contains("soundpad") ||
                lower.Contains("crosshair") || lower.Contains("voicemod") ||
                lower.Contains("obs studio") || lower.Contains("streamlabs") ||
                lower.Contains("blender") || lower.Contains("aseprite") ||
                lower.Contains("rpg maker") || lower.Contains("gamemaker") ||
                lower.Contains("godot") || lower.Contains("shader") ||
                lower.Contains("artbook") || lower.Contains("benchmark"))
            {
                return true;
            }
            return false;
        }

        private static string ExtractVdfValue(string text, string key)
        {
            Match m = Regex.Match(text, "\"" + Regex.Escape(key) + "\"\\s+\"([^\"]*)\"", RegexOptions.IgnoreCase);
            return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : "";
        }

        private static void ParseSteamShortcutsVdf(string path, List<InstalledGameItem> list)
        {
            byte[] data = File.ReadAllBytes(path);
            int idx = 0;
            while (idx < data.Length)
            {
                int pos = IndexOfAscii(data, "AppName\0", idx);
                if (pos < 0) pos = IndexOfAscii(data, "appname\0", idx);
                if (pos < 0) break;

                int valStart = pos + 8;
                string appName = ReadNullTermUtf8(data, valStart);
                int windowEnd = Math.Min(data.Length, valStart + 1024);

                string exe = FindBinaryVdfString(data, valStart, windowEnd, "Exe\0");
                if (string.IsNullOrEmpty(exe)) exe = FindBinaryVdfString(data, valStart, windowEnd, "exe\0");
                string startDir = FindBinaryVdfString(data, valStart, windowEnd, "StartDir\0");

                exe = exe.Trim('"', ' ');
                startDir = startDir.Trim('"', ' ');

                if (!string.IsNullOrEmpty(appName) && !string.IsNullOrEmpty(exe) && File.Exists(exe))
                {
                    InstalledGameItem g = new InstalledGameItem();
                    g.Id = "steamsc:" + LibraryScanner.MakeId(exe.ToLowerInvariant());
                    g.Name = appName;
                    g.Platform = "Steam";
                    g.LaunchCommand = exe;
                    g.ExePath = exe;
                    g.InstallDir = !string.IsNullOrEmpty(startDir) && Directory.Exists(startDir)
                        ? startDir
                        : Path.GetDirectoryName(exe);
                    list.Add(g);
                }
                idx = valStart + 1;
            }
        }

        private static string FindBinaryVdfString(byte[] data, int start, int end, string keyWithNull)
        {
            int pos = IndexOfAscii(data, keyWithNull, start);
            if (pos < 0 || pos >= end) return "";
            return ReadNullTermUtf8(data, pos + keyWithNull.Length);
        }

        private static int IndexOfAscii(byte[] data, string needle, int start)
        {
            byte[] nb = Encoding.ASCII.GetBytes(needle);
            int limit = data.Length - nb.Length;
            for (int i = start; i <= limit; i++)
            {
                bool match = true;
                for (int j = 0; j < nb.Length; j++)
                {
                    if (char.ToLowerInvariant((char)data[i + j]) != char.ToLowerInvariant((char)nb[j]))
                    {
                        match = false;
                        break;
                    }
                }
                if (match) return i;
            }
            return -1;
        }

        private static string ReadNullTermUtf8(byte[] data, int start)
        {
            int end = start;
            while (end < data.Length && data[end] != 0) end++;
            if (end <= start) return "";
            return Encoding.UTF8.GetString(data, start, end - start);
        }

        private static void ScanEpic(List<InstalledGameItem> list)
        {
            string manifestsDir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Epic\EpicGamesLauncher\Data\Manifests");

            if (!Directory.Exists(manifestsDir)) return;

            JavaScriptSerializer ser = new JavaScriptSerializer();
            string[] files = Directory.GetFiles(manifestsDir, "*.item");
            for (int i = 0; i < files.Length; i++)
            {
                try
                {
                    string json = File.ReadAllText(files[i], Encoding.UTF8);
                    Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(json);
                    if (obj == null) continue;

                    string displayName = GetDictString(obj, "DisplayName");
                    string installLoc = GetDictString(obj, "InstallLocation");
                    string launchExe = GetDictString(obj, "LaunchExecutable");
                    string catalogNs = GetDictString(obj, "CatalogNamespace");
                    string catalogItem = GetDictString(obj, "CatalogItemId");
                    string appName = GetDictString(obj, "AppName");

                    if (string.IsNullOrEmpty(displayName) || string.IsNullOrEmpty(installLoc)) continue;
                    if (!Directory.Exists(installLoc)) continue;
                    if (displayName.StartsWith("UE_", StringComparison.OrdinalIgnoreCase) ||
                        displayName.IndexOf("Unreal Engine", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        continue;
                    }

                    string exePath = !string.IsNullOrEmpty(launchExe)
                        ? Path.Combine(installLoc, launchExe.Replace('/', '\\'))
                        : "";
                    if (!File.Exists(exePath))
                    {
                        exePath = FindBestExeInFolder(installLoc, displayName);
                    }

                    string launchCmd = (!string.IsNullOrEmpty(catalogNs) && !string.IsNullOrEmpty(catalogItem) && !string.IsNullOrEmpty(appName))
                        ? "com.epicgames.launcher://apps/" + Uri.EscapeDataString(catalogNs) + "%3A" + Uri.EscapeDataString(catalogItem) + "%3A" + Uri.EscapeDataString(appName) + "?action=launch&silent=true"
                        : exePath;

                    if (string.IsNullOrEmpty(launchCmd)) continue;

                    InstalledGameItem g = new InstalledGameItem();
                    g.Id = "epic:" + (!string.IsNullOrEmpty(appName) ? appName : LibraryScanner.MakeId(installLoc));
                    g.AppId = appName;
                    g.Name = displayName;
                    g.Platform = "Epic";
                    g.LaunchCommand = launchCmd;
                    g.InstallDir = installLoc;
                    g.ExePath = exePath;
                    list.Add(g);
                }
                catch { }
            }
        }

        private static void ScanXbox(List<InstalledGameItem> list)
        {
            HashSet<string> roots = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            DriveInfo[] drives = DriveInfo.GetDrives();
            for (int i = 0; i < drives.Length; i++)
            {
                if (drives[i].DriveType != DriveType.Fixed || !drives[i].IsReady) continue;
                string root = drives[i].RootDirectory.FullName;
                string xboxDir = Path.Combine(root, "XboxGames");
                if (Directory.Exists(xboxDir)) roots.Add(xboxDir);

                string gamingRootFile = Path.Combine(root, ".GamingRoot");
                if (File.Exists(gamingRootFile))
                {
                    try
                    {
                        byte[] bytes = File.ReadAllBytes(gamingRootFile);
                        string txt = Encoding.Unicode.GetString(bytes);
                        MatchCollection mc = Regex.Matches(txt, @"[A-Za-z0-9_\- \\]+");
                        for (int m = 0; m < mc.Count; m++)
                        {
                            string candidate = mc[m].Value.Trim('\\', ' ', '\0');
                            if (candidate.Length >= 2)
                            {
                                string full = Path.Combine(root, candidate);
                                if (Directory.Exists(full)) roots.Add(full);
                            }
                        }
                    }
                    catch { }
                }
            }

            foreach (string xboxRoot in roots)
            {
                string[] gameDirs = Directory.GetDirectories(xboxRoot);
                for (int i = 0; i < gameDirs.Length; i++)
                {
                    try
                    {
                        string dir = gameDirs[i];
                        string cfgPath = Path.Combine(dir, "Content", "MicrosoftGame.config");
                        if (!File.Exists(cfgPath)) cfgPath = Path.Combine(dir, "MicrosoftGame.config");
                        if (!File.Exists(cfgPath)) continue;

                        XmlDocument doc = new XmlDocument();
                        doc.Load(cfgPath);

                        XmlNode idNode = doc.SelectSingleNode("//Identity");
                        XmlNode visualNode = doc.SelectSingleNode("//ShellVisuals");
                        XmlNode exeNode = doc.SelectSingleNode("//ExecutableList/Executable");

                        string displayName = visualNode != null && visualNode.Attributes["DefaultDisplayName"] != null
                            ? visualNode.Attributes["DefaultDisplayName"].Value
                            : Path.GetFileName(dir);

                        if (displayName.StartsWith("ms-resource:", StringComparison.OrdinalIgnoreCase))
                        {
                            displayName = Path.GetFileName(dir);
                        }

                        string exeRel = exeNode != null && exeNode.Attributes["Name"] != null
                            ? exeNode.Attributes["Name"].Value
                            : "";
                        string exeId = exeNode != null && exeNode.Attributes["Id"] != null
                            ? exeNode.Attributes["Id"].Value
                            : "Game";

                        string contentDir = Path.GetDirectoryName(cfgPath);
                        string exeFull = !string.IsNullOrEmpty(exeRel) ? Path.Combine(contentDir, exeRel) : "";
                        if (!File.Exists(exeFull)) exeFull = FindBestExeInFolder(contentDir, displayName);

                        string identityName = idNode != null && idNode.Attributes["Name"] != null
                            ? idNode.Attributes["Name"].Value
                            : "";

                        string aumid = ResolveXboxAumid(identityName, exeId);
                        string launchCmd = !string.IsNullOrEmpty(aumid) ? "explorer.exe" : exeFull;
                        string launchArgs = !string.IsNullOrEmpty(aumid) ? "shell:AppsFolder\\" + aumid : "";

                        if (string.IsNullOrEmpty(launchCmd)) continue;

                        InstalledGameItem g = new InstalledGameItem();
                        g.Id = "xbox:" + (!string.IsNullOrEmpty(identityName) ? identityName : LibraryScanner.MakeId(dir));
                        g.AppId = identityName;
                        g.Name = displayName;
                        g.Platform = "Xbox";
                        g.LaunchCommand = launchCmd;
                        g.LaunchArgs = launchArgs;
                        g.InstallDir = contentDir;
                        g.ExePath = exeFull;
                        list.Add(g);
                    }
                    catch { }
                }
            }
        }

        private static string ResolveXboxAumid(string identityName, string exeId)
        {
            if (string.IsNullOrEmpty(identityName)) return "";
            try
            {
                using (RegistryKey packages = Registry.CurrentUser.OpenSubKey(
                    @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages"))
                {
                    if (packages != null)
                    {
                        string[] names = packages.GetSubKeyNames();
                        for (int i = 0; i < names.Length; i++)
                        {
                            if (names[i].StartsWith(identityName + "_", StringComparison.OrdinalIgnoreCase))
                            {
                                using (RegistryKey pkg = packages.OpenSubKey(names[i]))
                                {
                                    if (pkg == null) continue;
                                    object fam = pkg.GetValue("PackageFamilyName");
                                    if (fam != null)
                                    {
                                        return fam.ToString() + "!" + (string.IsNullOrEmpty(exeId) ? "Game" : exeId);
                                    }
                                    int lastUnderscore = names[i].LastIndexOf('_');
                                    int firstUnderscore = names[i].IndexOf('_');
                                    if (firstUnderscore > 0 && lastUnderscore > firstUnderscore)
                                    {
                                        string publisherId = names[i].Substring(lastUnderscore + 1);
                                        return identityName + "_" + publisherId + "!" + (string.IsNullOrEmpty(exeId) ? "Game" : exeId);
                                    }
                                }
                            }
                        }
                    }
                }
            }
            catch { }
            return "";
        }

        private static void ScanGog(List<InstalledGameItem> list)
        {
            string[] regPaths = new string[]
            {
                @"SOFTWARE\WOW6432Node\GOG.com\Games",
                @"SOFTWARE\GOG.com\Games"
            };
            for (int r = 0; r < regPaths.Length; r++)
            {
                try
                {
                    using (RegistryKey root = Registry.LocalMachine.OpenSubKey(regPaths[r]))
                    {
                        if (root == null) continue;
                        string[] subKeys = root.GetSubKeyNames();
                        for (int i = 0; i < subKeys.Length; i++)
                        {
                            using (RegistryKey k = root.OpenSubKey(subKeys[i]))
                            {
                                if (k == null) continue;
                                string name = Convert.ToString(k.GetValue("gameName"));
                                string path = Convert.ToString(k.GetValue("path"));
                                string exe = Convert.ToString(k.GetValue("exe"));
                                if (string.IsNullOrEmpty(name)) continue;
                                if (string.IsNullOrEmpty(exe) || !File.Exists(exe))
                                {
                                    exe = FindBestExeInFolder(path, name);
                                }
                                if (string.IsNullOrEmpty(exe) || !File.Exists(exe)) continue;

                                InstalledGameItem g = new InstalledGameItem();
                                g.Id = "gog:" + subKeys[i];
                                g.AppId = subKeys[i];
                                g.Name = name;
                                g.Platform = "GOG";
                                g.LaunchCommand = exe;
                                g.ExePath = exe;
                                g.InstallDir = Directory.Exists(path) ? path : Path.GetDirectoryName(exe);
                                list.Add(g);
                            }
                        }
                    }
                }
                catch { }
            }
        }

        private static void ScanUbisoft(List<InstalledGameItem> list)
        {
            string[] regPaths = new string[]
            {
                @"SOFTWARE\WOW6432Node\Ubisoft\Launcher\Installs",
                @"SOFTWARE\Ubisoft\Launcher\Installs"
            };
            for (int r = 0; r < regPaths.Length; r++)
            {
                try
                {
                    using (RegistryKey root = Registry.LocalMachine.OpenSubKey(regPaths[r]))
                    {
                        if (root == null) continue;
                        string[] ids = root.GetSubKeyNames();
                        for (int i = 0; i < ids.Length; i++)
                        {
                            using (RegistryKey k = root.OpenSubKey(ids[i]))
                            {
                                if (k == null) continue;
                                string installDir = Convert.ToString(k.GetValue("InstallDir"));
                                if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) continue;
                                installDir = installDir.TrimEnd('\\', '/');
                                string name = Path.GetFileName(installDir);
                                string exe = FindBestExeInFolder(installDir, name);

                                InstalledGameItem g = new InstalledGameItem();
                                g.Id = "ubisoft:" + ids[i];
                                g.AppId = ids[i];
                                g.Name = name;
                                g.Platform = "Ubisoft";
                                g.LaunchCommand = "uplay://launch/" + ids[i] + "/0";
                                g.InstallDir = installDir;
                                g.ExePath = exe;
                                list.Add(g);
                            }
                        }
                    }
                }
                catch { }
            }
        }

        private static void ScanEa(List<InstalledGameItem> list)
        {
            string[] regPaths = new string[]
            {
                @"SOFTWARE\WOW6432Node\EA Games",
                @"SOFTWARE\EA Games"
            };
            for (int r = 0; r < regPaths.Length; r++)
            {
                try
                {
                    using (RegistryKey root = Registry.LocalMachine.OpenSubKey(regPaths[r]))
                    {
                        if (root == null) continue;
                        string[] names = root.GetSubKeyNames();
                        for (int i = 0; i < names.Length; i++)
                        {
                            using (RegistryKey k = root.OpenSubKey(names[i]))
                            {
                                if (k == null) continue;
                                string installDir = Convert.ToString(k.GetValue("Install Dir"));
                                if (string.IsNullOrEmpty(installDir) || !Directory.Exists(installDir)) continue;
                                string disp = Convert.ToString(k.GetValue("DisplayName"));
                                if (string.IsNullOrEmpty(disp)) disp = names[i];
                                string exe = FindBestExeInFolder(installDir, disp);
                                if (string.IsNullOrEmpty(exe)) continue;

                                InstalledGameItem g = new InstalledGameItem();
                                g.Id = "ea:" + LibraryScanner.MakeId(installDir.ToLowerInvariant());
                                g.Name = disp;
                                g.Platform = "EA";
                                g.LaunchCommand = exe;
                                g.ExePath = exe;
                                g.InstallDir = installDir;
                                list.Add(g);
                            }
                        }
                    }
                }
                catch { }
            }
        }

        private static void ScanRiot(List<InstalledGameItem> list)
        {
            string riotPath = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData),
                @"Riot Games\RiotClientInstalls.json");
            if (!File.Exists(riotPath)) return;

            try
            {
                string json = File.ReadAllText(riotPath, Encoding.UTF8);
                JavaScriptSerializer ser = new JavaScriptSerializer();
                Dictionary<string, object> obj = ser.Deserialize<Dictionary<string, object>>(json);
                if (obj == null || !obj.ContainsKey("associated_client")) return;

                Dictionary<string, object> clients = obj["associated_client"] as Dictionary<string, object>;
                if (clients == null) return;

                string rcDefault = GetDictString(obj, "rc_default");
                foreach (KeyValuePair<string, object> kv in clients)
                {
                    string gameDir = kv.Key.Replace('/', '\\').TrimEnd('\\');
                    if (!Directory.Exists(gameDir)) continue;

                    string folderName = Path.GetFileName(gameDir);
                    string productId = "";
                    string displayName = folderName;
                    if (folderName.IndexOf("VALORANT", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        productId = "valorant";
                        displayName = "VALORANT";
                    }
                    else if (folderName.IndexOf("League of Legends", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        productId = "league_of_legends";
                        displayName = "League of Legends";
                    }
                    else if (folderName.IndexOf("Legends of Runeterra", StringComparison.OrdinalIgnoreCase) >= 0)
                    {
                        productId = "bacon";
                        displayName = "Legends of Runeterra";
                    }

                    string exe = FindBestExeInFolder(gameDir, displayName);
                    string launch = (!string.IsNullOrEmpty(rcDefault) && File.Exists(rcDefault) && !string.IsNullOrEmpty(productId))
                        ? rcDefault
                        : exe;
                    string args = (!string.IsNullOrEmpty(rcDefault) && File.Exists(rcDefault) && !string.IsNullOrEmpty(productId))
                        ? "--launch-product=" + productId + " --launch-patchline=live"
                        : "";

                    if (string.IsNullOrEmpty(launch)) continue;

                    InstalledGameItem g = new InstalledGameItem();
                    g.Id = "riot:" + LibraryScanner.MakeId(gameDir.ToLowerInvariant());
                    g.Name = displayName;
                    g.Platform = "Riot";
                    g.LaunchCommand = launch;
                    g.LaunchArgs = args;
                    g.InstallDir = gameDir;
                    g.ExePath = !string.IsNullOrEmpty(exe) ? exe : launch;
                    list.Add(g);
                }
            }
            catch { }
        }

        private static void ScanCustomFolders(List<InstalledGameItem> list, List<string> folders)
        {
            if (folders == null) return;
            for (int f = 0; f < folders.Count; f++)
            {
                string folder = folders[f];
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) continue;

                string[] subDirs = Directory.GetDirectories(folder);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    string sub = subDirs[i];
                    string dirName = Path.GetFileName(sub);
                    string exe = FindBestExeInFolder(sub, dirName);
                    if (string.IsNullOrEmpty(exe)) continue;

                    InstalledGameItem g = new InstalledGameItem();
                    g.Id = "folder:" + LibraryScanner.MakeId(exe.ToLowerInvariant());
                    g.Name = NameCleaner.CleanTitle(dirName);
                    g.Platform = "Manual";
                    g.LaunchCommand = exe;
                    g.ExePath = exe;
                    g.InstallDir = sub;
                    list.Add(g);
                }

                string[] lnks = Directory.GetFiles(folder, "*.lnk");
                for (int i = 0; i < lnks.Length; i++)
                {
                    string target, args, wd;
                    ResolveShortcut(lnks[i], out target, out args, out wd);
                    if (string.IsNullOrEmpty(target) || !File.Exists(target)) continue;

                    string name = Path.GetFileNameWithoutExtension(lnks[i]);
                    InstalledGameItem g = new InstalledGameItem();
                    g.Id = "folderlnk:" + LibraryScanner.MakeId(lnks[i].ToLowerInvariant());
                    g.Name = NameCleaner.CleanTitle(name);
                    g.Platform = "Manual";
                    g.LaunchCommand = target;
                    g.LaunchArgs = args;
                    g.ExePath = target;
                    g.InstallDir = !string.IsNullOrEmpty(wd) ? wd : Path.GetDirectoryName(target);
                    list.Add(g);
                }
            }
        }

        private static void AddManualGames(List<InstalledGameItem> list, List<ManualPcGameConfig> manuals)
        {
            if (manuals == null) return;
            for (int i = 0; i < manuals.Count; i++)
            {
                ManualPcGameConfig m = manuals[i];
                if (string.IsNullOrEmpty(m.ExePath)) continue;

                InstalledGameItem g = new InstalledGameItem();
                g.Id = !string.IsNullOrEmpty(m.Id) ? m.Id : ("manual:" + LibraryScanner.MakeId(m.ExePath.ToLowerInvariant()));
                g.Name = !string.IsNullOrEmpty(m.Name) ? m.Name : NameCleaner.CleanTitle(Path.GetFileNameWithoutExtension(m.ExePath));
                g.Platform = !string.IsNullOrEmpty(m.Platform) ? m.Platform : "Manual";
                g.LaunchCommand = m.ExePath;
                g.LaunchArgs = m.Arguments ?? "";
                g.ExePath = m.ExePath;
                g.InstallDir = !string.IsNullOrEmpty(m.WorkingDir) ? m.WorkingDir : (File.Exists(m.ExePath) ? Path.GetDirectoryName(m.ExePath) : "");
                g.IsManual = true;
                list.Add(g);
            }
        }

        public static void ResolveShortcut(string lnkPath, out string targetPath, out string arguments, out string workingDir)
        {
            targetPath = "";
            arguments = "";
            workingDir = "";
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null) return;
                object shell = Activator.CreateInstance(shellType);
                object shortcut = shellType.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type scType = shortcut.GetType();
                object tp = scType.InvokeMember("TargetPath", BindingFlags.GetProperty, null, shortcut, null);
                object ag = scType.InvokeMember("Arguments", BindingFlags.GetProperty, null, shortcut, null);
                object wd = scType.InvokeMember("WorkingDirectory", BindingFlags.GetProperty, null, shortcut, null);
                targetPath = tp != null ? tp.ToString() : "";
                arguments = ag != null ? ag.ToString() : "";
                workingDir = wd != null ? wd.ToString() : "";
            }
            catch { }
        }

        public static string FindBestExeInFolder(string folder, string hintName)
        {
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return "";
            try
            {
                List<string> candidates = new List<string>();
                candidates.AddRange(Directory.GetFiles(folder, "*.exe", SearchOption.TopDirectoryOnly));

                string[] subDirs = Directory.GetDirectories(folder);
                for (int i = 0; i < subDirs.Length; i++)
                {
                    try { candidates.AddRange(Directory.GetFiles(subDirs[i], "*.exe", SearchOption.TopDirectoryOnly)); }
                    catch { }
                }

                string best = "";
                int bestScore = int.MinValue;
                string cleanHint = Regex.Replace((hintName ?? "").ToLowerInvariant(), @"[^a-z0-9]", "");

                for (int i = 0; i < candidates.Count; i++)
                {
                    string exe = candidates[i];
                    string fn = Path.GetFileNameWithoutExtension(exe).ToLowerInvariant();
                    bool skip = false;
                    for (int t = 0; t < IgnoredExeTokens.Length; t++)
                    {
                        if (fn.Contains(IgnoredExeTokens[t]))
                        {
                            skip = true;
                            break;
                        }
                    }
                    if (skip) continue;

                    int score = 0;
                    if (string.Equals(Path.GetDirectoryName(exe), folder, StringComparison.OrdinalIgnoreCase)) score += 20;
                    string cleanFn = Regex.Replace(fn, @"[^a-z0-9]", "");
                    if (!string.IsNullOrEmpty(cleanHint) && cleanFn == cleanHint) score += 100;
                    else if (!string.IsNullOrEmpty(cleanHint) && (cleanFn.Contains(cleanHint) || cleanHint.Contains(cleanFn))) score += 50;

                    try
                    {
                        long sizeMb = new FileInfo(exe).Length / (1024 * 1024);
                        score += (int)Math.Min(30, sizeMb);
                    }
                    catch { }

                    if (score > bestScore)
                    {
                        bestScore = score;
                        best = exe;
                    }
                }
                return best;
            }
            catch
            {
                return "";
            }
        }

        private static string GetDictString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val != null) return val.ToString();
            return "";
        }

        public static bool LaunchGame(InstalledGameItem game, out string error)
        {
            error = "";
            if (game == null || string.IsNullOrEmpty(game.LaunchCommand))
            {
                error = "Comando de inicializacao vazio.";
                return false;
            }

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = game.LaunchCommand;
                psi.UseShellExecute = true;
                if (!string.IsNullOrEmpty(game.LaunchArgs))
                {
                    psi.Arguments = game.LaunchArgs;
                }
                if (!string.IsNullOrEmpty(game.InstallDir) && Directory.Exists(game.InstallDir) &&
                    !game.LaunchCommand.Contains("://"))
                {
                    psi.WorkingDirectory = game.InstallDir;
                }
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
