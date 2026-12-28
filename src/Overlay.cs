// Hand Control - the small marker in a corner of the screen that shows it is watching.
// Clicks pass straight through it and it never takes the keyboard.
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Drawing.Text;
using System.Windows.Forms;

namespace HandControl
{
    internal sealed class Marker : Form
    {
        string text = ""; Color dot = Color.Gray; bool shown;
        string corner = "topleft";

        public Marker(string corner)
        {
            this.corner = corner;
            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Hand Control marker";
        }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ExStyle |= Native.WS_EX_LAYERED | Native.WS_EX_TRANSPARENT | Native.WS_EX_TOOLWINDOW | Native.WS_EX_NOACTIVATE | Native.WS_EX_TOPMOST;
                return cp;
            }
        }

        public void Set(Color dotColor, string label)
        {
            if (IsDisposed) return;
            if (label == null) label = "";
            if (shown && label == text && dotColor == dot) return;
            text = label; dot = dotColor;
            if (!shown) { shown = true; Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_SHOWWINDOW); }
            Render();
        }

        public void HideMarker()
        {
            if (!shown) return;
            shown = false;
            Hide();
        }

        public void StayOnTop()
        {
            if (shown && !IsDisposed) Native.SetWindowPos(Handle, Native.HWND_TOPMOST, 0, 0, 0, 0, Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE);
        }

        void Render()
        {
            double scale = 1.0;
            try { scale = Native.GetDpiForSystem() / 96.0; } catch { }
            if (scale < 1) scale = 1;
            Rectangle scr = Screen.PrimaryScreen.Bounds;

            // "Main  quieter second part": two spaces split the label
            string main = text, extra = "";
            int cut = text.IndexOf("  ", StringComparison.Ordinal);
            if (cut > 0) { main = text.Substring(0, cut).Trim(); extra = text.Substring(cut).Trim(); }

            int pad;
            using (Bitmap bmp = Look.Pill(dot, main, extra, scale, out pad))
            {
                int m = (int)Math.Round(12 * scale);
                int w = bmp.Width - 2 * pad, h = bmp.Height - 2 * pad;
                int x = scr.Left + m, y = scr.Top + m;
                if (corner.Contains("right")) x = scr.Right - m - w;
                if (corner.Contains("bottom")) y = scr.Bottom - (int)Math.Round(BottomGap(scr) * scale) - h;
                Push(bmp, x - pad, y - pad);
            }
        }

        // How far above the bottom edge a bottom-corner marker sits. With the Windows taskbar on screen it
        // stays clear of it. With the taskbar away (Our Dock takes it off screen) it sits in the corner
        // itself, level with the dock.
        static double BottomGap(Rectangle scr)
        {
            try
            {
                IntPtr bar = Native.FindWindow("Shell_TrayWnd", null);
                Native.RECT r;
                if (bar != IntPtr.Zero && Native.IsWindowVisible(bar) && Native.GetWindowRect(bar, out r)
                    && r.Top < scr.Bottom - 4 && r.Top > scr.Top + scr.Height / 2) return 64;
            }
            catch { }
            return 25;      // puts the marker's middle on the middle of the dock's bar
        }

        void Push(Bitmap bmp, int x, int y)
        {
            IntPtr screenDc = Native.GetDC(IntPtr.Zero);
            IntPtr memDc = Native.CreateCompatibleDC(screenDc);
            IntPtr hBmp = IntPtr.Zero, old = IntPtr.Zero;
            try
            {
                hBmp = bmp.GetHbitmap(Color.FromArgb(0));
                old = Native.SelectObject(memDc, hBmp);
                Native.SIZE size; size.cx = bmp.Width; size.cy = bmp.Height;
                Native.POINT src; src.X = 0; src.Y = 0;
                Native.POINT dst; dst.X = x; dst.Y = y;
                Native.BLENDFUNCTION bf = new Native.BLENDFUNCTION();
                bf.BlendOp = 0; bf.BlendFlags = 0; bf.SourceConstantAlpha = 255; bf.AlphaFormat = 1;
                Native.UpdateLayeredWindow(Handle, screenDc, ref dst, ref size, memDc, ref src, 0, ref bf, 2);
            }
            finally
            {
                if (old != IntPtr.Zero) Native.SelectObject(memDc, old);
                if (hBmp != IntPtr.Zero) Native.DeleteObject(hBmp);
                Native.DeleteDC(memDc);
                Native.ReleaseDC(IntPtr.Zero, screenDc);
            }
        }
    }
}
