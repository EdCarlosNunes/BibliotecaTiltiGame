using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace LiquidVault
{
    public static class GameMetadataService
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 67108864 };
        private static readonly string[] ImageExts = new string[] { ".jpg", ".jpeg", ".png", ".webp" };

        static GameMetadataService()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static GameMetadata GetOrFetch(
            string key,
            string titleQuery,
            string steamAppIdHint,
            string installDirHint,
            string sgdbApiKey,
            bool forceRefresh)
        {
            GameMetadata meta = !forceRefresh ? LoadCached(key) : null;
            if (meta != null && meta.Screenshots == null) meta.Screenshots = new List<GameScreenshot>();

            // Upgrade older cached entries that don't have screenshots yet
            if (meta != null && meta.Screenshots.Count == 0)
            {
                bool changed = false;
                try
                {
                    if (string.IsNullOrEmpty(meta.SteamAppId))
                    {
                        string foundId = SearchSteamStoreAppId(titleQuery);
                        if (!string.IsNullOrEmpty(foundId))
                        {
                            meta.SteamAppId = foundId;
                            changed = true;
                        }
                    }
                    if (!string.IsNullOrEmpty(meta.SteamAppId))
                    {
                        EnrichFromSteamStore(meta, meta.SteamAppId, key);
                        if (meta.Screenshots.Count > 0) changed = true;
                    }
                    if (meta.Screenshots.Count == 0 && !string.IsNullOrEmpty(sgdbApiKey))
                    {
                        EnrichScreenshotsFromSteamGrid(meta, titleQuery, sgdbApiKey);
                        if (meta.Screenshots.Count > 0) changed = true;
                    }
                    if (changed)
                    {
                        meta.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                        SaveCached(key, meta);
                    }
                }
                catch { }
            }

            if (meta == null)
            {
                meta = new GameMetadata
                {
                    Key = key,
                    Title = titleQuery,
                    SteamAppId = steamAppIdHint ?? ""
                };

                string sgdbId = "";
                string matchedSgdbName = "";
                string resolvedSteamId = steamAppIdHint ?? "";

                // 1. Query SteamGridDB if API key is configured
                if (!string.IsNullOrEmpty(sgdbApiKey))
                {
                    try
                    {
                        sgdbId = SteamGridService.FindFirstGameId(titleQuery, sgdbApiKey, out matchedSgdbName);
                        meta.SgdbGameId = sgdbId;
                        if (string.IsNullOrEmpty(resolvedSteamId) && !string.IsNullOrEmpty(sgdbId))
                        {
                            resolvedSteamId = SteamGridService.GetSteamAppIdForSgdbGame(sgdbId, sgdbApiKey);
                        }

                        // Download Hero wallpaper if not cached yet
                        if (forceRefresh || string.IsNullOrEmpty(FindMediaFilePath(key, "hero", resolvedSteamId)))
                        {
                            List<SteamGridCandidate> heroes = SteamGridService.SearchHeroes(titleQuery, sgdbApiKey, 1);
                            if (heroes.Count > 0)
                            {
                                SteamGridService.DownloadAndSaveMediaFile(key + "_hero", heroes[0].FullUrl, false);
                            }
                        }

                        // Download transparent Logo if not cached yet
                        if (forceRefresh || string.IsNullOrEmpty(FindMediaFilePath(key, "logo", resolvedSteamId)))
                        {
                            List<SteamGridCandidate> logos = SteamGridService.SearchLogos(titleQuery, sgdbApiKey, 1);
                            if (logos.Count > 0)
                            {
                                SteamGridService.DownloadAndSaveMediaFile(key + "_logo", logos[0].FullUrl, false);
                            }
                        }
                    }
                    catch { }
                }

                // 2. Query Steam Store API (free, returns Portuguese descriptions + dev + genres + features!)
                if (string.IsNullOrEmpty(resolvedSteamId))
                {
                    resolvedSteamId = SearchSteamStoreAppId(titleQuery);
                }

                if (!string.IsNullOrEmpty(resolvedSteamId))
                {
                    meta.SteamAppId = resolvedSteamId;
                    EnrichFromSteamStore(meta, resolvedSteamId, key);
                }

                // 3. Fallback description from Wikipedia (PT then EN) for console exclusives / retro games
                if (string.IsNullOrEmpty(meta.Summary))
                {
                    EnrichFromWikipedia(meta, titleQuery);
                }

                // 4. Fallback wide art/scenes from SteamGridDB for console exclusives with no Steam Store screenshots
                if (meta.Screenshots.Count == 0 && !string.IsNullOrEmpty(sgdbApiKey))
                {
                    EnrichScreenshotsFromSteamGrid(meta, titleQuery, sgdbApiKey);
                }

                meta.UpdatedUtcTicks = DateTime.UtcNow.Ticks;
                SaveCached(key, meta);
            }

            // Always refresh resolved media URLs and disk size
            string heroPath = FindMediaFilePath(key, "hero", meta.SteamAppId);
            meta.HeroUrl = !string.IsNullOrEmpty(heroPath)
                ? "/api/media?key=" + Uri.EscapeDataString(key) + "&type=hero&steamId=" + Uri.EscapeDataString(meta.SteamAppId ?? "") + "&t=" + File.GetLastWriteTimeUtc(heroPath).Ticks
                : "";

            string logoPath = FindMediaFilePath(key, "logo", meta.SteamAppId);
            meta.LogoUrl = !string.IsNullOrEmpty(logoPath)
                ? "/api/media?key=" + Uri.EscapeDataString(key) + "&type=logo&steamId=" + Uri.EscapeDataString(meta.SteamAppId ?? "") + "&t=" + File.GetLastWriteTimeUtc(logoPath).Ticks
                : "";

            if (!string.IsNullOrEmpty(installDirHint) && Directory.Exists(installDirHint))
            {
                long bytes = CalculateFolderSizeFast(installDirHint);
                if (bytes > 0) meta.DiskSizeFormatted = NameCleaner.FormatBytes(bytes);
            }

            return meta;
        }

        public static string FindMediaFilePath(string key, string mediaType, string steamAppId)
        {
            string coversDir = SettingsStore.GetCoversDirectory();
            string suffix = mediaType == "logo" ? "_logo" : "_hero";

            for (int i = 0; i < ImageExts.Length; i++)
            {
                string p = Path.Combine(coversDir, key + suffix + ImageExts[i]);
                if (File.Exists(p)) return p;
            }

            // Check Steam's local librarycache if Steam AppID is known
            if (!string.IsNullOrEmpty(steamAppId))
            {
                string steamRoot = PcGameScanner.GetSteamRoot();
                if (!string.IsNullOrEmpty(steamRoot))
                {
                    string cacheDir = Path.Combine(steamRoot, "appcache", "librarycache");
                    string appDir = Path.Combine(cacheDir, steamAppId);
                    string[] candidates = mediaType == "logo"
                        ? new string[] {
                            Path.Combine(appDir, "logo.png"),
                            Path.Combine(cacheDir, steamAppId + "_logo.png")
                        }
                        : new string[] {
                            Path.Combine(appDir, "library_hero.jpg"),
                            Path.Combine(appDir, "library_hero_2x.jpg"),
                            Path.Combine(cacheDir, steamAppId + "_library_hero.jpg")
                        };

                    for (int i = 0; i < candidates.Length; i++)
                    {
                        if (File.Exists(candidates[i])) return candidates[i];
                    }
                }
            }

            return null;
        }

        private static string SearchSteamStoreAppId(string query)
        {
            if (string.IsNullOrEmpty(query)) return "";
            string id = QuerySteamStore(query.Trim(), "portuguese", "br");
            if (!string.IsNullOrEmpty(id)) return id;

            id = QuerySteamStore(query.Trim(), "english", "us");
            if (!string.IsNullOrEmpty(id)) return id;

            // Try stripping trailing edition/subtitle after " - " or ": "
            string shorter = Regex.Replace(query, @"\s*[-:]\s*.*$", "").Trim();
            if (!string.IsNullOrEmpty(shorter) && shorter.Length >= 3 && !string.Equals(shorter, query.Trim(), StringComparison.OrdinalIgnoreCase))
            {
                id = QuerySteamStore(shorter, "english", "us");
                if (!string.IsNullOrEmpty(id)) return id;
            }
            return "";
        }

        private static string QuerySteamStore(string term, string lang, string cc)
        {
            try
            {
                string url = string.Format(
                    "https://store.steampowered.com/api/storesearch/?term={0}&l={1}&cc={2}",
                    Uri.EscapeDataString(term),
                    lang,
                    cc
                );
                Dictionary<string, object> obj = GetPublicJson(url);
                if (obj == null) return "";
                object[] items = GetArray(obj, "items");
                if (items == null || items.Length == 0) return "";
                int maxCheck = Math.Min(items.Length, 5);
                for (int i = 0; i < maxCheck; i++)
                {
                    Dictionary<string, object> cand = items[i] as Dictionary<string, object>;
                    if (cand == null) continue;
                    string foundName = GetString(cand, "name");
                    if (IsLooseTitleMatch(term, foundName))
                    {
                        return GetString(cand, "id");
                    }
                }
                return "";
            }
            catch
            {
                return "";
            }
        }

        private static void EnrichScreenshotsFromSteamGrid(GameMetadata meta, string titleQuery, string apiKey)
        {
            try
            {
                List<SteamGridCandidate> heroes = SteamGridService.SearchHeroes(titleQuery, apiKey, 6);
                if (heroes == null || heroes.Count == 0) return;
                if (meta.Screenshots == null) meta.Screenshots = new List<GameScreenshot>();
                for (int i = 0; i < heroes.Count; i++)
                {
                    SteamGridCandidate h = heroes[i];
                    if (string.IsNullOrEmpty(h.FullUrl)) continue;
                    meta.Screenshots.Add(new GameScreenshot
                    {
                        ThumbUrl = string.IsNullOrEmpty(h.ThumbUrl) ? h.FullUrl : h.ThumbUrl,
                        FullUrl = h.FullUrl
                    });
                }
            }
            catch { }
        }

        private static bool IsLooseTitleMatch(string query, string foundName)
        {
            if (string.IsNullOrEmpty(query) || string.IsNullOrEmpty(foundName)) return false;
            string q = Regex.Replace(query.ToLowerInvariant(), @"[^a-z0-9\s]", " ");
            string f = Regex.Replace(foundName.ToLowerInvariant(), @"[^a-z0-9\s]", " ");
            string[] qWords = q.Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (qWords.Length == 0) return false;
            int hits = 0;
            for (int i = 0; i < qWords.Length; i++)
            {
                if (qWords[i].Length >= 2 && f.Contains(qWords[i])) hits++;
            }
            return hits >= Math.Max(1, qWords.Length / 2);
        }

        private static void EnrichFromSteamStore(GameMetadata meta, string appId, string key)
        {
            try
            {
                string url = "https://store.steampowered.com/api/appdetails?appids=" + Uri.EscapeDataString(appId) + "&l=portuguese&cc=br";
                Dictionary<string, object> root = GetPublicJson(url);
                if (root == null || !root.ContainsKey(appId)) return;
                Dictionary<string, object> entry = root[appId] as Dictionary<string, object>;
                if (entry == null) return;
                object okObj;
                if (!entry.TryGetValue("success", out okObj) || !(okObj is bool) || !(bool)okObj) return;

                Dictionary<string, object> data = entry.ContainsKey("data") ? entry["data"] as Dictionary<string, object> : null;
                if (data == null) return;

                string desc = StripHtml(GetString(data, "short_description"));
                if (string.IsNullOrEmpty(desc)) desc = StripHtml(GetString(data, "about_the_game"));
                if (!string.IsNullOrEmpty(desc))
                {
                    meta.Summary = desc;
                    meta.Source = "Steam Store";
                }

                string[] devs = GetStringList(data, "developers");
                if (devs.Length > 0) meta.Developer = string.Join(", ", devs);

                string[] pubs = GetStringList(data, "publishers");
                if (pubs.Length > 0) meta.Publisher = string.Join(", ", pubs);

                Dictionary<string, object> rel = data.ContainsKey("release_date") ? data["release_date"] as Dictionary<string, object> : null;
                if (rel != null) meta.ReleaseDate = GetString(rel, "date");

                object[] genres = GetArray(data, "genres");
                if (genres != null)
                {
                    for (int i = 0; i < genres.Length && meta.Genres.Count < 6; i++)
                    {
                        Dictionary<string, object> gObj = genres[i] as Dictionary<string, object>;
                        string gDesc = gObj != null ? GetString(gObj, "description") : "";
                        if (!string.IsNullOrEmpty(gDesc)) meta.Genres.Add(gDesc);
                    }
                }

                object[] cats = GetArray(data, "categories");
                if (cats != null)
                {
                    for (int i = 0; i < cats.Length && meta.Features.Count < 8; i++)
                    {
                        Dictionary<string, object> cObj = cats[i] as Dictionary<string, object>;
                        string cDesc = cObj != null ? GetString(cObj, "description") : "";
                        if (!string.IsNullOrEmpty(cDesc)) meta.Features.Add(cDesc);
                    }
                }

                // Extract in-game screenshots (Steam Store returns thumbnails + full HD images)
                object[] shots = GetArray(data, "screenshots");
                if (shots != null)
                {
                    meta.Screenshots = new List<GameScreenshot>();
                    for (int i = 0; i < shots.Length && meta.Screenshots.Count < 12; i++)
                    {
                        Dictionary<string, object> sh = shots[i] as Dictionary<string, object>;
                        if (sh == null) continue;
                        string thumb = GetString(sh, "path_thumbnail");
                        string full = GetString(sh, "path_full");
                        if (string.IsNullOrEmpty(full)) full = thumb;
                        if (string.IsNullOrEmpty(thumb)) thumb = full;
                        if (!string.IsNullOrEmpty(full))
                        {
                            meta.Screenshots.Add(new GameScreenshot
                            {
                                ThumbUrl = thumb,
                                FullUrl = full
                            });
                        }
                    }
                }

                // Fallback hero from Steam Store background if none exists yet
                if (string.IsNullOrEmpty(FindMediaFilePath(key, "hero", appId)))
                {
                    string bgUrl = GetString(data, "background_raw");
                    if (string.IsNullOrEmpty(bgUrl)) bgUrl = GetString(data, "background");
                    if (string.IsNullOrEmpty(bgUrl)) bgUrl = GetString(data, "header_image");
                    if (!string.IsNullOrEmpty(bgUrl))
                    {
                        try { SteamGridService.DownloadAndSaveMediaFile(key + "_hero", bgUrl, false); } catch { }
                    }
                }
            }
            catch { }
        }

        private static void EnrichFromWikipedia(GameMetadata meta, string query)
        {
            if (TryWikipediaLang(meta, query, "pt", "jogo eletrônico")) return;
            TryWikipediaLang(meta, query, "en", "video game");
        }

        private static bool TryWikipediaLang(GameMetadata meta, string query, string lang, string hint)
        {
            try
            {
                string searchUrl = string.Format(
                    "https://{0}.wikipedia.org/w/api.php?action=query&list=search&srsearch={1}&srlimit=1&format=json",
                    lang,
                    Uri.EscapeDataString(query + " " + hint)
                );
                Dictionary<string, object> searchObj = GetPublicJson(searchUrl);
                if (searchObj == null || !searchObj.ContainsKey("query")) return false;
                Dictionary<string, object> qDict = searchObj["query"] as Dictionary<string, object>;
                if (qDict == null) return false;
                object[] results = GetArray(qDict, "search");
                if (results == null || results.Length == 0) return false;
                Dictionary<string, object> first = results[0] as Dictionary<string, object>;
                string pageTitle = first != null ? GetString(first, "title") : "";
                if (string.IsNullOrEmpty(pageTitle)) return false;

                string summaryUrl = string.Format(
                    "https://{0}.wikipedia.org/api/rest_v1/page/summary/{1}",
                    lang,
                    Uri.EscapeDataString(pageTitle.Replace(' ', '_'))
                );
                Dictionary<string, object> sumObj = GetPublicJson(summaryUrl);
                if (sumObj == null) return false;

                string extract = GetString(sumObj, "extract");
                if (string.IsNullOrEmpty(extract)) return false;

                meta.Summary = extract;
                meta.Source = "Wikipedia (" + lang.ToUpperInvariant() + ")";
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static long CalculateFolderSizeFast(string dir)
        {
            try
            {
                long total = 0;
                int count = 0;
                foreach (string file in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories))
                {
                    try
                    {
                        total += new FileInfo(file).Length;
                        count++;
                        if (count > 8000) break;
                    }
                    catch { }
                }
                return total;
            }
            catch
            {
                return 0;
            }
        }

        private static GameMetadata LoadCached(string key)
        {
            try
            {
                string path = Path.Combine(SettingsStore.GetMetadataDirectory(), key + ".json");
                if (!File.Exists(path)) return null;
                return Json.Deserialize<GameMetadata>(File.ReadAllText(path, Encoding.UTF8));
            }
            catch
            {
                return null;
            }
        }

        private static void SaveCached(string key, GameMetadata meta)
        {
            try
            {
                string path = Path.Combine(SettingsStore.GetMetadataDirectory(), key + ".json");
                File.WriteAllText(path, Json.Serialize(meta), Encoding.UTF8);
            }
            catch { }
        }

        private static Dictionary<string, object> GetPublicJson(string url)
        {
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.Method = "GET";
            req.Timeout = 10000;
            req.UserAgent = "BibliotecaTorrentTilty/1.0 (https://github.com)";
            using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
            using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
            {
                return Json.Deserialize<Dictionary<string, object>>(sr.ReadToEnd());
            }
        }

        private static string StripHtml(string raw)
        {
            if (string.IsNullOrEmpty(raw)) return "";
            string s = Regex.Replace(raw, "<br\\s*/?>", "\n", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, "<[^>]+>", " ");
            s = WebUtility.HtmlDecode(s);
            s = Regex.Replace(s, @"[ \t]+", " ");
            s = Regex.Replace(s, @"\n{3,}", "\n\n");
            return s.Trim();
        }

        private static object[] GetArray(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val))
            {
                object[] arr = val as object[];
                if (arr != null) return arr;
                ArrayList list = val as ArrayList;
                if (list != null) return list.ToArray();
            }
            return null;
        }

        private static string[] GetStringList(Dictionary<string, object> dict, string key)
        {
            object[] arr = GetArray(dict, key);
            if (arr == null) return new string[0];
            List<string> list = new List<string>();
            for (int i = 0; i < arr.Length; i++)
            {
                if (arr[i] != null) list.Add(arr[i].ToString());
            }
            return list.ToArray();
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val != null) return val.ToString();
            return "";
        }
    }
}
