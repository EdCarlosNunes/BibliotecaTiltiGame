using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;

namespace LiquidVault
{
    public static class NszConverter
    {
        private static readonly object _nszLock = new object();

        public static string FindOrExtractNszExe()
        {
            lock (_nszLock)
            {
                string exeDir = AppDomain.CurrentDomain.BaseDirectory;
                string dataBin = Path.Combine(SettingsStore.GetDataDirectory(), "bin", "nsz");
                string[] directCandidates = new string[]
                {
                    Path.Combine(exeDir, "bin", "nsz", "nsz.exe"),
                    Path.Combine(exeDir, "bin", "nsz", "nsz_v4.6.1_win64_portable", "nsz.exe"),
                    Path.Combine(dataBin, "nsz.exe"),
                    Path.Combine(dataBin, "nsz_v4.6.1_win64_portable", "nsz.exe")
                };
                for (int i = 0; i < directCandidates.Length; i++)
                {
                    if (File.Exists(directCandidates[i])) return directCandidates[i];
                }

                string[] zipCandidates = new string[]
                {
                    Path.Combine(exeDir, "bin", "nsz_portable.zip"),
                    Path.Combine(exeDir, "nsz_portable.zip"),
                    Path.Combine(SettingsStore.GetDataDirectory(), "bin", "nsz_portable.zip")
                };
                for (int i = 0; i < zipCandidates.Length; i++)
                {
                    if (File.Exists(zipCandidates[i]))
                    {
                        if (!Directory.Exists(dataBin)) Directory.CreateDirectory(dataBin);
                        ZipFile.ExtractToDirectory(zipCandidates[i], dataBin);
                        string[] found = Directory.GetFiles(dataBin, "nsz.exe", SearchOption.AllDirectories);
                        if (found != null && found.Length > 0) return found[0];
                    }
                }
                return "";
            }
        }

        public static bool SyncSwitchKeys(string nszExePath)
        {
            string userProf = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string[] keySources = new string[]
            {
                Path.Combine(userProf, ".switch", "prod.keys"),
                Path.Combine(appData, "eglantine", "keys", "prod.keys"),
                Path.Combine(appData, "Ryujinx", "system", "prod.keys"),
                Path.Combine(appData, "yuzu", "keys", "prod.keys"),
                Path.Combine(appData, "eden", "keys", "prod.keys"),
                Path.Combine(appData, "sudachi", "keys", "prod.keys")
            };

            string foundProdKeys = "";
            for (int i = 0; i < keySources.Length; i++)
            {
                if (File.Exists(keySources[i]))
                {
                    foundProdKeys = keySources[i];
                    break;
                }
            }
            if (string.IsNullOrEmpty(foundProdKeys)) return false;

            try
            {
                string dotSwitch = Path.Combine(userProf, ".switch");
                if (!Directory.Exists(dotSwitch)) Directory.CreateDirectory(dotSwitch);
                string dstSwitch = Path.Combine(dotSwitch, "prod.keys");
                if (!string.Equals(Path.GetFullPath(foundProdKeys), Path.GetFullPath(dstSwitch), StringComparison.OrdinalIgnoreCase))
                {
                    File.Copy(foundProdKeys, dstSwitch, true);
                }
            }
            catch { }

            if (!string.IsNullOrEmpty(nszExePath))
            {
                try
                {
                    string nszDir = Path.GetDirectoryName(nszExePath) ?? "";
                    if (!string.IsNullOrEmpty(nszDir) && Directory.Exists(nszDir))
                    {
                        File.Copy(foundProdKeys, Path.Combine(nszDir, "keys.txt"), true);
                    }
                }
                catch { }
            }
            return true;
        }

        public static bool ConvertFile(string inputPath, bool deleteSourceAfter, out string outputPath, out string error)
        {
            return ConvertFile(inputPath, deleteSourceAfter, null, out outputPath, out error);
        }

