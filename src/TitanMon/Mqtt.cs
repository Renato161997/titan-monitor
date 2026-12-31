using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace TitanMon
{
    /// <summary>
    /// Publishes readings to an MQTT broker with Home Assistant discovery. A minimal MQTT 3.1.1
    /// client: connect (with a last-will "offline"), QoS 0 publish, keep-alive pings. It never
    /// subscribes, so nothing received from the broker can act on the PC.
    /// </summary>
    sealed class MqttPublisher : IDisposable
    {
        public string State { get; private set; } = "connecting";
        public string Error { get; private set; }
        public event Action Changed;

        readonly string _host, _user, _pass;
        readonly int _port;
        readonly bool _tls;
        readonly string _node, _base;
        readonly Func<Snapshot> _snapshot;
        readonly Func<HealthReport> _health;
        readonly Thread _thread;
        volatile bool _stop;
        Stream _stream;
        TcpClient _tcp;
        readonly object _writeLock = new object();

        const int KeepAlive = 60;
        const int Interval = 10;

        public MqttPublisher(string host, int port, string user, string pass, bool tls,
                             Func<Snapshot> snapshot, Func<HealthReport> health)
        {
            _host = host; _port = port; _user = user; _pass = pass; _tls = tls;
            _snapshot = snapshot; _health = health;
            _node = "titanmon_" + new string(Environment.MachineName.ToLowerInvariant()
                        .Select(c => char.IsLetterOrDigit(c) ? c : '_').ToArray());
            _base = "titanmon/" + _node.Substring("titanmon_".Length);
            _thread = new Thread(Run) { IsBackground = true, Name = "mqtt" };
            _thread.Start();
        }

        void Set(string state, string error = null)
        {
            if (State == state && Error == error) return;
            State = state; Error = error;
            try { Changed?.Invoke(); } catch { }
        }

        void Run()
        {
            int wait = 5;
            while (!_stop)
            {
                try
                {
                    Connect();
                    Set("connected");
                    wait = 5;
                    Discovery();
                    var lastPing = DateTime.UtcNow;
                    while (!_stop)
                    {
                        PublishState();
                        for (int i = 0; i < Interval * 10 && !_stop; i++) Thread.Sleep(100);
                        if ((DateTime.UtcNow - lastPing).TotalSeconds > KeepAlive / 2)
                        {
                            Write(new byte[] { 0xC0, 0x00 }); // PINGREQ
                            lastPing = DateTime.UtcNow;
                        }
                        Drain();
                    }
                }
                catch (Exception e) { if (!_stop) Set("error", e is SocketException se ? se.SocketErrorCode.ToString() : e.Message); }
                Close();
                for (int i = 0; i < wait * 10 && !_stop; i++) Thread.Sleep(100);
                wait = Math.Min(wait * 2, 300);
            }
        }

        void Connect()
        {
            _tcp = new TcpClient { ReceiveTimeout = 10000, SendTimeout = 10000 };
            var connect = _tcp.BeginConnect(_host, _port, null, null);
            if (!connect.AsyncWaitHandle.WaitOne(10000)) throw new IOException("timeout");
            _tcp.EndConnect(connect);
            Stream stream = _tcp.GetStream();
            if (_tls)
            {
                var ssl = new SslStream(stream, false);
                ssl.AuthenticateAsClient(_host);
                stream = ssl;
            }
            _stream = stream;

            var flags = 0x02 | 0x04 | 0x20; // clean session, will flag, will retain (QoS 0)
            if (!string.IsNullOrEmpty(_user)) flags |= 0x80;
            if (!string.IsNullOrEmpty(_user) && !string.IsNullOrEmpty(_pass)) flags |= 0x40;
            var body = new List<byte>();
            body.AddRange(Str("MQTT"));
            body.Add(4); // protocol level 3.1.1
            body.Add((byte)flags);
            body.Add(KeepAlive >> 8); body.Add(KeepAlive & 0xFF);
            body.AddRange(Str(_node + "_" + Guid.NewGuid().ToString("N").Substring(0, 6)));
            body.AddRange(Str(_base + "/status"));
            body.AddRange(Str("offline"));
            if ((flags & 0x80) != 0) body.AddRange(Str(_user));
            if ((flags & 0x40) != 0) body.AddRange(Str(_pass));
            Write(Packet(0x10, body));

            var ack = new byte[4];
            ReadExactly(ack);
            if (ack[0] != 0x20) throw new IOException("unexpected reply");
            if (ack[3] != 0)
                throw new IOException(ack[3] == 4 || ack[3] == 5 ? L.T("wrong user or password", "utente o password errati") : $"refused ({ack[3]})");
            Publish(_base + "/status", "online", true);
        }

        /* ── Home Assistant discovery ─────────────────────────── */

        void Discovery()
        {
            var device = new Dictionary<string, object>
            {
                ["identifiers"] = new[] { _node },
                ["name"] = "Titan Monitor " + Environment.MachineName,
                ["manufacturer"] = "Titan Monitor",
                ["model"] = "Windows PC",
                ["sw_version"] = Updater.Current,
            };
            var s = _snapshot();
            void Sensor(string key, string name, string unit, string cls, int digits, bool when = true, string icon = null)
            {
                if (!when) return;
                var cfg = new Dictionary<string, object>
                {
                    ["name"] = name, ["unique_id"] = _node + "_" + key, ["object_id"] = _node + "_" + key,
                    ["state_topic"] = _base + "/state", ["value_template"] = "{{ value_json." + key + " }}",
                    ["availability_topic"] = _base + "/status", ["device"] = device,
                    ["state_class"] = "measurement",
                };
                if (unit != null) cfg["unit_of_measurement"] = unit;
                if (cls != null) cfg["device_class"] = cls;
                if (icon != null) cfg["icon"] = icon;
                if (digits >= 0) cfg["suggested_display_precision"] = digits;
                Publish($"homeassistant/sensor/{_node}/{key}/config", Json.Write(cfg), true);
            }
            bool cooler = s == null || s.CoolerSeen || s.LiquidTemp.HasValue || s.PumpRpm.HasValue;
            Sensor("cpu_temp", "CPU temperature", "°C", "temperature", 1);
            Sensor("cpu_load", "CPU load", "%", null, 0, icon: "mdi:cpu-64-bit");
            Sensor("cpu_power", "CPU power", "W", "power", 0);
            Sensor("gpu_temp", "GPU temperature", "°C", "temperature", 1);
            Sensor("gpu_load", "GPU load", "%", null, 0, icon: "mdi:expansion-card");
            Sensor("gpu_power", "GPU power", "W", "power", 0);
            Sensor("ram_load", "Memory used", "%", null, 0, icon: "mdi:memory");
            Sensor("net_down", "Download", "Mbit/s", "data_rate", 1);
            Sensor("net_up", "Upload", "Mbit/s", "data_rate", 1);
            Sensor("liquid_temp", "Liquid temperature", "°C", "temperature", 1, cooler);
            Sensor("pump_rpm", "Pump speed", "rpm", null, 0, cooler, "mdi:pump");
            Sensor("fans_rpm", "Radiator fans", "rpm", null, 0, cooler, "mdi:fan");
            Sensor("room_temp", "Room temperature", "°C", "temperature", 1, s?.Ambient != null);
            // Text sensor without a unit or state class.
            Publish($"homeassistant/sensor/{_node}/cooling_health/config", Json.Write(new Dictionary<string, object>
            {
                ["name"] = "Cooling health", ["unique_id"] = _node + "_cooling_health", ["object_id"] = _node + "_cooling_health",
                ["state_topic"] = _base + "/state", ["value_template"] = "{{ value_json.cooling_health }}",
                ["availability_topic"] = _base + "/status", ["device"] = device, ["icon"] = "mdi:heart-pulse",
            }), true);
        }

        void PublishState()
        {
            var s = _snapshot();
            if (s == null) return;
            var h = _health();
            var state = new Dictionary<string, object>
            {
                ["cpu_temp"] = Json.R(s.CpuTemp), ["cpu_load"] = Json.R(s.CpuLoad, 0), ["cpu_power"] = Json.R(s.CpuPower, 0),
                ["gpu_temp"] = Json.R(s.GpuTemp), ["gpu_load"] = Json.R(s.GpuLoad, 0), ["gpu_power"] = Json.R(s.GpuPower, 0),
                ["ram_load"] = Json.R(s.RamLoad, 0),
                ["net_down"] = Json.R(s.Net?.Down / 1e6), ["net_up"] = Json.R(s.Net?.Up / 1e6),
                ["liquid_temp"] = Json.R(s.LiquidTemp), ["pump_rpm"] = Json.R(s.PumpRpm, 0), ["fans_rpm"] = Json.R(s.FanAvgRpm, 0),
                ["room_temp"] = Json.R(s.Ambient),
                ["cooling_health"] = h?.Status ?? "collecting",
            };
            Publish(_base + "/state", Json.Write(state), false);
        }

        /* ── MQTT framing ─────────────────────────────────────── */

        void Publish(string topic, string payload, bool retain)
        {
            var body = new List<byte>();
            body.AddRange(Str(topic));
            body.AddRange(Encoding.UTF8.GetBytes(payload));
            Write(Packet((byte)(0x30 | (retain ? 1 : 0)), body));
        }

        static byte[] Packet(byte header, List<byte> body)
        {
            var p = new List<byte> { header };
            int len = body.Count;
            do
            {
                byte b = (byte)(len % 128);
                len /= 128;
                if (len > 0) b |= 0x80;
                p.Add(b);
            } while (len > 0);
            p.AddRange(body);
            return p.ToArray();
        }

        static IEnumerable<byte> Str(string s)
        {
            var b = Encoding.UTF8.GetBytes(s);
            return new[] { (byte)(b.Length >> 8), (byte)(b.Length & 0xFF) }.Concat(b);
        }

        void Write(byte[] data)
        {
            lock (_writeLock) { _stream.Write(data, 0, data.Length); _stream.Flush(); }
        }

        // Discards PINGRESP and anything else the broker sends; detects a closed connection.
        void Drain()
        {
            if (_tcp.Client.Poll(0, SelectMode.SelectRead))
            {
                if (_tcp.Available == 0) throw new IOException(L.T("connection closed", "connessione chiusa"));
                var buf = new byte[Math.Min(_tcp.Available, 4096)];
                _stream.Read(buf, 0, buf.Length);
            }
        }

        void ReadExactly(byte[] buf)
        {
            int read = 0;
            while (read < buf.Length)
            {
                int n = _stream.Read(buf, read, buf.Length - read);
                if (n == 0) throw new IOException(L.T("connection closed", "connessione chiusa"));
                read += n;
            }
        }

        void Close()
        {
            try { _stream?.Dispose(); } catch { }
            try { _tcp?.Close(); } catch { }
            _stream = null; _tcp = null;
        }

        public void Dispose()
        {
            _stop = true;
            try
            {
                // Say goodbye properly so Home Assistant marks the device unavailable at once.
                if (_stream != null)
                {
                    Publish(_base + "/status", "offline", true);
                    Write(new byte[] { 0xE0, 0x00 }); // DISCONNECT
                }
            }
            catch { }
            Close();
        }
    }
}
