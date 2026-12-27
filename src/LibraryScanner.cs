using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace LiquidVault
{
    public class LibraryScanResult
    {
        public List<CategoryInfo> Categories { get; set; }
        public List<GameItem> Games { get; set; }

        public LibraryScanResult()
        {
            Categories = new List<CategoryInfo>();
            Games = new List<GameItem>();
        }
    }

    public static class LibraryScanner
    {
        private static readonly string[] ImageExts = new string[] { ".jpg", ".jpeg", ".png", ".webp" };

        private static readonly HashSet<string> ArchiveExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".zip", ".rar", ".7z", ".tar", ".gz", ".tgz", ".bz2", ".xz"
        };

        private static readonly HashSet<string> RomExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".iso", ".pkg", ".nsp", ".xci", ".nsz", ".xcz",
            ".z64", ".n64", ".v64", ".rom", ".gba", ".gbc", ".gb",
            ".nes", ".sfc", ".smc", ".nds", ".3ds", ".cia",
            ".cso", ".pbp", ".chd", ".rvz", ".wbfs", ".gcm",
            ".wux", ".wud", ".rpx", ".bin", ".cue", ".img",
            ".mdf", ".mds", ".nrg", ".wad", ".gen", ".md",
            ".smd", ".sms", ".gg", ".pce", ".xbe", ".xex",
            ".exe", ".msi", ".apk"
        };

        public static LibraryScanResult Scan(string rootFolder)
        {
            return Scan(rootFolder, null);
        }

        public static LibraryScanResult Scan(string rootFolder, AppSettings settings)
        {
            LibraryScanResult result = new LibraryScanResult();
            if (string.IsNullOrEmpty(rootFolder) || !Directory.Exists(rootFolder))
            {
                return result;
            }

            CoverOverrideMap overrides = SettingsStore.LoadCoverOverrides();
            HashSet<string> favIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (settings != null && settings.LibraryFavoriteIds != null)
            {
                for (int i = 0; i < settings.LibraryFavoriteIds.Count; i++)
                {
                    if (!string.IsNullOrEmpty(settings.LibraryFavoriteIds[i]))
                        favIds.Add(settings.LibraryFavoriteIds[i]);
                }
            }
            string downloadsBase = (settings != null && !string.IsNullOrEmpty(settings.DownloadsFolder))
                ? settings.DownloadsFolder
                : "";

            // 1. Supported game files directly in root go to "Geral"
            List<string> rootFiles = CollectSupportedFiles(rootFolder, SearchOption.TopDirectoryOnly);
            if (rootFiles.Count > 0)
            {
                CategoryInfo rootCat = new CategoryInfo
                {
                    Id = MakeId("Geral"),
                    Name = "Geral",
                    Count = 0,
                    FolderPath = rootFolder
                };

                foreach (string fPath in rootFiles)
                {
                    GameItem item = BuildGameItem(fPath, rootCat, overrides, favIds, downloadsBase);
                    if (item != null)
                    {
                        result.Games.Add(item);
                        rootCat.Count++;
                    }
                }

                if (rootCat.Count > 0)
                {
                    result.Categories.Add(rootCat);
                }
            }

            // 2. Each top-level subfolder becomes a Category (e.g. Switch, PlayStation 3, PS4, Nintendo 64)
            string[] subDirs = SafeGetDirectories(rootFolder);
            Array.Sort(subDirs, StringComparer.OrdinalIgnoreCase);

            foreach (string dir in subDirs)
            {
                string folderName = Path.GetFileName(dir);
                if (string.IsNullOrEmpty(folderName) || folderName.StartsWith(".")) continue;

                List<string> files = CollectSupportedFiles(dir, SearchOption.AllDirectories);
                CategoryInfo cat = new CategoryInfo
                {
                    Id = MakeId(folderName),
                    Name = folderName,
                    Count = 0,
                    FolderPath = dir
                };

                foreach (string fPath in files)
                {
                    GameItem item = BuildGameItem(fPath, cat, overrides, favIds, downloadsBase);
                    if (item != null)
                    {
                        result.Games.Add(item);
                        cat.Count++;
                    }
                }

                result.Categories.Add(cat);
            }

            return result;
        }

        private static List<string> CollectSupportedFiles(string folder, SearchOption opt)
        {
            string[] allFiles = SafeGetFiles(folder, "*.*", opt);
            HashSet<string> cueStems = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < allFiles.Length; i++)
            {
                if (string.Equals(Path.GetExtension(allFiles[i]), ".cue", StringComparison.OrdinalIgnoreCase))
                {
                    cueStems.Add(Path.Combine(Path.GetDirectoryName(allFiles[i]) ?? "", Path.GetFileNameWithoutExtension(allFiles[i])));
                }
            }

            List<string> matched = new List<string>();
            for (int i = 0; i < allFiles.Length; i++)
            {
                string path = allFiles[i];
                string ext = Path.GetExtension(path);
                if (string.IsNullOrEmpty(ext)) continue;

                bool isTorrent = string.Equals(ext, ".torrent", StringComparison.OrdinalIgnoreCase);
                bool isArchive = ArchiveExts.Contains(ext);
                bool isRom = RomExts.Contains(ext);

                if (!isTorrent && !isArchive && !isRom) continue;

                // Avoid listing .bin twice when a matching .cue exists in the same folder
                if (string.Equals(ext, ".bin", StringComparison.OrdinalIgnoreCase))
                {
                    string stem = Path.Combine(Path.GetDirectoryName(path) ?? "", Path.GetFileNameWithoutExtension(path));
                    if (cueStems.Contains(stem)) continue;
                }

                matched.Add(path);
            }

            matched.Sort(StringComparer.OrdinalIgnoreCase);
            return matched;
        }

        private static GameItem BuildGameItem(string filePath, CategoryInfo category, CoverOverrideMap overrides, HashSet<string> favIds, string downloadsBase)
        {
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (!fi.Exists) return null;

                string ext = Path.GetExtension(filePath).ToLowerInvariant();
                string fileNameNoExt = Path.GetFileNameWithoutExtension(filePath);
                string id = MakeId(filePath.ToLowerInvariant());

                string fileKind = "rom";
                string fileFormat = ext.TrimStart('.').ToUpperInvariant();
                long totalSize = fi.Length;
                string infoHash = "";
                List<TorrentFileEntry> entries = new List<TorrentFileEntry>();
                string rawTitle = fileNameNoExt;

                if (ext == ".torrent")
                {
                    fileKind = "torrent";
                    fileFormat = "TORRENT";
                    ParsedTorrent parsed = null;
                    try
                    {
                        parsed = BencodeParser.ParseFile(filePath);
                    }
                    catch
                    {
                        parsed = new ParsedTorrent();
                    }
                    infoHash = parsed.InfoHash ?? "";
                    if (parsed.TotalSizeBytes > 0) totalSize = parsed.TotalSizeBytes;
                    if (parsed.Files != null) entries = parsed.Files;
                    if (string.IsNullOrEmpty(rawTitle)) rawTitle = parsed.Name;
                }
                else
                {
                    fileKind = ArchiveExts.Contains(ext) ? "archive" : "rom";
                    if (ext == ".zip")
                    {
                        entries = ReadZipEntries(filePath);
                    }
                    if (entries.Count == 0)
                    {
                        entries.Add(new TorrentFileEntry
                        {
                            Path = fi.Name,
                            SizeBytes = fi.Length
                        });
                    }
                }

                string cleanTitle = NameCleaner.CleanTitle(rawTitle);
                int totalFilesCount = entries.Count;
                if (entries.Count > 80)
                {
                    entries = entries.GetRange(0, 80);
                }

                GameItem item = new GameItem
                {
                    Id = id,
                    InfoHash = infoHash,
                    Title = cleanTitle,
                    CleanQuery = cleanTitle,
                    Category = category.Name,
                    CategoryId = category.Id,
                    TorrentPath = filePath,
                    TorrentFileName = fi.Name,
                    FileKind = fileKind,
                    FileFormat = fileFormat,
                    TotalSizeBytes = totalSize,
                    SizeFormatted = NameCleaner.FormatBytes(totalSize),
                    LastModifiedUtc = fi.LastWriteTimeUtc.Ticks,
                    TotalFilesCount = totalFilesCount,
                    Files = entries
                };

                item.IsFavorite = favIds != null && favIds.Contains(item.Id);
                ResolveDownloadedStatus(item, downloadsBase);
                ResolveCover(item, overrides);
                ResolveCachedReleaseDate(item);
                return item;
            }
            catch
            {
                return null;
            }
        }

        private static List<TorrentFileEntry> ReadZipEntries(string zipPath)
        {
            List<TorrentFileEntry> list = new List<TorrentFileEntry>();
            try
            {
                using (ZipArchive arch = ZipFile.OpenRead(zipPath))
                {
                    foreach (ZipArchiveEntry entry in arch.Entries)
                    {
                        if (string.IsNullOrEmpty(entry.Name)) continue;
                        list.Add(new TorrentFileEntry
                        {
                            Path = entry.FullName,
                            SizeBytes = entry.Length
                        });
                        if (list.Count >= 100) break;
                    }
                }
            }
            catch { }
            return list;
        }

        private static void ResolveDownloadedStatus(GameItem item, string downloadsBase)
        {
            item.IsDownloaded = false;
            item.DownloadedPath = "";
            if (item == null || string.IsNullOrEmpty(downloadsBase) || !Directory.Exists(downloadsBase)) return;

            try
            {
                string catSafe = SanitizeSimple(string.IsNullOrEmpty(item.Category) ? "Geral" : item.Category);
                string catDir = Path.Combine(downloadsBase, catSafe);
                if (!Directory.Exists(catDir)) return;

                string titleSafe = SanitizeSimple(item.Title);
                string extractedDir = Path.Combine(catDir, titleSafe);
                if (Directory.Exists(extractedDir))
                {
                    item.IsDownloaded = true;
                    item.DownloadedPath = extractedDir;
                    return;
                }

                string exactFile = Path.Combine(catDir, item.TorrentFileName);
                if (File.Exists(exactFile) && !string.Equals(item.FileKind, "torrent", StringComparison.OrdinalIgnoreCase))
                {
                    item.IsDownloaded = true;
                    item.DownloadedPath = exactFile;
                    return;
                }

                // Fallback match by title stem inside category downloads folder (helpful for torrents)
                string normTitle = NormalizeForMatch(item.Title);
                if (normTitle.Length >= 4)
                {
                    string[] subDirs = SafeGetDirectories(catDir);
                    for (int i = 0; i < subDirs.Length; i++)
                    {
                        string dName = NormalizeForMatch(Path.GetFileName(subDirs[i]));
                        if (dName.Length >= 4 && (dName.Contains(normTitle) || normTitle.Contains(dName)))
                        {
                            item.IsDownloaded = true;
                            item.DownloadedPath = subDirs[i];
                            return;
                        }
                    }

                    string[] subFiles = SafeGetFiles(catDir, "*.*", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < subFiles.Length; i++)
                    {
                        string fExt = Path.GetExtension(subFiles[i]).ToLowerInvariant();
                        if (fExt == ".torrent" || fExt == ".aria2" || fExt == ".part" || fExt == ".tmp") continue;
                        string fName = NormalizeForMatch(Path.GetFileNameWithoutExtension(subFiles[i]));
                        if (fName.Length >= 4 && (fName.Contains(normTitle) || normTitle.Contains(fName)))
                        {
                            item.IsDownloaded = true;
                            item.DownloadedPath = subFiles[i];
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        private static string NormalizeForMatch(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char ch = char.ToLowerInvariant(s[i]);
                if ((ch >= 'a' && ch <= 'z') || (ch >= '0' && ch <= '9'))
                {
                    sb.Append(ch);
                }
            }
            return sb.ToString();
        }

        private static string SanitizeSimple(string name)
        {
            if (string.IsNullOrEmpty(name)) return "Geral";
            char[] invalid = Path.GetInvalidFileNameChars();
            string clean = name;
            for (int i = 0; i < invalid.Length; i++)
            {
                clean = clean.Replace(invalid[i], '_');
            }
            return clean.Trim();
        }

        private static void ResolveCachedReleaseDate(GameItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.Id)) return;
            try
            {
                string metaPath = Path.Combine(SettingsStore.GetMetadataDirectory(), item.Id + ".json");
                if (!File.Exists(metaPath)) return;
                string raw = File.ReadAllText(metaPath, Encoding.UTF8);
                int idx = raw.IndexOf("\"releaseDate\"", StringComparison.OrdinalIgnoreCase);
                if (idx < 0) return;
                int colon = raw.IndexOf(':', idx);
                if (colon < 0) return;
                int q1 = raw.IndexOf('"', colon + 1);
                if (q1 < 0) return;
                int q2 = raw.IndexOf('"', q1 + 1);
                if (q2 <= q1) return;
                string rd = raw.Substring(q1 + 1, q2 - q1 - 1).Trim();
                DateTime dt;
                if (DateTime.TryParse(rd, System.Globalization.CultureInfo.GetCultureInfo("pt-BR"), System.Globalization.DateTimeStyles.None, out dt) ||
                    DateTime.TryParse(rd, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out dt))
                {
                    item.ReleaseDateTicks = dt.Ticks;
                }
            }
            catch { }
        }

        public static void ResolveCover(GameItem item, CoverOverrideMap overrides)
        {
            string dir = Path.GetDirectoryName(item.TorrentPath);
            string baseName = Path.GetFileNameWithoutExtension(item.TorrentPath);

            // Priority 1: Explicit override in covers_map.json
            string mappedFile;
            if (overrides != null && overrides.Covers != null && overrides.Covers.TryGetValue(item.Id, out mappedFile))
            {
                if (File.Exists(mappedFile))
                {
                    item.HasLocalCover = true;
                    item.CoverSource = "steamgriddb";
                    item.CoverUrl = "/api/cover?id=" + Uri.EscapeDataString(item.Id) + "&t=" + File.GetLastWriteTimeUtc(mappedFile).Ticks;
                    return;
                }
            }

            // Priority 2: Cached cover in covers directory by game ID (or portable pack ID)
            string cached = FindCachedCoverByCandidateIds(item);
            if (!string.IsNullOrEmpty(cached))
            {
                item.HasLocalCover = true;
                item.CoverSource = "steamgriddb";
                item.CoverUrl = "/api/cover?id=" + Uri.EscapeDataString(item.Id) + "&t=" + File.GetLastWriteTimeUtc(cached).Ticks;
                return;
            }

            // Priority 3: Local image right beside the game/torrent file (e.g., from Telegram!)
            if (!string.IsNullOrEmpty(dir))
            {
                for (int i = 0; i < ImageExts.Length; i++)
                {
                    string sideBySide = Path.Combine(dir, baseName + ImageExts[i]);
                    if (File.Exists(sideBySide))
                    {
                        item.HasLocalCover = true;
                        item.CoverSource = "local";
                        item.CoverUrl = "/api/cover?id=" + Uri.EscapeDataString(item.Id) + "&t=" + File.GetLastWriteTimeUtc(sideBySide).Ticks;
                        return;
                    }
                }

                // Also check cover.jpg / folder.jpg inside a single-game subfolder
                string[] commonNames = new string[] { "cover", "poster", "folder", "boxart" };
                if (CollectSupportedFiles(dir, SearchOption.TopDirectoryOnly).Count == 1)
                {
                    for (int c = 0; c < commonNames.Length; c++)
                    {
                        for (int i = 0; i < ImageExts.Length; i++)
                        {
                            string candidate = Path.Combine(dir, commonNames[c] + ImageExts[i]);
                            if (File.Exists(candidate))
                            {
                                item.HasLocalCover = true;
                                item.CoverSource = "local";
                                item.CoverUrl = "/api/cover?id=" + Uri.EscapeDataString(item.Id) + "&t=" + File.GetLastWriteTimeUtc(candidate).Ticks;
                                return;
                            }
                        }
                    }
                }
            }

            item.HasLocalCover = false;
            item.CoverSource = "none";
            item.CoverUrl = "";
        }

        private static string FindCachedCoverByCandidateIds(GameItem item)
        {
            if (item == null) return null;
            List<string> candidateIds = new List<string>();
            if (!string.IsNullOrEmpty(item.Id)) candidateIds.Add(item.Id);

            if (!string.IsNullOrEmpty(item.TorrentFileName))
            {
                string cat = item.Category ?? "";
                string relPath = (string.IsNullOrEmpty(cat) || string.Equals(cat, "Geral", StringComparison.OrdinalIgnoreCase))
                    ? item.TorrentFileName
                    : Path.Combine(cat, item.TorrentFileName);
                string relId = MakeId(relPath.ToLowerInvariant());
                if (!candidateIds.Contains(relId)) candidateIds.Add(relId);

                string originId = MakeId(("c:\\users\\ed\\downloads\\biblioteca_torrent_tilty\\biblioteca_torrent_tilty\\jogos\\" + relPath).ToLowerInvariant());
                if (!candidateIds.Contains(originId)) candidateIds.Add(originId);
            }

            List<string> coverDirs = new List<string>();
            string primaryCovers = SettingsStore.GetCoversDirectory();
            if (!string.IsNullOrEmpty(primaryCovers) && Directory.Exists(primaryCovers)) coverDirs.Add(primaryCovers);

            string portableCovers = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "TiltyData", "covers");
            if (Directory.Exists(portableCovers) && !string.Equals(portableCovers, primaryCovers, StringComparison.OrdinalIgnoreCase))
            {
                coverDirs.Add(portableCovers);
            }

            for (int d = 0; d < coverDirs.Count; d++)
            {
                for (int c = 0; c < candidateIds.Count; c++)
                {
                    for (int i = 0; i < ImageExts.Length; i++)
                    {
                        string path = Path.Combine(coverDirs[d], candidateIds[c] + ImageExts[i]);
                        if (File.Exists(path)) return path;
                    }
                }
            }
            return null;
        }

        public static string FindCoverFilePath(GameItem item, CoverOverrideMap overrides)
        {
            if (item == null) return null;

            string mappedFile;
            if (overrides != null && overrides.Covers != null && overrides.Covers.TryGetValue(item.Id, out mappedFile))
            {
                if (File.Exists(mappedFile)) return mappedFile;
            }

            string cached = FindCachedCoverByCandidateIds(item);
            if (!string.IsNullOrEmpty(cached)) return cached;

            string dir = Path.GetDirectoryName(item.TorrentPath);
            string baseName = Path.GetFileNameWithoutExtension(item.TorrentPath);
            if (!string.IsNullOrEmpty(dir))
            {
                for (int i = 0; i < ImageExts.Length; i++)
                {
                    string sideBySide = Path.Combine(dir, baseName + ImageExts[i]);
                    if (File.Exists(sideBySide)) return sideBySide;
                }

                string[] commonNames = new string[] { "cover", "poster", "folder", "boxart" };
                if (CollectSupportedFiles(dir, SearchOption.TopDirectoryOnly).Count == 1)
                {
                    for (int c = 0; c < commonNames.Length; c++)
                    {
                        for (int i = 0; i < ImageExts.Length; i++)
                        {
                            string candidate = Path.Combine(dir, commonNames[c] + ImageExts[i]);
                            if (File.Exists(candidate)) return candidate;
                        }
                    }
                }
            }
            return null;
        }

        private static string[] SafeGetFiles(string path, string pattern, SearchOption opt)
        {
            try { return Directory.GetFiles(path, pattern, opt); }
            catch { return new string[0]; }
        }

        private static string[] SafeGetDirectories(string path)
        {
            try { return Directory.GetDirectories(path); }
            catch { return new string[0]; }
        }

        public static string MakeId(string input)
        {
            using (MD5 md5 = MD5.Create())
            {
                byte[] bytes = md5.ComputeHash(Encoding.UTF8.GetBytes(input ?? ""));
                StringBuilder sb = new StringBuilder(32);
                for (int i = 0; i < bytes.Length; i++)
                {
                    sb.Append(bytes[i].ToString("x2"));
                }
                return sb.ToString();
            }
        }

        private static readonly HashSet<string> PlayableRomOnlyExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".iso", ".xex", ".nsp", ".xci", ".nsz", ".xcz",
            ".cso", ".pbp", ".rvz", ".wbfs", ".gcm",
            ".3ds", ".cia", ".cci", ".nds",
            ".z64", ".n64", ".v64", ".sfc", ".smc", ".nes",
            ".gba", ".gbc", ".gb", ".gen", ".md", ".smd", ".chd", ".cue"
        };

        public static List<GameItem> ScanDownloadedAndManualGames(AppSettings settings)
        {
            List<GameItem> list = new List<GameItem>();
            if (settings == null) return list;

            CoverOverrideMap overrides = SettingsStore.LoadCoverOverrides();
            HashSet<string> seenPaths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> hiddenPaths = new HashSet<string>(settings.HiddenDownloadedPaths ?? new List<string>(), StringComparer.OrdinalIgnoreCase);
            HashSet<string> favIds = new HashSet<string>(settings.LibraryFavoriteIds ?? new List<string>(), StringComparer.OrdinalIgnoreCase);

            // 1. Scan DownloadsFolder directly so every downloaded Xbox/PS3/PS2/PSP/Switch/Retro game always appears!
            // Group files inside the same subfolder (e.g. Switch base + update + DLC) into ONE representative base game!
            string dlBase = !string.IsNullOrEmpty(settings.DownloadsFolder)
                ? settings.DownloadsFolder
                : SettingsStore.GetDownloadsDirectoryFallback();
            if (!string.IsNullOrEmpty(dlBase) && Directory.Exists(dlBase))
            {
                List<string> dlFiles = CollectPlayableFilesShallow(dlBase, 4);
                Dictionary<string, List<string>> byFolder = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < dlFiles.Count; i++)
                {
                    string f = dlFiles[i];
                    if (hiddenPaths.Contains(f)) continue;
                    string parent = Path.GetDirectoryName(f) ?? dlBase;
                    string cat = InferCategoryFromPath(f, dlBase);
                    string catRoot = Path.Combine(dlBase, cat);
                    // Group only when files are inside a game subfolder (e.g. Downloads\Nintendo Switch\Hollow Knight\...)
                    string groupKey = string.Equals(Path.GetFullPath(parent).TrimEnd('\\'), Path.GetFullPath(catRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)
                        ? f
                        : parent;
                    List<string> grp;
                    if (!byFolder.TryGetValue(groupKey, out grp))
                    {
                        grp = new List<string>();
                        byFolder[groupKey] = grp;
                    }
                    grp.Add(f);
                }

                foreach (KeyValuePair<string, List<string>> kv in byFolder)
                {
                    string picked = PickBestGameFile(kv.Value);
                    if (string.IsNullOrEmpty(picked) || seenPaths.Contains(picked) || hiddenPaths.Contains(picked)) continue;
                    seenPaths.Add(picked);
                    string cat = InferCategoryFromPath(picked, dlBase);
                    GameItem g = BuildDownloadedGameItem(picked, cat, overrides, favIds);
                    if (g != null && !hiddenPaths.Contains(g.Id))
                    {
                        int nszCnt = 0;
                        for (int k = 0; k < kv.Value.Count; k++)
                        {
                            string kExt = (Path.GetExtension(kv.Value[k]) ?? "").ToLowerInvariant();
                            if (kExt == ".nsz" || kExt == ".xcz") nszCnt++;
                        }
                        g.NszCount = nszCnt;
                        g.HasNszInFolder = nszCnt > 0;
                        list.Add(g);
                    }
                }
            }

            // 2. Include previously PC-scanned emulator games
            if (settings.ScannedEmulatorGamePaths != null)
            {
                for (int i = 0; i < settings.ScannedEmulatorGamePaths.Count; i++)
                {
                    string f = settings.ScannedEmulatorGamePaths[i];
                    if (string.IsNullOrEmpty(f) || !File.Exists(f) || seenPaths.Contains(f) || hiddenPaths.Contains(f)) continue;
                    seenPaths.Add(f);
                    string cat = InferCategoryFromPath(f, "");
                    GameItem g = BuildDownloadedGameItem(f, cat, overrides, favIds);
                    if (g != null && !hiddenPaths.Contains(g.Id)) list.Add(g);
                }
            }

            // 3. Include manually added emulator games
            if (settings.ManualEmulatorGames != null)
            {
                for (int i = 0; i < settings.ManualEmulatorGames.Count; i++)
                {
                    ManualEmulatorGameConfig m = settings.ManualEmulatorGames[i];
                    if (m == null || string.IsNullOrEmpty(m.FilePath) || !File.Exists(m.FilePath) || seenPaths.Contains(m.FilePath) || hiddenPaths.Contains(m.FilePath)) continue;
                    seenPaths.Add(m.FilePath);
                    string cat = !string.IsNullOrEmpty(m.Category) ? m.Category : InferCategoryFromPath(m.FilePath, "");
                    GameItem g = BuildDownloadedGameItem(m.FilePath, cat, overrides, favIds);
                    if (g != null && !hiddenPaths.Contains(g.Id))
                    {
                        if (!string.IsNullOrEmpty(m.Title))
                        {
                            g.Title = m.Title;
                            g.CleanQuery = m.Title;
                        }
                        list.Add(g);
                    }
                }
            }

            return list;
        }

        public static List<string> ScanFolderForEmulatorGames(string folder)
        {
            List<string> found = new List<string>();
            if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return found;
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            CollectPlayableInUserFolder(folder, 6, found, seen);
            return found;
        }

        private static void CollectPlayableInUserFolder(string dir, int depth, List<string> results, HashSet<string> seen)
        {
            if (depth < 0 || string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || results.Count >= 400) return;
            try
            {
                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string name = Path.GetFileName(f);
                    string ext = Path.GetExtension(f);
                    bool isSpecial = string.Equals(name, "EBOOT.BIN", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(name, "default.xex", StringComparison.OrdinalIgnoreCase);
                    bool isRomExt = !string.IsNullOrEmpty(ext) && (PlayableRomOnlyExts.Contains(ext) || string.Equals(ext, ".iso", StringComparison.OrdinalIgnoreCase));
                    if (!isSpecial && !isRomExt) continue;
                    if (string.Equals(ext, ".md", StringComparison.OrdinalIgnoreCase) && !IsInGameOrConsoleFolder(f)) continue;
                    if (seen.Add(f))
                    {
                        results.Add(f);
                        if (results.Count >= 400) return;
                    }
                }
                if (depth == 0) return;
                string[] dirs = Directory.GetDirectories(dir);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string dn = Path.GetFileName(dirs[i]).ToLowerInvariant();
                    if (dn == "emulators" || dn == "bios" || dn == "firmware" || dn == "saves" || dn == "states" || dn == "cache") continue;
                    CollectPlayableInUserFolder(dirs[i], depth - 1, results, seen);
                }
            }
            catch { }
        }

        public static List<string> ScanEntirePcForEmulatorGames(string downloadsFolder)
        {
            List<string> found = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            List<string> roots = new List<string>();

            if (!string.IsNullOrEmpty(downloadsFolder) && Directory.Exists(downloadsFolder)) roots.Add(downloadsFolder);
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string[] userDirs = new string[]
            {
                Path.Combine(userProf, "Downloads"),
                Path.Combine(userProf, "Documents"),
                Path.Combine(userProf, "Desktop")
            };
            for (int i = 0; i < userDirs.Length; i++)
            {
                if (Directory.Exists(userDirs[i])) roots.Add(userDirs[i]);
            }

            try
            {
                DriveInfo[] drives = DriveInfo.GetDrives();
                string sysRoot = Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\";
                string[] commonNames = new string[] { "Jogos", "Games", "ROMs", "Roms", "Emuladores", "Emulators", "Xbox 360", "Xbox360", "PS2", "PS3", "PSP", "Switch", "Nintendo" };
                for (int d = 0; d < drives.Length; d++)
                {
                    if (!drives[d].IsReady || (drives[d].DriveType != DriveType.Fixed && drives[d].DriveType != DriveType.Removable)) continue;
                    string root = drives[d].RootDirectory.FullName;
                    if (!string.Equals(root, sysRoot, StringComparison.OrdinalIgnoreCase))
                    {
                        // Secondary HDs/SSDs: scan the entire drive (skipping system/recycle folders)
                        if (!roots.Contains(root)) roots.Add(root);
                    }
                    else
                    {
                        for (int c = 0; c < commonNames.Length; c++)
                        {
                            string cand = Path.Combine(root, commonNames[c]);
                            if (Directory.Exists(cand) && !roots.Contains(cand)) roots.Add(cand);
                        }
                    }
                }
            }
            catch { }

            for (int r = 0; r < roots.Count; r++)
            {
                int depth = roots[r].Length <= 3 ? 5 : 4;
                List<string> files = CollectPlayableFilesShallow(roots[r], depth);
                for (int i = 0; i < files.Count; i++)
                {
                    if (!seen.Contains(files[i]))
                    {
                        seen.Add(files[i]);
                        found.Add(files[i]);
                    }
                }
                if (found.Count >= 400) break;
            }
            return found;
        }

        private static List<string> CollectPlayableFilesShallow(string dir, int maxDepth)
        {
            List<string> results = new List<string>();
            CollectPlayableRecursive(dir, maxDepth, results);
            return results;
        }

        private static readonly HashSet<string> AmbiguousRomExts = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            ".md", ".bin", ".img", ".iso", ".cue", ".mdf", ".mds", ".nrg"
        };

        private static bool IsInGameOrConsoleFolder(string filePath)
        {
            string low = (filePath ?? "").ToLowerInvariant();
            string ext = (Path.GetExtension(filePath) ?? "").ToLowerInvariant();
            string sysRoot = (Path.GetPathRoot(Environment.SystemDirectory) ?? "C:\\").ToLowerInvariant();
            if (ext == ".iso" && !low.StartsWith(sysRoot))
            {
                string fname = (Path.GetFileName(filePath) ?? "").ToLowerInvariant();
                if (!fname.Contains("windows") && !fname.Contains("win10") && !fname.Contains("win11") && !fname.Contains("ubuntu") && !fname.Contains("office"))
                    return true;
            }
            string[] hints = new string[]
            {
                "\\jogos\\", "\\games\\", "\\roms\\", "\\emuladores\\", "\\emulators\\",
                "\\ps1\\", "\\ps2\\", "\\ps3\\", "\\psp\\", "\\psx\\", "\\playstation",
                "\\xbox", "\\switch\\", "\\nintendo", "\\wii", "\\gamecube",
                "\\mega drive", "\\genesis", "\\sega", "\\saturn", "\\dreamcast",
                "\\liquidvault jogos\\"
            };
            for (int i = 0; i < hints.Length; i++)
            {
                if (low.Contains(hints[i])) return true;
            }
            return false;
        }

        private static void CollectPlayableRecursive(string dir, int depth, List<string> results)
        {
            if (depth < 0 || string.IsNullOrEmpty(dir) || !Directory.Exists(dir) || results.Count >= 400) return;
            // Skip folders with an active/incomplete aria2 download control file
            if (File.Exists(dir.TrimEnd('\\') + ".aria2")) return;
            try
            {
                string[] files = Directory.GetFiles(dir);
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    if (File.Exists(f + ".aria2") || File.Exists(f + ".part") || File.Exists(f + ".tmp")) continue;
                    string name = Path.GetFileName(f);
                    string ext = Path.GetExtension(f);
                    bool isSpecial = string.Equals(name, "EBOOT.BIN", StringComparison.OrdinalIgnoreCase) ||
                                     string.Equals(name, "default.xex", StringComparison.OrdinalIgnoreCase);
                    bool isRomExt = !string.IsNullOrEmpty(ext) && PlayableRomOnlyExts.Contains(ext);
                    if (!isSpecial && !isRomExt) continue;

                    if (!isSpecial && AmbiguousRomExts.Contains(ext))
                    {
                        // Ignore README.md, Windows ISOs, BIOS .bin, etc. unless clearly inside a game/console folder
                        if (!IsInGameOrConsoleFolder(f)) continue;
                        string nlow = name.ToLowerInvariant();
                        if (nlow.Contains("readme") || nlow.Contains("windows") || nlow.Contains("ubuntu") || nlow.Contains("bios")) continue;
                    }

                    results.Add(f);
                    if (results.Count >= 400) return;
                }
                if (depth == 0) return;
                string[] dirs = Directory.GetDirectories(dir);
                for (int i = 0; i < dirs.Length; i++)
                {
                    string dn = Path.GetFileName(dirs[i]).ToLowerInvariant();
                    if (dn == "windows" || dn == "program files" || dn == "program files (x86)" || dn == "appdata" ||
                        dn == "$recycle.bin" || dn == "system volume information" || dn == "node_modules" ||
                        dn == "emulators" || dn == "cores" || dn == "assets" || dn == "shaders" ||
                        dn == "nand" || dn == "dev_hdd0" || dn == "bios" || dn == "firmware" ||
                        dn == "trophiesdata" || dn == "tiltydata" || dn == "saves" || dn == "states" ||
                        dn == "cache" || dn == ".git" || dn == "deps" || dn == "src")
                        continue;
                    CollectPlayableRecursive(dirs[i], depth - 1, results);
                }
            }
            catch { }
        }

        public static string InferCategoryFromPath(string filePath, string baseFolder)
        {
            string lowerPath = (filePath ?? "").ToLowerInvariant();
            string ext = (Path.GetExtension(filePath) ?? "").ToLowerInvariant();
            string name = (Path.GetFileName(filePath) ?? "").ToLowerInvariant();

            if (!string.IsNullOrEmpty(baseFolder) && lowerPath.StartsWith(baseFolder.ToLowerInvariant()))
            {
                string rel = filePath.Substring(baseFolder.Length).TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                int idx = rel.IndexOf(Path.DirectorySeparatorChar);
                if (idx > 0) return rel.Substring(0, idx);
            }

            if (lowerPath.Contains("xbox 360") || lowerPath.Contains("xbox360") || ext == ".xex") return "Xbox 360";
            if (lowerPath.Contains("ps3") || lowerPath.Contains("playstation 3") || name == "eboot.bin") return "PlayStation 3";
            if (lowerPath.Contains("ps2") || lowerPath.Contains("playstation 2")) return "PlayStation 2";
            if (lowerPath.Contains("psp") || ext == ".cso" || ext == ".pbp") return "PSP";
            if (lowerPath.Contains("ps1") || lowerPath.Contains("psx") || lowerPath.Contains("playstation 1")) return "PlayStation 1";
            if (lowerPath.Contains("switch") || ext == ".nsp" || ext == ".xci" || ext == ".nsz" || ext == ".xcz") return "Nintendo Switch";
            if (lowerPath.Contains("3ds") || ext == ".3ds" || ext == ".cia" || ext == ".cci") return "Nintendo 3DS";
            if (lowerPath.Contains("nds") || ext == ".nds") return "Nintendo DS";
            if (lowerPath.Contains("wii") || lowerPath.Contains("gamecube") || ext == ".rvz" || ext == ".wbfs" || ext == ".gcm") return "Wii / GameCube";
            if (lowerPath.Contains("n64") || lowerPath.Contains("nintendo 64") || ext == ".z64" || ext == ".n64" || ext == ".v64") return "Nintendo 64";
            if (lowerPath.Contains("snes") || lowerPath.Contains("super nintendo") || ext == ".sfc" || ext == ".smc") return "Super Nintendo";
            if (lowerPath.Contains("gba") || ext == ".gba") return "GBA";
            if (ext == ".gb" || ext == ".gbc") return "Game Boy";
            if (ext == ".nes") return "Nintendo (NES)";
            if (ext == ".gen" || ext == ".md" || ext == ".smd") return "Mega Drive";
            return "Emulador";
        }

        private static GameItem BuildDownloadedGameItem(string filePath, string category, CoverOverrideMap overrides, HashSet<string> favIds)
        {
            try
            {
                FileInfo fi = new FileInfo(filePath);
                if (!fi.Exists) return null;
                string nameNoExt = Path.GetFileNameWithoutExtension(filePath);
                if (string.Equals(Path.GetFileName(filePath), "default.xex", StringComparison.OrdinalIgnoreCase) ||
                    string.Equals(Path.GetFileName(filePath), "EBOOT.BIN", StringComparison.OrdinalIgnoreCase))
                {
                    DirectoryInfo parent = fi.Directory;
                    if (parent != null && (string.Equals(parent.Name, "USRDIR", StringComparison.OrdinalIgnoreCase) || string.Equals(parent.Name, "PS3_GAME", StringComparison.OrdinalIgnoreCase)))
                    {
                        parent = parent.Parent != null ? parent.Parent.Parent : parent;
                    }
                    if (parent != null) nameNoExt = parent.Name;
                }
                string cleanTitle = NameCleaner.CleanTitle(nameNoExt);
                string ext = Path.GetExtension(filePath).TrimStart('.').ToUpperInvariant();
                if (string.IsNullOrEmpty(ext)) ext = "ROM";
                string id = MakeId("dl:" + filePath.ToLowerInvariant());

                GameItem item = new GameItem
                {
                    Id = id,
                    InfoHash = "",
                    Title = cleanTitle,
                    CleanQuery = cleanTitle,
                    Category = string.IsNullOrEmpty(category) ? "Emulador" : category,
                    CategoryId = MakeId(string.IsNullOrEmpty(category) ? "Emulador" : category),
                    TorrentPath = filePath,
                    TorrentFileName = fi.Name,
                    FileKind = "rom",
                    FileFormat = ext,
                    TotalSizeBytes = fi.Length,
                    SizeFormatted = NameCleaner.FormatBytes(fi.Length),
                    LastModifiedUtc = fi.LastWriteTimeUtc.Ticks,
                    TotalFilesCount = 1,
                    IsDownloaded = true,
                    DownloadedPath = filePath,
                    HasNszInFolder = ext == "NSZ" || ext == "XCZ",
                    NszCount = (ext == "NSZ" || ext == "XCZ") ? 1 : 0,
                    IsFavorite = favIds != null && favIds.Contains(id),
                    Files = new List<TorrentFileEntry> { new TorrentFileEntry { Path = fi.Name, SizeBytes = fi.Length } }
                };
                ResolveCover(item, overrides);
                return item;
            }
            catch { return null; }
        }

        public static bool IsSwitchUpdateOrDlc(string filePath)
        {
            string name = (Path.GetFileName(filePath) ?? "").ToLowerInvariant();
            if (name.Contains("[upd]") || name.Contains("_upd") || name.Contains(" upd") ||
                name.Contains("[dlc]") || name.Contains("update") || name.Contains("800]"))
            {
                return true;
            }
            int vIdx = name.IndexOf("[v");
            if (vIdx >= 0)
            {
                int endIdx = name.IndexOf(']', vIdx);
                if (endIdx > vIdx + 2)
                {
                    string ver = name.Substring(vIdx + 2, endIdx - vIdx - 2);
                    if (ver != "0" && ver != "0.0") return true;
                }
            }
            return false;
        }

        private static string PickBestGameFile(List<string> files)
        {
            if (files == null || files.Count == 0) return "";
            if (files.Count == 1) return files[0];

            // Prefer base games (never Update/DLC!) in unpacked formats (.nsp, .xci, .iso, .cso),
            // and pick the largest file so base game wins over smaller Update/DLC files.
            string bestBaseUnpacked = "";
            long bestBaseUnpackedLen = -1;
            string bestBaseAny = "";
            long bestBaseAnyLen = -1;
            string bestFallback = "";
            long bestFallbackLen = -1;

            for (int i = 0; i < files.Count; i++)
            {
                string f = files[i];
                string ext = (Path.GetExtension(f) ?? "").ToLowerInvariant();
                long len = 0;
                try { len = new FileInfo(f).Length; } catch { }
                bool isUpd = IsSwitchUpdateOrDlc(f);

                if (!isUpd && ext != ".nsz" && ext != ".xcz" && len > bestBaseUnpackedLen)
                {
                    bestBaseUnpackedLen = len;
                    bestBaseUnpacked = f;
                }
                if (!isUpd && len > bestBaseAnyLen)
                {
                    bestBaseAnyLen = len;
                    bestBaseAny = f;
                }
                if (len > bestFallbackLen)
                {
                    bestFallbackLen = len;
                    bestFallback = f;
                }
            }
            if (!string.IsNullOrEmpty(bestBaseUnpacked)) return bestBaseUnpacked;
            if (!string.IsNullOrEmpty(bestBaseAny)) return bestBaseAny;
            return bestFallback;
        }
    }
}
