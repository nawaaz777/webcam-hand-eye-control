// Hand Control - head and eyes. The nose steers the pointer (like a mouse: small head movements,
// no fixed "centre"), a long blink clicks, and a steady look up or down jumps to the notch or the dock.
// Like the hand engine it only ever sees numbers; the camera picture stays in the tracking page.
using System;

namespace HandControl
{
    // One camera picture's worth of face.
    internal sealed class FaceFrame
    {
        public double T;                 // milliseconds
        public bool Present;
        public double Aspect = 4.0 / 3;  // picture width / height
        public double X, Y;              // tip of the nose, 0..1 across the picture AS THE USER SEES IT (already mirrored)
        public double W;                 // width of the face as a part of the picture's width
        public double Blink;             // 0 = open .. 1 = closed, taken from the MORE OPEN eye, so a wink does not count
        public double Up, Down;          // how far the eyes look up / down, 0..1 (both eyes averaged)
        public double Jaw;               // mouth open, 0..1
        // where the eyes point (only when the tracking page could make the eyes out)
        public bool HasGaze;
        public double Gx, Gy;            // where the coloured part of the eye sits between the eye corners, across / down
        public double Bh;                // the face model's own "looking sideways" reading
        public double Yaw, Pitch, Roll;  // how the head is turned, nodded and tilted
    }

    internal sealed class HeadEngine
    {
        readonly Settings cfg;
        readonly IActions act;
        readonly IWorld world;
        readonly OneEuro fx = new OneEuro(), fy = new OneEuro();

        public bool Awake { get; private set; }
        public bool FaceSeen { get; private set; }
        public bool Suspended { get; private set; }      // the hand is steering, the head waits
        public bool EyesClosed { get; private set; }
        public bool LeftIsDown { get; private set; }     // held by a pinch while the head steers
        public bool HaveBase { get; private set; }
        public double BaseUp, BaseDown;                  // how the eyes sit when looking at the middle of the screen
        public double LastFaceT = -1e9, LastActionT = -1e9;
        public FaceFrame Last;
        public readonly GazeTracker Gaze = new GazeTracker();   // where the eyes rest (needs the eye calibration)
        public int EyeJumps;                             // how often the pointer went to where the eyes looked
        public bool EyesSteer { get { return cfg.EyePointer && Gaze.Ready; } }
        double eyeQuietUntil;
        double headMovedAt = -1e9, headTravel;            // when the head last moved the pointer on purpose (the eyes then wait their turn)
        // aiming for what was meant (Targets.cs)
        public int EyeSnaps;                             // how often the eyes' landing place was moved onto something pressable
        public int ClickFixes;                           // how often a press just beside something was given to it
        readonly System.Collections.Generic.Dictionary<int, int> used = new System.Collections.Generic.Dictionary<int, int>();   // what was pressed, this run only
        double handledFix = -1, snapWaitSince = -1;

        double px, py, pt; bool have;                    // last smoothed nose position
        double cx, cy; bool haveCursor;                  // where we hold the pointer
        double jawSince = -1; bool jawLatched;
        double closedSince = -1;
        double baseStart = -1, baseUpSum, baseDownSum; int baseN;
        double upSince = -1, downSince = -1, zoneQuietUntil;
        double typingUntil;
        double dwellX, dwellY, dwellSince = -1; bool dwellFired;
        int pinchFrames; double handLostAt = -1;

        // how far the pointer goes for a head movement of one face-width (in screen widths / heights)
        const double GainX = 3.0, GainY = 4.5;
        const double Slack = 0.002;                      // wobble allowance, in face-widths
        const double EyeRestMs = 900;                    // after the eyes have moved the pointer they leave it alone this long
        const double HeadFirstMs = 450;                  // ...and they never move it while the head is, or has just been, moving it
        const double EyeFine = 0.7;                      // with the eyes doing the far moves, the head only aims: gentler, and steadier at rest
        const double BlinkStill = 0.06;                  // a clicking blink moves the nose less than this, in face-widths
        double shutX, shutY, shutMoved;

