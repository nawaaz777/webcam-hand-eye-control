// Hand Control - checks of the gesture logic with a made-up hand and a pretend PC.
// Nothing real is moved or clicked here. Run with:  HandControl.exe --selftest C:\some\file.txt
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;

namespace HandControl
{
    internal sealed class FakeActions : IActions
    {
        public readonly List<string> Events = new List<string>();
        public double X = 1000, Y = 1000;
        public double MinX, MaxX, MinY, MaxY; bool track;
        public int Moves;

        public void StartRange() { track = true; MinX = MaxX = X; MinY = MaxY = Y; }
        public void MoveTo(double x, double y, bool snap)
        {
            X = x; Y = y; Moves++;
            if (track) { MinX = Math.Min(MinX, x); MaxX = Math.Max(MaxX, x); MinY = Math.Min(MinY, y); MaxY = Math.Max(MaxY, y); }
        }
        public void CancelMove() { }
        public void LeftDown() { Events.Add("down@" + P()); }
        public void LeftUp() { Events.Add("up@" + P()); }
        public void RightClick() { Events.Add("right@" + P()); }
        public void Wheel(int delta) { Events.Add("wheel" + delta.ToString(CultureInfo.InvariantCulture)); }
        public void Key(ushort vk) { Events.Add("key" + vk.ToString("X2", CultureInfo.InvariantCulture)); }
        public void Note(string text) { Events.Add("note:" + text); }
        public void GetCursor(out double x, out double y) { x = X; y = Y; }
        string P() { return Math.Round(X).ToString(CultureInfo.InvariantCulture) + "," + Math.Round(Y).ToString(CultureInfo.InvariantCulture); }

        public int Count(string prefix) { int n = 0; foreach (string e in Events) if (e.StartsWith(prefix, StringComparison.Ordinal)) n++; return n; }
        public string First(string prefix) { foreach (string e in Events) if (e.StartsWith(prefix, StringComparison.Ordinal)) return e; return null; }
        public int WheelSum() { int s = 0; foreach (string e in Events) if (e.StartsWith("wheel", StringComparison.Ordinal)) s += int.Parse(e.Substring(5), CultureInfo.InvariantCulture); return s; }
    }

    internal sealed class FakeWorld : IWorld
    {
        public readonly List<string> Calls = new List<string>();
        public bool HasNotch = true, Open;
        public RectD Screen { get { return new RectD(0, 0, 3840, 2160); } }
        public double BarY(double x) { return 2115; }
        public bool NotchExists { get { return HasNotch; } }
        public bool NotchOpen { get { return Open; } }
        public bool NotchRect(out RectD r) { r = new RectD(1210, 12, 2630, 500); return Open; }
        public void NotchOpenNow() { Calls.Add("open"); Open = true; }
        public void NotchClose(double x, double y, bool have) { Calls.Add("close"); Open = false; }
        public void NotchTab(int dir) { Calls.Add("tab" + dir.ToString(CultureInfo.InvariantCulture)); }
        public void NotchPlayPause() { Calls.Add("playpause"); }

        // made-up things to press
        public readonly List<Target> Things = new List<Target>();
        public int Late;                 // this many answers come back empty-handed first (the look-round is still going)
        public bool OnText;              // the pointer is over text
        public int Asked;
        public TargetSet TargetsNear(double x, double y, double reachX, double reachY, double now, int waitMs)
        {
            Asked++;
            if (Late > 0) { Late--; return null; }
            TargetSet s = new TargetSet();
            s.At = now; s.X = x; s.Y = y; s.ReachX = reachX; s.ReachY = reachY;
            foreach (Target t in Things) { s.Items.Add(t); if (t.R.Contains(x, y)) s.Under = 1; }
            if (s.Under == 0 && OnText) s.Under = 2;
            return s;
        }
    }

    internal static partial class SelfTest
    {
        static StringBuilder outp;
        static int pass, fail;

        static void Check(string name, bool ok, string detail)
        {
            if (ok) pass++; else fail++;
            outp.AppendLine((ok ? "PASS  " : "FAIL  ") + name + (detail != null ? "   [" + detail + "]" : ""));
        }

