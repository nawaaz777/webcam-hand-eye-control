// Hand Control - turns hand positions (21 points per picture) into pointer movement, clicks and keys.
// It only ever sees numbers. The camera picture stays inside the tracking page.
using System;
using System.Collections.Generic;

namespace HandControl
{
    internal enum Pose { None, Other, Point, Two, Open, Fist }

    internal struct RectD
    {
        public double L, T, R, B;
        public RectD(double l, double t, double r, double b) { L = l; T = t; R = r; B = b; }
        public double W { get { return R - L; } }
        public double H { get { return B - T; } }
        public bool Contains(double x, double y) { return x >= L && x < R && y >= T && y < B; }
    }

    // One camera picture's worth of hand. X/Y are 0..1 across the picture AS THE USER SEES IT
    // (already mirrored: X grows to the user's right), Y grows downwards.
    internal sealed class HandFrame
    {
        public double T;                 // milliseconds
        public bool Present;
        public double Aspect = 4.0 / 3;  // picture width / height
        public double Score;
        public bool HasWorld;
        public readonly double[] X = new double[21], Y = new double[21], Z = new double[21];
        public readonly double[] WX = new double[21], WY = new double[21], WZ = new double[21];   // metres
    }

    // What the engine can do to the PC.
    internal interface IActions
    {
        void MoveTo(double x, double y, bool snap);
        void CancelMove();
        void LeftDown();
        void LeftUp();
        void RightClick();
        void Wheel(int delta);
        void Key(ushort vk);
        void Note(string text);
        void GetCursor(out double x, out double y);
    }

    // What the engine can ask about the screen, the taskbar and the notch.
    internal interface IWorld
    {
        RectD Screen { get; }
        double BarY(double x);               // line to sit on at the bottom (dock icons or taskbar) for a pointer at x, or NaN
        bool NotchExists { get; }
        bool NotchOpen { get; }
        bool NotchRect(out RectD r);         // the open panel, in screen pixels
        void NotchOpenNow();
        void NotchClose(double backX, double backY, bool haveBack);
        void NotchTab(int dir);
        void NotchPlayPause();
        // What can be pressed around a place (Targets.cs). Answers with what is known - maybe null, maybe
        // about another place - and has the place looked at afresh; waitMs > 0 waits that long for it.
        TargetSet TargetsNear(double x, double y, double reachX, double reachY, double now, int waitMs);
    }

    // "One Euro" smoothing: steady when the hand is still, quick when it moves.
    internal sealed class OneEuro
    {
        public double MinCutoff = 1.0, Beta = 0.0035, DCutoff = 1.0;
        bool has; double xPrev, dxPrev, tPrev;

        public void Reset() { has = false; }

        static double Alpha(double cutoff, double dt)
        {
            double tau = 1.0 / (2 * Math.PI * cutoff);
            return 1.0 / (1.0 + tau / dt);
        }

        public double Filter(double x, double tMs)
        {
            if (!has) { has = true; xPrev = x; dxPrev = 0; tPrev = tMs; return x; }
            double dt = (tMs - tPrev) / 1000.0;
            if (dt <= 0.0005) return xPrev;
            if (dt > 0.5) { xPrev = x; dxPrev = 0; tPrev = tMs; return x; }
            double dx = (x - xPrev) / dt;
            double ad = Alpha(DCutoff, dt);
            double dxHat = ad * dx + (1 - ad) * dxPrev;
            double cutoff = MinCutoff + Beta * Math.Abs(dxHat);
            double a = Alpha(cutoff, dt);
            double xHat = a * x + (1 - a) * xPrev;
            xPrev = xHat; dxPrev = dxHat; tPrev = tMs;
            return xHat;
        }
    }

    // Everything worked out from one picture.
    internal sealed class Features
    {
        public Pose Raw;
        public readonly bool[] Ext = new bool[4], Curl = new bool[4];
        public readonly double[] Straight = new double[4];
        public double PinchI, PinchM, PinchI3 = -1, PinchM3 = -1;
        public bool EligI, EligM;
        public double TipX, TipY, KnX, KnY, PalmX, PalmY, TwoY, Size;

        static readonly int[] Mcp = { 5, 9, 13, 17 }, Pip = { 6, 10, 14, 18 }, Dip = { 7, 11, 15, 19 }, Tip = { 8, 12, 16, 20 };

