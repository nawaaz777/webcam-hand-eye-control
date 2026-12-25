// Hand Control - start-up.
//   HandControl.exe                 start (or, if already running, show the camera window)
//   HandControl.exe --quit          stop the running copy
//   HandControl.exe --toggle        pause / resume the running copy
//   HandControl.exe --head          turn the head pointer of the running copy on / off
//   HandControl.exe --calibrate     start the eye calibration in the running copy
//   HandControl.exe --hidden        start without showing the camera window
//   HandControl.exe --paused        start switched off
//   HandControl.exe --log file      write what it does (numbers and words only) to a file
//   Testing: --selftest file | --test-images file | --sim pad|taskbar|notch|takeover --sim-log file | --no-input | --dev
using System;
using System.IO;
using System.Reflection;
using System.Threading;
using System.Windows.Forms;

namespace HandControl
{
    internal static class Program
    {
        static bool Signal(string name)
        {
            EventWaitHandle ev;
            if (!EventWaitHandle.TryOpenExisting(name, out ev)) return false;
            ev.Set();
            ev.Dispose();
            return true;
        }

        [STAThread]
        static int Main(string[] args)
        {
            string dir = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            Log.ErrorFile = Path.Combine(dir, "error.log");
            try
            {
                // testing: --targets-at X,Y file = what can be pressed around that place, written as counts and sizes (no names)
                for (int i = 0; i + 2 < args.Length; i++)
                    if (args[i].ToLowerInvariant() == "--targets-at") return TargetFinder.Report(args[i + 1], args[i + 2]);
                foreach (string a in args)
                {
                    string s = a.ToLowerInvariant();
                    if (s == "--quit") { Signal("HandControl.Quit"); return 0; }
                    if (s == "--toggle") { Signal("HandControl.Toggle"); return 0; }
                    if (s == "--show") { Signal("HandControl.Show"); return 0; }
                    if (s == "--head") { Signal("HandControl.Head"); return 0; }
                    if (s == "--calibrate") { Signal("HandControl.Calibrate"); return 0; }
                }

                Settings cfg = Settings.Load(dir, args);
                if (cfg.LogFile != null) Log.Start(cfg.LogFile);
                else if (cfg.SelfTest == null && cfg.RenderCalib == null && cfg.TestImages == null && cfg.Sim == null) Log.Start(Path.Combine(dir, "last-run.log"));
                if (cfg.SelfTest != null) return SelfTest.Run(cfg.SelfTest);
                if (cfg.RenderCalib != null)
                {
                    // testing: draw the calibration screens, the icons and the status pill into picture files, and write the program icon
                    CalibView.RenderSheet(cfg.RenderCalib);
                    Look.RenderSheet(Path.ChangeExtension(cfg.RenderCalib, null) + "-ui.png");
                    Look.SaveIco(Path.Combine(dir, "src", "app.ico"));
                    return 0;
                }

                bool first;
                using (Mutex one = new Mutex(true, "HandControl.OnlyOne", out first))
                {
                    if (!first) { Signal("HandControl.Show"); return 0; }

                    Application.EnableVisualStyles();
                    Application.SetCompatibleTextRenderingDefault(false);
                    Application.ThreadException += delegate(object o, ThreadExceptionEventArgs e) { Log.Error("ui", e.Exception); };
                    AppDomain.CurrentDomain.UnhandledException += delegate(object o, UnhandledExceptionEventArgs e) { Log.Error("fatal", e.ExceptionObject as Exception); };

                    MainForm form = new MainForm(cfg);
                    if (cfg.Sim != null)
                    {
                        System.Windows.Forms.Timer t = new System.Windows.Forms.Timer();
                        t.Interval = 1200;
                        t.Tick += delegate { t.Stop(); Sims.Start(form, cfg.Sim.ToLowerInvariant(), cfg.SimLog); };
                        form.Load += delegate { t.Start(); };
                    }
                    Application.Run(form);
                }
                return 0;
            }
            catch (Exception ex)
            {
                Log.Error("main", ex);
                return 2;
            }
        }
    }
}
