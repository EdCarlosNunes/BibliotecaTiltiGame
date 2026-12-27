using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Web.Script.Serialization;
using System.Xml;

namespace LiquidVault
{
    public class TrophyAccountInfo
    {
        public string Username;
        public string PasswordHash;
        public string Salt;
        public long CreatedAtUtc;
        public string RaUsername;
        public string RaApiKey;
        public string SteamApiKey;
        public string SteamId64;
    }

    public class TrophyAccountsStore
    {
        public string CurrentUsername;
        public List<TrophyAccountInfo> Accounts = new List<TrophyAccountInfo>();
    }

    public class TrophyDefinition
    {
        public string Id;
        public string Title;
        public string Description;
        public int Points;
        public string Rarity; // bronze, silver, gold, platinum
        public string IconType; // controller, clock, trophy, medal, star, crown, gamepad, flame, platinum, custom
        public string BadgeUrl;
        public string Source; // tilty, retroachievements, pc_local
        public long RequiredSeconds;
        public int RequiredLaunches;
    }

    public class GameTrophyProgress
    {
        public string GameKey;
        public string Title;
        public string Platform;
        public string CoverUrl;
        public long PlaytimeSeconds;
        public int Launches;
        public long LastPlayedTicks;
        public bool Completed;
        public Dictionary<string, long> UnlockedUtc = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        public List<TrophyDefinition> ExtraTrophies = new List<TrophyDefinition>();
    }

    public class TrophyUserProfile
    {
        public string Username;
        public Dictionary<string, GameTrophyProgress> Games = new Dictionary<string, GameTrophyProgress>(StringComparer.OrdinalIgnoreCase);
    }

