using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.IO.Compression;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TiltyInstaller
{
    static class InstallerProgram
    {
        [STAThread]
        static void Main()
        {
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.Run(new SetupForm());
        }
    }

    public class SetupForm : Form
    {
        private TextBox _pathBox;
        private CheckBox _chkDesktop;
        private CheckBox _chkStartMenu;
        private CheckBox _chkLaunchAfter;
        private ProgressBar _progress;
        private Label _statusLabel;
        private Button _btnInstall;
        private Button _btnCancel;
        private Button _btnBrowse;
        private bool _installing;
        private bool _completed;

        private readonly string _defaultInstallDir;

        public SetupForm()
        {
            string localPrograms = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "Programs",
                "Biblioteca Tilt Games"
            );
            _defaultInstallDir = localPrograms;

            Text = "Instalador — Biblioteca Tilt Games";
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(560, 415);
            BackColor = Color.FromArgb(20, 24, 34);
            ForeColor = Color.White;
            Font = new Font("Segoe UI", 9.5f, FontStyle.Regular);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch { }

            BuildUi();
        }

        private void BuildUi()
        {
            // Header banner
            Panel header = new Panel
            {
                Location = new Point(0, 0),
                Size = new Size(560, 96),
                BackColor = Color.FromArgb(14, 18, 28)
            };
            Controls.Add(header);

            PictureBox pic = new PictureBox
            {
                Location = new Point(22, 22),
                Size = new Size(52, 52),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.Transparent
            };
            try
            {
                Assembly asm = Assembly.GetExecutingAssembly();
                using (Stream s = asm.GetManifestResourceStream("TiltySetup.icon.png"))
                {
                    if (s != null) pic.Image = Image.FromStream(s);
                }
            }
            catch { }
            header.Controls.Add(pic);

            Label title = new Label
            {
                Text = "Biblioteca Tilt Games",
                Font = new Font("Segoe UI", 16f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(88, 20),
                AutoSize = true
            };
            header.Controls.Add(title);

            Label sub = new Label
            {
                Text = "Assistente de Instalação — Biblioteca, Downloads, Emuladores e Launcher PC",
                Font = new Font("Segoe UI", 9f, FontStyle.Regular),
                ForeColor = Color.FromArgb(165, 180, 205),
                Location = new Point(89, 53),
                AutoSize = true
            };
            header.Controls.Add(sub);

            Panel divider = new Panel
            {
                Location = new Point(0, 96),
                Size = new Size(560, 1),
                BackColor = Color.FromArgb(45, 58, 82)
            };
            Controls.Add(divider);

            // Body
            Label desc = new Label
            {
                Text = "Este assistente vai instalar o Biblioteca Tilt Games no seu computador.\n" +
                       "Após abrir, você poderá baixar emuladores (RetroArch, RPCS3, Xenia, PCSX2,\n" +
                       "DuckStation, PPSSPP), motor aria2, 7-Zip e jogos direto pelo app.",
                ForeColor = Color.FromArgb(215, 222, 238),
                Location = new Point(24, 114),
                Size = new Size(512, 56)
            };
            Controls.Add(desc);

            Label lblDir = new Label
            {
                Text = "Pasta de instalação:",
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold),
                ForeColor = Color.White,
                Location = new Point(24, 180),
                AutoSize = true
            };
            Controls.Add(lblDir);

            _pathBox = new TextBox
            {
                Text = _defaultInstallDir,
                Location = new Point(24, 206),
                Size = new Size(412, 27),
                BackColor = Color.FromArgb(30, 36, 50),
                ForeColor = Color.White,
                BorderStyle = BorderStyle.FixedSingle
            };
            Controls.Add(_pathBox);

            _btnBrowse = new Button
            {
                Text = "Procurar...",
                Location = new Point(444, 204),
                Size = new Size(92, 29),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(42, 50, 70),
                ForeColor = Color.White
            };
            _btnBrowse.FlatAppearance.BorderColor = Color.FromArgb(75, 90, 120);
            _btnBrowse.Click += delegate
            {
                using (FolderBrowserDialog fbd = new FolderBrowserDialog())
                {
                    fbd.Description = "Escolha a pasta para instalar o Biblioteca Torrent Tilty";
                    fbd.SelectedPath = _pathBox.Text;
                    if (fbd.ShowDialog(this) == DialogResult.OK)
                    {
                        _pathBox.Text = Path.Combine(fbd.SelectedPath, "Biblioteca Tilt Games");
                    }
                }
            };
            Controls.Add(_btnBrowse);

            _chkDesktop = new CheckBox
            {
                Text = "Criar atalho na Área de Trabalho",
                Checked = true,
                Location = new Point(24, 248),
                AutoSize = true,
                ForeColor = Color.FromArgb(220, 228, 242)
            };
            Controls.Add(_chkDesktop);

            _chkStartMenu = new CheckBox
            {
                Text = "Criar atalho no Menu Iniciar",
                Checked = true,
                Location = new Point(24, 274),
                AutoSize = true,
                ForeColor = Color.FromArgb(220, 228, 242)
            };
            Controls.Add(_chkStartMenu);

            _chkLaunchAfter = new CheckBox
            {
                Text = "Abrir Biblioteca Tilt Games ao concluir a instalação",
                Checked = true,
                Location = new Point(24, 300),
                AutoSize = true,
                ForeColor = Color.FromArgb(220, 228, 242)
            };
            Controls.Add(_chkLaunchAfter);

            _statusLabel = new Label
            {
                Text = "Pronto para instalar.",
                Location = new Point(24, 330),
                Size = new Size(512, 20),
                ForeColor = Color.FromArgb(145, 195, 255),
                Font = new Font("Segoe UI", 8.8f, FontStyle.Regular)
            };
            Controls.Add(_statusLabel);

            _progress = new ProgressBar
            {
                Location = new Point(24, 350),
                Size = new Size(512, 12),
                Minimum = 0,
                Maximum = 100,
                Value = 0
            };
            Controls.Add(_progress);

            _btnCancel = new Button
            {
                Text = "Cancelar",
                Location = new Point(328, 374),
                Size = new Size(96, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(36, 42, 58),
                ForeColor = Color.White
            };
            _btnCancel.FlatAppearance.BorderColor = Color.FromArgb(70, 82, 108);
            _btnCancel.Click += delegate { if (!_installing) Close(); };
            Controls.Add(_btnCancel);

            _btnInstall = new Button
            {
                Text = "Instalar Agora",
                Location = new Point(432, 374),
                Size = new Size(104, 30),
                FlatStyle = FlatStyle.Flat,
                BackColor = Color.FromArgb(10, 132, 255),
                ForeColor = Color.White,
                Font = new Font("Segoe UI", 9.5f, FontStyle.Bold)
            };
            _btnInstall.FlatAppearance.BorderSize = 0;
            _btnInstall.Click += OnInstallClick;
            Controls.Add(_btnInstall);
        }

        private void OnInstallClick(object sender, EventArgs e)
        {
            if (_completed)
            {
                Close();
                return;
            }
            if (_installing) return;

            string installDir = (_pathBox.Text ?? "").Trim();
            if (string.IsNullOrEmpty(installDir))
            {
                MessageBox.Show(this, "Escolha uma pasta de instalação válida.", "Aviso", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            _installing = true;
            _btnInstall.Enabled = false;
            _btnCancel.Enabled = false;
            _btnBrowse.Enabled = false;
            _pathBox.Enabled = false;
            bool createDesktop = _chkDesktop.Checked;
            bool createStartMenu = _chkStartMenu.Checked;
            bool launchAfter = _chkLaunchAfter.Checked;

            Thread t = new Thread((ThreadStart)delegate
            {
                try
                {
                    SetStatus("Preparando pasta de instalação...", 10);
                    if (!Directory.Exists(installDir)) Directory.CreateDirectory(installDir);

                    SetStatus("Extraindo arquivos do Biblioteca Tilt Games...", 25);
                    string tempZip = Path.Combine(Path.GetTempPath(), "tilty_payload_" + Guid.NewGuid().ToString("N") + ".zip");
                    try
                    {
                        Assembly asm = Assembly.GetExecutingAssembly();
                        using (Stream res = asm.GetManifestResourceStream("TiltySetup.payload.zip"))
                        {
                            if (res == null) throw new Exception("Pacote interno do instalador não encontrado.");
                            using (FileStream fs = new FileStream(tempZip, FileMode.Create, FileAccess.Write, FileShare.None))
                            {
                                res.CopyTo(fs);
                            }
                        }

                        using (ZipArchive arch = ZipFile.OpenRead(tempZip))
                        {
                            int total = Math.Max(1, arch.Entries.Count);
                            int done = 0;
                            string fullRoot = Path.GetFullPath(installDir);
                            foreach (ZipArchiveEntry entry in arch.Entries)
                            {
                                done++;
                                if (string.IsNullOrEmpty(entry.Name)) continue;
                                string outPath = Path.GetFullPath(Path.Combine(installDir, entry.FullName));
                                if (!outPath.StartsWith(fullRoot, StringComparison.OrdinalIgnoreCase)) continue;
                                string parent = Path.GetDirectoryName(outPath);
                                if (!string.IsNullOrEmpty(parent) && !Directory.Exists(parent))
                                    Directory.CreateDirectory(parent);
                                entry.ExtractToFile(outPath, true);
                                int pct = 30 + (int)((done * 45.0) / total);
                                SetStatus("Instalando: " + entry.Name, pct);
                            }
                        }
                    }
                    finally
                    {
                        try { if (File.Exists(tempZip)) File.Delete(tempZip); } catch { }
                    }

                    string exePath = Path.Combine(installDir, "BibliotecaTiltGames.exe");

                    // Auto-extract emulators.7z (next to Setup.exe or inside installDir) into <installDir>\emulators
                    string sideEmu7z = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "emulators.7z");
                    string installedEmu7z = Path.Combine(installDir, "emulators.7z");
                    string emu7zToExtract = File.Exists(installedEmu7z) ? installedEmu7z : (File.Exists(sideEmu7z) ? sideEmu7z : "");
                    string sevenZipExe = Path.Combine(installDir, "bin", "7z.exe");
                    if (!string.IsNullOrEmpty(emu7zToExtract) && File.Exists(sevenZipExe))
                    {
                        SetStatus("Descompactando emuladores (RetroArch, RPCS3, Xenia, DuckStation, PPSSPP)...", 68);
                        string emuDest = Path.Combine(installDir, "emulators");
                        if (!Directory.Exists(emuDest)) Directory.CreateDirectory(emuDest);
                        ProcessStartInfo szPsi = new ProcessStartInfo();
                        szPsi.FileName = sevenZipExe;
                        szPsi.Arguments = string.Format("x -y -o\"{0}\" \"{1}\"", emuDest, emu7zToExtract);
                        szPsi.CreateNoWindow = true;
                        szPsi.UseShellExecute = false;
                        szPsi.WindowStyle = ProcessWindowStyle.Hidden;
                        using (Process p = Process.Start(szPsi))
                        {
                            if (p != null) p.WaitForExit();
                        }
                        if (File.Exists(installedEmu7z))
                        {
                            try { File.Delete(installedEmu7z); } catch { }
                        }
                    }

                    string cachedUnlockPwd = null;
                    bool skippedProtectedPacks = false;

                    // Auto-extract covers.7z.001 or covers.7z (password-protected) into <installDir>\TiltyData
                    string sideCoversSplit = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "covers.7z.001");
                    string sideCoversSingle = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "covers.7z");
                    string coversToExtract = File.Exists(sideCoversSplit) ? sideCoversSplit : (File.Exists(sideCoversSingle) ? sideCoversSingle : "");
                    if (!string.IsNullOrEmpty(coversToExtract) && File.Exists(sevenZipExe))
                    {
                        string tiltyDataDest = Path.Combine(installDir, "TiltyData");
                        if (!Directory.Exists(tiltyDataDest)) Directory.CreateDirectory(tiltyDataDest);

                        while (true)
                        {
                            string pwd = cachedUnlockPwd != null ? cachedUnlockPwd : PromptForGamesPassword();
                            if (pwd == null)
                            {
                                skippedProtectedPacks = true;
                                SetStatus("Instalando sem o pacote de capas/jogos (sem senha)...", 73);
                                break;
                            }

                            SetStatus("Desbloqueando e instalando pacote de capas pré-salvas...", 73);
                            ProcessStartInfo cPsi = new ProcessStartInfo();
                            cPsi.FileName = sevenZipExe;
                            cPsi.Arguments = string.Format("x -y -p\"{0}\" -o\"{1}\" \"{2}\"", pwd.Replace("\"", "\\\""), tiltyDataDest, coversToExtract);
                            cPsi.CreateNoWindow = true;
                            cPsi.UseShellExecute = false;
                            cPsi.WindowStyle = ProcessWindowStyle.Hidden;
                            int exitCode = -1;
                            using (Process p = Process.Start(cPsi))
                            {
                                if (p != null)
                                {
                                    p.WaitForExit();
                                    exitCode = p.ExitCode;
                                }
                            }
                            if (exitCode == 0)
                            {
                                cachedUnlockPwd = pwd;
                                FlattenNestedCoversFolder(tiltyDataDest);
                                break;
                            }
                            cachedUnlockPwd = null;
                            MessageBox.Show(this, "Senha incorreta! Tente novamente para desbloquear as capas e jogos.", "Senha Inválida", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }

                    // Auto-extract Jogos.7z.001 (password-protected), Jogos.zip.001, or Jogos.zip
                    string installedJogosZip = Path.Combine(installDir, "Jogos.zip");
                    string sideJogosZip = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Jogos.zip");
                    string sideJogos7zSplit = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Jogos.7z.001");
                    string sideJogosZipSplit = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "Jogos.zip.001");
                    string jogosZipToExtract = File.Exists(installedJogosZip) ? installedJogosZip : (File.Exists(sideJogosZip) ? sideJogosZip : "");
                    if (!string.IsNullOrEmpty(jogosZipToExtract))
                    {
                        SetStatus("Descompactando biblioteca de Jogos...", 76);
                        string jogosDest = Path.Combine(installDir, "Jogos");
                        if (!Directory.Exists(jogosDest)) Directory.CreateDirectory(jogosDest);
                        using (ZipArchive jArch = ZipFile.OpenRead(jogosZipToExtract))
                        {
                            string fullJogosRoot = Path.GetFullPath(jogosDest);
                            foreach (ZipArchiveEntry jEntry in jArch.Entries)
                            {
                                if (string.IsNullOrEmpty(jEntry.Name)) continue;
                                string outJ = Path.GetFullPath(Path.Combine(jogosDest, jEntry.FullName));
                                if (!outJ.StartsWith(fullJogosRoot, StringComparison.OrdinalIgnoreCase)) continue;
                                string pJ = Path.GetDirectoryName(outJ);
                                if (!string.IsNullOrEmpty(pJ) && !Directory.Exists(pJ)) Directory.CreateDirectory(pJ);
                                jEntry.ExtractToFile(outJ, true);
                            }
                        }
                        if (File.Exists(installedJogosZip))
                        {
                            try { File.Delete(installedJogosZip); } catch { }
                        }
                        FlattenNestedJogosFolder(installDir);
                    }
                    else if (!skippedProtectedPacks && (File.Exists(sideJogos7zSplit) || File.Exists(sideJogosZipSplit)) && File.Exists(sevenZipExe))
                    {
                        string splitTarget = File.Exists(sideJogos7zSplit) ? sideJogos7zSplit : sideJogosZipSplit;
                        string jogosDest = Path.Combine(installDir, "Jogos");
                        if (!Directory.Exists(jogosDest)) Directory.CreateDirectory(jogosDest);

                        while (true)
                        {
                            string pwd = cachedUnlockPwd != null ? cachedUnlockPwd : PromptForGamesPassword();
                            if (pwd == null)
                            {
                                SetStatus("Instalando sem a pasta de jogos (sem senha)...", 78);
                                break;
                            }

                            SetStatus("Desbloqueando e extraindo biblioteca de Jogos...", 78);
                            ProcessStartInfo jPsi = new ProcessStartInfo();
                            jPsi.FileName = sevenZipExe;
                            jPsi.Arguments = string.Format("x -y -p\"{0}\" -o\"{1}\" \"{2}\"", pwd.Replace("\"", "\\\""), jogosDest, splitTarget);
                            jPsi.CreateNoWindow = true;
                            jPsi.UseShellExecute = false;
                            jPsi.WindowStyle = ProcessWindowStyle.Hidden;
                            int exitCode = -1;
                            using (Process p = Process.Start(jPsi))
                            {
                                if (p != null)
                                {
                                    p.WaitForExit();
                                    exitCode = p.ExitCode;
                                }
                            }
                            if (exitCode == 0)
                            {
                                cachedUnlockPwd = pwd;
                                FlattenNestedJogosFolder(installDir);
                                break;
                            }
                            cachedUnlockPwd = null;
                            MessageBox.Show(this, "Senha incorreta! Tente novamente para desbloquear a pasta de Jogos.", "Senha Inválida", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        }
                    }

                    SetStatus("Criando atalhos...", 88);
                    if (createDesktop)
                    {
                        string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Biblioteca Tilt Games.lnk");
                        CreateShortcut(lnk, exePath, installDir, "Biblioteca Tilt Games");
                    }
                    if (createStartMenu)
                    {
                        string lnk = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Biblioteca Tilt Games.lnk");
                        CreateShortcut(lnk, exePath, installDir, "Biblioteca Tilt Games");
                    }

                    SetStatus("Registrando em Aplicativos Instalados...", 95);
                    RegisterUninstaller(installDir, exePath);

                    if (!IsWebView2Installed())
                    {
                        BeginInvoke((MethodInvoker)delegate
                        {
                            DialogResult wvRes = MessageBox.Show(
                                this,
                                "O componente Microsoft Edge WebView2 Runtime não foi encontrado neste PC.\nDeseja abrir a página oficial da Microsoft para baixá-lo?",
                                "WebView2 Necessário",
                                MessageBoxButtons.YesNo,
                                MessageBoxIcon.Information
                            );
                            if (wvRes == DialogResult.Yes)
                            {
                                try { Process.Start(new ProcessStartInfo { FileName = "https://developer.microsoft.com/en-us/microsoft-edge/webview2/", UseShellExecute = true }); } catch { }
                            }
                        });
                    }

                    SetStatus("✓ Instalação concluída com sucesso!", 100);
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _installing = false;
                        _completed = true;
                        _btnInstall.Text = "Concluir";
                        _btnInstall.Enabled = true;
                        _btnInstall.BackColor = Color.FromArgb(48, 190, 90);
                        if (launchAfter && File.Exists(exePath))
                        {
                            try { Process.Start(new ProcessStartInfo { FileName = exePath, WorkingDirectory = installDir, UseShellExecute = true }); } catch { }
                            Close();
                        }
                    });
                }
                catch (Exception ex)
                {
                    BeginInvoke((MethodInvoker)delegate
                    {
                        _installing = false;
                        _btnInstall.Enabled = true;
                        _btnCancel.Enabled = true;
                        _btnBrowse.Enabled = true;
                        _pathBox.Enabled = true;
                        _statusLabel.Text = "Erro: " + ex.Message;
                        _statusLabel.ForeColor = Color.FromArgb(255, 130, 120);
                        MessageBox.Show(this, "Falha durante a instalação:\n\n" + ex.Message, "Erro", MessageBoxButtons.OK, MessageBoxIcon.Error);
                    });
                }
            });
            t.IsBackground = true;
            t.Start();
        }

        private static void FlattenNestedCoversFolder(string tiltyDataDest)
        {
            try
            {
                string nestedTilty = Path.Combine(tiltyDataDest, "TiltyData");
                if (Directory.Exists(nestedTilty))
                {
                    foreach (string sub in Directory.GetDirectories(nestedTilty))
                    {
                        string dest = Path.Combine(tiltyDataDest, Path.GetFileName(sub));
                        if (!Directory.Exists(dest)) Directory.Move(sub, dest);
                    }
                    if (Directory.GetFiles(nestedTilty).Length == 0 && Directory.GetDirectories(nestedTilty).Length == 0)
                    {
                        Directory.Delete(nestedTilty, false);
                    }
                }
            }
            catch { }
        }

        private static void FlattenNestedJogosFolder(string installDir)
        {
            try
            {
                string jogosDir = Path.Combine(installDir, "Jogos");
                string nestedDir = Path.Combine(jogosDir, "Jogos");
                if (!Directory.Exists(nestedDir)) return;

                foreach (string subDir in Directory.GetDirectories(nestedDir))
                {
                    string name = Path.GetFileName(subDir);
                    string target = Path.Combine(jogosDir, name);
                    if (!Directory.Exists(target))
                    {
                        Directory.Move(subDir, target);
                    }
                    else
                    {
                        MergeDirectory(subDir, target);
                    }
                }
                foreach (string file in Directory.GetFiles(nestedDir))
                {
                    string name = Path.GetFileName(file);
                    string target = Path.Combine(jogosDir, name);
                    if (File.Exists(target)) File.Delete(target);
                    File.Move(file, target);
                }
                try { Directory.Delete(nestedDir, true); } catch { }
            }
            catch { }
        }

        private static void MergeDirectory(string sourceDir, string targetDir)
        {
            if (!Directory.Exists(targetDir)) Directory.CreateDirectory(targetDir);
            foreach (string file in Directory.GetFiles(sourceDir))
            {
                string targetFile = Path.Combine(targetDir, Path.GetFileName(file));
                if (File.Exists(targetFile)) File.Delete(targetFile);
                File.Move(file, targetFile);
            }
            foreach (string subDir in Directory.GetDirectories(sourceDir))
            {
                MergeDirectory(subDir, Path.Combine(targetDir, Path.GetFileName(subDir)));
            }
        }

        private string PromptForGamesPassword()
        {
            string result = null;
            Invoke((MethodInvoker)delegate
            {
                using (Form dlg = new Form())
                {
                    dlg.Text = "Desbloquear Biblioteca de Jogos";
                    dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                    dlg.MaximizeBox = false;
                    dlg.MinimizeBox = false;
                    dlg.StartPosition = FormStartPosition.CenterParent;
                    dlg.ClientSize = new Size(440, 160);
                    dlg.BackColor = Color.FromArgb(22, 26, 38);
                    dlg.ForeColor = Color.White;
                    dlg.Font = new Font("Segoe UI", 9.5f);

                    Label lbl = new Label
                    {
                        Text = "Digite a senha para desbloquear e instalar a pasta de Jogos:",
                        Location = new Point(18, 18),
                        Size = new Size(404, 24)
                    };
                    dlg.Controls.Add(lbl);

                    TextBox tb = new TextBox
                    {
                        Location = new Point(18, 48),
                        Size = new Size(404, 27),
                        UseSystemPasswordChar = true,
                        BackColor = Color.FromArgb(32, 38, 54),
                        ForeColor = Color.White,
                        BorderStyle = BorderStyle.FixedSingle
                    };
                    dlg.Controls.Add(tb);

                    Button btnSkip = new Button
                    {
                        Text = "Não tenho a senha, instalar mesmo assim",
                        DialogResult = DialogResult.Cancel,
                        Location = new Point(18, 100),
                        Size = new Size(270, 32),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = Color.FromArgb(38, 44, 62),
                        ForeColor = Color.White
                    };
                    dlg.Controls.Add(btnSkip);

                    Button btnOk = new Button
                    {
                        Text = "Desbloquear",
                        DialogResult = DialogResult.OK,
                        Location = new Point(300, 100),
                        Size = new Size(122, 32),
                        FlatStyle = FlatStyle.Flat,
                        BackColor = Color.FromArgb(10, 132, 255),
                        ForeColor = Color.White
                    };
                    btnOk.FlatAppearance.BorderSize = 0;
                    dlg.Controls.Add(btnOk);
                    dlg.AcceptButton = btnOk;
                    dlg.CancelButton = btnSkip;

                    if (dlg.ShowDialog(this) == DialogResult.OK)
                    {
                        result = tb.Text;
                    }
                }
            });
            return result;
        }

        private void SetStatus(string text, int pct)
        {
            if (IsDisposed) return;
            try
            {
                BeginInvoke((MethodInvoker)delegate
                {
                    _statusLabel.Text = text;
                    _progress.Value = Math.Max(0, Math.Min(100, pct));
                });
            }
            catch { }
        }

        private static void CreateShortcut(string lnkPath, string targetPath, string workingDir, string description)
        {
            try
            {
                Type t = Type.GetTypeFromProgID("WScript.Shell");
                object shell = Activator.CreateInstance(t);
                object shortcut = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { lnkPath });
                Type st = shortcut.GetType();
                st.InvokeMember("TargetPath", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath });
                st.InvokeMember("WorkingDirectory", BindingFlags.SetProperty, null, shortcut, new object[] { workingDir });
                st.InvokeMember("Description", BindingFlags.SetProperty, null, shortcut, new object[] { description });
                st.InvokeMember("IconLocation", BindingFlags.SetProperty, null, shortcut, new object[] { targetPath + ",0" });
                st.InvokeMember("Save", BindingFlags.InvokeMethod, null, shortcut, null);
                Marshal.FinalReleaseComObject(shortcut);
                Marshal.FinalReleaseComObject(shell);
            }
            catch { }
        }

        private static bool IsWebView2Installed()
        {
            string[] subKeys = new string[]
            {
                @"SOFTWARE\WOW6432Node\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}",
                @"SOFTWARE\Microsoft\EdgeUpdate\Clients\{F3017226-FE2A-4295-8BDF-00C3A9A7E4C5}"
            };
            for (int i = 0; i < subKeys.Length; i++)
            {
                try
                {
                    using (RegistryKey k = Registry.LocalMachine.OpenSubKey(subKeys[i]))
                    {
                        if (k != null && !string.IsNullOrEmpty(Convert.ToString(k.GetValue("pv")))) return true;
                    }
                }
                catch { }
                try
                {
                    using (RegistryKey k = Registry.CurrentUser.OpenSubKey(subKeys[i]))
                    {
                        if (k != null && !string.IsNullOrEmpty(Convert.ToString(k.GetValue("pv")))) return true;
                    }
                }
                catch { }
            }
            return false;
        }

        private static void RegisterUninstaller(string installDir, string exePath)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Uninstall\Biblioteca Tilt Games"))
                {
                    if (key == null) return;
                    key.SetValue("DisplayName", "Biblioteca Tilt Games");
                    key.SetValue("DisplayVersion", "2.0.0.0");
                    key.SetValue("Publisher", "EdCarlosNunes");
                    key.SetValue("InstallLocation", installDir);
                    key.SetValue("DisplayIcon", exePath);
                    key.SetValue("UninstallString", "explorer.exe \"" + installDir + "\"");
                    key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                    key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
                }
            }
            catch { }
        }
    }
}
