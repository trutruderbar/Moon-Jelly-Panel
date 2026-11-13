using System;
using System.Collections.Generic;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JellyPanel
{
    /// <summary>
    /// 手機遙控（C5）：TcpListener 上的極小 HTTP 伺服器（不需要管理員權限）。
    /// 手機瀏覽器開 http://電腦IP:8899/?k=授權碼 → 大按鈕控制播放/音量/截圖/鎖定/睡眠。
    /// 只接受白名單內的動作；MainForm 會把 Handler 掛上來，命令統一回到 UI 執行緒執行。
    /// </summary>
    static class Remote
    {
        const int Port = 8899;
        static TcpListener listener;
        static volatile bool running;
        static string code;
        public static Action<string, string> Handler; // (cmd, arg) — 在 UI 執行緒執行

        public static Dictionary<string, object> Get()
        {
            return new Dictionary<string, object>
            {
                { "on", running }, { "port", Port }, { "code", code ?? "" }, { "ip", LanIp() },
                { "url", running ? "http://" + LanIp() + ":" + Port + "/?k=" + (code ?? "") : null }
            };
        }

        public static Dictionary<string, object> Set(Dictionary<string, object> a)
        {
            bool want = Json.Bool(a, "on");
            lock ("remote")
            {
                if (want && !running)
                {
                    if (string.IsNullOrEmpty(code))
                    {
                        var r = new Random();
                        code = r.Next(1000, 9999).ToString();
                    }
                    try
                    {
                        listener = new TcpListener(System.Net.IPAddress.Any, Port);
                        listener.Start();
                        running = true;
                        var t = new Thread(AcceptLoop) { IsBackground = true, Name = "remote" };
                        t.Start();
                    }
                    catch (Exception ex) { Log.Error("remote", ex); running = false; }
                }
                else if (!want && running)
                {
                    running = false;
                    try { listener.Stop(); } catch { }
                }
            }
            return Get();
        }

        static string LanIp()
        {
            try
            {
                foreach (var ip in System.Net.Dns.GetHostEntry(System.Net.Dns.GetHostName()).AddressList)
                    if (ip.AddressFamily == AddressFamily.InterNetwork && !System.Net.IPAddress.Loopback.Equals(ip))
                        return ip.ToString();
            }
            catch { }
            return "127.0.0.1";
        }

        static void AcceptLoop()
        {
            while (running)
            {
                TcpClient c;
                try { c = listener.AcceptTcpClientAsync().GetAwaiter().GetResult(); }
                catch { break; }
                var cl = c;
                ThreadPool.QueueUserWorkItem(_ => Serve(cl));
            }
        }

        static void Serve(TcpClient client)
        {
            try
            {
                client.ReceiveTimeout = 4000; client.SendTimeout = 4000;
                using (client)
                using (var s = client.GetStream())
                {
                    var buf = new byte[8192];
                    var sb = new StringBuilder();
                    int n;
                    do { n = s.Read(buf, 0, buf.Length); sb.Append(Encoding.UTF8.GetString(buf, 0, n)); }
                    while (n > 0 && !sb.ToString().Contains("\r\n\r\n") && sb.Length < 8192);
                    var req = sb.ToString();
                    var line = req.Length > 0 ? req.Split('\n')[0].Trim() : "";
                    int q = line.IndexOf('?'), sp = line.LastIndexOf(' ');
                    if (!line.StartsWith("GET") || q <= 0 || sp <= q) { Reply(s, 400, "bad request"); return; }
                    var args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                    foreach (var part in line.Substring(q + 1, sp - q - 1).Split('&'))
                    {
                        int eq = part.IndexOf('=');
                        if (eq < 0) continue;
                        args[Uri.UnescapeDataString(part.Substring(0, eq))] = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
                    }
                    if (args.Try("k") != code) { Reply(s, 403, "forbidden"); return; }
                    var cmd = args.Try("cmd");
                    if (string.IsNullOrEmpty(cmd)) { Reply(s, 200, Page()); return; }
                    if (!Dispatch(cmd, args.Try("arg") ?? "")) { Reply(s, 400, "{\"ok\":false}"); return; }
                    Reply(s, 200, "{\"ok\":true}");
                }
            }
            catch { }
        }

        /// <summary>白名單：其餘一律忽略。動作丟回 UI 執行緒。</summary>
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
<p class=""lbl"">這頁只在同一個 Wi-Fi 下有效</p>
<script>var K=location.search;function q(c,a){fetch('/api'+K+'&cmd='+c+(a?'&arg='+encodeURIComponent(a):''))}
function m(k){q('media',k)}function v(x){q('volume',x)}function s(x){q('sleep',x)}</script></html>";
        }

        static void Reply(NetworkStream s, int code, string body)
        {
            var reason = code == 200 ? "OK" : code == 403 ? "Forbidden" : "Bad Request";
            var head = "HTTP/1.1 " + code + " " + reason + "\r\nContent-Type: text/" + (body.StartsWith("<") ? "html" : "plain") + "; charset=utf-8\r\nCache-Control: no-store\r\nConnection: close\r\nContent-Length: " + Encoding.UTF8.GetByteCount(body) + "\r\n\r\n";
            var bytes = Encoding.UTF8.GetBytes(head + body);
            try { s.Write(bytes, 0, bytes.Length); } catch { }
        }

        static string Try(this Dictionary<string, string> d, string k) { string v; return d.TryGetValue(k, out v) ? v : null; }
    }
}

