using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    /// <summary>
    /// One browser tab. Its WebView2 exists only while the tab is loaded: a new tab shows the panel's
    /// start page, and a restored or released tab sleeps with just its address until it is opened.
    /// </summary>
    sealed class BrowserTab
    {
        public int Id;
        public WebView2 View;
        public Task Init;
        public string Url;          // last http(s) address; null for a new tab
        public string Title = "";
        public bool Loading, Full, Audible, Muted;
        public byte[] Icon;
        public int IconVersion;
    }

    sealed partial class MainForm
    {
        // ------------------------------------------------------------------ embedded browser (tabs)

        const string YtHome = "https://www.google.com/";
        const int MaxTabs = 12, MaxClosedTabs = 10;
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

        readonly List<BrowserTab> tabs = new List<BrowserTab>();
        readonly List<Dictionary<string, object>> closedTabs = new List<Dictionary<string, object>>();
        readonly Dictionary<CoreWebView2Frame, BrowserTab> frameTabs = new Dictionary<CoreWebView2Frame, BrowserTab>();
        BrowserTab activeTab;
        int nextTabId = 1;
        bool browserShown, ambientChecked;

        /// <summary>
        /// Loads the active tab's page, restoring the last session on first use. Concurrent callers share
        /// one initialization. A new tab has no page: the panel draws its start page instead.
        /// </summary>
        Task EnsureYt()
        {
            EnsureTabs();
            var tab = activeTab;
            if (tab.Init != null && (tab.Init.IsFaulted || tab.Init.IsCanceled)) DisposeTabView(tab);
            if (tab.Init == null)
            {
                if (tab.Url == null) return Task.FromResult(true);
                tab.Init = InitTab(tab, true);
            }
            return tab.Init;
        }

        void EnsureTabs()
        {
            if (tabs.Count > 0) return;
            var saved = store.Get("browser.tabs") as System.Collections.IEnumerable;
            if (saved != null && !(saved is string))
                foreach (var item in saved)
                {
                    var d = Json.Obj(item);
                    var url = HttpAddress(Json.Str(d, "u"));
                    if (url != null && tabs.Count < MaxTabs) tabs.Add(new BrowserTab { Id = nextTabId++, Url = url, Title = Json.Str(d, "t", "") });
                }
            if (tabs.Count == 0) tabs.Add(new BrowserTab { Id = nextTabId++, Url = HttpAddress(store.GetString("browser.lastUrl", YtHome)) ?? YtHome });
            int index = (int)store.GetNum("browser.tab", 0);
            activeTab = tabs[Math.Max(0, Math.Min(tabs.Count - 1, index))];
            SyncActive();
        }

        static string HttpAddress(string address)
        {
            Uri u;
            return Uri.TryCreate(address, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https") ? u.AbsoluteUri : null;
        }

        BrowserTab FindTab(Dictionary<string, object> a)
        {
            int id = (int)Json.Num(a, "id", activeTab == null ? 0 : activeTab.Id);
            return tabs.FirstOrDefault(t => t.Id == id);
        }

        /// <summary><c>yt</c> always names the active tab's view (null while that tab is new or asleep).</summary>
        void SyncActive()
        {
            yt = activeTab == null ? null : activeTab.View;
        }

        async Task InitTab(BrowserTab tab, bool navigate)
        {
            MediaService.OwnWebMedia = true;
            // A second, hidden WebView2 otherwise takes part in touch routing (WebView2 issue #5371:
            // WM_POINTER goes to the wrong instance), so every view stays disabled whenever it is not on screen.
            var view = new WebView2 { Visible = false, Enabled = false, DefaultBackgroundColor = Color.FromArgb(15, 15, 18) };
            tab.View = view;
            if (tab == activeTab) yt = view;
            Controls.Add(view);
            view.BringToFront();
            bool loadAmbient = !ambientChecked;
            ambientChecked = true;
            await view.EnsureCoreWebView2Async(env);
            if (tab.View != view || view.IsDisposed) return;
            var c = view.CoreWebView2;
            var s = c.Settings;
            // Keep the real Windows UA and client hints consistent. Android spoofing selects
            // mobile layouts and players that do not match this desktop WebView2.
            s.AreDefaultContextMenusEnabled = false;
            s.AreDevToolsEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsPinchZoomEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            view.ZoomFactor = 1;
            c.IsMuted = tab.Muted;
            c.NewWindowRequested += (o, a) => OnNewWindow(tab, a);
            c.WindowCloseRequested += (o, a) => { if (tab.View == view) CloseTab(tab, false); };
            c.HistoryChanged += (o, a) => PostYtState();
            c.SourceChanged += (o, a) => { if (tab.View == view) { RememberTabUrl(tab); PostYtState(); } };
            c.DocumentTitleChanged += (o, a) => { if (tab.View != view) return; tab.Title = c.DocumentTitle; SaveTabs(); PostYtState(); };
            c.NavigationStarting += (o, a) =>
            {
                var address = BrowserPolicy.DesktopUrl(a.Uri);
                if (address != a.Uri) { a.Cancel = true; c.Navigate(address); return; }
                Observe(ApplyBrowserWorkerBypass(c, address));
                if (tab == activeTab) SetBrowserInputMode(false);
                tab.Loading = true; PostYtState();
            };
            c.NavigationCompleted += (o, a) => { if (tab.View != view) return; tab.Loading = false; RememberTabUrl(tab); PostYtState(); };
            c.ContainsFullScreenElementChanged += (o, a) =>
            {
                tab.Full = c.ContainsFullScreenElement;
                if (tab == activeTab) { ytFull = tab.Full; LayoutYt(); }
                PostYtState();
            };
            c.IsDocumentPlayingAudioChanged += (o, a) => { tab.Audible = c.IsDocumentPlayingAudio; PostYtState(); };
            c.FaviconChanged += (o, a) => Observe(LoadFavicon(tab, view));
            c.WebMessageReceived += (o, a) => OnBrowserMessage(tab, o, a);
            c.FrameCreated += (o, a) => BindBrowserFrame(tab, a.Frame);
            await c.AddScriptToExecuteOnDocumentCreatedAsync(YtScript + "\n" + File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-page.js")) + "\n" + File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-video.js")));
            ConfigureBrowserStorage(c);
            await InstallBrowserStorageScript(c);
            // The extension belongs to the shared profile: load and verify it once per browser session.
            if (loadAmbient) await LoadAmbientExtension(c);
            if (tab.View != view || view.IsDisposed) return;
            if (navigate) c.Navigate(BrowserPolicy.DesktopUrl(HttpAddress(tab.Url) ?? YtHome));
        }

        async Task LoadFavicon(BrowserTab tab, WebView2 view)
        {
            var c = view.IsDisposed ? null : view.CoreWebView2;
            if (c == null) return;
            byte[] bytes = null;
            if (!string.IsNullOrEmpty(c.FaviconUri))
                using (var stream = await c.GetFaviconAsync(CoreWebView2FaviconImageFormat.Png))
                {
                    if (stream != null)
                    {
                        var copy = new MemoryStream();
                        await stream.CopyToAsync(copy);
                        bytes = copy.ToArray();
                    }
                }
            if (tab.View != view) return;
            tab.Icon = bytes != null && bytes.Length > 0 && bytes.Length < 512 * 1024 ? bytes : null;
            tab.IconVersion++;
            PostYtState();
        }

        /// <summary>Links that open a new window become a new tab next to the one they came from.</summary>
        void OnNewWindow(BrowserTab opener, CoreWebView2NewWindowRequestedEventArgs a)
        {
            Uri u;
            bool blank = a.Uri == "about:blank";
            if (!blank && !(Uri.TryCreate(a.Uri, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")))
            {
                a.Handled = true;
                OpenExternal(a.Uri);
                return;
            }
            var openerCore = opener.View == null || opener.View.IsDisposed ? null : opener.View.CoreWebView2;
            if (tabs.Count >= MaxTabs || closing)
            {
                // Full: open the link where it was tapped rather than losing it.
                a.Handled = true;
                if (!blank && openerCore != null) openerCore.Navigate(BrowserPolicy.DesktopUrl(a.Uri));
                return;
            }
            var deferral = a.GetDeferral();
            var tab = AddTab(blank ? null : HttpAddress(a.Uri), tabs.IndexOf(opener) + 1);
            tab.Init = InitTab(tab, false);
            ActivateTab(tab);
            Observe(AdoptNewWindow(tab, a, deferral));
        }

        async Task AdoptNewWindow(BrowserTab tab, CoreWebView2NewWindowRequestedEventArgs a, CoreWebView2Deferral deferral)
        {
            try
            {
                await tab.Init;
                var view = tab.View;
                if (view != null && !view.IsDisposed && view.CoreWebView2 != null) a.NewWindow = view.CoreWebView2;
                a.Handled = true;
            }
            catch (Exception ex) { Log.Error("browser-new-tab", ex); a.Handled = true; }
            finally { deferral.Complete(); }
            if (tab == activeTab && !closing) { SyncActive(); LayoutYt(); }
            PostYtState();
        }

        BrowserTab AddTab(string url, int index = -1, string title = "")
        {
            if (tabs.Count >= MaxTabs) return null;
            var tab = new BrowserTab { Id = nextTabId++, Url = url, Title = title ?? "" };
            if (index < 0 || index > tabs.Count) tabs.Add(tab);
            else tabs.Insert(index, tab);
            return tab;
        }

        /// <summary>Show a tab. The previous one is only hidden, so its video or music keeps playing.</summary>
        void ActivateTab(BrowserTab tab)
        {
            if (tab == null || !tabs.Contains(tab)) return;
            if (tab != activeTab)
            {
                var old = activeTab;
                if (old != null)
                {
                    ReleaseBrowserInput();
                    HideView(old.View);
                }
                activeTab = tab;
                SyncActive();
                ytFull = tab.Full;
            }
            SaveTabs();
            if (ytWanted) Observe(ShowActiveTab());
            PostYtState();
        }

        async Task ShowActiveTab()
        {
            var tab = activeTab;
            await EnsureYt();
            if (tab != activeTab || closing) return;
            SyncActive();
            LayoutYt();
            PostYtState();
        }

        void CloseTab(BrowserTab tab, bool remember = true)
        {
            int index = tabs.IndexOf(tab);
            if (index < 0 || closing) return;
            if (remember && tab.Url != null)
            {
                closedTabs.Insert(0, new Dictionary<string, object> { { "u", tab.Url }, { "t", tab.Title ?? "" } });
                if (closedTabs.Count > MaxClosedTabs) closedTabs.RemoveAt(MaxClosedTabs);
            }
            bool wasActive = tab == activeTab;
            if (wasActive) ReleaseBrowserInput();
            DisposeTabView(tab);
            tabs.RemoveAt(index);
            if (tabs.Count == 0) tabs.Add(new BrowserTab { Id = nextTabId++ });
            MediaService.OwnWebMedia = tabs.Any(t => t.View != null);
            if (wasActive)
            {
                activeTab = null;
                ActivateTab(tabs[Math.Min(index, tabs.Count - 1)]);
            }
            else { SaveTabs(); PostYtState(); }
        }

        void MuteTab(BrowserTab tab, bool on)
        {
            tab.Muted = on;
            var c = tab.View == null || tab.View.IsDisposed ? null : tab.View.CoreWebView2;
            if (c != null) c.IsMuted = on;
            PostYtState();
        }

        void DisposeTabView(BrowserTab tab)
        {
            var view = tab.View;
            tab.View = null;
            tab.Init = null;
            tab.Loading = tab.Full = tab.Audible = false;
            if (tab == activeTab) { yt = null; ytFull = false; }
            if (view == null) return;
            CoreWebView2 core = null;
            try { core = view.IsDisposed ? null : view.CoreWebView2; } catch { }
            if (core != null) ForgetBrowserCore(core);
            foreach (var pair in frameTabs.Where(p => p.Value == tab).ToList()) { frameTabs.Remove(pair.Key); browserFrames.Remove(pair.Key); }
            try
            {
                Controls.Remove(view);
                view.Dispose();
            }
            catch (Exception ex) { Log.Error("yt-dispose", ex); }
        }

        static void HideView(WebView2 view)
        {
            if (view == null || view.IsDisposed) return;
            if (view.Enabled) view.Enabled = false;
            if (view.Visible) view.Visible = false;
        }

        void OnBrowserMessage(BrowserTab tab, object sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            string message;
            try { message = args.TryGetWebMessageAsString(); } catch { return; }
            if (message == "touch") { PostEvent("activity", null); return; }
            // Pages in background tabs may focus their own fields; only the tab on screen gets the keyboard.
            if (tab != activeTab || yt == null || !yt.Visible || !yt.Enabled) return;
            if (message == "focus") SetBrowserInputMode(true, sender);
            else if (message == "blur") SetBrowserInputMode(false, sender);
            else if (message == "keyboard-focus") SetBrowserKeyboardMode(true);
            else if (yt.ContainsFocus && IsOwnWindow(Native.GetForegroundWindow()))
            {
                if (message == "keyboard-address" && !ytFull) FocusPanelKeyboard("address");
                else if (message == "keyboard-release" && !ytFull) FocusPanelKeyboard("browser");
            }
        }

        void BindBrowserFrame(BrowserTab tab, CoreWebView2Frame frame)
        {
            browserFrames.Add(frame);
            frameTabs[frame] = tab;
            frame.WebMessageReceived += (sender, args) => OnBrowserMessage(tab, sender, args);
            frame.FrameCreated += (sender, args) => BindBrowserFrame(tab, args.Frame);
            frame.Destroyed += (sender, args) => { browserFrames.Remove(frame); frameTabs.Remove(frame); SetBrowserInputMode(false, frame); };
        }

        void RememberTabUrl(BrowserTab tab)
        {
            var view = tab.View;
            var url = HttpAddress(view == null || view.IsDisposed || view.CoreWebView2 == null ? null : view.CoreWebView2.Source);
            if (url == null) return;
            tab.Url = url;
            if (tab == activeTab) store.Set("browser.lastUrl", url);
            SaveTabs();
        }

        /// <summary>Capture every tab's current address before closing.</summary>
        void RememberBrowserUrl()
        {
            foreach (var t in tabs) RememberTabUrl(t);
            SaveTabs();
        }

        /// <summary>Open tabs survive a restart; only their addresses and titles are kept (never in backups).</summary>
        void SaveTabs()
        {
            if (tabs.Count == 0) return;
            var list = new List<object>();
            int active = 0;
            foreach (var t in tabs)
            {
                if (t.Url == null) continue;
                if (t == activeTab) active = list.Count;
                list.Add(new Dictionary<string, object> { { "u", t.Url }, { "t", t.Title ?? "" } });
            }
            store.Set("browser.tabs", list);
            store.Set("browser.tab", active);
        }

        void ApplyBrowserPolicy()
        {
            if (store.GetBool("browser.keepAlive", true)) { if (ytNap != null) ytNap.Stop(); }
            else if (!browserShown && tabs.Any(t => t.View != null)) NapYtLater();
        }

        Dictionary<string, object> TabInfo(BrowserTab t)
        {
            CoreWebView2 c = null;
            try { c = t.View == null || t.View.IsDisposed ? null : t.View.CoreWebView2; } catch { }
            string source = c == null ? null : c.Source;
            string url = !string.IsNullOrEmpty(source) && source != "about:blank" ? source : t.Url;
            string title = c != null && !string.IsNullOrEmpty(c.DocumentTitle) && c.DocumentTitle != "about:blank" ? c.DocumentTitle : t.Title;
            return new Dictionary<string, object>
            {
                { "id", t.Id }, { "url", url }, { "title", title ?? "" }, { "loading", t.Loading }, { "audible", t.Audible }, { "muted", t.Muted },
                { "icon", t.Icon == null ? 0 : t.IconVersion }, { "asleep", t.View == null && t.Url != null }, { "blank", t.View == null && t.Url == null }
            };
        }

        void PostYtState()
        {
            if (closing) return;
            EnsureTabs();
            var tab = activeTab;
            if (tab == null) return; // only while a closed tab hands over to its neighbour
            CoreWebView2 c = null;
            try { c = yt == null || yt.IsDisposed ? null : yt.CoreWebView2; } catch { }
            var info = TabInfo(tab);
            var list = new List<object>();
            foreach (var t in tabs) list.Add(t == tab ? info : TabInfo(t));
            PostEvent("yt", new Dictionary<string, object>
            {
                { "canBack", c != null && c.CanGoBack }, { "canForward", c != null && c.CanGoForward }, { "url", info["url"] },
                { "title", info["title"] }, { "loading", tab.Loading }, { "full", ytFull }, { "blank", info["blank"] },
                { "ambient", ambientState }, { "keyboard", inputFocus.BrowserKeyboard },
                { "tab", tab.Id }, { "tabs", list }, { "maxTabs", MaxTabs }, { "closed", closedTabs }
            });
        }

        int ytRadius;
        System.Windows.Forms.Timer ytNap;
        readonly HashSet<CoreWebView2Frame> browserFrames = new HashSet<CoreWebView2Frame>();
        bool ytNapping;

        void LayoutYt()
        {
            bool show = ytFull || (ytWanted && ytRect.Width >= 8 && ytRect.Height >= 8);
            if (!show)
            {
                bool wasShown = browserShown;
                browserShown = false;
                ReleaseBrowserInput();
                // Only hidden: whatever is playing keeps playing while another page is open.
                // Disabled too: a hidden-but-enabled second WebView2 breaks touch on the panel (WebView2 #5371).
                foreach (var t in tabs) HideView(t.View);
                if (wasShown) NapYtLater();
                return;
            }
            browserShown = true;
            if (ytNap != null) ytNap.Stop();
            foreach (var t in tabs) if (t != activeTab) HideView(t.View);
            if (yt == null || yt.IsDisposed) return; // A new tab shows the panel's own start page underneath.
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
            FocusBrowserWhenReady();
        }

        /// <summary>
        /// Release an opted-out idle browser after a minute; paused media sessions alone must not pin it.
        /// Active audio/video in any tab, including muted media inside frames, keeps every tab alive.
        /// </summary>
        void NapYtLater()
        {
            if (ytNap == null)
            {
                ytNap = new System.Windows.Forms.Timer { Interval = 60000 };
                ytNap.Tick += (s, e) => Observe(NapYtNow());
            }
            ytNap.Stop();
            ytNap.Start();
        }

        async Task<bool> BrowserHasPlayback(WebView2 view)
        {
            const string playing = "Array.from(document.querySelectorAll('video,audio')).some(v=>!v.paused&&!v.ended)";
            var tab = tabs.FirstOrDefault(t => t.View == view);
            var queries = new List<Task<string>> { view.CoreWebView2.ExecuteScriptAsync(playing) };
            foreach (var frame in new List<CoreWebView2Frame>(browserFrames))
            {
                BrowserTab owner;
                if (tab == null || !frameTabs.TryGetValue(frame, out owner) || owner == tab) queries.Add(FramePlaybackStatus(frame, playing));
            }
            var all = Task.WhenAll(queries);
            if (await Task.WhenAny(all, Task.Delay(2000)) != all) { Observe(all); return true; }
            foreach (string result in await all) if (result == "true") return true;
            return false;
        }

        async Task<string> FramePlaybackStatus(CoreWebView2Frame frame, string script)
        {
            try { return await frame.ExecuteScriptAsync(script); }
            catch { return browserFrames.Contains(frame) ? "true" : "false"; }
        }

        List<WebView2> LiveViews()
        {
            return tabs.Where(t => t.View != null && !t.View.IsDisposed).Select(t => t.View).ToList();
        }

        async Task NapYtNow()
        {
            if (ytNapping) return;
            if (store.GetBool("browser.keepAlive", true)) { if (ytNap != null) ytNap.Stop(); return; }
            var views = LiveViews();
            if (views.Count == 0 || browserShown || closing) { if (ytNap != null) ytNap.Stop(); return; }
            ytNapping = true;
            try
            {
                var mediaService = media;
                if (views.Any(v => v.CoreWebView2 != null && v.CoreWebView2.IsDocumentPlayingAudio)) return;
                if (mediaService != null && await Task.Run(() => mediaService.HasOwnSession(true))) return;
                foreach (var view in views)
                    if (!view.IsDisposed && view.CoreWebView2 != null && await BrowserHasPlayback(view)) return;
                // Visibility can change while the renderers answer. Never close a page the user reopened.
                if (browserShown || store.GetBool("browser.keepAlive", true) || closing) return;
                if (LiveViews().Any(v => v.CoreWebView2 != null && v.CoreWebView2.IsDocumentPlayingAudio)) return;
                if (ytNap != null) ytNap.Stop();
                DisposeYt();
            }
            catch (Exception ex) { if (!closing) Log.Error("browser-idle-check", ex); }
            finally { ytNapping = false; }
        }

        /// <summary>
        /// Release every tab's page (after a long idle, or when closing). The tabs themselves stay and
        /// reload when opened again.
        /// </summary>
        void DisposeYt(bool remember = true)
        {
            if (!tabs.Any(t => t.View != null)) return;
            ReleaseBrowserInput();
            foreach (var t in tabs)
            {
                if (remember) RememberTabUrl(t);
                DisposeTabView(t);
            }
            browserFrames.Clear();
            frameTabs.Clear();
            yt = null;
            ytFull = false;
            ytWanted = false;
            browserShown = false;
            ambientChecked = false;
            MediaService.OwnWebMedia = false;
        }

        void ResumeYt()
        {
            var c = yt == null || yt.IsDisposed ? null : yt.CoreWebView2;
            if (c == null) return;
            try { if (c.IsSuspended) c.Resume(); } catch (Exception ex) { Log.Error("yt-resume", ex); }
        }

        /// <summary>A media command may be meant for a hidden tab: make sure every tab is awake to hear it.</summary>
        void WakeYt()
        {
            foreach (var view in LiveViews())
            {
                var c = view.CoreWebView2;
                try { if (c != null && c.IsSuspended) c.Resume(); } catch (Exception ex) { Log.Error("yt-resume", ex); }
            }
        }

        // ------------------------------------------------------------------ bridge commands

        Task<object> BrowserCommand(string cmd, Dictionary<string, object> a)
        {
            EnsureTabs();
            switch (cmd)
            {
                case "yt.nav":
                    BrowserNavigate(Json.Str(a, "action", ""), Json.Str(a, "url", ""));
                    if (Json.Bool(a, "focus")) SetBrowserKeyboardMode(true);
                    break;
                case "yt.tabNew":
                    {
                        var url = HttpAddress(Json.Str(a, "url", ""));
                        var tab = AddTab(url, Json.Bool(a, "next") ? tabs.IndexOf(activeTab) + 1 : -1);
                        if (tab == null) throw new InvalidOperationException("最多只能開 " + MaxTabs + " 個分頁");
                        ActivateTab(tab);
                        break;
                    }
                case "yt.tabSelect":
                    var selected = FindTab(a);
                    ActivateTab(selected);
                    if (selected != null && (selected.View != null || selected.Url != null) && Json.Bool(a, "focus"))
                        SetBrowserKeyboardMode(true);
                    break;
                case "yt.tabMove":
                    var moving = FindTab(a);
                    int beforeId = (int)Json.Num(a, "before", -1);
                    var before = tabs.FirstOrDefault(t => t.Id == beforeId);
                    if (moving == null || before == moving || (before == null && beforeId != 0)) break;
                    tabs.Remove(moving);
                    tabs.Insert(before == null ? tabs.Count : tabs.IndexOf(before), moving);
                    SaveTabs();
                    PostYtState();
                    break;
                case "yt.tabClose": { var tab = FindTab(a); if (tab != null) CloseTab(tab); break; }
                case "yt.tabMute": { var tab = FindTab(a); if (tab != null) MuteTab(tab, Json.Bool(a, "on")); break; }
                case "yt.tabDuplicate":
                    {
                        var source = FindTab(a);
                        if (source == null || source.Url == null) break;
                        var tab = AddTab(source.Url, tabs.IndexOf(source) + 1, source.Title);
                        if (tab == null) throw new InvalidOperationException("最多只能開 " + MaxTabs + " 個分頁");
                        ActivateTab(tab);
                        break;
                    }
                case "yt.tabCloseOthers":
                    {
                        var keep = FindTab(a);
                        if (keep == null) break;
                        foreach (var t in tabs.Where(t => t != keep).ToList()) CloseTab(t);
                        ActivateTab(keep);
                        break;
                    }
                case "yt.tabReopen":
                    {
                        int index = (int)Json.Num(a, "index", 0);
                        if (index < 0 || index >= closedTabs.Count) break;
                        var entry = closedTabs[index];
                        var tab = AddTab(Json.Str(entry, "u"), -1, Json.Str(entry, "t", ""));
                        if (tab == null) throw new InvalidOperationException("最多只能開 " + MaxTabs + " 個分頁");
                        closedTabs.RemoveAt(index);
                        ActivateTab(tab);
                        break;
                    }
            }
            return Task.FromResult<object>(true);
        }

        void BrowserNavigate(string action, string address)
        {
            var tab = activeTab;
            var c = yt == null || yt.IsDisposed ? null : yt.CoreWebView2;
            if (action == "url" || action == "home")
            {
                var url = action == "home" ? YtHome : HttpAddress(address);
                if (url == null) return;
                if (c != null) { c.Navigate(BrowserPolicy.DesktopUrl(url)); return; }
                // A new or sleeping tab loads straight to the address (one still starting picks it up).
                tab.Url = url;
                tab.Title = "";
                SaveTabs();
                if (tab.Init == null) Observe(ShowActiveTab());
                PostYtState();
                return;
            }
            if (action == "ambient")
            {
                if (Json.Str(ambientState, "state") != "ready") throw new InvalidOperationException("Ambient 擴充功能尚未就緒");
                OpenPageInNewTab("chrome-extension://" + AmbientSettings.ExtensionId + "/options.html", "環境光設定");
                return;
            }
            if (c == null) return;
            switch (action)
            {
                case "back": if (c.CanGoBack) c.GoBack(); break;
                case "forward": if (c.CanGoForward) c.GoForward(); break;
                case "reload": c.Reload(); break;
                case "stop": c.Stop(); tab.Loading = false; PostYtState(); break;
            }
        }

        /// <summary>Panel-owned pages (extension settings) open beside the current tab instead of replacing it.</summary>
        void OpenPageInNewTab(string address, string title)
        {
            var tab = AddTab(null, tabs.IndexOf(activeTab) + 1, title);
            if (tab == null) throw new InvalidOperationException("最多只能開 " + MaxTabs + " 個分頁");
            tab.Init = InitTab(tab, false);
            ActivateTab(tab);
            Observe(NavigateWhenReady(tab, address));
        }

        async Task NavigateWhenReady(BrowserTab tab, string address)
        {
            await tab.Init;
            var view = tab.View;
            if (view != null && !view.IsDisposed && view.CoreWebView2 != null) view.CoreWebView2.Navigate(address);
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
