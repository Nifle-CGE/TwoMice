using System;
using System.Drawing;
using System.IO;
using System.Threading;

namespace TwoMice
{
    /// <summary>
    /// Inverts the real Windows arrow while the second mouse is over something only the real cursor can cover.
    /// Nothing is saved in the user's settings: Windows reloads their theme when we are done, and if TwoMice was
    /// killed in the middle, the next start repairs it.
    /// </summary>
    static class InvertedArrow
    {
        const uint ArrowId = 32512;
        const int ReloadDelayMs = 1000;

        /// <summary>Held while the arrow is being read or replaced.</summary>
        public static readonly object Gate = new object();
        static readonly Timer reload = new Timer(_ => Reload());
        static IntPtr original;
        static bool dirty;

        static string Marker => Path.Combine(Settings.Folder, "arrow-inverted");
        public static bool On { get; private set; }

        /// <summary>What to read for this cursor: the user's own arrow, even while it is replaced.</summary>
        public static IntPtr Unswapped(IntPtr cursor) => On && cursor == CursorImage.Arrow ? original : cursor;

        /// <summary>Repairs the arrow if TwoMice was killed while it was inverted.</summary>
        public static void Repair()
        {
            AppDomain.CurrentDomain.ProcessExit += (s, e) => { Hide(); Reload(); };
            if (File.Exists(Marker)) { dirty = true; Reload(); }
        }

        public static void Show(uint dpi)
        {
            // Called for each mouse message: never wait for a theme reload.
            if (On || !Monitor.TryEnter(Gate)) return;
            try
            {
                using var image = CursorImage.Load(CursorImage.Arrow, dpi, true);
                IntPtr copy = Native.CopyIcon(CursorImage.Arrow), inverted = image == null ? IntPtr.Zero : ToCursor(image);
                if (copy == IntPtr.Zero || inverted == IntPtr.Zero) return;
                if (!dirty) ThreadPool.QueueUserWorkItem(_ => Mark());
                dirty = true;
                reload.Change(Timeout.Infinite, Timeout.Infinite);
                if (!Native.SetSystemCursor(inverted, ArrowId)) { Native.DestroyCursor(copy); return; } // it owns "inverted" now
                original = copy;
                On = true;
            }
            finally { Monitor.Exit(Gate); }
        }

        public static void Hide()
        {
            if (!On) return;
            lock (Gate)
            {
                if (!On) return;
                Native.SetSystemCursor(original, ArrowId); // at once; the theme's other sizes follow
                On = false;
                original = IntPtr.Zero;
                reload.Change(ReloadDelayMs, Timeout.Infinite);
            }
        }

        static void Mark()
        {
            lock (Gate)
                try { if (dirty) { Directory.CreateDirectory(Settings.Folder); File.WriteAllText(Marker, ""); } }
                catch (Exception) { } // only needed after a crash
        }

        static void Reload()
        {
            lock (Gate)
            {
                if (On || !dirty) return;
                Native.SystemParametersInfo(0x57, 0, IntPtr.Zero, 0); // SPI_SETCURSORS: reload the user's theme
                dirty = false;
                try { File.Delete(Marker); } catch (Exception) { }
            }
        }

        static IntPtr ToCursor(CursorImage image)
        {
            var b = image.Frames[0].Image;
            var info = new Native.ICONINFO { HotX = image.Hotspot.X, HotY = image.Hotspot.Y, Color = b.GetHbitmap(Color.FromArgb(0)) };
            info.Mask = Native.CreateBitmap(b.Width, b.Height, 1, 1, new byte[(b.Width + 15) / 16 * 2 * b.Height]);
            IntPtr cursor = Native.CreateIconIndirect(ref info);
            Native.DeleteObject(info.Color);
            Native.DeleteObject(info.Mask);
            return cursor;
        }
    }
}
