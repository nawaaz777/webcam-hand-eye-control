// Hand Control - practice runs: a made-up hand drives the REAL pointer for a few seconds so the
// clicking, dragging, scrolling, taskbar and notch parts can be tried without a hand at the camera.
// Run with:  HandControl.exe --sim pad|taskbar|notch|takeover --sim-log C:\some\file.txt
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Automation;
using System.Windows.Forms;

namespace HandControl
{
    // A harmless window to click, drag and scroll on.
    internal sealed class TestPad : Form
    {
        public int Clicks, DoubleClicks, RightClicks, WheelTotal, DragDownX = -1, DragUpX = -1, DragMoves;
        public readonly Panel ClickBox, DragBox, ScrollBox, RightBox;
        bool dragging;

        public TestPad(bool taskbar)
        {
            Text = "Hand Control test pad";
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            ShowInTaskbar = taskbar;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Rectangle s = Screen.PrimaryScreen.Bounds;
            ClientSize = new Size((int)(s.Width * 0.42), (int)(s.Height * 0.40));
            Location = new Point(s.Left + (s.Width - Width) / 2, s.Top + (int)(s.Height * 0.30));
            BackColor = Color.FromArgb(32, 34, 38);
            int w = ClientSize.Width, h = ClientSize.Height;
            Font = new Font("Segoe UI", Math.Max(9f, h / 40f));

            ClickBox = Box("Click box", Color.FromArgb(52, 120, 200), new Rectangle(w / 20, h / 12, w * 3 / 10, h / 3));
            RightBox = Box("Right-click box", Color.FromArgb(140, 90, 190), new Rectangle(w * 13 / 20, h / 12, w * 3 / 10, h / 3));
            ScrollBox = Box("Scroll box", Color.FromArgb(60, 150, 110), new Rectangle(w * 8 / 20, h / 12, w * 4 / 20, h / 3));
            DragBox = Box("Drag me", Color.FromArgb(210, 140, 40), new Rectangle(w / 20, h * 6 / 10, w * 3 / 20, h * 3 / 10));

            ClickBox.MouseClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) Clicks++; };
            ClickBox.MouseDoubleClick += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) DoubleClicks++; };
            RightBox.MouseUp += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Right) RightClicks++; };
            MouseEventHandler wheel = delegate(object o, MouseEventArgs e) { WheelTotal += e.Delta; };
            MouseWheel += wheel; ScrollBox.MouseWheel += wheel;
            DragBox.MouseDown += delegate(object o, MouseEventArgs e) { if (e.Button == MouseButtons.Left) { dragging = true; DragDownX = Cursor.Position.X; DragBox.Capture = true; } };
            DragBox.MouseMove += delegate(object o, MouseEventArgs e)
            {
                if (!dragging) return;
                DragMoves++;
                Point p = PointToClient(Cursor.Position);
                DragBox.Left = Math.Max(0, Math.Min(ClientSize.Width - DragBox.Width, p.X - DragBox.Width / 2));
            };
            DragBox.MouseUp += delegate(object o, MouseEventArgs e) { if (dragging) { dragging = false; DragUpX = Cursor.Position.X; DragBox.Capture = false; } };
        }

        Panel Box(string label, Color c, Rectangle r)
        {
            Panel p = new Panel();
            p.BackColor = c; p.Bounds = r;
            Label l = new Label();
            l.Text = label; l.ForeColor = Color.White; l.AutoSize = true; l.Location = new Point(8, 8); l.Enabled = false;
            p.Controls.Add(l);
            Controls.Add(p);
            return p;
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        public Point CentreOf(Control c)
        {
            return c.PointToScreen(new Point(c.Width / 2, c.Height / 2));
        }
    }

    internal static class Sims
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static StringBuilder report;
        static int pass, fail;

        static void Check(string name, bool ok, string detail)
        {
            if (ok) pass++; else fail++;
            string line = (ok ? "PASS  " : "FAIL  ") + name + (detail != null ? "   [" + detail + "]" : "");
            report.AppendLine(line);
            Log.Write("CHECK " + line);
        }

        static string N(double d) { return d.ToString("0", Inv); }

        // where the fingertip has to be in the picture for the pointer to land on this screen pixel
        static double Fx(MainForm f, double sx) { RectD s = f.World.Screen; return f.Cfg.ActiveLeft + (sx - s.L) / (s.W - 1) * (f.Cfg.ActiveRight - f.Cfg.ActiveLeft); }
        static double Fy(MainForm f, double sy) { RectD s = f.World.Screen; return f.Cfg.ActiveTop + (sy - s.T) / (s.H - 1) * (f.Cfg.ActiveBottom - f.Cfg.ActiveTop); }

        static void Cur(out double x, out double y) { Native.POINT p; Native.GetCursorPos(out p); x = p.X; y = p.Y; }

        public static void Start(MainForm f, string name, string logFile)
        {
            report = new StringBuilder();
            pass = fail = 0;
            report.AppendLine("Practice run '" + name + "' at " + DateTime.Now.ToString("HH:mm:ss", Inv));
            SimScript s;
            try
            {
                switch (name)
                {
                    case "pad": s = Pad(f); break;
                    case "taskbar": s = Taskbar(f); break;
                    case "dock": s = DockScene(f, logFile); break;
                    case "notch": s = Notch(f); break;
                    case "takeover": s = Takeover(f); break;
                    case "head": s = HeadScene(f); break;
                    default: report.AppendLine("FAIL  unknown practice run"); s = new SimScript().Away(100); break;
                }
            }
            catch (Exception ex) { report.AppendLine("FAIL  could not set up: " + ex.Message); s = new SimScript().Away(100); fail++; }

            f.SimEnded = delegate(string why)
            {
                if (name == "takeover") TakeoverEnded(why);
                report.AppendLine("Ended: " + why);
                report.AppendLine("Watchers saw: our own pointer events " + f.Hooks.OurMouseEvents + ", real mouse events " + f.Hooks.RealMouseEvents +
                                  ", real keys " + f.Hooks.RealKeyEvents + ". Inputs sent to Windows: " + f.Act.Sent);
                report.AppendLine("TOTAL " + pass + " passed, " + fail + " failed");
                try { if (logFile != null) File.WriteAllText(logFile, report.ToString(), Encoding.UTF8); } catch { }
                f.Quit();
            };
            f.StartSim(s);
        }

        // ---------------------------------------------------------------- head pointer and blink click, with a made-up face
        // The made-up face behaves like a person: it looks where the pointer is and keeps nudging its nose
        // towards the target until the pointer is on it. No hand is shown, so the hand engine stays asleep.
        static SimScript HeadScene(MainForm f)
        {
            TestPad pad = new TestPad(false);
            f.Pad = pad;
            pad.Show();
            Point click = pad.CentreOf(pad.ClickBox);
            double t0 = -1, nx = 0.5, ny = 0.45;
            const double W = 0.30, Aspect = 4.0 / 3;

            f.FaceSim = delegate(double now)
            {
                if (t0 < 0) t0 = now;
                double e = now - t0;
                FaceFrame ff = new FaceFrame();
                ff.Present = true; ff.Aspect = Aspect; ff.W = W; ff.Blink = 0.05; ff.Up = 0.10; ff.Down = 0.15; ff.Jaw = 0.02;
                if (e < 900 || (e >= 8300 && e < 9200)) ff.Jaw = 0.8;                 // mouth wide open: on, later off
                else if (e >= 2300 && e < 6300)
                {
                    double x, y; Cur(out x, out y);
                    double ex = click.X - x, ey = click.Y - y;
                    double dx = Math.Max(-0.004, Math.Min(0.004, ex * 2.0e-5)), dy = Math.Max(-0.004, Math.Min(0.004, ey * 3.0e-5));
                    if (Math.Abs(ex) > 6 && Math.Abs(dx) < 0.0008) dx = Math.Sign(ex) * 0.0008;
                    if (Math.Abs(ey) > 6 && Math.Abs(dy) < 0.0011) dy = Math.Sign(ey) * 0.0011;
                    if (Math.Abs(ex) <= 6) dx = 0;
                    if (Math.Abs(ey) <= 6) dy = 0;
                    nx += dx; ny += dy;
                }
                else if (e >= 6900 && e < 7500) ff.Blink = 0.9;                       // a long blink
                ff.X = nx; ff.Y = ny;
                return ff;
            };

            SimScript s = new SimScript();
            s.Away(1300);
            s.Do("head on?", delegate { Check("mouth wide open turned the head pointer on", f.Head.Awake, null); });
            s.Away(5300);
            s.Do("on the box?", delegate
            {
                double x, y; Cur(out x, out y);
                Check("the head steered the pointer onto the click box", Math.Abs(x - click.X) < 40 && Math.Abs(y - click.Y) < 40, "pointer " + N(x) + "," + N(y) + " target " + click.X + "," + click.Y);
                Check("the hand engine stayed asleep", !f.Engine.Armed, null);
            });
            s.Away(1600);
            s.Do("blink click?", delegate { Check("a long blink clicked the box, once", pad.Clicks == 1 && pad.DoubleClicks == 0, pad.Clicks + " click(s)"); });
            s.Away(1400);
            s.Do("head off?", delegate { Check("mouth wide open again turned it off", !f.Head.Awake, null); f.FaceSim = null; });
            s.Away(200);
            return s;
        }

        // ---------------------------------------------------------------- pointer, click, double click, drag, scroll, right click
        static SimScript Pad(MainForm f)
        {
            TestPad pad = new TestPad(false);
            f.Pad = pad;
            pad.Show();
            Point click = pad.CentreOf(pad.ClickBox), right = pad.CentreOf(pad.RightBox), scroll = pad.CentreOf(pad.ScrollBox), drag = pad.CentreOf(pad.DragBox);
            int dragBy = pad.ClientSize.Width / 2;
            double x0 = 0, y0 = 0;

            SimScript s = new SimScript();
            s.At(0.5, 0.35).Hold(Shape.Open, 900);
            s.Do("awake?", delegate { Check("open hand woke it", f.Engine.Armed, null); });
            s.Hold(Shape.Point, 300).Glide(Shape.Point, Fx(f, click.X), Fy(f, click.Y), 700).Hold(Shape.Point, 700);
            s.Do("pointer on click box?", delegate
            {
                double x, y; Cur(out x, out y);
                Check("pointer followed the fingertip onto the click box", Math.Abs(x - click.X) < 40 && Math.Abs(y - click.Y) < 40, "pointer " + N(x) + "," + N(y) + " target " + click.X + "," + click.Y);
                x0 = x; y0 = y;
            });
            s.Hold(Shape.Point, 800);
            s.Do("steady?", delegate
            {
                double x, y; Cur(out x, out y);
                Check("pointer stayed steady while the hand was still", Math.Abs(x - x0) < 25 && Math.Abs(y - y0) < 25, "drift " + N(Math.Abs(x - x0)) + "," + N(Math.Abs(y - y0)) + " px");
            });
            s.Pinch(Shape.PinchIndex, 270).Hold(Shape.Point, 230).Pinch(Shape.PinchIndex, 270).Hold(Shape.Point, 500);
            s.Do("clicks?", delegate
            {
                Check("pinch clicked the box", pad.Clicks >= 1, pad.Clicks + " click(s)");
                Check("two quick pinches made a double click", pad.DoubleClicks == 1, pad.DoubleClicks + " double click(s)");
            });
            s.Glide(Shape.Point, Fx(f, drag.X), Fy(f, drag.Y), 600).Hold(Shape.Point, 500);
            s.Pinch(Shape.PinchIndex, 350).Glide(Shape.PinchIndex, Fx(f, drag.X + dragBy), Fy(f, drag.Y), 900).Pinch(Shape.PinchIndex, 350).Hold(Shape.Point, 500);
            s.Do("drag?", delegate
            {
                int moved = pad.DragUpX - pad.DragDownX;
                Check("pinch-and-hold dragged the box and let it go", pad.DragDownX >= 0 && pad.DragUpX >= 0 && moved > dragBy * 0.6, "dragged " + moved + " px of " + dragBy + " asked, " + pad.DragMoves + " moves");
            });
            s.Glide(Shape.Point, Fx(f, scroll.X), Fy(f, scroll.Y), 600).Hold(Shape.Point, 400);
            double sx = Fx(f, scroll.X), sy = Fy(f, scroll.Y);
            s.Hold(Shape.Two, 400).Glide(Shape.Two, sx, sy - 0.12, 600).Hold(Shape.Two, 300);
            s.Do("scroll?", delegate { Check("two fingers moving up scrolled up", pad.WheelTotal >= 240, "wheel " + pad.WheelTotal); });
            s.Hold(Shape.Fist, 300).At(sx, sy).Hold(Shape.Fist, 200).Hold(Shape.Point, 300);
            s.Glide(Shape.Point, Fx(f, right.X), Fy(f, right.Y), 600).Hold(Shape.Point, 500).Pinch(Shape.PinchMiddle, 300).Hold(Shape.Point, 400);
            s.Do("right click?", delegate { Check("thumb to middle finger made a right click", pad.RightClicks == 1, pad.RightClicks + " right click(s)"); });
            s.Away(200);
            return s;
        }

        // ---------------------------------------------------------------- reach the taskbar and click an icon on it
        static Rectangle FindTaskbarButton(string title)
        {
            AutomationElement tray = AutomationElement.RootElement.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "Shell_TrayWnd"));
            if (tray == null) throw new Exception("taskbar not found");
            AutomationElement list = tray.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.ClassNameProperty, "MSTaskListWClass"));
            if (list == null) throw new Exception("taskbar button list not found");
            foreach (AutomationElement b in list.FindAll(TreeScope.Descendants, Condition.TrueCondition))
            {
                string n = b.Current.Name ?? "";
                if (n.IndexOf(title, StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    System.Windows.Rect r = b.Current.BoundingRectangle;
                    return new Rectangle((int)r.X, (int)r.Y, (int)r.Width, (int)r.Height);
                }
            }
            throw new Exception("the test pad's taskbar button was not found");
        }

        // ---------------------------------------------------------------- Our Dock, and the hidden taskbar beside it
        // Without --sim-x the pointer only rests on the dock (and a picture of the dock strip is saved next to
        // the report, to see where the test pad's icon is). With --sim-x <screen x> that icon is pinched twice.
        static SimScript DockScene(MainForm f, string logFile)
        {
            RectD panel;
            if (!f.World.DockPanel(out panel)) throw new Exception("Our Dock is not on screen");
            TestPad pad = new TestPad(true);
            f.Pad = pad;
            pad.Show();
            Application.DoEvents();
            pad.WindowState = FormWindowState.Minimized;
            Application.DoEvents();
            IntPtr dock = Native.FindWindow(null, "Our Dock");
            int clickX = f.Cfg.SimX;
            double aimX = clickX >= 0 ? clickX : (panel.L + panel.R) / 2;
            RectD scr = f.World.Screen;
            Log.Write("DOCK panel " + N(panel.L) + "," + N(panel.T) + " to " + N(panel.R) + "," + N(panel.B));

            SimScript s = new SimScript();
            s.At(0.5, 0.35).Hold(Shape.Open, 900).Hold(Shape.Point, 300);
            s.Glide(Shape.Point, Fx(f, aimX), f.Cfg.ActiveBottom + 0.03, 900).Hold(Shape.Point, 1500);
            s.Do("on dock?", delegate
            {
                double x, y; Cur(out x, out y);
                RectD p; f.World.DockPanel(out p);
                Check("hand at the bottom put the pointer on the dock's row of icons", Math.Abs(y - (p.T + p.B) / 2) <= 3 && x >= p.L && x <= p.R,
                      "pointer " + N(x) + "," + N(y) + ", dock panel " + N(p.L) + "," + N(p.T) + " to " + N(p.R) + "," + N(p.B));
                Native.POINT pt; pt.X = (int)x; pt.Y = (int)y;
                IntPtr under = Native.GetAncestor(Native.WindowFromPoint(pt), Native.GA_ROOT);
                Check("the dock is what is under the pointer", under == dock, null);
                try
                {
                    Native.RECT w; Native.GetWindowRect(dock, out w);
                    if (logFile != null)
                        using (Bitmap b = new Bitmap(w.Width, w.Height))
                        {
                            using (Graphics g = Graphics.FromImage(b)) g.CopyFromScreen(w.Left, w.Top, 0, 0, b.Size);
                            b.Save(logFile + ".png", System.Drawing.Imaging.ImageFormat.Png);
                            report.AppendLine("Picture of the dock strip saved; its left edge is screen x " + w.Left + ", pointer at x " + N(x));
                        }
                }
                catch (Exception ex) { report.AppendLine("picture of the dock not saved: " + ex.Message); }
            });
            if (clickX >= 0 && !f.Cfg.SimHover)
            {
                s.Pinch(Shape.PinchIndex, 280).Hold(Shape.Point, 1300);
                s.Do("restored?", delegate { Check("pinch on the test pad's dock icon opened that window", pad.WindowState == FormWindowState.Normal, "window is " + pad.WindowState); });
                s.Hold(Shape.Point, 400).Pinch(Shape.PinchIndex, 280).Hold(Shape.Point, 1300);
                s.Do("minimised?", delegate { Check("a second pinch on the icon tucked it away again", pad.WindowState == FormWindowState.Minimized, "window is " + pad.WindowState); });
            }
            // beside the dock the bottom edge belongs to the (hidden) taskbar
            s.Hold(Shape.Point, 200).Glide(Shape.Point, Fx(f, scr.L + scr.W * 0.10), f.Cfg.ActiveBottom + 0.03, 700).Hold(Shape.Point, 2000);
            s.Do("taskbar up?", delegate
            {
                double x, y; Cur(out x, out y);
                Native.RECT r; Native.GetWindowRect(Native.FindWindow("Shell_TrayWnd", null), out r);
                Check("beside the dock, the hidden taskbar slid up and the pointer sits on it", r.Top < scr.B - 20 && y >= r.Top && y <= r.Bottom,
                      "taskbar top " + r.Top + " of screen bottom " + N(scr.B) + ", pointer y " + N(y));
            });
            s.Glide(Shape.Point, 0.5, 0.35, 600).Hold(Shape.Point, 400).Away(200);
            return s;
        }

        static SimScript Taskbar(MainForm f)
        {
            RectD dp;
            if (f.World.DockPanel(out dp)) throw new Exception("Our Dock is running and hides the taskbar: use the 'dock' practice run instead");
            TestPad pad = new TestPad(true);
            f.Pad = pad;
            pad.Show();
            Application.DoEvents();
            pad.WindowState = FormWindowState.Minimized;
            Application.DoEvents();
            System.Threading.Thread.Sleep(700);
            Application.DoEvents();
            Rectangle btn = FindTaskbarButton(pad.Text);
            Log.Write("TASKBAR button of the test pad at " + btn);
            double bx = btn.Left + btn.Width / 2.0;
            double tb = f.World.TaskbarY;
            RectD scr = f.World.Screen;

            SimScript s = new SimScript();
            s.At(0.5, 0.35).Hold(Shape.Open, 900).Hold(Shape.Point, 300);
            // down past the bottom of the active area: the pointer should settle on the taskbar
            s.Glide(Shape.Point, Fx(f, bx), f.Cfg.ActiveBottom + 0.03, 900).Hold(Shape.Point, 900);
            s.Do("on taskbar?", delegate
            {
                double x, y; Cur(out x, out y);
                Check("hand at the bottom put the pointer on the taskbar", !double.IsNaN(tb) && Math.Abs(y - tb) <= 2, "pointer y " + N(y) + ", taskbar middle " + N(tb) + ", screen bottom " + N(scr.B));
                Check("pointer is over the test pad's taskbar icon", btn.Contains((int)x, (int)y), "pointer " + N(x) + "," + N(y) + " icon " + btn);
            });
            s.Pinch(Shape.PinchIndex, 280).Hold(Shape.Point, 900);
            s.Do("restored?", delegate { Check("pinch on the taskbar icon opened that window", pad.WindowState == FormWindowState.Normal, "window is " + pad.WindowState); });
            s.Hold(Shape.Point, 500).Pinch(Shape.PinchIndex, 280).Hold(Shape.Point, 900);
            s.Do("minimised?", delegate { Check("a second pinch on the icon tucked it away again", pad.WindowState == FormWindowState.Minimized, "window is " + pad.WindowState); });
            s.Away(200);
            return s;
        }

        // ---------------------------------------------------------------- Our Notch
        static int NotchTabOnDisk()
        {
            try
            {
                IntPtr h = Native.FindWindow(null, "Our Notch");
                uint pid; Native.GetWindowThreadProcessId(h, out pid);
                string dir = Path.GetDirectoryName(System.Diagnostics.Process.GetProcessById((int)pid).MainModule.FileName);
                foreach (string line in File.ReadAllLines(Path.Combine(dir, "settings.ini")))
                    if (line.Trim().StartsWith("LastTab", StringComparison.OrdinalIgnoreCase)) return int.Parse(line.Substring(line.IndexOf('=') + 1).Trim(), Inv);
            }
            catch { }
            return -1;
        }

        static SimScript Notch(MainForm f)
        {
            if (!f.World.NotchExists) throw new Exception("Our Notch is not running, so there is nothing to open");
            int tab0 = NotchTabOnDisk(), tab1 = -2;
            double px = 0, py = 0;
            Cur(out px, out py);
            double startX = px, startY = py;

            SimScript s = new SimScript();
            s.At(0.5, 0.35).Hold(Shape.Open, 900);
            s.Do("before", delegate { Check("notch is closed to begin with", !f.World.NotchOpen, null); });
            s.Glide(Shape.Open, 0.5, 0.06, 500).Hold(Shape.Open, 1300);
            s.Do("open?", delegate
            {
                RectD r; bool have = f.World.NotchRect(out r);
                Check("open hand raised to the top opened the notch", f.World.NotchOpen && f.Engine.IslandMode, have ? "panel " + N(r.L) + "," + N(r.T) + " to " + N(r.R) + "," + N(r.B) : "no panel seen");
            });
            s.Away(400).At(0.34, 0.06).Hold(Shape.Open, 700).Glide(Shape.Open, 0.68, 0.06, 300).Hold(Shape.Open, 1100);
            s.Do("page +1?", delegate
            {
                tab1 = NotchTabOnDisk();
                Check("swipe right moved the notch to the next page", tab0 >= 0 && tab1 == (tab0 + 1) % f.Cfg.NotchTabs && f.World.NotchOpen, "page " + tab0 + " -> " + tab1);
            });
            s.Hold(Shape.Open, 600).Glide(Shape.Open, 0.34, 0.06, 300).Hold(Shape.Open, 1100);
            s.Do("page back?", delegate
            {
                int t = NotchTabOnDisk();
                Check("swipe left moved it back to the page it was on", t == tab0 && f.World.NotchOpen, "page " + tab1 + " -> " + t);
            });
            s.At(Fx(f, f.World.Screen.W * 0.9), Fy(f, f.World.Screen.H * 0.9)).Hold(Shape.Point, 1100);
            s.Do("confined?", delegate
            {
                RectD r; double x, y; Cur(out x, out y);
                bool have = f.World.NotchRect(out r);
                Check("pointing while it is open keeps the pointer inside the notch", have && r.Contains(x, y) && f.World.NotchOpen, "pointer " + N(x) + "," + N(y));
            });
            s.At(0.5, 0.35).Hold(Shape.Fist, 900).Away(900);
            s.Do("closed?", delegate
            {
                double x, y; Cur(out x, out y);
                Check("a fist closed the notch", !f.World.NotchOpen && !f.Engine.IslandMode, null);
                Check("and the pointer went back where it was", Math.Abs(x - startX) < 6 && Math.Abs(y - startY) < 6, "now " + N(x) + "," + N(y) + ", was " + N(startX) + "," + N(startY));
            });
            s.Away(200);
            return s;
        }

        // ---------------------------------------------------------------- slow circles until the real mouse or Esc stops it
        static SimScript Takeover(MainForm f)
        {
            SimScript s = new SimScript();
            s.At(0.5, 0.35).Hold(Shape.Open, 900).Hold(Shape.Point, 300);
            double cx = 0.5, cy = 0.38, r = 0.06;
            s.Glide(Shape.Point, cx + r, cy, 500);
            for (int lap = 0; lap < 5; lap++)
                for (int i = 1; i <= 8; i++)
                {
                    double a = i * Math.PI / 4;
                    s.Glide(Shape.Point, cx + r * Math.Cos(a), cy + r * 1.3 * Math.Sin(a), 300);
                }
            s.Do("not stopped", delegate { Check("the real mouse or Esc stopped the made-up hand", false, "nobody touched the mouse or Esc during the 12 seconds"); });
            return s;
        }

        public static void TakeoverEnded(string why)
        {
            if (why.StartsWith("stopped", StringComparison.Ordinal)) Check("the real mouse or Esc stopped the made-up hand", true, why);
        }
    }
}
