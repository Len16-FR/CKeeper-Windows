// CKeeper - fenêtre des paramètres (enregistre le fichier .ini et applique immédiatement les changements)
using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;

namespace CKeeper
{
    internal sealed class SettingsForm : Form
    {
        private readonly Func<Settings, bool> apply;   // enregistre + applique ; false = rien n'a été appliqué
        private readonly Settings original;

        // Général
        private readonly CheckBox cbAutoStart, cbDoubleCtrl, cbPasteOnSelect;
        private readonly HotkeyBox hkWheel, hkSearch;
        private readonly ComboBox cmbTheme;
        // Affichage
        private readonly CheckBox cbDetails, cbWheelPreview;
        private readonly ComboBox cmbOrder;
        private readonly NumericUpDown nWheelSpeed, nWheelRows;
        // Historique
        private readonly CheckBox cbPersist, cbImages, cbFiles;
        private readonly NumericUpDown nMaxItems, nRetention, nMaxImage, nMaxText;
        private readonly TextBox tbExcluded;
        // Saisie automatique
        private readonly HotkeyBox hkAutoType;
        private readonly ComboBox cmbLayout;
        private readonly NumericUpDown nDelay, nMaxChars;

        private bool autoStartApplied;   // état réel du démarrage avec Windows
        private readonly Action<bool> setAutoStart;

        public SettingsForm(Settings current, bool autoStart, Action<bool> setAutoStart, Func<Settings, bool> apply, Icon icon)
        {
            original = current;
            this.apply = apply;
            this.setAutoStart = setAutoStart;
            autoStartApplied = autoStart;

            Text = Settings.AppName + " - paramètres";
            Icon = icon;
            Font = new Font("Segoe UI", 9f);
            AutoScaleMode = AutoScaleMode.None;
            FormBorderStyle = FormBorderStyle.Sizable;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Dpi.S(560), Dpi.S(500));
            MinimumSize = new Size(Dpi.S(480), Dpi.S(380));

            TabControl tabs = new TabControl();
            tabs.Dock = DockStyle.Fill;

            // ---------------------------------------------------------------- Général
            TableLayoutPanel g = NewPage(tabs, "Général");
            cbAutoStart = Check(g, "Démarrer avec Windows");
            cbDoubleCtrl = Check(g, "Double appui sur Ctrl : ouvre / ferme la liste qui suit la souris");
            hkWheel = Hotkey(g, "Raccourci de la liste molette :");
            hkSearch = Hotkey(g, "Raccourci de la recherche :");
            Help(g, "Cliquez dans une zone puis appuyez sur la combinaison voulue (Ctrl ou Alt obligatoire). " +
                    "Retour arrière : aucun raccourci.");
            cbPasteOnSelect = Check(g, "Entrée (fenêtre de recherche) colle directement dans la fenêtre précédente");
            cmbTheme = Combo(g, "Thème :", new string[] { "Automatique (suit Windows)", "Clair", "Sombre" });

            // ---------------------------------------------------------------- Affichage
            TableLayoutPanel a = NewPage(tabs, "Affichage");
            cbDetails = Check(a, "Afficher les détails sous chaque entrée (type, taille, application, date)");
            cmbOrder = Combo(a, "Ordre des listes :", new string[] { "Plus récents en haut", "Plus anciens en haut" });
            nWheelSpeed = Number(a, "Liste molette : crans par élément :", 1, 10, "1 = rapide … 10 = lent");
            nWheelRows = Number(a, "Liste molette : lignes visibles :", 3, 40, null);
            cbWheelPreview = Check(a, "Afficher l'aperçu dès l'ouverture de la liste molette");

