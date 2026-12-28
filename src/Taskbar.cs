using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Automation;

namespace TwoMice
{
    /// <summary>
    /// Clicks on the Windows taskbar while a game holds the cursor. The taskbar ignores posted messages, so we
    /// find the button under the second cursor and do its job, without taking focus away from the game.
    /// </summary>
    static class Taskbar
    {
        const string AppPrefix = "Appid: ";

        public static bool Owns(IntPtr window)
        {
            string c = Native.ClassName(Native.GetAncestor(window, 2));
            return c == "Shell_TrayWnd" || c == "Shell_SecondaryTrayWnd";
        }

        /// <summary>Runs in the background: the engine thread must never wait for Explorer.</summary>
        public static void Click(IntPtr window, Point p, bool right) => Task.Run(() =>
        {
            string result;
            try { result = ClickCore(Native.GetAncestor(window, 2), p, right); }
            catch (Exception e) { result = "failed: " + e.Message; } // Explorer may restart or refuse at any time
            if (ClickLog.Enabled) ClickLog.Note("taskbar: " + result);
        });

        static string ClickCore(IntPtr bar, Point p, bool right)
        {
            var wanted = new CacheRequest();
            wanted.Add(AutomationElement.BoundingRectangleProperty);
            wanted.Add(AutomationElement.AutomationIdProperty);
            AutomationElement hit = null;
            using (wanted.Activate())
                foreach (AutomationElement b in AutomationElement.FromHandle(bar).FindAll(TreeScope.Descendants,
                    new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Button)))
                    if (b.Cached.BoundingRectangle.Contains(p.X, p.Y)) { hit = b; break; }
            if (hit == null) return "no button here";

            if (right) return ShowMenu(bar, hit.GetRuntimeId());
            string id = hit.Cached.AutomationId;
            if (id.StartsWith(AppPrefix)) return ClickApp(id.Substring(AppPrefix.Length));

            // Start, clock, tray icons... What they open takes focus, so the game lets go of the cursor.
            if (hit.TryGetCurrentPattern(InvokePattern.Pattern, out var invoke)) { ((InvokePattern)invoke).Invoke(); return "invoked"; }
            if (hit.TryGetCurrentPattern(TogglePattern.Pattern, out var toggle)) { ((TogglePattern)toggle).Toggle(); return "toggled"; }
            return "button has no action";
        }

        /// <summary>The menu takes focus, so the game lets go of the cursor and the menu can be used normally.</summary>
        static string ShowMenu(IntPtr bar, int[] button)
        {
            var uia = (IUIAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("e22ad333-b25f-460c-83d0-0581107395c9")));
            object isButton = uia.CreatePropertyCondition(30000, button); // RuntimeId
            var element = (IUIAutomationElement3)((IUIAutomationElement3)uia.ElementFromHandle(bar)).FindFirst(4, isButton);
            if (element == null) return "button is gone";
            element.ShowContextMenu();
            return "menu shown";
        }

        static string ClickApp(string app)
        {
            var all = AppWindows();
            var mine = all.FindAll(w => Matches(w, app));
            if (mine.Count == 0)
            {
                if (app.StartsWith("*PID")) return "window is gone";
                Process.Start("explorer.exe", "\"shell:AppsFolder\\" + app + "\"")?.Dispose();
                return "launched";
            }
            // Several windows: each click brings up the one furthest back.
            IntPtr target = mine[mine.Count - 1];
            if (mine.Count == 1 && !Native.IsIconic(target) && !Covered(target, all))
            {
                Native.ShowWindowAsync(target, 7); // SW_SHOWMINNOACTIVE
                return "minimized";
            }
            if (Native.IsIconic(target)) Native.ShowWindowAsync(target, 4); // SW_SHOWNOACTIVATE
            // Windows won't raise a background window above the active one, except through "always on top".
            const uint flags = 0x1 | 0x2 | 0x10 | 0x4000; // NOSIZE | NOMOVE | NOACTIVATE | ASYNCWINDOWPOS
            bool alwaysOnTop = ((long)Native.GetWindowLongPtr(target, -20) & 0x8) != 0;
            Native.SetWindowPos(target, Native.HWND_TOPMOST, 0, 0, 0, 0, flags);
            if (!alwaysOnTop) Native.SetWindowPos(target, new IntPtr(-2), 0, 0, 0, 0, flags);
            return "shown";
        }

        /// <summary>The windows that have a taskbar button, front to back.</summary>
        static List<IntPtr> AppWindows()
        {
            var list = new List<IntPtr>();
            Native.EnumWindows((h, _) =>
            {
                long ex = (long)Native.GetWindowLongPtr(h, -20);
                bool forced = (ex & 0x40000) != 0; // WS_EX_APPWINDOW
                bool hidden = !Native.IsWindowVisible(h) || !forced && ((ex & 0x80) != 0 || Native.GetWindow(h, 4) != IntPtr.Zero);
                if (!hidden && (Native.DwmGetWindowAttribute(h, 14, out int cloaked, 4) != 0 || cloaked == 0)) list.Add(h);
                return true;
            }, IntPtr.Zero);
            return list;
        }

        static bool Covered(IntPtr target, List<IntPtr> frontToBack)
        {
            Native.GetWindowRect(target, out var r);
            var area = Rectangle.FromLTRB(r.Left, r.Top, r.Right, r.Bottom);
            area.Inflate(-10, -10); // invisible resize borders overlap their neighbours
            foreach (var h in frontToBack)
            {
                if (h == target) return false;
                if (Native.IsIconic(h)) continue;
                Native.GetWindowRect(h, out var o);
                if (area.IntersectsWith(Rectangle.FromLTRB(o.Left, o.Top, o.Right, o.Bottom))) return true;
            }
            return false;
        }

        static bool Matches(IntPtr window, string app)
        {
            if (app.StartsWith("*PID")) // programs without an identity, such as Java games
                return uint.TryParse(app.Substring(4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out uint pid) && Native.ProcessId(window) == pid;
            var resolver = (IApplicationResolver)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("660b90c8-73a9-4b58-8cae-355b7f55341b")));
            try { return resolver.GetAppIDForWindow(window, out string id, out _, out _, out _) == 0 && string.Equals(id, app, StringComparison.OrdinalIgnoreCase); }
            finally { Marshal.ReleaseComObject(resolver); }
        }

        // .NET's own UI Automation can't open context menus. Only the methods we use are declared, the rest are gaps.
        [ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IUIAutomation
        {
            void _VtblGap1_3();
            [return: MarshalAs(UnmanagedType.IUnknown)] object ElementFromHandle(IntPtr window);
            void _VtblGap2_16();
            [return: MarshalAs(UnmanagedType.IUnknown)] object CreatePropertyCondition(int property, object value);
        }

        [ComImport, Guid("8471df34-aee0-4a01-a7de-7db9af12c296"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IUIAutomationElement3
        {
            void _VtblGap1_2();
            [return: MarshalAs(UnmanagedType.IUnknown)] object FindFirst(int scope, [MarshalAs(UnmanagedType.IUnknown)] object condition);
            void _VtblGap2_85();
            void ShowContextMenu();
        }

        // Undocumented, but unchanged since Windows 8: how the taskbar itself groups windows into buttons.
        [ComImport, Guid("de25675a-72de-44b4-9373-05170450c140"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IApplicationResolver
        {
            void GetAppIDForShortcut();
            void GetAppIDForShortcutObject();
            [PreserveSig]
            int GetAppIDForWindow(IntPtr window, [MarshalAs(UnmanagedType.LPWStr)] out string id, out int pinningPrevented, out int explicitId, out int embedded);
        }
    }
}
