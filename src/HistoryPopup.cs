// CKeeper - fenêtre d'historique (recherche, liste, aperçu)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Text;
using System.IO;
using System.Media;
using System.Windows.Forms;

namespace CKeeper
{
    internal sealed class HistoryPopup : Form
    {
        private readonly TrayApp app;
        private readonly float scale;
        private readonly Panel searchPanel;
        private readonly TextBox search;
        private readonly Panel listHost;
        private readonly ListBox list;
        private readonly Label emptyLabel;
        private readonly Panel previewPanel;
        private readonly TextBox previewText;
        private readonly PictureBox previewImage;
        private readonly Label hint;
        private readonly ContextMenuStrip menu;
        private readonly ToolStripMenuItem miPaste, miCopy, miType, miPin, miOpen, miSaveImage, miDelete;
        private readonly ItemRenderer renderer;
        private Theme theme;
        private bool previewVisible = true;
        private int suppressHide;
        public int LastAutoHide = Environment.TickCount - 100000;

        public HistoryPopup(TrayApp app)
        {
            this.app = app;
            using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
            theme = Theme.Get(app.Settings.Theme);

            FormBorderStyle = FormBorderStyle.None;
            ShowInTaskbar = false;
            TopMost = true;
            StartPosition = FormStartPosition.Manual;
            KeyPreview = true;
            Text = Settings.AppName;
            Font = new Font("Segoe UI", 9f);
            ClientSize = new Size(S(480), S(580));
            Padding = new Padding(1);

            renderer = new ItemRenderer(scale);

            // --- recherche
            search = new TextBox();
            search.BorderStyle = BorderStyle.None;
            search.Font = new Font("Segoe UI", 11f);
            search.Dock = DockStyle.Fill;
            search.TextChanged += delegate { RefreshList(); };
            search.HandleCreated += delegate
            {
                Native.SendMessage(search.Handle, Native.EM_SETCUEBANNER, (IntPtr)1, "Rechercher dans l'historique…");
            };
            searchPanel = new Panel();
            searchPanel.Dock = DockStyle.Top;
            searchPanel.Height = S(46);
            searchPanel.Padding = new Padding(S(16), S(13), S(16), S(6));
            searchPanel.Controls.Add(search);

            // --- liste
            list = new ListBox();
            list.BorderStyle = BorderStyle.None;
            list.DrawMode = DrawMode.OwnerDrawFixed;
            list.ItemHeight = Math.Min(255, renderer.RowHeight(app.Settings.ShowDetails, false));
            list.IntegralHeight = false;
            list.Dock = DockStyle.Fill;
            list.DrawItem += List_DrawItem;
            list.SelectedIndexChanged += delegate { UpdatePreview(); };
            list.DoubleClick += delegate { UseSelected(true); };
            list.MouseDown += List_MouseDown;
            list.MouseUp += delegate(object s, MouseEventArgs e) { if (e.Button == MouseButtons.Left) search.Focus(); };
            list.Resize += delegate { list.Invalidate(); };
            list.HandleCreated += delegate { Native.TrySetScrollTheme(list.Handle, theme.Dark); };

            emptyLabel = new Label();
            emptyLabel.Dock = DockStyle.Fill;
            emptyLabel.TextAlign = ContentAlignment.MiddleCenter;
            emptyLabel.Visible = false;

            listHost = new Panel();
            listHost.Dock = DockStyle.Fill;
            listHost.Padding = new Padding(S(6), 0, S(6), S(4));
            listHost.Controls.Add(list);
            listHost.Controls.Add(emptyLabel);

            // --- aperçu
            previewText = new TextBox();
            previewText.Multiline = true;
            previewText.ReadOnly = true;
            previewText.BorderStyle = BorderStyle.None;
            previewText.ScrollBars = ScrollBars.Vertical;
            previewText.WordWrap = true;
            previewText.Dock = DockStyle.Fill;
            previewText.Font = new Font("Consolas", 9.5f);
            previewText.TabStop = false;
            previewText.HandleCreated += delegate { Native.TrySetScrollTheme(previewText.Handle, theme.Dark); };

            previewImage = new PictureBox();
            previewImage.Dock = DockStyle.Fill;
            previewImage.SizeMode = PictureBoxSizeMode.Zoom;
            previewImage.Visible = false;

            previewPanel = new Panel();
            previewPanel.Dock = DockStyle.Bottom;
            previewPanel.Height = S(170);
            previewPanel.Padding = new Padding(S(14), S(10), S(14), S(6));
            previewPanel.Controls.Add(previewText);
            previewPanel.Controls.Add(previewImage);
            previewPanel.Paint += delegate(object s, PaintEventArgs e)
            {
                using (Pen p = new Pen(theme.Border)) e.Graphics.DrawLine(p, 0, 0, previewPanel.Width, 0);
            };

            hint = new Label();
            hint.Dock = DockStyle.Bottom;
            hint.TextAlign = ContentAlignment.MiddleCenter;
            hint.Font = new Font("Segoe UI", 8f);
            hint.Text = "Entrée : coller  ·  Maj+Entrée : copier  ·  Ctrl+Entrée : saisie automatique\n" +
                        "Ctrl+P : épingler  ·  Ctrl+Suppr : supprimer  ·  Tab : aperçu";
            hint.Padding = new Padding(S(6), S(4), S(6), S(4));
            FitHint();
            hint.SizeChanged += delegate { FitHint(); };

            // --- menu contextuel
            menu = new ContextMenuStrip();
            miPaste = new ToolStripMenuItem("Coller", null, delegate { UseSelected(true); });
            miPaste.ShortcutKeyDisplayString = "Entrée";
            miCopy = new ToolStripMenuItem("Copier seulement", null, delegate { UseSelected(false); });
            miCopy.ShortcutKeyDisplayString = "Maj+Entrée";
            miPin = new ToolStripMenuItem("Épingler", null, delegate { TogglePinSelected(); });
            miPin.ShortcutKeyDisplayString = "Ctrl+P";
            miOpen = new ToolStripMenuItem("Ouvrir le lien", null, delegate { OpenLink(); });
            miSaveImage = new ToolStripMenuItem("Enregistrer l'image sous…", null, delegate { SaveImage(); });
            miType = new ToolStripMenuItem("Saisie automatique", null, delegate { TypeSelected(); });
            miType.ShortcutKeyDisplayString = "Ctrl+Entrée";
            miDelete = new ToolStripMenuItem("Supprimer", null, delegate { DeleteSelected(); });
            miDelete.ShortcutKeyDisplayString = "Ctrl+Suppr";
            menu.Items.AddRange(new ToolStripItem[] { miPaste, miCopy, miType, new ToolStripSeparator(), miPin, miOpen, miSaveImage, new ToolStripSeparator(), miDelete });
            menu.Opening += Menu_Opening;
            menu.Closed += delegate { suppressHide = Math.Max(0, suppressHide - 1); };
            list.ContextMenuStrip = menu;

            // Ordre d'ancrage : le contrôle « Fill » d'abord, puis haut/bas.
            Controls.Add(listHost);
            Controls.Add(searchPanel);
            Controls.Add(previewPanel);
            Controls.Add(hint);

            ApplyTheme();
        }

