using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace JellyPanel
{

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
