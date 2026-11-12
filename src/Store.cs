using System;
using System.Collections.Generic;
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

        public Store()
        {
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JellyPanel");
            Directory.CreateDirectory(dir);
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
            saveTimer = new Timer(_ => Save(), null, Timeout.Infinite, Timeout.Infinite);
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
                if (value == null) data.Remove(key);
                else data[key] = value;
            }
            saveTimer.Change(600, Timeout.Infinite);
        }

        public Dictionary<string, object> All()
        {
            lock (gate) return new Dictionary<string, object>(data);
        }

        public void Flush()
        {
            saveTimer.Change(Timeout.Infinite, Timeout.Infinite);
            Save();
        }

        void Save()
        {
            // The save timer runs on a thread-pool thread and Flush() calls this from the UI thread:
            // the whole write stays inside the lock so two saves can never fight over the temp file.
            try
            {
                lock (gate)
                {
                    var json = Json.Serialize(data);
                    var tmp = path + ".tmp";
                    File.WriteAllText(tmp, json, new UTF8Encoding(false));
                    if (File.Exists(path)) File.Replace(tmp, path, null);
                    else File.Move(tmp, path);
                }
            }
            catch (Exception ex) { Log.Error("store-save", ex); }
        }
    }
}