        public HeadEngine(Settings cfg, IActions act, IWorld world)
        {
            this.cfg = cfg; this.act = act; this.world = world;
            // positions here are parts of the picture (0..1), far smaller numbers than screen pixels
            fx.MinCutoff = fy.MinCutoff = 1.2; fx.Beta = fy.Beta = 60;
        }

        static double Clamp01(double v) { return v < 0 ? 0 : (v > 1 ? 1 : v); }

        // Eyes count as open again below this. Once calibrated it sits halfway between this person's
        // normal open reading and the "shut" level, so eyes that read fairly high while open
        // (looking down at the screen does that) still count as open.
        double ReopenLevel
        {
            get
            {
                double r = cfg.BlinkClose * 0.6;
                if (Gaze.Ready) r = Math.Max(r, (Gaze.Model.OpenBlink + cfg.BlinkClose) / 2);
                return r;
            }
        }

        public void Wake(double now)
        {
            if (Awake) return;
            Awake = true;
            have = false; haveCursor = false;
            closedSince = -1; EyesClosed = false;
            HaveBase = false; baseStart = -1; baseUpSum = baseDownSum = 0; baseN = 0;
            upSince = downSince = -1; zoneQuietUntil = now + 1500;
            dwellSince = -1; dwellFired = false;
            Gaze.Reset(); eyeQuietUntil = now + 400;
            LastActionT = now;
            if (LastFaceT < now) LastFaceT = now;        // turned on with no face in view yet: give it the usual few seconds
            act.Note("Head on");
        }

        public void Sleep(string why)
        {
            bool was = Awake;
            Awake = false; Suspended = false;
            have = false; haveCursor = false; closedSince = -1; EyesClosed = false; upSince = downSince = -1;
            Gaze.Reset();
            Release();
            if (was) { act.CancelMove(); act.Note(why); }
        }

        public void Toggle(double now) { if (Awake) Sleep("Head off"); else Wake(now); }

        void Release()
        {
            pinchFrames = 0; handLostAt = -1;
            if (LeftIsDown) { LeftIsDown = false; act.LeftUp(); }
        }

        public void Reset(double now)
        {
            Sleep("Head off");
            FaceSeen = false; jawSince = -1; jawLatched = false; typingUntil = 0;
        }

        public void ReleaseAll() { Release(); }

        public void OnPhysicalMouse(double now) { if (Awake || LeftIsDown) Sleep("Mouse in charge"); }

        public void OnPhysicalKey(double now) { typingUntil = now + cfg.TypingPauseMs; }

        static double Clamp(double v, double lo, double hi) { return v < lo ? lo : (v > hi ? hi : v); }

        void Remember(Target t)
        {
            if (t == null || t.Key == 0) return;
            int n; used.TryGetValue(t.Key, out n); used[t.Key] = n + 1;
        }

        // Have the place under the pointer looked at, so the answer is in by the time a press comes.
        void PrimeClick(double now)
        {
            if (!cfg.ClickSnap || !haveCursor) return;
            double reach = cfg.ClickSnapReach * world.Screen.W;
            world.TargetsNear(cx, cy, reach, reach, now, 0);
        }

        // The phone-keyboard trick: a press that lands just beside something pressable was meant for it.
        // On a button already, on text, or with nothing close: the press stays exactly where it is.
        void AimClick(double now)
        {
            if (!cfg.ClickSnap || !haveCursor) return;
            double reach = cfg.ClickSnapReach * world.Screen.W;
            TargetSet near = world.TargetsNear(cx, cy, reach, reach, now, 120);
            if (near == null || !near.Covers(cx, cy, now, 1500)) return;
            foreach (Target t in near.Items) if (t.R.Contains(cx, cy)) { Remember(t); return; }
            if (near.Under != 0) return;
            double px, py;
            Target best = Aim.Pick(near.Items, cx, cy, reach, reach, 1.0, used, 0, out px, out py);
            if (best == null) return;
            Log.Write("AIM press moved " + Math.Round(Math.Sqrt((px - cx) * (px - cx) + (py - cy) * (py - cy))) + " px onto the nearest of " + near.Items.Count + " things");
            cx = px; cy = py;
            act.MoveTo(cx, cy, true);
            ClickFixes++; Remember(best);
        }

