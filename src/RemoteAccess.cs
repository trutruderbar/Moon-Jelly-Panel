using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace JellyPanel
{
    sealed class RemoteAccess
    {
        sealed class Attempt { public DateTime Since; public int Count; }
        readonly object gate = new object();
        readonly Dictionary<string, Attempt> attempts = new Dictionary<string, Attempt>();
        public string Token { get; private set; }
        public DateTime Expires { get; private set; }

        public void Issue(DateTime now)
        {
            lock (gate)
            {
                var bytes = new byte[32];
                using (var rng = RandomNumberGenerator.Create()) rng.GetBytes(bytes);
                Token = Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
                Expires = now.AddHours(12);
                attempts.Clear();
            }
        }
        public void Revoke() { lock (gate) { Token = null; attempts.Clear(); } }
        public int Authorize(string token, string client, DateTime now)
        {
            lock (gate)
            {
                Attempt a;
                if (attempts.TryGetValue(client, out a) && (now - a.Since).TotalSeconds >= 60) { attempts.Remove(client); a = null; }
                if (a != null && a.Count >= 10) return 429;
                if (Token != null && now < Expires && Equal(Token, token)) { attempts.Remove(client); return 200; }
                if (a == null)
                {
                    if (attempts.Count >= 256) attempts.Remove(attempts.OrderBy(p => p.Value.Since).First().Key);
                    attempts[client] = a = new Attempt { Since = now };
                }
                a.Count++;
                return 403;
            }
        }
        static bool Equal(string a, string b)
        {
            if (b == null) return false;
            int diff = a.Length ^ b.Length;
            for (int i = 0; i < a.Length; i++) diff |= a[i] ^ (i < b.Length ? b[i] : 0);
            return diff == 0;
        }
    }

    sealed class RemoteRequest
    {
        public string Method, Path;
        public readonly Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        public readonly Dictionary<string, string> Args = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static RemoteRequest Read(Stream stream)
        {
            var bytes = new List<byte>();
            while (true)
            {
                int value = stream.ReadByte();
                if (value < 0 || bytes.Count >= 8192) throw new InvalidDataException("invalid HTTP header");
                bytes.Add((byte)value);
                int n = bytes.Count;
                if (n >= 4 && bytes[n - 4] == 13 && bytes[n - 3] == 10 && bytes[n - 2] == 13 && bytes[n - 1] == 10) break;
            }
            var lines = Encoding.ASCII.GetString(bytes.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.None);
            var first = lines[0].Split(' ');
            if (first.Length != 3 || first[2] != "HTTP/1.1" || !first[1].StartsWith("/")) throw new InvalidDataException("invalid request line");
            var request = new RemoteRequest { Method = first[0], Path = first[1] };
            foreach (var line in lines.Skip(1).Where(l => l.Length > 0))
            {
                int colon = line.IndexOf(':');
                if (colon <= 0 || char.IsWhiteSpace(line[0])) throw new InvalidDataException("invalid HTTP header");
                var key = line.Substring(0, colon);
                if (request.Headers.ContainsKey(key)) throw new InvalidDataException("duplicate HTTP header");
                request.Headers[key] = line.Substring(colon + 1).Trim();
            }
            if (request.Headers.ContainsKey("Transfer-Encoding")) throw new InvalidDataException("chunked requests are not supported");
            string length;
            int count = 0;
            if (request.Headers.TryGetValue("Content-Length", out length) && (!int.TryParse(length, out count) || count < 0 || count > 1024)) throw new InvalidDataException("invalid HTTP body length");
            if (request.Method == "POST" && !request.Headers.ContainsKey("Content-Length")) throw new InvalidDataException("missing HTTP body length");
            var body = new byte[count];
            for (int read = 0; read < count;)
            {
                int n = stream.Read(body, read, count - read);
                if (n == 0) throw new InvalidDataException("incomplete HTTP body");
                read += n;
            }
            foreach (var part in Encoding.UTF8.GetString(body).Split('&'))
            {
                int eq = part.IndexOf('=');
                if (eq < 0) continue;
                request.Args[Uri.UnescapeDataString(part.Substring(0, eq))] = Uri.UnescapeDataString(part.Substring(eq + 1).Replace('+', ' '));
            }
            return request;
        }
    }
}
