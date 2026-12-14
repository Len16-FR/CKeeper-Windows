// CKeeper - application (icône de notification, historique, persistance)
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Media;
using System.Security.Cryptography;
using System.Windows.Forms;
using Microsoft.Win32;
using WinTimer = System.Windows.Forms.Timer;

namespace CKeeper
{
    internal sealed class TrayApp : ApplicationContext
    {
        private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string RunValue = Settings.AppName;

        // Raccourcis globaux permanents
        private const int HkWheel = 1, HkSearch = 2, HkType = 3;
        // Raccourcis actifs uniquement pendant que la liste molette est ouverte
        private const int HkEsc = 0x100, HkPaste = 0x101, HkUp = 0x102, HkDown = 0x103,
                          HkDelete = 0x104, HkClear = 0x105, HkPreviewOn = 0x106, HkPreviewOff = 0x107;

        private Settings settings;
        private readonly List<ClipItem> items = new List<ClipItem>();
        private KeyRing ring;
        private readonly MessageWindow msgWin;
        private readonly NotifyIcon tray;
        private readonly HistoryPopup popup;
        private readonly WheelPopup wheel;
        private readonly WheelHook hook;
        private readonly CtrlDoubleTap ctrlTap;
        private readonly WinTimer readTimer, saveTimer, purgeTimer, flashTimer, pasteTimer, copyTimer;
        private readonly Icon iconNormal, iconPaused, iconFlash;
        private ToolStripMenuItem miWheel, miSearch, miPause, miAutoStart, miRecovery, miExport, miImport,
                                  miDetails, miNewestFirst, miOldestFirst, miType;
        private uint ownSeq, lastSeq;
        private bool paused, dirty;
        private IntPtr pasteTarget;
        private int wheelAcc;
        private Action balloonAction;
        private SettingsForm settingsForm;

        public Settings Settings { get { return settings; } }
        public List<ClipItem> Items { get { return items; } }

        public TrayApp()
        {
            settings = Settings.Load();
            iconNormal = Gfx.MakeIcon(Color.FromArgb(0, 120, 212));
            iconPaused = Gfx.MakeIcon(Color.FromArgb(128, 128, 128));
            iconFlash = Gfx.MakeIcon(Color.FromArgb(247, 99, 12));

            readTimer = NewTimer(80, ReadClipboard);   // laisse l'application source finir d'écrire
            saveTimer = NewTimer(1000, SaveNow);       // regroupe les écritures disque
            purgeTimer = NewTimer(15 * 60 * 1000, Purge);
            flashTimer = NewTimer(350, delegate { flashTimer.Stop(); tray.Icon = paused ? iconPaused : iconNormal; });
            pasteTimer = NewTimer(60, delegate { pasteTimer.Stop(); Native.SendPaste(); });
            copyTimer = NewTimer(150, FlushWheelCopy);  // copie 150 ms après le dernier cran de molette
            purgeTimer.Start();

            string warning = null;
            if (settings.Persist) warning = LoadDb();
            else DeleteDb();
            Purge();

            popup = new HistoryPopup(this);
            wheel = new WheelPopup(this);
            hook = new WheelHook();
            hook.Wheel = OnWheel;
            hook.MiddleClick = OnMiddleClick;

            msgWin = new MessageWindow();
            msgWin.ClipboardChanged += delegate { if (!paused) { readTimer.Stop(); readTimer.Start(); } };
            msgWin.HotkeyPressed += OnHotkey;
            lastSeq = Native.GetClipboardSequenceNumber();

            ctrlTap = new CtrlDoubleTap();
            ctrlTap.DoubleTap += delegate { ToggleWheel(); };

            tray = new NotifyIcon();
            tray.Icon = iconNormal;
            tray.Text = Settings.AppName;
            tray.ContextMenuStrip = BuildMenu();
            tray.MouseClick += delegate(object s, MouseEventArgs e)
            {
                if (e.Button == MouseButtons.Left) ToggleSearch(true);
            };
            tray.BalloonTipClicked += delegate
            {
                Action a = balloonAction;
                balloonAction = null;
                if (a != null) a();
            };
            tray.BalloonTipClosed += delegate { balloonAction = null; };
            tray.Visible = true;

            ApplyInputSettings(true);
            if (dirty) SaveNow(); // ex. clé ré-enveloppée après une récupération

            // Fermeture de session / arrêt de Windows : enregistre immédiatement ce qui attend encore le minuteur.
            SystemEvents.SessionEnding += OnSessionEnding;

            // Nouvelle version : simple comparaison avec la version notée dans le .ini (aucun accès réseau).
            string version = AboutDialog.Version;
            string previousVersion = settings.LastVersion;
            if (previousVersion != version)
            {
                settings.LastVersion = version;
                try { settings.Save(); } catch (Exception) { }
            }

            if (warning != null) Balloon("Historique illisible", warning, ToolTipIcon.Warning);
            else if (previousVersion.Length > 0 && previousVersion != version)
                Balloon(Settings.AppName + " " + version, "Nouvelle version installée (précédente : " + previousVersion + ").",
                    ToolTipIcon.Info);
            else if (settings.Persist && ring != null && !ring.HasRecovery)
            {
                Balloon("Aucune clé de récupération",
                    "Sans elle, l'historique chiffré serait perdu en cas de changement de poste ou de profil. " +
                    "Cliquez ici pour la créer (ou menu > Clé de récupération).", ToolTipIcon.Info);
                balloonAction = CreateRecoveryKey;
            }
        }

