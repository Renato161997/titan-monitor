using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Security.Cryptography;
using System.Threading.Tasks;

namespace TitanMon
{
    public enum UpdateState { Idle, Checking, UpToDate, Available, Downloading, Ready, Installing, Failed }

    /// <summary>
    /// Updates from the GitHub releases of this repository. A release carries
    /// TitanMon-X.Y.Z.zip and TitanMon-X.Y.Z.zip.sha256. The zip is verified, unpacked next
    /// to the installation (admin-only folders under Program Files) and installed by
    /// update.ps1, which restores the previous version when the new one does not start.
    /// </summary>
    public sealed class Updater
    {
        public const string Repository = "Renato161997/titan-monitor";
        static readonly TimeSpan Interval = TimeSpan.FromHours(6);

        readonly Settings _settings;
        DateTime _nextCheck = DateTime.MinValue;
        bool _busy;

        public UpdateState State { get; private set; } = UpdateState.Idle;
        public string Latest { get; private set; } = "";
        public string Notes { get; private set; } = "";
        public string Url { get; private set; } = "https://github.com/" + Repository + "/releases";
        public string Error { get; private set; } = "";
        public event Action Changed;

        public static readonly string Current = CurrentVersion();
        public static string InstallDir => AppDomain.CurrentDomain.BaseDirectory.TrimEnd('\\');
        static string StagingDir => InstallDir + ".update";
        public static string HealthFile => Path.Combine(StagingDir, "health.ok");

        public Updater(Settings settings) => _settings = settings;

        static string CurrentVersion()
        {
            var info = Assembly.GetExecutingAssembly().GetCustomAttribute<AssemblyInformationalVersionAttribute>();
            var v = info?.InformationalVersion ?? "0.0.0";
            int plus = v.IndexOf('+');
            return plus > 0 ? v.Substring(0, plus) : v;
        }

        public void Tick()
        {
            if (_busy || DateTime.UtcNow < _nextCheck) return;
            _nextCheck = DateTime.UtcNow + Interval;
            _ = CheckAsync(_settings.AutoUpdate);
        }

        public Task CheckAsync(bool install)
        {
            if (_busy) return Task.CompletedTask;
            return Run(async () =>
            {
                Set(UpdateState.Checking);
                var release = await GetLatestAsync();
                if (release == null || !IsNewer(release.Version, Current))
                {
                    Set(UpdateState.UpToDate);
                    return;
                }
                Latest = release.Version;
                Notes = release.Notes;
                Url = release.Page;
                if (!install || release.Version == _settings.SkipVersion)
                {
                    Set(UpdateState.Available);
                    return;
                }
                await InstallAsync(release, WindowOpen?.Invoke() == true);
            });
        }

        public Task InstallLatestAsync() => Run(async () =>
        {
            Set(UpdateState.Checking);
            var release = await GetLatestAsync();
            if (release == null || !IsNewer(release.Version, Current)) { Set(UpdateState.UpToDate); return; }
            Latest = release.Version;
            await InstallAsync(release, true);
        });

        /// <summary>Whether the window is on screen: the new version then reopens it.</summary>
        public Func<bool> WindowOpen;

        async Task Run(Func<Task> work)
        {
            _busy = true;
            try { await work(); }
            catch (Exception e)
            {
                Error = e.Message;
                Set(UpdateState.Failed);
            }
            finally { _busy = false; }
        }

        void Set(UpdateState s)
        {
            State = s;
            if (s != UpdateState.Failed) Error = "";
            try { Changed?.Invoke(); } catch { }
        }

        sealed class Release
        {
            public string Version, Notes, Page, ZipUrl, ShaUrl, ZipName;
        }

        static WebClient Client()
        {
            ServicePointManager.SecurityProtocol |= SecurityProtocolType.Tls12;
            var c = new WebClient();
            c.Headers[HttpRequestHeader.UserAgent] = "TitanMon/" + Current;
            c.Headers[HttpRequestHeader.Accept] = "application/vnd.github+json";
            return c;
        }

