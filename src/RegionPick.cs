using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace JellyPanel
{
    /// <summary>
    /// 跨全部螢幕的框選遮罩：拖出一個範圍，放開後回報座標（虛擬螢幕實體像素）。
    /// 不搶焦點（WS_EX_NOACTIVATE）——遊戲/影片不會被打斷；框內的畫面會以原亮度透出。
    /// </summary>
    sealed class RegionPick : Form
    {
        readonly TaskCompletionSource<Rectangle?> done = new TaskCompletionSource<Rectangle?>();
        readonly Rectangle virtualScreen = SystemInformation.VirtualScreen;
        Point start;
        bool dragging;
        Button cancel;

        public RegionPick()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            Bounds = virtualScreen;
            TopMost = true;
            ShowInTaskbar = false;
            Cursor = Cursors.Cross;
            BackColor = Color.FromArgb(255, 10, 5, 18);
            Opacity = 0.45;
            Text = "JellyPanel RegionPick";

            cancel = new Button
            {
                Text = "取消",
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = Color.FromArgb(255, 255, 92, 122),
                ForeColor = Color.White,
                FlatStyle = FlatStyle.Flat,
                Font = new Font("Segoe UI", 11F, FontStyle.Bold),
                Location = new Point(virtualScreen.Right - 150, virtualScreen.Top + 16),
                Size = new Size(120, 42),
            };
            cancel.FlatAppearance.BorderSize = 0;
            cancel.Click += (s, e) => Finish(null);
            Controls.Add(cancel);
        }

        public Task<Rectangle?> PickTask { get { return done.Task; } }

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

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            UpdateRegion(Rectangle.Empty);
        }

        static Rectangle RectFrom(Point a, Point b)
        {
            return new Rectangle(Math.Min(a.X, b.X), Math.Min(a.Y, b.Y), Math.Abs(a.X - b.X), Math.Abs(a.Y - b.Y));
        }

        /// <summary>把選到的範圍從遮罩挖掉：框內看得到原畫面。</summary>
        void UpdateRegion(Rectangle sel)
        {
            var r = new Region(virtualScreen);
            if (sel.Width > 0 && sel.Height > 0) r.Exclude(sel);
            Region = r;
        }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            if (e.Button != MouseButtons.Left) return;
            dragging = true;
            start = PointToScreen(e.Location);
        }

        protected override void OnMouseMove(MouseEventArgs e)
        {
            base.OnMouseMove(e);
            if (!dragging) return;
            var sel = RectFrom(start, PointToScreen(e.Location));
            UpdateRegion(sel);
        }

        protected override void OnMouseUp(MouseEventArgs e)
        {
            base.OnMouseUp(e);
            if (!dragging || e.Button != MouseButtons.Left) return;
            dragging = false;
            var sel = RectFrom(start, PointToScreen(e.Location));
            if (sel.Width < 24 || sel.Height < 24) { Finish(null); return; }
            Finish(sel);
        }

        void Finish(Rectangle? sel)
        {
            Hide();
            UpdateRegion(Rectangle.Empty);
            done.TrySetResult(sel);
        }
    }
}
