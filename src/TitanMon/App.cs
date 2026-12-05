using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Linq;
using System.Media;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using TitanMon.Sensors;

namespace TitanMon
{
    sealed class App : ApplicationContext
    {
        static readonly Color Liquid = ColorTranslator.FromHtml("#22c3e6");
        static readonly Color Cpu = ColorTranslator.FromHtml("#6d8cff");
        static readonly Color Warning = ColorTranslator.FromHtml("#f0a43a");
        static readonly Color Critical = ColorTranslator.FromHtml("#f0524f");
        static readonly Color Idle = ColorTranslator.FromHtml("#3a414d");

        readonly Settings _settings = Settings.Load();
        readonly SensorService _sensors = new SensorService();
        readonly History _history = new History();
        readonly AlertEngine _alerts = new AlertEngine();
        readonly Journal _journal = new Journal();
        readonly HealthModel _health = new HealthModel();
        readonly SessionTracker _sessions = new SessionTracker();
        readonly List<MinuteRow> _pendingRows = new List<MinuteRow>();
        HealthReport _report;
        WebServer _web;
        MqttPublisher _mqtt;
        string _webError, _mqttKey;
        readonly Footprint _footprint = new Footprint();
        bool _healthLoaded, _sessionActive;
        int _rowsSinceHealth;
        readonly Updater _updater;
        readonly NotifyIcon _tray = new NotifyIcon();
        readonly Control _ui = new Control();
        readonly RegisteredWaitHandle _showWait;
        MainWindow _window;
        Snapshot _last;
        IntPtr _iconHandle;
        string _iconKey;
        bool _healthy, _repairing;

        public App(bool showWindow, EventWaitHandle showEvent)
        {
            _ui.CreateControl();
            _updater = new Updater(_settings);
            _updater.WindowOpen = () =>
            {
                try { return _window != null && !_window.IsDisposed && _window.Visible && _window.WindowState != FormWindowState.Minimized; }
                catch { return false; }
            };
            _updater.Changed += () => OnUi(PushApp);
            _updater.RestartRequested += () => OnUi(ExitThread);

            L.Apply(_settings.Language);
            BuildMenu();
            _tray.Text = "Titan Monitor";
            _tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
            SetIcon("…", Idle);
            _tray.Visible = true;
            if (_settings.LastVersion != Updater.Current)
            {
                if (_settings.LastVersion != "")
                    _tray.ShowBalloonTip(5000, L.T("Titan Monitor updated", "Titan Monitor aggiornato"),
                        L.T($"Version {Updater.Current} installed.", $"Versione {Updater.Current} installata."), ToolTipIcon.Info);
                _settings.LastVersion = Updater.Current;
                _settings.Save();
            }

            _alerts.Fired += OnAlert;
            _journal.Row += OnMinute;
            ApplyNetwork();
            _sessions.Finished += OnSessionFinished;
            Task.Run(() =>
            {
                Journal.Prune();
                foreach (var row in Journal.Load(120)) _health.Feed(row);
            }).ContinueWith(t => OnUi(() =>
            {
                _healthLoaded = true;
                foreach (var row in _pendingRows) _health.Feed(row);
                _pendingRows.Clear();
                RecomputeHealth();
            }));
            _sensors.PumpHeader = _settings.PumpHeader;
            _sensors.CoolerSeen = _settings.CoolerSeen;
            _sensors.Updated += snap => OnUi(() => OnSnapshot(snap));
            _sensors.Start();

            _showWait = ThreadPool.RegisterWaitForSingleObject(showEvent,
                (st, timedOut) => OnUi(() => ShowWindow()), null, -1, false);
            if (showWindow) ShowWindow();
        }

