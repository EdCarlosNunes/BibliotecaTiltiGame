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
            options["bt-save-metadata"] = "true";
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

                item.Status = GetStr(res, "status", item.Status);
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

                if (string.Equals(item.Status, "complete", StringComparison.OrdinalIgnoreCase) && !item.PostProcessed)
                {
                    item.PostProcessed = true;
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

        private void PostProcessCompletedTorrentAsync(DownloadItem item)
        {
            if (item == null || string.IsNullOrEmpty(item.SaveDir)) return;
            string cat = (item.Category ?? "").Trim().ToLowerInvariant();
            if (cat == "pc" || cat == "windows") return;

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string rootDir = item.SaveDir;
                    if (!Directory.Exists(rootDir)) return;

                    // Target folder for this game (avoid cleaning the entire category root if torrent saved directly into it)
                    string targetDir = rootDir;
                    string[] archives = Directory.GetFiles(targetDir, "*.*", SearchOption.AllDirectories);
                    string szExe = EmulatorManager.Find7ZipPath();

                    for (int i = 0; i < archives.Length; i++)
                    {
                        string arch = archives[i];
                        string ext = (Path.GetExtension(arch) ?? "").ToLowerInvariant();
                        string archDir = Path.GetDirectoryName(arch) ?? targetDir;
                        if (ext == ".zip")
                        {
                            try
                            {
                                using (ZipArchive za = ZipFile.OpenRead(arch))
                                {
                                    foreach (ZipArchiveEntry entry in za.Entries)
                                    {
                                        if (string.IsNullOrEmpty(entry.Name)) continue;
                                        string outP = Path.GetFullPath(Path.Combine(archDir, entry.FullName));
                                        if (!outP.StartsWith(Path.GetFullPath(archDir), StringComparison.OrdinalIgnoreCase)) continue;
                                        string pDir = Path.GetDirectoryName(outP);
                                        if (!string.IsNullOrEmpty(pDir) && !Directory.Exists(pDir)) Directory.CreateDirectory(pDir);
                                        entry.ExtractToFile(outP, true);
                                    }
                                }
                                try { File.Delete(arch); } catch { }
                            }
                            catch { }
                        }
                        else if ((ext == ".7z" || ext == ".rar") && !string.IsNullOrEmpty(szExe) && File.Exists(szExe))
                        {
                            try
                            {
                                ProcessStartInfo psi = new ProcessStartInfo();
                                psi.FileName = szExe;
                                psi.Arguments = string.Format("x -y -o\"{0}\" \"{1}\"", archDir, arch);
                                psi.CreateNoWindow = true;
                                psi.UseShellExecute = false;
                                psi.WindowStyle = ProcessWindowStyle.Hidden;
                                using (Process p = Process.Start(psi))
                                {
                                    if (p != null)
                                    {
                                        p.WaitForExit();
                                        if (p.ExitCode == 0)
                                        {
                                            try { File.Delete(arch); } catch { }
                                        }
                                    }
                                }
                            }
                            catch { }
                        }
                    }

                    // Remove unnecessary junk files (.txt, .nfo, .url, .html, .pad, imgs, metadata.json, etc.)
                    string cleanTitleDir = Path.GetFileName(targetDir.TrimEnd('\\')) ?? "";
                    if (!string.Equals(cleanTitleDir, item.Category, StringComparison.OrdinalIgnoreCase))
                    {
                        string[] junkDirs = new string[] { ".pad", "imgs" };
                        for (int d = 0; d < junkDirs.Length; d++)
                        {
                            string jd = Path.Combine(targetDir, junkDirs[d]);
                            if (Directory.Exists(jd)) { try { Directory.Delete(jd, true); } catch { } }
                        }

                        string[] junkExts = new string[] { ".txt", ".nfo", ".url", ".html", ".htm", ".pdf", ".md", ".sfv", ".md5", ".torrent", ".aria2", ".json" };
                        string[] allFiles = Directory.GetFiles(targetDir, "*.*", SearchOption.AllDirectories);
                        for (int i = 0; i < allFiles.Length; i++)
                        {
                            string f = allFiles[i];
                            string ext = (Path.GetExtension(f) ?? "").ToLowerInvariant();
                            for (int j = 0; j < junkExts.Length; j++)
                            {
                                if (ext == junkExts[j])
                                {
                                    try { File.Delete(f); } catch { }
                                    break;
                                }
                            }
                        }
                    }
                }
                catch { }
            });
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
