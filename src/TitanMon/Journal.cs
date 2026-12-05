using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;

namespace TitanMon
{
    /// <summary>One minute of averaged readings, kept on disk for the long-term comparisons.</summary>
    public sealed class MinuteRow
    {
        public DateTime Time;
        public double? Cpu, Gpu, Liquid, Ambient, CpuPower, GpuPower, CpuLoad, GpuLoad, Pump, Fans;
        /// <summary>CPU power spread within the minute, relative to its mean (0 = steady).</summary>
        public double? PowerSpread;
    }

    /// <summary>
    /// Averages the one-second snapshots into minutes and appends them to
    /// %LocalAppData%\TitanMon\journal\YYYY-MM.csv.
    /// </summary>
    public sealed class Journal
    {
        static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitanMon", "journal");
        static readonly CultureInfo C = CultureInfo.InvariantCulture;
        const string Header = "time,cpu,gpu,liquid,ambient,cpuPower,gpuPower,cpuLoad,gpuLoad,pump,fans,powerSpread";

        sealed class Acc
        {
            double _sum; int _n; public double Min = double.MaxValue, Max = double.MinValue;
            public void Add(double? v)
            {
                if (!v.HasValue || double.IsNaN(v.Value)) return;
                _sum += v.Value; _n++;
                if (v.Value < Min) Min = v.Value;
                if (v.Value > Max) Max = v.Value;
            }
            public double? Mean => _n > 0 ? _sum / _n : (double?)null;
            public int Count => _n;
        }

        DateTime _minute = DateTime.MinValue;
        Dictionary<string, Acc> _acc = NewAcc();
        int _samples;

        public event Action<MinuteRow> Row;

        static Dictionary<string, Acc> NewAcc() => new[]
        {
            "cpu", "gpu", "liquid", "ambient", "cpuPower", "gpuPower", "cpuLoad", "gpuLoad", "pump", "fans",
        }.ToDictionary(k => k, k => new Acc());

        public void Add(Snapshot s)
        {
            var minute = new DateTime(s.Time.Year, s.Time.Month, s.Time.Day, s.Time.Hour, s.Time.Minute, 0, s.Time.Kind);
            if (minute != _minute)
            {
                Flush();
                _minute = minute;
            }
            _samples++;
            _acc["cpu"].Add(s.CpuTemp);
            _acc["gpu"].Add(s.GpuTemp);
            _acc["liquid"].Add(s.LiquidTemp);
            _acc["ambient"].Add(s.Ambient);
            _acc["cpuPower"].Add(s.CpuPower);
            _acc["gpuPower"].Add(s.GpuPower);
            _acc["cpuLoad"].Add(s.CpuLoad);
            _acc["gpuLoad"].Add(s.GpuLoad);
            _acc["pump"].Add(s.PumpRpm);
            _acc["fans"].Add(s.FanAvgRpm);
        }

        void Flush()
        {
            // A minute counts only when most of it was sampled (not the one the app started in).
            if (_minute != DateTime.MinValue && _samples >= 45)
            {
                var p = _acc["cpuPower"];
                var row = new MinuteRow
                {
                    Time = _minute,
                    Cpu = _acc["cpu"].Mean, Gpu = _acc["gpu"].Mean, Liquid = _acc["liquid"].Mean,
                    Ambient = _acc["ambient"].Mean, CpuPower = p.Mean, GpuPower = _acc["gpuPower"].Mean,
                    CpuLoad = _acc["cpuLoad"].Mean, GpuLoad = _acc["gpuLoad"].Mean,
                    Pump = _acc["pump"].Mean, Fans = _acc["fans"].Mean,
                    PowerSpread = p.Count > 0 && p.Mean > 0 ? (p.Max - p.Min) / p.Mean : (double?)null,
                };
                Append(row);
                try { Row?.Invoke(row); } catch { }
            }
            _acc = NewAcc();
            _samples = 0;
        }

        static void Append(MinuteRow r)
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var file = Path.Combine(Dir, r.Time.ToString("yyyy-MM", C) + ".csv");
                var line = string.Join(",", new[]
                {
                    r.Time.ToString("yyyy-MM-ddTHH:mm", C), F(r.Cpu), F(r.Gpu), F(r.Liquid), F(r.Ambient), F(r.CpuPower),
                    F(r.GpuPower), F(r.CpuLoad), F(r.GpuLoad), F(r.Pump, 0), F(r.Fans, 0), F(r.PowerSpread, 3),
                });
                if (!File.Exists(file)) File.WriteAllText(file, Header + "\n");
                File.AppendAllText(file, line + "\n");
            }
            catch { }
        }

        static string F(double? v, int digits = 2) => v.HasValue ? Math.Round(v.Value, digits).ToString(C) : "";

        /// <summary>Rows of the last <paramref name="days"/> days, oldest first.</summary>
        public static List<MinuteRow> Load(int days)
        {
            var rows = new List<MinuteRow>();
            var since = DateTime.Now.AddDays(-days);
            try
            {
                if (!Directory.Exists(Dir)) return rows;
                foreach (var file in Directory.GetFiles(Dir, "*.csv").OrderBy(f => f))
                {
                    var name = Path.GetFileNameWithoutExtension(file);
                    if (DateTime.TryParseExact(name, "yyyy-MM", C, DateTimeStyles.None, out var month) &&
                        month.AddMonths(1) < since) continue;
                    foreach (var line in File.ReadLines(file).Skip(1))
                    {
                        var p = line.Split(',');
                        if (p.Length < 12 || !DateTime.TryParseExact(p[0], "yyyy-MM-ddTHH:mm", C, DateTimeStyles.None, out var t)) continue;
                        if (t < since) continue;
                        rows.Add(new MinuteRow
                        {
                            Time = t, Cpu = P(p[1]), Gpu = P(p[2]), Liquid = P(p[3]), Ambient = P(p[4]),
                            CpuPower = P(p[5]), GpuPower = P(p[6]), CpuLoad = P(p[7]), GpuLoad = P(p[8]),
                            Pump = P(p[9]), Fans = P(p[10]), PowerSpread = P(p[11]),
                        });
                    }
                }
            }
            catch { }
            return rows;
        }

        /// <summary>Removes months older than a year (about 3 MB each).</summary>
        public static void Prune()
        {
            try
            {
                if (!Directory.Exists(Dir)) return;
                var keep = DateTime.Now.AddMonths(-13);
                foreach (var file in Directory.GetFiles(Dir, "*.csv"))
                    if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(file), "yyyy-MM", C, DateTimeStyles.None, out var m) && m < keep)
                        File.Delete(file);
            }
            catch { }
        }

        static double? P(string s) =>
            double.TryParse(s, NumberStyles.Float, C, out var v) ? v : (double?)null;
    }
}