        void Click(double now, bool right)
        {
            AimClick(now);
            if (right) act.RightClick(); else { act.LeftDown(); act.LeftUp(); }
            act.Note(right ? "Right click" : "Click");
            LastActionT = now;
        }

        // hand: what the hand looks like in this picture (null = no hand in view); handArmed: the hand engine is awake
        public void Process(FaceFrame f, Features hand, bool handArmed)
        {
            double now = f.T;
            Last = f;
            if (!f.Present)
            {
                FaceSeen = false; have = false; jawSince = -1; closedSince = -1; EyesClosed = false; upSince = downSince = -1;
                Gaze.Reset();
                if (LeftIsDown && now - LastFaceT > 600) Release();
                if (Awake && now - LastFaceT > cfg.SleepAfterSeconds * 1000.0) Sleep("Head asleep");
                return;
            }
            FaceSeen = true; LastFaceT = now;

            // ---- on / off: mouth wide open for a moment
            if (cfg.HeadWake == "mouth")
            {
                if (f.Jaw >= cfg.MouthOpen)
                {
                    if (jawSince < 0) jawSince = now;
                    if (!jawLatched && now - jawSince >= cfg.HeadWakeMs) { jawLatched = true; Toggle(now); }
                }
                else if (f.Jaw < cfg.MouthOpen * 0.6) { jawSince = -1; jawLatched = false; }
            }
            if (!Awake) { have = false; return; }

            // ---- the hand comes first: while it is awake and steering, the head only watches
            Suspended = handArmed;
            if (Suspended)
            {
                have = false; haveCursor = false; closedSince = -1; EyesClosed = false; upSince = downSince = -1; dwellSince = -1;
                Gaze.Reset();
                Release();
                return;
            }
            if (now < typingUntil) { have = false; haveCursor = false; closedSince = -1; EyesClosed = false; dwellSince = -1; Gaze.Reset(); return; }

            // ---- a pinch clicks (and holds, for dragging) at the place the head has chosen
            if (cfg.HeadPinchClick)
            {
                if (!LeftIsDown)
                {
                    bool pin = hand != null && hand.EligI && hand.PinchI < cfg.PinchClose;
                    pinchFrames = pin ? pinchFrames + 1 : 0;
                    if (pinchFrames >= 2) { LeftIsDown = true; handLostAt = -1; act.LeftDown(); act.Note("Holding"); LastActionT = now; }
                }
                else if (hand == null)
                {
                    if (handLostAt < 0) handLostAt = now; else if (now - handLostAt > 400) Release();
                }
                else { handLostAt = -1; if (hand.PinchI > cfg.PinchOpen) Release(); }
            }

            // ---- eyes shut: hold everything still; on opening, a long blink is a click
            if (f.Blink >= cfg.BlinkClose)
            {
                Gaze.Hold(now, 300);
                if (cfg.HeadClick == "blink" && !LeftIsDown) PrimeClick(now);
                if (!EyesClosed) { EyesClosed = true; closedSince = now; shutX = f.X; shutY = f.Y; shutMoved = 0; }
                else if (f.W > 0.03)
                {
                    double mx = (f.X - shutX) / f.W, my = (f.Y - shutY) / (f.Aspect * f.W);
                    shutMoved = Math.Max(shutMoved, Math.Sqrt(mx * mx + my * my));
                }
            }
            else if (EyesClosed && f.Blink < ReopenLevel)
            {
                double shut = now - closedSince;
                EyesClosed = false; closedSince = -1; have = false; upSince = downSince = -1; dwellSince = -1;
                Gaze.Hold(now, 300);
                // A blink only clicks if the head kept still meanwhile: looking down at the keyboard or
                // turning away also hides the eyes, and that must never click.
                if (cfg.HeadClick == "blink" && !LeftIsDown && shutMoved <= BlinkStill)
                {
                    if (shut >= cfg.BlinkClickMs && shut < 1100) Click(now, false);
                    else if (shut >= 1100 && shut < 2500) Click(now, true);
                }
                return;
            }
            if (EyesClosed) { have = false; return; }

            // ---- learn how the eyes sit when looking at the screen (first second after waking)
            // (not while the mouth is still open from turning it on: the eyes sit differently then)
            if (!HaveBase && f.Jaw < cfg.MouthOpen * 0.6)
            {
                if (baseStart < 0) baseStart = now;
                baseUpSum += f.Up; baseDownSum += f.Down; baseN++;
                if (now - baseStart >= 1000 && baseN >= 4) { BaseUp = baseUpSum / baseN; BaseDown = baseDownSum / baseN; HaveBase = true; }
            }

            RectD s = world.Screen;
            if (!haveCursor) { act.GetCursor(out cx, out cy); haveCursor = true; dwellSince = -1; }

            // ---- the eyes choose the place: when they rest somewhere well away from the pointer, it goes there.
            // (Close to the pointer nothing happens, so small head movements can do the fine aiming undisturbed.)
            if (EyesSteer && f.HasGaze)
            {
                // half-shut eyes make the eye numbers worthless: wait for them to open properly
                if (f.Blink >= (Gaze.Model.OpenBlink + cfg.BlinkClose) / 2) Gaze.Hold(now, 200);
                else Gaze.Add(f, now, s.W / s.H);
                if (!Gaze.HasFix) snapWaitSince = -1;
                // one decision per look: once the pointer has gone to a look (or was already on the thing looked at),
                // that same look does not move it again, so the head can step to a neighbour undisturbed
                if (Gaze.HasFix && Gaze.FixSince != handledFix && !LeftIsDown && now >= eyeQuietUntil && now - headMovedAt >= HeadFirstMs)
                {
                    double gx = s.L + Clamp01(Gaze.FixX) * (s.W - 1), gy = s.T + Clamp01(Gaze.FixY) * (s.H - 1);
                    double dx = (gx - cx) / s.W, dy = (gy - cy) / s.W;
                    double far = Math.Max(cfg.EyeJump, 1.3 * Gaze.Model.Radius(s.W / s.H));
                    if (Math.Sqrt(dx * dx + dy * dy) < far) snapWaitSince = -1;
                    else
                    {
                        // Which pressable thing near there is most likely meant? One "typical miss" of this
                        // person's calibration is the yardstick, the way a phone keyboard sizes its keys' catch areas.
                        bool due = now - Gaze.FixSince >= cfg.EyeDwellMs;
                        TargetSet near = null; double missX = 1, missY = 1;
                        if (cfg.EyeSnap)
                        {
                            missX = Clamp(Gaze.Model.ErrX, 0.02, 0.15) * s.W; missY = Clamp(Gaze.Model.ErrY, 0.02, 0.17) * s.H;
                            near = world.TargetsNear(gx, gy, cfg.EyeSnapReach * missX, cfg.EyeSnapReach * missY, now, due ? 200 : 0);
                            if (near != null && !near.Covers(gx, gy, now, 1200)) near = null;
                        }
                        if (due && cfg.EyeSnap && near == null && (snapWaitSince < 0 || now - snapWaitSince < 350))
                        {
                            if (snapWaitSince < 0) snapWaitSince = now;         // the answer is on its way: a moment more
                        }
                        else if (due)
                        {
                            snapWaitSince = -1; handledFix = Gaze.FixSince;
                            double tx = gx, ty = gy; Target meant = null;
                            if (near != null)
                            {
                                // never further than the pointer is allowed to sit from a look without being pulled back to it
                                meant = Aim.Pick(near.Items, gx, gy, missX, missY, cfg.EyeSnapReach, used, 0.9 * far * s.W, out tx, out ty);
                                if (meant == null) { tx = gx; ty = gy; }
                            }
                            if (meant != null && meant.R.Contains(cx, cy)) { /* the pointer is on it already */ }
                            else
                            {
                                if (meant != null)
                                {
                                    EyeSnaps++;
                                    Log.Write("AIM look moved " + Math.Round(Math.Sqrt((tx - gx) * (tx - gx) + (ty - gy) * (ty - gy))) + " px onto the likeliest of " + near.Items.Count + " things");
                                }
                                cx = tx; cy = ty;
                                act.MoveTo(cx, cy, false);
                                EyeJumps++;
                            }
                            eyeQuietUntil = now + EyeRestMs; dwellSince = -1; LastActionT = now;
                        }
                    }
                }
            }

            // ---- the nose steers
            double sx = fx.Filter(f.X, now), sy = fy.Filter(f.Y, now);
            if (have && f.W > 0.03)
            {
                double dt = Math.Max(0.02, (now - pt) / 1000.0);
                // A little slack around where the nose last "was": wobble inside it moves nothing,
                // but a slow, steady movement still gets through (that is what fine aiming needs).
                double fine = EyesSteer ? EyeFine : 1.0;
                double slackX = Slack * f.W / fine, slackY = Slack * f.W * f.Aspect / fine;
                headTravel *= Math.Exp(-dt / 0.35);
                double ex = sx - px, ey = sy - py;
                double mx = ex > slackX ? ex - slackX : (ex < -slackX ? ex + slackX : 0);
                double my = ey > slackY ? ey - slackY : (ey < -slackY ? ey + slackY : 0);
                sx = px + mx; sy = py + my;                                             // the new "was"
                double dxW = mx / f.W, dyW = my / (f.Aspect * f.W);                     // in face-widths
                double speed = Math.Sqrt(dxW * dxW + dyW * dyW) / dt;                   // face-widths a second
                if ((mx != 0 || my != 0) && dt < 0.5)
                {
                    double g = (0.55 + 1.05 * Clamp01((speed - 0.05) / 0.55)) * cfg.HeadSpeed * fine;   // slow = fine, fast = far
                    double stepX = dxW * GainX * g, stepY = dyW * GainY * g * s.H / s.W;      // in screen widths
                    headTravel += Math.Sqrt(stepX * stepX + stepY * stepY);
                    if (headTravel > 0.02) headMovedAt = now;                                 // a real movement, not wobble
                    cx += dxW * s.W * GainX * g;
                    cy += dyW * s.H * GainY * g;
                    if (cx < s.L) cx = s.L; if (cx > s.R - 1) cx = s.R - 1;
                    if (cy < s.T) cy = s.T; if (cy > s.B - 1) cy = s.B - 1;
                    act.MoveTo(cx, cy, false);
                }
            }
            px = sx; py = sy; pt = now; have = true;

            // ---- resting the pointer clicks (only if asked for in the settings)
            if (cfg.HeadClick == "dwell" && !LeftIsDown)
            {
                if (dwellSince < 0 || Math.Abs(cx - dwellX) > 45 || Math.Abs(cy - dwellY) > 45) { dwellX = cx; dwellY = cy; dwellSince = now; dwellFired = false; }
                else if (!dwellFired && now - dwellSince >= cfg.DwellMs) { dwellFired = true; Click(now, false); }
                else if (!dwellFired && now - dwellSince >= cfg.DwellMs * 0.5) PrimeClick(now);
            }

            // ---- a steady look up or down jumps to the notch or the dock
            // (not while the eyes steer: the pointer already goes where they look, and this fired by accident)
            if (cfg.LookZones && !EyesSteer && HaveBase && now >= zoneQuietUntil && !LeftIsDown)
            {
                if (f.Up - BaseUp >= cfg.LookAmount) { if (upSince < 0) upSince = now; } else upSince = -1;
                if (f.Down - BaseDown >= cfg.LookAmount) { if (downSince < 0) downSince = now; } else downSince = -1;
                if (upSince >= 0 && now - upSince >= cfg.LookHoldMs)
                {
                    upSince = downSince = -1; zoneQuietUntil = now + 2500;
                    if (world.NotchExists && !world.NotchOpen)
                    {
                        world.NotchOpenNow();                    // parks the pointer on the notch, which opens it
                        haveCursor = false; have = false;
                        act.Note("Island"); LastActionT = now;
                    }
                }
                else if (downSince >= 0 && now - downSince >= cfg.LookHoldMs)
                {
                    upSince = downSince = -1; zoneQuietUntil = now + 2500;
                    // with the eyes steering, stay under where they look; otherwise the middle of the bar
                    double x = EyesSteer ? cx : (s.L + s.R) / 2, y = world.BarY(x);
                    if (double.IsNaN(y)) y = s.B - 3;
                    cx = x; cy = y; have = false;
                    act.MoveTo(x, y, true);
                    act.Note("Dock"); LastActionT = now;
                }
            }
        }
    }
}