        private static WinTimer NewTimer(int ms, Action tick)
        {
            WinTimer t = new WinTimer();
            t.Interval = ms;
            t.Tick += delegate { tick(); };
            return t;
        }

        // ------------------------------------------------------------------ menu

        private ContextMenuStrip BuildMenu()
        {
            ContextMenuStrip m = new ContextMenuStrip();
            miWheel = new ToolStripMenuItem("Liste molette (suit la souris)", null, delegate { ToggleWheel(); });
            miSearch = new ToolStripMenuItem("Rechercher dans l'historique", null, delegate { ToggleSearch(true); });
            miSearch.Font = new Font(miSearch.Font, FontStyle.Bold);
            miPause = new ToolStripMenuItem("Mettre la capture en pause", null, delegate { SetPaused(!paused); });
            miAutoStart = new ToolStripMenuItem("Démarrer avec Windows", null, delegate { SetAutoStart(!IsAutoStart()); });
            miRecovery = new ToolStripMenuItem("Créer une clé de récupération…", null, delegate { CreateRecoveryKey(); });
            miExport = new ToolStripMenuItem("Exporter l'historique…", null, delegate { ExportHistory(); });
            miImport = new ToolStripMenuItem("Importer un historique…", null, delegate { ImportHistory(); });

            miDetails = new ToolStripMenuItem("Afficher les détails sous chaque entrée", null, delegate
            {
                settings.ShowDetails = !settings.ShowDetails;
                SaveDisplaySettings();
            });
            miNewestFirst = new ToolStripMenuItem("Plus récents en haut", null, delegate
            {
                settings.OldestFirst = false;
                SaveDisplaySettings();
            });
            miOldestFirst = new ToolStripMenuItem("Plus anciens en haut", null, delegate
            {
                settings.OldestFirst = true;
                SaveDisplaySettings();
            });
            miType = new ToolStripMenuItem(TypeMenuText, null, delegate
            {
                if (AutoType.Busy) { AutoType.Cancel(); return; }
                StartTyping(ClipboardText(), 3000, true);
            });
            ToolStripMenuItem display = new ToolStripMenuItem("Affichage");
            display.DropDownItems.Add(miDetails);
            display.DropDownItems.Add(new ToolStripSeparator());
            display.DropDownItems.Add(miNewestFirst);
            display.DropDownItems.Add(miOldestFirst);

            ToolStripMenuItem keys = new ToolStripMenuItem("Clé de récupération et transfert");
            keys.DropDownItems.Add(miRecovery);
            keys.DropDownItems.Add(new ToolStripSeparator());
            keys.DropDownItems.Add(miExport);
            keys.DropDownItems.Add(miImport);

            m.Items.Add(miSearch);
            m.Items.Add(miWheel);
            m.Items.Add(miType);
            m.Items.Add(miPause);
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("Effacer l'historique (sauf épinglés)", null, delegate
            {
                if (Confirm("Supprimer tous les éléments non épinglés ?")) ClearUnpinned();
            });
            m.Items.Add("Tout effacer, épinglés compris…", null, delegate
            {
                if (Confirm("Supprimer TOUT l'historique, y compris les éléments épinglés ?")) ClearAll();
            });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add(display);
            m.Items.Add(keys);
            m.Items.Add(miAutoStart);
            m.Items.Add("Paramètres…", null, delegate { OpenSettings(); });
            m.Items.Add("Ouvrir le dossier des données", null, delegate
            {
                Process.Start("explorer.exe", "\"" + Settings.DataDir + "\"");
            });
            m.Items.Add(new ToolStripSeparator());
            m.Items.Add("À propos de " + Settings.AppName + "…", null, delegate { AboutDialog.Show(iconNormal); });
            m.Items.Add("Quitter", null, delegate { Quit(); });
            m.Opening += delegate
            {
                miAutoStart.Checked = IsAutoStart();
                miPause.Checked = paused;
                miType.Text = AutoType.Busy ? "Arrêter la saisie automatique en cours" : TypeMenuText;
                miDetails.Checked = settings.ShowDetails;
                miNewestFirst.Checked = !settings.OldestFirst;
                miOldestFirst.Checked = settings.OldestFirst;
                bool persist = settings.Persist && ring != null;
                miRecovery.Enabled = persist;
                miExport.Enabled = persist;
                miImport.Enabled = persist;
                miRecovery.Text = persist && ring.HasRecovery
                    ? "Remplacer la clé de récupération (ID " + ring.ShortId + ")…"
                    : "Créer une clé de récupération…";
            };
            return m;
        }

