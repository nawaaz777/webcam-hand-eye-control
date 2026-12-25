// Hand Control - the eye calibration screen: a dark full screen with one dot to follow,
// then two short prompts (close your eyes, open your mouth), then the result.
// CalibView only draws; GazeCalibration (Gaze.cs) decides what happens.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Globalization;
using System.Windows.Forms;

namespace HandControl
{
    internal static class CalibView
    {
        static readonly Color Back = Color.FromArgb(10, 10, 12);
        static readonly Color Blue = Color.FromArgb(10, 132, 255);
        static readonly Color Green = Color.FromArgb(48, 209, 88);
        static readonly Color Orange = Color.FromArgb(255, 159, 10);

        static Color White(double a) { return Color.FromArgb((int)Math.Round(255 * a), 255, 255, 255); }

        static void Centered(Graphics g, string text, string family, FontStyle style, double px, Color c, RectangleF box)
        {
            using (Font f = new Font(family, (float)px, style, GraphicsUnit.Pixel))
            using (SolidBrush b = new SolidBrush(c))
            using (StringFormat sf = new StringFormat())
            {
                sf.Alignment = StringAlignment.Center; sf.LineAlignment = StringAlignment.Near;
                g.DrawString(text, f, b, box, sf);
            }
        }

        // A soft-edged filled circle.
        static void Disc(Graphics g, double x, double y, double r, Color c)
        {
            using (SolidBrush b = new SolidBrush(c)) g.FillEllipse(b, (float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r));
        }

        static void Ring(Graphics g, double x, double y, double r, double w, Color c, double sweep)
        {
            using (Pen p = new Pen(c, (float)w))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                if (sweep >= 0.999) g.DrawEllipse(p, (float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r));
                else if (sweep > 0.001) g.DrawArc(p, (float)(x - r), (float)(y - r), (float)(2 * r), (float)(2 * r), -90, (float)(360 * sweep));
            }
        }

        // ---- three small line drawings, in the manner of system symbols

        static void GlyphEye(Graphics g, double cx, double cy, double u, bool shut, Color c)
        {
            using (Pen p = new Pen(c, (float)(u * 0.11)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                float w = (float)(u * 1.7), h = (float)(u * 0.95);
                if (shut)
                {
                    g.DrawArc(p, (float)cx - w / 2, (float)(cy - h * 0.75), w, h, 20, 140);
                    for (int i = -2; i <= 2; i++)
                    {
                        double a = (90 + i * 26) * Math.PI / 180;
                        double x0 = cx + Math.Cos(a) * w * 0.47, y0 = cy - h * 0.25 + Math.Sin(a) * h * 0.47;
                        g.DrawLine(p, (float)x0, (float)y0, (float)(x0 + Math.Cos(a) * u * 0.2), (float)(y0 + Math.Sin(a) * u * 0.2));
                    }
                }
                else
                {
                    using (GraphicsPath path = new GraphicsPath())
                    {
                        path.AddBezier((float)cx - w / 2, (float)cy, (float)cx - w / 4, (float)cy - h * 0.72f, (float)cx + w / 4, (float)cy - h * 0.72f, (float)cx + w / 2, (float)cy);
                        path.AddBezier((float)cx + w / 2, (float)cy, (float)cx + w / 4, (float)cy + h * 0.72f, (float)cx - w / 4, (float)cy + h * 0.72f, (float)cx - w / 2, (float)cy);
                        g.DrawPath(p, path);
                    }
                    float r = (float)(u * 0.27);
                    g.DrawEllipse(p, (float)cx - r, (float)cy - r, 2 * r, 2 * r);
                }
            }
        }

        static void GlyphMouth(Graphics g, double cx, double cy, double u, Color c)
        {
            using (Pen p = new Pen(c, (float)(u * 0.11)))
            {
                p.LineJoin = LineJoin.Round;
                float w = (float)(u * 1.15), h = (float)(u * 1.05);
                g.DrawEllipse(p, (float)cx - w / 2, (float)cy - h / 2, w, h);
            }
        }

        static void GlyphBadge(Graphics g, double cx, double cy, double u, Color c, bool tick)
        {
            Disc(g, cx, cy, u * 0.62, c);
            using (Pen p = new Pen(Color.White, (float)(u * 0.13)))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                if (tick)
                    g.DrawLines(p, new PointF[] { new PointF((float)(cx - u * 0.27), (float)(cy + u * 0.02)), new PointF((float)(cx - u * 0.07), (float)(cy + u * 0.22)), new PointF((float)(cx + u * 0.29), (float)(cy - u * 0.2)) });
                else
                {
                    g.DrawLine(p, (float)cx, (float)(cy - u * 0.28), (float)cx, (float)(cy + u * 0.06));
                    g.DrawLine(p, (float)cx, (float)(cy + u * 0.28), (float)cx, (float)(cy + u * 0.285));
                }
            }
        }