        static async Task<Release> GetLatestAsync()
        {
            string json;
            using (var c = Client())
                json = await c.DownloadStringTaskAsync("https://api.github.com/repos/" + Repository + "/releases/latest");
            var d = Json.Read(json);
            var tag = (Json.Str(d, "tag_name") ?? "").TrimStart('v');
            if (!Version.TryParse(tag, out _)) return null;
            var assets = (d.TryGetValue("assets", out var a) ? a as IEnumerable : null)?.OfType<Dictionary<string, object>>().ToList()
                         ?? new List<Dictionary<string, object>>();
            string zipName = "TitanMon-" + tag + ".zip";
            string Asset(string name) => assets.Where(x => Json.Str(x, "name") == name)
                .Select(x => Json.Str(x, "browser_download_url")).FirstOrDefault();
            var zip = Asset(zipName);
            var sha = Asset(zipName + ".sha256");
            if (zip == null || sha == null) return null;
            return new Release
            {
                Version = tag,
                Notes = Json.Str(d, "body") ?? "",
                Page = Json.Str(d, "html_url") ?? "",
                ZipUrl = zip,
                ShaUrl = sha,
                ZipName = zipName,
            };
        }

        static bool IsNewer(string candidate, string current) =>
            Version.TryParse(candidate, out var a) && Version.TryParse(current, out var b) && a > b;

        static bool TrustedUrl(string url) =>
            url.StartsWith("https://github.com/" + Repository + "/releases/download/", StringComparison.OrdinalIgnoreCase);

        async Task InstallAsync(Release r, bool reopen)
        {
            if (!TrustedUrl(r.ZipUrl) || !TrustedUrl(r.ShaUrl)) throw new InvalidOperationException(L.T("Unexpected download address.", "Indirizzo di download inatteso."));
            Set(UpdateState.Downloading);

            var staging = StagingDir;
            if (Directory.Exists(staging)) Directory.Delete(staging, true);
            Directory.CreateDirectory(staging);
            var zipPath = Path.Combine(staging, Path.GetFileName(r.ZipName));

            string expected;
            using (var c = Client())
            {
                expected = (await c.DownloadStringTaskAsync(r.ShaUrl)).Trim().Split(' ', '\t')[0].ToLowerInvariant();
                await c.DownloadFileTaskAsync(r.ZipUrl, zipPath);
            }
            string actual;
            using (var sha = SHA256.Create())
            using (var f = File.OpenRead(zipPath))
                actual = BitConverter.ToString(sha.ComputeHash(f)).Replace("-", "").ToLowerInvariant();
            if (actual != expected) throw new InvalidOperationException(L.T("The downloaded file does not match (SHA-256).", "Il file scaricato non corrisponde (SHA-256)."));

            var files = Path.Combine(staging, "files");
            ZipFile.ExtractToDirectory(zipPath, files);
            File.Delete(zipPath);
            var script = Path.Combine(files, "update.ps1");
            if (!File.Exists(Path.Combine(files, "TitanMon.exe")) || !File.Exists(script))
                throw new InvalidOperationException(L.T("Incomplete package.", "Pacchetto incompleto."));

            Set(UpdateState.Installing);
            Process.Start(new ProcessStartInfo("powershell.exe",
                $"-NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File \"{script}\" " +
                $"-Source \"{files}\" -Target \"{InstallDir}\" -Version {r.Version} -WaitPid {Process.GetCurrentProcess().Id}" +
                (reopen ? " -Open" : ""))
            {
                UseShellExecute = false,
                CreateNoWindow = true,
            });
            RestartRequested?.Invoke();
        }

        /// <summary>The app must exit so update.ps1 can replace its files.</summary>
        public event Action RestartRequested;

        /// <summary>Called once the new version has produced a good reading.</summary>
        public static void MarkHealthy()
        {
            try
            {
                if (Directory.Exists(StagingDir)) File.WriteAllText(HealthFile, Current);
            }
            catch { }
        }

        public object ToJson() => new Dictionary<string, object>
        {
            ["current"] = Current,
            ["state"] = State.ToString().ToLowerInvariant(),
            ["latest"] = Latest,
            ["notes"] = Notes,
            ["url"] = Url,
            ["error"] = Error,
            ["auto"] = _settings.AutoUpdate,
        };
    }
}
