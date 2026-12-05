using System;
using System.Collections.Generic;
using System.Linq;

namespace TitanMon
{
    public sealed class HealthMetric
    {
        public string Key;          // radiator, contact, cooler, pump
        public string Status;       // ok, warn, waiting
        public double? Base, Now;   // °C per 100 W, or rpm for the pump
        public double? Delta;       // °C at the usual load, or % for the pump
        public int NowCount;
        public List<double?> Weekly = new List<double?>();
    }

    public sealed class HealthReport
    {
        public string Kind = "none";        // liquid, air, none
        public string Status = "collecting"; // collecting, ok, warn, waiting
        public bool Ambient;                // reference is the room (fan sensors), not the day's idle
        public DateTime BaselineStart;
        public DateTime? BaselineEnd;
        public int BaselineMinutes;
        public double? TypicalPower;
        public List<long> Weeks = new List<long>();
        public List<HealthMetric> Metrics = new List<HealthMetric>();
    }

    /// <summary>
    /// Compares how the cooling performs at a steady CPU load now with a reference taken over the
    /// first days. Uses only minutes where the CPU power was steady for five minutes, so the
    /// liquid has settled: rise of the liquid above the room (or the day's idle) per 100 W,
    /// rise of the CPU above the liquid per 100 W, and pump speed.
    /// </summary>
    public sealed class HealthModel
    {
        public const int BaselineNeeded = 60;   // steady minutes
        const int BaselineMax = 300;
        const int RecentNeeded = 30;
        const double MinPower = 30;

        sealed class Steady
        {
            public DateTime Time;
            public double Power;
            public double? Cpu, Liquid, Ambient, Pump;
        }

        readonly List<Steady> _steady = new List<Steady>();
        readonly Dictionary<DateTime, (double? liquid, double? cpu)> _idle = new Dictionary<DateTime, (double?, double?)>();
        readonly List<double> _dayLiquid = new List<double>(), _dayCpu = new List<double>();
        readonly Queue<MinuteRow> _window = new Queue<MinuteRow>();
        DateTime _day = DateTime.MinValue;
        readonly object _lock = new object();

        public void Feed(MinuteRow r)
        {
            lock (_lock)
            {
                var day = r.Time.Date;
                if (day != _day) CloseDay(day);
                if (r.Liquid.HasValue) _dayLiquid.Add(r.Liquid.Value);
                if (r.Cpu.HasValue) _dayCpu.Add(r.Cpu.Value);

                if (IsSteady(r, out var power))
                    _steady.Add(new Steady { Time = r.Time, Power = power, Cpu = r.Cpu, Liquid = r.Liquid, Ambient = r.Ambient, Pump = r.Pump });
                _window.Enqueue(r);
                while (_window.Count > 4) _window.Dequeue();
                // Keep about four months of steady minutes.
                if (_steady.Count > 60000) _steady.RemoveRange(0, _steady.Count - 60000);
            }
        }

        void CloseDay(DateTime next)
        {
            if (_day != DateTime.MinValue) _idle[_day] = (P5(_dayLiquid), P5(_dayCpu));
            _dayLiquid.Clear();
            _dayCpu.Clear();
            _day = next;
        }

        bool IsSteady(MinuteRow r, out double power)
        {
            power = r.CpuPower ?? 0;
            double spread = r.PowerSpread ?? double.MaxValue;
            if (power < MinPower || spread > 0.35 || !r.Cpu.HasValue) return false;
            if (_window.Count < 4) return false;
            var prev = _window.ToArray();
            for (int i = 0; i < prev.Length; i++)
            {
                if (Math.Abs((r.Time - prev[i].Time).TotalMinutes - (prev.Length - i)) > 0.5) return false;
                double p = prev[i].CpuPower ?? double.NaN;
                if (double.IsNaN(p) || Math.Abs(p - power) > power * 0.25) return false;
            }
            return true;
        }

        static double? P5(List<double> v)
        {
            if (v.Count < 30) return null;
            var s = v.OrderBy(x => x).ToList();
            return s[(int)(s.Count * 0.05)];
        }

        static double? Median(IEnumerable<double> v)
        {
            var s = v.OrderBy(x => x).ToList();
            if (s.Count == 0) return null;
            return s.Count % 2 == 1 ? s[s.Count / 2] : (s[s.Count / 2 - 1] + s[s.Count / 2]) / 2;
        }

        (double? liquid, double? cpu) IdleOf(DateTime day)
        {
            if (_idle.TryGetValue(day, out var v)) return v;
            return day == _day ? (P5(_dayLiquid), P5(_dayCpu)) : (null, null);
        }

