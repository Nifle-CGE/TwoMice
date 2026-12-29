using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace TwoMice
{
    /// <summary>
    /// TwoMice.exe --selftest report.txt: end-to-end test with mice simulated through SendInput.
    /// Clicks go to a target window opened in another process. Hands off the mice (~10 s).
    /// </summary>
    static class SelfTest
    {
        public const string TargetAppId = "TwoMice.SelfTestTarget";

        /// <summary>Target window: writes whatever it receives in its title.</summary>
        public sealed class Target : Form
        {
            public Target()
            {
                Text = "target";
                TopMost = true;
                StartPosition = FormStartPosition.Manual;
                var a = Screen.PrimaryScreen.WorkingArea;
                Bounds = new Rectangle(a.Right - 520, a.Bottom - 520, 500, 500);
            }
            protected override bool ShowWithoutActivation => true;
            protected override void OnMouseMove(MouseEventArgs e)
            {
                Cursor = e.X < 80 && e.Y < 80 ? Cursors.IBeam : Cursors.Default;
                if (e.Button == MouseButtons.None && Text == "target") Text = "hover";
            }
            protected override void OnMouseDown(MouseEventArgs e) => Text = $"down {e.X} {e.Y} {e.Button}";
            protected override void OnMouseUp(MouseEventArgs e) => Text += $" up {e.X} {e.Y}";
            protected override void OnMouseWheel(MouseEventArgs e) => Text = "wheel " + e.Delta;
        }

        public static int Run(MainForm form, string reportPath)
        {
            var log = new StringBuilder();
            int failures = 0;
            void Check(string name, bool ok, string detail)
            { if (!ok) failures++; log.AppendLine($"{(ok ? "OK  " : "FAIL")} {name} ({detail})"); }

            form.Engine.SelfTest = true;
            form.Shown += async (s, e) =>
            {
                Process target = null;
                try
                {
                    SaveCursorSheet(Path.ChangeExtension(reportPath, ".cursors.png"));
                    target = Process.Start(Process.GetCurrentProcess().MainModule.FileName, "--testtarget");
                    for (int i = 0; i < 50 && target.MainWindowHandle == IntPtr.Zero; i++) { await Task.Delay(100); target.Refresh(); }
                    IntPtr win = target.MainWindowHandle;
                    if (win == IntPtr.Zero) throw new Exception("target window did not open");

                    // A real click (before splitting) gives focus to our window, which stands in for the game.
                    form.TopMost = true;
                    form.Location = new Point(200, 200);
                    Cursor.Position = form.PointToScreen(new Point(form.ClientSize.Width - 4, form.ClientSize.Height - 4));
                    Send(2, 0, 0, 0);
                    Send(4, 0, 0, 0);
                    await Task.Delay(400);
                    IntPtr focus = Native.GetForegroundWindow();
                    Check("stand-in game window has focus", focus == form.Handle, Native.Title(focus));
                    Shoot(form, Path.ChangeExtension(reportPath, ".off.png"));
                    form.SetMode(ClickMode.Auto);
                    form.Toggle();
                    form.Refresh();
                    Shoot(form, Path.ChangeExtension(reportPath, ".on.png"));

                    var corner = new Native.POINT();
                    Native.ScreenToClient(win, ref corner);
                    string Rel(Point p) => $"{p.X + corner.X} {p.Y + corner.Y}";
                    form.Pointer.Place(new Point(250 - corner.X, 250 - corner.Y));
                    // Never click anywhere but the target window.
                    void Guard()
                    {
                        var p = form.Pointer.Position;
                        var w = Native.GetAncestor(Native.WindowFromPoint(new Native.POINT { X = p.X, Y = p.Y }), 2);
                        if (w != win) throw new Exception("target covered by: " + Native.Title(w));
                    }

                    Point before = Cursor.Position;
                    Point start = form.Pointer.Position;
                    await Moves(20, -5, -3, MouseEngine.TestSecondTag);
                    await Task.Delay(150);
                    Point end = form.Pointer.Position;
                    Check("second mouse moves the second cursor", end == new Point(start.X - 100, start.Y - 60), $"{start} -> {end}");
                    Check("second mouse leaves the main cursor alone", form.Clicker.MainPosition == before && form.MainOverlay.Visible, $"{before} -> {form.Clicker.MainPosition}");
                    Check("second mouse hovers with the real cursor", Cursor.Position == end && Native.Title(win).StartsWith("hover"), $"{Cursor.Position}, {Native.Title(win)}");

                    await Moves(10, -5, 0, 0);
                    await Task.Delay(100);
                    Check("main mouse takes the real cursor back", !form.Clicker.Borrowed && !form.MainOverlay.Visible, "borrowed: " + form.Clicker.Borrowed);
                    Check("main mouse moves the Windows cursor", before.X - Cursor.Position.X > 10 && Cursor.Position.Y == before.Y, $"{before} -> {Cursor.Position}");
                    Check("main mouse leaves the second cursor alone", form.Pointer.Position == end, form.Pointer.Position.ToString());

                    // Both moving at once: the main mouse has priority, and neither drags the other along.
                    // The pause matters: Windows loses simulated moves sent at the very moment we re-send others.
                    before = Cursor.Position;
                    for (int i = 0; i < 20; i++) { Send(1, 2, 0, 0); System.Threading.Thread.Sleep(2); Send(1, 0, 2, MouseEngine.TestSecondTag); await Task.Delay(5); }
                    await Task.Delay(50);
                    Check("both mice at once", form.Pointer.Position == new Point(end.X, end.Y + 40) && Cursor.Position == new Point(before.X + 40, before.Y), $"second {form.Pointer.Position}, main {before} -> {Cursor.Position}");

                    // Once the second mouse is still, the main one's moves go straight through, at the mouse's full rate.
                    await Task.Delay(300);
                    before = Cursor.Position;
                    long passed = form.Engine.Passed;
                    await Moves(60, 1, 0, 0);
                    await Task.Delay(50);
                    passed = form.Engine.Passed - passed;
                    Check("main mouse goes straight through", passed >= 50 && Cursor.Position == new Point(before.X + 60, before.Y), $"{passed} of 60 moves, {before} -> {Cursor.Position}");
                    // Clicks in between, on our own window: the main mouse must never stay frozen after one.
                    int frozen = 0;
                    Cursor.Position = form.PointToScreen(new Point(60, 40));
                    for (int i = 0; i < 60; i++)
                    {
                        Send(2, 0, 0, 0);
                        Send(4, 0, 0, 0);
                        await Task.Delay(15);
                        int x = Cursor.Position.X;
                        await Moves(2, i % 2 == 0 ? 3 : -3, 0, 0);
                        await Task.Delay(10);
                        if (Cursor.Position.X == x) frozen++;
                    }
                    Check("main mouse never freezes after a click", frozen == 0, $"{frozen} of 60 clicks");
                    Cursor.Position = new Point(before.X + 60, before.Y);
                    await Task.Delay(50);
                    before = Cursor.Position;
                    start = form.Pointer.Position;
                    await Moves(1, 7, 5, MouseEngine.TestSecondTag);
                    await Task.Delay(100);
                    Check("second mouse's first move is not left on the main cursor", form.Clicker.MainPosition == before && form.Pointer.Position == new Point(start.X + 7, start.Y + 5), $"main {before} -> {form.Clicker.MainPosition}, second {start} -> {form.Pointer.Position}");

                    // Separate shapes: main cursor on an animated one, second cursor on a plain arrow, then on text.
                    foreach (Control c in form.Controls) c.Cursor = Cursors.WaitCursor;
                    Cursor.Position = form.PointToScreen(new Point(form.ClientSize.Width / 2, 40));
                    await Moves(2, 1, 0, 0);
                    await Task.Delay(300);
                    await Moves(2, 1, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(200);
                    Check("main busy, second on an arrow", form.MainOverlay.FrameCount > 1 && form.Overlay.Current == CursorImage.Arrow, $"main has {form.MainOverlay.FrameCount} frames, second {form.Overlay.FrameCount}");
                    Point plain = form.Pointer.Position;
                    form.Pointer.Place(new Point(40 - corner.X, 40 - corner.Y)); // text area of the target
                    await Moves(2, 1, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(200);
                    Check("main busy, second on text", form.Overlay.Current == Native.LoadCursor(IntPtr.Zero, new IntPtr(32513)), form.Overlay.Current.ToString());

                    // The second cursor plays animations too.
                    form.Pointer.Place(form.PointToScreen(new Point(form.ClientSize.Width / 2, 60)));
                    await Moves(2, 1, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(100);
                    var seen = new HashSet<int>();
                    for (int i = 0; i < 80; i++) { await Task.Delay(10); seen.Add(form.Overlay.FrameIndex); }
                    Check("second cursor plays the animation", form.Overlay.FrameCount > 1 && seen.Count > 3, $"{seen.Count} of {form.Overlay.FrameCount} frames seen in 0.8 s");
                    foreach (Control c in form.Controls) c.Cursor = Cursors.Default;
                    form.Pointer.Place(plain);
                    await Moves(2, -1, 0, 0);
                    await Task.Delay(100);

                    // Another topmost window comes to the front while the mouse is still, as the taskbar does.
                    await Moves(2, -1, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(100);
                    bool Covered() { for (var w = Native.GetWindow(form.Overlay.Handle, 3); w != IntPtr.Zero; w = Native.GetWindow(w, 3)) if (w == win) return true; return false; }
                    Native.SetWindowPos(win, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOSIZE | 2 | Native.SWP_NOACTIVATE);
                    bool wasCovered = Covered();
                    await Task.Delay(150);
                    Check("second cursor comes back on top", wasCovered && !Covered(), $"covered {wasCovered} -> {Covered()}");

                    // Window previews are above every normal window: only the real cursor can be seen there.
                    var button = FindTaskbarButton();
                    // Reads the real arrow as Windows has it now, unlike CursorImage.Load, which looks past our changes.
                    string Pixels(IntPtr cursor)
                    {
                        IntPtr copy = Native.CopyIcon(cursor);
                        using var image = CursorImage.Load(copy, 96, false);
                        Native.DestroyCursor(copy);
                        return Describe(image);
                    }
                    string Describe(CursorImage c)
                    {
                        var text = new StringBuilder(c.Hotspot.ToString());
                        var b = c.Frames[0].Image;
                        for (int y = 0; y < b.Height; y++) for (int x = 0; x < b.Width; x++) text.Append(b.GetPixel(x, y).ToArgb()).Append(' ');
                        return text.ToString();
                    }
                    string normal = Pixels(CursorImage.Arrow), inverted;
                    using (var image = CursorImage.Load(CursorImage.Arrow, 96, true)) inverted = Describe(image);
                    form.Pointer.Place(button);
                    await Moves(6, 1, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(1500);
                    form.Pointer.Place(new Point(button.X, button.Y - 110));
                    await Moves(2, 0, -1, MouseEngine.TestSecondTag);
                    await Task.Delay(200);
                    string swapped = Pixels(CursorImage.Arrow);
                    Check("real arrow is inverted there", InvertedArrow.On && swapped == inverted && swapped != normal, $"on {InvertedArrow.On}, as wanted {swapped == inverted}");
                    Check("real cursor shown over a window preview", form.Clicker.ShownAsReal && !form.Overlay.Visible, $"shown {form.Clicker.ShownAsReal}, drawn {form.Overlay.Visible}, over {Native.Describe(Native.WindowFromPoint(new Native.POINT { X = form.Pointer.Position.X, Y = form.Pointer.Position.Y }))}");
                    form.Pointer.Place(plain);
                    await Moves(2, -1, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(200);
                    Check("real arrow is back at once", !InvertedArrow.On && Pixels(CursorImage.Arrow) == normal, $"on {InvertedArrow.On}");
                    Check("drawn cursor back after the preview", !form.Clicker.ShownAsReal && form.Overlay.Visible, $"shown {form.Clicker.ShownAsReal}, drawn {form.Overlay.Visible}");
                    form.Pointer.Place(plain);
                    await Moves(2, -1, 0, 0);
                    await Task.Delay(1300);
                    Check("real arrow still right after reloading the theme", Pixels(CursorImage.Arrow) == normal, "compared pixel by pixel");

                    // Auto with a captured cursor (as in a game) must behave like Background.
                    foreach (var (mode, captured) in new[] { (ClickMode.Background, false), (ClickMode.Auto, true), (ClickMode.Real, false) })
                    {
                        string name = captured ? "Auto during a game" : mode.ToString();
                        form.SetMode(mode);
                        if (captured) Cursor.Clip = form.RectangleToScreen(form.ClientRectangle);
                        await Task.Delay(50);

                        Guard();
                        Send(0x800, 0, 0, MouseEngine.TestSecondTag, 120);
                        await Task.Delay(200);
                        Check(name + ": wheel", Native.Title(win) == "wheel 120", Native.Title(win));

                        before = form.Clicker.MainPosition;
                        Point down = form.Pointer.Position;
                        Guard();
                        Send(2, 0, 0, MouseEngine.TestSecondTag);
                        await Task.Delay(100);
                        await Moves(10, -4, 3, MouseEngine.TestSecondTag);
                        Send(1, 7, 0, 0); // the main mouse moves during the drag
                        await Task.Delay(20);
                        Send(4, 0, 0, MouseEngine.TestSecondTag);
                        await Task.Delay(300);
                        Point after = form.Clicker.MainPosition;
                        string got = Native.Title(win), want = $"down {Rel(down)} Left up {Rel(form.Pointer.Position)}";
                        Check(name + ": drag and drop", got == want, $"want '{want}', got '{got}'");
                        Check(name + ": main cursor stays put", Math.Abs(after.X - before.X) <= 30 && after.Y == before.Y, $"{before.X},{before.Y} -> {after.X},{after.Y}");
                        IntPtr fg = Native.GetForegroundWindow();
                        Check(name + (mode == ClickMode.Real ? ": clicked window gets focus" : ": game keeps focus"), fg == (mode == ClickMode.Real ? win : focus), Native.Title(fg));
                        Cursor.Clip = Rectangle.Empty;
                    }

                    // The taskbar, with a captured cursor: minimize, then show again, without taking focus.
                    form.Activate();
                    form.SetMode(ClickMode.Auto);
                    await Task.Delay(300);
                    focus = Native.GetForegroundWindow();
                    Check("taskbar: stand-in game has focus", focus == form.Handle, Native.Title(focus));
                    Cursor.Clip = form.RectangleToScreen(form.ClientRectangle);
                    foreach (bool minimized in new[] { true, false })
                    {
                        form.Pointer.Place(button);
                        if (!Taskbar.Owns(Native.WindowFromPoint(new Native.POINT { X = button.X, Y = button.Y }))) throw new Exception("taskbar covered");
                        Send(2, 0, 0, MouseEngine.TestSecondTag);
                        await Task.Delay(60);
                        Send(4, 0, 0, MouseEngine.TestSecondTag);
                        await Task.Delay(900);
                        IntPtr fg = Native.GetForegroundWindow();
                        Check($"taskbar: click {(minimized ? "minimizes" : "shows")} the window", Native.IsIconic(win) == minimized, "minimized: " + Native.IsIconic(win));
                        Check("taskbar: game keeps focus", fg == focus, Native.Title(fg));
                    }
                    // Clicks over the game itself: ignored while it holds the cursor, normal otherwise.
                    int gameClicks = 0;
                    var surface = form.Controls[0];
                    surface.MouseDown += (o, a) => gameClicks++;
                    foreach (bool captured in new[] { true, false })
                    {
                        Cursor.Clip = captured ? form.RectangleToScreen(new Rectangle(200, 300, 1, 1)) : Rectangle.Empty;
                        await Task.Delay(200);
                        gameClicks = 0;
                        form.Pointer.Place(surface.PointToScreen(new Point(30, 30)));
                        Send(2, 0, 0, MouseEngine.TestSecondTag);
                        await Task.Delay(60);
                        Send(4, 0, 0, MouseEngine.TestSecondTag);
                        await Task.Delay(300);
                        Check(captured ? "click over the game is ignored" : "click over the game works once it lets go", gameClicks == (captured ? 0 : 1), gameClicks + " click(s)");
                    }
                    Cursor.Clip = form.RectangleToScreen(form.ClientRectangle);

                    // A game that locks the cursor on one spot: move the target in front of that spot by its title bar...
                    var spot = form.PointToScreen(new Point(form.ClientSize.Width / 2, form.ClientSize.Height / 2));
                    Cursor.Clip = new Rectangle(spot.X, spot.Y, 1, 1);
                    await Task.Delay(100);
                    Native.GetWindowRect(win, out var from);
                    form.Pointer.Place(new Point(from.Left + 150, from.Top + 15));
                    Guard();
                    Point goal = new Point(spot.X - 250 - from.Left, spot.Y - 250 - from.Top);
                    Send(2, 0, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(60);
                    for (int i = 0; i < 20; i++) { Send(1, goal.X * (i + 1) / 20 - goal.X * i / 20, goal.Y * (i + 1) / 20 - goal.Y * i / 20, MouseEngine.TestSecondTag); await Task.Delay(8); }
                    Send(4, 0, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(300);
                    Native.GetWindowRect(win, out var to);
                    Check("title bar: moves the window during a game", Math.Abs(to.Left - from.Left - goal.X) <= 2 && Math.Abs(to.Top - from.Top - goal.Y) <= 2, $"{from.Left},{from.Top} -> {to.Left},{to.Top}, wanted {goal}");
                    Check("title bar: game keeps focus", Native.GetForegroundWindow() == focus, Native.Title(Native.GetForegroundWindow()));

                    // ...then the main mouse's clicks must still reach the game, not that window.
                    IntPtr over = Native.GetAncestor(Native.WindowFromPoint(new Native.POINT { X = spot.X, Y = spot.Y }), 2);
                    int covered = 0;
                    form.MouseDown += (o, a) => covered++;
                    string title = Native.Title(win);
                    Send(2, 0, 0, 0);
                    await Task.Delay(60);
                    Send(4, 0, 0, 0);
                    await Task.Delay(200);
                    Check("covered game: gets the main mouse's click", over == win && covered == 1 && Native.Title(win) == title && Native.GetForegroundWindow() == focus,
                        $"in front {Native.Describe(over)}, game {covered} click(s), window '{title}' -> '{Native.Title(win)}'");
                    Cursor.Clip = form.RectangleToScreen(form.ClientRectangle);

                    // Right-click: the button's menu opens. Checked last, because the menu takes focus.
                    form.Pointer.Place(button);
                    Send(8, 0, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(60);
                    Send(16, 0, 0, MouseEngine.TestSecondTag);
                    await Task.Delay(1000);
                    IntPtr menu = Native.GetForegroundWindow();
                    Check("taskbar: right-click opens the menu", menu != focus && Native.Describe(menu).StartsWith("ShellExperienceHost"), Native.Describe(menu));
                    Cursor.Clip = Rectangle.Empty;
                    form.Activate();

                    form.Toggle();
                    Check("stop", !form.Engine.Active, "inactive");
                }
                catch (Exception ex) { failures++; log.AppendLine("FAIL exception: " + ex); }
                finally
                {
                    Cursor.Clip = Rectangle.Empty;
                    if (target != null && !target.HasExited) target.Kill();
                    form.Close();
                }
            };
            Application.Run(form);
            log.AppendLine(failures == 0 ? "ALL GOOD" : failures + " failure(s)");
            File.WriteAllText(reportPath, log.ToString());
            return failures;
        }

        static Point FindTaskbarButton()
        {
            var bar = System.Windows.Automation.AutomationElement.RootElement.FindFirst(System.Windows.Automation.TreeScope.Children,
                new System.Windows.Automation.PropertyCondition(System.Windows.Automation.AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
            var r = bar?.FindFirst(System.Windows.Automation.TreeScope.Descendants, new System.Windows.Automation.PropertyCondition(
                System.Windows.Automation.AutomationElement.AutomationIdProperty, "Appid: " + TargetAppId))?.Current.BoundingRectangle
                ?? throw new Exception("the target has no taskbar button");
            return new Point((int)(r.X + r.Width / 2), (int)(r.Y + r.Height / 2));
        }

        static async Task Moves(int count, int dx, int dy, uint tag)
        { for (int i = 0; i < count; i++) { Send(1, dx, dy, tag); await Task.Delay(5); } }

        static void Shoot(Form f, string path)
        {
            using var b = new Bitmap(f.Width, f.Height);
            f.DrawToBitmap(b, new Rectangle(Point.Empty, f.Size));
            b.Save(path);
        }

        /// <summary>Contact sheet: real cursors on top, inverted ones below.</summary>
        static void SaveCursorSheet(string path)
        {
            int[] ids = { 32512, 32513, 32649, 32646, 32650, 32514 }; // arrow, text, hand, move, arrow+busy, busy
            using var sheet = new Bitmap(ids.Length * 80, 160);
            using (var g = Graphics.FromImage(sheet))
            {
                g.Clear(Color.SteelBlue);
                for (int i = 0; i < ids.Length; i++)
                    for (int inv = 0; inv < 2; inv++)
                        using (var c = CursorImage.Load(Native.LoadCursor(IntPtr.Zero, new IntPtr(ids[i])), 192, inv == 1))
                            if (c != null) g.DrawImageUnscaled(c.Frames[c.Frames.Count / 3].Image, i * 80 + 8, inv * 80 + 8);
            }
            sheet.Save(path);
        }

        static void Send(uint flags, int x, int y, uint tag, int data = 0) =>
            Native.SendInput(1, new[] { new Native.INPUT { Flags = flags, X = x, Y = y, Data = data, ExtraInfo = new UIntPtr(tag) } }, Marshal.SizeOf<Native.INPUT>());
    }
}
