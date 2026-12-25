// Hand Control - "what did you mean to press?"
// A phone keyboard does not take a touch at face value: it works out which key the finger most likely
// meant, from how close each key is and how likely it is to be wanted. This file does the same for the
// eyes and the head pointer. It asks Windows which things near a place can be pressed (buttons, links,
// tabs, list rows, typing boxes), scores each by closeness and likelihood, and names the best one.
// Only positions and kinds are used. Names of buttons are never stored, shown or written to a log.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Windows.Automation;

namespace HandControl
{
    // One thing that can be pressed.
    internal sealed class Target
    {
        public RectD R;
        public double Weight = 1;        // how pressable this kind of thing is (a button more than a column heading)
        public int Key;                  // a number standing for "this thing", to notice what gets pressed often (0 = none)
        public int Kind;                 // for the test report only
    }

    // What was found around one place.
    internal sealed class TargetSet
    {
        public double At;                // when it was asked for (the asker's own clock)
        public double X, Y, ReachX, ReachY;
        public int Under;                // right under X,Y: 0 = nothing to press, 1 = something to press, 2 = text or a typing box
        public double TookMs; public int Probes;
        public readonly List<Target> Items = new List<Target>();

        // Does it still say something about this place, now?
        public bool Covers(double x, double y, double now, double maxAgeMs)
        {
            if (now - At > maxAgeMs) return false;
            double tol = Math.Max(4, 0.3 * Math.Min(ReachX, ReachY));
            return Math.Abs(x - X) <= tol && Math.Abs(y - Y) <= tol;
        }
    }

    internal static class Aim
    {
        // How far a place is from the nearest edge of a thing, across and down (0 inside it).
        public static void Gap(RectD r, double x, double y, out double dx, out double dy)
        {
            dx = x < r.L ? r.L - x : (x > r.R ? x - r.R : 0);
            dy = y < r.T ? r.T - y : (y > r.B ? y - r.B : 0);
        }

        // Where on the thing the pointer should sit: the middle, except that on a long thing (a typing
        // box, a list row, the dock) it stays level with where the look or the pointer was.
        public static void Spot(Target t, double x, double y, out double px, out double py)
        {
            RectD r = t.R;
            px = (r.L + r.R) / 2; py = (r.T + r.B) / 2;
            double half = Math.Min(r.W, r.H) / 2;
            if (r.W > 4 * r.H) { double l = r.L + half, rr = r.R - half; px = x < l ? l : (x > rr ? rr : x); }
            else if (r.H > 4 * r.W) { double tp = r.T + half, b = r.B - half; py = y < tp ? tp : (y > b ? b : y); }
        }

        // The thing most likely meant by a look or a press at (x, y), or null when nothing is near enough.
        // sx, sy: one typical miss across and down, in pixels. reach: how many misses away still counts.
        // used: how often each thing was pressed before (may be null). maxDist: never move further than this (0 = no limit).
        public static Target Pick(List<Target> items, double x, double y, double sx, double sy, double reach,
                                  Dictionary<int, int> used, double maxDist, out double px, out double py)
        {
            px = x; py = y;
            if (items == null || sx <= 0 || sy <= 0) return null;
            Target best = null; double bestScore = 0, bestArea = 0;
            for (int i = 0; i < items.Count; i++)
            {
                Target t = items[i];
                double dx, dy;
                Gap(t.R, x, y, out dx, out dy);
                double ux = dx / sx, uy = dy / sy, m2 = ux * ux + uy * uy;
                if (m2 > reach * reach) continue;
                double qx, qy;
                Spot(t, x, y, out qx, out qy);
                if (maxDist > 0 && Math.Sqrt((qx - x) * (qx - x) + (qy - y) * (qy - y)) > maxDist) continue;
                double w = t.Weight; int n;
                if (used != null && t.Key != 0 && used.TryGetValue(t.Key, out n)) w *= 1 + 0.15 * Math.Min(n, 4);
                double score = w * Math.Exp(-0.5 * m2), area = t.R.W * t.R.H;
                // equally likely (the place is inside both): the smaller thing is the more exact answer
                if (best == null || score > bestScore + 1e-9 || (Math.Abs(score - bestScore) <= 1e-9 && area < bestArea))
                {
                    best = t; bestScore = score; bestArea = area; px = qx; py = qy;
                }
            }
            return best;
        }
    }

