using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JellyPanel
{
    /// <summary>
    /// All Core Audio work runs on one MTA worker thread; the visualizer runs on its own thread
    /// and only reads the loopback ring buffer.
    /// </summary>
    sealed class AudioService
    {
        readonly BlockingCollection<Action> queue = new BlockingCollection<Action>();
        volatile bool running;
        public volatile bool Ready;
        public volatile string LastError;
        public volatile bool WantMeters, WantSpectrum, WantMicTest;
        public Action<string> OnMeters, OnSpectrum;
        public Action<Dictionary<string, object>> OnChanged;

        IMMDeviceEnumerator en;
        string renderId, captureId;
        IAudioEndpointVolume renderVol, captureVol;
        IAudioMeterInformation renderMeter, captureMeter;
        float lastVol = -2, lastMicVol = -2;
        bool lastMute, lastMicMute;
        string lastSig = "";
        int sessionsVersion;
        string sessionsSig = "";
        readonly List<Session> sessions = new List<Session>();
        long sessionsAt = -100000;

        readonly AudioCapture loopback = new AudioCapture(true);
        readonly AudioCapture micCapture = new AudioCapture(false);
        readonly SpectrumAnalyzer analyzer = new SpectrumAnalyzer();

        sealed class Session
        {
            public string Key;
            public int Pid;
            public string Name;
            public string Path;
            public bool System;
            public bool Active;
            public readonly List<IAudioSessionControl2> Controls = new List<IAudioSessionControl2>();
        }

        public void Start()
        {
            running = true;
            var w = new Thread(Loop) { IsBackground = true, Name = "audio" };
            w.SetApartmentState(ApartmentState.MTA);
            w.Start();
            var v = new Thread(VizLoop) { IsBackground = true, Name = "audio-viz" };
            v.Start();
        }

        public void Stop()
        {
            running = false;
            loopback.Stop();
            micCapture.Stop();
            queue.Add(() => { });
        }

        public Task<object> Run(Func<object> f)
        {
            var tcs = new TaskCompletionSource<object>();
            queue.Add(() =>
            {
                try { tcs.SetResult(f()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            return tcs.Task;
        }

        void Loop()
        {
            try { en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo(); }
            catch (Exception ex) { LastError = ex.Message; Log.Error("audio-init", ex); return; }
            Ready = true;

            var sw = Stopwatch.StartNew();
            long lastPoll = -10000, lastMeters = 0, lastSigAt = -10000;
            while (running)
            {
                Action a;
                if (queue.TryTake(out a, 20))
                {
                    try { a(); } catch (Exception ex) { Log.Error("audio-cmd", ex); }
                }
                long now = sw.ElapsedMilliseconds;
                try
                {
                    if (now - lastPoll >= 300)
                    {
                        lastPoll = now;
                        bool sigCheck = now - lastSigAt >= 2000;
                        if (sigCheck) lastSigAt = now;
                        Poll(sigCheck);
                    }
                    if (WantMeters && now - lastMeters >= 50)
                    {
                        lastMeters = now;
                        EmitMeters(now);
                    }
                }
                catch (Exception ex)
                {
                    Log.Error("audio-loop", ex);
                    ResetCache();
                    Thread.Sleep(500);
                }
                if (WantMicTest) micCapture.Start(); else micCapture.Stop();
            }
            ResetCache();
            ClearSessions();
            Ready = false;
        }

        // ------------------------------------------------------------------ devices

        string DefaultId(EDataFlow flow)
        {
            IMMDevice d;
            if (en.GetDefaultAudioEndpoint(flow, flow == EDataFlow.Render ? ERole.Multimedia : ERole.Console, out d) != 0 || d == null) return null;
            try { string id; d.GetId(out id); return id; }
            finally { AudioUtil.Release(d); }
        }

        void ResetCache()
        {
            AudioUtil.Release(renderVol); AudioUtil.Release(renderMeter);
            AudioUtil.Release(captureVol); AudioUtil.Release(captureMeter);
            renderVol = null; renderMeter = null; captureVol = null; captureMeter = null;
            renderId = null; captureId = null;
        }

        void Poll(bool sigCheck)
        {
            bool changed = false, devicesChanged = false;
            var rid = DefaultId(EDataFlow.Render);
            if (rid != renderId)
            {
                AudioUtil.Release(renderVol); AudioUtil.Release(renderMeter);
                renderVol = null; renderMeter = null;
                renderId = rid;
                if (rid != null)
                {
                    IMMDevice d;
                    if (en.GetDevice(rid, out d) == 0)
                    {
                        renderVol = AudioUtil.Activate<IAudioEndpointVolume>(d, AudioIids.AudioEndpointVolume);
                        renderMeter = AudioUtil.Activate<IAudioMeterInformation>(d, AudioIids.AudioMeterInformation);
                        AudioUtil.Release(d);
                    }
                }
                sessionsAt = -100000;
                changed = true;
            }
            var cid = DefaultId(EDataFlow.Capture);
            if (cid != captureId)
            {
                AudioUtil.Release(captureVol); AudioUtil.Release(captureMeter);
                captureVol = null; captureMeter = null;
                captureId = cid;
                if (cid != null)
                {
                    IMMDevice d;
                    if (en.GetDevice(cid, out d) == 0)
                    {
                        captureVol = AudioUtil.Activate<IAudioEndpointVolume>(d, AudioIids.AudioEndpointVolume);
                        captureMeter = AudioUtil.Activate<IAudioMeterInformation>(d, AudioIids.AudioMeterInformation);
                        AudioUtil.Release(d);
                    }
                }
                changed = true;
            }

            float v = -1, mv = -1; bool m = false, mm = false;
            if (renderVol != null) { renderVol.GetMasterVolumeLevelScalar(out v); renderVol.GetMute(out m); }
            if (captureVol != null) { captureVol.GetMasterVolumeLevelScalar(out mv); captureVol.GetMute(out mm); }
            if (Math.Abs(v - lastVol) > 0.002f || m != lastMute || Math.Abs(mv - lastMicVol) > 0.002f || mm != lastMicMute) changed = true;
            lastVol = v; lastMute = m; lastMicVol = mv; lastMicMute = mm;

            if (sigCheck)
            {
                var sig = DeviceSignature();
                if (sig != lastSig) { lastSig = sig; changed = true; devicesChanged = true; }
            }
            if (changed && OnChanged != null)
            {
                var d = LiteState();
                d["devicesChanged"] = devicesChanged;
                OnChanged(d);
            }
        }

        Dictionary<string, object> LiteState()
        {
            return new Dictionary<string, object>
            {
                { "defaultRender", renderId }, { "defaultCapture", captureId },
                { "volume", Json.R(lastVol, 3) }, { "mute", lastMute },
                { "micVolume", Json.R(lastMicVol, 3) }, { "micMute", lastMicMute }
            };
        }

        string DeviceSignature()
        {
            var sb = new StringBuilder();
            foreach (var flow in new[] { EDataFlow.Render, EDataFlow.Capture })
            {
                IMMDeviceCollection col;
                if (en.EnumAudioEndpoints(flow, AudioIids.DEVICE_STATE_ACTIVE, out col) != 0) continue;
                int n; col.GetCount(out n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d;
                    if (col.Item(i, out d) != 0) continue;
                    string id; d.GetId(out id);
                    sb.Append(id).Append('|');
                    AudioUtil.Release(d);
                }
                AudioUtil.Release(col);
            }
            return sb.ToString();
        }

        List<object> ListDevices(EDataFlow flow, string defId)
        {
            var list = new List<object>();
            IMMDeviceCollection col;
            if (en.EnumAudioEndpoints(flow, AudioIids.DEVICE_STATE_ACTIVE, out col) != 0) return list;
            int n; col.GetCount(out n);
            for (int i = 0; i < n; i++)
            {
                IMMDevice d;
                if (col.Item(i, out d) != 0) continue;
                try
                {
                    string id; d.GetId(out id);
                    IPropertyStore ps;
                    string name = null, desc = null, iface = null, form = null;
                    if (d.OpenPropertyStore(0, out ps) == 0)
                    {
                        name = AudioUtil.GetProp(ps, AudioIids.FriendlyName);
                        desc = AudioUtil.GetProp(ps, AudioIids.DeviceDesc);
                        iface = AudioUtil.GetProp(ps, AudioIids.InterfaceName);
                        form = AudioUtil.GetProp(ps, AudioIids.FormFactor);
                        AudioUtil.Release(ps);
                    }
                    float vol = 0; bool mute = false;
                    try
                    {
                        var ev = AudioUtil.Activate<IAudioEndpointVolume>(d, AudioIids.AudioEndpointVolume);
                        ev.GetMasterVolumeLevelScalar(out vol); ev.GetMute(out mute);
                        AudioUtil.Release(ev);
                    }
                    catch { }
                    int ff;
                    list.Add(new Dictionary<string, object>
                    {
                        { "id", id }, { "name", name }, { "desc", desc }, { "iface", iface },
                        { "form", int.TryParse(form, out ff) ? ff : 10 },
                        { "isDefault", id == defId }, { "volume", Json.R(vol, 3) }, { "mute", mute }
                    });
                }
                finally { AudioUtil.Release(d); }
            }
            AudioUtil.Release(col);
            return list;
        }

        public Dictionary<string, object> FullState()
        {
            Poll(false);
            var d = LiteState();
            d["render"] = ListDevices(EDataFlow.Render, renderId);
            d["capture"] = ListDevices(EDataFlow.Capture, captureId);
            return d;
        }

        public void SetDefault(string id)
        {
            var pc = (IPolicyConfig)new PolicyConfigClient();
            try
            {
                pc.SetDefaultEndpoint(id, ERole.Console);
                pc.SetDefaultEndpoint(id, ERole.Multimedia);
                pc.SetDefaultEndpoint(id, ERole.Communications);
            }
            finally { AudioUtil.Release(pc); }
            Poll(true);
        }

        IAudioEndpointVolume VolumeFor(string id, bool capture, out bool owned)
        {
            owned = false;
            if (string.IsNullOrEmpty(id)) return capture ? captureVol : renderVol;
            if (id == renderId) return renderVol;
            if (id == captureId) return captureVol;
            IMMDevice d;
            if (en.GetDevice(id, out d) != 0) return null;
            owned = true;
            try { return AudioUtil.Activate<IAudioEndpointVolume>(d, AudioIids.AudioEndpointVolume); }
            finally { AudioUtil.Release(d); }
        }

        public void SetVolume(string id, bool capture, double value)
        {
            bool owned;
            var ev = VolumeFor(id, capture, out owned);
            if (ev == null) return;
            var ctx = AudioUtil.Ctx;
            ev.SetMasterVolumeLevelScalar((float)Math.Max(0, Math.Min(1, value)), ref ctx);
            if (owned) AudioUtil.Release(ev);
            Poll(false);
        }

        /// <summary>目前主音量（給睡眠計時器的音量漸弱用）。</summary>
        public double MasterVolume()
        {
            float v = 1;
            try { if (renderVol != null) renderVol.GetMasterVolumeLevelScalar(out v); } catch { }
            return v;
        }

        public void SetMute(string id, bool capture, bool mute)
        {
            bool owned;
            var ev = VolumeFor(id, capture, out owned);
            if (ev == null) return;
            var ctx = AudioUtil.Ctx;
            ev.SetMute(mute, ref ctx);
            if (owned) AudioUtil.Release(ev);
            Poll(false);
        }

        // ------------------------------------------------------------------ sessions (mixer)

        void ClearSessions()
        {
            foreach (var s in sessions)
                foreach (var c in s.Controls) AudioUtil.Release(c);
            sessions.Clear();
        }

        void RefreshSessions()
        {
            sessionsAt = Environment.TickCount;
            ClearSessions();
            if (renderId == null) return;
            IMMDevice d;
            if (en.GetDevice(renderId, out d) != 0) return;
            IAudioSessionManager2 mgr = null;
            IAudioSessionEnumerator se = null;
            try
            {
                mgr = AudioUtil.Activate<IAudioSessionManager2>(d, AudioIids.AudioSessionManager2);
                if (mgr.GetSessionEnumerator(out se) != 0) return;
                int n; se.GetCount(out n);
                var byKey = new Dictionary<string, Session>();
                for (int i = 0; i < n; i++)
                {
                    IAudioSessionControl2 ctl;
                    if (se.GetSession(i, out ctl) != 0 || ctl == null) continue;
                    int state; ctl.GetState(out state);
                    if (state == 2) { AudioUtil.Release(ctl); continue; } // expired
                    int pid; ctl.GetProcessId(out pid);
                    bool sys = ctl.IsSystemSoundsSession() == 0;
                    string key = sys ? "sys" : "pid:" + pid;
                    Session s;
                    if (!byKey.TryGetValue(key, out s))
                    {
                        s = new Session { Key = key, Pid = pid, System = sys };
                        if (!sys)
                        {
                            s.Path = ProcInfo.PathOf(pid);
                            if (string.IsNullOrEmpty(s.Path))
                            {
                                // No path: either a protected process (use its name) or one that already exited (skip it).
                                string pname = null;
                                try { if (pid > 0) pname = System.Diagnostics.Process.GetProcessById(pid).ProcessName; } catch { }
                                if (pname == null) { AudioUtil.Release(ctl); continue; }
                                s.Name = pname;
                            }
                            else s.Name = ProcInfo.Describe(s.Path, pid);
                        }
                        else s.Name = "系統音效";
                        byKey[key] = s;
                        sessions.Add(s);
                    }
                    if (state == 1) s.Active = true;
                    s.Controls.Add(ctl);
                }
                var sig = string.Join(",", sessions.ConvertAll(x => x.Key).ToArray());
                if (sig != sessionsSig) { sessionsSig = sig; sessionsVersion++; }
            }
            finally
            {
                AudioUtil.Release(se); AudioUtil.Release(mgr); AudioUtil.Release(d);
            }
        }

        public List<object> ListSessions()
        {
            Poll(false);
            RefreshSessions();
            var list = new List<object>();
            foreach (var s in sessions)
            {
                float vol = 1; bool mute = false;
                if (s.Controls.Count > 0)
                {
                    var sv = s.Controls[0] as ISimpleAudioVolume;
                    if (sv != null) { sv.GetMasterVolume(out vol); sv.GetMute(out mute); }
                }
                list.Add(new Dictionary<string, object>
                {
                    { "key", s.Key }, { "pid", s.Pid }, { "name", s.Name }, { "path", s.Path },
                    { "system", s.System }, { "self", !s.System && ProcInfo.IsOwn(s.Pid) },
                    { "active", s.Active }, { "volume", Json.R(vol, 3) }, { "mute", mute }
                });
            }
            return list;
        }

        public void SetSession(string key, double? volume, bool? mute)
        {
            if (sessions.Count == 0) RefreshSessions();
            var ctx = AudioUtil.Ctx;
            foreach (var s in sessions)
            {
                if (s.Key != key) continue;
                foreach (var c in s.Controls)
                {
                    var sv = c as ISimpleAudioVolume;
                    if (sv == null) continue;
                    if (volume.HasValue) sv.SetMasterVolume((float)Math.Max(0, Math.Min(1, volume.Value)), ref ctx);
                    if (mute.HasValue) sv.SetMute(mute.Value, ref ctx);
                }
            }
        }

        // ------------------------------------------------------------------ meters

        static float Peak(IAudioMeterInformation m, out float right)
        {
            right = 0;
            if (m == null) return 0;
            int n;
            if (m.GetMeteringChannelCount(out n) != 0 || n < 1) { float p; m.GetPeakValue(out p); right = p; return p; }
            var arr = new float[n];
            if (m.GetChannelsPeakValues(n, arr) != 0) return 0;
            right = n > 1 ? arr[1] : arr[0];
            return arr[0];
        }

        void EmitMeters(long now)
        {
            float r, l = Peak(renderMeter, out r);
            float micR, mic;
            if (WantMicTest && micCapture.IsRunning) { float pr; mic = micCapture.TakePeaks(out pr); mic = Math.Max(mic, pr); }
            else mic = Peak(captureMeter, out micR);
            if (Environment.TickCount - sessionsAt > 2000) RefreshSessions();

            var sb = new StringBuilder(256);
            sb.Append("{\"evt\":\"meters\",\"data\":{\"l\":").Append(F(l)).Append(",\"r\":").Append(F(r))
              .Append(",\"mic\":").Append(F(mic)).Append(",\"sv\":").Append(sessionsVersion).Append(",\"s\":{");
            bool first = true;
            foreach (var s in sessions)
            {
                float p = 0;
                foreach (var c in s.Controls)
                {
                    var m = c as IAudioMeterInformation;
                    if (m == null) continue;
                    float v; if (m.GetPeakValue(out v) == 0 && v > p) p = v;
                }
                if (!first) sb.Append(',');
                first = false;
                sb.Append(Json.Quote(s.Key)).Append(':').Append(F(p));
            }
            sb.Append("}}}");
            if (OnMeters != null) OnMeters(sb.ToString());
        }

        static string F(float v) { return Math.Round(v, 3).ToString(CultureInfo.InvariantCulture); }

        // ------------------------------------------------------------------ spectrum

        void VizLoop()
        {
            var sw = Stopwatch.StartNew();
            while (running)
            {
                if (!WantSpectrum)
                {
                    loopback.Stop();
                    Thread.Sleep(120);
                    continue;
                }
                loopback.Start();
                long t0 = sw.ElapsedMilliseconds;
                try
                {
                    analyzer.Compute(loopback);
                    float pr, pl = loopback.TakePeaks(out pr);
                    var sb = new StringBuilder(2600);
                    sb.Append("{\"evt\":\"spectrum\",\"data\":{\"b\":");
                    Json.Floats(sb, analyzer.Bands, analyzer.Bands.Length);
                    sb.Append(",\"w\":");
                    Json.Floats(sb, analyzer.Wave, analyzer.Wave.Length);
                    sb.Append(",\"l\":").Append(F(pl)).Append(",\"r\":").Append(F(pr))
                      .Append(",\"rms\":").Append(F(analyzer.Rms)).Append(",\"bass\":").Append(F(analyzer.Bass)).Append("}}");
                    if (OnSpectrum != null) OnSpectrum(sb.ToString());
                }
                catch (Exception ex) { Log.Error("viz", ex); Thread.Sleep(500); }
                int wait = 16 - (int)(sw.ElapsedMilliseconds - t0);
                Thread.Sleep(Math.Max(2, wait));
            }
            loopback.Stop();
        }
    }
}
