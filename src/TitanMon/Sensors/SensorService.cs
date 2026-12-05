using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using LibreHardwareMonitor.Hardware;

namespace TitanMon.Sensors
{
    public sealed class SensorService : IDisposable
    {
        // Group keys and fan sources; the interface turns them into titles.
        const string Board = "board";
        const string Hub = "hub";
        static readonly TimeSpan SlowInterval = TimeSpan.FromSeconds(30);

        readonly IcueLinkReader _hub = new IcueLinkReader();
        readonly NetworkMonitor _net = new NetworkMonitor();
        readonly object _gate = new object();
        Computer _computer;
        Thread _thread;
        volatile bool _running;
        volatile bool _reopen;
        DateTime _slowAt = DateTime.MinValue;
        DriverState _driver = DriverState.Ok;
        DateTime _driverAt = DateTime.MinValue;

        public volatile string PumpHeader = "";
        /// <summary>A Corsair hub has been seen on this PC at least once.</summary>
        public volatile bool CoolerSeen;
        public event Action<Snapshot> Updated;

        public void Start()
        {
            _running = true;
            _thread = new Thread(Loop) { IsBackground = true, Name = "sensors" };
            _thread.Start();
        }

        /// <summary>Re-open the hardware after the driver has been repaired.</summary>
        public void Reopen() => _reopen = true;

        public Snapshot ReadOnce()
        {
            lock (_gate)
            {
                if (_computer == null) Open();
                return Collect();
            }
        }

        void Open()
        {
            _computer = new Computer
            {
                IsCpuEnabled = true,
                IsGpuEnabled = true,
                IsMemoryEnabled = true,
                IsStorageEnabled = true,
                IsMotherboardEnabled = true,
            };
            try { _computer.Open(); } catch { }
            _slowAt = DateTime.MinValue;
        }

        void Loop()
        {
            while (_running)
            {
                var started = DateTime.UtcNow;
                Snapshot snap;
                lock (_gate)
                {
                    if (_reopen || _computer == null)
                    {
                        _reopen = false;
                        try { _computer?.Close(); } catch { }
                        Open();
                        _driverAt = DateTime.MinValue;
                    }
                    try { snap = Collect(); }
                    catch (Exception e)
                    {
                        snap = new Snapshot();
                        snap.Details.Add(new Reading("error", e.GetType().Name, null, e.Message));
                    }
                }
                try { Updated?.Invoke(snap); } catch { }
                var wait = 1000 - (int)(DateTime.UtcNow - started).TotalMilliseconds;
                if (wait > 0) Thread.Sleep(wait);
            }
        }

        Snapshot Collect()
        {
            var s = new Snapshot();
            bool slow = DateTime.UtcNow >= _slowAt;
            if (slow) _slowAt = DateTime.UtcNow + SlowInterval;

            foreach (var hw in _computer.Hardware)
            {
                // Disk SMART and DIMM thermal sensors are slow to query and change slowly.
                bool isSlow = hw.HardwareType == HardwareType.Storage ||
                              (hw.HardwareType == HardwareType.Memory && !IsSystemMemory(hw));
                if (!isSlow || slow) UpdateDeep(hw);
            }

            var gpus = _computer.Hardware.Where(h => h.HardwareType == HardwareType.GpuNvidia ||
                                                     h.HardwareType == HardwareType.GpuAmd ||
                                                     h.HardwareType == HardwareType.GpuIntel).ToList();
            var gpu = gpus.FirstOrDefault(h => h.HardwareType == HardwareType.GpuNvidia)
                      ?? gpus.FirstOrDefault(h => h.Name.IndexOf("Radeon(TM) Graphics", StringComparison.OrdinalIgnoreCase) < 0)
                      ?? gpus.FirstOrDefault();
            if (gpu != null) ReadGpu(gpu, s);

            foreach (var hw in _computer.Hardware)
            {
                switch (hw.HardwareType)
                {
                    case HardwareType.Cpu: ReadCpu(hw, s); break;
                    case HardwareType.Motherboard: ReadBoard(hw, s); break;
                    case HardwareType.Storage: ReadDisk(hw, s); break;
                    case HardwareType.Memory:
                        if (hw.Name.IndexOf("Virtual", StringComparison.OrdinalIgnoreCase) >= 0) break;
                        if (IsSystemMemory(hw)) ReadRam(hw, s); else ReadDimm(hw, s);
                        break;
                }
            }

            ApplyHub(_hub.Poll(), s);
            if (s.Hub != HubState.NotFound) CoolerSeen = true;
            if (s.PumpRpm.HasValue) s.PumpSource = "hub";
            else ApplyBoardPump(s);
            s.CoolerSeen = CoolerSeen;

            ReadNetwork(s);

            if (DateTime.UtcNow >= _driverAt)
            {
                _driver = PawnIo.Check(out _);
                _driverAt = DateTime.UtcNow.AddSeconds(_driver == DriverState.Ok ? 60 : 10);
            }
            s.Driver = _driver;
            return s;
        }

