using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    sealed partial class MainForm
    {
        // ------------------------------------------------------------------ embedded YouTube

        const string YtHome = "https://www.google.com/";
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

        Task ytInit;
        Task EnsureYt()
        {
            if (ytInit != null && (ytInit.IsFaulted || ytInit.IsCanceled))
            {
                bool wanted = ytWanted; DisposeYt(false); ytInit = null; ytWanted = wanted;
            }
            if (ytInit == null) ytInit = InitYt();
            return ytInit;
        }

        async Task InitYt()
        {
            if (yt != null) return;
            MediaService.OwnWebMedia = true;
            // A second, hidden WebView2 otherwise takes part in touch routing (WebView2 issue #5371:
            // WM_POINTER goes to the wrong instance), so it stays disabled whenever it is not on screen.
            yt = new WebView2 { Visible = false, Enabled = false, DefaultBackgroundColor = Color.FromArgb(15, 15, 18) };
            Controls.Add(yt);
            yt.BringToFront();
            var view = yt;
            await view.EnsureCoreWebView2Async(env);
            if (yt != view || view.IsDisposed) return;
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
            c.NewWindowRequested += (o, a) =>
            {
                a.Handled = true;
                // The panel is the browser: a pop-up or target=_blank just navigates this view.
                Uri u;
                if (Uri.TryCreate(a.Uri, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")) c.Navigate(BrowserPolicy.DesktopUrl(a.Uri));
                else OpenExternal(a.Uri);
            };
            c.HistoryChanged += (o, a) => PostYtState();
            c.DocumentTitleChanged += (o, a) => PostYtState();
            c.NavigationStarting += (o, a) =>
            {
                var address = BrowserPolicy.DesktopUrl(a.Uri);
                if (address != a.Uri) { a.Cancel = true; c.Navigate(address); return; }
                Observe(ApplyBrowserWorkerBypass(c, address));
                SetBrowserInputMode(false);
                ytLoading = true; PostYtState();
            };
            c.NavigationCompleted += (o, a) => { ytLoading = false; RememberBrowserUrl(); PostYtState(); };
            c.ContainsFullScreenElementChanged += (o, a) => { ytFull = c.ContainsFullScreenElement; LayoutYt(); PostYtState(); };
            c.WebMessageReceived += OnBrowserMessage;
            c.FrameCreated += (o, a) => BindBrowserFrame(a.Frame);
            await c.AddScriptToExecuteOnDocumentCreatedAsync(YtScript + "\n" + File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-page.js")) + "\n" + File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-video.js")));
            ConfigureBrowserStorage(c);
            await InstallBrowserStorageScript(c);
            await LoadAmbientExtension(c);
            if (yt != view || view.IsDisposed) return;
            var lastUrl = store.GetString("browser.lastUrl", YtHome);
            Uri last;
            c.Navigate(Uri.TryCreate(lastUrl, UriKind.Absolute, out last) && (last.Scheme == "http" || last.Scheme == "https") ? BrowserPolicy.DesktopUrl(last.AbsoluteUri) : YtHome);
        }

        void OnBrowserMessage(object sender, CoreWebView2WebMessageReceivedEventArgs args)
        {
            string message;
            try { message = args.TryGetWebMessageAsString(); } catch { return; }
            if (message == "touch") { PostEvent("activity", null); return; }
            if (yt == null || !yt.Visible || !yt.Enabled) return;
            if (message == "focus") SetBrowserInputMode(true, sender);
            else if (message == "blur") SetBrowserInputMode(false, sender);
            else if (message == "keyboard-focus") SetBrowserKeyboardMode(true);
            else if (message == "keyboard-release") SetBrowserKeyboardMode(false);
        }

        void BindBrowserFrame(CoreWebView2Frame frame)
        {
            browserFrames.Add(frame);
            frame.WebMessageReceived += OnBrowserMessage;
            frame.FrameCreated += (sender, args) => BindBrowserFrame(args.Frame);
            frame.Destroyed += (sender, args) => { browserFrames.Remove(frame); SetBrowserInputMode(false, frame); };
        }

        void RememberBrowserUrl()
        {
            Uri url;
            var source = yt == null || yt.CoreWebView2 == null ? null : yt.CoreWebView2.Source;
            if (Uri.TryCreate(source, UriKind.Absolute, out url) && (url.Scheme == "http" || url.Scheme == "https"))
                store.Set("browser.lastUrl", url.AbsoluteUri);
        }

        void ApplyBrowserPolicy()
        {
            if (store.GetBool("browser.keepAlive", true)) { if (ytNap != null) ytNap.Stop(); }
            else if (yt != null && !yt.Visible) NapYtLater();
        }

        void PostYtState()
        {
            if (yt == null || yt.IsDisposed || yt.CoreWebView2 == null || closing) return;
            var c = yt.CoreWebView2;
            PostEvent("yt", new Dictionary<string, object>
            {
                { "canBack", c.CanGoBack }, { "canForward", c.CanGoForward }, { "url", c.Source },
                { "title", c.DocumentTitle }, { "loading", ytLoading }, { "full", ytFull }, { "ambient", ambientState }, { "keyboard", inputFocus.BrowserKeyboard }
            });
        }

        int ytRadius;
        System.Windows.Forms.Timer ytNap;
        readonly HashSet<CoreWebView2Frame> browserFrames = new HashSet<CoreWebView2Frame>();
        bool ytNapping;

        void LayoutYt()
        {
            if (yt == null) return;
            bool show = ytFull || (ytWanted && ytRect.Width >= 8 && ytRect.Height >= 8);
            if (!show)
            {
                ReleaseBrowserInput();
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
        /// Release an opted-out idle page after a minute; paused media sessions alone must not pin it.
        /// Active audio/video, including muted media inside frames, remains alive.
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
            var queries = new List<Task<string>> { view.CoreWebView2.ExecuteScriptAsync(playing) };
            foreach (var frame in new List<CoreWebView2Frame>(browserFrames)) queries.Add(FramePlaybackStatus(frame, playing));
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

        async Task NapYtNow()
        {
            if (ytNapping) return;
            if (store.GetBool("browser.keepAlive", true)) { if (ytNap != null) ytNap.Stop(); return; }
            var view = yt;
            if (view == null || view.Visible || closing) { if (ytNap != null) ytNap.Stop(); return; }
            ytNapping = true;
            try
            {
                var c = view.CoreWebView2;
                var mediaService = media;
                if (c != null && (c.IsDocumentPlayingAudio || (mediaService != null && await Task.Run(() => mediaService.HasOwnSession(true))) || await BrowserHasPlayback(view))) return;
                // Visibility/identity can change while the renderer answers. Never close a page the user reopened.
                if (view != yt || view.IsDisposed || view.Visible || store.GetBool("browser.keepAlive", true) || closing) return;
                if (c != null && c.IsDocumentPlayingAudio) return;
                if (ytNap != null) ytNap.Stop();
                DisposeYt();
            }
            catch (Exception ex) { if (view == yt && !view.IsDisposed && !closing) Log.Error("browser-idle-check", ex); }
            finally { ytNapping = false; }
        }

        /// <summary>整個銷毀內嵌瀏覽器（離開分頁一段時間後）。下次進入會自動重建。</summary>
        void DisposeYt(bool remember = true)
        {
            if (yt == null) return;
            ReleaseBrowserInput();
            if (remember) RememberBrowserUrl();
            try
            {
                Controls.Remove(yt);
                yt.Dispose();
            }
            catch (Exception ex) { Log.Error("yt-dispose", ex); }
            yt = null;
            browserStorageScript = null;
            browserStorageScriptCore = null;
            cachePolicyCore = null;
            browserFrames.Clear();
            ytInit = null;
            ytFull = false;
            ytWanted = false;
            MediaService.OwnWebMedia = false;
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
