using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Management;
using System.Threading.Tasks;

namespace TitanMon
{
    /// <summary>CPU and memory used by Titan Monitor itself, and by its window's WebView2 processes.</summary>
    sealed class Footprint
    {
        readonly Process _self = Process.GetCurrentProcess();
        TimeSpan _cpu;
        DateTime _at = DateTime.MinValue, _webAt = DateTime.MinValue;
        double? _cpuPercent, _mem, _web;
        bool _webBusy;

        public void Tick(bool window)
        {
            var now = DateTime.UtcNow;
            if ((now - _at).TotalSeconds >= 5)
            {
                _self.Refresh();
                var cpu = _self.TotalProcessorTime;
                if (_at != DateTime.MinValue)
                    _cpuPercent = (cpu - _cpu).TotalMilliseconds / (now - _at).TotalMilliseconds / Environment.ProcessorCount * 100;
                _cpu = cpu;
                _at = now;
                _mem = _self.PrivateMemorySize64 / 1048576.0;
            }
            if (!window) { _web = null; return; }
            if (!_webBusy && (now - _webAt).TotalSeconds >= 15)
            {
                _webAt = now;
                _webBusy = true;
                Task.Run(() =>
                {
                    try { _web = WebViewMemory(_self.Id); }
                    catch { _web = null; }
                    finally { _webBusy = false; }
                });
            }
        }

        public object Export() => new Dictionary<string, object>
        {
            ["cpu"] = Json.R(_cpuPercent, 2), ["mem"] = Json.R(_mem, 0), ["web"] = Json.R(_web, 0),
        };

        // Private memory of the msedgewebview2 processes started by this app (the browser process
        // and its renderer, GPU and utility children).
        static double? WebViewMemory(int pid)
        {
            var procs = new List<(int id, int parent)>();
            using (var q = new ManagementObjectSearcher("SELECT ProcessId, ParentProcessId FROM Win32_Process WHERE Name = 'msedgewebview2.exe'"))
                foreach (ManagementObject o in q.Get())
                    using (o) procs.Add((Convert.ToInt32(o["ProcessId"]), Convert.ToInt32(o["ParentProcessId"])));

            var mine = new HashSet<int> { pid };
            bool grew = true;
            while (grew)
            {
                grew = false;
                foreach (var p in procs)
                    if (mine.Contains(p.parent) && mine.Add(p.id)) grew = true;
            }
            mine.Remove(pid);
            if (mine.Count == 0) return null;
            double total = 0;
            foreach (var id in mine)
            {
                try { using (var p = Process.GetProcessById(id)) total += p.PrivateMemorySize64; }
                catch { }
            }
            return total / 1048576.0;
        }
    }
}
