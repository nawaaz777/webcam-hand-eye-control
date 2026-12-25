// Hand Control - how it looks: one colour per state, the small line drawings (hand, eye, pause),
// the tray and window icons made from them, and the dark tray menu.
// One colour means one thing everywhere: green = the hand is steering, blue = head and eyes,
// orange = ready and waiting, red = a problem, grey = paused.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace HandControl
{
    internal static class Look
    {
        public static readonly Color Green = Color.FromArgb(48, 209, 88);
        public static readonly Color Blue = Color.FromArgb(10, 132, 255);
        public static readonly Color Orange = Color.FromArgb(255, 159, 10);
        public static readonly Color Red = Color.FromArgb(255, 69, 58);
        public static readonly Color Grey = Color.FromArgb(142, 142, 147);
        public static readonly Color Surface = Color.FromArgb(28, 28, 30);
        public static readonly Color Ink = Color.FromArgb(245, 245, 247);

        public static Color StateColor(string state)
        {
            return state == "awake" ? Green : state == "head" || state == "calibrating" ? Blue :
                   state == "error" ? Red : state == "asleep" ? Orange : Grey;
        }

        public static GraphicsPath Round(RectangleF r, float rad)
        {
            float d = Math.Min(rad * 2, Math.Min(r.Width, r.Height));
            GraphicsPath p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        // ---- the drawings, each on a 32-unit grid placed at (x, y) and scaled to `size`

        public static void Hand(Graphics g, float x, float y, float size, Color c)
        {
            float u = size / 32f;
            using (Pen p = new Pen(c, 3.7f * u))
            using (SolidBrush b = new SolidBrush(c))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round;
                g.DrawLine(p, x + 11.0f * u, y + 16.0f * u, x + 10.3f * u, y + 7.6f * u);    // first finger
                g.DrawLine(p, x + 15.0f * u, y + 15.5f * u, x + 15.0f * u, y + 5.0f * u);    // middle
                g.DrawLine(p, x + 19.0f * u, y + 15.5f * u, x + 19.4f * u, y + 6.4f * u);    // ring
                g.DrawLine(p, x + 22.7f * u, y + 17.0f * u, x + 23.8f * u, y + 10.0f * u);   // little
                g.DrawLine(p, x + 10.6f * u, y + 22.0f * u, x + 5.6f * u, y + 16.4f * u);    // thumb
                using (GraphicsPath palm = Round(new RectangleF(x + 8.9f * u, y + 13.4f * u, 15.8f * u, 14.2f * u), 6.2f * u))
                    g.FillPath(b, palm);
            }
        }

        public static void Eye(Graphics g, float x, float y, float size, Color c)
        {
            float u = size / 32f, cx = x + 16 * u, cy = y + 16 * u;
            using (Pen p = new Pen(c, 2.7f * u))
            using (SolidBrush b = new SolidBrush(c))
            using (GraphicsPath path = new GraphicsPath())
            {
                p.LineJoin = LineJoin.Round;
                float w = 13.2f * u, h = 10.6f * u;
                path.AddBezier(cx - w, cy, cx - w * 0.5f, cy - h, cx + w * 0.5f, cy - h, cx + w, cy);
                path.AddBezier(cx + w, cy, cx + w * 0.5f, cy + h, cx - w * 0.5f, cy + h, cx - w, cy);
                path.CloseFigure();
                g.DrawPath(p, path);
                float r = 4.3f * u;
                g.FillEllipse(b, cx - r, cy - r, 2 * r, 2 * r);
            }
        }

        public static void PauseBars(Graphics g, float x, float y, float size, Color c)
        {
            float u = size / 32f;
            using (SolidBrush b = new SolidBrush(c))
            {
                using (GraphicsPath a = Round(new RectangleF(x + 9.5f * u, y + 7.5f * u, 4.8f * u, 17 * u), 2.2f * u)) g.FillPath(b, a);
                using (GraphicsPath a = Round(new RectangleF(x + 17.7f * u, y + 7.5f * u, 4.8f * u, 17 * u), 2.2f * u)) g.FillPath(b, a);
            }
        }

        // ---- icons

        // Near the clock: a plain white drawing (hand, eye or pause) with a small dot in the state's colour.
        public static Bitmap TrayBitmap(string state, int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float u = size / 32f;
                bool dim = state == "paused" || state == "starting";
                int v = LightTaskbar() ? 28 : 255;                      // dark drawing on a light taskbar, white on a dark one
                Color ink = Color.FromArgb(dim ? 150 : 255, v, v, v);
                if (state == "paused") PauseBars(g, 0, 0, size, ink);
                else if (state == "head" || state == "calibrating") Eye(g, -1.5f * u, -1.5f * u, size, ink);
                else Hand(g, -1.5f * u, -2.0f * u, size, ink);
                if (!dim)
                {
                    // the dot sits in a small clearing so it never touches the drawing
                    float r = 5.1f * u, cx = size - r - 0.8f * u, cy = size - r - 0.8f * u;
                    g.CompositingMode = CompositingMode.SourceCopy;
                    using (SolidBrush clear = new SolidBrush(Color.FromArgb(0, 0, 0, 0)))
                        g.FillEllipse(clear, cx - r - 2.2f * u, cy - r - 2.2f * u, 2 * (r + 2.2f * u), 2 * (r + 2.2f * u));
                    g.CompositingMode = CompositingMode.SourceOver;
                    using (SolidBrush dot = new SolidBrush(StateColor(state)))
                        g.FillEllipse(dot, cx - r, cy - r, 2 * r, 2 * r);
                }
            }
            return bmp;
        }

        static bool LightTaskbar()
        {
            try
            {
                object o = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "SystemUsesLightTheme", 0);
                return o is int && (int)o == 1;
            }
            catch { return false; }
        }

        // The window's own icon: the white hand on a dark rounded square.
        public static Bitmap AppBitmap(int size)
        {
            Bitmap bmp = new Bitmap(size, size, PixelFormat.Format32bppArgb);
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.SmoothingMode = SmoothingMode.AntiAlias;
                g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.Clear(Color.Transparent);
                float m = size / 32f;
                using (GraphicsPath p = Round(new RectangleF(m, m, size - 2 * m, size - 2 * m), size * 0.225f))
                using (LinearGradientBrush b = new LinearGradientBrush(new RectangleF(0, 0, size, size), Color.FromArgb(58, 58, 62), Color.FromArgb(22, 22, 24), 90f))
                    g.FillPath(b, p);
                float s = size * 0.72f;
                Hand(g, (size - s) / 2f - 0.2f * m, (size - s) / 2f - 0.4f * m, s, Color.White);
            }
            return bmp;
        }

        public static Icon ToIcon(Bitmap bmp)
        {
            IntPtr h = bmp.GetHicon();
            try { return (Icon)Icon.FromHandle(h).Clone(); }
            finally { Native.DestroyIcon(h); bmp.Dispose(); }
        }

        // The program's icon file (several sizes, each stored as a PNG), used when the program is built.
        public static void SaveIco(string path)
        {
            int[] sizes = { 16, 24, 32, 48, 64, 256 };
            byte[][] png = new byte[sizes.Length][];
            for (int i = 0; i < sizes.Length; i++)
                using (Bitmap b = AppBitmap(sizes[i]))
                using (System.IO.MemoryStream ms = new System.IO.MemoryStream()) { b.Save(ms, ImageFormat.Png); png[i] = ms.ToArray(); }
            using (System.IO.FileStream fs = new System.IO.FileStream(path, System.IO.FileMode.Create))
            using (System.IO.BinaryWriter w = new System.IO.BinaryWriter(fs))
            {
                w.Write((short)0); w.Write((short)1); w.Write((short)sizes.Length);
                int offset = 6 + 16 * sizes.Length;
                for (int i = 0; i < sizes.Length; i++)
                {
                    w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i])); w.Write((byte)(sizes[i] >= 256 ? 0 : sizes[i]));
                    w.Write((byte)0); w.Write((byte)0); w.Write((short)1); w.Write((short)32);
                    w.Write(png[i].Length); w.Write(offset);
                    offset += png[i].Length;
                }
                for (int i = 0; i < sizes.Length; i++) w.Write(png[i]);
            }
        }

        public static Icon TrayIcon(string state) { return ToIcon(TrayBitmap(state, 32)); }
        public static Icon AppIcon() { return ToIcon(AppBitmap(48)); }

        // ---- the status pill: a dot in the state's colour, a word, and an optional quieter second part.
        // Returns the picture with a soft shadow around it; `pad` is how far the pill sits inside it.
        public static Bitmap Pill(Color dot, string main, string extra, double scale, out int pad)
        {
            float s = (float)scale;
            pad = (int)Math.Ceiling(7 * s);
            using (Font fMain = new Font("Segoe UI Semibold", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (Font fExtra = new Font("Segoe UI", 12.5f * s, FontStyle.Regular, GraphicsUnit.Pixel))
            using (StringFormat sf = (StringFormat)StringFormat.GenericTypographic.Clone())
            {
                sf.FormatFlags |= StringFormatFlags.MeasureTrailingSpaces | StringFormatFlags.NoWrap;
                SizeF a, b;
                using (Bitmap probe = new Bitmap(1, 1))
                using (Graphics pg = Graphics.FromImage(probe))
                {
                    pg.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    a = pg.MeasureString(main, fMain, 4000, sf);
                    b = extra.Length > 0 ? pg.MeasureString(extra, fExtra, 4000, sf) : SizeF.Empty;
                }
                float h = (float)Math.Round(28 * s), padX = 11 * s, dotD = 8 * s, gap = 8 * s, gap2 = 9 * s;
                float w = padX + dotD + (main.Length > 0 ? gap + a.Width : 0) + (extra.Length > 0 ? gap2 + b.Width : 0) + padX + 1 * s;
                int bw = (int)Math.Ceiling(w) + 2 * pad, bh = (int)h + 2 * pad;
                Bitmap bmp = new Bitmap(bw, bh, PixelFormat.Format32bppPArgb);
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                    g.TextRenderingHint = TextRenderingHint.AntiAliasGridFit;
                    g.Clear(Color.Transparent);
                    RectangleF r = new RectangleF(pad, pad, (float)Math.Ceiling(w), h);
                    // a soft shadow, lower than it is wide
                    for (int i = 5; i >= 1; i--)
                    {
                        float e = i * 1.25f * s;
                        using (GraphicsPath sh = Round(new RectangleF(r.X - e, r.Y - e + 1.6f * s, r.Width + 2 * e, r.Height + 2 * e), h / 2f + e))
                        using (SolidBrush sb = new SolidBrush(Color.FromArgb(9, 0, 0, 0)))
                            g.FillPath(sb, sh);
                    }
                    using (GraphicsPath p = Round(r, h / 2f))
                    {
                        using (SolidBrush back = new SolidBrush(Color.FromArgb(232, Surface.R, Surface.G, Surface.B))) g.FillPath(back, p);
                        using (Pen edge = new Pen(Color.FromArgb(34, 255, 255, 255), Math.Max(1f, s * 0.8f))) g.DrawPath(edge, p);
                    }
                    float x = r.X + padX, cy = r.Y + h / 2f;
                    using (SolidBrush halo = new SolidBrush(Color.FromArgb(56, dot.R, dot.G, dot.B)))
                        g.FillEllipse(halo, x - 2.5f * s, cy - dotD / 2f - 2.5f * s, dotD + 5 * s, dotD + 5 * s);
                    using (SolidBrush db = new SolidBrush(dot)) g.FillEllipse(db, x, cy - dotD / 2f, dotD, dotD);
                    x += dotD + gap;
                    float ty = cy - fMain.GetHeight(g) / 2f - 0.5f * s;
                    if (main.Length > 0)
                    {
                        using (SolidBrush ink = new SolidBrush(Color.FromArgb(245, Ink.R, Ink.G, Ink.B))) g.DrawString(main, fMain, ink, x, ty, sf);
                        x += a.Width + gap2;
                    }
                    if (extra.Length > 0)
                        using (SolidBrush quiet = new SolidBrush(Color.FromArgb(150, 235, 235, 245))) g.DrawString(extra, fExtra, quiet, x, ty, sf);
                }
                return bmp;
            }
        }

        // Testing: every icon and a few pills in one picture file.
        public static void RenderSheet(string file)
        {
            string[] states = { "asleep", "awake", "head", "paused", "error" };
            using (Bitmap sheet = new Bitmap(980, 430, PixelFormat.Format32bppArgb))
            {
                using (Graphics g = Graphics.FromImage(sheet))
                {
                    g.Clear(Color.FromArgb(40, 44, 52));
                    using (SolidBrush light = new SolidBrush(Color.FromArgb(214, 220, 228))) g.FillRectangle(light, 490, 0, 490, 430);
                    for (int half = 0; half < 2; half++)
                    {
                        int ox = half * 490 + 20, y = 18;
                        foreach (int size in new int[] { 16, 24, 32, 64 })
                        {
                            int x = ox;
                            foreach (string st in states)
                            {
                                using (Bitmap b = TrayBitmap(st, size)) g.DrawImageUnscaled(b, x, y);
                                x += size + 18;
                            }
                            using (Bitmap b = AppBitmap(size)) g.DrawImageUnscaled(b, x, y);
                            y += size + 14;
                        }
                        string[][] pills = {
                            new string[] { "asleep", "Ready", "Show an open hand" },
                            new string[] { "awake", "Pointing", "" },
                            new string[] { "head", "Eye pointer", "Long blink clicks" },
                            new string[] { "paused", "Paused", "Ctrl+Alt+H turns it on" },
                            new string[] { "error", "Camera problem", "" } };
                        int py = y + 4;
                        foreach (string[] p in pills)
                        {
                            int pad;
                            using (Bitmap b = Pill(StateColor(p[0]), p[1], p[2], 1.0, out pad)) { g.DrawImageUnscaled(b, ox - pad, py - pad); py += 28 + 9; }
                        }
                        int pad2;
                        using (Bitmap b = Pill(Blue, "Eye pointer", "Long blink clicks", 2.0, out pad2)) g.DrawImageUnscaled(b, ox + 170 - pad2, y + 60 - pad2);
                    }
                }
                sheet.Save(file, ImageFormat.Png);
            }
        }
    }

    // The tray menu, dark and quiet, with the system blue for the row under the pointer.
    internal sealed class DarkMenuColors : ProfessionalColorTable
    {
        static readonly Color Back = Color.FromArgb(38, 38, 41);
        public override Color ToolStripDropDownBackground { get { return Back; } }
        public override Color ImageMarginGradientBegin { get { return Back; } }
        public override Color ImageMarginGradientMiddle { get { return Back; } }
        public override Color ImageMarginGradientEnd { get { return Back; } }
        public override Color MenuBorder { get { return Color.FromArgb(70, 70, 74); } }
        public override Color MenuItemBorder { get { return Look.Blue; } }
        public override Color MenuItemSelected { get { return Look.Blue; } }
        public override Color MenuItemSelectedGradientBegin { get { return Look.Blue; } }
        public override Color MenuItemSelectedGradientEnd { get { return Look.Blue; } }
        public override Color MenuItemPressedGradientBegin { get { return Look.Blue; } }
        public override Color MenuItemPressedGradientEnd { get { return Look.Blue; } }
        public override Color SeparatorDark { get { return Color.FromArgb(66, 66, 70); } }
        public override Color SeparatorLight { get { return Color.FromArgb(66, 66, 70); } }
        public override Color CheckBackground { get { return Color.Transparent; } }
        public override Color CheckSelectedBackground { get { return Color.Transparent; } }
        public override Color CheckPressedBackground { get { return Color.Transparent; } }
    }

    internal sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkMenuColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = e.Item.Enabled ? Look.Ink : Color.FromArgb(120, 120, 126);
            base.OnRenderItemText(e);
        }

        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        {
            e.ArrowColor = Look.Ink;
            base.OnRenderArrow(e);
        }

        protected override void OnRenderItemCheck(ToolStripItemImageRenderEventArgs e)
        {
            Graphics g = e.Graphics;
            SmoothingMode old = g.SmoothingMode;
            g.SmoothingMode = SmoothingMode.AntiAlias;
            Rectangle r = e.ImageRectangle;
            float u = Math.Min(r.Width, r.Height) / 16f, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using (Pen p = new Pen(e.Item.Enabled ? Look.Ink : Color.FromArgb(120, 120, 126), 1.9f * u))
            {
                p.StartCap = LineCap.Round; p.EndCap = LineCap.Round; p.LineJoin = LineJoin.Round;
                g.DrawLines(p, new PointF[] { new PointF(cx - 4.2f * u, cy + 0.3f * u), new PointF(cx - 1.3f * u, cy + 3.2f * u), new PointF(cx + 4.4f * u, cy - 3.4f * u) });
            }
            g.SmoothingMode = old;
        }

        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        {
            Rectangle r = new Rectangle(Point.Empty, e.Item.Size);
            using (Pen p = new Pen(Color.FromArgb(66, 66, 70)))
                e.Graphics.DrawLine(p, r.Left + 10, r.Height / 2, r.Right - 10, r.Height / 2);
        }
    }
}
