namespace TitanMon.Sensors
{
    public sealed class LinkDevice
    {
        public int Channel;
        public byte Model;
        public byte Variant;
        public string Id;
        public string Name;

        public bool IsCooler => Model == 0x11 || Model == 0x07;
        public bool IsFan => Model == 0x01 || Model == 0x02 || Model == 0x03 || Model == 0x04 || Model == 0x0f || Model == 0x13;

        public static string Describe(byte model, byte variant)
        {
            switch (model)
            {
                case 0x01: return "QX";
                case 0x02: return "LX";
                case 0x03: return "RX MAX RGB";
                case 0x04: return "RX MAX";
                case 0x07: return "AIO H-Series";
                case 0x09: return "XC7";
                case 0x0a: return "XG3";
                case 0x0b: return "HXi SHIFT";
                case 0x0c: return "XD5";
                case 0x0f: return "RX RGB";
                case 0x10: return "Ventola VRM";
                case 0x11: return variant == 5 ? "TITAN 360 RX RGB" : "TITAN";
                case 0x13: return "RX";
                case 0x19: return "XD6";
                case 0x1b: return "Commander DUO";
                default: return "Dispositivo 0x" + model.ToString("x2");
            }
        }
    }
}
