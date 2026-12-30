// Coleta dos números: CPU, RAM, GPU, disco, rede, áudio, microfone/câmera.
// Os contadores são os mesmos que o Gerenciador de Tarefas usa.
using System;
using System.Collections.Generic;
using System.IO;
using Microsoft.Win32;

namespace JarvisDesktop
{
    class History
    {
        public readonly float[] V; int pos;
        public History(int n) { V = new float[n]; }
        public void Push(float v) { V[pos] = v; pos = (pos + 1) % V.Length; }
        public float At(int i) { return V[(pos + i) % V.Length]; } // 0 = mais antigo
        public float Max() { float m = 0; foreach (var x in V) if (x > m) m = x; return m; }
    }

    class GpuState { public GpuAdapter Info; public double Util; public double DedicatedUsed, SharedUsed; public History Hist = new History(60); }

    class Sensors : IDisposable
    {
        readonly Pdh pdh = new Pdh();
        readonly IntPtr cCpu, cGpuEng, cGpuDed, cGpuShr, cDiskIdle, cDiskRd, cDiskWr, cNetRx, cNetTx, cProcs, cThreads, cFreq, cPerf;

        public double Cpu, CpuGhz;
        public double RamUsedGB, RamTotalGB, RamPct;
        public List<GpuState> Gpus = new List<GpuState>();
        public double DiskActive, DiskRead, DiskWrite;
        public string DiskName = "";
        public double DriveFreeGB, DriveTotalGB;
        public double NetRx, NetTx; public string NetName = "";
        public int Procs, Threads;
        public History HCpu = new History(90), HRam = new History(90), HGpu = new History(90), HRx = new History(60), HTx = new History(60), HDisk = new History(60);

        // áudio
        public string OutName = "", InName = "";
        public float Volume; public bool Muted;
        public string MicApp = null, CamApp = null;
        CoreAudio.Endpoint outEp, inEp;
        int tick;

        public Sensors()
        {
            cCpu = pdh.Add(@"\Processor Information(_Total)\% Processor Utility");
            cFreq = pdh.Add(@"\Processor Information(_Total)\Processor Frequency");
            cPerf = pdh.Add(@"\Processor Information(_Total)\% Processor Performance");
            cGpuEng = pdh.Add(@"\GPU Engine(*)\Utilization Percentage");
            cGpuDed = pdh.Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
            cGpuShr = pdh.Add(@"\GPU Adapter Memory(*)\Shared Usage");
            cDiskIdle = pdh.Add(@"\PhysicalDisk(*)\% Idle Time");
            cDiskRd = pdh.Add(@"\PhysicalDisk(_Total)\Disk Read Bytes/sec");
            cDiskWr = pdh.Add(@"\PhysicalDisk(_Total)\Disk Write Bytes/sec");
            cNetRx = pdh.Add(@"\Network Interface(*)\Bytes Received/sec");
            cNetTx = pdh.Add(@"\Network Interface(*)\Bytes Sent/sec");
            cProcs = pdh.Add(@"\System\Processes");
            cThreads = pdh.Add(@"\System\Threads");
            pdh.Collect();
            foreach (var a in Dxgi.List()) Gpus.Add(new GpuState { Info = a });
            // dedicada (NVIDIA) primeiro
            Gpus.Sort((x, y) => x.Info.Integrated.CompareTo(y.Info.Integrated));
            RefreshAudio(true);
        }

