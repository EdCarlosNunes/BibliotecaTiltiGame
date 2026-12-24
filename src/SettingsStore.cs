using System;
using System.Collections.Generic;
using System.IO;
using System.Web.Script.Serialization;

namespace LiquidVault
{
    public static class SettingsStore
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 67108864 };

        public static string GetDataDirectory()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string portableDir = Path.Combine(exeDir, "TiltyData");
            if (Directory.Exists(portableDir))
            {
                return portableDir;
            }

            string appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string dir = Path.Combine(appData, "BibliotecaTorrentTilty");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
                MigrateLegacyData(Path.Combine(appData, "LiquidVault"), dir);
            }
            return dir;
        }

        private static void MigrateLegacyData(string oldDir, string newDir)
        {
            try
            {
                if (!Directory.Exists(oldDir)) return;
                string[] files = new string[] { "settings.json", "covers_map.json" };
                for (int i = 0; i < files.Length; i++)
                {
                    string src = Path.Combine(oldDir, files[i]);
                    string dst = Path.Combine(newDir, files[i]);
                    if (File.Exists(src) && !File.Exists(dst))
                    {
                        File.Copy(src, dst, false);
                    }
                }
            }
            catch { }
        }

        public static string GetCoversDirectory()
        {
            string dir = Path.Combine(GetDataDirectory(), "covers");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return dir;
        }

        public static string GetMetadataDirectory()
        {
            string dir = Path.Combine(GetDataDirectory(), "metadata");
            if (!Directory.Exists(dir))
            {
                Directory.CreateDirectory(dir);
            }
            return dir;
        }

        public static string GetDownloadsDirectoryFallback()
        {
            string userProfile = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string downloads = Path.Combine(userProfile, "Downloads");
            string target = Path.Combine(downloads, "Biblioteca Torrent Tilty");
            if (!Directory.Exists(target))
            {
                try { Directory.CreateDirectory(target); } catch { }
            }
            return target;
        }

        public static AppSettings Load()
        {
            string path = Path.Combine(GetDataDirectory(), "settings.json");
            AppSettings settings = null;
            if (File.Exists(path))
            {
                try
                {
                    string raw = File.ReadAllText(path);
                    settings = Json.Deserialize<AppSettings>(raw);
                }
                catch
                {
                    settings = null;
                }
            }

            if (settings == null)
            {
                settings = new AppSettings();
            }

            if (string.IsNullOrEmpty(settings.TorrentsRootFolder))
            {
                string bundledGames = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Jogos");
                if (Directory.Exists(bundledGames))
                {
                    settings.TorrentsRootFolder = bundledGames;
                }
            }

            if (string.IsNullOrEmpty(settings.DownloadsFolder))
            {
                settings.DownloadsFolder = GetDownloadsDirectoryFallback();
            }

            if (string.IsNullOrEmpty(settings.DownloadMode))
            {
                settings.DownloadMode = "internal";
            }

            if (string.IsNullOrEmpty(settings.Theme))
            {
                settings.Theme = "dark";
            }

            if (settings.PcGameFolders == null) settings.PcGameFolders = new List<string>();
            if (settings.PcManualGames == null) settings.PcManualGames = new List<ManualPcGameConfig>();
            if (settings.PcFavoriteIds == null) settings.PcFavoriteIds = new List<string>();
            if (settings.PcHiddenIds == null) settings.PcHiddenIds = new List<string>();
            if (settings.PcCustomNames == null) settings.PcCustomNames = new Dictionary<string, string>();
            if (settings.PcLastPlayedTicks == null) settings.PcLastPlayedTicks = new Dictionary<string, long>();
            if (settings.LibraryFavoriteIds == null) settings.LibraryFavoriteIds = new List<string>();
            if (settings.EmulatorPaths == null) settings.EmulatorPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (settings.RetroArchCoreOverrides == null) settings.RetroArchCoreOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (settings.ManualEmulatorGames == null) settings.ManualEmulatorGames = new List<ManualEmulatorGameConfig>();
            if (settings.ScannedEmulatorGamePaths == null) settings.ScannedEmulatorGamePaths = new List<string>();
            if (settings.HiddenDownloadedPaths == null) settings.HiddenDownloadedPaths = new List<string>();

            return settings;
        }

        public static void Save(AppSettings settings)
        {
            string path = Path.Combine(GetDataDirectory(), "settings.json");
            string raw = Json.Serialize(settings);
            File.WriteAllText(path, raw);
        }

        private static readonly object _overrideLock = new object();
        private static CoverOverrideMap _cachedOverrides;

        public static CoverOverrideMap LoadCoverOverrides()
        {
            lock (_overrideLock)
            {
                if (_cachedOverrides != null) return _cachedOverrides;
                string path = Path.Combine(GetDataDirectory(), "covers_map.json");
                if (File.Exists(path))
                {
                    try
                    {
                        string raw = File.ReadAllText(path);
                        CoverOverrideMap map = Json.Deserialize<CoverOverrideMap>(raw);
                        if (map != null && map.Covers != null)
                        {
                            _cachedOverrides = map;
                            return _cachedOverrides;
                        }
                    }
                    catch { }
                }
                _cachedOverrides = new CoverOverrideMap();
                return _cachedOverrides;
            }
        }

        public static void SaveCoverOverrides(CoverOverrideMap map)
        {
            lock (_overrideLock)
            {
                _cachedOverrides = map;
                string path = Path.Combine(GetDataDirectory(), "covers_map.json");
                File.WriteAllText(path, Json.Serialize(map));
            }
        }

        public static void InvalidateCoverOverrideCache()
        {
            lock (_overrideLock)
            {
                _cachedOverrides = null;
            }
        }
    }
}
