using System;
using System.Drawing;

namespace TwoMice
{
    /// <summary>
    /// A game that locks the mouse keeps the hidden cursor on one spot of its window. If another window is put in
    /// front of that spot, Windows gives it the main mouse's clicks. This sends them to the game instead.
    /// </summary>
    sealed class CoveredGame
    {
        static readonly (int Down, int Up, uint Message, int Key, int Extra)[] Buttons = {
            (0x01, 0x02, 0x201, 0x01, 0), (0x04, 0x08, 0x204, 0x02, 0), (0x10, 0x20, 0x207, 0x10, 0),
            (0x40, 0x80, 0x20B, 0x20, 1), (0x100, 0x200, 0x20B, 0x40, 2) };
        readonly IntPtr[] pressedIn = new IntPtr[5];

        /// <summary>Delivers what belongs to a covered game, and returns the rest.</summary>
        public ushort Take(ushort flags, short data)
        {
            IntPtr game = Find(out var at);
            int rest = flags;
            for (int i = 0; i < Buttons.Length; i++)
            {
                var b = Buttons[i];
                if ((flags & b.Down) != 0 && game != IntPtr.Zero) { rest &= ~b.Down; pressedIn[i] = game; Post(game, b.Message, b.Extra << 16 | Keys(), at); }
                // A release always follows its press.
                if ((flags & b.Up) != 0 && pressedIn[i] != IntPtr.Zero)
                {
                    IntPtr to = pressedIn[i];
                    pressedIn[i] = IntPtr.Zero;
                    rest &= ~b.Up;
                    Post(to, b.Message + 1, b.Extra << 16 | Keys(), at);
                }
            }
            foreach (var (flag, message) in new[] { (0x400, 0x20Au), (0x800, 0x20Eu) })
                if ((flags & flag) != 0 && game != IntPtr.Zero)
                {
                    rest &= ~flag;
                    Native.PostMessage(game, message, new IntPtr(data << 16 | Keys()), Pack(at)); // screen coordinates
                }
            return (ushort)rest;
        }

        static IntPtr Find(out Point at)
        {
            Native.GetCursorPos(out var c);
            at = new Point(c.X, c.Y);
            Native.GetClipCursor(out var r);
            if (r.Right - r.Left > 4 || r.Bottom - r.Top > 4) return IntPtr.Zero; // not locked on one spot
            IntPtr front = Native.GetForegroundWindow();
            if (front == IntPtr.Zero || Native.GetAncestor(Native.WindowFromPoint(c), 2) == front) return IntPtr.Zero;
            Native.GetWindowRect(front, out var w);
            return Rectangle.FromLTRB(w.Left, w.Top, w.Right, w.Bottom).Contains(at) ? front : IntPtr.Zero;
        }

        int Keys()
        {
            int k = 0;
            for (int i = 0; i < Buttons.Length; i++) if (pressedIn[i] != IntPtr.Zero) k |= Buttons[i].Key;
            return k;
        }

        static void Post(IntPtr window, uint message, int keys, Point at)
        {
            var c = new Native.POINT { X = at.X, Y = at.Y };
            Native.ScreenToClient(window, ref c);
            Native.PostMessage(window, message, new IntPtr(keys), Pack(new Point(c.X, c.Y)));
        }

        static IntPtr Pack(Point p) => new IntPtr((p.Y << 16) | (p.X & 0xFFFF));
    }
}