    public class TrophyService
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 67108864 };
        private readonly object _lock = new object();
        private TrophyAccountsStore _store;
        private TrophyUserProfile _activeProfile;

        private Timer _sessionTimer;
        private string _activeGameKey;
        private int _activeProcessId;
        private long _lastTickUtc;
        private long _lastManualLaunchUtc;

        private Timer _watcherTimer;
        private Timer _procMonitorTimer;
        private readonly HashSet<string> _knownLocalUnlockKeys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        private List<GameItem> _cachedLibGames = new List<GameItem>();
        private List<InstalledGameItem> _cachedPcGames = new List<InstalledGameItem>();

        private volatile bool _syncAllRunning = false;
        private int _syncAllDone = 0;
        private int _syncAllTotal = 0;
        private string _syncAllText = "";

        private long _sessionStartUtc;

        public TrophyService()
        {
            LoadStore();
            SeedKnownLocalUnlocks();
            _sessionTimer = new Timer(OnSessionTick, null, 10000, 10000);
            _watcherTimer = new Timer(OnLocalEmuScanTick, null, 15000, 15000);
            _procMonitorTimer = new Timer(OnProcessMonitorTick, null, 5000, 5000);
        }

        private void SeedKnownLocalUnlocks()
        {
            try
            {
                string[] roots = GetAchievementRoots();
                for (int r = 0; r < roots.Length; r++)
                {
                    if (!Directory.Exists(roots[r])) continue;
                    string[] files = Directory.GetFiles(roots[r], "achievements.json", SearchOption.AllDirectories);
                    for (int f = 0; f < files.Length; f++) ProcessLocalAchievementsJson(files[f], false);
                    string[] iniFiles = Directory.GetFiles(roots[r], "achievements.ini", SearchOption.AllDirectories);
                    for (int f = 0; f < iniFiles.Length; f++) ProcessLocalAchievementsIni(iniFiles[f], false);
                }
            }
            catch { }
        }

        public void SetKnownGames(List<GameItem> libGames, List<InstalledGameItem> pcGames)
        {
            lock (_lock)
            {
                _cachedLibGames = libGames != null ? new List<GameItem>(libGames) : new List<GameItem>();
                _cachedPcGames = pcGames != null ? new List<InstalledGameItem>(pcGames) : new List<InstalledGameItem>();
            }
        }

        public static string GetTrophiesDirectory()
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string localDir = Path.Combine(exeDir, "TrophiesData");
            try
            {
                if (!Directory.Exists(localDir)) Directory.CreateDirectory(localDir);
                string probe = Path.Combine(localDir, ".write_test");
                File.WriteAllText(probe, "ok");
                File.Delete(probe);
                return localDir;
            }
            catch
            {
                string fallback = Path.Combine(SettingsStore.GetDataDirectory(), "TrophiesData");
                if (!Directory.Exists(fallback)) Directory.CreateDirectory(fallback);
                return fallback;
            }
        }

        private string GetAccountsPath()
        {
            return Path.Combine(GetTrophiesDirectory(), "accounts.json");
        }

        private string GetProfilePath(string username)
        {
            string safe = SanitizeFileName(username);
            return Path.Combine(GetTrophiesDirectory(), "profile_" + safe + ".json");
        }

        private static string SanitizeFileName(string name)
        {
            if (string.IsNullOrEmpty(name)) return "default";
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                if (char.IsLetterOrDigit(c) || c == '_' || c == '-') sb.Append(c);
                else sb.Append('_');
            }
            return sb.ToString();
        }

        private void LoadStore()
        {
            lock (_lock)
            {
                string path = GetAccountsPath();
                if (File.Exists(path))
                {
                    try
                    {
                        string raw = File.ReadAllText(path, Encoding.UTF8);
                        _store = Json.Deserialize<TrophyAccountsStore>(raw);
                    }
                    catch { }
                }
                if (_store == null) _store = new TrophyAccountsStore();
                if (_store.Accounts == null) _store.Accounts = new List<TrophyAccountInfo>();

                if (!string.IsNullOrEmpty(_store.CurrentUsername))
                {
                    _activeProfile = LoadProfile(_store.CurrentUsername);
                }
            }
        }

        private void SaveStore()
        {
            try
            {
                string raw = Json.Serialize(_store);
                File.WriteAllText(GetAccountsPath(), raw, Encoding.UTF8);
            }
            catch { }
        }

        private TrophyUserProfile LoadProfile(string username)
        {
            string path = GetProfilePath(username);
            TrophyUserProfile prof = null;
            if (File.Exists(path))
            {
                try
                {
                    string raw = File.ReadAllText(path, Encoding.UTF8);
                    prof = Json.Deserialize<TrophyUserProfile>(raw);
                }
                catch { }
            }
            if (prof == null) prof = new TrophyUserProfile { Username = username };
            if (prof.Games == null) prof.Games = new Dictionary<string, GameTrophyProgress>(StringComparer.OrdinalIgnoreCase);
            return prof;
        }

        private void SaveActiveProfile()
        {
            if (_activeProfile == null || string.IsNullOrEmpty(_activeProfile.Username)) return;
            try
            {
                string raw = Json.Serialize(_activeProfile);
                File.WriteAllText(GetProfilePath(_activeProfile.Username), raw, Encoding.UTF8);
            }
            catch { }
        }

        private static string HashPassword(string password, string salt)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] bytes = Encoding.UTF8.GetBytes((salt ?? "") + ":" + (password ?? ""));
                byte[] hash = sha.ComputeHash(bytes);
                return Convert.ToBase64String(hash);
            }
        }

        public bool RegisterAccount(string username, string password, out string error)
        {
            error = "";
            username = (username ?? "").Trim();
            password = password ?? "";
            if (username.Length < 2)
            {
                error = "O nome da conta deve ter pelo menos 2 caracteres.";
                return false;
            }

            lock (_lock)
            {
                for (int i = 0; i < _store.Accounts.Count; i++)
                {
                    if (string.Equals(_store.Accounts[i].Username, username, StringComparison.OrdinalIgnoreCase))
                    {
                        error = "Já existe uma conta com esse nome neste computador.";
                        return false;
                    }
                }

                string salt = Guid.NewGuid().ToString("N");
                TrophyAccountInfo acc = new TrophyAccountInfo
                {
                    Username = username,
                    Salt = salt,
                    PasswordHash = HashPassword(password, salt),
                    CreatedAtUtc = DateTime.UtcNow.Ticks,
                    RaUsername = "",
                    RaApiKey = ""
                };
                _store.Accounts.Add(acc);
                _store.CurrentUsername = acc.Username;
                SaveStore();

                _activeProfile = LoadProfile(acc.Username);
                SaveActiveProfile();
                return true;
            }
        }

        public bool LoginAccount(string username, string password, out string error)
        {
            error = "";
            username = (username ?? "").Trim();
            password = password ?? "";

            lock (_lock)
            {
                TrophyAccountInfo found = null;
                for (int i = 0; i < _store.Accounts.Count; i++)
                {
                    if (string.Equals(_store.Accounts[i].Username, username, StringComparison.OrdinalIgnoreCase))
                    {
                        found = _store.Accounts[i];
                        break;
                    }
                }
                if (found == null)
                {
                    error = "Conta não encontrada.";
                    return false;
                }

                string check = HashPassword(password, found.Salt);
                if (!string.Equals(check, found.PasswordHash, StringComparison.Ordinal))
                {
                    error = "Senha incorreta.";
                    return false;
                }

                _store.CurrentUsername = found.Username;
                SaveStore();
                _activeProfile = LoadProfile(found.Username);
                return true;
            }
        }

        public void Logout()
        {
            lock (_lock)
            {
                _store.CurrentUsername = "";
                _activeProfile = null;
                _activeGameKey = null;
                _activeProcessId = 0;
                SaveStore();
            }
        }

        public void SaveRetroAchievementsConfig(string raUser, string raApiKey)
        {
            lock (_lock)
            {
                TrophyAccountInfo acc = GetCurrentAccountInternal();
                if (acc == null) return;
                acc.RaUsername = (raUser ?? "").Trim();
                acc.RaApiKey = (raApiKey ?? "").Trim();
                SaveStore();
            }
        }

        public void SaveSteamConfig(string steamApiKey, string steamId64)
        {
            lock (_lock)
            {
                TrophyAccountInfo acc = GetCurrentAccountInternal();
                if (acc == null) return;
                acc.SteamApiKey = (steamApiKey ?? "").Trim();
                acc.SteamId64 = (steamId64 ?? "").Trim();
                SaveStore();
            }
        }

        private TrophyAccountInfo GetCurrentAccountInternal()
        {
            if (string.IsNullOrEmpty(_store.CurrentUsername)) return null;
            for (int i = 0; i < _store.Accounts.Count; i++)
            {
                if (string.Equals(_store.Accounts[i].Username, _store.CurrentUsername, StringComparison.OrdinalIgnoreCase))
                    return _store.Accounts[i];
            }
            return null;
        }

        public static List<TrophyDefinition> GetUniversalMilestones()
        {
            return new List<TrophyDefinition>
            {
                new TrophyDefinition { Id = "start_1", Title = "Primeira Partida", Description = "Iniciou o jogo pela primeira vez", Points = 10, Rarity = "bronze", IconType = "controller", Source = "tilty", RequiredLaunches = 1 },
                new TrophyDefinition { Id = "time_5m", Title = "Aquecendo os Motores", Description = "Jogou por 5 minutos", Points = 15, Rarity = "bronze", IconType = "clock", Source = "tilty", RequiredSeconds = 300 },
                new TrophyDefinition { Id = "launch_3", Title = "De Volta à Ação", Description = "Abriu o jogo 3 vezes", Points = 15, Rarity = "bronze", IconType = "gamepad", Source = "tilty", RequiredLaunches = 3 },
                new TrophyDefinition { Id = "time_15m", Title = "Primeiros Passos", Description = "Jogou por 15 minutos", Points = 20, Rarity = "bronze", IconType = "clock", Source = "tilty", RequiredSeconds = 900 },
                new TrophyDefinition { Id = "launch_5", Title = "Fiel ao Controle", Description = "Abriu o jogo 5 vezes", Points = 20, Rarity = "bronze", IconType = "gamepad", Source = "tilty", RequiredLaunches = 5 },
                new TrophyDefinition { Id = "time_30m", Title = "Entrando no Ritmo", Description = "Jogou por 30 minutos", Points = 25, Rarity = "bronze", IconType = "clock", Source = "tilty", RequiredSeconds = 1800 },
                new TrophyDefinition { Id = "time_1h", Title = "Uma Hora de Jornada", Description = "Jogou por 1 hora", Points = 30, Rarity = "silver", IconType = "trophy", Source = "tilty", RequiredSeconds = 3600 },
                new TrophyDefinition { Id = "launch_10", Title = "Rotina Gamer", Description = "Abriu o jogo 10 vezes", Points = 30, Rarity = "silver", IconType = "gamepad", Source = "tilty", RequiredLaunches = 10 },
                new TrophyDefinition { Id = "time_2h", Title = "Sessão Sólida", Description = "Jogou por 2 horas", Points = 40, Rarity = "silver", IconType = "medal", Source = "tilty", RequiredSeconds = 7200 },
                new TrophyDefinition { Id = "launch_15", Title = "Viciado", Description = "Abriu o jogo 15 vezes", Points = 40, Rarity = "silver", IconType = "flame", Source = "tilty", RequiredLaunches = 15 },
                new TrophyDefinition { Id = "time_5h", Title = "Dedicação Total", Description = "Jogou por 5 horas", Points = 50, Rarity = "silver", IconType = "medal", Source = "tilty", RequiredSeconds = 18000 },
                new TrophyDefinition { Id = "half_way", Title = "Metade do Caminho", Description = "Desbloqueou pelo menos 50% das conquistas deste jogo", Points = 50, Rarity = "silver", IconType = "star", Source = "tilty" },
                new TrophyDefinition { Id = "launch_30", Title = "Inseparável", Description = "Abriu o jogo 30 vezes", Points = 60, Rarity = "gold", IconType = "flame", Source = "tilty", RequiredLaunches = 30 },
                new TrophyDefinition { Id = "time_10h", Title = "Veterano", Description = "Jogou por 10 horas", Points = 75, Rarity = "gold", IconType = "star", Source = "tilty", RequiredSeconds = 36000 },
                new TrophyDefinition { Id = "almost_all", Title = "Quase Perfeito", Description = "Desbloqueou pelo menos 80% das conquistas deste jogo", Points = 80, Rarity = "gold", IconType = "crown", Source = "tilty" },
                new TrophyDefinition { Id = "time_20h", Title = "Explorador Incansável", Description = "Jogou por 20 horas", Points = 90, Rarity = "gold", IconType = "star", Source = "tilty", RequiredSeconds = 72000 },
                new TrophyDefinition { Id = "time_25h", Title = "Mestre do Jogo", Description = "Jogou por 25 horas", Points = 100, Rarity = "gold", IconType = "crown", Source = "tilty", RequiredSeconds = 90000 },
                new TrophyDefinition { Id = "time_50h", Title = "Lenda Viva", Description = "Jogou por 50 horas", Points = 150, Rarity = "gold", IconType = "crown", Source = "tilty", RequiredSeconds = 180000 },
                new TrophyDefinition { Id = "time_100h", Title = "Clube das 100 Horas", Description = "Jogou por 100 horas", Points = 200, Rarity = "gold", IconType = "platinum", Source = "tilty", RequiredSeconds = 360000 },
                new TrophyDefinition { Id = "completed", Title = "Zerado / Platina", Description = "Concluiu o jogo completamente", Points = 250, Rarity = "platinum", IconType = "platinum", Source = "tilty" }
            };
        }

        public void StartGameSession(string gameKey, string title, string platform, string coverUrl, int processId)
        {
            if (string.IsNullOrEmpty(gameKey)) return;
            lock (_lock)
            {
                if (_activeProfile == null) return;
                if (processId == 0) _lastManualLaunchUtc = DateTime.UtcNow.Ticks;

                // Reuse existing gameKey if the same game (by clean title + platform) is already tracked
                string cleanIn = NormalizeForMatch(CleanGameTitleForTrophy(title));
                string platIn = NormalizeForMatch(platform);
                if (!_activeProfile.Games.ContainsKey(gameKey) && !string.IsNullOrEmpty(cleanIn))
                {
                    foreach (KeyValuePair<string, GameTrophyProgress> kv in _activeProfile.Games)
                    {
                        string cleanEx = NormalizeForMatch(CleanGameTitleForTrophy(kv.Value.Title));
                        string platEx = NormalizeForMatch(kv.Value.Platform);
                        if (platEx == platIn && MatchScore(cleanIn, cleanEx) >= 80)
                        {
                            gameKey = kv.Key;
                            break;
                        }
                    }
                }

                GameTrophyProgress gp;
                if (!_activeProfile.Games.TryGetValue(gameKey, out gp))
                {
                    gp = new GameTrophyProgress
                    {
                        GameKey = gameKey,
                        Title = title ?? gameKey,
                        Platform = platform ?? "PC",
                        CoverUrl = coverUrl ?? ""
                    };
                    _activeProfile.Games[gameKey] = gp;
                }
                if (!string.IsNullOrEmpty(title) && string.IsNullOrEmpty(gp.Title)) gp.Title = title;
                if (!string.IsNullOrEmpty(platform)) gp.Platform = platform;
                if (!string.IsNullOrEmpty(coverUrl)) gp.CoverUrl = coverUrl;

                // Only count a new launch if we aren't already in an active session for this exact game
                if (!string.Equals(_activeGameKey, gameKey, StringComparison.OrdinalIgnoreCase))
                {
                    gp.Launches += 1;
                    _sessionStartUtc = DateTime.UtcNow.Ticks;
                }
                gp.LastPlayedTicks = DateTime.UtcNow.Ticks;

                _activeGameKey = gameKey;
                if (processId > 0) _activeProcessId = processId;
                _lastTickUtc = DateTime.UtcNow.Ticks;

                EvaluateMilestonesLocked(gp);
                SaveActiveProfile();
            }
        }

        private static string CleanGameTitleForTrophy(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = Regex.Replace(raw, @"\[[^\]]*\]", " ");
            s = Regex.Replace(s, @"\([^\)]*\)", " ");
            s = Regex.Replace(s, @"^(complex|prophet|reloaded|codex|rune|skidrow|plaza|fitgirl|dodi)-", "", RegexOptions.IgnoreCase);
            s = s.Replace("-", " ").Replace("_", " ");
            s = Regex.Replace(s, @"\s+", " ").Trim();
            return s;
        }

        private void OnSessionTick(object state)
        {
            lock (_lock)
            {
                if (_activeProfile == null || string.IsNullOrEmpty(_activeGameKey)) return;
                if (_activeProcessId > 0)
                {
                    try
                    {
                        Process p = Process.GetProcessById(_activeProcessId);
                        if (p == null || p.HasExited)
                        {
                            _activeGameKey = null;
                            _activeProcessId = 0;
                            return;
                        }
                    }
                    catch
                    {
                        _activeGameKey = null;
                        _activeProcessId = 0;
                        return;
                    }
                }

                long now = DateTime.UtcNow.Ticks;
                long elapsedSec = Math.Max(0, (now - _lastTickUtc) / TimeSpan.TicksPerSecond);
                if (elapsedSec > 60) elapsedSec = 10;
                _lastTickUtc = now;

                GameTrophyProgress gp;
                if (_activeProfile.Games.TryGetValue(_activeGameKey, out gp))
                {
                    gp.PlaytimeSeconds += elapsedSec;
                    gp.LastPlayedTicks = now;
                    EvaluateMilestonesLocked(gp);
                    SaveActiveProfile();
                }
            }
        }

        private void EvaluateMilestonesLocked(GameTrophyProgress gp)
        {
            List<TrophyDefinition> defs = GetUniversalMilestones();
            long now = DateTime.UtcNow.Ticks;
            for (int i = 0; i < defs.Count; i++)
            {
                TrophyDefinition d = defs[i];
                if (gp.UnlockedUtc.ContainsKey(d.Id)) continue;

                bool unlocked = false;
                if (d.RequiredLaunches > 0 && gp.Launches >= d.RequiredLaunches) unlocked = true;
                if (d.RequiredSeconds > 0 && gp.PlaytimeSeconds >= d.RequiredSeconds) unlocked = true;
                if (d.Id == "completed" && gp.Completed) unlocked = true;

                if (unlocked)
                {
                    gp.UnlockedUtc[d.Id] = now;
                    TrophyOverlayManager.ShowTrophy(d.Points, d.Title, gp.Title, d.Rarity);
                }
            }

            // Evaluate percentage-based milestones (half_way 50%, almost_all 80%)
            int totalCount = defs.Count + (gp.ExtraTrophies != null ? gp.ExtraTrophies.Count : 0);
            if (totalCount > 0)
            {
                int unlockedCount = gp.UnlockedUtc.Count;
                double pct = (unlockedCount * 100.0) / totalCount;
                if (pct >= 50.0 && !gp.UnlockedUtc.ContainsKey("half_way"))
                {
                    gp.UnlockedUtc["half_way"] = now;
                    TrophyOverlayManager.ShowTrophy(50, "Metade do Caminho", gp.Title, "silver");
                }
                if (pct >= 80.0 && !gp.UnlockedUtc.ContainsKey("almost_all"))
                {
                    gp.UnlockedUtc["almost_all"] = now;
                    TrophyOverlayManager.ShowTrophy(80, "Quase Perfeito", gp.Title, "gold");
                }
                // Auto-unlock Platinum only when all other achievements for the game are unlocked
                int nonPlatTotal = totalCount - 1;
                int nonPlatUnlocked = gp.UnlockedUtc.ContainsKey("completed") ? (gp.UnlockedUtc.Count - 1) : gp.UnlockedUtc.Count;
                if (nonPlatTotal > 0 && nonPlatUnlocked >= nonPlatTotal && !gp.UnlockedUtc.ContainsKey("completed"))
                {
                    gp.Completed = true;
                    gp.UnlockedUtc["completed"] = now;
                    TrophyOverlayManager.ShowTrophy(250, "Zerado / Platina", gp.Title, "platinum");
                }
            }
        }

        public bool ToggleGameCompleted(string gameKey, string title, string platform, string coverUrl, bool completed)
        {
            lock (_lock)
            {
                if (_activeProfile == null || string.IsNullOrEmpty(gameKey)) return false;
                GameTrophyProgress gp;
                if (!_activeProfile.Games.TryGetValue(gameKey, out gp))
                {
                    gp = new GameTrophyProgress
                    {
                        GameKey = gameKey,
                        Title = title ?? gameKey,
                        Platform = platform ?? "PC",
                        CoverUrl = coverUrl ?? ""
                    };
                    _activeProfile.Games[gameKey] = gp;
                }
                gp.Completed = completed;
                if (completed)
                {
                    EvaluateMilestonesLocked(gp);
                }
                else
                {
                    gp.UnlockedUtc.Remove("completed");
                }
                SaveActiveProfile();
                return true;
            }
        }

        public bool UnlockSpecificTrophy(string gameKey, string trophyId, string title, string platform, string coverUrl)
        {
            lock (_lock)
            {
                if (_activeProfile == null || string.IsNullOrEmpty(gameKey) || string.IsNullOrEmpty(trophyId)) return false;
                GameTrophyProgress gp;
                if (!_activeProfile.Games.TryGetValue(gameKey, out gp))
                {
                    gp = new GameTrophyProgress
                    {
                        GameKey = gameKey,
                        Title = title ?? gameKey,
                        Platform = platform ?? "PC",
                        CoverUrl = coverUrl ?? ""
                    };
                    _activeProfile.Games[gameKey] = gp;
                }

                if (!gp.UnlockedUtc.ContainsKey(trophyId))
                {
                    gp.UnlockedUtc[trophyId] = DateTime.UtcNow.Ticks;
                    TrophyDefinition found = null;
                    List<TrophyDefinition> all = new List<TrophyDefinition>(GetUniversalMilestones());
                    if (gp.ExtraTrophies != null) all.AddRange(gp.ExtraTrophies);
                    for (int i = 0; i < all.Count; i++)
                    {
                        if (string.Equals(all[i].Id, trophyId, StringComparison.OrdinalIgnoreCase))
                        {
                            found = all[i];
                            break;
                        }
                    }
                    if (trophyId == "completed") gp.Completed = true;
                    SaveActiveProfile();
                    TrophyOverlayManager.ShowTrophy(
                        found != null ? found.Points : 10,
                        found != null ? found.Title : trophyId,
                        gp.Title,
                        found != null ? found.Rarity : "bronze"
                    );
                }
                return true;
            }
        }

        public string ExportActiveBackupJson(out string suggestedFileName)
        {
            lock (_lock)
            {
                suggestedFileName = "TiltyTrofeus_Backup.json";
                if (_activeProfile == null) return "";
                suggestedFileName = "TiltyTrofeus_" + SanitizeFileName(_activeProfile.Username) + "_" + DateTime.Now.ToString("yyyyMMdd") + ".json";
                return Json.Serialize(_activeProfile);
            }
        }

        public bool ImportBackupJson(string rawJson, out string error)
        {
            error = "";
            if (string.IsNullOrEmpty(rawJson))
            {
                error = "Arquivo de backup vazio.";
                return false;
            }
            try
            {
                TrophyUserProfile imported = Json.Deserialize<TrophyUserProfile>(rawJson);
                if (imported == null || string.IsNullOrEmpty(imported.Username))
                {
                    error = "Formato de backup inválido.";
                    return false;
                }
                lock (_lock)
                {
                    if (_activeProfile == null)
                    {
                        error = "Faça login em uma conta local antes de importar um backup.";
                        return false;
                    }
                    if (imported.Games != null)
                    {
                        foreach (KeyValuePair<string, GameTrophyProgress> kv in imported.Games)
                        {
                            GameTrophyProgress existing;
                            if (!_activeProfile.Games.TryGetValue(kv.Key, out existing))
                            {
                                _activeProfile.Games[kv.Key] = kv.Value;
                            }
                            else
                            {
                                existing.PlaytimeSeconds = Math.Max(existing.PlaytimeSeconds, kv.Value.PlaytimeSeconds);
                                existing.Launches = Math.Max(existing.Launches, kv.Value.Launches);
                                if (kv.Value.Completed) existing.Completed = true;
                                if (kv.Value.UnlockedUtc != null)
                                {
                                    foreach (KeyValuePair<string, long> u in kv.Value.UnlockedUtc)
                                    {
                                        if (!existing.UnlockedUtc.ContainsKey(u.Key))
                                            existing.UnlockedUtc[u.Key] = u.Value;
                                    }
                                }
                            }
                        }
                    }
                    SaveActiveProfile();
                    return true;
                }
            }
            catch (Exception ex)
            {
                error = "Erro ao ler backup: " + ex.Message;
                return false;
            }
        }

        public bool SyncRetroAchievementsGame(string gameKey, string title, string platform, string coverUrl, out string message)
        {
            message = "";
            TrophyAccountInfo acc;
            lock (_lock)
            {
                acc = GetCurrentAccountInternal();
            }
            if (acc == null || string.IsNullOrEmpty(acc.RaUsername) || string.IsNullOrEmpty(acc.RaApiKey))
            {
                message = "Configure seu usuário e Web API Key do RetroAchievements em Contas & Backup.";
                return false;
            }

            int consoleId = MapPlatformToRaConsoleId(platform);
            if (consoleId <= 0)
            {
                message = "Console '" + platform + "' usa conquistas universais do Tilty (sem lista RetroAchievements).";
                return false;
            }

            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    string listUrl = string.Format(
                        "https://retroachievements.org/API/API_GetGameList.php?z={0}&y={1}&i={2}&f=1",
                        Uri.EscapeDataString(acc.RaUsername),
                        Uri.EscapeDataString(acc.RaApiKey),
                        consoleId
                    );
                    string listJson = wc.DownloadString(listUrl);
                    List<Dictionary<string, object>> games = Json.Deserialize<List<Dictionary<string, object>>>(listJson);
                    if (games == null || games.Count == 0)
                    {
                        message = "Nenhum jogo retornado pelo RetroAchievements para este console.";
                        return false;
                    }

                    string cleanTarget = NormalizeForMatch(title);
                    int bestId = 0;
                    int bestScore = 0;
                    for (int i = 0; i < games.Count; i++)
                    {
                        object tObj;
                        if (!games[i].TryGetValue("Title", out tObj) || tObj == null) continue;
                        string candidate = NormalizeForMatch(tObj.ToString());
                        int score = MatchScore(cleanTarget, candidate);
                        if (score > bestScore)
                        {
                            bestScore = score;
                            object idObj;
                            if (games[i].TryGetValue("ID", out idObj))
                            {
                                int.TryParse(idObj.ToString(), out bestId);
                            }
                        }
                    }

                    if (bestId <= 0 || bestScore < 40)
                    {
                        message = "Jogo não encontrado no catálogo do RetroAchievements. Usando conquistas universais.";
                        return false;
                    }

                    string progUrl = string.Format(
                        "https://retroachievements.org/API/API_GetGameInfoAndUserProgress.php?z={0}&y={1}&u={0}&g={2}",
                        Uri.EscapeDataString(acc.RaUsername),
                        Uri.EscapeDataString(acc.RaApiKey),
                        bestId
                    );
                    string progJson = wc.DownloadString(progUrl);
                    Dictionary<string, object> progData = Json.Deserialize<Dictionary<string, object>>(progJson);
                    if (progData == null || !progData.ContainsKey("Achievements"))
                    {
                        message = "Sem conquistas registradas no RetroAchievements para este título.";
                        return false;
                    }

                    Dictionary<string, object> achDict = progData["Achievements"] as Dictionary<string, object>;
                    if (achDict == null)
                    {
                        message = "Este jogo não possui conquistas no RetroAchievements.";
                        return false;
                    }

                    List<TrophyDefinition> extra = new List<TrophyDefinition>();
                    List<string> unlockedRaIds = new List<string>();
                    foreach (KeyValuePair<string, object> kv in achDict)
                    {
                        Dictionary<string, object> item = kv.Value as Dictionary<string, object>;
                        if (item == null) continue;
                        string aId = "ra_" + kv.Key;
                        string aTitle = item.ContainsKey("Title") ? Convert.ToString(item["Title"]) : "Troféu";
                        string aDesc = item.ContainsKey("Description") ? Convert.ToString(item["Description"]) : "";
                        int pts = 10;
                        if (item.ContainsKey("Points")) int.TryParse(Convert.ToString(item["Points"]), out pts);
                        string badge = item.ContainsKey("BadgeName") ? Convert.ToString(item["BadgeName"]) : "";
                        string badgeUrl = !string.IsNullOrEmpty(badge) ? ("https://media.retroachievements.org/Badge/" + badge + ".png") : "";

                        string rarity = pts >= 50 ? "gold" : (pts >= 25 ? "silver" : "bronze");
                        extra.Add(new TrophyDefinition
                        {
                            Id = aId,
                            Title = aTitle,
                            Description = aDesc,
                            Points = Math.Max(1, pts),
                            Rarity = rarity,
                            IconType = "custom",
                            BadgeUrl = badgeUrl,
                            Source = "retroachievements"
                        });

                        if (item.ContainsKey("DateEarned") && item["DateEarned"] != null && !string.IsNullOrEmpty(Convert.ToString(item["DateEarned"])))
                        {
                            unlockedRaIds.Add(aId);
                        }
                    }

                    lock (_lock)
                    {
                        if (_activeProfile != null)
                        {
                            GameTrophyProgress gp;
                            if (!_activeProfile.Games.TryGetValue(gameKey, out gp))
                            {
                                gp = new GameTrophyProgress { GameKey = gameKey, Title = title, Platform = platform, CoverUrl = coverUrl ?? "" };
                                _activeProfile.Games[gameKey] = gp;
                            }
                            gp.ExtraTrophies = extra;
                            long now = DateTime.UtcNow.Ticks;
                            for (int i = 0; i < unlockedRaIds.Count; i++)
                            {
                                if (!gp.UnlockedUtc.ContainsKey(unlockedRaIds[i]))
                                    gp.UnlockedUtc[unlockedRaIds[i]] = now;
                            }
                            SaveActiveProfile();
                        }
                    }

                    message = string.Format("Sincronizado com RetroAchievements: {0} conquistas carregadas!", extra.Count);
                    return true;
                }
            }
            catch (Exception ex)
            {
                message = "Erro ao consultar RetroAchievements: " + ex.Message;
                return false;
            }
        }

        public bool SyncSteamAchievementsGame(string gameKey, string title, string platform, string coverUrl, List<InstalledGameItem> pcGames, out string message)
        {
            message = "";
            TrophyAccountInfo acc;
            lock (_lock)
            {
                acc = GetCurrentAccountInternal();
            }
            if (acc == null || string.IsNullOrEmpty(acc.SteamApiKey))
            {
                message = "Configure sua Steam Web API Key em Contas & Backup primeiro.";
                return false;
            }

            string appId = "";
            if (pcGames != null)
            {
                for (int i = 0; i < pcGames.Count; i++)
                {
                    if (("pc_" + pcGames[i].Id) == gameKey && !string.IsNullOrEmpty(pcGames[i].AppId))
                    {
                        appId = pcGames[i].AppId.Trim();
                        break;
                    }
                }
            }

            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                using (WebClient wc = new WebClient())
                {
                    wc.Encoding = Encoding.UTF8;
                    wc.Headers[HttpRequestHeader.UserAgent] = "Biblioteca Tilt Games/2.0";
                    if (string.IsNullOrEmpty(appId))
                    {
                        string searchUrl = "https://store.steampowered.com/api/storesearch/?term=" + Uri.EscapeDataString(title ?? "") + "&l=portuguese&cc=br";
                        string searchJson = wc.DownloadString(searchUrl);
                        Dictionary<string, object> sData = Json.Deserialize<Dictionary<string, object>>(searchJson);
                        if (sData != null && sData.ContainsKey("items"))
                        {
                            System.Collections.ArrayList items = sData["items"] as System.Collections.ArrayList;
                            if (items != null && items.Count > 0)
                            {
                                Dictionary<string, object> first = items[0] as Dictionary<string, object>;
                                if (first != null && first.ContainsKey("id"))
                                    appId = Convert.ToString(first["id"]);
                            }
                        }
                    }

                    if (string.IsNullOrEmpty(appId))
                    {
                        message = "Jogo não encontrado na Steam. Usando as 20 conquistas universais do Tilty.";
                        return false;
                    }

                    List<TrophyDefinition> extra = new List<TrophyDefinition>();
                    HashSet<string> unlockedApiNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                    bool usedSchema = false;

                    try
                    {
                        string schemaUrl = string.Format(
                            "https://api.steampowered.com/ISteamUserStats/GetSchemaForGame/v2/?key={0}&appid={1}&l=brazilian",
                            Uri.EscapeDataString(acc.SteamApiKey),
                            Uri.EscapeDataString(appId)
                        );
                        string schemaJson = wc.DownloadString(schemaUrl);
                        Dictionary<string, object> schema = Json.Deserialize<Dictionary<string, object>>(schemaJson);
                        System.Collections.ArrayList achList = null;
                        if (schema != null && schema.ContainsKey("game"))
                        {
                            Dictionary<string, object> gameObj = schema["game"] as Dictionary<string, object>;
                            if (gameObj != null && gameObj.ContainsKey("availableGameStats"))
                            {
                                Dictionary<string, object> statsObj = gameObj["availableGameStats"] as Dictionary<string, object>;
                                if (statsObj != null && statsObj.ContainsKey("achievements"))
                                    achList = statsObj["achievements"] as System.Collections.ArrayList;
                            }
                        }
                        if (achList != null && achList.Count > 0)
                        {
                            usedSchema = true;
                            for (int i = 0; i < achList.Count; i++)
                            {
                                Dictionary<string, object> item = achList[i] as Dictionary<string, object>;
                                if (item == null) continue;
                                string apiName = item.ContainsKey("name") ? Convert.ToString(item["name"]) : ("ach_" + i);
                                string disp = item.ContainsKey("displayName") ? Convert.ToString(item["displayName"]) : apiName;
                                string desc = item.ContainsKey("description") ? Convert.ToString(item["description"]) : "Conquista oficial Steam";
                                string icon = item.ContainsKey("icon") ? Convert.ToString(item["icon"]) : "";
                                extra.Add(new TrophyDefinition
                                {
                                    Id = "steam_" + apiName,
                                    Title = disp,
                                    Description = desc,
                                    Points = 25,
                                    Rarity = "silver",
                                    IconType = "trophy",
                                    BadgeUrl = icon,
                                    Source = "steam"
                                });
                            }
                        }
                    }
                    catch { }

                    // Fallback to public Steam Community XML if GetSchemaForGame returned 403
                    if (!usedSchema)
                    {
                        try
                        {
                            string xmlUrl = !string.IsNullOrEmpty(acc.SteamId64)
                                ? string.Format("https://steamcommunity.com/profiles/{0}/stats/appid/{1}/achievements/?xml=1", Uri.EscapeDataString(acc.SteamId64), Uri.EscapeDataString(appId))
                                : string.Format("https://steamcommunity.com/stats/{0}/achievements/?xml=1", Uri.EscapeDataString(appId));
                            string xmlRaw = wc.DownloadString(xmlUrl);
                            if (!string.IsNullOrEmpty(xmlRaw) && xmlRaw.Contains("<achievement"))
                            {
                                XmlDocument doc = new XmlDocument();
                                doc.LoadXml(xmlRaw);
                                XmlNodeList nodes = doc.SelectNodes("//achievement");
                                if (nodes != null)
                                {
                                    for (int i = 0; i < nodes.Count; i++)
                                    {
                                        XmlNode n = nodes[i];
                                        XmlNode nApi = n.SelectSingleNode("apiname");
                                        XmlNode nName = n.SelectSingleNode("name");
                                        XmlNode nDesc = n.SelectSingleNode("description");
                                        XmlNode nIcon = n.SelectSingleNode("iconClosed");
                                        string apiName = nApi != null ? nApi.InnerText.Trim() : ("ach_" + i);
                                        string disp = nName != null ? nName.InnerText.Trim() : apiName;
                                        string desc = nDesc != null ? nDesc.InnerText.Trim() : "Conquista oficial Steam";
                                        string icon = nIcon != null ? nIcon.InnerText.Trim() : "";
                                        bool closed = n.Attributes["closed"] != null && n.Attributes["closed"].Value == "1";
                                        if (closed) unlockedApiNames.Add(apiName);
                                        extra.Add(new TrophyDefinition
                                        {
                                            Id = "steam_" + apiName,
                                            Title = disp,
                                            Description = desc,
                                            Points = 25,
                                            Rarity = "silver",
                                            IconType = "trophy",
                                            BadgeUrl = icon,
                                            Source = "steam"
                                        });
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    if (extra.Count == 0)
                    {
                        message = "A Steam bloqueou a consulta (403) ou este jogo não tem conquistas públicas. Verifique se sua Steam Web API Key é válida.";
                        return false;
                    }

                    if (usedSchema && !string.IsNullOrEmpty(acc.SteamId64))
                    {
                        try
                        {
                            string pUrl = string.Format(
                                "https://api.steampowered.com/ISteamUserStats/GetPlayerAchievements/v1/?appid={0}&key={1}&steamid={2}&l=brazilian",
                                Uri.EscapeDataString(appId),
                                Uri.EscapeDataString(acc.SteamApiKey),
                                Uri.EscapeDataString(acc.SteamId64)
                            );
                            string pJson = wc.DownloadString(pUrl);
                            Dictionary<string, object> pData = Json.Deserialize<Dictionary<string, object>>(pJson);
                            if (pData != null && pData.ContainsKey("playerstats"))
                            {
                                Dictionary<string, object> ps = pData["playerstats"] as Dictionary<string, object>;
                                if (ps != null && ps.ContainsKey("achievements"))
                                {
                                    System.Collections.ArrayList pAchs = ps["achievements"] as System.Collections.ArrayList;
                                    if (pAchs != null)
                                    {
                                        for (int i = 0; i < pAchs.Count; i++)
                                        {
                                            Dictionary<string, object> pa = pAchs[i] as Dictionary<string, object>;
                                            if (pa != null && pa.ContainsKey("achieved") && Convert.ToInt32(pa["achieved"]) == 1 && pa.ContainsKey("apiname"))
                                                unlockedApiNames.Add(Convert.ToString(pa["apiname"]));
                                        }
                                    }
                                }
                            }
                        }
                        catch { }
                    }

                    lock (_lock)
                    {
                        if (_activeProfile != null)
                        {
                            GameTrophyProgress gp;
                            if (!_activeProfile.Games.TryGetValue(gameKey, out gp))
                            {
                                gp = new GameTrophyProgress { GameKey = gameKey, Title = title, Platform = platform, CoverUrl = coverUrl ?? "" };
                                _activeProfile.Games[gameKey] = gp;
                            }
                            gp.ExtraTrophies = extra;
                            long now = DateTime.UtcNow.Ticks;
                            foreach (string apiN in unlockedApiNames)
                            {
                                string sId = "steam_" + apiN;
                                if (!gp.UnlockedUtc.ContainsKey(sId)) gp.UnlockedUtc[sId] = now;
                            }
                            SaveActiveProfile();
                        }
                    }

                    message = string.Format("Sincronizado com Steam: {0} conquistas oficiais carregadas!", extra.Count);
                    return true;
                }
            }
            catch (Exception ex)
            {
                message = "Erro ao consultar Steam Web API: " + ex.Message;
                return false;
            }
        }

        public void StartSyncAllGames(List<GameItem> libGames, List<InstalledGameItem> pcGames)
        {
            if (_syncAllRunning) return;
            _syncAllRunning = true;
            _syncAllDone = 0;
            _syncAllText = "Preparando sincronização...";

            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    TrophyAccountInfo acc;
                    lock (_lock) { acc = GetCurrentAccountInternal(); }
                    if (acc == null)
                    {
                        _syncAllText = "Faça login em uma conta local primeiro.";
                        _syncAllRunning = false;
                        return;
                    }

                    bool hasRa = !string.IsNullOrEmpty(acc.RaUsername) && !string.IsNullOrEmpty(acc.RaApiKey);
                    bool hasSteam = !string.IsNullOrEmpty(acc.SteamApiKey) || !string.IsNullOrEmpty(acc.SteamId64);

                    Dictionary<string, object> dash = GetDashboardState(libGames, pcGames);
                    List<Dictionary<string, object>> games = dash["games"] as List<Dictionary<string, object>>;
                    if (games == null) games = new List<Dictionary<string, object>>();

                    _syncAllTotal = games.Count;
                    int syncedOk = 0;
                    for (int i = 0; i < games.Count; i++)
                    {
                        string gKey = Convert.ToString(games[i]["gameKey"]);
                        string gTitle = Convert.ToString(games[i]["title"]);
                        string gPlat = Convert.ToString(games[i]["platform"]);
                        string gCov = Convert.ToString(games[i]["coverUrl"]);
                        _syncAllDone = i + 1;
                        _syncAllText = string.Format("Sincronizando {0}/{1}: {2}", _syncAllDone, _syncAllTotal, gTitle);

                        string msg;
                        if (gKey.StartsWith("pc_") && hasSteam)
                        {
                            if (SyncSteamAchievementsGame(gKey, gTitle, gPlat, gCov, pcGames, out msg)) syncedOk++;
                        }
                        else if (!gKey.StartsWith("pc_") && hasRa && MapPlatformToRaConsoleId(gPlat) > 0)
                        {
                            if (SyncRetroAchievementsGame(gKey, gTitle, gPlat, gCov, out msg)) syncedOk++;
                        }
                    }

                    _syncAllText = string.Format("Sincronização concluída! {0} jogo(s) atualizado(s).", syncedOk);
                }
                catch (Exception ex)
                {
                    _syncAllText = "Erro na sincronização: " + ex.Message;
                }
                finally
                {
                    _syncAllRunning = false;
                }
            });
        }

        private static int MapPlatformToRaConsoleId(string platform)
        {
            string p = (platform ?? "").ToLowerInvariant();
            if (p.Contains("snes") || p.Contains("super nintendo")) return 3;
            if (p.Contains("n64") || p.Contains("nintendo 64")) return 2;
            if (p.Contains("gba") || p.Contains("game boy advance")) return 5;
            if (p.Contains("gbc") || p.Contains("game boy color")) return 6;
            if (p.Contains("gb") || p.Contains("game boy")) return 4;
            if (p.Contains("nds") || p.Contains("nintendo ds")) return 18;
            if (p.Contains("nes") || p.Contains("nintendinho")) return 7;
            if (p.Contains("mega") || p.Contains("genesis")) return 1;
            if (p.Contains("ps1") || p.Contains("playstation 1") || p.Contains("psx")) return 12;
            if (p.Contains("ps2") || p.Contains("playstation 2")) return 21;
            if (p.Contains("psp")) return 41;
            if (p.Contains("gamecube")) return 16;
            if (p.Contains("dreamcast")) return 40;
            return 0;
        }

        private static string NormalizeForMatch(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder sb = new StringBuilder();
            string lower = s.ToLowerInvariant();
            for (int i = 0; i < lower.Length; i++)
            {
                char c = lower[i];
                if (char.IsLetterOrDigit(c) || c == ' ') sb.Append(c);
            }
            return sb.ToString().Trim();
        }

        private static int MatchScore(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0;
            if (a == b) return 100;
            if (b.Contains(a) || a.Contains(b)) return 75;
            string[] wordsA = a.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            int hits = 0;
            for (int i = 0; i < wordsA.Length; i++)
            {
                if (wordsA[i].Length >= 3 && b.Contains(wordsA[i])) hits++;
            }
            return wordsA.Length > 0 ? (hits * 60) / wordsA.Length : 0;
        }

        private void OnLocalEmuScanTick(object state)
        {
            // Scan Goldberg / GSE / CODEX / RUNE local Steam-emulator achievement JSON/INI files for real-time unlocks
            try
            {
                string[] roots = GetAchievementRoots();
                for (int r = 0; r < roots.Length; r++)
                {
                    if (!Directory.Exists(roots[r])) continue;
                    string[] files = Directory.GetFiles(roots[r], "achievements.json", SearchOption.AllDirectories);
                    for (int f = 0; f < files.Length; f++)
                    {
                        ProcessLocalAchievementsJson(files[f], true);
                    }
                    string[] iniFiles = Directory.GetFiles(roots[r], "achievements.ini", SearchOption.AllDirectories);
                    for (int f = 0; f < iniFiles.Length; f++)
                    {
                        ProcessLocalAchievementsIni(iniFiles[f], true);
                    }
                }
            }
            catch { }
        }

        private static string[] GetAchievementRoots()
        {
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            string pubDocs = Environment.GetFolderPath(Environment.SpecialFolder.CommonDocuments);
            string progData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            return new string[]
            {
                Path.Combine(appData, "Goldberg SteamEmu Saves"),
                Path.Combine(appData, "GSE Saves"),
                Path.Combine(appData, "SmartSteamEmu"),
                Path.Combine(appData, "Steam", "CODEX"),
                Path.Combine(pubDocs, "Steam", "CODEX"),
                Path.Combine(pubDocs, "Steam", "RUNE"),
                Path.Combine(progData, "Steam"),
                Path.Combine(localApp, "SKIDROW")
            };
        }

        private void OnProcessMonitorTick(object state)
        {
            try
            {
                List<GameItem> libSnap;
                List<InstalledGameItem> pcSnap;
                bool hasProfile;
                string currentActiveKey;
                int currentPid;
                lock (_lock)
                {
                    hasProfile = _activeProfile != null;
                    if (!hasProfile) return;
                    libSnap = _cachedLibGames;
                    pcSnap = _cachedPcGames;
                    currentActiveKey = _activeGameKey;
                    currentPid = _activeProcessId;
                }

                // If current tracked process is still alive, keep it
                if (currentPid > 0 && !string.IsNullOrEmpty(currentActiveKey))
                {
                    try
                    {
                        Process existing = Process.GetProcessById(currentPid);
                        if (existing != null && !existing.HasExited) return;
                    }
                    catch { }
                }

                Process[] procs = Process.GetProcesses();
                for (int i = 0; i < procs.Length; i++)
                {
                    Process p = procs[i];
                    string pname = "";
                    string wtitle = "";
                    try
                    {
                        pname = (p.ProcessName ?? "").ToLowerInvariant();
                        wtitle = (p.MainWindowTitle ?? "").Trim();
                    }
                    catch { continue; }

                    if (string.IsNullOrEmpty(pname) || IsSystemOrToolProcess(pname, wtitle)) continue;

                    // 1. Check Emulators (even if launched outside Biblioteca Tilt Games!)
                    string emuPlatform;
                    string emuGameTitle;
                    if (TryDetectRunningEmulatorGame(pname, wtitle, out emuPlatform, out emuGameTitle))
                    {
                        // If a manual launch from Biblioteca Tilt Games just happened within 45s, attach PID to that session instead of creating a duplicate!
                        long sinceManualSec = (DateTime.UtcNow.Ticks - _lastManualLaunchUtc) / TimeSpan.TicksPerSecond;
                        if (!string.IsNullOrEmpty(currentActiveKey) && sinceManualSec >= 0 && sinceManualSec <= 45)
                        {
                            lock (_lock) { _activeProcessId = p.Id; }
                            return;
                        }

                        string cleanEmu = CleanGameTitleForTrophy(emuGameTitle);
                        string matchedKey = "emu_" + SanitizeFileName(emuPlatform + "_" + cleanEmu);
                        string matchedCover = "";
                        for (int g = 0; g < libSnap.Count; g++)
                        {
                            if (MatchScore(NormalizeForMatch(CleanGameTitleForTrophy(libSnap[g].Title)), NormalizeForMatch(cleanEmu)) >= 70)
                            {
                                matchedKey = "lib_" + libSnap[g].Id;
                                emuGameTitle = libSnap[g].Title;
                                bool hasCov = libSnap[g].HasLocalCover || string.Equals(libSnap[g].CoverSource, "steamgriddb", StringComparison.OrdinalIgnoreCase);
                                matchedCover = hasCov ? ("/api/cover?id=" + Uri.EscapeDataString(libSnap[g].Id)) : "";
                                break;
                            }
                        }
                        if (!string.Equals(currentActiveKey, matchedKey, StringComparison.OrdinalIgnoreCase))
                        {
                            StartGameSession(matchedKey, emuGameTitle, emuPlatform, matchedCover, p.Id);
                        }
                        return;
                    }

                    // 2. Check PC Games (only visible windowed/fullscreen games, never background tools!)
                    bool hasVisibleWindow = false;
                    try { hasVisibleWindow = p.MainWindowHandle != IntPtr.Zero && !string.IsNullOrEmpty(wtitle); } catch { }
                    if (!hasVisibleWindow) continue;

                    for (int k = 0; k < pcSnap.Count; k++)
                    {
                        InstalledGameItem pg = pcSnap[k];
                        if (IsNonGameTitle(pg.Name)) continue;
                        string exeName = !string.IsNullOrEmpty(pg.ExePath) ? Path.GetFileNameWithoutExtension(pg.ExePath).ToLowerInvariant() : "";
                        bool matchExe = !string.IsNullOrEmpty(exeName) && exeName.Length >= 4 && !IsGenericExeName(exeName) && pname == exeName;
                        bool matchTitle = !string.IsNullOrEmpty(wtitle) && !string.IsNullOrEmpty(pg.Name) && pg.Name.Length >= 4 &&
                            MatchScore(NormalizeForMatch(pg.Name), NormalizeForMatch(wtitle)) >= 92;
                        if (matchExe || matchTitle)
                        {
                            string pcKey = "pc_" + pg.Id;
                            if (!string.Equals(currentActiveKey, pcKey, StringComparison.OrdinalIgnoreCase))
                            {
                                StartGameSession(
                                    pcKey,
                                    pg.Name,
                                    string.IsNullOrEmpty(pg.Platform) ? "PC" : pg.Platform,
                                    pg.HasCover ? pg.CoverUrl : "",
                                    p.Id
                                );
                            }
                            return;
                        }
                    }
                }
            }
            catch { }
        }

        private static bool IsGenericExeName(string exeName)
        {
            return exeName == "launcher" || exeName == "setup" || exeName == "install" || exeName == "game" ||
                   exeName == "start" || exeName == "app" || exeName == "client" || exeName == "main" ||
                   exeName == "bin" || exeName == "win64" || exeName == "shipping" || exeName == "updater";
        }

        private static bool IsNonGameTitle(string name)
        {
            string l = (name ?? "").ToLowerInvariant();
            return l.Contains("lossless scaling") || l.Contains("wallpaper engine") || l.Contains("borderless gaming") ||
                   l.Contains("3dmark") || l.Contains("pcmark") || l.Contains("fps monitor") || l.Contains("soundpad") ||
                   l.Contains("crosshair") || l.Contains("voicemod") || l.Contains("obs studio") || l.Contains("streamlabs") ||
                   l.Contains("blender") || l.Contains("aseprite") || l.Contains("redist") || l.Contains("benchmark") ||
                   l.Contains("dedicated server") || l.Contains("mod tools") || l.Contains("soundtrack");
        }

        private static bool IsSystemOrToolProcess(string pname, string wtitle)
        {
            if (pname == "bibliotecatiltgames" || pname == "chrome" || pname == "msedge" || pname == "firefox" ||
                pname == "opera" || pname == "brave" || pname == "explorer" || pname == "cmd" || pname == "powershell" ||
                pname == "conhost" || pname == "svchost" || pname == "taskmgr" || pname == "steam" ||
                pname == "steamwebhelper" || pname == "epicgameslauncher" || pname == "eadesktop" ||
                pname == "ubisoftconnect" || pname == "gog" || pname == "galaxyclient" || pname == "riotclientservices" ||
                pname == "aria2c" || pname == "7z" || pname == "nsz" || pname == "python" ||
                pname == "losslessscaling" || pname == "wallpaper32" || pname == "wallpaper64" ||
                pname == "borderlessgaming" || pname == "obs64" || pname == "obs32" || pname == "soundpad" ||
                pname == "rivatuner" || pname == "msiafterburner" || pname == "cheatengine-x86_64" ||
                pname == "wemod" || pname == "ds4windows" || pname == "code" || pname == "devenv")
                return true;

            if (IsNonGameTitle(wtitle)) return true;
            return false;
        }

        private static bool TryDetectRunningEmulatorGame(string procName, string windowTitle, out string platform, out string gameTitle)
        {
            platform = "";
            gameTitle = "";
            if (string.IsNullOrEmpty(windowTitle)) return false;

            if (procName == "eden" || procName == "yuzu" || procName == "suyu" || procName == "ryujinx")
                platform = "Nintendo Switch";
            else if (procName == "xenia" || procName == "xenia_canary")
                platform = "Xbox 360";
            else if (procName == "rpcs3")
                platform = "PlayStation 3";
            else if (procName == "pcsx2-qt" || procName == "pcsx2")
                platform = "PlayStation 2";
            else if (procName.StartsWith("duckstation"))
                platform = "PlayStation 1";
            else if (procName.StartsWith("ppsspp"))
                platform = "PSP";
            else if (procName == "retroarch")
                platform = "RetroArch";
            else if (procName == "dolphin")
                platform = "GameCube / Wii";
            else if (procName == "cemu")
                platform = "Wii U";
            else if (procName == "citra-qt" || procName == "azahar")
                platform = "Nintendo 3DS";
            else
                return false;

            // Extract game title from typical emulator window titles like "Eden | Hollow Knight | ..." or "RPCS3 | God of War"
            string clean = windowTitle;
            if (clean.Contains("|"))
            {
                string[] parts = clean.Split('|');
                for (int i = 0; i < parts.Length; i++)
                {
                    string seg = parts[i].Trim();
                    if (seg.Length < 2) continue;
                    string low = seg.ToLowerInvariant();
                    if (low.Contains("eden") || low.Contains("yuzu") || low.Contains("ryujinx") || low.Contains("rpcs3") ||
                        low.Contains("xenia") || low.Contains("pcsx2") || low.Contains("duckstation") || low.Contains("fps") ||
                        low.Contains("vulkan") || low.Contains("opengl") || low.Contains("clang") || low.StartsWith("v0."))
                        continue;
                    gameTitle = seg;
                    break;
                }
            }
            else if (clean.Contains(" - "))
            {
                string[] parts = clean.Split(new string[] { " - " }, StringSplitOptions.RemoveEmptyEntries);
                if (parts.Length >= 2)
                {
                    gameTitle = parts[parts.Length - 1].Trim();
                    if (gameTitle.ToLowerInvariant().Contains("retroarch") && parts.Length >= 2)
                        gameTitle = parts[0].Trim();
                }
            }

            if (string.IsNullOrEmpty(gameTitle) || gameTitle.Length < 2) return false;
            return true;
        }

        public string ScanExistingProgressOnPc(List<GameItem> libGames, List<InstalledGameItem> pcGames)
        {
            int importedAchs = 0;
            int detectedGames = 0;

            lock (_lock)
            {
                if (_activeProfile == null)
                    return "Faça login ou crie uma conta local antes de escanear seu progresso.";
            }

            // 1. Scan Goldberg / GSE / CODEX / RUNE achievement files
            try
            {
                string[] roots = GetAchievementRoots();
                for (int r = 0; r < roots.Length; r++)
                {
                    if (!Directory.Exists(roots[r])) continue;
                    string[] jsonFiles = Directory.GetFiles(roots[r], "achievements.json", SearchOption.AllDirectories);
                    for (int f = 0; f < jsonFiles.Length; f++)
                    {
                        importedAchs += ImportAchievementsFromJsonFile(jsonFiles[f], pcGames);
                    }
                    string[] iniFiles = Directory.GetFiles(roots[r], "achievements.ini", SearchOption.AllDirectories);
                    for (int f = 0; f < iniFiles.Length; f++)
                    {
                        importedAchs += ImportAchievementsFromIniFile(iniFiles[f], pcGames);
                    }
                }
            }
            catch { }

            // 2. Scan Steam local playtime in localconfig.vdf
            try
            {
                string steamUserdata = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Steam", "userdata");
                if (Directory.Exists(steamUserdata) && pcGames != null)
                {
                    string[] vdfs = Directory.GetFiles(steamUserdata, "localconfig.vdf", SearchOption.AllDirectories);
                    for (int v = 0; v < vdfs.Length; v++)
                    {
                        string text = File.ReadAllText(vdfs[v], Encoding.UTF8);
                        for (int g = 0; g < pcGames.Count; g++)
                        {
                            InstalledGameItem pg = pcGames[g];
                            if (string.IsNullOrEmpty(pg.AppId)) continue;
                            Match m = Regex.Match(text, "\"" + Regex.Escape(pg.AppId) + "\"\\s*\\{[^\\}]*?\"Playtime\"\\s*\"(\\d+)\"", RegexOptions.Singleline | RegexOptions.IgnoreCase);
                            if (m.Success)
                            {
                                long mins;
                                if (long.TryParse(m.Groups[1].Value, out mins) && mins > 0)
                                {
                                    CreditExistingProgress("pc_" + pg.Id, pg.Name, string.IsNullOrEmpty(pg.Platform) ? "Steam" : pg.Platform, pg.HasCover ? pg.CoverUrl : "", mins * 60, 1);
                                    detectedGames++;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            // 3. Scan RPCS3 PS3 trophies (TROPCONF.SFM) & existing emulator save folders
            try
            {
                string emuBase = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators");
                string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
                List<string> searchRoots = new List<string> { emuBase, appData };
                for (int s = 0; s < searchRoots.Count; s++)
                {
                    if (!Directory.Exists(searchRoots[s])) continue;
                    string[] tropConfs = Directory.GetFiles(searchRoots[s], "TROPCONF.SFM", SearchOption.AllDirectories);
                    for (int t = 0; t < tropConfs.Length; t++)
                    {
                        if (ImportRpcs3TrophySet(tropConfs[t], libGames)) detectedGames++;
                    }
                }
            }
            catch { }

            return string.Format("Varredura concluída: {0} conquista(s) importada(s) e {1} jogo(s) com progresso detectado!", importedAchs, detectedGames);
        }

        private void CreditExistingProgress(string gameKey, string title, string platform, string coverUrl, long seconds, int launches)
        {
            lock (_lock)
            {
                if (_activeProfile == null) return;
                GameTrophyProgress gp;
                if (!_activeProfile.Games.TryGetValue(gameKey, out gp))
                {
                    gp = new GameTrophyProgress { GameKey = gameKey, Title = title, Platform = platform, CoverUrl = coverUrl ?? "" };
                    _activeProfile.Games[gameKey] = gp;
                }
                if (seconds > gp.PlaytimeSeconds) gp.PlaytimeSeconds = seconds;
                if (launches > gp.Launches) gp.Launches = launches;
                if (gp.LastPlayedTicks == 0) gp.LastPlayedTicks = DateTime.UtcNow.Ticks;

                // Evaluate silently on bulk scan so we don't spam 30 overlays at once
                List<TrophyDefinition> defs = GetUniversalMilestones();
                long now = DateTime.UtcNow.Ticks;
                for (int i = 0; i < defs.Count; i++)
                {
                    TrophyDefinition d = defs[i];
                    if (gp.UnlockedUtc.ContainsKey(d.Id)) continue;
                    bool ok = (d.RequiredLaunches > 0 && gp.Launches >= d.RequiredLaunches) || (d.RequiredSeconds > 0 && gp.PlaytimeSeconds >= d.RequiredSeconds);
                    if (ok) gp.UnlockedUtc[d.Id] = now;
                }
                SaveActiveProfile();
            }
        }

        private int ImportAchievementsFromJsonFile(string filePath, List<InstalledGameItem> pcGames)
        {
            int count = 0;
            try
            {
                string folderHint = Path.GetFileName(Path.GetDirectoryName(filePath) ?? "") ?? "";
                string raw = File.ReadAllText(filePath, Encoding.UTF8);
                Dictionary<string, object> dict = Json.Deserialize<Dictionary<string, object>>(raw);
                if (dict == null) return 0;

                string gKey = "local_" + SanitizeFileName(folderHint);
                string gTitle = string.IsNullOrEmpty(folderHint) ? "Jogo PC Local" : ("Jogo PC (" + folderHint + ")");
                string gPlat = "PC";
                string gCover = "";

                if (pcGames != null)
                {
                    for (int i = 0; i < pcGames.Count; i++)
                    {
                        if (!string.IsNullOrEmpty(pcGames[i].AppId) && string.Equals(pcGames[i].AppId, folderHint, StringComparison.OrdinalIgnoreCase))
                        {
                            gKey = "pc_" + pcGames[i].Id;
                            gTitle = pcGames[i].Name;
                            gPlat = pcGames[i].Platform;
                            gCover = pcGames[i].HasCover ? pcGames[i].CoverUrl : "";
                            break;
                        }
                    }
                }

                lock (_lock)
                {
                    if (_activeProfile == null) return 0;
                    GameTrophyProgress gp = null;
                    foreach (KeyValuePair<string, object> kv in dict)
                    {
                        Dictionary<string, object> entry = kv.Value as Dictionary<string, object>;
                        if (entry == null) continue;
                        bool earned = entry.ContainsKey("earned") && entry["earned"] is bool && (bool)entry["earned"];
                        if (!earned) continue;

                        if (gp == null)
                        {
                            if (!_activeProfile.Games.TryGetValue(gKey, out gp))
                            {
                                gp = new GameTrophyProgress { GameKey = gKey, Title = gTitle, Platform = gPlat, CoverUrl = gCover, Launches = 1, LastPlayedTicks = DateTime.UtcNow.Ticks };
                                _activeProfile.Games[gKey] = gp;
                            }
                            if (gp.ExtraTrophies == null) gp.ExtraTrophies = new List<TrophyDefinition>();
                        }

                        string aId = "pc_" + kv.Key;
                        if (!gp.UnlockedUtc.ContainsKey(aId))
                        {
                            gp.UnlockedUtc[aId] = DateTime.UtcNow.Ticks;
                            gp.ExtraTrophies.Add(new TrophyDefinition { Id = aId, Title = kv.Key, Description = "Conquista importada do histórico local", Points = 25, Rarity = "silver", IconType = "trophy", Source = "pc_local" });
                            count++;
                        }
                    }
                    if (gp != null) SaveActiveProfile();
                }
            }
            catch { }
            return count;
        }

        private int ImportAchievementsFromIniFile(string filePath, List<InstalledGameItem> pcGames)
        {
            int count = 0;
            try
            {
                string folderHint = Path.GetFileName(Path.GetDirectoryName(filePath) ?? "") ?? "";
                string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
                string gKey = "local_" + SanitizeFileName(folderHint);
                string gTitle = string.IsNullOrEmpty(folderHint) ? "Jogo PC Local" : ("Jogo PC (" + folderHint + ")");
                string section = "";
                bool achieved = false;

                lock (_lock)
                {
                    if (_activeProfile == null) return 0;
                    GameTrophyProgress gp = null;
                    for (int i = 0; i <= lines.Length; i++)
                    {
                        string line = i < lines.Length ? lines[i].Trim() : "[__END__]";
                        if (line.StartsWith("[") && line.EndsWith("]"))
                        {
                            if (!string.IsNullOrEmpty(section) && achieved)
                            {
                                if (gp == null)
                                {
                                    if (!_activeProfile.Games.TryGetValue(gKey, out gp))
                                    {
                                        gp = new GameTrophyProgress { GameKey = gKey, Title = gTitle, Platform = "PC", Launches = 1, LastPlayedTicks = DateTime.UtcNow.Ticks };
                                        _activeProfile.Games[gKey] = gp;
                                    }
                                    if (gp.ExtraTrophies == null) gp.ExtraTrophies = new List<TrophyDefinition>();
                                }
                                string aId = "pc_" + section;
                                if (!gp.UnlockedUtc.ContainsKey(aId))
                                {
                                    gp.UnlockedUtc[aId] = DateTime.UtcNow.Ticks;
                                    gp.ExtraTrophies.Add(new TrophyDefinition { Id = aId, Title = section, Description = "Conquista importada do histórico local", Points = 25, Rarity = "silver", IconType = "trophy", Source = "pc_local" });
                                    count++;
                                }
                            }
                            section = line.Substring(1, line.Length - 2).Trim();
                            achieved = false;
                        }
                        else if (line.StartsWith("Achieved=", StringComparison.OrdinalIgnoreCase) && line.EndsWith("1"))
                        {
                            achieved = true;
                        }
                    }
                    if (gp != null) SaveActiveProfile();
                }
            }
            catch { }
            return count;
        }

        private bool ImportRpcs3TrophySet(string tropConfPath, List<GameItem> libGames)
        {
            try
            {
                XmlDocument doc = new XmlDocument();
                doc.Load(tropConfPath);
                XmlNode titleNode = doc.SelectSingleNode("//title-name");
                string gameTitle = titleNode != null ? titleNode.InnerText.Trim() : "Jogo PS3";
                string gKey = "ps3_" + SanitizeFileName(gameTitle);
                string gCover = "";
                if (libGames != null)
                {
                    for (int i = 0; i < libGames.Count; i++)
                    {
                        if (MatchScore(NormalizeForMatch(libGames[i].Title), NormalizeForMatch(gameTitle)) >= 75)
                        {
                            gKey = "lib_" + libGames[i].Id;
                            gCover = "/api/cover?id=" + Uri.EscapeDataString(libGames[i].Id);
                            break;
                        }
                    }
                }

                List<TrophyDefinition> ps3Trophies = new List<TrophyDefinition>();
                XmlNodeList nodes = doc.SelectNodes("//trophy");
                if (nodes != null)
                {
                    for (int i = 0; i < nodes.Count; i++)
                    {
                        XmlNode n = nodes[i];
                        string id = n.Attributes["id"] != null ? n.Attributes["id"].Value : i.ToString();
                        string ttype = n.Attributes["ttype"] != null ? n.Attributes["ttype"].Value : "B";
                        XmlNode nName = n.SelectSingleNode("name");
                        XmlNode nDet = n.SelectSingleNode("detail");
                        string rarity = ttype == "P" ? "platinum" : (ttype == "G" ? "gold" : (ttype == "S" ? "silver" : "bronze"));
                        int pts = ttype == "P" ? 150 : (ttype == "G" ? 75 : (ttype == "S" ? 30 : 15));
                        ps3Trophies.Add(new TrophyDefinition
                        {
                            Id = "ps3_" + id,
                            Title = nName != null ? nName.InnerText.Trim() : ("Troféu #" + id),
                            Description = nDet != null ? nDet.InnerText.Trim() : "",
                            Points = pts,
                            Rarity = rarity,
                            IconType = ttype == "P" ? "platinum" : "trophy",
                            Source = "ps3"
                        });
                    }
                }

                lock (_lock)
                {
                    if (_activeProfile == null) return false;
                    GameTrophyProgress gp;
                    if (!_activeProfile.Games.TryGetValue(gKey, out gp))
                    {
                        gp = new GameTrophyProgress { GameKey = gKey, Title = gameTitle, Platform = "PlayStation 3", CoverUrl = gCover, Launches = 1, LastPlayedTicks = DateTime.UtcNow.Ticks };
                        _activeProfile.Games[gKey] = gp;
                    }
                    gp.ExtraTrophies = ps3Trophies;
                    if (!gp.UnlockedUtc.ContainsKey("start_1"))
                        gp.UnlockedUtc["start_1"] = DateTime.UtcNow.Ticks;
                    SaveActiveProfile();
                }
                return true;
            }
            catch { return false; }
        }

        private void ProcessLocalAchievementsIni(string filePath, bool notify)
        {
            // Real-time INI watcher for CODEX/RUNE
            try
            {
                if (notify && _sessionStartUtc > 0 && File.GetLastWriteTimeUtc(filePath).Ticks < _sessionStartUtc)
                    return;
                string[] lines = File.ReadAllLines(filePath, Encoding.UTF8);
                string section = "";
                bool achieved = false;
                for (int i = 0; i <= lines.Length; i++)
                {
                    string line = i < lines.Length ? lines[i].Trim() : "[__END__]";
                    if (line.StartsWith("[") && line.EndsWith("]"))
                    {
                        if (!string.IsNullOrEmpty(section) && achieved)
                        {
                            string key = filePath + "::" + section;
                            lock (_lock)
                            {
                                if (!_knownLocalUnlockKeys.Contains(key))
                                {
                                    _knownLocalUnlockKeys.Add(key);
                                    if (notify && _activeProfile != null && !string.IsNullOrEmpty(_activeGameKey))
                                    {
                                        GameTrophyProgress gp;
                                        if (_activeProfile.Games.TryGetValue(_activeGameKey, out gp))
                                        {
                                            string aId = "pc_" + section;
                                            if (!gp.UnlockedUtc.ContainsKey(aId))
                                            {
                                                gp.UnlockedUtc[aId] = DateTime.UtcNow.Ticks;
                                                if (gp.ExtraTrophies == null) gp.ExtraTrophies = new List<TrophyDefinition>();
                                                gp.ExtraTrophies.Add(new TrophyDefinition { Id = aId, Title = section, Description = "Conquista local desbloqueada", Points = 25, Rarity = "silver", IconType = "trophy", Source = "pc_local" });
                                                SaveActiveProfile();
                                                TrophyOverlayManager.ShowTrophy(25, section, gp.Title, "silver");
                                            }
                                        }
                                    }
                                }
                            }
                        }
                        section = line.Substring(1, line.Length - 2).Trim();
                        achieved = false;
                    }
                    else if (line.StartsWith("Achieved=", StringComparison.OrdinalIgnoreCase) && line.EndsWith("1"))
                    {
                        achieved = true;
                    }
                }
            }
            catch { }
        }

        private void ProcessLocalAchievementsJson(string filePath, bool notify)
        {
            try
            {
                if (notify && _sessionStartUtc > 0 && File.GetLastWriteTimeUtc(filePath).Ticks < _sessionStartUtc)
                    return;
                string raw = File.ReadAllText(filePath, Encoding.UTF8);
                Dictionary<string, object> dict = Json.Deserialize<Dictionary<string, object>>(raw);
                if (dict == null) return;
                foreach (KeyValuePair<string, object> kv in dict)
                {
                    Dictionary<string, object> entry = kv.Value as Dictionary<string, object>;
                    if (entry == null) continue;
                    bool earned = false;
                    if (entry.ContainsKey("earned") && entry["earned"] is bool) earned = (bool)entry["earned"];
                    if (!earned) continue;

                    string key = filePath + "::" + kv.Key;
                    lock (_lock)
                    {
                        if (_knownLocalUnlockKeys.Contains(key)) continue;
                        _knownLocalUnlockKeys.Add(key);
                        if (_activeProfile != null && !string.IsNullOrEmpty(_activeGameKey))
                        {
                            GameTrophyProgress gp;
                            if (_activeProfile.Games.TryGetValue(_activeGameKey, out gp))
                            {
                                string aId = "pc_" + kv.Key;
                                if (!gp.UnlockedUtc.ContainsKey(aId))
                                {
                                    gp.UnlockedUtc[aId] = DateTime.UtcNow.Ticks;
                                    TrophyDefinition td = new TrophyDefinition
                                    {
                                        Id = aId,
                                        Title = kv.Key,
                                        Description = "Conquista local do jogo desbloqueada",
                                        Points = 25,
                                        Rarity = "silver",
                                        IconType = "trophy",
                                        Source = "pc_local"
                                    };
                                    if (gp.ExtraTrophies == null) gp.ExtraTrophies = new List<TrophyDefinition>();
                                    gp.ExtraTrophies.Add(td);
                                    SaveActiveProfile();
                                    TrophyOverlayManager.ShowTrophy(td.Points, td.Title, gp.Title, td.Rarity);
                                }
                            }
                        }
                    }
                }
            }
            catch { }
        }

        public Dictionary<string, object> GetDashboardState(List<GameItem> libraryGames, List<InstalledGameItem> pcGames)
        {
            lock (_lock)
            {
                List<Dictionary<string, object>> accountList = new List<Dictionary<string, object>>();
                for (int i = 0; i < _store.Accounts.Count; i++)
                {
                    TrophyAccountInfo a = _store.Accounts[i];
                    accountList.Add(new Dictionary<string, object>
                    {
                        { "username", a.Username },
                        { "createdAtUtc", a.CreatedAtUtc },
                        { "hasRa", !string.IsNullOrEmpty(a.RaUsername) && !string.IsNullOrEmpty(a.RaApiKey) }
                    });
                }

                TrophyAccountInfo currAcc = GetCurrentAccountInternal();
                Dictionary<string, object> result = new Dictionary<string, object>
                {
                    { "loggedIn", _activeProfile != null },
                    { "username", _activeProfile != null ? _activeProfile.Username : "" },
                    { "storageDir", GetTrophiesDirectory() },
                    { "accounts", accountList },
                    { "raUsername", currAcc != null ? (currAcc.RaUsername ?? "") : "" },
                    { "raApiKey", currAcc != null ? (currAcc.RaApiKey ?? "") : "" },
                    { "steamApiKey", currAcc != null ? (currAcc.SteamApiKey ?? "") : "" },
                    { "steamId64", currAcc != null ? (currAcc.SteamId64 ?? "") : "" },
                    { "syncAllRunning", _syncAllRunning },
                    { "syncAllDone", _syncAllDone },
                    { "syncAllTotal", _syncAllTotal },
                    { "syncAllText", _syncAllText ?? "" }
                };

                List<TrophyDefinition> baseMilestones = GetUniversalMilestones();
                Dictionary<string, GameTrophyProgress> merged = new Dictionary<string, GameTrophyProgress>(StringComparer.OrdinalIgnoreCase);
                Dictionary<string, string> dedupIndex = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

                if (_activeProfile != null && _activeProfile.Games != null)
                {
                    foreach (KeyValuePair<string, GameTrophyProgress> kv in _activeProfile.Games)
                    {
                        string dk = NormalizeForMatch(CleanGameTitleForTrophy(kv.Value.Title)) + "::" + NormalizeForMatch(kv.Value.Platform);
                        if (dedupIndex.ContainsKey(dk))
                        {
                            GameTrophyProgress master = merged[dedupIndex[dk]];
                            master.PlaytimeSeconds = Math.Max(master.PlaytimeSeconds, kv.Value.PlaytimeSeconds);
                            master.Launches = Math.Max(master.Launches, kv.Value.Launches);
                            if (kv.Value.LastPlayedTicks > master.LastPlayedTicks) master.LastPlayedTicks = kv.Value.LastPlayedTicks;
                            if (kv.Value.UnlockedUtc != null)
                            {
                                foreach (KeyValuePair<string, long> u in kv.Value.UnlockedUtc)
                                {
                                    if (!master.UnlockedUtc.ContainsKey(u.Key)) master.UnlockedUtc[u.Key] = u.Value;
                                }
                            }
                            continue;
                        }
                        merged[kv.Key] = kv.Value;
                        dedupIndex[dk] = kv.Key;
                    }
                }

                // Merge PC games and Downloaded/Library games (deduplicated by title + platform)
                if (pcGames != null)
                {
                    for (int i = 0; i < pcGames.Count; i++)
                    {
                        InstalledGameItem pg = pcGames[i];
                        string gKey = "pc_" + pg.Id;
                        string plat = string.IsNullOrEmpty(pg.Platform) ? "PC" : pg.Platform;
                        string cov = pg.HasCover ? (pg.CoverUrl ?? "") : "";
                        string dk = NormalizeForMatch(pg.Name) + "::pc";
                        if (merged.ContainsKey(gKey))
                        {
                            merged[gKey].CoverUrl = cov;
                            continue;
                        }
                        if (dedupIndex.ContainsKey(dk))
                        {
                            string existingKey = dedupIndex[dk];
                            merged[existingKey].CoverUrl = cov;
                            continue;
                        }
                        dedupIndex[dk] = gKey;
                        merged[gKey] = new GameTrophyProgress
                        {
                            GameKey = gKey,
                            Title = pg.Name,
                            Platform = plat,
                            CoverUrl = cov
                        };
                    }
                }

                if (libraryGames != null)
                {
                    for (int i = 0; i < libraryGames.Count; i++)
                    {
                        GameItem lg = libraryGames[i];
                        if (!lg.IsDownloaded) continue;
                        string gKey = "lib_" + lg.Id;
                        string plat = string.IsNullOrEmpty(lg.Category) ? "Emulador" : lg.Category;
                        bool hasCov = lg.HasLocalCover || string.Equals(lg.CoverSource, "steamgriddb", StringComparison.OrdinalIgnoreCase);
                        string cov = hasCov ? ("/api/cover?id=" + Uri.EscapeDataString(lg.Id)) : "";
                        string dk = NormalizeForMatch(CleanGameTitleForTrophy(lg.Title)) + "::" + NormalizeForMatch(plat);
                        if (merged.ContainsKey(gKey))
                        {
                            if (!string.IsNullOrEmpty(cov)) merged[gKey].CoverUrl = cov;
                            continue;
                        }
                        if (dedupIndex.ContainsKey(dk))
                        {
                            string existingKey = dedupIndex[dk];
                            if (!string.IsNullOrEmpty(cov) && string.IsNullOrEmpty(merged[existingKey].CoverUrl))
                                merged[existingKey].CoverUrl = cov;
                            continue;
                        }
                        dedupIndex[dk] = gKey;
                        merged[gKey] = new GameTrophyProgress
                        {
                            GameKey = gKey,
                            Title = lg.Title,
                            Platform = plat,
                            CoverUrl = cov
                        };
                    }
                }

                int totalPoints = 0;
                int totalUnlocked = 0;
                int totalPossible = 0;
                long totalSeconds = 0;
                int completedGames = 0;
                int bronze = 0, silver = 0, gold = 0, platinum = 0;

                List<Dictionary<string, object>> gamesOut = new List<Dictionary<string, object>>();
                List<Dictionary<string, object>> recentUnlocks = new List<Dictionary<string, object>>();

                foreach (KeyValuePair<string, GameTrophyProgress> kv in merged)
                {
                    GameTrophyProgress gp = kv.Value;
                    List<TrophyDefinition> defs = new List<TrophyDefinition>(baseMilestones);
                    if (gp.ExtraTrophies != null) defs.AddRange(gp.ExtraTrophies);

                    int gUnlocked = 0;
                    int gPoints = 0;
                    int gMaxPoints = 0;
                    List<Dictionary<string, object>> achOut = new List<Dictionary<string, object>>();

                    for (int i = 0; i < defs.Count; i++)
                    {
                        TrophyDefinition d = defs[i];
                        gMaxPoints += d.Points;
                        long unlockedTicks = 0;
                        bool isUnlocked = gp.UnlockedUtc != null && gp.UnlockedUtc.TryGetValue(d.Id, out unlockedTicks);
                        if (isUnlocked)
                        {
                            gUnlocked++;
                            gPoints += d.Points;
                            if (d.Rarity == "platinum") platinum++;
                            else if (d.Rarity == "gold") gold++;
                            else if (d.Rarity == "silver") silver++;
                            else bronze++;

                            recentUnlocks.Add(new Dictionary<string, object>
                            {
                                { "gameKey", gp.GameKey },
                                { "gameTitle", gp.Title },
                                { "trophyId", d.Id },
                                { "title", d.Title },
                                { "description", d.Description },
                                { "points", d.Points },
                                { "rarity", d.Rarity },
                                { "iconType", d.IconType },
                                { "badgeUrl", d.BadgeUrl ?? "" },
                                { "unlockedTicks", unlockedTicks }
                            });
                        }

                        double progressPct = isUnlocked ? 100.0 : 0.0;
                        if (!isUnlocked && d.RequiredSeconds > 0)
                            progressPct = Math.Min(99.0, (gp.PlaytimeSeconds * 100.0) / d.RequiredSeconds);
                        else if (!isUnlocked && d.RequiredLaunches > 0)
                            progressPct = Math.Min(99.0, (gp.Launches * 100.0) / d.RequiredLaunches);

                        achOut.Add(new Dictionary<string, object>
                        {
                            { "id", d.Id },
                            { "title", d.Title },
                            { "description", d.Description },
                            { "points", d.Points },
                            { "rarity", d.Rarity },
                            { "iconType", d.IconType },
                            { "badgeUrl", d.BadgeUrl ?? "" },
                            { "source", d.Source ?? "tilty" },
                            { "unlocked", isUnlocked },
                            { "unlockedTicks", unlockedTicks },
                            { "progressPct", Math.Round(progressPct, 1) }
                        });
                    }

                    totalPoints += gPoints;
                    totalUnlocked += gUnlocked;
                    totalPossible += defs.Count;
                    totalSeconds += gp.PlaytimeSeconds;
                    if (gp.Completed) completedGames++;

                    int pct = defs.Count > 0 ? (int)Math.Round((gUnlocked * 100.0) / defs.Count) : 0;
                    gamesOut.Add(new Dictionary<string, object>
                    {
                        { "gameKey", gp.GameKey },
                        { "title", gp.Title },
                        { "platform", gp.Platform },
                        { "coverUrl", gp.CoverUrl ?? "" },
                        { "playtimeSeconds", gp.PlaytimeSeconds },
                        { "launches", gp.Launches },
                        { "lastPlayedTicks", gp.LastPlayedTicks },
                        { "completed", gp.Completed },
                        { "unlockedCount", gUnlocked },
                        { "totalCount", defs.Count },
                        { "points", gPoints },
                        { "maxPoints", gMaxPoints },
                        { "percent", pct },
                        { "achievements", achOut }
                    });
                }

                gamesOut.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    long ta = Convert.ToInt64(a["lastPlayedTicks"]);
                    long tb = Convert.ToInt64(b["lastPlayedTicks"]);
                    int cmp = tb.CompareTo(ta);
                    if (cmp != 0) return cmp;
                    return string.Compare(Convert.ToString(a["title"]), Convert.ToString(b["title"]), StringComparison.OrdinalIgnoreCase);
                });

                recentUnlocks.Sort(delegate(Dictionary<string, object> a, Dictionary<string, object> b)
                {
                    return Convert.ToInt64(b["unlockedTicks"]).CompareTo(Convert.ToInt64(a["unlockedTicks"]));
                });
                if (recentUnlocks.Count > 50) recentUnlocks.RemoveRange(50, recentUnlocks.Count - 50);

                result["totalPoints"] = totalPoints;
                result["totalUnlocked"] = totalUnlocked;
                result["totalPossible"] = totalPossible;
                result["totalSeconds"] = totalSeconds;
                result["completedGames"] = completedGames;
                result["rarities"] = new Dictionary<string, int>
                {
                    { "bronze", bronze },
                    { "silver", silver },
                    { "gold", gold },
                    { "platinum", platinum }
                };
                result["games"] = gamesOut;
                result["recentUnlocks"] = recentUnlocks;
                return result;
            }
        }
    }
}
