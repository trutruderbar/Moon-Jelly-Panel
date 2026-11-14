using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        static async Task BrowserStorageChecks(MainForm form, WebView2 browser)
        {
            var store = (Store)typeof(MainForm).GetField("store", Instance).GetValue(form);
            var change = typeof(MainForm).GetMethod("ChangeBrowserStoragePolicy", Instance);
            var env = (CoreWebView2Environment)typeof(MainForm).GetField("env", Instance).GetValue(form);
            var c = browser.CoreWebView2;
            const string yt = "https://www.youtube.com/jelly-cache-page";
            const string other = "https://cache.example.test/jelly-cache-page";
            EventHandler<CoreWebView2WebResourceRequestedEventArgs> handler = (s, e) =>
            {
                var uri = new Uri(e.Request.Uri);
                string body, mime;
                if (uri.AbsolutePath == "/jelly-cache-page")
                {
                    body = "<!doctype html><body id='cache-fixture'><script>async function registerProbe(prototype){document.body.dataset.worker='';try{const register=prototype?ServiceWorkerContainer.prototype.register:navigator.serviceWorker.register;await register.call(navigator.serviceWorker,'/sw.js?jelly-cache-probe');document.body.dataset.worker='registered'}catch(e){document.body.dataset.worker=e.name;document.body.dataset.workerError=e.message}}</script>";
                    mime = "text/html";
                }
                else if (uri.AbsolutePath == "/sw.js" && uri.Query == "?jelly-cache-probe")
                {
                    if (store.GetBool("browser.lowDisk", true) && BrowserStoragePolicy.OfflineWorker(e.Request.Uri)) return;
                    body = "self.addEventListener('install',e=>e.waitUntil(self.skipWaiting()));";
                    mime = "application/javascript";
                }
                else return;
                e.Response = env.CreateWebResourceResponse(new MemoryStream(Encoding.UTF8.GetBytes(body)), 200, "OK", "Content-Type: " + mime + "\r\nCache-Control: no-store");
            };
            foreach (string pattern in new[] { "https://www.youtube.com/*", "https://cache.example.test/*" })
                c.AddWebResourceRequestedFilter(pattern, CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            c.WebResourceRequested += handler;
            try
            {
                store.Set("browser.lowDisk", true); await (Task<object>)change.Invoke(form, null);
                c.Navigate(yt); await WaitScript(browser, "location.href===" + Json.Serialize(yt) + " && document.body?.id==='cache-fixture'", "YouTube cache fixture");
                await c.ExecuteScriptAsync("localStorage.setItem('jelly-cache-probe','keep');document.cookie='jelly-cache-probe=keep;path=/;SameSite=Lax';registerProbe(false)");
                await WaitScript(browser, "document.body.dataset.worker==='NotSupportedError'", "document-start offline-worker guard");
                await c.ExecuteScriptAsync("registerProbe(true)");
                await WaitScript(browser, "document.body.dataset.worker==='TypeError'", "native offline-worker request guard");
                store.Set("browser.lowDisk", false); await (Task<object>)change.Invoke(form, null);
                c.Navigate(yt + "?normal"); await WaitScript(browser, "location.href===" + Json.Serialize(yt + "?normal") + " && document.body?.id==='cache-fixture'", "normal cache mode fixture");
                await c.ExecuteScriptAsync("registerProbe(false)");
                await WaitScript(browser, "document.body.dataset.worker==='registered'", "normal mode restores native worker registration");
                store.Set("browser.lowDisk", true); await (Task<object>)change.Invoke(form, null);
                c.Navigate(other); await WaitScript(browser, "location.href===" + Json.Serialize(other) + " && document.body?.id==='cache-fixture'", "unrelated site cache fixture");
                await c.ExecuteScriptAsync("registerProbe(false)");
                await WaitScript(browser, "!!document.body.dataset.worker", "unrelated worker registration settled");
                if (await c.ExecuteScriptAsync("document.body.dataset.worker==='registered'") != "true") throw new Exception("unrelated worker: " + await c.ExecuteScriptAsync("JSON.stringify({state:document.body.dataset.worker,error:document.body.dataset.workerError,url:location.href})"));
                c.Navigate(yt + "?preserve"); await WaitScript(browser, "location.href===" + Json.Serialize(yt + "?preserve") + " && document.body?.id==='cache-fixture'", "reduced cache mode re-enabled");
                await WaitScript(browser, "localStorage.getItem('jelly-cache-probe')==='keep' && document.cookie.includes('jelly-cache-probe=keep')", "cookie and local-storage preservation across cache mode changes");
                Console.WriteLine("Browser storage passed: YouTube offline-worker guards, ordinary-site compatibility, normal-mode opt-out, and cookie/local-storage preservation.");
            }
            finally
            {
                store.Set("browser.lowDisk", true);
                c.WebResourceRequested -= handler;
                foreach (string pattern in new[] { "https://www.youtube.com/*", "https://cache.example.test/*" })
                    c.RemoveWebResourceRequestedFilter(pattern, CoreWebView2WebResourceContext.All, CoreWebView2WebResourceRequestSourceKinds.All);
            }
            await (Task<object>)change.Invoke(form, null);
        }
    }
}
