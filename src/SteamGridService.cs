using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Web.Script.Serialization;

namespace LiquidVault
{
    public static class SteamGridService
    {
        private static readonly JavaScriptSerializer Json = new JavaScriptSerializer { MaxJsonLength = 67108864 };

        static SteamGridService()
        {
            try
            {
                ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072 | SecurityProtocolType.Tls12;
            }
            catch { }
        }

        public static List<SteamGridCandidate> SearchCovers(string query, string apiKey, int limit)
        {
            return SearchMedia(query, apiKey, "grids", limit);
        }

        public static List<SteamGridCandidate> SearchHeroes(string query, string apiKey, int limit)
        {
            return SearchMedia(query, apiKey, "heroes", limit);
        }

        public static List<SteamGridCandidate> SearchLogos(string query, string apiKey, int limit)
        {
            return SearchMedia(query, apiKey, "logos", limit);
        }

        public static string FindFirstGameId(string query, string apiKey, out string matchedName)
        {
            matchedName = "";
            if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(query)) return "";
            string searchUrl = "https://www.steamgriddb.com/api/v2/search/autocomplete/" + Uri.EscapeDataString(query.Trim());
            Dictionary<string, object> searchResp = GetJson(searchUrl, apiKey);
            if (searchResp == null || !IsSuccess(searchResp)) return "";
            object[] games = GetArray(searchResp, "data");
            if (games == null || games.Length == 0) return "";
            Dictionary<string, object> first = games[0] as Dictionary<string, object>;
            if (first == null) return "";
            matchedName = GetString(first, "name");
            return GetString(first, "id");
        }