        private const string TypeMenuText = "Saisie automatique du presse-papiers (dans 3 s)…";

        private void ApplyInputSettings(bool notify)
        {
            List<string> failed = new List<string>();
            miWheel.ShortcutKeyDisplayString = RegisterGlobal(HkWheel, settings.Hotkey, failed);
            miSearch.ShortcutKeyDisplayString = RegisterGlobal(HkSearch, settings.SearchHotkey, failed);
            miType.ShortcutKeyDisplayString = RegisterGlobal(HkType, settings.AutoTypeHotkey, failed);
            if (settings.DoubleCtrl)
                miWheel.ShortcutKeyDisplayString = "Ctrl Ctrl" +
                    (miWheel.ShortcutKeyDisplayString.Length > 0 ? " / " + miWheel.ShortcutKeyDisplayString : "");
            ctrlTap.Enabled = settings.DoubleCtrl && settingsForm == null && !AutoType.Busy;
            if (settingsForm != null) SuspendGlobalHotkeys();
            if (failed.Count > 0 && notify)
            {
                Balloon("Raccourci indisponible",
                    "« " + string.Join(" », « ", failed.ToArray()) + " » : invalide ou déjà utilisé par une autre application. " +
                    "Modifiez-le dans les paramètres.", ToolTipIcon.Warning);
            }
        }

        /// <summary>Pendant la saisie d'un raccourci dans les paramètres, les raccourcis globaux ne doivent pas l'intercepter.</summary>
        private void SuspendGlobalHotkeys()
        {
            msgWin.ClearHotkey(HkWheel);
            msgWin.ClearHotkey(HkSearch);
            msgWin.ClearHotkey(HkType);
            ctrlTap.Enabled = false;
        }

        private string RegisterGlobal(int id, string text, List<string> failed)
        {
            msgWin.ClearHotkey(id);
            if (string.IsNullOrEmpty(text)) return "";
            uint mods, vk;
            if (Settings.TryParseHotkey(text, out mods, out vk) && msgWin.SetHotkey(id, mods, vk, false)) return text;
            failed.Add(text);
            return "";
        }

        private void OnHotkey(int id)
        {
            switch (id)
            {
                case HkWheel: ToggleWheel(); break;
                case HkSearch: ToggleSearch(false); break;
                case HkType: TypeHotkeyPressed(); break;
                case HkEsc: CloseWheel(); break;
                case HkPaste: WheelPaste(); break;
                case HkUp: WheelMove(-1); break;
                case HkDown: WheelMove(1); break;
                case HkDelete: WheelDelete(); break;
                case HkClear: ClearUnpinned(); break;
                case HkPreviewOn: wheel.SetPreview(true); break;
                case HkPreviewOff: wheel.SetPreview(false); break;
            }
        }

        // ------------------------------------------------------------------ capture

        private void ReadClipboard()
        {
            readTimer.Stop();
            uint seq = Native.GetClipboardSequenceNumber();
            if (seq == ownSeq || seq == lastSeq) return;
            lastSeq = seq;
            ClipItem it = ClipIO.Read(settings);
            if (it != null) Add(it);
        }

        private void Add(ClipItem it)
        {
            ClipItem existing = items.Find(delegate(ClipItem x) { return x.Hash == it.Hash; });
            if (existing != null)
            {
                items.Remove(existing);
                existing.Created = it.Created;
                existing.Source = it.Source;
                items.Insert(0, existing);
            }
            else
            {
                items.Insert(0, it);
                Trim();
            }
            Changed();
            if (!paused)
            {
                tray.Icon = iconFlash;
                flashTimer.Stop();
                flashTimer.Start();
            }
        }

        private void Trim()
        {
            while (items.Count > settings.MaxItems)
            {
                int idx = items.FindLastIndex(delegate(ClipItem x) { return !x.Pinned; });
                if (idx < 0) break;
                items[idx].DisposeThumb();
                items.RemoveAt(idx);
            }
        }

