using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using HidSharp;

namespace TitanMon.Sensors
{
    public sealed class IcueReading
    {
        public HubState State;
        public string Detail = "";
        public string Firmware = "";
        public List<LinkDevice> Devices = new List<LinkDevice>();
        public Dictionary<int, double> Rpm = new Dictionary<int, double>();
        public Dictionary<int, double> Temp = new Dictionary<int, double>();
    }

    /// <summary>
    /// Read-only client for the Corsair iCUE LINK System Hub (1B1C:0C3F).
    /// Only firmware, open/close endpoint and read commands are ever sent: the hub keeps
    /// controlling pump and fans with its own firmware profile.
    /// </summary>
    public sealed class IcueLinkReader : IDisposable
    {
        const int VendorId = 0x1b1c;
        const int ProductId = 0x0c3f;
        const int LightingNodeCore = 0x0c1a;
        const byte ErrIncorrectMode = 0x03;

        static readonly byte[] AllowedCommands = { 0x02, 0x05, 0x0d, 0x08 };
        static readonly byte[] CmdFirmware = { 0x02, 0x13 };
        static readonly byte[] CmdOpen = { 0x0d, 0x01 };
        static readonly byte[] CmdClose = { 0x05, 0x01, 0x01 };
        static readonly byte[] CmdRead = { 0x08, 0x01 };
        static readonly byte[] EpSpeeds = { 0x17 };
        static readonly byte[] EpTemps = { 0x21 };
        static readonly byte[] EpDevices = { 0x36 };
        static readonly byte[] DtSpeeds = { 0x25, 0x00 };
        static readonly byte[] DtTemps = { 0x10, 0x00 };
        static readonly byte[] DtDevices = { 0x21, 0x00 };

        sealed class HubError : Exception
        {
            public readonly byte Code;
            public HubError(byte code) : base("hub error 0x" + code.ToString("x2")) { Code = code; }
        }

        HidStream _stream;
        int _outLen, _inLen;
        string _firmware = "";
        bool _twoPartDevices;
        List<LinkDevice> _devices = new List<LinkDevice>();
        DateTime _devicesAt = DateTime.MinValue;
        DateTime _retryAt = DateTime.MinValue;
        HubState _state = HubState.NotFound;
        string _detail = "";

        public IcueReading Poll()
        {
            var r = new IcueReading();
            if (DateTime.UtcNow >= _retryAt)
            {
                try
                {
                    if (!EnsureOpen())
                    {
                        Set(HubState.NotFound, NotFoundDetail(), 15);
                    }
                    else
                    {
                        if (_devices.Count == 0 || (DateTime.UtcNow - _devicesAt).TotalSeconds > 60)
                        {
                            _devices = ReadDevices();
                            _devicesAt = DateTime.UtcNow;
                        }
                        r.Rpm = ParseSensors(ReadEndpoint(EpSpeeds, DtSpeeds), false);
                        r.Temp = ParseSensors(ReadEndpoint(EpTemps, DtTemps), true);
                        Set(HubState.Ok, "", 0);
                    }
                }
                catch (HubError e) when (e.Code == ErrIncorrectMode)
                {
                    Set(HubState.Locked, L.T("The hub only answers in software mode (iCUE).", "Il hub risponde solo in modalità software (iCUE)."), 120);
                    Close();
                }
                catch (HubError e)
                {
                    Set(HubState.Error, L.T("The hub answered with ", "Il hub ha risposto con ") + e.Message + ".", 20);
                    Close();
                }
                catch (UnauthorizedAccessException)
                {
                    Set(HubState.Busy, L.T("Another program is using the hub (iCUE, SignalRGB, FanControl).", "Il hub è usato da un altro programma (iCUE, SignalRGB, FanControl)."), 30);
                    Close();
                }
                catch (Exception e) when (e is TimeoutException || e is IOException || e is ObjectDisposedException)
                {
                    Set(HubState.Error, L.T("The hub does not respond.", "Il hub non risponde."), 10);
                    Close();
                }
            }
            r.State = _state;
            r.Detail = _detail;
            r.Firmware = _firmware;
            r.Devices = _devices;
            return r;
        }

        void Set(HubState state, string detail, int retrySeconds)
        {
            _state = state;
            _detail = detail;
            _retryAt = retrySeconds > 0 ? DateTime.UtcNow.AddSeconds(retrySeconds) : DateTime.MinValue;
        }

        static string NotFoundDetail()
        {
            try
            {
                if (DeviceList.Local.GetHidDevices(VendorId).Any(d => d.ProductID == LightingNodeCore))
                    return L.T("Windows sees only the Lighting Node CORE, not the System Hub.", "Windows vede solo il Lighting Node CORE, non il System Hub.");
            }
            catch { }
            return L.T("The System Hub is not connected over USB.", "Il System Hub non è collegato alla USB.");
        }

