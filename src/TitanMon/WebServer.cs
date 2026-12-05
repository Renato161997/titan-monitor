using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TitanMon
{
    /// <summary>
    /// Read-only access from the local network: the same interface, fed by server-sent events,
    /// and Prometheus metrics. Every request needs the access code (query string once, then a
    /// cookie; or a bearer token for /metrics). Nothing sent here can change settings or hardware.
    /// </summary>
    sealed class WebServer : IDisposable
    {
        const int MaxClients = 8;
        static readonly string UiDir = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui");
        static readonly Dictionary<string, string> Types = new Dictionary<string, string>
        {
            [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8",
            [".css"] = "text/css; charset=utf-8", [".svg"] = "image/svg+xml",
        };

        sealed class Client { public BlockingCollection<string> Queue = new BlockingCollection<string>(200); }

        readonly HttpListener _listener = new HttpListener();
        readonly List<Client> _clients = new List<Client>();
        readonly string _code;
        readonly Func<IEnumerable<object>> _initial;
        readonly Func<string> _metrics;
        readonly CancellationTokenSource _stop = new CancellationTokenSource();

        public int Port { get; }
        public int Clients { get { lock (_clients) return _clients.Count; } }

        /// <param name="initial">Messages a new client needs: settings, history, last tick...</param>
        public WebServer(int port, string code, Func<IEnumerable<object>> initial, Func<string> metrics)
        {
            Port = port;
            _code = code;
            _initial = initial;
            _metrics = metrics;
            _listener.Prefixes.Add($"http://+:{port}/");
            _listener.Start();
            Task.Run(Loop);
        }

        public static string NewCode()
        {
            const string alphabet = "abcdefghjkmnpqrstuvwxyz23456789";
            var bytes = new byte[10];
            using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
            return new string(bytes.Select(b => alphabet[b % alphabet.Length]).ToArray());
        }

        public void Broadcast(object message)
        {
            string line;
            lock (_clients)
            {
                if (_clients.Count == 0) return;
                line = "data: " + Json.Write(message) + "\n\n";
                foreach (var c in _clients) c.Queue.TryAdd(line);
            }
        }

        async Task Loop()
        {
            while (!_stop.IsCancellationRequested)
            {
                HttpListenerContext ctx;
                try { ctx = await _listener.GetContextAsync().ConfigureAwait(false); }
                catch { if (_stop.IsCancellationRequested) return; continue; }
                _ = Task.Run(() => Handle(ctx));
            }
        }

        void Handle(HttpListenerContext ctx)
        {
            var req = ctx.Request;
            var res = ctx.Response;
            try
            {
                res.Headers["X-Content-Type-Options"] = "nosniff";
                res.Headers["Referrer-Policy"] = "no-referrer";
                res.Headers["Cache-Control"] = "no-store";
                if (req.HttpMethod != "GET") { End(res, 405); return; }

                var path = req.Url.AbsolutePath;
                var query = req.QueryString["code"];
                bool authorized = Same(query) || Same(req.Cookies["tm"]?.Value) ||
                                  Same((req.Headers["Authorization"] ?? "").Replace("Bearer ", "").Trim());
                if (!authorized)
                {
                    // Slow down guessing; the code has about 49 bits.
                    Thread.Sleep(500);
                    Text(res, 401, "text/plain; charset=utf-8", "Titan Monitor: add ?code=<access code> to the address.");
                    return;
                }
                if (Same(query))
                {
                    // Keep the code out of the address bar and history: cookie, then redirect.
                    res.Headers.Add("Set-Cookie", $"tm={_code}; Path=/; HttpOnly; SameSite=Strict; Max-Age=31536000");
                    res.Redirect(path == "/" ? "/index.html" : path);
                    res.Close();
                    return;
                }

                if (path == "/api/events") { Events(res); return; }
                if (path == "/metrics") { Text(res, 200, "text/plain; version=0.0.4; charset=utf-8", _metrics()); return; }
                if (path == "/") path = "/index.html";
                Static(res, path);
            }
            catch { try { res.Abort(); } catch { } }
        }

        bool Same(string candidate)
        {
            if (string.IsNullOrEmpty(candidate) || candidate.Length != _code.Length) return false;
            int diff = 0;
            for (int i = 0; i < _code.Length; i++) diff |= candidate[i] ^ _code[i];
            return diff == 0;
        }

        void Static(HttpListenerResponse res, string path)
        {
            // Only plain file names from the ui folder: no sub-folders, no "..".
            var name = path.TrimStart('/');
            if (name.Length == 0 || name.IndexOfAny(new[] { '/', '\\', ':' }) >= 0 || name.Contains("..") ||
                !Types.TryGetValue(Path.GetExtension(name).ToLowerInvariant(), out var type))
            {
                End(res, 404);
                return;
            }
            // name is a plain file name (checked above), so this stays inside the ui folder.
            var file = UiDir + Path.DirectorySeparatorChar + name;
            if (!File.Exists(file)) { End(res, 404); return; }
            if (type.StartsWith("text/html"))
                res.Headers["Content-Security-Policy"] =
                    "default-src 'self'; script-src 'self'; style-src 'self' 'unsafe-inline'; img-src 'self' data:; connect-src 'self'";
            var bytes = File.ReadAllBytes(file);
            res.StatusCode = 200;
            res.ContentType = type;
            res.ContentLength64 = bytes.Length;
            res.OutputStream.Write(bytes, 0, bytes.Length);
            res.Close();
        }

        void Events(HttpListenerResponse res)
        {
            var client = new Client();
            lock (_clients)
            {
                if (_clients.Count >= MaxClients) { End(res, 503); return; }
                _clients.Add(client);
            }
            try
            {
                res.StatusCode = 200;
                res.ContentType = "text/event-stream; charset=utf-8";
                res.SendChunked = true;
                var stream = res.OutputStream;
                void Write(string s)
                {
                    var b = Encoding.UTF8.GetBytes(s);
                    stream.Write(b, 0, b.Length);
                    stream.Flush();
                }
                foreach (var m in _initial()) Write("data: " + Json.Write(m) + "\n\n");
                while (!_stop.IsCancellationRequested)
                {
                    // A comment every 15 s keeps proxies and phones from closing an idle stream.
                    if (client.Queue.TryTake(out var line, 15000, _stop.Token)) Write(line);
                    else Write(": keep-alive\n\n");
                }
            }
            catch { }
            finally
            {
                lock (_clients) _clients.Remove(client);
                try { res.Abort(); } catch { }
            }
        }

        static void Text(HttpListenerResponse res, int status, string type, string body)
        {
            var b = Encoding.UTF8.GetBytes(body);
            res.StatusCode = status;
            res.ContentType = type;
            res.ContentLength64 = b.Length;
            res.OutputStream.Write(b, 0, b.Length);
            res.Close();
        }

        static void End(HttpListenerResponse res, int status)
        {
            res.StatusCode = status;
            res.Close();
        }

        public void Dispose()
        {
            _stop.Cancel();
            try { _listener.Stop(); _listener.Close(); } catch { }
        }

        /* ── Windows firewall: inbound rule for the private network profile only ── */

        const string RuleName = "Titan Monitor (local network)";

        public static void AllowInFirewall(int port)
        {
            Netsh($"advfirewall firewall delete rule name=\"{RuleName}\"");
            Netsh($"advfirewall firewall add rule name=\"{RuleName}\" dir=in action=allow protocol=TCP localport={port} profile=private");
        }

        public static void RemoveFromFirewall() => Netsh($"advfirewall firewall delete rule name=\"{RuleName}\"");

        static void Netsh(string args)
        {
            try
            {
                using (var p = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("netsh", args)
                       { CreateNoWindow = true, UseShellExecute = false }))
                    p?.WaitForExit(10000);
            }
            catch { }
        }
    }
}
