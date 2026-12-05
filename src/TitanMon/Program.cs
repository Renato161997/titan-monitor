using System;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.Principal;
using System.Threading;
using System.Windows.Forms;
using TitanMon.Sensors;

namespace TitanMon
{
    static class Program
    {
        // Created by install.ps1; both run elevated, so starting the app never prompts UAC.
        public const string TaskTray = "TitanMon";
        public const string TaskOpen = "TitanMon Apri";

        [STAThread]
        static int Main(string[] args)
        {
            bool Has(string flag) => args.Any(a => a.Equals(flag, StringComparison.OrdinalIgnoreCase));
            if (Has("--version")) { Console.WriteLine(Updater.Current); return 0; }
            if (Has("--selftest")) return SelfTest();

            bool tray = Has("--tray");
            if (!IsElevated())
            {
                if (!RunTask(tray ? TaskTray : TaskOpen))
                {
                    try
                    {
                        Process.Start(new ProcessStartInfo(Application.ExecutablePath, tray ? "--tray" : "")
                        { Verb = "runas", UseShellExecute = true });
                    }
                    catch { }
                }
                return 0;
            }

            using (var mutex = new Mutex(true, @"Local\TitanMon.Instance", out bool first))
            {
                if (!first)
                {
                    try { EventWaitHandle.OpenExisting(@"Local\TitanMon.Show").Set(); } catch { }
                    return 0;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TitanMon.Show"))
                    Application.Run(new App(!tray, show));
                GC.KeepAlive(mutex);
            }
            return 0;
        }

        /// <summary>Loads every dependency and reads the sensors once (used by CI).</summary>
        static int SelfTest()
        {
            try
            {
                using (var sensors = new SensorService())
                {
                    var s = sensors.ReadOnce();
                    var report = Json.Write(new
                    {
                        version = Updater.Current,
                        cpu = s.CpuName,
                        cpuLoad = s.CpuLoad,
                        gpu = s.GpuName,
                        ramUsed = s.RamUsed,
                        hub = s.Hub.ToString(),
                        driver = s.Driver.ToString(),
                        readings = s.Details.Count,
                        ui = File.Exists(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui", "index.html")),
                        webview = typeof(Microsoft.Web.WebView2.Core.CoreWebView2Environment).Assembly.GetName().Version.ToString(),
                        lhm = typeof(LibreHardwareMonitor.Hardware.Computer).Assembly.GetName().Version.ToString(),
                        hidsharp = typeof(HidSharp.DeviceList).Assembly.GetName().Version.ToString(),
                    });
                    Console.WriteLine(report);
                    File.WriteAllText(Path.Combine(Path.GetTempPath(), "titanmon-selftest.json"), report);
                    return s.Details.Count > 0 ? 0 : 2;
                }
            }
            catch (Exception e)
            {
                Console.Error.WriteLine(e);
                return 1;
            }
        }

        static bool IsElevated()
        {
            using (var id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        static bool RunTask(string name)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo("schtasks.exe", $"/run /tn \"{name}\"")
                       { CreateNoWindow = true, UseShellExecute = false }))
                {
                    p.WaitForExit(5000);
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch { return false; }
        }
    }
}