        sealed class Rig
        {
            public Settings Cfg = new Settings();
            public FakeActions Act = new FakeActions();
            public FakeWorld World = new FakeWorld();
            public Engine Eng;
            public double T;
            public Rig() { Eng = new Engine(Cfg, Act, World); }

            public void Play(SimScript s)
            {
                double end = T + s.TotalMs;
                double t0 = T;
                while (T < end + 1)
                {
                    HandFrame f = s.Next(T - t0);
                    f.T = T;
                    Eng.Process(f);
                    T += 1000.0 / 15;
                }
            }

            public void Wake() { Play(new SimScript().At(0.5, 0.5).Hold(Shape.Open, 800)); }

            // picture position of the fingertip that should put the pointer at this fraction of the screen
            public double Fx(double n) { return Cfg.ActiveLeft + n * (Cfg.ActiveRight - Cfg.ActiveLeft); }
            public double Fy(double n) { return Cfg.ActiveTop + n * (Cfg.ActiveBottom - Cfg.ActiveTop); }
        }

        static string N(double d) { return d.ToString("0.#", CultureInfo.InvariantCulture); }

        public static int Run(string file)
        {
            outp = new StringBuilder();
            pass = fail = 0;
            try { All(); }
            catch (Exception ex) { fail++; outp.AppendLine("FAIL  self-test crashed: " + ex); }
            outp.AppendLine();
            outp.AppendLine("Head and eyes");
            try { HeadTests(); }
            catch (Exception ex) { fail++; outp.AppendLine("FAIL  head self-test crashed: " + ex); }
            outp.AppendLine();
            outp.AppendLine("Eye pointer");
            try { EyeTests(); }
            catch (Exception ex) { fail++; outp.AppendLine("FAIL  eye self-test crashed: " + ex); }
            outp.AppendLine();
            outp.AppendLine("TOTAL " + pass + " passed, " + fail + " failed");
            try { File.WriteAllText(file, outp.ToString(), Encoding.UTF8); } catch { }
            return fail == 0 ? 0 : 1;
        }

        // ---------------------------------------------------------------- head and eyes, with a made-up face
        sealed class HeadRig
        {
            public Settings Cfg = new Settings();
            public FakeActions Act = new FakeActions();
            public FakeWorld World = new FakeWorld();
            public HeadEngine Head;
            public double T, X = 0.5, Y = 0.45, W = 0.30, Blink = 0.05, Up = 0.10, Down = 0.15, Jaw = 0.02;
            public bool Present = true, HandArmed;
            public Features Hand;
            int n;
            public HeadRig() { Head = new HeadEngine(Cfg, Act, World); }
            public void Run(double ms) { Run(ms, 0, 0); }
            // 15 pictures a second; the nose glides by (dx, dy) parts of the picture over that time, with a little wobble
            public void Run(double ms, double dx, double dy)
            {
                int steps = Math.Max(1, (int)Math.Round(ms / (1000.0 / 15)));
                for (int i = 0; i < steps; i++)
                {
                    T += 1000.0 / 15; X += dx / steps; Y += dy / steps; n++;
                    FaceFrame f = new FaceFrame();
                    f.T = T; f.Present = Present; f.W = W; f.Blink = Blink; f.Up = Up; f.Down = Down; f.Jaw = Jaw;
                    f.X = X + 0.00012 * Math.Sin(n * 1.7); f.Y = Y + 0.00012 * Math.Cos(n * 2.3);
                    Head.Process(f, Hand, HandArmed);
                }
            }
            public void WakeByMouth() { Jaw = 0.8; Run(900); Jaw = 0.02; Run(1300); }
        }

        static string Pt(FakeActions a) { return Math.Round(a.X).ToString(CultureInfo.InvariantCulture) + "," + Math.Round(a.Y).ToString(CultureInfo.InvariantCulture); }

