using System;
using System.Collections.Generic;
using System.Drawing;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;

namespace TwoMice
{
    /// <summary>Settings window. Black when idle, it inverts to white while both cursors are live.</summary>
    sealed class MainForm : Form
    {
        const int HotkeyId = 1;
        static readonly string[] ModeNames = { "Auto", "Real clicks", "Background" };
        static readonly string[] ModeHelp = {
            "Real clicks. Background ones during a game.",
            "Works almost everywhere. The clicked window takes focus.",
            "Never takes focus. Some apps ignore these clicks." };

        readonly Settings settings = Settings.Load();
        readonly MouseEngine engine = new MouseEngine();
        readonly CursorOverlay overlay = new CursorOverlay(true), mainOverlay = new CursorOverlay(false);
        readonly SystemClicker clicker = new SystemClicker();
        readonly Button toggle, pick;
        readonly Button[] modes = new Button[3];
        readonly Label device, help, speedText, status;
        readonly Slider speed;
        readonly List<Label> dim = new List<Label>();
        volatile SecondPointer pointer;
        int overlayPending, mainOverlayPending;

        internal MouseEngine Engine => engine;
        internal SecondPointer Pointer => pointer;
        internal CursorOverlay Overlay => overlay;
        internal CursorOverlay MainOverlay => mainOverlay;
        internal SystemClicker Clicker => clicker;

        public MainForm()
        {
            Text = "TwoMice";
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            StartPosition = FormStartPosition.CenterScreen;
            float s = DeviceDpi / 96f;
            int S(int n) => (int)(n * s);
            Font F(string name, int px, FontStyle st = FontStyle.Regular) => new Font(name, px * s, st, GraphicsUnit.Pixel);
            Font = F("Segoe UI", 14);
            ClientSize = new Size(S(420), S(560));

            T Put<T>(T c, int x, int y, int w, int h) where T : Control { c.SetBounds(S(x), S(y), S(w), S(h)); Controls.Add(c); return c; }
            Button Btn(string t) => new Button { Text = t, FlatStyle = FlatStyle.Flat, UseVisualStyleBackColor = false };
            Label Head(string t, int y) => Put(new Label { Text = t, Font = F("Segoe UI", 14, FontStyle.Bold) }, 24, y, 250, 22);
            Label Note(int x, int y, int w) { var l = Put(new Label(), x, y, w, 22); dim.Add(l); return l; }

            Put(new Banner(), 0, 0, 420, 170);
            toggle = Put(Btn(""), 24, 190, 372, 64);
            toggle.Font = F("Segoe UI Black", 20, FontStyle.Bold);
            status = Note(24, 262, 372);

            Head("Second mouse", 300);
            pick = Put(Btn("Choose"), 296, 300, 100, 34);
            device = Note(24, 322, 260);

            Head("Its clicks", 362);
            for (int i = 0; i < 3; i++)
            {
                int n = i;
                modes[i] = Put(Btn(ModeNames[i]), 24 + i * 124, 388, 124, 34);
                modes[i].Click += (o, e) => SetMode((ClickMode)n);
            }
            help = Note(24, 428, 380);

            Head("Cursor speed", 470);
            speedText = Put(new Label { TextAlign = ContentAlignment.TopRight }, 296, 470, 100, 22);
            speed = Put(new Slider { AccessibleName = "Cursor speed" }, 24, 500, 372, 24);
            speed.Value = settings.SpeedPercent;

            pick.Click += (o, e) => { device.Text = "Click with that mouse now…"; engine.PickDevice(); };
            toggle.Click += (o, e) => Toggle();
            speed.Changed += (o, e) =>
            {
                settings.SpeedPercent = speed.Value;
                speedText.Text = speed.Value + "%";
                if (pointer != null) pointer.Speed = speed.Value / 100.0;
            };

            engine.SecondDevice = settings.SecondDevice;
            engine.DevicePicked += name => BeginInvoke(new Action(() =>
            {
                settings.SecondDevice = engine.SecondDevice = name;
                settings.Save();
                UpdateUi();
            }));
            engine.Failed += msg => BeginInvoke(new Action(() => { StopSplit(); status.Text = msg; }));
            engine.SecondInput += OnSecondInput;
            engine.HoldPrimary = clicker.HoldPrimary;
            clicker.Changed += () => // engine thread
            {
                if (Interlocked.Exchange(ref mainOverlayPending, 1) == 0) BeginInvoke(new Action(SyncMainOverlay));
            };
            overlay.Shape = SecondShape;
            mainOverlay.Shape = () => clicker.MainShape;
            engine.Stopping += () => pointer?.Release();
            UpdateUi();
        }