            // ---------------------------------------------------------------- Historique
            TableLayoutPanel h = NewPage(tabs, "Historique");
            cbPersist = Check(h, "Conserver l'historique sur le disque (chiffré)");
            Help(h, "Décoché : historique en mémoire uniquement, perdu à la fermeture ; le fichier existant est supprimé.");
            nMaxItems = Number(h, "Nombre maximum d'éléments :", 5, 5000, "les éléments épinglés sont toujours conservés");
            nRetention = Number(h, "Durée de conservation (jours) :", 0, 3650, "0 = illimitée ; épinglés non concernés");
            cbImages = Check(h, "Capturer les images");
            nMaxImage = Number(h, "Taille maximale d'une image (Ko) :", 0, 102400, null);
            cbFiles = Check(h, "Capturer les fichiers copiés depuis l'Explorateur");
            nMaxText = Number(h, "Taille maximale d'un texte (Ko) :", 1, 102400, null);
            Label exLbl = Help(h, "Applications jamais capturées (nom de l'exécutable, un par ligne) :");
            exLbl.ForeColor = SystemColors.ControlText;
            tbExcluded = new TextBox();
            tbExcluded.Multiline = true;
            tbExcluded.ScrollBars = ScrollBars.Vertical;
            tbExcluded.AcceptsReturn = true;
            tbExcluded.Height = Dpi.S(110);
            tbExcluded.Anchor = AnchorStyles.Left | AnchorStyles.Right;
            AddSpan(h, tbExcluded);
            Help(h, "Les copies marquées « sensibles » par les gestionnaires de mots de passe sont toujours ignorées.");

            // ---------------------------------------------------------------- Saisie automatique
            TableLayoutPanel t = NewPage(tabs, "Saisie automatique");
            Help(t, "Saisit le texte du presse-papiers (ou l'élément choisi dans la liste molette) caractère par caractère " +
                    "dans la fenêtre active, pour les applications où le collage n'est pas disponible. " +
                    "Échap ou un nouvel appui sur le raccourci arrête la saisie.");
            hkAutoType = Hotkey(t, "Raccourci :");
            cmbLayout = Combo(t, "Disposition du clavier :", new string[] { "Disposition du poste", "QWERTY US" });
            Help(t, "Choisissez « QWERTY US » si l'application cible attend un clavier US (les lettres sortent inversées, « a » devient « q »…).");
            nDelay = Number(t, "Pause entre deux touches (ms) :", 0, 500, "augmenter si des caractères sont perdus");
            nMaxChars = Number(t, "Longueur maximale (caractères) :", 1, 100000, null);

            // ---------------------------------------------------------------- boutons
            FlowLayoutPanel buttons = new FlowLayoutPanel();
            buttons.Dock = DockStyle.Bottom;
            buttons.FlowDirection = FlowDirection.RightToLeft;
            buttons.AutoSize = true;
            buttons.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            buttons.Padding = new Padding(Dpi.S(8));
            Button bApply = NewButton("Appliquer");
            Button bCancel = NewButton("Annuler");
            Button bOk = NewButton("OK");
            bCancel.DialogResult = DialogResult.Cancel;
            buttons.Controls.Add(bApply);
            buttons.Controls.Add(bCancel);
            buttons.Controls.Add(bOk);
            LinkLabel defaults = new LinkLabel();
            defaults.Text = "Valeurs par défaut";
            defaults.AutoSize = true;
            defaults.Margin = new Padding(0, Dpi.S(8), Dpi.S(24), 0);
            buttons.Controls.Add(defaults);
            AcceptButton = bOk;
            CancelButton = bCancel;

            foreach (TableLayoutPanel page in new TableLayoutPanel[] { g, a, h, t })
            {
                // Ligne vide finale qui absorbe l'espace restant : les réglages restent groupés en haut.
                page.RowStyles.Add(new RowStyle(SizeType.Percent, 100f));
                page.RowCount++;
            }
            Controls.Add(tabs);
            Controls.Add(buttons);

            Fill(current, autoStart);

            bOk.Click += delegate { if (Commit()) { DialogResult = DialogResult.OK; Close(); } };
            bApply.Click += delegate { Commit(); };
            bCancel.Click += delegate { Close(); };   // fenêtre non modale : DialogResult seul ne la ferme pas
            defaults.LinkClicked += delegate { Fill(new Settings(), cbAutoStart.Checked); };
            cbImages.CheckedChanged += delegate { nMaxImage.Enabled = cbImages.Checked; };
            nMaxImage.Enabled = cbImages.Checked;
        }

        // ------------------------------------------------------------------ données