        static void HeadTests()
        {
            HeadRig r = new HeadRig();
            r.Run(600, 0.05, 0);
            Check("head pointer is off until asked for: moving the head does nothing", !r.Head.Awake && r.Act.Moves == 0 && r.Act.Events.Count == 0, null);
            r.Jaw = 0.8; r.Run(300);
            Check("a short open mouth (talking) does not turn it on", !r.Head.Awake, null);
            r.Run(1500);
            Check("mouth wide open for a moment turns the head pointer on, once", r.Head.Awake && r.Act.Count("note:Head on") == 1, null);
            r.Jaw = 0.02; r.Run(1300);
            Check("after a second it knows how the eyes normally sit", r.Head.HaveBase && Math.Abs(r.Head.BaseUp - 0.10) < 0.02, "up " + r.Head.BaseUp.ToString("0.00", CultureInfo.InvariantCulture));

            r.Act.StartRange(); int m0 = r.Act.Moves;
            r.Run(2000);
            Check("a still head keeps the pointer still", r.Act.MaxX - r.Act.MinX < 12 && r.Act.MaxY - r.Act.MinY < 12,
                  "wandered " + Math.Round(r.Act.MaxX - r.Act.MinX) + " x " + Math.Round(r.Act.MaxY - r.Act.MinY) + " px, " + (r.Act.Moves - m0) + " moves");

            double x0 = r.Act.X, y0 = r.Act.Y;
            r.Run(500, 0.05, 0); r.Run(400);
            double x1 = r.Act.X, y1 = r.Act.Y;
            Check("turning the head right moves the pointer right", x1 - x0 > 1200 && Math.Abs(y1 - y0) < 60, "from " + Math.Round(x0) + " to " + Math.Round(x1) + ", up/down drift " + Math.Round(y1 - y0));
            r.Run(500, -0.05, 0); r.Run(400);
            Check("turning back brings it back", Math.Abs(r.Act.X - x0) < 500, "now " + Math.Round(r.Act.X) + ", began " + Math.Round(x0));
            y0 = r.Act.Y;
            r.Run(400, 0, 0.03); r.Run(400);
            Check("nodding down moves the pointer down", r.Act.Y - y0 > 300, "down " + Math.Round(r.Act.Y - y0) + " px");
            x0 = r.Act.X;
            r.Run(1500, 0.004, 0); r.Run(300);
            Check("a slow, small movement makes a small one (fine aiming)", r.Act.X - x0 > 3 && r.Act.X - x0 < 160, "moved " + Math.Round(r.Act.X - x0) + " px");
            r.Run(700, 0.2, 0); r.Run(300);
            Check("the pointer stops at the edge of the screen", r.Act.X <= 3839 && r.Act.X > 3700, "x " + Math.Round(r.Act.X));
            r.Run(700, -0.1, -0.02); r.Run(400);

            // ---- blinks
            int ev = r.Act.Events.Count;
            r.Blink = 0.9; r.Run(200); r.Blink = 0.05; r.Run(500);
            Check("an ordinary blink does nothing", r.Act.Count("down@") == 0 && r.Act.Count("right@") == 0, null);
            string before = Pt(r.Act); m0 = r.Act.Moves;
            r.Blink = 0.9; r.Run(600, 0.03, 0.02);
            bool frozen = r.Act.Moves == m0;
            r.Blink = 0.05; r.Run(400);
            Check("the pointer holds still while the eyes are shut", frozen, null);
            Check("eyes hidden while the head moves (looking down, turning away) is not a click", r.Act.Count("down@") == 0 && r.Act.Count("right@") == 0, null);
            before = Pt(r.Act);
            r.Blink = 0.9; r.Run(600); r.Blink = 0.05; r.Run(400);
            Check("a long blink with a still head is one click, on the spot", r.Act.Count("down@") == 1 && r.Act.Count("up@") == 1 && r.Act.First("down@") == "down@" + before, r.Act.First("down@") + " (pointer was at " + before + ")");
            r.Blink = 0.9; r.Run(1500); r.Blink = 0.05; r.Run(400);
            Check("a much longer blink is a right click", r.Act.Count("right@") == 1 && r.Act.Count("down@") == 1, null);
            r.Blink = 0.9; r.Run(3200); r.Blink = 0.05; r.Run(400);
            Check("resting with eyes shut for a few seconds clicks nothing", r.Act.Count("right@") == 1 && r.Act.Count("down@") == 1 && r.Head.Awake, null);
            r.Blink = 0.5; r.Run(700); r.Blink = 0.05; r.Run(300);
            Check("half-closed eyes are not a blink", r.Act.Count("down@") == 1, null);

            // ---- looking up and down
            r.Up = 0.25; r.Run(1500);
            Check("glancing a little upwards does nothing", r.World.Calls.Count == 0, null);
            r.Up = 0.55; r.Run(500); r.Up = 0.10; r.Run(600);
            Check("a quick look up does nothing", r.World.Calls.Count == 0, null);
            r.Up = 0.55; r.Run(1300); r.Up = 0.10; r.Run(300);
            Check("a steady look up opens the notch", r.World.Calls.Count == 1 && r.World.Calls[0] == "open" && r.Act.Count("note:Island") == 1, null);
            r.World.Open = false; r.Run(2600);
            r.Down = 0.60; r.Run(1300); r.Down = 0.15; r.Run(300);
            Check("a steady look down puts the pointer on the dock", r.Act.Count("note:Dock") == 1 && Math.Abs(r.Act.X - 1920) < 40 && Math.Abs(r.Act.Y - 2115) < 40, "pointer " + Pt(r.Act));
            r.Cfg.LookZones = false; r.Run(2600);
            r.Up = 0.6; r.Run(1500); r.Up = 0.10; r.Run(300);
            Check("with LookZones off, looking up does nothing", r.World.Calls.Count == 1, null);
            r.Cfg.LookZones = true;

            // ---- the hand comes first; a pinch clicks where the head points
            r.Run(600, 0, -0.03); r.Run(400);
            r.HandArmed = true; m0 = r.Act.Moves; int downs = r.Act.Count("down@");
            r.Run(500, 0.04, 0); r.Blink = 0.9; r.Run(600); r.Blink = 0.05; r.Run(300);
            Check("while the hand is steering, the head and the blink do nothing", r.Act.Moves == m0 && r.Act.Count("down@") == downs && r.Head.Suspended, null);
            r.HandArmed = false; x0 = r.Act.X; r.Run(300);
            Check("when the hand rests, the head carries on from where the pointer is (no jump)", Math.Abs(r.Act.X - x0) < 15 && !r.Head.Suspended, "moved " + Math.Round(r.Act.X - x0) + " px");
            Features pin = new Features(); pin.EligI = true; pin.PinchI = 0.15; pin.PinchM = 0.9;
            r.Hand = pin; r.Run(250);
            bool held = r.Head.LeftIsDown && r.Act.Count("down@") == downs + 1;
            x0 = r.Act.X; r.Run(400, 0.02, 0); r.Run(200);
            bool dragged = r.Act.X - x0 > 200 && r.Head.LeftIsDown;
            Features open = new Features(); open.EligI = true; open.PinchI = 0.7; open.PinchM = 0.9;
            r.Hand = open; r.Run(200);
            Check("a pinch presses at the place the head chose, moving the head drags, letting go releases", held && dragged && !r.Head.LeftIsDown && r.Act.Count("up@") == r.Act.Count("down@"),
                  "held " + held + ", dragged " + dragged);
            r.Hand = null;

            // ---- you stay in charge
            r.Head.OnPhysicalKey(r.T); m0 = r.Act.Moves;
            r.Run(900, 0.03, 0);
            bool quiet = r.Act.Moves == m0;
            r.Run(600); r.Run(400, -0.03, 0);
            Check("typing makes the head wait, then it carries on", quiet && r.Act.Moves > m0 && r.Head.Awake, null);
            r.Hand = pin; r.Run(250); r.Hand = null;
            r.Head.OnPhysicalMouse(r.T); m0 = r.Act.Moves;
            r.Run(600, 0.04, 0);
            Check("the real mouse turns the head pointer off and lets go of anything held", !r.Head.Awake && !r.Head.LeftIsDown && r.Act.Moves == m0 && r.Act.Count("up@") == r.Act.Count("down@"), null);
            r.WakeByMouth();
            Check("mouth wide open turns it on again", r.Head.Awake, null);
            r.Present = false; r.Run(3000);
            bool stillOn = r.Head.Awake;
            r.Run(2000);
            Check("no face for a few seconds: it turns itself off", stillOn && !r.Head.Awake, null);
            r.Present = true; r.Run(300);
            r.WakeByMouth(); r.Jaw = 0.8; r.Run(900); r.Jaw = 0.02; r.Run(300);
            Check("mouth wide open again turns it off", !r.Head.Awake, null);

            HeadRig k = new HeadRig();
            k.Cfg.HeadWake = "off";
            k.Jaw = 0.9; k.Run(1500); k.Jaw = 0.02;
            bool ignored = !k.Head.Awake;
            k.Head.Toggle(k.T); k.Run(300);
            Check("with HeadWake off the mouth does nothing, the shortcut still works", ignored && k.Head.Awake, null);

            HeadRig n = new HeadRig();
            n.Present = false; n.Run(500);
            n.Head.Toggle(n.T); n.Run(2000);
            bool waits = n.Head.Awake;
            n.Run(3000);
            Check("turned on by the shortcut with no face in view: it waits a few seconds, then turns itself off", waits && !n.Head.Awake, null);

            HeadRig d = new HeadRig();
            d.Cfg.HeadClick = "dwell";
            d.Head.Toggle(d.T); d.Run(1000); d.Run(400, 0.03, 0);
            int c0 = d.Act.Count("down@");
            d.Run(1600);
            int c1 = d.Act.Count("down@");
            d.Run(2500);
            d.Blink = 0.9; d.Run(600); d.Blink = 0.05; d.Run(300);
            Check("HeadClick=dwell: resting the pointer clicks once, and blinks no longer click", c0 == 0 && c1 == 1 && d.Act.Count("down@") == 1, c0 + " then " + c1 + " then " + d.Act.Count("down@"));
        }

