// Hand Control - a made-up hand, used only for testing. It produces the same 21 points the
// camera tracker produces, so the rest of the app can be tried without a real hand in view.
using System;
using System.Collections.Generic;

namespace HandControl
{
    internal enum Shape { Open, Point, Two, Fist, PinchIndex, PinchMiddle }

    internal static class HandSynth
    {
        // Hand units: wrist at 0,0; the palm is 1 long; Y is negative upwards; Z negative = towards the camera.
        static readonly double[][] Knuckle = {
            new double[] { -0.27, -0.95, 0 }, new double[] { 0, -1.00, 0 }, new double[] { 0.22, -0.94, 0 }, new double[] { 0.42, -0.82, 0 } };
        static readonly double[][] Len = {
            new double[] { 0.42, 0.26, 0.21 }, new double[] { 0.47, 0.30, 0.22 }, new double[] { 0.43, 0.28, 0.21 }, new double[] { 0.33, 0.21, 0.19 } };
        static readonly double[] Splay = { -0.06, 0, 0.06, 0.14 };
        static readonly double[][] ThumbOut = {
            new double[] { -0.30, -0.25, -0.05 }, new double[] { -0.55, -0.50, -0.10 }, new double[] { -0.72, -0.72, -0.12 }, new double[] { -0.85, -0.92, -0.14 } };
        static readonly double[][] ThumbIn = {
            new double[] { -0.28, -0.28, -0.10 }, new double[] { -0.40, -0.55, -0.22 }, new double[] { -0.30, -0.75, -0.32 }, new double[] { -0.15, -0.85, -0.38 } };

        static double[] Norm(double x, double y, double z)
        {
            double l = Math.Sqrt(x * x + y * y + z * z);
            return new double[] { x / l, y / l, z / l };
        }

        // 0 = straight, 1 = bent for a pinch, 2 = folded into the palm
        static void Finger(double[][] p, int k, int bend)
        {
            int baseI = 5 + k * 4;
            double[][] dir;
            if (bend == 0) { double[] d = Norm(Splay[k], -1, -0.05); dir = new double[][] { d, d, d }; }
            else if (bend == 1) dir = new double[][] { Norm(-0.15, -0.75, -0.64), Norm(-0.35, 0.10, -0.93), Norm(-0.30, 0.60, -0.74) };
            else dir = new double[][] { Norm(0, -0.35, -0.94), Norm(0, 0.80, -0.60), Norm(0, 0.90, 0.44) };
            p[baseI] = (double[])Knuckle[k].Clone();
            for (int j = 0; j < 3; j++)
            {
                double[] a = p[baseI + j];
                p[baseI + j + 1] = new double[] { a[0] + dir[j][0] * Len[k][j], a[1] + dir[j][1] * Len[k][j], a[2] + dir[j][2] * Len[k][j] };
            }
        }

        public static double[][] Model(Shape shape, double gap)
        {
            double[][] p = new double[21][];
            p[0] = new double[] { 0, 0, 0 };
            int[] bend;
            switch (shape)
            {
                case Shape.Open: bend = new int[] { 0, 0, 0, 0 }; break;
                case Shape.Point: bend = new int[] { 0, 2, 2, 2 }; break;
                case Shape.Two: bend = new int[] { 0, 0, 2, 2 }; break;
                case Shape.Fist: bend = new int[] { 2, 2, 2, 2 }; break;
                case Shape.PinchIndex: bend = new int[] { 1, 2, 2, 2 }; break;
                default: bend = new int[] { 0, 1, 2, 2 }; break;       // PinchMiddle
            }
            for (int k = 0; k < 4; k++) Finger(p, k, bend[k]);

            double[][] thumb = (shape == Shape.Open) ? ThumbOut : ThumbIn;
            for (int j = 0; j < 4; j++) p[1 + j] = (double[])thumb[j].Clone();
            if (shape == Shape.PinchIndex || shape == Shape.PinchMiddle)
            {
                // bring the thumb tip to the fingertip, leaving a gap (in palm lengths)
                double[] tip = p[shape == Shape.PinchIndex ? 8 : 12];
                double[] target = { tip[0] - gap, tip[1] + 0.02, tip[2] };
                double[] root = p[1];
                for (int j = 1; j < 4; j++)
                {
                    double f = j / 3.0;
                    p[1 + j] = new double[] { root[0] + (target[0] - root[0]) * f, root[1] + (target[1] - root[1]) * f, root[2] + (target[2] - root[2]) * f };
                }
            }
            return p;
        }

