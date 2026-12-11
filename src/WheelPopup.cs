// CKeeper - liste « molette » : suit la souris, ne prend jamais le focus
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;

namespace CKeeper
{
    internal sealed class WheelPopup : Form
    {
        private readonly TrayApp app;
        private readonly float scale;
        private readonly ItemRenderer renderer;
        private readonly Font fontHeader, fontHint, fontPreview;
        private readonly Timer follow;
        private Theme theme;
        private int selected, topRow;
        private bool preview;
        private int previewScroll, previewTextHeight;
        private Bitmap previewBitmap;
        private ClipItem previewFor;
        private Point lastCursor = new Point(int.MinValue, int.MinValue);
        private List<ClipItem> view = new List<ClipItem>(); // ordre d'affichage (selon OldestFirst)
        private int hintH;

        private const string HintText =
            "Molette : choisir  ·  Ctrl+V : coller  ·  Clic molette : fermer\n" +
            "Maj+clic molette : épingler  ·  Ctrl+clic molette : supprimer";
        private const TextFormatFlags HintFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter |
            TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix;

        public WheelPopup(TrayApp app)
        {
            this.app = app;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            renderer = new ItemRenderer(scale);
            fontHeader = new Font("Segoe UI", 9f, FontStyle.Bold);
            fontHint = new Font("Segoe UI", 8f);
            fontPreview = new Font("Consolas", 9.5f);
            theme = Theme.Get(app.Settings.Theme);
            preview = app.Settings.WheelPreview;

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            Text = Settings.AppName;
            SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.AllPaintingInWmPaint |
                     ControlStyles.UserPaint | ControlStyles.ResizeRedraw, true);

            follow = new Timer();
            follow.Interval = 15;
            follow.Tick += delegate { FollowCursor(false); };
        }

        private int S(int px) { return (int)Math.Round(px * scale); }