        private int S(int px) { return (int)Math.Round(px * scale); }

        /// <summary>Ajuste la hauteur de l'aide au texte réellement affiché (retour à la ligne si la fenêtre est étroite).</summary>
        private void FitHint()
        {
            int w = Math.Max(S(100), (hint.Width > 0 ? hint.Width : ClientSize.Width) - hint.Padding.Horizontal);
            Size sz = TextRenderer.MeasureText(hint.Text, hint.Font, new Size(w, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix);
            int h = sz.Height + hint.Padding.Vertical + S(2);
            if (hint.Height != h) hint.Height = h;
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                cp.ClassStyle |= 0x00020000; // CS_DROPSHADOW
                cp.ExStyle |= 0x00000080;    // WS_EX_TOOLWINDOW (absent d'Alt+Tab)
                return cp;
            }
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            Native.TryRoundCorners(Handle);
        }

        protected override void OnDeactivate(EventArgs e)
        {
            base.OnDeactivate(e);
            if (suppressHide == 0 && !menu.Visible)
            {
                LastAutoHide = Environment.TickCount;
                Hide();
            }
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            base.OnVisibleChanged(e);
            if (!Visible)
            {
                // Ne garde pas de contenu affiché en mémoire graphique quand la fenêtre est masquée.
                Image old = previewImage.Image;
                previewImage.Image = null;
                if (old != null) old.Dispose();
                previewText.Text = "";
            }
        }

