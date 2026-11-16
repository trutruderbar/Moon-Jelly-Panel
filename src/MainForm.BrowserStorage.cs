using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace JellyPanel
{
    sealed partial class MainForm
    {
        // Per-tab cache policy state, keyed by each tab's CoreWebView2.
        readonly Dictionary<CoreWebView2, string> browserStorageScripts = new Dictionary<CoreWebView2, string>();
        readonly Dictionary<CoreWebView2, bool> cachePolicyBypass = new Dictionary<CoreWebView2, bool>();
        readonly SemaphoreSlim cachePolicyGate = new SemaphoreSlim(1, 1);

        bool IsLiveCore(CoreWebView2 core)
        {
            foreach (var t in tabs)
                if (t.View != null && !t.View.IsDisposed && t.View.CoreWebView2 == core) return true;
            return false;
        }

        void ForgetBrowserCore(CoreWebView2 core)
        {
            browserStorageScripts.Remove(core);
            cachePolicyBypass.Remove(core);
        }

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
                if (!IsLiveCore(core)) return;
                string source = File.ReadAllText(Path.Combine(FindUiFolder(), "js", "browser-storage.js"))
                    .Replace("__JELLY_REDUCE_YOUTUBE_CACHE__", store.GetBool("browser.lowDisk", true) ? "true" : "false");
                string previous;
                if (browserStorageScripts.TryGetValue(core, out previous)) core.RemoveScriptToExecuteOnDocumentCreated(previous);
                string id = await core.AddScriptToExecuteOnDocumentCreatedAsync(source);
                if (IsLiveCore(core)) browserStorageScripts[core] = id;
                else { try { core.RemoveScriptToExecuteOnDocumentCreated(id); } catch { } }
            }
            finally { cachePolicyGate.Release(); }
        }

        async Task ApplyBrowserWorkerBypass(CoreWebView2 core, string address)
        {
            await cachePolicyGate.WaitAsync();
            try
            {
                if (!IsLiveCore(core)) return;
                bool bypass = store.GetBool("browser.lowDisk", true) && BrowserStoragePolicy.Youtube(address);
                bool current;
                if (cachePolicyBypass.TryGetValue(core, out current) && current == bypass) return;
                await core.CallDevToolsProtocolMethodAsync("Network.setBypassServiceWorker", "{\"bypass\":" + (bypass ? "true" : "false") + "}");
                if (IsLiveCore(core)) cachePolicyBypass[core] = bypass;
            }
            finally { cachePolicyGate.Release(); }
        }

        async Task<object> ChangeBrowserStoragePolicy()
        {
            foreach (var view in LiveViews())
            {
                var core = view.CoreWebView2;
                if (core == null) continue;
                await InstallBrowserStorageScript(core);
                if (!view.IsDisposed) await ApplyBrowserWorkerBypass(core, core.Source);
            }
            return true; // The document-start hook changes on the next navigation/reload.
        }
    }
}
