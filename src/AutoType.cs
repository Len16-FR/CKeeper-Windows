// CKeeper - saisie automatique
//
// Saisit un texte caractère par caractère dans la fenêtre active, pour les applications
// où le collage n'est pas disponible.
//
// Les caractères sont envoyés sous forme de codes de balayage (comme un clavier physique),
// ce qui assure la meilleure compatibilité avec les applications qui lisent le clavier directement.
//
// Deux dispositions possibles pour convertir caractère -> touche :
//   Local : disposition du poste (AZERTY, QWERTZ…), cas général ;
//   US    : QWERTY US, quand l'application cible attend un clavier US quelle que soit la disposition du poste.
//
// Sécurité : la saisie s'arrête si la fenêtre au premier plan change (pour ne jamais saisir un texte
// au mauvais endroit), sur Échap, ou si on rappuie sur le raccourci.
using System;
using System.Collections.Generic;
using System.Text;
using System.Threading;

namespace CKeeper
{
    internal static class AutoType
    {
        private const ushort ScShift = 0x2A, ScCtrl = 0x1D, ScAlt = 0x38, ScEnter = 0x1C, ScTab = 0x0F, ScSpace = 0x39;
        private const int ModShift = 1, ModCtrl = 2, ModAlt = 4;

        private struct Stroke
        {
            public bool Unicode;     // repli : caractère Unicode (moins compatible)
            public char Char;
            public ushort Scan;
            public bool Extended;
            public int Mods;         // ModShift | ModCtrl | ModAlt ; Ctrl+Alt = AltGr
            public bool DeadKey;     // touche morte (^, ¨, `…) : suivie d'un espace pour sortir le caractère
        }

        private static volatile bool busy;
        private static volatile bool cancel;

        public static bool Busy { get { return busy; } }

        public static void Cancel() { cancel = true; }

        /// <summary>
        /// Lance la saisie en arrière-plan. done(message) est appelé sur le thread de l'interface :
        /// message null = tout a été saisi, sinon la raison de l'arrêt ou un avertissement.
        /// </summary>
        public static bool Start(string text, Settings s, int startDelayMs, Action<string> done)
        {
            if (busy) return false;
            text = (text ?? "").Replace("\r\n", "\n").Replace('\r', '\n');
            bool us = string.Equals((s.AutoTypeLayout ?? "").Trim(), "US", StringComparison.OrdinalIgnoreCase);
            int delay = s.AutoTypeDelayMs;
            busy = true;
            cancel = false;
            SynchronizationContext ui = SynchronizationContext.Current;

            Thread t = new Thread(delegate()
            {
                string result;
                try { result = Run(text, us, delay, startDelayMs); }
                catch (Exception ex) { result = "Saisie interrompue : " + ex.Message; }
                // « busy » est libéré sur le thread de l'interface, juste avant done(),
                // pour qu'aucune nouvelle saisie ne démarre avant la remise en état de l'interface.
                bool posted = false;
                if (ui != null)
                {
                    try
                    {
                        ui.Post(delegate
                        {
                            busy = false;
                            if (done != null) done(result);
                        }, null);
                        posted = true;
                    }
                    catch (Exception) { }
                }
                if (!posted)
                {
                    busy = false;
                    if (done != null) done(result);
                }
            });
            t.IsBackground = true;
            t.Name = "CKeeper.AutoType";
            t.Start();
            return true;
        }

