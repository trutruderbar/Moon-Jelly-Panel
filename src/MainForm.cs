using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    sealed partial class MainForm : Form
    {
        const string AppHost = "app.jellypanel", ImgHost = "img.jellypanel";
        const string AppOrigin = "https://app.jellypanel/";

        readonly Store store = new Store();
        readonly WebView2 web;
        WebView2 yt;
        CoreWebView2Environment env;
        readonly AudioService audio = new AudioService();
        MediaService media; // created in StartServices; stays null where the system media API is missing
        readonly SysMonitor sys = new SysMonitor();
        readonly ShellWorker shell = new ShellWorker();
        readonly Brightness brightness = new Brightness();
        readonly Album album = new Album(Album.DefaultRoot());
        NotifyIcon tray;
        readonly Timer fgTimer = new Timer { Interval = 400 };

        bool noActivate, inputMode;
        string mode, screenName, touchScreen;
        Rectangle winBounds;
        bool winMax;
        IntPtr prevForeground, lastExternal;

        Rectangle ytRect;
        bool ytWanted, ytFull, ytLoading;

        public MainForm()
        {
            Text = "Jelly Panel";
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch { }
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            MinimumSize = new Size(480, 360);
            var bg = store.GetString("win.bg", "#fdeef4");
            BackColor = ParseColor(bg, Color.FromArgb(253, 238, 244));

            touchScreen = SystemControl.TouchScreenDevice();
            // A separate touch monitor means a dedicated panel: open fullscreen there and never steal focus.
            // Everywhere else (no touch, or a touch laptop/tablet) it behaves like a normal window.
            bool dedicatedTouch = touchScreen != null && Screen.AllScreens.Length > 1 &&
                Screen.AllScreens.Any(s => s.DeviceName == touchScreen && !s.Primary);
            noActivate = store.GetBool("win.noactivate", dedicatedTouch);
            mode = store.GetString("win.mode", dedicatedTouch ? "fullscreen" : "window");
            screenName = store.GetString("win.screen", touchScreen);
            winMax = store.GetBool("win.max", false);
            winBounds = ReadBounds();

            web = new WebView2 { Dock = DockStyle.Fill, DefaultBackgroundColor = BackColor };
            Controls.Add(web);
            ApplyMode(mode, false);
            SetupTray();

            fgTimer.Tick += (s, e) =>
            {
                var fg = Native.GetForegroundWindow();
                if (fg != IntPtr.Zero && !IsOwnWindow(fg)) lastExternal = fg;
            };
            fgTimer.Start();
        }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                if (noActivate) cp.ExStyle |= Native.WS_EX_NOACTIVATE | Native.WS_EX_APPWINDOW;
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return noActivate; } }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_MOUSEACTIVATE && noActivate && !inputMode)
            {
                m.Result = new IntPtr(Native.MA_NOACTIVATE);
                return;
            }
            if (m.Msg == Native.ShowMessage && Native.ShowMessage != 0)
            {
                ShowPanel();
                return;
            }
            if (m.Msg == Native.WM_CLIPBOARDUPDATE) { Clip.Record(); return; }
            if (m.Msg == Native.WM_DISPLAYCHANGE)
                BeginInvoke(new Action(OnDisplaysChanged));
            base.WndProc(ref m);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyCorners();
            if (!WebView2Available())
            {
                var r = MessageBox.Show(this,
                    "Jelly Panel 需要 Microsoft Edge WebView2 執行階段（Windows 11 已內建）。\n\n要開啟微軟的下載頁面嗎？安裝完成後重新開啟 Jelly Panel 即可。",
                    "Jelly Panel", MessageBoxButtons.YesNo, MessageBoxIcon.Information);
                if (r == DialogResult.Yes) OpenExternal("https://go.microsoft.com/fwlink/p/?LinkId=2124703");
                Close();
                return;
            }
            try { await InitWebView(); }
            catch (Exception ex)
            {
                Log.Error("webview-init", ex);
                MessageBox.Show("WebView2 無法啟動：" + ex.Message, "Jelly Panel", MessageBoxButtons.OK, MessageBoxIcon.Error);
                Close();
                return;
            }
            Native.AddClipboardFormatListener(Handle);
            Remote.Handler = (cmd, arg) => BeginInvoke(new Action(() => RemoteExec(cmd, arg)));
            StartServices();
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            SaveBounds();
            store.Flush();
            try { audio.Stop(); sys.Stop(); } catch { }
            try { Native.RemoveClipboardFormatListener(Handle); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            base.OnFormClosing(e);
        }

        /// <summary>手機遙控的白名單命令：丟回 UI 執行緒後與面板共用同一套後端。</summary>
        void RemoteExec(string cmd, string arg)
        {
            switch (cmd)
            {
                case "media":
                    if (arg == "volup" || arg == "voldown" || arg == "volmute" || arg == "playpause" || arg == "prev" || arg == "next")
                        SystemControl.SendCombo(new object[] { arg });
                    break;
                case "volume":
                    double v;
                    if (double.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v))
                        audio.Run(() => { audio.SetVolume("", false, v); return null; });
                    break;
                case "shot":
                    SystemControl.SendCombo(new object[] { "win", "shift", "S" });
                    break;
                case "lock":
                    SystemControl.Power("lock", Handle);
                    break;
                case "sleep":
                    int min;
                    if (int.TryParse(arg, out min)) GameMode.SetSleep(min);
                    break;
            }
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            SaveBounds();
            LayoutYt();
        }

        protected override void OnSizeChanged(EventArgs e)
        {
            base.OnSizeChanged(e);
            LayoutYt();
        }

        // ------------------------------------------------------------------ webview

        static bool WebView2Available()
        {
            try { return !string.IsNullOrEmpty(CoreWebView2Environment.GetAvailableBrowserVersionString()); }
            catch { return false; }
        }

        static string FindUiFolder()
        {
            var exeDir = Path.GetDirectoryName(Application.ExecutablePath);
            var a = Path.Combine(exeDir, "ui");
            if (Directory.Exists(a)) return a;
            var b = Path.GetFullPath(Path.Combine(exeDir, "..", "ui"));
            return Directory.Exists(b) ? b : a;
        }

        async Task InitWebView()
        {
            PruneWebViewCache();
            var udf = Path.Combine(Log.DataDir, "WebView2");
            // A small disk cache keeps Chromium from reading and writing hundreds of MB on every start.
            var opts = new CoreWebView2EnvironmentOptions("--autoplay-policy=no-user-gesture-required --overscroll-history-navigation=0 --disk-cache-size=52428800");
            try { opts.EnableTrackingPrevention = false; } catch { }
            env = await CoreWebView2Environment.CreateAsync(null, udf, opts);
            await web.EnsureCoreWebView2Async(env);
            var cw = web.CoreWebView2;
            var s = cw.Settings;
            s.AreDefaultContextMenusEnabled = false;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsPinchZoomEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.IsPasswordAutosaveEnabled = false;
            try { s.IsNonClientRegionSupportEnabled = true; } catch { }

            cw.SetVirtualHostNameToFolderMapping(AppHost, FindUiFolder(), CoreWebView2HostResourceAccessKind.Allow);
            cw.AddWebResourceRequestedFilter("https://" + ImgHost + "/*", CoreWebView2WebResourceContext.All);
            cw.WebResourceRequested += OnImageRequest;
            cw.WebMessageReceived += OnWebMessage;
            cw.NavigationStarting += (o, a) =>
            {
                if (!a.Uri.StartsWith(AppOrigin, StringComparison.OrdinalIgnoreCase)) { a.Cancel = true; OpenExternal(a.Uri); }
            };
            cw.NewWindowRequested += (o, a) => { a.Handled = true; OpenExternal(a.Uri); };
            cw.ProcessFailed += (o, a) =>
            {
                Log.Info("webview process failed: " + a.ProcessFailedKind);
                if (a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessExited || a.ProcessFailedKind == CoreWebView2ProcessFailedKind.RenderProcessUnresponsive)
                    BeginInvoke(new Action(() => { try { web.CoreWebView2.Reload(); } catch { } }));
            };
            cw.Navigate(AppOrigin + "index.html");
        }

        void StartServices()
        {
            sys.OnStats = d => PostEvent("stats", d);
            sys.OnProcs = l => PostEvent("procs", l);
            audio.OnMeters = PostRaw;
            audio.OnSpectrum = PostRaw;
            audio.OnChanged = d => PostEvent("audio", d);
            sys.PingHost = store.GetString("net.pingHost", "1.1.1.1");
            sys.Start();
            audio.Start();
            // The system media API needs Windows 10 1809+; older systems simply get no "now playing".
            try { StartMedia(); } catch (Exception ex) { Log.Error("media-unavailable", ex); media = null; }
        }

        // Kept in its own method so a missing WinRT type only fails here, not the whole startup.
        void StartMedia()
        {
            var m = new MediaService();
            m.OnChanged = d => PostEvent("media", d);
            m.ResolveName = parsingName => shell.Run(() => shell.NameOf(parsingName)).Result;
            m.Start();
            media = m;
        }

        void PostRaw(string json)
        {
            if (IsDisposed || !IsHandleCreated) return;
            if (InvokeRequired)
            {
                try { BeginInvoke(new Action<string>(PostRaw), json); } catch { }
                return;
            }
            var cw = web.CoreWebView2;
            if (cw == null) return;
            try { cw.PostWebMessageAsJson(json); } catch { }
        }

        void PostEvent(string evt, object data)
        {
            PostRaw(Json.Serialize(new Dictionary<string, object> { { "evt", evt }, { "data", data } }));
        }

        static Dictionary<string, string> ParseQuery(string q)
        {
            var d = new Dictionary<string, string>();
            foreach (var part in q.TrimStart('?').Split('&'))
            {
                if (part.Length == 0) continue;
                int eq = part.IndexOf('=');
                var k = Uri.UnescapeDataString(eq < 0 ? part : part.Substring(0, eq));
                var v = eq < 0 ? "" : Uri.UnescapeDataString(part.Substring(eq + 1));
                d[k] = v;
            }
            return d;
        }

        void OnImageRequest(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            Uri u;
            if (!Uri.TryCreate(e.Request.Uri, UriKind.Absolute, out u) || !string.Equals(u.Host, ImgHost, StringComparison.OrdinalIgnoreCase)) return;
            var q = ParseQuery(u.Query);
            var kind = u.AbsolutePath.Trim('/');
            int size;
            string sv;
            if (!q.TryGetValue("s", out sv) || !int.TryParse(sv, out size)) size = 64;
            size = Math.Max(16, Math.Min(512, size));
            string val;
            if (kind == "photo")
            {
                var path = q.TryGetValue("k", out val) ? album.Resolve(val) : null;
                try
                {
                    if (path == null) throw new FileNotFoundException();
                    var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
                    e.Response = env.CreateWebResourceResponse(fs, 200, "OK",
                        "Content-Type: " + MimeOf(path) + "\r\nCache-Control: max-age=86400\r\nAccess-Control-Allow-Origin: *");
                }
                catch { e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Access-Control-Allow-Origin: *"); }
                return;
            }
            var deferral = e.GetDeferral();
            Task<byte[]> work;
            if (kind == "art")
            {
                string t;
                work = Task.FromResult(q.TryGetValue("k", out val) && media != null ? media.GetArt(val, out t) : null);
            }
            else if (kind == "icon" && q.TryGetValue("p", out val) && val.Length > 2)
                work = shell.Run(() => shell.Image(val, size, false));
            else if (kind == "app" && q.TryGetValue("id", out val) && val.Length > 0)
                work = shell.Run(() => shell.Image("shell:AppsFolder\\" + val, size, false));
            else if (kind == "thumb" && q.TryGetValue("k", out val) && album.Resolve(val) != null)
            {
                var full = album.Resolve(val);
                work = shell.RunThumb(() => shell.Image(full, size, true));
            }
            else work = Task.FromResult<byte[]>(null);

            work.ContinueWith(t =>
            {
                byte[] bytes = t.Status == TaskStatus.RanToCompletion ? t.Result : null;
                if (t.IsFaulted) t.Exception.Handle(x => true); // a missing file just gets a 404
                try
                {
                    BeginInvoke(new Action(() =>
                    {
                        try
                        {
                            if (bytes != null && bytes.Length > 0)
                            {
                                var type = bytes[0] == 0xFF && bytes[1] == 0xD8 ? "image/jpeg" : bytes[0] == 0x89 ? "image/png" : bytes[0] == 'G' ? "image/gif" : bytes[0] == 'R' ? "image/webp" : "image/png";
                                e.Response = env.CreateWebResourceResponse(new MemoryStream(bytes), 200, "OK",
                                    "Content-Type: " + type + "\r\nCache-Control: max-age=86400\r\nAccess-Control-Allow-Origin: *");
                            }
                            else e.Response = env.CreateWebResourceResponse(null, 404, "Not Found", "Access-Control-Allow-Origin: *");
                        }
                        catch (Exception ex) { Log.Error("img", ex); }
                        finally { deferral.Complete(); }
                    }));
                }
                catch { deferral.Complete(); }
            });
        }

        static string MimeOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".png": return "image/png";
                case ".gif": return "image/gif";
                case ".webp": return "image/webp";
                case ".bmp": return "image/bmp";
                case ".avif": return "image/avif";
                default: return "image/jpeg";
            }
        }

        /// <summary>
        /// The embedded browser's cache folders regenerate on their own, but they only ever grow, and a
        /// big folder means a lot of disk reading and writing on every start. While the browser is not
        /// running yet (single instance, before the environment is created) delete them once they have
        /// grown far past the 50 MB cap the browser was given.
        /// </summary>
        static void PruneWebViewCache()
        {
            try
            {
                var profile = Path.Combine(Log.DataDir, "WebView2", "EBWebView", "Default");
                if (!Directory.Exists(profile)) return;
                string[] regenerable = { "Cache", "Code Cache", "GPUCache", "DawnCache", "DawnGraphiteCache", "DawnWebGPUCache", "Shared Dictionary" };
                long total = 0;
                var found = new List<string>();
                foreach (var name in regenerable)
                {
                    var dir = Path.Combine(profile, name);
                    if (!Directory.Exists(dir)) continue;
                    found.Add(dir);
                    total += DirSize(dir);
                }
                if (total < 320L * 1024 * 1024) return;
                Log.Info("pruning webview cache: " + (total / 1024 / 1024) + " MB");
                foreach (var dir in found)
                {
                    try { foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) File.Delete(f); }
                    catch { } // single locked files are fine to leave behind
                    try { Directory.Delete(dir, true); } catch { }
                }
            }
            catch (Exception ex) { Log.Error("cache-prune", ex); }
        }

        static long DirSize(string dir)
        {
            long sum = 0;
            try { foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) sum += new FileInfo(f).Length; }
            catch { }
            return sum;
        }

        void OpenExternal(string uri)
        {
            if (string.IsNullOrEmpty(uri)) return;
            if (!uri.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !uri.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) return;
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(uri) { UseShellExecute = true }); } catch { }
        }

        // ------------------------------------------------------------------ window modes

        static Color ParseColor(string hex, Color def)
        {
            try
            {
                if (hex != null && hex.StartsWith("#") && hex.Length == 7)
                    return Color.FromArgb(Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));
            }
            catch { }
            return def;
        }

        Rectangle ReadBounds()
        {
            var v = store.Get("win.bounds") as object[];
            if (v == null)
            {
                var al = store.Get("win.bounds") as System.Collections.ArrayList;
                if (al != null) v = al.ToArray();
            }
            if (v != null && v.Length == 4)
            {
                try { return new Rectangle(Convert.ToInt32(v[0]), Convert.ToInt32(v[1]), Convert.ToInt32(v[2]), Convert.ToInt32(v[3])); }
                catch { }
            }
            return Rectangle.Empty;
        }

        void SaveBounds()
        {
            if (mode != "window" || winMax || WindowState != FormWindowState.Normal) return;
            winBounds = Bounds;
            store.Set("win.bounds", new object[] { Bounds.X, Bounds.Y, Bounds.Width, Bounds.Height });
        }

        Screen TargetScreen()
        {
            var all = Screen.AllScreens;
            return all.FirstOrDefault(s => s.DeviceName == screenName)
                ?? all.FirstOrDefault(s => s.DeviceName == touchScreen)
                ?? Screen.PrimaryScreen;
        }

        static Rectangle DefaultWindowBounds(Screen scr)
        {
            var wa = scr.WorkingArea;
            int w = Math.Min(1280, wa.Width - 80), h = Math.Min(800, wa.Height - 80);
            return new Rectangle(wa.X + (wa.Width - w) / 2, wa.Y + (wa.Height - h) / 2, w, h);
        }

        void ApplyMode(string m, bool notify)
        {
            mode = m == "window" ? "window" : "fullscreen";
            var scr = TargetScreen();
            if (WindowState != FormWindowState.Normal) WindowState = FormWindowState.Normal;
            if (mode == "fullscreen") Bounds = scr.Bounds;
            else
            {
                var b = winMax ? scr.WorkingArea : winBounds;
                if (b.Width < 480 || b.Height < 360 || !Screen.AllScreens.Any(x => x.WorkingArea.IntersectsWith(b))) b = DefaultWindowBounds(scr);
                Bounds = b;
            }
            TopMost = store.GetBool("win.topmost", false);
            ApplyCorners();
            store.Set("win.mode", mode);
            if (notify) PostEvent("win", WinState());
            LayoutYt();
        }

        void ApplyCorners()
        {
            if (!IsHandleCreated) return;
            int pref = mode == "fullscreen" || winMax ? 1 : 2; // DWMWCP_DONOTROUND / DWMWCP_ROUND
            try { Native.DwmSetWindowAttribute(Handle, 33, ref pref, 4); } catch { }
        }

        void MoveToScreen(string name)
        {
            var scr = Screen.AllScreens.FirstOrDefault(s => s.DeviceName == name);
            if (scr == null) return;
            screenName = name;
            store.Set("win.screen", name);
            if (mode == "window" && !winMax)
            {
                var size = winBounds.Width >= 480 ? winBounds.Size : DefaultWindowBounds(scr).Size;
                var wa = scr.WorkingArea;
                size = new Size(Math.Min(size.Width, wa.Width), Math.Min(size.Height, wa.Height));
                winBounds = new Rectangle(wa.X + (wa.Width - size.Width) / 2, wa.Y + (wa.Height - size.Height) / 2, size.Width, size.Height);
                store.Set("win.bounds", new object[] { winBounds.X, winBounds.Y, winBounds.Width, winBounds.Height });
            }
            ApplyMode(mode, true);
        }

        void OnDisplaysChanged()
        {
            SystemControl.ResetMonitorNames();
            touchScreen = SystemControl.TouchScreenDevice() ?? touchScreen;
            ApplyMode(mode, true);
        }

        Dictionary<string, object> WinState()
        {
            var names = SystemControl.MonitorNames();
            var screens = new List<object>();
            foreach (var s in Screen.AllScreens)
            {
                string n;
                names.TryGetValue(s.DeviceName, out n);
                screens.Add(new Dictionary<string, object>
                {
                    { "name", s.DeviceName }, { "label", n ?? s.DeviceName.Replace("\\\\.\\", "") }, { "primary", s.Primary },
                    { "w", s.Bounds.Width }, { "h", s.Bounds.Height }, { "touch", s.DeviceName == touchScreen }
                });
            }
            return new Dictionary<string, object>
            {
                { "mode", mode }, { "max", winMax }, { "screen", TargetScreen().DeviceName },
                { "topmost", TopMost }, { "noactivate", noActivate }, { "autostart", SystemControl.GetAutostart() },
                { "screens", screens }
            };
        }

        void SetExStyle(bool noAct)
        {
            if (!IsHandleCreated) return;
            long ex = Native.GetWindowLongPtr(Handle, Native.GWL_EXSTYLE).ToInt64();
            ex = noAct ? (ex | Native.WS_EX_NOACTIVATE | Native.WS_EX_APPWINDOW) : (ex & ~(long)Native.WS_EX_NOACTIVATE);
            Native.SetWindowLongPtr(Handle, Native.GWL_EXSTYLE, new IntPtr(ex));
        }

        /// <summary>While a text field has focus the panel must accept activation; afterwards hand focus back.</summary>
        void SetInputMode(bool on)
        {
            if (on == inputMode) return;
            inputMode = on;
            if (!noActivate) return;
            if (on)
            {
                prevForeground = Native.GetForegroundWindow();
                SetExStyle(false);
                Activate();
                Native.SetForegroundWindow(Handle);
            }
            else
            {
                SetExStyle(true);
                var p = prevForeground;
                prevForeground = IntPtr.Zero;
                if (p != IntPtr.Zero && !IsOwnWindow(p) && Native.IsWindow(p)) Native.SetForegroundWindow(p);
            }
        }

        bool IsOwnWindow(IntPtr h)
        {
            int pid;
            Native.GetWindowThreadProcessId(h, out pid);
            return pid == Native.GetCurrentProcessId() || h == Handle;
        }

        /// <summary>Keystrokes must land in the app the user was working in, not in the panel.</summary>
        void FocusExternalForKeys()
        {
            var fg = Native.GetForegroundWindow();
            if (fg != IntPtr.Zero && !IsOwnWindow(fg)) return;
            if (lastExternal != IntPtr.Zero && Native.IsWindow(lastExternal))
            {
                ProcMonitor.Focus(lastExternal.ToInt64());
                System.Threading.Thread.Sleep(80);
            }
        }

        void ShowPanel()
        {
            if (!Visible) Show();
            if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
            ApplyMode(mode, true);
            if (!noActivate) Activate();
        }

        void SetupTray()
        {
            tray = new NotifyIcon { Icon = Icon ?? SystemIcons.Application, Text = "Jelly Panel", Visible = true };
            var menu = new ContextMenuStrip();
            menu.Items.Add("顯示面板", null, (s, e) => ShowPanel());
            menu.Items.Add("切換全螢幕 / 視窗", null, (s, e) => ApplyMode(mode == "fullscreen" ? "window" : "fullscreen", true));
            menu.Items.Add("移到觸控螢幕", null, (s, e) => { if (touchScreen != null) MoveToScreen(touchScreen); });
            menu.Items.Add(new ToolStripSeparator());
            menu.Items.Add("結束", null, (s, e) => Close());
            tray.ContextMenuStrip = menu;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) ShowPanel(); };
        }

        // ------------------------------------------------------------------ embedded YouTube

        const string YtHome = "https://m.youtube.com/";
        const string YtScript = @"(() => {
  const post = m => { try { chrome.webview.postMessage(m); } catch (e) {} };
  const isText = el => el && (el.tagName === 'INPUT' || el.tagName === 'TEXTAREA' || el.isContentEditable);
  document.addEventListener('focusin', e => { if (isText(e.target)) post('focus'); }, true);
  document.addEventListener('focusout', e => { if (isText(e.target)) post('blur'); }, true);
  let last = 0;
  document.addEventListener('pointerdown', () => { const n = Date.now(); if (n - last > 1500) { last = n; post('touch'); } }, true);
  // The mobile site pauses as soon as it is hidden, and the panel hides it whenever another page is open.
  const real = Object.getOwnPropertyDescriptor(Document.prototype, 'hidden');
  const hidden = () => !!(real && real.get && real.get.call(document));
  for (const [k, v] of [['hidden', false], ['webkitHidden', false], ['visibilityState', 'visible'], ['webkitVisibilityState', 'visible']])
    try { Object.defineProperty(Document.prototype, k, { configurable: true, enumerable: true, get: () => v }); } catch (e) {}
  for (const t of ['visibilitychange', 'webkitvisibilitychange']) window.addEventListener(t, e => e.stopImmediatePropagation(), true);
  // Listening in the background for a long time: stay 'active' so playback is not stopped to ask whether anyone is still there.
  setInterval(() => {
    const v = document.querySelector('video');
    if (!hidden() || !v || v.paused) return;
    for (const t of ['keydown', 'keyup']) document.dispatchEvent(new KeyboardEvent(t, { bubbles: true, key: 'Alt', code: 'AltLeft', keyCode: 18 }));
  }, 60000);
})();";

        async Task EnsureYt()
        {
            if (yt != null) return;
            MediaService.OwnWebMedia = true;
            // A second, hidden WebView2 otherwise takes part in touch routing (WebView2 issue #5371:
            // WM_POINTER goes to the wrong instance), so it stays disabled whenever it is not on screen.
            yt = new WebView2 { Visible = false, Enabled = false, DefaultBackgroundColor = Color.FromArgb(15, 15, 18) };
            Controls.Add(yt);
            yt.BringToFront();
            await yt.EnsureCoreWebView2Async(env);
            var c = yt.CoreWebView2;
            var s = c.Settings;
            var major = (env.BrowserVersionString ?? "150").Split('.')[0];
            s.UserAgent = "Mozilla/5.0 (Linux; Android 14; Pixel 8 Pro) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/" + major + ".0.0.0 Mobile Safari/537.36";
            s.AreDefaultContextMenusEnabled = false;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsSwipeNavigationEnabled = true;
            c.NewWindowRequested += (o, a) =>
            {
                a.Handled = true;
                // The panel is the browser: a pop-up or target=_blank just navigates this view.
                Uri u;
                if (Uri.TryCreate(a.Uri, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")) c.Navigate(a.Uri);
                else OpenExternal(a.Uri);
            };
            c.HistoryChanged += (o, a) => PostYtState();
            c.DocumentTitleChanged += (o, a) => PostYtState();
            c.NavigationStarting += (o, a) => { ytLoading = true; PostYtState(); };
            c.NavigationCompleted += (o, a) => { ytLoading = false; PostYtState(); };
            c.ContainsFullScreenElementChanged += (o, a) => { ytFull = c.ContainsFullScreenElement; LayoutYt(); PostYtState(); };
            c.WebMessageReceived += (o, a) =>
            {
                string m;
                try { m = a.TryGetWebMessageAsString(); } catch { return; }
                if (m == "focus") SetInputMode(true);
                else if (m == "blur") SetInputMode(false);
                else if (m == "touch") PostEvent("activity", null);
            };
            await c.AddScriptToExecuteOnDocumentCreatedAsync(YtScript);
            c.Navigate(YtHome);
        }

        void PostYtState()
        {
            if (yt == null || yt.CoreWebView2 == null) return;
            var c = yt.CoreWebView2;
            PostEvent("yt", new Dictionary<string, object>
            {
                { "canBack", c.CanGoBack }, { "canForward", c.CanGoForward }, { "url", c.Source },
                { "title", c.DocumentTitle }, { "loading", ytLoading }, { "full", ytFull }
            });
        }

        int ytRadius;
        System.Windows.Forms.Timer ytNap;

        void LayoutYt()
        {
            if (yt == null) return;
            bool show = ytFull || (ytWanted && ytRect.Width >= 8 && ytRect.Height >= 8);
            if (!show)
            {
                // Only hidden: whatever is playing keeps playing while another page is open.
                // Disabled too: a hidden-but-enabled second WebView2 breaks touch on the panel (WebView2 #5371).
                if (yt.Enabled) yt.Enabled = false;
                if (yt.Visible) { yt.Visible = false; NapYtLater(); }
                return;
            }
            if (ytNap != null) ytNap.Stop();
            ResumeYt();
            yt.Enabled = true;
            if (ytFull)
            {
                yt.Bounds = ClientRectangle;
                yt.Region = null;
            }
            else
            {
                yt.Bounds = new Rectangle(web.Left + ytRect.X, web.Top + ytRect.Y, ytRect.Width, ytRect.Height);
                yt.Region = ytRadius > 0 ? RoundedRegion(ytRect.Width, ytRect.Height, ytRadius) : null;
            }
            yt.Visible = true;
            yt.BringToFront();
        }

        /// <summary>
        /// A hidden YouTube page is frozen (no CPU at all) only after a minute with nothing loaded:
        /// no sound and no paused video that the now-playing card or media keys could resume.
        /// </summary>
        void NapYtLater()
        {
            if (ytNap == null)
            {
                ytNap = new System.Windows.Forms.Timer { Interval = 60000 };
                ytNap.Tick += (s, e) => NapYtNow();
            }
            ytNap.Stop();
            ytNap.Start();
        }

        void NapYtNow()
        {
            var c = yt == null ? null : yt.CoreWebView2;
            if (c == null || yt.Visible || c.IsSuspended) { ytNap.Stop(); return; }
            if (c.IsDocumentPlayingAudio || (media != null && media.HasOwnSession())) return; // look again next minute
            ytNap.Stop();
            try { c.TrySuspendAsync(); } catch (Exception ex) { Log.Error("yt-suspend", ex); }
        }

        void ResumeYt()
        {
            var c = yt == null ? null : yt.CoreWebView2;
            if (c == null) return;
            try { if (c.IsSuspended) c.Resume(); } catch (Exception ex) { Log.Error("yt-resume", ex); }
        }

        /// <summary>A media command may be meant for the hidden YouTube page: make sure it is awake to hear it.</summary>
        void WakeYt()
        {
            if (yt == null || yt.CoreWebView2 == null || !yt.CoreWebView2.IsSuspended) return;
            ResumeYt();
            if (!yt.Visible) NapYtLater();
        }

        static Region RoundedRegion(int w, int h, int r)
        {
            int d = Math.Min(r * 2, Math.Min(w, h));
            using (var p = new System.Drawing.Drawing2D.GraphicsPath())
            {
                p.AddArc(0, 0, d, d, 180, 90);
                p.AddArc(w - d, 0, d, d, 270, 90);
                p.AddArc(w - d, h - d, d, d, 0, 90);
                p.AddArc(0, h - d, d, d, 90, 90);
                p.CloseFigure();
                return new Region(p);
            }
        }
    }
}
