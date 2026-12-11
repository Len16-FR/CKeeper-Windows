// CKeeper - thème clair/sombre et dessin
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using Microsoft.Win32;

namespace CKeeper
{
    internal sealed class Theme
    {
        public bool Dark;
        public Color Back, Surface, Text, SubText, Selection, Accent, Border;

        public static Theme Get(string mode)
        {
            bool dark;
            string m = (mode ?? "").Trim().ToLowerInvariant();
            if (m == "dark" || m == "sombre") dark = true;
            else if (m == "light" || m == "clair") dark = false;
            else dark = !SystemUsesLightTheme();

            Theme t = new Theme();
            t.Dark = dark;
            if (dark)
            {
                t.Back = Color.FromArgb(32, 32, 32);
                t.Surface = Color.FromArgb(43, 43, 43);
                t.Text = Color.FromArgb(242, 242, 242);
                t.SubText = Color.FromArgb(160, 160, 160);
                t.Selection = Color.FromArgb(55, 55, 58);
                t.Accent = Color.FromArgb(96, 205, 255);
                t.Border = Color.FromArgb(64, 64, 64);
            }
            else
            {
                t.Back = Color.FromArgb(249, 249, 249);
                t.Surface = Color.FromArgb(255, 255, 255);
                t.Text = Color.FromArgb(26, 26, 26);
                t.SubText = Color.FromArgb(105, 105, 105);
                t.Selection = Color.FromArgb(224, 238, 250);
                t.Accent = Color.FromArgb(0, 103, 192);
                t.Border = Color.FromArgb(214, 214, 214);
            }
            return t;
        }

        private static bool SystemUsesLightTheme()
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(
                    @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    if (v is int) return (int)v != 0;
                }
            }
            catch { }
            return true;
        }
    }

    internal static class Gfx
    {
        public static GraphicsPath Round(RectangleF r, float radius)
        {
            GraphicsPath p = new GraphicsPath();
            float d = Math.Min(radius * 2, Math.Min(r.Width, r.Height));
            if (d <= 0.5f) { p.AddRectangle(r); return p; }
            p.AddArc(r.X, r.Y, d, d, 180, 90);
            p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure();
            return p;
        }

        /// <summary>Icône « presse-papiers » dessinée à la volée (pas de ressource externe).</summary>
        public static Icon MakeIcon(Color board)
        {
            using (Bitmap bmp = new Bitmap(32, 32))
            {
                using (Graphics g = Graphics.FromImage(bmp))
                {
                    g.SmoothingMode = SmoothingMode.AntiAlias;
                    g.Clear(Color.Transparent);
                    using (GraphicsPath p = Round(new RectangleF(4.5f, 4.5f, 23f, 26f), 4.5f))
                    using (SolidBrush b = new SolidBrush(board))
                        g.FillPath(b, p);
                    using (GraphicsPath p = Round(new RectangleF(10.5f, 1.5f, 11f, 7f), 2.5f))
                    using (SolidBrush b = new SolidBrush(Color.FromArgb(45, 45, 48)))
                        g.FillPath(b, p);
                    using (Pen pen = new Pen(Color.White, 2.4f))
                    {
                        pen.StartCap = LineCap.Round;
                        pen.EndCap = LineCap.Round;
                        g.DrawLine(pen, 10f, 14f, 22f, 14f);
                        g.DrawLine(pen, 10f, 19.5f, 22f, 19.5f);
                        g.DrawLine(pen, 10f, 25f, 17f, 25f);
                    }
                }
                IntPtr h = bmp.GetHicon();
                try
                {
                    using (Icon tmp = Icon.FromHandle(h))
                    {
                        return (Icon)tmp.Clone();
                    }
                }
                finally
                {
                    Native.DestroyIcon(h);
                }
            }
        }
    }
}
