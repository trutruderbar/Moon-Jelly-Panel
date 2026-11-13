using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;

namespace JellyPanel
{
    // Read the pinned PresentMon v1 schema by column name, not column order.
    sealed class PresentFrameReader
    {
        sealed class Frame { public double Time, Ms; }
        readonly int pid;
        readonly object gate = new object();
        readonly Dictionary<string, Queue<Frame>> chains = new Dictionary<string, Queue<Frame>>();
        int processCol = -1, chainCol = -1, timeCol = -1, deltaCol = -1;
        double latest = -1;
        DateTime received;
        public string Error { get; private set; }
        public PresentFrameReader(int pid) { this.pid = pid; }

        static int Column(string[] fields, string name)
        {
            return Array.FindIndex(fields, field => string.Equals(field.Trim().TrimStart('\uFEFF'), name, StringComparison.OrdinalIgnoreCase));
        }

        internal static string[] Csv(string line)
        {
            var values = new List<string>(); var value = new StringBuilder(); bool quoted = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (c == '"') { if (quoted && i + 1 < line.Length && line[i + 1] == '"') { value.Append('"'); i++; } else quoted = !quoted; }
                else if (c == ',' && !quoted) { values.Add(value.ToString()); value.Clear(); }
                else value.Append(c);
            }
            if (quoted) return new string[0];
            values.Add(value.ToString()); return values.ToArray();
        }

        public void Add(string line, DateTime now)
        {
            if (line.Length > 16384) return;
            var fields = Csv(line);
            lock (gate)
            {
                if (Column(fields, "ProcessID") >= 0)
                {
                    processCol = Column(fields, "ProcessID"); chainCol = Column(fields, "SwapChainAddress");
                    timeCol = Column(fields, "TimeInSeconds"); deltaCol = Column(fields, "msBetweenPresents");
                    Error = chainCol < 0 || timeCol < 0 || deltaCol < 0 ? "PresentMon 資料格式不支援，未計算 FPS。" : null;
                    chains.Clear(); latest = -1; return;
                }
                int max = Math.Max(Math.Max(processCol, chainCol), Math.Max(timeCol, deltaCol)), rowPid;
                double time, delta;
                if (processCol < 0 || chainCol < 0 || timeCol < 0 || deltaCol < 0 || fields.Length <= max ||
                    !int.TryParse(fields[processCol], out rowPid) || rowPid != pid || string.IsNullOrEmpty(fields[chainCol]) ||
                    !double.TryParse(fields[timeCol], NumberStyles.Float, CultureInfo.InvariantCulture, out time) ||
                    !double.TryParse(fields[deltaCol], NumberStyles.Float, CultureInfo.InvariantCulture, out delta) ||
                    double.IsNaN(time) || double.IsInfinity(time) || time < 0 || double.IsNaN(delta) || double.IsInfinity(delta) || delta <= 0 || delta > 60000) return;
                if (latest >= 0 && time < latest - 2) return;
                latest = Math.Max(latest, time); received = now;
                foreach (var key in chains.Keys.ToArray())
                {
                    var q = chains[key]; while (q.Count > 0 && q.Peek().Time < latest - 1) q.Dequeue();
                    if (q.Count == 0) chains.Remove(key);
                }
                Queue<Frame> frames;
                if (!chains.TryGetValue(fields[chainCol], out frames))
                {
                    if (chains.Count >= 32) return;
                    chains[fields[chainCol]] = frames = new Queue<Frame>();
                }
                frames.Enqueue(new Frame { Time = time, Ms = delta });
                while (frames.Count > 4096) frames.Dequeue();
            }
        }

        public double Read(DateTime now, out double frameMs)
        {
            lock (gate)
            {
                frameMs = 0;
                if ((now - received).TotalSeconds > 3 || chains.Count == 0) return -1;
                // Select the dominant swap chain; adding multiple chains would inflate FPS.
                var frames = chains.Values.OrderByDescending(q => q.Count).First();
                if (frames.Count < 3) return -1;
                frameMs = frames.Average(f => f.Ms);
                return Math.Round(1000 / frameMs, 1);
            }
        }
    }
}
