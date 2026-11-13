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
                SetBrowserInputMode(false);
                ytLoading = true; PostYtState();
            };
            c.NavigationCompleted += (o, a) => { ytLoading = false; RememberBrowserUrl(); PostYtState(); };
            c.ContainsFullScreenElementChanged += (o, a) => { ytFull = c.ContainsFullScreenElement; LayoutYt(); PostYtState(); };
            c.WebMessageReceived += OnBrowserMessage;
            c.FrameCreated += (o, a) => BindBrowserFrame(a.Frame);
            await c.AddScriptToExecuteOnDocumentCreatedAsync(YtScript + "\n" + File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-page.js")) + "\n" + File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-video.js")));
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
            frame.WebMessageReceived += OnBrowserMessage;
            frame.FrameCreated += (sender, args) => BindBrowserFrame(args.Frame);
            frame.Destroyed += (sender, args) => SetBrowserInputMode(false, frame);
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
            if (store.GetBool("browser.keepAlive", true)) { ytNap.Stop(); return; }
            if (yt == null) { if (ytNap != null) ytNap.Stop(); return; }
            if (yt.Visible) { ytNap.Stop(); return; }
            var c = yt.CoreWebView2;
            if (c != null && (c.IsDocumentPlayingAudio || (media != null && media.HasOwnSession()))) return; // look again next minute
            ytNap.Stop();
            DisposeYt(); // 徹底移除第二個 WebView2：視窗樹裡只剩一個，dock 觸控才不會被干擾（WebView2 #5371）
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