        public void ShowNear(Point pt)
        {
            ApplyTheme();
            list.ClearSelected();
            if (search.Text.Length > 0) search.Text = ""; else RefreshList();
            if (list.Items.Count > 0) list.SelectedIndex = NewestIndex;
            SetPreviewVisible(previewVisible);

            Rectangle wa = Screen.FromPoint(pt).WorkingArea;
            int x = pt.X - Width / 2;
            int y = pt.Y - S(24);
            x = Math.Max(wa.Left + S(8), Math.Min(x, wa.Right - Width - S(8)));
            y = Math.Max(wa.Top + S(8), Math.Min(y, wa.Bottom - Height - S(8)));
            Location = new Point(x, y);

            Show();
            Activate();
            Native.SetForegroundWindow(Handle);
            search.Focus();
            UpdatePreview();
        }

        public void RefreshList()
        {
            ClipItem prev = list.SelectedItem as ClipItem;
            string q = search.Text.Trim();
            list.BeginUpdate();
            list.Items.Clear();
            List<ClipItem> found = new List<ClipItem>();
            foreach (ClipItem it in app.Items)   // app.Items : du plus récent au plus ancien
            {
                if (q.Length == 0 || it.Matches(q)) found.Add(it);
            }
            if (app.Settings.OldestFirst) found.Reverse();
            list.Items.AddRange(found.ToArray());
            list.EndUpdate();
            if (list.Items.Count > 0)
            {
                int idx = prev != null ? list.Items.IndexOf(prev) : -1;
                list.SelectedIndex = idx >= 0 ? idx : NewestIndex;
            }
            bool empty = list.Items.Count == 0;
            list.Visible = !empty;
            emptyLabel.Visible = empty;
            emptyLabel.Text = app.Items.Count == 0
                ? "L'historique est vide.\r\nCopiez du texte, une image ou des fichiers."
                : "Aucun résultat pour « " + q + " »";
            UpdatePreview();
        }

        private void ApplyTheme()
        {
            theme = Theme.Get(app.Settings.Theme);
            int rowH = Math.Min(255, renderer.RowHeight(app.Settings.ShowDetails, false));
            if (list.ItemHeight != rowH) list.ItemHeight = rowH;
            BackColor = theme.Border; // liseré de 1 px (Padding)
            searchPanel.BackColor = theme.Back;
            search.BackColor = theme.Back;
            search.ForeColor = theme.Text;
            listHost.BackColor = theme.Back;
            list.BackColor = theme.Back;
            list.ForeColor = theme.Text;
            emptyLabel.BackColor = theme.Back;
            emptyLabel.ForeColor = theme.SubText;
            previewPanel.BackColor = theme.Surface;
            previewText.BackColor = theme.Surface;
            previewText.ForeColor = theme.Text;
            previewImage.BackColor = theme.Surface;
            hint.BackColor = theme.Surface;
            hint.ForeColor = theme.SubText;
            if (list.IsHandleCreated) Native.TrySetScrollTheme(list.Handle, theme.Dark);
            if (previewText.IsHandleCreated) Native.TrySetScrollTheme(previewText.Handle, theme.Dark);
            list.Invalidate();
            previewPanel.Invalidate();
        }

