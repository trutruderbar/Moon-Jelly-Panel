using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JellyPanel
{
    /// <summary>
    /// 跨全部螢幕的框選遮罩：拖出一個範圍，放開後回報座標（虛擬螢幕實體像素）。
    /// 不搶焦點（WS_EX_NOACTIVATE）——遊戲/影片不會被打斷。
    /// 有完整的視覺回饋：框外變暗、框內透出原畫面、亮色邊框與即時尺寸標籤。
    /// </summary>
    sealed class RegionPick : Form
    {
        readonly TaskCompletionSource<Rectangle?> done = new TaskCompletionSource<Rectangle?>();
        readonly Rectangle virtualScreen = SystemInformation.VirtualScreen;
        readonly SolidBrush dim = new SolidBrush(Color.FromArgb(45, 8, 4, 16));
        readonly SolidBrush chip = new SolidBrush(Color.FromArgb(230, 20, 8, 34));
        readonly Pen border = new Pen(Color.FromArgb(255, 255, 110, 162), 3F);
        readonly Font textFont = new Font("Segoe UI", 13F, FontStyle.Bold);
        readonly Font sizeFont = new Font("Segoe UI", 12F, FontStyle.Bold);
        Point start;
        bool dragging;
        Rectangle sel; // 相對於表單工作區（工作區左上 = 虛擬螢幕左上）
        Button cancel;

        public RegionPick()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            DoubleBuffered = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            BackColor = Color.FromArgb(255, 10, 5, 18);
            Opacity = 0.55; // 半透明：底下的畫面要看得到，才知道在框哪裡
            Text = "JellyPanel RegionPick";
            cancel = new Button
            {
                Text = "取消",
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.FromArgb(255, 255, 92, 122),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                Size = new Size(120, 42),
            };
            cancel.FlatAppearance.BorderSize = 0;
            cancel.Click += (s, e) => Finish(null);
            Controls.Add(cancel);
        }

        public Task<Rectangle?> PickTask { get { return done.Task; } }

        /// <summary>擷取用的矩形（虛擬螢幕實體座標）。</summary>
        public Rectangle CaptureRect { get { return new Rectangle(virtualScreen.X + sel.X, virtualScreen.Y + sel.Y, sel.Width, sel.Height); } }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                var cp = base.CreateParams;
                cp.ExStyle |= 0x08000000; // WS_EX_NOACTIVATE：不搶走遊戲/影片的焦點
                return cp;
            }
        }

        void Place()
        {
            cancel.Location = new Point(virtualScreen.Width - 150, 16);
            Native.SetWindowPos(Handle, IntPtr.Zero, virtualScreen.X, virtualScreen.Y, virtualScreen.Width, virtualScreen.Height, 0x0004 | 0x0010); // NOZORDER | NOACTIVATE
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Place();
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Place();
            UpdateRegion();
        }

        static Rectangle RectFrom(Point a, Point b)
        {
            return new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        /// <summary>把框內（內縮 3px 留邊框）從遮罩挖掉：框內看得到原畫面，邊框留在表單上畫亮色。</summary>
        void UpdateRegion()
        {
            var r = new Region(new Rectangle(Point.Empty, ClientSize));
            if (sel.Width > 6 && sel.Height > 6)
            {
                var inner = new Rectangle(sel.X + 3, sel.Y + 3, sel.Width - 6, sel.Height - 6);
                r.Exclude(inner);
            }
            Region = r;
        }

        protected override void OnPaintBackground(PaintEventArgs e) { }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillRectangle(dim, new Rectangle(Point.Empty, ClientSize));
            if (dragging && sel.Width > 0 && sel.Height > 0)
            {
                g.DrawRectangle(border, sel.X, sel.Y, sel.Width, sel.Height);
                var label = sel.Width + " × " + sel.Height;
                var sz = g.MeasureString(label, sizeFont);
                float ly = sel.Y - sz.Height - 12;
                if (ly < 4) ly = sel.Y + sel.Height + 12;
                float lx = Math.Max(4, Math.Min(sel.X + sel.Width - sz.Width - 16, ClientSize.Width - sz.Width - 20));
                g.FillRectangle(chip, lx, ly, sz.Width + 16, sz.Height + 10);
                g.DrawString(label, sizeFont, Brushes.White, lx + 8, ly + 5);
            }
            if (!dragging && sel.Width == 0)
            {
                var tip = "拖曳選取範圍，放開後擷取";
                var sz = g.MeasureString(tip, textFont);
                g.FillRectangle(chip, (ClientSize.Width - sz.Width) / 2 - 16, 70, sz.Width + 32, sz.Height + 16);
                g.DrawString(tip, textFont, Brushes.White, (ClientSize.Width - sz.Width) / 2, 78);
            }
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            start = new Point(e.X, e.Y);
            sel = new Rectangle(e.X, e.Y, 0, 0);
            UpdateRegion();
            Invalidate();
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            sel = RectFrom(start, new Point(e.X, e.Y));
            UpdateRegion();
            Invalidate();
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            sel = RectFrom(start, new Point(e.X, e.Y));
            if (sel.Width < 24 || sel.Height < 24) { Finish(null); return; }
            UpdateRegion();
            Invalidate();
            Finish(sel);
        }

        void Finish(Rectangle? selResult)
        {
            Hide();
            done.TrySetResult(selResult);
        }
    }
}