    // Asks Windows what can be pressed around a place. Asking can take a moment and must never hold
    // up the pointer, so it happens on a thread of its own: Near() answers at once with what is known
    // and has the place looked at afresh for next time.
    internal sealed class TargetFinder : IDisposable
    {
        readonly object gate = new object();
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly ManualResetEvent done = new ManualResetEvent(false);
        readonly int ownPid = Process.GetCurrentProcess().Id;
        Thread worker; volatile bool stop;
        TargetSet latest;
        bool pending; double reqX, reqY, reqRx, reqRy, reqNow;
        public int Lookups;              // how many times Windows was asked
        public string LastError = "";

        public const int BudgetMs = 350;                 // one look-round never takes longer than this

        bool Fresh(TargetSet s, double x, double y, double rx, double ry, double now)
        {
            return s != null && s.Covers(x, y, now, 350) && s.ReachX >= rx * 0.8 && s.ReachY >= ry * 0.8 && s.ReachX <= rx * 2.5;
        }

        // waitMs > 0: when nothing fresh is known, wait up to that long for the answer (used at the moment of decision only).
        public TargetSet Near(double x, double y, double rx, double ry, double now, int waitMs)
        {
            TargetSet have; bool ask;
            lock (gate)
            {
                have = latest;
                ask = !Fresh(have, x, y, rx, ry, now);
                if (ask) { reqX = x; reqY = y; reqRx = rx; reqRy = ry; reqNow = now; pending = true; done.Reset(); }
            }
            if (!ask) return have;
            if (worker == null)
            {
                worker = new Thread(Run);
                worker.IsBackground = true; worker.Name = "targets";
                worker.Start();
            }
            wake.Set();
            if (waitMs > 0 && done.WaitOne(waitMs)) lock (gate) have = latest;
            return have;
        }

        void Run()
        {
            while (!stop)
            {
                wake.WaitOne(1000);
                if (stop) break;
                double x, y, rx, ry, now;
                lock (gate)
                {
                    if (!pending) continue;
                    pending = false; x = reqX; y = reqY; rx = reqRx; ry = reqRy; now = reqNow;
                }
                TargetSet set = null;
                try { set = Scan(x, y, rx, ry, ownPid); }
                catch (Exception ex) { LastError = ex.GetType().Name; }
                if (set == null) { set = new TargetSet(); set.X = x; set.Y = y; set.ReachX = rx; set.ReachY = ry; set.Under = 2; }   // could not look: change nothing
                set.At = now;
                lock (gate) { latest = set; Lookups++; if (!pending) done.Set(); }
            }
        }

        public void Dispose() { stop = true; wake.Set(); }

        // ---- the look-round itself

        static double Pressable(ControlType ct)
        {
            if (ct == ControlType.Button || ct == ControlType.Hyperlink || ct == ControlType.TabItem || ct == ControlType.MenuItem ||
                ct == ControlType.CheckBox || ct == ControlType.RadioButton || ct == ControlType.SplitButton) return 1.0;
            if (ct == ControlType.ComboBox) return 0.9;
            if (ct == ControlType.ListItem || ct == ControlType.TreeItem || ct == ControlType.Edit) return 0.8;
            if (ct == ControlType.DataItem) return 0.7;
            if (ct == ControlType.HeaderItem || ct == ControlType.Slider) return 0.6;
            return 0;
        }

        static TargetSet Scan(double x, double y, double rx, double ry, int ownPid) { return new Sweep(x, y, rx, ry, ownPid, false).Run(); }

