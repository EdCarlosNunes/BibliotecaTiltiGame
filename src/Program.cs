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
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            int port = FindFreePort();
            string url = "http://127.0.0.1:" + port + "/";
            TorrentEngine engine = new TorrentEngine();

            UiHostForm uiHost = new UiHostForm(null, null);
            TrophyOverlayManager.Initialize(uiHost);
            ApiServer server = new ApiServer(port, engine, uiHost);
            server.Start();

            WebView2 webView = new WebView2();
            webView.Dock = DockStyle.Fill;
            webView.DefaultBackgroundColor = Color.FromArgb(20, 24, 34);
            uiHost.Controls.Add(webView);

            uiHost.Load += delegate
            {
                InitializeWebView(uiHost, webView, url);
            };

            try
            {
                Application.Run(uiHost);
            }
            finally
            {
                engine.Shutdown();
                server.Stop();
            }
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
