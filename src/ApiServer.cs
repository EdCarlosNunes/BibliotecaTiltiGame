using System;
using System.Collections.Generic;
using System.Collections.Specialized;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace LiquidVault
{
    internal class SimpleHttpRequest
    {
        public string Method { get; set; }
        public string Path { get; set; }
        public Dictionary<string, string> Query { get; set; }
        public string BodyText { get; set; }

        public SimpleHttpRequest()
        {
            Query = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            BodyText = "";
        }
    }

    public class ApiServer
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 67108864 };
        private readonly TcpListener _listener;
        private readonly int _port;
        private readonly TorrentEngine _engine;
        private readonly ComponentInstaller _components = new ComponentInstaller();
        private readonly TrophyService _trophies = new TrophyService();
        private readonly UiHostForm _uiHost;
        private readonly object _scanLock = new object();
        private AppSettings _settings;
        private LibraryScanResult _library;
        private List<GameItem> _downloadedGames;
        private List<InstalledGameItem> _pcGames;
        private volatile bool _running;
        private volatile bool _fetchingCovers;
        private int _fetchDone;
        private int _fetchTotal;
        private long _lastHeartbeatUtcTicks = DateTime.UtcNow.Ticks;
        private volatile bool _exitRequested;
        private FileSystemWatcher _watcher;
        private System.Threading.Timer _watchDebounce;
        private int _libraryVersion = 1;
        private volatile bool _initialScanDone = false;
        public event Action<int, string, string> OnBootProgress;
        public int LastBootPercent { get; private set; }
        public string LastBootStatus { get; private set; }
        public string LastBootCore { get; private set; }

        private void ReportBoot(int percent, string status, string core)
        {
            LastBootPercent = percent;
            LastBootStatus = status;
            LastBootCore = core;
            Action<int, string, string> cb = OnBootProgress;
            if (cb != null)
            {
                try { cb(percent, status, core); } catch { }
            }
        }
        private readonly object _nszJobLock = new object();
        private volatile bool _nszRunning;
        private string _nszGameId = "";
        private string _nszCurrentFile = "";
        private int _nszDoneCount;
        private int _nszTotalCount;
        private double _nszProgress;
        private string _nszStatusText = "";
        private string _nszError = "";
        private bool _nszFinishedOk;

        public bool ExitRequested { get { return _exitRequested; } }
        public long LastHeartbeatUtcTicks { get { return Interlocked.Read(ref _lastHeartbeatUtcTicks); } }

        public ApiServer(int port, TorrentEngine engine, UiHostForm uiHost)
        {
            _port = port;
            _engine = engine;
            _uiHost = uiHost;
            _settings = SettingsStore.Load();
            _library = new LibraryScanResult();
            _downloadedGames = new List<GameItem>();
            _pcGames = new List<InstalledGameItem>();
            _listener = new TcpListener(IPAddress.Loopback, _port);

            Thread initScan = new Thread((ThreadStart)delegate
            {
                try
                {
                    ReportBoot(15, "Escaneando biblioteca de jogos e consoles...", "LibraryScanner");
                    LibraryScanResult lib = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                    ReportBoot(48, "Verificando jogos baixados e emuladores...", "EmulatorManager");
                    List<GameItem> dls = LibraryScanner.ScanDownloadedAndManualGames(_settings);
                    ReportBoot(74, "Detectando jogos instalados no PC...", "PcGameScanner");
                    List<InstalledGameItem> pcs = PcGameScanner.ScanAll(_settings);
                    ReportBoot(90, "Preparando conquistas e interface...", "TrophyService");
                    lock (_scanLock)
                    {
                        _library = lib;
                        _downloadedGames = dls;
                        _pcGames = pcs;
                    }
                    Interlocked.Increment(ref _libraryVersion);
                    ConfigureWatcher(_settings.TorrentsRootFolder);
                    StartAutoCoverFetchInBackground();
                }
                catch { }
                finally
                {
                    _initialScanDone = true;
                    ReportBoot(100, "Biblioteca pronta!", "Concluído");
                }
            });
            initScan.IsBackground = true;
            initScan.Start();
        }

        public void Start()
        {
            _running = true;
            _listener.Start();
            Thread t = new Thread((ThreadStart)ListenLoop);
            t.IsBackground = true;
            t.Start();
        }

        public void Stop()
        {
            _running = false;
            StopWatcher();
            try { _listener.Stop(); } catch { }
        }

        private void StopWatcher()
        {
            try
            {
                if (_watchDebounce != null)
                {
                    _watchDebounce.Dispose();
                    _watchDebounce = null;
                }
            }
            catch { }
            try
            {
                if (_watcher != null)
                {
                    _watcher.EnableRaisingEvents = false;
                    _watcher.Dispose();
                    _watcher = null;
                }
            }
            catch { }
        }

        private void ConfigureWatcher(string rootFolder)
        {
            StopWatcher();
            if (string.IsNullOrEmpty(rootFolder) || !Directory.Exists(rootFolder)) return;
            try
            {
                FileSystemWatcher fsw = new FileSystemWatcher(rootFolder);
                fsw.IncludeSubdirectories = true;
                fsw.NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite | NotifyFilters.Size;
                FileSystemEventHandler handler = delegate { ScheduleWatcherRescan(); };
                RenamedEventHandler rHandler = delegate { ScheduleWatcherRescan(); };
                fsw.Created += handler;
                fsw.Deleted += handler;
                fsw.Renamed += rHandler;
                fsw.EnableRaisingEvents = true;
                _watcher = fsw;
            }
            catch { }
        }

        private void ScheduleWatcherRescan()
        {
            try
            {
                if (_watchDebounce == null)
                {
                    _watchDebounce = new System.Threading.Timer(delegate
                    {
                        try
                        {
                            lock (_scanLock)
                            {
                                _library = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                            }
                            Interlocked.Increment(ref _libraryVersion);
                        }
                        catch { }
                    }, null, 900, Timeout.Infinite);
                }
                else
                {
                    _watchDebounce.Change(900, Timeout.Infinite);
                }
            }
            catch { }
        }

        private void ListenLoop()
        {
            while (_running)
            {
                try
                {
                    TcpClient client = _listener.AcceptTcpClient();
                    ThreadPool.QueueUserWorkItem(delegate { HandleClient(client); });
                }
                catch
                {
                    if (!_running) break;
                }
            }
        }

        private void HandleClient(TcpClient client)
        {
            try
            {
                using (client)
                using (NetworkStream stream = client.GetStream())
                {
                    stream.ReadTimeout = 10000;
                    SimpleHttpRequest req = ReadRequest(stream);
                    if (req == null) return;

                    Dispatch(req, stream);
                }
            }
            catch { }
        }

        private static SimpleHttpRequest ReadRequest(NetworkStream stream)
        {
            MemoryStream headerBuf = new MemoryStream();
            byte[] chunk = new byte[4096];
            int headerEnd = -1;
            int bodyOffset = 0;

            while (headerBuf.Length < 65536)
            {
                int r = stream.Read(chunk, 0, chunk.Length);
                if (r <= 0) return null;
                int prevLen = (int)headerBuf.Length;
                headerBuf.Write(chunk, 0, r);

                byte[] all = headerBuf.GetBuffer();
                int totalLen = (int)headerBuf.Length;
                int scanFrom = Math.Max(0, prevLen - 3);
                for (int i = scanFrom; i <= totalLen - 4; i++)
                {
                    if (all[i] == '\r' && all[i + 1] == '\n' && all[i + 2] == '\r' && all[i + 3] == '\n')
                    {
                        headerEnd = i;
                        bodyOffset = i + 4;
                        break;
                    }
                }
                if (headerEnd >= 0) break;
            }

            if (headerEnd < 0) return null;
            byte[] rawBytes = headerBuf.GetBuffer();
            int totalBytes = (int)headerBuf.Length;

            string headerText = Encoding.ASCII.GetString(rawBytes, 0, headerEnd);
            string[] lines = headerText.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            if (lines.Length == 0) return null;

            string[] parts = lines[0].Split(' ');
            if (parts.Length < 2) return null;

            SimpleHttpRequest req = new SimpleHttpRequest();
            req.Method = parts[0].ToUpperInvariant();

            string rawUrl = parts[1];
            int qIdx = rawUrl.IndexOf('?');
            if (qIdx >= 0)
            {
                req.Path = rawUrl.Substring(0, qIdx);
                string qs = rawUrl.Substring(qIdx + 1);
                string[] pairs = qs.Split('&');
                for (int i = 0; i < pairs.Length; i++)
                {
                    if (string.IsNullOrEmpty(pairs[i])) continue;
                    int eq = pairs[i].IndexOf('=');
                    if (eq >= 0)
                    {
                        string k = Uri.UnescapeDataString(pairs[i].Substring(0, eq).Replace('+', ' '));
                        string v = Uri.UnescapeDataString(pairs[i].Substring(eq + 1).Replace('+', ' '));
                        req.Query[k] = v;
                    }
                    else
                    {
                        req.Query[Uri.UnescapeDataString(pairs[i])] = "";
                    }
                }
            }
            else
            {
                req.Path = rawUrl;
            }

            int contentLength = 0;
            for (int i = 1; i < lines.Length; i++)
            {
                int colon = lines[i].IndexOf(':');
                if (colon > 0)
                {
                    string hName = lines[i].Substring(0, colon).Trim();
                    string hVal = lines[i].Substring(colon + 1).Trim();
                    if (string.Equals(hName, "Content-Length", StringComparison.OrdinalIgnoreCase))
                    {
                        int.TryParse(hVal, out contentLength);
                    }
                }
            }

            if (contentLength > 0 && contentLength < 16777216)
            {
                byte[] bodyBytes = new byte[contentLength];
                int alreadyRead = Math.Min(contentLength, Math.Max(0, totalBytes - bodyOffset));
                if (alreadyRead > 0)
                {
                    Buffer.BlockCopy(rawBytes, bodyOffset, bodyBytes, 0, alreadyRead);
                }
                int offset = alreadyRead;
                while (offset < contentLength)
                {
                    int read = stream.Read(bodyBytes, offset, contentLength - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                req.BodyText = Encoding.UTF8.GetString(bodyBytes, 0, offset);
            }

            return req;
        }

        private void Dispatch(SimpleHttpRequest req, NetworkStream stream)
        {
            try
            {
                string path = req.Path;
                string method = req.Method;

                if (path == "/" || path == "/index.html")
                {
                    ServeEmbedded(stream, "LiquidVault.ui.index.html", "text/html; charset=utf-8");
                    return;
                }
                if (path == "/styles.css")
                {
                    ServeEmbedded(stream, "LiquidVault.ui.styles.css", "text/css; charset=utf-8");
                    return;
                }
                if (path == "/app.js")
                {
                    ServeEmbedded(stream, "LiquidVault.ui.app.js", "application/javascript; charset=utf-8");
                    return;
                }
                if (path == "/shells.js")
                {
                    ServeEmbedded(stream, "LiquidVault.ui.shells.js", "application/javascript; charset=utf-8");
                    return;
                }
                if (path == "/icon.png")
                {
                    ServeEmbedded(stream, "LiquidVault.ui.icon.png", "image/png");
                    return;
                }
                if (path == "/splash.html")
                {
                    ServeEmbedded(stream, "LiquidVault.ui.splash.html", "text/html; charset=utf-8");
                    return;
                }
                if (path.StartsWith("/assets/", StringComparison.OrdinalIgnoreCase))
                {
                    string assetFile = Path.GetFileName(path);
                    if (!string.IsNullOrEmpty(assetFile) && assetFile.IndexOf("..") < 0)
                    {
                        string ext = (Path.GetExtension(assetFile) ?? "").ToLowerInvariant();
                        string ct = ext == ".mp4" ? "video/mp4"
                            : ext == ".png" ? "image/png"
                            : ext == ".glsl" ? "text/plain; charset=utf-8"
                            : "application/octet-stream";
                        ServeEmbedded(stream, "LiquidVault.ui.assets." + assetFile, ct);
                        return;
                    }
                }
                if (path.StartsWith("/console-icons/", StringComparison.OrdinalIgnoreCase) && path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
                {
                    string iconFile = Path.GetFileName(path);
                    if (!string.IsNullOrEmpty(iconFile) && iconFile.IndexOf("..") < 0)
                    {
                        ServeEmbedded(stream, "LiquidVault.ui.console_icons." + iconFile, "image/png");
                        return;
                    }
                }

                if (path == "/api/boot-status" && method == "GET")
                {
                    WriteJson(stream, 200, new Dictionary<string, object>
                    {
                        { "initialScanDone", _initialScanDone },
                        { "libraryVersion", _libraryVersion }
                    });
                    return;
                }
                if (path == "/api/state" && method == "GET")
                {
                    ServeState(stream);
                    return;
                }
                if (path == "/api/scan" && method == "POST")
                {
                    lock (_scanLock)
                    {
                        _library = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                        _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
                    }
                    Interlocked.Increment(ref _libraryVersion);
                    ServeState(stream);
                    return;
                }
                if (path == "/api/downloaded/scan-pc" && method == "POST")
                {
                    ScanPcEmulatorGamesEndpoint(stream);
                    return;
                }
                if (path == "/api/downloaded/scan-folder" && method == "POST")
                {
                    ScanSpecificFolderEmulatorGamesEndpoint(stream);
                    return;
                }
                if (path == "/api/downloaded/add-manual" && method == "POST")
                {
                    AddManualEmulatorGameEndpoint(req, stream);
                    return;
                }
                if (path == "/api/downloaded/remove" && method == "POST")
                {
                    RemoveDownloadedGameEndpoint(req, stream);
                    return;
                }
                if (path == "/api/nsz/convert" && method == "POST")
                {
                    ConvertNszEndpoint(req, stream);
                    return;
                }
                if (path == "/api/library/favorite" && method == "POST")
                {
                    ToggleLibraryFavoriteEndpoint(req, stream);
                    return;
                }
                if (path == "/api/game/play" && method == "POST")
                {
                    PlayGameEndpoint(req, stream);
                    return;
                }
                if (path == "/api/rom-stream" && (method == "GET" || method == "HEAD"))
                {
                    ServeRomStream(req, stream);
                    return;
                }
                if (path == "/player" && method == "GET")
                {
                    ServeEmbeddedPlayerPage(req, stream);
                    return;
                }
                if (path == "/api/emulators/pick" && method == "POST")
                {
                    PickEmulatorEndpoint(req, stream);
                    return;
                }
                if (path == "/api/emulators/clear" && method == "POST")
                {
                    ClearEmulatorEndpoint(req, stream);
                    return;
                }
                if (path == "/api/emulators/core" && method == "POST")
                {
                    SetEmulatorCoreEndpoint(req, stream);
                    return;
                }
                if (path == "/api/components" && method == "GET")
                {
                    WriteJson(stream, 200, new Dictionary<string, object>
                    {
                        { "components", _components.GetComponents(_settings) },
                        { "engine", _engine.GetEngineInfo(_settings) },
                        { "emulators", EmulatorManager.GetAllStatuses(_settings) },
                        { "retroArchCores", ComponentInstaller.GetRetroArchCoreCatalog() }
                    });
                    return;
                }
                if (path == "/api/components/install" && method == "POST")
                {
                    InstallComponentEndpoint(req, stream);
                    return;
                }
                if (path == "/api/retroarch/install-core" && method == "POST")
                {
                    InstallRetroArchCoreEndpoint(req, stream);
                    return;
                }
                if (path == "/api/emulator/import-support" && method == "POST")
                {
                    ImportEmulatorSupportEndpoint(req, stream);
                    return;
                }
                if (path == "/api/emulator/open-support" && method == "POST")
                {
                    OpenEmulatorSupportEndpoint(req, stream);
                    return;
                }
                if (path == "/api/backup/export" && method == "POST")
                {
                    ExportBackupEndpoint(stream);
                    return;
                }
                if (path == "/api/backup/import" && method == "POST")
                {
                    ImportBackupEndpoint(stream);
                    return;
                }
                if (path == "/api/cover" && method == "GET")
                {
                    ServeCover(req, stream);
                    return;
                }
                if (path == "/api/pc-cover" && method == "GET")
                {
                    ServePcCover(req, stream);
                    return;
                }
                if (path == "/api/pc/scan" && method == "POST")
                {
                    lock (_scanLock)
                    {
                        _pcGames = PcGameScanner.ScanAll(_settings);
                    }
                    StartAutoCoverFetchInBackground();
                    ServeState(stream);
                    return;
                }
                if (path == "/api/pc/launch" && method == "POST")
                {
                    LaunchPcGameEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pc/favorite" && method == "POST")
                {
                    TogglePcFavoriteEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pc/rename" && method == "POST")
                {
                    RenamePcGameEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pc/hide" && method == "POST")
                {
                    HidePcGameEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pc/add-manual" && method == "POST")
                {
                    AddManualPcGameEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pc/add-folder" && method == "POST")
                {
                    AddPcFolderEndpoint(stream);
                    return;
                }
                if (path == "/api/pc/remove-folder" && method == "POST")
                {
                    RemovePcFolderEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pc/fetch-missing-covers" && method == "POST")
                {
                    FetchMissingPcCoversEndpoint(stream);
                    return;
                }
                if (path == "/api/settings" && method == "POST")
                {
                    SaveSettingsEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pick-folder" && method == "POST")
                {
                    PickFolderEndpoint(req, stream);
                    return;
                }
                if (path == "/api/pick-image" && method == "POST")
                {
                    PickImageEndpoint(req, stream);
                    return;
                }
                if (path == "/api/cover/search" && method == "GET")
                {
                    SearchCoversEndpoint(req, stream);
                    return;
                }
                if (path == "/api/cover/apply" && method == "POST")
                {
                    ApplyCoverEndpoint(req, stream);
                    return;
                }
                if (path == "/api/cover/fetch-missing" && method == "POST")
                {
                    FetchMissingCoversEndpoint(stream);
                    return;
                }
                if (path == "/api/metadata" && method == "GET")
                {
                    GetMetadataEndpoint(req, stream);
                    return;
                }
                if (path == "/api/media" && method == "GET")
                {
                    ServeMediaEndpoint(req, stream);
                    return;
                }
                if (path == "/api/hero/search" && method == "GET")
                {
                    SearchMediaEndpoint(req, stream, "heroes");
                    return;
                }
                if (path == "/api/logo/search" && method == "GET")
                {
                    SearchMediaEndpoint(req, stream, "logos");
                    return;
                }
                if (path == "/api/media/apply" && method == "POST")
                {
                    ApplyMediaEndpoint(req, stream);
                    return;
                }
                if (path == "/api/media/pick-local" && method == "POST")
                {
                    PickLocalMediaEndpoint(req, stream);
                    return;
                }
                if (path == "/api/download/start" && method == "POST")
                {
                    StartDownloadEndpoint(req, stream);
                    return;
                }
                if (path == "/api/download-file" && method == "GET")
                {
                    ServeDirectFileDownload(req, stream);
                    return;
                }
                if (path == "/api/download/pause" && method == "POST")
                {
                    DownloadActionEndpoint(req, stream, "pause");
                    return;
                }
                if (path == "/api/download/resume" && method == "POST")
                {
                    DownloadActionEndpoint(req, stream, "resume");
                    return;
                }
                if (path == "/api/download/remove" && method == "POST")
                {
                    DownloadActionEndpoint(req, stream, "remove");
                    return;
                }
                if (path == "/api/downloads" && method == "GET")
                {
                    List<DownloadItem> dls = _engine.GetDownloads();
                    for (int i = 0; i < dls.Count; i++)
                    {
                        if (dls[i].Status == "complete")
                        {
                            TryAutoConvertSwitchFolderAsync(dls[i].SaveDir);
                        }
                    }
                    WriteJson(stream, 200, new Dictionary<string, object> { { "downloads", dls } });
                    return;
                }
                if (path == "/api/open-folder" && method == "POST")
                {
                    OpenFolderEndpoint(req, stream);
                    return;
                }
                if (path == "/api/open-url" && method == "POST")
                {
                    OpenUrlEndpoint(req, stream);
                    return;
                }
                if (path == "/api/heartbeat" && method == "POST")
                {
                    Interlocked.Exchange(ref _lastHeartbeatUtcTicks, DateTime.UtcNow.Ticks);
                    WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
                    return;
                }
                if (path == "/api/exit" && method == "POST")
                {
                    _exitRequested = true;
                    WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
                    return;
                }
                if (path == "/api/trophies/state" && method == "GET")
                {
                    ServeTrophiesState(stream);
                    return;
                }
                if (path == "/api/trophies/register" && method == "POST")
                {
                    TrophyRegisterEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/login" && method == "POST")
                {
                    TrophyLoginEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/logout" && method == "POST")
                {
                    _trophies.Logout();
                    ServeTrophiesState(stream);
                    return;
                }
                if (path == "/api/trophies/complete" && method == "POST")
                {
                    TrophyCompleteEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/unlock" && method == "POST")
                {
                    TrophyUnlockEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/test-toast" && method == "POST")
                {
                    TrophyOverlayManager.ShowTrophy(10, "Conquista Desbloqueada!", "Biblioteca Tilt Games", "gold");
                    WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
                    return;
                }
                if (path == "/api/trophies/ra-config" && method == "POST")
                {
                    TrophyRaConfigEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/ra-sync" && method == "POST")
                {
                    TrophyRaSyncEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/steam-config" && method == "POST")
                {
                    TrophySteamConfigEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/steam-sync" && method == "POST")
                {
                    TrophySteamSyncEndpoint(req, stream);
                    return;
                }
                if (path == "/api/trophies/backup/export" && method == "POST")
                {
                    TrophyBackupExportEndpoint(stream);
                    return;
                }
                if (path == "/api/trophies/backup/import" && method == "POST")
                {
                    TrophyBackupImportEndpoint(stream);
                    return;
                }
                if (path == "/api/trophies/scan-pc" && method == "POST")
                {
                    TrophyScanPcEndpoint(stream);
                    return;
                }
                if (path == "/api/trophies/sync-all" && method == "POST")
                {
                    TrophySyncAllEndpoint(req, stream);
                    return;
                }

                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Not found" } });
            }
            catch (Exception ex)
            {
                WriteJson(stream, 500, new Dictionary<string, object> { { "error", ex.Message } });
            }
        }

        private void ServeState(NetworkStream stream)
        {
            long freeBytes = 0;
            string freeFmt = "";
            try
            {
                string dlFolder = !string.IsNullOrEmpty(_settings.DownloadsFolder)
                    ? _settings.DownloadsFolder
                    : SettingsStore.GetDownloadsDirectoryFallback();
                string root = Path.GetPathRoot(Path.GetFullPath(dlFolder));
                if (!string.IsNullOrEmpty(root))
                {
                    DriveInfo di = new DriveInfo(root);
                    if (di.IsReady)
                    {
                        freeBytes = di.AvailableFreeSpace;
                        freeFmt = NameCleaner.FormatBytes(freeBytes);
                    }
                }
            }
            catch { }

            Dictionary<string, object> payload = new Dictionary<string, object>();
            lock (_scanLock)
            {
                payload["settings"] = _settings;
                payload["categories"] = _library.Categories;
                payload["games"] = _library.Games;
                payload["downloadedGames"] = _downloadedGames;
                payload["pcGames"] = _pcGames;

                List<GameItem> allLib = new List<GameItem>();
                if (_library != null && _library.Games != null) allLib.AddRange(_library.Games);
                if (_downloadedGames != null) allLib.AddRange(_downloadedGames);
                _trophies.SetKnownGames(allLib, _pcGames);
            }
            payload["downloads"] = _engine.GetDownloads();
            try { payload["engine"] = _engine.GetEngineInfo(_settings); } catch { payload["engine"] = new EngineInfo(); }
            try { payload["emulators"] = EmulatorManager.GetAllStatuses(_settings); } catch { payload["emulators"] = new List<EmulatorStatus>(); }
            try { payload["components"] = _components.GetComponents(_settings); } catch { payload["components"] = new List<ComponentInfo>(); }
            try { payload["retroArchCores"] = ComponentInstaller.GetRetroArchCoreCatalog(); } catch { payload["retroArchCores"] = new List<Dictionary<string, object>>(); }
            try { payload["supportInfo"] = BuildSupportInfo(); } catch { payload["supportInfo"] = new List<Dictionary<string, object>>(); }
            payload["diskFreeBytes"] = freeBytes;
            payload["diskFreeFormatted"] = freeFmt;
            payload["libraryVersion"] = _libraryVersion;
            payload["initialScanDone"] = _initialScanDone;
            payload["fetchingCovers"] = _fetchingCovers;
            payload["fetchDone"] = _fetchDone;
            payload["fetchTotal"] = _fetchTotal;
            payload["nszJob"] = GetNszJobSnapshot();
            WriteJson(stream, 200, payload);
        }

        private Dictionary<string, object> GetNszJobSnapshot()
        {
            lock (_nszJobLock)
            {
                return new Dictionary<string, object>
                {
                    { "running", _nszRunning },
                    { "gameId", _nszGameId ?? "" },
                    { "currentFile", _nszCurrentFile ?? "" },
                    { "done", _nszDoneCount },
                    { "total", _nszTotalCount },
                    { "progress", _nszProgress },
                    { "statusText", _nszStatusText ?? "" },
                    { "error", _nszError ?? "" },
                    { "finishedOk", _nszFinishedOk }
                };
            }
        }

        private void ServeCover(SimpleHttpRequest req, NetworkStream stream)
        {
            string id = "";
            req.Query.TryGetValue("id", out id);
            GameItem game = FindGame(id);
            if (game == null)
            {
                WriteBytes(stream, 404, "text/plain", new byte[0]);
                return;
            }

            CoverOverrideMap overrides = SettingsStore.LoadCoverOverrides();
            string filePath = LibraryScanner.FindCoverFilePath(game, overrides);
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                WriteBytes(stream, 404, "text/plain", new byte[0]);
                return;
            }

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string mime = "image/jpeg";
            if (ext == ".png") mime = "image/png";
            else if (ext == ".webp") mime = "image/webp";

            byte[] bytes = File.ReadAllBytes(filePath);
            WriteBytes(stream, 200, mime, bytes);
        }

        private void SaveSettingsEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            bool rescan = false;

            string newRoot = GetBodyStr(body, "torrentsRootFolder", _settings.TorrentsRootFolder);
            if (!string.Equals(newRoot, _settings.TorrentsRootFolder, StringComparison.OrdinalIgnoreCase))
            {
                rescan = true;
            }

            _settings.TorrentsRootFolder = newRoot;
            _settings.DownloadsFolder = GetBodyStr(body, "downloadsFolder", _settings.DownloadsFolder);
            _settings.SteamGridDbApiKey = GetBodyStr(body, "steamGridDbApiKey", _settings.SteamGridDbApiKey);
            _settings.DownloadMode = GetBodyStr(body, "downloadMode", _settings.DownloadMode);
            _settings.Theme = GetBodyStr(body, "theme", _settings.Theme);
            _settings.QBittorrentPath = GetBodyStr(body, "qBittorrentPath", _settings.QBittorrentPath);

            SettingsStore.Save(_settings);

            if (rescan)
            {
                lock (_scanLock)
                {
                    _library = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                    _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
                }
                ConfigureWatcher(_settings.TorrentsRootFolder);
                Interlocked.Increment(ref _libraryVersion);
            }

            ServeState(stream);
        }

        private void PickFolderEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string title = GetBodyStr(body, "title", "Selecionar pasta");
            string initial = GetBodyStr(body, "initialPath", "");

            string selected = FolderPickerHelper.PickFolder(_uiHost, title, initial);

            WriteJson(stream, 200, new Dictionary<string, object>
            {
                { "cancelled", string.IsNullOrEmpty(selected) },
                { "path", selected ?? "" }
            });
        }

        private void PickImageEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameId = GetBodyStr(body, "gameId", "");
            string kind = GetBodyStr(body, "kind", "library");

            if (kind == "pc")
            {
                InstalledGameItem pcGame = FindPcGame(gameId);
                if (pcGame == null)
                {
                    WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                    return;
                }
                string sel = FolderPickerHelper.PickImage(_uiHost, "Escolher capa para " + pcGame.Name);
                if (!string.IsNullOrEmpty(sel))
                {
                    SteamGridService.SaveLocalUploadedCover(pcGame.SafeId, sel);
                    PcGameScanner.ResolveCover(pcGame, SettingsStore.LoadCoverOverrides());
                }
                WriteJson(stream, 200, new Dictionary<string, object>
                {
                    { "cancelled", string.IsNullOrEmpty(sel) },
                    { "pcGame", pcGame }
                });
                return;
            }

            GameItem game = FindGame(gameId);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            string selected = FolderPickerHelper.PickImage(_uiHost, "Escolher capa para " + game.Title);

            if (!string.IsNullOrEmpty(selected))
            {
                SteamGridService.SaveLocalUploadedCover(game.Id, selected);
                LibraryScanner.ResolveCover(game, SettingsStore.LoadCoverOverrides());
            }

            WriteJson(stream, 200, new Dictionary<string, object>
            {
                { "cancelled", string.IsNullOrEmpty(selected) },
                { "game", game }
            });
        }

        private void SearchCoversEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            string q = "";
            req.Query.TryGetValue("q", out q);
            if (string.IsNullOrEmpty(_settings.SteamGridDbApiKey))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Configure sua API Key do SteamGridDB primeiro." } });
                return;
            }

            List<SteamGridCandidate> list = SteamGridService.SearchCovers(q, _settings.SteamGridDbApiKey, 12);
            WriteJson(stream, 200, new Dictionary<string, object> { { "results", list } });
        }

        private void ApplyCoverEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameId = GetBodyStr(body, "gameId", "");
            string imageUrl = GetBodyStr(body, "imageUrl", "");
            string kind = GetBodyStr(body, "kind", "library");

            if (kind == "pc")
            {
                InstalledGameItem pcGame = FindPcGame(gameId);
                if (pcGame == null)
                {
                    WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                    return;
                }
                SteamGridService.DownloadAndSaveCover(pcGame.SafeId, imageUrl);
                PcGameScanner.ResolveCover(pcGame, SettingsStore.LoadCoverOverrides());
                WriteJson(stream, 200, new Dictionary<string, object> { { "pcGame", pcGame } });
                return;
            }

            GameItem game = FindGame(gameId);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            SteamGridService.DownloadAndSaveCover(game.Id, imageUrl);
            LibraryScanner.ResolveCover(game, SettingsStore.LoadCoverOverrides());
            WriteJson(stream, 200, new Dictionary<string, object> { { "game", game } });
        }

        private void ServePcCover(SimpleHttpRequest req, NetworkStream stream)
        {
            string safeId = "";
            req.Query.TryGetValue("id", out safeId);
            InstalledGameItem game = FindPcGameBySafeId(safeId);
            if (game == null)
            {
                WriteBytes(stream, 404, "text/plain", new byte[0]);
                return;
            }

            CoverOverrideMap overrides = SettingsStore.LoadCoverOverrides();
            string filePath = PcGameScanner.FindCoverFilePath(game, overrides);
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                WriteBytes(stream, 404, "text/plain", new byte[0]);
                return;
            }

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string mime = "image/jpeg";
            if (ext == ".png") mime = "image/png";
            else if (ext == ".webp") mime = "image/webp";

            WriteBytes(stream, 200, mime, File.ReadAllBytes(filePath));
        }

        private void LaunchPcGameEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "");
            InstalledGameItem game = FindPcGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            string err;
            if (!PcGameScanner.LaunchGame(game, out err))
            {
                WriteJson(stream, 500, new Dictionary<string, object> { { "error", "Falha ao abrir jogo: " + err } });
                return;
            }

            long ticks = DateTime.UtcNow.Ticks;
            game.LastPlayedTicks = ticks;
            _settings.PcLastPlayedTicks[game.Id] = ticks;
            SettingsStore.Save(_settings);

            _trophies.StartGameSession(
                "pc_" + game.Id,
                game.Name,
                string.IsNullOrEmpty(game.Platform) ? "PC" : game.Platform,
                game.HasCover ? game.CoverUrl : "",
                0
            );

            WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true }, { "pcGame", game } });
        }

        private void TogglePcFavoriteEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "");
            InstalledGameItem game = FindPcGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            if (game.IsFavorite)
            {
                game.IsFavorite = false;
                _settings.PcFavoriteIds.RemoveAll(delegate(string x) { return string.Equals(x, id, StringComparison.OrdinalIgnoreCase); });
            }
            else
            {
                game.IsFavorite = true;
                if (!_settings.PcFavoriteIds.Contains(id)) _settings.PcFavoriteIds.Add(id);
            }
            SettingsStore.Save(_settings);
            WriteJson(stream, 200, new Dictionary<string, object> { { "pcGame", game } });
        }

        private void RenamePcGameEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "");
            string newName = GetBodyStr(body, "name", "").Trim();
            InstalledGameItem game = FindPcGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            if (string.IsNullOrEmpty(newName))
            {
                _settings.PcCustomNames.Remove(id);
                game.Name = game.OriginalName;
            }
            else
            {
                _settings.PcCustomNames[id] = newName;
                game.Name = newName;
            }
            SettingsStore.Save(_settings);
            WriteJson(stream, 200, new Dictionary<string, object> { { "pcGame", game } });
        }

        private void HidePcGameEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "");
            InstalledGameItem game = FindPcGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            if (game.IsManual)
            {
                _settings.PcManualGames.RemoveAll(delegate(ManualPcGameConfig m) { return string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase); });
            }
            else if (!_settings.PcHiddenIds.Contains(id))
            {
                _settings.PcHiddenIds.Add(id);
            }

            SettingsStore.Save(_settings);
            lock (_scanLock)
            {
                _pcGames = PcGameScanner.ScanAll(_settings);
            }
            ServeState(stream);
        }

        private void AddManualPcGameEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string exePath = GetBodyStr(body, "exePath", "").Trim();
            string name = GetBodyStr(body, "name", "").Trim();
            string platform = GetBodyStr(body, "platform", "Manual").Trim();

            if (string.IsNullOrEmpty(exePath))
            {
                exePath = FolderPickerHelper.PickExecutable(_uiHost, "Selecionar executavel (.exe) ou atalho do jogo");
                if (string.IsNullOrEmpty(exePath))
                {
                    WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                    return;
                }
            }

            string target = exePath;
            string args = "";
            string wd = "";
            if (string.Equals(Path.GetExtension(exePath), ".lnk", StringComparison.OrdinalIgnoreCase))
            {
                PcGameScanner.ResolveShortcut(exePath, out target, out args, out wd);
                if (string.IsNullOrEmpty(name)) name = Path.GetFileNameWithoutExtension(exePath);
                if (string.IsNullOrEmpty(target)) target = exePath;
            }

            if (string.IsNullOrEmpty(name))
            {
                name = NameCleaner.CleanTitle(Path.GetFileNameWithoutExtension(target));
            }

            ManualPcGameConfig m = new ManualPcGameConfig
            {
                Id = "manual:" + LibraryScanner.MakeId(target.ToLowerInvariant()),
                Name = name,
                ExePath = target,
                Arguments = args,
                WorkingDir = !string.IsNullOrEmpty(wd) ? wd : Path.GetDirectoryName(target),
                Platform = string.IsNullOrEmpty(platform) ? "Manual" : platform
            };

            _settings.PcManualGames.RemoveAll(delegate(ManualPcGameConfig x) { return string.Equals(x.Id, m.Id, StringComparison.OrdinalIgnoreCase); });
            _settings.PcManualGames.Add(m);
            SettingsStore.Save(_settings);

            lock (_scanLock)
            {
                _pcGames = PcGameScanner.ScanAll(_settings);
            }
            ServeState(stream);
        }

        private void AddPcFolderEndpoint(NetworkStream stream)
        {
            string selected = FolderPickerHelper.PickFolder(_uiHost, "Selecionar pasta com jogos instalados", "");
            if (string.IsNullOrEmpty(selected))
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                return;
            }

            bool exists = false;
            for (int i = 0; i < _settings.PcGameFolders.Count; i++)
            {
                if (string.Equals(_settings.PcGameFolders[i], selected, StringComparison.OrdinalIgnoreCase))
                {
                    exists = true;
                    break;
                }
            }
            if (!exists)
            {
                _settings.PcGameFolders.Add(selected);
                SettingsStore.Save(_settings);
            }

            lock (_scanLock)
            {
                _pcGames = PcGameScanner.ScanAll(_settings);
            }
            ServeState(stream);
        }

        private void RemovePcFolderEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string folder = GetBodyStr(body, "folder", "");
            _settings.PcGameFolders.RemoveAll(delegate(string f) { return string.Equals(f, folder, StringComparison.OrdinalIgnoreCase); });
            SettingsStore.Save(_settings);

            lock (_scanLock)
            {
                _pcGames = PcGameScanner.ScanAll(_settings);
            }
            ServeState(stream);
        }

        private void StartAutoCoverFetchInBackground()
        {
            if (_fetchingCovers) return;
            Thread worker = new Thread((ThreadStart)delegate
            {
                if (_fetchingCovers) return;
                _fetchingCovers = true;
                try
                {
                    string apiKey = _settings != null ? (_settings.SteamGridDbApiKey ?? "") : "";
                    CoverOverrideMap overrides = SettingsStore.LoadCoverOverrides();

                    List<InstalledGameItem> pcMissing = new List<InstalledGameItem>();
                    List<GameItem> dlMissing = new List<GameItem>();
                    lock (_scanLock)
                    {
                        if (_pcGames != null)
                        {
                            for (int i = 0; i < _pcGames.Count; i++)
                                if (!_pcGames[i].HasCover) pcMissing.Add(_pcGames[i]);
                        }
                        if (_downloadedGames != null)
                        {
                            for (int i = 0; i < _downloadedGames.Count; i++)
                                if (!_downloadedGames[i].HasLocalCover) dlMissing.Add(_downloadedGames[i]);
                        }
                    }

                    _fetchDone = 0;
                    _fetchTotal = pcMissing.Count + dlMissing.Count;

                    for (int i = 0; i < pcMissing.Count; i++)
                    {
                        InstalledGameItem g = pcMissing[i];
                        try
                        {
                            string coverUrl = "";
                            if (!string.IsNullOrEmpty(apiKey))
                            {
                                List<SteamGridCandidate> cands = SteamGridService.SearchCovers(g.Name, apiKey, 1);
                                if (cands.Count > 0) coverUrl = cands[0].FullUrl;
                            }
                            if (string.IsNullOrEmpty(coverUrl))
                            {
                                coverUrl = SteamGridService.SearchSteamFallbackCoverUrl(g.Name, g.AppId);
                            }
                            if (!string.IsNullOrEmpty(coverUrl))
                            {
                                SteamGridService.DownloadAndSaveCover(g.SafeId, coverUrl);
                                PcGameScanner.ResolveCover(g, overrides);
                                Interlocked.Increment(ref _libraryVersion);
                            }
                        }
                        catch { }
                        _fetchDone++;
                    }

                    for (int i = 0; i < dlMissing.Count; i++)
                    {
                        GameItem g = dlMissing[i];
                        try
                        {
                            string coverUrl = "";
                            if (!string.IsNullOrEmpty(apiKey))
                            {
                                List<SteamGridCandidate> cands = SteamGridService.SearchCovers(g.CleanQuery, apiKey, 1);
                                if (cands.Count > 0) coverUrl = cands[0].FullUrl;
                            }
                            if (string.IsNullOrEmpty(coverUrl))
                            {
                                coverUrl = SteamGridService.SearchSteamFallbackCoverUrl(g.CleanQuery, "");
                            }
                            if (!string.IsNullOrEmpty(coverUrl))
                            {
                                SteamGridService.DownloadAndSaveCover(g.Id, coverUrl);
                                LibraryScanner.ResolveCover(g, overrides);
                                Interlocked.Increment(ref _libraryVersion);
                            }
                        }
                        catch { }
                        _fetchDone++;
                    }
                }
                finally
                {
                    _fetchingCovers = false;
                }
            });
            worker.IsBackground = true;
            worker.Start();
        }

        private void FetchMissingPcCoversEndpoint(NetworkStream stream)
        {
            if (_fetchingCovers)
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "started", false }, { "alreadyRunning", true } });
                return;
            }

            List<InstalledGameItem> missing = new List<InstalledGameItem>();
            lock (_scanLock)
            {
                foreach (InstalledGameItem g in _pcGames)
                {
                    if (!g.HasCover) missing.Add(g);
                }
            }

            if (missing.Count == 0)
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "started", false }, { "total", 0 } });
                return;
            }

            _fetchingCovers = true;
            _fetchDone = 0;
            _fetchTotal = missing.Count;

            string apiKey = _settings.SteamGridDbApiKey ?? "";
            Thread worker = new Thread((ThreadStart)delegate
            {
                try
                {
                    for (int i = 0; i < missing.Count; i++)
                    {
                        InstalledGameItem g = missing[i];
                        try
                        {
                            string coverUrl = "";
                            if (!string.IsNullOrEmpty(apiKey))
                            {
                                List<SteamGridCandidate> cands = SteamGridService.SearchCovers(g.Name, apiKey, 1);
                                if (cands.Count > 0) coverUrl = cands[0].FullUrl;
                            }
                            if (string.IsNullOrEmpty(coverUrl))
                            {
                                coverUrl = SteamGridService.SearchSteamFallbackCoverUrl(g.Name, g.AppId);
                            }
                            if (!string.IsNullOrEmpty(coverUrl))
                            {
                                SteamGridService.DownloadAndSaveCover(g.SafeId, coverUrl);
                                PcGameScanner.ResolveCover(g, SettingsStore.LoadCoverOverrides());
                                Interlocked.Increment(ref _libraryVersion);
                            }
                        }
                        catch { }
                        _fetchDone = i + 1;
                    }
                }
                finally
                {
                    _fetchingCovers = false;
                }
            });
            worker.IsBackground = true;
            worker.Start();

            WriteJson(stream, 200, new Dictionary<string, object> { { "started", true }, { "total", missing.Count } });
        }

        private InstalledGameItem FindPcGame(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            lock (_scanLock)
            {
                for (int i = 0; i < _pcGames.Count; i++)
                {
                    if (_pcGames[i].Id == id) return _pcGames[i];
                }
            }
            return null;
        }

        private InstalledGameItem FindPcGameBySafeId(string safeId)
        {
            if (string.IsNullOrEmpty(safeId)) return null;
            lock (_scanLock)
            {
                for (int i = 0; i < _pcGames.Count; i++)
                {
                    if (_pcGames[i].SafeId == safeId) return _pcGames[i];
                }
            }
            return null;
        }

        private void GetMetadataEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            string kind = "library";
            string id = "";
            string refreshStr = "0";
            req.Query.TryGetValue("kind", out kind);
            req.Query.TryGetValue("id", out id);
            req.Query.TryGetValue("refresh", out refreshStr);
            bool refresh = refreshStr == "1" || string.Equals(refreshStr, "true", StringComparison.OrdinalIgnoreCase);

            if (kind == "pc")
            {
                InstalledGameItem pcGame = FindPcGame(id);
                if (pcGame == null)
                {
                    WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                    return;
                }
                if (!pcGame.HasCover && !string.IsNullOrEmpty(_settings.SteamGridDbApiKey))
                {
                    try
                    {
                        List<SteamGridCandidate> c = SteamGridService.SearchCovers(pcGame.Name, _settings.SteamGridDbApiKey, 1);
                        if (c.Count > 0)
                        {
                            SteamGridService.DownloadAndSaveCover(pcGame.SafeId, c[0].FullUrl);
                            PcGameScanner.ResolveCover(pcGame, SettingsStore.LoadCoverOverrides());
                        }
                    }
                    catch { }
                }
                GameMetadata pcMeta = GameMetadataService.GetOrFetch(
                    pcGame.SafeId,
                    pcGame.Name,
                    pcGame.AppId,
                    pcGame.InstallDir,
                    _settings.SteamGridDbApiKey,
                    refresh
                );
                WriteJson(stream, 200, new Dictionary<string, object> { { "metadata", pcMeta }, { "pcGame", pcGame } });
                return;
            }

            GameItem game = FindGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }
            if (!game.HasLocalCover && !string.IsNullOrEmpty(_settings.SteamGridDbApiKey))
            {
                try
                {
                    List<SteamGridCandidate> c = SteamGridService.SearchCovers(game.CleanQuery, _settings.SteamGridDbApiKey, 1);
                    if (c.Count > 0)
                    {
                        SteamGridService.DownloadAndSaveCover(game.Id, c[0].FullUrl);
                        LibraryScanner.ResolveCover(game, SettingsStore.LoadCoverOverrides());
                    }
                }
                catch { }
            }
            GameMetadata meta = GameMetadataService.GetOrFetch(
                game.Id,
                game.CleanQuery,
                "",
                "",
                _settings.SteamGridDbApiKey,
                refresh
            );
            WriteJson(stream, 200, new Dictionary<string, object> { { "metadata", meta }, { "game", game } });
        }

        private void ServeMediaEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            string key = "";
            string type = "hero";
            string steamId = "";
            req.Query.TryGetValue("key", out key);
            req.Query.TryGetValue("type", out type);
            req.Query.TryGetValue("steamId", out steamId);

            string filePath = GameMetadataService.FindMediaFilePath(key, type, steamId);
            if (string.IsNullOrEmpty(filePath) || !File.Exists(filePath))
            {
                WriteBytes(stream, 404, "text/plain", new byte[0]);
                return;
            }

            string ext = Path.GetExtension(filePath).ToLowerInvariant();
            string mime = "image/jpeg";
            if (ext == ".png") mime = "image/png";
            else if (ext == ".webp") mime = "image/webp";

            WriteBytes(stream, 200, mime, File.ReadAllBytes(filePath));
        }

        private void SearchMediaEndpoint(SimpleHttpRequest req, NetworkStream stream, string mediaKind)
        {
            string q = "";
            req.Query.TryGetValue("q", out q);
            if (string.IsNullOrEmpty(_settings.SteamGridDbApiKey))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Configure sua API Key do SteamGridDB nas Configuracoes." } });
                return;
            }
            List<SteamGridCandidate> list = mediaKind == "logos"
                ? SteamGridService.SearchLogos(q, _settings.SteamGridDbApiKey, 12)
                : SteamGridService.SearchHeroes(q, _settings.SteamGridDbApiKey, 12);
            WriteJson(stream, 200, new Dictionary<string, object> { { "results", list } });
        }

        private void ApplyMediaEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string key = GetBodyStr(body, "key", "");
            string mediaType = GetBodyStr(body, "type", "hero");
            string imageUrl = GetBodyStr(body, "imageUrl", "");
            string suffix = mediaType == "logo" ? "_logo" : "_hero";

            string saved = SteamGridService.DownloadAndSaveMediaFile(key + suffix, imageUrl, false);
            string url = !string.IsNullOrEmpty(saved) && File.Exists(saved)
                ? "/api/media?key=" + Uri.EscapeDataString(key) + "&type=" + Uri.EscapeDataString(mediaType) + "&t=" + File.GetLastWriteTimeUtc(saved).Ticks
                : "";
            WriteJson(stream, 200, new Dictionary<string, object> { { "url", url } });
        }

        private void PickLocalMediaEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string key = GetBodyStr(body, "key", "");
            string mediaType = GetBodyStr(body, "type", "hero");
            string suffix = mediaType == "logo" ? "_logo" : "_hero";

            string selected = FolderPickerHelper.PickImage(_uiHost, mediaType == "logo" ? "Escolher Logo" : "Escolher Papel de Parede");
            if (string.IsNullOrEmpty(selected))
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                return;
            }

            string saved = SteamGridService.SaveLocalMediaFile(key + suffix, selected, false);
            string url = !string.IsNullOrEmpty(saved) && File.Exists(saved)
                ? "/api/media?key=" + Uri.EscapeDataString(key) + "&type=" + Uri.EscapeDataString(mediaType) + "&t=" + File.GetLastWriteTimeUtc(saved).Ticks
                : "";
            WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", false }, { "url", url } });
        }

        private void FetchMissingCoversEndpoint(NetworkStream stream)
        {
            if (_fetchingCovers)
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "started", false }, { "alreadyRunning", true } });
                return;
            }

            List<GameItem> missing = new List<GameItem>();
            HashSet<string> seenIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            lock (_scanLock)
            {
                foreach (GameItem g in _downloadedGames)
                {
                    if (!g.HasLocalCover && seenIds.Add(g.Id)) missing.Add(g);
                }
                foreach (GameItem g in _library.Games)
                {
                    if (!g.HasLocalCover && seenIds.Add(g.Id)) missing.Add(g);
                }
            }

            if (missing.Count == 0)
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "started", false }, { "total", 0 } });
                return;
            }

            _fetchingCovers = true;
            _fetchDone = 0;
            _fetchTotal = missing.Count;

            string apiKey = _settings.SteamGridDbApiKey ?? "";
            Thread worker = new Thread((ThreadStart)delegate
            {
                try
                {
                    for (int i = 0; i < missing.Count; i++)
                    {
                        GameItem g = missing[i];
                        try
                        {
                            string coverUrl = "";
                            if (!string.IsNullOrEmpty(apiKey))
                            {
                                List<SteamGridCandidate> cands = SteamGridService.SearchCovers(g.CleanQuery, apiKey, 1);
                                if (cands.Count > 0) coverUrl = cands[0].FullUrl;
                            }
                            if (string.IsNullOrEmpty(coverUrl))
                            {
                                coverUrl = SteamGridService.SearchSteamFallbackCoverUrl(g.CleanQuery, "");
                            }
                            if (!string.IsNullOrEmpty(coverUrl))
                            {
                                SteamGridService.DownloadAndSaveCover(g.Id, coverUrl);
                                LibraryScanner.ResolveCover(g, SettingsStore.LoadCoverOverrides());
                                Interlocked.Increment(ref _libraryVersion);
                            }
                        }
                        catch { }
                        _fetchDone = i + 1;
                    }
                }
                finally
                {
                    _fetchingCovers = false;
                }
            });
            worker.IsBackground = true;
            worker.Start();

            WriteJson(stream, 200, new Dictionary<string, object> { { "started", true }, { "total", missing.Count } });
        }

        private void StartDownloadEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameId = GetBodyStr(body, "gameId", "");
            bool extractZip = false;
            object extVal;
            if (body.TryGetValue("extractZip", out extVal) && extVal is bool)
            {
                extractZip = (bool)extVal;
            }

            GameItem game = FindGame(gameId);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            DownloadItem dl = _engine.StartDownload(game, _settings, extractZip);
            WriteJson(stream, 200, new Dictionary<string, object> { { "download", dl } });
        }

        private void ServeDirectFileDownload(SimpleHttpRequest req, NetworkStream stream)
        {
            string id = "";
            req.Query.TryGetValue("id", out id);
            GameItem game = FindGame(id);
            if (game == null || !File.Exists(game.TorrentPath))
            {
                WriteBytes(stream, 404, "text/plain", Encoding.UTF8.GetBytes("Arquivo nao encontrado"));
                return;
            }

            FileInfo fi = new FileInfo(game.TorrentPath);
            string safeName = fi.Name.Replace("\"", "");
            string header = string.Format(
                "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Disposition: attachment; filename=\"{0}\"\r\nContent-Length: {1}\r\nConnection: close\r\n\r\n",
                safeName,
                fi.Length
            );
            byte[] headerBytes = Encoding.UTF8.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (req.Method == "HEAD")
            {
                stream.Flush();
                return;
            }

            byte[] buf = new byte[262144];
            using (FileStream fs = new FileStream(game.TorrentPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int read;
                while ((read = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    stream.Write(buf, 0, read);
                }
            }
            stream.Flush();
        }

        private void DownloadActionEndpoint(SimpleHttpRequest req, NetworkStream stream, string action)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "");
            bool ok = false;
            if (action == "pause") ok = _engine.PauseDownload(id);
            else if (action == "resume") ok = _engine.ResumeDownload(id);
            else if (action == "remove") ok = _engine.RemoveDownload(id);

            WriteJson(stream, 200, new Dictionary<string, object> { { "ok", ok }, { "downloads", _engine.GetDownloads() } });
        }

        private void OpenUrlEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string url = GetBodyStr(body, "url", "").Trim();
            if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase) &&
                !url.StartsWith("http://", StringComparison.OrdinalIgnoreCase))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "URL invalida." } });
                return;
            }
            Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true });
            WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
        }

        private void OpenFolderEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string path = GetBodyStr(body, "path", "");
            string downloadId = GetBodyStr(body, "downloadId", "");
            string gameId = GetBodyStr(body, "gameId", "");

            if (string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(downloadId))
            {
                DownloadItem dl = _engine.GetById(downloadId);
                if (dl != null) path = dl.SaveDir;
            }
            if (string.IsNullOrEmpty(path) && !string.IsNullOrEmpty(gameId))
            {
                GameItem g = FindGame(gameId);
                if (g != null) path = Path.GetDirectoryName(g.TorrentPath);
            }
            if (string.IsNullOrEmpty(path))
            {
                path = _settings.DownloadsFolder;
            }

            if (File.Exists(path))
            {
                Process.Start("explorer.exe", "/select,\"" + path + "\"");
            }
            else if (Directory.Exists(path))
            {
                Process.Start("explorer.exe", "\"" + path + "\"");
            }
            else
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Pasta nao encontrada" } });
                return;
            }

            WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true } });
        }

        private void ToggleLibraryFavoriteEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "");
            GameItem game = FindGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }
            if (_settings.LibraryFavoriteIds == null) _settings.LibraryFavoriteIds = new List<string>();
            if (game.IsFavorite)
            {
                game.IsFavorite = false;
                _settings.LibraryFavoriteIds.RemoveAll(delegate(string x) { return string.Equals(x, id, StringComparison.OrdinalIgnoreCase); });
            }
            else
            {
                game.IsFavorite = true;
                if (!_settings.LibraryFavoriteIds.Contains(id)) _settings.LibraryFavoriteIds.Add(id);
            }
            SettingsStore.Save(_settings);
            Interlocked.Increment(ref _libraryVersion);
            WriteJson(stream, 200, new Dictionary<string, object> { { "game", game } });
        }

        private string FindPlayableRomFile(GameItem game)
        {
            if (game == null) return "";

            // 1. Check scanned DownloadedPath on the game item
            string found = FindPlayableFileInPath(game.DownloadedPath);
            if (!string.IsNullOrEmpty(found)) return found;

            // 1b. Check TorrentPath (for manually added / scanned / direct ROM items)
            if (!string.IsNullOrEmpty(game.TorrentPath) && !string.Equals(game.TorrentPath, game.DownloadedPath, StringComparison.OrdinalIgnoreCase))
            {
                found = FindPlayableFileInPath(game.TorrentPath);
                if (!string.IsNullOrEmpty(found)) return found;
            }

            // 2. Check active/completed downloads queue directly (in case library wasn't rescanned yet)
            try
            {
                List<DownloadItem> dls = _engine.GetDownloads();
                for (int i = 0; i < dls.Count; i++)
                {
                    DownloadItem dl = dls[i];
                    if (dl == null || !string.Equals(dl.GameId, game.Id, StringComparison.OrdinalIgnoreCase)) continue;
                    if (dl.Status == "complete")
                    {
                        found = FindPlayableFileInPath(dl.OutputPath);
                        if (!string.IsNullOrEmpty(found)) return found;
                    }
                }
            }
            catch { }

            // 3. Fallback: scan DownloadsFolder\<Category>\ directly (both promoted files and subfolders)
            try
            {
                string dlBase = !string.IsNullOrEmpty(_settings.DownloadsFolder)
                    ? _settings.DownloadsFolder
                    : SettingsStore.GetDownloadsDirectoryFallback();
                string catDir = Path.Combine(dlBase, string.IsNullOrEmpty(game.Category) ? "Geral" : game.Category);
                if (Directory.Exists(catDir))
                {
                    string targetKey = NormalizeMatchKey(game.Title);
                    string consoleKey = EmulatorManager.DetectConsoleKey(game.Category, game.FileFormat);

                    // 3a. Check promoted playable files directly inside catDir
                    string[] topFiles = Directory.GetFiles(catDir, "*.*", SearchOption.TopDirectoryOnly);
                    for (int i = 0; i < topFiles.Length; i++)
                    {
                        string fnKey = NormalizeMatchKey(Path.GetFileNameWithoutExtension(topFiles[i]));
                        if (!string.IsNullOrEmpty(targetKey) && !string.IsNullOrEmpty(fnKey) &&
                            (fnKey.Contains(targetKey) || targetKey.Contains(fnKey)))
                        {
                            found = FindPlayableFileInPath(topFiles[i]);
                            if (!string.IsNullOrEmpty(found)) return found;
                        }
                    }

                    // 3b. Check matching subfolders inside catDir (auto-extracting if still .zip/.7z/.rar)
                    string[] subDirs = Directory.GetDirectories(catDir);
                    for (int i = 0; i < subDirs.Length; i++)
                    {
                        string dnKey = NormalizeMatchKey(Path.GetFileName(subDirs[i]));
                        if (!string.IsNullOrEmpty(targetKey) && !string.IsNullOrEmpty(dnKey) &&
                            (dnKey.Contains(targetKey) || targetKey.Contains(dnKey)))
                        {
                            found = FindPlayableFileInPath(subDirs[i]);
                            if (!string.IsNullOrEmpty(found)) return found;

                            // Subfolder exists but still has unextracted archives: extract & clean on the fly
                            string promoted = TorrentEngine.ProcessGameFolder(subDirs[i], catDir, consoleKey, game.Title);
                            if (!string.IsNullOrEmpty(promoted) && File.Exists(promoted)) return promoted;
                            found = FindPlayableFileInPath(subDirs[i]);
                            if (!string.IsNullOrEmpty(found)) return found;
                        }
                    }
                }
            }
            catch { }

            // 4. Fallback: if the original library file is already a ROM/ISO
            if (!string.Equals(game.FileKind, "torrent", StringComparison.OrdinalIgnoreCase) &&
                !string.Equals(game.FileKind, "archive", StringComparison.OrdinalIgnoreCase) &&
                File.Exists(game.TorrentPath))
            {
                return game.TorrentPath;
            }
            return "";
        }

        private static string NormalizeMatchKey(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string clean = NameCleaner.CleanTitle(raw).ToLowerInvariant();
            StringBuilder sb = new StringBuilder(clean.Length);
            bool prevSpace = false;
            for (int i = 0; i < clean.Length; i++)
            {
                char ch = clean[i];
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                    prevSpace = false;
                }
                else if (!prevSpace)
                {
                    sb.Append(' ');
                    prevSpace = true;
                }
            }
            return sb.ToString().Trim();
        }

        private static string FindPlayableFileInPath(string targetPath)
        {
            if (string.IsNullOrEmpty(targetPath)) return "";
            if (File.Exists(targetPath))
            {
                string fExt = Path.GetExtension(targetPath).ToLowerInvariant();
                if (fExt != ".torrent" && fExt != ".aria2" && fExt != ".part" && fExt != ".tmp" &&
                    fExt != ".zip" && fExt != ".rar" && fExt != ".7z")
                    return targetPath;
                return "";
            }
            if (Directory.Exists(targetPath))
            {
                string[] files = Directory.GetFiles(targetPath, "*.*", SearchOption.AllDirectories);
                string bestIso = "";
                long bestIsoLen = -1;
                string anyXex = "";
                string binImg = "";

                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    string name = Path.GetFileName(f);
                    string ext = Path.GetExtension(f).ToLowerInvariant();

                    if (string.Equals(name, "EBOOT.BIN", StringComparison.OrdinalIgnoreCase)) return f;
                    if (string.Equals(name, "default.xex", StringComparison.OrdinalIgnoreCase)) return f;

                    if (ext == ".iso")
                    {
                        try
                        {
                            long len = new FileInfo(f).Length;
                            if (len > bestIsoLen) { bestIsoLen = len; bestIso = f; }
                        }
                        catch { if (string.IsNullOrEmpty(bestIso)) bestIso = f; }
                        continue;
                    }

                    if (ext == ".xex" && string.IsNullOrEmpty(anyXex)) { anyXex = f; continue; }

                    if (ext == ".sfc" || ext == ".smc" || ext == ".nes" || ext == ".gba" || ext == ".gbc" || ext == ".gb" ||
                        ext == ".z64" || ext == ".n64" || ext == ".v64" || ext == ".nds" || ext == ".gen" || ext == ".md" ||
                        ext == ".smd" || ext == ".sms" || ext == ".gg" || ext == ".cue" || ext == ".chd" ||
                        ext == ".cso" || ext == ".pbp" || ext == ".rvz" || ext == ".wbfs" ||
                        ext == ".gcm" || ext == ".ciso" || ext == ".gcz" ||
                        ext == ".3ds" || ext == ".cia" || ext == ".cci")
                    {
                        return f;
                    }

                    if (ext == ".nsp" || ext == ".xci")
                    {
                        if (LibraryScanner.IsSwitchUpdateOrDlc(f)) continue;
                        try
                        {
                            long len = new FileInfo(f).Length;
                            if (len > bestIsoLen) { bestIsoLen = len; bestIso = f; }
                        }
                        catch { if (string.IsNullOrEmpty(bestIso)) bestIso = f; }
                        continue;
                    }

                    if ((ext == ".nsz" || ext == ".xcz") && !LibraryScanner.IsSwitchUpdateOrDlc(f) && string.IsNullOrEmpty(anyXex))
                    {
                        anyXex = f;
                        continue;
                    }

                    if ((ext == ".bin" || ext == ".img") && string.IsNullOrEmpty(binImg))
                    {
                        binImg = f;
                    }
                }

                if (!string.IsNullOrEmpty(bestIso)) return bestIso;
                if (!string.IsNullOrEmpty(anyXex)) return anyXex;
                if (!string.IsNullOrEmpty(binImg)) return binImg;

                // Xbox 360 GOD container fallback (folder 00007000\<hex_header_file>)
                for (int i = 0; i < files.Length; i++)
                {
                    string f = files[i];
                    if (f.IndexOf("00007000", StringComparison.OrdinalIgnoreCase) >= 0 &&
                        string.IsNullOrEmpty(Path.GetExtension(f)) &&
                        f.IndexOf(".data", StringComparison.OrdinalIgnoreCase) < 0)
                    {
                        return f;
                    }
                }
            }
            return "";
        }

        private static string MapEmulatorJsCore(string consoleKey)
        {
            if (consoleKey == "snes") return "snes";
            if (consoleKey == "nes") return "nes";
            if (consoleKey == "gba") return "gba";
            if (consoleKey == "gb") return "gb";
            if (consoleKey == "n64") return "n64";
            if (consoleKey == "nds") return "nds";
            if (consoleKey == "genesis") return "segaMD";
            if (consoleKey == "ps1") return "psx";
            if (consoleKey == "psp") return "psp";
            return "";
        }

        private void ServeRomStream(SimpleHttpRequest req, NetworkStream stream)
        {
            string id = "";
            req.Query.TryGetValue("id", out id);
            GameItem game = FindGame(id);
            string romPath = FindPlayableRomFile(game);
            if (string.IsNullOrEmpty(romPath) || !File.Exists(romPath))
            {
                WriteBytes(stream, 404, "text/plain", Encoding.UTF8.GetBytes("ROM nao encontrada"));
                return;
            }

            FileInfo fi = new FileInfo(romPath);
            string safeName = fi.Name.Replace("\"", "");
            string header = string.Format(
                "HTTP/1.1 200 OK\r\nContent-Type: application/octet-stream\r\nContent-Disposition: inline; filename=\"{0}\"\r\nContent-Length: {1}\r\nAccess-Control-Allow-Origin: *\r\nCross-Origin-Resource-Policy: cross-origin\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n",
                safeName,
                fi.Length
            );
            byte[] headerBytes = Encoding.UTF8.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (req.Method == "HEAD")
            {
                stream.Flush();
                return;
            }

            byte[] buf = new byte[262144];
            using (FileStream fs = new FileStream(romPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            {
                int read;
                while ((read = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    stream.Write(buf, 0, read);
                }
            }
            stream.Flush();
        }

        private void ServeEmbeddedPlayerPage(SimpleHttpRequest req, NetworkStream stream)
        {
            string id = "";
            string core = "";
            req.Query.TryGetValue("id", out id);
            req.Query.TryGetValue("core", out core);

            GameItem game = FindGame(id);
            if (game == null)
            {
                WriteBytes(stream, 404, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<h1>Jogo nao encontrado</h1>"));
                return;
            }

            string romPath = FindPlayableRomFile(game);
            string romFileName = !string.IsNullOrEmpty(romPath) ? Path.GetFileName(romPath) : game.TorrentFileName;
            string consoleKey = EmulatorManager.DetectConsoleKey(game.Category, game.FileFormat);
            if (string.IsNullOrEmpty(core)) core = MapEmulatorJsCore(consoleKey);
            if (string.IsNullOrEmpty(core))
            {
                WriteBytes(stream, 400, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<html><body style='background:#0c0e14;color:#fff;font-family:sans-serif;display:flex;align-items:center;justify-content:center;height:100vh;margin:0;text-align:center;'><div><h2>Este console requer emulador externo</h2><p>Use o botao 'Abrir no RetroArch / Emulador Externo' acima.</p></div></body></html>"));
                return;
            }

            string safeTitle = (game.Title ?? "Jogo").Replace("\\", "\\\\").Replace("'", "\\'");
            string safeFile = (romFileName ?? "game.bin").Replace("\\", "\\\\").Replace("'", "\\'");
            string romUrl = "/api/rom-stream?id=" + Uri.EscapeDataString(game.Id);

            string html = "<!DOCTYPE html><html lang='pt-BR'><head><meta charset='UTF-8'/><title>" + safeTitle + "</title>" +
                "<style>html,body{margin:0;padding:0;width:100%;height:100%;background:#000;overflow:hidden;font-family:'Segoe UI',sans-serif;}#game{width:100vw;height:100vh;}</style>" +
                "</head><body><div id='game'></div><script>" +
                "EJS_player = '#game';" +
                "EJS_core = '" + core + "';" +
                "EJS_gameName = '" + safeTitle + "';" +
                "EJS_gameUrl = '" + romUrl + "';" +
                "EJS_fileName = '" + safeFile + "';" +
                "EJS_pathtodata = 'https://cdn.emulatorjs.org/stable/data/';" +
                "EJS_color = '#0a84ff';" +
                "EJS_startOnLoaded = true;" +
                "EJS_language = 'pt-BR';" +
                "</script><script crossorigin='anonymous' src='https://cdn.emulatorjs.org/stable/data/loader.js'></script></body></html>";

            byte[] playerBytes = Encoding.UTF8.GetBytes(html);
            string playerHeader = string.Format(
                "HTTP/1.1 200 OK\r\nContent-Type: text/html; charset=utf-8\r\nContent-Length: {0}\r\nCross-Origin-Opener-Policy: same-origin\r\nCross-Origin-Embedder-Policy: credentialless\r\nCache-Control: no-cache\r\nConnection: close\r\n\r\n",
                playerBytes.Length
            );
            byte[] phBytes = Encoding.ASCII.GetBytes(playerHeader);
            stream.Write(phBytes, 0, phBytes.Length);
            stream.Write(playerBytes, 0, playerBytes.Length);
            stream.Flush();
        }

        private void PlayGameEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "");
            GameItem game = FindGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado" } });
                return;
            }

            string emuPath = EmulatorManager.ResolveEmulatorForGame(game, _settings);
            string launchTarget = FindPlayableRomFile(game);
            if (string.IsNullOrEmpty(launchTarget))
            {
                if (string.Equals(game.FileKind, "archive", StringComparison.OrdinalIgnoreCase))
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Este jogo ainda esta compactado. Clique em 'Baixar e Extrair' antes de jogar." } });
                    return;
                }
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Arquivo executavel/ROM do jogo nao encontrado na pasta de Downloads." } });
                return;
            }

            string consoleKey = EmulatorManager.DetectConsoleKey(game.Category, game.FileFormat);
            if (consoleKey == "switch")
            {
                string gameFolder = File.Exists(launchTarget) ? (Path.GetDirectoryName(launchTarget) ?? "") : launchTarget;
                string dlBase = !string.IsNullOrEmpty(_settings.DownloadsFolder)
                    ? _settings.DownloadsFolder
                    : SettingsStore.GetDownloadsDirectoryFallback();
                string catRoot = Path.Combine(dlBase, string.IsNullOrEmpty(game.Category) ? "Nintendo Switch" : game.Category);

                // If the game is inside its own subfolder (e.g. Hollow Knight\), auto-convert any .nsz/.xcz & auto-install Updates/DLCs to NAND!
                bool hasDedicatedFolder = !string.IsNullOrEmpty(gameFolder) && Directory.Exists(gameFolder) &&
                    !string.Equals(Path.GetFullPath(gameFolder).TrimEnd('\\'), Path.GetFullPath(catRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(Path.GetFullPath(gameFolder).TrimEnd('\\'), Path.GetFullPath(dlBase).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

                if (hasDedicatedFolder)
                {
                    string[] nszFiles = Directory.GetFiles(gameFolder, "*.nsz", SearchOption.AllDirectories);
                    string[] xczFiles = Directory.GetFiles(gameFolder, "*.xcz", SearchOption.AllDirectories);
                    for (int i = 0; i < nszFiles.Length; i++)
                    {
                        string outP, convErr;
                        if (!NszConverter.ConvertFile(nszFiles[i], true, out outP, out convErr))
                        {
                            WriteJson(stream, 400, new Dictionary<string, object> { { "error", convErr } });
                            return;
                        }
                    }
                    for (int i = 0; i < xczFiles.Length; i++)
                    {
                        string outP, convErr;
                        if (!NszConverter.ConvertFile(xczFiles[i], true, out outP, out convErr))
                        {
                            WriteJson(stream, 400, new Dictionary<string, object> { { "error", convErr } });
                            return;
                        }
                    }
                    // Re-resolve launchTarget from the game folder (always prefer Base Game, never Update/DLC!)
                    string refreshed = FindPlayableFileInPath(gameFolder);
                    if (!string.IsNullOrEmpty(refreshed)) launchTarget = refreshed;
                    NszConverter.AutoInstallUpdatesInFolder(gameFolder, emuPath, launchTarget);
                }
                else
                {
                    string ltExt = (Path.GetExtension(launchTarget) ?? "").ToLowerInvariant();
                    if (ltExt == ".nsz" || ltExt == ".xcz")
                    {
                        string outP, convErr;
                        if (!NszConverter.ConvertFile(launchTarget, true, out outP, out convErr))
                        {
                            WriteJson(stream, 400, new Dictionary<string, object> { { "error", convErr } });
                            return;
                        }
                        launchTarget = outP;
                    }
                }

                EmulatorManager.SyncSwitchSupportToEmulator(emuPath, _settings);
                NszConverter.SyncSwitchKeys(emuPath);
                EmulatorManager.EnsureSwitchGameDirInQtConfig(emuPath, Directory.Exists(catRoot) ? catRoot : gameFolder);
            }
            if (consoleKey == "xbox360" && string.Equals(Path.GetExtension(launchTarget), ".iso", StringComparison.OrdinalIgnoreCase))
            {
                string xexOut, xErr;
                if (!XboxIsoConverter.EnsurePlayableXexForIso(launchTarget, out xexOut, out xErr))
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", xErr } });
                    return;
                }
                launchTarget = xexOut;
            }
            if (consoleKey == "ps2")
            {
                string docBios = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "bios");
                string ps2Bios = Directory.Exists(docBios) && Directory.GetFiles(docBios, "*.bin").Length > 0
                    ? docBios
                    : EmulatorManager.GetSupportFolder("ps2", _settings);
                EmulatorManager.ConfigurePs2BiosIni(ps2Bios, _settings);
            }
            string selectedCore = EmulatorManager.GetSelectedRetroArchCore(consoleKey, _settings);

            // Auto-download the recommended RetroArch core on demand if missing
            if (!string.IsNullOrEmpty(emuPath) &&
                Path.GetFileName(emuPath).IndexOf("retroarch", StringComparison.OrdinalIgnoreCase) >= 0 &&
                !string.IsNullOrEmpty(selectedCore))
            {
                try { ComponentInstaller.EnsureRetroArchCore(emuPath, selectedCore); } catch { }
            }

            string err;
            if (!EmulatorManager.LaunchWithEmulator(emuPath, launchTarget, consoleKey, selectedCore, out err))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", err } });
                return;
            }
            _trophies.StartGameSession(
                "lib_" + game.Id,
                game.Title,
                string.IsNullOrEmpty(game.Category) ? "Emulador" : game.Category,
                "/api/cover?id=" + Uri.EscapeDataString(game.Id),
                0
            );
            WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true }, { "emulator", emuPath }, { "target", launchTarget }, { "core", selectedCore } });
        }

        private void SetEmulatorCoreEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string consoleKey = GetBodyStr(body, "consoleKey", "").Trim();
            string coreDll = GetBodyStr(body, "coreDll", "").Trim();
            if (!string.IsNullOrEmpty(consoleKey))
            {
                if (_settings.RetroArchCoreOverrides == null)
                    _settings.RetroArchCoreOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                if (string.IsNullOrEmpty(coreDll))
                    _settings.RetroArchCoreOverrides.Remove(consoleKey);
                else
                    _settings.RetroArchCoreOverrides[consoleKey] = coreDll;

                SettingsStore.Save(_settings);
            }
            ServeState(stream);
        }

        private void InstallComponentEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "").Trim().ToLowerInvariant();
            Action onDone = delegate
            {
                Interlocked.Increment(ref _libraryVersion);
            };

            bool started = false;
            if (id == "all")
            {
                _components.StartInstallAllMissing(onDone);
                started = true;
            }
            else if (id == "aria2" || id == "7zip" || id == "retroarch" || id == "rpcs3" || id == "xenia" || id == "pcsx2" || id == "duckstation" || id == "ppsspp")
            {
                started = _components.StartInstall(id, onDone);
            }

            WriteJson(stream, 200, new Dictionary<string, object>
            {
                { "started", started },
                { "components", _components.GetComponents(_settings) }
            });
        }

        private List<Dictionary<string, object>> BuildSupportInfo()
        {
            string[][] defs = new string[][]
            {
                new string[] { "switch_keys", "NINTENDO SWITCH", "Product Keys (prod.keys / title.keys)", "Necessário para descriptografar jogos de Switch no Ryujinx / Eden / Yuzu.", "Subir prod.keys", "required" },
                new string[] { "switch_fw", "NINTENDO SWITCH", "Firmware do Switch (.zip)", "Pasta para guardar o firmware oficial do Switch para instalar no emulador.", "Subir Firmware (.zip)", "required" },
                new string[] { "ps3", "PLAYSTATION 3 (RPCS3)", "Firmware PS3 (PS3UPDAT.PUP)", "Firmware oficial da Sony necessário para rodar jogos de PS3 no RPCS3.", "Subir PS3UPDAT.PUP", "required" },
                new string[] { "ps2", "PLAYSTATION 2 (PCSX2)", "BIOS do PS2 (.bin / .rom)", "Arquivo de BIOS do PlayStation 2 — salvo direto em pcsx2\\bios\\.", "Subir BIOS PS2", "required" },
                new string[] { "ps1", "PLAYSTATION 1 (DuckStation)", "BIOS do PS1 (.bin)", "Arquivo de BIOS do PlayStation 1 — salvo direto em duckstation\\bios\\.", "Subir BIOS PS1", "required" },
                new string[] { "xbox360", "XBOX 360 (Xenia)", "BIOS / Keys do Xbox 360", "O Xenia Canary NÃO precisa de BIOS ou keys — basta carregar o jogo .ISO / .XEX!", "", "none" },
                new string[] { "psp", "PSP (PPSSPP)", "BIOS / Keys do PSP", "O PPSSPP NÃO precisa de BIOS — já roda .ISO e .CSO direto!", "", "none" },
                new string[] { "retroarch", "RETROARCH (RETRÔ)", "BIOS para pasta system\\", "Opcional para alguns consoles retrô (ex: PS1, Sega CD, Saturn, NDS).", "Subir BIOS RetroArch", "optional" }
            };
            List<Dictionary<string, object>> list = new List<Dictionary<string, object>>();
            for (int i = 0; i < defs.Length; i++)
            {
                string key = defs[i][0];
                string folder = defs[i][5] == "none" ? "" : EmulatorManager.GetSupportFolder(key, _settings);
                int count = defs[i][5] == "none" ? 0 : EmulatorManager.CountSupportFiles(folder);
                list.Add(new Dictionary<string, object>
                {
                    { "key", key },
                    { "consoleName", defs[i][1] },
                    { "label", defs[i][2] },
                    { "hint", defs[i][3] },
                    { "buttonLabel", defs[i][4] },
                    { "mode", defs[i][5] },
                    { "folder", folder ?? "" },
                    { "fileCount", count }
                });
            }
            return list;
        }

        private void InstallRetroArchCoreEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string coreDll = GetBodyStr(body, "coreDll", "").Trim();
            string raExe = ComponentInstaller.DetectComponentPath("retroarch");
            if (string.IsNullOrEmpty(raExe) || !File.Exists(raExe))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Instale o RetroArch primeiro na Central de Componentes." } });
                return;
            }
            bool ok = ComponentInstaller.EnsureRetroArchCore(raExe, coreDll);
            WriteJson(stream, ok ? 200 : 400, new Dictionary<string, object>
            {
                { "ok", ok },
                { "retroArchCores", ComponentInstaller.GetRetroArchCoreCatalog() },
                { "error", ok ? "" : ("Não foi possível baixar o núcleo " + coreDll) }
            });
        }

        private void SyncPs1BiosFile(string sourceFile)
        {
            if (string.IsNullOrEmpty(sourceFile) || !File.Exists(sourceFile)) return;
            string fileName = Path.GetFileName(sourceFile);
            try
            {
                string docPs1 = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "DuckStation", "bios");
                Directory.CreateDirectory(docPs1);
                File.Copy(sourceFile, Path.Combine(docPs1, fileName), true);
            }
            catch { }
            try
            {
                string raBios = EmulatorManager.GetSupportFolder("retroarch", _settings);
                if (!string.IsNullOrEmpty(raBios))
                {
                    Directory.CreateDirectory(raBios);
                    File.Copy(sourceFile, Path.Combine(raBios, fileName), true);
                }
            }
            catch { }
        }

        private void ImportEmulatorSupportEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string key = GetBodyStr(body, "key", "").Trim().ToLowerInvariant();
            string mode = GetBodyStr(body, "mode", "file").Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(key))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Console invalido." } });
                return;
            }

            string targetDir = EmulatorManager.GetSupportFolder(key, _settings);
            if (string.IsNullOrEmpty(targetDir))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Pasta de destino nao encontrada." } });
                return;
            }
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);

            if (mode == "folder")
            {
                string folder = FolderPickerHelper.PickFolder(_uiHost, "Selecionar pasta com arquivos de BIOS", "");
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder))
                {
                    WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                    return;
                }
                string[] allFiles = Directory.GetFiles(folder, "*.*", SearchOption.AllDirectories);
                int copied = 0;
                for (int i = 0; i < allFiles.Length; i++)
                {
                    string f = allFiles[i];
                    string dest = Path.Combine(targetDir, Path.GetFileName(f));
                    File.Copy(f, dest, true);
                    copied++;
                    if (key == "ps1")
                    {
                        SyncPs1BiosFile(f);
                    }
                    if (key == "ps2")
                    {
                        try
                        {
                            string docBios = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "bios");
                            Directory.CreateDirectory(docBios);
                            File.Copy(f, Path.Combine(docBios, Path.GetFileName(f)), true);
                        }
                        catch { }
                        try
                        {
                            string raBios = EmulatorManager.GetSupportFolder("retroarch", _settings);
                            if (!string.IsNullOrEmpty(raBios))
                            {
                                string raPs2 = Path.Combine(raBios, "pcsx2", "bios");
                                Directory.CreateDirectory(raPs2);
                                File.Copy(f, Path.Combine(raPs2, Path.GetFileName(f)), true);
                            }
                        }
                        catch { }
                    }
                }
                if (key == "ps2")
                {
                    EmulatorManager.ConfigurePs2BiosIni(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "bios"), _settings);
                }
                if (key == "switch_keys" || key == "switch" || key == "switch_fw")
                {
                    string swExe = EmulatorManager.ResolveEmulatorForGame(new GameItem { Category = "Nintendo Switch", FileFormat = "NSP" }, _settings);
                    EmulatorManager.SyncSwitchSupportToEmulator(swExe, _settings);
                }
                WriteJson(stream, 200, new Dictionary<string, object>
                {
                    { "cancelled", false },
                    { "copiedCount", copied },
                    { "savedTo", targetDir },
                    { "supportInfo", BuildSupportInfo() }
                });
                return;
            }

            string filter = "Todos os arquivos|*.*";
            string title = "Selecionar arquivo de BIOS / Keys / Firmware";
            if (key == "ps3") { filter = "Firmware PS3 (*.pup)|*.pup|Todos os arquivos|*.*"; title = "Selecionar Firmware PS3 (PS3UPDAT.PUP)"; }
            else if (key == "ps2") { filter = "BIOS PS2 (*.bin;*.rom)|*.bin;*.rom;*.nvm|Todos os arquivos|*.*"; title = "Selecionar BIOS do PlayStation 2"; }
            else if (key == "ps1") { filter = "BIOS PS1 (*.bin)|*.bin|Todos os arquivos|*.*"; title = "Selecionar BIOS do PlayStation 1"; }
            else if (key == "switch_keys" || key == "switch") { filter = "Keys Switch (*.keys)|*.keys|Todos os arquivos|*.*"; title = "Selecionar prod.keys / title.keys do Nintendo Switch"; }
            else if (key == "switch_fw") { filter = "Firmware Switch (*.zip)|*.zip|Todos os arquivos|*.*"; title = "Selecionar Firmware do Nintendo Switch (.zip)"; }

            string selected = FolderPickerHelper.PickSupportFile(_uiHost, title, filter);
            if (string.IsNullOrEmpty(selected) || !File.Exists(selected))
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                return;
            }

            string destFile = Path.Combine(targetDir, Path.GetFileName(selected));
            File.Copy(selected, destFile, true);

            if (key == "ps1")
            {
                SyncPs1BiosFile(selected);
            }
            if (key == "ps2")
            {
                try
                {
                    string docBios = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "bios");
                    Directory.CreateDirectory(docBios);
                    File.Copy(selected, Path.Combine(docBios, Path.GetFileName(selected)), true);
                }
                catch { }
                try
                {
                    string raBios = EmulatorManager.GetSupportFolder("retroarch", _settings);
                    if (!string.IsNullOrEmpty(raBios))
                    {
                        string raPs2 = Path.Combine(raBios, "pcsx2", "bios");
                        Directory.CreateDirectory(raPs2);
                        File.Copy(selected, Path.Combine(raPs2, Path.GetFileName(selected)), true);
                    }
                }
                catch { }
            }
            if (key == "ps2")
            {
                EmulatorManager.ConfigurePs2BiosIni(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "PCSX2", "bios"), _settings);
            }

            // Sync Switch keys & firmware across all Switch emulators (AppData + portable user/)
            if (key == "switch_keys" || key == "switch" || key == "switch_fw")
            {
                string swExe = EmulatorManager.ResolveEmulatorForGame(new GameItem { Category = "Nintendo Switch", FileFormat = "NSP" }, _settings);
                EmulatorManager.SyncSwitchSupportToEmulator(swExe, _settings);
            }

            WriteJson(stream, 200, new Dictionary<string, object>
            {
                { "cancelled", false },
                { "savedTo", destFile },
                { "supportInfo", BuildSupportInfo() }
            });
        }

        private void OpenEmulatorSupportEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string key = GetBodyStr(body, "key", "").Trim().ToLowerInvariant();
            string targetDir = EmulatorManager.GetSupportFolder(key, _settings);
            if (string.IsNullOrEmpty(targetDir))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Pasta nao encontrada." } });
                return;
            }
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
            Process.Start("explorer.exe", "\"" + targetDir + "\"");
            WriteJson(stream, 200, new Dictionary<string, object> { { "ok", true }, { "folder", targetDir } });
        }

        private void PickEmulatorEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string consoleKey = GetBodyStr(body, "consoleKey", "").Trim();
            if (string.IsNullOrEmpty(consoleKey))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Console invalido." } });
                return;
            }

            string selected = FolderPickerHelper.PickExecutable(_uiHost, "Selecionar executavel do emulador (" + consoleKey + ")");
            if (string.IsNullOrEmpty(selected))
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                return;
            }
            if (_settings.EmulatorPaths == null) _settings.EmulatorPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            _settings.EmulatorPaths[consoleKey] = selected;
            SettingsStore.Save(_settings);
            if (string.Equals(consoleKey, "switch", StringComparison.OrdinalIgnoreCase))
            {
                EmulatorManager.SyncSwitchSupportToEmulator(selected, _settings);
            }
            ServeState(stream);
        }

        private void ClearEmulatorEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string consoleKey = GetBodyStr(body, "consoleKey", "").Trim();
            if (_settings.EmulatorPaths != null && !string.IsNullOrEmpty(consoleKey))
            {
                _settings.EmulatorPaths.Remove(consoleKey);
                SettingsStore.Save(_settings);
            }
            ServeState(stream);
        }

        private void ExportBackupEndpoint(NetworkStream stream)
        {
            string defaultName = "Backup_Biblioteca_Tilty_" + DateTime.Now.ToString("yyyyMMdd_HHmm") + ".zip";
            string targetZip = FolderPickerHelper.PickSaveZipFile(_uiHost, "Exportar backup de configuracoes e capas", defaultName);
            if (string.IsNullOrEmpty(targetZip))
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                return;
            }

            string dataDir = SettingsStore.GetDataDirectory();
            string tempDir = Path.Combine(Path.GetTempPath(), "tilty_backup_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                string settingsFile = Path.Combine(dataDir, "settings.json");
                string coversMapFile = Path.Combine(dataDir, "covers_map.json");
                if (File.Exists(settingsFile)) File.Copy(settingsFile, Path.Combine(tempDir, "settings.json"), true);
                if (File.Exists(coversMapFile)) File.Copy(coversMapFile, Path.Combine(tempDir, "covers_map.json"), true);

                CopyDirectoryIfExists(SettingsStore.GetCoversDirectory(), Path.Combine(tempDir, "covers"));
                CopyDirectoryIfExists(Path.Combine(dataDir, "metadata"), Path.Combine(tempDir, "metadata"));

                if (File.Exists(targetZip)) File.Delete(targetZip);
                ZipFile.CreateFromDirectory(tempDir, targetZip, CompressionLevel.Optimal, false);
                WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", false }, { "path", targetZip } });
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private void ImportBackupEndpoint(NetworkStream stream)
        {
            string sourceZip = FolderPickerHelper.PickOpenZipFile(_uiHost, "Importar backup (.zip)");
            if (string.IsNullOrEmpty(sourceZip))
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                return;
            }

            string dataDir = SettingsStore.GetDataDirectory();
            string tempDir = Path.Combine(Path.GetTempPath(), "tilty_restore_" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(tempDir);
                ZipFile.ExtractToDirectory(sourceZip, tempDir);

                string sFile = Path.Combine(tempDir, "settings.json");
                string mFile = Path.Combine(tempDir, "covers_map.json");
                if (File.Exists(sFile)) File.Copy(sFile, Path.Combine(dataDir, "settings.json"), true);
                if (File.Exists(mFile)) File.Copy(mFile, Path.Combine(dataDir, "covers_map.json"), true);

                CopyDirectoryIfExists(Path.Combine(tempDir, "covers"), SettingsStore.GetCoversDirectory());
                CopyDirectoryIfExists(Path.Combine(tempDir, "metadata"), Path.Combine(dataDir, "metadata"));

                _settings = SettingsStore.Load();
                SettingsStore.InvalidateCoverOverrideCache();
                lock (_scanLock)
                {
                    _library = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                    _pcGames = PcGameScanner.ScanAll(_settings);
                }
                ConfigureWatcher(_settings.TorrentsRootFolder);
                Interlocked.Increment(ref _libraryVersion);
                ServeState(stream);
            }
            finally
            {
                try { if (Directory.Exists(tempDir)) Directory.Delete(tempDir, true); } catch { }
            }
        }

        private static void CopyDirectoryIfExists(string src, string dst)
        {
            if (string.IsNullOrEmpty(src) || !Directory.Exists(src)) return;
            Directory.CreateDirectory(dst);
            string[] files = Directory.GetFiles(src);
            for (int i = 0; i < files.Length; i++)
            {
                File.Copy(files[i], Path.Combine(dst, Path.GetFileName(files[i])), true);
            }
            string[] dirs = Directory.GetDirectories(src);
            for (int i = 0; i < dirs.Length; i++)
            {
                CopyDirectoryIfExists(dirs[i], Path.Combine(dst, Path.GetFileName(dirs[i])));
            }
        }

        private void ScanPcEmulatorGamesEndpoint(NetworkStream stream)
        {
            List<string> found = LibraryScanner.ScanEntirePcForEmulatorGames(_settings.DownloadsFolder);
            if (_settings.ScannedEmulatorGamePaths == null) _settings.ScannedEmulatorGamePaths = new List<string>();
            HashSet<string> existing = new HashSet<string>(_settings.ScannedEmulatorGamePaths, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < found.Count; i++)
            {
                if (!existing.Contains(found[i]))
                {
                    _settings.ScannedEmulatorGamePaths.Add(found[i]);
                    existing.Add(found[i]);
                }
            }
            SettingsStore.Save(_settings);
            lock (_scanLock)
            {
                _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
            }
            Interlocked.Increment(ref _libraryVersion);
            StartAutoCoverFetchInBackground();
            ServeState(stream);
        }

        private void ScanSpecificFolderEmulatorGamesEndpoint(NetworkStream stream)
        {
            string selected = FolderPickerHelper.PickFolder(_uiHost, "Escolher pasta com jogos de emulador (Xbox 360, Switch, PS2, etc.)", "");
            if (string.IsNullOrEmpty(selected) || !Directory.Exists(selected))
            {
                ServeState(stream);
                return;
            }

            List<string> found = LibraryScanner.ScanFolderForEmulatorGames(selected);
            if (_settings.ScannedEmulatorGamePaths == null) _settings.ScannedEmulatorGamePaths = new List<string>();
            HashSet<string> existing = new HashSet<string>(_settings.ScannedEmulatorGamePaths, StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < found.Count; i++)
            {
                if (!existing.Contains(found[i]))
                {
                    _settings.ScannedEmulatorGamePaths.Add(found[i]);
                    existing.Add(found[i]);
                }
            }
            SettingsStore.Save(_settings);
            lock (_scanLock)
            {
                _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
            }
            Interlocked.Increment(ref _libraryVersion);
            StartAutoCoverFetchInBackground();
            ServeState(stream);
        }

        private readonly HashSet<string> _autoConvertedDirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        private void TryAutoConvertSwitchFolderAsync(string dir)
        {
            if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return;
            lock (_autoConvertedDirs)
            {
                if (_autoConvertedDirs.Contains(dir)) return;
                _autoConvertedDirs.Add(dir);
            }
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    string[] nszFiles = Directory.GetFiles(dir, "*.nsz", SearchOption.AllDirectories);
                    string[] xczFiles = Directory.GetFiles(dir, "*.xcz", SearchOption.AllDirectories);
                    if (nszFiles.Length == 0 && xczFiles.Length == 0) return;
                    bool changed = false;
                    for (int i = 0; i < nszFiles.Length; i++)
                    {
                        string outP, err;
                        if (NszConverter.ConvertFile(nszFiles[i], true, out outP, out err)) changed = true;
                    }
                    for (int i = 0; i < xczFiles.Length; i++)
                    {
                        string outP, err;
                        if (NszConverter.ConvertFile(xczFiles[i], true, out outP, out err)) changed = true;
                    }
                    if (changed)
                    {
                        lock (_scanLock)
                        {
                            _library = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                            _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
                        }
                        Interlocked.Increment(ref _libraryVersion);
                    }
                }
                catch { }
            });
        }

        private void ConvertNszEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameId = GetBodyStr(body, "gameId", "").Trim();
            string filePath = GetBodyStr(body, "filePath", "").Trim();
            List<string> targets = new List<string>();

            if (!string.IsNullOrEmpty(filePath) && File.Exists(filePath))
            {
                targets.Add(filePath);
            }
            else if (!string.IsNullOrEmpty(gameId))
            {
                GameItem g = FindGame(gameId);
                if (g != null)
                {
                    string cand = !string.IsNullOrEmpty(g.DownloadedPath) ? g.DownloadedPath : g.TorrentPath;
                    if (Directory.Exists(cand))
                    {
                        targets.AddRange(Directory.GetFiles(cand, "*.nsz", SearchOption.AllDirectories));
                        targets.AddRange(Directory.GetFiles(cand, "*.xcz", SearchOption.AllDirectories));
                    }
                    else if (File.Exists(cand))
                    {
                        string parent = Path.GetDirectoryName(cand) ?? "";
                        string dlBase = !string.IsNullOrEmpty(_settings.DownloadsFolder)
                            ? _settings.DownloadsFolder
                            : SettingsStore.GetDownloadsDirectoryFallback();
                        string catRoot = Path.Combine(dlBase, string.IsNullOrEmpty(g.Category) ? "Geral" : g.Category);
                        // If file sits inside a dedicated game subfolder (e.g. Downloads\Nintendo Switch\Hollow Knight\), convert ALL .nsz/.xcz in that subfolder
                        if (!string.IsNullOrEmpty(parent) && !string.Equals(Path.GetFullPath(parent).TrimEnd('\\'), Path.GetFullPath(catRoot).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) &&
                            !string.Equals(Path.GetFullPath(parent).TrimEnd('\\'), Path.GetFullPath(dlBase).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase))
                        {
                            targets.AddRange(Directory.GetFiles(parent, "*.nsz", SearchOption.AllDirectories));
                            targets.AddRange(Directory.GetFiles(parent, "*.xcz", SearchOption.AllDirectories));
                        }
                        else
                        {
                            string ext = (Path.GetExtension(cand) ?? "").ToLowerInvariant();
                            if (ext == ".nsz" || ext == ".xcz") targets.Add(cand);
                        }
                    }
                }
            }

            if (targets.Count == 0)
            {
                string picked = FolderPickerHelper.PickSupportFile(_uiHost, "Selecionar arquivo .NSZ ou .XCZ para converter", "Switch Compactado (*.nsz;*.xcz)|*.nsz;*.xcz|Todos os arquivos|*.*");
                if (string.IsNullOrEmpty(picked))
                {
                    WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                    return;
                }
                targets.Add(picked);
            }

            lock (_nszJobLock)
            {
                if (_nszRunning)
                {
                    WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Ja existe uma conversao NSZ em andamento. Aguarde concluir." } });
                    return;
                }
                _nszRunning = true;
                _nszGameId = gameId;
                _nszDoneCount = 0;
                _nszTotalCount = targets.Count;
                _nszProgress = 3.0;
                _nszCurrentFile = Path.GetFileName(targets[0]);
                _nszStatusText = string.Format("Iniciando conversao (1/{0})...", targets.Count);
                _nszError = "";
                _nszFinishedOk = false;
            }

            Thread worker = new Thread((ThreadStart)delegate
            {
                int convertedCount = 0;
                string lastErr = "";
                try
                {
                    for (int i = 0; i < targets.Count; i++)
                    {
                        string fName = Path.GetFileName(targets[i]);
                        int idx = i;
                        lock (_nszJobLock)
                        {
                            _nszCurrentFile = fName;
                            _nszDoneCount = idx;
                            _nszStatusText = string.Format("Convertendo {0}/{1}: {2}", idx + 1, targets.Count, fName);
                        }

                        string outPath, err;
                        bool ok = NszConverter.ConvertFile(targets[i], true, delegate(double filePct)
                        {
                            double overall = ((idx + (filePct / 100.0)) * 100.0) / Math.Max(1, targets.Count);
                            lock (_nszJobLock)
                            {
                                _nszProgress = Math.Max(3.0, Math.Min(99.0, overall));
                                _nszStatusText = string.Format("Convertendo {0}/{1}: {2} ({3:0}%)", idx + 1, targets.Count, fName, filePct);
                            }
                        }, out outPath, out err);

                        if (ok)
                        {
                            convertedCount++;
                        }
                        else
                        {
                            lastErr = err;
                        }
                    }

                    lock (_scanLock)
                    {
                        _library = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                        _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
                    }
                    Interlocked.Increment(ref _libraryVersion);

                    lock (_nszJobLock)
                    {
                        _nszRunning = false;
                        _nszDoneCount = convertedCount;
                        if (convertedCount > 0)
                        {
                            _nszProgress = 100.0;
                            _nszFinishedOk = true;
                            _nszStatusText = string.Format("Concluido! {0} arquivo(s) convertido(s) para NSP/XCI.", convertedCount);
                            _nszError = "";
                        }
                        else
                        {
                            _nszProgress = 0;
                            _nszFinishedOk = false;
                            _nszError = string.IsNullOrEmpty(lastErr) ? "Nenhum arquivo NSZ/XCZ convertido." : lastErr;
                            _nszStatusText = "Falha na conversao.";
                        }
                    }
                }
                catch (Exception ex)
                {
                    lock (_nszJobLock)
                    {
                        _nszRunning = false;
                        _nszFinishedOk = false;
                        _nszError = ex.Message;
                        _nszStatusText = "Erro na conversao.";
                    }
                }
            });
            worker.IsBackground = true;
            worker.Start();

            WriteJson(stream, 200, new Dictionary<string, object>
            {
                { "cancelled", false },
                { "started", true },
                { "nszJob", GetNszJobSnapshot() }
            });
        }

        private void RemoveDownloadedGameEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string id = GetBodyStr(body, "id", "").Trim();
            bool deleteFiles = false;
            object delObj;
            if (body.TryGetValue("deleteFiles", out delObj) && delObj is bool)
            {
                deleteFiles = (bool)delObj;
            }

            GameItem game = FindGame(id);
            if (game == null)
            {
                WriteJson(stream, 404, new Dictionary<string, object> { { "error", "Jogo nao encontrado." } });
                return;
            }

            string targetPath = !string.IsNullOrEmpty(game.DownloadedPath) ? game.DownloadedPath : game.TorrentPath;
            if (deleteFiles && (string.IsNullOrEmpty(targetPath) || string.Equals(Path.GetExtension(targetPath), ".torrent", StringComparison.OrdinalIgnoreCase)))
            {
                string resolved = FindPlayableRomFile(game);
                if (!string.IsNullOrEmpty(resolved) && !string.Equals(Path.GetExtension(resolved), ".torrent", StringComparison.OrdinalIgnoreCase))
                {
                    targetPath = resolved;
                }
            }
            if (_settings.ManualEmulatorGames != null)
            {
                _settings.ManualEmulatorGames.RemoveAll(delegate(ManualEmulatorGameConfig m)
                {
                    return string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase) ||
                           (!string.IsNullOrEmpty(targetPath) && string.Equals(m.FilePath, targetPath, StringComparison.OrdinalIgnoreCase));
                });
            }
            if (_settings.ScannedEmulatorGamePaths != null && !string.IsNullOrEmpty(targetPath))
            {
                _settings.ScannedEmulatorGamePaths.RemoveAll(delegate(string p)
                {
                    return string.Equals(p, targetPath, StringComparison.OrdinalIgnoreCase);
                });
            }

            if (deleteFiles && !string.IsNullOrEmpty(targetPath))
            {
                string dlBase = !string.IsNullOrEmpty(_settings.DownloadsFolder)
                    ? Path.GetFullPath(_settings.DownloadsFolder)
                    : Path.GetFullPath(SettingsStore.GetDownloadsDirectoryFallback());
                string fullTarget = Path.GetFullPath(targetPath);
                bool isTorrent = string.Equals(Path.GetExtension(fullTarget), ".torrent", StringComparison.OrdinalIgnoreCase);
                bool isProtectedRoot = string.Equals(fullTarget.TrimEnd('\\'), dlBase.TrimEnd('\\'), StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(_settings.TorrentsRootFolder) && string.Equals(fullTarget.TrimEnd('\\'), Path.GetFullPath(_settings.TorrentsRootFolder).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase));

                if (!isTorrent && !isProtectedRoot)
                {
                    try
                    {
                        _engine.RemoveDownloadByGameOrPath(game.Id, fullTarget);
                        if (File.Exists(fullTarget))
                        {
                            try { File.SetAttributes(fullTarget, FileAttributes.Normal); } catch { }
                            File.Delete(fullTarget);
                            if (File.Exists(fullTarget + ".aria2")) { try { File.Delete(fullTarget + ".aria2"); } catch { } }
                        }
                        else if (Directory.Exists(fullTarget))
                        {
                            foreach (string f in Directory.GetFiles(fullTarget, "*", SearchOption.AllDirectories))
                            {
                                try { File.SetAttributes(f, FileAttributes.Normal); } catch { }
                            }
                            Directory.Delete(fullTarget, true);
                            if (File.Exists(fullTarget.TrimEnd('\\') + ".aria2")) { try { File.Delete(fullTarget.TrimEnd('\\') + ".aria2"); } catch { } }
                        }
                    }
                    catch (Exception ex)
                    {
                        WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Não foi possível apagar o arquivo (feche o emulador/jogo se estiver aberto): " + ex.Message } });
                        return;
                    }
                }
            }
            else
            {
                if (_settings.HiddenDownloadedPaths == null) _settings.HiddenDownloadedPaths = new List<string>();
                if (!string.IsNullOrEmpty(targetPath) && !_settings.HiddenDownloadedPaths.Contains(targetPath))
                {
                    _settings.HiddenDownloadedPaths.Add(targetPath);
                }
                if (!string.IsNullOrEmpty(id) && !_settings.HiddenDownloadedPaths.Contains(id))
                {
                    _settings.HiddenDownloadedPaths.Add(id);
                }
            }

            SettingsStore.Save(_settings);
            lock (_scanLock)
            {
                _library = LibraryScanner.Scan(_settings.TorrentsRootFolder, _settings);
                _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
            }
            Interlocked.Increment(ref _libraryVersion);
            StartAutoCoverFetchInBackground();
            ServeState(stream);
        }

        private void AddManualEmulatorGameEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string filePath = GetBodyStr(body, "filePath", "").Trim();
            string category = GetBodyStr(body, "category", "").Trim();
            string title = GetBodyStr(body, "title", "").Trim();

            if (string.IsNullOrEmpty(filePath))
            {
                string filter = "Jogos de Emulador|*.iso;*.xex;*.cso;*.pbp;*.nsp;*.xci;*.nsz;*.xcz;*.rvz;*.wbfs;*.gcm;*.3ds;*.cia;*.cci;*.nds;*.z64;*.n64;*.v64;*.sfc;*.smc;*.nes;*.gba;*.gb;*.gbc;*.gen;*.md;*.smd;*.chd;*.cue;EBOOT.BIN|Todos os arquivos|*.*";
                filePath = FolderPickerHelper.PickSupportFile(_uiHost, "Selecionar arquivo do jogo (ISO, XEX, ROM, CSO, EBOOT.BIN)", filter);
                if (string.IsNullOrEmpty(filePath))
                {
                    WriteJson(stream, 200, new Dictionary<string, object> { { "cancelled", true } });
                    return;
                }
            }

            if (string.IsNullOrEmpty(category))
            {
                category = LibraryScanner.InferCategoryFromPath(filePath, "");
            }
            if (string.IsNullOrEmpty(title))
            {
                title = NameCleaner.CleanTitle(Path.GetFileNameWithoutExtension(filePath));
            }

            if (_settings.ManualEmulatorGames == null) _settings.ManualEmulatorGames = new List<ManualEmulatorGameConfig>();
            string id = LibraryScanner.MakeId("dl:" + filePath.ToLowerInvariant());
            _settings.ManualEmulatorGames.RemoveAll(delegate(ManualEmulatorGameConfig m) { return string.Equals(m.Id, id, StringComparison.OrdinalIgnoreCase); });
            if (_settings.HiddenDownloadedPaths != null)
            {
                _settings.HiddenDownloadedPaths.RemoveAll(delegate(string p)
                {
                    return string.Equals(p, filePath, StringComparison.OrdinalIgnoreCase) ||
                           string.Equals(p, id, StringComparison.OrdinalIgnoreCase);
                });
            }
            _settings.ManualEmulatorGames.Add(new ManualEmulatorGameConfig
            {
                Id = id,
                Title = title,
                Category = category,
                FilePath = filePath
            });
            SettingsStore.Save(_settings);

            lock (_scanLock)
            {
                _downloadedGames = LibraryScanner.ScanDownloadedAndManualGames(_settings);
            }
            Interlocked.Increment(ref _libraryVersion);
            StartAutoCoverFetchInBackground();
            ServeState(stream);
        }

        private GameItem FindGame(string id)
        {
            if (string.IsNullOrEmpty(id)) return null;
            lock (_scanLock)
            {
                for (int i = 0; i < _library.Games.Count; i++)
                {
                    if (_library.Games[i].Id == id) return _library.Games[i];
                }
                if (_downloadedGames != null)
                {
                    for (int i = 0; i < _downloadedGames.Count; i++)
                    {
                        if (_downloadedGames[i].Id == id) return _downloadedGames[i];
                    }
                }
            }
            return null;
        }

        private void ServeEmbedded(NetworkStream stream, string resourceName, string contentType)
        {
            Assembly asm = Assembly.GetExecutingAssembly();
            using (Stream s = asm.GetManifestResourceStream(resourceName))
            {
                if (s == null)
                {
                    WriteBytes(stream, 404, "text/plain", new byte[0]);
                    return;
                }
                byte[] bytes = new byte[s.Length];
                int offset = 0;
                while (offset < bytes.Length)
                {
                    int read = s.Read(bytes, offset, bytes.Length - offset);
                    if (read <= 0) break;
                    offset += read;
                }
                WriteBytes(stream, 200, contentType, bytes);
            }
        }

        private static Dictionary<string, object> ReadJsonBody(SimpleHttpRequest req)
        {
            if (string.IsNullOrEmpty(req.BodyText)) return new Dictionary<string, object>();
            return Json.Deserialize<Dictionary<string, object>>(req.BodyText) ?? new Dictionary<string, object>();
        }

        private static string GetBodyStr(Dictionary<string, object> body, string key, string fallback)
        {
            object val;
            if (body.TryGetValue(key, out val) && val != null) return val.ToString();
            return fallback;
        }

        private static void WriteJson(NetworkStream stream, int code, object obj)
        {
            string raw = Json.Serialize(obj);
            byte[] bytes = Encoding.UTF8.GetBytes(raw);
            WriteBytes(stream, code, "application/json; charset=utf-8", bytes);
        }

        private static void WriteBytes(NetworkStream stream, int code, string contentType, byte[] body)
        {
            string statusText = code == 200 ? "OK" : (code == 400 ? "Bad Request" : (code == 404 ? "Not Found" : "Internal Server Error"));
            bool isCacheableMedia = code == 200 && contentType != null && contentType.StartsWith("image/", StringComparison.OrdinalIgnoreCase);
            string cacheHeader = isCacheableMedia ? "public, max-age=86400" : "no-cache";
            string extraHeaders = "";
            if (contentType != null && contentType.StartsWith("text/html", StringComparison.OrdinalIgnoreCase))
            {
                extraHeaders = "Cross-Origin-Opener-Policy: same-origin\r\nCross-Origin-Embedder-Policy: credentialless\r\n";
            }
            string header = string.Format(
                "HTTP/1.1 {0} {1}\r\nContent-Type: {2}\r\nContent-Length: {3}\r\nCache-Control: {4}\r\n{5}Connection: close\r\n\r\n",
                code,
                statusText,
                contentType,
                body.Length,
                cacheHeader,
                extraHeaders
            );
            byte[] headerBytes = Encoding.ASCII.GetBytes(header);
            stream.Write(headerBytes, 0, headerBytes.Length);
            if (body.Length > 0)
            {
                stream.Write(body, 0, body.Length);
            }
            stream.Flush();
        }

        private void ServeTrophiesState(NetworkStream stream)
        {
            List<GameItem> lib = new List<GameItem>();
            List<InstalledGameItem> pc = new List<InstalledGameItem>();
            lock (_scanLock)
            {
                if (_library != null && _library.Games != null) lib.AddRange(_library.Games);
                if (_downloadedGames != null) lib.AddRange(_downloadedGames);
                if (_pcGames != null) pc.AddRange(_pcGames);
            }
            _trophies.SetKnownGames(lib, pc);
            WriteJson(stream, 200, _trophies.GetDashboardState(lib, pc));
        }

        private void TrophyRegisterEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string username = GetBodyStr(body, "username", "");
            string password = GetBodyStr(body, "password", "");
            string err;
            if (!_trophies.RegisterAccount(username, password, out err))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", err } });
                return;
            }
            ServeTrophiesState(stream);
        }

        private void TrophyLoginEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string username = GetBodyStr(body, "username", "");
            string password = GetBodyStr(body, "password", "");
            string err;
            if (!_trophies.LoginAccount(username, password, out err))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", err } });
                return;
            }
            ServeTrophiesState(stream);
        }

        private void TrophyCompleteEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameKey = GetBodyStr(body, "gameKey", "");
            string title = GetBodyStr(body, "title", "");
            string platform = GetBodyStr(body, "platform", "");
            string coverUrl = GetBodyStr(body, "coverUrl", "");
            bool completed = true;
            if (body.ContainsKey("completed") && body["completed"] is bool) completed = (bool)body["completed"];
            _trophies.ToggleGameCompleted(gameKey, title, platform, coverUrl, completed);
            ServeTrophiesState(stream);
        }

        private void TrophyUnlockEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameKey = GetBodyStr(body, "gameKey", "");
            string trophyId = GetBodyStr(body, "trophyId", "");
            string title = GetBodyStr(body, "title", "");
            string platform = GetBodyStr(body, "platform", "");
            string coverUrl = GetBodyStr(body, "coverUrl", "");
            _trophies.UnlockSpecificTrophy(gameKey, trophyId, title, platform, coverUrl);
            ServeTrophiesState(stream);
        }

        private void TrophyRaConfigEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string raUser = GetBodyStr(body, "raUsername", "");
            string raKey = GetBodyStr(body, "raApiKey", "");
            _trophies.SaveRetroAchievementsConfig(raUser, raKey);
            ServeTrophiesState(stream);
        }

        private void TrophyRaSyncEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameKey = GetBodyStr(body, "gameKey", "");
            string title = GetBodyStr(body, "title", "");
            string platform = GetBodyStr(body, "platform", "");
            string coverUrl = GetBodyStr(body, "coverUrl", "");
            string msg;
            bool ok = _trophies.SyncRetroAchievementsGame(gameKey, title, platform, coverUrl, out msg);
            Dictionary<string, object> state = null;
            List<GameItem> lib = new List<GameItem>();
            List<InstalledGameItem> pc = new List<InstalledGameItem>();
            lock (_scanLock)
            {
                if (_library != null && _library.Games != null) lib.AddRange(_library.Games);
                if (_downloadedGames != null) lib.AddRange(_downloadedGames);
                if (_pcGames != null) pc.AddRange(_pcGames);
            }
            state = _trophies.GetDashboardState(lib, pc);
            state["syncOk"] = ok;
            state["syncMessage"] = msg;
            WriteJson(stream, ok ? 200 : 400, state);
        }

        private void TrophySteamConfigEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string steamKey = GetBodyStr(body, "steamApiKey", "");
            string steamId = GetBodyStr(body, "steamId64", "");
            _trophies.SaveSteamConfig(steamKey, steamId);
            ServeTrophiesState(stream);
        }

        private void TrophySteamSyncEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            string gameKey = GetBodyStr(body, "gameKey", "");
            string title = GetBodyStr(body, "title", "");
            string platform = GetBodyStr(body, "platform", "");
            string coverUrl = GetBodyStr(body, "coverUrl", "");
            List<GameItem> lib = new List<GameItem>();
            List<InstalledGameItem> pc = new List<InstalledGameItem>();
            lock (_scanLock)
            {
                if (_library != null && _library.Games != null) lib.AddRange(_library.Games);
                if (_downloadedGames != null) lib.AddRange(_downloadedGames);
                if (_pcGames != null) pc.AddRange(_pcGames);
            }
            string msg;
            bool ok = _trophies.SyncSteamAchievementsGame(gameKey, title, platform, coverUrl, pc, out msg);
            Dictionary<string, object> state = _trophies.GetDashboardState(lib, pc);
            state["syncOk"] = ok;
            state["syncMessage"] = msg;
            WriteJson(stream, ok ? 200 : 400, state);
        }

        private void TrophyBackupExportEndpoint(NetworkStream stream)
        {
            string suggested;
            string json = _trophies.ExportActiveBackupJson(out suggested);
            if (string.IsNullOrEmpty(json))
            {
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", "Faça login em uma conta antes de exportar o backup." } });
                return;
            }
            string savedPath = "";
            Exception saveEx = null;
            _uiHost.Invoke((MethodInvoker)delegate
            {
                try
                {
                    using (SaveFileDialog sfd = new SaveFileDialog())
                    {
                        sfd.Title = "Salvar Backup de Troféus";
                        sfd.Filter = "Backup de Troféus (*.json)|*.json";
                        sfd.FileName = suggested;
                        if (sfd.ShowDialog(_uiHost) == DialogResult.OK)
                        {
                            File.WriteAllText(sfd.FileName, json, Encoding.UTF8);
                            savedPath = sfd.FileName;
                        }
                    }
                }
                catch (Exception ex) { saveEx = ex; }
            });
            if (saveEx != null)
            {
                WriteJson(stream, 500, new Dictionary<string, object> { { "error", saveEx.Message } });
                return;
            }
            WriteJson(stream, 200, new Dictionary<string, object> { { "ok", !string.IsNullOrEmpty(savedPath) }, { "path", savedPath } });
        }

        private void TrophyBackupImportEndpoint(NetworkStream stream)
        {
            string selectedPath = "";
            _uiHost.Invoke((MethodInvoker)delegate
            {
                using (OpenFileDialog ofd = new OpenFileDialog())
                {
                    ofd.Title = "Importar Backup de Troféus";
                    ofd.Filter = "Backup de Troféus (*.json)|*.json";
                    if (ofd.ShowDialog(_uiHost) == DialogResult.OK)
                    {
                        selectedPath = ofd.FileName;
                    }
                }
            });
            if (string.IsNullOrEmpty(selectedPath))
            {
                WriteJson(stream, 200, new Dictionary<string, object> { { "ok", false }, { "cancelled", true } });
                return;
            }
            string raw = File.ReadAllText(selectedPath, Encoding.UTF8);
            string err;
            if (!_trophies.ImportBackupJson(raw, out err))
            {
                _uiHost.Invoke((MethodInvoker)delegate
                {
                    MessageBox.Show(_uiHost, "Não foi possível importar o backup:\n\n" + err, "Erro ao Importar Backup", MessageBoxButtons.OK, MessageBoxIcon.Error);
                });
                WriteJson(stream, 400, new Dictionary<string, object> { { "error", err } });
                return;
            }
            _uiHost.Invoke((MethodInvoker)delegate
            {
                MessageBox.Show(_uiHost, "Backup de troféus importado com sucesso! Seus troféus e pontos foram atualizados.", "Backup Importado", MessageBoxButtons.OK, MessageBoxIcon.Information);
            });
            ServeTrophiesState(stream);
        }

        private void TrophyScanPcEndpoint(NetworkStream stream)
        {
            List<GameItem> lib = new List<GameItem>();
            List<InstalledGameItem> pc = new List<InstalledGameItem>();
            lock (_scanLock)
            {
                if (_library != null && _library.Games != null) lib.AddRange(_library.Games);
                if (_downloadedGames != null) lib.AddRange(_downloadedGames);
                if (_pcGames != null) pc.AddRange(_pcGames);
            }
            _trophies.SetKnownGames(lib, pc);
            string msg = _trophies.ScanExistingProgressOnPc(lib, pc);
            Dictionary<string, object> state = _trophies.GetDashboardState(lib, pc);
            state["scanMessage"] = msg;
            WriteJson(stream, 200, state);
        }

        private void TrophySyncAllEndpoint(SimpleHttpRequest req, NetworkStream stream)
        {
            Dictionary<string, object> body = ReadJsonBody(req);
            if (body.ContainsKey("raUsername") || body.ContainsKey("raApiKey"))
            {
                _trophies.SaveRetroAchievementsConfig(
                    GetBodyStr(body, "raUsername", ""),
                    GetBodyStr(body, "raApiKey", "")
                );
            }
            if (body.ContainsKey("steamApiKey") || body.ContainsKey("steamId64"))
            {
                _trophies.SaveSteamConfig(
                    GetBodyStr(body, "steamApiKey", ""),
                    GetBodyStr(body, "steamId64", "")
                );
            }

            List<GameItem> lib = new List<GameItem>();
            List<InstalledGameItem> pc = new List<InstalledGameItem>();
            lock (_scanLock)
            {
                if (_library != null && _library.Games != null) lib.AddRange(_library.Games);
                if (_downloadedGames != null) lib.AddRange(_downloadedGames);
                if (_pcGames != null) pc.AddRange(_pcGames);
            }
            _trophies.StartSyncAllGames(lib, pc);
            ServeTrophiesState(stream);
        }
    }
}
