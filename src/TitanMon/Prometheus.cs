using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace TitanMon
{
    /// <summary>The latest readings in the Prometheus text format, for /metrics.</summary>
    static class Prometheus
    {
        static readonly CultureInfo C = CultureInfo.InvariantCulture;

        public static string Format(Snapshot s, HealthReport h)
        {
            var b = new StringBuilder();
            void Metric(string name, string help, IEnumerable<(string labels, double? value)> values)
            {
                var list = values.Where(v => v.value.HasValue).ToList();
                if (list.Count == 0) return;
                b.Append("# HELP titanmon_").Append(name).Append(' ').Append(help).Append('\n');
                b.Append("# TYPE titanmon_").Append(name).Append(" gauge\n");
                foreach (var (labels, value) in list)
                    b.Append("titanmon_").Append(name).Append(labels).Append(' ').Append(value.Value.ToString("0.###", C)).Append('\n');
            }
            (string, double?) One(double? v) => ("", v);
            string L(params (string k, string v)[] kv) =>
                "{" + string.Join(",", kv.Select(p => $"{p.k}=\"{Escape(p.v)}\"")) + "}";

            Metric("temperature_celsius", "Component temperature.", new[]
            {
                (L(("sensor", "cpu")), s.CpuTemp), (L(("sensor", "gpu")), s.GpuTemp), (L(("sensor", "gpu_hotspot")), s.GpuHotSpot),
                (L(("sensor", "liquid")), s.LiquidTemp), (L(("sensor", "room")), s.Ambient),
            });
            Metric("load_percent", "Load.", new[]
            {
                (L(("sensor", "cpu")), s.CpuLoad), (L(("sensor", "gpu")), s.GpuLoad), (L(("sensor", "memory")), s.RamLoad),
            });
            Metric("power_watts", "Power draw.", new[] { (L(("sensor", "cpu")), s.CpuPower), (L(("sensor", "gpu")), s.GpuPower) });
            Metric("pump_rpm", "Pump speed.", new[] { One(s.PumpRpm) });
            Metric("fan_rpm", "Fan speed.", s.Fans.Select(f => (L(("fan", f.Name), ("source", f.Source)), f.Rpm)));
            Metric("network_bits_per_second", "Throughput of the active adapter.", new[]
            {
                (L(("direction", "down")), s.Net?.Down), (L(("direction", "up")), s.Net?.Up),
            });
            Metric("disk_temperature_celsius", "Disk temperature.", s.Disks.Select(d => (L(("disk", d.Name)), d.Temp)));
            if (h != null)
            {
                Metric("cooling_health_ok", "1 when the cooling is as good as its reference, 0 when worse.",
                    new[] { One(h.Status == "ok" ? 1 : h.Status == "warn" ? 0 : (double?)null) });
                Metric("cooling_rise_per_100w", "Temperature rise per 100 W of CPU power, now.",
                    h.Metrics.Where(m => m.Key != "pump").Select(m => (L(("metric", m.Key)), m.Now)));
            }
            return b.ToString();
        }

        static string Escape(string v) => (v ?? "").Replace("\\", "\\\\").Replace("\"", "\\\"").Replace("\n", " ");
    }
}
