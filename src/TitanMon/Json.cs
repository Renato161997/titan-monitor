using System;
using System.Collections.Generic;
using System.Web.Script.Serialization;

namespace TitanMon
{
    static class Json
    {
        static readonly JavaScriptSerializer Serializer = new JavaScriptSerializer { MaxJsonLength = 16 * 1024 * 1024 };
        static readonly DateTime UnixEpoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        public static string Write(object value) => Serializer.Serialize(value);

        public static Dictionary<string, object> Read(string json)
        {
            try { return Serializer.Deserialize<Dictionary<string, object>>(json) ?? new Dictionary<string, object>(); }
            catch { return new Dictionary<string, object>(); }
        }

        public static T Deserialize<T>(string json) => Serializer.Deserialize<T>(json);

        public static long Epoch(DateTime t) => (long)(t.ToUniversalTime() - UnixEpoch).TotalMilliseconds;

        public static double? R(double? v, int digits = 1) =>
            v.HasValue && !double.IsNaN(v.Value) && !double.IsInfinity(v.Value) ? Math.Round(v.Value, digits) : (double?)null;

        public static string Str(Dictionary<string, object> d, string key) =>
            d.TryGetValue(key, out var v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : null;

        public static double? Num(Dictionary<string, object> d, string key)
        {
            if (!d.TryGetValue(key, out var v) || v == null) return null;
            try { return Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture); }
            catch { return null; }
        }
    }
}