        // tipX/tipY: where the index fingertip should be in the picture as the user sees it (0..1).
        // size: palm length as a fraction of the picture height.
        public static HandFrame Make(double tMs, Shape shape, double tipX, double tipY, double size, double gap, Random noise)
        {
            double[][] m = Model(shape, gap);
            HandFrame f = new HandFrame();
            f.T = tMs; f.Present = true; f.Aspect = 4.0 / 3; f.Score = 0.95; f.HasWorld = true;
            // anchor on the straight index fingertip so the pointer target does not jump between shapes
            double[] anchor = Model(Shape.Point, 0)[8];
            for (int i = 0; i < 21; i++)
            {
                double jx = noise == null ? 0 : (noise.NextDouble() - 0.5) * 0.003;
                double jy = noise == null ? 0 : (noise.NextDouble() - 0.5) * 0.003;
                f.X[i] = tipX + (m[i][0] - anchor[0]) * size / f.Aspect + jx;
                f.Y[i] = tipY + (m[i][1] - anchor[1]) * size + jy;
                f.Z[i] = m[i][2] * size / f.Aspect;
                f.WX[i] = m[i][0] * 0.095; f.WY[i] = m[i][1] * 0.095; f.WZ[i] = m[i][2] * 0.095;
            }
            return f;
        }

        public static HandFrame None(double tMs)
        {
            HandFrame f = new HandFrame();
            f.T = tMs; f.Present = false;
            return f;
        }
    }

    // A little script for the made-up hand: "hold this shape here for so long", "glide to there".
    internal sealed class SimScript
    {
        public sealed class Step
        {
            public double Ms; public Shape Shape; public bool Gone;
            public double X0, Y0, X1, Y1, S0, S1, Gap;
            public string Mark;                 // written to the log when the step starts
            public Action AtStart;
        }

        public readonly List<Step> Steps = new List<Step>();
        double x = 0.5, y = 0.4, size = 0.22;

        public SimScript At(double nx, double ny) { x = nx; y = ny; return this; }

        public SimScript Hold(Shape s, double ms) { return Add(s, ms, x, y, size, 0.5, null); }
        public SimScript Pinch(Shape s, double ms) { return Add(s, ms, x, y, size, 0.03, null); }
        public SimScript Glide(Shape s, double toX, double toY, double ms) { return Add(s, ms, toX, toY, size, s == Shape.PinchIndex || s == Shape.PinchMiddle ? 0.03 : 0.5, null); }
        public SimScript Grow(Shape s, double toSize, double ms) { Add(s, ms, x, y, toSize, 0.5, null); return this; }
        public SimScript Size(double s) { size = s; return this; }

        public SimScript Away(double ms)
        {
            Step st = new Step(); st.Ms = ms; st.Gone = true;
            Steps.Add(st);
            return this;
        }

        public SimScript Mark(string text) { return Do(text, null); }

        public SimScript Do(string text, Action a)
        {
            Step st = new Step(); st.Ms = 0; st.Gone = true; st.Mark = text; st.AtStart = a;
            Steps.Add(st);
            return this;
        }

        SimScript Add(Shape s, double ms, double toX, double toY, double toSize, double gap, string mark)
        {
            Step st = new Step();
            st.Ms = ms; st.Shape = s; st.X0 = x; st.Y0 = y; st.X1 = toX; st.Y1 = toY; st.S0 = size; st.S1 = toSize; st.Gap = gap; st.Mark = mark;
            Steps.Add(st);
            x = toX; y = toY; size = toSize;
            return this;
        }

        public double TotalMs { get { double t = 0; foreach (Step s in Steps) t += s.Ms; return t; } }

        // ---- playing it
        int index; double stepStart; bool started;
        readonly Random noise = new Random(7);
        public bool Done { get { return index >= Steps.Count; } }
        public bool Noise = true;

        public HandFrame Next(double tMs)
        {
            if (!started) { started = true; stepStart = tMs; Enter(); }
            while (index < Steps.Count && tMs - stepStart >= Steps[index].Ms)
            {
                stepStart += Steps[index].Ms;
                index++;
                Enter();
            }
            if (index >= Steps.Count) return HandSynth.None(tMs);
            Step s = Steps[index];
            if (s.Gone) return HandSynth.None(tMs);
            double k = s.Ms <= 0 ? 1 : (tMs - stepStart) / s.Ms;
            k = k * k * (3 - 2 * k);               // ease in and out, like a real arm
            return HandSynth.Make(tMs, s.Shape, s.X0 + (s.X1 - s.X0) * k, s.Y0 + (s.Y1 - s.Y0) * k, s.S0 + (s.S1 - s.S0) * k, s.Gap, Noise ? noise : null);
        }

        void Enter()
        {
            while (index < Steps.Count && Steps[index].Ms <= 0)
            {
                Step s = Steps[index];
                if (s.Mark != null) Log.Write("SIM " + s.Mark);
                if (s.AtStart != null) { try { s.AtStart(); } catch (Exception ex) { Log.Error("sim step", ex); } }
                index++;
            }
        }
    }
}
