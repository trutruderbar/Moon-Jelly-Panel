using System;
using System.IO;
using System.Threading;
using System.Windows.Forms;

namespace JellyPanel
{
    static class Program
    {
        public static bool AutoStarted;
        public static bool RestartRequested;

        [STAThread]
        static void Main(string[] args)
        {
            bool created;
            var mutex = new Mutex(true, "JellyPanel.SingleInstance.v1", out created);
            if (!created)
            {
                // Another instance is running: ask it to come forward.
                Native.PostMessage(Native.HWND_BROADCAST, Native.ShowMessage, IntPtr.Zero, IntPtr.Zero);
                return;
            }

            foreach (var a in args)
                if (a == "--autostart") AutoStarted = true;

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.ThreadException += (s, e) => Log.Error("ui-thread", e.Exception);
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Error("domain", e.ExceptionObject as Exception);
            System.Threading.Tasks.TaskScheduler.UnobservedTaskException += (s, e) => { Log.Error("task", e.Exception); e.SetObserved(); };

            try { Application.Run(new MainForm()); }
            catch (Exception ex)
            {
                Log.Error("startup", ex);
                MessageBox.Show("Jelly Panel 無法啟動：\n\n" + ex.Message, "Jelly Panel", MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
            Log.Shutdown();
            mutex.Dispose();
            if (RestartRequested) System.Diagnostics.Process.Start(Application.ExecutablePath);
        }
    }

    static class Log
    {
        static string path, dataDir;
        static readonly BufferedLog buffer = new BufferedLog(Append);
        static readonly System.Threading.Timer timer = new System.Threading.Timer(_ => buffer.Flush(), null, 5000, 5000);

        public static string DataDir
        {
            get
            {
                if (dataDir == null)
                {
                    var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "JellyPanel");
                    Directory.CreateDirectory(d);
                    dataDir = d;
                }
                return dataDir;
            }
        }

        public static void Info(string msg) { Write("INFO ", msg); }

        public static void Error(string where, Exception ex)
        {
            Write("ERROR", where + ": " + (ex == null ? "(null)" : ex.ToString()), true);
        }

        static void Write(string level, string msg, bool immediate = false)
        {
            buffer.Write(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff") + " " + level + " " + msg + Environment.NewLine, immediate);
        }
        static void Append(string text)
        {
            if (path == null) path = Path.Combine(DataDir, "log.txt");
            var fi = new FileInfo(path);
            if (fi.Exists && fi.Length > 2 * 1024 * 1024) File.Delete(path);
            File.AppendAllText(path, text);
        }
        public static void Shutdown() { timer.Dispose(); buffer.Flush(); }
    }
}
