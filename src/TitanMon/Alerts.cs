using System;
using System.Collections.Generic;
using System.Linq;

namespace TitanMon
{
    public enum Severity { Info, Warning, Critical }

    public sealed class AlertEvent
    {
        public DateTime Time = DateTime.Now;
        public Severity Severity;
        public string Title;
        public string Message;
    }

    public sealed class AlertEngine
    {
        sealed class Rule
        {
            public Severity Severity;
            public int HoldSeconds;
            public Func<Snapshot, Settings, bool?> Breached;
            public Func<Snapshot, Settings, AlertEvent> Describe;
            public int Held;
            public bool Active;
            public DateTime LastFired = DateTime.MinValue;
        }

        static readonly TimeSpan Repeat = TimeSpan.FromMinutes(10);
        readonly List<Rule> _rules = new List<Rule>();
        HubState? _lastHub;
        int _stallHeld;
        DateTime _stallFired = DateTime.MinValue;

        public readonly List<AlertEvent> Log = new List<AlertEvent>();
        public event Action<AlertEvent> Fired;

        public bool AnyActive => _rules.Any(r => r.Active);
        public bool CriticalActive => _rules.Any(r => r.Active && r.Severity == Severity.Critical);

        public AlertEngine()
        {
            _rules.Add(new Rule
            {
                Severity = Severity.Critical,
                HoldSeconds = 5,
                Breached = (s, c) => s.PumpRpm.HasValue ? s.PumpRpm < c.PumpMin : (bool?)null,
                Describe = (s, c) => Event(Severity.Critical, L.T("Pump slow", "Pompa lenta"),
                    L.T($"{F(s.PumpRpm, "0")} rpm, below the {c.PumpMin:0} threshold.", $"{F(s.PumpRpm, "0")} rpm, sotto la soglia di {c.PumpMin:0}.")),
            });
            _rules.Add(Over(Severity.Warning, s => s.LiquidTemp, c => c.LiquidMax, () => L.T("Liquid hot", "Liquido caldo"), "0.0"));
            _rules.Add(Over(Severity.Warning, s => s.CpuTemp, c => c.CpuMax, () => L.T("CPU hot", "CPU calda"), "0"));
            _rules.Add(Over(Severity.Warning, s => s.GpuTemp, c => c.GpuMax, () => L.T("GPU hot", "GPU calda"), "0"));
        }

        static Rule Over(Severity sev, Func<Snapshot, double?> value, Func<Settings, double> max, Func<string> title, string fmt) =>
            new Rule
            {
                Severity = sev,
                HoldSeconds = 10,
                Breached = (s, c) => value(s).HasValue ? value(s) > max(c) : (bool?)null,
                Describe = (s, c) => Event(sev, title(), L.T($"{F(value(s), fmt)} °C, above the {max(c):0} °C threshold.",
                                                       $"{F(value(s), fmt)} °C, oltre la soglia di {max(c):0} °C.")),
            };

        static AlertEvent Event(Severity s, string title, string msg) =>
            new AlertEvent { Severity = s, Title = title, Message = msg };

        static string F(double? v, string fmt) => v.HasValue ? v.Value.ToString(fmt) : "–";

        public void Evaluate(Snapshot s, Settings c)
        {
            foreach (var r in _rules)
            {
                var breached = r.Breached(s, c);
                if (!breached.HasValue) continue;
                if (!breached.Value) { r.Held = 0; r.Active = false; continue; }
                r.Held++;
                bool due = !r.Active || DateTime.Now - r.LastFired >= Repeat;
                if (r.Held >= r.HoldSeconds && due)
                {
                    r.Active = true;
                    r.LastFired = DateTime.Now;
                    Raise(r.Describe(s, c));
                }
            }

            // A hub fan stopped while the others spin: 30 s, then at most every 10 minutes.
            var hubFans = s.Fans.Where(f => f.Source == "hub" && f.Rpm.HasValue).ToList();
            var stalled = hubFans.Count >= 2 ? hubFans.FirstOrDefault(f => f.Rpm < 100 && hubFans.Where(o => o != f).All(o => o.Rpm > 500)) : null;
            _stallHeld = stalled != null ? _stallHeld + 1 : 0;
            if (_stallHeld == 30 && DateTime.Now - _stallFired >= Repeat)
            {
                _stallFired = DateTime.Now;
                Raise(Event(Severity.Warning, L.T("Fan stopped", "Ventola ferma"),
                    L.T($"{stalled.Name} is not spinning while the other fans are.", $"{stalled.Name} è ferma mentre le altre ventole girano.")));
            }

            if (_lastHub == HubState.Ok && s.Hub != HubState.Ok)
                Raise(Event(Severity.Warning, L.T("iCUE LINK hub lost", "Hub iCUE LINK perso"), s.HubDetail));
            _lastHub = s.Hub;
        }

        /// <summary>Records and announces an event that does not come from a threshold rule.</summary>
        public void Add(Severity severity, string title, string message) => Raise(Event(severity, title, message));

        void Raise(AlertEvent e)
        {
            Log.Insert(0, e);
            if (Log.Count > 200) Log.RemoveAt(Log.Count - 1);
            Fired?.Invoke(e);
        }
    }
}