        // anywhere: testing only - also look at places off the screen (a test window parked out of sight)
        static TargetSet Scan(double x, double y, double rx, double ry, int ownPid, bool anywhere) { return new Sweep(x, y, rx, ry, ownPid, anywhere).Run(); }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int X, Y; public POINT(int x, int y) { X = x; Y = y; } }
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern IntPtr GetAncestor(IntPtr h, uint flags);

        static IntPtr TopWindowAt(double px, double py)
        {
            IntPtr h = WindowFromPoint(new POINT((int)px, (int)py));
            return h == IntPtr.Zero ? h : GetAncestor(h, 2);
        }

        // One look-round. It asks Windows what is at a couple of dozen places, the middle first and then
        // spiralling outwards, and for each thing it lands on it also lists what sits beside it (the other
        // buttons of a toolbar, the other rows of a list), so small things between the places are not missed.
        sealed class Sweep
        {
            readonly double x, y, rx, ry, maxW, maxH, rowH;
            readonly int ownPid; readonly bool anywhere;
            readonly Stopwatch sw = Stopwatch.StartNew();
            readonly TargetSet set = new TargetSet();
            readonly System.Drawing.Rectangle sb = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            readonly CacheRequest cr = new CacheRequest();
            readonly TreeWalker walker = TreeWalker.ControlViewWalker;
            readonly Dictionary<string, bool> seen = new Dictionary<string, bool>(), opened = new Dictionary<string, bool>();
            int openedCount;

            public Sweep(double x, double y, double rx, double ry, int ownPid, bool anywhere)
            {
                this.x = x; this.y = y; this.rx = rx; this.ry = ry; this.ownPid = ownPid; this.anywhere = anywhere;
                set.X = x; set.Y = y; set.ReachX = rx; set.ReachY = ry;
                maxW = sb.Width * 0.45; maxH = sb.Height * 0.30; rowH = sb.Height * 0.06;
                cr.Add(AutomationElement.ControlTypeProperty);
                cr.Add(AutomationElement.BoundingRectangleProperty);
                cr.Add(AutomationElement.IsEnabledProperty);
                cr.Add(AutomationElement.IsOffscreenProperty);
                cr.Add(AutomationElement.ProcessIdProperty);
                cr.Add(AutomationElement.NameProperty);
                try { string desk = Id(AutomationElement.RootElement); if (desk != null) opened[desk] = true; } catch (Exception) { }   // never list the whole desktop
            }

            public TargetSet Run()
            {
                int n = rx < 140 ? 13 : 25;
                for (int k = 0; k < n; k++)
                {
                    if (k > 0 && sw.ElapsedMilliseconds > BudgetMs) break;
                    double r = Math.Sqrt(k / (double)(n - 1)), a = k * 2.39996323;
                    double px = x + r * Math.Cos(a) * rx, py = y + r * Math.Sin(a) * ry;
                    if (!anywhere && (px < sb.Left || px >= sb.Right || py < sb.Top || py >= sb.Bottom)) continue;
                    set.Probes++;
                    try { Probe(px, py, k == 0); }
                    catch (Exception) { if (k == 0) set.Under = 2; }     // could not tell what is under the pointer: leave the press alone
                }
                set.TookMs = sw.Elapsed.TotalMilliseconds;
                return set;
            }

            static string Id(AutomationElement e)
            {
                int[] r = e.GetRuntimeId();
                return r == null || r.Length == 0 ? null : string.Join(".", r);
            }

