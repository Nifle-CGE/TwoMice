using System;
using System.Runtime.InteropServices;
using System.Text;

namespace TwoMice
{
    /// <summary>Win32 declarations (x64 only).</summary>
    static class Native
    {
        public const int WM_INPUT = 0x00FF, WM_INPUT_DEVICE_CHANGE = 0x00FE, WM_HOTKEY = 0x0312;
        public const int WH_MOUSE_LL = 14;
        public const uint RIDEV_INPUTSINK = 0x100, RIDEV_DEVNOTIFY = 0x2000;
        public const uint RID_INPUT = 0x10000003, RIDI_DEVICENAME = 0x20000007;
        public const int SWP_NOSIZE = 1, SWP_NOMOVE = 2, SWP_NOACTIVATE = 0x10;
        public static readonly IntPtr HWND_TOPMOST = new IntPtr(-1), HWND_MESSAGE = new IntPtr(-3);

        [StructLayout(LayoutKind.Sequential)] public struct POINT { public int X, Y; }
        [StructLayout(LayoutKind.Sequential)] public struct RECT { public int Left, Top, Right, Bottom; }

        [StructLayout(LayoutKind.Sequential)]
        public struct MSLLHOOKSTRUCT { public POINT Pt; public uint MouseData, Flags, Time; public UIntPtr ExtraInfo; }

        [StructLayout(LayoutKind.Sequential)]
        public struct RAWINPUTDEVICE { public ushort UsagePage, Usage; public uint Flags; public IntPtr Target; }

        [StructLayout(LayoutKind.Explicit, Size = 48)]
        public struct RAWINPUT
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public IntPtr Device;
            [FieldOffset(24)] public ushort Flags;
            [FieldOffset(28)] public ushort ButtonFlags;
            [FieldOffset(30)] public short ButtonData;
            [FieldOffset(36)] public int X;
            [FieldOffset(40)] public int Y;
            [FieldOffset(44)] public uint ExtraInfo;
        }

        [StructLayout(LayoutKind.Explicit, Size = 40)]
        public struct INPUT
        {
            [FieldOffset(0)] public uint Type;
            [FieldOffset(8)] public int X;
            [FieldOffset(12)] public int Y;
            [FieldOffset(16)] public int Data;
            [FieldOffset(20)] public uint Flags;
            [FieldOffset(24)] public uint Time;
            [FieldOffset(32)] public UIntPtr ExtraInfo;
        }

        public delegate IntPtr HookProc(int code, IntPtr wParam, IntPtr lParam);

        [DllImport("user32", SetLastError = true)] public static extern IntPtr SetWindowsHookEx(int id, HookProc proc, IntPtr mod, uint thread);
        [DllImport("user32")] public static extern bool UnhookWindowsHookEx(IntPtr hook);
        [DllImport("user32")] public static extern IntPtr CallNextHookEx(IntPtr hook, int code, IntPtr w, IntPtr l);
        [DllImport("kernel32", CharSet = CharSet.Unicode)] public static extern IntPtr GetModuleHandle(string name);
        [DllImport("user32", SetLastError = true)] public static extern bool RegisterRawInputDevices(RAWINPUTDEVICE[] d, uint count, uint size);
        [DllImport("user32")] public static extern uint GetRawInputData(IntPtr h, uint cmd, out RAWINPUT data, ref uint size, uint headerSize);
        [DllImport("user32", CharSet = CharSet.Unicode, EntryPoint = "GetRawInputDeviceInfoW")]
        public static extern uint GetRawInputDeviceInfo(IntPtr dev, uint cmd, StringBuilder data, ref uint size);
        [DllImport("user32", SetLastError = true)] public static extern uint SendInput(uint count, INPUT[] inputs, int size);
        [DllImport("user32")] static extern bool GetWindowBand(IntPtr h, out uint band); // undocumented

        /// <summary>Window previews, Start and the like live in layers that even topmost windows can't cover.</summary>
        public static bool AboveTopmost(IntPtr h) => GetWindowBand(GetAncestor(h, 2), out uint band) && band > 1;