        private static string Run(string text, bool us, int delay, int startDelayMs)
        {
            // 1. Délai éventuel (lancement depuis le menu : le temps de cliquer dans la fenêtre cible)
            if (!Wait(startDelayMs)) return "Saisie annulée.";

            // 2. Attendre que l'utilisateur ait relâché Ctrl/Alt/Maj/Win du raccourci,
            //    sinon la fenêtre cible recevrait Ctrl+lettre, Alt+lettre…
            int waited = 0;
            while (ModifierDown())
            {
                if (cancel) return "Saisie annulée.";
                if (waited > 5000) return "Saisie annulée : relâchez les touches Ctrl / Alt / Maj.";
                Thread.Sleep(20);
                waited += 20;
            }
            if (!Wait(150)) return "Saisie annulée.";

            // 3. Fenêtre cible = celle au premier plan à cet instant
            IntPtr target = Native.GetForegroundWindow();
            IntPtr hkl = Native.LayoutOf(target);
            int skipped;
            List<Stroke> plan = Plan(text, us, hkl, out skipped);

            int typed = 0;
            foreach (Stroke st in plan)
            {
                if (cancel) return "Saisie arrêtée (" + typed + " / " + plan.Count + " touches).";
                if (Native.IsDown(0x1B)) return "Saisie arrêtée par Échap (" + typed + " / " + plan.Count + " touches).";
                if (Native.GetForegroundWindow() != target)
                    return "Saisie arrêtée : la fenêtre active a changé (" + typed + " / " + plan.Count + " touches).";
                Send(st, delay);
                typed++;
                if (delay > 0) Thread.Sleep(delay);
            }
            if (skipped > 0)
                return skipped + " caractère(s) absent(s) du clavier US n'ont pas été saisis (accents…). " +
                       "Choisissez la disposition « du poste » dans les paramètres si la cible utilise le même clavier.";
            return null;
        }

        private static bool Wait(int ms)
        {
            while (ms > 0)
            {
                if (cancel) return false;
                int step = Math.Min(ms, 50);
                Thread.Sleep(step);
                ms -= step;
            }
            return !cancel;
        }

        private static bool ModifierDown()
        {
            return Native.IsDown(0x10) || Native.IsDown(0x11) || Native.IsDown(0x12) ||
                   Native.IsDown(0x5B) || Native.IsDown(0x5C);
        }

        // ------------------------------------------------------------------ conversion texte -> touches

        private static List<Stroke> Plan(string text, bool us, IntPtr hkl, out int skipped)
        {
            List<Stroke> plan = new List<Stroke>(text.Length);
            skipped = 0;
            foreach (char c in text)
            {
                Stroke st = new Stroke();
                if (c == '\n') { st.Scan = ScEnter; plan.Add(st); continue; }
                if (c == '\t') { st.Scan = ScTab; plan.Add(st); continue; }
                if (char.IsControl(c)) continue;

                bool ok = us ? MapUs(c, ref st) : MapLocal(c, hkl, ref st);
                if (ok) { plan.Add(st); continue; }
                if (us) { skipped++; continue; }
                st.Unicode = true;   // caractère introuvable sur la disposition locale
                st.Char = c;
                plan.Add(st);
            }
            return plan;
        }

        private static bool MapLocal(char c, IntPtr hkl, ref Stroke st)
        {
            short r = Native.VkKeyScanEx(c, hkl);
            if (r == -1) return false;
            uint vk = (uint)(r & 0xFF);
            int mods = (r >> 8) & 0xFF;
            if ((mods & ~7) != 0) return false;   // états exotiques (kana…) : repli Unicode
            uint sc = Native.MapVirtualKeyEx(vk, 4 /* MAPVK_VK_TO_VSC_EX */, hkl);
            if (sc == 0) sc = Native.MapVirtualKeyEx(vk, 0 /* MAPVK_VK_TO_VSC */, hkl);
            if (sc == 0) return false;
            st.Scan = (ushort)(sc & 0xFF);
            st.Extended = (sc >> 8) == 0xE0 || (sc >> 8) == 0xE1;
            st.Mods = mods;
            st.DeadKey = IsDeadKey(vk, sc & 0xFF, mods, hkl);
            return true;
        }