        static void All()
        {
            // ---- the made-up hand is read as the shape it is meant to be
            Shape[] shapes = { Shape.Open, Shape.Point, Shape.Two, Shape.Fist };
            Pose[] want = { Pose.Open, Pose.Point, Pose.Two, Pose.Fist };
            for (int i = 0; i < shapes.Length; i++)
            {
                Features f = Features.From(HandSynth.Make(0, shapes[i], 0.5, 0.5, 0.22, 0.5, null));
                Check("shape " + shapes[i] + " is read as " + want[i], f.Raw == want[i], "read as " + f.Raw + ", pinch " + N(f.PinchI * 100) + "/" + N(f.PinchM * 100));
            }
            {
                Features f = Features.From(HandSynth.Make(0, Shape.PinchIndex, 0.5, 0.5, 0.22, 0.03, null));
                Check("index pinch is seen and allowed", f.PinchI < 0.26 && f.EligI, "pinch " + N(f.PinchI * 100));
                Features g = Features.From(HandSynth.Make(0, Shape.Fist, 0.5, 0.5, 0.22, 0.5, null));
                Check("a fist is not allowed to count as a pinch", !g.EligI && !g.EligM, "thumb-index " + N(g.PinchI * 100));
            }

            // ---- asleep until an open hand is shown
            {
                Rig r = new Rig();
                r.Play(new SimScript().At(0.5, 0.4).Hold(Shape.Point, 600).Glide(Shape.Point, 0.7, 0.5, 600).Pinch(Shape.PinchIndex, 400).Hold(Shape.Point, 300));
                Check("asleep: pointing and pinching do nothing", r.Act.Moves == 0 && r.Act.Count("down") == 0 && !r.Eng.Armed, r.Act.Moves + " moves");
                r.Wake();
                Check("open hand for about half a second wakes it", r.Eng.Armed, null);
            }

            // ---- pointer follows the fingertip
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(r.Fx(0.5), r.Fy(0.5)).Hold(Shape.Point, 1200));
                Check("pointing at the middle puts the pointer mid-screen", Math.Abs(r.Act.X - 1920) < 60 && Math.Abs(r.Act.Y - 1080) < 60, N(r.Act.X) + "," + N(r.Act.Y));
                r.Act.StartRange();
                r.Play(new SimScript().At(r.Fx(0.5), r.Fy(0.5)).Hold(Shape.Point, 2500));
                double wob = Math.Max(r.Act.MaxX - r.Act.MinX, r.Act.MaxY - r.Act.MinY);
                Check("a still (slightly shaky) hand keeps the pointer steady", wob < 30, "wobble " + N(wob) + " px of 3840");
                r.Play(new SimScript().At(r.Fx(0.5), r.Fy(0.5)).Glide(Shape.Point, r.Fx(1.0) + 0.05, r.Fy(0.2), 700).Hold(Shape.Point, 900));
                Check("hand past the right of the active area reaches the screen edge", r.Act.X > 3800, N(r.Act.X));
                r.Play(new SimScript().At(r.Fx(1.0), r.Fy(0.2)).Glide(Shape.Point, r.Fx(0.3), r.Fy(1.0) + 0.04, 700).Hold(Shape.Point, 900));
                Check("hand at the bottom sits on the taskbar line", Math.Abs(r.Act.Y - 2115) < 1.5, N(r.Act.Y));
            }

