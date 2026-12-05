using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace TitanMon
{
    /// <summary>Sends alerts to a Discord webhook, with an optional user mention.</summary>
    static class Discord
    {
        static readonly Regex WebhookUrl = new Regex(@"^https://(discord|discordapp|ptb\.discord|canary\.discord)\.com/api/webhooks/\d+/[\w-]+$");
        static readonly Regex UserId = new Regex(@"^\d{5,25}$");
        static readonly HttpClient Http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };

        public static bool ValidUrl(string url) => url != null && WebhookUrl.IsMatch(url.Trim());
        public static bool ValidUser(string id) => string.IsNullOrEmpty(id) || UserId.IsMatch(id.Trim());

        public static Task<string> SendAsync(Settings s, string title, string message, int color)
        {
            var url = s.DiscordUrl?.Trim();
            if (!ValidUrl(url)) return Task.FromResult(L.T("The webhook address is not valid.", "L'indirizzo del webhook non è valido."));
            var mention = ValidUser(s.DiscordUser) && !string.IsNullOrEmpty(s.DiscordUser) ? s.DiscordUser.Trim() : null;
            var body = new Dictionary<string, object>
            {
                ["username"] = "Titan Monitor",
                ["content"] = mention != null ? $"<@{mention}>" : "",
                ["allowed_mentions"] = new Dictionary<string, object> { ["users"] = mention != null ? new[] { mention } : new string[0] },
                ["embeds"] = new[]
                {
                    new Dictionary<string, object>
                    {
                        ["title"] = title, ["description"] = message, ["color"] = color,
                        ["footer"] = new Dictionary<string, object> { ["text"] = Environment.MachineName },
                        ["timestamp"] = DateTime.UtcNow.ToString("o"),
                    },
                },
            };
            return PostAsync(url, Json.Write(body));
        }

        static async Task<string> PostAsync(string url, string json)
        {
            try
            {
                using (var content = new StringContent(json, Encoding.UTF8, "application/json"))
                using (var r = await Http.PostAsync(url, content).ConfigureAwait(false))
                    return r.IsSuccessStatusCode ? null : $"Discord: HTTP {(int)r.StatusCode}";
            }
            catch (Exception e) { return "Discord: " + e.Message; }
        }

        public const int Warning = 0xF0A43A, Critical = 0xF0524F, Info = 0x22C3E6;
    }
}
