using System;
using System.Text.RegularExpressions;

namespace LiquidVault
{
    public static class NameCleaner
    {
        private static readonly string[] NoiseTokens = new string[]
        {
            "NSP", "XCI", "NSZ", "XCZ", "ISO", "PKG", "CUSA", "BLUS", "BLES", "BCUS", "BCES",
            "NPUB", "NPEB", "USA", "EUR", "JPN", "PAL", "NTSC", "RF", "REGION FREE",
            "MULTI", "MULTI5", "MULTI10", "PTBR", "PT-BR", "DUBBED", "DUBLADO", "LEGENDADO",
            "REPACK", "FITGIRL", "DODI", "ELAMIGOS", "CODEX", "RUNE", "FLT", "RAZOR1911",
            "EMPRESS", "SKIDROW", "PLAZA", "HOODLUM", "CPY", "TENOKE", "GOLDBERG",
            "COMPLETE", "DELUXE", "GOTY", "EDITION", "ULTIMATE", "BASE", "UPDATE", "DLC",
            "TORRENT", "PS3", "PS4", "PS5", "SWITCH", "NSW", "N64", "WII", "WIIU", "PC",
            "3DS", "NDS", "PSP", "PSVITA", "VITA", "XBOX", "X360"
        };

        public static string CleanTitle(string rawName)
        {
            if (string.IsNullOrEmpty(rawName)) return "Jogo Sem Nome";

            string s = rawName;
            if (s.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase))
            {
                s = s.Substring(0, s.Length - 8);
            }

            // Remove bracketed and parenthesized tags like [NSP], (USA), (v1.0.2), {12345}
            s = Regex.Replace(s, @"\[[^\]]*\]", " ");
            s = Regex.Replace(s, @"\([^\)]*\)", " ");
            s = Regex.Replace(s, @"\{[^\}]*\}", " ");

            // Replace dots, underscores, pluses with spaces
            s = s.Replace('.', ' ').Replace('_', ' ').Replace('+', ' ');

            // Remove TitleIDs (16 hex chars for Switch or CUSA12345 / BLUS12345)
            s = Regex.Replace(s, @"\b[0-9A-Fa-f]{16}\b", " ");
            s = Regex.Replace(s, @"\b(CUSA|BLUS|BLES|BCUS|BCES|NPUB|NPEB|SLUS|SCUS)\d{4,6}\b", " ", RegexOptions.IgnoreCase);

            // Remove version numbers like v1.0, v1.2.3, 1.04
            s = Regex.Replace(s, @"\bv\d+(\.\d+)*\b", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\bUpdate\s*\d+(\.\d+)*\b", " ", RegexOptions.IgnoreCase);

            // Remove known release/platform noise words
            for (int i = 0; i < NoiseTokens.Length; i++)
            {
                string pattern = @"\b" + Regex.Escape(NoiseTokens[i]) + @"\b";
                s = Regex.Replace(s, pattern, " ", RegexOptions.IgnoreCase);
            }

            // Clean trailing dashes/spaces
            s = Regex.Replace(s, @"\s+", " ").Trim();
            s = s.Trim('-', '–', '—', ' ');

            if (string.IsNullOrEmpty(s))
            {
                s = rawName;
                if (s.EndsWith(".torrent", StringComparison.OrdinalIgnoreCase))
                {
                    s = s.Substring(0, s.Length - 8);
                }
            }
            return s;
        }

        public static string FormatBytes(long bytes)
        {
            if (bytes <= 0) return "Tamanho desconhecido";
            string[] units = new string[] { "B", "KB", "MB", "GB", "TB" };
            double size = bytes;
            int unit = 0;
            while (size >= 1024.0 && unit < units.Length - 1)
            {
                size /= 1024.0;
                unit++;
            }
            return string.Format("{0:0.##} {1}", size, units[unit]);
        }
    }
}
