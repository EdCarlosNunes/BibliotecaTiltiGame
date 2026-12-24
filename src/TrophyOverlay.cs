using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Media;
using System.Threading;
using System.Windows.Forms;

namespace LiquidVault
{
    public class TrophyToastItem
    {
        public int Points;
        public string Title;
        public string GameTitle;
        public string Rarity;
    }

    public static class TrophyOverlayManager
    {
        private static Control _uiInvoker;
        private static readonly object _queueLock = new object();
        private static readonly Queue<TrophyToastItem> _queue = new Queue<TrophyToastItem>();
        private static bool _showing = false;

        public static void Initialize(Control uiInvoker)
        {
            _uiInvoker = uiInvoker;
        }

        public static void ShowTrophy(int points, string title, string gameTitle, string rarity)
        {
            TrophyToastItem item = new TrophyToastItem
            {
                Points = points,
                Title = title ?? "Conquista Desbloqueada",
                GameTitle = gameTitle ?? "",
                Rarity = rarity ?? "bronze"
            };

            lock (_queueLock)
            {
                _queue.Enqueue(item);
                if (_showing) return;
                _showing = true;
            }

            ProcessNext();
        }

        private static void ProcessNext()
        {
            TrophyToastItem next = null;
            lock (_queueLock)
            {
                if (_queue.Count == 0)
                {
                    _showing = false;
                    return;
                }
                next = _queue.Dequeue();
            }

            Control inv = _uiInvoker;
            if (inv == null || inv.IsDisposed || !inv.IsHandleCreated)
            {
                lock (_queueLock) { _showing = false; }
                return;
            }

            try
            {
                inv.BeginInvoke((MethodInvoker)delegate
                {
                    try
                    {
                        PlayTrophyChime();
                        TrophyToastForm form = new TrophyToastForm(next, delegate
                        {
                            ProcessNext();
                        });
                        form.Show();
                    }
                    catch
                    {
                        ProcessNext();
                    }
                });
            }
            catch
            {
                lock (_queueLock) { _showing = false; }
            }
        }

        private static void PlayTrophyChime()
        {
            ThreadPool.QueueUserWorkItem(delegate
            {
                try
                {
                    // Synthesize a clean, pleasant two-tone Xbox-style achievement chime in memory
                    int sampleRate = 22050;
                    double dur1 = 0.14;
                    double dur2 = 0.34;
                    int samples1 = (int)(sampleRate * dur1);
                    int samples2 = (int)(sampleRate * dur2);
                    int totalSamples = samples1 + samples2;
                    int dataBytes = totalSamples * 2;

                    using (MemoryStream ms = new MemoryStream())
                    using (BinaryWriter bw = new BinaryWriter(ms))
                    {
                        bw.Write(new char[] { 'R', 'I', 'F', 'F' });
                        bw.Write(36 + dataBytes);
                        bw.Write(new char[] { 'W', 'A', 'V', 'E' });
                        bw.Write(new char[] { 'f', 'm', 't', ' ' });
                        bw.Write(16);
                        bw.Write((short)1);
                        bw.Write((short)1);
                        bw.Write(sampleRate);
                        bw.Write(sampleRate * 2);
                        bw.Write((short)2);
                        bw.Write((short)16);
                        bw.Write(new char[] { 'd', 'a', 't', 'a' });
                        bw.Write(dataBytes);

                        for (int i = 0; i < totalSamples; i++)
                        {
                            double t;
                            double freq;
                            double env;
                            if (i < samples1)
                            {
                                t = (double)i / sampleRate;
                                freq = 659.25; // E5
                                env = Math.Sin(Math.PI * i / samples1);
                            }
                            else
                            {
                                int j = i - samples1;
                                t = (double)j / sampleRate;
                                freq = 987.77; // B5
                                env = Math.Exp(-4.5 * t) * Math.Min(1.0, j / 220.0);
                            }
                            double val = (Math.Sin(2.0 * Math.PI * freq * t) * 0.65 + Math.Sin(4.0 * Math.PI * freq * t) * 0.18) * env;
                            short sample = (short)(val * 9500);
                            bw.Write(sample);
                        }

                        ms.Position = 0;
                        using (SoundPlayer sp = new SoundPlayer(ms))
                        {
                            sp.PlaySync();
                        }
                    }
                }
                catch { }
            });
        }
    }

