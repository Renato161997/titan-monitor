using System;
using System.Collections.Generic;
using System.Linq;

namespace TitanMon
{
    /// <summary>One hour of one-second samples for the charts.</summary>
    public sealed class History
    {
        public const int Capacity = 3600;

        public static readonly string[] Keys =
            { "cpu", "gpu", "liquid", "pump", "fans", "cpuLoad", "gpuLoad", "cpuPower", "gpuPower", "ram", "netDown", "netUp" };

        readonly Dictionary<string, double[]> _data = Keys.ToDictionary(k => k, k => new double[Capacity]);
        readonly DateTime[] _time = new DateTime[Capacity];
        readonly object _lock = new object();
        int _head, _count;

        public void Add(Snapshot s)
        {
            lock (_lock)
            {
                _time[_head] = s.Time;
                Put("cpu", s.CpuTemp);
                Put("gpu", s.GpuTemp);
                Put("liquid", s.LiquidTemp);
                Put("pump", s.PumpRpm);
                Put("fans", s.FanAvgRpm);
                Put("cpuLoad", s.CpuLoad);
                Put("gpuLoad", s.GpuLoad);
                Put("cpuPower", s.CpuPower);
                Put("gpuPower", s.GpuPower);
                Put("ram", s.RamLoad);
                Put("netDown", s.Net?.Down);
                Put("netUp", s.Net?.Up);
                _head = (_head + 1) % Capacity;
                if (_count < Capacity) _count++;
            }
        }

        void Put(string key, double? v) => _data[key][_head] = v ?? double.NaN;

        /// <summary>Times (epoch ms) and series, oldest first.</summary>
        public object Export()
        {
            lock (_lock)
            {
                var times = new long[_count];
                var series = Keys.ToDictionary(k => k, k => new double?[_count]);
                for (int i = 0; i < _count; i++)
                {
                    int at = (_head - _count + i + Capacity) % Capacity;
                    times[i] = Json.Epoch(_time[at]);
                    foreach (var k in Keys)
                    {
                        var v = _data[k][at];
                        series[k][i] = double.IsNaN(v) ? (double?)null : Math.Round(v, v >= 1000 ? 0 : 1);
                    }
                }
                return new Dictionary<string, object> { ["type"] = "history", ["t"] = times, ["series"] = series };
            }
        }
    }
}
