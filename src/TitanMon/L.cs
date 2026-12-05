using System.Globalization;

namespace TitanMon
{
    /// <summary>Interface language: English, or Italian when chosen or when Windows is in Italian.</summary>
    static class L
    {
        static volatile bool _it;

        public static string Code => _it ? "it" : "en";

        /// <summary>setting: "auto", "en" or "it".</summary>
        public static void Apply(string setting)
        {
            _it = setting == "it" ||
                  (setting != "en" && CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "it");
        }

        public static string T(string en, string it) => _it ? it : en;
    }
}
