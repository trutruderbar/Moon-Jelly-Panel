using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Windows.Forms;

namespace JellyPanel
{
    /// <summary>
    /// 剪貼簿歷史（B1）：MainForm 收到 WM_CLIPBOARDUPDATE 就 Record()，
    /// 面板上點一筆 → 放回剪貼簿 → 把焦點還給剛剛的視窗 → 送 Ctrl+V。
    /// 大圖會先縮圖（免得記憶體暴增）、釘選的不會被淘汰、貼回時不重複記錄。
    /// </summary>
    static class Clip
    {
        sealed class Item { public readonly string Id = Guid.NewGuid().ToString("N"); public string Text; public byte[] Png; public DateTime T; public bool Pin; }
        static readonly object gate = new object();
        static readonly List<Item> items = new List<Item>();
        static bool suppress; // 放回剪貼簿時不要再記錄自己
        public static Action OnChanged;

        static void Changed()
        {
            var h = OnChanged;
            if (h != null) h();
        }

        public const int Max = 20;

        public static void Record()
        {
            if (suppress) return;
            try
            {
                string text = null;
                byte[] png = null;
                if (Clipboard.ContainsText())
                {
                    text = Clipboard.GetText();
                }
                else if (Clipboard.ContainsImage())
                {
                    using (var img = Clipboard.GetImage())
                    {
                        if (img == null) return;
                        png = Shrink(img);
                    }
                }
                else return;
                lock (gate)
                {
                    var found = text == null ? -1 : items.FindIndex(x => x.Text == text);
                    if (found == 0) return;
                    var it = found >= 0 ? items[found] : new Item { Text = text, Png = png };
                    if (found >= 0) items.RemoveAt(found);
                    it.T = DateTime.Now;
                    items.Insert(0, it);
                    Evict();
                }
                Changed();
            }
            catch { /* clipboard busy — the next change will record */ }
        }

        /// <summary>大圖縮到最長邊 1920px，避免 20 筆全螢幕截圖吃掉上百 MB。</summary>
        static byte[] Shrink(Image img)
        {
            int max = 1920;
            try
            {
                if (img.Width <= max && img.Height <= max)
                {
                    using (var ms = new MemoryStream())
                    {
                        img.Save(ms, ImageFormat.Png);
                        return ms.ToArray();
                    }
                }
                double k = (double)max / Math.Max(img.Width, img.Height);
                using (var small = new Bitmap(img, (int)(img.Width * k), (int)(img.Height * k)))
                using (var ms = new MemoryStream())
                {
                    small.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
            catch
            {
                using (var ms = new MemoryStream())
                {
                    img.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }

        /// <summary>淘汰規則：超過上限時先丟最舊的「未釘選」項目。</summary>
        static void Evict()
        {
            while (items.Count > Max)
            {
                int idx = items.FindLastIndex((x) => !x.Pin);
                if (idx < 0) return; // 全部釘選就先留著
                items.RemoveAt(idx);
            }
        }

        public static void AddText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            suppress = true;
            try { Clipboard.SetText(text); } catch { }
            finally { suppress = false; }
            lock (gate)
            {
                var found = items.FindIndex((x) => x.Text == text);
                if (found >= 0) { var it = items[found]; it.T = DateTime.Now; items.RemoveAt(found); items.Insert(0, it); }
                else { items.Insert(0, new Item { Text = text, T = DateTime.Now }); Evict(); }
            }
            Changed();
        }

        /// <summary>釘選／取消釘選：釘選的項目不會被淘汰。</summary>
        public static bool Pin(string id)
        {
            bool pin;
            lock (gate)
            {
                var it = items.Find(x => x.Id == id);
                if (it == null) return false;
                pin = it.Pin = !it.Pin;
            }
            Changed();
            return pin;
        }

        /// <summary>依固定 ID 刪除，清單重新排序不會指向另一筆。</summary>
        public static bool Delete(string id)
        {
            lock (gate)
            {
                int i = items.FindIndex(x => x.Id == id);
                if (i < 0) return false;
                items.RemoveAt(i);
            }
            Changed();
            return true;
        }

        /// <summary>清空所有未釘選的項目，回傳刪除數量。</summary>
        public static int Clear()
        {
            int n;
            lock (gate) n = items.RemoveAll((x) => !x.Pin);
            if (n > 0) Changed();
            return n;
        }

        /// <summary>把一張圖片（base64 PNG）加進歷史（給全螢幕截圖用）。</summary>
        public static void AddImage(string base64)
        {
            byte[] png = DecodePng(base64);
            if (png == null) return;
            suppress = true;
            try
            {
                using (var ms = new MemoryStream(png))
                using (var img = new Bitmap(ms))
                    Clipboard.SetImage(img);
            }
            catch { }
            finally { suppress = false; }
            lock (gate)
            {
                items.Insert(0, new Item { Png = png, T = DateTime.Now });
                Evict();
            }
            Changed();
        }

        static byte[] DecodePng(string base64)
        {
            if (string.IsNullOrEmpty(base64)) return null;
            if (base64.StartsWith("data:"))
            {
                int i = base64.IndexOf(',');
                if (i < 0) return null;
                base64 = base64.Substring(i + 1);
            }
            try { return Convert.FromBase64String(base64); } catch { return null; }
        }


        public static List<object> List()
        {
            var list = new List<object>();
            lock (gate)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    var o = new Dictionary<string, object> { { "id", it.Id }, { "kind", it.Png != null ? "img" : "text" }, { "t", it.T.ToString("HH:mm") }, { "pin", it.Pin } };
                    if (it.Text != null) o["text"] = it.Text.Length > 600 ? it.Text.Substring(0, 600) : it.Text;
                    if (it.Png != null) o["thumb"] = Thumb(it.Png);
                    list.Add(o);
                }
            }
            return list;
        }

        static string Thumb(byte[] png)
        {
            try
            {
                using (var ms = new MemoryStream(png))
                using (var img = new Bitmap(ms))
                using (var small = new Bitmap(img, new Size(120, Math.Max(1, 120 * img.Height / Math.Max(1, img.Width)))))
                using (var ms2 = new MemoryStream())
                {
                    small.Save(ms2, ImageFormat.Jpeg);
                    return Convert.ToBase64String(ms2.ToArray());
                }
            }
            catch { return null; }
        }

        /// <summary>依固定 ID 放回剪貼簿（STA）；Bridge 負責送 Ctrl+V。</summary>
        public static bool Put(string id)
        {
            Item it;
            lock (gate) it = items.Find(x => x.Id == id);
            if (it == null) return false;
            suppress = true;
            try
            {
                if (it.Text != null) Clipboard.SetText(it.Text);
                else using (var ms = new MemoryStream(it.Png))
                    using (var img = new Bitmap(ms)) Clipboard.SetImage(img);
            }
            catch { return false; }
            finally { suppress = false; }
            lock (gate)
            {
                items.Remove(it);
                items.Insert(0, it);
            }
            Changed();
            return true;
        }
    }
}