        static bool IsSystemMemory(IHardware hw) => Find(hw, SensorType.Data, "Memory Used") != null;

        static void UpdateDeep(IHardware hw)
        {
            try { hw.Update(); } catch { }
            foreach (var sub in hw.SubHardware) UpdateDeep(sub);
        }

        static IEnumerable<ISensor> All(IHardware hw) => hw.Sensors.Concat(hw.SubHardware.SelectMany(All));

        static double? V(ISensor sn)
        {
            if (sn?.Value == null || float.IsNaN(sn.Value.Value)) return null;
            return sn.Value.Value;
        }

        static ISensor Find(IHardware hw, SensorType type, params string[] names)
        {
            var candidates = All(hw).Where(x => x.SensorType == type && x.Value.HasValue).ToList();
            foreach (var n in names)
            {
                var hit = candidates.FirstOrDefault(x => string.Equals(x.Name, n, StringComparison.OrdinalIgnoreCase));
                if (hit != null) return hit;
            }
            return null;
        }

        static IEnumerable<ISensor> OfType(IHardware hw, SensorType type) =>
            All(hw).Where(x => x.SensorType == type && V(x).HasValue);

        void ReadCpu(IHardware hw, Snapshot s)
        {
            s.CpuName = hw.Name;
            // Without the driver LibreHardwareMonitor reports 0 °C: treat it as missing.
            s.CpuTemp = Positive(V(Find(hw, SensorType.Temperature,
                "Core (Tctl/Tdie)", "CPU Package", "Core (Tctl)", "Package", "Core Max", "Core Average")));
            if (!s.CpuTemp.HasValue)
            {
                var temps = OfType(hw, SensorType.Temperature).Select(V).Where(v => v > 0).ToList();
                if (temps.Count > 0) s.CpuTemp = temps.Max();
            }
            s.CpuLoad = V(Find(hw, SensorType.Load, "CPU Total"));
            s.CpuPower = Positive(V(Find(hw, SensorType.Power, "Package", "CPU Package")));
            var clocks = OfType(hw, SensorType.Clock).Where(x => x.Name.StartsWith("Core #")).Select(V).Where(v => v > 0).ToList();
            if (clocks.Count > 0) s.CpuClock = clocks.Max();
            s.CpuVoltage = Positive(V(Find(hw, SensorType.Voltage, "Core (SVI2 TFN)", "Core (SVI3 TFN)", "CPU Core", "Core #1")));

            s.Details.Add(new Reading("cpu", L.T("Temperature", "Temperatura"), s.CpuTemp, "°C"));
            s.Details.Add(new Reading("cpu", L.T("Load", "Carico"), s.CpuLoad, "%"));
            s.Details.Add(new Reading("cpu", L.T("Power", "Potenza"), s.CpuPower, "W"));
            s.Details.Add(new Reading("cpu", L.T("Max clock", "Frequenza massima"), s.CpuClock, "MHz"));
            if (s.CpuVoltage.HasValue) s.Details.Add(new Reading("cpu", L.T("Core voltage", "Tensione core"), s.CpuVoltage, "V"));
            foreach (var ccd in OfType(hw, SensorType.Temperature).Where(x => x.Name.StartsWith("CCD")))
                s.Details.Add(new Reading("cpu", ccd.Name, Positive(V(ccd)), "°C"));
        }

