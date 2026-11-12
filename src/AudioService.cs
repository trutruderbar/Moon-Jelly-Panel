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
            catch (Exception ex) { Log.Error("audio-init", ex); return; }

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

    /// <summary>WASAPI shared-mode capture (loopback of the default output, or the default mic).</summary>
    sealed class AudioCapture
    {
        readonly bool isLoopback;
        readonly object gate = new object();
        readonly float[] ring = new float[1 << 15];
        int ringPos;
        float peakL, peakR;
        Thread thread;
        volatile bool running;
        public volatile int SampleRate = 48000;
        static readonly Guid FloatFormat = new Guid("00000003-0000-0010-8000-00aa00389b71");

        public AudioCapture(bool loopback) { isLoopback = loopback; }

        public bool IsRunning { get { return running; } }

        public void Start()
        {
            if (running) return;
            running = true;
            thread = new Thread(Run) { IsBackground = true, Name = isLoopback ? "loopback" : "mic" };
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
        }

        public void Stop()
        {
            running = false;
        }

        public float TakePeaks(out float right)
        {
            lock (gate)
            {
                float l = peakL; right = peakR;
                peakL = 0; peakR = 0;
                return l;
            }
        }

        public void ReadLatest(float[] dst, int n)
        {
            lock (gate)
            {
                int mask = ring.Length - 1;
                int start = (ringPos - n) & mask;
                for (int i = 0; i < n; i++) dst[i] = ring[(start + i) & mask];
            }
        }

        void Push(float[] mono, int count, float pl, float pr)
        {
            lock (gate)
            {
                int mask = ring.Length - 1;
                for (int i = 0; i < count; i++) { ring[ringPos] = mono[i]; ringPos = (ringPos + 1) & mask; }
                if (pl > peakL) peakL = pl;
                if (pr > peakR) peakR = pr;
            }
        }

        void Run()
        {
            while (running)
            {
                try { Session(); }
                catch (Exception ex)
                {
                    Log.Error(isLoopback ? "loopback" : "mic", ex);
                    for (int i = 0; i < 20 && running; i++) Thread.Sleep(100);
                }
            }
        }

        void Session()
        {
            IMMDeviceEnumerator en = null; IMMDevice dev = null; IAudioClient client = null; IAudioCaptureClient cap = null;
            try
            {
                en = (IMMDeviceEnumerator)new MMDeviceEnumeratorCo();
                var flow = isLoopback ? EDataFlow.Render : EDataFlow.Capture;
                if (en.GetDefaultAudioEndpoint(flow, isLoopback ? ERole.Multimedia : ERole.Console, out dev) != 0 || dev == null)
                {
                    Thread.Sleep(1000);
                    return;
                }
                string devId; dev.GetId(out devId);
                client = AudioUtil.Activate<IAudioClient>(dev, AudioIids.AudioClient);
                IntPtr fmt;
                int hr = client.GetMixFormat(out fmt);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                int tag = Marshal.ReadInt16(fmt, 0) & 0xFFFF;
                int channels = Marshal.ReadInt16(fmt, 2);
                int rate = Marshal.ReadInt32(fmt, 4);
                int bits = Marshal.ReadInt16(fmt, 14);
                bool isFloat = tag == 3;
                if (tag == 0xFFFE)
                {
                    var g = new byte[16];
                    Marshal.Copy(new IntPtr(fmt.ToInt64() + 24), g, 0, 16);
                    isFloat = new Guid(g) == FloatFormat;
                }
                hr = client.Initialize(0, isLoopback ? 0x00020000 : 0, 1000000, 0, fmt, IntPtr.Zero);
                Marshal.FreeCoTaskMem(fmt);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                SampleRate = rate;
                object o;
                var iid = AudioIids.AudioCaptureClient;
                hr = client.GetService(ref iid, out o);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                cap = (IAudioCaptureClient)o;
                client.Start();

                var fbuf = new float[rate * channels];
                var ibuf = new int[rate * channels];
                var sbuf = new short[rate * channels];
                var mono = new float[rate];
                var sw = Stopwatch.StartNew();
                long lastPacket = 0, lastCheck = 0;
                while (running)
                {
                    Thread.Sleep(8);
                    int packet;
                    if (cap.GetNextPacketSize(out packet) < 0) break;
                    while (packet > 0)
                    {
                        IntPtr data; int frames, flags; long p1, p2;
                        if (cap.GetBuffer(out data, out frames, out flags, out p1, out p2) < 0) { packet = 0; break; }
                        int count = Math.Min(frames, mono.Length);
                        float pl = 0, pr = 0;
                        if ((flags & 0x2) != 0 || data == IntPtr.Zero)
                        {
                            Array.Clear(mono, 0, count);
                        }
                        else
                        {
                            int samples = count * channels;
                            if (isFloat && bits == 32) Marshal.Copy(data, fbuf, 0, samples);
                            else if (bits == 16) { Marshal.Copy(data, sbuf, 0, samples); for (int i = 0; i < samples; i++) fbuf[i] = sbuf[i] / 32768f; }
                            else if (bits == 32) { Marshal.Copy(data, ibuf, 0, samples); for (int i = 0; i < samples; i++) fbuf[i] = ibuf[i] / 2147483648f; }
                            else Array.Clear(fbuf, 0, samples);
                            for (int f = 0; f < count; f++)
                            {
                                float l = fbuf[f * channels];
                                float r = channels > 1 ? fbuf[f * channels + 1] : l;
                                mono[f] = (l + r) * 0.5f;
                                float al = Math.Abs(l), ar = Math.Abs(r);
                                if (al > pl) pl = al;
                                if (ar > pr) pr = ar;
                            }
                        }
                        cap.ReleaseBuffer(frames);
                        Push(mono, count, pl, pr);
                        lastPacket = sw.ElapsedMilliseconds;
                        if (cap.GetNextPacketSize(out packet) < 0) { packet = 0; break; }
                    }
                    long now = sw.ElapsedMilliseconds;
                    // Loopback delivers nothing while the device is silent: feed zeros so visuals settle.
                    if (now - lastPacket > 60)
                    {
                        int zeros = Math.Min(mono.Length, (int)(rate * (now - lastPacket) / 1000));
                        if (zeros > 0) { Array.Clear(mono, 0, zeros); Push(mono, zeros, 0, 0); }
                        lastPacket = now;
                    }
                    if (now - lastCheck > 1000)
                    {
                        lastCheck = now;
                        IMMDevice cur;
                        if (en.GetDefaultAudioEndpoint(flow, isLoopback ? ERole.Multimedia : ERole.Console, out cur) == 0 && cur != null)
                        {
                            string curId; cur.GetId(out curId);
                            AudioUtil.Release(cur);
                            if (curId != devId) break;
                        }
                    }
                }
                client.Stop();
            }
            finally
            {
                AudioUtil.Release(cap); AudioUtil.Release(client); AudioUtil.Release(dev); AudioUtil.Release(en);
            }
        }
    }

    sealed class SpectrumAnalyzer
    {
        const int N = 2048;
        const int BandCount = 64;
        readonly float[] buf = new float[N], re = new float[N], im = new float[N], win = new float[N];
        readonly float[] cos = new float[N / 2], sin = new float[N / 2];
        readonly int[] rev = new int[N];
        readonly int[] lo = new int[BandCount], hi = new int[BandCount];
        readonly float[] tilt = new float[BandCount];
        float winSum;
        int rate;
        public readonly float[] Bands = new float[BandCount];
        public readonly float[] Wave = new float[128];
        public float Rms, Bass;

        public SpectrumAnalyzer()
        {
            for (int i = 0; i < N; i++) { win[i] = 0.5f - 0.5f * (float)Math.Cos(2 * Math.PI * i / (N - 1)); winSum += win[i]; }
            for (int i = 0; i < N / 2; i++) { cos[i] = (float)Math.Cos(-2 * Math.PI * i / N); sin[i] = (float)Math.Sin(-2 * Math.PI * i / N); }
            int bitsN = (int)Math.Round(Math.Log(N, 2));
            for (int i = 0; i < N; i++)
            {
                int r = 0;
                for (int b = 0; b < bitsN; b++) if ((i & (1 << b)) != 0) r |= 1 << (bitsN - 1 - b);
                rev[i] = r;
            }
        }

        void Setup(int sampleRate)
        {
            rate = sampleRate;
            double binHz = (double)rate / N;
            double fLo = 30, fHi = Math.Min(16000, rate / 2.0 - binHz);
            for (int b = 0; b < BandCount; b++)
            {
                double f0 = fLo * Math.Pow(fHi / fLo, (double)b / BandCount);
                double f1 = fLo * Math.Pow(fHi / fLo, (double)(b + 1) / BandCount);
                lo[b] = Math.Max(1, (int)Math.Floor(f0 / binHz));
                hi[b] = Math.Max(lo[b], (int)Math.Ceiling(f1 / binHz) - 1);
                double fc = Math.Sqrt(f0 * f1);
                tilt[b] = (float)(3.0 * Math.Log(fc / 1000.0, 2));
            }
        }

        public void Compute(AudioCapture cap)
        {
            if (cap.SampleRate != rate) Setup(cap.SampleRate);
            cap.ReadLatest(buf, N);

            // waveform: last 512 samples folded to 128 points, keeping the strongest sample per slot
            int ws = N - 512;
            for (int i = 0; i < Wave.Length; i++)
            {
                float best = 0;
                for (int k = 0; k < 4; k++) { float v = buf[ws + i * 4 + k]; if (Math.Abs(v) > Math.Abs(best)) best = v; }
                Wave[i] = best;
            }
            double acc = 0;
            for (int i = N - 1024; i < N; i++) acc += buf[i] * buf[i];
            Rms = (float)Math.Sqrt(acc / 1024);

            for (int i = 0; i < N; i++) { re[rev[i]] = buf[i] * win[i]; im[rev[i]] = 0; }
            for (int size = 2; size <= N; size <<= 1)
            {
                int half = size >> 1, step = N / size;
                for (int i = 0; i < N; i += size)
                {
                    for (int j = 0; j < half; j++)
                    {
                        int k = j * step;
                        int a = i + j, b = a + half;
                        float tr = re[b] * cos[k] - im[b] * sin[k];
                        float ti = re[b] * sin[k] + im[b] * cos[k];
                        re[b] = re[a] - tr; im[b] = im[a] - ti;
                        re[a] += tr; im[a] += ti;
                    }
                }
            }
            float norm = 2f / winSum;
            float bass = 0;
            for (int b = 0; b < BandCount; b++)
            {
                float m = 0;
                for (int k = lo[b]; k <= hi[b] && k < N / 2; k++)
                {
                    float mag = (float)Math.Sqrt(re[k] * re[k] + im[k] * im[k]);
                    if (mag > m) m = mag;
                }
                double db = 20 * Math.Log10(m * norm + 1e-9) + tilt[b];
                float v = (float)((db + 70) / 62);
                Bands[b] = v < 0 ? 0 : (v > 1 ? 1 : v);
                if (b < 10 && Bands[b] > bass) bass = Bands[b];
            }
            Bass = bass;
        }
    }
}
