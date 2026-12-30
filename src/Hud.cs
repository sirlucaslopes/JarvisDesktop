// Desenho do painel (HUD) e a janela que fica atrás dos ícones da área de trabalho.
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace JarvisDesktop
{
    class Config
    {
        public string Mode = "widget";  // widget = janela fixa no fundo, à direita | papel = atrás dos ícones (não aparece no build 26300)
        public int Fps = 6;            // animação (1 a 30). Os números atualizam 1x por segundo.
        public Color Accent = Color.FromArgb(0, 229, 255);
        public bool ShowClaude = true;

        public static Config Load(string path)
        {
            var c = new Config();
            try
            {
                foreach (var raw in System.IO.File.ReadAllLines(path))
                {
                    string l = raw.Trim();
                    if (l.Length == 0 || l.StartsWith("#")) continue;
                    int e = l.IndexOf('='); if (e < 0) continue;
                    string k = l.Substring(0, e).Trim().ToLowerInvariant(), v = l.Substring(e + 1).Trim();
                    if (k == "modo") c.Mode = v.ToLowerInvariant();
                    else if (k == "fps") { int f; if (int.TryParse(v, out f)) c.Fps = Math.Max(1, Math.Min(30, f)); }
                    else if (k == "cor") { try { c.Accent = ColorTranslator.FromHtml(v); } catch { } }
                    else if (k == "claude") c.ShowClaude = v != "0" && v.ToLowerInvariant() != "nao" && v.ToLowerInvariant() != "não";
                }
            }
            catch { }
            return c;
        }
    }

    class HudForm : Form
    {
        public static bool Demo; // --demo: troca nomes (máquina, aparelhos, sessões) por genéricos, para prints públicos
        public static bool WidgetMode; // lido antes do construtor (CreateParams roda dentro do construtor base)
        readonly Config cfg;
        readonly Sensors sens;
        readonly ClaudeStats claude;
        readonly Timer frame = new Timer(), data = new Timer(), desk = new Timer();
        bool onTop;
        Bitmap staticLayer;
        IntPtr attachedTo = IntPtr.Zero;
        readonly DateTime t0 = DateTime.Now;
        float outPeak, inPeak;
        readonly float[] bars = new float[24];
        bool covered;
        int dataTick;

        // paleta
        Color C, Cdim, Cfaint;
        static readonly Color Bg = Color.FromArgb(3, 8, 15), Amber = Color.FromArgb(255, 183, 77), Red = Color.FromArgb(255, 82, 82), White = Color.FromArgb(225, 245, 255);
        Font fTiny, fSmall, fBody, fBig, fHuge, fClock, fMono;
        const float DW = 1920f, DH = 1080f; // espaço de desenho; escala para a tela

        public HudForm(Config c, Sensors s, ClaudeStats cl)
        {
            cfg = c; sens = s; claude = cl;
            C = cfg.Accent; Cdim = Color.FromArgb(110, C); Cfaint = Color.FromArgb(38, C);
            string fam = FontExists("Bahnschrift") ? "Bahnschrift" : "Segoe UI";
            fTiny = new Font(fam, 11f, GraphicsUnit.Pixel); fSmall = new Font(fam, 14f, GraphicsUnit.Pixel);
            fBody = new Font(fam, 18f, GraphicsUnit.Pixel); fBig = new Font(fam, 30f, FontStyle.Bold, GraphicsUnit.Pixel);
            fHuge = new Font(fam, 72f, FontStyle.Bold, GraphicsUnit.Pixel); fClock = new Font(fam, 56f, GraphicsUnit.Pixel);
            fMono = new Font("Consolas", 13f, GraphicsUnit.Pixel);

            FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; StartPosition = FormStartPosition.Manual;
            BackColor = Bg; DoubleBuffered = true; Text = "JarvisDesktop";
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);

            var scr = Screen.PrimaryScreen.Bounds;
            if (cfg.Mode == "widget")
            {
                var wa = Screen.PrimaryScreen.WorkingArea;
                int w = (int)(wa.Height * 0.70); // o painel da direita, em proporção
                Bounds = new Rectangle(wa.Right - w - 12, wa.Top + 12, w, wa.Height - 24);
            }
            else Bounds = scr;

            frame.Interval = 1000 / cfg.Fps; frame.Tick += delegate { Animate(); };
            data.Interval = 1000; data.Tick += delegate { OnData(); };
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x80 /*TOOLWINDOW*/ | 0x08000000 /*NOACTIVATE*/;
                if (WidgetMode) cp.ExStyle |= 0x20 /*TRANSPARENT: clique passa*/ | 0x80000 /*LAYERED*/;
                return cp;
            }
        }
        protected override bool ShowWithoutActivation { get { return true; } }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            if (cfg.Mode == "widget")
            {
                Win.SetLayeredWindowAttributes(Handle, 0, 235, 2); SendToBottom();
                // Win+D esconde janelas comuns: quando a área de trabalho fica em primeiro plano, o widget sobe; depois volta ao fundo
                desk.Interval = 300; desk.Tick += delegate { DeskWatch(); }; desk.Start();
            }
            else Attach();
            sens.Update(); OnData();
            frame.Start(); data.Start();
        }

        // ------------------------------------------------ fixa atrás dos ícones (mesma técnica dos apps de papel de parede)
        void Attach()
        {
            IntPtr progman = Win.FindWindow("Progman", null), r;
            Win.SendMessageTimeout(progman, 0x052C, new IntPtr(0xD), new IntPtr(1), 0, 1000, out r);
            Win.SendMessageTimeout(progman, 0x052C, IntPtr.Zero, IntPtr.Zero, 0, 1000, out r);

            IntPtr worker = Win.FindWindowEx(progman, IntPtr.Zero, "WorkerW", null);
            IntPtr defView = Win.FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
            IntPtr parent;
            if (worker != IntPtr.Zero && defView != IntPtr.Zero)
            {
                // Windows 11 24H2 em diante: tudo dentro do Progman; o painel vai entre os ícones e o papel de parede
                MakeChild();
                long ex = Win.GetWindowLongPtr(Handle, -20).ToInt64();
                Win.SetWindowLongPtr(Handle, -20, new IntPtr(ex | 0x80000));
                useUlw = true;
                Present(); // o 1º UpdateLayeredWindow tem de ser antes do SetParent; depois dele falha com erro 87
                string modoPai = Environment.GetEnvironmentVariable("JARVIS_PAI");
                if (modoPai == "topo")
                {
                    Win.SetParent(Handle, progman);
                    parent = progman;
                    Win.SetWindowPos(Handle, IntPtr.Zero, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                }
                else if (modoPai == "worker")
                {
                    Win.SetParent(Handle, worker);
                    parent = worker;
                }
                else
                {
                    // como os apps de papel de parede fazem no 24H2: filho do Progman, logo abaixo da camada dos ícones
                    Win.SetParent(Handle, progman);
                    parent = progman;
                    Win.SetWindowPos(Handle, defView, 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                    if (LastChild(progman) != worker) Win.SetWindowPos(worker, new IntPtr(1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010);
                }
            }
            else
            {
                IntPtr w = IntPtr.Zero;
                Win.EnumWindows(delegate (IntPtr h, IntPtr l)
                {
                    if (Win.FindWindowEx(h, IntPtr.Zero, "SHELLDLL_DefView", null) != IntPtr.Zero)
                        w = Win.FindWindowEx(IntPtr.Zero, h, "WorkerW", null);
                    return true;
                }, IntPtr.Zero);
                parent = w != IntPtr.Zero ? w : progman;
                MakeChild();
                Win.SetParent(Handle, parent);
            }
            Win.RECT pr; Win.GetWindowRect(parent, out pr);
            var scr = Screen.PrimaryScreen.Bounds;
            Win.SetWindowPos(Handle, IntPtr.Zero, scr.X - pr.Left, scr.Y - pr.Top, scr.Width, scr.Height, 0x0004 | 0x0010 | 0x0040);
            attachedTo = parent;
            if (useUlw) Present();
            Win.RECT me; Win.GetWindowRect(Handle, out me);
            Program.Note(string.Format("fixado em {0} ({1}); painel em {2},{3},{4},{5}; pai em {6},{7},{8},{9}; exstyle {10:X}",
                Win.ClassOf(parent), parent, me.Left, me.Top, me.Right, me.Bottom, pr.Left, pr.Top, pr.Right, pr.Bottom, Win.GetWindowLongPtr(Handle, -20).ToInt64()));
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr h, uint cmd);
        static IntPtr LastChild(IntPtr p) { IntPtr c = GetWindow(p, 5); return c == IntPtr.Zero ? c : GetWindow(c, 1); }

        // ---- entrega do quadro por UpdateLayeredWindow (necessário na área de trabalho do Windows 11 24H2+)
        bool useUlw;
        IntPtr memDC, dib, dibBits; Bitmap dibBmp; int dibW, dibH;

        void Present()
        {
            int w = ClientSize.Width, h = ClientSize.Height;
            if (w <= 0 || h <= 0) return;
            if (dibBmp == null || dibW != w || dibH != h)
            {
                FreeDib();
                var bi = new Win.BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
                memDC = Win.CreateCompatibleDC(IntPtr.Zero);
                dib = Win.CreateDIBSection(memDC, ref bi, 0, out dibBits, IntPtr.Zero, 0);
                Win.SelectObject(memDC, dib);
                dibBmp = new Bitmap(w, h, w * 4, System.Drawing.Imaging.PixelFormat.Format32bppPArgb, dibBits);
                dibW = w; dibH = h;
            }
            using (var g = Graphics.FromImage(dibBmp)) PaintAll(g);
            var size = new Win.SIZE { cx = w, cy = h }; var src = new Win.POINT();
            var blend = new Win.BLENDFUNCTION { BlendOp = 0, BlendFlags = 0, SourceConstantAlpha = 255, AlphaFormat = 1 };
            bool okUlw = Win.UpdateLayeredWindow(Handle, IntPtr.Zero, IntPtr.Zero, ref size, memDC, ref src, 0, ref blend, UlwFlags);
            if (okUlw) ulwOk++; else ulwFail++;
            if ((ulwOk + ulwFail) % 10 == 0) Program.Note("ulw ok/falha=" + ulwOk + "/" + ulwFail);
            if (!okUlw && !ulwErrLogged)
            {
                ulwErrLogged = true;
                Program.Note("UpdateLayeredWindow falhou, erro " + System.Runtime.InteropServices.Marshal.GetLastWin32Error() + " hwnd=" + Handle + " dc=" + memDC + " dib=" + dib + " bits=" + dibBits + " size=" + w + "x" + h + " ex=" + Win.GetWindowLongPtr(Handle, -20).ToInt64().ToString("X") + " st=" + Win.GetWindowLongPtr(Handle, -16).ToInt64().ToString("X"));
            }
        }
        bool ulwErrLogged; int ulwOk, ulwFail;
        static readonly uint UlwFlags = Environment.GetEnvironmentVariable("JARVIS_ULW") == "alpha" ? 2u : 4u; // 4 = ULW_OPAQUE (o painel é opaco)

        void FreeDib()
        {
            if (dibBmp != null) dibBmp.Dispose();
            if (dib != IntPtr.Zero) Win.DeleteObject(dib);
            if (memDC != IntPtr.Zero) Win.DeleteDC(memDC);
            dibBmp = null; dib = IntPtr.Zero; memDC = IntPtr.Zero;
        }

        void Redraw() { if (useUlw) Present(); else Invalidate(); }

        /// Janela filha de verdade (WS_CHILD em vez de WS_POPUP): sem isso o Windows 11 24H2 não compõe o painel.
        void MakeChild()
        {
            long st = Win.GetWindowLongPtr(Handle, -16).ToInt64();
            st = (st & ~0x80000000L & ~0x00C00000L & ~0x00040000L) | 0x40000000L | 0x10000000L; // -POPUP -CAPTION -THICKFRAME +CHILD +VISIBLE
            Win.SetWindowLongPtr(Handle, -16, new IntPtr(st));
        }

        void DeskWatch()
        {
            IntPtr fg = Win.GetForegroundWindow();
            string cls = fg == IntPtr.Zero ? "" : Win.ClassOf(fg);
            bool desktop = cls == "Progman" || cls == "WorkerW";
            if (desktop && !onTop) { Win.SetWindowPos(Handle, new IntPtr(-1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010 | 0x0040); onTop = true; Redraw(); }
            else if (!desktop && onTop && fg != Handle)
            {
                Win.SetWindowPos(Handle, new IntPtr(-2), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); // sai do "sempre visível"
                SendToBottom(); onTop = false;
            }
        }

        void SendToBottom() { Win.SetWindowPos(Handle, new IntPtr(1), 0, 0, 0, 0, 0x0001 | 0x0002 | 0x0010); }

        void OnData()
        {
            dataTick++;
            if (dataTick > 1) sens.Update();
            if (cfg.Mode != "widget" && dataTick % 5 == 0 && (attachedTo == IntPtr.Zero || !Win.IsWindow(attachedTo) || Win.GetParent(Handle) != attachedTo))
                Attach(); // o Explorer reiniciou
            if (cfg.Mode == "widget" && dataTick % 3 == 0 && !onTop) SendToBottom();
            bool was = covered;
            covered = DesktopCovered();
            if (was && !covered) { frame.Start(); Redraw(); } // a área de trabalho voltou a aparecer
            if (!was && covered) frame.Stop();                    // coberta: animação parada, quase zero de CPU
        }

        /// Se uma janela maximizada ou em tela cheia cobre a tela principal, a animação para (economia).
        bool DesktopCovered()
        {
            IntPtr fg = Win.GetForegroundWindow();
            if (fg == IntPtr.Zero || fg == Handle) return false;
            string cls = Win.ClassOf(fg);
            if (cls == "Progman" || cls == "WorkerW" || cls == "Shell_TrayWnd") return false;
            if (Win.IsIconic(fg)) return false;
            Win.RECT r; Win.GetWindowRect(fg, out r);
            var s = Screen.PrimaryScreen.Bounds;
            bool onPrimary = r.Left < s.Right - 50 && r.Right > s.Left + 50;
            return onPrimary && (Win.IsZoomed(fg) || (r.Left <= s.Left && r.Top <= s.Top && r.Right >= s.Right && r.Bottom >= s.Bottom));
        }

        public void Animate()
        {
            float op = sens.OutPeak(), ip = sens.InPeak();
            outPeak = Math.Max(op, outPeak * 0.80f); inPeak = Math.Max(ip, inPeak * 0.80f);
            for (int i = bars.Length - 1; i > 0; i--) bars[i] = bars[i - 1];
            bars[0] = outPeak;
            if (!covered) Redraw();
        }

        // ================================================================== desenho
        float S; float OX, OY; // escala e deslocamento

        protected override void OnPaint(PaintEventArgs e) { if (!useUlw) PaintAll(e.Graphics); }

        /// Foto do painel (para conferir o visual sem mexer na tela): JarvisDesktop.exe --foto arquivo.png
        public Bitmap Snapshot()
        {
            var b = new Bitmap(ClientSize.Width, ClientSize.Height);
            using (var g = Graphics.FromImage(b)) { Animate(); PaintAll(g); }
            return b;
        }

        int paints;
        void PaintAll(Graphics g)
        {
            paints++;
            if (paints == 1 || paints % 50 == 0) { Win.RECT me; Win.GetWindowRect(Handle, out me); Program.Note("desenho #" + paints + " cliente " + ClientSize + " janela " + me.Left + "," + me.Top + "," + me.Right + "," + me.Bottom + " visivel=" + Visible + " coberta=" + covered + " ulw ok/falha=" + ulwOk + "/" + ulwFail); }
            if (staticLayer == null || staticLayer.Width != ClientSize.Width || staticLayer.Height != ClientSize.Height) BuildStatic();
            g.CompositingQuality = CompositingQuality.HighSpeed;
            g.InterpolationMode = InterpolationMode.NearestNeighbor;
            g.DrawImageUnscaled(staticLayer, 0, 0);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAlias;
            g.TranslateTransform(OX, OY); g.ScaleTransform(S, S);
            try { if (cfg.Mode == "widget") DrawWidget(g); else DrawFull(g); } catch { }
        }

        void ComputeScale(float dw, float dh)
        {
            float w = ClientSize.Width, h = ClientSize.Height;
            S = Math.Min(w / dw, h / dh);
            OX = (w - dw * S) / 2f; OY = (h - dh * S) / 2f;
        }

        void BuildStatic()
        {
            if (staticLayer != null) staticLayer.Dispose();
            int w = Math.Max(1, ClientSize.Width), h = Math.Max(1, ClientSize.Height);
            staticLayer = new Bitmap(w, h, System.Drawing.Imaging.PixelFormat.Format32bppPArgb);
            using (var g = Graphics.FromImage(staticLayer))
            {
                g.Clear(Bg);
                g.SmoothingMode = SmoothingMode.AntiAlias;
                // brilho central suave
                using (var path = new GraphicsPath())
                {
                    path.AddEllipse(-w * 0.2f, -h * 0.3f, w * 1.4f, h * 1.6f);
                    using (var pb = new PathGradientBrush(path) { CenterColor = Color.FromArgb(14, 32, 52), SurroundColors = new[] { Bg }, CenterPoint = new PointF(w * 0.37f, h * 0.52f) })
                        g.FillRectangle(pb, 0, 0, w, h);
                }
                // grade de pontos
                using (var b = new SolidBrush(Color.FromArgb(22, C)))
                    for (int y = 12; y < h; y += 32) for (int x = 12 + ((y / 32) % 2) * 16; x < w; x += 32) g.FillRectangle(b, x, y, 2, 2);
                // linhas de varredura
                using (var p = new Pen(Color.FromArgb(7, 255, 255, 255)))
                    for (int y = 0; y < h; y += 3) g.DrawLine(p, 0, y, w, y);

                if (cfg.Mode == "widget") ComputeScale(720, 975); else ComputeScale(DW, DH);
                g.TranslateTransform(OX, OY); g.ScaleTransform(S, S);
                g.TextRenderingHint = TextRenderingHint.AntiAlias;
                if (cfg.Mode == "widget") StaticRight(g, 0, -50); else StaticFull(g);
            }
        }

        // ---------------- layout da tela inteira
        const float CX = 700, CY = 560; // centro do núcleo
        const float RX = 1160;          // coluna da direita

        void StaticFull(Graphics g)
        {
            using (var p = new Pen(Cdim, 1f)) { g.DrawLine(p, 250, 92, 1880, 92); g.DrawLine(p, 250, 92, 236, 106); }
            using (var b = new SolidBrush(Cdim))
            {
                g.DrawString("SISTEMA  //  " + (Demo ? "NOTEBOOK" : Environment.MachineName.ToUpperInvariant()), fSmall, b, 252, 66);
                g.DrawString("PAINEL DE MONITORAMENTO · TEMPO REAL", fTiny, b, 252, 98);
            }
            // anéis fixos do núcleo
            using (var p = new Pen(Cfaint, 1f))
            {
                g.DrawEllipse(p, CX - 330, CY - 330, 660, 660);
                g.DrawEllipse(p, CX - 135, CY - 135, 270, 270);
                for (int i = 0; i < 120; i++)
                {
                    double a = i * Math.PI / 60; float r1 = 318, r2 = i % 10 == 0 ? 300 : 310;
                    g.DrawLine(p, CX + (float)Math.Cos(a) * r1, CY + (float)Math.Sin(a) * r1, CX + (float)Math.Cos(a) * r2, CY + (float)Math.Sin(a) * r2);
                }
                g.DrawLine(p, CX - 360, CY, CX - 340, CY); g.DrawLine(p, CX + 340, CY, CX + 360, CY);
                g.DrawLine(p, CX, CY - 360, CX, CY - 340); g.DrawLine(p, CX, CY + 340, CX, CY + 360);
            }
            StaticRight(g, RX, 0);
            Card(g, 250, 912, 860, 108, "HISTÓRICO · 90 s");
        }

        void StaticRight(Graphics g, float x, float dy)
        {
            Card(g, x, 110 + dy, 720, 175, "GPU");
            Card(g, x, 300 + dy, 720, 118, "DISCO");
            Card(g, x, 433 + dy, 720, 150, "REDE");
            Card(g, x, 598 + dy, 720, 190, "ÁUDIO");
            Card(g, x, 803 + dy, 720, 217, "CLAUDE · USO LOCAL");
        }

        void Card(Graphics g, float x, float y, float w, float h, string title)
        {
            float c = 14;
            var pts = new[] { new PointF(x + c, y), new PointF(x + w, y), new PointF(x + w, y + h - c), new PointF(x + w - c, y + h), new PointF(x, y + h), new PointF(x, y + c) };
            using (var b = new SolidBrush(Color.FromArgb(150, 4, 14, 26))) g.FillPolygon(b, pts);
            using (var p = new Pen(Color.FromArgb(70, C), 1f)) g.DrawPolygon(p, pts);
            using (var p = new Pen(C, 2f)) { g.DrawLine(p, x + c, y, x + c + 60, y); g.DrawLine(p, x + w, y + h - c - 30, x + w, y + h - c); }
            using (var b = new SolidBrush(C)) g.FillRectangle(b, x + 16, y + 14, 4, 14);
            using (var b = new SolidBrush(Color.FromArgb(200, C))) g.DrawString(title, fSmall, b, x + 26, y + 12);
        }

        void DrawFull(Graphics g)
        {
            float t = (float)(DateTime.Now - t0).TotalSeconds;
            DrawHeader(g);
            DrawCore(g, t);
            DrawRight(g, RX, 0, t);
            DrawHistory(g, 250, 912, 860, 108);
        }

        void DrawWidget(Graphics g)
        {
            float t = (float)(DateTime.Now - t0).TotalSeconds;
            // no modo widget: CPU/RAM em barra no topo, depois os cartões
            using (var b = new SolidBrush(White)) g.DrawString(DateTime.Now.ToString("HH:mm"), fBig, b, 0, -8);
            Bar(g, 140, 0, 270, "CPU", sens.Cpu, string.Format("{0:0}%", sens.Cpu));
            Bar(g, 440, 0, 270, "RAM", sens.RamPct, string.Format("{0:0.0}/{1:0.0} GB", sens.RamUsedGB, sens.RamTotalGB));
            DrawRight(g, 0, -50, t);
        }

        void DrawHeader(Graphics g)
        {
            var now = DateTime.Now; var pt = new CultureInfo("pt-BR");
            var sfR = new StringFormat { Alignment = StringAlignment.Far };
            using (var b = new SolidBrush(White)) g.DrawString(now.ToString("HH:mm"), fClock, b, 1880, 14, sfR);
            using (var b = new SolidBrush(Cdim))
            {
                g.DrawString(now.ToString("ss"), fBody, b, 1880, 70, sfR);
                g.DrawString(now.ToString("dddd, d 'de' MMMM", pt).ToUpper(pt), fSmall, b, 1700, 72, sfR);
            }
            // estatísticas pequenas, canto superior esquerdo
            var up = TimeSpan.FromMilliseconds(Win.GetTickCount64());
            Stat(g, 252, 130, "LIGADO HÁ", string.Format("{0}d {1:00}h{2:00}", up.Days, up.Hours, up.Minutes));
            Stat(g, 252, 190, "PROCESSOS", sens.Procs.ToString());
            Stat(g, 252, 250, "THREADS", sens.Threads.ToString("N0", new CultureInfo("pt-BR")));
            Stat(g, 252, 310, "CPU", string.Format(new CultureInfo("pt-BR"), "{0:0.00} GHz", sens.CpuGhz));
        }

        void Stat(Graphics g, float x, float y, string label, string val)
        {
            using (var b = new SolidBrush(Cdim)) g.DrawString(label, fTiny, b, x, y);
            using (var b = new SolidBrush(White)) g.DrawString(val, fBody, b, x, y + 14);
            using (var p = new Pen(Cfaint)) g.DrawLine(p, x, y + 42, x + 110, y + 42);
        }

        void DrawCore(Graphics g, float t)
        {
            double gpu = 0; foreach (var x in sens.Gpus) gpu = Math.Max(gpu, x.Util);
            // anéis decorativos girando
            using (var p = new Pen(Color.FromArgb(90, C), 2f) { DashPattern = new float[] { 12, 6 } })
                g.DrawArc(p, CX - 290, CY - 290, 580, 580, t * 6f, 250);
            using (var p = new Pen(Color.FromArgb(60, C), 6f))
            {
                for (int i = 0; i < 3; i++) g.DrawArc(p, CX - 345, CY - 345, 690, 690, -t * 9f + i * 120, 40);
            }
            using (var p = new Pen(Color.FromArgb(120, C), 1.5f) { DashPattern = new float[] { 2, 4 } })
                g.DrawArc(p, CX - 150, CY - 150, 300, 300, -t * 20f, 300);
            using (var p = new Pen(Color.FromArgb(70, C), 3f))
                for (int i = 0; i < 6; i++) g.DrawArc(p, CX - 120, CY - 120, 240, 240, t * 30f + i * 60, 22);

            Ring(g, 260, 20, sens.Cpu, "CPU");
            Ring(g, 222, 16, sens.RamPct, "RAM");
            Ring(g, 188, 12, gpu, "GPU");

            // centro
            var sf = new StringFormat { Alignment = StringAlignment.Center };
            using (var b = new SolidBrush(White)) g.DrawString(string.Format("{0:0}", sens.Cpu), fHuge, b, CX - 10, CY - 75, sf);
            using (var b = new SolidBrush(C)) g.DrawString("%", fBig, b, CX + 62, CY - 28);
            using (var b = new SolidBrush(Cdim)) g.DrawString("PROCESSADOR", fSmall, b, CX, CY + 12, sf);
            using (var b = new SolidBrush(White))
                g.DrawString(string.Format(new CultureInfo("pt-BR"), "RAM {0:0.0} / {1:0.0} GB", sens.RamUsedGB, sens.RamTotalGB), fSmall, b, CX, CY + 42, sf);
            using (var b = new SolidBrush(Cdim)) g.DrawString(string.Format("GPU {0:0}%", gpu), fSmall, b, CX, CY + 64, sf);

            // marcador girando com a CPU
            double a = (-90 + 330 * sens.Cpu / 100) * Math.PI / 180;
            using (var b = new SolidBrush(White)) g.FillEllipse(b, CX + (float)Math.Cos(a) * 260 - 4, CY + (float)Math.Sin(a) * 260 - 4, 8, 8);
        }

        void Ring(Graphics g, float r, float w, double pct, string label)
        {
            Color col = Level(pct);
            using (var p = new Pen(Color.FromArgb(30, col), w)) g.DrawArc(p, CX - r, CY - r, 2 * r, 2 * r, -90, 330);
            float sweep = (float)(Math.Max(0.5, Math.Min(100, pct)) * 3.3); // 330°: a abertura de 30° guarda o rótulo
            using (var p = new Pen(Color.FromArgb(220, col), w) { StartCap = LineCap.Flat, EndCap = LineCap.Flat })
                g.DrawArc(p, CX - r, CY - r, 2 * r, 2 * r, -90, sweep);
            using (var p = new Pen(Color.FromArgb(70, col), 1f)) { g.DrawEllipse(p, CX - r - w / 2 - 3, CY - r - w / 2 - 3, 2 * r + w + 6, 2 * r + w + 6); }
            using (var b = new SolidBrush(col))
                g.DrawString(label, fTiny, b, CX - 6, CY - r - 7, new StringFormat { Alignment = StringAlignment.Far });
        }

        Color Level(double pct) { return pct >= 90 ? Red : pct >= 70 ? Amber : C; }

        void DrawRight(Graphics g, float x, float dy, float t)
        {
            var pt = new CultureInfo("pt-BR");
            // ---- GPU
            float y = 110 + dy + 44;
            if (sens.Gpus.Count == 0) Txt(g, "GPU não encontrada", fBody, Cdim, x + 26, y);
            foreach (var gp in sens.Gpus)
            {
                bool integ = gp.Info.Integrated;
                double memUsed = integ ? gp.SharedUsed : gp.DedicatedUsed;
                double memTot = integ ? gp.Info.SharedBytes : gp.Info.DedicatedBytes;
                string mem = string.Format(pt, "{0} {1:0.0}/{2:0.0} GB", integ ? "compart." : "dedicada", memUsed / 1073741824.0, memTot / 1073741824.0);
                Txt(g, Short(gp.Info.Name, 34), fSmall, White, x + 26, y);
                Txt(g, mem, fTiny, Cdim, x + 300, y + 3);
                Meter(g, x + 26, y + 24, 520, 10, gp.Util);
                Txt(g, string.Format("{0:0}%", gp.Util), fBody, Level(gp.Util), x + 560, y + 12);
                Spark(g, gp.Hist, x + 610, y + 2, 90, 34, 100);
                y += 58;
                if (y > 110 + dy + 170) break;
            }

            // ---- DISCO
            y = 300 + dy + 42;
            Meter(g, x + 26, y + 8, 420, 10, sens.DiskActive);
            Txt(g, string.Format("{0:0}%", sens.DiskActive), fBig, Level(sens.DiskActive), x + 460, y - 8);
            Txt(g, "tempo ativo · disco " + sens.DiskName, fTiny, Cdim, x + 26, y + 26);
            Txt(g, string.Format("leitura {0}   gravação {1}", Bytes(sens.DiskRead), Bytes(sens.DiskWrite)), fSmall, White, x + 26, y + 46);
            Txt(g, string.Format(pt, "C: livre {0:0} de {1:0} GB", sens.DriveFreeGB, sens.DriveTotalGB), fSmall, Cdim, x + 300, y + 46);
            Spark(g, sens.HDisk, x + 560, y - 4, 140, 60, 100);

            // ---- REDE
            y = 433 + dy + 42;
            Txt(g, "▼ " + Rate(sens.NetRx), fBig, White, x + 26, y);
            Txt(g, "▲ " + Rate(sens.NetTx), fBody, C, x + 26, y + 40);
            Txt(g, Short(Demo ? "Wi-Fi" : sens.NetName, 40), fTiny, Cdim, x + 26, y + 68);
            float mx = Math.Max(Math.Max(sens.HRx.Max(), sens.HTx.Max()), 64 * 1024);
            Spark(g, sens.HRx, x + 300, y - 2, 400, 80, mx, White);
            Spark(g, sens.HTx, x + 300, y - 2, 400, 80, mx, C);

            // ---- ÁUDIO
            y = 598 + dy + 42;
            float vol = sens.Volume * 100;
            Txt(g, Short(Demo ? "Fones de ouvido Bluetooth" : sens.OutName, 44), fSmall, White, x + 26, y);
            float acx = x + 640, acy = y + 48, ar = 40;
            using (var p = new Pen(Color.FromArgb(40, C), 7f)) g.DrawArc(p, acx - ar, acy - ar, 2 * ar, 2 * ar, 135, 270);
            using (var p = new Pen(sens.Muted ? Red : C, 7f)) g.DrawArc(p, acx - ar, acy - ar, 2 * ar, 2 * ar, 135, Math.Max(1, 270 * vol / 100));
            var sfc = new StringFormat { Alignment = StringAlignment.Center };
            Txt(g, sens.Muted ? "MUDO" : string.Format("{0:0}", vol), sens.Muted ? fSmall : fBig, sens.Muted ? Red : White, acx, acy - (sens.Muted ? 9 : 19), sfc);
            Txt(g, "VOLUME", fTiny, Cdim, acx, acy + 30, sfc);
            // barras de nível (o som que está tocando)
            for (int i = 0; i < bars.Length; i++)
            {
                float v = Math.Min(1f, bars[bars.Length - 1 - i] * 1.4f); float bh = 4 + v * 46;
                using (var b = new SolidBrush(Color.FromArgb(60 + (int)(160 * v), C))) g.FillRectangle(b, x + 26 + i * 21, y + 74 - bh, 14, bh);
            }
            // microfone e câmera
            bool mic = sens.MicApp != null, cam = sens.CamApp != null;
            Dot(g, x + 32, y + 100, mic ? Red : Color.FromArgb(80, C), mic);
            Txt(g, mic ? "MICROFONE EM USO · " + (Demo ? "app" : sens.MicApp) : "microfone livre", fSmall, mic ? Red : Cdim, x + 44, y + 91);
            Txt(g, Short(Demo ? "Microfone" : sens.InName, 30), fTiny, Cdim, x + 330, y + 94);
            if (mic) Meter(g, x + 330, y + 112, 200, 5, Math.Min(100, inPeak * 140));
            Dot(g, x + 32, y + 124, cam ? Amber : Color.FromArgb(80, C), cam);
            Txt(g, cam ? "CÂMERA EM USO · " + (Demo ? "app" : sens.CamApp) : "câmera livre", fTiny, cam ? Amber : Cdim, x + 44, y + 117);

            // ---- CLAUDE
            y = 803 + dy + 42;
            var cs = claude.Snapshot;
            if (!cfg.ShowClaude) { Txt(g, "desligado (claude=0 no config.txt)", fSmall, Cdim, x + 26, y); return; }
            if (cs.Error != null) { Txt(g, cs.Error, fSmall, Amber, x + 26, y); return; }
            if (!cs.Ready) { Txt(g, "lendo os registros do Claude Code…", fSmall, Cdim, x + 26, y); return; }
            int busy = 0; foreach (var s in cs.Open) if (s.Busy) busy++;
            Txt(g, cs.Open.Count.ToString(), fBig, White, x + 26, y - 6);
            Txt(g, "sessões abertas", fTiny, Cdim, x + 26, y + 32);
            Txt(g, busy.ToString(), fBig, busy > 0 ? Amber : White, x + 150, y - 6);
            Txt(g, "trabalhando", fTiny, Cdim, x + 150, y + 32);
            Txt(g, cs.ActiveToday.ToString(), fBig, White, x + 260, y - 6);
            Txt(g, "conversas hoje", fTiny, Cdim, x + 260, y + 32);
            Txt(g, string.Format(pt, "{0}", cs.Replies5h), fBig, White, x + 400, y - 6);
            Txt(g, "respostas em 5 h", fTiny, Cdim, x + 400, y + 32);
            Txt(g, Tok(cs.Out5h), fBig, C, x + 560, y - 6);
            Txt(g, "tokens gerados 5 h", fTiny, Cdim, x + 560, y + 32);
            float ly = y + 56;
            for (int i = 0; i < cs.Open.Count && i < 3; i++)
            {
                var s = cs.Open[i];
                bool blink = s.Busy && ((int)(t * 2) % 2 == 0);
                Dot(g, x + 32, ly + 9, s.Busy ? Amber : Color.FromArgb(120, C), blink);
                Txt(g, Short(Demo ? "Projeto " + (char)('A' + i) : s.Name, 34) + (s.Busy ? "  · trabalhando" : "  · parada"), fSmall, s.Busy ? White : Cdim, x + 44, ly);
                ly += 22;
            }
            if (cs.Open.Count > 3) Txt(g, "+" + (cs.Open.Count - 3) + " outras", fTiny, Cdim, x + 44, ly + 2);
            Txt(g, string.Format(pt, "hoje: {0} respostas · {1} tokens", cs.RepliesToday, Tok(cs.OutToday)), fTiny, Cdim, x + 420, y + 60);
            if (cs.LastReply != DateTime.MinValue) Txt(g, "última resposta " + cs.LastReply.ToString("HH:mm"), fTiny, Cdim, x + 420, y + 78);
            Txt(g, "% do limite (5 h / semana) não fica salvo no PC: ver em claude.ai › Configurações › Uso", fTiny, Color.FromArgb(150, Amber), x + 26, 803 + dy + 192);
        }

        void DrawHistory(Graphics g, float x, float y, float w, float h)
        {
            float gx = x + 26, gy = y + 36, gw = w - 160, gh = h - 48;
            using (var p = new Pen(Cfaint)) { g.DrawLine(p, gx, gy + gh, gx + gw, gy + gh); g.DrawLine(p, gx, gy + gh / 2, gx + gw, gy + gh / 2); }
            Spark(g, sens.HRam, gx, gy, gw, gh, 100, Color.FromArgb(160, 129, 212, 250));
            Spark(g, sens.HGpu, gx, gy, gw, gh, 100, Color.FromArgb(200, 179, 136, 255));
            Spark(g, sens.HCpu, gx, gy, gw, gh, 100, C);
            float lx = x + w - 120;
            Legend(g, lx, y + 36, C, string.Format("CPU {0:0}%", sens.Cpu));
            Legend(g, lx, y + 56, Color.FromArgb(129, 212, 250), string.Format("RAM {0:0}%", sens.RamPct));
            double gpu = 0; foreach (var q in sens.Gpus) gpu = Math.Max(gpu, q.Util);
            Legend(g, lx, y + 76, Color.FromArgb(179, 136, 255), string.Format("GPU {0:0}%", gpu));
        }

        void Legend(Graphics g, float x, float y, Color c, string s)
        {
            using (var b = new SolidBrush(c)) g.FillRectangle(b, x, y + 6, 10, 3);
            Txt(g, s, fSmall, White, x + 16, y - 2);
        }

        void Bar(Graphics g, float x, float y, float w, string label, double pct, string val)
        {
            Txt(g, label, fTiny, Cdim, x, y);
            Txt(g, val, fSmall, White, x + w, y - 2, new StringFormat { Alignment = StringAlignment.Far });
            Meter(g, x, y + 20, w, 8, pct);
        }

        // ---------------- peças de desenho
        void Meter(Graphics g, float x, float y, float w, float h, double pct)
        {
            using (var b = new SolidBrush(Color.FromArgb(28, C))) g.FillRectangle(b, x, y, w, h);
            float v = (float)(w * Math.Max(0, Math.Min(100, pct)) / 100);
            Color col = Level(pct);
            if (v > 0) using (var b = new LinearGradientBrush(new RectangleF(x - 1, y, w + 2, h), Color.FromArgb(120, col), col, 0f)) g.FillRectangle(b, x, y, v, h);
            using (var p = new Pen(Color.FromArgb(25, 0, 0, 0))) for (float i = x + 10; i < x + w; i += 10) g.DrawLine(p, i, y, i, y + h);
        }

        void Spark(Graphics g, History hst, float x, float y, float w, float h, float max) { Spark(g, hst, x, y, w, h, max, C); }
        void Spark(Graphics g, History hst, float x, float y, float w, float h, float max, Color col)
        {
            int n = hst.V.Length; if (max <= 0) max = 1;
            var pts = new PointF[n + 2];
            for (int i = 0; i < n; i++) pts[i] = new PointF(x + w * i / (n - 1), y + h - h * Math.Min(1f, hst.At(i) / max));
            pts[n] = new PointF(x + w, y + h); pts[n + 1] = new PointF(x, y + h);
            using (var b = new SolidBrush(Color.FromArgb(28, col))) g.FillPolygon(b, pts);
            var line = new PointF[n]; Array.Copy(pts, line, n);
            using (var p = new Pen(col, 1.5f)) g.DrawLines(p, line);
        }

        void Dot(Graphics g, float x, float y, Color c, bool glow)
        {
            if (glow) using (var b = new SolidBrush(Color.FromArgb(60, c))) g.FillEllipse(b, x - 8, y - 8, 16, 16);
            using (var b = new SolidBrush(c)) g.FillEllipse(b, x - 4, y - 4, 8, 8);
        }

        void Txt(Graphics g, string s, Font f, Color c, float x, float y) { Txt(g, s, f, c, x, y, null); }
        void Txt(Graphics g, string s, Font f, Color c, float x, float y, StringFormat sf)
        {
            using (var b = new SolidBrush(c)) { if (sf != null) g.DrawString(s ?? "", f, b, x, y, sf); else g.DrawString(s ?? "", f, b, x, y); }
        }

        static string Short(string s, int n) { if (string.IsNullOrEmpty(s)) return ""; return s.Length <= n ? s : s.Substring(0, n - 1) + "…"; }

        static string Rate(double bytesPerSec)
        {
            var pt = new CultureInfo("pt-BR");
            double bits = bytesPerSec * 8; // a rede no Gerenciador de Tarefas é em bits
            if (bits >= 1e6) return string.Format(pt, "{0:0.0} Mbps", bits / 1e6);
            return string.Format(pt, "{0:0} Kbps", bits / 1e3);
        }

        static string Bytes(double b)
        {
            var pt = new CultureInfo("pt-BR");
            if (b >= 1048576) return string.Format(pt, "{0:0.0} MB/s", b / 1048576);
            return string.Format(pt, "{0:0} KB/s", b / 1024);
        }

        static string Tok(long n)
        {
            var pt = new CultureInfo("pt-BR");
            if (n >= 1000000) return string.Format(pt, "{0:0.0} mi", n / 1e6);
            if (n >= 1000) return string.Format(pt, "{0:0.0} mil", n / 1e3);
            return n.ToString();
        }

        static bool FontExists(string name)
        {
            using (var f = new Font(name, 10f)) return f.Name == name;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { frame.Dispose(); data.Dispose(); desk.Dispose(); if (staticLayer != null) staticLayer.Dispose(); FreeDib(); }
            base.Dispose(disposing);
        }
    }
}
