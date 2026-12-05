using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace TitanMon
{
    /// <summary>
    /// Hosts the HTML interface. The window is disposed when closed, so the WebView2
    /// processes (most of the memory) exist only while it is open.
    /// </summary>
    sealed class MainWindow : Form
    {
        const string Host = "titanmon.app";
        static readonly Color Background = ColorTranslator.FromHtml("#0b0d10");

        readonly WebView2 _web = new WebView2();
        string _pendingPage;
        bool _ready;

        public event Action Ready;
        public event Action<Dictionary<string, object>> Message;

        public MainWindow()
        {
            Text = "Titan Monitor";
            BackColor = Background;
            StartPosition = FormStartPosition.CenterScreen;
            var area = Screen.PrimaryScreen.WorkingArea;
            ClientSize = new Size(Math.Min(1360, area.Width - 80), Math.Min(860, area.Height - 80));
            MinimumSize = new Size(980, 660);
            // From the embedded .ico, so the taskbar gets the large frame instead of a scaled 32 px one.
            try
            {
                using (var ico = typeof(MainWindow).Assembly.GetManifestResourceStream("app.ico"))
                    Icon = new Icon(ico);
            }
            catch { }

            _web.Dock = DockStyle.Fill;
            _web.DefaultBackgroundColor = Background;
            Controls.Add(_web);
            Load += async (s, e) => await InitAsync();
            Resize += (s, e) => SetMemoryTarget();
        }

        public bool IsReady => _ready && !IsDisposed;

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            int dark = 1, caption = 0x00100D0B; // COLORREF of #0b0d10
            DwmSetWindowAttribute(Handle, 20, ref dark, 4);
            DwmSetWindowAttribute(Handle, 35, ref caption, 4);
        }

        async System.Threading.Tasks.Task InitAsync()
        {
            try
            {
                var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TitanMon", "WebView2");
                var env = await CoreWebView2Environment.CreateAsync(null, data);
                await _web.EnsureCoreWebView2Async(env);
                var core = _web.CoreWebView2;
                core.Settings.AreDevToolsEnabled = false;
                core.Settings.AreDefaultContextMenusEnabled = false;
                core.Settings.IsStatusBarEnabled = false;
                core.Settings.IsZoomControlEnabled = false;
                core.Settings.AreBrowserAcceleratorKeysEnabled = false;
                core.SetVirtualHostNameToFolderMapping(Host,
                    Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.DenyCors);
                // Files change with each update: never serve a cached copy.
                await core.Profile.ClearBrowsingDataAsync(CoreWebView2BrowsingDataKinds.DiskCache);
                core.NewWindowRequested += (s, e) => { e.Handled = true; OpenExternal(e.Uri); };
                core.WebMessageReceived += OnMessage;
                core.Navigate($"https://{Host}/index.html?lang={L.Code}");
            }
            catch (Exception ex)
            {
                Controls.Remove(_web);
                Controls.Add(new Label
                {
                    Dock = DockStyle.Fill,
                    ForeColor = Color.Gainsboro,
                    TextAlign = ContentAlignment.MiddleCenter,
                    Font = new Font("Segoe UI", 11f),
                    Text = L.T("WebView2 is not available: ", "WebView2 non disponibile: ") + ex.Message + "\n\n" +
                           L.T("Install the Microsoft Edge WebView2 Runtime and open Titan Monitor again.",
                               "Installa «Microsoft Edge WebView2 Runtime» e riapri Titan Monitor."),
                });
            }
        }

        void SetMemoryTarget()
        {
            try
            {
                var core = _web.CoreWebView2;
                if (core != null)
                    core.MemoryUsageTargetLevel = WindowState == FormWindowState.Minimized
                        ? CoreWebView2MemoryUsageTargetLevel.Low
                        : CoreWebView2MemoryUsageTargetLevel.Normal;
            }
            catch { }
        }

        void OnMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            string raw;
            try { raw = e.TryGetWebMessageAsString(); } catch { raw = e.WebMessageAsJson; }
            var msg = Json.Read(raw);
            var type = Json.Str(msg, "type");
            if (type == "ready")
            {
                _ready = true;
                Ready?.Invoke();
                if (_pendingPage != null) Navigate(_pendingPage);
                _pendingPage = null;
            }
            else if (type == "open")
            {
                OpenExternal(Json.Str(msg, "url"));
            }
            else
            {
                Message?.Invoke(msg);
            }
        }

        static void OpenExternal(string url)
        {
            if (url != null && url.StartsWith("https://github.com/", StringComparison.OrdinalIgnoreCase))
                try { System.Diagnostics.Process.Start(url); } catch { }
        }

        public void Navigate(string page)
        {
            if (_ready) Post(new Dictionary<string, object> { ["type"] = "nav", ["page"] = page });
            else _pendingPage = page;
        }

        public void Post(object message)
        {
            if (!_ready || IsDisposed) return;
            try { _web.CoreWebView2?.PostWebMessageAsJson(Json.Write(message)); } catch { }
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    }
}
