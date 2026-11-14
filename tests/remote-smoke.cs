using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace JellyPanel
{
    static partial class SmokeTests
    {
        static async Task RemoteUiChecks(MainForm form)
        {
            const BindingFlags flags = BindingFlags.Static | BindingFlags.NonPublic;
            var commands = new List<string>();
            var previousHandler = Remote.Handler;
            var owner = new TcpListener(IPAddress.Loopback, 0); owner.Start();
            int port = ((IPEndPoint)owner.LocalEndpoint).Port;
            typeof(Remote).GetField("listener", flags).SetValue(null, owner);
            typeof(Remote).GetField("running", flags).SetValue(null, true);
            typeof(Remote).GetField("address", flags).SetValue(null, "127.0.0.1");
            var access = (RemoteAccess)typeof(Remote).GetField("access", flags).GetValue(null);
            access.Issue(DateTime.UtcNow);
            // No remote command reaches Windows: this helper records commands on loopback only.
            Remote.Handler = (cmd, arg) => { lock (commands) commands.Add(cmd + ":" + arg); };
            var server = new Thread(() => typeof(Remote).GetMethod("AcceptLoop", flags).Invoke(null, new object[] { owner })) { IsBackground = true };
            server.Start();
            var view = new WebView2 { Bounds = new Rectangle(0, 0, Math.Min(900, form.ClientSize.Width), form.ClientSize.Height) };
            form.Controls.Add(view); view.BringToFront();
            try
            {
                var environment = await CoreWebView2Environment.CreateAsync(null, Path.Combine(Log.Root, "remote-ui-profile"));
                await view.EnsureCoreWebView2Async(environment);
                var c = view.CoreWebView2;
                await c.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", "{\"width\":390,\"height\":844,\"deviceScaleFactor\":1,\"mobile\":true}");
                c.Navigate("http://127.0.0.1:" + port + "/#k=" + access.Token);
                await WaitScript(view, "document.body.classList.contains('connected') && !document.getElementById('controls').disabled", "real remote page authenticated connection");
                await CapturePhone(view, "remote-initial.png", 390);
                var target = Json.Obj(Json.Parse(await c.ExecuteScriptAsync("(()=>{const r=document.querySelector('[data-nav=right]').getBoundingClientRect();return {x:r.x+r.width/2,y:r.y+r.height/2}})()")));
                await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent", Json.Serialize(new Dictionary<string, object> { { "type", "touchStart" }, { "touchPoints", new[] { new Dictionary<string, object> { { "x", Json.Num(target, "x") }, { "y", Json.Num(target, "y") } } } } }));
                await c.CallDevToolsProtocolMethodAsync("Input.dispatchTouchEvent", "{\"type\":\"touchEnd\",\"touchPoints\":[]}");
                await c.ExecuteScriptAsync("document.querySelector('[data-nav=ok]').click();document.getElementById('volume').value='.37';document.getElementById('volume').dispatchEvent(new Event('input'))");
                for (int i = 0; i < 50; i++) { lock (commands) { if (commands.Contains("nav:right") && commands.Contains("nav:ok") && commands.Contains("volume:0.37")) break; } await Task.Delay(100); }
                string recorded; bool complete;
                lock (commands) { recorded = string.Join(", ", commands); complete = commands.Contains("nav:right") && commands.Contains("nav:ok") && commands.Contains("volume:0.37"); }
                if (!complete) throw new Exception("real remote controls did not reach the loopback command recorder; got: " + recorded + "; client: " + await c.ExecuteScriptAsync("JSON.stringify({state:document.body.className,message:document.getElementById('message').textContent,width:innerWidth,scroll:scrollY})"));
                foreach (int width in new[] { 320, 390, 430 })
                {
                    await c.CallDevToolsProtocolMethodAsync("Emulation.setDeviceMetricsOverride", "{\"width\":" + width + ",\"height\":844,\"deviceScaleFactor\":1,\"mobile\":true}");
                    await Task.Delay(150);
                    await WaitScript(view, "document.documentElement.scrollWidth<=innerWidth && [...document.querySelectorAll('button,small,h1,h2,output')].every(e=>e.scrollWidth<=e.clientWidth+1)", "phone layout without overflowing text at " + width);
                    await CapturePhone(view, "remote-" + width + ".png", width);
                }
                await c.ExecuteScriptAsync("document.getElementById('lock').click()");
                await WaitScript(view, "document.getElementById('lock-dialog').open", "remote lock confirmation");
                await CapturePhone(view, "remote-lock-confirm.png", 430);
                await c.ExecuteScriptAsync("document.getElementById('lock-dialog').close('cancel')");
                lock (commands) { if (commands.Contains("lock:")) throw new Exception("opening/cancelling the lock dialog executed a command"); }
                access.Issue(DateTime.UtcNow);
                await c.ExecuteScriptAsync("document.getElementById('reconnect').click()");
                await WaitScript(view, "document.body.classList.contains('expired') && document.getElementById('controls').disabled", "rotated pairing revokes the actual phone client");
                c.SetVirtualHostNameToFolderMapping("qr.jellypanel", Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui"), CoreWebView2HostResourceAccessKind.Allow);
                c.NavigateToString("<!doctype html><style>body{margin:0;background:#fff;display:grid;place-items:center;height:100vh}svg{width:300px;height:300px}</style><script type='module'>import {qrSvg} from 'https://qr.jellypanel/js/core/qr.js';document.body.innerHTML=qrSvg('http://192.168.1.23:8899/#k=AbC123_-scan-test-full-fragment-credential');document.body.dataset.qrReady='true'</script>");
                await WaitScript(view, "document.body.dataset.qrReady==='true'", "offline QR generation in actual Chromium");
                using (var image = File.Create(Path.Combine(Log.Root, "pairing-qr.png"))) await c.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, image);
                using (var bitmap = new Bitmap(Path.Combine(Log.Root, "pairing-qr.png")))
                {
                    var rgba = new byte[bitmap.Width * bitmap.Height * 4]; int offset = 0;
                    for (int y = 0; y < bitmap.Height; y++) for (int x = 0; x < bitmap.Width; x++) { var p = bitmap.GetPixel(x, y); rgba[offset++] = p.R; rgba[offset++] = p.G; rgba[offset++] = p.B; rgba[offset++] = 255; }
                    File.WriteAllBytes(Path.Combine(Log.Root, "pairing-qr.rgba"), rgba);
                    File.WriteAllText(Path.Combine(Log.Root, "pairing-qr-size.json"), "{\"width\":" + bitmap.Width + ",\"height\":" + bitmap.Height + "}");
                }
                Console.WriteLine("Remote UI passed: actual authenticated loopback controls, token revocation, lock cancellation, offline QR rendering and 320/390/430px layouts; no Windows input was sent.");
            }
            finally { Remote.Stop(); Remote.Handler = previousHandler; server.Join(1000); form.Controls.Remove(view); view.Dispose(); }
        }

        static async Task CapturePhone(WebView2 view, string name, int width)
        {
            var c = view.CoreWebView2;
            int height = Convert.ToInt32(Json.Parse(await c.ExecuteScriptAsync("document.documentElement.scrollHeight")));
            string result = await c.CallDevToolsProtocolMethodAsync("Page.captureScreenshot", Json.Serialize(new Dictionary<string, object> {
                { "format", "png" }, { "captureBeyondViewport", true }, { "clip", new Dictionary<string, object> { { "x", 0 }, { "y", 0 }, { "width", width }, { "height", height }, { "scale", 1 } } }
            }));
            File.WriteAllBytes(Path.Combine(Log.Root, name), Convert.FromBase64String(Json.Str(Json.Obj(Json.Parse(result)), "data")));
        }
    }
}
