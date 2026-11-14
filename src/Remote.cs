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
                        if (request.Method == "GET" && (request.Path == "/remote.css" || request.Path == "/remote.js"))
                        {
                            string name = request.Path.Substring(1);
                            Reply(stream, 200, File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui", "remote", name)), name.EndsWith(".css") ? "text/css" : "text/javascript");
                            return;
                        }
                        if (request.Path != "/api") { Reply(stream, 404, "not found"); return; }
                        if (request.Method != "POST") { Reply(stream, 405, "POST required"); return; }
                        string origin;
                        if (request.Headers.TryGetValue("Origin", out origin) && origin != "http://" + address + ":" + ((IPEndPoint)owner.LocalEndpoint).Port) { Reply(stream, 403, "forbidden origin"); return; }
                        string auth;
                        request.Headers.TryGetValue("Authorization", out auth);
                        var token = auth != null && auth.StartsWith("Bearer ", StringComparison.Ordinal) ? auth.Substring(7) : null;
                        int status = access.Authorize(token, ((IPEndPoint)client.Client.RemoteEndPoint).Address.ToString(), DateTime.UtcNow);
                        if (status != 200) { Reply(stream, status, "pairing rejected"); return; }
                        string cmd, arg;
                        request.Args.TryGetValue("cmd", out cmd);
                        request.Args.TryGetValue("arg", out arg);
                        if (cmd == "status")
                        {
                            Reply(stream, 200, Json.Serialize(new Dictionary<string, object> { { "ok", true }, { "expiresAt", access.Expires.ToUniversalTime().ToString("o") } }));
                            return;
                        }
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
                case "nav":
                    if (RemoteCommands.NavigationKeys(arg) == null) return false;
                    break;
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
            return File.ReadAllText(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "ui", "remote", "index.html"));
        }

        static void Reply(NetworkStream stream, int status, string body, string contentType = null)
        {
            string reason = status == 200 ? "OK" : status == 403 ? "Forbidden" : status == 404 ? "Not Found" : status == 405 ? "Method Not Allowed" : status == 429 ? "Too Many Requests" : "Bad Request";
            var type = contentType ?? (body.StartsWith("<") ? "text/html" : body.StartsWith("{") ? "application/json" : "text/plain");
            var header = "HTTP/1.1 " + status + " " + reason + "\r\nContent-Type: " + type + "; charset=utf-8\r\nCache-Control: no-store\r\nReferrer-Policy: no-referrer\r\nX-Content-Type-Options: nosniff\r\nContent-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self' data:; connect-src 'self'; base-uri 'none'; form-action 'self'; frame-ancestors 'none'\r\nConnection: close\r\nContent-Length: " + Encoding.UTF8.GetByteCount(body) + "\r\n\r\n";
            var bytes = Encoding.UTF8.GetBytes(header + body);
            stream.Write(bytes, 0, bytes.Length);
        }
    }
}