        static double? Positive(double? v) => v > 0 ? v : null;

        void ReadGpu(IHardware hw, Snapshot s)
        {
            s.GpuName = hw.Name.Replace("NVIDIA ", "").Replace("AMD ", "");
            s.GpuTemp = V(Find(hw, SensorType.Temperature, "GPU Core"));
            s.GpuHotSpot = V(Find(hw, SensorType.Temperature, "GPU Hot Spot"));
            s.GpuLoad = V(Find(hw, SensorType.Load, "GPU Core"));
            s.GpuPower = V(Find(hw, SensorType.Power, "GPU Package", "GPU Power"));
            s.GpuClock = V(Find(hw, SensorType.Clock, "GPU Core"));
            s.VramUsed = V(Find(hw, SensorType.SmallData, "GPU Memory Used", "D3D Dedicated Memory Used"));
            s.VramTotal = V(Find(hw, SensorType.SmallData, "GPU Memory Total"));
            var fans = OfType(hw, SensorType.Fan).ToList();
            s.GpuFan = fans.Select(V).FirstOrDefault();

            s.Details.Add(new Reading("gpu", L.T("Temperature", "Temperatura"), s.GpuTemp, "°C"));
            if (s.GpuHotSpot.HasValue) s.Details.Add(new Reading("gpu", "Hot spot", s.GpuHotSpot, "°C"));
            s.Details.Add(new Reading("gpu", L.T("Load", "Carico"), s.GpuLoad, "%"));
            s.Details.Add(new Reading("gpu", L.T("Power", "Potenza"), s.GpuPower, "W"));
            if (s.GpuClock.HasValue) s.Details.Add(new Reading("gpu", L.T("Clock", "Frequenza"), s.GpuClock, "MHz"));
            if (s.VramUsed.HasValue) s.Details.Add(new Reading("gpu", L.T("VRAM used", "VRAM usata"), s.VramUsed / 1024.0, "GB"));
            foreach (var f in fans)
                s.Details.Add(new Reading("gpu", (L.T("Fan ", "Ventola ") + f.Name.Replace("GPU Fan", "").Trim()).Trim(), V(f), "rpm"));
        }

        static void ReadRam(IHardware hw, Snapshot s)
        {
            s.RamUsed = V(Find(hw, SensorType.Data, "Memory Used"));
            var free = V(Find(hw, SensorType.Data, "Memory Available"));
            if (s.RamUsed.HasValue && free.HasValue) s.RamTotal = s.RamUsed + free;
            s.RamLoad = V(Find(hw, SensorType.Load, "Memory"));
            s.Details.Add(new Reading("mem", L.T("In use", "In uso"), s.RamUsed, "GB"));
            s.Details.Add(new Reading("mem", L.T("Usage", "Utilizzo"), s.RamLoad, "%"));
        }

        static void ReadDimm(IHardware hw, Snapshot s)
        {
            var t = OfType(hw, SensorType.Temperature).FirstOrDefault();
            if (t != null) s.Details.Add(new Reading("mem", hw.Name, V(t), "°C"));
        }

        static void ReadDisk(IHardware hw, Snapshot s)
        {
            var temp = OfType(hw, SensorType.Temperature).FirstOrDefault();
            var used = Find(hw, SensorType.Load, "Used Space");
            var activity = Find(hw, SensorType.Load, "Total Activity");
            var group = "disk:" + hw.Name;
            if (temp != null) s.Details.Add(new Reading(group, L.T("Temperature", "Temperatura"), V(temp), "°C"));
            if (used != null) s.Details.Add(new Reading(group, L.T("Space used", "Spazio occupato"), V(used), "%"));
            if (activity != null) s.Details.Add(new Reading(group, L.T("Activity", "Attività"), V(activity), "%"));
            s.Disks.Add(new Disk { Name = hw.Name, Temp = V(temp), Used = V(used) });
        }

