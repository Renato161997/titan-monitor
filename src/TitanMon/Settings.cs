using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace TitanMon
{
    public sealed class Settings
    {
        public double LiquidMax = 45;
        public double CpuMax = 95;
        public double GpuMax = 85;
        public double PumpMin = 600;
        public bool Sound = true;
        public string TrayMetric = "liquid";
        public string PumpHeader = "";
        public bool AutoUpdate = true;
        public string SkipVersion = "";
        public bool CoolerSeen;
        public string LastVersion = "";
        public string Language = "auto";
        public bool SessionNotify = true;
        public string DiscordUrl = "";
        public string DiscordUser = "";
        public bool DiscordAlerts = true;
        public bool DiscordSessions;
        /// <summary>Start of the cooler health reference; moved to now after cleaning.</summary>
        public DateTime BaselineStart = DateTime.Now;
        public DateTime LastHealthAlert = DateTime.MinValue;
        public bool WebEnabled;
        public int WebPort = 8765;
        public string WebCode = "";
        public bool MqttEnabled, MqttTls;
        public string MqttHost = "", MqttUser = "";
        public int MqttPort = 1883;
        /// <summary>Kept encrypted for this Windows user (DPAPI) in settings.ini.</summary>
        public string MqttPass = "";

        static readonly string Dir = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitanMon");
        static string FilePath => Path.Combine(Dir, "settings.ini");

        public static Settings Load()
        {
            var s = new Settings();
            try
            {
                if (!File.Exists(FilePath))
                {
                    // Before 1.0.1 the app was used only with a TITAN: its data folder means a cooler.
                    // Saved right away, so the folder created from now on does not count.
                    s.CoolerSeen = Directory.Exists(Dir);
                    s.Save();
                    return s;
                }
                var kv = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                foreach (var line in File.ReadAllLines(FilePath))
                {
                    var p = line.Split(new[] { '=' }, 2);
                    if (p.Length == 2) kv[p[0].Trim()] = p[1].Trim();
                }
                s.LiquidMax = Num(kv, "LiquidMax", s.LiquidMax, 25, 70);
                s.CpuMax = Num(kv, "CpuMax", s.CpuMax, 50, 110);
                s.GpuMax = Num(kv, "GpuMax", s.GpuMax, 50, 100);
                s.PumpMin = Num(kv, "PumpMin", s.PumpMin, 0, 5000);
                s.Sound = Bool(kv, "Sound", s.Sound);
                s.AutoUpdate = Bool(kv, "AutoUpdate", s.AutoUpdate);
                // Settings saved before 1.0.1 come from TITAN owners.
                s.CoolerSeen = Bool(kv, "CoolerSeen", true);
                if (kv.TryGetValue("TrayMetric", out var m)) s.TrayMetric = m == "cpu" ? "cpu" : "liquid";
                if (kv.TryGetValue("PumpHeader", out var h)) s.PumpHeader = h;
                if (kv.TryGetValue("Language", out var lg)) s.Language = LanguageOrAuto(lg);
                s.SessionNotify = Bool(kv, "SessionNotify", s.SessionNotify);
                if (kv.TryGetValue("DiscordUrl", out var du)) s.DiscordUrl = du;
                if (kv.TryGetValue("DiscordUser", out var dn)) s.DiscordUser = dn;
                s.DiscordAlerts = Bool(kv, "DiscordAlerts", s.DiscordAlerts);
                s.DiscordSessions = Bool(kv, "DiscordSessions", s.DiscordSessions);
                if (kv.TryGetValue("BaselineStart", out var bs) && DateTime.TryParse(bs, CultureInfo.InvariantCulture, DateTimeStyles.None, out var b)) s.BaselineStart = b;
                else { s.BaselineStart = DateTime.Now; s.Save(); }
                s.WebEnabled = Bool(kv, "WebEnabled", false);
                if (kv.TryGetValue("WebPort", out var wp) && int.TryParse(wp, out var wpi) && wpi >= 1024 && wpi <= 65535) s.WebPort = wpi;
                if (kv.TryGetValue("WebCode", out var wc)) s.WebCode = wc;
                s.MqttEnabled = Bool(kv, "MqttEnabled", false);
                s.MqttTls = Bool(kv, "MqttTls", false);
                if (kv.TryGetValue("MqttHost", out var mh)) s.MqttHost = mh;
                if (kv.TryGetValue("MqttUser", out var mu)) s.MqttUser = mu;
                if (kv.TryGetValue("MqttPort", out var mp) && int.TryParse(mp, out var mpi) && mpi > 0 && mpi <= 65535) s.MqttPort = mpi;
                if (kv.TryGetValue("MqttPass", out var mw)) s.MqttPass = Unprotect(mw);
                if (kv.TryGetValue("LastHealthAlert", out var ha) && DateTime.TryParse(ha, CultureInfo.InvariantCulture, DateTimeStyles.None, out var a)) s.LastHealthAlert = a;
                if (kv.TryGetValue("SkipVersion", out var v)) s.SkipVersion = v;
                // Missing in files written before 1.0.2: the app has just been updated.
                s.LastVersion = kv.TryGetValue("LastVersion", out var lv) ? lv : "1.0.1";
            }
            catch { }
            return s;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Dir);
                var c = CultureInfo.InvariantCulture;
                File.WriteAllLines(FilePath, new[]
                {
                    "LiquidMax=" + LiquidMax.ToString(c),
                    "CpuMax=" + CpuMax.ToString(c),
                    "GpuMax=" + GpuMax.ToString(c),
                    "PumpMin=" + PumpMin.ToString(c),
                    "Sound=" + (Sound ? "1" : "0"),
                    "TrayMetric=" + TrayMetric,
                    "PumpHeader=" + PumpHeader,
                    "AutoUpdate=" + (AutoUpdate ? "1" : "0"),
                    "SkipVersion=" + SkipVersion,
                    "CoolerSeen=" + (CoolerSeen ? "1" : "0"),
                    "LastVersion=" + LastVersion,
                    "Language=" + Language,
                    "SessionNotify=" + (SessionNotify ? "1" : "0"),
                    "DiscordUrl=" + DiscordUrl,
                    "DiscordUser=" + DiscordUser,
                    "DiscordAlerts=" + (DiscordAlerts ? "1" : "0"),
                    "DiscordSessions=" + (DiscordSessions ? "1" : "0"),
                    "BaselineStart=" + BaselineStart.ToString("s", c),
                    "LastHealthAlert=" + LastHealthAlert.ToString("s", c),
                    "WebEnabled=" + (WebEnabled ? "1" : "0"),
                    "WebPort=" + WebPort.ToString(c),
                    "WebCode=" + WebCode,
                    "MqttEnabled=" + (MqttEnabled ? "1" : "0"),
                    "MqttHost=" + MqttHost,
                    "MqttPort=" + MqttPort.ToString(c),
                    "MqttUser=" + MqttUser,
                    "MqttPass=" + Protect(MqttPass),
                    "MqttTls=" + (MqttTls ? "1" : "0"),
                });
            }
            catch { }
        }

        static string Protect(string plain)
        {
            if (string.IsNullOrEmpty(plain)) return "";
            try
            {
                var data = System.Security.Cryptography.ProtectedData.Protect(
                    System.Text.Encoding.UTF8.GetBytes(plain), null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                return "dpapi:" + Convert.ToBase64String(data);
            }
            catch { return ""; }
        }

        static string Unprotect(string stored)
        {
            if (string.IsNullOrEmpty(stored) || !stored.StartsWith("dpapi:")) return "";
            try
            {
                var data = System.Security.Cryptography.ProtectedData.Unprotect(
                    Convert.FromBase64String(stored.Substring(6)), null, System.Security.Cryptography.DataProtectionScope.CurrentUser);
                return System.Text.Encoding.UTF8.GetString(data);
            }
            catch { return ""; }
        }

        public static string LanguageOrAuto(string v) => v == "en" || v == "it" ? v : "auto";

        public static double Clamp(double v, double lo, double hi) => Math.Max(lo, Math.Min(hi, v));

        static double Num(Dictionary<string, string> kv, string key, double fallback, double lo, double hi) =>
            kv.TryGetValue(key, out var raw) && double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var v)
                ? Clamp(v, lo, hi) : fallback;

        static bool Bool(Dictionary<string, string> kv, string key, bool fallback) =>
            kv.TryGetValue(key, out var raw) ? raw == "1" || raw.Equals("true", StringComparison.OrdinalIgnoreCase) : fallback;
    }
}
