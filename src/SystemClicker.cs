using System;
using System.Collections.Generic;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace TwoMice
{
    /// <summary>
    /// Windows has only one cursor, so the second mouse borrows it: to click, and to hover while the main mouse
    /// is still. Meanwhile the real cursor is hidden, both cursors are drawn by us, and the main one stays where
    /// it was. The main mouse takes the cursor back as soon as it moves; during a click, its actions
    /// are held and then replayed. Everything runs on the engine thread.
    /// </summary>
    sealed class SystemClicker
    {
        // Delay before giving the cursor back after a click: some programs read its position just after it.
        const int SettleMs = 30;
        const int MainIdleMs = 150;

        readonly List<Native.RAWINPUT> waiting = new List<Native.RAWINPUT>();
        Timer settle;
        volatile bool borrowed, shown;
        bool clicking, mainMoved;
        long lastMain, borrowedAt;
        int savedX, savedY, primaryHeld;

        /// <summary>The cursor changed hands, or the main cursor's place changed while borrowed.</summary>
        public event Action Changed;

        public bool Borrowed => borrowed;
        /// <summary>
        /// The second mouse is over something our drawn cursor can't cover, such as a window preview: the real
        /// cursor, always on top, is shown there instead, with its arrow inverted.
        /// </summary>
        public bool ShownAsReal => borrowed && shown;
        /// <summary>Borrowed long enough for the program underneath to have set its own cursor shape.</summary>
        public bool ShapeIsOurs => borrowed && Environment.TickCount64 - borrowedAt > 40;
        /// <summary>The main cursor's shape when it was borrowed.</summary>
        public IntPtr MainShape { get; private set; }
        public Point MainPosition
        {
            get
            {
                if (borrowed) return new Point(savedX, savedY);
                Native.GetCursorPos(out var c);
                return new Point(c.X, c.Y);
            }
        }

        /// <summary>The main mouse is dragging something: don't interrupt it.</summary>
        public bool PrimaryBusy => !borrowed && primaryHeld != 0;

        public bool HoldPrimary(Native.RAWINPUT r)
        {
            lastMain = Environment.TickCount64;
            for (int i = 0; i < 5; i++)
            {
                if ((r.ButtonFlags & (1 << (2 * i))) != 0) primaryHeld |= 1 << i;
                if ((r.ButtonFlags & (2 << (2 * i))) != 0) primaryHeld &= ~(1 << i);
            }
            if (!borrowed) return false;
            if (!clicking) { Return(); return false; }
            mainMoved = true;
            if ((r.Flags & 1) == 0) { savedX += r.X; savedY += r.Y; Changed?.Invoke(); }
            if (r.ButtonFlags != 0) { r.X = r.Y = 0; r.Flags = 0; waiting.Add(r); }
            return true;
        }

        /// <summary>Hovers with the real cursor, if the main mouse isn't using it.</summary>
        public bool Hover(Point p)
        {
            if (!borrowed && (primaryHeld != 0 || Environment.TickCount64 - lastMain < MainIdleMs)) return false;
            Borrow();
            MouseEngine.Inject(MoveTo(p.X, p.Y));
            ShowIfCovered(p);
            return true;
        }

        public void Send(Point p, uint flags, int data, bool keep)
        {
            settle?.Stop();
            Borrow();
            clicking = true;
            if (flags == 0) MouseEngine.Inject(MoveTo(p.X, p.Y));
            else MouseEngine.Inject(MoveTo(p.X, p.Y), MouseEngine.Input(flags, data));
            ShowIfCovered(p);
            if (keep) return;
            if (settle == null)
            {
                settle = new Timer { Interval = SettleMs };
                settle.Tick += (s, e) =>
                {
                    settle.Stop();
                    clicking = false;
                    if (mainMoved || CursorCaptured(MainPosition)) Return(); // otherwise keep hovering
                };
            }
            settle.Start();
        }

        void ShowIfCovered(Point p)
        {
            bool covered = Native.AboveTopmost(Native.WindowFromPoint(new Native.POINT { X = p.X, Y = p.Y }));
            if (covered == shown) return;
            shown = covered;
            if (covered) InvertedArrow.Show(96); // Windows scales it itself
            MouseEngine.ShowRealCursor(covered);
            if (!covered) InvertedArrow.Hide();
            Changed?.Invoke();
        }

        void Borrow()
        {
            if (borrowed) return;
            Native.GetCursorPos(out var c);
            savedX = c.X; savedY = c.Y;
            var info = new Native.CURSORINFO { Size = Marshal.SizeOf<Native.CURSORINFO>() };
            Native.GetCursorInfo(ref info);
            MainShape = info.Flags != 0 ? info.Cursor : IntPtr.Zero;
            mainMoved = false;
            borrowedAt = Environment.TickCount64;
            shown = false;
            borrowed = true;
            MouseEngine.ShowRealCursor(false);
            Changed?.Invoke();
        }

        public void Return()
        {
            settle?.Stop();
            clicking = false;
            if (!borrowed) return;
            // A game that has just captured the cursor would take this move for a camera move.
            if (!CursorCaptured(new Point(savedX, savedY))) MouseEngine.Inject(MoveTo(savedX, savedY));
            InvertedArrow.Hide();
            MouseEngine.ShowRealCursor(true);
            borrowed = false;
            foreach (var r in waiting) MouseEngine.Reinject(r);
            waiting.Clear();
            Changed?.Invoke();
        }

        /// <summary>Is a program (usually a game) keeping the cursor to itself?</summary>
        public static bool CursorCaptured(Point p)
        {
            Native.GetClipCursor(out var c);
            var clip = Rectangle.FromLTRB(c.Left, c.Top, c.Right, c.Bottom);
            if (clip.Contains(SystemInformation.VirtualScreen)) return false;
            if (!clip.Contains(p)) return true;
            var info = new Native.CURSORINFO { Size = Marshal.SizeOf<Native.CURSORINFO>() };
            return Native.GetCursorInfo(ref info) && (info.Flags == 0 || info.Cursor == IntPtr.Zero);
        }

        static Native.INPUT MoveTo(int x, int y)
        {
            var v = SystemInformation.VirtualScreen;
            x = Math.Min(Math.Max(x, v.Left), v.Right - 1) - v.Left;
            y = Math.Min(Math.Max(y, v.Top), v.Bottom - 1) - v.Top;
            int Norm(int n, int size) => (int)(((long)n * 65536 + size - 1) / size);
            return MouseEngine.Input(0x1 | 0x8000 | 0x4000, 0, Norm(x, v.Width), Norm(y, v.Height)); // MOVE|ABSOLUTE|VIRTUALDESK
        }
    }
}
