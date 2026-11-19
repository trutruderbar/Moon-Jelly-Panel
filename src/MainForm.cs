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
        readonly SaveQueue saves = new SaveQueue();
        bool panelReady, closing, closeReady;
        int flushRequest;
        TaskCompletionSource<bool> flushCompletion;
        bool restoreBusy, restoredData;
        BackupPackage pendingBackup;
        string backupToken, recoveryFolder;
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
        readonly InputFocusState inputFocus = new InputFocusState();
        object browserTextOwner;
        string mode, screenName, touchScreen;
        Rectangle winBounds;
        bool winMax;
        IntPtr prevForeground, lastExternal;

        Rectangle ytRect;
        bool ytWanted, ytFull;

        public MainForm()
        {
            GameMode.Recover();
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
            if (m.Msg == Native.WM_HOTKEY && m.WParam.ToInt64() == 1) { ShowPanel(); return; }
            if (m.Msg == Native.WM_DISPLAYCHANGE)
                BeginInvoke(new Action(OnDisplaysChanged));
            base.WndProc(ref m);
        }

        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);
            ApplyCorners();
            Clip.OnChanged = () => PostEvent("clip", null);
            Native.AddClipboardFormatListener(Handle); // 剪貼簿歷史與 WebView2 無關，越早掛越好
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
            Native.RegisterHotKey(Handle, 1, Native.MOD_CONTROL | Native.MOD_ALT, 0x4A); // Ctrl+Alt+J 呼喚面板
            Remote.Handler = (cmd, arg) => BeginInvoke(new Action(() => RemoteExec(cmd, arg)));
            GameMode.VolumeGet = () =>
            {
                var task = audio.Run(() => (object)audio.MasterVolume());
                if (!task.Wait(2000)) throw new TimeoutException("讀取音量逾時");
                return Convert.ToDouble(task.Result);
            };
            GameMode.VolumeSet = (v) =>
            {
                var task = audio.Run(() => { audio.SetVolume("", false, v); return null; });
                if (!task.Wait(2000)) throw new TimeoutException("還原音量逾時");
            };
            StartServices();
        }

        protected override async void OnFormClosing(FormClosingEventArgs e)
        {
            if (closeReady) { base.OnFormClosing(e); return; }
            e.Cancel = true;
            base.OnFormClosing(e);
            e.Cancel = true;
            if (restoreBusy) return;
            if (closing) return;
            closing = true;
            try
            {
                if (!restoredData && panelReady && web.CoreWebView2 != null)
                {
                    flushCompletion = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
                    PostEvent("app.flush", new Dictionary<string, object> { { "id", ++flushRequest } });
                    if (await Task.WhenAny(flushCompletion.Task, Task.Delay(10000)) != flushCompletion.Task)
                        throw new TimeoutException("等待畫面儲存逾時，請稍後再試");
                    await flushCompletion.Task;
                }
                if (!restoredData) await saves.Drain();
                if (!restoredData) RememberBrowserUrl();
                if (restoredData)
                {
                    try { await Task.Run(() => sys.FlushUsage()); } catch (Exception ex) { Log.Error("restore-exit-usage", ex); }
                }
                else await Task.Run(() => sys.FlushUsage());
                if (!restoredData) { SaveBounds(); store.Flush(); }
            }
            catch (Exception ex)
            {
                closing = false;
                PostEvent("app.flushCanceled", null);
                Log.Error("close-save", ex);
                MessageBox.Show(this, "儲存尚未完成，已保留視窗。\n\n" + ex.Message, "Jelly Panel", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            finally { flushCompletion = null; }
            GameMode.Stop(); // Restore before the audio worker exits; Auto() can no longer reopen it.
            Remote.Stop();
            Remote.Handler = null;
            if (ytNap != null) { ytNap.Stop(); ytNap.Dispose(); }
            DisposeYt(false);
            if (media != null) media.Stop();
            try { audio.Stop(); sys.Stop(); } catch { }
            try { Native.RemoveClipboardFormatListener(Handle); } catch { }
            Clip.OnChanged = null;
            try { Native.UnregisterHotKey(Handle, 1); } catch { }
            if (tray != null) { tray.Visible = false; tray.Dispose(); }
            closeReady = true;
            closing = false;
            BeginInvoke(new Action(Close));
        }

        /// <summary>B3：跨螢幕框選 → 截圖 → OCR → 文字進剪貼簿。透過事件「ocr」回報結果。</summary>
        async void ShowRegionPick()
        {
            try
            {
                Rectangle? sel;
                Rectangle capture = Rectangle.Empty;
                using (var pick = new RegionPick())
                {
                    pick.Show(this);
                    sel = await pick.PickTask;
                    if (sel != null) capture = pick.CaptureRect;
                }
                if (sel == null) { PostEvent("ocr", new Dictionary<string, object> { { "ok", false }, { "canceled", true } }); return; }
                await Task.Delay(350); // 等遮罩完全從畫面消失
                var png = ScreenCap.Shot(capture);
                var text = await ScreenCap.Ocr(png);
                if (string.IsNullOrEmpty(text))
                {
                    PostEvent("ocr", new Dictionary<string, object> { { "ok", false }, { "msg", "框選的範圍裡沒有找到文字" } });
                    return;
                }
                Clip.AddText(text);
                PostEvent("ocr", new Dictionary<string, object> { { "ok", true }, { "text", text }, { "n", text.Length } });
            }
            catch (Exception ex)
            {
                Log.Error("ocr-pick", ex);
                PostEvent("ocr", new Dictionary<string, object> { { "ok", false }, { "msg", ex.Message } });
            }
        }

        /// <summary>手機遙控的白名單命令：丟回 UI 執行緒後與面板共用同一套後端。</summary>
        void RemoteExec(string cmd, string arg)
        {
            switch (cmd)
            {
                case "nav":
                    var keys = RemoteCommands.NavigationKeys(arg);
                    if (keys != null) SystemControl.SendCombo(keys);
                    break;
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
            opts.AreBrowserExtensionsEnabled = true;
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
            FreshUiCache(udf); // UI 檔案比快取新時清快取：改版後第一次啟動一定載入最新程式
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
            sys.OnFps = d => PostEvent("fps", d);
            audio.OnMeters = PostRaw;
            audio.OnSpectrum = PostRaw;
            audio.OnChanged = d => PostEvent("audio", d);
            sys.PingHost = store.GetString("net.pingHost", "1.1.1.1");
            sys.WantFps = store.GetBool("monitor.fps", true);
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
            m.ResolveName = parsingName =>
            {
                var task = shell.Run(() => shell.NameOf(parsingName));
                return task.Wait(2000) ? task.Result : null;
            };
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
            else if (kind == "favicon" && q.TryGetValue("t", out val))
            {
                var tab = tabs.FirstOrDefault(t => t.Id.ToString() == val);
                work = Task.FromResult(tab == null ? null : tab.Icon);
            }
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

        /// <summary>UI 檔案比快取新時清掉快取：改版後第一次啟動一定載入最新程式（平常啟動保留快取）。</summary>
        static void FreshUiCache(string udf)
        {
            try
            {
                var stamp = Path.Combine(Log.DataDir, "uistamp.txt");
                var newest = Directory.GetFiles(FindUiFolder(), "*.*", SearchOption.AllDirectories)
                    .Select(File.GetLastWriteTimeUtc).DefaultIfEmpty(DateTime.MinValue).Max();
                var last = File.Exists(stamp) ? DateTime.Parse(File.ReadAllText(stamp), System.Globalization.CultureInfo.InvariantCulture) : DateTime.MinValue;
                if (newest > last)
                {
                    foreach (var d in new[] { "Cache", "Code Cache" })
                        try { Directory.Delete(Path.Combine(udf, "EBWebView", "Default", d), true); } catch { }
                    Log.Info("ui updated — cleared webview cache");
                }
                Directory.CreateDirectory(Path.GetDirectoryName(stamp));
                File.WriteAllText(stamp, newest.ToString("o", System.Globalization.CultureInfo.InvariantCulture));
            }
            catch (Exception ex) { Log.Error("ui-fresh", ex); }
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

                // 網頁 App 的 Service Worker / IndexedDB 也會一直長大（Google/YouTube 用得很兇）：
                // 各自超過門檻就清掉，代價只是下次開那個網頁要重新註冊（幾秒）。
                long sw = DirSize(Path.Combine(profile, "Service Worker"));
                if (sw > 120L * 1024 * 1024)
                {
                    Log.Info("pruning service worker storage: " + (sw / 1024 / 1024) + " MB");
                    try { Directory.Delete(Path.Combine(profile, "Service Worker"), true); } catch { }
                }
                long idb = DirSize(Path.Combine(profile, "IndexedDB"));
                if (idb > 80L * 1024 * 1024)
                {
                    Log.Info("pruning indexeddb: " + (idb / 1024 / 1024) + " MB");
                    try { Directory.Delete(Path.Combine(profile, "IndexedDB"), true); } catch { }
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

    }
}