        protected override bool ShowWithoutActivation { get { return true; } }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000;  // CS_DROPSHADOW
                cp.ExStyle |= 0x08000000      // WS_EX_NOACTIVATE : la fenêtre active reste celle de l'utilisateur
                            | 0x00000080      // WS_EX_TOOLWINDOW
                            | 0x00000008;     // WS_EX_TOPMOST
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.TryRoundCorners(Handle);
        }

        // ------------------------------------------------------------------ API utilisée par TrayApp

        public ClipItem Selected
        {
            get { return selected >= 0 && selected < view.Count ? view[selected] : null; }
        }

        private bool OldestFirst { get { return app.Settings.OldestFirst; } }

        private void RebuildView()
        {
            view = new List<ClipItem>(app.Items);   // app.Items : du plus récent au plus ancien
            if (OldestFirst) view.Reverse();
        }

        private int NewestIndex { get { return view.Count == 0 ? -1 : (OldestFirst ? view.Count - 1 : 0); } }

        /// <summary>Rang de récence (0 = plus récent) d'une position affichée.</summary>
        private int RankOf(int displayIndex) { return OldestFirst ? view.Count - 1 - displayIndex : displayIndex; }

        public bool PreviewVisible { get { return preview; } }

        public void Open()
        {
            theme = Theme.Get(app.Settings.Theme);
            RebuildView();
            selected = NewestIndex;
            topRow = 0;
            EnsureVisible();
            ResetPreview();
            Relayout();
            FollowCursor(true);
            Show();
            follow.Start();
        }

        public void CloseList()
        {
            follow.Stop();
            Hide();
            ResetPreview();
        }

        /// <summary>À appeler quand l'historique change : conserve l'élément sélectionné si possible.</summary>
        public void ItemsChanged(ClipItem keep)
        {
            RebuildView();
            int idx = keep != null ? view.IndexOf(keep) : -1;
            if (idx >= 0) selected = idx;
            else selected = Math.Min(Math.Max(selected, 0), view.Count - 1);
            if (view.Count == 0) selected = -1;
            EnsureVisible();
            ResetPreview();
            Relayout();
            FollowCursor(true);
            Invalidate();
        }

        public void MoveBy(int delta)
        {
            int n = view.Count;
            if (n == 0) return;
            int i = selected + delta;
            i = ((i % n) + n) % n; // boucle haut <-> bas
            if (i == selected) return;
            selected = i;
            EnsureVisible();
            ResetPreview();
            Invalidate();
        }

        public void SetPreview(bool on)
        {
            if (preview == on) return;
            preview = on;
            ResetPreview();
            Relayout();
            FollowCursor(true);
            Invalidate();
        }

        public void ScrollPreview(int wheelDelta)
        {
            int step = S(18) * 3;
            previewScroll -= Math.Sign(wheelDelta) * step;
            int max = Math.Max(0, previewTextHeight - PreviewRect.Height + S(16));
            previewScroll = Math.Max(0, Math.Min(previewScroll, max));
            Invalidate(PreviewRect);
        }

        // ------------------------------------------------------------------ géométrie

        private int RowH { get { return renderer.RowHeight(app.Settings.ShowDetails, true); } }
        private int HeaderH { get { return S(30); } }
        private int HintH { get { return hintH > 0 ? hintH : S(40); } }
        private int ListW { get { return S(340); } }
        private int PreviewW { get { return S(330); } }
        private int VisibleRows { get { return Math.Max(1, Math.Min(view.Count, app.Settings.WheelRows)); } }

        private Rectangle ListRect { get { return new Rectangle(0, HeaderH, ListW, VisibleRows * RowH); } }

        private Rectangle PreviewRect
        {
            get { return new Rectangle(ListW, HeaderH, PreviewW, ClientSize.Height - HeaderH - HintH); }
        }

        private void Relayout()
        {
            int listH = VisibleRows * RowH;
            if (preview) listH = Math.Max(listH, S(220));
            int w = ListW + (preview ? PreviewW : 0);
            // Hauteur de l'aide mesurée sur le texte réel : rien n'est tronqué, quelle que soit la police ou la mise à l'échelle.
            Size hs = TextRenderer.MeasureText(HintText, fontHint, new Size(w - S(16), int.MaxValue), HintFlags);
            hintH = hs.Height + S(10);
            ClientSize = new Size(w, HeaderH + listH + hintH);
        }

        private void EnsureVisible()
        {
            int rows = VisibleRows;
            if (selected < topRow) topRow = selected;
            if (selected >= topRow + rows) topRow = selected - rows + 1;
            topRow = Math.Max(0, Math.Min(topRow, Math.Max(0, view.Count - rows)));
        }

        private void FollowCursor(bool force)
        {
            Point c = Cursor.Position;
            if (!force && c == lastCursor) return;
            lastCursor = c;
            Rectangle wa = Screen.FromPoint(c).WorkingArea;
            int off = S(20);
            int x = c.X + off;
            int y = c.Y + off;
            if (x + Width > wa.Right) x = c.X - off - Width;   // bascule à gauche du curseur
            if (y + Height > wa.Bottom) y = wa.Bottom - Height;
            x = Math.Max(wa.Left, x);
            y = Math.Max(wa.Top, y);
            if (Left != x || Top != y) Location = new Point(x, y);
        }

        // ------------------------------------------------------------------ souris sur la fenêtre elle-même

        protected override void OnMouseDown(MouseEventArgs e)
        {
            base.OnMouseDown(e);
            Rectangle lr = ListRect;
            if (e.Button != MouseButtons.Left || !lr.Contains(e.Location)) return;
            int row = topRow + (e.Y - lr.Top) / RowH;
            if (row >= 0 && row < view.Count && row != selected)
            {
                MoveBy(row - selected);
                app.WheelSelectionChanged();
            }
        }

        // ------------------------------------------------------------------ dessin

        protected override void OnPaint(PaintEventArgs e)
        {
            Graphics g = e.Graphics;
            List<ClipItem> items = view;
            using (SolidBrush b = new SolidBrush(theme.Back)) g.FillRectangle(b, ClientRectangle);

            // en-tête
            Rectangle head = new Rectangle(S(14), 0, ListW - S(28), HeaderH);
            string title = Settings.AppName;
            string count = items.Count == 0 ? "vide" : (RankOf(selected) + 1) + " / " + items.Count;
            TextFormatFlags l = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            TextFormatFlags r = TextFormatFlags.Right | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPrefix;
            TextRenderer.DrawText(g, title, fontHeader, head, theme.Text, l);
            TextRenderer.DrawText(g, count, fontHint, head, theme.SubText, r);

            // lignes
            Rectangle lr = ListRect;
            if (items.Count == 0)
            {
                TextRenderer.DrawText(g, "Rien de copié pour l'instant", fontHint, lr, theme.SubText,
                    TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            }
            else
            {
                int rows = VisibleRows;
                for (int i = 0; i < rows && topRow + i < items.Count; i++)
                {
                    int idx = topRow + i;
                    Rectangle row = new Rectangle(lr.X + S(4), lr.Y + i * RowH, lr.Width - S(8), RowH);
                    if (!row.IntersectsWith(e.ClipRectangle)) continue;
                    renderer.DrawRow(g, items[idx], row, idx == selected, RankOf(idx), theme, app.Settings.ShowDetails);
                }
                // indicateur de défilement
                if (items.Count > rows)
                {
                    float h = lr.Height * (float)rows / items.Count;
                    float y = lr.Y + lr.Height * (float)topRow / items.Count;
                    using (GraphicsPath p = Gfx.Round(new RectangleF(lr.Right - S(4), y, S(3), Math.Max(h, S(12))), S(1)))
                    using (SolidBrush b = new SolidBrush(theme.Border))
                        g.FillPath(b, p);
                }
            }

            if (preview) PaintPreview(g);

            // aide
            Rectangle hint = new Rectangle(0, ClientSize.Height - HintH, ClientSize.Width, HintH);
            using (SolidBrush b = new SolidBrush(theme.Surface)) g.FillRectangle(b, hint);
            using (Pen p = new Pen(theme.Border))
            {
                g.DrawLine(p, 0, hint.Top, ClientSize.Width, hint.Top);
                g.DrawRectangle(p, 0, 0, ClientSize.Width - 1, ClientSize.Height - 1);
            }
            TextRenderer.DrawText(g, HintText, fontHint, Rectangle.Inflate(hint, -S(8), 0), theme.SubText, HintFlags);
        }

        private void PaintPreview(Graphics g)
        {
            Rectangle pr = PreviewRect;
            using (SolidBrush b = new SolidBrush(theme.Surface)) g.FillRectangle(b, pr);
            using (Pen p = new Pen(theme.Border)) g.DrawLine(p, pr.Left, pr.Top, pr.Left, pr.Bottom);
            ClipItem it = Selected;
            if (it == null) return;
            Rectangle inner = Rectangle.Inflate(pr, -S(10), -S(8));

            if (it.Kind == ClipKind.Image)
            {
                if (previewFor != it)
                {
                    ResetPreview();
                    previewBitmap = it.DecodeImage();
                    previewFor = it;
                }
                if (previewBitmap == null) return;
                float sc = Math.Min(1f, Math.Min((float)inner.Width / previewBitmap.Width, (float)inner.Height / previewBitmap.Height));
                int w = (int)(previewBitmap.Width * sc), h = (int)(previewBitmap.Height * sc);
                g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                g.DrawImage(previewBitmap, inner.X + (inner.Width - w) / 2, inner.Y + (inner.Height - h) / 2, w, h);
                return;
            }

            Color fore = theme.Text;
            if (it.Kind == ClipKind.Color)
            {
                Color c = it.ColorValue;
                using (SolidBrush b = new SolidBrush(c)) g.FillRectangle(b, Rectangle.Inflate(pr, -1, -1));
                fore = (c.R * 299 + c.G * 587 + c.B * 114) / 1000 > 150 ? Color.Black : Color.White;
            }
            string text = it.Text.Length > 20000 ? it.Text.Substring(0, 20000) + "\n[…]" : it.Text;
            text = text.Replace("\t", "    ");
            TextFormatFlags f = TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix | TextFormatFlags.TextBoxControl |
                                TextFormatFlags.ExpandTabs;
            if (previewFor != it)
            {
                previewFor = it;
                previewScroll = 0;
                previewTextHeight = TextRenderer.MeasureText(g, text, fontPreview, new Size(inner.Width, int.MaxValue), f).Height;
            }
            Region old = g.Clip;
            g.SetClip(inner, CombineMode.Intersect);
            Rectangle tr = new Rectangle(inner.X, inner.Y - previewScroll, inner.Width, previewTextHeight + S(4));
            TextRenderer.DrawText(g, text, fontPreview, tr, fore, f);
            g.Clip = old;
            old.Dispose();
        }

        private void ResetPreview()
        {
            if (previewBitmap != null) { previewBitmap.Dispose(); previewBitmap = null; }
            previewFor = null;
            previewScroll = 0;
            previewTextHeight = 0;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                follow.Dispose();
                ResetPreview();
                renderer.Dispose();
                fontHeader.Dispose();
                fontHint.Dispose();
                fontPreview.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
