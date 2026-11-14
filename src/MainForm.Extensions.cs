using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;

namespace JellyPanel
{
    sealed partial class MainForm
    {
        Dictionary<string, object> ambientState = new Dictionary<string, object> { { "state", "absent" } };

        async Task<object> ExtensionEval(CoreWebView2 core, string expression)
        {
            var task = core.CallDevToolsProtocolMethodAsync("Runtime.evaluate", Json.Serialize(new Dictionary<string, object>
            { { "expression", expression }, { "awaitPromise", true }, { "returnByValue", true } }));
            if (await Task.WhenAny(task, Task.Delay(10000)) != task) { Observe(task); throw new TimeoutException("Ambient 設定操作逾時"); }
            var json = await task;
            var response = Json.Obj(Json.Parse(json));
            if (Json.Get(response, "exceptionDetails") != null) throw new InvalidOperationException("Ambient 設定頁執行失敗");
            return Json.Get(Json.Obj(Json.Get(response, "result")), "value");
        }

        async Task ExtensionPage(CoreWebView2 core, string address)
        {
            var ready = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
            ulong navigationId = 0;
            EventHandler<CoreWebView2NavigationStartingEventArgs> starting = (s, e) => { if (e.Uri == address) navigationId = e.NavigationId; };
            EventHandler<CoreWebView2NavigationCompletedEventArgs> handler = (s, e) =>
            {
                if (navigationId == 0 || e.NavigationId != navigationId) return;
                if (e.IsSuccess) ready.TrySetResult(true);
                else ready.TrySetException(new InvalidOperationException("Ambient 設定頁無法載入：" + e.WebErrorStatus));
            };
            core.NavigationStarting += starting;
            core.NavigationCompleted += handler;
            try
            {
                core.Navigate(address);
                if (await Task.WhenAny(ready.Task, Task.Delay(15000)) != ready.Task) throw new TimeoutException("Ambient 設定頁載入逾時");
                await ready.Task;
                for (int i = 0; i < 100; i++)
                {
                    if (await core.ExecuteScriptAsync("typeof chrome.storage?.local?.get==='function' && !!document.querySelector('input[name=import-settings-file]')") == "true") return;
                    await Task.Delay(50);
                }
                throw new InvalidOperationException("Ambient 設定頁尚未就緒");
            }
            finally { core.NavigationStarting -= starting; core.NavigationCompleted -= handler; }
        }

        async Task LoadAmbientExtension(CoreWebView2 core)
        {
            string root = Path.Combine(Log.DataDir, "Extensions", AmbientSettings.ExtensionId);
            try
            {
                AmbientSettings.SeedBundled(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "extensions", AmbientSettings.ExtensionId), root);
                string package = AmbientSettings.FindPackage(root);
                if (package == null) { ambientState = new Dictionary<string, object> { { "state", "absent" } }; return; }
                AmbientSettings.VerifyPackage(package);
                CoreWebView2BrowserExtension ambient = null;
                foreach (var extension in await core.Profile.GetBrowserExtensionsAsync())
                    if (extension.Id == AmbientSettings.ExtensionId) ambient = extension;
                string optionsPage = "chrome-extension://" + AmbientSettings.ExtensionId + "/options.html";
                bool pageReady = false;
                if (ambient != null)
                {
                    if (!ambient.IsEnabled) await ambient.EnableAsync(true);
                    await ExtensionPage(core, optionsPage);
                    pageReady = true;
                    var installedVersion = await ExtensionEval(core, "chrome.runtime.getManifest().version") as string;
                    if (installedVersion != Path.GetFileName(package)) { ambient = null; pageReady = false; }
                }
                if (ambient == null) ambient = await core.Profile.AddBrowserExtensionAsync(package);
                if (ambient.Id != AmbientSettings.ExtensionId) throw new InvalidDataException("Ambient 擴充功能識別碼不符");
                if (!ambient.IsEnabled) await ambient.EnableAsync(true);
                string settingsFile = Path.Combine(root, "brave-settings.json");
                int imported = 0;
                if (File.Exists(settingsFile))
                {
                    var settings = AmbientSettings.Read(settingsFile);
                    if (!pageReady) await ExtensionPage(core, optionsPage);
                    var marker = await ExtensionEval(core, "(async()=> (await chrome.storage.local.get(" + Json.Serialize(AmbientSettings.ImportMarker) + "))[" + Json.Serialize(AmbientSettings.ImportMarker) + "])()");
                    if (!string.Equals(marker as string, settings.Hash, StringComparison.Ordinal))
                    {
                        var keys = Json.Serialize(new List<string>(settings.Expected.Keys));
                        var previous = await ExtensionEval(core, "chrome.storage.local.get(" + keys + ")");
                        Exception importError = null;
                        try
                        {
                            // Run the extension's own importer and validation, including blur -> blur2.
                            var document = Json.Obj(Json.Parse(await core.CallDevToolsProtocolMethodAsync("DOM.getDocument", "{}")));
                            var node = Json.Obj(Json.Parse(await core.CallDevToolsProtocolMethodAsync("DOM.querySelector", Json.Serialize(new Dictionary<string, object>
                            { { "nodeId", Json.Num(Json.Obj(Json.Get(document, "root")), "nodeId") }, { "selector", "input[name=import-settings-file]" } }))));
                            await core.CallDevToolsProtocolMethodAsync("DOM.setFileInputFiles", Json.Serialize(new Dictionary<string, object>
                            { { "nodeId", Json.Num(node, "nodeId") }, { "files", new[] { settings.FilePath } } }));
                            string status = null;
                            for (int i = 0; i < 150; i++)
                            {
                                status = await ExtensionEval(core, "document.getElementById('importExportStatus')?.textContent || ''") as string;
                                if (status != null && (status.StartsWith("Imported ") || status.StartsWith("Failed to import"))) break;
                                await Task.Delay(100);
                            }
                            if (status == null || !status.StartsWith("Imported ") || status.Contains("warnings:")) throw new InvalidDataException("Ambient 匯入未完成：" + status);
                            var actual = Json.Obj(await ExtensionEval(core, "chrome.storage.local.get(" + Json.Serialize(new List<string>(settings.Expected.Keys)) + ")"));
                            settings.Verify(actual);
                            await ExtensionEval(core, "chrome.storage.local.set(" + Json.Serialize(new Dictionary<string, object> { { AmbientSettings.ImportMarker, settings.Hash } }) + ")");
                            Log.Info("ambient: imported and verified " + settings.Expected.Count + " settings from Brave export");
                        }
                        catch (Exception error) { importError = error; }
                        if (importError != null)
                        {
                            try
                            {
                                await ExtensionEval(core, "(async()=>{await chrome.storage.local.remove(" + keys + ");await chrome.storage.local.set(" + Json.Serialize(previous) + ")})()");
                            }
                            catch (Exception rollback) { Log.Error("ambient-import-rollback", rollback); }
                            throw new InvalidDataException("Ambient 設定匯入未完成：" + importError.Message, importError);
                        }
                    }
                    imported = settings.Expected.Count;
                }
                ambientState = new Dictionary<string, object> { { "state", "ready" }, { "name", ambient.Name }, { "version", Path.GetFileName(package) }, { "settings", imported } };
                Log.Info("ambient: enabled " + ambient.Id + " version=" + Path.GetFileName(package));
            }
            catch (Exception ex)
            {
                ambientState = new Dictionary<string, object> { { "state", "error" }, { "error", ex.Message } };
                Log.Error("ambient-extension", ex);
            }
        }
    }
}
