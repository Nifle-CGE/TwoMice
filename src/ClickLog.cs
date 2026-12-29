using System;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;

namespace TwoMice
{
    /// <summary>
    /// TwoMice.exe --log: notes where each click of the second mouse goes, to find out why a program ignores it.
    /// Off by default. Stays on this PC, and records program and window class names, never titles or contents.
    /// </summary>
    static class ClickLog
    {
        public static readonly string FilePath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TwoMice", "clicks.log");
        public static bool Enabled { get; private set; }
        static readonly object gate = new object();

        public static void Start()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
            File.WriteAllText(FilePath, "started " + DateTime.Now + Environment.NewLine);
            Enabled = true;
        }

        public static void Write(Point p, IntPtr window, ClickMode mode, string route, bool primaryBusy)
        {
            Native.GetClipCursor(out var c);
            var info = new Native.CURSORINFO { Size = Marshal.SizeOf<Native.CURSORINFO>() };
            Native.GetCursorInfo(ref info);
            IntPtr front = Native.GetForegroundWindow();
            Native.GetCursorPos(out var real);
            IntPtr under = Native.WindowFromPoint(real);
            string time = DateTime.Now.ToString("HH:mm:ss.fff");
            // Called on the engine thread, which must never wait for the disk.
            ThreadPool.QueueUserWorkItem(_ =>
            {
                string line = $"{time} at {p.X},{p.Y} mode={mode} route={route} mainBusy={primaryBusy} clip={c.Left},{c.Top},{c.Right},{c.Bottom} "
                    + $"cursor={info.Flags}{(info.Cursor == IntPtr.Zero ? " (no shape)" : "")} real={real.X},{real.Y} over {Native.Describe(under)} target={Native.Describe(window)} root={Native.Describe(Native.GetAncestor(window, 2))} front={Native.Describe(front)}";
                Append(line);
            });
        }

        /// <summary>Adds a line right away: not for the engine thread.</summary>
        public static void Note(string text) => Append(DateTime.Now.ToString("HH:mm:ss.fff") + " " + text);

        static void Append(string line)
        {
            lock (gate) try { File.AppendAllText(FilePath, line + Environment.NewLine); } catch (IOException) { }
        }
    }
}
