using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace JellyPanel
{
    /// <summary>JS ⇄ native message dispatch. Requests: {id, cmd, args}; replies: {id, ok, result|error}.</summary>
    sealed partial class MainForm
    {
        static readonly Task<object> Done = Task.FromResult<object>(true);
        List<object> appsCache;
        DateTime appsAt;

        async void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (!e.Source.StartsWith(AppOrigin, StringComparison.OrdinalIgnoreCase)) return;
            Dictionary<string, object> msg;
            try { msg = Json.Obj(Json.Parse(e.WebMessageAsJson)); }
            catch { return; }
            if (msg == null) return;
            var id = Json.Get(msg, "id");
            var cmd = Json.Str(msg, "cmd", "");
            var args = Json.Obj(Json.Get(msg, "args")) ?? new Dictionary<string, object>();
            if (cmd == "photos.drop")
            {
                // Files dragged onto the page arrive as CoreWebView2File objects that carry real paths.
                var paths = new List<object>();
                try
                {
                    if (e.AdditionalObjects != null)
                        foreach (var o in e.AdditionalObjects)
                        {
                            var f = o as CoreWebView2File;
                            if (f != null && !string.IsNullOrEmpty(f.Path)) paths.Add(f.Path);
                        }
                }
                catch (Exception ex) { Log.Error("drop", ex); }
                args["paths"] = paths;
                cmd = "photos.add";
            }
            object result = null;
            string error = null;
            try { result = await Dispatch(cmd, args); }
            catch (Exception ex)
            {
                var inner = ex is AggregateException ? ((AggregateException)ex).InnerException : ex;
                error = inner.Message;
                Log.Error("cmd " + cmd, inner);
            }
            if (id != null)
                PostRaw(Json.Serialize(new Dictionary<string, object> { { "id", id }, { "ok", error == null }, { "result", result }, { "error", error } }));
        }

        Task<object> Dispatch(string cmd, Dictionary<string, object> a)
        {
            switch (cmd)
            {
                // ---------------------------------------------------------- app
                case "app.init":
                    return Task.FromResult<object>(new Dictionary<string, object>
                    {
                        { "settings", store.All() }, { "win", WinState() }, { "albumRoot", album.Root },
                        { "autostarted", Program.AutoStarted }, { "version", typeof(Program).Assembly.GetName().Version.ToString(2) }
                    });
                case "app.quit": BeginInvoke(new Action(Close)); return Done;
                case "app.log": Log.Info("js: " + Json.Str(a, "msg", "")); return Done;

                case "store.set":
                    store.Set(Json.Str(a, "key"), Json.Get(a, "value"));
                    if (Json.Str(a, "key") == "net.pingHost") sys.PingHost = Json.Str(a, "value", "1.1.1.1");
                    return Done;

                case "sub.set":
                    if (a.ContainsKey("procs")) sys.WantProcs = Json.Bool(a, "procs");
                    if (a.ContainsKey("ping")) sys.WantPing = Json.Bool(a, "ping");
                    if (a.ContainsKey("meters")) audio.WantMeters = Json.Bool(a, "meters");
                    if (a.ContainsKey("spectrum")) audio.WantSpectrum = Json.Bool(a, "spectrum");
                    if (a.ContainsKey("mic")) audio.WantMicTest = Json.Bool(a, "mic");
                    return Done;

                // ---------------------------------------------------------- window
                case "win.state": return Task.FromResult<object>(WinState());
                case "win.mode":
                    {
                        var m = Json.Str(a, "mode", "toggle");
                        if (m == "toggle") m = mode == "fullscreen" ? "window" : "fullscreen";
                        ApplyMode(m, true);
                        return Task.FromResult<object>(WinState());
                    }
                case "win.min": WindowState = FormWindowState.Minimized; return Done;
                case "win.max":
                    winMax = !winMax;
                    store.Set("win.max", winMax);
                    ApplyMode("window", true);
                    return Task.FromResult<object>(WinState());
                case "win.screen": MoveToScreen(Json.Str(a, "name")); return Task.FromResult<object>(WinState());
                case "win.topmost":
                    store.Set("win.topmost", Json.Bool(a, "on"));
                    TopMost = Json.Bool(a, "on");
                    return Task.FromResult<object>(WinState());
                case "win.noactivate":
                    noActivate = Json.Bool(a, "on");
                    store.Set("win.noactivate", noActivate);
                    SetExStyle(noActivate);
                    return Task.FromResult<object>(WinState());
                case "win.autostart":
                    SystemControl.SetAutostart(Json.Bool(a, "on"));
                    return Task.FromResult<object>(WinState());
                case "win.input": SetInputMode(Json.Bool(a, "on")); return Done;
                case "win.resize":
                    {
                        int ht;
                        switch (Json.Str(a, "edge", ""))
                        {
                            case "l": ht = 10; break; case "r": ht = 11; break; case "t": ht = 12; break; case "b": ht = 15; break;
                            case "tl": ht = 13; break; case "tr": ht = 14; break; case "bl": ht = 16; break; case "br": ht = 17; break;
                            default: ht = 2; break;
                        }
                        Native.ReleaseCapture();
                        Native.SendMessage(Handle, Native.WM_NCLBUTTONDOWN, new IntPtr(ht), IntPtr.Zero);
                        SaveBounds();
                        return Done;
                    }
                case "win.bg":
                    {
                        var c = ParseColor(Json.Str(a, "color"), BackColor);
                        BackColor = c;
                        try { web.DefaultBackgroundColor = c; } catch { }
                        store.Set("win.bg", Json.Str(a, "color"));
                        return Done;
                    }

                // ---------------------------------------------------------- youtube
                case "yt.show":
                    return ShowYt(a);
                case "yt.hide":
                    ytWanted = false;
                    LayoutYt();
                    return Done;
                case "yt.nav":
                    {
                        if (yt == null || yt.CoreWebView2 == null) return Done;
                        var c = yt.CoreWebView2;
                        switch (Json.Str(a, "action", ""))
                        {
                            case "back": if (c.CanGoBack) c.GoBack(); break;
                            case "forward": if (c.CanGoForward) c.GoForward(); break;
                            case "reload": c.Reload(); break;
                            case "home": c.Navigate(YtHome); break;
                            case "url":
                                var url = Json.Str(a, "url", "");
                                if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) c.Navigate(url);
                                break;
                        }
                        return Done;
                    }

                // ---------------------------------------------------------- audio
                case "audio.state": return audio.Run(() => audio.FullState());
                case "audio.default": { var id = Json.Str(a, "id"); return audio.Run(() => { audio.SetDefault(id); return audio.FullState(); }); }
                case "audio.volume":
                    {
                        var id = Json.Str(a, "id"); var cap = Json.Bool(a, "capture"); var v = Json.Num(a, "value");
                        return audio.Run(() => { audio.SetVolume(id, cap, v); return true; });
                    }
                case "audio.mute":
                    {
                        var id = Json.Str(a, "id"); var cap = Json.Bool(a, "capture"); var m = Json.Bool(a, "mute");
                        return audio.Run(() => { audio.SetMute(id, cap, m); return true; });
                    }
                case "audio.sessions": return audio.Run(() => audio.ListSessions());
                case "audio.session":
                    {
                        var key = Json.Str(a, "key");
                        double? vol = a.ContainsKey("volume") ? (double?)Json.Num(a, "volume") : null;
                        bool? mute = a.ContainsKey("mute") ? (bool?)Json.Bool(a, "mute") : null;
                        return audio.Run(() => { audio.SetSession(key, vol, mute); return true; });
                    }

                // ---------------------------------------------------------- media
                case "media.state":
                    return Task.FromResult<object>(media != null ? media.Current()
                        : new Dictionary<string, object> { { "sessions", new List<object>() }, { "current", null } });
                case "media.cmd":
                    if (media == null) return Task.FromResult<object>(false);
                    {
                        var id = Json.Str(a, "id");
                        if (string.IsNullOrEmpty(id) || MediaService.IsSelf(id)) WakeYt();
                        return media.Command(Json.Str(a, "action", "toggle"), id, Json.Num(a, "value"));
                    }
                case "media.key":
                    WakeYt();
                    SystemControl.SendCombo(new object[] { Json.Str(a, "key", "playpause") });
                    return Done;

                // ---------------------------------------------------------- system
                case "sys.static": return Task.Run(() => (object)sys.GetStatic());
                case "sys.mouse": return Task.FromResult<object>(SystemControl.GetMouse());
                case "sys.mouseSet": SystemControl.SetMouse(a); return Task.FromResult<object>(SystemControl.GetMouse());
                case "sys.monitors": return brightness.List();
                case "sys.brightness": brightness.Set(Json.Str(a, "id"), (int)Json.Num(a, "value", 50)); return Done;
                case "sys.power": SystemControl.Power(Json.Str(a, "action", ""), Handle); return Done;
                case "sys.powerState": return Task.Run(() => (object)SystemControl.PowerState());
                case "sys.plan": SystemControl.SetPlan(Json.Str(a, "id")); return Task.Run(() => (object)SystemControl.PowerState());
                case "sys.overlay": SystemControl.SetOverlay(Json.Str(a, "mode")); return Task.Run(() => (object)SystemControl.PowerState());
                case "sys.keys":
                    {
                        var keys = Json.List(a, "keys");
                        FocusExternalForKeys();
                        SystemControl.SendCombo(keys);
                        return Done;
                    }
                case "sys.text":
                    FocusExternalForKeys();
                    SystemControl.SendText(Json.Str(a, "text", ""));
                    return Done;
                case "sys.launch": SystemControl.Launch(Json.Str(a, "target", "")); return Done;
                case "sys.apps":
                    if (appsCache != null && (DateTime.UtcNow - appsAt).TotalMinutes < 5) return Task.FromResult<object>(appsCache);
                    return shell.Run(() => { appsCache = shell.Apps(); appsAt = DateTime.UtcNow; return (object)appsCache; });
                case "sys.touchkb": Task.Run(() => SystemControl.ToggleTouchKeyboard()); return Done;
                case "sys.shortcut": return Task.FromResult<object>(SystemControl.CreateDesktopShortcut());
                case "sys.pinned": return shell.Run(() => (object)SystemControl.TaskbarPins());

                case "procs.focus": ProcMonitor.Focus((long)Json.Num(a, "hwnd")); return Done;
                case "procs.close": ProcMonitor.Close((long)Json.Num(a, "hwnd")); return Done;
                case "procs.kill": { var pid = (int)Json.Num(a, "pid"); return Task.Run(() => { ProcMonitor.Kill(pid); return (object)true; }); }

                // ---------------------------------------------------------- home notes
                case "notes.list":
                    return Task.Run(() => (object)NotesStore.List());
                case "notes.save":
                    {
                        var notes = Json.List(a, "notes");
                        return Task.Run(() => { NotesStore.Save(notes); return (object)true; });
                    }

                // ---------------------------------------------------------- doodle pad
                case "draw.load":
                    return Task.Run(() => (object)DoodleStore.Load());
                case "draw.autosave":
                    {
                        var data = Json.Str(a, "data");
                        return Task.Run(() => { DoodleStore.Autosave(data); return (object)true; });
                    }
                case "draw.save":
                    return Task.Run(() => (object)DoodleStore.Save(Json.Str(a, "data")));

                // ---------------------------------------------------------- photo album (project folder)
                case "photos.list":
                    {
                        var max = (int)Json.Num(a, "max", 6000);
                        return Task.Run(() => (object)album.List(max));
                    }
                case "photos.remove":
                    {
                        var keys = Json.List(a, "keys").Select(x => Convert.ToString(x)).ToList();
                        return Task.Run(() => (object)album.Remove(keys));
                    }
                case "photos.sources": return Task.Run(() => (object)album.Sources());
                case "photos.removeSource": { var id = Json.Str(a, "id"); return Task.Run(() => (object)album.RemoveSource(id)); }
                case "photos.unhide": return Task.Run(() => (object)album.Unhide());
                case "photos.addFiles":
                    {
                        var files = ShellWorker.PickFiles(Handle, "把照片連結進相簿");
                        if (files == null || files.Count == 0) return Task.FromResult<object>(0);
                        return Task.Run(() => (object)album.AddPaths(files));
                    }
                case "photos.addFolder":
                    {
                        var folder = ShellWorker.PickFolder(Handle, null, "把資料夾連結進相簿");
                        if (folder == null) return Task.FromResult<object>(0);
                        return Task.Run(() => (object)album.AddPaths(new[] { folder }));
                    }
                case "photos.add":
                    {
                        var paths = Json.List(a, "paths").Select(x => Convert.ToString(x)).ToList();
                        return Task.Run(() => (object)album.AddPaths(paths));
                    }
                case "photos.open":
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("explorer.exe", "\"" + album.Root + "\"") { UseShellExecute = true });
                    return Done;
            }
            throw new InvalidOperationException("unknown command " + cmd);
        }

        async Task<object> ShowYt(Dictionary<string, object> a)
        {
            double dpr = Json.Num(a, "dpr", 1);
            ytRadius = (int)Math.Round(Json.Num(a, "radius", 0) * dpr);
            ytRect = new Rectangle(
                (int)Math.Round(Json.Num(a, "x") * dpr), (int)Math.Round(Json.Num(a, "y") * dpr),
                (int)Math.Round(Json.Num(a, "w") * dpr), (int)Math.Round(Json.Num(a, "h") * dpr));
            ytWanted = true;
            await EnsureYt();
            LayoutYt();
            PostYtState();
            return true;
        }
    }
}
