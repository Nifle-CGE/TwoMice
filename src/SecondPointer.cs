using System;
using System.Drawing;
using System.Windows.Forms;

namespace TwoMice
{
    enum ClickMode
    {
        /// <summary>Real clicks, or background ones while a game holds the cursor.</summary>
        Auto,
        /// <summary>Always real clicks: works almost everywhere, but the clicked window takes focus.</summary>
        Real,
        /// <summary>Messages posted to the window: never takes focus, but some programs ignore them.</summary>
        Background
    }

    /// <summary>The second mouse's cursor, and how its clicks reach the window underneath.</summary>
    sealed class SecondPointer
    {
        enum Route { None, Real, Background, Taskbar, Window }

        struct ButtonInfo { public int Down, Up, Mask; public uint Inject, Message; public int Key; }
        static readonly ButtonInfo[] Buttons = {
 
             new ButtonInfo { Down = 0x01, Up = 0x02, Mask = 1, Inject = 0x02, Message = 0x201, Key = 0x01 },
            new ButtonInfo { Down = 0x04, Up = 0x08, Mask = 2, Inject = 0x08, Message = 0x204, Key = 0x02 },
            new ButtonInfo { Down = 0x10, Up = 0x20, Mask = 4, Inject = 0x20, Message = 0x207, Key = 0x10 } };

        readonly SystemClicker clicker;
        double x, y;
        int held;
        Route route;          // chosen on press and kept until release (drag and drop)
        IntPtr routeWindow;
        WindowDrag drag;
        Point? tabs;          // pressed on browser tabs, here

        public volatile ClickMode Mode;
        /// <summary>False when it moved without the real cursor: we can't know the shape it should have.</summary>
        public volatile bool HasShape;
        public double Speed = 1;
        public Point Position => new Point((int)Math.Floor(x), (int)Math.Floor(y));

        public SecondPointer(SystemClicker c, Point start) { clicker = c; x = start.X; y = start.Y; }

        /// <summary>Places the cursor directly (used by --selftest).</summary>
        public void Place(Point p) { x = p.X; y = p.Y; }

        public void Handle(int dx, int dy, ushort flags, short data)
        {
            if (dx != 0 || dy != 0) { Move(dx * Speed, dy * Speed); Moved(); }
            foreach (var b in Buttons)
            {
                if ((flags & b.Down) != 0) Press(b);
                if ((flags & b.Up) != 0) Lift(b);
            }
            if ((flags & 0x400) != 0) Wheel(data);
        }

        void Move(double dx, double dy)
        {
            var from = Screen.FromPoint(Position).Bounds;
            x += dx; y += dy;
            foreach (var s in Screen.AllScreens) if (s.Bounds.Contains(Position)) return;
            x = Math.Min(Math.Max(x, from.Left), from.Right - 1);
            y = Math.Min(Math.Max(y, from.Top), from.Bottom - 1);
        }

        void Moved()
        {
            if (held == 0) { Hover(); return; }
            switch (route)
            {
                case Route.Real: clicker.Send(Position, 0, 0, true); break;
                case Route.Background:
                    if (tabs is Point from && Math.Abs(Position.X - from.X) + Math.Abs(Position.Y - from.Y) > 8)
                    {
                        Post(0x202, 0, from); // ends the click where it began
                        tabs = null;
                        drag = WindowDrag.Move(routeWindow, from);
                        drag.MoveTo(Position);
                        route = Route.Window;
                    }
                    else if (tabs == null) Post(0x200, KeyState());
                    break;
                case Route.Window: drag?.MoveTo(Position); break;
            }
        }

        /// <summary>
        /// Programs only react to hovering when the real cursor is there, so borrow it while the main mouse is still.
        /// </summary>
        void Hover()
        {
            bool allowed = Mode != ClickMode.Background && !SystemClicker.CursorCaptured(Position);
            if (!allowed) clicker.Return();
            HasShape = allowed && clicker.Hover(Position);
        }

        void Press(ButtonInfo b)
        {
            if (held == 0)
            {
                ChooseRoute();
                tabs = route == Route.Background && b.Mask == 1 && WindowDrag.OnTabs(routeWindow, Position) ? Position : (Point?)null;
                if (route == Route.Background && b.Mask == 1 && (drag = WindowDrag.TryStart(routeWindow, Position)) != null) { route = Route.Window; tabs = null; }
            }
            held |= b.Mask;
            switch (route)
            {
                case Route.Real: HasShape = true; clicker.Send(Position, b.Inject, 0, true); break;
                case Route.Background:
                    Post(0x200, 0);
                    Post(b.Message, KeyState());
                    break;
            }
        }

        void Lift(ButtonInfo b)
        {
            if ((held & b.Mask) == 0) return;
            held &= ~b.Mask;
            switch (route)
            {
                case Route.Real: clicker.Send(Position, b.Inject << 1, 0, held != 0); break;
                case Route.Background: Post(b.Message + 1, KeyState()); break;
                case Route.Window: if (b.Mask == 1) { drag?.End(Position); drag = null; } break;
                case Route.Taskbar: if (b.Mask <= 2) Taskbar.Click(routeWindow, Position, b.Mask == 2); break;
            }
        }

        void Wheel(short delta)
        {
            if (held == 0) ChooseRoute();
            switch (route)
            {
                case Route.Real: clicker.Send(Position, 0x800, delta, held != 0); break;
                case Route.Background:
                    // The wheel message uses screen coordinates.
                    Native.PostMessage(routeWindow, 0x20A, new IntPtr((delta << 16) | KeyState()), Pack(Position.X, Position.Y));
                    break;
            }
        }

        /// <summary>On stop: releases the buttons and gives the cursor back.</summary>
        public void Release()
        {
            drag?.Cancel(); // stopping isn't a click: leave the window where it is
            drag = null;
            foreach (var b in Buttons) Lift(b);
            clicker.Return();
        }

        void ChooseRoute()
        {
            route = Route.None;

            var p = Position;
            routeWindow = Native.WindowFromPoint(new Native.POINT { X = p.X, Y = p.Y });
            if (routeWindow == IntPtr.Zero) return;
            bool captured = SystemClicker.CursorCaptured(p);
            // The second mouse never plays: over the game that holds the cursor, its clicks are ignored.
            if (captured && Native.GetAncestor(routeWindow, 2) == Native.GetForegroundWindow())
            {
                if (ClickLog.Enabled) ClickLog.Write(p, routeWindow, Mode, "Ignored", clicker.PrimaryBusy);
                return;
            }
            // A captured cursor can't be borrowed: even in Real mode, the click would land in the game.
            bool background = captured || Mode == ClickMode.Background || Mode == ClickMode.Auto && clicker.PrimaryBusy;
            route = !background ? Route.Real : Taskbar.Owns(routeWindow) ? Route.Taskbar : Route.Background;
            if (ClickLog.Enabled) ClickLog.Write(p, routeWindow, Mode, route.ToString(), clicker.PrimaryBusy);
        }

        void Post(uint message, int keys, Point? at = null)
        {
            var p = at ?? Position;
            var c = new Native.POINT { X = p.X, Y = p.Y };
            Native.ScreenToClient(routeWindow, ref c);
            Native.PostMessage(routeWindow, message, new IntPtr(keys), Pack(c.X, c.Y));
        }

        static IntPtr Pack(int lo, int hi) => new IntPtr((hi << 16) | (lo & 0xFFFF));

        int KeyState()
        {
            int k = 0;
            foreach (var b in Buttons) if ((held & b.Mask) != 0) k |= b.Key;
            return k;
        }
    }
}