        void BuildMenu()
        {
            var menu = new ContextMenuStrip();
            menu.Items.Add(L.T("Open", "Apri"), null, (s, e) => ShowWindow());
            menu.Items.Add(L.T("Settings", "Impostazioni"), null, (s, e) => ShowWindow("impostazioni"));
            menu.Items.Add(L.T("Report a problem", "Segnala un problema"), null, (s, e) => Report.Open(_last));
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add(L.T("Exit", "Esci"), null, (s, e) => ExitThread());
            var old = _tray.ContextMenuStrip;
            _tray.ContextMenuStrip = menu;
            old?.Dispose();
        }

        void OnUi(Action a)
        {
            try { if (_ui.IsHandleCreated) _ui.BeginInvoke(a); } catch { }
        }

        void OnSnapshot(Snapshot s)
        {
            _last = s;
            _history.Add(s);
            if (s.CoolerSeen && !_settings.CoolerSeen)
            {
                _settings.CoolerSeen = true;
                _settings.Save();
            }
            _alerts.Evaluate(s, _settings);
            _journal.Add(s);
            _sessions.Tick(s);
            if (_sessions.Active != _sessionActive)
            {
                _sessionActive = _sessions.Active;
                PostSessions();
            }
            UpdateTray(s);
            _updater.Tick();
            if (!_healthy && (s.CpuLoad.HasValue || s.GpuTemp.HasValue))
            {
                _healthy = true;
                Updater.MarkHealthy();
            }
            _footprint.Tick(_window != null && _window.IsReady);
            bool windowOn = _window != null && _window.IsReady && _window.Visible && _window.WindowState != FormWindowState.Minimized;
            bool webOn = _web != null && _web.Clients > 0;
            if (windowOn || webOn)
            {
                var tick = Tick(s);
                if (windowOn) _window.Post(tick);
                if (webOn) _web.Broadcast(tick);
            }
        }

        object Tick(Snapshot s)
        {
            var tick = (Dictionary<string, object>)Payload.Tick(s, _alerts);
            tick["self"] = _footprint.Export();
            return tick;
        }

        /* ── Local network access and MQTT ─────────────────────── */

        Payload.Network NetStatus() => new Payload.Network
        {
            WebUrls = _web == null ? new List<string>() : LocalAddresses().Select(a => $"http://{a}:{_web.Port}/?code={_settings.WebCode}").ToList(),
            WebError = _webError,
            MqttState = _mqtt?.State,
            MqttError = _mqtt?.Error,
        };

        static IEnumerable<string> LocalAddresses()
        {
            try
            {
                return System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces()
                    .Where(n => n.OperationalStatus == System.Net.NetworkInformation.OperationalStatus.Up &&
                                n.NetworkInterfaceType != System.Net.NetworkInformation.NetworkInterfaceType.Loopback)
                    .Where(n => n.GetIPProperties().GatewayAddresses.Count > 0)
                    .SelectMany(n => n.GetIPProperties().UnicastAddresses)
                    .Where(a => a.Address.AddressFamily == System.Net.Sockets.AddressFamily.InterNetwork)
                    .Select(a => a.Address.ToString()).Distinct().ToList();
            }
            catch { return new List<string>(); }
        }

        void ApplyNetwork()
        {
            if (string.IsNullOrEmpty(_settings.WebCode))
            {
                _settings.WebCode = WebServer.NewCode();
                _settings.Save();
            }
            bool wantWeb = _settings.WebEnabled;
            if (_web != null && (!wantWeb || _web.Port != _settings.WebPort))
            {
                _web.Dispose();
                _web = null;
                if (!wantWeb) Task.Run(() => WebServer.RemoveFromFirewall());
            }
            if (wantWeb && _web == null)
            {
                try
                {
                    _web = new WebServer(_settings.WebPort, _settings.WebCode, WebInitial, Metrics);
                    _webError = null;
                    var port = _settings.WebPort;
                    Task.Run(() => WebServer.AllowInFirewall(port));
                }
                catch (Exception e) { _webError = e.Message; _web = null; }
            }
            if (!wantWeb) _webError = null;

            var key = _settings.MqttEnabled && !string.IsNullOrWhiteSpace(_settings.MqttHost)
                ? string.Join("|", _settings.MqttHost, _settings.MqttPort, _settings.MqttUser, _settings.MqttPass, _settings.MqttTls)
                : null;
            if (key != _mqttKey)
            {
                _mqtt?.Dispose();
                _mqtt = null;
                _mqttKey = key;
                if (key != null)
                {
                    _mqtt = new MqttPublisher(_settings.MqttHost.Trim(), _settings.MqttPort, _settings.MqttUser, _settings.MqttPass,
                                              _settings.MqttTls, () => _last, () => _report);
                    _mqtt.Changed += () => OnUi(() => _window?.Post(Payload.Settings(_settings, false, NetStatus())));
                }
            }
        }