            void Probe(double px, double py, bool middle)
            {
                AutomationElement e;
                using (cr.Activate()) e = AutomationElement.FromPoint(new System.Windows.Point(px, py));
                IntPtr top = TopWindowAt(px, py);
                bool text = false, edit = false;
                AutomationElement hit = null, box = null;
                for (int level = 0; e != null && level < 5; level++)
                {
                    ControlType ct = e.Cached.ControlType;
                    if (level == 0 && (ct == ControlType.Text || ct == ControlType.Document)) text = true;
                    if (Pressable(ct) > 0) { hit = e; edit = ct == ControlType.Edit; break; }
                    if (box == null && ct != ControlType.Text && ct != ControlType.Image) box = e;
                    if (ct == ControlType.Window || ct == ControlType.Document) break;
                    e = walker.GetParent(e, cr);
                }
                if (middle) set.Under = hit != null ? (edit ? 2 : 1) : (text ? 2 : 0);
                if (hit != null)
                {
                    Add(hit, IntPtr.Zero);
                    AutomationElement parent = walker.GetParent(hit, cr);
                    if (parent != null) Open(parent, 1, top);
                }
                else if (box != null) Open(box, 2, top);
            }

            // List what is inside a thing and keep what can be pressed and lies within reach.
            void Open(AutomationElement el, int depth, IntPtr top)
            {
                if (openedCount >= 16 || sw.ElapsedMilliseconds > BudgetMs) return;
                string id = Id(el);
                if (id == null || opened.ContainsKey(id)) return;
                opened[id] = true; openedCount++;
                AutomationElementCollection kids;
                using (cr.Activate()) kids = el.FindAll(TreeScope.Children, Condition.TrueCondition);
                int n = 0;
                foreach (AutomationElement c in kids)
                {
                    if (++n > 300) break;
                    System.Windows.Rect b = c.Cached.BoundingRectangle;
                    if (b.IsEmpty || double.IsInfinity(b.Width) || b.Right < x - rx || b.Left > x + rx || b.Bottom < y - ry || b.Top > y + ry) continue;
                    ControlType ct = c.Cached.ControlType;
                    if (Pressable(ct) > 0) Add(c, top);
                    else if (depth > 1 && ct != ControlType.Text && ct != ControlType.Image && ct != ControlType.Separator) Open(c, depth - 1, top);
                }
            }

            // top: for a thing found by listing, not by looking, the window it must be showing in.
            void Add(AutomationElement e, IntPtr top)
            {
                ControlType ct = e.Cached.ControlType;
                double w = Pressable(ct);
                System.Windows.Rect b = e.Cached.BoundingRectangle;
                if (w <= 0 || b.IsEmpty || double.IsInfinity(b.Width) || b.Width < 8 || b.Height < 8 || b.Height > maxH || (b.Width > maxW && b.Height > rowH)) return;
                if (!e.Cached.IsEnabled || (!anywhere && e.Cached.IsOffscreen) || e.Cached.ProcessId == ownPid) return;
                string id = ((int)b.Left) + "," + ((int)b.Top) + "," + ((int)b.Right) + "," + ((int)b.Bottom);
                if (seen.ContainsKey(id)) return;
                if (top != IntPtr.Zero && TopWindowAt((b.Left + b.Right) / 2, (b.Top + b.Bottom) / 2) != top) return;    // another window lies over it
                seen[id] = true;
                Target t = new Target();
                t.R = new RectD(b.Left, b.Top, b.Right, b.Bottom);
                t.Weight = w; t.Kind = ct.Id;
                string name = e.Cached.Name;
                t.Key = string.IsNullOrEmpty(name) ? 0 : unchecked(ct.Id * 397 ^ name.GetHashCode());
                if (t.Key == 0 && !string.IsNullOrEmpty(name)) t.Key = 1;
                set.Items.Add(t);
            }
        }

