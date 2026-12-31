using System.Collections.Generic;
using System.Linq;

namespace TitanMon
{
    /// <summary>Messages sent to the interface.</summary>
    static class Payload
    {
        public static object Tick(Snapshot s, AlertEngine alerts) => new Dictionary<string, object>
        {
            ["type"] = "tick",
            ["t"] = Json.Epoch(s.Time),
            ["driver"] = s.Driver.ToString().ToLowerInvariant(),
            ["hub"] = new Dictionary<string, object>
            {
                ["state"] = s.Hub.ToString().ToLowerInvariant(),
                ["detail"] = s.HubDetail,
                ["firmware"] = s.HubFirmware,
                ["name"] = s.CoolerName,
                ["pumpSource"] = s.PumpSource,
                ["board"] = s.Board,
                ["seen"] = s.CoolerSeen,
            },
            ["cooler"] = new Dictionary<string, object>
            {
                ["liquid"] = Json.R(s.LiquidTemp),
                ["pump"] = Json.R(s.PumpRpm, 0),
                ["fans"] = Json.R(s.FanAvgRpm, 0),
            },
            ["cpu"] = new Dictionary<string, object>
            {
                ["name"] = s.CpuName,
                ["temp"] = Json.R(s.CpuTemp),
                ["load"] = Json.R(s.CpuLoad, 0),
                ["power"] = Json.R(s.CpuPower),
                ["clock"] = Json.R(s.CpuClock, 0),
                ["voltage"] = Json.R(s.CpuVoltage, 3),
            },
            ["gpu"] = new Dictionary<string, object>
            {
                ["name"] = s.GpuName,
                ["temp"] = Json.R(s.GpuTemp),
                ["hot"] = Json.R(s.GpuHotSpot),
                ["load"] = Json.R(s.GpuLoad, 0),
                ["power"] = Json.R(s.GpuPower),
                ["clock"] = Json.R(s.GpuClock, 0),
                ["fan"] = Json.R(s.GpuFan, 0),
                ["vramUsed"] = Json.R(s.VramUsed, 0),
                ["vramTotal"] = Json.R(s.VramTotal, 0),
            },
            ["ram"] = new Dictionary<string, object>
            {
                ["used"] = Json.R(s.RamUsed),
                ["total"] = Json.R(s.RamTotal),
                ["load"] = Json.R(s.RamLoad, 0),
            },
            ["net"] = new Dictionary<string, object>
            {
                ["name"] = s.Net?.Name,
                ["kind"] = s.Net?.Kind,
                ["down"] = Json.R(s.Net?.Down, 0),
                ["up"] = Json.R(s.Net?.Up, 0),
                ["link"] = s.Net?.LinkSpeed,
                ["rx"] = s.NetSessionDown,
                ["tx"] = s.NetSessionUp,
                ["adapters"] = s.Adapters.Select(a => new Dictionary<string, object>
                {
                    ["name"] = a.Name, ["kind"] = a.Kind, ["primary"] = a.Primary,
                    ["down"] = Json.R(a.Down, 0), ["up"] = Json.R(a.Up, 0),
                }).ToList(),
            },
            ["disks"] = s.Disks.Select(d => new Dictionary<string, object>
            {
                ["name"] = d.Name, ["temp"] = Json.R(d.Temp, 0), ["used"] = Json.R(d.Used, 0),
            }).ToList(),
            ["fans"] = s.Fans.Select(f => new Dictionary<string, object>
            {
                ["name"] = f.Name, ["source"] = f.Source, ["rpm"] = Json.R(f.Rpm, 0),
            }).ToList(),
            ["details"] = s.Details.Select(r => new Dictionary<string, object>
            {
                ["g"] = r.Group, ["l"] = r.Label, ["v"] = Json.R(r.Value, 2), ["u"] = r.Unit,
            }).ToList(),
            ["alerts"] = alerts.Log.Take(50).Select(a => new Dictionary<string, object>
            {
                ["t"] = Json.Epoch(a.Time), ["sev"] = a.Severity.ToString().ToLowerInvariant(),
                ["title"] = a.Title, ["msg"] = a.Message,
            }).ToList(),
        };

        public static object Health(HealthReport r) => new Dictionary<string, object>
        {
            ["type"] = "health",
            ["kind"] = r.Kind,
            ["status"] = r.Status,
            ["ambient"] = r.Ambient,
            ["baselineStart"] = Json.Epoch(r.BaselineStart),
            ["baselineEnd"] = r.BaselineEnd.HasValue ? Json.Epoch(r.BaselineEnd.Value) : (long?)null,
            ["baselineMinutes"] = r.BaselineMinutes,
            ["needed"] = HealthModel.BaselineNeeded,
            ["power"] = Json.R(r.TypicalPower, 0),
            ["weeks"] = r.Weeks,
            ["metrics"] = r.Metrics.Select(m => new Dictionary<string, object>
            {
                ["key"] = m.Key, ["status"] = m.Status, ["base"] = Json.R(m.Base, 2), ["now"] = Json.R(m.Now, 2),
                ["delta"] = Json.R(m.Delta, 1), ["count"] = m.NowCount,
                ["weekly"] = m.Weekly.Select(v => Json.R(v, 2)).ToList(),
            }).ToList(),
        };

        public sealed class Network
        {
            public List<string> WebUrls = new List<string>();
            public string WebError, MqttState, MqttError;
        }

        /// <summary>What a browser on the network may see: thresholds only, no addresses or secrets.</summary>
        public static object PublicSettings(Settings c) => new Dictionary<string, object>
        {
            ["type"] = "settings",
            ["settings"] = new Dictionary<string, object>
            {
                ["liquidMax"] = c.LiquidMax, ["pumpMin"] = c.PumpMin, ["cpuMax"] = c.CpuMax, ["gpuMax"] = c.GpuMax,
                ["trayMetric"] = c.TrayMetric, ["pumpHeader"] = c.PumpHeader,
            },
        };

        public static object Settings(Settings c, bool saved, Network n = null) => new Dictionary<string, object>
        {
            ["type"] = "settings",
            ["saved"] = saved,
            ["lang"] = L.Code,
            ["settings"] = new Dictionary<string, object>
            {
                ["liquidMax"] = c.LiquidMax,
                ["pumpMin"] = c.PumpMin,
                ["cpuMax"] = c.CpuMax,
                ["gpuMax"] = c.GpuMax,
                ["sound"] = c.Sound,
                ["trayMetric"] = c.TrayMetric,
                ["pumpHeader"] = c.PumpHeader,
                ["autoUpdate"] = c.AutoUpdate,
                ["language"] = c.Language,
                ["sessionNotify"] = c.SessionNotify,
                ["discordUrl"] = c.DiscordUrl,
                ["discordUser"] = c.DiscordUser,
                ["discordAlerts"] = c.DiscordAlerts,
                ["discordSessions"] = c.DiscordSessions,
                ["webEnabled"] = c.WebEnabled,
                ["webPort"] = c.WebPort,
                ["webCode"] = c.WebCode,
                ["webUrls"] = n?.WebUrls,
                ["webError"] = n?.WebError,
                ["mqttEnabled"] = c.MqttEnabled,
                ["mqttHost"] = c.MqttHost,
                ["mqttPort"] = c.MqttPort,
                ["mqttUser"] = c.MqttUser,
                ["mqttHasPass"] = !string.IsNullOrEmpty(c.MqttPass),
                ["mqttTls"] = c.MqttTls,
                ["mqttState"] = n?.MqttState,
                ["mqttError"] = n?.MqttError,
            },
        };
    }
}
