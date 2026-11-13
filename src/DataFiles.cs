using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace JellyPanel
{
    static class DataFiles
    {
        static string configDir;
        public static string ConfigDir
        {
            get
            {
                if (configDir == null) configDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "JellyPanel");
                Directory.CreateDirectory(configDir);
                return configDir;
            }
        }

        public static void WriteText(string path, string text) { WriteBytes(path, new UTF8Encoding(false).GetBytes(text)); }
        public static void WriteBytes(string path, byte[] bytes)
        {
            var tmp = path + ".tmp";
            using (var stream = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                stream.Write(bytes, 0, bytes.Length);
                stream.Flush(true);
            }
            if (File.Exists(path)) File.Replace(tmp, path, null);
            else File.Move(tmp, path);
        }
    }

    /// <summary>Serialize writes in request order, including after a failed write.</summary>
    sealed class SaveQueue
    {
        readonly object gate = new object();
        Task tail = Task.FromResult(true);
        public Task<object> Run(Func<object> write)
        {
            lock (gate)
            {
                var next = tail.ContinueWith(_ => write(), TaskScheduler.Default);
                tail = next;
                return next;
            }
        }
        public Task Drain() { lock (gate) return tail; }
    }
}