        static double D3(double[] x, double[] y, double[] z, int a, int b)
        {
            double dx = x[a] - x[b], dy = y[a] - y[b], dz = z[a] - z[b];
            return Math.Sqrt(dx * dx + dy * dy + dz * dz);
        }

        public static Features From(HandFrame f)
        {
            Features r = new Features();
            // Two spaces: "flat" = the picture, with X stretched so distances are even; "solid" = 3D.
            double[] fx = new double[21], fy = new double[21], fz = new double[21];
            for (int i = 0; i < 21; i++) { fx[i] = f.X[i] * f.Aspect; fy[i] = f.Y[i]; fz[i] = f.Z[i] * f.Aspect; }
            double[] sx = f.HasWorld ? f.WX : fx, sy = f.HasWorld ? f.WY : fy, sz = f.HasWorld ? f.WZ : fz;
            double[] zero = new double[21];

            for (int k = 0; k < 4; k++)
            {
                double chain = D3(sx, sy, sz, Mcp[k], Pip[k]) + D3(sx, sy, sz, Pip[k], Dip[k]) + D3(sx, sy, sz, Dip[k], Tip[k]);
                double s = chain > 1e-9 ? D3(sx, sy, sz, Mcp[k], Tip[k]) / chain : 0;
                double tipW = D3(sx, sy, sz, Tip[k], 0), pipW = D3(sx, sy, sz, Pip[k], 0);
                r.Straight[k] = s;
                r.Ext[k] = s > 0.86 && tipW > pipW * 1.02;
                r.Curl[k] = !r.Ext[k] && (s < 0.80 || tipW < pipW);
            }

            if (r.Ext[0] && r.Ext[1] && r.Ext[2] && !r.Curl[3]) r.Raw = Pose.Open;
            else if (r.Ext[0] && !r.Ext[1] && !r.Ext[2] && !r.Ext[3]) r.Raw = Pose.Point;
            else if (r.Ext[0] && r.Ext[1] && !r.Ext[2] && !r.Ext[3]) r.Raw = Pose.Two;
            else if (r.Curl[0] && r.Curl[1] && r.Curl[2] && r.Curl[3]) r.Raw = Pose.Fist;
            else r.Raw = Pose.Other;

            double size = Math.Max(D3(fx, fy, zero, 0, 9), 1.25 * D3(fx, fy, zero, 5, 17));
            if (size < 1e-6) size = 1e-6;
            r.Size = size;
            r.PinchI = D3(fx, fy, zero, 4, 8) / size;
            r.PinchM = D3(fx, fy, zero, 4, 12) / size;
            if (f.HasWorld)
            {
                double palm = D3(sx, sy, sz, 0, 9);
                if (palm > 1e-6) { r.PinchI3 = D3(sx, sy, sz, 4, 8) / palm; r.PinchM3 = D3(sx, sy, sz, 4, 12) / palm; }
            }
            // A finger folded into a fist is not a pinch, even though the thumb lies close to it.
            r.EligI = D3(sx, sy, sz, 8, 0) > 0.9 * D3(sx, sy, sz, 6, 0);
            r.EligM = D3(sx, sy, sz, 12, 0) > 0.9 * D3(sx, sy, sz, 10, 0);

            r.TipX = f.X[8]; r.TipY = f.Y[8];
            r.KnX = f.X[5]; r.KnY = f.Y[5];
            r.PalmX = (f.X[0] + f.X[5] + f.X[9] + f.X[13] + f.X[17]) / 5;
            r.PalmY = (f.Y[0] + f.Y[5] + f.Y[9] + f.Y[13] + f.Y[17]) / 5;
            r.TwoY = (f.Y[8] + f.Y[12]) / 2;
            return r;
        }
    }

    internal sealed class Engine
    {
        readonly Settings cfg;
        readonly IActions act;
        readonly IWorld world;

        public bool Armed;
        public Pose Pose = Pose.None;
        public Features Last;
        public bool HandSeen { get { return handNow; } }
        public bool LeftIsDown { get { return leftDown; } }
        public bool IslandMode { get { return islandMode; } }
        public double LastActionT = -1e9;       // last time we actually steered the PC
        public double LastHandT { get { return lastHandT; } }

        double now, lastHandT = -1e9, poseSince;
        bool handNow;
        Pose rawPrev = Pose.None; int rawCount;