        /// <summary>While the second mouse has the real cursor, a copy stands in for the main one.</summary>
        void SyncMainOverlay()
        {
            Interlocked.Exchange(ref mainOverlayPending, 0);
            if (!clicker.Borrowed || clicker.MainShape == IntPtr.Zero) mainOverlay.Stop();
            else if (mainOverlay.Visible) mainOverlay.MoveTo(clicker.MainPosition);
            else mainOverlay.Start(clicker.MainPosition);

            if (!engine.Active || pointer == null) return;
            if (clicker.ShownAsReal) overlay.Stop();
            else if (!overlay.Visible) overlay.Start(pointer.Position);
        }

        /// <summary>Each cursor has its own shape: the second one's is read while it has the real cursor.</summary>
        IntPtr SecondShape()
        {
            if (pointer?.HasShape != true) return CursorImage.Arrow;
            if (!clicker.ShapeIsOurs) return IntPtr.Zero;
            var info = new Native.CURSORINFO { Size = System.Runtime.InteropServices.Marshal.SizeOf<Native.CURSORINFO>() };
            return Native.GetCursorInfo(ref info) && info.Flags != 0 ? info.Cursor : IntPtr.Zero;
        }

        void OnSecondInput(int dx, int dy, ushort buttons, short data) // engine thread
        {
            var p = pointer;
            if (p == null) return;
            p.Handle(dx, dy, buttons, data);
            // At most one cursor move pending at a time.
            if (Interlocked.Exchange(ref overlayPending, 1) == 0)
                BeginInvoke(new Action(() =>
                {
                    Interlocked.Exchange(ref overlayPending, 0);
                    if (engine.Active && pointer != null) overlay.MoveTo(pointer.Position);
                }));
        }

        internal void Toggle()
        {
            if (engine.Active) { StopSplit(); return; }
            if (engine.SecondDevice == "" && !engine.SelfTest) { UpdateUi(); return; }
            Native.GetCursorPos(out var c);
            pointer = new SecondPointer(clicker, new Point(c.X, c.Y)) { Speed = speed.Value / 100.0, Mode = settings.Mode };
            try { engine.Start(); }
            catch (Exception ex) { pointer = null; status.Text = ex.Message; return; }
            overlay.Start(pointer.Position);
            UpdateUi();
        }

        internal void SetMode(ClickMode m)
        {
            settings.Mode = m;
            if (pointer != null) pointer.Mode = m;
            UpdateUi();
        }

        void StopSplit()
        {
            engine.Stop();
            pointer = null;
            overlay.Stop();
            UpdateUi();
        }

        void UpdateUi()
        {
            bool on = engine.Active, ready = settings.SecondDevice != "" || engine.SelfTest;
            Color back = on ? Color.White : Color.Black, fore = on ? Color.Black : Color.White;
            Color soft = on ? Color.FromArgb(90, 90, 90) : Color.FromArgb(170, 170, 170);
            BackColor = back;
            ForeColor = fore;
            foreach (var l in dim) l.ForeColor = soft;
            void Paint(Button b, bool filled)
            {
                b.BackColor = filled ? fore : back;
                b.ForeColor = filled ? back : fore;
                b.FlatAppearance.BorderColor = fore;
                b.FlatAppearance.MouseOverBackColor = b.FlatAppearance.MouseDownBackColor =
                    filled ? soft : on ? Color.FromArgb(225, 225, 225) : Color.FromArgb(45, 45, 45);
            }
            Paint(toggle, true);
            Paint(pick, false);
            for (int i = 0; i < 3; i++) Paint(modes[i], i == (int)settings.Mode);

            var id = Regex.Match(settings.SecondDevice, "VID_([0-9A-F]{4})&PID_([0-9A-F]{4})", RegexOptions.IgnoreCase);
            device.Text = settings.SecondDevice == "" ? "None yet" : id.Success ? "Device " + id.Groups[1].Value + ":" + id.Groups[2].Value : "Chosen";
            pick.Enabled = !on;
            toggle.Text = on ? "BACK TO ONE" : "SPLIT THE CURSOR";
            status.Text = on ? "Two mice, two cursors. F9 to stop." : ready ? "Ready. Press F9 from anywhere." : "Choose your second mouse first.";
            help.Text = ModeHelp[(int)settings.Mode];
            speedText.Text = speed.Value + "%";
            Invalidate(true);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            if (!Native.RegisterHotKey(Handle, HotkeyId, 0x4000, (uint)Keys.F9))
                status.Text = "Another app uses F9: use the button instead.";
        }

        protected override void OnHandleDestroyed(EventArgs e) { Native.UnregisterHotKey(Handle, HotkeyId); base.OnHandleDestroyed(e); }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_HOTKEY) Toggle();
            base.WndProc(ref m);
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            engine.Dispose();
            if (!engine.SelfTest) settings.Save();
            overlay.Dispose();
            mainOverlay.Dispose();
            base.OnFormClosed(e);
        }
    }
}
