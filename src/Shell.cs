using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace JellyPanel
{
    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, [MarshalAs(UnmanagedType.IUnknown)] out object ppv);
        void GetParent(out IShellItem ppsi);
        void GetDisplayName(uint sigdn, out IntPtr name);
        void GetAttributes(uint mask, out uint attribs);
        void Compare(IShellItem psi, uint hint, out int order);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IEnumShellItems
    {
        [PreserveSig] int Next(uint celt, out IShellItem item, out uint fetched);
        [PreserveSig] int Skip(uint celt);
        [PreserveSig] int Reset();
        [PreserveSig] int Clone(out IEnumShellItems e);
    }

    [StructLayout(LayoutKind.Sequential)] struct SIZE { public int cx, cy; }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr hbm);
    }

    [ComImport, Guid("DC1C5A9C-E88A-4dde-A5A1-60F82A20AEF7")] class FileOpenDialogCo { }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct COMDLG_FILTERSPEC
    {
        [MarshalAs(UnmanagedType.LPWStr)] public string Name;
        [MarshalAs(UnmanagedType.LPWStr)] public string Spec;
    }

    [ComImport, Guid("b63ea76d-1f85-456f-a19c-48159efa858b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItemArray
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetPropertyStore(int flags, ref Guid riid, out IntPtr ppv);
        void GetPropertyDescriptionList(IntPtr keyType, ref Guid riid, out IntPtr ppv);
        void GetAttributes(int flags, uint mask, out uint attribs);
        void GetCount(out uint count);
        void GetItemAt(uint index, out IShellItem item);
        void EnumItems(out IntPtr e);
    }

    [ComImport, Guid("d57c7288-d4ad-4768-be02-9d969532d960"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileOpenDialog
    {
        [PreserveSig] int Show(IntPtr parent);
        void SetFileTypes(uint count, [MarshalAs(UnmanagedType.LPArray)] COMDLG_FILTERSPEC[] filters);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr events, out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint fos);
        void GetOptions(out uint fos);
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        void GetFolder(out IShellItem item);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);
        void GetResult(out IShellItem item);
        void AddPlace(IShellItem item, int place);
        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string ext);
        void Close(int hr);
        void SetClientGuid(ref Guid guid);
        void ClearClientData();
        void SetFilter(IntPtr filter);
        void GetResults(out IShellItemArray items);
        void GetSelectedItems(out IntPtr items);
    }

    /// <summary>Shell helpers (icons, thumbnails, Start-menu apps). Shell COM wants an STA, so work runs on a dedicated one.</summary>
    sealed class ShellWorker
    {
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = false)]
        static extern void SHCreateItemFromParsingName(string path, IntPtr pbc, ref Guid riid, [MarshalAs(UnmanagedType.Interface)] out object item);

        static Guid IID_IShellItem = new Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe");
        static Guid IID_ImageFactory = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
        static Guid IID_EnumShellItems = new Guid("70629033-e363-4a28-a567-0db78006e6d7");
        static Guid BHID_EnumItems = new Guid("94f60519-2850-4924-aa5a-d15e84868039");

        // Icons get their own thread so a page full of photo thumbnails never starves them.
        readonly BlockingCollection<Action> iconQueue = new BlockingCollection<Action>();
        readonly BlockingCollection<Action> thumbQueue = new BlockingCollection<Action>();
        readonly Dictionary<string, byte[]> cache = new Dictionary<string, byte[]>();
        readonly LinkedList<string> order = new LinkedList<string>();

        public ShellWorker()
        {
            StartThreads(iconQueue, 1, "shell-icons");
            StartThreads(thumbQueue, 2, "shell-thumbs");
        }

        static void StartThreads(BlockingCollection<Action> q, int count, string name)
        {
            for (int i = 0; i < count; i++)
            {
                var t = new Thread(() =>
                {
                    foreach (var a in q.GetConsumingEnumerable())
                    {
                        try { a(); } catch (Exception ex) { Log.Error("shell", ex); }
                    }
                }) { IsBackground = true, Name = name };
                t.SetApartmentState(ApartmentState.STA);
                t.Start();
            }
        }

        static Task<T> Enqueue<T>(BlockingCollection<Action> q, Func<T> f)
        {
            var tcs = new TaskCompletionSource<T>();
            q.Add(() =>
            {
                try { tcs.SetResult(f()); }
                catch (Exception ex) { tcs.SetException(ex); }
            });
            return tcs.Task;
        }

        public Task<T> Run<T>(Func<T> f) { return Enqueue(iconQueue, f); }
        public Task<T> RunThumb<T>(Func<T> f) { return Enqueue(thumbQueue, f); }

        static string DisplayName(IShellItem item, uint sigdn)
        {
            IntPtr p;
            item.GetDisplayName(sigdn, out p);
            try { return Marshal.PtrToStringUni(p); }
            finally { Marshal.FreeCoTaskMem(p); }
        }

        /// <summary>Icon (or thumbnail) for a path / shell parsing name, as PNG or JPEG bytes. Cached.</summary>
        public byte[] Image(string parsingName, int size, bool thumbnail)
        {
            var key = (thumbnail ? "t|" : "i|") + size + "|" + parsingName;
            lock (cache)
            {
                byte[] hit;
                if (cache.TryGetValue(key, out hit)) return hit;
            }
            object o;
            SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref IID_ImageFactory, out o);
            var f = (IShellItemImageFactory)o;
            IntPtr hbm;
            try
            {
                int flags = thumbnail ? 0x1 : (0x4 | 0x1); // BIGGERSIZEOK [| ICONONLY]
                if (f.GetImage(new SIZE { cx = size, cy = size }, flags, out hbm) != 0 || hbm == IntPtr.Zero) return null;
            }
            finally { Marshal.ReleaseComObject(f); }
            byte[] bytes;
            try
            {
                bool alpha;
                using (var bmp = FromHBitmap(hbm, out alpha))
                using (var scaled = Fit(bmp, size))
                using (var ms = new MemoryStream())
                {
                    if (thumbnail && !alpha)
                    {
                        var enc = ImageCodecInfo.GetImageEncoders().First(e => e.FormatID == ImageFormat.Jpeg.Guid);
                        var ep = new EncoderParameters(1);
                        ep.Param[0] = new EncoderParameter(System.Drawing.Imaging.Encoder.Quality, 86L);
                        scaled.Save(ms, enc, ep);
                    }
                    else scaled.Save(ms, ImageFormat.Png);
                    bytes = ms.ToArray();
                }
            }
            finally { Native.DeleteObject(hbm); }
            lock (cache)
            {
                if (!cache.ContainsKey(key))
                {
                    cache[key] = bytes;
                    order.AddLast(key);
                    while (order.Count > 600) { cache.Remove(order.First.Value); order.RemoveFirst(); }
                }
            }
            return bytes;
        }

        static Bitmap FromHBitmap(IntPtr hbm, out bool hasAlpha)
        {
            var bm = new Native.BITMAP();
            Native.GetObject(hbm, Marshal.SizeOf(typeof(Native.BITMAP)), ref bm);
            int w = bm.bmWidth, h = Math.Abs(bm.bmHeight);
            var bih = new Native.BITMAPINFOHEADER { biSize = 40, biWidth = w, biHeight = -h, biPlanes = 1, biBitCount = 32 };
            var bits = new byte[w * h * 4];
            var dc = Native.GetDC(IntPtr.Zero);
            Native.GetDIBits(dc, hbm, 0, (uint)h, bits, ref bih, 0);
            Native.ReleaseDC(IntPtr.Zero, dc);
            hasAlpha = false;
            for (int i = 3; i < bits.Length; i += 4) if (bits[i] != 0) { hasAlpha = true; break; }
            if (!hasAlpha) for (int i = 3; i < bits.Length; i += 4) bits[i] = 255;
            var bmp = new Bitmap(w, h, hasAlpha ? PixelFormat.Format32bppPArgb : PixelFormat.Format32bppArgb);
            var data = bmp.LockBits(new Rectangle(0, 0, w, h), ImageLockMode.WriteOnly, bmp.PixelFormat);
            for (int y = 0; y < h; y++) Marshal.Copy(bits, y * w * 4, data.Scan0 + y * data.Stride, w * 4);
            bmp.UnlockBits(data);
            return bmp;
        }

        static Bitmap Fit(Bitmap src, int size)
        {
            double s = Math.Min(1.0, (double)size / Math.Max(src.Width, src.Height));
            int w = Math.Max(1, (int)Math.Round(src.Width * s)), h = Math.Max(1, (int)Math.Round(src.Height * s));
            var dst = new Bitmap(w, h, PixelFormat.Format32bppArgb);
            using (var g = Graphics.FromImage(dst))
            {
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.CompositingQuality = CompositingQuality.HighQuality;
                g.DrawImage(src, new Rectangle(0, 0, w, h));
            }
            return dst;
        }

        /// <summary>Display name of a shell item (e.g. "shell:AppsFolder\&lt;AUMID&gt;"), or null if it doesn't exist.</summary>
        public string NameOf(string parsingName)
        {
            try
            {
                object o;
                SHCreateItemFromParsingName(parsingName, IntPtr.Zero, ref IID_IShellItem, out o);
                var item = (IShellItem)o;
                try { return DisplayName(item, 0); }
                finally { Marshal.ReleaseComObject(item); }
            }
            catch { return null; }
        }

        /// <summary>Everything in the Start menu's "All apps" list.</summary>
        public List<object> Apps()
        {
            var list = new List<object>();
            object o;
            SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref IID_IShellItem, out o);
            var folder = (IShellItem)o;
            object eo;
            folder.BindToHandler(IntPtr.Zero, ref BHID_EnumItems, ref IID_EnumShellItems, out eo);
            var en = (IEnumShellItems)eo;
            IShellItem item; uint fetched;
            var seen = new HashSet<string>();
            while (en.Next(1, out item, out fetched) == 0 && fetched == 1)
            {
                try
                {
                    var name = DisplayName(item, 0);
                    var id = DisplayName(item, 0x80018001);
                    if (!string.IsNullOrEmpty(name) && !string.IsNullOrEmpty(id) && seen.Add(id))
                        list.Add(new Dictionary<string, object> { { "name", name }, { "id", id } });
                }
                catch { }
                finally { Marshal.ReleaseComObject(item); }
            }
            Marshal.ReleaseComObject(en);
            Marshal.ReleaseComObject(folder);
            return list.OrderBy(x => (string)((Dictionary<string, object>)x)["name"], StringComparer.CurrentCultureIgnoreCase).ToList();
        }

        /// <summary>Modern folder picker. Must run on the UI (STA) thread.</summary>
        public static string PickFolder(IntPtr owner, string initial, string title)
        {
            var dlg = (IFileOpenDialog)new FileOpenDialogCo();
            try
            {
                dlg.SetOptions(0x20 | 0x40 | 0x800);
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                if (!string.IsNullOrEmpty(initial) && Directory.Exists(initial))
                {
                    try
                    {
                        object o;
                        SHCreateItemFromParsingName(initial, IntPtr.Zero, ref IID_IShellItem, out o);
                        dlg.SetFolder((IShellItem)o);
                    }
                    catch { }
                }
                if (dlg.Show(owner) != 0) return null;
                IShellItem res;
                dlg.GetResult(out res);
                return DisplayName(res, 0x80058000);
            }
            finally { Marshal.ReleaseComObject(dlg); }
        }

        /// <summary>Multi-select picture picker. Must run on the UI (STA) thread.</summary>
        public static List<string> PickFiles(IntPtr owner, string title)
        {
            var dlg = (IFileOpenDialog)new FileOpenDialogCo();
            try
            {
                dlg.SetOptions(0x200 | 0x1000 | 0x40 | 0x800); // ALLOWMULTISELECT | FILEMUSTEXIST | FORCEFILESYSTEM | PATHMUSTEXIST
                dlg.SetFileTypes(2, new[]
                {
                    new COMDLG_FILTERSPEC { Name = "圖片", Spec = "*.jpg;*.jpeg;*.jfif;*.png;*.gif;*.webp;*.bmp;*.avif" },
                    new COMDLG_FILTERSPEC { Name = "所有檔案", Spec = "*.*" },
                });
                if (!string.IsNullOrEmpty(title)) dlg.SetTitle(title);
                if (dlg.Show(owner) != 0) return null;
                IShellItemArray arr;
                dlg.GetResults(out arr);
                uint n;
                arr.GetCount(out n);
                var list = new List<string>();
                for (uint i = 0; i < n; i++)
                {
                    IShellItem it;
                    arr.GetItemAt(i, out it);
                    list.Add(DisplayName(it, 0x80058000));
                    Marshal.ReleaseComObject(it);
                }
                Marshal.ReleaseComObject(arr);
                return list;
            }
            finally { Marshal.ReleaseComObject(dlg); }
        }
    }
}