        // pointer
        readonly OneEuro fx = new OneEuro(), fy = new OneEuro(), dfx = new OneEuro(), dfy = new OneEuro();
        bool pointing; double curX, curY; bool haveCur;
        double pointerResumeAt, stickyUntil, stickyX, stickyY;
        struct Sample { public double T, X, Y, S; }
        readonly List<Sample> trail = new List<Sample>();

        // pinch
        bool leftDown, dragging, rightHeld;
        int lWant, lRelease, rWant, rRelease;
        double lockX, lockY, kx0, ky0, offX, offY;

        // scroll
        bool scrolling; double scrollPrevY, scrollAcc;

        // open-hand gestures
        readonly List<Sample> palm = new List<Sample>();
        double lastOpenT = -1e9, gestureBlockUntil, swipeBlockUntil, pushBlockUntil;
        int lastSwipeDir; double lastSwipeT = -1e9;

        // island
        bool islandMode, haveSaved; double savedX, savedY;
        double zoneSince = -1, islandBlockUntil, islandLostSince = -1, fistBlockUntil;

        double suppressUntil;

        public Engine(Settings cfg, IActions act, IWorld world)
        {
            this.cfg = cfg; this.act = act; this.world = world;
            Retune();
        }

        void Retune()
        {
            double h = Math.Max(400, world.Screen.H);
            OneEuro[] all = { fx, fy, dfx, dfy };
            foreach (OneEuro f in all) { f.MinCutoff = 1.0 / cfg.Smoothing; f.Beta = 7.5 / h; f.DCutoff = 1.0; }
        }

        // ------------------------------------------------------------------ outside events

        public void Reset(double t)
        {
            now = t;
            ReleaseAll();
            Armed = false; Pose = Pose.None; rawPrev = Pose.None; rawCount = 0; handNow = false;
            pointing = false; scrolling = false; islandMode = false; zoneSince = -1;
            palm.Clear(); trail.Clear();
        }

        // The real mouse moved or was clicked: let go at once and stay out until woken again.
        public void OnPhysicalMouse(double t)
        {
            now = t;
            bool was = Armed || leftDown;
            ReleaseAll();
            act.CancelMove();
            Armed = false; islandMode = false; pointing = false; scrolling = false;
            if (was) act.Note("Mouse in charge");
        }

        // A real key was pressed: keep hands-off for a moment so typing hands cannot click.
        public void OnPhysicalKey(double t)
        {
            now = t;
            if (leftDown) ReleaseAll();
            suppressUntil = t + cfg.TypingPauseMs;
        }

        public void ReleaseAll()
        {
            if (leftDown) { act.LeftUp(); leftDown = false; dragging = false; }
            rightHeld = false; lWant = lRelease = rWant = rRelease = 0;
        }

        // ------------------------------------------------------------------ one picture

        public void Process(HandFrame f)
        {
            now = f.T;
            if (!f.Present) { NoHand(); return; }
            handNow = true;
            lastHandT = now;

            Features ft = Features.From(f);
            Last = ft;
            UpdatePose(ft);

            if (!Armed) { TryWake(); return; }
            if (now < suppressUntil) { pointing = false; scrolling = false; return; }

            bool notchOpen = cfg.Island && world.NotchExists && world.NotchOpen;
            if (islandMode && !notchOpen)
            {
                if (islandLostSince < 0) islandLostSince = now;
                else if (now - islandLostSince > 900) { islandMode = false; islandLostSince = -1; }
            }
            else islandLostSince = -1;

            if (cfg.Clicks) UpdatePinch(ft);
            UpdatePointer(ft);
            if (cfg.Scroll) UpdateScroll(ft);
            UpdateOpenHand(ft, notchOpen);
            UpdateFist(notchOpen);
        }

        void NoHand()
        {
            handNow = false;
            double gone = now - lastHandT;
            if (leftDown && gone > 450) ReleaseAll();
            if (gone > 300)
            {
                Pose = Pose.None; rawPrev = Pose.None; rawCount = 0;
                pointing = false; scrolling = false; zoneSince = -1;
                palm.Clear();
            }
            if (Armed && gone > cfg.SleepAfterSeconds * 1000)
            {
                Armed = false; islandMode = false;
                act.Note("Asleep");
            }
        }