            // ---- pinch = click, two pinches = double click on one spot
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(r.Fx(0.3), r.Fy(0.4)).Hold(Shape.Point, 1200).Pinch(Shape.PinchIndex, 300).Hold(Shape.Point, 300).Pinch(Shape.PinchIndex, 300).Hold(Shape.Point, 500));
                List<string> e = r.Act.Events.FindAll(delegate(string s) { return s.StartsWith("down", StringComparison.Ordinal) || s.StartsWith("up", StringComparison.Ordinal); });
                bool four = e.Count == 4 && e[0].StartsWith("down", StringComparison.Ordinal) && e[1].StartsWith("up", StringComparison.Ordinal);
                bool same = four && e[0].Substring(5) == e[1].Substring(3) && e[0] == e[2];
                Check("two pinches give two clicks", four, string.Join(" ", e.ToArray()));
                Check("both clicks land on exactly the same spot (a double click)", same, null);
            }

            // ---- pinch, move, let go = drag
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(r.Fx(0.3), r.Fy(0.4)).Hold(Shape.Point, 1000).Pinch(Shape.PinchIndex, 300).Glide(Shape.PinchIndex, r.Fx(0.6), r.Fy(0.6), 900).Pinch(Shape.PinchIndex, 400).Hold(Shape.Point, 400));
                string d = r.Act.First("down"), u = r.Act.First("up");
                bool ok = d != null && u != null && r.Act.Count("down") == 1 && r.Act.Count("up") == 1;
                double dx = 0, dy = 0;
                if (ok)
                {
                    string[] a = d.Substring(5).Split(','), b = u.Substring(3).Split(',');
                    dx = double.Parse(b[0], CultureInfo.InvariantCulture) - double.Parse(a[0], CultureInfo.InvariantCulture);
                    dy = double.Parse(b[1], CultureInfo.InvariantCulture) - double.Parse(a[1], CultureInfo.InvariantCulture);
                }
                Check("pinch and move drags, letting go drops", ok && dx > 800 && dy > 250, d + " " + u + " moved " + N(dx) + "," + N(dy));
            }

            // ---- thumb to middle finger = right click
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(r.Fx(0.5), r.Fy(0.5)).Hold(Shape.Point, 1000).Pinch(Shape.PinchMiddle, 350).Hold(Shape.Point, 400));
                Check("thumb to middle finger is one right click, no left click", r.Act.Count("right") == 1 && r.Act.Count("down") == 0, r.Act.Count("right") + " right, " + r.Act.Count("down") + " left");
            }

            // ---- making a fist must not click
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(r.Fx(0.5), r.Fy(0.5)).Hold(Shape.Point, 800).Hold(Shape.Fist, 800).Hold(Shape.Point, 500).Hold(Shape.Fist, 600));
                Check("closing the hand into a fist does not click", r.Act.Count("down") == 0 && r.Act.Count("right") == 0, null);
            }

            // ---- two fingers scroll
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(0.5, 0.5).Hold(Shape.Two, 500).Glide(Shape.Two, 0.5, 0.3, 700).Hold(Shape.Two, 300));
                int up = r.Act.WheelSum();
                Check("two fingers moving up scrolls up", up >= 240, "wheel " + up);
                Rig n = new Rig(); n.Cfg.ScrollDirection = "natural"; n.Wake();
                n.Play(new SimScript().At(0.5, 0.5).Hold(Shape.Two, 500).Glide(Shape.Two, 0.5, 0.3, 700).Hold(Shape.Two, 300));
                Check("ScrollDirection=natural turns it round", n.Act.WheelSum() <= -240, "wheel " + n.Act.WheelSum());
                Check("scrolling does not move the pointer", r.Act.Moves == 0, r.Act.Moves + " moves");
            }

            // ---- open-hand swipes and push = music keys (notch closed)
            {
                Rig r = new Rig(); r.World.HasNotch = false; r.Wake();
                r.Play(new SimScript().At(0.35, 0.5).Hold(Shape.Open, 500).Glide(Shape.Open, 0.70, 0.5, 300).Hold(Shape.Open, 300).Glide(Shape.Open, 0.35, 0.5, 500).Hold(Shape.Open, 1200));
                Check("swipe right = next track, and the hand coming back is ignored", r.Act.Count("keyB0") == 1 && r.Act.Count("keyB1") == 0, string.Join(" ", r.Act.Events.ToArray()));
                r.Act.Events.Clear();
                r.Play(new SimScript().Away(600).At(0.65, 0.5).Hold(Shape.Open, 600).Glide(Shape.Open, 0.30, 0.5, 300).Hold(Shape.Open, 500));
                Check("swipe left = previous track", r.Act.Count("keyB1") == 1 && r.Act.Count("keyB0") == 0, string.Join(" ", r.Act.Events.ToArray()));
                r.Act.Events.Clear();
                r.Play(new SimScript().Away(600).At(0.5, 0.5).Hold(Shape.Open, 1800).Grow(Shape.Open, 0.31, 300).Hold(Shape.Open, 500));
                Check("pushing the open hand towards the camera = play / pause", r.Act.Count("keyB3") == 1, string.Join(" ", r.Act.Events.ToArray()));
                r.Act.Events.Clear();
                r.Play(new SimScript().Away(600).Size(0.22).At(0.5, 0.5).Hold(Shape.Open, 2500).Glide(Shape.Open, 0.53, 0.52, 600).Hold(Shape.Open, 800));
                Check("an open hand that just hovers presses nothing", r.Act.Count("key") == 0, string.Join(" ", r.Act.Events.ToArray()));
            }

            // ---- island
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(0.5, 0.5).Hold(Shape.Open, 300).Glide(Shape.Open, 0.5, 0.06, 500).Hold(Shape.Open, 700));
                Check("open hand raised to the top opens the notch", r.World.Calls.Count == 1 && r.World.Calls[0] == "open" && r.Eng.IslandMode, string.Join(" ", r.World.Calls.ToArray()));
                r.Play(new SimScript().Away(400).At(0.4, 0.06).Hold(Shape.Open, 700).Glide(Shape.Open, 0.72, 0.06, 300).Hold(Shape.Open, 400));
                Check("swipe while the notch is open changes its page (no music key)", r.World.Calls.Contains("tab1") && r.Act.Count("key") == 0, string.Join(" ", r.World.Calls.ToArray()));
                r.Play(new SimScript().At(r.Fx(0.9), r.Fy(0.9)).Hold(Shape.Point, 1200));
                RectD nr; r.World.NotchRect(out nr);
                Check("while the notch is open the pointer stays inside it", nr.Contains(r.Act.X, r.Act.Y), N(r.Act.X) + "," + N(r.Act.Y));
                r.Play(new SimScript().At(0.5, 0.4).Hold(Shape.Fist, 800));
                Check("a fist closes the notch", r.World.Calls.Contains("close") && !r.Eng.IslandMode, string.Join(" ", r.World.Calls.ToArray()));
                r.Play(new SimScript().At(r.Fx(0.9), r.Fy(0.9)).Hold(Shape.Point, 1200));
                Check("after closing, the pointer has the whole screen again", r.Act.X > 3000 && r.Act.Y > 1700, N(r.Act.X) + "," + N(r.Act.Y));
            }

            // ---- the real mouse and keyboard always win
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(r.Fx(0.3), r.Fy(0.4)).Hold(Shape.Point, 900).Pinch(Shape.PinchIndex, 400));
                bool held = r.Eng.LeftIsDown;
                r.Eng.OnPhysicalMouse(r.T);
                bool released = !r.Eng.LeftIsDown && r.Act.Count("up") == 1 && !r.Eng.Armed;
                int before = r.Act.Moves;
                r.Play(new SimScript().At(r.Fx(0.3), r.Fy(0.4)).Glide(Shape.Point, r.Fx(0.8), r.Fy(0.8), 800).Pinch(Shape.PinchIndex, 400).Hold(Shape.Point, 400));
                Check("real mouse: a held pinch is let go at once and the hand is ignored", held && released && r.Act.Moves == before && r.Act.Count("down") == 1,
                    "held=" + held + " released=" + released + " extra moves=" + (r.Act.Moves - before));
                r.Wake();
                Check("an open hand wakes it again afterwards", r.Eng.Armed, null);

                Rig k = new Rig(); k.Wake();
                k.Play(new SimScript().At(k.Fx(0.5), k.Fy(0.5)).Hold(Shape.Point, 800));
                k.Eng.OnPhysicalKey(k.T);
                int m0 = k.Act.Moves;
                k.Play(new SimScript().At(k.Fx(0.5), k.Fy(0.5)).Pinch(Shape.PinchIndex, 400).Glide(Shape.Point, k.Fx(0.8), k.Fy(0.5), 500));
                Check("typing: no clicks or movement for a moment after a real key", k.Act.Count("down") == 0 && k.Act.Moves == m0, null);
                k.Play(new SimScript().At(k.Fx(0.8), k.Fy(0.5)).Hold(Shape.Point, 1200).Pinch(Shape.PinchIndex, 300).Hold(Shape.Point, 300));
                Check("and it works again once typing has stopped", k.Act.Count("down") == 1, null);
            }

            // ---- losing sight of the hand
            {
                Rig r = new Rig(); r.Wake();
                r.Play(new SimScript().At(r.Fx(0.3), r.Fy(0.4)).Hold(Shape.Point, 900).Pinch(Shape.PinchIndex, 400).Away(1000));
                Check("hand vanishes during a drag: the button is let go", r.Act.Count("down") == 1 && r.Act.Count("up") == 1 && !r.Eng.LeftIsDown, null);
                Check("a short gap does not send it to sleep", r.Eng.Armed, null);
                r.Play(new SimScript().Away(4500));
                Check("no hand for a few seconds: asleep again", !r.Eng.Armed, null);
            }

            // ---- the real-mouse watcher itself
            {
                Stopwatch sw = Stopwatch.StartNew();
                Hooks h = new Hooks(sw);
                int fired = 0;
                h.OnRealMouse = delegate { fired++; };
                h.HandleReal(Native.WM_MOUSEMOVE, 500, 500);
                h.HandleReal(Native.WM_MOUSEMOVE, 501, 501);
                h.HandleReal(Native.WM_MOUSEMOVE, 502, 501);
                Check("a tiny nudge of the mouse is ignored", fired == 0, null);
                h.HandleReal(Native.WM_MOUSEMOVE, 520, 510);
                Check("a real mouse movement is noticed", fired == 1, "fired " + fired);
                System.Threading.Thread.Sleep(60);
                h.HandleReal(0x0201, 520, 510);
                Check("a real mouse button is noticed", fired == 2, "fired " + fired);
            }

            // ---- the smoothing
            {
                OneEuro f = new OneEuro();
                f.Beta = 7.5 / 2160;
                double v = 0;
                for (int i = 0; i < 6; i++) v = f.Filter(i == 0 ? 0 : 2000, i * 66.7);
                Check("a quick move arrives within a third of a second", v > 1700, N(v) + " of 2000");
            }
        }
    }
}
