using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.ComponentModel;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace TwoMice
{
    /// <summary>
    /// Tells the mice apart.
    ///
    /// A WH_MOUSE_LL hook can block an event but can't tell which mouse it came from;
    /// Raw Input knows which mouse it came from but can't block it. So we combine them:
    ///   1. the hook blocks everything not tagged Magic;
    ///   2. Raw Input still receives the event, along with the mouse's identity;
    ///   3. second mouse -> SecondInput event; any other mouse -> sent back
    ///      with SendInput and the Magic tag, which the hook lets through.
    ///
    /// Windows 11 only gives background programs about 125 Raw Input messages a second, so re-sent moves are less
    /// smooth than the real ones. While the second mouse is still, the main one's moves therefore go straight
    /// through ("direct"). If the second mouse then starts moving, the few pixels that slipped through are undone.
    /// Buttons are always checked first: a click must never land under the wrong cursor.
    /// </summary>
    sealed class MouseEngine : IDisposable
    {
        const uint Magic = 0x2D503215;
        /// <summary>Tag used by --selftest to simulate the second mouse.</summary>
        public const uint TestSecondTag = 0x7E57C355;
        const int WatchdogLimit = 200;
        public const string ActiveSignalName = @"Local\TwoMice.Active";
        /// <summary>One signal per device handle of the second mouse, so game mods know which mouse to ignore.</summary>
        public const string SecondSignalPrefix = @"Local\TwoMice.Second.";
        const int SecondIdleMs = 250;

        public delegate void SecondHandler(int dx, int dy, ushort buttons, short data);

        // These events are raised on the engine thread: handlers must return quickly.
        public event SecondHandler SecondInput;
        public event Action<string> DevicePicked;
        public event Action<string> Failed;
        /// <summary>Raised just before stopping: last chance to release buttons.</summary>
        public event Action Stopping;
        /// <summary>Lets a subscriber hold back a main mouse event (return true).</summary>
        public Func<Native.RAWINPUT, bool> HoldPrimary;

        public volatile string SecondDevice = "";
        public volatile bool SelfTest;
        volatile bool active, picking;
        public bool Active => active;
        /// <summary>Main mouse moves that went straight through, without being re-sent.</summary>
        public long Passed => Volatile.Read(ref passed);

        readonly Thread thread;
        readonly ManualResetEventSlim ready = new ManualResetEventSlim();
        readonly Dictionary<IntPtr, string> names = new Dictionary<IntPtr, string>();
        readonly Native.HookProc hookProc; // keeps the delegate alive for the GC
        Exception startError;
        ApplicationContext context;
        Control invoker;
        IntPtr hook;
        EventWaitHandle activeSignal;
        int blockedWithoutRaw;
        long blocked, passed, received; // for the log
        // Also for the log: total movement seen by the hook and by Raw Input. Without pointer acceleration, they match.
        long hookX, hookY, rawX, rawY;
        readonly List<EventWaitHandle> secondSignals = new List<EventWaitHandle>();
        bool direct;
        readonly ButtonWait buttons = new ButtonWait();
        readonly CoveredGame coveredGame = new CoveredGame();
        long lastSecond;
        int slippedX, slippedY; // moves let through since the last Raw Input message
        Native.POINT slippedFrom; // where the cursor was before them
        int heldBackX, heldBackY; // main moves blocked while waiting to know whose button was pressed

        public MouseEngine()
        {
            hookProc = OnHook;
            thread = new Thread(Run) { IsBackground = true, Name = "Mouse engine", Priority = ThreadPriority.Highest };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
            ready.Wait();
            if (startError != null) throw new InvalidOperationException(startError.Message, startError);
        }

        public void PickDevice() => picking = true;
        public void Start() => invoker.Invoke(new Action(() =>
        {
            if (active) return;
            // The hook only exists while split: when stopped, both mice are completely normal.
            hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, hookProc, Native.GetModuleHandle(null), 0);
            if (hook == IntPtr.Zero) throw new Win32Exception();
            blockedWithoutRaw = 0;
            blocked = passed = received = hookX = hookY = rawX = rawY = 0;
            // Tells companion game mods that the mice are split. Windows removes it if we crash.
            SignalSecondDevices();
            activeSignal = new EventWaitHandle(true, EventResetMode.ManualReset, ActiveSignalName);
            direct = false;
            buttons.Reset();
            lastSecond = heldBackX = heldBackY = slippedX = slippedY = 0;
            active = true;
        }));
        public void Stop() => invoker.Invoke(new Action(StopCore));

        void StopCore()
        {
            Stopping?.Invoke();
            if (active && ClickLog.Enabled) ClickLog.Note($"mouse events: {passed} passed directly, {blocked} blocked, {received} received; movement {hookX},{hookY} seen, {rawX},{rawY} received");
            active = false;
            if (hook != IntPtr.Zero) Native.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
            activeSignal?.Dispose();
            activeSignal = null;
            foreach (var s in secondSignals) s.Dispose();
            secondSignals.Clear();
        }

        void SignalSecondDevices()
        {
            foreach (var s in secondSignals) s.Dispose();
            secondSignals.Clear();
            if (SecondDevice == "") return;
            foreach (var dev in Native.Mice())
                if (IsSecond(dev)) secondSignals.Add(new EventWaitHandle(true, EventResetMode.ManualReset, SecondSignalPrefix + ((uint)dev.ToInt64()).ToString("x")));
        }

        bool IsSecond(IntPtr dev) => SecondDevice != "" && string.Equals(NameOf(dev), SecondDevice, StringComparison.OrdinalIgnoreCase);

        void Run()
        {
            RawWindow window = null;
            try
            {
                invoker = new Control();
                _ = invoker.Handle;
                window = new RawWindow(this);
                var d = new[] { new Native.RAWINPUTDEVICE {
                    UsagePage = 1, Usage = 2, Flags = Native.RIDEV_INPUTSINK | Native.RIDEV_DEVNOTIFY, Target = window.Handle } };
                if (!Native.RegisterRawInputDevices(d, 1, (uint)Marshal.SizeOf<Native.RAWINPUTDEVICE>()))
                    throw new Win32Exception();
                context = new ApplicationContext();
            }
            catch (Exception e) { startError = e; ready.Set(); return; }
            ready.Set();
            Application.Run(context);
            StopCore();
            window.DestroyHandle();
        }

        IntPtr OnHook(int code, IntPtr w, IntPtr l)
        {
            if (code < 0 || !active) return Native.CallNextHookEx(hook, code, w, l);
            var info = Marshal.PtrToStructure<Native.MSLLHOOKSTRUCT>(l);
            if ((uint)info.ExtraInfo.ToUInt64() == Magic) return Native.CallNextHookEx(hook, code, w, l);

            bool move = w.ToInt64() == 0x200;
            // Safety: if Raw Input isn't keeping up, give the mice back instead of leaving them frozen.
            if (++blockedWithoutRaw > WatchdogLimit)
            {
                active = false;
                invoker.BeginInvoke(new Action(StopCore));
                Failed?.Invoke("Windows is not reporting raw mouse input. Stopped.");
                return Native.CallNextHookEx(hook, code, w, l);
            }
            var from = default(Native.POINT);
            if (move)
            {
                Native.GetCursorPos(out from);
                hookX += info.Pt.X - from.X; hookY += info.Pt.Y - from.Y;
            }
            long now = Environment.TickCount64;
            if (direct && move && !buttons.Waiting(now))
            {
                ReleaseHeldBack(); // if the wait timed out
                if (slippedX == 0 && slippedY == 0) slippedFrom = from;
                slippedX += info.Pt.X - from.X; slippedY += info.Pt.Y - from.Y;
                passed++;
                return Native.CallNextHookEx(hook, code, w, l);
            }
            blocked++;
            if (direct && move)
            {
                heldBackX += info.Pt.X - from.X; heldBackY += info.Pt.Y - from.Y;
            }
            else if (!move) buttons.Hooked(now);
            return new IntPtr(1);
        }

        void OnRaw(IntPtr handle)
        {
            uint size = 48;
            uint n = Native.GetRawInputData(handle, Native.RID_INPUT, out var r, ref size, 24);
            if (n == uint.MaxValue || r.Type != 0 || r.ExtraInfo == Magic) return;
            blockedWithoutRaw = 0;

            if (picking && (r.ButtonFlags & 0x15) != 0) // left, right or middle pressed
            {
                string name = NameOf(r.Device);
                if (name != "") { picking = false; DevicePicked?.Invoke(name); }
                return;
            }
            if (!active) return;
            received++;
            if ((r.Flags & 1) == 0) { rawX += r.X; rawY += r.Y; }

            bool second = SelfTest
                ? r.ExtraInfo == TestSecondTag
                : IsSecond(r.Device);
            if (second) EndDirect(r);
            if (second) SecondInput?.Invoke((r.Flags & 1) == 0 ? r.X : 0, (r.Flags & 1) == 0 ? r.Y : 0, r.ButtonFlags, r.ButtonData);
            else MainInput(r);
            if (r.ButtonFlags != 0)
            {
                long now = Environment.TickCount64;
                buttons.Identified(r.ButtonFlags, now);
                if (!buttons.Waiting(now)) ReleaseHeldBack();
            }
            slippedX = slippedY = 0;
        }

        void MainInput(Native.RAWINPUT r)
        {
            if (HoldPrimary?.Invoke(r) == true) return;
            if (r.ButtonFlags != 0) r.ButtonFlags = coveredGame.Take(r.ButtonFlags, r.ButtonData);
            if (direct)
            {
                r.X = r.Y = 0; r.Flags = 0; // the move already went through
                if (r.ButtonFlags != 0) Reinject(r);
                return;
            }
            // Only once everything re-sent has arrived, or direct moves could overtake it.
            bool settled = Volatile.Read(ref inFlight) == 0;
            Reinject(r);
            direct = settled && Environment.TickCount64 - lastSecond > SecondIdleMs;
        }

        void EndDirect(in Native.RAWINPUT r)
        {
            lastSecond = Environment.TickCount64;
            if (!direct) return;
            direct = false;
            // At most what this mouse reports, and only if it did go through.
            static int Part(int slipped, int moved) => Math.Sign(slipped) == Math.Sign(moved) ? Math.Sign(moved) * Math.Min(Math.Abs(slipped), Math.Abs(moved)) : 0;
            int x = (r.Flags & 1) == 0 ? Part(slippedX, r.X) : 0, y = (r.Flags & 1) == 0 ? Part(slippedY, r.Y) : 0;
            if (x == 0 && y == 0 || SystemClicker.CursorCaptured(new System.Drawing.Point(slippedFrom.X, slippedFrom.Y))) return;
            // Raw Input can be ahead of the cursor: let the move land first, or it would undo our correction.
            var wait = System.Diagnostics.Stopwatch.StartNew();
            Native.POINT at;
            do Native.GetCursorPos(out at);
            while ((at.X != slippedFrom.X + slippedX || at.Y != slippedFrom.Y + slippedY) && wait.ElapsedMilliseconds < 2);
            // Not with SendInput: it would come too late for whoever reads the main cursor's place next.
            Native.SetCursorPos(slippedFrom.X + slippedX - x, slippedFrom.Y + slippedY - y);
        }

        /// <summary>The button is dealt with: now replay the moves that came right after it.</summary>
        void ReleaseHeldBack()
        {
            if (heldBackX != 0 || heldBackY != 0) Inject(Input(1, 0, heldBackX, heldBackY));
            heldBackX = heldBackY = 0;
        }

        string NameOf(IntPtr dev)
        {
            if (!names.TryGetValue(dev, out var name)) names[dev] = name = Native.DeviceName(dev);
            return name;
        }

        public static void Reinject(in Native.RAWINPUT r)
        {
            var list = new List<Native.INPUT>(2);
            void Add(uint flags, int data = 0, int x = 0, int y = 0) => list.Add(Input(flags, data, x, y));

            bool absolute = (r.Flags & 1) != 0;
            if (absolute || r.X != 0 || r.Y != 0)
                Add(1u | (absolute ? 0x8000u : 0) | ((r.Flags & 2) != 0 ? 0x4000u : 0), 0, r.X, r.Y);
            ushort b = r.ButtonFlags;
            for (int bit = 0; bit < 6; bit++) // left, right, middle: RI_MOUSE_x << 1 == MOUSEEVENTF_x
                if ((b & (1 << bit)) != 0) Add(2u << bit);
            if ((b & 0x40) != 0) Add(0x80, 1);
            if ((b & 0x80) != 0) Add(0x100, 1);
            if ((b & 0x100) != 0) Add(0x80, 2);
            if ((b & 0x200) != 0) Add(0x100, 2);
            if ((b & 0x400) != 0) Add(0x800, r.ButtonData);
            if ((b & 0x800) != 0) Add(0x1000, r.ButtonData);
            if (list.Count > 0) Inject(list.ToArray());
        }

        /// <summary>An event tagged Magic: the hook lets it through.</summary>
        public static Native.INPUT Input(uint flags, int data = 0, int x = 0, int y = 0) =>
            new Native.INPUT { Flags = flags, Data = data, X = x, Y = y, ExtraInfo = new UIntPtr(Magic) };

        // SendInput waits for the hook to answer. Calling it from the hook's own thread can stall both
        // until Windows' 300 ms timeout and lose clicks, so injection has its own thread.
        static readonly BlockingCollection<Action> outbox = new BlockingCollection<Action>();
        static readonly Thread sender = StartSender();

        static Thread StartSender()
        {
            var t = new Thread(() =>
            {
                Native.MagInitialize();
                foreach (var action in outbox.GetConsumingEnumerable()) { action(); Interlocked.Decrement(ref inFlight); }
                Native.MagShowSystemCursor(true);
                Native.MagUninitialize();
            }) { IsBackground = true, Name = "Injection", Priority = ThreadPriority.Highest };
            t.Start();
            return t;
        }

        public static void Inject(params Native.INPUT[] inputs) =>
            Queue(() => Native.SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Native.INPUT>()));

        /// <summary>Hides or shows the Windows cursor everywhere, in order with the injected events.</summary>
        public static void ShowRealCursor(bool visible) => Queue(() => Native.MagShowSystemCursor(visible));

        static int inFlight;
        static void Queue(Action a) { Interlocked.Increment(ref inFlight); outbox.Add(a); }

        public void Dispose()
        {
            if (!thread.IsAlive) return;
            invoker.BeginInvoke(new Action(() => context.ExitThread()));
            thread.Join(2000);
            outbox.CompleteAdding(); // the last button releases must go out before we quit
            sender.Join(1000);
        }

        sealed class RawWindow : NativeWindow
        {
            readonly MouseEngine owner;
            public RawWindow(MouseEngine o) { owner = o; CreateHandle(new CreateParams { Parent = Native.HWND_MESSAGE }); }
            protected override void WndProc(ref Message m)
            {
                if (m.Msg == Native.WM_INPUT) owner.OnRaw(m.LParam);
                else if (m.Msg == Native.WM_INPUT_DEVICE_CHANGE) { owner.names.Clear(); if (owner.active) owner.SignalSecondDevices(); }
                base.WndProc(ref m);
            }
        }
    }
}
