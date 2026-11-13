using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        static Task<object> AmbientEval(MainForm form, CoreWebView2 core, string expression)
        {
            return (Task<object>)typeof(MainForm).GetMethod("ExtensionEval", Instance).Invoke(form, new object[] { core, expression });
        }
        static Task AmbientPage(MainForm form, CoreWebView2 core)
        {
            return (Task)typeof(MainForm).GetMethod("ExtensionPage", Instance).Invoke(form, new object[] { core, "chrome-extension://" + AmbientSettings.ExtensionId + "/options.html" });
        }
        static async Task AmbientBeforeRelease(MainForm form, WebView2 browser)
        {
            string file = Path.Combine(Log.DataDir, "Extensions", AmbientSettings.ExtensionId, "brave-settings.json");
            if (!File.Exists(file)) return;
            string original = File.ReadAllText(file);
            await AmbientPage(form, browser.CoreWebView2);
            await AmbientEval(form, browser.CoreWebView2, "chrome.storage.local.set({'setting-brightness':73})");
            try
            {
                var invalid = Json.Obj(Json.Parse(original)); invalid["notARealAmbientSetting"] = 1;
                File.WriteAllText(file, Json.Serialize(invalid));
                await (Task)typeof(MainForm).GetMethod("LoadAmbientExtension", Instance).Invoke(form, new object[] { browser.CoreWebView2 });
                var state = Json.Obj(typeof(MainForm).GetField("ambientState", Instance).GetValue(form));
                if (Json.Str(state, "state") != "error") throw new Exception("unsupported Ambient settings did not report import warnings");
                var actual = Json.Obj(await AmbientEval(form, browser.CoreWebView2, "chrome.storage.local.get('setting-brightness')"));
                if (Json.Num(actual, "setting-brightness") != 73) throw new Exception("failed Ambient import did not restore the previous preference");
            }
            finally { File.WriteAllText(file, original); }
            await (Task)typeof(MainForm).GetMethod("LoadAmbientExtension", Instance).Invoke(form, new object[] { browser.CoreWebView2 });
            var restored = Json.Obj(await AmbientEval(form, browser.CoreWebView2, "chrome.storage.local.get('setting-brightness')"));
            if (Json.Num(restored, "setting-brightness") != 73) throw new Exception("unchanged Brave export overwrote a later local adjustment");
        }
        static async Task AmbientAfterRelease(MainForm form, WebView2 browser)
        {
            if (!Directory.Exists(Path.Combine(Log.DataDir, "Extensions", AmbientSettings.ExtensionId))) return;
            await AmbientPage(form, browser.CoreWebView2);
            var stored = Json.Obj(await AmbientEval(form, browser.CoreWebView2, "chrome.storage.local.get('setting-brightness')"));
            if (Json.Num(stored, "setting-brightness") != 73) throw new Exception("rebuilding the embedded browser reset an Ambient preference");
            Console.WriteLine("Ambient persistence passed: warned imports roll back and later local adjustments survive browser recreation.");
            browser.CoreWebView2.Navigate("https://127.0.0.1:1/");
        }
    }
}
