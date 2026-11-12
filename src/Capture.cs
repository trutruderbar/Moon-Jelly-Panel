using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using Windows.Globalization;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage.Streams;

namespace JellyPanel
{
    /// <summary>螢幕截圖（B2）與 OCR 擷取文字（B3）：擷取面板所在螢幕、辨識圖裡的文字。</summary>
    static class ScreenCap
    {
        /// <summary>擷取指定的螢幕，回傳 PNG。</summary>
        public static byte[] Shot(System.Drawing.Rectangle bounds)
        {
            using (var bmp = new Bitmap(bounds.Width, bounds.Height))
            {
                using (var g = Graphics.FromImage(bmp))
                    g.CopyFromScreen(bounds.X, bounds.Y, 0, 0, bounds.Size);
                using (var ms = new MemoryStream())
                {
                    bmp.Save(ms, ImageFormat.Png);
                    return ms.ToArray();
                }
            }
        }

        static async Task<SoftwareBitmap> Decode(byte[] png)
        {
            var stream = new InMemoryRandomAccessStream();
            using (var w = stream.GetOutputStreamAt(0))
            {
                var writer = new DataWriter(w);
                writer.WriteBytes(png);
                await WinRt.AsTask(writer.StoreAsync());
                await WinRt.AsTask(writer.FlushAsync());
            }
            var dec = await WinRt.AsTask(BitmapDecoder.CreateAsync(stream));
            return await WinRt.AsTask(dec.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied));
        }

        public static async Task<string> Ocr(byte[] png)
        {
            OcrEngine engine = OcrEngine.TryCreateFromUserProfileLanguages();
            if (engine == null)
                foreach (var tag in new[] { "zh-Hant", "zh-Hans", "en-US" })
                {
                    try { engine = OcrEngine.TryCreateFromLanguage(new Language(tag)); } catch { }
                    if (engine != null) break;
                }
            if (engine == null) throw new InvalidOperationException("此系統沒有可用的 OCR 語言");
            var bmp = await Decode(png);
            var res = await WinRt.AsTask(engine.RecognizeAsync(bmp));
            var sb = new StringBuilder();
            foreach (var line in res.Lines) sb.AppendLine(line.Text);
            return sb.ToString().TrimEnd();
        }
    }
}