        // glyph, title, body, small print: stacked in the middle of the screen
        static void Card(Graphics g, Rectangle r, double s, int glyph, Color glyphColor, string title, string body, string small, double bar)
        {
            double cx = r.Left + r.Width / 2.0, y = r.Top + r.Height * 0.5 - 150 * s;
            double u = 64 * s;
            if (glyph == 1) GlyphEye(g, cx, y, u, true, glyphColor);
            else if (glyph == 2) GlyphMouth(g, cx, y, u, glyphColor);
            else if (glyph == 3) GlyphBadge(g, cx, y, u, glyphColor, true);
            else if (glyph == 4) GlyphBadge(g, cx, y, u, glyphColor, false);
            else GlyphEye(g, cx, y, u, false, glyphColor);
            y += 70 * s;
            float w = (float)Math.Min(r.Width * 0.8, 760 * s);
            Centered(g, title, "Segoe UI Semibold", FontStyle.Regular, 40 * s, White(0.96), new RectangleF((float)cx - w / 2, (float)y, w, (float)(60 * s)));
            y += 66 * s;
            Centered(g, body, "Segoe UI", FontStyle.Regular, 20 * s, White(0.62), new RectangleF((float)cx - w / 2, (float)y, w, (float)(120 * s)));
            y += 118 * s;
            if (bar >= 0)
            {
                double bw = 200 * s, bh = 4 * s;
                using (SolidBrush track = new SolidBrush(White(0.14))) g.FillRectangle(track, (float)(cx - bw / 2), (float)y, (float)bw, (float)bh);
                using (SolidBrush fill = new SolidBrush(White(0.8))) g.FillRectangle(fill, (float)(cx - bw / 2), (float)y, (float)(bw * Math.Max(0, Math.Min(1, bar))), (float)bh);
                y += 26 * s;
            }
            if (small != null && small.Length > 0)
                Centered(g, small, "Segoe UI", FontStyle.Regular, 15 * s, White(0.38), new RectangleF((float)cx - w / 2, (float)y, w, (float)(40 * s)));
        }

        static string Pct(double v) { return Math.Round(v * 100).ToString(CultureInfo.InvariantCulture) + "%"; }

        public static string Quality(GazeModel m)
        {
            double e = Math.Max(m.ErrX, m.ErrY);
            return e < 0.05 ? "Sharp" : e < 0.09 ? "Good" : e < 0.14 ? "Rough" : "Very rough";
        }

        public static void Paint(Graphics g, Rectangle r, GazeCalibration c, double s)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
            g.PixelOffsetMode = PixelOffsetMode.HighQuality;
            using (SolidBrush b = new SolidBrush(Back)) g.FillRectangle(b, r);
            if (c == null) return;

