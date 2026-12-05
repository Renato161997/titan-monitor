using System;
using System.Diagnostics;
using System.Linq;
using System.Text;
using System.Windows.Forms;
using Microsoft.Win32;

namespace TitanMon
{
    /// <summary>Opens a GitHub issue with the system details already filled in.</summary>
    static class Report
    {
        public const string Repo = "https://github.com/Renato161997/titan-monitor";

        public static void Open(Snapshot s)
        {
            var info = Describe(s);
            try { Clipboard.SetText(info); } catch { }
            var url = $"{Repo}/issues/new?template=bug.yml&system={Uri.EscapeDataString(info)}";
            try { Process.Start(url); } catch { }
        }

        public static string Describe(Snapshot s)
        {
            var b = new StringBuilder();
            b.AppendLine($"Titan Monitor {Updater.Current}");
            b.AppendLine(WindowsVersion());
            if (s == null) return b.ToString().TrimEnd();

            b.AppendLine($"CPU: {s.CpuName} · temperature {(s.CpuTemp.HasValue ? "read" : "not read")}");
            b.AppendLine($"GPU: {s.GpuName} · temperature {(s.GpuTemp.HasValue ? "read" : "not read")}");
            b.AppendLine($"Motherboard: {s.Board ?? "not recognised"}");
            b.AppendLine($"PawnIO driver: {s.Driver}");
            var hub = $"Corsair hub: {s.Hub}";
            if (!string.IsNullOrEmpty(s.HubFirmware)) hub += $" · firmware {s.HubFirmware}";
            if (s.Hub != HubState.Ok && !string.IsNullOrEmpty(s.HubDetail)) hub += $" · {s.HubDetail}";
            b.AppendLine(hub);
            if (s.PumpRpm.HasValue) b.AppendLine($"Pump read from: {s.PumpSource}");
            var board = s.Fans.Count(f => f.Source != "iCUE LINK");
            var linked = s.Fans.Count - board;
            b.AppendLine($"Fans: {board} from the motherboard, {linked} from the hub");
            b.AppendLine($"Disks: {s.Disks.Count} · readings: {s.Details.Count(d => d.Value.HasValue)}");
            b.AppendLine($"Network adapters: {s.Adapters.Count}");
            return b.ToString().TrimEnd();
        }

        static string WindowsVersion()
        {
            try
            {
                using (var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    var build = Convert.ToString(k?.GetValue("CurrentBuild"));
                    var name = int.TryParse(build, out var n) && n >= 22000 ? "Windows 11" : "Windows 10";
                    var edition = Convert.ToString(k?.GetValue("EditionID"));
                    var display = Convert.ToString(k?.GetValue("DisplayVersion"));
                    return $"{name} {edition} {display} (build {build}.{k?.GetValue("UBR")})".Replace("  ", " ");
                }
            }
            catch { return Environment.OSVersion.VersionString; }
        }
    }
}
