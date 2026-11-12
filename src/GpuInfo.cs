using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;

namespace JellyPanel
{
    [ComImport, Guid("770aae78-f26f-4dba-a829-253c83d1b387"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIFactory1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumAdapters(); void MakeWindowAssociation(); void GetWindowAssociation(); void CreateSwapChain(); void CreateSoftwareAdapter();
        [PreserveSig] int EnumAdapters1(uint index, out IDXGIAdapter1 adapter);
        [PreserveSig] int IsCurrent();
    }

    [ComImport, Guid("29038f61-3839-4626-91fd-086879011a05"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IDXGIAdapter1
    {
        void SetPrivateData(); void SetPrivateDataInterface(); void GetPrivateData(); void GetParent();
        void EnumOutputs(); void GetDesc(); void CheckInterfaceSupport();
        [PreserveSig] int GetDesc1(out DXGI_ADAPTER_DESC1 desc);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct DXGI_ADAPTER_DESC1
    {
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string Description;
        public uint VendorId, DeviceId, SubSysId, Revision;
        public UIntPtr DedicatedVideoMemory, DedicatedSystemMemory, SharedSystemMemory;
        public uint LuidLow; public int LuidHigh;
        public uint Flags;
    }

    /// <summary>
    /// Vendor-neutral GPU stats (AMD / Intel / anything WDDM) from the same performance counters Task Manager uses.
    /// NVIDIA cards use NVML instead because it also gives temperature, power and clocks.
    /// </summary>
    sealed class GenericGpu
    {
        [DllImport("dxgi.dll")] static extern int CreateDXGIFactory1(ref Guid riid, out IntPtr factory);

        public string Name;
        public long Vram;
        string luid;
        readonly Dictionary<string, CounterSample> prev = new Dictionary<string, CounterSample>(StringComparer.OrdinalIgnoreCase);

        /// <summary>The adapter with the most dedicated memory (the discrete card if there is one).</summary>
        public static GenericGpu TryCreate()
        {
            var iid = new Guid("770aae78-f26f-4dba-a829-253c83d1b387");
            IntPtr pf;
            if (CreateDXGIFactory1(ref iid, out pf) != 0 || pf == IntPtr.Zero) return null;
            var factory = (IDXGIFactory1)Marshal.GetObjectForIUnknown(pf);
            Marshal.Release(pf);
            GenericGpu best = null;
            ulong bestMem = 0;
            try
            {
                for (uint i = 0; i < 16; i++)
                {
                    IDXGIAdapter1 a;
                    if (factory.EnumAdapters1(i, out a) != 0 || a == null) break;
                    try
                    {
                        DXGI_ADAPTER_DESC1 desc;
                        if (a.GetDesc1(out desc) != 0) continue;
                        if ((desc.Flags & 2) != 0 || desc.VendorId == 0x1414) continue; // software / Basic Render Driver
                        ulong mem = desc.DedicatedVideoMemory.ToUInt64();
                        if (best == null || mem > bestMem)
                        {
                            bestMem = mem;
                            best = new GenericGpu
                            {
                                Name = (desc.Description ?? "").Trim(),
                                Vram = (long)mem,
                                luid = string.Format("luid_0x{0:x8}_0x{1:x8}", (uint)desc.LuidHigh, desc.LuidLow)
                            };
                        }
                    }
                    finally { Marshal.ReleaseComObject(a); }
                }
            }
            finally { Marshal.ReleaseComObject(factory); }
            return best;
        }

        public Dictionary<string, object> Sample(object temp)
        {
            var r = new Dictionary<string, object>();
            try
            {
                // Task Manager's GPU %: per engine sum over processes, then the busiest engine.
                var util = new PerformanceCounterCategory("GPU Engine").ReadCategory()["Utilization Percentage"];
                var byEngine = new Dictionary<string, double>(StringComparer.OrdinalIgnoreCase);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (InstanceData inst in util.Values)
                {
                    var name = inst.InstanceName;
                    if (name.IndexOf(luid, StringComparison.OrdinalIgnoreCase) < 0) continue;
                    seen.Add(name);
                    CounterSample old;
                    bool had = prev.TryGetValue(name, out old);
                    prev[name] = inst.Sample;
                    if (!had) continue;
                    double v;
                    try { v = CounterSample.Calculate(old, inst.Sample); } catch { continue; }
                    int p = name.IndexOf("_phys_", StringComparison.OrdinalIgnoreCase);
                    var engine = p >= 0 ? name.Substring(p) : name;
                    double cur;
                    byEngine.TryGetValue(engine, out cur);
                    byEngine[engine] = cur + v;
                }
                foreach (var k in prev.Keys.Where(k => !seen.Contains(k)).ToList()) prev.Remove(k);
                r["util"] = (int)Math.Round(Math.Min(100, byEngine.Count > 0 ? byEngine.Values.Max() : 0));
            }
            catch { }
            try
            {
                var ded = new PerformanceCounterCategory("GPU Adapter Memory").ReadCategory()["Dedicated Usage"];
                long used = 0;
                foreach (InstanceData inst in ded.Values)
                    if (inst.InstanceName.IndexOf(luid, StringComparison.OrdinalIgnoreCase) >= 0) used += inst.RawValue;
                if (Vram > 0) { r["memUsed"] = used; r["memTotal"] = Vram; }
            }
            catch { }
            if (temp != null) r["temp"] = temp;
            return r;
        }
    }
}
