// CKeeper - outils d'interface : boîte de dialogue à mise en page automatique, saisie de raccourci, « À propos »
using System;
using System.Diagnostics;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace CKeeper
{
    internal static class Dpi
    {
        private static float scale = -1;

        public static float Scale
        {
            get
            {
                if (scale < 0)
                {
                    using (Graphics g = Graphics.FromHwnd(IntPtr.Zero)) scale = g.DpiX / 96f;
                }
                return scale;
            }
        }

        public static int S(int px) { return (int)Math.Round(px * Scale); }
    }

    /// <summary>
    /// Boîte de dialogue simple en une colonne. Les hauteurs sont calculées par WinForms
    /// (TableLayoutPanel + étiquettes à retour à la ligne) : aucun contrôle ne peut en chevaucher un autre,
    /// quelle que soit la résolution, la mise à l'échelle ou la longueur des textes.
    /// </summary>
    internal sealed class DialogLayout
    {
        public readonly Form Form;
        public readonly int Width;      // largeur utile du contenu (pixels écran)
        private readonly TableLayoutPanel body;
        private readonly int pad;

        public DialogLayout(string title, int width96)
        {
            Width = Dpi.S(width96);
            pad = Dpi.S(20);
            Form = new Form();
            Form.Text = title;
            Form.Font = new Font("Segoe UI", 9f);
            Form.FormBorderStyle = FormBorderStyle.FixedDialog;
            Form.MaximizeBox = false;
            Form.MinimizeBox = false;
            Form.ShowInTaskbar = true;
            Form.StartPosition = FormStartPosition.CenterScreen;
            Form.AutoScaleMode = AutoScaleMode.None;

            body = new TableLayoutPanel();
            body.ColumnCount = 1;
            body.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            body.GrowStyle = TableLayoutPanelGrowStyle.AddRows;
            body.AutoSize = true;
            body.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            body.MinimumSize = new Size(Width, 0);
            body.Location = new Point(pad, Dpi.S(14));
            body.Margin = Padding.Empty;
            body.Padding = Padding.Empty;
            Form.Controls.Add(body);
            Form.Load += delegate { Fit(); };
        }

        public Label AddText(string text, bool small, int gap96)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.UseMnemonic = false;
            l.MaximumSize = new Size(Width, 0);
            if (small) l.ForeColor = Color.DimGray;
            Add(l, gap96);
            return l;
        }

        public void Add(Control c, int gap96)
        {
            c.Margin = new Padding(0, Dpi.S(gap96), 0, 0);
            body.Controls.Add(c);
        }

        /// <summary>Ajoute les boutons alignés à droite (dans l'ordre de lecture), le premier est le bouton par défaut.</summary>
        public void AddButtons(Button accept, Button cancel, int gap96)
        {
            FlowLayoutPanel row = new FlowLayoutPanel();
            row.FlowDirection = FlowDirection.RightToLeft;
            row.AutoSize = true;
            row.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            row.WrapContents = false;
            row.Anchor = AnchorStyles.Right;
            row.Padding = Padding.Empty;
            foreach (Button b in new Button[] { cancel, accept })
            {
                if (b == null) continue;
                b.AutoSize = true;
                b.MinimumSize = new Size(Dpi.S(100), Dpi.S(30));
                b.Margin = new Padding(Dpi.S(8), 0, 0, 0);
                row.Controls.Add(b);
            }
            Add(row, gap96);
            if (cancel != null) Form.CancelButton = cancel;
        }

        /// <summary>Dimensionne la fenêtre sur son contenu (appelé aussi automatiquement à l'affichage).</summary>
        public void Fit()
        {
            body.PerformLayout();
            Size p = body.GetPreferredSize(new Size(Width, 0));
            body.Size = p;
            Form.ClientSize = new Size(pad + p.Width + pad, body.Top + p.Height + Dpi.S(16));
        }
    }

    /// <summary>Zone de saisie d'un raccourci : on appuie sur la combinaison voulue (Retour arrière ou Suppr = aucun).</summary>
    internal sealed class HotkeyBox : TextBox
    {
        private string value = "";

        public HotkeyBox()
        {
            ShortcutsEnabled = false;
            ReadOnly = true;
            BackColor = SystemColors.Window;
            Cursor = Cursors.Arrow;
            ShowValue();
        }

        public string Hotkey
        {
            get { return value; }
            set { this.value = value ?? ""; ShowValue(); }
        }

        private void ShowValue() { Text = value.Length == 0 ? "Aucun" : value; }

        protected override bool IsInputKey(Keys keyData)
        {
            // Tab seul garde son rôle (passer au champ suivant) ; tout le reste est capté.
            return !((keyData & Keys.KeyCode) == Keys.Tab && (keyData & Keys.Modifiers) == Keys.None);
        }

        protected override void OnKeyDown(KeyEventArgs e)
        {
            e.Handled = true;
            e.SuppressKeyPress = true;
            Keys k = e.KeyCode;
            Keys mods = e.Modifiers;
            if (mods == Keys.None && (k == Keys.Back || k == Keys.Delete))
            {
                Hotkey = "";
                return;
            }
            string prefix = "";
            if ((mods & Keys.Control) != 0) prefix += "Ctrl+";
            if ((mods & Keys.Shift) != 0) prefix += "Shift+";
            if ((mods & Keys.Alt) != 0) prefix += "Alt+";
            if (k == Keys.ControlKey || k == Keys.ShiftKey || k == Keys.Menu || k == Keys.LWin || k == Keys.RWin)
            {
                Text = prefix + "…";   // combinaison en cours
                return;
            }
            if ((mods & (Keys.Control | Keys.Alt)) == 0) return;   // Ctrl ou Alt obligatoire (sinon la touche serait volée à la frappe normale)
            string key;
            if (k >= Keys.A && k <= Keys.Z) key = ((char)k).ToString();
            else if (k >= Keys.D0 && k <= Keys.D9) key = ((char)('0' + (k - Keys.D0))).ToString();
            else key = k.ToString();
            Hotkey = prefix + key;
        }

        protected override void OnKeyUp(KeyEventArgs e)
        {
            e.Handled = true;
            if (Control.ModifierKeys == Keys.None) ShowValue();   // combinaison abandonnée
        }

        protected override void OnLeave(EventArgs e)
        {
            base.OnLeave(e);
            ShowValue();
        }
    }

    internal static class AboutDialog
    {
        public static string Version
        {
            get
            {
                Assembly a = Assembly.GetExecutingAssembly();
                object[] info = a.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (info.Length > 0) return ((AssemblyInformationalVersionAttribute)info[0]).InformationalVersion;
                return a.GetName().Version.ToString(3);
            }
        }

        private static string Copyright
        {
            get
            {
                object[] c = Assembly.GetExecutingAssembly().GetCustomAttributes(typeof(AssemblyCopyrightAttribute), false);
                return c.Length > 0 ? ((AssemblyCopyrightAttribute)c[0]).Copyright : "";
            }
        }

        public static void Show(Icon icon)
        {
            DialogLayout d = new DialogLayout("À propos de " + Settings.AppName, 380);
            using (Form f = d.Form)
            {
                f.Icon = icon;
                f.TopMost = true;

                PictureBox pic = new PictureBox();
                pic.Size = new Size(Dpi.S(48), Dpi.S(48));
                pic.SizeMode = PictureBoxSizeMode.Zoom;
                pic.Image = icon.ToBitmap();
                d.Add(pic, 0);

                Label name = d.AddText(Settings.AppName, false, 8);
                name.Font = new Font("Segoe UI", 14f, FontStyle.Bold);
                d.AddText("Version " + Version, false, 0);
                d.AddText("Gestionnaire d'historique du presse-papiers léger et chiffré.", false, 10);
                d.AddText(".NET Framework " + Environment.Version + "  ·  Windows " + Environment.OSVersion.Version, true, 10);

                LinkLabel data = new LinkLabel();
                data.Text = "Dossier des données : " + Settings.DataDir;
                data.LinkArea = new LinkArea(22, Settings.DataDir.Length);
                data.AutoSize = true;
                data.MaximumSize = new Size(d.Width, 0);
                data.LinkClicked += delegate
                {
                    try { Process.Start("explorer.exe", "\"" + Settings.DataDir + "\""); } catch (Exception) { }
                };
                d.Add(data, 6);

                if (Copyright.Length > 0) d.AddText(Copyright, true, 10);

                Button ok = new Button();
                ok.Text = "OK";
                ok.DialogResult = DialogResult.OK;
                d.AddButtons(ok, null, 16);
                f.AcceptButton = ok;
                f.CancelButton = ok;
                f.ShowDialog();
                pic.Image.Dispose();
            }
        }
    }
}