        private void Purge()
        {
            if (settings.RetentionDays <= 0) return;
            DateTime cutoff = DateTime.UtcNow.AddDays(-settings.RetentionDays);
            int removed = items.RemoveAll(delegate(ClipItem x)
            {
                if (x.Pinned || x.Created >= cutoff) return false;
                x.DisposeThumb();
                return true;
            });
            if (removed > 0) Changed();
        }

        // ------------------------------------------------------------------ liste molette 

        private void ToggleWheel()
        {
            if (wheel.Visible) CloseWheel();
            else OpenWheel();
        }

        private void OpenWheel()
        {
            if (popup.Visible) popup.Hide();
            wheelAcc = 0;
            wheel.Open();
            hook.Start();
            msgWin.SetHotkey(HkEsc, 0, (uint)Keys.Escape, false);
            msgWin.SetHotkey(HkPaste, Native.MOD_CONTROL, (uint)Keys.Enter, false);
            msgWin.SetHotkey(HkUp, Native.MOD_CONTROL, (uint)Keys.Up, true);
            msgWin.SetHotkey(HkDown, Native.MOD_CONTROL, (uint)Keys.Down, true);
            msgWin.SetHotkey(HkDelete, Native.MOD_CONTROL, (uint)Keys.Delete, false);
            msgWin.SetHotkey(HkClear, Native.MOD_CONTROL | Native.MOD_SHIFT, (uint)Keys.Delete, false);
            msgWin.SetHotkey(HkPreviewOn, Native.MOD_CONTROL, (uint)Keys.Right, false);
            msgWin.SetHotkey(HkPreviewOff, Native.MOD_CONTROL, (uint)Keys.Left, false);
        }

        private void CloseWheel()
        {
            if (copyTimer.Enabled) FlushWheelCopy();
            hook.Stop();
            foreach (int id in new int[] { HkEsc, HkPaste, HkUp, HkDown, HkDelete, HkClear, HkPreviewOn, HkPreviewOff })
                msgWin.ClearHotkey(id);
            wheel.CloseList();
        }

        /// <summary>Appelé depuis le hook souris : doit rester très rapide (le travail est différé).</summary>
        private bool OnWheel(int delta, bool ctrl, bool shift)
        {
            if (!wheel.Visible) return false;
            if (ctrl)
            {
                if (!wheel.PreviewVisible) return false; // Ctrl+molette normal (zoom…) si pas d'aperçu
                wheel.BeginInvoke((MethodInvoker)delegate { wheel.ScrollPreview(delta); });
                return true;
            }
            int step = 120 * Math.Max(1, settings.WheelSpeed);
            wheelAcc += delta;
            int moves = 0;
            while (wheelAcc >= step) { wheelAcc -= step; moves--; }
            while (wheelAcc <= -step) { wheelAcc += step; moves++; }
            if (moves != 0) wheel.BeginInvoke((MethodInvoker)delegate { WheelMove(moves); });
            return true;
        }

        private void OnMiddleClick(bool ctrl, bool shift)
        {
            if (!wheel.Visible) return;
            wheel.BeginInvoke((MethodInvoker)delegate
            {
                if (ctrl && shift) ClearUnpinned();
                else if (ctrl) WheelDelete();
                else if (shift) WheelTogglePin();
                else CloseWheel();
            });
        }

        private void WheelMove(int delta)
        {
            if (!wheel.Visible) return;
            wheel.MoveBy(delta);
            WheelSelectionChanged();
        }

        /// <summary>La sélection a changé : l'élément sera placé dans le presse-papiers 150 ms plus tard.</summary>
        public void WheelSelectionChanged()
        {
            copyTimer.Stop();
            copyTimer.Start();
        }

        private void FlushWheelCopy()
        {
            copyTimer.Stop();
            ClipItem it = wheel.Selected;
            if (it != null) CopyQuiet(it);
        }

        private void WheelPaste()
        {
            ClipItem it = wheel.Selected;
            if (it == null) return;
            copyTimer.Stop();
            if (!CopyQuiet(it)) return;
            pasteTimer.Stop();
            pasteTimer.Start();
        }

        private void WheelDelete()
        {
            ClipItem it = wheel.Selected;
            if (it == null) return;
            if (it.Pinned) { SystemSounds.Beep.Play(); return; }
            Delete(it);
        }

        private void WheelTogglePin()
        {
            ClipItem it = wheel.Selected;
            if (it == null) return;
            TogglePin(it);
        }