        private void Fill(Settings s, bool autoStart)
        {
            cbAutoStart.Checked = autoStart;
            cbDoubleCtrl.Checked = s.DoubleCtrl;
            hkWheel.Hotkey = s.Hotkey;
            hkSearch.Hotkey = s.SearchHotkey;
            cbPasteOnSelect.Checked = s.PasteOnSelect;
            string th = (s.Theme ?? "").Trim().ToLowerInvariant();
            cmbTheme.SelectedIndex = th == "light" ? 1 : th == "dark" ? 2 : 0;

            cbDetails.Checked = s.ShowDetails;
            cmbOrder.SelectedIndex = s.OldestFirst ? 1 : 0;
            Set(nWheelSpeed, s.WheelSpeed);
            Set(nWheelRows, s.WheelRows);
            cbWheelPreview.Checked = s.WheelPreview;

            cbPersist.Checked = s.Persist;
            Set(nMaxItems, s.MaxItems);
            Set(nRetention, s.RetentionDays);
            cbImages.Checked = s.CaptureImages;
            Set(nMaxImage, s.MaxImageKB);
            cbFiles.Checked = s.CaptureFiles;
            Set(nMaxText, s.MaxTextKB);
            tbExcluded.Text = string.Join(Environment.NewLine, s.ExcludedApps);

            hkAutoType.Hotkey = s.AutoTypeHotkey;
            cmbLayout.SelectedIndex = string.Equals(s.AutoTypeLayout, "US", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            Set(nDelay, s.AutoTypeDelayMs);
            Set(nMaxChars, s.AutoTypeMaxChars);
        }

        private Settings Read()
        {
            Settings s = original.Clone();
            s.DoubleCtrl = cbDoubleCtrl.Checked;
            s.Hotkey = hkWheel.Hotkey;
            s.SearchHotkey = hkSearch.Hotkey;
            s.PasteOnSelect = cbPasteOnSelect.Checked;
            s.Theme = cmbTheme.SelectedIndex == 1 ? "Light" : cmbTheme.SelectedIndex == 2 ? "Dark" : "Auto";

            s.ShowDetails = cbDetails.Checked;
            s.OldestFirst = cmbOrder.SelectedIndex == 1;
            s.WheelSpeed = (int)nWheelSpeed.Value;
            s.WheelRows = (int)nWheelRows.Value;
            s.WheelPreview = cbWheelPreview.Checked;

            s.Persist = cbPersist.Checked;
            s.MaxItems = (int)nMaxItems.Value;
            s.RetentionDays = (int)nRetention.Value;
            s.CaptureImages = cbImages.Checked;
            s.MaxImageKB = (int)nMaxImage.Value;
            s.CaptureFiles = cbFiles.Checked;
            s.MaxTextKB = (int)nMaxText.Value;
            List<string> apps = new List<string>();
            foreach (string line in tbExcluded.Lines)
            {
                foreach (string p in line.Split(new char[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
                {
                    string a = p.Trim();
                    if (a.Length > 0 && !apps.Contains(a)) apps.Add(a);
                }
            }
            s.ExcludedApps = apps.ToArray();

            s.AutoTypeHotkey = hkAutoType.Hotkey;
            s.AutoTypeLayout = cmbLayout.SelectedIndex == 1 ? "US" : "Local";
            s.AutoTypeDelayMs = (int)nDelay.Value;
            s.AutoTypeMaxChars = (int)nMaxChars.Value;
            return s;
        }

        private bool Commit()
        {
            Settings s = Read();

            // Même raccourci utilisé deux fois
            string[] keys = new string[] { s.Hotkey, s.SearchHotkey, s.AutoTypeHotkey };
            for (int i = 0; i < keys.Length; i++)
                for (int j = i + 1; j < keys.Length; j++)
                    if (!string.IsNullOrEmpty(keys[i]) && string.Equals(keys[i], keys[j], StringComparison.OrdinalIgnoreCase))
                    {
                        MessageBox.Show(this, "Le raccourci « " + keys[i] + " » est utilisé deux fois.", Settings.AppName,
                            MessageBoxButtons.OK, MessageBoxIcon.Warning);
                        return false;
                    }

            if (original.Persist && !s.Persist &&
                MessageBox.Show(this, "L'historique ne sera plus conservé sur le disque et le fichier actuel sera supprimé.\r\n\r\nContinuer ?",
                    Settings.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes)
                return false;

            if (!apply(s)) return false;
            original.Persist = s.Persist;   // pour ne pas redemander la confirmation après « Appliquer »

            if (cbAutoStart.Checked != autoStartApplied)
            {
                try
                {
                    setAutoStart(cbAutoStart.Checked);
                    autoStartApplied = cbAutoStart.Checked;
                }
                catch (Exception ex)
                {
                    MessageBox.Show(this, "Démarrage avec Windows non modifié : " + ex.Message, Settings.AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
            }
            return true;
        }

        // ------------------------------------------------------------------ construction de l'interface

        private static TableLayoutPanel NewPage(TabControl tabs, string title)
        {
            TabPage page = new TabPage(title);
            page.UseVisualStyleBackColor = true;
            page.Padding = new Padding(Dpi.S(12));
            TableLayoutPanel t = new TableLayoutPanel();
            t.Dock = DockStyle.Fill;
            t.AutoScroll = true;
            t.ColumnCount = 2;
            t.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            t.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f));
            t.GrowStyle = TableLayoutPanelGrowStyle.AddRows;
            page.Controls.Add(t);
            tabs.TabPages.Add(page);
            return t;
        }

        private static void AddSpan(TableLayoutPanel t, Control c)
        {
            c.Margin = new Padding(0, Dpi.S(4), Dpi.S(4), Dpi.S(4));
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(c, 0, t.RowCount);
            t.SetColumnSpan(c, 2);
            t.RowCount++;
        }

        private static void AddRow(TableLayoutPanel t, string label, Control c)
        {
            Label l = new Label();
            l.Text = label;
            l.AutoSize = true;
            l.Anchor = AnchorStyles.Left;
            l.Margin = new Padding(0, Dpi.S(6), Dpi.S(10), Dpi.S(6));
            c.Anchor = AnchorStyles.Left;
            c.Margin = new Padding(0, Dpi.S(4), Dpi.S(4), Dpi.S(4));
            int row = t.RowCount;
            t.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            t.Controls.Add(l, 0, row);
            t.Controls.Add(c, 1, row);
            t.RowCount++;
        }

        private static CheckBox Check(TableLayoutPanel t, string text)
        {
            CheckBox c = new CheckBox();
            c.Text = text;
            c.AutoSize = true;
            AddSpan(t, c);
            return c;
        }

        private static Label Help(TableLayoutPanel t, string text)
        {
            Label l = new Label();
            l.Text = text;
            l.AutoSize = true;
            l.UseMnemonic = false;
            l.MaximumSize = new Size(Dpi.S(500), 0);
            l.ForeColor = SystemColors.GrayText;
            AddSpan(t, l);
            return l;
        }

        private static HotkeyBox Hotkey(TableLayoutPanel t, string label)
        {
            HotkeyBox b = new HotkeyBox();
            b.Width = Dpi.S(170);
            AddRow(t, label, b);
            return b;
        }

        private static ComboBox Combo(TableLayoutPanel t, string label, string[] values)
        {
            ComboBox c = new ComboBox();
            c.DropDownStyle = ComboBoxStyle.DropDownList;
            c.Items.AddRange(values);
            c.Width = Dpi.S(220);
            AddRow(t, label, c);
            return c;
        }

        private static NumericUpDown Number(TableLayoutPanel t, string label, int min, int max, string note)
        {
            NumericUpDown n = new NumericUpDown();
            n.Minimum = min;
            n.Maximum = max;
            n.Width = Dpi.S(90);
            n.ThousandsSeparator = true;
            if (note == null)
            {
                AddRow(t, label, n);
                return n;
            }
            FlowLayoutPanel p = new FlowLayoutPanel();
            p.AutoSize = true;
            p.AutoSizeMode = AutoSizeMode.GrowAndShrink;
            p.WrapContents = false;
            p.Margin = Padding.Empty;
            n.Margin = new Padding(0);
            Label l = new Label();
            l.Text = note;
            l.AutoSize = true;
            l.ForeColor = SystemColors.GrayText;
            l.Margin = new Padding(Dpi.S(8), Dpi.S(4), 0, 0);
            p.Controls.Add(n);
            p.Controls.Add(l);
            AddRow(t, label, p);
            return n;
        }

        private static void Set(NumericUpDown n, int v)
        {
            n.Value = Math.Max(n.Minimum, Math.Min(n.Maximum, v));
        }

        private static Button NewButton(string text)
        {
            Button b = new Button();
            b.Text = text;
            b.AutoSize = true;
            b.MinimumSize = new Size(Dpi.S(90), Dpi.S(28));
            b.Margin = new Padding(Dpi.S(6), 0, 0, 0);
            return b;
        }
    }
}