        [DllImport("user32")] public static extern bool SetCursorPos(int x, int y);
        [StructLayout(LayoutKind.Sequential)] struct RAWINPUTDEVICELIST { public IntPtr Device; public uint Type; }
        [DllImport("user32")] static extern uint GetRawInputDeviceList([Out] RAWINPUTDEVICELIST[] list, ref uint count, uint size);

        public static IntPtr[] Mice()
        {
            uint n = 0;
            GetRawInputDeviceList(null, ref n, 16);
            var list = new RAWINPUTDEVICELIST[n];
            uint got = GetRawInputDeviceList(list, ref n, 16);
            if (got == uint.MaxValue) return Array.Empty<IntPtr>(); // a device was plugged in meanwhile: we'll be notified
            return Array.ConvertAll(Array.FindAll(list, d => d.Type == 0 && d.Device != IntPtr.Zero), d => d.Device);
        }

        [DllImport("user32")] public static extern bool GetCursorPos(out POINT p);
        [DllImport("user32")] public static extern bool RegisterHotKey(IntPtr hwnd, int id, uint mods, uint key);
        [DllImport("user32")] public static extern bool UnregisterHotKey(IntPtr hwnd, int id);
        [DllImport("user32")] public static extern bool SetWindowPos(IntPtr hwnd, IntPtr after, int x, int y, int w, int h, uint flags);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr hwnd, StringBuilder s, int max);
        [DllImport("user32")] public static extern IntPtr GetForegroundWindow();

        [StructLayout(LayoutKind.Sequential)] public struct CURSORINFO { public int Size, Flags; public IntPtr Cursor; public POINT Pos; }
        [DllImport("user32")] public static extern bool GetCursorInfo(ref CURSORINFO i);
        [DllImport("user32")] public static extern bool GetClipCursor(out RECT r);
        [DllImport("user32")] public static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32")] public static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);
        [DllImport("user32")] public static extern bool ScreenToClient(IntPtr hwnd, ref POINT p);
        [DllImport("user32")] public static extern bool PostMessage(IntPtr hwnd, uint msg, IntPtr w, IntPtr l);

        [StructLayout(LayoutKind.Sequential)] public struct ICONINFO { public int IsIcon, HotX, HotY; public IntPtr Mask, Color; }
        [StructLayout(LayoutKind.Sequential)] public struct BITMAP { public int Type, Width, Height, WidthBytes; public short Planes, BitsPixel; public IntPtr Bits; }
        [StructLayout(LayoutKind.Sequential)] public struct SIZE { public int W, H; }
        [StructLayout(LayoutKind.Sequential, Pack = 1)] public struct BLENDFUNCTION { public byte Op, Flags, Alpha, Format; }
        [DllImport("user32")] public static extern IntPtr CopyIcon(IntPtr icon);
        [DllImport("user32")] public static extern IntPtr CreateIconIndirect(ref ICONINFO info);
        [DllImport("gdi32")] public static extern IntPtr CreateBitmap(int w, int h, uint planes, uint bits, byte[] data);
        [DllImport("user32")] public static extern bool SetSystemCursor(IntPtr cursor, uint id);
        [DllImport("user32")] public static extern bool SystemParametersInfo(uint action, uint param, IntPtr data, uint flags);
        [DllImport("user32")] public static extern bool GetIconInfo(IntPtr icon, out ICONINFO info);
        [DllImport("user32", CharSet = CharSet.Unicode)] public static extern IntPtr LoadImage(IntPtr inst, string name, uint type, int w, int h, uint flags);
        [DllImport("user32")] public static extern bool DestroyCursor(IntPtr cursor);
        [DllImport("user32")] public static extern IntPtr LoadCursor(IntPtr inst, IntPtr id);
        // Undocumented, but long present in user32: frames and timing of animated cursors.
        [DllImport("user32")] public static extern IntPtr GetCursorFrameInfo(IntPtr cursor, IntPtr reserved, int step, out uint jiffies, out uint steps);
        [DllImport("gdi32", EntryPoint = "GetObjectW")] public static extern int GetObject(IntPtr h, int size, out BITMAP b);
        [DllImport("gdi32")] public static extern bool DeleteObject(IntPtr h);
        [StructLayout(LayoutKind.Sequential)]
        public struct BITMAPINFO { public int Size, Width, Height; public short Planes, BitCount; public int Compression, SizeImage, XPels, YPels, Used, Important, Color0, Color1, Color2; }
        [DllImport("gdi32")] public static extern int GetDIBits(IntPtr dc, IntPtr bitmap, uint start, uint lines, [Out] int[] bits, ref BITMAPINFO info, uint usage);
        [DllImport("gdi32")] public static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32")] public static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32")] public static extern IntPtr SelectObject(IntPtr dc, IntPtr h);
        [DllImport("user32", SetLastError = true)] public static extern bool UpdateLayeredWindow(IntPtr hwnd, IntPtr dstDc, ref POINT pos, ref SIZE size, IntPtr srcDc, ref POINT src, int key, ref BLENDFUNCTION blend, int flags);
        [DllImport("user32")] public static extern IntPtr MonitorFromPoint(POINT p, uint flags);
        [DllImport("shcore")] public static extern int GetDpiForMonitor(IntPtr mon, int type, out uint x, out uint y);

        [DllImport("user32", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder s, int max);
        [DllImport("magnification")] public static extern bool MagInitialize();
        [DllImport("magnification")] public static extern bool MagUninitialize();
        [DllImport("magnification")] public static extern bool MagShowSystemCursor(bool show);
        [DllImport("user32")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);

        public static string ClassName(IntPtr hwnd) { var s = new StringBuilder(256); GetClassName(hwnd, s, 256); return s.ToString(); }
        public static uint ProcessId(IntPtr hwnd) { GetWindowThreadProcessId(hwnd, out uint pid); return pid; }

        public delegate bool EnumProc(IntPtr hwnd, IntPtr l);
        [DllImport("user32")] public static extern bool EnumWindows(EnumProc callback, IntPtr l);
        [DllImport("user32")] public static extern bool IsWindowVisible(IntPtr hwnd);
        [DllImport("user32")] public static extern bool IsIconic(IntPtr hwnd);
        [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr hwnd, uint relation);
        [DllImport("user32")] public static extern bool GetWindowRect(IntPtr hwnd, out RECT r);
        [DllImport("user32")] public static extern bool IsZoomed(IntPtr hwnd);
        [DllImport("user32")] public static extern bool IsWindowEnabled(IntPtr hwnd);
        [DllImport("user32", EntryPoint = "SendMessageTimeoutW")] public static extern IntPtr SendMessageTimeout(IntPtr hwnd, uint msg, IntPtr w, IntPtr l, uint flags, uint ms, out IntPtr result);
        [StructLayout(LayoutKind.Sequential)] public struct WINDOWPLACEMENT { public int Length, Flags, Show; public POINT Min, Max; public RECT Normal; }
        [DllImport("user32")] public static extern bool GetWindowPlacement(IntPtr hwnd, ref WINDOWPLACEMENT p);
        [DllImport("user32")] public static extern bool ShowWindowAsync(IntPtr hwnd, int command);
        [DllImport("user32", EntryPoint = "GetWindowLongPtrW")] public static extern IntPtr GetWindowLongPtr(IntPtr hwnd, int index);
        [DllImport("dwmapi")] public static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out int value, int size);
        [DllImport("shell32", CharSet = CharSet.Unicode)] public static extern int SetCurrentProcessExplicitAppUserModelID(string id);

        /// <summary>"program/window class", for the click log.</summary>
        public static string Describe(IntPtr hwnd)
        {
            uint pid = ProcessId(hwnd);
            string name = "?";
            try { using var p = System.Diagnostics.Process.GetProcessById((int)pid); name = p.ProcessName; } catch (ArgumentException) { }
            return name + "/" + ClassName(hwnd);
        }

        public static string Title(IntPtr hwnd) { var s = new StringBuilder(512); GetWindowText(hwnd, s, 512); return s.ToString(); }

        public static string DeviceName(IntPtr dev)
        {
            if (dev == IntPtr.Zero) return "";
            uint n = 0;
            GetRawInputDeviceInfo(dev, RIDI_DEVICENAME, null, ref n);
            if (n == 0) return "";
            var s = new StringBuilder((int)n + 1);
            GetRawInputDeviceInfo(dev, RIDI_DEVICENAME, s, ref n);
            return s.ToString();
        }
    }
}
