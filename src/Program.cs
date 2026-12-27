using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace LiquidVault
{
    static class Program
    {
        [STAThread]
        static void Main()
        {
            const string mutexName = "BibliotecaTiltGames_SingleInstance_Mutex";
            const string showEventName = "BibliotecaTiltGames_ShowWindow_Event";
            bool createdNew = false;
            using (Mutex singleMutex = new Mutex(true, mutexName, out createdNew))
            {
                if (!createdNew)
                {
                    try
                    {
                        using (EventWaitHandle ev = EventWaitHandle.OpenExisting(showEventName))
                        {
                            ev.Set();
                        }
                    }
                    catch { }
                    return;
                }

                EventWaitHandle showEvent = new EventWaitHandle(false, EventResetMode.AutoReset, showEventName);

                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);

                int port = FindFreePort();
                string url = "http://127.0.0.1:" + port + "/";
                TorrentEngine engine = new TorrentEngine();

                UiHostForm uiHost = new UiHostForm(null, null);
                TrophyOverlayManager.Initialize(uiHost);
                ApiServer server = new ApiServer(port, engine, uiHost);
                server.Start();

                Thread wakeThread = new Thread((ThreadStart)delegate
                {
                    while (true)
                    {
                        try
                        {
                            showEvent.WaitOne();
                            if (!uiHost.IsDisposed)
                            {
                                uiHost.BeginInvoke((MethodInvoker)delegate
                                {
                                    if (!uiHost.IsDisposed) uiHost.ShowAndFocus();
                                });
                            }
                        }
                        catch { break; }
                    }
                });
                wakeThread.IsBackground = true;
                wakeThread.Start();

            WebView2 webView = new WebView2();
            webView.Dock = DockStyle.Fill;
            webView.DefaultBackgroundColor = Color.FromArgb(45, 45, 47);
            uiHost.Controls.Add(webView);

            // Borderless 16:9 Splash Screen loading splash.html + assets/splash_tilt.mp4
            Form splashForm = new Form();
            splashForm.Text = "Biblioteca Tilt Games";
            splashForm.FormBorderStyle = FormBorderStyle.None;
            splashForm.StartPosition = FormStartPosition.CenterScreen;
            splashForm.Size = new Size(960, 540);
            splashForm.BackColor = Color.FromArgb(6, 11, 24);
            splashForm.TopMost = true;
            splashForm.ShowInTaskbar = true;
            try { splashForm.Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath) ?? SystemIcons.Application; } catch { }

            WebView2 splashView = new WebView2();
            splashView.Dock = DockStyle.Fill;
            splashView.DefaultBackgroundColor = Color.FromArgb(6, 11, 24);
            splashForm.Controls.Add(splashView);

            bool splashTransitioned = false;
            bool splashWebReady = false;

            Action<int, string, string> pushProgress = delegate(int pct, string status, string core)
            {
                if (splashForm.IsDisposed || splashTransitioned) return;
                try
                {
                    splashForm.BeginInvoke((MethodInvoker)delegate
                    {
                        if (splashForm.IsDisposed || splashTransitioned) return;
                        if (splashWebReady && splashView.CoreWebView2 != null)
                        {
                            string sEsc = (status ?? "").Replace("\\", "\\\\").Replace("'", "\\'");
                            string cEsc = (core ?? "").Replace("\\", "\\\\").Replace("'", "\\'");
                            splashView.CoreWebView2.ExecuteScriptAsync(
                                string.Format("if(window.setProgress) window.setProgress({0}, '{1}', '{2}');", pct, sEsc, cEsc)
                            );
                        }
                        if (pct >= 100 && !splashTransitioned)
                        {
                            splashTransitioned = true;
                            System.Windows.Forms.Timer fade = new System.Windows.Forms.Timer();
                            fade.Interval = 25;
                            fade.Tick += delegate
                            {
                                if (splashForm.IsDisposed) { fade.Stop(); fade.Dispose(); return; }
                                splashForm.Opacity = Math.Max(0.0, splashForm.Opacity - 0.12);
                                if (splashForm.Opacity <= 0.05)
                                {
                                    fade.Stop();
                                    fade.Dispose();
                                    uiHost.Show();
                                    uiHost.Activate();
                                    splashForm.Close();
                                }
                            };
                            fade.Start();
                        }
                    });
                }
                catch { }
            };

            uiHost.Load += delegate
            {
                InitializeWebView(uiHost, webView, url);
            };
            uiHost.FormClosed += delegate
            {
                Application.ExitThread();
            };

            server.OnBootProgress += pushProgress;

            splashForm.Load += delegate
            {
                InitializeSplashWebView(splashForm, splashView, url + "splash.html", delegate
                {
                    splashWebReady = true;
                    int p = server.LastBootPercent > 0 ? server.LastBootPercent : 15;
                    pushProgress(p, server.LastBootStatus ?? "Carregando biblioteca de jogos, núcleos e emuladores...", server.LastBootCore ?? "Inicializando...");
                });
            };

            // Hide main window until splash finishes (keeps Application.Run alive on splashForm -> uiHost)
            splashForm.Show();
            try
            {
                Application.Run(new ApplicationContext());
            }
            finally
            {
                try { showEvent.Dispose(); } catch { }
                engine.Shutdown();
                server.Stop();
            }
            }
        }

        private static void InitializeSplashWebView(Form splashForm, WebView2 splashView, string splashUrl, Action onReady)
        {
            try
            {
                string profileDir = Path.Combine(SettingsStore.GetDataDirectory(), "webview2_profile");
                if (!Directory.Exists(profileDir)) Directory.CreateDirectory(profileDir);

                CoreWebView2Environment.CreateAsync(null, profileDir, null).ContinueWith(delegate(Task<CoreWebView2Environment> t)
                {
                    if (splashForm.IsDisposed || t.IsFaulted || t.Result == null) return;
                    splashForm.BeginInvoke((MethodInvoker)delegate
                    {
                        if (splashForm.IsDisposed) return;
                        splashView.EnsureCoreWebView2Async(t.Result).ContinueWith(delegate(Task it)
                        {
                            if (splashForm.IsDisposed || it.IsFaulted) return;
                            splashForm.BeginInvoke((MethodInvoker)delegate
                            {
                                if (splashForm.IsDisposed || splashView.CoreWebView2 == null) return;
                                splashView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                                splashView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                                splashView.CoreWebView2.NavigationCompleted += delegate
                                {
                                    if (onReady != null) onReady();
                                };
                                splashView.CoreWebView2.Navigate(splashUrl);
                            });
                        });
                    });
                });
            }
            catch { }
        }

        private static void InitializeWebView(UiHostForm uiHost, WebView2 webView, string url)
        {
            try
            {
                string profileDir = Path.Combine(SettingsStore.GetDataDirectory(), "webview2_profile");
                if (!Directory.Exists(profileDir)) Directory.CreateDirectory(profileDir);

                Task<CoreWebView2Environment> envTask = CoreWebView2Environment.CreateAsync(null, profileDir, null);
                envTask.ContinueWith(delegate(Task<CoreWebView2Environment> t)
                {
                    if (uiHost.IsDisposed) return;
                    uiHost.BeginInvoke((MethodInvoker)delegate
                    {
                        if (uiHost.IsDisposed) return;
                        if (t.IsFaulted || t.Result == null)
                        {
                            FallbackToSystemBrowser(uiHost, url, t.Exception != null ? t.Exception.GetBaseException().Message : "WebView2 Runtime nao encontrado.");
                            return;
                        }
                        try
                        {
                            Task initTask = webView.EnsureCoreWebView2Async(t.Result);
                            initTask.ContinueWith(delegate(Task it)
                            {
                                if (uiHost.IsDisposed) return;
                                uiHost.BeginInvoke((MethodInvoker)delegate
                                {
                                    if (uiHost.IsDisposed) return;
                                    if (it.IsFaulted)
                                    {
                                        FallbackToSystemBrowser(uiHost, url, it.Exception != null ? it.Exception.GetBaseException().Message : "Falha ao iniciar WebView2.");
                                        return;
                                    }
                                    try
                                    {
                                        webView.CoreWebView2.Settings.IsStatusBarEnabled = false;
                                        webView.CoreWebView2.Settings.AreDefaultContextMenusEnabled = false;
                                        webView.CoreWebView2.Settings.IsWebMessageEnabled = true;
                                        webView.CoreWebView2.WebMessageReceived += delegate(object s, CoreWebView2WebMessageReceivedEventArgs ev)
                                        {
                                            try
                                            {
                                                string msg = ev.TryGetWebMessageAsString();
                                                if (msg == "win:drag") uiHost.BeginWindowDrag();
                                                else if (msg == "win:min") uiHost.MinimizeWindow();
                                                else if (msg == "win:max") uiHost.ToggleMaximizeRestore();
                                                else if (msg == "win:close") uiHost.CloseWindow();
                                            }
                                            catch { }
                                        };
                                        webView.CoreWebView2.NewWindowRequested += delegate(object s, CoreWebView2NewWindowRequestedEventArgs ev)
                                        {
                                            ev.Handled = true;
                                            if (!string.IsNullOrEmpty(ev.Uri))
                                            {
                                                try { Process.Start(new ProcessStartInfo { FileName = ev.Uri, UseShellExecute = true }); } catch { }
                                            }
                                        };
                                        webView.CoreWebView2.Navigate(url);
                                    }
                                    catch (Exception ex)
                                    {
                                        FallbackToSystemBrowser(uiHost, url, ex.Message);
                                    }
                                });
                            });
                        }
                        catch (Exception ex)
                        {
                            FallbackToSystemBrowser(uiHost, url, ex.Message);
                        }
                    });
                });
            }
            catch (Exception ex)
            {
                FallbackToSystemBrowser(uiHost, url, ex.Message);
            }
        }

        private static void FallbackToSystemBrowser(UiHostForm uiHost, string url, string err)
        {
            DialogResult res = MessageBox.Show(
                uiHost,
                "O componente WebView2 do Windows nao foi encontrado ou falhou ao iniciar:\n" + err +
                "\n\nDeseja abrir no navegador padrao enquanto isso?",
                "Biblioteca Tilt Games",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning
            );
            if (res == DialogResult.Yes)
            {
                try { Process.Start(new ProcessStartInfo { FileName = url, UseShellExecute = true }); } catch { }
            }
        }

        private static int FindFreePort()
        {
            TcpListener listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            int port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }
    }
}