    internal class TrophyToastForm : Form
    {
        private readonly TrophyToastItem _item;
        private readonly Action _onFinished;
        private readonly System.Windows.Forms.Timer _animTimer;
        private int _phase = 0; // 0 = slide in, 1 = hold, 2 = slide out
        private int _ticks = 0;
        private int _targetY;
        private int _startY;

        public TrophyToastForm(TrophyToastItem item, Action onFinished)
        {
            _item = item;
            _onFinished = onFinished;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;

            int pillWidth = 420;
            int pillHeight = 76;
            Size = new Size(pillWidth, pillHeight);

            BackColor = Color.Magenta;
            TransparencyKey = Color.Magenta;

            Rectangle area = Screen.PrimaryScreen.WorkingArea;
            int x = area.Left + (area.Width - pillWidth) / 2;
            _startY = area.Top - pillHeight - 10;
            _targetY = area.Top + 22;
            Location = new Point(x, _startY);
            Opacity = 0.0;

            _animTimer = new System.Windows.Forms.Timer();
            _animTimer.Interval = 16;
            _animTimer.Tick += OnAnimTick;
            _animTimer.Start();
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE
                cp.ExStyle |= 0x00000080; // WS_EX_TOOLWINDOW
                cp.ExStyle |= 0x00000020; // WS_EX_TRANSPARENT
                cp.ExStyle |= 0x00000008; // WS_EX_TOPMOST
                return cp;
            }
        }

