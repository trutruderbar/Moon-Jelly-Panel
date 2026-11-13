using System;
using System.Globalization;
using System.IO;
using System.Threading;

static class FpsHelper
{
    static string Arg(string[] args, string key) { int i = Array.IndexOf(args, key); return i >= 0 && i + 1 < args.Length ? args[i + 1] : ""; }
    static int Main(string[] args)
    {
        string session = Arg(args, "--session_name");
        if (!session.StartsWith("JellyPanel-") || session.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0) return 2;
        string stop = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, session + ".stop");
        if (Array.IndexOf(args, "--terminate_existing_session") >= 0) { File.WriteAllText(stop, "stop"); return 0; }
        if (Path.GetFileName(Environment.GetCommandLineArgs()[0]).Contains("denied")) { Console.Error.WriteLine("failed to start trace session: access denied"); return 6; }
        int pid = int.Parse(Arg(args, "--process_id"));
        Console.WriteLine("Application,ProcessID,SwapChainAddress,Runtime,SyncInterval,PresentFlags,Dropped,TimeInSeconds,msInPresentAPI,msBetweenPresents");
        for (int i = 0; i < 400 && !File.Exists(stop); i++)
        {
            Console.WriteLine("javaw.exe," + pid + ",0x1,Other,0,0,0," + (i * .01).ToString(CultureInfo.InvariantCulture) + ",0.1,10");
            Thread.Sleep(20); // Intentionally different from the frame timing reported above.
        }
        if (File.Exists(stop)) File.Delete(stop);
        return 0;
    }
}