        void UpdatePose(Features ft)
        {
            if (ft.Raw == rawPrev) rawCount++; else { rawPrev = ft.Raw; rawCount = 1; }
            if (rawCount >= 2 && Pose != ft.Raw) { Pose = ft.Raw; poseSince = now; }
        }

        void TryWake()
        {
            if (now < suppressUntil) return;
            if (Pose == Pose.Open && now - poseSince >= cfg.WakeHoldMs)
            {
                Armed = true;
                gestureBlockUntil = now + 500;
                palm.Clear(); trail.Clear();
                pointing = false; scrolling = false; zoneSince = -1;
                Retune();
                act.Note("Awake");
            }
        }

        // ------------------------------------------------------------------ pointer

        RectD PointerArea()
        {
            RectD r;
            if (islandMode && world.NotchRect(out r) && r.W > 40 && r.H > 40) return r;
            return world.Screen;
        }

        static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        void Steer(double x, double y, bool snap)
        {
            RectD s = world.Screen;
            if (x < s.L) x = s.L; if (x > s.R - 1) x = s.R - 1;
            if (y < s.T) y = s.T; if (y > s.B - 1) y = s.B - 1;
            act.MoveTo(x, y, snap);
            curX = x; curY = y; haveCur = true;
            LastActionT = now;
            Sample sm = new Sample(); sm.T = now; sm.X = x; sm.Y = y;
            trail.Add(sm);
            while (trail.Count > 0 && now - trail[0].T > 1200 && trail.Count > 1) trail.RemoveAt(0);
        }

        void UpdatePointer(Features ft)
        {
            if (leftDown || rightHeld) { pointing = false; return; }
            if (Pose != Pose.Point || ft.Raw != Pose.Point || now < pointerResumeAt) { pointing = false; return; }

            RectD area = PointerArea();
            double nx = Clamp01((ft.TipX - cfg.ActiveLeft) / (cfg.ActiveRight - cfg.ActiveLeft));
            double ny = Clamp01((ft.TipY - cfg.ActiveTop) / (cfg.ActiveBottom - cfg.ActiveTop));
            double tx = area.L + nx * (area.W - 1), ty = area.T + ny * (area.H - 1);
            if (!pointing) { fx.Reset(); fy.Reset(); pointing = true; }
            tx = fx.Filter(tx, now); ty = fy.Filter(ty, now);

            // Hand at the bottom of the active area: sit on the dock's icons (or the middle of the taskbar) so they are easy to pinch.
            if (!islandMode && ny >= 0.985)
            {
                double tb = world.BarY(tx);
                if (!double.IsNaN(tb)) ty = tb;
            }

            if (now < stickyUntil)
            {
                // Just clicked: stay put unless the hand really moves away, so a second pinch lands on the same spot.
                double sp = 0.03 * world.Screen.H;
                if (Math.Abs(tx - stickyX) < sp && Math.Abs(ty - stickyY) < sp) return;
                stickyUntil = 0;
            }
            if (haveCur && Math.Abs(tx - curX) < 1.0 && Math.Abs(ty - curY) < 1.0) return;
            Steer(tx, ty, false);
        }

        void Rewind(double msAgo, out double x, out double y)
        {
            double want = now - msAgo;
            for (int i = trail.Count - 1; i >= 0; i--)
            {
                if (trail[i].T <= want) { x = trail[i].X; y = trail[i].Y; return; }
            }
            if (trail.Count > 0 && now - trail[0].T < 1500) { x = trail[0].X; y = trail[0].Y; return; }
            act.GetCursor(out x, out y);
        }

        // ------------------------------------------------------------------ pinch = mouse button

