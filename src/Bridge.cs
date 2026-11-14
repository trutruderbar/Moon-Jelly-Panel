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
            if ((restoreBusy || restoredData) && cmd != "app.log") throw new InvalidOperationException("正在還原資料，請稍候");
            switch (cmd)
            {
                // ---------------------------------------------------------- app
                case "app.init":
                    panelReady = true;
                    return Task.FromResult<object>(new Dictionary<string, object>
                    {
                        { "settings", store.All() }, { "win", WinState() }, { "albumRoot", album.Root },
                        { "autostarted", Program.AutoStarted }, { "version", typeof(Program).Assembly.GetName().Version.ToString(3) }
                    });
                case "app.quit": BeginInvoke(new Action(Close)); return Done;
                case "backup.export": return ExportBackup();
                case "backup.preview": return PreviewBackup();
                case "backup.apply": return ApplyBackup(a);
                case "backup.cancel":
                    if (Json.Str(a, "token") == backupToken) { pendingBackup = null; backupToken = null; }
                    return Done;
                case "backup.openRecovery":
                    var history = Path.Combine(DataFiles.ConfigDir, "restore-history");
                    Directory.CreateDirectory(history);
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(history) { UseShellExecute = true });
                    return Done;
                case "diag.state": return DiagnosticsState();
                case "diag.openLogs":
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Log.DataDir) { UseShellExecute = true });
                    return Done;
                case "app.flushDone":
                    if (flushCompletion != null && (int)Json.Num(a, "id") == flushRequest)
                    {
                        if (Json.Bool(a, "ok")) flushCompletion.TrySetResult(true);
                        else flushCompletion.TrySetException(new IOException(Json.Str(a, "error", "儲存尚未完成")));
                    }
                    return Done;
                case "app.log": Log.Info("js: " + Json.Str(a, "msg", "")); return Done;

                case "store.set":
                    store.Set(Json.Str(a, "key"), Json.Get(a, "value"));
                    if (Json.Str(a, "key") == "net.pingHost") sys.PingHost = Json.Str(a, "value", "1.1.1.1");
                    if (Json.Str(a, "key") == "monitor.fps") sys.WantFps = Json.Bool(a, "value");
                    if (Json.Str(a, "key") == "browser.keepAlive") ApplyBrowserPolicy();
                    if (Json.Str(a, "key") == "browser.lowDisk") return ChangeBrowserStoragePolicy();
                    return Done;
                case "store.flush": return saves.Run(() => { store.Flush(); return true; });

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
                case "yt.keyboard":
                    SetBrowserKeyboardMode(Json.Bool(a, "on"));
                    return Done;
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
                            case "ambient":
                                if (Json.Str(ambientState, "state") != "ready") throw new InvalidOperationException("Ambient 擴充功能尚未就緒");
                                c.Navigate("chrome-extension://" + AmbientSettings.ExtensionId + "/options.html");
                                break;
                            case "url":
                                var url = Json.Str(a, "url", "");
                                if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) c.Navigate(BrowserPolicy.DesktopUrl(url));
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
                        return saves.Run(() => { NotesStore.Save(notes); return (object)true; });
                    }

                // ---------------------------------------------------------- doodle pad
                case "draw.load":
                    return Task.Run(() => (object)DoodleStore.Load());
                case "draw.autosave":
                    {
                        var data = Json.Str(a, "data");
                        return saves.Run(() => { DoodleStore.Autosave(data); return (object)true; });
                    }
                case "draw.save":
                    return Task.Run(() => (object)DoodleStore.Save(Json.Str(a, "data")));

                // ---------------------------------------------------------- game mode + sleep timer (A1/A6)
                case "game.get":
                    return Task.FromResult<object>(GameMode.Info());
                case "game.set":
                    return Task.FromResult<object>(GameMode.Set(a));
                case "game.auto":
                    GameMode.AutoEnabled = Json.Bool(a, "on");
                    return Task.FromResult<object>(GameMode.Info());
                case "sleep.set":
                    return Task.FromResult<object>(GameMode.SetSleep((int)Json.Num(a, "min", 0)));

                // ---------------------------------------------------------- steam (A4)
                case "steam.list":
                    return Task.Run(() => (object)Steam.List());
                case "steam.launch":
                    return Task.FromResult<object>(Steam.Launch(Json.Str(a, "appid")));

                // ---------------------------------------------------------- soundboard (A3)
                case "sounds.list":
                    return Task.Run(() => (object)Sounds.List());
                case "sounds.play":
                    Sounds.Play(Json.Str(a, "file"));
                    return Done;
                case "sounds.open":
                    Sounds.OpenFolder();
                    return Done;

                // ---------------------------------------------------------- clipboard (B1) + OCR (B3) + capture (B2)
                case "clip.list":
                    return Task.FromResult<object>(Clip.List());
                case "clip.add":
                    {
                        var t = Json.Str(a, "text");
                        if (!string.IsNullOrEmpty(t)) Clip.AddText(t);
                        return Done;
                    }
                case "clip.paste":
                    {
                        bool ok = Clip.Put(Json.Str(a, "id"));
                        if (ok) { FocusExternalForKeys(); SystemControl.SendCombo(new object[] { "ctrl", "V" }); }
                        return Task.FromResult<object>(ok);
                    }
                case "clip.pin":
                    return Task.FromResult<object>(Clip.Pin(Json.Str(a, "id")));
                case "clip.delete":
                    return Task.FromResult<object>(Clip.Delete(Json.Str(a, "id")));
                case "clip.clear":
                    return Task.FromResult<object>(Clip.Clear());
                case "clip.addImage":
                    Clip.AddImage(Json.Str(a, "data"));
                    return Done;
                case "http.send":
                    {
                        var url = Json.Str(a, "url", "");
                        var method = Json.Str(a, "method", "GET");
                        var body = Json.Str(a, "body", "");
                        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                            return Task.FromResult<object>(false);
                        return Task.Run(() =>
                        {
                            try
                            {
                                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                                req.Method = method == "POST" ? "POST" : "GET";
                                req.Timeout = 8000;
                                req.ReadWriteTimeout = 8000;
                                try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; } catch { }
                                if (req.Method == "POST" && body.Length > 0)
                                {
                                    var bytes = System.Text.Encoding.UTF8.GetBytes(body);
                                    req.ContentType = "application/json";
                                    req.ContentLength = bytes.Length;
                                    using (var s = req.GetRequestStream()) s.Write(bytes, 0, bytes.Length);
                                }
                                using (var res = req.GetResponse()) { }
                                return (object)true;
                            }
                            catch (Exception ex) { Log.Error("http.send", ex); return (object)false; }
                        });
                    }
                case "screen.capture":
                    {
                        // 不帶 x/y/w/h = 整個面板螢幕；帶了 = 面板顯示座標（CSS px）的局部區域
                        bool region = a.ContainsKey("x");
                        Rectangle r;
                        if (region)
                        {
                            var origin = PointToScreen(Point.Empty);
                            double k = DeviceDpi / 96.0;
                            r = new Rectangle(
                                origin.X + (int)Math.Round(Json.Num(a, "x") * k),
                                origin.Y + (int)Math.Round(Json.Num(a, "y") * k),
                                (int)Math.Round(Json.Num(a, "w") * k),
                                (int)Math.Round(Json.Num(a, "h") * k));
                        }
                        else r = TargetScreen().Bounds;
                        return Task.Run(() => (object)Convert.ToBase64String(ScreenCap.Shot(r)));
                    }
                case "ocr.pick":
                    BeginInvoke(new Action(ShowRegionPick));
                    return Done;
                case "ocr.text":
                    {
                        var data = Json.Str(a, "data");
                        return Task.Run(async () =>
                        {
                            try { return (object)(await ScreenCap.Ocr(Convert.FromBase64String(data))) ?? ""; }
                            catch (Exception ex) { throw new InvalidOperationException("OCR 失敗：" + ex.Message); }
                        });
                    }

                // ---------------------------------------------------------- usage (A7) / win move (B7) / remote (C5) / weather (C3)
                case "usage.today":
                    return Task.Run(() => (object)sys.UsageToday());
                case "win.move":
                    return Task.FromResult<object>((object)SystemControl.MoveForegroundWindow(Json.Str(a, "to", "primary"), touchScreen));
                case "remote.get":
                    return Task.FromResult<object>(Remote.Get());
                case "remote.set":
                    return Task.FromResult<object>(Remote.Set(a));
                case "net.get":
                    {
                        var url = Json.Str(a, "url", "");
                        if (!url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) && !url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                            return Task.FromResult<object>(null);
                        // .NET Framework 預設不通中 TLS 1.2，現代網站（ipapi.co、open-meteo）都需要它。
                        // Tls12 = 3072：以數值寫死，因為建置用的 csc 參考程式集沒有這個列舉成員。
                        try { System.Net.ServicePointManager.SecurityProtocol |= (System.Net.SecurityProtocolType)3072; } catch { }
                        return Task.Run(() =>
                        {
                            try
                            {
                                var req = (System.Net.HttpWebRequest)System.Net.WebRequest.Create(url);
                                req.Timeout = 8000;
                                req.ReadWriteTimeout = 8000;
                                req.UserAgent = "JellyPanel/1.3";
                                using (var res = req.GetResponse())
                                using (var sr = new StreamReader(res.GetResponseStream(), System.Text.Encoding.UTF8))
                                    return (object)sr.ReadToEnd();
                            }
                            catch (Exception ex) { Log.Error("net.get", ex); return null; }
                        });
                    }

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
                case "photos.linkPath":
                    {
                        // "captures" = Xbox Game Bar 的擷取資料夾（截圖/錄影會出現在相簿）
                        var which = Json.Str(a, "path", "");
                        string p = which == "captures"
                            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyVideos), "Captures")
                            : which;
                        try { if (!string.IsNullOrEmpty(p)) Directory.CreateDirectory(p); } catch { }
                        if (string.IsNullOrEmpty(p) || !Directory.Exists(p)) return Task.FromResult<object>(0);
                        return Task.Run(() => (object)album.AddPaths(new[] { p }));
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