        /// <summary>Touche morte AVEC les modificateurs réels (ex. AZERTY : AltGr+2 = ~ et AltGr+7 = ` sont morts).</summary>
        private static bool IsDeadKey(uint vk, uint sc, int mods, IntPtr hkl)
        {
            byte[] state = new byte[256];
            if ((mods & ModShift) != 0) state[0x10] = 0x80;
            if ((mods & ModCtrl) != 0) { state[0x11] = 0x80; state[0xA2] = 0x80; }
            if ((mods & ModAlt) != 0) { state[0x12] = 0x80; state[0xA5] = 0x80; }
            state[vk & 0xFF] = 0x80;
            StringBuilder buf = new StringBuilder(8);
            int r = Native.ToUnicodeEx(vk, sc, state, buf, buf.Capacity, 0, hkl);
            if (r < 0)
            {
                // Vide le tampon « touche morte » de ce thread (thread de saisie, sans incidence ailleurs)
                byte[] empty = new byte[256];
                empty[0x20] = 0x80;
                Native.ToUnicodeEx(0x20, 0x39, empty, buf, buf.Capacity, 0, hkl);
                return true;
            }
            return false;
        }

        // QWERTY US : caractères sans Maj puis avec Maj, dans l'ordre des scancodes indiqués.
        private static readonly string[] UsRows = new string[]
        {
            "1234567890-=", "!@#$%^&*()_+",   // 0x02..0x0D
            "qwertyuiop[]", "QWERTYUIOP{}",   // 0x10..0x1B
            "asdfghjkl;'`", "ASDFGHJKL:\"~",  // 0x1E..0x29
            "\\zxcvbnm,./", "|ZXCVBNM<>?"     // 0x2B..0x35
        };
        private static readonly ushort[] UsFirstScan = new ushort[] { 0x02, 0x10, 0x1E, 0x2B };

        private static bool MapUs(char c, ref Stroke st)
        {
            if (c == ' ') { st.Scan = ScSpace; return true; }
            for (int row = 0; row < 4; row++)
            {
                for (int shift = 0; shift < 2; shift++)
                {
                    int i = UsRows[row * 2 + shift].IndexOf(c);
                    if (i >= 0)
                    {
                        st.Scan = (ushort)(UsFirstScan[row] + i);
                        st.Mods = shift == 1 ? ModShift : 0;
                        return true;
                    }
                }
            }
            return false;
        }

        // ------------------------------------------------------------------ envoi

        private static void Send(Stroke st, int delay)
        {
            if (st.Unicode)
            {
                Native.SendUnicodeChar(st.Char);
                return;
            }
            int gap = Math.Max(1, Math.Min(delay / 2, 10));
            bool altGr = (st.Mods & ModCtrl) != 0 && (st.Mods & ModAlt) != 0;
            List<KeyValuePair<ushort, bool>> mods = new List<KeyValuePair<ushort, bool>>();
            if ((st.Mods & ModShift) != 0) mods.Add(new KeyValuePair<ushort, bool>(ScShift, false));
            if (altGr)
            {
                mods.Add(new KeyValuePair<ushort, bool>(ScCtrl, false));
                mods.Add(new KeyValuePair<ushort, bool>(ScAlt, true));   // Alt droit = AltGr
            }
            else
            {
                if ((st.Mods & ModCtrl) != 0) mods.Add(new KeyValuePair<ushort, bool>(ScCtrl, false));
                if ((st.Mods & ModAlt) != 0) mods.Add(new KeyValuePair<ushort, bool>(ScAlt, false));
            }
            try
            {
                foreach (KeyValuePair<ushort, bool> m in mods) { Native.SendScan(m.Key, m.Value, false); Thread.Sleep(gap); }
                Native.SendScan(st.Scan, st.Extended, false);
                Thread.Sleep(gap);
                Native.SendScan(st.Scan, st.Extended, true);
            }
            finally
            {
                // Toujours relâcher les modificateurs, même en cas d'erreur
                for (int i = mods.Count - 1; i >= 0; i--) { Thread.Sleep(gap); Native.SendScan(mods[i].Key, mods[i].Value, true); }
            }
            if (st.DeadKey)
            {
                Thread.Sleep(gap);
                Native.SendScan(ScSpace, false, false);
                Thread.Sleep(gap);
                Native.SendScan(ScSpace, false, true);
            }
        }
    }
}
