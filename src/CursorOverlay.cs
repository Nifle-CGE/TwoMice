using System;
using System.Diagnostics;
using System.Drawing;
using System.Windows.Forms;

namespace TwoMice
{
    /// <summary>
    /// A cursor drawn by us, animations included: the second one, with inverted colours, or the main one while
    /// the second mouse borrows the real cursor.
    /// </summary>
    sealed class CursorOverlay : Form
    {
        readonly Timer timer = new Timer { Interval = 15 };
        readonly Stopwatch clock = new Stopwatch();
        CursorImage image;
        readonly bool invert;
        IntPtr shape;
        uint dpi;
        Point tip;

        public int FrameIndex { get; private set; } = -1;
        public IntPtr Current => shape;
        public int FrameCount => image?.Frames.Count ?? 0;

        /// <summary>The shape to show; zero keeps the current one.</summary>
        public Func<IntPtr> Shape = () => CursorImage.Arrow;

        public CursorOverlay(bool invert)
        {
            this.invert = invert;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None;
            timer.Tick += (s, e) => { Sync(); StayOnTop(); };
        }

        protected override bool ShowWithoutActivation => true;

        protected override CreateParams CreateParams
        {
            get
            {
                var p = base.CreateParams;
                // TOPMOST | TRANSPARENT | TOOLWINDOW | LAYERED | NOACTIVATE
                p.ExStyle |= 0x8 | 0x20 | 0x80 | 0x80000 | 0x08000000;
                return p;
            }
        }

        public void Start(Point p) { tip = p; shape = IntPtr.Zero; Sync(); Show(); MoveTo(p); timer.Start(); }
        public void Stop() { timer.Stop(); Hide(); }

        public void MoveTo(Point p)
        {
            tip = p;
            if (image == null) return;
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, p.X - image.Hotspot.X, p.Y - image.Hotspot.Y, 0, 0,
                Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        /// <summary>The taskbar and other topmost windows can come in front of us while the mouse is still.</summary>
        void StayOnTop()
        {
            int limit = 200; // the order can change while we look
            for (var w = Native.GetWindow(Handle, 3); w != IntPtr.Zero && limit-- > 0; w = Native.GetWindow(w, 3)) // GW_HWNDPREV
            {
                if (!Native.IsWindowVisible(w) || FromHandle(w) is CursorOverlay || Native.AboveTopmost(w)) continue;
                // Only what really covers us: another app that insists on being on top would start an endless fight.
                if (!Native.GetWindowRect(w, out var r) || !Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom).IntersectsWith(Bounds)) continue;
                MoveTo(tip);
                return;
            }
        }

        void Sync()
        {
            IntPtr now = Shape();
            if (now == IntPtr.Zero) now = shape != IntPtr.Zero ? shape : CursorImage.Arrow;
            var mon = Native.MonitorFromPoint(new Native.POINT { X = tip.X, Y = tip.Y }, 2);
            if (Native.GetDpiForMonitor(mon, 0, out uint d, out _) != 0) d = 96;

            if (now != shape || d != dpi)
            {
                var next = CursorImage.Load(now, d, invert);
                if (next == null) return;
                image?.Dispose();
                image = next; shape = now; dpi = d;
                FrameIndex = -1;
                clock.Restart();
            }
            int i = image.IndexAt(clock.ElapsedMilliseconds);
            if (i == FrameIndex) return;
            FrameIndex = i;
            Present(image.Frames[i].Image);
        }

        void Present(Bitmap bmp)
        {
            IntPtr dc = Native.CreateCompatibleDC(IntPtr.Zero), h = bmp.GetHbitmap(Color.FromArgb(0)), old = Native.SelectObject(dc, h);
            var pos = new Native.POINT { X = tip.X - image.Hotspot.X, Y = tip.Y - image.Hotspot.Y };
            var size = new Native.SIZE { W = bmp.Width, H = bmp.Height };
            var src = new Native.POINT();
            var blend = new Native.BLENDFUNCTION { Alpha = 255, Format = 1 };
            Native.UpdateLayeredWindow(Handle, IntPtr.Zero, ref pos, ref size, dc, ref src, 0, ref blend, 2);
            Native.SelectObject(dc, old);
            Native.DeleteObject(h);
            Native.DeleteDC(dc);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == 0x2E0) return; // WM_DPICHANGED: Sync handles the size
            base.WndProc(ref m);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { timer.Dispose(); image?.Dispose(); }
            base.Dispose(disposing);
        }
    }
}
