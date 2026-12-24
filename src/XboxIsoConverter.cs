using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace LiquidVault
{
    public static class XboxIsoConverter
    {
        private const int SectorSize = 2048;
        private static readonly byte[] XisoMagic = Encoding.ASCII.GetBytes("MICROSOFT*XBOX*MEDIA");

        public static bool IsCleanXiso(string isoPath)
        {
            if (string.IsNullOrEmpty(isoPath) || !File.Exists(isoPath)) return false;
            try
            {
                using (FileStream fs = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    if (fs.Length < 0x10020) return false;
                    byte[] buf = new byte[20];
                    fs.Position = 0x10000;
                    if (fs.Read(buf, 0, 20) != 20) return false;
                    return BytesMatch(buf, 0, XisoMagic);
                }
            }
            catch { return false; }
        }

        public static bool EnsurePlayableXexForIso(string isoPath, out string xexOrIsoOut, out string error)
        {
            xexOrIsoOut = isoPath;
            error = "";
            if (string.IsNullOrEmpty(isoPath) || !File.Exists(isoPath))
            {
                error = "Arquivo ISO de Xbox 360 não encontrado.";
                return false;
            }

            if (IsCleanXiso(isoPath))
            {
                return true;
            }

            string dir = Path.GetDirectoryName(isoPath) ?? "";
            string baseName = Path.GetFileNameWithoutExtension(isoPath) ?? "xbox_game";
            string outDir = Path.Combine(dir, baseName + "_xex");
            string defaultXex = Path.Combine(outDir, "default.xex");
            if (File.Exists(defaultXex))
            {
                xexOrIsoOut = defaultXex;
                return true;
            }

            try
            {
                using (FileStream fs = new FileStream(isoPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                {
                    long partBase = FindXdvdfsPartitionBase(fs);
                    if (partBase < 0)
                    {
                        error = "Não foi possível localizar a partição XDVDFS nesta ISO de Xbox 360.";
                        return false;
                    }

                    byte[] hdr = new byte[SectorSize];
                    fs.Position = partBase + 0x10000;
                    if (fs.Read(hdr, 0, SectorSize) != SectorSize || !BytesMatch(hdr, 0, XisoMagic))
                    {
                        error = "Cabeçalho XDVDFS inválido na ISO.";
                        return false;
                    }

                    uint rootSector = BitConverter.ToUInt32(hdr, 20);
                    uint rootSize = BitConverter.ToUInt32(hdr, 24);

                    if (!Directory.Exists(outDir)) Directory.CreateDirectory(outDir);
                    ExtractDirectory(fs, partBase, rootSector, rootSize, outDir);
                }

                if (File.Exists(defaultXex))
                {
                    xexOrIsoOut = defaultXex;
                    return true;
                }

                string[] anyXex = Directory.GetFiles(outDir, "*.xex", SearchOption.AllDirectories);
                if (anyXex.Length > 0)
                {
                    xexOrIsoOut = anyXex[0];
                    return true;
                }

                error = "ISO extraída, mas nenhum arquivo .xex foi encontrado dentro dela.";
                return false;
            }
            catch (Exception ex)
            {
                error = "Erro ao converter ISO de Xbox 360: " + ex.Message;
                return false;
            }
        }

        private static long FindXdvdfsPartitionBase(FileStream fs)
        {
            long[] knownBases = new long[]
            {
                0x00000000L,
                0x02080000L, // XGD3
                0x0FDA0000L, // XGD2
                0x0FD90000L,
                0x18300000L  // XGD1
            };

            byte[] probe = new byte[20];
            for (int i = 0; i < knownBases.Length; i++)
            {
                long magicPos = knownBases[i] + 0x10000;
                if (magicPos + 20 <= fs.Length)
                {
                    fs.Position = magicPos;
                    if (fs.Read(probe, 0, 20) == 20 && BytesMatch(probe, 0, XisoMagic))
                        return knownBases[i];
                }
            }

            // Fallback scan up to 400 MB
            int chunk = 4 * 1024 * 1024;
            byte[] buf = new byte[chunk];
            long limit = Math.Min(fs.Length, 420L * 1024L * 1024L);
            for (long pos = 0; pos < limit; pos += chunk)
            {
                fs.Position = pos;
                int n = fs.Read(buf, 0, chunk);
                for (int i = 0; i <= n - 20; i += SectorSize)
                {
                    if (BytesMatch(buf, i, XisoMagic))
                    {
                        return (pos + i) - 0x10000;
                    }
                }
            }
            return -1;
        }

        private static void ExtractDirectory(FileStream fs, long partBase, uint dirSector, uint dirSize, string targetDir)
        {
            if (dirSector == 0 || dirSize == 0 || dirSize > 16 * 1024 * 1024) return;
            byte[] data = new byte[dirSize];
            fs.Position = partBase + ((long)dirSector * SectorSize);
            int readTotal = 0;
            while (readTotal < (int)dirSize)
            {
                int r = fs.Read(data, readTotal, (int)dirSize - readTotal);
                if (r <= 0) break;
                readTotal += r;
            }

            Stack<int> offsets = new Stack<int>();
            offsets.Push(0);
            HashSet<int> visited = new HashSet<int>();

            while (offsets.Count > 0)
            {
                int off = offsets.Pop();
                if (off < 0 || off + 14 > readTotal || !visited.Add(off)) continue;

                ushort left = BitConverter.ToUInt16(data, off);
                ushort right = BitConverter.ToUInt16(data, off + 2);
                uint startSector = BitConverter.ToUInt32(data, off + 4);
                uint fileSize = BitConverter.ToUInt32(data, off + 8);
                byte attrs = data[off + 12];
                byte nameLen = data[off + 13];

                if (left != 0xFFFF && left > 0) offsets.Push(left * 4);
                if (right != 0xFFFF && right > 0) offsets.Push(right * 4);

                if (nameLen == 0 || off + 14 + nameLen > readTotal) continue;
                string name = Encoding.ASCII.GetString(data, off + 14, nameLen);
                if (name == "." || name == "..") continue;

                string safeName = SanitizeEntryName(name);
                string outPath = Path.Combine(targetDir, safeName);
                bool isDir = (attrs & 0x10) != 0;

                if (isDir)
                {
                    if (!Directory.Exists(outPath)) Directory.CreateDirectory(outPath);
                    ExtractDirectory(fs, partBase, startSector, fileSize, outPath);
                }
                else
                {
                    ExtractFile(fs, partBase, startSector, fileSize, outPath);
                }
            }
        }

        private static void ExtractFile(FileStream fs, long partBase, uint startSector, uint fileSize, string outPath)
        {
            if (File.Exists(outPath) && new FileInfo(outPath).Length == fileSize) return;
            string parent = Path.GetDirectoryName(outPath);
            if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent)) Directory.CreateDirectory(parent);

            fs.Position = partBase + ((long)startSector * SectorSize);
            byte[] buf = new byte[256 * 1024];
            long remaining = fileSize;
            using (FileStream outFs = new FileStream(outPath, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                while (remaining > 0)
                {
                    int toRead = (int)Math.Min(buf.Length, remaining);
                    int r = fs.Read(buf, 0, toRead);
                    if (r <= 0) break;
                    outFs.Write(buf, 0, r);
                    remaining -= r;
                }
            }
        }

        private static string SanitizeEntryName(string name)
        {
            char[] invalid = Path.GetInvalidFileNameChars();
            StringBuilder sb = new StringBuilder(name.Length);
            for (int i = 0; i < name.Length; i++)
            {
                char c = name[i];
                bool bad = false;
                for (int j = 0; j < invalid.Length; j++)
                {
                    if (c == invalid[j]) { bad = true; break; }
                }
                sb.Append(bad ? '_' : c);
            }
            return sb.ToString();
        }

        private static bool BytesMatch(byte[] buf, int offset, byte[] pattern)
        {
            if (offset < 0 || offset + pattern.Length > buf.Length) return false;
            for (int i = 0; i < pattern.Length; i++)
            {
                if (buf[offset + i] != pattern[i]) return false;
            }
            return true;
        }
    }
}
