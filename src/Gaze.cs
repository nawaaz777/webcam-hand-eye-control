// Hand Control - where the eyes point.
// The tracking page sends a few numbers per picture (where the coloured part of each eye sits between
// the eye corners, and how the head is turned). A short calibration - follow a dot round the screen -
// teaches this file how those numbers map to places on THIS screen for THIS person. After that the
// pointer can go where the eyes look. Only numbers are used and stored; never a picture.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace HandControl
{
    // The learned map from eye numbers to a place on the screen (0..1 across, 0..1 down).
    internal sealed class GazeModel
    {
        public const int NF = 7;                 // 1, eyeAcross, eyeDown, lookSide, lookUp-lookDown, turn, nod
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        public readonly double[] Mean = new double[NF], Std = new double[NF], Wx = new double[NF], Wy = new double[NF];
        public bool Valid;
        public double ErrX = 1, ErrY = 1;        // typical miss, as a part of the screen's width / height
        public double OpenBlink = 0.2;           // the "eyes shut" reading at the high end of normal, eyes open
        public string When = "", Camera = "";
        public int Points, Samples;

        public static double[] Features(FaceFrame f)
        {
            return new double[] { 1, f.Gx, f.Gy, f.Bh, f.Up - f.Down, f.Yaw, f.Pitch };
        }

        // How far off each dot was when it was hidden and guessed from the others (dot number -> share of the screen).
        public readonly Dictionary<int, double> DotMiss = new Dictionary<int, double>();

        // Good enough to move the pointer with? Guessing the middle of the screen every time misses by about 0.26.
        public bool Usable { get { return Valid && ErrX <= 0.15 && ErrY <= 0.17; } }

        public bool Estimate(FaceFrame f, out double nx, out double ny)
        {
            nx = ny = 0.5;
            if (!Valid || f == null || !f.HasGaze) return false;
            double[] v = Features(f);
            double x = Wx[0], y = Wy[0];
            for (int i = 1; i < NF; i++)
            {
                double z = (v[i] - Mean[i]) / Std[i];
                if (i >= HeadFrom)
                {
                    // the head is turned right away from how it sat during the calibration: the eye numbers
                    // are not to be trusted from that angle, so say nothing rather than something wrong
                    if (Math.Abs(v[i] - Mean[i]) > HeadFar[i - HeadFrom]) return false;
                }
                else if (z > 3.5) z = 3.5;       // eyes further out than the dots ever took them: the edge of
                else if (z < -3.5) z = -3.5;     // the screen or beyond, but never a wild guess
                x += Wx[i] * z; y += Wy[i] * z;
            }
            if (double.IsNaN(x) || double.IsNaN(y) || double.IsInfinity(x) || double.IsInfinity(y)) return false;
            nx = x; ny = y;
            return true;
        }

        // ---- what a head can do
        // During the dots the head hardly moves, least of all up and down, so the dots alone cannot teach
        // how much a nod shifts a look. Left to itself the fit then reads a tiny nod as a big look down
        // (it happened on 25 December 2026: every nod threw the pointer to the bottom of the screen).
        // So a turn or a nod is never allowed to count for more than a head physically can:
        // "turn" and "nod" are how far the nose sits off the middle of the face, about half the sine of the
        // angle, and a screen an arm's length away is roughly one radian wide and half a radian high.
        const int HeadFrom = 5;                                            // the head numbers start here: turn, nod
        static readonly double[] CapX = { 0, 0, 0, 0, 0, 2.5, 1.5 };       // screen widths per unit of turn / nod, at most
        static readonly double[] CapY = { 0, 0, 0, 0, 0, 1.5, 4.0 };       // screen heights per unit of turn / nod, at most
        static readonly double[] HeadFar = { 0.30, 0.25 };                 // further than this from the calibration pose: do not guess
        public int Limited;                                                // how many head weights had to be held back

        void LimitHead()
        {
            Limited = 0;
            for (int i = HeadFrom; i < NF; i++)
            {
                double lx = CapX[i] * Std[i], ly = CapY[i] * Std[i];
                if (Math.Abs(Wx[i]) > lx) { Wx[i] = Wx[i] > 0 ? lx : -lx; Limited++; }
                if (Math.Abs(Wy[i]) > ly) { Wy[i] = Wy[i] > 0 ? ly : -ly; Limited++; }
            }
        }

        // The steadiness circle: looks that land inside it count as "the same place". In screen widths.
        public double Radius(double screenAspect)
        {
            double e = Math.Max(ErrX, ErrY / Math.Max(0.2, screenAspect));
            double r = 1.5 * e;
            return r < 0.05 ? 0.05 : (r > 0.12 ? 0.12 : r);
        }

        // ---- learning

        internal sealed class Sample
        {
            public double[] V; public double Tx, Ty; public int Point;
        }

        static bool Solve(double[,] a, double[] b, int n)
        {
            for (int c = 0; c < n; c++)
            {
                int p = c; double best = Math.Abs(a[c, c]);
                for (int r = c + 1; r < n; r++) if (Math.Abs(a[r, c]) > best) { best = Math.Abs(a[r, c]); p = r; }
                if (best < 1e-12) return false;
                if (p != c)
                {
                    for (int k = 0; k < n; k++) { double t = a[c, k]; a[c, k] = a[p, k]; a[p, k] = t; }
                    double tb = b[c]; b[c] = b[p]; b[p] = tb;
                }
                for (int r = c + 1; r < n; r++)
                {
                    double m = a[r, c] / a[c, c];
                    if (m == 0) continue;
                    for (int k = c; k < n; k++) a[r, k] -= m * a[c, k];
                    b[r] -= m * b[c];
                }
            }
            for (int r = n - 1; r >= 0; r--)
            {
                double s = b[r];
                for (int k = r + 1; k < n; k++) s -= a[r, k] * b[k];
                b[r] = s / a[r, r];
            }
            return true;
        }

        // Straight-line fit with a little restraint (so two numbers that say the same thing do not fight).
        static bool FitOne(List<double[]> z, List<double> t, List<int> point, int leaveOut, double lambda, double[] w)
        {
            double[,] a = new double[NF, NF];
            double[] b = new double[NF];
            int n = 0;
            for (int s = 0; s < z.Count; s++)
            {
                if (point[s] == leaveOut) continue;
                double[] v = z[s];
                for (int i = 0; i < NF; i++)
                {
                    b[i] += v[i] * t[s];
                    for (int j = 0; j < NF; j++) a[i, j] += v[i] * v[j];
                }
                n++;
            }
            if (n < NF + 2) return false;
            for (int i = 1; i < NF; i++) a[i, i] += lambda * n;
            if (!Solve(a, b, NF)) return false;
            Array.Copy(b, w, NF);
            return true;
        }

        // The same fit, with the head held to what a head can do (see CapX / CapY): where a turn or a nod
        // came out counting for too much, it is fixed at the limit and the eye numbers are fitted again around it.
        static bool FitHeld(List<double[]> z, List<double> t, List<int> point, int leaveOut, double lambda, double[] w, double[] std, double[] cap)
        {
            if (!FitOne(z, t, point, leaveOut, lambda, w)) return false;
            double[] hold = new double[NF]; bool any = false;
            for (int i = HeadFrom; i < NF; i++)
            {
                double lim = cap[i] * std[i];
                if (Math.Abs(w[i]) > lim) { hold[i] = w[i] > 0 ? lim : -lim; if (hold[i] == 0) hold[i] = 1e-12; any = true; }
            }
            if (!any) return true;
            List<double[]> z2 = new List<double[]>(z.Count); List<double> t2 = new List<double>(z.Count);
            for (int s = 0; s < z.Count; s++)
            {
                double[] v = (double[])z[s].Clone(); double tt = t[s];
                for (int i = HeadFrom; i < NF; i++) if (hold[i] != 0) { tt -= hold[i] * v[i]; v[i] = 0; }
                z2.Add(v); t2.Add(tt);
            }
            if (!FitOne(z2, t2, point, leaveOut, lambda, w)) return false;
            for (int i = HeadFrom; i < NF; i++)
            {
                if (hold[i] != 0) { w[i] = hold[i]; continue; }
                double lim = cap[i] * std[i];                    // the other head number may have grown to make up for it
                if (w[i] > lim) w[i] = lim; else if (w[i] < -lim) w[i] = -lim;
            }
            return true;
        }

        static double Dot(double[] w, double[] v) { double s = 0; for (int i = 0; i < NF; i++) s += w[i] * v[i]; return s; }

        // Returns null when there is too little to learn from.
        public static GazeModel Fit(List<Sample> samples)
        {
            if (samples == null || samples.Count < 30) return null;
            GazeModel m = new GazeModel();
            int n = samples.Count;
            m.Mean[0] = 0; m.Std[0] = 1;
            for (int i = 1; i < NF; i++)
            {
                double s = 0, q = 0;
                foreach (Sample a in samples) s += a.V[i];
                s /= n;
                foreach (Sample a in samples) q += (a.V[i] - s) * (a.V[i] - s);
                q = Math.Sqrt(q / n);
                m.Mean[i] = s;
                m.Std[i] = q < 1e-6 ? 1 : q;         // a number that never changed tells us nothing: it then counts as zero
            }
            List<double[]> z = new List<double[]>();
            List<double> tx = new List<double>(), ty = new List<double>();
            List<int> pt = new List<int>();
            List<int> points = new List<int>();
            foreach (Sample a in samples)
            {
                double[] v = new double[NF];
                v[0] = 1;
                for (int i = 1; i < NF; i++) v[i] = (a.V[i] - m.Mean[i]) / m.Std[i];
                z.Add(v); tx.Add(a.Tx); ty.Add(a.Ty); pt.Add(a.Point);
                if (!points.Contains(a.Point)) points.Add(a.Point);
            }
            if (points.Count < 5) return null;

            // How much restraint? Try a few, each time hiding one dot and guessing it from the others.
            double[] lambdas = { 0.003, 0.01, 0.03, 0.1, 0.3, 1.0, 3.0 };
            double bestScore = double.MaxValue, bestL = 0.03, bestEx = 1, bestEy = 1;
            double[] wx = new double[NF], wy = new double[NF];
            foreach (double l in lambdas)
            {
                double ex = 0, ey = 0; int cnt = 0; bool ok = true;
                Dictionary<int, double> miss = new Dictionary<int, double>();
                foreach (int p in points)
                {
                    if (!FitHeld(z, tx, pt, p, l, wx, m.Std, CapX) || !FitHeld(z, ty, pt, p, l, wy, m.Std, CapY)) { ok = false; break; }
                    // judge by the middle of each dot's guesses: that is what a steady look will give
                    double sx = 0, sy = 0; int k = 0; double txp = 0, typ = 0;
                    for (int s = 0; s < n; s++)
                    {
                        if (pt[s] != p) continue;
                        sx += Dot(wx, z[s]); sy += Dot(wy, z[s]); k++; txp = tx[s]; typ = ty[s];
                    }
                    if (k == 0) continue;
                    ex += Math.Abs(sx / k - txp); ey += Math.Abs(sy / k - typ); cnt++;
                    miss[p] = Math.Abs(sx / k - txp) + Math.Abs(sy / k - typ);
                }
                if (!ok || cnt == 0) continue;
                ex /= cnt; ey /= cnt;
                if (ex + ey < bestScore)
                {
                    bestScore = ex + ey; bestL = l; bestEx = ex; bestEy = ey;
                    m.DotMiss.Clear(); foreach (KeyValuePair<int, double> kv in miss) m.DotMiss[kv.Key] = kv.Value;
                }
            }
            if (bestScore == double.MaxValue) return null;
            if (!FitHeld(z, tx, pt, -1, bestL, wx, m.Std, CapX) || !FitHeld(z, ty, pt, -1, bestL, wy, m.Std, CapY)) return null;
            Array.Copy(wx, m.Wx, NF); Array.Copy(wy, m.Wy, NF);
            m.ErrX = bestEx; m.ErrY = bestEy;
            m.Points = points.Count; m.Samples = n;
            m.Valid = true;
            return m;
        }

        // ---- keeping it (gaze.ini, numbers only)

        static string Join(double[] a)
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < a.Length; i++) { if (i > 0) sb.Append(','); sb.Append(a[i].ToString("R", Inv)); }
            return sb.ToString();
        }

        static void Split(string s, double[] into)
        {
            string[] p = s.Split(',');
            for (int i = 0; i < into.Length && i < p.Length; i++)
            {
                double d;
                if (double.TryParse(p[i].Trim(), NumberStyles.Float, Inv, out d)) into[i] = d;
            }
        }

        public void Save(string path)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("# Hand Control: what the eye calibration learned. Numbers only. Delete this file to forget it.");
            sb.AppendLine("When=" + When);
            sb.AppendLine("Camera=" + Camera);
            sb.AppendLine("Points=" + Points);
            sb.AppendLine("Samples=" + Samples);
            sb.AppendLine("ErrX=" + ErrX.ToString("0.####", Inv));
            sb.AppendLine("ErrY=" + ErrY.ToString("0.####", Inv));
            sb.AppendLine("OpenBlink=" + OpenBlink.ToString("0.####", Inv));
            sb.AppendLine("Mean=" + Join(Mean));
            sb.AppendLine("Std=" + Join(Std));
            sb.AppendLine("Wx=" + Join(Wx));
            sb.AppendLine("Wy=" + Join(Wy));
            File.WriteAllText(path, sb.ToString(), Encoding.UTF8);
        }

        public static GazeModel Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                GazeModel m = new GazeModel();
                bool wx = false, wy = false, mean = false, std = false;
                foreach (string raw in File.ReadAllLines(path))
                {
                    string line = raw.Trim();
                    if (line.Length == 0 || line[0] == '#') continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = line.Substring(0, eq).Trim().ToLowerInvariant(), v = line.Substring(eq + 1).Trim();
                    double d;
                    switch (k)
                    {
                        case "when": m.When = v; break;
                        case "camera": m.Camera = v; break;
                        case "points": int.TryParse(v, NumberStyles.Integer, Inv, out m.Points); break;
                        case "samples": int.TryParse(v, NumberStyles.Integer, Inv, out m.Samples); break;
                        case "errx": if (double.TryParse(v, NumberStyles.Float, Inv, out d)) m.ErrX = d; break;
                        case "erry": if (double.TryParse(v, NumberStyles.Float, Inv, out d)) m.ErrY = d; break;
                        case "openblink": if (double.TryParse(v, NumberStyles.Float, Inv, out d)) m.OpenBlink = d; break;
                        case "mean": Split(v, m.Mean); mean = true; break;
                        case "std": Split(v, m.Std); std = true; break;
                        case "wx": Split(v, m.Wx); wx = true; break;
                        case "wy": Split(v, m.Wy); wy = true; break;
                    }
                }
                for (int i = 0; i < NF; i++) if (m.Std[i] == 0 || double.IsNaN(m.Std[i])) m.Std[i] = 1;
                m.Valid = wx && wy && mean && std;
                if (m.Valid) m.LimitHead();      // a calibration from before the limit existed is held to it when read
                return m.Valid ? m : null;
            }
            catch { return null; }
        }
    }

    // Turns the jumpy picture-by-picture guesses into "the eyes are resting THERE".
    internal sealed class GazeTracker
    {
        public GazeModel Model;
        public bool HasFix { get; private set; }
        public double FixX, FixY;                // 0..1 across and down the screen (can be a little outside)
        public double FixSince;                  // when the eyes arrived there
        public int FixN;
        public bool HasRaw; public double RawX, RawY;

        const int Need = 4;                      // pictures that must agree before it counts
        readonly List<double> bx = new List<double>(), by = new List<double>(), bt = new List<double>();
        int away; double holdUntil;

        public bool Ready { get { return Model != null && Model.Valid; } }

        public void Reset() { HasFix = false; HasRaw = false; bx.Clear(); by.Clear(); bt.Clear(); away = 0; FixN = 0; }

        // The eyes are shut or half shut: what the eye numbers say now is worthless. Forget and wait a moment.
        public void Hold(double now, double ms) { Reset(); if (now + ms > holdUntil) holdUntil = now + ms; }

        static double Dist(double x1, double y1, double x2, double y2, double aspect)
        {
            double dx = x1 - x2, dy = (y1 - y2) / aspect;      // both in screen widths
            return Math.Sqrt(dx * dx + dy * dy);
        }

        public void Add(FaceFrame f, double now, double screenAspect)
        {
            if (!Ready || now < holdUntil) return;
            double nx, ny;
            if (!Model.Estimate(f, out nx, out ny)) return;
            if (nx < -0.08) nx = -0.08; if (nx > 1.08) nx = 1.08;
            if (ny < -0.08) ny = -0.08; if (ny > 1.08) ny = 1.08;
            HasRaw = true; RawX = nx; RawY = ny;
            double r = Model.Radius(screenAspect);

            if (HasFix)
            {
                if (Dist(nx, ny, FixX, FixY, screenAspect) <= r * 1.5)
                {
                    away = 0; FixN++;
                    double k = FixN < 20 ? FixN : 20;           // the longer the look, the steadier the middle
                    FixX += (nx - FixX) / k; FixY += (ny - FixY) / k;
                }
                else if (++away >= 2) { HasFix = false; FixN = 0; away = 0; bx.Clear(); by.Clear(); bt.Clear(); }
            }

            bx.Add(nx); by.Add(ny); bt.Add(now);
            while (bt.Count > Need || (bt.Count > 0 && now - bt[0] > 700)) { bx.RemoveAt(0); by.RemoveAt(0); bt.RemoveAt(0); }
            if (!HasFix && bt.Count >= Need)
            {
                double mx = 0, my = 0;
                for (int i = 0; i < bt.Count; i++) { mx += bx[i]; my += by[i]; }
                mx /= bt.Count; my /= bt.Count;
                bool together = true;
                for (int i = 0; i < bt.Count; i++) if (Dist(bx[i], by[i], mx, my, screenAspect) > r) { together = false; break; }
                if (together) { HasFix = true; FixX = mx; FixY = my; FixSince = bt[0]; FixN = bt.Count; away = 0; }
            }
        }
    }

    // The calibration itself, as a little script that is fed face numbers and the time. It draws nothing
    // (CalibView does that), so it can be checked with a made-up face.
    internal sealed class GazeCalibration
    {
        public enum Phase { Intro, Dots, Eyes, Mouth, Done, Failed, Cancelled }

        public Phase State = Phase.Intro;
        public int Dot;                          // which dot, 0-based
        public double DotX, DotY;                // where it is, 0..1
        public double DotProgress;               // 0..1 through this dot
        public bool Collecting;                  // the dot is being "read" (as opposed to the eyes still travelling to it)
        public double PhaseProgress;             // 0..1 through the intro / the result screen
        public bool FaceSeen;
        public bool Beep;                        // the eyes have been shut long enough: play the sound (the owner clears it)
        public bool EyesShutNow;
        public string FailWhy = "";
        public GazeModel Result;
        public double NewBlinkClose = -1, NewMouthOpen = -1;
        public double OpenLevel, ClosedLevel = -1, MouthPeak = -1;
        public double FinishedAt = -1;

        public static readonly double[,] Pts =
        {
            { 0.50, 0.50 }, { 0.08, 0.08 }, { 0.92, 0.92 }, { 0.92, 0.08 }, { 0.08, 0.92 },
            { 0.50, 0.08 }, { 0.50, 0.92 }, { 0.08, 0.50 }, { 0.92, 0.50 },
            { 0.29, 0.29 }, { 0.71, 0.71 }, { 0.71, 0.29 }, { 0.29, 0.71 },
        };
        public static int Count { get { return Pts.GetLength(0); } }

        public const double IntroMs = 5000, TravelMs = 1100, CollectMs = 1500, EyesTimeoutMs = 15000, MouthTimeoutMs = 10000;

        readonly List<GazeModel.Sample> all = new List<GazeModel.Sample>();
        readonly List<GazeModel.Sample> cur = new List<GazeModel.Sample>();
        readonly List<double> curBlink = new List<double>(), openBlinks = new List<double>(), closedVals = new List<double>();
        double phaseStart, lastFace = -1e9, now;
        bool retried; int skipped;
        double closedSince = -1; bool beeped;
        double jawSince = -1, jawMax;

        public void Start(double t)
        {
            now = t; phaseStart = t; State = Phase.Intro; Dot = 0;
            DotX = Pts[0, 0]; DotY = Pts[0, 1];
        }

        public bool Running { get { return State == Phase.Intro || State == Phase.Dots || State == Phase.Eyes || State == Phase.Mouth; } }

        public readonly List<string> Notes = new List<string>();      // one line per dot, for the log (numbers only)

        // Esc. Once the dots are done the eyes are already learned, so Esc then only skips the two extra steps.
        public void Cancel()
        {
            if (!Running) return;
            if ((State == Phase.Eyes || State == Phase.Mouth) && Result != null) { Notes.Add("stopped early in " + State + ": the dots are kept"); Done(); }
            else { State = Phase.Cancelled; FinishedAt = now; }
        }

        void Done() { State = Phase.Done; FinishedAt = now; phaseStart = now; EyesShutNow = false; }

        void Fail(string why) { State = Phase.Failed; FailWhy = why; FinishedAt = now; }

        static double Median(List<double> a)
        {
            if (a.Count == 0) return 0;
            List<double> s = new List<double>(a); s.Sort();
            return s[s.Count / 2];
        }

        static double Percentile(List<double> a, double p)
        {
            if (a.Count == 0) return 0;
            List<double> s = new List<double>(a); s.Sort();
            int i = (int)Math.Round(p * (s.Count - 1));
            return s[i < 0 ? 0 : (i >= s.Count ? s.Count - 1 : i)];
        }

        public double ShownX = 0.5, ShownY = 0.5;     // where the dot is drawn right now (it glides to the next place)
        double fromX = 0.5, fromY = 0.5;

        void BeginDot(int i)
        {
            fromX = ShownX; fromY = ShownY;
            Dot = i; DotX = Pts[i, 0]; DotY = Pts[i, 1];
            phaseStart = now; cur.Clear(); curBlink.Clear(); Collecting = false; DotProgress = 0;
        }

        // Keep the steady middle of what was read at this dot: drop blinks and the looks that strayed.
        void KeepDot()
        {
            double mb = Median(curBlink);
            List<GazeModel.Sample> ok = new List<GazeModel.Sample>();
            List<double> gx = new List<double>(), gy = new List<double>();
            for (int i = 0; i < cur.Count; i++)
            {
                if (curBlink[i] > mb + 0.2) continue;
                ok.Add(cur[i]); gx.Add(cur[i].V[1]); gy.Add(cur[i].V[2]); openBlinks.Add(curBlink[i]);
            }
            double cx = Median(gx), cy = Median(gy);
            ok.Sort(delegate(GazeModel.Sample a, GazeModel.Sample b)
            {
                double da = Math.Abs(a.V[1] - cx) + Math.Abs(a.V[2] - cy), db = Math.Abs(b.V[1] - cx) + Math.Abs(b.V[2] - cy);
                return da.CompareTo(db);
            });
            int keep = Math.Max(4, (int)Math.Round(ok.Count * 0.8));
            double yaw = 0, pitch = 0; int n = 0;
            for (int i = 0; i < ok.Count && i < keep; i++) { all.Add(ok[i]); yaw += ok[i].V[5]; pitch += ok[i].V[6]; n++; }
            Notes.Add("dot " + Dot + " at " + DotX.ToString("0.00", CultureInfo.InvariantCulture) + "," + DotY.ToString("0.00", CultureInfo.InvariantCulture) + ": read " + cur.Count + ", kept " + n +
                      ", eye " + cx.ToString("0.0000", CultureInfo.InvariantCulture) + "," + cy.ToString("0.0000", CultureInfo.InvariantCulture) +
                      ", head " + (n > 0 ? (yaw / n).ToString("0.0000", CultureInfo.InvariantCulture) + "," + (pitch / n).ToString("0.0000", CultureInfo.InvariantCulture) : "-") +
                      ", eyes-shut reading " + mb.ToString("0.00", CultureInfo.InvariantCulture));
        }

        // One picture's worth of face.
        public void Feed(FaceFrame f)
        {
            if (!Running) return;
            now = f.T;
            FaceSeen = f.Present;
            if (!f.Present) return;
            lastFace = f.T;
            if (State == Phase.Dots)
            {
                if (Collecting && f.HasGaze)
                {
                    GazeModel.Sample s = new GazeModel.Sample();
                    s.V = GazeModel.Features(f); s.Tx = DotX; s.Ty = DotY; s.Point = Dot;
                    cur.Add(s); curBlink.Add(f.Blink);
                }
            }
            else if (State == Phase.Eyes)
            {
                bool shut = f.Blink > OpenLevel + 0.15;
                EyesShutNow = shut;
                if (shut)
                {
                    if (closedSince < 0) { closedSince = f.T; closedVals.Clear(); }
                    closedVals.Add(f.Blink);
                    if (!beeped && f.T - closedSince >= 900) { beeped = true; Beep = true; }
                }
                else if (closedSince >= 0)
                {
                    if (beeped && f.Blink < OpenLevel + 0.08)
                    {
                        ClosedLevel = Median(closedVals);
                        double c = OpenLevel + 0.55 * (ClosedLevel - OpenLevel);
                        NewBlinkClose = c < 0.2 ? 0.2 : (c > 0.95 ? 0.95 : c);
                        NextAfterEyes();
                    }
                    else if (!beeped) closedSince = -1;          // only a blink: keep waiting
                }
            }
            else if (State == Phase.Mouth)
            {
                if (f.Jaw > 0.25)
                {
                    if (jawSince < 0) { jawSince = f.T; jawMax = 0; }
                    if (f.Jaw > jawMax) jawMax = f.Jaw;
                }
                else if (jawSince >= 0)
                {
                    if (f.T - jawSince >= 300 && f.Jaw < jawMax * 0.5)
                    {
                        MouthPeak = jawMax;
                        double m = 0.7 * jawMax;
                        NewMouthOpen = m < 0.3 ? 0.3 : (m > 0.8 ? 0.8 : m);
                        Finish();
                    }
                    else if (f.T - jawSince < 300) jawSince = -1;
                }
            }
        }

        void NextAfterEyes() { State = Phase.Mouth; phaseStart = now; jawSince = -1; jawMax = 0; EyesShutNow = false; }

        // The dots are over: learn the map now. Returns false (and fails) if there was too little to learn from.
        bool Learn()
        {
            List<GazeModel.Sample> use = new List<GazeModel.Sample>(all);
            GazeModel m = GazeModel.Fit(use);
            if (m == null) { Notes.Add("fit failed with " + all.Count + " readings"); Fail("I could not make out your eyes well enough. Try with more light on your face."); return false; }
            Notes.Add("first fit: miss " + m.ErrX.ToString("0.000", CultureInfo.InvariantCulture) + " across, " + m.ErrY.ToString("0.000", CultureInfo.InvariantCulture) + " down, from " + m.Points + " dots");
            // A dot the eyes were not on (a glance away, a blink) spoils the rest: leave out up to three of the worst and learn again.
            for (int dropped = 0; dropped < 3 && m.Points > 9; dropped++)
            {
                int worst = -1; double wm = 0, sum = 0;
                foreach (KeyValuePair<int, double> kv in m.DotMiss) { sum += kv.Value; if (kv.Value > wm) { wm = kv.Value; worst = kv.Key; } }
                if (worst < 0 || wm < 0.12 || wm < 1.6 * sum / m.DotMiss.Count) break;      // nothing stands out
                List<GazeModel.Sample> fewer = new List<GazeModel.Sample>();
                foreach (GazeModel.Sample s in use) if (s.Point != worst) fewer.Add(s);
                GazeModel t = GazeModel.Fit(fewer);
                if (t == null || t.ErrX + t.ErrY >= m.ErrX + m.ErrY) break;
                Notes.Add("left out dot " + worst + " (it missed by " + wm.ToString("0.00", CultureInfo.InvariantCulture) + "): miss now " + t.ErrX.ToString("0.000", CultureInfo.InvariantCulture) + " across, " + t.ErrY.ToString("0.000", CultureInfo.InvariantCulture) + " down");
                use = fewer; m = t;
            }
            if (!m.Usable)
            {
                Notes.Add("refused: no better than guessing");
                Fail("It could not learn your eyes this time: they were not on the dot for enough of the dots.\nTry again and simply watch the dot as it moves. More light on your face helps.");
                return false;
            }
            m.OpenBlink = OpenLevel;
            m.When = DateTime.Now.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture);
            Result = m;
            return true;
        }

        void Finish() { if (Result != null || Learn()) Done(); }

        // Called often (the clock moves on even when no picture arrives).
        public void Step(double t)
        {
            now = t;
            if (!Running) { if (FinishedAt >= 0) PhaseProgress = Math.Min(1, (t - FinishedAt) / 6000.0); return; }
            double e = t - phaseStart;
            if (t - lastFace > 600) FaceSeen = false;

            if (State == Phase.Intro)
            {
                PhaseProgress = Math.Min(1, e / IntroMs);
                if (e >= IntroMs)
                {
                    if (FaceSeen) { State = Phase.Dots; BeginDot(0); }
                    else if (e >= IntroMs + 6000) Fail("I cannot see your face. Check the camera is pointing at you.");
                }
            }
            else if (State == Phase.Dots)
            {
                Collecting = e >= TravelMs;
                double glide = Math.Min(1, e / (TravelMs * 0.75));            // it arrives a little before the reading starts
                glide = glide * glide * (3 - 2 * glide);
                ShownX = fromX + (DotX - fromX) * glide; ShownY = fromY + (DotY - fromY) * glide;
                DotProgress = Math.Min(1, e / (TravelMs + CollectMs));
                if (e >= TravelMs + CollectMs)
                {
                    if (cur.Count >= 6) { KeepDot(); retried = false; }
                    else if (!retried) { retried = true; BeginDot(Dot); return; }
                    else { skipped++; retried = false; Notes.Add("dot " + Dot + " skipped: only " + cur.Count + " readings with eyes in view"); }
                    if (skipped > 3) { Fail("I kept losing sight of your eyes. Try with more light on your face, or sit a little closer."); return; }
                    if (Dot + 1 < Count) BeginDot(Dot + 1);
                    else
                    {
                        OpenLevel = Percentile(openBlinks, 0.9);
                        Collecting = false;
                        if (!Learn()) return;
                        State = Phase.Eyes; phaseStart = t; closedSince = -1; beeped = false;
                    }
                }
            }
            else if (State == Phase.Eyes)
            {
                PhaseProgress = Math.Min(1, e / EyesTimeoutMs);
                if (e >= EyesTimeoutMs && !(closedSince >= 0 && beeped)) NextAfterEyes();        // skipped: the click level stays as it was
                else if (e >= EyesTimeoutMs + 8000) NextAfterEyes();
            }
            else if (State == Phase.Mouth)
            {
                PhaseProgress = Math.Min(1, e / MouthTimeoutMs);
                if (e >= MouthTimeoutMs) Finish();
            }
        }

        public int SamplesKept { get { return all.Count; } }
    }
}