        /// <summary>Met l'élément dans le presse-papiers sans le remonter en tête de liste (navigation molette).</summary>
        private bool CopyQuiet(ClipItem item)
        {
            if (!ClipIO.Write(item)) return false;
            ownSeq = Native.GetClipboardSequenceNumber();
            lastSeq = ownSeq;
            return true;
        }

        // ------------------------------------------------------------------ actions (appelées par les fenêtres)

        public void Use(ClipItem item, bool paste)
        {
            if (!ClipIO.Write(item))
            {
                Balloon("Presse-papiers occupé", "Une autre application bloque le presse-papiers. Réessayez.", ToolTipIcon.Warning);
                return;
            }
            ownSeq = Native.GetClipboardSequenceNumber();
            lastSeq = ownSeq;
            items.Remove(item);
            item.Created = DateTime.UtcNow;
            items.Insert(0, item);
            Changed();
            popup.Hide();
            if (paste && settings.PasteOnSelect && pasteTarget != IntPtr.Zero && Native.IsWindow(pasteTarget))
            {
                Native.SetForegroundWindow(pasteTarget);
                pasteTimer.Stop();
                pasteTimer.Start();
            }
        }

        public void TogglePin(ClipItem item)
        {
            item.Pinned = !item.Pinned;
            Changed();
        }

        public void Delete(ClipItem item)
        {
            if (item.Pinned) return;
            item.DisposeThumb();
            items.Remove(item);
            Changed();
        }

        public void ClearUnpinned()
        {
            items.RemoveAll(delegate(ClipItem x)
            {
                if (x.Pinned) return false;
                x.DisposeThumb();
                return true;
            });
            Changed();
            SaveNow();
        }

        private void ClearAll()
        {
            foreach (ClipItem x in items) x.DisposeThumb();
            items.Clear();
            Changed();
            SaveNow();
        }

        private void Changed()
        {
            dirty = true;
            if (settings.Persist && saveTimer != null)
            {
                saveTimer.Stop();
                saveTimer.Start();
            }
            if (popup != null && popup.Visible) popup.RefreshList();
            if (wheel != null && wheel.Visible) wheel.ItemsChanged(wheel.Selected);
        }

        private void ToggleSearch(bool fromTray)
        {
            if (popup.Visible) { popup.Hide(); return; }
            // Un clic sur l'icône désactive d'abord la fenêtre (qui se masque) : ne pas la rouvrir aussitôt.
            if (fromTray && unchecked(Environment.TickCount - popup.LastAutoHide) < 400) return;
            if (wheel.Visible) CloseWheel();
            // Depuis l'icône, la fenêtre « précédente » est la barre des tâches : Entrée copie sans coller.
            pasteTarget = fromTray ? IntPtr.Zero : Native.GetForegroundWindow();
            popup.ShowNear(Cursor.Position);
        }

        private void SetPaused(bool value)
        {
            paused = value;
            tray.Icon = paused ? iconPaused : iconNormal;
            UpdateTrayText();
            if (!paused) lastSeq = Native.GetClipboardSequenceNumber(); // ignore ce qui a été copié pendant la pause
        }

        // ------------------------------------------------------------------ persistance et clés

        private string LoadDb()
        {
            string db = Settings.DbPath;
            if (!File.Exists(db))
            {
                ring = KeyRing.CreateNew();
                return null;
            }
            try
            {
                KeyRing r;
                items.AddRange(SecureStore.Load(db, null, out r));
                ring = r;
                if (r.NeedsSave) { r.NeedsSave = false; dirty = true; }
                return null;
            }
            catch (RecoveryNeededException ex)
            {
                List<ClipItem> loaded = null;
                KeyRing recovered = null;
                bool ok = RecoveryDialogs.AskCode(
                    "Votre session Windows ne peut plus ouvrir l'historique chiffré (nouveau profil, nouveau poste, " +
                    "mot de passe réinitialisé…). Saisissez la clé de récupération pour le retrouver.",
                    ex.Ring.ShortId,
                    delegate(string code)
                    {
                        KeyRing r2;
                        loaded = SecureStore.Load(db, code, out r2);
                        recovered = r2;
                        return null;
                    });
                if (ok && loaded != null)
                {
                    items.AddRange(loaded);
                    ring = recovered;   // clé ré-enveloppée pour cette session
                    ring.NeedsSave = false;
                    dirty = true;       // enregistré à la fin du démarrage
                    return null;
                }
                return SetAside(db, "Historique non déverrouillé", true);
            }
            catch (Exception ex)
            {
                bool restorable = false;
                try { restorable = SecureStore.ReadRing(db).HasRecovery; } catch (Exception) { }
                return SetAside(db, ex.Message, restorable);
            }
        }