        public static bool ConvertFile(string inputPath, bool deleteSourceAfter, Action<double> onProgress, out string outputPath, out string error)
        {
            outputPath = "";
            error = "";

            if (string.IsNullOrEmpty(inputPath) || !File.Exists(inputPath))
            {
                error = "Arquivo NSZ/XCZ nao encontrado.";
                return false;
            }

            string ext = (Path.GetExtension(inputPath) ?? "").ToLowerInvariant();
            if (ext != ".nsz" && ext != ".xcz")
            {
                error = "Apenas arquivos .nsz ou .xcz podem ser convertidos.";
                return false;
            }

            string nszExe = FindOrExtractNszExe();
            if (string.IsNullOrEmpty(nszExe) || !File.Exists(nszExe))
            {
                error = "Conversor NSZ (nsz.exe) nao encontrado na pasta bin\\ do app.";
                return false;
            }

            if (!SyncSwitchKeys(nszExe))
            {
                error = "prod.keys do Nintendo Switch nao encontrado. Suba seu prod.keys na aba Downloads > BIOS, Firmware e Product Keys.";
                return false;
            }

            string outDir = Path.GetDirectoryName(inputPath) ?? SettingsStore.GetDownloadsDirectoryFallback();
            string targetExt = ext == ".xcz" ? ".xci" : ".nsp";
            string expectedOut = Path.Combine(outDir, Path.GetFileNameWithoutExtension(inputPath) + targetExt);

            try
            {
                ProcessStartInfo psi = new ProcessStartInfo();
                psi.FileName = nszExe;
                psi.Arguments = string.Format("-D -o \"{0}\" \"{1}\"", outDir, inputPath);
                psi.WorkingDirectory = Path.GetDirectoryName(nszExe) ?? outDir;
                psi.CreateNoWindow = true;
                psi.UseShellExecute = false;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                psi.RedirectStandardOutput = true;
                psi.RedirectStandardError = true;

                string stdErr = "";
                string stdOut = "";
                long srcSize = 1;
                try { srcSize = Math.Max(1, new FileInfo(inputPath).Length); } catch { }

                using (Process p = Process.Start(psi))
                {
                    if (p == null)
                    {
                        error = "Nao foi possivel iniciar o conversor NSZ.";
                        return false;
                    }

                    // Poll output file growth while nsz.exe runs silently
                    while (!p.WaitForExit(350))
                    {
                        if (onProgress != null)
                        {
                            double pct = 10.0;
                            try
                            {
                                if (File.Exists(expectedOut))
                                {
                                    long outLen = new FileInfo(expectedOut).Length;
                                    pct = Math.Min(96.0, Math.Max(8.0, (outLen * 85.0) / srcSize));
                                }
                            }
                            catch { }
                            onProgress(pct);
                        }
                    }

                    stdOut = p.StandardOutput.ReadToEnd();
                    stdErr = p.StandardError.ReadToEnd();

                    if (p.ExitCode != 0 && !File.Exists(expectedOut))
                    {
                        string msg = !string.IsNullOrEmpty(stdErr) ? stdErr.Trim() : stdOut.Trim();
                        error = string.IsNullOrEmpty(msg) ? ("Falha na conversao NSZ (codigo " + p.ExitCode + ").") : msg;
                        return false;
                    }
                }

                if (!File.Exists(expectedOut))
                {
                    error = "Conversao finalizada, mas o arquivo " + targetExt.ToUpperInvariant() + " nao foi gerado. Verifique se o prod.keys e compativel.";
                    return false;
                }

                if (onProgress != null) onProgress(100.0);
                outputPath = expectedOut;
                if (deleteSourceAfter)
                {
                    try { File.Delete(inputPath); } catch { }
                }
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static int AutoInstallUpdatesInFolder(string gameFolder, string emulatorExe)
        {
            return AutoInstallUpdatesInFolder(gameFolder, emulatorExe, "");
        }

        public static int AutoInstallUpdatesInFolder(string gameFolder, string emulatorExe, string baseGamePath)
        {
            if (string.IsNullOrEmpty(gameFolder) || !Directory.Exists(gameFolder) || string.IsNullOrEmpty(emulatorExe))
                return 0;

            string exeName = (Path.GetFileNameWithoutExtension(emulatorExe) ?? "").ToLowerInvariant();
            string emuName = "eglantine";
            if (exeName.Contains("yuzu")) emuName = "yuzu";
            else if (exeName.Contains("eden")) emuName = "eden";
            else if (exeName.Contains("citron")) emuName = "citron";
            else if (exeName.Contains("sudachi")) emuName = "sudachi";
            else if (!exeName.Contains("eglantine")) return 0;

            string emuDir = Path.GetDirectoryName(emulatorExe) ?? "";
            string appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            List<string> userRoots = new List<string>();
            if (!string.IsNullOrEmpty(emuDir) && Directory.Exists(Path.Combine(emuDir, "user")))
            {
                userRoots.Add(Path.Combine(emuDir, "user"));
            }
            userRoots.Add(Path.Combine(appData, emuName));

            string[] nspFiles = Directory.GetFiles(gameFolder, "*.nsp", SearchOption.AllDirectories);
            string fullBase = !string.IsNullOrEmpty(baseGamePath) ? Path.GetFullPath(baseGamePath) : "";
            int installed = 0;

            for (int i = 0; i < nspFiles.Length; i++)
            {
                string f = nspFiles[i];
                if (!string.IsNullOrEmpty(fullBase) && string.Equals(Path.GetFullPath(f), fullBase, StringComparison.OrdinalIgnoreCase))
                    continue;

                // Install any Update/DLC .nsp (or any secondary .nsp in the same game folder that isn't the base game)
                if (!LibraryScanner.IsSwitchUpdateOrDlc(f) && string.IsNullOrEmpty(fullBase))
                    continue;

                for (int r = 0; r < userRoots.Count; r++)
                {
                    try
                    {
                        string regDir = Path.Combine(userRoots[r], "nand", "user", "Contents", "registered");
                        string keysDir = Path.Combine(userRoots[r], "keys");
                        installed += InstallNspToYuzuNand(f, regDir, keysDir);
                    }
                    catch { }
                }
            }

            try
            {
                string logPath = Path.Combine(SettingsStore.GetDataDirectory(), "switch_launch.log");
                File.WriteAllText(logPath, string.Format(
                    "Time: {0}\r\nEmulator: {1}\r\nFolder: {2}\r\nBaseGame: {3}\r\nNspCount: {4}\r\nNcasInstalled: {5}\r\n",
                    DateTime.Now.ToString("s"), emulatorExe, gameFolder, fullBase, nspFiles.Length, installed));
            }
            catch { }

            return installed;
        }

        private static int InstallNspToYuzuNand(string nspPath, string registeredDir, string keysDir)
        {
            int count = 0;
            if (!File.Exists(nspPath)) return 0;
            if (!Directory.Exists(registeredDir)) Directory.CreateDirectory(registeredDir);

            using (FileStream fs = new FileStream(nspPath, FileMode.Open, FileAccess.Read, FileShare.Read))
            using (BinaryReader br = new BinaryReader(fs))
            {
                if (fs.Length < 16) return 0;
                byte[] magic = br.ReadBytes(4);
                if (magic[0] != 'P' || magic[1] != 'F' || magic[2] != 'S' || magic[3] != '0') return 0;

                uint fileCount = br.ReadUInt32();
                uint stringTableSize = br.ReadUInt32();
                br.ReadUInt32(); // reserved

                if (fileCount == 0 || fileCount > 512 || stringTableSize > 65536) return 0;

                ulong[] offsets = new ulong[fileCount];
                ulong[] sizes = new ulong[fileCount];
                uint[] strOffsets = new uint[fileCount];
                for (uint i = 0; i < fileCount; i++)
                {
                    offsets[i] = br.ReadUInt64();
                    sizes[i] = br.ReadUInt64();
                    strOffsets[i] = br.ReadUInt32();
                    br.ReadUInt32(); // reserved
                }

                byte[] strTable = br.ReadBytes((int)stringTableSize);
                long dataStart = fs.Position;

                byte[] buf = new byte[262144];
                for (uint i = 0; i < fileCount; i++)
                {
                    string entryName = ReadNullTerminatedAscii(strTable, (int)strOffsets[i]);

                    // Extract titlekey from .tik into keys\title.keys if present
                    if (entryName.EndsWith(".tik", StringComparison.OrdinalIgnoreCase) && sizes[i] >= 0x2C0 && !string.IsNullOrEmpty(keysDir))
                    {
                        try
                        {
                            fs.Position = dataStart + (long)offsets[i] + 0x180;
                            byte[] tkey = br.ReadBytes(16);
                            fs.Position = dataStart + (long)offsets[i] + 0x2A0;
                            byte[] rid = br.ReadBytes(16);
                            string ridHex = BitConverter.ToString(rid).Replace("-", "").ToLowerInvariant();
                            string keyHex = BitConverter.ToString(tkey).Replace("-", "").ToLowerInvariant();
                            if (!Directory.Exists(keysDir)) Directory.CreateDirectory(keysDir);
                            string tkFile = Path.Combine(keysDir, "title.keys");
                            string existing = File.Exists(tkFile) ? File.ReadAllText(tkFile) : "";
                            if (existing.IndexOf(ridHex, StringComparison.OrdinalIgnoreCase) < 0)
                            {
                                File.AppendAllText(tkFile, ridHex + "=" + keyHex + Environment.NewLine);
                            }
                        }
                        catch { }
                        continue;
                    }

                    if (!entryName.EndsWith(".nca", StringComparison.OrdinalIgnoreCase)) continue;

                    string hexPart = Path.GetFileNameWithoutExtension(entryName);
                    int dotIdx = hexPart.IndexOf('.');
                    if (dotIdx > 0) hexPart = hexPart.Substring(0, dotIdx);
                    if (hexPart.Length != 32) continue;

                    byte[] ncaId = HexToBytes(hexPart);
                    if (ncaId == null) continue;

                    byte[] hash;
                    using (SHA256 sha = SHA256.Create())
                    {
                        hash = sha.ComputeHash(ncaId);
                    }
                    string bucketDir = Path.Combine(registeredDir, string.Format("000000{0:X2}", hash[0]));
                    if (!Directory.Exists(bucketDir)) Directory.CreateDirectory(bucketDir);

                    bool isCnmt = entryName.EndsWith(".cnmt.nca", StringComparison.OrdinalIgnoreCase);
                    string destNca = Path.Combine(bucketDir, hexPart.ToUpperInvariant() + (isCnmt ? ".cnmt.nca" : ".nca"));
                    long ncaSize = (long)sizes[i];
                    if (File.Exists(destNca) && new FileInfo(destNca).Length == ncaSize)
                    {
                        continue;
                    }

                    fs.Position = dataStart + (long)offsets[i];
                    using (FileStream outFs = new FileStream(destNca, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        long remaining = ncaSize;
                        while (remaining > 0)
                        {
                            int toRead = (int)Math.Min(buf.Length, remaining);
                            int r = fs.Read(buf, 0, toRead);
                            if (r <= 0) break;
                            outFs.Write(buf, 0, r);
                            remaining -= r;
                        }
                    }
                    count++;
                }
            }
            return count;
        }

        private static string ReadNullTerminatedAscii(byte[] buf, int offset)
        {
            if (offset < 0 || offset >= buf.Length) return "";
            int end = offset;
            while (end < buf.Length && buf[end] != 0) end++;
            return Encoding.ASCII.GetString(buf, offset, end - offset);
        }

        private static byte[] HexToBytes(string hex)
        {
            if (string.IsNullOrEmpty(hex) || hex.Length % 2 != 0) return null;
            byte[] bytes = new byte[hex.Length / 2];
            for (int i = 0; i < bytes.Length; i++)
            {
                try { bytes[i] = Convert.ToByte(hex.Substring(i * 2, 2), 16); }
                catch { return null; }
            }
            return bytes;
        }
    }
}
