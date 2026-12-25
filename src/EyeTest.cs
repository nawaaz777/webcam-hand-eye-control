// Hand Control - checks of the eye pointer with made-up eyes: the calibration script, the learned map,
// and how the pointer follows a look. Nothing real is moved or clicked, and no camera is used.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace HandControl
{
    // A made-up person in front of a made-up camera. Looking at a place on the screen is done partly by
    // turning the head and partly by turning the eyes; every number wobbles a little, as real ones do.
    internal sealed class MadeUpEyes
    {
        uint seed = 20261225;
        public double HeadShare = 0.3;           // how much of a look the head does
        public double ExtraHeadX, ExtraHeadY;    // head turned without the eyes leaving their target
        public double NoseX = 0.5, NoseY = 0.45, W = 0.30;
        public bool Present = true;
        public double Blink = -1;                // -1 = eyes open (the reading then depends on where they look)
        public double Jaw = 0.02;
        public double Wobble = 1.0;
        public bool FollowsDot = true;           // false = looks wherever they like while the dot moves

        double Rnd() { seed = seed * 1664525u + 1013904223u; return ((seed >> 8) & 0xFFFFFF) / 16777216.0; }
        double Noise(double sd) { return (Rnd() + Rnd() + Rnd() - 1.5) * 2 * sd * Wobble; }

        public static double OpenBlink(double ty) { return 0.12 + 0.25 * Math.Max(0, ty - 0.3); }

        public FaceFrame Face(double t, double tx, double ty)
        {
            FaceFrame f = new FaceFrame();
            f.T = t; f.Present = Present;
            if (!Present) return f;
            double hx = HeadShare * (tx - 0.5) + ExtraHeadX, hy = HeadShare * (ty - 0.5) + ExtraHeadY;
            double ex = (tx - 0.5) - hx, ey = (ty - 0.5) - hy;          // what is left for the eyes to do
            f.W = W; f.X = NoseX + 0.015 * hx + Noise(0.0001); f.Y = NoseY + 0.015 * hy + Noise(0.0001);
            f.HasGaze = true;
            f.Gx = 0.004 + 0.22 * ex + Noise(0.006);
            f.Gy = 0.020 + 0.14 * ey + Noise(0.006);
            f.Bh = 0.9 * ex + Noise(0.04);
            f.Up = 0.10 + 0.8 * Math.Max(0, -ey) + Noise(0.02);
            f.Down = 0.25 + 0.8 * Math.Max(0, ey) + Noise(0.02);
            // "turn" and "nod" as a real head gives them: a head doing the whole look across a screen turns the
            // nose about half the face's width off the middle (see GazeModel: what a head can do)
            f.Yaw = 0.010 + 0.55 * hx + Noise(0.002);
            f.Pitch = 0.060 + 0.25 * hy + Noise(0.002);
            f.Blink = Blink >= 0 ? Blink + Noise(0.01) : OpenBlink(ty) + Noise(0.02);
            f.Jaw = Jaw;
            return f;
        }
    }

    internal static partial class SelfTest
    {
        const double Step = 1000.0 / 15;

        // Plays the whole calibration with the made-up person. Returns the finished script.
        static GazeCalibration RunCalibration(MadeUpEyes who, bool closeEyes, bool openMouth, out double took, out bool beeped)
        {
            GazeCalibration c = new GazeCalibration();
            double t = 0; c.Start(t);
            double lookX = 0.5, lookY = 0.5, seenX = -1, seenY = -1, seenAt = 0;
            double eyesAt = -1, mouthAt = -1; beeped = false;
            while (c.Running && t < 120000)
            {
                t += Step;
                c.Step(t);
                if (c.State == GazeCalibration.Phase.Dots)
                {
                    // the eyes set off for a new dot a third of a second after it appears
                    if (c.DotX != seenX || c.DotY != seenY) { seenX = c.DotX; seenY = c.DotY; seenAt = t; }
                    if (!who.FollowsDot) { lookX = 0.5 + 0.35 * Math.Sin(t / 700.0); lookY = 0.5 + 0.3 * Math.Cos(t / 1100.0); }
                    else if (t - seenAt >= 330) { lookX = seenX; lookY = seenY; }
                }
                else if (c.State == GazeCalibration.Phase.Eyes)
                {
                    if (eyesAt < 0) eyesAt = t;
                    lookX = 0.5; lookY = 0.5;
                    who.Blink = closeEyes && t - eyesAt > 1200 && t - eyesAt < 3300 ? 0.88 : -1;
                }
                else if (c.State == GazeCalibration.Phase.Mouth)
                {
                    if (mouthAt < 0) mouthAt = t;
                    who.Blink = -1;
                    who.Jaw = openMouth && t - mouthAt > 900 && t - mouthAt < 1700 ? 0.75 : 0.02;
                }
                c.Feed(who.Face(t, lookX, lookY));
                if (c.Beep) { c.Beep = false; beeped = true; }
            }
            who.Blink = -1; who.Jaw = 0.02;
            took = t;
            return c;
        }

        sealed class EyeRig
        {
            public Settings Cfg = new Settings();
            public FakeActions Act = new FakeActions();
            public FakeWorld World = new FakeWorld();
            public HeadEngine Head;
            public MadeUpEyes Who = new MadeUpEyes();
            public double T, LookX = 0.5, LookY = 0.5;
            public bool HandArmed;
            public EyeRig(GazeModel m) { Head = new HeadEngine(Cfg, Act, World); Head.Gaze.Model = m; }
            public void Look(double x, double y, double ms) { LookX = x; LookY = y; Run(ms); }
            public void Run(double ms)
            {
                int steps = Math.Max(1, (int)Math.Round(ms / Step));
                for (int i = 0; i < steps; i++) { T += Step; Head.Process(Who.Face(T, LookX, LookY), null, HandArmed); }
            }
            public double Off(double x, double y)        // how far the pointer is from that place, in pixels
            {
                double dx = Act.X - x * 3839, dy = Act.Y - y * 2159;
                return Math.Sqrt(dx * dx + dy * dy);
            }
        }

        static string P2(double v) { return (v * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%"; }

        // Rests the pointer in the middle of the screen, puts a button `gap` pixels to its right, blinks,
        // and says how far along the press landed (0 = where the pointer was).
        static double PressBeside(GazeModel m, double blinkClose, double gap, bool onText, bool snap, bool onButton, out int fixes)
        {
            EyeRig k = new EyeRig(m); k.Cfg.BlinkClose = blinkClose; k.Cfg.ClickSnap = snap;
            k.Head.Toggle(k.T); k.Look(0.5, 0.5, 1500);
            double qx = k.Act.X, qy = k.Act.Y;
            Target nb = new Target(); nb.R = new RectD(qx + gap, qy - 30, qx + gap + 120, qy + 30); nb.Key = 31; k.World.Things.Add(nb);
            if (onButton) { Target ob = new Target(); ob.R = new RectD(qx - 20, qy - 20, qx + 20, qy + 20); ob.Key = 32; k.World.Things.Add(ob); }
            k.World.OnText = onText;
            k.Who.Blink = 0.9; k.Run(600); k.Who.Blink = -1; k.Run(700);
            fixes = k.Head.ClickFixes;
            return k.Act.Count("down@") == 1 ? k.Act.X - qx : double.NaN;
        }

        static void EyeTests()
        {
            // ---- the calibration itself
            MadeUpEyes who = new MadeUpEyes();
            double took; bool beeped;
            GazeCalibration c = RunCalibration(who, true, true, out took, out beeped);
            GazeModel m = c.Result;
            Check("the calibration runs to the end with a made-up person", c.State == GazeCalibration.Phase.Done && m != null && m.Valid,
                  "ended as " + c.State + " after " + Math.Round(took / 1000) + " s" + (c.FailWhy.Length > 0 ? ": " + c.FailWhy : ""));
            if (m == null) return;
            Check("it takes under a minute", took < 60000, Math.Round(took / 1000) + " s");
            Check("it used every dot and most of the readings", m.Points == GazeCalibration.Count && m.Samples >= GazeCalibration.Count * 10, m.Points + " dots, " + m.Samples + " readings");
            Check("its own estimate of the miss is small", m.ErrX < 0.04 && m.ErrY < 0.05, "across " + P2(m.ErrX) + ", down " + P2(m.ErrY));
            Check("the sound plays once the eyes have been shut a moment", beeped, null);
            Check("the blink level lands between this person's open and shut eyes", c.NewBlinkClose > c.OpenLevel + 0.1 && c.NewBlinkClose < 0.85 && c.OpenLevel > 0.15 && c.OpenLevel < 0.4,
                  "open " + c.OpenLevel.ToString("0.00", CultureInfo.InvariantCulture) + ", shut " + c.ClosedLevel.ToString("0.00", CultureInfo.InvariantCulture) + ", level " + c.NewBlinkClose.ToString("0.00", CultureInfo.InvariantCulture));
            Check("the mouth level is taken from how wide this person opens it", Math.Abs(c.NewMouthOpen - 0.525) < 0.03, "level " + c.NewMouthOpen.ToString("0.00", CultureInfo.InvariantCulture));

            // ---- the learned map
            double worst = 0; MadeUpEyes probe = new MadeUpEyes();
            double[,] places = { { 0.2, 0.2 }, { 0.8, 0.3 }, { 0.6, 0.85 }, { 0.35, 0.6 }, { 0.95, 0.95 }, { 0.05, 0.5 } };
            for (int i = 0; i < places.GetLength(0); i++)
            {
                double sx = 0, sy = 0; int n = 12;
                for (int k = 0; k < n; k++) { double x, y; m.Estimate(probe.Face(k * Step, places[i, 0], places[i, 1]), out x, out y); sx += x; sy += y; }
                worst = Math.Max(worst, Math.Max(Math.Abs(sx / n - places[i, 0]), Math.Abs(sy / n - places[i, 1])));
            }
            Check("a steady look at places it never saw is found to within a few percent", worst < 0.04, "worst " + P2(worst));
            probe.ExtraHeadX = 0.08; probe.ExtraHeadY = -0.05;
            {
                double sx = 0, sy = 0; int n = 12;
                for (int k = 0; k < n; k++) { double x, y; m.Estimate(probe.Face(k * Step, 0.7, 0.4), out x, out y); sx += x; sy += y; }
                double e = Math.Max(Math.Abs(sx / n - 0.7), Math.Abs(sy / n - 0.4));
                Check("turning the head while still looking at the same place hardly moves the answer", e < 0.06, "off by " + P2(e));
            }
            string tmp = Path.Combine(Path.GetTempPath(), "handcontrol-gaze-selftest.ini");
            try
            {
                m.Camera = "Made-up camera"; m.Save(tmp);
                GazeModel back = GazeModel.Load(tmp);
                double x1, y1, x2, y2; FaceFrame ff = new MadeUpEyes().Face(0, 0.3, 0.7);
                m.Estimate(ff, out x1, out y1);
                bool ok = back != null && back.Estimate(ff, out x2, out y2) && Math.Abs(x1 - x2) < 1e-9 && Math.Abs(y1 - y2) < 1e-9 && back.Camera == "Made-up camera";
                Check("what was learned survives being saved and read back", ok, null);

                // A calibration that read a tiny nod as a big look down (as the first real one did):
                // when it is read back, the nod is held to what a head can do.
                double keepNod = m.Wy[6]; m.Wy[6] = 12 * m.Std[6]; m.Save(tmp); m.Wy[6] = keepNod;
                GazeModel old = GazeModel.Load(tmp);
                FaceFrame nodA = new MadeUpEyes().Face(0, 0.5, 0.5), nodB = new MadeUpEyes().Face(0, 0.5, 0.5);
                nodB.Pitch += 0.1;
                double xA = 0, yA = 0, xB = 0, yB = 0;
                bool both = old != null && old.Estimate(nodA, out xA, out yA) && old.Estimate(nodB, out xB, out yB);
                Check("a nod can never count for more than a head can do (it used to throw the pointer to the bottom)", both && old.Limited >= 1 && Math.Abs(yB - yA) <= 0.41,
                      both ? "a nod of 0.1 moves the answer " + P2(Math.Abs(yB - yA)) + " of the screen's height, not 120%" : "could not read it back");
                FaceFrame turned = new MadeUpEyes().Face(0, 0.5, 0.5); turned.Yaw += 0.45;
                Check("with the head turned right away it says nothing rather than guess", !m.Estimate(turned, out xA, out yA), null);
                FaceFrame wild = new MadeUpEyes().Face(0, 0.5, 0.5); wild.Gx += 1.0; wild.Gy -= 1.0;
                bool gotWild = m.Estimate(wild, out xA, out yA);
                Check("eye numbers far outside anything the dots showed give the edge of the screen, not a wild guess", gotWild && Math.Abs(xA) < 3 && Math.Abs(yA) < 3,
                      "answer " + xA.ToString("0.00", CultureInfo.InvariantCulture) + ", " + yA.ToString("0.00", CultureInfo.InvariantCulture));
            }
            finally { try { File.Delete(tmp); } catch { } }

            // ---- the pointer follows the eyes
            m.OpenBlink = c.OpenLevel;
            EyeRig r = new EyeRig(m);
            r.Cfg.BlinkClose = c.NewBlinkClose;
            r.Look(0.5, 0.5, 400);
            Check("nothing moves until the head and eye pointer is turned on", r.Act.Moves == 0 && r.Head.EyeJumps == 0, null);
            r.Head.Toggle(r.T);
            r.Look(0.5, 0.5, 1500);
            Check("resting the eyes on a place brings the pointer there", r.Head.EyeJumps == 1 && r.Off(0.5, 0.5) < 180, "pointer " + Pt(r.Act) + ", " + Math.Round(r.Off(0.5, 0.5)) + " px off, jumps " + r.Head.EyeJumps);
            r.Look(0.85, 0.2, 130); r.Look(0.5, 0.5, 1200);
            Check("a quick glance elsewhere does not drag the pointer along", r.Head.EyeJumps == 1 && r.Off(0.5, 0.5) < 260, "jumps " + r.Head.EyeJumps + ", " + Math.Round(r.Off(0.5, 0.5)) + " px off");
            r.Look(0.85, 0.2, 900);
            Check("a steady look at a far corner takes it there", r.Head.EyeJumps == 2 && r.Off(0.85, 0.2) < 200, "pointer " + Pt(r.Act) + ", " + Math.Round(r.Off(0.85, 0.2)) + " px off");
            double x0 = r.Act.X, y0 = r.Act.Y;
            r.Look(0.81, 0.24, 1200);
            Check("looking close to the pointer leaves it alone (so fine aiming is not disturbed)", r.Head.EyeJumps == 2, "jumps " + r.Head.EyeJumps);
            x0 = r.Act.X;
            for (int i = 0; i < 12; i++) { r.Who.NoseX += 0.0003; r.Run(Step); }
            r.Run(500);
            Check("a small head movement then fine-tunes it, without the eyes pulling it back", r.Act.X - x0 > 15 && r.Act.X - x0 < 300 && r.Head.EyeJumps == 2, "moved " + Math.Round(r.Act.X - x0) + " px, jumps " + r.Head.EyeJumps);
            string before = Pt(r.Act); int downs = r.Act.Count("down@");
            r.Who.Blink = 0.9; r.Run(600); r.Who.Blink = -1; r.Run(700);
            Check("a long blink clicks where the pointer is, and the pointer does not jump because of it",
                  r.Act.Count("down@") == downs + 1 && r.Act.First("down@") == "down@" + before && r.Head.EyeJumps == 2, r.Act.First("down@") + " (pointer was at " + before + "), jumps " + r.Head.EyeJumps);
            r.Look(0.5, 0.95, 400);
            r.Who.Blink = 0.9; r.Run(600); r.Who.Blink = -1; r.Run(1500);
            Check("eyes that read fairly shut just from looking down still count as open again after a blink", !r.Head.EyesClosed && r.Head.EyeJumps >= 3, "eyes shut " + r.Head.EyesClosed + ", jumps " + r.Head.EyeJumps);
            int j0 = r.Head.EyeJumps;
            r.Who.Blink = (c.OpenLevel + r.Cfg.BlinkClose) / 2 + 0.04; r.Look(0.1, 0.1, 1200); r.Who.Blink = -1;
            Check("half-shut eyes are not trusted: no jump", r.Head.EyeJumps == j0, "jumps " + (r.Head.EyeJumps - j0));
            r.Look(0.5, 0.5, 900); j0 = r.Head.EyeJumps;
            r.HandArmed = true; r.Look(0.1, 0.9, 1200); r.HandArmed = false;
            Check("while the hand is steering, the eyes move nothing", r.Head.EyeJumps == j0, null);
            r.Look(0.5, 0.5, 900); j0 = r.Head.EyeJumps;
            r.Cfg.EyePointer = false; r.Look(0.9, 0.1, 1200);
            Check("with EyePointer off the eyes move nothing (the head still steers)", r.Head.EyeJumps == j0 && r.Head.Awake, null);
            r.Cfg.EyePointer = true;
            r.Head.OnPhysicalMouse(r.T); j0 = r.Head.EyeJumps; int mv = r.Act.Moves;
            r.Look(0.1, 0.1, 1200);
            Check("the real mouse turns the eye pointer off too", !r.Head.Awake && r.Head.EyeJumps == j0 && r.Act.Moves == mv, null);

            // ---- aiming for what was meant (the phone-keyboard trick)
            List<Target> keys = new List<Target>();
            Target ka = new Target(); ka.R = new RectD(1000, 500, 1100, 600); ka.Key = 11;
            Target kb = new Target(); kb.R = new RectD(1100, 500, 1200, 600); kb.Key = 12;
            keys.Add(ka); keys.Add(kb);
            double ax, ay;
            Target got = Aim.Pick(keys, 1090, 640, 200, 200, 1.6, null, 0, out ax, out ay);
            Check("a look just under two keys side by side goes to the nearer one, and to its middle", got == ka && ax == 1050 && ay == 550, "to " + N(ax) + "," + N(ay));
            got = Aim.Pick(keys, 1108, 640, 200, 200, 1.6, null, 0, out ax, out ay);
            Check("a little further along it is the other key", got == kb && ax == 1150 && ay == 550, "to " + N(ax) + "," + N(ay));
            got = Aim.Pick(keys, 3000, 1500, 200, 200, 1.6, null, 0, out ax, out ay);
            Check("with nothing near enough, no key is chosen and the place is left as it was", got == null && ax == 3000 && ay == 1500, null);
            Dictionary<int, int> often = new Dictionary<int, int>(); often[12] = 3;
            got = Aim.Pick(keys, 1090, 640, 200, 200, 1.6, often, 0, out ax, out ay);
            Check("between two keys that are about as near, the one pressed often before wins", got == kb, null);
            got = Aim.Pick(keys, 1090, 800, 200, 200, 1.6, null, 100, out ax, out ay);
            Check("a key that would drag the pointer too far is not chosen", got == null, null);
            Target inner = new Target(); inner.R = new RectD(1020, 520, 1060, 560); keys.Add(inner);
            got = Aim.Pick(keys, 1040, 540, 200, 200, 1.6, null, 0, out ax, out ay);
            Check("a small button inside a bigger thing wins when the look is right on it", got == inner, null);
            List<Target> rows = new List<Target>();
            Target row = new Target(); row.R = new RectD(500, 900, 1500, 960); rows.Add(row);
            got = Aim.Pick(rows, 800, 1000, 200, 200, 1.6, null, 0, out ax, out ay);
            Check("on a long thing (a typing box, the dock) the pointer comes onto it level with the look", got == row && ax == 800 && ay == 930, "to " + N(ax) + "," + N(ay));

            double lx = 0.7 * 3839, ly = 0.3 * 2159;
            Target btn = new Target(); btn.R = new RectD(lx - 90, ly - 70, lx + 210, ly + 130); btn.Key = 21;      // its middle is 60 right of and 30 below the look
            EyeRig a = new EyeRig(m); a.Cfg.BlinkClose = c.NewBlinkClose; a.World.Things.Add(btn);
            a.Head.Toggle(a.T); a.Look(0.7, 0.3, 1500);
            Check("resting the eyes near a button puts the pointer on the middle of the button, not on bare screen",
                  a.Head.EyeSnaps == 1 && a.Head.EyeJumps == 1 && Math.Abs(a.Act.X - (lx + 60)) < 1 && Math.Abs(a.Act.Y - (ly + 30)) < 1, "pointer " + Pt(a.Act) + ", button middle " + N(lx + 60) + "," + N(ly + 30));
            double a0 = a.Act.X;
            for (int i = 0; i < 12; i++) { a.Who.NoseX += 0.0003; a.Run(Step); }
            a.Run(800);
            Check("the head can then step off the button, and the same look does not pull the pointer back", a.Act.X - a0 > 15 && a.Head.EyeJumps == 1, "moved " + Math.Round(a.Act.X - a0) + " px, jumps " + a.Head.EyeJumps);
            EyeRig slow = new EyeRig(m); slow.Cfg.BlinkClose = c.NewBlinkClose; slow.World.Things.Add(btn); slow.World.Late = 2;
            slow.Head.Toggle(slow.T); slow.Look(0.7, 0.3, 1500);
            Check("when Windows is slow to say what is there, the pointer waits a moment and still lands on the button", slow.Head.EyeSnaps == 1 && Math.Abs(slow.Act.X - (lx + 60)) < 1, "pointer " + Pt(slow.Act));
            EyeRig never = new EyeRig(m); never.Cfg.BlinkClose = c.NewBlinkClose; never.World.Things.Add(btn); never.World.Late = 1000000;
            never.Head.Toggle(never.T); never.Look(0.7, 0.3, 2500);
            Check("when Windows never answers, the pointer goes to the look itself after a short wait", never.Head.EyeJumps == 1 && never.Head.EyeSnaps == 0 && never.Off(0.7, 0.3) < 200, "pointer " + Pt(never.Act) + ", jumps " + never.Head.EyeJumps);
            EyeRig plain = new EyeRig(m); plain.Cfg.BlinkClose = c.NewBlinkClose; plain.Cfg.EyeSnap = false; plain.World.Things.Add(btn);
            plain.Head.Toggle(plain.T); plain.Look(0.7, 0.3, 1500);
            Check("with EyeSnap off the pointer goes to the look itself and Windows is not asked", plain.Head.EyeJumps == 1 && plain.Head.EyeSnaps == 0 && plain.World.Asked == 0, "asked " + plain.World.Asked);

            int fixes;
            double went = PressBeside(m, c.NewBlinkClose, 30, false, true, false, out fixes);
            Check("a blink-click that lands just beside a button presses the button", Math.Abs(went - 90) < 0.01 && fixes == 1, "press landed " + N(went) + " px along (button middle is 90), moved " + fixes + " time");
            went = PressBeside(m, c.NewBlinkClose, 30, true, true, false, out fixes);
            Check("on text the press stays exactly where the pointer is", went == 0 && fixes == 0, N(went) + " px");
            went = PressBeside(m, c.NewBlinkClose, 30, false, true, true, out fixes);
            Check("on a button already, the press stays on it even with another one close by", went == 0 && fixes == 0, N(went) + " px");
            went = PressBeside(m, c.NewBlinkClose, 200, false, true, false, out fixes);
            Check("a button further off than the reach does not attract the press", went == 0 && fixes == 0, N(went) + " px");
            went = PressBeside(m, c.NewBlinkClose, 30, false, false, false, out fixes);
            Check("with ClickSnap off the press stays where the pointer is", went == 0 && fixes == 0, N(went) + " px");

            // ---- when the calibration cannot finish
            MadeUpEyes gone = new MadeUpEyes(); gone.Present = false;
            GazeCalibration nobody = RunCalibration(gone, false, false, out took, out beeped);
            Check("nobody in front of the camera: it gives up and says so", nobody.State == GazeCalibration.Phase.Failed && nobody.Result == null && nobody.FailWhy.Length > 0, nobody.State + " after " + Math.Round(took / 1000) + " s");
            GazeCalibration shy = RunCalibration(new MadeUpEyes(), false, false, out took, out beeped);
            Check("skipping the eyes-shut and mouth steps still finishes, and leaves those levels alone", shy.State == GazeCalibration.Phase.Done && shy.NewBlinkClose < 0 && shy.NewMouthOpen < 0,
                  shy.State + " after " + Math.Round(took / 1000) + " s");
            GazeCalibration stop = new GazeCalibration(); stop.Start(0);
            MadeUpEyes w2 = new MadeUpEyes();
            for (double t = Step; t < 9000; t += Step) { stop.Step(t); stop.Feed(w2.Face(t, stop.DotX, stop.DotY)); }
            stop.Cancel(); stop.Step(9100);
            Check("Esc part-way through cancels it and learns nothing", stop.State == GazeCalibration.Phase.Cancelled && stop.Result == null, null);
            GazeCalibration late = new GazeCalibration(); late.Start(0);
            MadeUpEyes w3 = new MadeUpEyes(); double lt = 0;
            while (late.State != GazeCalibration.Phase.Eyes && lt < 60000) { lt += Step; late.Step(lt); late.Feed(w3.Face(lt, late.DotX, late.DotY)); }
            late.Cancel(); late.Step(lt + 100);
            Check("Esc after the dots keeps what the dots taught it (only the blink and mouth steps are skipped)",
                  late.State == GazeCalibration.Phase.Done && late.Result != null && late.Result.Valid && late.NewBlinkClose < 0 && late.Notes.Count >= GazeCalibration.Count,
                  late.State + ", " + late.Notes.Count + " notes");
            MadeUpEyes away = new MadeUpEyes(); away.FollowsDot = false;
            GazeCalibration lost = RunCalibration(away, true, true, out took, out beeped);
            Check("someone who does not watch the dot: the calibration is refused and nothing is learned", lost.State == GazeCalibration.Phase.Failed && lost.Result == null && lost.FailWhy.Length > 0,
                  lost.State + (lost.Notes.Count > 0 ? ", " + lost.Notes[lost.Notes.Count - 1] : ""));
            MadeUpEyes blinky = new MadeUpEyes();
            GazeCalibration two = new GazeCalibration(); two.Start(0); double bt = 0, bx = 0.5, by = 0.5;
            while (two.Running && two.State != GazeCalibration.Phase.Eyes && bt < 60000)
            {
                bt += Step; two.Step(bt);
                // looks at the wrong corner for two of the dots, at the dot for the rest
                if (two.Dot == 4 || two.Dot == 9) { bx = 1 - two.DotX; by = 1 - two.DotY; } else { bx = two.DotX; by = two.DotY; }
                two.Feed(blinky.Face(bt, bx, by));
            }
            Check("eyes on the wrong place for two dots: those two are left out and the rest is learned well",
                  two.Result != null && two.Result.Usable && two.Result.Points == GazeCalibration.Count - 2 && two.Result.ErrX < 0.05,
                  two.Result == null ? "no result: " + two.FailWhy : two.Result.Points + " dots, across " + P2(two.Result.ErrX) + ", down " + P2(two.Result.ErrY));
            MadeUpEyes jittery = new MadeUpEyes(); jittery.Wobble = 3.0;
            GazeCalibration rough = RunCalibration(jittery, true, true, out took, out beeped);
            Check("a much wobblier picture still calibrates, and owns up to a bigger miss", rough.Result != null && rough.Result.ErrX > m.ErrX && rough.Result.Radius(16.0 / 9) >= m.Radius(16.0 / 9),
                  rough.Result == null ? "failed" : "across " + P2(rough.Result.ErrX) + ", down " + P2(rough.Result.ErrY));
        }
    }
}
