using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace TwoMice
{
    /// <summary>Banner split in two: the user's own cursor on one side, its inverse on the other.</summary>
    sealed class Banner : Control
    {
        readonly CursorImage normal = CursorImage.LoadBigArrow(false), inverse = CursorImage.LoadBigArrow(true);

        public Banner() { DoubleBuffered = true; SetStyle(ControlStyles.Selectable, false); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            float s = DeviceDpi / 96f;
            int w = Width, h = Height, slant = (int)(26 * s);
            var right = new[] { new Point(w / 2 + slant, 0), new Point(w, 0), new Point(w, h), new Point(w / 2 - slant, h) };
            g.Clear(Color.White);
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.FillPolygon(Brushes.Black, right);

            using var font = new Font("Segoe UI Black", 23 * s, FontStyle.Bold, GraphicsUnit.Pixel);
            using var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            var strip = new RectangleF(0, h - 50 * s, w / 2f, 40 * s);
            g.DrawString("TWO", font, Brushes.Black, strip, center);
            strip.X = w / 2f;
            g.DrawString("MICE", font, Brushes.White, strip, center);

            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            Draw(g, normal, w / 4f, s);
            Draw(g, inverse, w * 3 / 4f, s);
        }

        static void Draw(Graphics g, CursorImage c, float x, float s)
        {
            if (c == null) return;
            // Centred on what is actually drawn: themes leave different margins around the arrow.
            var image = c.Frames[0].Image;
            var box = DrawnArea(image);
            if (box.IsEmpty) return;
            float zoom = Math.Min(86 * s / box.Height, 120 * s / box.Width);
            if (Math.Abs(zoom - 1) < 0.1f) zoom = 1; // pixel-perfect when close enough
            var to = new Rectangle((int)(x - box.Width * zoom / 2), (int)(62 * s - box.Height * zoom / 2), (int)Math.Round(box.Width * zoom), (int)Math.Round(box.Height * zoom));
            g.DrawImage(image, to, box, GraphicsUnit.Pixel);
        }

        static Rectangle DrawnArea(Bitmap b)
        {
            int l = b.Width, t = b.Height, r = -1, d = -1;
            for (int y = 0; y < b.Height; y++)
                for (int x = 0; x < b.Width; x++)
                    if (b.GetPixel(x, y).A > 40) { l = Math.Min(l, x); t = Math.Min(t, y); r = Math.Max(r, x); d = Math.Max(d, y); }
            return r < 0 ? Rectangle.Empty : Rectangle.FromLTRB(l, t, r + 1, d + 1);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) { normal?.Dispose(); inverse?.Dispose(); }
            base.Dispose(disposing);
        }
    }

    /// <summary>Flat slider in the theme colours. Works with the mouse and the arrow keys.</summary>
    sealed class Slider : Control
    {
        public int Min = 20, Max = 300;
        int value = 100;
        public event EventHandler Changed;

        public int Value
        {
            get => value;
            set
            {
                int v = Math.Min(Math.Max(value, Min), Max);
                if (v == this.value) return;
                this.value = v; Invalidate(); Changed?.Invoke(this, EventArgs.Empty);
            }
        }

        public Slider() { DoubleBuffered = true; TabStop = true; SetStyle(ControlStyles.Selectable | ControlStyles.ResizeRedraw, true); AccessibleRole = AccessibleRole.Slider; }

        int Knob => Height / 2;
        void Pick(int x) => Value = (int)Math.Round((Min + (double)(x - Knob) / (Width - 2 * Knob) * (Max - Min)) / 5) * 5;
        protected override void OnMouseDown(MouseEventArgs e) { Focus(); Pick(e.X); }
        protected override void OnMouseMove(MouseEventArgs e) { if (e.Button == MouseButtons.Left) Pick(e.X); }
        protected override bool IsInputKey(Keys k) => k == Keys.Left || k == Keys.Right || base.IsInputKey(k);
        protected override void OnKeyDown(KeyEventArgs e)
        { if (e.KeyCode == Keys.Left) Value -= 5; else if (e.KeyCode == Keys.Right) Value += 5; base.OnKeyDown(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            float r = Knob, x = r + (Width - 2 * r) * (value - Min) / (Max - Min), t = Math.Max(2, Height / 8f);
            using var on = new SolidBrush(ForeColor);
            using var off = new SolidBrush(Color.FromArgb(70, ForeColor));
            g.FillRectangle(off, r, r - t / 2, Width - 2 * r, t);
            g.FillRectangle(on, r, r - t / 2, x - r, t);
            float k = Focused ? r - 1 : r * 0.75f;
            g.FillEllipse(on, x - k, r - k, 2 * k, 2 * k);
        }
    }
}
