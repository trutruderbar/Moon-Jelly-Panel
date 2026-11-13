using System;
using System.Runtime.InteropServices;
using System.Threading;
using Windows.Graphics;
using Windows.Graphics.Capture;
using Windows.Graphics.DirectX;
using Windows.Graphics.DirectX.Direct3D11;

namespace JellyPanel
{
    /// <summary>
    /// 遊戲幀數：用 Windows.Graphics.Capture「計算畫面到達次數」當 FPS。
    /// 不需要管理員權限、不需要外部工具；對視窗化/無邊框遊戲有效，
    /// 真正的獨占全螢幕抓不到（會顯示 –），但現代遊戲幾乎都是翻轉式無邊框。
    /// </summary>
    sealed class FpsMonitor
    {
        [ComImport, Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IGraphicsCaptureItemInterop
        {
            IntPtr CreateForWindow(IntPtr window, ref Guid iid);
            IntPtr CreateForMonitor(IntPtr hmon, ref Guid iid);
        }

        [DllImport("d3d11.dll", PreserveSig = true)]
        static extern int D3D11CreateDevice(IntPtr adapter, uint driverType, IntPtr software, uint flags, IntPtr featureLevels, int numLevels, int sdkVersion, out IntPtr device, out IntPtr featureLevelOut, out IntPtr context);

        [DllImport("d3d11.dll", PreserveSig = true)]
        static extern int CreateDirect3D11DeviceFromDXGIDevice(IntPtr dxgiDevice, out IntPtr graphicsDevice);

        [DllImport("combase.dll", PreserveSig = true)]
        static extern int WindowsCreateString(string src, int len, out IntPtr hstring);
        [DllImport("combase.dll", PreserveSig = true)]
        static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
        [DllImport("combase.dll")]
        static extern void WindowsDeleteString(IntPtr hstring);

        /// <summary>取得 GraphicsCaptureItem 的啟用處理站（interop 介面），不依賴 System.Runtime.WindowsRuntime。</summary>
        static IGraphicsCaptureItemInterop CaptureInterop()
        {
            IntPtr h;
            WindowsCreateString("Windows.Graphics.Capture.GraphicsCaptureItem", 44, out h);
            try
            {
                var iid = new Guid("3628E81B-3CAC-4C60-B7F4-23CE0E0C3356");
                IntPtr f;
                int hr = RoGetActivationFactory(h, ref iid, out f);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                try { return (IGraphicsCaptureItemInterop)Marshal.GetObjectForIUnknown(f); }
                finally { Marshal.Release(f); }
            }
            finally { WindowsDeleteString(h); }
        }

        static readonly Guid IID_IDXGIDevice = new Guid("54ec77fa-1377-44e6-8c32-88fd5f44c84c");

        IDirect3DDevice device;
        GraphicsCaptureItem item;
        Direct3D11CaptureFramePool pool;
        GraphicsCaptureSession session;
        SizeInt32 poolSize;
        int frames;
        Timer ticker;
        IntPtr hwnd;
        public Action<int> OnFps;
        public volatile string LastError;

        public IntPtr Hwnd { get { return hwnd; } }

        public void Auto(bool fullscreenGame, IntPtr fg)
        {
            if (fullscreenGame && fg != IntPtr.Zero && fg != hwnd) Start(fg);
            else if (!fullscreenGame && hwnd != IntPtr.Zero) Stop();
        }

        public void Start(IntPtr window)
        {
            if (hwnd == window) return;
            Stop();
            LastError = null;
            try
            {
                // 建立 D3D11 裝置（失敗就丟例外，FPS 顯示 –）
                IntPtr d3d, fl, ctx;
                int hr = D3D11CreateDevice(IntPtr.Zero, 1 /*D3D_DRIVER_TYPE_HARDWARE*/, IntPtr.Zero, 0, IntPtr.Zero, 0, 7, out d3d, out fl, out ctx);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                Guid iidDxgi = IID_IDXGIDevice;
                IntPtr dxgi = IntPtr.Zero;
                Marshal.QueryInterface(d3d, ref iidDxgi, out dxgi);
                IntPtr inspectable = IntPtr.Zero;
                hr = CreateDirect3D11DeviceFromDXGIDevice(dxgi, out inspectable);
                Marshal.Release(dxgi);
                Marshal.Release(d3d);
                Marshal.Release(ctx);
                if (hr < 0) Marshal.ThrowExceptionForHR(hr);
                device = (IDirect3DDevice)Marshal.GetObjectForIUnknown(inspectable);
                Marshal.Release(inspectable); // GetObjectForIUnknown 已加了自己的參考，原始指標這裡釋放

                var interop = CaptureInterop();
                Guid iidItem = typeof(GraphicsCaptureItem).GUID;
                IntPtr itemPtr = interop.CreateForWindow(window, ref iidItem);
                item = (GraphicsCaptureItem)Marshal.GetObjectForIUnknown(itemPtr);
                Marshal.Release(itemPtr);

                var size = item.Size;
                poolSize = size;
                pool = Direct3D11CaptureFramePool.CreateFreeThreaded(device, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
                pool.FrameArrived += OnFrame;
                session = pool.CreateCaptureSession(item);
                try { session.IsCursorCaptureEnabled = false; } catch { }
                try { session.IsBorderRequired = false; } catch { }
                item.Closed += OnItemClosed;
                session.StartCapture();
                hwnd = window;
                frames = 0;
                ticker = new Timer(_ =>
                {
                    var f = Interlocked.Exchange(ref frames, 0);
                    try { if (OnFps != null) OnFps(f); } catch { }
                }, null, 1000, 1000);
            }
            catch (Exception ex)
            {
                LastError = ex.Message;
                Log.Error("fps-start", ex);
                Stop();
                try { if (OnFps != null) OnFps(-1); } catch { }
            }
        }

        public void Stop()
        {
            bool wasActive = hwnd != IntPtr.Zero;
            hwnd = IntPtr.Zero;
            if (ticker != null) { ticker.Dispose(); ticker = null; }
            try { if (pool != null) pool.FrameArrived -= OnFrame; } catch { }
            try { if (item != null) item.Closed -= OnItemClosed; } catch { }
            try { if (session != null) session.Dispose(); } catch { }
            try { if (pool != null) pool.Dispose(); } catch { }
            try { if (device != null) device.Dispose(); } catch { }
            session = null;
            pool = null;
            item = null;
            poolSize = default(SizeInt32);
            device = null;
            Interlocked.Exchange(ref frames, 0);
            if (wasActive) try { if (OnFps != null) OnFps(-1); } catch { }
        }

        void OnItemClosed(GraphicsCaptureItem sender, object args)
        {
            hwnd = IntPtr.Zero;
            try { if (OnFps != null) OnFps(-1); } catch { }
            Stop();
        }

        void OnFrame(Direct3D11CaptureFramePool sender, object args)
        {
            try
            {
                SizeInt32 size;
                using (var frame = sender.TryGetNextFrame())
                {
                    if (frame == null) return;
                    Interlocked.Increment(ref frames);
                    size = frame.ContentSize;
                }
                // Release the old frame before resizing its pool.
                var activePool = pool;
                var activeDevice = device;
                if (activePool != null && activeDevice != null && size.Width > 0 && size.Height > 0 && (size.Width != poolSize.Width || size.Height != poolSize.Height))
                {
                    activePool.Recreate(activeDevice, DirectXPixelFormat.B8G8R8A8UIntNormalized, 2, size);
                    poolSize = size;
                }
            }
            catch (Exception ex) { if (hwnd != IntPtr.Zero) Log.Error("fps-frame", ex); }
        }
    }
}
