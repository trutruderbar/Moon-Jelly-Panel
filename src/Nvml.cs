using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace JellyPanel
{

    /// <summary>Minimal NVML binding (ships with the NVIDIA driver, no admin needed).</summary>
    sealed class Nvml
    {
        [StructLayout(LayoutKind.Sequential)] struct Util { public uint gpu, memory; }
        [StructLayout(LayoutKind.Sequential)] struct Mem { public ulong total, free, used; }
        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetCount_v2(out uint count);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr dev);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetName(IntPtr dev, byte[] name, uint len);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetUtilizationRates(IntPtr dev, out Util u);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetMemoryInfo(IntPtr dev, out Mem m);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetTemperature(IntPtr dev, int sensor, out uint t);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr dev, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetEnforcedPowerLimit(IntPtr dev, out uint mw);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetClockInfo(IntPtr dev, int type, out uint mhz);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetFanSpeed(IntPtr dev, out uint pct);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetEncoderUtilization(IntPtr dev, out uint u, out uint period);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetDecoderUtilization(IntPtr dev, out uint u, out uint period);
        [DllImport("nvml.dll")] static extern int nvmlSystemGetDriverVersion(byte[] ver, uint len);

        readonly List<IntPtr> devs = new List<IntPtr>();
        public int Count { get { return devs.Count; } }

        public static Nvml TryCreate()
        {
            var sys = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "nvml.dll");
            if (!File.Exists(sys)) return null;
            if (nvmlInit_v2() != 0) return null;
            var n = new Nvml();
            uint count;
            if (nvmlDeviceGetCount_v2(out count) != 0) return null;
            for (uint i = 0; i < count; i++)
            {
                IntPtr d;
                if (nvmlDeviceGetHandleByIndex_v2(i, out d) == 0) n.devs.Add(d);
            }
            return n.devs.Count > 0 ? n : null;
        }

        public string Name(int i)
        {
            var b = new byte[96];
            if (nvmlDeviceGetName(devs[i], b, (uint)b.Length) != 0) return "NVIDIA GPU";
            return Encoding.ASCII.GetString(b).TrimEnd('\0');
        }

        public string Driver()
        {
            var b = new byte[80];
            if (nvmlSystemGetDriverVersion(b, (uint)b.Length) != 0) return "";
            return Encoding.ASCII.GetString(b).TrimEnd('\0');
        }

        public ulong MemTotal(int i)
        {
            Mem m;
            return nvmlDeviceGetMemoryInfo(devs[i], out m) == 0 ? m.total : 0;
        }

        public Dictionary<string, object> Sample(int i)
        {
            var d = devs[i];
            var r = new Dictionary<string, object>();
            Util u; if (nvmlDeviceGetUtilizationRates(d, out u) == 0) { r["util"] = u.gpu; r["memUtil"] = u.memory; }
            Mem m; if (nvmlDeviceGetMemoryInfo(d, out m) == 0) { r["memUsed"] = (long)m.used; r["memTotal"] = (long)m.total; }
            uint v, p;
            if (nvmlDeviceGetTemperature(d, 0, out v) == 0) r["temp"] = v;
            if (nvmlDeviceGetPowerUsage(d, out v) == 0) r["power"] = Json.R(v / 1000.0, 1);
            if (nvmlDeviceGetEnforcedPowerLimit(d, out v) == 0) r["powerLimit"] = Json.R(v / 1000.0, 0);
            if (nvmlDeviceGetClockInfo(d, 0, out v) == 0) r["clock"] = v;
            if (nvmlDeviceGetClockInfo(d, 2, out v) == 0) r["memClock"] = v;
            if (nvmlDeviceGetFanSpeed(d, out v) == 0) r["fan"] = v;
            if (nvmlDeviceGetEncoderUtilization(d, out v, out p) == 0) r["enc"] = v;
            if (nvmlDeviceGetDecoderUtilization(d, out v, out p) == 0) r["dec"] = v;
            return r;
        }
    }
}