        private void SetPreviewVisible(bool v)
        {
            previewVisible = v;
            previewPanel.Visible = v;
        }

        // ------------------------------------------------------------------ clavier

        protected override bool ProcessCmdKey(ref Message msg, Keys keyData)
        {
            switch (keyData)
            {
                case Keys.Escape: Hide(); return true;
                case Keys.Down: MoveSelection(1, true); return true;
                case Keys.Up: MoveSelection(-1, true); return true;
                case Keys.PageDown: MoveSelection(5, false); return true;
                case Keys.PageUp: MoveSelection(-5, false); return true;
                case Keys.Enter: UseSelected(true); return true;
                case Keys.Shift | Keys.Enter: UseSelected(false); return true;
                case Keys.Control | Keys.Enter: TypeSelected(); return true;
                case Keys.Control | Keys.P: TogglePinSelected(); return true;
                case Keys.Control | Keys.Delete: DeleteSelected(); return true;
                case Keys.Control | Keys.Shift | Keys.Delete: ClearUnpinned(); return true;
                case Keys.Tab: SetPreviewVisible(!previewVisible); return true;
                case Keys.Control | Keys.Right: SetPreviewVisible(true); return true;
                case Keys.Control | Keys.Left: SetPreviewVisible(false); return true;
            }
            if ((keyData & Keys.Modifiers) == Keys.Control)
            {
                Keys k = keyData & Keys.KeyCode;
                if (k >= Keys.D1 && k <= Keys.D9)
                {
                    int i = DisplayIndexOfRank(k - Keys.D1);
                    if (i >= 0 && i < list.Items.Count)
                    {
                        list.SelectedIndex = i;
                        UseSelected(true);
                    }
                    return true;
                }
            }
            return base.ProcessCmdKey(ref msg, keyData);
        }

        private void MoveSelection(int delta, bool wrap)
        {
            int n = list.Items.Count;
            if (n == 0) return;
            int i = list.SelectedIndex + delta;
            if (wrap) i = ((i % n) + n) % n;
            else i = Math.Max(0, Math.Min(n - 1, i));
            list.SelectedIndex = i;
        }

        // ------------------------------------------------------------------ actions

        private ClipItem Selected { get { return list.SelectedItem as ClipItem; } }

        private void UseSelected(bool paste)
        {
            ClipItem it = Selected;
            if (it != null) app.Use(it, paste);
        }

        private void TypeSelected()
        {
            ClipItem it = Selected;
            if (it == null) return;
            if (it.Kind == ClipKind.Image) { SystemSounds.Beep.Play(); return; }
            app.TypeItem(it);
        }

        private void TogglePinSelected()
        {
            ClipItem it = Selected;
            if (it == null) return;
            app.TogglePin(it);
            list.Invalidate();
        }

        private void DeleteSelected()
        {
            ClipItem it = Selected;
            if (it == null) return;
            if (it.Pinned)
            {
                SystemSounds.Beep.Play(); // désépingler d'abord (Ctrl+P)
                return;
            }
            int idx = list.SelectedIndex;
            app.Delete(it);
            if (list.Items.Count > 0) list.SelectedIndex = Math.Min(idx, list.Items.Count - 1);
        }