        IEnumerable<object> WebInitial()
        {
            // Called from the web server's thread: snapshot the shared state on the UI thread.
            var result = new TaskCompletionSource<List<object>>();
            OnUi(() =>
            {
                try
                {
                    var list = new List<object> { Payload.PublicSettings(_settings), _history.Export() };
                    if (_last != null) list.Add(Tick(_last));
                    if (_report != null) list.Add(Payload.Health(_report));
                    list.Add(_sessions.Export());
                    result.TrySetResult(list);
                }
                catch (Exception e) { result.TrySetException(e); }
            });
            try { return result.Task.Wait(5000) ? result.Task.Result : new List<object>(); }
            catch { return new List<object>(); }
        }

        string Metrics()
        {
            var s = _last;
            var r = _report;
            return s == null ? "" : Prometheus.Format(s, r);
        }

        void UpdateTray(Snapshot s)
        {
            bool liquid = _settings.TrayMetric == "liquid" && s.LiquidTemp.HasValue;
            var value = liquid ? s.LiquidTemp : s.CpuTemp;
            var color = _alerts.CriticalActive ? Critical : _alerts.AnyActive ? Warning : liquid ? Liquid : Cpu;
            SetIcon(value.HasValue ? Math.Round(value.Value).ToString("0") : "–", value.HasValue ? color : Idle);

            var parts = new List<string>();
            if (s.LiquidTemp.HasValue) parts.Add(L.T("Liquid", "Liquido") + $" {s.LiquidTemp:0.0}°");
            if (s.PumpRpm.HasValue) parts.Add(L.T("Pump", "Pompa") + $" {s.PumpRpm:0}");
            if (s.CpuTemp.HasValue) parts.Add($"CPU {s.CpuTemp:0}°");
            if (s.GpuTemp.HasValue) parts.Add($"GPU {s.GpuTemp:0}°");
            var text = parts.Count == 0 ? "Titan Monitor" : string.Join(" · ", parts);
            _tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        }

        void SetIcon(string text, Color color)
        {
            var key = text + color.ToArgb();
            if (key == _iconKey) return;
            _iconKey = key;
            using (var bmp = new Bitmap(32, 32))
            using (var g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                using (var path = RoundRect(new RectangleF(0, 0, 32, 32), 8))
                using (var fill = new SolidBrush(color))
                    g.FillPath(fill, path);
                using (var font = new Font("Segoe UI Semibold", text.Length >= 3 ? 12.5f : 16f, FontStyle.Regular, GraphicsUnit.Pixel))
                using (var fmt = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center })
                    g.DrawString(text, font, Brushes.White, new RectangleF(0, 1, 32, 32), fmt);
                var handle = bmp.GetHicon();
                var old = _tray.Icon;
                _tray.Icon = Icon.FromHandle(handle);
                old?.Dispose();
                if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
                _iconHandle = handle;
            }
        }

