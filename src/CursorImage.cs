using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace TwoMice
{
    /// <summary>Every frame of a Windows cursor (just one if it isn't animated), with or without inverted colours.</summary>
    sealed class CursorImage : IDisposable
    {
        public sealed class Frame { public Bitmap Image; public int DurationMs; }

        public readonly List<Frame> Frames = new List<Frame>();
        public Point Hotspot { get; private set; }
        public int TotalMs { get; private set; }

        public static readonly IntPtr Arrow = Native.LoadCursor(IntPtr.Zero, new IntPtr(32512));

        /// <summary>
        /// The user's own arrow at 128 px, from their cursor theme: sharp when shown big. Falls back to the normal one.
        /// </summary>
        public static CursorImage LoadBigArrow(bool invert)
        {
            using var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Control Panel\Cursors");
            string file = key?.GetValue("Arrow") as string;
            if (string.IsNullOrEmpty(file)) file = Environment.ExpandEnvironmentVariables(@"%SystemRoot%\Cursors\aero_arrow.cur");
            IntPtr big = Native.LoadImage(IntPtr.Zero, file, 2, 128, 128, 0x10); // IMAGE_CURSOR, LR_LOADFROMFILE
            if (big == IntPtr.Zero) return Load(Arrow, 96, invert);
            try { return Load(big, 96, invert); }
            finally { Native.DestroyCursor(big); }
        }

        /// <summary>Returns null if the cursor is gone (the program that created it may have closed).</summary>
        public static CursorImage Load(IntPtr cursor, uint dpi, bool invert)
        {
            lock (InvertedArrow.Gate) return LoadNow(InvertedArrow.Unswapped(cursor), dpi, invert);
        }

        static CursorImage LoadNow(IntPtr cursor, uint dpi, bool invert)
        {
            if (!Native.GetIconInfo(cursor, out var info)) return null;
            bool hasColor = info.Color != IntPtr.Zero;
            Native.GetObject(hasColor ? info.Color : info.Mask, Marshal.SizeOf<Native.BITMAP>(), out var bm);
            Free(info);
            int w = bm.Width, h = hasColor ? bm.Height : bm.Height / 2; // monochrome: two stacked masks
            if (w <= 0 || h <= 0) return null;

            // Windows scales standard 32 px cursors to the monitor; larger ones are already scaled.
            double scale = w <= 32 ? Math.Max(1, dpi / 96.0) : 1;
            int sw = (int)Math.Round(w * scale), sh = (int)Math.Round(h * scale);
            var result = new CursorImage { Hotspot = new Point((int)(info.HotX * scale), (int)(info.HotY * scale)) };

            uint steps = 1;
            try { if (Native.GetCursorFrameInfo(cursor, IntPtr.Zero, 0, out _, out steps) == IntPtr.Zero || steps == 0 || steps > 512) steps = 1; }
            catch (EntryPointNotFoundException) { steps = 1; }
            for (int i = 0; i < steps; i++)
            {
                uint jiffies = 6;
                IntPtr frame = steps > 1 ? Native.GetCursorFrameInfo(cursor, IntPtr.Zero, i, out jiffies, out _) : cursor;
                int ms = Math.Max(16, (int)(jiffies * 1000 / 60));
                result.Frames.Add(new Frame { Image = Render(frame != IntPtr.Zero ? frame : cursor, sw, sh, invert), DurationMs = ms });
                result.TotalMs += ms;
            }
            return result;
        }

        public int IndexAt(long elapsedMs)
        {
            if (Frames.Count == 1) return 0;
            long t = elapsedMs % TotalMs;
            for (int i = 0; i < Frames.Count; i++) { t -= Frames[i].DurationMs; if (t < 0) return i; }
            return 0;
        }

        /// <summary>
        /// Reads the cursor's own pixels, with their exact transparency: DrawIconEx makes soft edges opaque.
        /// </summary>
        static Bitmap Render(IntPtr cursor, int w, int h, bool invert)
        {
            if (!Native.GetIconInfo(cursor, out var info)) return new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            int[] color, mask;
            int cw, ch;
            try
            {
                mask = Pixels(info.Mask, out cw, out ch);
                color = info.Color != IntPtr.Zero ? Pixels(info.Color, out cw, out ch) : null;
            }
            finally { Free(info); }
            if (color == null) ch /= 2; // monochrome: the lower half of the mask holds the colours

            var px = new int[cw * ch];
            var flips = new bool[px.Length];
            bool soft = color != null && Array.Exists(color, p => (p >> 24 & 255) != 0);
            for (int i = 0; i < px.Length; i++)
            {
                int rgb = (color != null ? color[i] : mask[px.Length + i]) & 0xFFFFFF;
                int alpha = 255;
                if (soft) alpha = color[i] >> 24 & 255;
                else if ((mask[i] & 0xFFFFFF) != 0)
                {
                    flips[i] = rgb != 0; // pixel that inverts the screen (text cursor)
                    continue;
                }
                px[i] = Premultiply(invert ? Invert(rgb, alpha) : rgb, alpha);
            }

            // Those pixels have no colour of their own: white with a black outline (or the reverse) is readable anywhere.
            int fill = invert ? -1 : unchecked((int)0xFF000000), edge = invert ? unchecked((int)0xFF000000) : -1;
            for (int i = 0; i < px.Length; i++)
            {
                if (flips[i]) { px[i] = fill; continue; }
                if ((px[i] >> 24 & 255) != 0) continue;
                int x = i % cw, y = i / cw;
                for (int dy = -1; dy <= 1; dy++)
                    for (int dx = -1; dx <= 1; dx++)
                        if (x + dx >= 0 && x + dx < cw && y + dy >= 0 && y + dy < ch && flips[(y + dy) * cw + x + dx]) px[i] = edge;
            }

            var bmp = new Bitmap(cw, ch, PixelFormat.Format32bppPArgb);
            var d = bmp.LockBits(new Rectangle(0, 0, cw, ch), ImageLockMode.WriteOnly, PixelFormat.Format32bppPArgb);
            Marshal.Copy(px, 0, d.Scan0, px.Length);
            bmp.UnlockBits(d);
            if (cw == w && ch == h) return bmp;

            var scaled = new Bitmap(w, h, PixelFormat.Format32bppPArgb);
            using (bmp)
            using (var g = Graphics.FromImage(scaled))
            using (var clamp = new ImageAttributes())
            {
                clamp.SetWrapMode(System.Drawing.Drawing2D.WrapMode.TileFlipXY); // no dark fringe on the borders
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.PixelOffsetMode = System.Drawing.Drawing2D.PixelOffsetMode.HighQuality;
                g.DrawImage(bmp, new Rectangle(0, 0, w, h), 0, 0, cw, ch, GraphicsUnit.Pixel, clamp);
            }
            return scaled;
        }

        /// <summary>Faint dark pixels are a shadow: inverted, they would glow around the cursor.</summary>
        static int Invert(int rgb, int alpha)
        {
            int brightest = Math.Max(rgb >> 16 & 255, Math.Max(rgb >> 8 & 255, rgb & 255));
            return alpha < 160 && brightest < 64 ? rgb : rgb ^ 0xFFFFFF;
        }

        static int Premultiply(int rgb, int a)
        {
            int C(int shift) => ((rgb >> shift & 255) * a + 127) / 255 << shift;
            return a << 24 | C(16) | C(8) | C(0);
        }

        static int[] Pixels(IntPtr bitmap, out int w, out int h)
        {
            Native.GetObject(bitmap, Marshal.SizeOf<Native.BITMAP>(), out var bm);
            w = bm.Width; h = bm.Height;
            var px = new int[w * h];
            var info = new Native.BITMAPINFO { Size = 40, Width = w, Height = -h, Planes = 1, BitCount = 32 };
            IntPtr dc = Native.CreateCompatibleDC(IntPtr.Zero);
            Native.GetDIBits(dc, bitmap, 0, (uint)h, px, ref info, 0);
            Native.DeleteDC(dc);
            return px;
        }

        static void Free(Native.ICONINFO info)
        {
            Native.DeleteObject(info.Mask);
            if (info.Color != IntPtr.Zero) Native.DeleteObject(info.Color);
        }

        public void Dispose() { foreach (var f in Frames) f.Image.Dispose(); }
    }
}
