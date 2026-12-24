using System;
using System.Collections.Generic;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace LiquidVault
{
    public class ParsedTorrent
    {
        public string InfoHash { get; set; }
        public string Name { get; set; }
        public long TotalSizeBytes { get; set; }
        public List<TorrentFileEntry> Files { get; set; }

        public ParsedTorrent()
        {
            Files = new List<TorrentFileEntry>();
        }
    }

    public static class BencodeParser
    {
        public static ParsedTorrent ParseFile(string path)
        {
            byte[] data = File.ReadAllBytes(path);
            int idx = 0;
            int infoStart = -1;
            int infoEnd = -1;

            object rootObj = DecodeValue(data, ref idx, true, ref infoStart, ref infoEnd);
            Dictionary<string, object> root = rootObj as Dictionary<string, object>;

            ParsedTorrent result = new ParsedTorrent();
            if (root == null) return result;

            if (infoStart >= 0 && infoEnd > infoStart && infoEnd <= data.Length)
            {
                using (SHA1 sha1 = SHA1.Create())
                {
                    byte[] hash = sha1.ComputeHash(data, infoStart, infoEnd - infoStart);
                    StringBuilder sb = new StringBuilder(40);
                    for (int i = 0; i < hash.Length; i++)
                    {
                        sb.Append(hash[i].ToString("x2"));
                    }
                    result.InfoHash = sb.ToString();
                }
            }

            object infoObj;
            if (root.TryGetValue("info", out infoObj))
            {
                Dictionary<string, object> info = infoObj as Dictionary<string, object>;
                if (info != null)
                {
                    result.Name = GetUtf8String(info, "name.utf-8");
                    if (string.IsNullOrEmpty(result.Name))
                    {
                        result.Name = GetUtf8String(info, "name");
                    }

                    object filesObj;
                    if (info.TryGetValue("files", out filesObj))
                    {
                        List<object> filesList = filesObj as List<object>;
                        if (filesList != null)
                        {
                            long total = 0;
                            foreach (object fObj in filesList)
                            {
                                Dictionary<string, object> fDict = fObj as Dictionary<string, object>;
                                if (fDict == null) continue;

                                long len = GetLong(fDict, "length");
                                total += len;

                                string relPath = ExtractFilePath(fDict);
                                if (!string.IsNullOrEmpty(relPath))
                                {
                                    result.Files.Add(new TorrentFileEntry
                                    {
                                        Path = relPath,
                                        SizeBytes = len
                                    });
                                }
                            }
                            result.TotalSizeBytes = total;
                        }
                    }
                    else
                    {
                        long len = GetLong(info, "length");
                        result.TotalSizeBytes = len;
                        if (!string.IsNullOrEmpty(result.Name))
                        {
                            result.Files.Add(new TorrentFileEntry
                            {
                                Path = result.Name,
                                SizeBytes = len
                            });
                        }
                    }
                }
            }

            return result;
        }

        private static string ExtractFilePath(Dictionary<string, object> fDict)
        {
            object pathObj;
            if (!fDict.TryGetValue("path.utf-8", out pathObj))
            {
                fDict.TryGetValue("path", out pathObj);
            }
            List<object> parts = pathObj as List<object>;
            if (parts == null) return "";

            List<string> segs = new List<string>();
            foreach (object p in parts)
            {
                byte[] b = p as byte[];
                if (b != null) segs.Add(Encoding.UTF8.GetString(b));
            }
            return string.Join("/", segs.ToArray());
        }

        private static string GetUtf8String(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val))
            {
                byte[] bytes = val as byte[];
                if (bytes != null) return Encoding.UTF8.GetString(bytes);
            }
            return "";
        }

        private static long GetLong(Dictionary<string, object> dict, string key)
        {
            object val;
            if (dict.TryGetValue(key, out val) && val is long)
            {
                return (long)val;
            }
            return 0;
        }

        private static object DecodeValue(byte[] data, ref int idx, bool isRoot, ref int infoStart, ref int infoEnd)
        {
            if (idx >= data.Length) return null;

            byte c = data[idx];
            if (c == (byte)'i')
            {
                idx++;
                int end = Array.IndexOf(data, (byte)'e', idx);
                if (end < 0) return 0L;
                string numStr = Encoding.ASCII.GetString(data, idx, end - idx);
                idx = end + 1;
                long val;
                long.TryParse(numStr, out val);
                return val;
            }
            else if (c == (byte)'l')
            {
                idx++;
                List<object> list = new List<object>();
                int dummyS = -1, dummyE = -1;
                while (idx < data.Length && data[idx] != (byte)'e')
                {
                    list.Add(DecodeValue(data, ref idx, false, ref dummyS, ref dummyE));
                }
                if (idx < data.Length) idx++;
                return list;
            }
            else if (c == (byte)'d')
            {
                idx++;
                Dictionary<string, object> dict = new Dictionary<string, object>();
                int dummyS = -1, dummyE = -1;
                while (idx < data.Length && data[idx] != (byte)'e')
                {
                    byte[] keyBytes = DecodeByteString(data, ref idx);
                    if (keyBytes == null) break;
                    string key = Encoding.UTF8.GetString(keyBytes);

                    if (isRoot && key == "info")
                    {
                        infoStart = idx;
                        object val = DecodeValue(data, ref idx, false, ref dummyS, ref dummyE);
                        infoEnd = idx;
                        dict[key] = val;
                    }
                    else
                    {
                        object val = DecodeValue(data, ref idx, false, ref dummyS, ref dummyE);
                        dict[key] = val;
                    }
                }
                if (idx < data.Length) idx++;
                return dict;
            }
            else if (c >= (byte)'0' && c <= (byte)'9')
            {
                return DecodeByteString(data, ref idx);
            }

            idx++;
            return null;
        }

        private static byte[] DecodeByteString(byte[] data, ref int idx)
        {
            int colon = Array.IndexOf(data, (byte)':', idx);
            if (colon < 0) return null;
            string lenStr = Encoding.ASCII.GetString(data, idx, colon - idx);
            int len;
            if (!int.TryParse(lenStr, out len) || len < 0) return null;
            idx = colon + 1;
            if (idx + len > data.Length) len = data.Length - idx;
            byte[] buf = new byte[len];
            Buffer.BlockCopy(data, idx, buf, 0, len);
            idx += len;
            return buf;
        }
    }
}
