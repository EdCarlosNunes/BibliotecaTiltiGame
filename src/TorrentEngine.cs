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
    public class EngineInfo
    {
        public bool HasAria2 { get; set; }
        public string Aria2Path { get; set; }
        public bool HasQBittorrent { get; set; }
        public string QBittorrentPath { get; set; }
        public bool Has7Zip { get; set; }
        public string SevenZipPath { get; set; }
    }

    public class TorrentEngine
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 67108864 };
        private readonly object _lock = new object();
        private readonly Dictionary<string, DownloadItem> _downloads = new Dictionary<string, DownloadItem>();
        private readonly Dictionary<string, bool> _cancelFlags = new Dictionary<string, bool>();
        private Process _ariaProcess;
        private int _ariaPort = 0;
        private string _ariaSecret = "";

        public EngineInfo GetEngineInfo(AppSettings settings)
        {
            string aria = FindAria2Path();
            string qbit = FindQBittorrentPath(settings);
            string sz = EmulatorManager.Find7ZipPath();
            return new EngineInfo
            {
                HasAria2 = !string.IsNullOrEmpty(aria),
                Aria2Path = aria ?? "",
                HasQBittorrent = !string.IsNullOrEmpty(qbit),
                QBittorrentPath = qbit ?? "",
                Has7Zip = !string.IsNullOrEmpty(sz),
                SevenZipPath = sz ?? ""
            };
        }

        public static string FindAria2Path()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string[] candidates = new string[]
            {
                Path.Combine(exeDir, "aria2c.exe"),
                Path.Combine(exeDir, "bin", "aria2c.exe"),
                Path.Combine(SettingsStore.GetDataDirectory(), "bin", "aria2c.exe")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }

            string pathEnv = Environment.GetEnvironmentVariable("PATH") ?? "";
            string[] parts = pathEnv.Split(';');
            for (int i = 0; i < parts.Length; i++)
            {
                string dir = parts[i].Trim();
                if (string.IsNullOrEmpty(dir)) continue;
                string p = Path.Combine(dir, "aria2c.exe");
                if (File.Exists(p)) return p;
            }
            return null;
        }

        public static string FindQBittorrentPath(AppSettings settings)
        {
            if (settings != null && !string.IsNullOrEmpty(settings.QBittorrentPath) && File.Exists(settings.QBittorrentPath))
            {
                return settings.QBittorrentPath;
            }

            string[] candidates = new string[]
            {
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "qBittorrent", "qbittorrent.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "qBittorrent", "qbittorrent.exe"),
                Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "qBittorrent", "qbittorrent.exe")
            };
            for (int i = 0; i < candidates.Length; i++)
            {
                if (File.Exists(candidates[i])) return candidates[i];
            }
            return null;
        }

        public DownloadItem StartDownload(GameItem game, AppSettings settings, bool extractZip)
        {
            if (game == null || !File.Exists(game.TorrentPath))
            {
                throw new FileNotFoundException("Arquivo do jogo nao encontrado.");
            }

            string baseSave = !string.IsNullOrEmpty(settings.DownloadsFolder)
                ? settings.DownloadsFolder
                : SettingsStore.GetDownloadsDirectoryFallback();
            string catSafe = SanitizeFolderName(string.IsNullOrEmpty(game.Category) ? "Geral" : game.Category);
            string saveDir = Path.Combine(baseSave, catSafe);
            if (!Directory.Exists(saveDir))
            {
                Directory.CreateDirectory(saveDir);
            }

            if (!string.Equals(game.FileKind, "torrent", StringComparison.OrdinalIgnoreCase))
            {
                return StartDirectFileTransfer(game, saveDir, extractZip);
            }

            bool preferInternal = string.Equals(settings.DownloadMode, "internal", StringComparison.OrdinalIgnoreCase);
            string ariaPath = FindAria2Path();

            if (preferInternal && !string.IsNullOrEmpty(ariaPath))
            {
                return StartWithAria2(game, saveDir, ariaPath);
            }

            return StartWithQBittorrent(game, saveDir, settings);
        }

        private DownloadItem StartDirectFileTransfer(GameItem game, string saveDir, bool extractZip)
        {
            string sourcePath = game.TorrentPath;
            string destFile = Path.Combine(saveDir, Path.GetFileName(sourcePath));
            long fileSize = new FileInfo(sourcePath).Length;
            string id = "copy_" + Guid.NewGuid().ToString("N").Substring(0, 12);

            string extLower = (Path.GetExtension(sourcePath) ?? "").ToLowerInvariant();
            bool isZip = extLower == ".zip";
            bool is7zFormat = extLower == ".rar" || extLower == ".7z";
            string sevenZipPath = is7zFormat ? EmulatorManager.Find7ZipPath() : "";
            bool shouldExtract = extractZip && (isZip || (is7zFormat && !string.IsNullOrEmpty(sevenZipPath)));
            string extractDir = shouldExtract ? Path.Combine(saveDir, SanitizeFolderName(game.Title)) : saveDir;

            DownloadItem item = new DownloadItem
            {
                Id = id,
                GameId = game.Id,
                Title = game.Title,
                Category = game.Category,
                TorrentPath = sourcePath,
                SaveDir = shouldExtract ? extractDir : saveDir,
                OutputPath = shouldExtract ? extractDir : destFile,
                Engine = "filecopy",
                Status = "active",
                TotalBytes = fileSize,
                CompletedBytes = 0,
                DownloadSpeed = 0,
                UploadSpeed = 0,
                Connections = 1,
                Progress = 0,
                CoverUrl = game.CoverUrl
            };

            lock (_lock)
            {
                _downloads[id] = item;
                _cancelFlags[id] = false;
            }

            Thread t = new Thread((ThreadStart)delegate
            {
                try
                {
                    if (shouldExtract && is7zFormat)
                    {
                        item.Status = "extracting";
                        if (!Directory.Exists(extractDir))
                        {
                            Directory.CreateDirectory(extractDir);
                        }
                        ProcessStartInfo psi = new ProcessStartInfo();
                        psi.FileName = sevenZipPath;
                        psi.Arguments = string.Format("x -y -o\"{0}\" \"{1}\"", extractDir, sourcePath);
                        psi.CreateNoWindow = true;
                        psi.UseShellExecute = false;
                        psi.WindowStyle = ProcessWindowStyle.Hidden;

                        using (Process p = Process.Start(psi))
                        {
                            if (p == null)
                            {
                                throw new Exception("Nao foi possivel iniciar o 7-Zip para extrair o arquivo.");
                            }
                            while (!p.WaitForExit(350))
                            {
                                if (IsCancelled(id))
                                {
                                    try { p.Kill(); } catch { }
                                    item.Status = "paused";
                                    return;
                                }
                                item.Progress = Math.Min(92.0, item.Progress + 2.0);
                            }
                            if (p.ExitCode != 0)
                            {
                                throw new Exception("Falha na extracao via 7-Zip (codigo " + p.ExitCode + ").");
                            }
                        }
                        string consoleKey = EmulatorManager.DetectConsoleKey(item.Category, "");
                        string promoted = CleanupAndPromoteScope(
                            new List<string> { extractDir },
                            new List<string>(),
                            saveDir,
                            consoleKey,
                            item.Title
                        );
                        if (!string.IsNullOrEmpty(promoted)) item.OutputPath = promoted;

                        item.Progress = 100.0;
                        item.CompletedBytes = item.TotalBytes;
                        item.DownloadSpeed = 0;
                        item.Status = "complete";
                        return;
                    }

                    if (shouldExtract)
                    {
                        item.Status = "extracting";
                        if (!Directory.Exists(extractDir))
                        {
                            Directory.CreateDirectory(extractDir);
                        }
                        using (ZipArchive arch = ZipFile.OpenRead(sourcePath))
                        {
                            long totalUncompressed = 0;
                            foreach (ZipArchiveEntry e in arch.Entries) totalUncompressed += e.Length;
                            if (totalUncompressed <= 0) totalUncompressed = fileSize;
                            item.TotalBytes = totalUncompressed;

                            long extracted = 0;
                            Stopwatch sw = Stopwatch.StartNew();
                            foreach (ZipArchiveEntry entry in arch.Entries)
                            {
                                if (IsCancelled(id))
                                {
                                    item.Status = "paused";
                                    return;
                                }
                                string fullOut = Path.GetFullPath(Path.Combine(extractDir, entry.FullName));
                                if (!fullOut.StartsWith(Path.GetFullPath(extractDir), StringComparison.OrdinalIgnoreCase))
                                {
                                    continue;
                                }
                                if (string.IsNullOrEmpty(entry.Name))
                                {
                                    Directory.CreateDirectory(fullOut);
                                    continue;
                                }
                                string parent = Path.GetDirectoryName(fullOut);
                                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                                {
                                    Directory.CreateDirectory(parent);
                                }
                                using (Stream src = entry.Open())
                                using (FileStream dst = new FileStream(fullOut, FileMode.Create, FileAccess.Write, FileShare.None))
                                {
                                    byte[] buf = new byte[1048576];
                                    int r;
                                    while ((r = src.Read(buf, 0, buf.Length)) > 0)
                                    {
                                        if (IsCancelled(id))
                                        {
                                            item.Status = "paused";
                                            return;
                                        }
                                        dst.Write(buf, 0, r);
                                        extracted += r;
                                        item.CompletedBytes = extracted;
                                        double secs = Math.Max(0.1, sw.Elapsed.TotalSeconds);
                                        item.DownloadSpeed = (long)(extracted / secs);
                                        item.Progress = Math.Min(100.0, (extracted * 100.0) / Math.Max(1, totalUncompressed));
                                    }
                                }
                            }
                        }
                        string consoleKey = EmulatorManager.DetectConsoleKey(item.Category, "");
                        string promoted = CleanupAndPromoteScope(
                            new List<string> { extractDir },
                            new List<string>(),
                            saveDir,
                            consoleKey,
                            item.Title
                        );
                        if (!string.IsNullOrEmpty(promoted)) item.OutputPath = promoted;

                        item.Progress = 100.0;
                        item.CompletedBytes = item.TotalBytes;
                        item.DownloadSpeed = 0;
                        item.Status = "complete";
                        return;
                    }

                    // If source is already inside saveDir, just mark complete immediately
                    if (string.Equals(Path.GetFullPath(sourcePath), Path.GetFullPath(destFile), StringComparison.OrdinalIgnoreCase))
                    {
                        item.CompletedBytes = fileSize;
                        item.Progress = 100.0;
                        item.Status = "complete";
                        return;
                    }

                    byte[] buffer = new byte[1048576];
                    long copied = 0;
                    Stopwatch copySw = Stopwatch.StartNew();
                    using (FileStream fsIn = new FileStream(sourcePath, FileMode.Open, FileAccess.Read, FileShare.Read))
                    using (FileStream fsOut = new FileStream(destFile, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        int read;
                        while ((read = fsIn.Read(buffer, 0, buffer.Length)) > 0)
                        {
                            if (IsCancelled(id))
                            {
                                item.Status = "paused";
                                return;
                            }
                            fsOut.Write(buffer, 0, read);
                            copied += read;
                            item.CompletedBytes = copied;
                            double secs = Math.Max(0.1, copySw.Elapsed.TotalSeconds);
                            item.DownloadSpeed = (long)(copied / secs);
                            item.Progress = fileSize > 0 ? Math.Min(100.0, (copied * 100.0) / fileSize) : 100.0;
                        }
                    }

                    item.Progress = 100.0;
                    item.DownloadSpeed = 0;
                    item.Status = "complete";
                }
                catch (Exception ex)
                {
                    item.Status = "error";
                    item.ErrorMessage = ex.Message;
                }
            });
            t.IsBackground = true;
            t.Start();

            return item;
        }

        private bool IsCancelled(string id)
        {
            lock (_lock)
            {
                bool flag;
                return _cancelFlags.TryGetValue(id, out flag) && flag;
            }
        }

        private DownloadItem StartWithAria2(GameItem game, string saveDir, string ariaPath)
        {
            EnsureAria2Running(ariaPath);

            byte[] torrentBytes = File.ReadAllBytes(game.TorrentPath);
            string b64 = Convert.ToBase64String(torrentBytes);

            Dictionary<string, object> options = new Dictionary<string, object>();
            options["dir"] = saveDir;
            options["seed-time"] = "0";
            options["bt-save-metadata"] = "false";
            options["allow-overwrite"] = "false";
            options["auto-file-renaming"] = "false";

            object[] rpcParams = new object[]
            {
                "token:" + _ariaSecret,
                b64,
                new object[0],
                options
            };

            Dictionary<string, object> resp = CallAriaRpc("aria2.addTorrent", rpcParams);
            if (resp == null || !resp.ContainsKey("result"))
            {
                string err = "Falha ao iniciar torrent no motor interno.";
                if (resp != null && resp.ContainsKey("error"))
                {
                    Dictionary<string, object> errObj = resp["error"] as Dictionary<string, object>;
                    if (errObj != null && errObj.ContainsKey("message"))
                    {
                        err = errObj["message"].ToString();
                    }
                }
                throw new Exception(err);
            }

            string gid = resp["result"].ToString();
            DownloadItem item = new DownloadItem
            {
                Id = gid,
                GameId = game.Id,
                Title = game.Title,
                Category = game.Category,
                TorrentPath = game.TorrentPath,
                SaveDir = saveDir,
                OutputPath = saveDir,
                Engine = "aria2",
                Status = "active",
                TotalBytes = game.TotalSizeBytes,
                CompletedBytes = 0,
                DownloadSpeed = 0,
                UploadSpeed = 0,
                Connections = 0,
                Progress = 0,
                CoverUrl = game.CoverUrl
            };

            lock (_lock)
            {
                _downloads[gid] = item;
            }
            return item;
        }

        private DownloadItem StartWithQBittorrent(GameItem game, string saveDir, AppSettings settings)
        {
            string qbit = FindQBittorrentPath(settings);
            if (!string.IsNullOrEmpty(qbit))
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = qbit;
                psi.Arguments = string.Format("--save-path=\"{0}\" \"{1}\"", saveDir, game.TorrentPath);
                psi.UseShellExecute = true;
                Process.Start(psi);
            }
            else
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = game.TorrentPath;
                psi.UseShellExecute = true;
                Process.Start(psi);
            }

            string id = "ext_" + game.Id;
            DownloadItem item = new DownloadItem
            {
                Id = id,
                GameId = game.Id,
                Title = game.Title,
                Category = game.Category,
                TorrentPath = game.TorrentPath,
                SaveDir = saveDir,
                OutputPath = saveDir,
                Engine = "qbittorrent",
                Status = "external",
                TotalBytes = game.TotalSizeBytes,
                CompletedBytes = 0,
                DownloadSpeed = 0,
                UploadSpeed = 0,
                Connections = 0,
                Progress = 0,
                CoverUrl = game.CoverUrl
            };

            lock (_lock)
            {
                _downloads[id] = item;
            }
            return item;
        }

        public List<DownloadItem> GetDownloads()
        {
            List<DownloadItem> list = new List<DownloadItem>();
            lock (_lock)
            {
                foreach (KeyValuePair<string, DownloadItem> kv in _downloads)
                {
                    list.Add(kv.Value);
                }
            }

            for (int i = 0; i < list.Count; i++)
            {
                DownloadItem d = list[i];
                if (d.Engine == "aria2" && _ariaProcess != null && !_ariaProcess.HasExited)
                {
                    RefreshAria2Item(d);
                }
            }

            return list;
        }

        private void RefreshAria2Item(DownloadItem item)
        {
            try
            {
                object[] rpcParams = new object[]
                {
                    "token:" + _ariaSecret,
                    item.Id,
                    new string[] { "status", "totalLength", "completedLength", "downloadSpeed", "uploadSpeed", "connections", "numSeeders", "errorMessage", "dir", "files" }
                };
                Dictionary<string, object> resp = CallAriaRpc("aria2.tellStatus", rpcParams);
                if (resp == null || !resp.ContainsKey("result")) return;

                Dictionary<string, object> res = resp["result"] as Dictionary<string, object>;
                if (res == null) return;

                string ariaStatus = GetStr(res, "status", item.Status);
                if (!item.PostProcessing)
                {
                    item.Status = ariaStatus;
                }
                long total = GetLong(res, "totalLength");
                long done = GetLong(res, "completedLength");
                if (total > 0) item.TotalBytes = total;
                item.CompletedBytes = done;
                item.DownloadSpeed = GetLong(res, "downloadSpeed");
                item.UploadSpeed = GetLong(res, "uploadSpeed");
                item.Connections = (int)GetLong(res, "connections");
                item.Seeders = (int)GetLong(res, "numSeeders");
                item.Leechers = Math.Max(0, item.Connections - item.Seeders);
                item.EtaSeconds = item.DownloadSpeed > 0 && item.TotalBytes > item.CompletedBytes
                    ? (item.TotalBytes - item.CompletedBytes) / item.DownloadSpeed
                    : -1;
                item.ErrorMessage = GetStr(res, "errorMessage", "");
                if (item.TotalBytes > 0)
                {
                    item.Progress = Math.Min(100.0, (item.CompletedBytes * 100.0) / item.TotalBytes);
                }

                string dir = GetStr(res, "dir", item.SaveDir);
                if (!string.IsNullOrEmpty(dir)) item.SaveDir = dir;

                // Capture exact file paths belonging to this torrent for safe post-download cleanup
                if (res.ContainsKey("files"))
                {
                    System.Collections.ArrayList fileArr = res["files"] as System.Collections.ArrayList;
                    if (fileArr != null && fileArr.Count > 0)
                    {
                        List<string> dlPaths = new List<string>();
                        foreach (object fObj in fileArr)
                        {
                            Dictionary<string, object> fDict = fObj as Dictionary<string, object>;
                            if (fDict == null) continue;
                            string fPath = GetStr(fDict, "path", "");
                            if (!string.IsNullOrEmpty(fPath))
                            {
                                dlPaths.Add(fPath.Replace('/', '\\'));
                            }
                        }
                        if (dlPaths.Count > 0) item.DownloadedFiles = dlPaths;
                    }
                }

                if (string.Equals(ariaStatus, "complete", StringComparison.OrdinalIgnoreCase) && !item.PostProcessed)
                {
                    item.PostProcessed = true;
                    item.PostProcessing = true;
                    item.Status = "extracting";
                    PostProcessCompletedTorrentAsync(item);
                }

                // Fetch connected peers list (qBittorrent-style details)
                try
                {
                    Dictionary<string, object> peerResp = CallAriaRpc("aria2.getPeers", new object[] { "token:" + _ariaSecret, item.Id });
                    List<PeerInfo> peers = new List<PeerInfo>();
                    int sCount = 0;
                    int lCount = 0;
                    if (peerResp != null && peerResp.ContainsKey("result"))
                    {
                        System.Collections.ArrayList arr = peerResp["result"] as System.Collections.ArrayList;
                        if (arr != null)
                        {
                            foreach (object obj in arr)
                            {
                                Dictionary<string, object> p = obj as Dictionary<string, object>;
                                if (p == null) continue;
                                bool isSeeder = string.Equals(GetStr(p, "seeder", "false"), "true", StringComparison.OrdinalIgnoreCase);
                                if (isSeeder) sCount++; else lCount++;
                                peers.Add(new PeerInfo
                                {
                                    Ip = GetStr(p, "ip", ""),
                                    Port = (int)GetLong(p, "port"),
                                    IsSeeder = isSeeder,
                                    DownloadSpeed = GetLong(p, "downloadSpeed"),
                                    UploadSpeed = GetLong(p, "uploadSpeed")
                                });
                            }
                        }
                    }
                    if (sCount > item.Seeders) item.Seeders = sCount;
                    item.Leechers = lCount > 0 ? lCount : Math.Max(0, item.Connections - item.Seeders);
                    peers.Sort(delegate(PeerInfo a, PeerInfo b) { return b.DownloadSpeed.CompareTo(a.DownloadSpeed); });
                    if (peers.Count > 25) peers = peers.GetRange(0, 25);
                    item.Peers = peers;
                }
                catch { }
            }
            catch { }
        }

        /// <summary>
        /// Public helper to extract archives, remove junk files, and promote playable ROMs
        /// from an existing downloaded game folder into the clean category directory.
        /// </summary>
        public static string ProcessGameFolder(string scopeDir, string categoryRootDir, string consoleKey, string gameTitle)
        {
            if (string.IsNullOrEmpty(scopeDir) || !Directory.Exists(scopeDir)) return "";
            string rootDir = Path.GetFullPath(string.IsNullOrEmpty(categoryRootDir) ? scopeDir : categoryRootDir).TrimEnd('\\');
            string szExe = EmulatorManager.Find7ZipPath();
            List<string> scopeDirs = new List<string> { Path.GetFullPath(scopeDir).TrimEnd('\\') };
            List<string> scopeFiles = new List<string>();

            ExtractArchivesInScope(scopeDirs, scopeFiles, rootDir, szExe);
            return CleanupAndPromoteScope(scopeDirs, scopeFiles, rootDir, consoleKey, gameTitle);
        }

        /// <summary>
        /// Extracts downloaded archives, removes torrent/junk files, and promotes playable ROMs/ISOs
        /// into a clean category directory so the game is ready to launch immediately.
        /// </summary>
        private void PostProcessCompletedTorrentAsync(DownloadItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.SaveDir))
            {
                if (item != null)
                {
                    item.PostProcessing = false;
                    item.Status = "complete";
                }
                return;
            }

            string cat = (item.Category ?? "").Trim().ToLowerInvariant();
            if (cat == "pc" || cat == "windows")
            {
                item.PostProcessing = false;
                item.Status = "complete";
                return;
            }

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string rootDir = Path.GetFullPath(item.SaveDir).TrimEnd('\\');
                    if (!Directory.Exists(rootDir)) return;

                    string consoleKey = EmulatorManager.DetectConsoleKey(item.Category, "");
                    string szExe = EmulatorManager.Find7ZipPath();

                    // 1. Identify exact files and subfolders belonging to this torrent
                    List<string> scopeDirs = new List<string>();
                    List<string> scopeFiles = new List<string>();
                    CollectTorrentScope(item, rootDir, scopeDirs, scopeFiles);

                    // 2. Remove aria2 control/torrent metadata files belonging to this download
                    DeleteAria2MetadataFiles(rootDir, scopeFiles);

                    // 3. Extract any archives (.zip, .7z, .rar) in scope into an isolated folder
                    ExtractArchivesInScope(scopeDirs, scopeFiles, rootDir, szExe);

                    // 4. Clean junk files and promote playable ROM/ISO files cleanly to rootDir
                    string promoted = CleanupAndPromoteScope(scopeDirs, scopeFiles, rootDir, consoleKey, item.Title);
                    if (!string.IsNullOrEmpty(promoted))
                    {
                        item.OutputPath = promoted;
                    }
                }
                catch { }
                finally
                {
                    item.PostProcessing = false;
                    item.Status = "complete";
                }
            });
        }

        private static void CollectTorrentScope(DownloadItem item, string rootDir, List<string> scopeDirs, List<string> scopeFiles)
        {
            HashSet<string> dirSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            HashSet<string> fileSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            if (item.DownloadedFiles != null && item.DownloadedFiles.Count > 0)
            {
                for (int i = 0; i < item.DownloadedFiles.Count; i++)
                {
                    string f = item.DownloadedFiles[i];
                    if (string.IsNullOrEmpty(f)) continue;
                    string full;
                    try { full = Path.GetFullPath(f); } catch { continue; }
                    if (!full.StartsWith(rootDir, StringComparison.OrdinalIgnoreCase)) continue;

                    if (File.Exists(full) && fileSet.Add(full))
                    {
                        scopeFiles.Add(full);
                    }

                    // Record the top-level torrent subfolder under rootDir (never rootDir itself)
                    string rel = full.Substring(rootDir.Length).TrimStart('\\');
                    int slash = rel.IndexOf('\\');
                    if (slash > 0)
                    {
                        string topSub = Path.Combine(rootDir, rel.Substring(0, slash));
                        if (Directory.Exists(topSub) && dirSet.Add(topSub))
                        {
                            scopeDirs.Add(topSub);
                        }
                    }
                }
                return;
            }

            // Fallback when aria2 did not report individual files: match subfolder by game title
            string sanitizedTitle = SanitizeFolderName(item.Title ?? "");
            if (!string.IsNullOrEmpty(sanitizedTitle))
            {
                string titleDir = Path.Combine(rootDir, sanitizedTitle);
                if (Directory.Exists(titleDir) && dirSet.Add(titleDir))
                {
                    scopeDirs.Add(titleDir);
                }
            }
        }

        private static void DeleteAria2MetadataFiles(string rootDir, List<string> scopeFiles)
        {
            for (int i = 0; i < scopeFiles.Count; i++)
            {
                string ariaCtrl = scopeFiles[i] + ".aria2";
                if (File.Exists(ariaCtrl)) { try { File.Delete(ariaCtrl); } catch { } }
            }
            try
            {
                string[] rootControlFiles = Directory.GetFiles(rootDir, "*.aria2", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < rootControlFiles.Length; i++)
                {
                    // Remove orphaned .aria2 files whose target file no longer exists or is complete
                    string target = rootControlFiles[i].Substring(0, rootControlFiles[i].Length - 6);
                    if (!File.Exists(target) && !Directory.Exists(target))
                    {
                        try { File.Delete(rootControlFiles[i]); } catch { }
                    }
                }
                // Remove any aria2 metadata .torrent dumps inside the downloads category folder
                string[] torrentDumps = Directory.GetFiles(rootDir, "*.torrent", SearchOption.TopDirectoryOnly);
                for (int i = 0; i < torrentDumps.Length; i++)
                {
                    try { File.Delete(torrentDumps[i]); } catch { }
                }
            }
            catch { }
        }

        private static void ExtractArchivesInScope(List<string> scopeDirs, List<string> scopeFiles, string rootDir, string szExe)
        {
            List<string> archives = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < scopeFiles.Count; i++)
            {
                string f = scopeFiles[i];
                if (File.Exists(f) && IsArchiveExtension(Path.GetExtension(f)) && seen.Add(f))
                {
                    archives.Add(f);
                }
            }
            for (int d = 0; d < scopeDirs.Count; d++)
            {
                if (!Directory.Exists(scopeDirs[d])) continue;
                try
                {
                    string[] dirFiles = Directory.GetFiles(scopeDirs[d], "*.*", SearchOption.AllDirectories);
                    for (int i = 0; i < dirFiles.Length; i++)
                    {
                        if (IsArchiveExtension(Path.GetExtension(dirFiles[i])) && seen.Add(dirFiles[i]))
                        {
                            archives.Add(dirFiles[i]);
                        }
                    }
                }
                catch { }
            }

            for (int i = 0; i < archives.Count; i++)
            {
                string arch = archives[i];
                if (!File.Exists(arch)) continue;

                string archParent = Path.GetFullPath(Path.GetDirectoryName(arch) ?? rootDir).TrimEnd('\\');
                // If the archive sits directly in rootDir, extract into an isolated staging subfolder
                // so junk inside the archive never pollutes other games in rootDir.
                bool inRoot = string.Equals(archParent, rootDir, StringComparison.OrdinalIgnoreCase);
                string extractTo = inRoot
                    ? Path.Combine(rootDir, "_tilty_extract_" + Guid.NewGuid().ToString("N").Substring(0, 8))
                    : archParent;

                if (!Directory.Exists(extractTo)) Directory.CreateDirectory(extractTo);

                if (ExtractSingleArchive(arch, extractTo, szExe))
                {
                    try { File.Delete(arch); } catch { }
                    if (inRoot && !scopeDirs.Contains(extractTo))
                    {
                        scopeDirs.Add(extractTo);
                    }
                }
                else if (inRoot && Directory.Exists(extractTo) && Directory.GetFiles(extractTo, "*", SearchOption.AllDirectories).Length == 0)
                {
                    try { Directory.Delete(extractTo, true); } catch { }
                }
            }
        }

        private static bool ExtractSingleArchive(string archivePath, string destDir, string szExe)
        {
            string ext = (Path.GetExtension(archivePath) ?? "").ToLowerInvariant();
            if (ext == ".zip")
            {
                try
                {
                    string destFull = Path.GetFullPath(destDir);
                    using (ZipArchive za = ZipFile.OpenRead(archivePath))
                    {
                        foreach (ZipArchiveEntry entry in za.Entries)
                        {
                            if (string.IsNullOrEmpty(entry.Name)) continue;
                            string outP = Path.GetFullPath(Path.Combine(destFull, entry.FullName));
                            if (!outP.StartsWith(destFull, StringComparison.OrdinalIgnoreCase)) continue;
                            string pDir = Path.GetDirectoryName(outP);
                            if (!string.IsNullOrEmpty(pDir) && !Directory.Exists(pDir)) Directory.CreateDirectory(pDir);
                            entry.ExtractToFile(outP, true);
                        }
                    }
                    return true;
                }
                catch { return false; }
            }

            if ((ext == ".7z" || ext == ".rar") && !string.IsNullOrEmpty(szExe) && File.Exists(szExe))
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo();
                    psi.FileName = szExe;
                    psi.Arguments = string.Format("x -y -o\"{0}\" \"{1}\"", destDir, archivePath);
                    psi.CreateNoWindow = true;
                    psi.UseShellExecute = false;
                    psi.WindowStyle = ProcessWindowStyle.Hidden;
                    using (Process p = Process.Start(psi))
                    {
                        if (p == null) return false;
                        p.WaitForExit();
                        return p.ExitCode == 0;
                    }
                }
                catch { return false; }
            }

            return false;
        }

        private static string CleanupAndPromoteScope(
            List<string> scopeDirs,
            List<string> scopeFiles,
            string rootDir,
            string consoleKey,
            string gameTitle)
        {
            bool preserveFolderStructure =
                consoleKey == "pc" || consoleKey == "ps3" || consoleKey == "xbox360" || consoleKey == "switch";

            // Delete obvious torrent metadata/junk files first
            DeleteJunkInScope(scopeDirs, scopeFiles, preserveFolderStructure);

            if (preserveFolderStructure)
            {
                PruneEmptyDirs(scopeDirs);
                return "";
            }

            // Collect all playable ROM/disc files inside the torrent's scope
            List<string> playableFiles = new List<string>();
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

            for (int i = 0; i < scopeFiles.Count; i++)
            {
                string f = scopeFiles[i];
                if (File.Exists(f) && IsPlayableConsoleRomExtension(Path.GetExtension(f)) && seen.Add(f))
                {
                    playableFiles.Add(f);
                }
            }
            for (int d = 0; d < scopeDirs.Count; d++)
            {
                if (!Directory.Exists(scopeDirs[d])) continue;
                try
                {
                    string[] files = Directory.GetFiles(scopeDirs[d], "*.*", SearchOption.AllDirectories);
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (IsPlayableConsoleRomExtension(Path.GetExtension(files[i])) && seen.Add(files[i]))
                        {
                            playableFiles.Add(files[i]);
                        }
                    }
                }
                catch { }
            }

            // Keep .cue + .bin pairs together in a clean game folder instead of flattening them loosely
            bool hasCue = false;
            for (int i = 0; i < playableFiles.Count; i++)
            {
                if (string.Equals(Path.GetExtension(playableFiles[i]), ".cue", StringComparison.OrdinalIgnoreCase))
                {
                    hasCue = true;
                    break;
                }
            }

            string promotedTarget = "";
            if (hasCue)
            {
                string cleanDir = Path.Combine(rootDir, SanitizeFolderName(string.IsNullOrEmpty(gameTitle) ? "Game" : gameTitle));
                if (!Directory.Exists(cleanDir)) Directory.CreateDirectory(cleanDir);
                for (int i = 0; i < playableFiles.Count; i++)
                {
                    string ext = (Path.GetExtension(playableFiles[i]) ?? "").ToLowerInvariant();
                    if (ext == ".cue" || ext == ".bin" || ext == ".img" || ext == ".iso" || ext == ".chd")
                    {
                        string moved = MoveFileUnique(playableFiles[i], cleanDir);
                        if (ext == ".cue" || string.IsNullOrEmpty(promotedTarget)) promotedTarget = moved;
                    }
                }
            }
            else
            {
                for (int i = 0; i < playableFiles.Count; i++)
                {
                    string moved = MoveFileUnique(playableFiles[i], rootDir);
                    if (string.IsNullOrEmpty(promotedTarget)) promotedTarget = moved;
                }
            }

            // Remove any leftover non-playable files and empty subfolders in scopeDirs (never rootDir itself)
            for (int d = 0; d < scopeDirs.Count; d++)
            {
                string dir = scopeDirs[d];
                if (!Directory.Exists(dir)) continue;
                if (string.Equals(Path.GetFullPath(dir).TrimEnd('\\'), rootDir, StringComparison.OrdinalIgnoreCase)) continue;
                try
                {
                    string[] leftovers = Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories);
                    for (int i = 0; i < leftovers.Length; i++)
                    {
                        if (!IsPlayableConsoleRomExtension(Path.GetExtension(leftovers[i])))
                        {
                            try { File.Delete(leftovers[i]); } catch { }
                        }
                    }
                }
                catch { }
            }
            PruneEmptyDirs(scopeDirs);

            return promotedTarget;
        }

        private static void DeleteJunkInScope(List<string> scopeDirs, List<string> scopeFiles, bool minimalOnly)
        {
            for (int i = 0; i < scopeFiles.Count; i++)
            {
                string f = scopeFiles[i];
                if (File.Exists(f) && IsJunkDownloadFile(f, minimalOnly))
                {
                    try { File.Delete(f); } catch { }
                }
            }

            string[] junkDirNames = new string[] { ".pad", "imgs", "screens", "screenshots" };
            for (int d = 0; d < scopeDirs.Count; d++)
            {
                string dir = scopeDirs[d];
                if (!Directory.Exists(dir)) continue;

                if (!minimalOnly)
                {
                    for (int j = 0; j < junkDirNames.Length; j++)
                    {
                        string jd = Path.Combine(dir, junkDirNames[j]);
                        if (Directory.Exists(jd)) { try { Directory.Delete(jd, true); } catch { } }
                    }
                }

                try
                {
                    string[] files = Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories);
                    for (int i = 0; i < files.Length; i++)
                    {
                        if (IsJunkDownloadFile(files[i], minimalOnly))
                        {
                            try { File.Delete(files[i]); } catch { }
                        }
                    }
                }
                catch { }
            }
        }

        private static void PruneEmptyDirs(List<string> scopeDirs)
        {
            for (int d = 0; d < scopeDirs.Count; d++)
            {
                string dir = scopeDirs[d];
                if (!Directory.Exists(dir)) continue;
                try
                {
                    string[] subs = Directory.GetDirectories(dir, "*", SearchOption.AllDirectories);
                    Array.Sort(subs, delegate(string a, string b) { return b.Length.CompareTo(a.Length); });
                    for (int s = 0; s < subs.Length; s++)
                    {
                        if (Directory.GetFiles(subs[s]).Length == 0 && Directory.GetDirectories(subs[s]).Length == 0)
                        {
                            try { Directory.Delete(subs[s], false); } catch { }
                        }
                    }
                    if (Directory.GetFiles(dir).Length == 0 && Directory.GetDirectories(dir).Length == 0)
                    {
                        try { Directory.Delete(dir, false); } catch { }
                    }
                }
                catch { }
            }
        }

        private static string MoveFileUnique(string sourceFile, string targetDir)
        {
            if (string.IsNullOrEmpty(sourceFile) || !File.Exists(sourceFile)) return "";
            string srcFull = Path.GetFullPath(sourceFile);
            string destFull = Path.GetFullPath(Path.Combine(targetDir, Path.GetFileName(sourceFile)));
            if (string.Equals(srcFull, destFull, StringComparison.OrdinalIgnoreCase)) return destFull;

            if (File.Exists(destFull))
            {
                string stem = Path.GetFileNameWithoutExtension(sourceFile);
                string ext = Path.GetExtension(sourceFile);
                int idx = 2;
                while (File.Exists(destFull))
                {
                    destFull = Path.GetFullPath(Path.Combine(targetDir, string.Format("{0} ({1}){2}", stem, idx, ext)));
                    idx++;
                }
            }

            try
            {
                File.Move(srcFull, destFull);
                return destFull;
            }
            catch
            {
                return srcFull;
            }
        }

        private static bool IsArchiveExtension(string ext)
        {
            string e = (ext ?? "").ToLowerInvariant();
            return e == ".zip" || e == ".7z" || e == ".rar";
        }

        private static bool IsPlayableConsoleRomExtension(string ext)
        {
            switch ((ext ?? "").ToLowerInvariant())
            {
                case ".iso":
                case ".rvz":
                case ".gcm":
                case ".ciso":
                case ".gcz":
                case ".wbfs":
                case ".chd":
                case ".cue":
                case ".bin":
                case ".img":
                case ".cso":
                case ".pbp":
                case ".nsp":
                case ".xci":
                case ".nsz":
                case ".xcz":
                case ".xex":
                case ".3ds":
                case ".cia":
                case ".cci":
                case ".nds":
                case ".z64":
                case ".n64":
                case ".v64":
                case ".sfc":
                case ".smc":
                case ".nes":
                case ".gba":
                case ".gb":
                case ".gbc":
                case ".gen":
                case ".md":
                case ".smd":
                case ".sms":
                case ".gg":
                    return true;
                default:
                    return false;
            }
        }

        private static bool IsJunkDownloadFile(string path, bool minimalOnly)
        {
            string ext = (Path.GetExtension(path) ?? "").ToLowerInvariant();
            if (ext == ".txt" || ext == ".nfo" || ext == ".url" || ext == ".html" || ext == ".htm" ||
                ext == ".sfv" || ext == ".md5" || ext == ".sha1" || ext == ".torrent" || ext == ".aria2")
            {
                return true;
            }
            if (minimalOnly) return false;

            if (ext == ".pdf" || ext == ".md" || ext == ".json" || ext == ".jpg" || ext == ".jpeg" ||
                ext == ".png" || ext == ".webp" || ext == ".bmp" || ext == ".exe" || ext == ".bat" || ext == ".cmd")
            {
                return true;
            }
            string name = (Path.GetFileName(path) ?? "").ToLowerInvariant();
            return name == "thumbs.db" || name == ".ds_store";
        }

        public bool PauseDownload(string id)
        {
            DownloadItem d;
            lock (_lock)
            {
                if (!_downloads.TryGetValue(id, out d)) return false;
                if (d.Engine == "filecopy")
                {
                    _cancelFlags[id] = true;
                    return true;
                }
            }
            if (d.Engine != "aria2") return false;
            CallAriaRpc("aria2.pause", new object[] { "token:" + _ariaSecret, id });
            RefreshAria2Item(d);
            return true;
        }

        public bool ResumeDownload(string id)
        {
            DownloadItem d;
            lock (_lock)
            {
                if (!_downloads.TryGetValue(id, out d)) return false;
            }
            if (d.Engine != "aria2") return false;
            CallAriaRpc("aria2.unpause", new object[] { "token:" + _ariaSecret, id });
            RefreshAria2Item(d);
            return true;
        }

        public bool RemoveDownload(string id)
        {
            DownloadItem d;
            lock (_lock)
            {
                if (!_downloads.TryGetValue(id, out d)) return false;
                _cancelFlags[id] = true;
                _downloads.Remove(id);
            }
            if (d.Engine == "aria2" && _ariaProcess != null && !_ariaProcess.HasExited)
            {
                try { CallAriaRpc("aria2.forceRemove", new object[] { "token:" + _ariaSecret, id }); } catch { }
            }
            return true;
        }

        public void RemoveDownloadByGameOrPath(string gameId, string targetPath)
        {
            List<string> toRemove = new List<string>();
            string fullTarget = "";
            try { if (!string.IsNullOrEmpty(targetPath)) fullTarget = Path.GetFullPath(targetPath).TrimEnd('\\'); } catch { }

            lock (_lock)
            {
                foreach (KeyValuePair<string, DownloadItem> kv in _downloads)
                {
                    DownloadItem d = kv.Value;
                    if (d == null) continue;
                    bool match = (!string.IsNullOrEmpty(gameId) && string.Equals(d.GameId, gameId, StringComparison.OrdinalIgnoreCase));
                    if (!match && !string.IsNullOrEmpty(fullTarget))
                    {
                        if (!string.IsNullOrEmpty(d.OutputPath) && d.OutputPath.IndexOf(fullTarget, StringComparison.OrdinalIgnoreCase) >= 0) match = true;
                        else if (d.DownloadedFiles != null)
                        {
                            for (int i = 0; i < d.DownloadedFiles.Count; i++)
                            {
                                if (!string.IsNullOrEmpty(d.DownloadedFiles[i]) && d.DownloadedFiles[i].IndexOf(fullTarget, StringComparison.OrdinalIgnoreCase) >= 0)
                                {
                                    match = true;
                                    break;
                                }
                            }
                        }
                    }
                    if (match) toRemove.Add(kv.Key);
                }
            }
            for (int i = 0; i < toRemove.Count; i++)
            {
                RemoveDownload(toRemove[i]);
            }
            if (toRemove.Count > 0)
            {
                Thread.Sleep(250);
            }
        }

        public DownloadItem GetById(string id)
        {
            lock (_lock)
            {
                DownloadItem d;
                _downloads.TryGetValue(id, out d);
                return d;
            }
        }

        private void EnsureAria2Running(string ariaPath)
        {
            lock (_lock)
            {
                if (_ariaProcess != null && !_ariaProcess.HasExited) return;

                _ariaPort = FindFreePort();
                _ariaSecret = Guid.NewGuid().ToString("N");
                string dhtFile = Path.Combine(SettingsStore.GetDataDirectory(), "dht.dat");

                string args = string.Format(
                    "--enable-rpc=true --rpc-listen-port={0} --rpc-secret={1} --rpc-listen-all=false " +
                    "--seed-time=0 --bt-detach-seed-only=true --continue=true " +
                    "--max-concurrent-downloads=4 --optimize-concurrent-downloads=true " +
                    "--max-overall-download-limit=0 --max-download-limit=0 --max-overall-upload-limit=2M " +
                    "--max-connection-per-server=16 --split=16 --min-split-size=1M " +
                    "--bt-max-peers=200 --bt-request-peer-speed-limit=10M --bt-max-open-files=256 " +
                    "--bt-enable-lpd=true --enable-dht=true --enable-peer-exchange=true " +
                    "--dht-file-path=\"{2}\" --listen-port=6881-6999 --dht-listen-port=6881-6999 " +
                    "--disk-cache=64M --file-allocation=falloc --async-dns=true",
                    _ariaPort,
                    _ariaSecret,
                    dhtFile
                );

                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = ariaPath;
                psi.Arguments = args;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;

                _ariaProcess = Process.Start(psi);
                System.Threading.Thread.Sleep(500);
            }
        }

        private Dictionary<string, object> CallAriaRpc(string method, object[] parameters)
        {
            if (_ariaPort <= 0) return null;

            Dictionary<string, object> payload = new Dictionary<string, object>();
            payload["jsonrpc"] = "2.0";
            payload["id"] = "lv";
            payload["method"] = method;
            payload["params"] = parameters;

            string body = Json.Serialize(payload);
            byte[] bytes = Encoding.UTF8.GetBytes(body);

            HttpWebRequest req = (HttpWebRequest)WebRequest.Create("http://127.0.0.1:" + _ariaPort + "/jsonrpc");
            req.Method = "POST";
            req.ContentType = "application/json";
            req.ContentLength = bytes.Length;
            req.Timeout = 5000;

            using (Stream s = req.GetRequestStream())
            {
                s.Write(bytes, 0, bytes.Length);
            }

            try
            {
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                {
                    return Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                }
            }
            catch (WebException ex)
            {
                if (ex.Response != null)
                {
                    using (StreamReader sr = new StreamReader(ex.Response.GetResponseStream()))
                    {
                        return Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
                    }
                }
                return null;
            }
        }

        public void Shutdown()
        {
            lock (_lock)
            {
                List<string> keys = new List<string>(_cancelFlags.Keys);
                for (int i = 0; i < keys.Count; i++) _cancelFlags[keys[i]] = true;

                if (_ariaProcess != null && !_ariaProcess.HasExited)
                {
                    try { CallAriaRpc("aria2.forceShutdown", new object[] { "token:" + _ariaSecret }); } catch { }
                    try
                    {
                        if (!_ariaProcess.WaitForExit(1500))
                        {
                            _ariaProcess.Kill();
                        }
                    }
                    catch { }
                }
            }
        }

        private static int FindFreePort()
        {
            System.Net.Sockets.TcpListener l = new System.Net.Sockets.TcpListener(IPAddress.Loopback, 0);
            l.Start();
            int port = ((IPEndPoint)l.LocalEndpoint).Port;
            l.Stop();
            return port;
        }

        private static string SanitizeFolderName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            string clean = name;
            for (int i = 0; i < invalid.Length; i++)
            {
                clean = clean.Replace(invalid[i], '_');
            }
            return clean.Trim();
        }

        private static string GetStr(Dictionary<string, object> dict, string key, string fallback)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val != null) return val.ToString();
            return fallback;
        }

        private static long GetLong(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val != null)
            {
                long v;
                if (long.TryParse(val.ToString(), out v)) return v;
            }
            return 0;
        }
    }
}
