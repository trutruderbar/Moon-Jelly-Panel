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
    /// </summary>
    static class Clip
    {
        sealed class Item { public string Text; public byte[] Png; public DateTime T; }
        static readonly object gate = new object();
        static readonly List<Item> items = new List<Item>();
        static string lastText;

        public const int Max = 20;

        public static void Record()
        {
            try
            {
                string text = null;
                byte[] png = null;
                if (Clipboard.ContainsText())
                {
                    text = Clipboard.GetText();
                    lock (gate) if (text == lastText) return;
                }
                else if (Clipboard.ContainsImage())
                {
                    using (var img = Clipboard.GetImage())
                    {
                        if (img == null) return;
                        using (var ms = new MemoryStream())
                        {
                            img.Save(ms, ImageFormat.Png);
                            png = ms.ToArray();
                        }
                    }
                }
                else return;
                lock (gate)
                {
                    if (text != null) lastText = text;
                    items.Insert(0, new Item { Text = text, Png = png, T = DateTime.Now });
                    if (items.Count > Max) items.RemoveAt(items.Count - 1);
                }
            }
            catch { /* clipboard busy — the next change will record */ }
        }

        public static void AddText(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            lock (gate)
            {
                lastText = text;
                items.Insert(0, new Item { Text = text, T = DateTime.Now });
                if (items.Count > Max) items.RemoveAt(items.Count - 1);
            }
            try { if (Clipboard.ContainsText()) { } Clipboard.SetText(text); } catch { }
        }

        public static List<object> List()
        {
            var list = new List<object>();
            lock (gate)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    var it = items[i];
                    var o = new Dictionary<string, object> { { "i", i }, { "kind", it.Png != null ? "img" : "text" }, { "t", it.T.ToString("HH:mm") } };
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

        /// <summary>把第 i 筆放回剪貼簿（必須在 STA 執行緒；貼回動作由 Bridge 負責送 Ctrl+V）。</summary>
        public static bool Put(int i)
        {
            Item it;
            lock (gate) it = i >= 0 && i < items.Count ? items[i] : null;
            if (it == null) return false;
            try
            {
                if (it.Text != null) Clipboard.SetText(it.Text);
                else using (var ms = new MemoryStream(it.Png)) Clipboard.SetImage(new Bitmap(ms));
                return true;
            }
            catch { return false; }
        }
    }
}