            switch (c.State)
            {
                case GazeCalibration.Phase.Intro:
                    Card(g, r, s, 0, White(0.92), "Watch the dot",
                         "A white dot is about to move around the screen.\nKeep your eyes on it the whole time. That teaches the pointer to follow your eyes.",
                         c.FaceSeen || c.PhaseProgress < 0.5 ? "About 45 seconds  \u00b7  Esc cancels" : "I can't see your face yet", c.PhaseProgress);
                    break;

                case GazeCalibration.Phase.Dots:
                {
                    // progress along the very top edge, out of the way of every dot
                    double done = (c.Dot + c.DotProgress) / GazeCalibration.Count;
                    using (SolidBrush track = new SolidBrush(White(0.08))) g.FillRectangle(track, r.Left, r.Top, r.Width, (float)(3 * s));
                    using (SolidBrush fill = new SolidBrush(White(0.45))) g.FillRectangle(fill, r.Left, r.Top, (float)(r.Width * done), (float)(3 * s));

                    double x = r.Left + c.ShownX * r.Width, y = r.Top + c.ShownY * r.Height;
                    Disc(g, x, y, 34 * s, White(0.05)); Disc(g, x, y, 24 * s, White(0.07));
                    double travel = GazeCalibration.TravelMs / (GazeCalibration.TravelMs + GazeCalibration.CollectMs);
                    // a wide ring closes in on the dot while the eyes travel, then a blue ring fills while it reads
                    if (!c.Collecting)
                    {
                        double k = Math.Min(1, c.DotProgress / travel);
                        double ease = 1 - (1 - k) * (1 - k);
                        Ring(g, x, y, (46 - 24 * ease) * s, 2 * s, White(0.15 + 0.35 * ease), 1);
                    }
                    else
                    {
                        double k = Math.Min(1, (c.DotProgress - travel) / (1 - travel));
                        Ring(g, x, y, 22 * s, 3.5 * s, White(0.16), 1);
                        Ring(g, x, y, 22 * s, 3.5 * s, Blue, k);
                    }
                    Disc(g, x, y, 12 * s, Color.White);
                    Disc(g, x, y, 2.6 * s, Back);
                    if (!c.FaceSeen)
                        Centered(g, "I can't see your face", "Segoe UI", FontStyle.Regular, 18 * s, Orange,
                                 new RectangleF(r.Left, (float)(r.Top + r.Height * 0.62), r.Width, (float)(40 * s)));
                    break;
                }

                case GazeCalibration.Phase.Eyes:
                    Card(g, r, s, 1, c.EyesShutNow ? Blue : White(0.92), "Close both eyes",
                         "Keep them shut until you hear the sound, then open them.\nThis teaches it what a blink-click looks like on you.",
                         "Skips by itself if you'd rather not", -1);
                    break;

                case GazeCalibration.Phase.Mouth:
                    Card(g, r, s, 2, White(0.92), "Open your mouth wide",
                         "Then close it again.\nThat is the signal that turns the head and eye pointer on and off.",
                         "Skips by itself if you'd rather not", -1);
                    break;

                case GazeCalibration.Phase.Done:
                {
                    GazeModel m = c.Result;
                    string body = m == null ? "" :
                        Quality(m) + " fit: it lands within about " + Pct(m.ErrX) + " of the screen across and " + Pct(m.ErrY) + " up and down.\n" +
                        "Look at a place and the pointer goes there. Small head movements fine-tune it.";
                    Card(g, r, s, 3, Green, "Eyes calibrated", body, "A long blink clicks  \u00b7  Ctrl+Alt+K calibrates again", -1);
                    break;
                }

                case GazeCalibration.Phase.Failed:
                    Card(g, r, s, 4, Orange, "That didn't take", c.FailWhy, "Nothing was changed  \u00b7  Ctrl+Alt+K tries again", -1);
                    break;

                case GazeCalibration.Phase.Cancelled:
                    Card(g, r, s, 4, Orange, "Calibration cancelled", "Nothing was changed.", "", -1);
                    break;
            }
        }

        // Testing: the screens side by side in one picture file (made-up state, no camera).
        public static void RenderSheet(string file)
        {
            int w = 1280, h = 720; double s = 1.0;
            using (Bitmap bmp = new Bitmap(w * 2, h * 3, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    for (int i = 0; i < 6; i++)
                    {
                        GazeCalibration c = new GazeCalibration();
                        c.FaceSeen = true;
                        if (i == 0) { c.State = GazeCalibration.Phase.Intro; c.PhaseProgress = 0.4; }
                        else if (i == 1) { c.State = GazeCalibration.Phase.Dots; c.Dot = 3; c.DotX = 0.71; c.DotY = 0.29; c.ShownX = 0.71; c.ShownY = 0.29; c.DotProgress = 0.2; }
                        else if (i == 2) { c.State = GazeCalibration.Phase.Dots; c.Dot = 8; c.DotX = 0.5; c.DotY = 0.92; c.ShownX = 0.5; c.ShownY = 0.92; c.DotProgress = 0.75; c.Collecting = true; }
                        else if (i == 3) { c.State = GazeCalibration.Phase.Eyes; c.EyesShutNow = true; }
                        else if (i == 4) { c.State = GazeCalibration.Phase.Mouth; }
                        else { c.State = GazeCalibration.Phase.Done; c.Result = new GazeModel(); c.Result.ErrX = 0.043; c.Result.ErrY = 0.071; c.Result.Valid = true; }
                        Rectangle r = new Rectangle((i % 2) * w, (i / 2) * h, w, h);
                        g.SetClip(r);
                        Paint(g, r, c, s);
                        g.ResetClip();
                        using (Pen p = new Pen(Color.FromArgb(60, 60, 64))) g.DrawRectangle(p, r.X, r.Y, r.Width - 1, r.Height - 1);
                    }
                }
                bmp.Save(file, ImageFormat.Png);
            }
        }
    }

    // The full-screen window. It never takes the keyboard (Esc is seen by the app's own keyboard watcher).
    internal sealed class CalibForm : Form
    {
        public GazeCalibration Calib;
        readonly double scale;

        public CalibForm(GazeCalibration c)
        {
            Calib = c;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Bounds = Screen.PrimaryScreen.Bounds;
            BackColor = Color.FromArgb(10, 10, 12);
            Text = "Hand Control eye calibration";
            double s = 1;
            try { s = Math.Max(1.0, Native.GetDpiForSystem() / 96.0); } catch { }
            scale = s;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true);
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        public void ShowOnTop()
        {
            Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW);
        }

        protected override void OnPaint(PaintEventArgs e)
        {
            CalibView.Paint(e.Graphics, ClientRectangle, Calib, scale);
        }
    }
}
