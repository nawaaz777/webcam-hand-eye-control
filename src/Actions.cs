// Hand Control - the real pointer, buttons and keys (SendInput), the notch and the taskbar seen from outside.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace HandControl
{
    // Sends pointer movement, clicks and keys to Windows. Everything it sends is marked,
    // so the watchers in Hooks.cs can tell it apart from the real mouse and keyboard.
    internal sealed class RealActions : IActions
    {
        public static readonly IntPtr Tag = new IntPtr(0x48434F4E);   // "HCON"
        public bool DryRun;                       // log only, send nothing
        public Action<string> OnNote;
        public int Sent;

        double tx, ty, cx, cy;
        bool moving, haveC;
        readonly List<Step> queue = new List<Step>();
        sealed class Step { public double Due; public Action Run; }
        readonly Stopwatch clock;

        public RealActions(Stopwatch clock) { this.clock = clock; }

        double Now { get { return clock.Elapsed.TotalMilliseconds; } }

        // ---- pointer
        public void GetCursor(out double x, out double y)
        {
            Native.POINT p;
            Native.GetCursorPos(out p);
            x = p.X; y = p.Y;
        }

        public void MoveTo(double x, double y, bool snap)
        {
            tx = x; ty = y;
            if (!haveC) { GetCursor(out cx, out cy); haveC = true; }
            if (snap) { cx = x; cy = y; moving = false; SendMove(x, y); }
            else moving = true;
        }

        public void CancelMove() { moving = false; haveC = false; queue.Clear(); }

        // Called about 60 times a second: glides the pointer towards where the hand points,
        // so it looks smooth even though the camera is only read about 15 times a second.
        public void Tick(double dtMs)
        {
            double now = Now;
            while (queue.Count > 0 && queue[0].Due <= now)
            {
                Step s = queue[0];
                queue.RemoveAt(0);
                try { s.Run(); } catch (Exception ex) { Log.Error("step", ex); }
            }
            if (!moving) return;
            double k = 1.0 - Math.Exp(-dtMs / 45.0);
            double nx = cx + (tx - cx) * k, ny = cy + (ty - cy) * k;
            if (Math.Abs(tx - nx) < 0.6 && Math.Abs(ty - ny) < 0.6) { nx = tx; ny = ty; moving = false; }
            if ((int)Math.Round(nx) != (int)Math.Round(cx) || (int)Math.Round(ny) != (int)Math.Round(cy) || !moving) SendMove(nx, ny);
            cx = nx; cy = ny;
        }

        void Flush()
        {
            if (moving) { cx = tx; cy = ty; moving = false; SendMove(cx, cy); }
        }

        public void After(double ms, Action a)
        {
            Step s = new Step(); s.Due = Now + ms; s.Run = a;
            int i = queue.Count;
            while (i > 0 && queue[i - 1].Due > s.Due) i--;
            queue.Insert(i, s);
        }

        void SendMove(double x, double y)
        {
            int vx = Native.GetSystemMetrics(Native.SM_XVIRTUALSCREEN), vy = Native.GetSystemMetrics(Native.SM_YVIRTUALSCREEN);
            int vw = Native.GetSystemMetrics(Native.SM_CXVIRTUALSCREEN), vh = Native.GetSystemMetrics(Native.SM_CYVIRTUALSCREEN);
            if (vw < 2 || vh < 2) return;
            Native.INPUT i = new Native.INPUT();
            i.type = Native.INPUT_MOUSE;
            // +0.5 pixel so Windows rounds back to exactly this pixel
            i.u.mi.dx = (int)Math.Round((x - vx + 0.5) * 65536.0 / vw);
            i.u.mi.dy = (int)Math.Round((y - vy + 0.5) * 65536.0 / vh);
            i.u.mi.dwFlags = Native.MOUSEEVENTF_MOVE | Native.MOUSEEVENTF_ABSOLUTE | Native.MOUSEEVENTF_VIRTUALDESK;
            i.u.mi.dwExtraInfo = Tag;
            Send(i, null);
        }

        void Mouse(uint flags, uint data, string what)
        {
            Native.INPUT i = new Native.INPUT();
            i.type = Native.INPUT_MOUSE;
            i.u.mi.dwFlags = flags; i.u.mi.mouseData = data; i.u.mi.dwExtraInfo = Tag;
            Send(i, what);
        }

        void Send(Native.INPUT i, string what)
        {
            if (what != null) Log.Write("SEND " + what);
            if (DryRun) return;
            Native.INPUT[] a = { i };
            uint n = Native.SendInput(1, a, Marshal.SizeOf(typeof(Native.INPUT)));
            if (n == 1) Sent++;
            else if (what != null) Log.Write("SEND FAILED " + what + " error " + Marshal.GetLastWin32Error());
        }

        // ---- buttons, wheel, keys
        public void LeftDown() { Flush(); Mouse(Native.MOUSEEVENTF_LEFTDOWN, 0, "left down"); }
        public void LeftUp() { Flush(); Mouse(Native.MOUSEEVENTF_LEFTUP, 0, "left up"); }
        public void LeftClick() { LeftDown(); Mouse(Native.MOUSEEVENTF_LEFTUP, 0, "left up"); }
        public void RightClick() { Flush(); Mouse(Native.MOUSEEVENTF_RIGHTDOWN, 0, "right down"); Mouse(Native.MOUSEEVENTF_RIGHTUP, 0, "right up"); }
        public void MiddleClick() { Flush(); Mouse(Native.MOUSEEVENTF_MIDDLEDOWN, 0, "middle down"); Mouse(Native.MOUSEEVENTF_MIDDLEUP, 0, "middle up"); }
        public void Wheel(int delta) { Mouse(Native.MOUSEEVENTF_WHEEL, unchecked((uint)delta), "wheel " + delta.ToString(CultureInfo.InvariantCulture)); }

        public void Key(ushort vk)
        {
            Native.INPUT d = new Native.INPUT();
            d.type = Native.INPUT_KEYBOARD;
            d.u.ki.wVk = vk; d.u.ki.dwExtraInfo = Tag;
            bool ext = vk >= 0xA6 && vk <= 0xB7;       // media keys are "extended" keys
            d.u.ki.dwFlags = ext ? Native.KEYEVENTF_EXTENDEDKEY : 0;
            Send(d, "key 0x" + vk.ToString("X2", CultureInfo.InvariantCulture));
            d.u.ki.dwFlags |= Native.KEYEVENTF_KEYUP;
            Send(d, null);
        }

        public void Note(string text)
        {
            Log.Write("NOTE " + text);
            if (OnNote != null) OnNote(text);
        }
    }

    // The screen, the taskbar and Our Notch, all looked at from outside. Nothing in the notch's
    // or the taskbar's own folders is touched: we only look at their windows and move / click the pointer.
    internal sealed class RealWorld : IWorld
    {
        readonly Settings cfg;
        readonly RealActions act;
        readonly Stopwatch clock;

        // Sizes taken from Our Notch's layout (logical pixels): window 720 wide, open panel 640 wide,
        // page buttons (NotchTabs of them, 8 today) 44 apart in a centred row whose middle is 22 below the top of the panel.
        const double NotchWinW = 720, OpenW = 640, TabPitch = 44, TabRowMid = 22, ParkY = 4;

        IntPtr notchHwnd; double notchCheckedAt = -1e9;
        Native.RECT notchWin; double scale = 1;
        double rectAt = -1e9; RectD rectCache; bool rectOk;
        double openAt = -1e9; bool openCache;
        int tabIndex = -1;

        public RealWorld(Settings cfg, RealActions act, Stopwatch clock) { this.cfg = cfg; this.act = act; this.clock = clock; }

        double Now { get { return clock.Elapsed.TotalMilliseconds; } }

        public RectD Screen
        {
            get
            {
                System.Drawing.Rectangle b = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                return new RectD(b.Left, b.Top, b.Right, b.Bottom);
            }
        }

        // The Windows taskbar along the bottom of the main screen: its middle line, or NaN if there is none.
        // A taskbar that is hiding itself (Our Dock sets it to) gives the very bottom edge of the screen
        // instead: resting the pointer there is what makes it slide up, and then its middle is returned.
        public double TaskbarY
        {
            get
            {
                IntPtr tb = Native.FindWindow("Shell_TrayWnd", null);
                Native.RECT r;
                if (tb == IntPtr.Zero || !Native.GetWindowRect(tb, out r)) return double.NaN;
                RectD s = Screen;
                if (r.Width < s.W * 0.6 || r.Bottom < s.B - 4 || r.Height > s.H * 0.25) return double.NaN;
                double top = Math.Max(r.Top, s.T), bottom = Math.Min(r.Bottom, s.B);
                if (bottom - top < 8) return s.B - 1;
                return (top + bottom) / 2.0;
            }
        }

        // Our Dock, looked at from outside: the dark panel its icons sit on, in screen pixels.
        // Its window is much taller than the panel (room for the icons to grow), so the panel is taken
        // from the dock's blur windows, or worked out from the icon size in its settings when blur is off.
        double dockAt = -1e9; bool dockOk; RectD dockCache;

        public bool DockPanel(out RectD panel)
        {
            double now = Now;
            if (now - dockAt < 400) { panel = dockCache; return dockOk; }
            dockAt = now;
            dockOk = false;
            panel = dockCache;
            IntPtr dock = Native.FindWindow(null, "Our Dock");
            Native.RECT w;
            if (dock == IntPtr.Zero || !Native.IsWindowVisible(dock) || !Native.GetWindowRect(dock, out w) || w.Width < 50) return false;
            RectD s = Screen;
            if (w.Bottom < s.B - s.H * 0.2) return false;                      // not along the bottom
            double l = 1e9, t = 1e9, r = -1e9, b = -1e9;
            IntPtr h = IntPtr.Zero;
            for (int i = 0; i < 8; i++)
            {
                h = Native.FindWindowEx(IntPtr.Zero, h, null, "Our Dock backdrop");
                if (h == IntPtr.Zero) break;
                Native.RECT q;
                if (!Native.IsWindowVisible(h) || !Native.GetWindowRect(h, out q) || q.Width < 20) continue;
                l = Math.Min(l, q.Left); t = Math.Min(t, q.Top); r = Math.Max(r, q.Right); b = Math.Max(b, q.Bottom);
            }
            if (r > l)
                dockCache = new RectD(l, t, r, b);
            else
            {
                // no blur windows: panel = icon + 18 high, 6 above the bottom edge (logical pixels, from Our Dock's layout)
                double ui = Native.GetDpiForSystem() / 96.0, icon = 48;
                try
                {
                    uint pid; Native.GetWindowThreadProcessId(dock, out pid);
                    string dir = Path.GetDirectoryName(Process.GetProcessById((int)pid).MainModule.FileName);
                    foreach (string line in File.ReadAllLines(Path.Combine(dir, "settings.ini")))
                    {
                        string x = line.Trim(); double v;
                        if (x.StartsWith("IconSize", StringComparison.OrdinalIgnoreCase) && x.IndexOf('=') > 0 &&
                            double.TryParse(x.Substring(x.IndexOf('=') + 1).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v) && v >= 16 && v <= 128) icon = v;
                    }
                }
                catch { }
                double bottom = w.Bottom - 6 * ui;
                dockCache = new RectD(w.Left + w.Width * 0.15, bottom - (icon + 18) * ui, w.Right - w.Width * 0.15, bottom);
            }
            panel = dockCache;
            dockOk = true;
            return true;
        }

        // Where the pointer should sit when the hand is at the bottom of its area: on the dock's icons
        // when the pointer is over the dock, otherwise on the taskbar.
        public double BarY(double x)
        {
            RectD d;
            if (DockPanel(out d) && x >= d.L - d.H * 0.4 && x <= d.R + d.H * 0.4) return (d.T + d.B) / 2.0;
            return TaskbarY;
        }

        // ---- what can be pressed near a place (Targets.cs does the asking, on its own thread)
        TargetFinder finder; int lookupsLogged;

        public TargetSet TargetsNear(double x, double y, double reachX, double reachY, double now, int waitMs)
        {
            if (finder == null) finder = new TargetFinder();
            TargetSet have = finder.Near(x, y, reachX, reachY, now, waitMs);
            if (have == null) return null;
            if (finder.Lookups != lookupsLogged)
            {
                lookupsLogged = finder.Lookups;
                Log.Write("TARGETS " + have.Items.Count + " things within " + Math.Round(have.ReachX) + "x" + Math.Round(have.ReachY) + " px, asked " + have.Probes + " places in " + Math.Round(have.TookMs) + " ms" +
                          (finder.LastError.Length > 0 ? " (last error " + finder.LastError + ")" : ""));
            }
            // Our Dock draws its own icons, so Windows cannot name them: the whole panel counts as one long thing to press
            RectD d;
            if (!DockPanel(out d)) return have;
            TargetSet with = new TargetSet();
            with.At = have.At; with.X = have.X; with.Y = have.Y; with.ReachX = have.ReachX; with.ReachY = have.ReachY;
            with.Under = d.Contains(have.X, have.Y) ? 1 : have.Under; with.TookMs = have.TookMs; with.Probes = have.Probes;
            with.Items.AddRange(have.Items);
            Target dock = new Target();
            dock.R = d; dock.Key = 0x444F434B;
            with.Items.Add(dock);
            return with;
        }

        bool FindNotch()
        {
            double now = Now;
            if (now - notchCheckedAt > 1000)
            {
                notchCheckedAt = now;
                IntPtr h = Native.FindWindow(null, "Our Notch");
                if (h != IntPtr.Zero && Native.ClassOf(h).StartsWith("HwndWrapper", StringComparison.Ordinal) && Native.IsWindowVisible(h)) notchHwnd = h;
                else notchHwnd = IntPtr.Zero;
            }
            if (notchHwnd == IntPtr.Zero) return false;
            if (!Native.GetWindowRect(notchHwnd, out notchWin) || notchWin.Width < 50) { notchHwnd = IntPtr.Zero; return false; }
            scale = notchWin.Width / NotchWinW;
            return true;
        }

        public bool NotchExists { get { return FindNotch(); } }

        double Cx { get { return (notchWin.Left + notchWin.Right) / 2.0; } }

        bool Hit(double x, double y)
        {
            Native.POINT p; p.X = (int)Math.Round(x); p.Y = (int)Math.Round(y);
            IntPtr w = Native.WindowFromPoint(p);
            if (w == IntPtr.Zero) return false;
            return w == notchHwnd || Native.GetAncestor(w, Native.GA_ROOT) == notchHwnd;
        }

        // The notch window is see-through where nothing is drawn, so Windows only reports it
        // under a point where the black shape really is. Wide enough = the panel is open.
        public bool NotchOpen
        {
            get
            {
                if (!FindNotch()) return false;
                double now = Now;
                if (now - openAt < 60) return openCache;
                openAt = now;
                double y = notchWin.Top + 30 * scale;
                openCache = Hit(Cx + 280 * scale, y) && Hit(Cx - 280 * scale, y);
                return openCache;
            }
        }

        // First row from the top of the window where the notch is solid (0 for a notch, about 7 for the pill style).
        double TopInset()
        {
            for (int d = 1; d <= 16; d++) if (Hit(Cx, notchWin.Top + d * scale)) return d - 1;
            return 0;
        }

        public bool NotchRect(out RectD r)
        {
            r = rectCache;
            if (!FindNotch()) return false;
            double now = Now;
            if (now - rectAt < 250) return rectOk;
            rectAt = now;
            rectOk = false;
            if (!NotchOpen) return false;
            // walk down the middle until the panel ends
            double bottom = -1;
            double x = Cx + 150 * scale;
            for (double d = 40; d <= 356; d += 6)
            {
                if (Hit(x, notchWin.Top + d * scale)) bottom = d; else if (bottom > 0) break;
            }
            if (bottom < 60) return false;
            double inset = TopInset();
            double pad = 10 * scale;
            rectCache = new RectD(Cx - OpenW / 2 * scale + pad, notchWin.Top + (inset + 6) * scale,
                                  Cx + OpenW / 2 * scale - pad, notchWin.Top + bottom * scale - pad * 0.5);
            r = rectCache;
            rectOk = true;
            return true;
        }

        void Park()
        {
            act.MoveTo(Cx, notchWin.Top + (TopInset() + ParkY) * scale, true);
        }

        public void NotchOpenNow()
        {
            if (!FindNotch()) return;
            tabIndex = ReadTab();
            Park();                                   // resting the pointer on the notch opens it
            Log.Write("NOTCH open at " + Cx.ToString("0", CultureInfo.InvariantCulture) + "," + notchWin.Top);
        }

        public void NotchClose(double backX, double backY, bool haveBack)
        {
            if (!FindNotch()) return;
            // A pinned panel holds the keyboard: Esc is its own way to close and hand the keyboard back.
            if (Native.GetForegroundWindow() == notchHwnd) act.Key(Native.VK_ESCAPE);
            RectD s = Screen;
            double x = backX, y = backY;
            bool inside = Math.Abs(x - Cx) < 380 * scale && y < notchWin.Top + 380 * scale;
            if (!haveBack || inside) { x = (s.L + s.R) / 2; y = s.T + s.H * 0.6; }
            act.MoveTo(x, y, true);
            Log.Write("NOTCH close, pointer back to " + x.ToString("0", CultureInfo.InvariantCulture) + "," + y.ToString("0", CultureInfo.InvariantCulture));
        }

        // Our Notch keeps the page it is on in its settings file. Reading it is the only use made of that file.
        int ReadTab()
        {
            try
            {
                uint pid;
                Native.GetWindowThreadProcessId(notchHwnd, out pid);
                string dir = Path.GetDirectoryName(Process.GetProcessById((int)pid).MainModule.FileName);
                foreach (string line in File.ReadAllLines(Path.Combine(dir, "settings.ini")))
                {
                    string t = line.Trim();
                    if (t.StartsWith("LastTab", StringComparison.OrdinalIgnoreCase))
                    {
                        int eq = t.IndexOf('=');
                        int v;
                        if (eq > 0 && int.TryParse(t.Substring(eq + 1).Trim(), NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
                    }
                }
            }
            catch (Exception ex) { Log.Write("NOTCH tab read failed: " + ex.Message); }
            return -1;
        }

        public void NotchTab(int dir)
        {
            if (!FindNotch()) return;
            int n = cfg.NotchTabs;
            int cur = ReadTab();
            if (cur < 0) cur = tabIndex < 0 ? 0 : tabIndex;
            int target = ((cur + dir) % n + n) % n;
            tabIndex = target;
            double x = Cx + (target - (n - 1) / 2.0) * TabPitch * scale;
            double y = notchWin.Top + (TopInset() + TabRowMid) * scale;
            Log.Write("NOTCH page " + cur + " -> " + target);
            act.MoveTo(x, y, true);
            act.After(90, delegate { if (NotchOpen) act.LeftClick(); else Log.Write("NOTCH page click skipped, panel not open"); });
            act.After(260, delegate { if (FindNotch()) Park(); });
        }

        public void NotchPlayPause()
        {
            if (!FindNotch()) return;
            Park();
            act.After(60, delegate { act.MiddleClick(); });   // Our Notch: middle-click = play / pause
        }
    }
}