        // Testing: look round one place right now and write what was found (counts, kinds and sizes; no names).
        public static int Report(string where, string file)
        {
            StringBuilder sb = new StringBuilder();
            try
            {
                string[] p = where.Split(',');
                double x = double.Parse(p[0].Trim(), CultureInfo.InvariantCulture), y = double.Parse(p[1].Trim(), CultureInfo.InvariantCulture);
                int own = Process.GetCurrentProcess().Id;
                System.Drawing.Rectangle s = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
                sb.AppendLine("screen " + s.Width + "x" + s.Height + ", place " + x.ToString("0", CultureInfo.InvariantCulture) + "," + y.ToString("0", CultureInfo.InvariantCulture));
                // what kind of thing Windows reports at the place itself and round it, and which program it belongs to (kinds only)
                Dictionary<string, int> raw = new Dictionary<string, int>();
                for (int j = -1; j <= 1; j++)
                    for (int i = -2; i <= 2; i++)
                    {
                        string what;
                        try
                        {
                            AutomationElement e = AutomationElement.FromPoint(new System.Windows.Point(x + i * 150, y + j * 150));
                            string chain = "";
                            AutomationElement q = e;
                            for (int level = 0; q != null && level < 4; level++)
                            {
                                chain += (level > 0 ? "<" : "") + q.Current.ControlType.ProgrammaticName.Replace("ControlType.", "");
                                q = TreeWalker.ControlViewWalker.GetParent(q);
                            }
                            string prog = "?";
                            try { prog = Process.GetProcessById(e.Current.ProcessId).ProcessName; } catch { }
                            what = prog + " [" + e.Current.FrameworkId + "] " + chain;
                        }
                        catch (Exception ex) { what = "error " + ex.GetType().Name; }
                        int n; raw.TryGetValue(what, out n); raw[what] = n + 1;
                    }
                foreach (KeyValuePair<string, int> kv in raw) sb.AppendLine("  seen " + kv.Value + "x: " + kv.Key);
                double[][] reaches = { new double[] { 280, 274 }, new double[] { 280, 274 }, new double[] { 69, 69 } };
                string[] label = { "eye reach, first time", "eye reach, again", "click reach" };
                for (int r = 0; r < reaches.Length; r++)
                {
                    bool off = x < s.Left || x >= s.Right || y < s.Top || y >= s.Bottom;
                    TargetSet set = Scan(x, y, reaches[r][0], reaches[r][1], own, off);
                    Dictionary<int, int> kinds = new Dictionary<int, int>();
                    foreach (Target t in set.Items) { int n; kinds.TryGetValue(t.Kind, out n); kinds[t.Kind] = n + 1; }
                    sb.Append(label[r] + ": " + set.Items.Count + " things in " + Math.Round(set.TookMs) + " ms from " + set.Probes + " places, under the middle = " +
                              (set.Under == 0 ? "nothing to press" : set.Under == 1 ? "something to press" : "text") + "; kinds:");
                    foreach (KeyValuePair<int, int> kv in kinds)
                    {
                        ControlType ct = ControlType.LookupById(kv.Key);
                        sb.Append(" " + (ct != null ? ct.ProgrammaticName.Replace("ControlType.", "") : kv.Key.ToString(CultureInfo.InvariantCulture)) + "=" + kv.Value);
                    }
                    sb.AppendLine();
                    if (r == 1)
                    {
                        double px, py;
                        Target best = Aim.Pick(set.Items, x, y, 233, 228, 1.2, null, 409, out px, out py);
                        sb.AppendLine("  the pick: " + (best == null ? "none" : Math.Round(best.R.W) + "x" + Math.Round(best.R.H) + " thing, pointer would go " +
                                      Math.Round(px - x) + " across and " + Math.Round(py - y) + " down from the place"));
                    }
                    if (r == 2)
                    {
                        double px = x, py = y;
                        Target best = null;
                        if (set.Under == 0) best = Aim.Pick(set.Items, x, y, reaches[r][0], reaches[r][1], 1.0, null, 0, out px, out py);
                        sb.AppendLine("  a press here: " + (set.Under != 0 ? "stays where it is" : best == null ? "stays where it is (nothing close enough)" :
                                      "goes to the " + Math.Round(best.R.W) + "x" + Math.Round(best.R.H) + " thing, " + Math.Round(px - x) + " across and " + Math.Round(py - y) + " down"));
                    }
                }
            }
            catch (Exception ex) { sb.AppendLine("FAILED " + ex.GetType().Name + ": " + ex.Message); }
            try { File.WriteAllText(file, sb.ToString(), Encoding.UTF8); } catch { }
            return 0;
        }
    }
}