        bool EnsureOpen()
        {
            if (_stream != null) return true;
            var device = DeviceList.Local.GetHidDevices(VendorId, ProductId)
                .Where(d => SafeLength(d.GetMaxOutputReportLength) > 0)
                .OrderByDescending(d => SafeLength(d.GetMaxOutputReportLength))
                .FirstOrDefault();
            if (device == null) return false;

            _outLen = device.GetMaxOutputReportLength();
            _inLen = Math.Max(device.GetMaxInputReportLength(), 64);
            if (!device.TryOpen(out _stream)) throw new UnauthorizedAccessException();
            _stream.ReadTimeout = 1000;
            _stream.WriteTimeout = 1000;

            var fw = Send(CmdFirmware, null, null);
            int major = fw[4], minor = fw[5], build = fw[6] | (fw[7] << 8);
            _firmware = $"{major}.{minor}.{build}";
            _twoPartDevices = (major == 2 && minor >= 5) || major >= 3;
            return true;
        }

        static int SafeLength(Func<int> f)
        {
            try { return f(); } catch { return 0; }
        }

        List<LinkDevice> ReadDevices()
        {
            byte[] first, second = new byte[0];
            Send(CmdClose, EpDevices, null);
            Send(CmdOpen, EpDevices, null);
            try
            {
                first = Send(CmdRead, null, DtDevices);
                if (_twoPartDevices) second = Send(CmdRead, null, null);
            }
            finally
            {
                Send(CmdClose, EpDevices, null);
            }
            var payload = first.Skip(6).Concat(second.Length > 4 ? second.Skip(4) : new byte[0]).ToArray();
            return ParseDevices(payload);
        }

        static List<LinkDevice> ParseDevices(byte[] p)
        {
            var list = new List<LinkDevice>();
            if (p.Length == 0) return list;
            int count = p[0], at = 1;
            for (int channel = 1; channel <= count && at + 8 <= p.Length; channel++)
            {
                int idLength = p[at + 7];
                if (idLength == 0) { at += 8; continue; }
                byte model = p[at + 2], variant = p[at + 3];
                int start = at + 8;
                var id = p.Skip(start).Take(Math.Max(0, Math.Min(idLength, p.Length - start))).TakeWhile(b => b > 0).ToArray();
                list.Add(new LinkDevice
                {
                    Channel = channel,
                    Model = model,
                    Variant = variant,
                    Id = Encoding.ASCII.GetString(id),
                    Name = LinkDevice.Describe(model, variant),
                });
                if (start + idLength > p.Length) break;
                at += 8 + id.Length;
            }
            return list;
        }

        static Dictionary<int, double> ParseSensors(byte[] payload, bool temperature)
        {
            var values = new Dictionary<int, double>();
            int count = payload[6];
            for (int i = 0; i < count; i++)
            {
                int at = 7 + i * 3;
                if (at + 2 >= payload.Length) break;
                if (payload[at] != 0) continue;
                short raw = (short)(payload[at + 1] | (payload[at + 2] << 8));
                values[i] = temperature ? raw / 10.0 : raw;
            }
            return values;
        }

        byte[] ReadEndpoint(byte[] endpoint, byte[] dataType)
        {
            Send(CmdClose, endpoint, null);
            Send(CmdOpen, endpoint, null);
            try { return Send(CmdRead, null, dataType); }
            finally { Send(CmdClose, endpoint, null); }
        }

        byte[] Send(byte[] command, byte[] data, byte[] waitFor)
        {
            if (Array.IndexOf(AllowedCommands, command[0]) < 0)
                throw new InvalidOperationException("Only read commands are allowed.");

            var report = new byte[_outLen];
            report[2] = 0x01;
            Buffer.BlockCopy(command, 0, report, 3, command.Length);
            if (data != null) Buffer.BlockCopy(data, 0, report, 3 + command.Length, data.Length);

            Drain();
            _stream.Write(report, 0, report.Length);
            var reply = new byte[_inLen];
            ReadReport(reply);
            if (reply[4] != 0) throw new HubError(reply[4]);

            if (waitFor != null)
            {
                var deadline = DateTime.UtcNow.AddMilliseconds(500);
                while (reply[5] != waitFor[0] || reply[6] != waitFor[1])
                {
                    if (DateTime.UtcNow > deadline) throw new TimeoutException();
                    ReadReport(reply);
                }
            }
            var result = new byte[reply.Length - 1];
            Buffer.BlockCopy(reply, 1, result, 0, result.Length);
            return result;
        }

        void ReadReport(byte[] buffer)
        {
            Array.Clear(buffer, 0, buffer.Length);
            _stream.Read(buffer, 0, buffer.Length);
        }

        void Drain()
        {
            int timeout = _stream.ReadTimeout;
            _stream.ReadTimeout = 1;
            var buffer = new byte[_inLen];
            try { for (int i = 0; i < 32; i++) _stream.Read(buffer, 0, buffer.Length); }
            catch (TimeoutException) { }
            catch (IOException) { }
            finally { _stream.ReadTimeout = timeout; }
        }

        void Close()
        {
            try { _stream?.Dispose(); } catch { }
            _stream = null;
        }

        public void Dispose() => Close();
    }
}