        void UpdatePinch(Features ft)
        {
            bool solidI = ft.PinchI3 < 0 || ft.PinchI3 < cfg.PinchOpen * 1.6;
            bool solidM = ft.PinchM3 < 0 || ft.PinchM3 < cfg.PinchOpen * 1.6;
            bool notFist = ft.Raw != Pose.Fist && Pose != Pose.Fist;

            bool wantL = leftDown
                ? (ft.PinchI < cfg.PinchOpen)
                : (!rightHeld && notFist && ft.EligI && solidI && ft.PinchI < cfg.PinchClose && ft.PinchI <= ft.PinchM && now >= gestureBlockUntil);
            bool wantR = rightHeld
                ? (ft.PinchM < cfg.PinchOpen)
                : (!leftDown && notFist && ft.EligM && solidM && ft.PinchM < cfg.PinchClose && ft.PinchM < ft.PinchI && now >= gestureBlockUntil);

            // left button
            if (!leftDown)
            {
                lWant = wantL ? lWant + 1 : 0;
                if (lWant >= 2)
                {
                    Rewind(160, out lockX, out lockY);
                    Steer(lockX, lockY, true);
                    act.LeftDown();
                    leftDown = true; dragging = false; lWant = 0; lRelease = 0;
                    kx0 = ft.KnX; ky0 = ft.KnY;
                    dfx.Reset(); dfy.Reset();
                    pointing = false;
                }
            }
            else
            {
                lRelease = wantL ? 0 : lRelease + 1;
                if (lRelease >= 2)
                {
                    act.LeftUp();
                    act.Note(dragging ? "Drop" : "Click");
                    leftDown = false; lRelease = 0;
                    stickyUntil = now + 450; stickyX = curX; stickyY = curY;
                    pointerResumeAt = now + 120;
                    dragging = false;
                    LastActionT = now;
                }
                else
                {
                    RectD area = PointerArea();
                    double dx = (ft.KnX - kx0) / (cfg.ActiveRight - cfg.ActiveLeft) * area.W;
                    double dy = (ft.KnY - ky0) / (cfg.ActiveBottom - cfg.ActiveTop) * area.H;
                    double dist = Math.Sqrt(dx * dx + dy * dy);
                    double dead = 0.035 * world.Screen.H;
                    if (!dragging && dist > dead)
                    {
                        dragging = true;
                        offX = dx * dead / dist; offY = dy * dead / dist;
                        act.Note("Drag");
                    }
                    if (dragging)
                    {
                        double tx = dfx.Filter(lockX + dx - offX, now), ty = dfy.Filter(lockY + dy - offY, now);
                        Steer(tx, ty, false);
                    }
                }
            }

            // right click (thumb to middle finger)
            if (!rightHeld)
            {
                rWant = wantR ? rWant + 1 : 0;
                if (rWant >= 2)
                {
                    double x, y;
                    Rewind(160, out x, out y);
                    Steer(x, y, true);
                    act.RightClick();
                    act.Note("Right click");
                    rightHeld = true; rWant = 0; rRelease = 0;
                    pointing = false;
                }
            }
            else
            {
                rRelease = wantR ? 0 : rRelease + 1;
                if (rRelease >= 2)
                {
                    rightHeld = false; rRelease = 0;
                    stickyUntil = now + 450; stickyX = curX; stickyY = curY;
                    pointerResumeAt = now + 120;
                }
            }
        }

        // ------------------------------------------------------------------ two fingers = scroll

        void UpdateScroll(Features ft)
        {
            if (Pose != Pose.Two || leftDown || rightHeld) { scrolling = false; return; }
            if (!scrolling) { scrolling = true; scrollPrevY = ft.TwoY; scrollAcc = 0; return; }
            double dy = ft.TwoY - scrollPrevY;
            if (Math.Abs(dy) < 0.004) return;        // camera shimmer
            scrollPrevY = ft.TwoY;
            double sign = cfg.ScrollDirection == "natural" ? 1 : -1;   // "up": hand up (dy < 0) = wheel up
            scrollAcc += sign * dy * 2400 * cfg.ScrollSpeed;
            int steps = (int)(scrollAcc / 120);
            if (steps != 0)
            {
                scrollAcc -= steps * 120;
                act.Wheel(steps * 120);
                act.Note(steps > 0 ? "Scroll up" : "Scroll down");
                LastActionT = now;
            }
        }

        // ------------------------------------------------------------------ open hand: island, swipes, push