        public static string GetSteamAppIdForSgdbGame(string sgdbGameId, string apiKey)
        {
            if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(sgdbGameId)) return "";
            string url = "https://www.steamgriddb.com/api/v2/games/id/" + sgdbGameId + "?platformdata=steam";
            Dictionary<string, object> resp = GetJson(url, apiKey);
            if (resp == null || !IsSuccess(resp)) return "";
            Dictionary<string, object> data = resp.ContainsKey("data") ? resp["data"] as Dictionary<string, object> : null;
            if (data == null) return "";
            Dictionary<string, object> ext = data.ContainsKey("external_platform_data") ? data["external_platform_data"] as Dictionary<string, object> : null;
            if (ext == null) return "";
            object[] steamArr = GetArray(ext, "steam");
            if (steamArr == null || steamArr.Length == 0) return "";
            Dictionary<string, object> firstSteam = steamArr[0] as Dictionary<string, object>;
            return firstSteam != null ? GetString(firstSteam, "id") : "";
        }

        private static List<SteamGridCandidate> SearchMedia(string query, string apiKey, string endpointType, int limit)
        {
            List<SteamGridCandidate> results = new List<SteamGridCandidate>();
            if (string.IsNullOrEmpty(apiKey) || string.IsNullOrEmpty(query))
            {
                return results;
            }

            string searchUrl = "https://www.steamgriddb.com/api/v2/search/autocomplete/" + Uri.EscapeDataString(query.Trim());
            Dictionary<string, object> searchResp = GetJson(searchUrl, apiKey);
            if (searchResp == null || !IsSuccess(searchResp)) return results;

            object[] games = GetArray(searchResp, "data");
            if (games == null || games.Length == 0) return results;

            int maxGames = Math.Min(games.Length, 3);
            for (int g = 0; g < maxGames; g++)
            {
                Dictionary<string, object> gameObj = games[g] as Dictionary<string, object>;
                if (gameObj == null) continue;

                string gameId = GetString(gameObj, "id");
                string gameName = GetString(gameObj, "name");
                if (string.IsNullOrEmpty(gameId)) continue;

                object[] items = null;
                if (endpointType == "grids")
                {
                    string url600 = "https://www.steamgriddb.com/api/v2/grids/game/" + gameId + "?dimensions=600x900";
                    Dictionary<string, object> r600 = GetJson(url600, apiKey);
                    items = (r600 != null && IsSuccess(r600)) ? GetArray(r600, "data") : null;
                }

                if (items == null || items.Length == 0)
                {
                    string urlAll = "https://www.steamgriddb.com/api/v2/" + endpointType + "/game/" + gameId;
                    Dictionary<string, object> rAll = GetJson(urlAll, apiKey);
                    items = (rAll != null && IsSuccess(rAll)) ? GetArray(rAll, "data") : null;
                }

                if (items == null) continue;

                for (int i = 0; i < items.Length && results.Count < limit; i++)
                {
                    Dictionary<string, object> item = items[i] as Dictionary<string, object>;
                    if (item == null) continue;

                    string url = GetString(item, "url");
                    string thumb = GetString(item, "thumb");
                    if (string.IsNullOrEmpty(url)) continue;

                    results.Add(new SteamGridCandidate
                    {
                        Id = GetString(item, "id"),
                        GameName = gameName,
                        FullUrl = url,
                        ThumbUrl = string.IsNullOrEmpty(thumb) ? url : thumb,
                        Width = GetInt(item, "width"),
                        Height = GetInt(item, "height")
                    });
                }

                if (results.Count >= limit) break;
            }

            return results;
        }

        public static string DownloadAndSaveCover(string gameId, string imageUrl)
        {
            return DownloadAndSaveMediaFile(gameId, imageUrl, true);
        }

        public static string DownloadAndSaveMediaFile(string fileKey, string imageUrl, bool registerInOverrides)
        {
            if (string.IsNullOrEmpty(fileKey) || string.IsNullOrEmpty(imageUrl)) return null;

            string ext = ".jpg";
            string lower = imageUrl.ToLowerInvariant();
            if (lower.Contains(".png")) ext = ".png";
            else if (lower.Contains(".webp")) ext = ".webp";

            string coversDir = SettingsStore.GetCoversDirectory();
            string[] possibleExts = new string[] { ".jpg", ".jpeg", ".png", ".webp" };
            for (int i = 0; i < possibleExts.Length; i++)
            {
                string oldFile = Path.Combine(coversDir, fileKey + possibleExts[i]);
                if (File.Exists(oldFile))
                {
                    try { File.Delete(oldFile); } catch { }
                }
            }

            string targetPath = Path.Combine(coversDir, fileKey + ext);
            using (WebClient wc = new WebClient())
            {
                wc.Headers.Add("User-Agent", "BibliotecaTorrentTilty/1.0");
                wc.DownloadFile(imageUrl, targetPath);
            }

            if (registerInOverrides)
            {
                CoverOverrideMap map = SettingsStore.LoadCoverOverrides();
                map.Covers[fileKey] = targetPath;
                SettingsStore.SaveCoverOverrides(map);
            }

            return targetPath;
        }

        public static string SaveLocalUploadedCover(string gameId, string sourceFilePath)
        {
            return SaveLocalMediaFile(gameId, sourceFilePath, true);
        }

        public static string SaveLocalMediaFile(string fileKey, string sourceFilePath, bool registerInOverrides)
        {
            if (string.IsNullOrEmpty(fileKey) || !File.Exists(sourceFilePath)) return null;
            string ext = Path.GetExtension(sourceFilePath);
            if (string.IsNullOrEmpty(ext)) ext = ".jpg";

            string coversDir = SettingsStore.GetCoversDirectory();
            string[] possibleExts = new string[] { ".jpg", ".jpeg", ".png", ".webp" };
            for (int i = 0; i < possibleExts.Length; i++)
            {
                string oldFile = Path.Combine(coversDir, fileKey + possibleExts[i]);
                if (File.Exists(oldFile))
                {
                    try { File.Delete(oldFile); } catch { }
                }
            }

            string targetPath = Path.Combine(coversDir, fileKey + ext.ToLowerInvariant());
            File.Copy(sourceFilePath, targetPath, true);

            if (registerInOverrides)
            {
                CoverOverrideMap map = SettingsStore.LoadCoverOverrides();
                map.Covers[fileKey] = targetPath;
                SettingsStore.SaveCoverOverrides(map);
            }
            return targetPath;
        }

        private static Dictionary<string, object> GetJson(string url, string apiKey)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "GET";
                req.Timeout = 12000;
                req.UserAgent = "BibliotecaTorrentTilty/1.0";
                req.Headers.Add("Authorization", "Bearer " + apiKey.Trim());

                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                using (StreamReader sr = new StreamReader(resp.GetResponseStream()))
                {
                    string body = sr.ReadToEnd();
                    return Json.Deserialize<Dictionary<string, object>>(body);
                }
            }
            catch
            {
                return null;
            }
        }

        private static bool IsSuccess(Dictionary<string, object> dict)
        {
            object val;
            if (dict.TryGetValue("success", out val) && val is bool)
            {
                return (bool)val;
            }
            return false;
        }

        private static object[] GetArray(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val))
            {
                object[] arr = val as object[];
                if (arr != null) return arr;
                System.Collections.ArrayList list = val as System.Collections.ArrayList;
                if (list != null) return list.ToArray();
            }
            return null;
        }

        private static string GetString(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val != null) return val.ToString();
            return "";
        }

        private static int GetInt(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val != null)
            {
                int i;
                if (int.TryParse(val.ToString(), out i)) return i;
            }
            return 0;
        }

        public static string SearchSteamFallbackCoverUrl(string query, string knownAppId)
        {
            try
            {
                ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
                string appId = (knownAppId ?? "").Trim();
                if (string.IsNullOrEmpty(appId) && !string.IsNullOrEmpty(query))
                {
                    using (WebClient wc = new WebClient())
                    {
                        wc.Encoding = System.Text.Encoding.UTF8;
                        wc.Headers[HttpRequestHeader.UserAgent] = "Biblioteca Tilt Games/2.0";
                        string url = "https://store.steampowered.com/api/storesearch/?term=" + Uri.EscapeDataString(query) + "&l=portuguese&cc=br";
                        string json = wc.DownloadString(url);
                        Dictionary<string, object> data = Json.Deserialize<Dictionary<string, object>>(json);
                        object itemsObj;
                        if (data != null && data.TryGetValue("items", out itemsObj))
                        {
                            System.Collections.ArrayList items = itemsObj as System.Collections.ArrayList;
                            if (items != null && items.Count > 0)
                            {
                                Dictionary<string, object> first = items[0] as Dictionary<string, object>;
                                if (first != null && first.ContainsKey("id"))
                                    appId = Convert.ToString(first["id"]);
                            }
                        }
                    }
                }
                if (string.IsNullOrEmpty(appId)) return "";

                string vert = "https://cdn.cloudflare.steamstatic.com/steam/apps/" + appId + "/library_600x900.jpg";
                if (CheckUrlOk(vert)) return vert;
                string hdr = "https://cdn.cloudflare.steamstatic.com/steam/apps/" + appId + "/header.jpg";
                if (CheckUrlOk(hdr)) return hdr;
            }
            catch { }
            return "";
        }

        private static bool CheckUrlOk(string url)
        {
            try
            {
                HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
                req.Method = "HEAD";
                req.Timeout = 4000;
                req.UserAgent = "Biblioteca Tilt Games/2.0";
                using (HttpWebResponse resp = (HttpWebResponse)req.GetResponse())
                {
                    return resp.StatusCode == HttpStatusCode.OK;
                }
            }
            catch { return false; }
        }
    }
}
