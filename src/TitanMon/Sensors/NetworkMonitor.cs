using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Net.NetworkInformation;
using System.Net.Sockets;

namespace TitanMon.Sensors
{
    public sealed class NetAdapter
    {
        public string Name;
        public string Kind;
        public double? Down, Up;   // bit/s
        public long? LinkSpeed;    // bit/s
        public bool Primary;
    }

    /// <summary>Per-adapter throughput from the interface byte counters.</summary>
    sealed class NetworkMonitor
    {
        static readonly TimeSpan Rescan = TimeSpan.FromSeconds(15);

        sealed class Counter { public long Rx, Tx; public long At; }

        readonly Dictionary<string, Counter> _last = new Dictionary<string, Counter>();
        NetworkInterface[] _nics = new NetworkInterface[0];
        string _primary;
        DateTime _scanAt = DateTime.MinValue;

        public long SessionDown, SessionUp; // bytes on the primary adapter since start

        public List<NetAdapter> Poll()
        {
            if (DateTime.UtcNow >= _scanAt) Scan();
            var list = new List<NetAdapter>();
            long now = Stopwatch.GetTimestamp();
            foreach (var nic in _nics)
            {
                long rx, tx;
                try
                {
                    var st = nic.GetIPStatistics();
                    rx = st.BytesReceived;
                    tx = st.BytesSent;
                }
                catch { continue; }

                var a = new NetAdapter
                {
                    Name = nic.Name,
                    Kind = Kind(nic),
                    Primary = nic.Id == _primary,
                };
                try { if (nic.Speed > 0) a.LinkSpeed = nic.Speed; } catch { }

                if (_last.TryGetValue(nic.Id, out var prev) && rx >= prev.Rx && tx >= prev.Tx)
                {
                    double sec = (now - prev.At) / (double)Stopwatch.Frequency;
                    if (sec > 0.2)
                    {
                        a.Down = (rx - prev.Rx) * 8 / sec;
                        a.Up = (tx - prev.Tx) * 8 / sec;
                        if (a.Primary)
                        {
                            SessionDown += rx - prev.Rx;
                            SessionUp += tx - prev.Tx;
                        }
                    }
                }
                _last[nic.Id] = new Counter { Rx = rx, Tx = tx, At = now };
                list.Add(a);
            }
            return list.OrderByDescending(x => x.Primary).ThenBy(x => x.Name).ToList();
        }

        void Scan()
        {
            _scanAt = DateTime.UtcNow + Rescan;
            try
            {
                _nics = NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == OperationalStatus.Up &&
                                n.NetworkInterfaceType != NetworkInterfaceType.Loopback &&
                                n.NetworkInterfaceType != NetworkInterfaceType.Tunnel)
                    .ToArray();
            }
            catch { _nics = new NetworkInterface[0]; }

            // The adapter that carries the default route: an IPv4 gateway, physical before virtual.
            var withGateway = _nics.Where(HasGateway).ToList();
            var primary = withGateway.FirstOrDefault(n => !IsVirtual(n)) ?? withGateway.FirstOrDefault()
                          ?? _nics.FirstOrDefault(n => !IsVirtual(n));
            _primary = primary?.Id;

            var ids = new HashSet<string>(_nics.Select(n => n.Id));
            foreach (var gone in _last.Keys.Where(k => !ids.Contains(k)).ToList()) _last.Remove(gone);
        }

        static bool HasGateway(NetworkInterface n)
        {
            try
            {
                return n.GetIPProperties().GatewayAddresses.Any(g =>
                    g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(System.Net.IPAddress.Any));
            }
            catch { return false; }
        }

        static readonly string[] VirtualHints =
            { "virtual", "vethernet", "hyper-v", "vmware", "virtualbox", "tap-", "wireguard", "tailscale", "zerotier", "vpn", "npcap", "loopback" };

        static bool IsVirtual(NetworkInterface n)
        {
            var text = (n.Name + " " + n.Description).ToLowerInvariant();
            return VirtualHints.Any(text.Contains);
        }

        static string Kind(NetworkInterface n)
        {
            if (IsVirtual(n)) return "Virtuale";
            switch (n.NetworkInterfaceType)
            {
                case NetworkInterfaceType.Wireless80211: return "Wi-Fi";
                case NetworkInterfaceType.Ethernet:
                case NetworkInterfaceType.GigabitEthernet:
                case NetworkInterfaceType.FastEthernetT:
                case NetworkInterfaceType.FastEthernetFx:
                case NetworkInterfaceType.Ethernet3Megabit: return "Ethernet";
                case NetworkInterfaceType.Wwanpp:
                case NetworkInterfaceType.Wwanpp2: return "Cellulare";
                default: return "Rete";
            }
        }
    }
}
