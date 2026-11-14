using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace JellyPanel
{
    sealed class UsageStore
    {
        readonly object gate = new object();
        readonly string path;
        readonly Dictionary<string, Dictionary<string, double>> days = new Dictionary<string, Dictionary<string, double>>();
        DateTime savedAt = DateTime.UtcNow;
        bool dirty, readOnly;
        static string DayKey(DateTime date) { return date.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture); }

        public UsageStore() : this(Path.Combine(DataFiles.ConfigDir, "usage.json")) { }
        public UsageStore(string file)
        {
            path = file;
            try
            {
                if (!File.Exists(path)) return;
                var data = Json.Obj(Json.Parse(File.ReadAllText(path)));
                if (data == null) throw new InvalidDataException("使用時間紀錄格式錯誤");
                foreach (var day in data)
                {
                    DateTime date;
                    var apps = Json.Obj(day.Value);
                    if (!DateTime.TryParseExact(day.Key, "yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out date) || apps == null) continue;
                    var values = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    foreach (var app in apps)
                    {
                        double secs;
                        if (double.TryParse(Convert.ToString(app.Value, System.Globalization.CultureInfo.InvariantCulture), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out secs)
                            && !double.IsInfinity(secs) && !double.IsNaN(secs) && secs >= 0) values[app.Key] = secs;
                    }
                    days[day.Key] = values;
                }
            }
            catch (Exception ex)
            {
                Log.Error("usage-load", ex);
                try { File.Copy(path, path + ".corrupt-" + DateTime.UtcNow.ToString("yyyyMMddHHmmssfff")); }
                catch { readOnly = true; }
            }
        }

        public void Record(string app, DateTime fromUtc, DateTime toUtc)
        {
            if (string.IsNullOrEmpty(app) || toUtc <= fromUtc || (toUtc - fromUtc).TotalSeconds >= 10) return;
            lock (gate)
            {
                while (fromUtc < toUtc)
                {
                    var date = fromUtc.ToLocalTime().Date;
                    var end = date.AddDays(1).ToUniversalTime();
                    if (end > toUtc) end = toUtc;
                    if (end <= fromUtc) break;
                    var key = DayKey(date);
                    Dictionary<string, double> apps;
                    if (!days.TryGetValue(key, out apps)) days[key] = apps = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                    double secs;
                    apps.TryGetValue(app, out secs);
                    apps[app] = secs + (end - fromUtc).TotalSeconds;
                    fromUtc = end;
                    dirty = true;
                }
                var oldest = DayKey(DateTime.Today.AddDays(-30));
                foreach (var key in days.Keys.Where(k => string.CompareOrdinal(k, oldest) < 0).ToArray()) days.Remove(key);
            }
        }

        public List<object> ForDay(DateTime date)
        {
            lock (gate)
            {
                Dictionary<string, double> apps;
                if (!days.TryGetValue(DayKey(date), out apps)) return new List<object>();
                return apps.OrderByDescending(a => a.Value).Take(8).Select(a => (object)new Dictionary<string, object>
                {
                    { "name", Path.GetFileNameWithoutExtension(a.Key) }, { "mins", (int)Math.Round(a.Value / 60) }, { "seconds", a.Value }
                }).ToList();
            }
        }

        // Usage is expendable telemetry; user-authored notes and drawings keep durable saves.
        public void FlushIfDue() { if ((DateTime.UtcNow - savedAt).TotalMinutes >= 5) Flush(); }
        public void Flush()
        {
            lock (gate)
            {
                if (!dirty) return;
                if (readOnly) throw new IOException("原有使用時間紀錄無法備份，已停止覆寫");
                DataFiles.WriteText(path, Json.Serialize(days));
                dirty = false;
                savedAt = DateTime.UtcNow;
            }
        }
    }
}
