using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading;

namespace JellyPanel
{
    /// <summary>Flat key/value settings persisted as JSON under %APPDATA%\JellyPanel.</summary>
    sealed class Store
    {
        readonly string path;
        readonly object gate = new object();
        Dictionary<string, object> data = new Dictionary<string, object>();
        readonly Timer saveTimer;
        bool paused, dirty;
        long dirtySince, retryAfter;
        string committedJson;

        public Store()
        {
            var dir = DataFiles.ConfigDir;
            Directory.CreateDirectory(dir);
            BackupRestore.RecoverPending(dir);
            path = Path.Combine(dir, "settings.json");
            try
            {
                if (File.Exists(path))
                {
                    var d = Json.Obj(Json.Parse(File.ReadAllText(path, Encoding.UTF8)));
                    if (d != null) data = d;
                }
            }
            catch (Exception ex) { Log.Error("store-load", ex); }
            committedJson = Json.Serialize(data);
            saveTimer = new Timer(_ => Save(false), null, Timeout.Infinite, Timeout.Infinite);
        }

        public object Get(string key)
        {
            lock (gate)
            {
                object v;
                return data.TryGetValue(key, out v) ? v : null;
            }
        }

        public string GetString(string key, string def)
        {
            var v = Get(key);
            return v == null ? def : Convert.ToString(v);
        }

        public bool GetBool(string key, bool def)
        {
            var v = Get(key);
            if (v is bool) return (bool)v;
            return def;
        }

        public double GetNum(string key, double def)
        {
            var v = Get(key);
            if (v == null) return def;
            try { return Convert.ToDouble(v); } catch { return def; }
        }

        public void Set(string key, object value)
        {
            lock (gate)
            {
                if (paused) return;
                if (value == null) { if (!data.Remove(key)) return; }
                else
                {
                    object previous;
                    if (data.TryGetValue(key, out previous) && Json.Serialize(previous) == Json.Serialize(value)) return;
                    data[key] = value;
                }
                if (!dirty) dirtySince = Stopwatch.GetTimestamp();
                dirty = true;
                ScheduleSave();
            }
        }

        void ScheduleSave()
        {
            long now = Stopwatch.GetTimestamp();
            double elapsed = (now - dirtySince) * 1000.0 / Stopwatch.Frequency;
            // Batch bursts in memory, but checkpoint continuous changes within 15 seconds.
            double delay = Math.Min(3000, Math.Max(0, 15000 - elapsed));
            if (retryAfter > now) delay = Math.Max(delay, (retryAfter - now) * 1000.0 / Stopwatch.Frequency);
            saveTimer.Change((int)delay, Timeout.Infinite);
        }

        public void PauseWrites() { lock (gate) { paused = true; saveTimer.Change(Timeout.Infinite, Timeout.Infinite); } }
        public void ResumeWrites() { lock (gate) { paused = false; if (dirty) ScheduleSave(); } }

        public Dictionary<string, object> All()
        {
            lock (gate) return new Dictionary<string, object>(data);
        }

        public void Flush()
        {
            saveTimer.Change(Timeout.Infinite, Timeout.Infinite);
            Save(true);
        }

        void Save(bool reportFailure)
        {
            // The save timer runs on a thread-pool thread and Flush() calls this from the UI thread:
            // the whole write stays inside the lock so two saves can never fight over the temp file.
            try
            {
                lock (gate)
                {
                    if (paused) { if (reportFailure) throw new InvalidOperationException("正在還原資料"); return; }
                    if (!dirty) return;
                    if (!reportFailure && retryAfter > Stopwatch.GetTimestamp())
                    {
                        saveTimer.Change((int)Math.Max(1, (retryAfter - Stopwatch.GetTimestamp()) * 1000.0 / Stopwatch.Frequency), Timeout.Infinite);
                        return;
                    }
                    var json = Json.Serialize(data);
                    if (json != committedJson) { DataFiles.WriteText(path, json); committedJson = json; }
                    dirty = false;
                    retryAfter = 0;
                }
            }
            catch (Exception ex)
            {
                Log.Error("store-save", ex);
                lock (gate) { if (dirty && !paused) { retryAfter = Stopwatch.GetTimestamp() + Stopwatch.Frequency * 15; saveTimer.Change(15000, Timeout.Infinite); } }
                if (reportFailure) throw;
            }
        }
    }
}