        public void Update()
        {
            tick++;
            pdh.Collect();

            Cpu = Math.Min(100, Math.Max(0, pdh.Value(cCpu)));
            CpuGhz = pdh.Value(cFreq) * pdh.Value(cPerf) / 100.0 / 1000.0;

            var m = new Win.MEMORYSTATUSEX(); m.dwLength = 64;
            if (Win.GlobalMemoryStatusEx(ref m))
            {
                RamTotalGB = m.ullTotalPhys / 1073741824.0;
                RamUsedGB = (m.ullTotalPhys - m.ullAvailPhys) / 1073741824.0;
                RamPct = 100.0 * RamUsedGB / RamTotalGB;
            }

            // GPU: como o Gerenciador de Tarefas -> por mecanismo soma os processos; a GPU = o mecanismo mais ocupado
            var eng = pdh.Array(cGpuEng);
            var perEngine = new Dictionary<string, double>();
            foreach (var kv in eng)
            {
                string n = kv.Key;
                int li = n.IndexOf("luid_"), pi = n.IndexOf("_phys"), ei = n.IndexOf("_eng_"), ti = n.IndexOf("_engtype");
                if (li < 0 || pi < li || ei < 0 || ti < ei) continue;
                string key = n.Substring(li, pi - li).ToUpperInvariant() + "|" + n.Substring(ei + 5, ti - ei - 5);
                double o; perEngine.TryGetValue(key, out o); perEngine[key] = o + kv.Value;
            }
            var ded = pdh.Array(cGpuDed); var shr = pdh.Array(cGpuShr);
            double gmax = 0;
            foreach (var g in Gpus)
            {
                double u = 0, dd = 0, ss = 0;
                foreach (var luid in g.Info.Luids)
                {
                    string L = luid.ToUpperInvariant();
                    foreach (var kv in perEngine) if (kv.Key.StartsWith(L + "|") && kv.Value > u) u = kv.Value;
                    foreach (var kv in ded) if (kv.Key.ToUpperInvariant().StartsWith(L)) dd = Math.Max(dd, kv.Value);
                    foreach (var kv in shr) if (kv.Key.ToUpperInvariant().StartsWith(L)) ss = Math.Max(ss, kv.Value);
                }
                g.Util = Math.Min(100, u);
                g.DedicatedUsed = dd; g.SharedUsed = ss;
                g.Hist.Push((float)g.Util);
                if (g.Util > gmax) gmax = g.Util;
            }

            // disco: "tempo ativo" = 100 - ociosidade, do disco mais ocupado
            var idle = pdh.Array(cDiskIdle);
            DiskActive = 0;
            foreach (var kv in idle)
            {
                if (kv.Key == "_Total") continue;
                double a = Math.Max(0, Math.Min(100, 100 - kv.Value));
                if (a >= DiskActive) { DiskActive = a; DiskName = kv.Key; }
            }
            DiskRead = pdh.Value(cDiskRd); DiskWrite = pdh.Value(cDiskWr);
            if (tick % 10 == 1)
            {
                try { var di = new DriveInfo("C"); DriveFreeGB = di.AvailableFreeSpace / 1073741824.0; DriveTotalGB = di.TotalSize / 1073741824.0; } catch { }
            }

            // rede: o adaptador com mais tráfego
            var rx = pdh.Array(cNetRx); var tx = pdh.Array(cNetTx);
            double best = -1; NetRx = 0; NetTx = 0;
            foreach (var kv in rx)
            {
                double t; tx.TryGetValue(kv.Key, out t);
                if (kv.Value + t > best) { best = kv.Value + t; NetRx = kv.Value; NetTx = t; if (best > 0 || NetName == "") NetName = kv.Key; }
            }

            Procs = (int)pdh.Value(cProcs); Threads = (int)pdh.Value(cThreads);

            HCpu.Push((float)Cpu); HRam.Push((float)RamPct); HGpu.Push((float)gmax);
            HRx.Push((float)NetRx); HTx.Push((float)NetTx); HDisk.Push((float)DiskActive);

            if (tick % 2 == 0) { RefreshAudio(false); MicApp = InUse("microphone"); CamApp = InUse("webcam"); }
            if (outEp != null) { Volume = outEp.Volume(); Muted = outEp.Muted(); }
        }

        void RefreshAudio(bool force)
        {
            string o = CoreAudio.DefaultId(0), i = CoreAudio.DefaultId(1);
            if (force || outEp == null || o != outEp.Id)
            {
                if (outEp != null) outEp.Release();
                outEp = o == null ? null : CoreAudio.Open(0);
                OutName = outEp != null ? (outEp.Name ?? "") : "sem saída de áudio";
            }
            if (force || inEp == null || i != inEp.Id)
            {
                if (inEp != null) inEp.Release();
                inEp = i == null ? null : CoreAudio.Open(1);
                InName = inEp != null ? (inEp.Name ?? "") : "sem microfone";
            }
        }

        public float OutPeak() { return outEp != null && !Muted ? outEp.Peak() : 0; }
        public float InPeak() { return inEp != null ? inEp.Peak() : 0; }

        /// Quem está usando o microfone/câmera agora (mesma fonte do ícone de privacidade do Windows).
        static string InUse(string cap)
        {
            string root = @"Software\Microsoft\Windows\CurrentVersion\CapabilityAccessManager\ConsentStore\" + cap;
            try
            {
                using (var k = Registry.CurrentUser.OpenSubKey(root))
                {
                    if (k == null) return null;
                    string r = Scan(k, false);
                    if (r != null) return r;
                    using (var np = k.OpenSubKey("NonPackaged")) if (np != null) return Scan(np, true);
                }
            }
            catch { }
            return null;
        }

        static string Scan(RegistryKey k, bool nonPackaged)
        {
            foreach (var n in k.GetSubKeyNames())
            {
                if (n == "NonPackaged") continue;
                using (var s = k.OpenSubKey(n))
                {
                    if (s == null) continue;
                    object st = s.GetValue("LastUsedTimeStart"), sp = s.GetValue("LastUsedTimeStop");
                    if (st is long && (long)st != 0 && sp is long && (long)sp == 0)
                    {
                        if (nonPackaged) { string f = n.Replace('#', '\\'); return Path.GetFileNameWithoutExtension(f); }
                        int u = n.IndexOf('_'); string p = u > 0 ? n.Substring(0, u) : n;
                        int d = p.LastIndexOf('.'); return d >= 0 ? p.Substring(d + 1) : p;
                    }
                }
            }
            return null;
        }

        public void Dispose()
        {
            pdh.Dispose();
            if (outEp != null) outEp.Release();
            if (inEp != null) inEp.Release();
        }
    }
}
