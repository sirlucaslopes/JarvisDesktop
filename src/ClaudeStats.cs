// Uso do Claude lido só dos arquivos locais do Claude Code (%USERPROFILE%\.claude).
// Os percentuais de limite (janela de 5 h e semanal) NÃO ficam gravados no PC; por isso não aparecem aqui.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace JarvisDesktop
{
    class ClaudeSession { public string Name; public bool Busy; }

    class ClaudeSnapshot
    {
        public List<ClaudeSession> Open = new List<ClaudeSession>();
        public int ActiveToday, RepliesToday, Replies5h;
        public long OutToday, Out5h;
        public DateTime LastReply;
        public bool Ready;
        public string Error;
    }

    class ClaudeStats
    {
        readonly string root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".claude");
        readonly Dictionary<string, long> offsets = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly Dictionary<string, long> stamps = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
        readonly HashSet<string> seen = new HashSet<string>();
        readonly List<KeyValuePair<DateTime, int>> replies = new List<KeyValuePair<DateTime, int>>();
        DateTime day = DateTime.Today;
        volatile ClaudeSnapshot snap = new ClaudeSnapshot();
        public ClaudeSnapshot Snapshot { get { return snap; } }
        public bool Available { get { return Directory.Exists(root); } }

        static readonly Regex rxId = new Regex("\"id\":\"(msg_[^\"]+)\"", RegexOptions.Compiled);
        static readonly Regex rxOut = new Regex("\"usage\":\\{[^{}]*?\"output_tokens\":(\\d+)", RegexOptions.Compiled);
        static readonly Regex rxTs = new Regex("\"timestamp\":\"([0-9T:.\\-]+Z?)\"", RegexOptions.Compiled | RegexOptions.RightToLeft);
        static readonly Regex rxPid = new Regex("\"pid\":(\\d+)"), rxStatus = new Regex("\"status\":\"(\\w+)\""),
                              rxName = new Regex("\"name\":\"((?:[^\"\\\\]|\\\\.)*)\""), rxCwd = new Regex("\"cwd\":\"((?:[^\"\\\\]|\\\\.)*)\"");

        public void Start()
        {
            var t = new Thread(Loop) { IsBackground = true, Priority = ThreadPriority.Lowest, Name = "claude" };
            t.Start();
        }

        void Loop()
        {
            while (true)
            {
                try { Pass(); } catch (Exception e) { var s = new ClaudeSnapshot { Error = e.Message }; snap = s; }
                Thread.Sleep(60000); // 1x por minuto basta
            }
        }

        public void RunOnce() { try { Pass(); } catch (Exception e) { snap = new ClaudeSnapshot { Error = e.Message }; } }

        void Pass()
        {
            var s = new ClaudeSnapshot();
            if (!Directory.Exists(root)) { s.Error = "pasta .claude não encontrada"; snap = s; return; }

            // sessões abertas: arquivos em .claude\sessions cujo processo ainda existe
            string sd = Path.Combine(root, "sessions");
            if (Directory.Exists(sd))
                foreach (var f in Directory.GetFiles(sd, "*.json"))
                {
                    string j; try { j = File.ReadAllText(f); } catch { continue; }
                    var mp = rxPid.Match(j); if (!mp.Success) continue;
                    if (!Alive(int.Parse(mp.Groups[1].Value))) continue;
                    var cs = new ClaudeSession();
                    var mn = rxName.Match(j); var mc = rxCwd.Match(j); var ms = rxStatus.Match(j);
                    cs.Name = mn.Success ? Unescape(mn.Groups[1].Value) : (mc.Success ? Path.GetFileName(Unescape(mc.Groups[1].Value).TrimEnd('\\')) : "sessão");
                    cs.Busy = ms.Success && ms.Groups[1].Value == "busy";
                    s.Open.Add(cs);
                }
            s.Open.Sort((a, b) => b.Busy.CompareTo(a.Busy));

            DateTime now = DateTime.Now;
            if (DateTime.Today != day) { day = DateTime.Today; seen.Clear(); }
            DateTime from = now.AddHours(-5) < DateTime.Today ? now.AddHours(-5) : DateTime.Today;

            string pd = Path.Combine(root, "projects");
            if (Directory.Exists(pd))
            {
                // FileInfo vindo da enumeração já traz data e tamanho (não abre cada arquivo)
                foreach (var fi in RecentFiles(pd, from))
                {
                    if (fi.LastWriteTime < from) continue;
                    string f = fi.FullName;
                    if (fi.LastWriteTime >= DateTime.Today && !f.Contains("\\subagents\\")) s.ActiveToday++;
                    // o tamanho da listagem pode estar atrasado em arquivos abertos: só usa como "mudou?"
                    long stamp = fi.Length ^ fi.LastWriteTimeUtc.Ticks, old;
                    if (stamps.TryGetValue(f, out old) && old == stamp) continue;
                    stamps[f] = stamp;
                    long off; offsets.TryGetValue(f, out off);
                    offsets[f] = ReadFrom(f, off, from);
                    Thread.Sleep(2);
                }
            }

            replies.RemoveAll(kv => kv.Key < from);
            DateTime h5 = now.AddHours(-5);
            foreach (var kv in replies)
            {
                if (kv.Key >= DateTime.Today) { s.RepliesToday++; s.OutToday += kv.Value; }
                if (kv.Key >= h5) { s.Replies5h++; s.Out5h += kv.Value; }
                if (kv.Key > s.LastReply) s.LastReply = kv.Key;
            }
            s.Ready = true;
            snap = s;
        }

        /// Conversas (projects\<projeto>\<id>.jsonl) e seus subagentes (<id>\subagents\*.jsonl) mexidas desde "from".
        /// Não desce nas milhares de pastas antigas: só nas das conversas recentes.
        static IEnumerable<FileInfo> RecentFiles(string pd, DateTime from)
        {
            foreach (var proj in new DirectoryInfo(pd).EnumerateDirectories())
            {
                foreach (var fi in proj.EnumerateFiles("*.jsonl", SearchOption.TopDirectoryOnly))
                {
                    if (fi.LastWriteTime < from) continue;
                    yield return fi;
                    var sub = new DirectoryInfo(Path.Combine(proj.FullName, Path.GetFileNameWithoutExtension(fi.Name), "subagents"));
                    if (!sub.Exists) continue;
                    foreach (var s in sub.EnumerateFiles("*.jsonl", SearchOption.TopDirectoryOnly)) yield return s;
                }
            }
        }

        /// Lê só o trecho novo do arquivo (linhas completas) e devolve o novo deslocamento.
        long ReadFrom(string path, long off, DateTime from)
        {
            using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16))
            {
                if (fs.Length < off) off = 0;       // arquivo foi reescrito
                if (fs.Length == off) return off;
                fs.Seek(off, SeekOrigin.Begin);
                var buf = new byte[1 << 20];
                var line = new MemoryStream();
                long pos = off, lastNl = off;
                int n;
                while ((n = fs.Read(buf, 0, buf.Length)) > 0)
                {
                    int start = 0;
                    for (int i = 0; i < n; i++)
                    {
                        if (buf[i] != (byte)'\n') continue;
                        line.Write(buf, start, i - start);
                        Line(line.GetBuffer(), (int)line.Length, from);
                        line.SetLength(0);
                        start = i + 1;
                        lastNl = pos + i + 1;
                    }
                    line.Write(buf, start, n - start);
                    pos += n;
                }
                return lastNl;
            }
        }

        static readonly byte[] mark = Encoding.ASCII.GetBytes("\"output_tokens\"");

        void Line(byte[] b, int len, DateTime from)
        {
            if (len < 100 || IndexOf(b, len, mark) < 0) return;
            string l = Encoding.UTF8.GetString(b, 0, len);
            if (l.IndexOf("\"role\":\"assistant\"", StringComparison.Ordinal) < 0) return;
            var mi = rxId.Match(l); var mo = rxOut.Match(l); var mt = rxTs.Match(l);
            if (!mi.Success || !mo.Success || !mt.Success) return;
            DateTime ts;
            if (!DateTime.TryParse(mt.Groups[1].Value, CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out ts)) return;
            ts = ts.ToLocalTime();
            if (ts < from) return;
            if (!seen.Add(mi.Groups[1].Value)) return; // a mesma resposta aparece em várias linhas
            replies.Add(new KeyValuePair<DateTime, int>(ts, int.Parse(mo.Groups[1].Value)));
        }

        static int IndexOf(byte[] b, int len, byte[] m)
        {
            int i = 0;
            while (true)
            {
                i = Array.IndexOf(b, m[0], i, len - i);
                if (i < 0 || i + m.Length > len) return -1;
                int k = 1; while (k < m.Length && b[i + k] == m[k]) k++;
                if (k == m.Length) return i;
                i++;
            }
        }

        static bool Alive(int pid)
        {
            try { var p = Process.GetProcessById(pid); bool ok = !p.HasExited; p.Dispose(); return ok; } catch { return false; }
        }

        static string Unescape(string s)
        {
            try { return Regex.Unescape(s); } catch { return s; }
        }
    }
}
