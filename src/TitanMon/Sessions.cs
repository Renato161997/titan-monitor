using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TitanMon
{
    public sealed class GameSession
    {
        public string Exe, Name;
        public DateTime Start, End;
        public double? CpuMax, CpuAvg, GpuMax, GpuAvg, HotMax, LiquidMax, LiquidAvg;
        public double? CpuPowerAvg, GpuPowerAvg, GpuPowerMax, CpuLoadAvg, GpuLoadAvg, PumpAvg, FansAvg;
        [System.Web.Script.Serialization.ScriptIgnore]
        public int Minutes => (int)Math.Round((End - Start).TotalMinutes);
    }

    /// <summary>
    /// Records a session while a game runs full screen: it starts after 60 s in the foreground and
    /// ends 20 s after the game leaves it. Sessions shorter than 3 minutes or with a mostly idle GPU
    /// (videos, slideshows) are dropped. Kept in %LocalAppData%\TitanMon\sessions.json.
    /// </summary>
    public sealed class SessionTracker
    {
        static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitanMon", "sessions.json");
        const int MaxKept = 300;

        // Full-screen programs that are not games.
        static readonly HashSet<string> NotGames = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            "explorer", "TitanMon", "chrome", "msedge", "firefox", "opera", "opera_gx", "brave", "vivaldi", "arc",
            "vlc", "mpv", "mpc-hc64", "mpc-be64", "PotPlayerMini64", "wmplayer", "Video.UI", "Microsoft.Media.Player",
            "ApplicationFrameHost", "POWERPNT", "Teams", "ms-teams", "Zoom", "obs64", "mstsc", "vmconnect",
            "LockApp", "ScreenClippingHost", "SnippingTool", "Photos", "Microsoft.Photos", "steamwebhelper",
        };

        sealed class Stat
        {
            double _sum; int _n; public double? Max;
            public void Add(double? v)
            {
                if (!v.HasValue || double.IsNaN(v.Value)) return;
                _sum += v.Value; _n++;
                if (!Max.HasValue || v.Value > Max) Max = v.Value;
            }
            public double? Avg => _n > 0 ? _sum / _n : (double?)null;
        }

        string _candidate, _candidateName;
        DateTime _candidateSince;
        GameSession _active;
        Dictionary<string, Stat> _stats;
        int _absent;
        readonly List<GameSession> _sessions;

        public event Action<GameSession, GameSession> Finished; // session, previous of the same game

        public SessionTracker() => _sessions = Load();

        public IReadOnlyList<GameSession> Sessions => _sessions;
        public bool Active => _active != null;

        /// <summary>Called once a second on the UI thread.</summary>
        public void Tick(Snapshot s)
        {
            var (exe, name) = ForegroundGame();
            if (_active == null)
            {
                if (exe == null) { _candidate = null; return; }
                if (exe != _candidate) { _candidate = exe; _candidateName = name; _candidateSince = DateTime.Now; return; }
                if ((DateTime.Now - _candidateSince).TotalSeconds < 60) return;
                _active = new GameSession { Exe = exe, Name = _candidateName, Start = _candidateSince };
                _stats = new[] { "cpu", "gpu", "hot", "liquid", "cpuPower", "gpuPower", "cpuLoad", "gpuLoad", "pump", "fans" }
                    .ToDictionary(k => k, k => new Stat());
                _absent = 0;
            }

            if (exe == _active.Exe) _absent = 0;
            else if (++_absent >= 20) { Finish(); return; }

            _active.End = DateTime.Now;
            _stats["cpu"].Add(s.CpuTemp);
            _stats["gpu"].Add(s.GpuTemp);
            _stats["hot"].Add(s.GpuHotSpot);
            _stats["liquid"].Add(s.LiquidTemp);
            _stats["cpuPower"].Add(s.CpuPower);
            _stats["gpuPower"].Add(s.GpuPower);
            _stats["cpuLoad"].Add(s.CpuLoad);
            _stats["gpuLoad"].Add(s.GpuLoad);
            _stats["pump"].Add(s.PumpRpm);
            _stats["fans"].Add(s.FanAvgRpm);
        }

        /// <summary>Saves the running session, if any (on exit).</summary>
        public void Stop() { if (_active != null) Finish(); }

        void Finish()
        {
            var g = _active;
            _active = null;
            _candidate = null;
            var st = _stats;
            g.CpuMax = st["cpu"].Max; g.CpuAvg = st["cpu"].Avg;
            g.GpuMax = st["gpu"].Max; g.GpuAvg = st["gpu"].Avg; g.HotMax = st["hot"].Max;
            g.LiquidMax = st["liquid"].Max; g.LiquidAvg = st["liquid"].Avg;
            g.CpuPowerAvg = st["cpuPower"].Avg; g.GpuPowerAvg = st["gpuPower"].Avg; g.GpuPowerMax = st["gpuPower"].Max;
            g.CpuLoadAvg = st["cpuLoad"].Avg; g.GpuLoadAvg = st["gpuLoad"].Avg;
            g.PumpAvg = st["pump"].Avg; g.FansAvg = st["fans"].Avg;
            if (g.Minutes < 3 || (g.GpuLoadAvg.HasValue && g.GpuLoadAvg < 25)) return;

            var previous = _sessions.LastOrDefault(x => string.Equals(x.Exe, g.Exe, StringComparison.OrdinalIgnoreCase));
            _sessions.Add(g);
            if (_sessions.Count > MaxKept) _sessions.RemoveRange(0, _sessions.Count - MaxKept);
            Save();
            try { Finished?.Invoke(g, previous); } catch { }
        }

        List<GameSession> Load()
        {
            try
            {
                if (File.Exists(FilePath))
                    return Json.Deserialize<List<GameSession>>(File.ReadAllText(FilePath)) ?? new List<GameSession>();
            }
            catch { }
            return new List<GameSession>();
        }

        void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                File.WriteAllText(FilePath, Json.Write(_sessions));
            }
            catch { }
        }

        public static object ToJson(GameSession g, GameSession previous = null) => new Dictionary<string, object>
        {
            ["exe"] = g.Exe, ["name"] = g.Name,
            ["start"] = Json.Epoch(g.Start), ["end"] = Json.Epoch(g.End), ["minutes"] = g.Minutes,
            ["cpuMax"] = Json.R(g.CpuMax, 0), ["cpuAvg"] = Json.R(g.CpuAvg, 0),
            ["gpuMax"] = Json.R(g.GpuMax, 0), ["gpuAvg"] = Json.R(g.GpuAvg, 0), ["hotMax"] = Json.R(g.HotMax, 0),
            ["liquidMax"] = Json.R(g.LiquidMax), ["liquidAvg"] = Json.R(g.LiquidAvg),
            ["cpuPower"] = Json.R(g.CpuPowerAvg, 0), ["gpuPower"] = Json.R(g.GpuPowerAvg, 0), ["gpuPowerMax"] = Json.R(g.GpuPowerMax, 0),
            ["cpuLoad"] = Json.R(g.CpuLoadAvg, 0), ["gpuLoad"] = Json.R(g.GpuLoadAvg, 0),
            ["pump"] = Json.R(g.PumpAvg, 0), ["fans"] = Json.R(g.FansAvg, 0),
        };

        public object Export() => new Dictionary<string, object>
        {
            ["type"] = "sessions",
            ["active"] = _active == null ? null : new Dictionary<string, object>
            {
                ["name"] = _active.Name, ["start"] = Json.Epoch(_active.Start),
            },
            ["list"] = Enumerable.Range(0, _sessions.Count).Reverse().Take(100).Select(i =>
            {
                var g = _sessions[i];
                var prev = _sessions.Take(i).LastOrDefault(x => string.Equals(x.Exe, g.Exe, StringComparison.OrdinalIgnoreCase));
                var d = (Dictionary<string, object>)ToJson(g);
                if (prev != null) d["prev"] = ToJson(prev);
                return d;
            }).ToList(),
        };

        /* ── Foreground full-screen window ─────────────────────── */

        static uint _lastPid;
        static (string exe, string name) _lastGame;

        static (string exe, string name) ForegroundGame()
        {
            try
            {
                var hwnd = GetForegroundWindow();
                if (hwnd == IntPtr.Zero || !GetWindowRect(hwnd, out var r)) return (null, null);
                var cls = new StringBuilder(64);
                GetClassName(hwnd, cls, cls.Capacity);
                if (cls.ToString() == "Progman" || cls.ToString() == "WorkerW") return (null, null);
                // A maximized window with a title bar is not full screen, even with an auto-hidden taskbar.
                if ((GetWindowLong(hwnd, -16) & 0x00C00000) == 0x00C00000) return (null, null);

                var mon = MonitorFromWindow(hwnd, 2);
                var info = new MONITORINFO { cbSize = Marshal.SizeOf(typeof(MONITORINFO)) };
                if (!GetMonitorInfo(mon, ref info)) return (null, null);
                var m = info.rcMonitor;
                if (r.Left > m.Left || r.Top > m.Top || r.Right < m.Right || r.Bottom < m.Bottom) return (null, null);

                GetWindowThreadProcessId(hwnd, out var pid);
                if (pid == _lastPid) return _lastGame;
                _lastPid = pid;
                _lastGame = (null, null);
                using (var p = Process.GetProcessById((int)pid))
                {
                    if (NotGames.Contains(p.ProcessName)) return (null, null);
                    string name = null;
                    try
                    {
                        var v = p.MainModule.FileVersionInfo;
                        name = !string.IsNullOrWhiteSpace(v.FileDescription) ? v.FileDescription : v.ProductName;
                    }
                    catch { }
                    if (string.IsNullOrWhiteSpace(name) || name.Length > 60)
                    {
                        var title = new StringBuilder(256);
                        GetWindowText(hwnd, title, title.Capacity);
                        name = title.Length > 0 && title.Length <= 60 ? title.ToString() : p.ProcessName;
                    }
                    return _lastGame = (p.ProcessName, name.Trim());
                }
            }
            catch { return (null, null); }
        }

        [StructLayout(LayoutKind.Sequential)] struct RECT { public int Left, Top, Right, Bottom; }
        [StructLayout(LayoutKind.Sequential)] struct MONITORINFO { public int cbSize; public RECT rcMonitor, rcWork; public uint dwFlags; }
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr hwnd, int index);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32.dll")] static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfo(IntPtr mon, ref MONITORINFO info);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder s, int max);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr hwnd, StringBuilder s, int max);
    }
}
