// CKeeper - dessin d'une ligne d'historique (partagé par la fenêtre de recherche et la liste molette)
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.Windows.Forms;

namespace CKeeper
{
    internal sealed class ItemRenderer : IDisposable
    {
        private const string GlyphText = "\uE8A5", GlyphLink = "\uE71B", GlyphFolder = "\uE8B7", GlyphPin = "\uE840";
        private readonly float scale;
        private readonly Font fontTitle, fontSub, fontBadge, fontGlyph;

        public ItemRenderer(float scale)
        {
            this.scale = scale;
            fontTitle = new Font("Segoe UI", 10f);
            fontSub = new Font("Segoe UI", 8f);
            fontBadge = new Font("Segoe UI", 8f, FontStyle.Bold);
            string glyphFamily = PickGlyphFamily();
            fontGlyph = glyphFamily != null ? new Font(glyphFamily, 12f) : null;
        }

        private int S(int px) { return (int)Math.Round(px * scale); }

        /// <summary>Hauteur d'une ligne selon l'affichage ou non des détails.</summary>
        public int RowHeight(bool details, bool compact)
        {
            if (details) return S(compact ? 44 : 52);
            return S(compact ? 32 : 36);
        }

        /// <param name="index">rang de récence (0 = le plus récent) ; un badge 1-9 est dessiné si index &lt; 9 (-1 = aucun)</param>
        /// <param name="details">affiche la 2e ligne (type, taille, application, date)</param>
        public void DrawRow(Graphics g, ClipItem it, Rectangle r, bool sel, int index, Theme theme, bool details)
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.InterpolationMode = InterpolationMode.HighQualityBicubic;
            using (SolidBrush b = new SolidBrush(theme.Back)) g.FillRectangle(b, r);

            Rectangle card = new Rectangle(r.X + S(2), r.Y + S(2), r.Width - S(4), r.Height - S(4));
            if (sel)
            {
                using (GraphicsPath p = Gfx.Round(card, S(6)))
                using (SolidBrush b = new SolidBrush(theme.Selection))
                    g.FillPath(b, p);
                using (GraphicsPath p = Gfx.Round(new RectangleF(card.X, card.Y + card.Height / 4f, S(3), card.Height / 2f), S(2)))
                using (SolidBrush b = new SolidBrush(theme.Accent))
                    g.FillPath(b, p);
            }

            int icoSize = Math.Min(details ? S(34) : S(22), card.Height - S(6));
            Rectangle ico = new Rectangle(card.X + S(10), card.Y + (card.Height - icoSize) / 2, icoSize, icoSize);
            DrawKindIcon(g, it, ico, sel, theme);

            int textX = ico.Right + S(12);
            int right = card.Right - S(30);
            int blockH = details ? S(20) + S(17) : S(20);
            int top = card.Y + (card.Height - blockH) / 2;
            Rectangle line1 = new Rectangle(textX, top, Math.Max(0, right - textX), S(20));
            TextFormatFlags tf = TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine |
                                 TextFormatFlags.NoPrefix | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            TextRenderer.DrawText(g, it.Title, fontTitle, line1, theme.Text, tf);
            if (details)
            {
                Rectangle line2 = new Rectangle(textX, line1.Bottom, Math.Max(0, right - textX), S(17));
                TextRenderer.DrawText(g, it.Subtitle, fontSub, line2, theme.SubText, tf);
            }

            Rectangle badge = new Rectangle(card.Right - S(30), card.Y, S(24), card.Height);
            TextFormatFlags cf = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            if (it.Pinned)
            {
                if (fontGlyph != null) TextRenderer.DrawText(g, GlyphPin, fontGlyph, badge, theme.Accent, cf);
                else TextRenderer.DrawText(g, "\u2605", fontBadge, badge, theme.Accent, cf);
            }
            else if (index >= 0 && index < 9)
            {
                TextRenderer.DrawText(g, (index + 1).ToString(), fontBadge, badge, theme.SubText, cf);
            }
        }

        private void DrawKindIcon(Graphics g, ClipItem it, Rectangle r, bool sel, Theme theme)
        {
            using (GraphicsPath p = Gfx.Round(r, S(6)))
            {
                if (it.Kind == ClipKind.Image)
                {
                    Bitmap th = it.GetThumb(r.Width);
                    if (th != null)
                    {
                        Region old = g.Clip;
                        g.SetClip(p, CombineMode.Intersect);
                        g.DrawImage(th, r);
                        g.Clip = old;
                        old.Dispose();
                        using (Pen pen = new Pen(theme.Border)) g.DrawPath(pen, p);
                        return;
                    }
                }
                if (it.Kind == ClipKind.Color)
                {
                    using (SolidBrush b = new SolidBrush(it.ColorValue)) g.FillPath(b, p);
                    using (Pen pen = new Pen(theme.Border)) g.DrawPath(pen, p);
                    return;
                }
                using (SolidBrush b = new SolidBrush(sel ? theme.Back : theme.Surface)) g.FillPath(b, p);
            }

            string glyph, fallback;
            Color col = theme.SubText;
            switch (it.Kind)
            {
                case ClipKind.Url: glyph = GlyphLink; fallback = "@"; col = theme.Accent; break;
                case ClipKind.Files: glyph = GlyphFolder; fallback = "F"; break;
                case ClipKind.Image: glyph = GlyphText; fallback = "IMG"; break;
                default: glyph = GlyphText; fallback = "T"; break;
            }
            TextFormatFlags cf = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding;
            if (fontGlyph != null) TextRenderer.DrawText(g, glyph, fontGlyph, r, col, cf);
            else TextRenderer.DrawText(g, fallback, fontBadge, r, col, cf);
        }

        private static string PickGlyphFamily()
        {
            using (InstalledFontCollection fonts = new InstalledFontCollection())
            {
                string mdl2 = null;
                foreach (FontFamily f in fonts.Families)
                {
                    if (f.Name == "Segoe Fluent Icons") return f.Name;
                    if (f.Name == "Segoe MDL2 Assets") mdl2 = f.Name;
                }
                return mdl2;
            }
        }

        public void Dispose()
        {
            fontTitle.Dispose();
            fontSub.Dispose();
            fontBadge.Dispose();
            if (fontGlyph != null) fontGlyph.Dispose();
        }
    }
}