        void UpdateOpenHand(Features ft, bool notchOpen)
        {
            if (Pose == Pose.Open) lastOpenT = now;
            // A fast swipe blurs the picture for a moment: forgive a short gap.
            if (now - lastOpenT > 220 || leftDown || rightHeld) { palm.Clear(); zoneSince = -1; return; }
            if (Pose != Pose.Open && ft.Raw != Pose.Open && ft.Raw != Pose.Other) { return; }

            Sample s = new Sample(); s.T = now; s.X = ft.PalmX; s.Y = ft.PalmY; s.S = ft.Size;
            palm.Add(s);
            while (palm.Count > 0 && now - palm[0].T > 700) palm.RemoveAt(0);
            if (now < gestureBlockUntil) return;

            // --- raised open palm opens the notch
            if (cfg.Island && Pose == Pose.Open && ft.PalmY < cfg.IslandZone && now >= islandBlockUntil && world.NotchExists)
            {
                if (zoneSince < 0) zoneSince = now;
                if (now - zoneSince >= 350)
                {
                    zoneSince = -1;
                    if (!islandMode)
                    {
                        act.GetCursor(out savedX, out savedY);
                        RectD nr;
                        haveSaved = !(world.NotchRect(out nr) && nr.Contains(savedX, savedY));
                        islandMode = true;
                        islandBlockUntil = now + 1500;
                        gestureBlockUntil = now + 450;
                        palm.Clear();
                        if (!notchOpen) world.NotchOpenNow();
                        act.Note("Island");
                        LastActionT = now;
                        return;
                    }
                }
            }
            else zoneSince = -1;

            if (palm.Count < 3) return;
            Sample first = palm[0];

            // --- sideways swipe
            if (now >= swipeBlockUntil)
            {
                Sample old = first;
                for (int i = 0; i < palm.Count; i++) { if (now - palm[i].T <= 330) { old = palm[i]; break; } }
                double span = now - old.T;
                double dx = s.X - old.X, dy = s.Y - old.Y;
                if (span >= 100 && Math.Abs(dx) >= cfg.SwipeDistance && Math.Abs(dy) <= 0.5 * Math.Abs(dx) && now - first.T >= 200)
                {
                    int dir = dx > 0 ? 1 : -1;
                    // Bringing the hand back after a swipe is not a second swipe.
                    if (!(dir == -lastSwipeDir && now - lastSwipeT < 1300))
                    {
                        lastSwipeDir = dir; lastSwipeT = now;
                        swipeBlockUntil = now + 650; pushBlockUntil = now + 800;
                        palm.Clear();
                        if (notchOpen || islandMode)
                        {
                            if (cfg.Island) { world.NotchTab(dir); act.Note(dir > 0 ? "Next page" : "Previous page"); LastActionT = now; }
                        }
                        else if (cfg.MediaGestures)
                        {
                            act.Key(dir > 0 ? Native.VK_MEDIA_NEXT_TRACK : Native.VK_MEDIA_PREV_TRACK);
                            act.Note(dir > 0 ? "Next track" : "Previous track");
                            LastActionT = now;
                        }
                        return;
                    }
                    swipeBlockUntil = now + 300;
                    palm.Clear();
                    return;
                }
            }

            // --- push towards the camera (the hand gets bigger without moving sideways)
            if (now >= pushBlockUntil && now - first.T >= 380 && Pose == Pose.Open)
            {
                double minS = double.MaxValue; int minI = -1;
                for (int i = 0; i < palm.Count; i++)
                {
                    double age = now - palm[i].T;
                    if (age >= 130 && age <= 480 && palm[i].S < minS) { minS = palm[i].S; minI = i; }
                }
                if (minI >= 0 && s.S / minS >= cfg.PushGrow &&
                    Math.Abs(s.X - palm[minI].X) < 0.10 && Math.Abs(s.Y - palm[minI].Y) < 0.12)
                {
                    pushBlockUntil = now + 1500; swipeBlockUntil = now + 700;
                    palm.Clear();
                    if (notchOpen || islandMode) { if (cfg.Island) { world.NotchPlayPause(); act.Note("Play / pause"); LastActionT = now; } }
                    else if (cfg.MediaGestures) { act.Key(Native.VK_MEDIA_PLAY_PAUSE); act.Note("Play / pause"); LastActionT = now; }
                }
            }
        }

        void UpdateFist(bool notchOpen)
        {
            if (!cfg.Island || !(islandMode || notchOpen)) return;
            if (Pose != Pose.Fist || now - poseSince < 300 || now < fistBlockUntil) return;
            world.NotchClose(savedX, savedY, haveSaved && islandMode);
            islandMode = false; haveSaved = false;
            islandBlockUntil = now + 1200; fistBlockUntil = now + 1000;
            trail.Clear(); haveCur = false;
            act.Note("Island closed");
            LastActionT = now;
        }
    }
}