        public HealthReport Compute(DateTime baselineStart)
        {
            lock (_lock)
            {
                var report = new HealthReport { BaselineStart = baselineStart };
                var recent = _steady.Where(x => x.Time > DateTime.Now.AddDays(-30)).ToList();
                int withLiquid = recent.Count(x => x.Liquid.HasValue);
                if (recent.Count == 0)
                {
                    // Nothing steady yet: say what kind of cooler from what has been seen at all.
                    report.Kind = _dayLiquid.Count > 0 || _idle.Values.Any(v => v.liquid.HasValue) ? "liquid"
                                : _dayCpu.Count > 0 || _idle.Values.Any(v => v.cpu.HasValue) ? "air" : "none";
                    return report;
                }
                bool liquid = withLiquid >= recent.Count / 2;
                report.Kind = liquid ? "liquid" : "air";
                var pool = _steady.Where(x => liquid ? x.Liquid.HasValue : !x.Liquid.HasValue).ToList();
                report.Ambient = pool.Count > 0 && pool.Count(x => x.Ambient.HasValue) >= pool.Count * 0.8;

                // Rise above the reference per 100 W, for the radiator (liquid) or the whole cooler (air).
                double? Rise(Steady x)
                {
                    double? reference = report.Ambient ? x.Ambient : liquid ? IdleOf(x.Time.Date).liquid : IdleOf(x.Time.Date).cpu;
                    var temp = liquid ? x.Liquid : x.Cpu;
                    if (!reference.HasValue || !temp.HasValue) return null;
                    return (temp.Value - reference.Value) / x.Power * 100;
                }
                double? Contact(Steady x) =>
                    x.Cpu.HasValue && x.Liquid.HasValue ? (x.Cpu.Value - x.Liquid.Value) / x.Power * 100 : (double?)null;

                var defs = new List<(string key, Func<Steady, double?> f, double warnDelta)>
                {
                    (liquid ? "radiator" : "cooler", Rise, liquid ? 3 : 5),
                };
                if (liquid)
                {
                    defs.Add(("contact", Contact, 4));
                    if (pool.Any(x => x.Pump > 0)) defs.Add(("pump", x => x.Pump > 0 ? x.Pump : null, 0));
                }

                var baseline = pool.Where(x => x.Time >= baselineStart).Take(BaselineMax)
                                   .TakeWhile((x, i) => i < BaselineNeeded || x.Time <= baselineStart.AddDays(14)).ToList();
                report.BaselineMinutes = baseline.Count;
                if (baseline.Count < BaselineNeeded) return report;
                report.BaselineEnd = baseline.Last().Time;

                var after = pool.Where(x => x.Time > report.BaselineEnd).ToList();
                var now = after.Where(x => x.Time > DateTime.Now.AddDays(-7)).ToList();
                if (now.Count < RecentNeeded) now = after.Where(x => x.Time > DateTime.Now.AddDays(-14)).ToList();
                report.TypicalPower = Median((now.Count >= RecentNeeded ? now : baseline).Select(x => x.Power));

                var monday = DateTime.Now.Date.AddDays(-(((int)DateTime.Now.DayOfWeek + 6) % 7));
                for (int w = 11; w >= 0; w--) report.Weeks.Add(Json.Epoch(monday.AddDays(-7.0 * w)));

                bool waiting = now.Count < RecentNeeded, warn = false;
                foreach (var (key, f, warnDelta) in defs)
                {
                    var m = new HealthMetric { Key = key, NowCount = now.Count };
                    m.Base = Median(baseline.Select(f).OfType<double>());
                    m.Now = waiting ? null : Median(now.Select(f).OfType<double>());
                    foreach (var start in report.Weeks)
                    {
                        var from = UnixToLocal(start);
                        m.Weekly.Add(Median(pool.Where(x => x.Time >= from && x.Time < from.AddDays(7))
                                                .Select(f).OfType<double>()));
                    }
                    if (!m.Base.HasValue || !m.Now.HasValue) m.Status = "waiting";
                    else if (key == "pump")
                    {
                        m.Delta = (m.Now.Value / m.Base.Value - 1) * 100;
                        m.Status = m.Delta <= -10 ? "warn" : "ok";
                    }
                    else
                    {
                        m.Delta = (m.Now.Value - m.Base.Value) * (report.TypicalPower ?? 100) / 100;
                        m.Status = m.Delta >= warnDelta && m.Now.Value >= m.Base.Value * 1.2 ? "warn" : "ok";
                    }
                    warn |= m.Status == "warn";
                    report.Metrics.Add(m);
                }
                report.Status = warn ? "warn" : waiting ? "waiting" : "ok";
                return report;
            }
        }

        static DateTime UnixToLocal(long ms) =>
            new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddMilliseconds(ms).ToLocalTime();
    }
}
