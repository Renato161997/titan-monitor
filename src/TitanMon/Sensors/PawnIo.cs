using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.ServiceProcess;
using Microsoft.Win32.SafeHandles;

namespace TitanMon.Sensors
{
    /// <summary>
    /// PawnIO is the kernel driver LibreHardwareMonitor uses for CPU temperature, clock,
    /// power and the motherboard Super I/O (fan and pump headers).
    /// </summary>
    static class PawnIo
    {
        const string ServiceName = "PawnIO";
        const string DevicePath = @"\\?\GLOBALROOT\Device\PawnIO";

        public static DriverState Check(out string detail)
        {
            detail = "";
            try
            {
                using (var sc = new ServiceController(ServiceName))
                {
                    var status = sc.Status;
                    if (status != ServiceControllerStatus.Running)
                    {
                        detail = "Servizio " + status;
                        return DriverState.Stopped;
                    }
                }
            }
            catch (InvalidOperationException)
            {
                return DriverState.NotInstalled;
            }

            using (var h = CreateFile(DevicePath, 0xC0000000, 3, IntPtr.Zero, 3, 0, IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    detail = "Errore " + Marshal.GetLastWin32Error();
                    return DriverState.Unavailable;
                }
            }
            return DriverState.Ok;
        }

        /// <summary>Starts the service; reinstalls PawnIO with winget when that is not enough.</summary>
        public static bool Repair()
        {
            if (Run("sc.exe", "start " + ServiceName, 15000) && Check(out _) == DriverState.Ok) return true;
            Run("winget.exe", "install --id namazso.PawnIO -e --silent --force --accept-source-agreements --accept-package-agreements", 180000);
            Run("sc.exe", "start " + ServiceName, 15000);
            return Check(out _) == DriverState.Ok;
        }

        static bool Run(string file, string args, int timeoutMs)
        {
            try
            {
                using (var p = Process.Start(new ProcessStartInfo(file, args) { CreateNoWindow = true, UseShellExecute = false }))
                {
                    if (!p.WaitForExit(timeoutMs)) return false;
                    return p.ExitCode == 0;
                }
            }
            catch { return false; }
        }

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security,
            uint disposition, uint flags, IntPtr template);
    }
}