        private void ClearUnpinned()
        {
            suppressHide++;
            DialogResult r;
            try
            {
                r = MessageBox.Show(this, "Supprimer tous les éléments non épinglés ?", Settings.AppName,
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            }
            finally { suppressHide--; }
            if (r == DialogResult.Yes) app.ClearUnpinned();
            search.Focus();
        }

        private void OpenLink()
        {
            ClipItem it = Selected;
            if (it == null || it.Kind != ClipKind.Url) return;
            string t = it.Text.Trim();
            if (t.StartsWith("www.", StringComparison.OrdinalIgnoreCase)) t = "https://" + t;
            Uri u;
            // Sécurité : seuls http/https sont ouverts (jamais de commande ou de chemin local).
            if (Uri.TryCreate(t, UriKind.Absolute, out u) && (u.Scheme == Uri.UriSchemeHttp || u.Scheme == Uri.UriSchemeHttps))
            {
                Hide();
                try { Process.Start(new ProcessStartInfo(u.AbsoluteUri) { UseShellExecute = true }); }
                catch (Exception) { }
            }
        }

        private void SaveImage()
        {
            ClipItem it = Selected;
            if (it == null || it.ImageData == null) return;
            suppressHide++;
            try
            {
                using (SaveFileDialog dlg = new SaveFileDialog())
                {
                    dlg.Filter = "Image PNG (*.png)|*.png";
                    dlg.FileName = "capture-" + it.Created.ToLocalTime().ToString("yyyyMMdd-HHmmss") + ".png";
                    if (dlg.ShowDialog(this) == DialogResult.OK) File.WriteAllBytes(dlg.FileName, it.ImageData);
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show(this, "Enregistrement impossible : " + ex.Message, Settings.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
            finally { suppressHide--; }
            Activate();
            search.Focus();
        }

        private void Menu_Opening(object sender, System.ComponentModel.CancelEventArgs e)
        {
            ClipItem it = Selected;
            if (it == null) { e.Cancel = true; return; }
            suppressHide++;
            miPin.Text = it.Pinned ? "Désépingler" : "Épingler";
            miOpen.Visible = it.Kind == ClipKind.Url;
            miSaveImage.Visible = it.Kind == ClipKind.Image;
            miType.Enabled = it.Kind != ClipKind.Image;
            miDelete.Enabled = !it.Pinned;
        }

        private void List_MouseDown(object sender, MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Right) return;
            int i = list.IndexFromPoint(e.Location);
            if (i >= 0) list.SelectedIndex = i;
        }

        // ------------------------------------------------------------------ aperçu

        private void UpdatePreview()
        {
            if (!Visible) return;
            ClipItem it = Selected;
            Image old = previewImage.Image;
            previewImage.Image = null;
            if (old != null) old.Dispose();
            previewText.BackColor = theme.Surface;
            previewText.ForeColor = theme.Text;

            if (it == null)
            {
                previewText.Text = "";
                previewText.Visible = true;
                previewImage.Visible = false;
                return;
            }
            if (it.Kind == ClipKind.Image)
            {
                previewImage.Image = it.DecodeImage();
                previewImage.Visible = true;
                previewText.Visible = false;
                return;
            }
            string t = it.Text;
            if (t.Length > 200000) t = t.Substring(0, 200000) + "\n[…]";
            previewText.Text = t.Replace("\r\n", "\n").Replace("\r", "\n").Replace("\n", "\r\n");
            if (it.Kind == ClipKind.Color)
            {
                Color c = it.ColorValue;
                previewText.BackColor = c;
                previewText.ForeColor = (c.R * 299 + c.G * 587 + c.B * 114) / 1000 > 150 ? Color.Black : Color.White;
            }
            previewText.Visible = true;
            previewImage.Visible = false;
            previewText.SelectionStart = 0;
            previewText.SelectionLength = 0;
        }

        // ------------------------------------------------------------------ dessin

        private void List_DrawItem(object sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= list.Items.Count) return;
            bool sel = (e.State & DrawItemState.Selected) != 0;
            renderer.DrawRow(e.Graphics, (ClipItem)list.Items[e.Index], e.Bounds, sel,
                DisplayIndexOfRank(e.Index), theme, app.Settings.ShowDetails);
        }

        /// <summary>Index affiché de l'élément le plus récent (en haut ou en bas selon l'ordre choisi).</summary>
        private int NewestIndex { get { return app.Settings.OldestFirst ? list.Items.Count - 1 : 0; } }

        /// <summary>Rang de récence &lt;-&gt; position affichée (la conversion est symétrique).</summary>
        private int DisplayIndexOfRank(int rank)
        {
            return app.Settings.OldestFirst ? list.Items.Count - 1 - rank : rank;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                renderer.Dispose();
                menu.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
