using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace JellyPanel
{
    sealed partial class MainForm
    {
        string browserStorageScript;
        CoreWebView2 browserStorageScriptCore;
        CoreWebView2 cachePolicyCore;
        bool cachePolicyBypass;
        readonly SemaphoreSlim cachePolicyGate = new SemaphoreSlim(1, 1);

        void ConfigureBrowserStorage(CoreWebView2 core)
        {
            core.AddWebResourceRequestedFilter("*://*.youtube.com/sw.js*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.AddWebResourceRequestedFilter("*://youtube.com/sw.js*", CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            core.WebResourceRequested += (sender, args) =>
            {
                if (store.GetBool("browser.lowDisk", true) && BrowserStoragePolicy.OfflineWorker(args.Request.Uri))
                    args.Response = env.CreateWebResourceResponse(null, 410, "Gone", "Content-Type: application/javascript\r\nCache-Control: no-store");
            };
        }

        async Task InstallBrowserStorageScript(CoreWebView2 core)
        {
            await cachePolicyGate.WaitAsync();
            try
            {
                if (yt == null || yt.IsDisposed || yt.CoreWebView2 != core) return;
                string source = File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-storage.js"))
                    .Replace("__JELLY_REDUCE_YOUTUBE_CACHE__", store.GetBool("browser.lowDisk", true) ? "true" : "false");
                if (browserStorageScriptCore == core && browserStorageScript != null) core.RemoveScriptToExecuteOnDocumentCreated(browserStorageScript);
                string id = await core.AddScriptToExecuteOnDocumentCreatedAsync(source);
                if (yt != null && !yt.IsDisposed && yt.CoreWebView2 == core) { browserStorageScriptCore = core; browserStorageScript = id; }
                else { try { core.RemoveScriptToExecuteOnDocumentCreated(id); } catch { } }
            }
            finally { cachePolicyGate.Release(); }
        }

        async Task ApplyBrowserWorkerBypass(CoreWebView2 core, string address)
        {
            await cachePolicyGate.WaitAsync();
            try
            {
                if (yt == null || yt.IsDisposed || yt.CoreWebView2 != core) return;
                bool bypass = store.GetBool("browser.lowDisk", true) && BrowserStoragePolicy.Youtube(address);
                if (cachePolicyCore == core && cachePolicyBypass == bypass) return;
                await core.CallDevToolsProtocolMethodAsync("Network.setBypassServiceWorker", "{\"bypass\":" + (bypass ? "true" : "false") + "}");
                if (yt != null && !yt.IsDisposed && yt.CoreWebView2 == core) { cachePolicyCore = core; cachePolicyBypass = bypass; }
            }
            finally { cachePolicyGate.Release(); }
        }

        async Task<object> ChangeBrowserStoragePolicy()
        {
            var view = yt;
            var core = view == null ? null : view.CoreWebView2;
            if (core != null)
            {
                await InstallBrowserStorageScript(core);
                if (view == yt && !view.IsDisposed) await ApplyBrowserWorkerBypass(core, core.Source);
            }
            return true; // The document-start hook changes on the next navigation/reload.
        }
    }
}
