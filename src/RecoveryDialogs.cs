// CKeeper - fenêtres « clé de récupération »
using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CKeeper
{
    internal static class RecoveryDialogs
    {
        private const int ClearAfterSeconds = 60;

        /// <summary>
        /// Affiche la clé de récupération qui vient d'être générée. Renvoie true si l'utilisateur
        /// confirme l'avoir mise en lieu sûr (sinon l'appelant annule la création).
        /// </summary>
        public static bool ShowNewKey(string code, string keyId)
        {
            DialogLayout d = new DialogLayout(Settings.AppName + " - clé de récupération", 560);
            using (Form f = d.Form)
            {
                f.TopMost = true;
                d.AddText(
                    "Cette clé permet de rouvrir l'historique chiffré si la session Windows ne peut plus le faire " +
                    "(profil recréé, changement de poste, mot de passe réinitialisé…).\r\n\r\n" +
                    "Conservez-la HORS de ce poste, par exemple dans un gestionnaire de mots de passe. " +
                    "Elle ne sera plus jamais affichée : en cas de perte, générez-en une nouvelle.", false, 0);

                TextBox box = new TextBox();
                box.ReadOnly = true;
                box.Text = code;
                box.Font = new Font("Consolas", 12f, FontStyle.Bold);
                box.TextAlign = HorizontalAlignment.Center;
                // Largeur mesurée sur le code réel : il reste entièrement visible quelle que soit la mise à l'échelle.
                box.Width = Math.Max(d.Width, TextRenderer.MeasureText(code, box.Font).Width + Dpi.S(28));
                d.Add(box, 12);

                d.AddText("Identifiant de la clé : " + keyId + "      Créée le " +
                    DateTime.Now.ToString("dd/MM/yyyy HH:mm") + " sur " + Environment.MachineName +
                    " (" + Environment.UserName + ")", true, 6);

                FlowLayoutPanel actions = new FlowLayoutPanel();
                actions.AutoSize = true;
                actions.AutoSizeMode = AutoSizeMode.GrowAndShrink;
                actions.WrapContents = false;
                Button copy = new Button();
                copy.Text = "Copier";
                copy.AutoSize = true;
                copy.MinimumSize = new Size(Dpi.S(90), Dpi.S(28));
                Button save = new Button();
                save.Text = "Enregistrer dans un fichier…";
                save.AutoSize = true;
                save.MinimumSize = new Size(0, Dpi.S(28));
                copy.Margin = new Padding(0, 0, Dpi.S(8), 0);
                save.Margin = Padding.Empty;
                actions.Controls.Add(copy);
                actions.Controls.Add(save);
                d.Add(actions, 10);

                Label status = d.AddText(" ", true, 4);

                CheckBox confirm = new CheckBox();
                confirm.Text = "J'ai enregistré cette clé en lieu sûr";
                confirm.AutoSize = true;
                confirm.Font = new Font(f.Font, FontStyle.Bold);
                d.Add(confirm, 12);

                Button ok = new Button();
                ok.Text = "Terminer";
                ok.Enabled = false;
                ok.DialogResult = DialogResult.OK;
                Button cancel = new Button();
                cancel.Text = "Annuler";
                cancel.DialogResult = DialogResult.Cancel;
                d.AddButtons(ok, cancel, 16);

                copy.Click += delegate
                {
                    status.Text = CopyTemporarily(code)
                        ? "Copiée (hors historique), effacée du presse-papiers dans " + ClearAfterSeconds + " s."
                        : "Presse-papiers indisponible, réessayez.";
                    d.Fit();
                };
                save.Click += delegate
                {
                    using (SaveFileDialog dlg = new SaveFileDialog())
                    {
                        dlg.Filter = "Fichier texte (*.txt)|*.txt";
                        dlg.FileName = Settings.AppName + "-cle-recuperation-" + keyId + ".txt";
                        if (dlg.ShowDialog(f) != DialogResult.OK) return;
                        StringBuilder sb = new StringBuilder();
                        sb.AppendLine(Settings.AppName + " - clé de récupération de l'historique");
                        sb.AppendLine();
                        sb.AppendLine("Identifiant : " + keyId);
                        sb.AppendLine("Poste       : " + Environment.MachineName);
                        sb.AppendLine("Utilisateur : " + Environment.UserDomainName + "\\" + Environment.UserName);
                        sb.AppendLine("Créée le    : " + DateTime.Now.ToString("dd/MM/yyyy HH:mm"));
                        sb.AppendLine();
                        sb.AppendLine("Clé         : " + code);
                        sb.AppendLine();
                        sb.AppendLine("Ce fichier donne accès à l'historique du presse-papiers : ne le laissez pas sur le poste.");
                        sb.AppendLine("Rangez la clé dans un gestionnaire de mots de passe puis supprimez ce fichier.");
                        File.WriteAllText(dlg.FileName, sb.ToString(), new UTF8Encoding(true));
                        status.Text = "Fichier enregistré. Pensez à le supprimer une fois la clé rangée.";
                        d.Fit();
                    }
                };
                confirm.CheckedChanged += delegate { ok.Enabled = confirm.Checked; };
                f.FormClosing += delegate(object s, FormClosingEventArgs e)
                {
                    if (f.DialogResult == DialogResult.OK || e.CloseReason != CloseReason.UserClosing) return;
                    if (MessageBox.Show(f, "Abandonner ? La clé ne sera pas enregistrée et ne pourra pas servir.",
                            Settings.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2)
                        != DialogResult.Yes) e.Cancel = true;
                };
                box.HandleCreated += delegate { box.BeginInvoke((MethodInvoker)delegate { box.SelectionLength = 0; }); };
                return f.ShowDialog() == DialogResult.OK;
            }
        }

        /// <summary>
        /// Demande la clé de récupération. tryCode renvoie null si le code est bon, sinon un message d'erreur.
        /// Renvoie false si l'utilisateur abandonne.
        /// </summary>
        public static bool AskCode(string message, string keyId, Func<string, string> tryCode)
        {
            DialogLayout d = new DialogLayout(Settings.AppName + " - déverrouiller l'historique", 560);
            using (Form f = d.Form)
            {
                f.TopMost = true;
                d.AddText(message, false, 0);
                d.AddText("Identifiant de la clé attendue : " + keyId, true, 8);

                TextBox box = new TextBox();
                box.Font = new Font("Consolas", 12f);
                box.Width = d.Width;
                box.CharacterCasing = CharacterCasing.Upper;
                d.Add(box, 10);

                Label error = d.AddText(" ", false, 4);
                error.ForeColor = Color.Firebrick;

                Button ok = new Button();
                ok.Text = "Déverrouiller";
                Button cancel = new Button();
                cancel.Text = "Ignorer";
                cancel.DialogResult = DialogResult.Cancel;
                d.AddButtons(ok, cancel, 14);
                f.AcceptButton = ok;

                ok.Click += delegate
                {
                    f.Cursor = Cursors.WaitCursor;
                    string err;
                    try { err = tryCode(box.Text); }
                    catch (Exception ex) { err = ex.Message; }
                    finally { f.Cursor = Cursors.Default; }
                    if (err == null)
                    {
                        f.DialogResult = DialogResult.OK;
                        f.Close();
                    }
                    else
                    {
                        error.Text = "Échec : " + err;
                        d.Fit();
                        box.SelectAll();
                        box.Focus();
                    }
                };
                return f.ShowDialog() == DialogResult.OK;
            }
        }

        // ------------------------------------------------------------------ outils

        private static bool CopyTemporarily(string code)
        {
            if (!ClipIO.WriteSensitive(code)) return false;
            uint seq = Native.GetClipboardSequenceNumber();
            Timer t = new Timer();
            t.Interval = ClearAfterSeconds * 1000;
            t.Tick += delegate
            {
                t.Stop();
                t.Dispose();
                // N'efface que si personne n'a recopié autre chose entre-temps.
                if (Native.GetClipboardSequenceNumber() == seq)
                {
                    try { Clipboard.Clear(); } catch (Exception) { }
                }
            };
            t.Start();
            return true;
        }
    }
}