        static GraphicsPath RoundRect(RectangleF r, float radius)
        {
            var p = new GraphicsPath();
            float d = radius * 2;
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        void OnMinute(MinuteRow row)
        {
            if (!_healthLoaded) { _pendingRows.Add(row); return; }
            _health.Feed(row);
            if (++_rowsSinceHealth >= 10) RecomputeHealth();
        }

        void RecomputeHealth()
        {
            _rowsSinceHealth = 0;
            var start = _settings.BaselineStart;
            Task.Run(() => _health.Compute(start)).ContinueWith(t =>
            {
                if (t.IsFaulted) return;
                OnUi(() =>
                {
                    _report = t.Result;
                    _window?.Post(Payload.Health(_report));
                    _web?.Broadcast(Payload.Health(_report));
                    CheckHealth(_report);
                });
            });
        }

        // One notice per week while the cooling stays worse than the reference.
        void CheckHealth(HealthReport r)
        {
            if (r.Status != "warn" || DateTime.Now - _settings.LastHealthAlert < TimeSpan.FromDays(7)) return;
            _settings.LastHealthAlert = DateTime.Now;
            _settings.Save();
            var lines = r.Metrics.Where(m => m.Status == "warn").Select(m => HealthText(m, r)).ToList();
            _alerts.Add(Severity.Warning, L.T("Cooling is getting worse", "Il raffreddamento sta peggiorando"), string.Join(" ", lines));
        }

        static string HealthText(HealthMetric m, HealthReport r)
        {
            var load = r.TypicalPower.HasValue ? $"{r.TypicalPower:0} W" : "";
            switch (m.Key)
            {
                case "radiator":
                    return L.T($"The liquid is {m.Delta:0.0} °C warmer than at the start at the usual load ({load}): clean the radiator and check the fans.",
                               $"Al carico abituale ({load}) il liquido è {m.Delta:0.0} °C più caldo che all'inizio: pulisci il radiatore e controlla le ventole.");
                case "contact":
                    return L.T($"The CPU runs {m.Delta:0.0} °C further above the liquid than at the start: thermal paste, mounting or pump flow.",
                               $"La CPU sta {m.Delta:0.0} °C più sopra il liquido che all'inizio: pasta termica, montaggio o flusso della pompa.");
                case "pump":
                    return L.T($"The pump spins {-m.Delta:0}% slower than usual.", $"La pompa gira il {-m.Delta:0}% più lenta del solito.");
                default:
                    return L.T($"The CPU is {m.Delta:0.0} °C warmer than at the start at the usual load ({load}): clean the cooler and the case filters.",
                               $"Al carico abituale ({load}) la CPU è {m.Delta:0.0} °C più calda che all'inizio: pulisci dissipatore e filtri del case.");
            }
        }

        void OnSessionFinished(GameSession g, GameSession previous)
        {
            PostSessions();
            var title = $"{g.Name} · {Duration(g.Minutes)}";
            var parts = new List<string>();
            if (g.CpuMax.HasValue) parts.Add($"CPU max {g.CpuMax:0} °C");
            if (g.GpuMax.HasValue) parts.Add($"GPU max {g.GpuMax:0} °C");
            if (g.LiquidMax.HasValue) parts.Add(L.T("Liquid", "Liquido") + $" max {g.LiquidMax:0.0} °C");
            var text = string.Join(" · ", parts);
            if (previous?.GpuMax != null && g.GpuMax.HasValue && Math.Abs(g.GpuMax.Value - previous.GpuMax.Value) >= 3)
                text += L.T($" (GPU {g.GpuMax - previous.GpuMax:+0;-0} °C vs last time)", $" (GPU {g.GpuMax - previous.GpuMax:+0;-0} °C rispetto all'ultima volta)");
            if (_settings.SessionNotify) _tray.ShowBalloonTip(8000, title, text, ToolTipIcon.Info);
            if (_settings.DiscordSessions && Discord.ValidUrl(_settings.DiscordUrl))
                _ = Discord.SendAsync(_settings, title, text, Discord.Info);
        }

        static string Duration(int minutes) => minutes >= 60 ? $"{minutes / 60} h {minutes % 60:00} min" : $"{minutes} min";

        void PostSessions()
        {
            var msg = _sessions.Export();
            _window?.Post(msg);
            _web?.Broadcast(msg);
        }

        void OnAlert(AlertEvent e)
        {
            _tray.ShowBalloonTip(10000, e.Title, e.Message, e.Severity == Severity.Critical ? ToolTipIcon.Error : ToolTipIcon.Warning);
            if (_settings.DiscordAlerts && Discord.ValidUrl(_settings.DiscordUrl))
                _ = Discord.SendAsync(_settings, e.Title, e.Message, e.Severity == Severity.Critical ? Discord.Critical : Discord.Warning);
            if (_settings.Sound) (e.Severity == Severity.Critical ? SystemSounds.Hand : SystemSounds.Exclamation).Play();
            if (e.Severity == Severity.Critical) ShowWindow();
        }

        void ShowWindow(string page = null)
        {
            if (_window == null || _window.IsDisposed)
            {
                _window = new MainWindow();
                _window.Ready += () =>
                {
                    _window.Post(Payload.Settings(_settings, false, NetStatus()));
                    _window.Post(_history.Export());
                    PushApp();
                    if (_last != null) _window.Post(Tick(_last));
                    if (_report != null) _window.Post(Payload.Health(_report));
                    _window.Post(_sessions.Export());
                };
                _window.Message += OnWindowMessage;
                _window.FormClosed += (s, e) => { _window = null; GC.Collect(); };
            }
            if (!_window.Visible) _window.Show();
            if (_window.WindowState == FormWindowState.Minimized) _window.WindowState = FormWindowState.Normal;
            _window.Activate();
            if (page != null) _window.Navigate(page);
        }

        void PushApp()
        {
            if (_window == null || !_window.IsReady) return;
            _window.Post(new Dictionary<string, object>
            {
                ["type"] = "app",
                ["update"] = _updater.ToJson(),
                ["repairing"] = _repairing,
            });
        }

        void OnWindowMessage(Dictionary<string, object> msg)
        {
            switch (Json.Str(msg, "type"))
            {
                case "settings":
                    ApplySettings(msg);
                    break;
                case "update":
                    var action = Json.Str(msg, "action");
                    if (action == "check") _ = _updater.CheckAsync(false);
                    else if (action == "install") _ = _updater.InstallLatestAsync();
                    else if (action == "skip") { _settings.SkipVersion = _updater.Latest; _settings.Save(); }
                    break;
                case "driver":
                    RepairDriver();
                    break;
                case "report":
                    Report.Open(_last);
                    break;
                case "health":
                    if (Json.Str(msg, "action") == "reset")
                    {
                        _settings.BaselineStart = DateTime.Now;
                        _settings.LastHealthAlert = DateTime.MinValue;
                        _settings.Save();
                        RecomputeHealth();
                    }
                    break;
                case "discord":
                    TestDiscord();
                    break;
                case "web":
                    if (Json.Str(msg, "action") == "newcode")
                    {
                        _settings.WebCode = WebServer.NewCode();
                        _settings.Save();
                        _web?.Dispose();
                        _web = null;
                        ApplyNetwork();
                        _window?.Post(Payload.Settings(_settings, false, NetStatus()));
                    }
                    break;
            }
        }

        void ApplySettings(Dictionary<string, object> m)
        {
            var v = Json.Num(m, "liquidMax"); if (v.HasValue) _settings.LiquidMax = Settings.Clamp(v.Value, 25, 70);
            v = Json.Num(m, "pumpMin"); if (v.HasValue) _settings.PumpMin = Settings.Clamp(v.Value, 0, 5000);
            v = Json.Num(m, "cpuMax"); if (v.HasValue) _settings.CpuMax = Settings.Clamp(v.Value, 50, 110);
            v = Json.Num(m, "gpuMax"); if (v.HasValue) _settings.GpuMax = Settings.Clamp(v.Value, 50, 100);
            if (m.TryGetValue("sound", out var sound) && sound is bool b) _settings.Sound = b;
            if (m.TryGetValue("autoUpdate", out var au) && au is bool a) _settings.AutoUpdate = a;
            var tray = Json.Str(m, "trayMetric"); if (tray != null) _settings.TrayMetric = tray == "cpu" ? "cpu" : "liquid";
            if (m.ContainsKey("pumpHeader")) _settings.PumpHeader = Json.Str(m, "pumpHeader") ?? "";
            if (m.TryGetValue("sessionNotify", out var sn) && sn is bool snb) _settings.SessionNotify = snb;
            if (m.TryGetValue("discordAlerts", out var da) && da is bool dab) _settings.DiscordAlerts = dab;
            if (m.TryGetValue("discordSessions", out var ds) && ds is bool dsb) _settings.DiscordSessions = dsb;
            var url = Json.Str(m, "discordUrl");
            if (url != null && (url.Trim() == "" || Discord.ValidUrl(url))) _settings.DiscordUrl = url.Trim();
            if (m.TryGetValue("webEnabled", out var we) && we is bool web) _settings.WebEnabled = web;
            if (m.TryGetValue("webPort", out var wpo) && wpo is int wpi && wpi >= 1024 && wpi <= 65535) _settings.WebPort = wpi;
            if (m.TryGetValue("mqttEnabled", out var me) && me is bool mqtt) _settings.MqttEnabled = mqtt;
            if (m.TryGetValue("mqttTls", out var mt) && mt is bool tls) _settings.MqttTls = tls;
            if (m.TryGetValue("mqttPort", out var mpo) && mpo is int mpi && mpi > 0 && mpi <= 65535) _settings.MqttPort = mpi;
            var mqttHost = Json.Str(m, "mqttHost");
            if (mqttHost != null && mqttHost.Length <= 253) _settings.MqttHost = mqttHost.Trim();
            var mqttUser = Json.Str(m, "mqttUser");
            if (mqttUser != null && mqttUser.Length <= 128) _settings.MqttUser = mqttUser.Trim();
            var mqttPass = Json.Str(m, "mqttPass");
            if (!string.IsNullOrEmpty(mqttPass) && mqttPass.Length <= 256) _settings.MqttPass = mqttPass;
            var user = Json.Str(m, "discordUser");
            if (user != null && Discord.ValidUser(user)) _settings.DiscordUser = user.Trim();
            var lang = Json.Str(m, "language");
            if (lang != null && lang != _settings.Language)
            {
                _settings.Language = Settings.LanguageOrAuto(lang);
                L.Apply(_settings.Language);
                BuildMenu();
            }
            _settings.Save();
            _sensors.PumpHeader = _settings.PumpHeader;
            if (_last != null) UpdateTray(_last);
            ApplyNetwork();
            _window?.Post(Payload.Settings(_settings, true, NetStatus()));
            PushApp();
        }

        void TestDiscord()
        {
            Discord.SendAsync(_settings, L.T("Titan Monitor works", "Titan Monitor funziona"),
                    L.T("Alerts from this PC will arrive here.", "Gli avvisi di questo PC arriveranno qui."), Discord.Info)
                .ContinueWith(t => OnUi(() => _window?.Post(new Dictionary<string, object>
                {
                    ["type"] = "discord", ["error"] = t.Result,
                })));
        }

        void RepairDriver()
        {
            if (_repairing) return;
            _repairing = true;
            PushApp();
            Task.Run(() => PawnIo.Repair()).ContinueWith(t => OnUi(() =>
            {
                _repairing = false;
                _sensors.Reopen();
                PushApp();
            }));
        }

        protected override void ExitThreadCore()
        {
            _tray.Visible = false;
            _showWait?.Unregister(null);
            _sessions.Stop();
            _mqtt?.Dispose();
            _web?.Dispose();
            if (_window != null && !_window.IsDisposed) _window.Dispose();
            _sensors.Dispose();
            _tray.Dispose();
            if (_iconHandle != IntPtr.Zero) DestroyIcon(_iconHandle);
            base.ExitThreadCore();
        }

        [DllImport("user32.dll")]
        static extern bool DestroyIcon(IntPtr h);
    }
}