        private void OnAnimTick(object sender, EventArgs e)
        {
            _ticks++;
            if (_phase == 0)
            {
                double p = Math.Min(1.0, _ticks / 16.0);
                double ease = 1.0 - Math.Pow(1.0 - p, 3);
                Top = _startY + (int)((_targetY - _startY) * ease);
                Opacity = Math.Min(0.98, p);
                if (p >= 1.0)
                {
                    _phase = 1;
                    _ticks = 0;
                }
            }
            else if (_phase == 1)
            {
                if (_ticks >= 210) // ~3.4s hold
                {
                    _phase = 2;
                    _ticks = 0;
                }
            }
            else if (_phase == 2)
            {
                double p = Math.Min(1.0, _ticks / 16.0);
                double ease = p * p;
                Top = _targetY + (int)((_startY - _targetY) * ease);
                Opacity = Math.Max(0.0, 0.98 * (1.0 - p));
                if (p >= 1.0)
                {
                    _animTimer.Stop();
                    _animTimer.Dispose();
                    Close();
                    if (_onFinished != null) _onFinished();
                }
            }
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;

            g.Clear(Color.Magenta);

            int w = Width - 2;
            int h = Height - 2;
            int r = h / 2;

            // Main dark-blue pill body (Xbox style adapted to dark blue)
            using (GraphicsPath pillPath = CreateRoundedPill(1, 1, w, h, r))
            using (LinearGradientBrush bodyBrush = new LinearGradientBrush(
                new Rectangle(1, 1, w, h),
                Color.FromArgb(10, 62, 148),
                Color.FromArgb(7, 42, 108),
                LinearGradientMode.Horizontal))
            {
                g.FillPath(bodyBrush, pillPath);
                using (Pen borderPen = new Pen(Color.FromArgb(65, 145, 255), 1.5f))
                {
                    g.DrawPath(borderPen, pillPath);
                }
            }

            // Left lighter-blue circle badge for the trophy icon
            int circleDia = h;
            using (LinearGradientBrush circleBrush = new LinearGradientBrush(
                new Rectangle(1, 1, circleDia, circleDia),
                Color.FromArgb(56, 165, 255),
                Color.FromArgb(20, 118, 240),
                LinearGradientMode.Vertical))
            {
                g.FillEllipse(circleBrush, 1, 1, circleDia, circleDia);
                using (Pen circlePen = new Pen(Color.FromArgb(130, 200, 255), 1.5f))
                {
                    g.DrawEllipse(circlePen, 1, 1, circleDia, circleDia);
                }
            }

            // Draw crisp white Trophy cup inside the left circle
            DrawTrophyIcon(g, 1 + circleDia / 2, 1 + circleDia / 2);

            // Text area to the right of the circle
            int contentX = circleDia + 16;
            int contentW = w - contentX - 18;

            // Small white circle "G" badge (Xbox Gamerscore style)
            int badgeSize = 22;
            int badgeY = string.IsNullOrEmpty(_item.GameTitle) ? (h / 2 - badgeSize / 2) : 14;
            using (SolidBrush whiteBrush = new SolidBrush(Color.White))
            {
                g.FillEllipse(whiteBrush, contentX, badgeY, badgeSize, badgeSize);
            }
            using (Font gFont = new Font("Segoe UI", 10f, FontStyle.Bold))
            using (SolidBrush darkBlueBrush = new SolidBrush(Color.FromArgb(8, 48, 120)))
            {
                StringFormat sf = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
                g.DrawString("G", gFont, darkBlueBrush, new RectangleF(contentX, badgeY, badgeSize, badgeSize), sf);
            }

            // Main line: "10 - Nome da Conquista"
            string mainText = _item.Points + " - " + _item.Title;
            using (Font titleFont = new Font("Segoe UI", 11.5f, FontStyle.Bold))
            using (SolidBrush whiteBrush = new SolidBrush(Color.White))
            {
                StringFormat sfLeft = new StringFormat
                {
                    Alignment = StringAlignment.Near,
                    LineAlignment = StringAlignment.Center,
                    Trimming = StringTrimming.EllipsisCharacter,
                    FormatFlags = StringFormatFlags.NoWrap
                };
                g.DrawString(mainText, titleFont, whiteBrush, new RectangleF(contentX + badgeSize + 9, badgeY - 1, contentW - badgeSize - 9, badgeSize + 2), sfLeft);
            }

            // Subtitle: Game title
            if (!string.IsNullOrEmpty(_item.GameTitle))
            {
                using (Font subFont = new Font("Segoe UI", 8.8f, FontStyle.Regular))
                using (SolidBrush subBrush = new SolidBrush(Color.FromArgb(190, 222, 255)))
                {
                    StringFormat sfSub = new StringFormat
                    {
                        Alignment = StringAlignment.Near,
                        LineAlignment = StringAlignment.Near,
                        Trimming = StringTrimming.EllipsisCharacter,
                        FormatFlags = StringFormatFlags.NoWrap
                    };
                    g.DrawString(_item.GameTitle, subFont, subBrush, new RectangleF(contentX, badgeY + badgeSize + 5, contentW, 20), sfSub);
                }
            }
        }

        private static void DrawTrophyIcon(Graphics g, int cx, int cy)
        {
            using (SolidBrush white = new SolidBrush(Color.White))
            using (Pen whitePen = new Pen(Color.White, 2.4f))
            {
                // Cup body
                Point[] cup = new Point[]
                {
                    new Point(cx - 10, cy - 13),
                    new Point(cx + 10, cy - 13),
                    new Point(cx + 7, cy + 2),
                    new Point(cx - 7, cy + 2)
                };
                g.FillPolygon(white, cup);

                // Handles
                g.DrawArc(whitePen, cx - 16, cy - 11, 8, 10, 90, 180);
                g.DrawArc(whitePen, cx + 8, cy - 11, 8, 10, 270, 180);

                // Stem & base
                g.FillRectangle(white, cx - 2, cy + 2, 4, 7);
                g.FillRectangle(white, cx - 8, cy + 9, 16, 4);
                g.FillRectangle(white, cx - 10, cy + 12, 20, 3);
            }
        }

        private static GraphicsPath CreateRoundedPill(int x, int y, int width, int height, int radius)
        {
            GraphicsPath path = new GraphicsPath();
            int d = radius * 2;
            path.AddArc(x, y, d, d, 180, 90);
            path.AddArc(x + width - d, y, d, d, 270, 90);
            path.AddArc(x + width - d, y + height - d, d, d, 0, 90);
            path.AddArc(x, y + height - d, d, d, 90, 90);
            path.CloseFigure();
            return path;
        }
    }
}
