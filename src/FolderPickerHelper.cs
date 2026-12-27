using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LiquidVault
{
    public class UiHostForm : Form
    {
        private readonly NotifyIcon _trayIcon;
        private readonly Action _onOpenRequested;
        private readonly Action _onExitRequested;
        private bool _allowExit = false;
        private bool _shownTrayHint = false;

        public UiHostForm(Action onOpenRequested, Action onExitRequested)
        {
            _onOpenRequested = onOpenRequested;
            _onExitRequested = onExitRequested;

            Text = "Biblioteca Tilt Games";
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.CenterScreen;
            Size = new Size(1280, 820);
            MinimumSize = new Size(920, 620);
            BackColor = Color.FromArgb(45, 45, 47);
            ShowInTaskbar = true;

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application;
            }
            catch
            {
                Icon = SystemIcons.Application;
            }

            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add("Abrir Biblioteca Tilt Games", null, delegate
            {
                ShowAndFocus();
                if (_onOpenRequested != null) _onOpenRequested();
            });
            menu.Items.Add("Testar Notificação de Troféu", null, delegate
            {
                TrophyOverlayManager.ShowTrophy(10, "Monitoramento Ativo!", "Biblioteca Tilt Games", "gold");
            });
            menu.Items.Add("Sair completamente", null, delegate
            {
                _allowExit = true;
                if (_onExitRequested != null) _onExitRequested();
                Close();
            });

            _trayIcon = new NotifyIcon();
            _trayIcon.Text = "Biblioteca Tilt Games";
            _trayIcon.Icon = Icon;
            _trayIcon.ContextMenuStrip = menu;
            _trayIcon.Visible = true;
            _trayIcon.DoubleClick += delegate
            {
                ShowAndFocus();
                if (_onOpenRequested != null) _onOpenRequested();
            };
        }

        [DllImport("user32.dll")]
        private static extern bool ReleaseCapture();

        [DllImport("user32.dll")]
        private static extern IntPtr SendMessage(IntPtr hWnd, int msg, IntPtr wParam, IntPtr lParam);

        private const int WM_NCHITTEST = 0x0084;
        private const int WM_NCLBUTTONDOWN = 0x00A1;
        private const int HTCAPTION = 2;
        private const int HTLEFT = 10;
        private const int HTRIGHT = 11;
        private const int HTTOP = 12;
        private const int HTTOPLEFT = 13;
        private const int HTTOPRIGHT = 14;
        private const int HTBOTTOM = 15;
        private const int HTBOTTOMLEFT = 16;
        private const int HTBOTTOMRIGHT = 17;

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                return cp;
            }
        }

        public void BeginWindowDrag()
        {
            if (IsDisposed) return;
            ReleaseCapture();
            SendMessage(Handle, WM_NCLBUTTONDOWN, (IntPtr)HTCAPTION, IntPtr.Zero);
        }

        public void MinimizeWindow()
        {
            if (IsDisposed) return;
            WindowState = FormWindowState.Minimized;
        }

        public void ToggleMaximizeRestore()
        {
            if (IsDisposed) return;
            if (WindowState == FormWindowState.Maximized)
            {
                WindowState = FormWindowState.Normal;
            }
            else
            {
                MaximizedBounds = Screen.FromHandle(Handle).WorkingArea;
                WindowState = FormWindowState.Maximized;
            }
        }

        public void CloseWindow()
        {
            if (IsDisposed) return;
            Close();
        }

        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg == WM_NCHITTEST && WindowState == FormWindowState.Normal)
            {
                int x = (short)(m.LParam.ToInt64() & 0xFFFF);
                int y = (short)((m.LParam.ToInt64() >> 16) & 0xFFFF);
                Point pt = PointToClient(new Point(x, y));
                const int grip = 6;
                bool left = pt.X <= grip;
                bool right = pt.X >= ClientSize.Width - grip;
                bool top = pt.Y <= grip;
                bool bottom = pt.Y >= ClientSize.Height - grip;
                if (top && left) m.Result = (IntPtr)HTTOPLEFT;
                else if (top && right) m.Result = (IntPtr)HTTOPRIGHT;
                else if (bottom && left) m.Result = (IntPtr)HTBOTTOMLEFT;
                else if (bottom && right) m.Result = (IntPtr)HTBOTTOMRIGHT;
                else if (left) m.Result = (IntPtr)HTLEFT;
                else if (right) m.Result = (IntPtr)HTRIGHT;
                else if (top) m.Result = (IntPtr)HTTOP;
                else if (bottom) m.Result = (IntPtr)HTBOTTOM;
            }
        }

        public void ShowAndFocus()
        {
            if (WindowState == FormWindowState.Minimized)
            {
                WindowState = FormWindowState.Normal;
            }
            Show();
            Activate();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_allowExit && e.CloseReason == CloseReason.UserClosing)
            {
                int choice = ShowCloseOrMinimizeDialog();
                if (choice == 1)
                {
                    // Minimize to tray (downloads & trophies continue in background)
                    e.Cancel = true;
                    Hide();
                    if (!_shownTrayHint && _trayIcon != null)
                    {
                        _shownTrayHint = true;
                        try
                        {
                            _trayIcon.ShowBalloonTip(3000, "Biblioteca Tilt Games", "Minimizado na bandeja! Downloads e conquistas continuam em segundo plano.", ToolTipIcon.Info);
                        }
                        catch { }
                    }
                    return;
                }
                if (choice == 2)
                {
                    // Exit completely
                    _allowExit = true;
                    if (_trayIcon != null)
                    {
                        try { _trayIcon.Visible = false; _trayIcon.Dispose(); } catch { }
                    }
                    if (_onExitRequested != null) _onExitRequested();
                    base.OnFormClosing(e);
                    return;
                }
                // Cancel
                e.Cancel = true;
                return;
            }
            if (_trayIcon != null)
            {
                try { _trayIcon.Visible = false; _trayIcon.Dispose(); } catch { }
            }
            base.OnFormClosing(e);
        }

        private int ShowCloseOrMinimizeDialog()
        {
            using (Form dlg = new Form())
            {
                dlg.Text = "Biblioteca Tilt Games";
                dlg.FormBorderStyle = FormBorderStyle.FixedDialog;
                dlg.StartPosition = FormStartPosition.CenterParent;
                dlg.MinimizeBox = false;
                dlg.MaximizeBox = false;
                dlg.ClientSize = new Size(440, 155);
                dlg.BackColor = Color.FromArgb(34, 36, 42);
                dlg.ForeColor = Color.White;
                dlg.TopMost = true;

                Label lbl = new Label();
                lbl.Text = "Deseja minimizar para a bandeja do Windows (downloads e conquistas continuam em segundo plano) ou fechar o aplicativo completamente?";
                lbl.Location = new Point(18, 18);
                lbl.Size = new Size(404, 62);
                lbl.Font = new Font("Segoe UI", 9.5f);
                dlg.Controls.Add(lbl);

                int result = 0;

                Button btnMin = new Button();
                btnMin.Text = "Minimizar (2º Plano)";
                btnMin.Location = new Point(18, 98);
                btnMin.Size = new Size(148, 34);
                btnMin.BackColor = Color.FromArgb(45, 130, 240);
                btnMin.ForeColor = Color.White;
                btnMin.FlatStyle = FlatStyle.Flat;
                btnMin.Click += delegate { result = 1; dlg.Close(); };
                dlg.Controls.Add(btnMin);

                Button btnExit = new Button();
                btnExit.Text = "Fechar Tudo";
                btnExit.Location = new Point(176, 98);
                btnExit.Size = new Size(122, 34);
                btnExit.BackColor = Color.FromArgb(190, 52, 52);
                btnExit.ForeColor = Color.White;
                btnExit.FlatStyle = FlatStyle.Flat;
                btnExit.Click += delegate { result = 2; dlg.Close(); };
                dlg.Controls.Add(btnExit);

                Button btnCancel = new Button();
                btnCancel.Text = "Cancelar";
                btnCancel.Location = new Point(308, 98);
                btnCancel.Size = new Size(112, 34);
                btnCancel.BackColor = Color.FromArgb(62, 65, 74);
                btnCancel.ForeColor = Color.White;
                btnCancel.FlatStyle = FlatStyle.Flat;
                btnCancel.Click += delegate { result = 0; dlg.Close(); };
                dlg.Controls.Add(btnCancel);

                dlg.AcceptButton = btnMin;
                dlg.CancelButton = btnCancel;
                dlg.ShowDialog(this);
                return result;
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _trayIcon != null)
            {
                _trayIcon.Visible = false;
                _trayIcon.Dispose();
            }
            base.Dispose(disposing);
        }
    }

    public static class FolderPickerHelper
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        public static string PickFolder(UiHostForm uiHost, string title, string initialPath)
        {
            string result = null;
            MethodInvoker action = delegate
            {
                using (Form owner = CreateTopMostOwner())
                {
                    owner.Show();
                    owner.Activate();
                    SetForegroundWindow(owner.Handle);

                    try
                    {
                        result = ShowModernFolderDialog(owner.Handle, title, initialPath);
                    }
                    catch
                    {
                        using (FolderBrowserDialog dlg = new FolderBrowserDialog())
                        {
                            dlg.Description = string.IsNullOrEmpty(title) ? "Selecionar pasta" : title;
                            dlg.ShowNewFolderButton = true;
                            if (!string.IsNullOrEmpty(initialPath) && Directory.Exists(initialPath))
                            {
                                dlg.SelectedPath = initialPath;
                            }
                            if (dlg.ShowDialog(owner) == DialogResult.OK)
                            {
                                result = dlg.SelectedPath;
                            }
                        }
                    }
                }
            };

            if (uiHost != null && uiHost.IsHandleCreated && uiHost.InvokeRequired)
            {
                uiHost.Invoke(action);
            }
            else
            {
                action();
            }

            return result;
        }

        public static string PickImage(UiHostForm uiHost, string title)
        {
            return PickFile(uiHost, string.IsNullOrEmpty(title) ? "Escolher imagem" : title, "Imagens|*.jpg;*.jpeg;*.png;*.webp");
        }

        public static string PickExecutable(UiHostForm uiHost, string title)
        {
            return PickFile(uiHost, string.IsNullOrEmpty(title) ? "Selecionar executavel do jogo" : title, "Executaveis e Atalhos|*.exe;*.lnk;*.bat;*.cmd|Todos os arquivos|*.*");
        }

        public static string PickOpenZipFile(UiHostForm uiHost, string title)
        {
            return PickFile(uiHost, string.IsNullOrEmpty(title) ? "Selecionar arquivo de backup (.zip)" : title, "Arquivo ZIP|*.zip");
        }

        public static string PickSupportFile(UiHostForm uiHost, string title, string filter)
        {
            return PickFile(uiHost, string.IsNullOrEmpty(title) ? "Selecionar arquivo" : title, string.IsNullOrEmpty(filter) ? "Todos os arquivos|*.*" : filter);
        }

        public static string PickSaveZipFile(UiHostForm uiHost, string title, string defaultFileName)
        {
            string result = null;
            MethodInvoker action = delegate
            {
                using (Form owner = CreateTopMostOwner())
                {
                    owner.Show();
                    owner.Activate();
                    SetForegroundWindow(owner.Handle);

                    using (SaveFileDialog dlg = new SaveFileDialog())
                    {
                        dlg.Title = string.IsNullOrEmpty(title) ? "Salvar backup" : title;
                        dlg.Filter = "Arquivo ZIP|*.zip";
                        dlg.DefaultExt = "zip";
                        if (!string.IsNullOrEmpty(defaultFileName))
                        {
                            dlg.FileName = defaultFileName;
                        }
                        if (dlg.ShowDialog(owner) == DialogResult.OK)
                        {
                            result = dlg.FileName;
                        }
                    }
                }
            };

            if (uiHost != null && uiHost.IsHandleCreated && uiHost.InvokeRequired)
            {
                uiHost.Invoke(action);
            }
            else
            {
                action();
            }

            return result;
        }

        private static string PickFile(UiHostForm uiHost, string title, string filter)
        {
            string result = null;
            MethodInvoker action = delegate
            {
                using (Form owner = CreateTopMostOwner())
                {
                    owner.Show();
                    owner.Activate();
                    SetForegroundWindow(owner.Handle);

                    using (OpenFileDialog dlg = new OpenFileDialog())
                    {
                        dlg.Title = title;
                        dlg.Filter = filter;
                        if (dlg.ShowDialog(owner) == DialogResult.OK)
                        {
                            result = dlg.FileName;
                        }
                    }
                }
            };

            if (uiHost != null && uiHost.IsHandleCreated && uiHost.InvokeRequired)
            {
                uiHost.Invoke(action);
            }
            else
            {
                action();
            }

            return result;
        }

        private static Form CreateTopMostOwner()
        {
            Form f = new Form();
            f.FormBorderStyle = FormBorderStyle.None;
            f.StartPosition = FormStartPosition.Manual;
            f.Location = new Point(-32000, -32000);
            f.Size = new Size(1, 1);
            f.ShowInTaskbar = false;
            f.TopMost = true;
            return f;
        }

        private static string ShowModernFolderDialog(IntPtr hwndOwner, string title, string initialPath)
        {
            IFileOpenDialog dialog = (IFileOpenDialog)new FileOpenDialogRCW();
            try
            {
                uint options;
                dialog.GetOptions(out options);
                options |= 0x00000020 | 0x00000040; // FOS_PICKFOLDERS | FOS_FORCEFILESYSTEM
                dialog.SetOptions(options);

                if (!string.IsNullOrEmpty(title))
                {
                    dialog.SetTitle(title);
                }

                if (!string.IsNullOrEmpty(initialPath) && Directory.Exists(initialPath))
                {
                    IShellItem item;
                    Guid shellItemGuid = typeof(IShellItem).GUID;
                    if (SHCreateItemFromParsingName(initialPath, IntPtr.Zero, ref shellItemGuid, out item) == 0 && item != null)
                    {
                        dialog.SetFolder(item);
                        Marshal.ReleaseComObject(item);
                    }
                }

                int hr = dialog.Show(hwndOwner);
                if (hr == 0)
                {
                    IShellItem result;
                    dialog.GetResult(out result);
                    if (result != null)
                    {
                        string path;
                        result.GetDisplayName(0x80058000, out path); // SIGDN_FILESYSPATH
                        Marshal.ReleaseComObject(result);
                        return path;
                    }
                }
                else if ((uint)hr == 0x800704C7) // ERROR_CANCELLED
                {
                    return null;
                }
                else
                {
                    throw Marshal.GetExceptionForHR(hr);
                }
                return null;
            }
            finally
            {
                Marshal.ReleaseComObject(dialog);
            }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

        [ComImport]
        [Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")]
        private class FileOpenDialogRCW { }

        [ComImport]
        [Guid("42f85136-db7e-439c-85f1-e4075d135fc8")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IFileOpenDialog
        {
            [PreserveSig] int Show(IntPtr hwndOwner);
            void SetFileTypes(uint cFileTypes, IntPtr rgFilterSpec);
            void SetFileTypeIndex(uint iFileType);
            void GetFileTypeIndex(out uint piFileType);
            void Advise(IntPtr pfde, out uint pdwCookie);
            void Unadvise(uint dwCookie);
            void SetOptions(uint fos);
            void GetOptions(out uint pfos);
            void SetDefaultFolder(IShellItem psi);
            void SetFolder(IShellItem psi);
            void GetFolder(out IShellItem ppsi);
            void GetCurrentSelection(out IShellItem ppsi);
            void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string pszName);
            void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string pszTitle);
            void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string pszText);
            void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string pszLabel);
            void GetResult(out IShellItem ppsi);
            void AddPlace(IShellItem psi, int fdap);
            void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string pszDefaultExtension);
            void Close(int hr);
            void SetClientGuid(ref Guid guid);
            void ClearClientData();
            void SetFilter(IntPtr pFilter);
        }

        [ComImport]
        [Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe")]
        [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItem
        {
            void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
            void GetParent(out IShellItem ppsi);
            void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string ppszName);
            void GetAttributes(uint sfgaoMask, out uint psfgaoAttribs);
            void Compare(IShellItem psi, uint hint, out int piOrder);
        }
    }
}
