using System;
using System.Collections.Generic;

namespace LiquidVault
{
    public class ManualPcGameConfig
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string ExePath { get; set; }
        public string Arguments { get; set; }
        public string WorkingDir { get; set; }
        public string Platform { get; set; }

        public ManualPcGameConfig()
        {
            Id = "";
            Name = "";
            ExePath = "";
            Arguments = "";
            WorkingDir = "";
            Platform = "Manual";
        }
    }

    public class ManualEmulatorGameConfig
    {
        public string Id { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string FilePath { get; set; }

        public ManualEmulatorGameConfig()
        {
            Id = "";
            Title = "";
            Category = "Geral";
            FilePath = "";
        }
    }

    public class AppSettings
    {
        public string TorrentsRootFolder { get; set; }
        public string DownloadsFolder { get; set; }
        public string SteamGridDbApiKey { get; set; }
        public string DownloadMode { get; set; } // "internal" or "qbittorrent"
        public string Theme { get; set; } // "dark" or "light"
        public string QBittorrentPath { get; set; }

        // PC Launcher settings
        public List<string> PcGameFolders { get; set; }
        public List<ManualPcGameConfig> PcManualGames { get; set; }
        public List<string> PcFavoriteIds { get; set; }
        public List<string> PcHiddenIds { get; set; }
        public Dictionary<string, string> PcCustomNames { get; set; }
        public Dictionary<string, long> PcLastPlayedTicks { get; set; }

        // Library favorites, per-console emulator paths & RetroArch core overrides
        public List<string> LibraryFavoriteIds { get; set; }
        public Dictionary<string, string> EmulatorPaths { get; set; }
        public Dictionary<string, string> RetroArchCoreOverrides { get; set; }
        public List<ManualEmulatorGameConfig> ManualEmulatorGames { get; set; }
        public List<string> ScannedEmulatorGamePaths { get; set; }
        public List<string> HiddenDownloadedPaths { get; set; }

        public AppSettings()
        {
            TorrentsRootFolder = "";
            DownloadsFolder = "";
            SteamGridDbApiKey = "";
            DownloadMode = "internal";
            Theme = "dark";
            QBittorrentPath = "";
            PcGameFolders = new List<string>();
            PcManualGames = new List<ManualPcGameConfig>();
            PcFavoriteIds = new List<string>();
            PcHiddenIds = new List<string>();
            PcCustomNames = new Dictionary<string, string>();
            PcLastPlayedTicks = new Dictionary<string, long>();
            LibraryFavoriteIds = new List<string>();
            EmulatorPaths = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            RetroArchCoreOverrides = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            ManualEmulatorGames = new List<ManualEmulatorGameConfig>();
            ScannedEmulatorGamePaths = new List<string>();
            HiddenDownloadedPaths = new List<string>();
        }
    }

    public class CategoryInfo
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public int Count { get; set; }
        public string FolderPath { get; set; }
    }

    public class TorrentFileEntry
    {
        public string Path { get; set; }
        public long SizeBytes { get; set; }
    }

    public class GameItem
    {
        public string Id { get; set; }
        public string InfoHash { get; set; }
        public string Title { get; set; }
        public string CleanQuery { get; set; }
        public string Category { get; set; }
        public string CategoryId { get; set; }
        public string TorrentPath { get; set; }
        public string TorrentFileName { get; set; }
        public string FileKind { get; set; }   // "torrent", "archive", "rom"
        public string FileFormat { get; set; } // "TORRENT", "ZIP", "RAR", "7Z", "ISO", "Z64", etc.
        public long TotalSizeBytes { get; set; }
        public string SizeFormatted { get; set; }
        public string CoverUrl { get; set; }
        public bool HasLocalCover { get; set; }
        public string CoverSource { get; set; } // "local", "steamgriddb", "none"
        public long LastModifiedUtc { get; set; }
        public long ReleaseDateTicks { get; set; }
        public int TotalFilesCount { get; set; }
        public bool IsDownloaded { get; set; }
        public bool IsFavorite { get; set; }
        public bool HasNszInFolder { get; set; }
        public int NszCount { get; set; }
        public string DownloadedPath { get; set; }
        public List<TorrentFileEntry> Files { get; set; }

        public GameItem()
        {
            FileKind = "torrent";
            FileFormat = "TORRENT";
            Files = new List<TorrentFileEntry>();
        }
    }

    public class InstalledGameItem
    {
        public string Id { get; set; }
        public string SafeId { get; set; }
        public string AppId { get; set; }
        public string Name { get; set; }
        public string OriginalName { get; set; }
        public string Platform { get; set; } // Steam, Epic, EA, Xbox, GOG, Ubisoft, Riot, Manual
        public string OsLabel { get; set; }  // Windows
        public string LaunchCommand { get; set; }
        public string LaunchArgs { get; set; }
        public string InstallDir { get; set; }
        public string ExePath { get; set; }
        public string CoverUrl { get; set; }
        public bool HasCover { get; set; }
        public bool IsFavorite { get; set; }
        public long LastPlayedTicks { get; set; }
        public bool IsManual { get; set; }

        public InstalledGameItem()
        {
            Id = "";
            SafeId = "";
            AppId = "";
            Name = "";
            OriginalName = "";
            Platform = "Manual";
            OsLabel = "Windows";
            LaunchCommand = "";
            LaunchArgs = "";
            InstallDir = "";
            ExePath = "";
            CoverUrl = "";
        }
    }

    public class CoverOverrideMap
    {
        public Dictionary<string, string> Covers { get; set; }

        public CoverOverrideMap()
        {
            Covers = new Dictionary<string, string>();
        }
    }

    public class SteamGridCandidate
    {
        public string Id { get; set; }
        public string GameName { get; set; }
        public string ThumbUrl { get; set; }
        public string FullUrl { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public class GameScreenshot
    {
        public string ThumbUrl { get; set; }
        public string FullUrl { get; set; }
    }

    public class GameMetadata
    {
        public string Key { get; set; }
        public string Title { get; set; }
        public string Summary { get; set; }
        public string Developer { get; set; }
        public string Publisher { get; set; }
        public string ReleaseDate { get; set; }
        public string SteamAppId { get; set; }
        public string SgdbGameId { get; set; }
        public string Source { get; set; }
        public string HeroUrl { get; set; }
        public string LogoUrl { get; set; }
        public string DiskSizeFormatted { get; set; }
        public long UpdatedUtcTicks { get; set; }
        public List<string> Genres { get; set; }
        public List<string> Features { get; set; }
        public List<GameScreenshot> Screenshots { get; set; }

        public GameMetadata()
        {
            Key = "";
            Title = "";
            Summary = "";
            Developer = "";
            Publisher = "";
            ReleaseDate = "";
            SteamAppId = "";
            SgdbGameId = "";
            Source = "";
            HeroUrl = "";
            LogoUrl = "";
            DiskSizeFormatted = "";
            Genres = new List<string>();
            Features = new List<string>();
            Screenshots = new List<GameScreenshot>();
        }
    }

    public class PeerInfo
    {
        public string Ip { get; set; }
        public int Port { get; set; }
        public bool IsSeeder { get; set; }
        public long DownloadSpeed { get; set; }
        public long UploadSpeed { get; set; }
    }

    public class DownloadItem
    {
        public string Id { get; set; }
        public string GameId { get; set; }
        public string Title { get; set; }
        public string Category { get; set; }
        public string TorrentPath { get; set; }
        public string SaveDir { get; set; }
        public string OutputPath { get; set; }
        public string Engine { get; set; } // "aria2", "qbittorrent", "filecopy"
        public string Status { get; set; } // "active", "waiting", "paused", "extracting", "complete", "error", "external"
        public long TotalBytes { get; set; }
        public long CompletedBytes { get; set; }
        public long DownloadSpeed { get; set; }
        public long UploadSpeed { get; set; }
        public int Connections { get; set; }
        public int Seeders { get; set; }
        public int Leechers { get; set; }
        public bool PostProcessed { get; set; }
        public bool PostProcessing { get; set; }
        public List<string> DownloadedFiles { get; set; }
        public long EtaSeconds { get; set; }
        public double Progress { get; set; }
        public string ErrorMessage { get; set; }
        public string CoverUrl { get; set; }
        public List<PeerInfo> Peers { get; set; }

        public DownloadItem()
        {
            EtaSeconds = -1;
            Peers = new List<PeerInfo>();
            DownloadedFiles = new List<string>();
        }
    }
}