        static void ReadBoard(IHardware hw, Snapshot s)
        {
            s.Board = hw.Name;
            foreach (var f in OfType(hw, SensorType.Fan).Where(x => V(x) > 0))
                s.Fans.Add(new Fan { Name = f.Name, Source = Board, Rpm = V(f) });
            foreach (var t in OfType(hw, SensorType.Temperature)
                         .Where(x => V(x) > 0 && V(x) < 120 && !x.Name.StartsWith("Temperature #")).Take(8))
                s.Details.Add(new Reading(Board, t.Name, V(t), "°C"));
        }

        void ApplyBoardPump(Snapshot s)
        {
            var headers = s.Fans.Where(f => f.Source == Board && f.Rpm.HasValue).ToList();
            var chosen = PumpHeader;
            Fan pump = !string.IsNullOrEmpty(chosen)
                ? headers.FirstOrDefault(f => f.Name == chosen)
                : headers.FirstOrDefault(f => f.Name.IndexOf("pump", StringComparison.OrdinalIgnoreCase) >= 0);
            // An AIO pump spins far faster than case fans. Guess by speed only on a PC known to
            // have a liquid cooler, or a fast case fan would be shown as a pump.
            if (pump == null && string.IsNullOrEmpty(chosen) && CoolerSeen)
                pump = headers.Where(f => f.Rpm >= 1800).OrderByDescending(f => f.Rpm).FirstOrDefault();
            if (pump == null) return;
            s.PumpRpm = pump.Rpm;
            s.PumpSource = pump.Name;
        }

        void ReadNetwork(Snapshot s)
        {
            List<NetAdapter> adapters;
            try { adapters = _net.Poll(); } catch { return; }
            s.Adapters.AddRange(adapters);
            s.Net = adapters.FirstOrDefault(a => a.Primary);
            s.NetSessionDown = _net.SessionDown;
            s.NetSessionUp = _net.SessionUp;
            foreach (var a in adapters)
            {
                var group = "net:" + a.Name;
                s.Details.Add(new Reading(group, "Download", a.Down / 1e6, "Mb/s"));
                s.Details.Add(new Reading(group, "Upload", a.Up / 1e6, "Mb/s"));
                if (a.LinkSpeed.HasValue) s.Details.Add(new Reading(group, L.T("Link speed", "Velocità collegamento"), a.LinkSpeed / 1e6, "Mb/s"));
            }
        }

        static void ApplyHub(IcueReading r, Snapshot s)
        {
            s.Hub = r.State;
            s.HubDetail = r.Detail;
            s.HubFirmware = r.Firmware;
            if (r.State != HubState.Ok) return;

            var fanRpm = new List<double>();
            var fanTemp = new List<double>();
            foreach (var d in r.Devices)
            {
                bool hasRpm = r.Rpm.TryGetValue(d.Channel, out var rpm);
                bool hasTemp = r.Temp.TryGetValue(d.Channel, out var temp);
                if (d.IsCooler)
                {
                    s.CoolerName = "Corsair " + d.Name;
                    if (hasRpm) s.PumpRpm = rpm;
                    if (hasTemp) s.LiquidTemp = temp;
                    continue;
                }
                if (hasRpm)
                {
                    s.Fans.Add(new Fan { Name = $"{d.Name} · {d.Channel}", Source = Hub, Rpm = rpm });
                    if (d.IsFan) fanRpm.Add(rpm);
                }
                if (hasTemp) s.Details.Add(new Reading(Hub, d.Name + L.T(" temperature", " temperatura"), temp, "°C"));
                if (hasTemp && d.IsFan && temp > 5 && temp < 50) fanTemp.Add(temp);
            }
            if (fanRpm.Count > 0) s.FanAvgRpm = fanRpm.Average();
            if (fanTemp.Count > 0) s.Ambient = fanTemp.Min();
        }

        public void Dispose()
        {
            _running = false;
            try { _thread?.Join(2500); } catch { }
            lock (_gate)
            {
                try { _computer?.Close(); } catch { }
            }
            _hub.Dispose();
        }
    }
}
