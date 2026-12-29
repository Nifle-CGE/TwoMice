using System;
using System.Drawing;
using System.Windows.Forms;

namespace TwoMice
{
    /// <summary>
    /// Title bars and borders ignore posted clicks, so during a game we do their job: move, resize, minimize,
    /// maximize or close the window, without taking focus away from the game. Runs on the engine thread.
    /// </summary>
    sealed class WindowDrag
    {
        const int Caption = 2, MinButton = 8, MaxButton = 9, Left = 10, BottomRight = 17, CloseButton = 20;
        const int StartPixels = 5, MinWidth = 160, MinHeight = 60;

        readonly IntPtr window;
        readonly int part;
        readonly Point start;
        readonly Timer timer;
        Rectangle area; // when the drag started
        Point now, applied;
        bool moving, maximized;
        int repeat;

        WindowDrag(IntPtr w, int hit, Point p)
        {
            window = w; part = hit; start = now = applied = p;
            maximized = Native.IsZoomed(w);
            Native.GetWindowRect(w, out var r);
            area = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            Raise(w);
            // At a steady pace: some programs can't keep up with every mouse message.
            timer = new Timer { Interval = 15 };
            timer.Tick += (s, e) => Apply();
            timer.Start();
        }

        /// <summary>Null if this isn't a title bar, one of its buttons or a border.</summary>
        public static WindowDrag TryStart(IntPtr at, Point p)
        {
            IntPtr root = Native.GetAncestor(at, 2);
            if (!Native.IsWindowEnabled(root)) return null; // a dialog is open
            int hit = HitTest(at, p);
            bool ours = hit == Caption || hit == MinButton || hit == MaxButton || hit == CloseButton || hit >= Left && hit <= BottomRight;
            return ours ? new WindowDrag(root, hit, p) : null;
        }

        /// <summary>
        /// Chromium browsers fill their title bar with tabs, which posted messages can click but not drag: there,
        /// a drag moves the window.
        /// </summary>
        public static bool OnTabs(IntPtr at, Point p)
        {
            if (at != Native.GetAncestor(at, 2) || Native.ClassName(at) != "Chrome_WidgetWin_1") return false;
            var c = new Native.POINT { X = p.X, Y = p.Y };
            Native.ScreenToClient(at, ref c);
            Native.GetDpiForMonitor(Native.MonitorFromPoint(new Native.POINT { X = p.X, Y = p.Y }, 2), 0, out uint dpi, out _);
            return c.Y < 41 * (int)dpi / 96 + (Native.IsZoomed(at) ? 8 : 0);
        }

        public static WindowDrag Move(IntPtr window, Point from) => new WindowDrag(window, Caption, from);

        static int HitTest(IntPtr w, Point p)
        {
            var at = new IntPtr((p.Y << 16) | (p.X & 0xFFFF));
            // Never wait long for a busy program: this thread drives both mice.
            return Native.SendMessageTimeout(w, 0x84, IntPtr.Zero, at, 2, 50, out var hit) == IntPtr.Zero ? 0 : (int)hit.ToInt64(); // WM_NCHITTEST
        }

        public void MoveTo(Point p) => now = p;

        public void End(Point p)
        {
            now = p;
            Apply();
            timer.Dispose();
            if (part != MinButton && part != MaxButton && part != CloseButton) return;
            // Like a real button: only if released on it.
            if (HitTest(window, p) != part) return;
            if (part == MinButton) Native.ShowWindowAsync(window, 7); // SW_SHOWMINNOACTIVE
            else Native.PostMessage(window, 0x112, new IntPtr(part == CloseButton ? 0xF060 : maximized ? 0xF120 : 0xF030), IntPtr.Zero); // WM_SYSCOMMAND
        }

        public void Cancel() => timer.Dispose();

        void Apply()
        {
            if (part != Caption && (part < Left || part > BottomRight)) return;
            int dx = now.X - start.X, dy = now.Y - start.Y;
            if (!moving)
            {
                if (Math.Abs(dx) < StartPixels && Math.Abs(dy) < StartPixels) return;
                if (maximized && part != Caption) return;
                moving = true;
                if (maximized) Restore();
            }
            else if (now == applied && repeat == 0) return;
            if (repeat > 0) repeat--;
            applied = now;

            int l = area.Left, t = area.Top, r = area.Right, b = area.Bottom;
            if (part == Caption) { l += dx; r += dx; t += dy; b += dy; }
            else
            {
                // 10 left, 11 right, 12 top, 13 top left, 14 top right, 15 bottom, 16 bottom left, 17 bottom right
                if (part == 10 || part == 13 || part == 16) l = Math.Min(l + dx, r - MinWidth);
                if (part == 11 || part == 14 || part == 17) r = Math.Max(r + dx, l + MinWidth);
                if (part >= 12 && part <= 14) t = Math.Min(t + dy, b - MinHeight);
                if (part >= 15) b = Math.Max(b + dy, t + MinHeight);
            }
            Native.SetWindowPos(window, IntPtr.Zero, l, t, r - l, b - t, 0x4 | 0x10 | 0x4000); // NOZORDER | NOACTIVATE | ASYNCWINDOWPOS
        }

        /// <summary>As Windows does: a maximized window shrinks back under the cursor when dragged.</summary>
        void Restore()
        {
            var place = new Native.WINDOWPLACEMENT { Length = System.Runtime.InteropServices.Marshal.SizeOf<Native.WINDOWPLACEMENT>() };
            Native.GetWindowPlacement(window, ref place);
            int w = place.Normal.Right - place.Normal.Left, h = place.Normal.Bottom - place.Normal.Top;
            if (w <= 0 || h <= 0) { w = area.Width * 2 / 3; h = area.Height * 2 / 3; }
            int left = start.X - (int)((long)(start.X - area.Left) * w / Math.Max(1, area.Width));
            area = new Rectangle(left, area.Top, w, h);
            Native.ShowWindowAsync(window, 4); // SW_SHOWNOACTIVATE
            repeat = 20; // the program may restore its own position a little later
        }

        /// <summary>Brings a window to the front without giving it focus.</summary>
        public static void Raise(IntPtr window)
        {
            // Windows won't raise a background window above the active one, except through "always on top".
            const uint flags = 0x1 | 0x2 | 0x10 | 0x4000; // NOSIZE | NOMOVE | NOACTIVATE | ASYNCWINDOWPOS
            bool alwaysOnTop = ((long)Native.GetWindowLongPtr(window, -20) & 0x8) != 0;
            Native.SetWindowPos(window, Native.HWND_TOPMOST, 0, 0, 0, 0, flags);
            if (!alwaysOnTop) Native.SetWindowPos(window, new IntPtr(-2), 0, 0, 0, 0, flags);
        }
    }
}
