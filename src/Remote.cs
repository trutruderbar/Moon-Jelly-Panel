using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;

namespace JellyPanel
{
    static class Remote
    {
        const int Port = 8899;
        static readonly object gate = new object();
        static readonly RemoteAccess access = new RemoteAccess();
        static readonly SemaphoreSlim clients = new SemaphoreSlim(16, 16);
        static TcpListener listener;
        static string address;
        static volatile bool running;
        public static Action<string, string> Handler;

        static bool PrivateAddress(IPAddress ip)
        {
            var b = ip.GetAddressBytes();
            return b.Length == 4 && (b[0] == 10 || b[0] == 192 && b[1] == 168 || b[0] == 172 && b[1] >= 16 && b[1] <= 31);
        }
        static List<object> Interfaces()
        {
            var result = new List<KeyValuePair<bool, object>>();
            foreach (var nic in NetworkInterface.GetAllNetworkInterfaces())
            {
                try
                {
                    if (nic.OperationalStatus != OperationalStatus.Up || nic.NetworkInterfaceType == NetworkInterfaceType.Loopback || nic.NetworkInterfaceType == NetworkInterfaceType.Tunnel) continue;
                    var properties = nic.GetIPProperties();
                    foreach (var ip in properties.UnicastAddresses)
                        if (ip.Address.AddressFamily == AddressFamily.InterNetwork && PrivateAddress(ip.Address))
                            result.Add(new KeyValuePair<bool, object>(properties.GatewayAddresses.Count > 0, new Dictionary<string, object> { { "ip", ip.Address.ToString() }, { "label", nic.Name + " · " + ip.Address } }));
                }
                catch (NetworkInformationException) { }
            }
            return result.OrderByDescending(i => i.Key).Select(i => i.Value).ToList();
        }
        public static Dictionary<string, object> Get()
        {
            lock (gate)
            {
                var interfaces = Interfaces();
                var ip = address ?? (interfaces.Count == 0 ? "" : Json.Str(Json.Obj(interfaces[0]), "ip"));
                return new Dictionary<string, object>
                {
                    { "on", running }, { "port", Port }, { "ip", ip }, { "interfaces", interfaces },
                    { "expiresAt", running ? access.Expires.ToLocalTime().ToString("yyyy-MM-ddTHH:mm:ss") : null },
                    { "expired", running && DateTime.UtcNow >= access.Expires },
                    { "url", running ? "http://" + address + ":" + Port + "/#k=" + access.Token : null }
                };
            }
        }
        public static Dictionary<string, object> Set(Dictionary<string, object> a)
        {
            lock (gate)
            {
                if (!Json.Bool(a, "on")) { Stop(); return Get(); }
                var ip = Json.Str(a, "ip", address);
                var interfaces = Interfaces();
                if (string.IsNullOrEmpty(ip) && interfaces.Count > 0) ip = Json.Str(Json.Obj(interfaces[0]), "ip");
                if (!interfaces.Any(i => Json.Str(Json.Obj(i), "ip") == ip)) throw new InvalidOperationException("沒有可用的區域網路位址，請先連上 Wi-Fi 或有線區網");
                if (running && ip == address && !Json.Bool(a, "rotate")) return Get();
                Stop();
                var owner = new TcpListener(IPAddress.Parse(ip), Port);
                try
                {
                    owner.Start();
                    address = ip;
                    listener = owner;
                    access.Issue(DateTime.UtcNow);
                    running = true;
                    new Thread(() => AcceptLoop(owner)) { IsBackground = true, Name = "remote" }.Start();
                }
                catch { owner.Stop(); running = false; access.Revoke(); throw; }
                return Get();
            }
        }
        public static void Stop()
        {
            lock (gate)
            {
                running = false;
                access.Revoke();
                if (listener != null) listener.Stop();
                listener = null;
            }
        }
        static bool Current(TcpListener owner) { lock (gate) return running && ReferenceEquals(owner, listener); }
        static void AcceptLoop(TcpListener owner)
        {
            while (Current(owner))
            {
                TcpClient client;
                try { client = owner.AcceptTcpClient(); } catch { break; }
                if (!clients.Wait(0)) { client.Close(); continue; }
                ThreadPool.QueueUserWorkItem(_ => { try { Serve(client, owner); } finally { clients.Release(); } });
            }
        }
        static void Serve(TcpClient client, TcpListener owner)
        {
            using (client)
            {
                client.ReceiveTimeout = 4000;
                client.SendTimeout = 4000;
                try
                {
                    using (var stream = client.GetStream())
                    {
                        RemoteRequest request;
                        try { request = RemoteRequest.Read(stream); }
                        catch (InvalidDataException) { Reply(stream, 400, "bad request"); return; }
                        if (!Current(owner)) { Reply(stream, 403, "pairing revoked"); return; }
                        if (request.Method == "GET" && request.Path == "/") { Reply(stream, 200, Page()); return; }
                        if (request.Path != "/api") { Reply(stream, 404, "not found"); return; }
                        if (request.Method != "POST") { Reply(stream, 405, "POST required"); return; }
                        string origin;
                        if (request.Headers.TryGetValue("Origin", out origin) && origin != "http://" + address + ":" + Port) { Reply(stream, 403, "forbidden origin"); return; }
                        string auth;
                        request.Headers.TryGetValue("Authorization", out auth);
                        var token = auth != null && auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth.Substring(7) : null;
                        int status = access.Authorize(token, ((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString(), DateTime.UtcNow);
                        if (status != 200) { Reply(stream, status, "pairing rejected"); return; }
                        string cmd, arg;
                        request.Args.TryGetValue("cmd", out cmd);
                        request.Args.TryGetValue("arg", out arg);
                        if (!Dispatch(cmd, arg ?? "")) { Reply(stream, 400, "{\"ok\":false}"); return; }
                        Reply(stream, 200, "{\"ok\":true}");
                    }
                }
                catch (IOException) { }
                catch (Exception ex) { Log.Error("remote-request", ex); }
            }
        }
        static bool Dispatch(string cmd, string arg)
        {
            switch (cmd)
            {
                case "media":
                    if (arg != "volup" && arg != "voldown" && arg != "volmute" && arg != "playpause" && arg != "prev" && arg != "next") return false;
                    break;
                case "volume":
                    double v;
                    if (!double.TryParse(arg, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out v)
                        || double.IsNaN(v) || double.IsInfinity(v) || v < 0 || v > 1) return false;
                    break;
                case "sleep":
                    int min;
                    if (!int.TryParse(arg, out min) || min < 0 || min > 720) return false;
                    break;
                case "shot": case "lock": break;
                default: return false;
            }
            var f = Handler;
            if (f == null) return false;
            try { f(cmd, arg); return true; }
            catch (Exception ex) { Log.Error("remote-cmd", ex); return false; }
        }

        static string Page()
        {
            return @"<!doctype html><html lang=""zh-Hant""><meta charset=""utf-8"" name=""viewport"" content=""width=device-width,initial-scale=1"">
<title>Jelly Panel 遙控</title><style>
:root{color-scheme:dark}body{margin:0;min-height:100vh;display:flex;flex-direction:column;align-items:center;gap:14px;
font-family:system-ui,'Segoe UI','Microsoft JhengHei';background:linear-gradient(160deg,#1c1030,#3a0f2e);color:#fff;padding:24px;box-sizing:border-box}
h1{font-size:18px;margin:4px 0}h1 b{background:linear-gradient(120deg,#ff6ea2,#ff9d6c);-webkit-background-clip:text;background-clip:text;color:transparent}
.row{display:flex;gap:12px;flex-wrap:wrap;justify-content:center}.btn{width:88px;height:88px;border-radius:26px;border:0;font-size:34px;color:#fff;
background:linear-gradient(160deg,rgba(255,255,255,.16),rgba(255,255,255,.06));box-shadow:0 10px 24px -10px #000a;cursor:pointer}
.btn:active{transform:scale(.9)}.sm{width:64px;height:64px;font-size:22px;border-radius:20px}
#vol{width:min(80vw,420px);height:36px;accent-color:#ff6ea2}.lbl{font-size:13px;opacity:.7}
</style><h1>🍒 <b>Jelly Panel</b> 遙控</h1>
<div class=""row""><button class=""btn"" onclick=""m('prev')"">⏮</button><button class=""btn"" onclick=""m('playpause')"">⏯</button><button class=""btn"" onclick=""m('next')"">⏭</button></div>
<div class=""row""><button class=""btn"" onclick=""m('volmute')"">🔊</button><button class=""btn sm"" onclick=""q('shot')"">📷</button><button class=""btn sm"" onclick=""q('lock')"">🔒</button></div>
<label class=""lbl"">音量<input id=""vol"" type=""range"" min=""0"" max=""1"" step=""0.01"" oninput=""v(this.value)""></label>
<div class=""row""><button class=""btn sm"" onclick=""s(30)"">睡 30 分</button><button class=""btn sm"" onclick=""s(60)"">睡 1 時</button><button class=""btn sm"" onclick=""s(0)"">取消</button></div>
<p class=""lbl"">僅供已配對的裝置使用；連線期限為 12 小時</p>
<p id=""status"" class=""lbl""></p><script>var K=new URLSearchParams(location.hash.slice(1)).get('k')||sessionStorage.getItem('jelly-key')||'';
if(K){sessionStorage.setItem('jelly-key',K);history.replaceState(null,'',location.pathname)}
async function q(c,a){try{var r=await fetch('/api',{method:'POST',headers:{'Authorization':'Bearer '+K,'Content-Type':'application/x-www-form-urlencoded'},body:new URLSearchParams({cmd:c,arg:a==null?'':String(a)})});if(!r.ok)throw Error(r.status===403?'配對已失效，請在電腦上重新複製連結':r.status===429?'嘗試過多，請稍候再試':'操作失敗');document.getElementById('status').textContent='';}catch(e){document.getElementById('status').textContent=e.message}}
var volumePending=null,volumeBusy=false;async function sendVolume(){volumeBusy=true;while(volumePending!==null){var x=volumePending;volumePending=null;await q('volume',x);await new Promise(r=>setTimeout(r,80))}volumeBusy=false}
function m(k){q('media',k)}function v(x){volumePending=x;if(!volumeBusy)sendVolume()}function s(x){q('sleep',x)}</script></html>";
        }

        static void Reply(NetworkStream stream, int status, string body)
        {
            string reason = status == 200 ? "OK" : status == 403 ? "Forbidden" : status == 404 ? "Not Found" : status == 405 ? "Method Not Allowed" : status == 429 ? "Too Many Requests" : "Bad Request";
            var type = body.StartsWith("<") ? "text/html" : body.StartsWith("{") ? "application/json" : "text/plain";
            var header = "HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: " + type + "; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nConnection: close\r\nContent-Length: " + Encoding.UTF8.GetByteCount(body) + "\r\n\r\n";
            var bytes = Encoding.UTF8.GetBytes(header + body);
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
