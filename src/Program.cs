using System;
using System.Threading;
using System.Windows.Forms;

namespace TwoMice
{
    static class Program
    {
        [STAThread]
        static int Main(string[] args)
        {
            Application.SetHighDpiMode(HighDpiMode.PerMonitorV2);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            if (args.Length == 1 && args[0] == "--testtarget")
            {
                Native.SetCurrentProcessExplicitAppUserModelID(SelfTest.TargetAppId);
                Application.Run(new SelfTest.Target());
                return 0;
            }

            using var mutex = new Mutex(true, "TwoMice.SingleInstance", out bool first);
            if (!first) { MessageBox.Show("TwoMice is already running."); return 1; }
            InvertedArrow.Repair();
            var form = new MainForm();
            if (args.Length == 2 && args[0] == "--selftest") return SelfTest.Run(form, args[1]);
            if (args.Length == 1 && args[0] == "--log") ClickLog.Start();
            Application.Run(form);
            return 0;
        }
    }
}