        private string SetAside(string db, string reason, bool restorable)
        {
            string bad = db + ".illisible-" + DateTime.Now.ToString("yyyyMMdd-HHmmss");
            try { File.Move(db, bad); } catch (Exception) { }
            ring = KeyRing.CreateNew();
            return reason + ". L'ancien historique a été mis de côté (" + Path.GetFileName(bad) + ")" +
                   (restorable
                       ? " : il reste restaurable avec sa clé de récupération (menu > Clé de récupération et transfert > Importer un historique…)."
                       : ".");
        }

        private void DeleteDb()
        {
            try
            {
                if (File.Exists(Settings.DbPath)) File.Delete(Settings.DbPath);
            }
            catch (Exception) { }
        }

        private void SaveNow()
        {
            saveTimer.Stop();
            if (!settings.Persist || !dirty || ring == null) return;
            try
            {
                SecureStore.Save(Settings.DbPath, items, ring);
                dirty = false;
            }
            catch (Exception ex)
            {
                Balloon("Enregistrement impossible", ex.Message, ToolTipIcon.Error);
            }
        }

        private void CreateRecoveryKey()
        {
            if (!settings.Persist || ring == null) return;
            if (ring.HasRecovery && MessageBox.Show(
                    "Une clé de récupération existe déjà (ID " + ring.ShortId + ").\r\n\r\n" +
                    "La remplacer ? L'ancienne clé ne pourra plus ouvrir l'historique actuel " +
                    "(elle reste valable pour les anciennes copies/sauvegardes du fichier).",
                    Settings.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2)
                != DialogResult.Yes) return;

            byte[] previous = ring.Recovery;
            string code;
            try { code = ring.CreateRecovery(); }
            catch (CryptographicException ex)
            {
                MessageBox.Show("Impossible de créer la clé : " + ex.Message, Settings.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            bool confirmed = RecoveryDialogs.ShowNewKey(code, ring.ShortId);
            code = null;
            if (!confirmed)
            {
                ring.Recovery = previous;
                return;
            }
            dirty = true;
            SaveNow();
            if (!dirty) Balloon("Clé de récupération active", "Identifiant " + ring.ShortId + ".", ToolTipIcon.Info);
        }

        /// <summary>
        /// Exporte l'historique (même format chiffré) vers un fichier choisi par l'utilisateur, pour un changement de poste.
        /// Sur un autre poste ou un autre compte, le fichier ne s'ouvre qu'avec la clé de récupération.
        /// </summary>
        private void ExportHistory()
        {
            if (!settings.Persist || ring == null) return;
            if (!ring.HasRecovery)
            {
                DialogResult r = MessageBox.Show(
                    "Cet historique n'a pas de clé de récupération : le fichier exporté ne pourra être ouvert " +
                    "que par cette session Windows, sur ce poste.\r\n\r\n" +
                    "Créer une clé de récupération maintenant (recommandé pour un changement de poste) ?",
                    Settings.AppName, MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question);
                if (r == DialogResult.Cancel) return;
                if (r == DialogResult.Yes)
                {
                    CreateRecoveryKey();
                    if (!ring.HasRecovery) return;
                }
            }
            string path;
            using (SaveFileDialog dlg = new SaveFileDialog())
            {
                dlg.Title = "Exporter l'historique " + Settings.AppName;
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                dlg.FileName = Settings.AppName + "-" + DateTime.Now.ToString("yyyy-MM-dd") + ".ckdb";
                dlg.Filter = "Historique " + Settings.AppName + " (*.ckdb)|*.ckdb";
                dlg.OverwritePrompt = true;
                if (dlg.ShowDialog() != DialogResult.OK) return;
                path = dlg.FileName;
            }
            if (string.Equals(Path.GetFullPath(path), Path.GetFullPath(Settings.DbPath), StringComparison.OrdinalIgnoreCase))
            {
                MessageBox.Show("Choisissez un autre emplacement que l'historique en cours.", Settings.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }
            try
            {
                SecureStore.Save(path, items, ring);
                MessageBox.Show(items.Count + " élément(s) exporté(s), chiffré(s), dans :\r\n" + path +
                    (ring.HasRecovery ? "\r\n\r\nSur le nouveau poste : menu > Clé de récupération et transfert > " +
                        "Importer un historique…, avec la clé de récupération (ID " + ring.ShortId + ")." : ""),
                    Settings.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                MessageBox.Show("Export impossible : " + ex.Message, Settings.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
            }
        }

        /// <summary>Importe manuellement un historique .ckdb (autre poste, ancien profil, fichier mis de côté…) et fusionne son contenu.</summary>
        private void ImportHistory()
        {
            string path;
            using (OpenFileDialog dlg = new OpenFileDialog())
            {
                dlg.Title = "Historique " + Settings.AppName + " à importer";
                dlg.InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments);
                dlg.Filter = "Historique CKeeper|*.ckdb;*.ckdb.illisible-*|Tous les fichiers (*.*)|*.*";
                if (dlg.ShowDialog() != DialogResult.OK) return;
                path = dlg.FileName;
            }

            List<ClipItem> loaded = null;
            try
            {
                KeyRing r;
                loaded = SecureStore.Load(path, null, out r); // même session Windows : pas besoin de code
            }
            catch (RecoveryNeededException ex)
            {
                RecoveryDialogs.AskCode("Saisissez la clé de récupération de cet historique.", ex.Ring.ShortId,
                    delegate(string code)
                    {
                        KeyRing r2;
                        loaded = SecureStore.Load(path, code, out r2);
                        return null;
                    });
            }
            catch (Exception ex)
            {
                MessageBox.Show("Ouverture impossible : " + ex.Message, Settings.AppName, MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }
            if (loaded == null) return;

            int added = 0;
            foreach (ClipItem it in loaded)
            {
                string h = it.Hash;
                if (items.Exists(delegate(ClipItem x) { return x.Hash == h; })) continue;
                items.Add(it);
                added++;
            }
            items.Sort(delegate(ClipItem a, ClipItem b) { return b.Created.CompareTo(a.Created); });
            Trim();
            Changed();
            SaveNow();
            MessageBox.Show(added + " élément(s) importé(s) sur " + loaded.Count + ".", Settings.AppName,
                MessageBoxButtons.OK, MessageBoxIcon.Information);
        }

        // ------------------------------------------------------------------ divers

        // ------------------------------------------------------------------ saisie automatique

        /// <summary>
        /// Raccourci de saisie automatique : saisit l'élément choisi si la liste molette est ouverte, sinon le presse-papiers,
        /// dans la fenêtre active. Rappuyer pendant la saisie l'arrête.
        /// </summary>
        private void TypeHotkeyPressed()
        {
            if (AutoType.Busy) { AutoType.Cancel(); return; }
            string text;
            if (wheel.Visible)
            {
                ClipItem it = wheel.Selected;
                CloseWheel();
                text = TextToType(it);
            }
            else
            {
                if (popup.Visible) popup.Hide();
                text = ClipboardText();
            }
            StartTyping(text, 0, false);
        }

        /// <summary>Appelé par la fenêtre de recherche (Ctrl+Entrée) : saisit l'élément dans la fenêtre précédente.</summary>
        public void TypeItem(ClipItem item)
        {
            if (AutoType.Busy) return;
            popup.Hide();
            string text = TextToType(item);
            if (pasteTarget != IntPtr.Zero && Native.IsWindow(pasteTarget))
            {
                Native.SetForegroundWindow(pasteTarget);
                StartTyping(text, 0, false);
            }
            else
            {
                StartTyping(text, 3000, true); // ouverte depuis l'icône : laisser le temps de cliquer dans la fenêtre cible
            }
        }

        private static string TextToType(ClipItem it)
        {
            if (it == null || it.Kind == ClipKind.Image) return null;
            return it.Text;
        }

        private static string ClipboardText()
        {
            try
            {
                if (Clipboard.ContainsText(TextDataFormat.UnicodeText)) return Clipboard.GetText(TextDataFormat.UnicodeText);
                if (Clipboard.ContainsFileDropList())
                {
                    string[] files = new string[Clipboard.GetFileDropList().Count];
                    Clipboard.GetFileDropList().CopyTo(files, 0);
                    return string.Join("\n", files);
                }
            }
            catch (System.Runtime.InteropServices.ExternalException) { }
            return null;
        }

        private void StartTyping(string text, int startDelayMs, bool announce)
        {
            if (string.IsNullOrEmpty(text))
            {
                Balloon("Rien à saisir", "Le presse-papiers (ou l'élément choisi) ne contient pas de texte.", ToolTipIcon.Info);
                return;
            }
            if (text.Length > settings.AutoTypeMaxChars)
            {
                Balloon("Texte trop long", text.Length + " caractères : la limite est de " + settings.AutoTypeMaxChars +
                    " (Paramètres > Saisie automatique).", ToolTipIcon.Warning);
                return;
            }
            bool tapWasOn = ctrlTap.Enabled;
            ctrlTap.Enabled = false; // la saisie envoie Ctrl (AltGr) : ne pas déclencher le double Ctrl
            tray.Icon = iconFlash;
            tray.Text = Settings.AppName + " - saisie en cours (Échap pour arrêter)";
            bool started = AutoType.Start(text, settings, startDelayMs, delegate(string result)
            {
                ctrlTap.Enabled = settings.DoubleCtrl && settingsForm == null;
                tray.Icon = paused ? iconPaused : iconNormal;
                UpdateTrayText();
                if (result != null) Balloon("Saisie automatique", result, ToolTipIcon.Warning);
            });
            if (!started)
            {
                ctrlTap.Enabled = tapWasOn;
                tray.Icon = paused ? iconPaused : iconNormal;
                UpdateTrayText();
                return;
            }
            if (announce)
                Balloon("Saisie automatique dans " + (startDelayMs / 1000) + " s",
                    "Cliquez dans la fenêtre à l'endroit où saisir le texte. " + text.Length + " caractère(s).", ToolTipIcon.Info);
        }

        /// <summary>Enregistre les options d'affichage dans le .ini et rafraîchit les listes ouvertes.</summary>
        private void SaveDisplaySettings()
        {
            try { settings.Save(); }
            catch (Exception ex) { Balloon("Paramètres non enregistrés", ex.Message, ToolTipIcon.Warning); }
            if (popup.Visible) popup.Hide();
            if (wheel.Visible) wheel.ItemsChanged(wheel.Selected);
        }

        private void UpdateTrayText()
        {
            tray.Text = paused ? Settings.AppName + " - capture en pause" : Settings.AppName;
        }

        private void OpenSettings()
        {
            if (settingsForm != null)
            {
                settingsForm.WindowState = FormWindowState.Normal;
                settingsForm.Activate();
                return;
            }
            if (wheel.Visible) CloseWheel();
            if (popup.Visible) popup.Hide();
            bool autoStart = false;
            try { autoStart = IsAutoStart(); } catch (Exception) { }
            settingsForm = new SettingsForm(settings, autoStart, SetAutoStart, ApplySettings, iconNormal);
            SuspendGlobalHotkeys();
            settingsForm.FormClosed += delegate
            {
                settingsForm = null;
                ApplyInputSettings(false);   // réactive les raccourcis globaux
            };
            settingsForm.Show();
            settingsForm.Activate();
        }

        /// <summary>Enregistre les nouveaux paramètres (fichier .ini) et les applique immédiatement.</summary>
        private bool ApplySettings(Settings s)
        {
            try { s.Save(); }
            catch (Exception ex)
            {
                MessageBox.Show("Enregistrement des paramètres impossible : " + ex.Message, Settings.AppName,
                    MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            if (wheel.Visible) CloseWheel();
            if (popup.Visible) popup.Hide();
            bool wasPersist = settings.Persist;
            settings = s;
            ApplyInputSettings(true);
            if (!settings.Persist) DeleteDb();
            else
            {
                if (ring == null) ring = KeyRing.CreateNew();
                if (!wasPersist) dirty = true;   // réactivé : enregistrer l'historique en mémoire
            }
            Trim();
            Purge();
            Changed();
            return true;
        }

        private static bool IsAutoStart()
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
            {
                return k != null && k.GetValue(RunValue) != null;
            }
        }

        private static void SetAutoStart(bool on)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(RunValue, "\"" + Application.ExecutablePath + "\"");
                else k.DeleteValue(RunValue, false);
            }
        }

        private static bool Confirm(string text)
        {
            return MessageBox.Show(text, Settings.AppName, MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2) == DialogResult.Yes;
        }

        private void Balloon(string title, string text, ToolTipIcon icon)
        {
            balloonAction = null;
            if (tray != null && tray.Visible) tray.ShowBalloonTip(6000, title, text, icon);
        }

        private void Quit()
        {
            if (settingsForm != null) settingsForm.Close();
            if (wheel.Visible) CloseWheel();
            AutoType.Cancel();
            SaveNow();
            tray.Visible = false;
            ExitThread();
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e)
        {
            try { SaveNow(); } catch (Exception) { }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                SystemEvents.SessionEnding -= OnSessionEnding;
                if (hook != null) hook.Dispose();
                if (ctrlTap != null) ctrlTap.Dispose();
                foreach (WinTimer t in new WinTimer[] { readTimer, saveTimer, purgeTimer, flashTimer, pasteTimer, copyTimer })
                    if (t != null) t.Dispose();
                if (msgWin != null) msgWin.Dispose();
                if (tray != null) tray.Dispose();
                if (popup != null) popup.Dispose();
                if (wheel != null) wheel.Dispose();
                foreach (ClipItem x in items) x.DisposeThumb();
                iconNormal.Dispose();
                iconPaused.Dispose();
                iconFlash.Dispose();
            }
            base.Dispose(disposing);
        }
    }
}
