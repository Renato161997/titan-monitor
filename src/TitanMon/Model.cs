using System;
using System.Collections.Generic;

using TitanMon.Sensors;

namespace TitanMon
{
    public sealed class Reading
    {
        public string Group;
        public string Label;
        public double? Value;
        public string Unit;

        public Reading(string group, string label, double? value, string unit)
        {
            Group = group;
            Label = label;
            Value = value;
            Unit = unit;
        }
    }

    public sealed class Fan
    {
        public string Name;
        public string Source;
        public double? Rpm;
    }

    public sealed class Disk
    {
        public string Name;
        public double? Temp;
        public double? Used;
    }

    public enum HubState { NotFound, Ok, Locked, Busy, Error }

    public enum DriverState { Ok, NotInstalled, Stopped, Unavailable }

    public sealed class Snapshot
    {
        public DateTime Time = DateTime.Now;

        public string CpuName = "CPU";
        public double? CpuTemp, CpuLoad, CpuPower, CpuClock, CpuVoltage;

        public string GpuName = "GPU";
        public double? GpuTemp, GpuHotSpot, GpuLoad, GpuPower, GpuClock, GpuFan, VramUsed, VramTotal;

        public double? RamUsed, RamTotal, RamLoad;

        public string CoolerName = "Corsair TITAN";
        public double? LiquidTemp, PumpRpm, FanAvgRpm;
        /// <summary>Lowest fan sensor temperature (iCUE LINK QX): air entering the case.</summary>
        public double? Ambient;
        public string PumpSource;
        public HubState Hub = HubState.NotFound;
        public string HubDetail = "";
        public string HubFirmware = "";

        public string Board;
        public DriverState Driver = DriverState.Ok;
        public bool CoolerSeen;

        public NetAdapter Net;
        public long NetSessionDown, NetSessionUp;
        public readonly List<NetAdapter> Adapters = new List<NetAdapter>();

        public readonly List<Fan> Fans = new List<Fan>();
        public readonly List<Disk> Disks = new List<Disk>();
        public readonly List<Reading> Details = new List<Reading>();
    }
}
