// JarvisDesktop: painel de monitoramento no fundo da tela (um único .exe, sem instalar nada).
using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace JarvisDesktop
{
    static class Program
    {
        [STAThread]
        static void Main(string[] args)
        {
            if (args.Length >= 2 && args[0] == "--foto") { HudForm.Demo = Array.IndexOf(args, "--demo") > 0; Foto(args[1]); return; }
            bool first;
            using (var mtx = new Mutex(true, "JarvisDesktop.SingleInstance", out first))
            {
                if (!first) return; // já está rodando
                Win.SetProcessDPIAware();
                try { Process.GetCurrentProcess().PriorityClass = ProcessPriorityClass.BelowNormal; } catch { }
                Application.EnableVisualStyles();
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate (object s, ThreadExceptionEventArgs e) { Log(e.Exception); };
                AppDomain.CurrentDomain.UnhandledException += delegate (object s, UnhandledExceptionEventArgs e) { Log(e.ExceptionObject as Exception); };

                string dir = AppDomain.CurrentDomain.BaseDirectory;
                string cfgPath = Path.Combine(dir, "config.txt");

                while (true)
                {
                    var cfg = Config.Load(cfgPath);
                    HudForm.WidgetMode = cfg.Mode == "widget";
                    var claude = new ClaudeStats();
                    if (cfg.ShowClaude) claude.Start();
                    bool restart = false;
                    using (var sens = new Sensors())
                    using (var form = new HudForm(cfg, sens, claude))
                    using (var tray = new NotifyIcon())
                    {
                        tray.Icon = MakeIcon(cfg.Accent);
                        tray.Text = "JarvisDesktop (painel)";
                        var menu = new ContextMenuStrip();
                        menu.Items.Add("Recarregar (lê o config.txt)", null, delegate { restart = true; form.Close(); });
                        menu.Items.Add("Abrir config.txt", null, delegate { try { Process.Start("notepad.exe", "\"" + cfgPath + "\""); } catch { } });
                        menu.Items.Add(new ToolStripSeparator());
                        menu.Items.Add("Desligar o painel", null, delegate { form.Close(); });
                        tray.ContextMenuStrip = menu;
                        tray.Visible = true;
                        Application.Run(form);
                        tray.Visible = false;
                    }
                    if (!restart) break;
                    GC.Collect();
                }
            }
        }

        static void Foto(string path)
        {
            Win.SetProcessDPIAware();
            var cfg = Config.Load(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "config.txt"));
            HudForm.WidgetMode = cfg.Mode == "widget";
            var claude = new ClaudeStats();
            var sw = Stopwatch.StartNew();
            if (cfg.ShowClaude) claude.RunOnce();
            Console.WriteLine("claude: " + sw.ElapsedMilliseconds + " ms");
            using (var sens = new Sensors())
            using (var form = new HudForm(cfg, sens, claude))
            {
                for (int i = 0; i < 3; i++) { Thread.Sleep(1000); sens.Update(); }
                var pc = Process.GetCurrentProcess(); var t0 = pc.TotalProcessorTime;
                for (int i = 0; i < 10; i++) { Thread.Sleep(1000); sens.Update(); }
                pc.Refresh(); Console.WriteLine("sensores, CPU por segundo: " + (pc.TotalProcessorTime - t0).TotalMilliseconds / 10 + " ms");
                t0 = pc.TotalProcessorTime; claude.RunOnce(); pc.Refresh();
                Console.WriteLine("claude, passada incremental: " + (pc.TotalProcessorTime - t0).TotalMilliseconds + " ms");
                sw.Restart();
                using (var b = form.Snapshot()) b.Save(path);
                Console.WriteLine("primeiro quadro: " + sw.ElapsedMilliseconds + " ms");
                sw.Restart();
                for (int i = 0; i < 20; i++) using (var b = form.Snapshot()) { }
                Console.WriteLine("quadro medio: " + sw.ElapsedMilliseconds / 20.0 + " ms");
            }
        }

        public static void Note(string s)
        {
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "painel.log"), DateTime.Now.ToString("s") + " " + s + Environment.NewLine); } catch { }
        }

        public static void Log(Exception e)
        {
            try { File.AppendAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "erros.log"), DateTime.Now.ToString("s") + " " + e + Environment.NewLine); } catch { }
        }

        static Icon MakeIcon(Color c)
        {
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
                using (var p = new Pen(c, 3f)) g.DrawEllipse(p, 3, 3, 26, 26);
                using (var b = new SolidBrush(c)) g.FillEllipse(b, 11, 11, 10, 10);
                return Icon.FromHandle(bmp.GetHicon());
            }
        }
    }
}
