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
            UpdateTray(s);
            _updater.Tick();
            if (!_healthy && (s.CpuLoad.HasValue || s.GpuTemp.HasValue))
            {
                _healthy = true;
                Updater.MarkHealthy();
            }
            if (_window != null && _window.IsReady && _window.Visible && _window.WindowState != FormWindowState.Minimized)
                _window.Post(Payload.Tick(s, _alerts));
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

        void OnAlert(AlertEvent e)
        {
            _tray.ShowBalloonTip(10000, e.Title, e.Message, e.Severity == Severity.Critical ? ToolTipIcon.Error : ToolTipIcon.Warning);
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
                    _window.Post(Payload.Settings(_settings, false));
                    _window.Post(_history.Export());
                    PushApp();
                    if (_last != null) _window.Post(Payload.Tick(_last, _alerts));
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
            _window?.Post(Payload.Settings(_settings, true));
            PushApp();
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
