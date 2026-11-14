using System;
using System.Text;

namespace JellyPanel
{
    sealed class BufferedLog
    {
        readonly object gate = new object();
        readonly Action<string> append;
        readonly int limit;
        readonly StringBuilder pending = new StringBuilder();
        public BufferedLog(Action<string> append, int limit = 65536) { this.append = append; this.limit = limit; }
        public void Write(string line, bool immediate = false)
        {
            lock (gate)
            {
                if (line.Length > limit) line = line.Substring(line.Length - limit);
                if (pending.Length + line.Length > limit) Flush();
                int overflow = pending.Length + line.Length - limit;
                if (overflow > 0) pending.Remove(0, overflow);
                pending.Append(line);
                if (immediate || pending.Length >= limit) Flush();
            }
        }
        public bool Flush()
        {
            lock (gate)
            {
                if (pending.Length == 0) return true;
                try { append(pending.ToString()); pending.Clear(); return true; }
                catch { return false; } // Retry later, retaining at most the bounded tail.
            }
        }
        internal int PendingCharacters { get { lock (gate) return pending.Length; } }
    }
}
