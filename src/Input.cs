// CKeeper - entrées « à l'ancienne » : molette globale et double appui sur Ctrl
using System;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace CKeeper
{
    /// <summary>
    /// Hook souris bas niveau, actif SEULEMENT pendant que la liste molette est affichée.
    /// La molette et le clic molette sont interceptés (ils n'atteignent pas l'application dessous) ;
    /// les clics gauche/droit et les déplacements passent normalement.
    /// </summary>
    internal sealed class WheelHook : IDisposable
    {
        private readonly Native.LowLevelProc proc; // référence conservée : évite la collecte du délégué
        private IntPtr hook;

        /// <summary>delta (+120 = vers le haut), ctrl, shift. Renvoie true pour intercepter l'événement.</summary>
        public Func<int, bool, bool, bool> Wheel;
        /// <summary>ctrl, shift (au relâchement du bouton du milieu).</summary>
        public Action<bool, bool> MiddleClick;

        public WheelHook()
        {
            proc = Callback;
        }

        public bool Active { get { return hook != IntPtr.Zero; } }

        public void Start()
        {
            if (hook != IntPtr.Zero) return;
            hook = Native.SetWindowsHookEx(Native.WH_MOUSE_LL, proc, Native.GetModuleHandle(null), 0);
        }

        public void Stop()
        {
            if (hook == IntPtr.Zero) return;
            Native.UnhookWindowsHookEx(hook);
            hook = IntPtr.Zero;
        }

        private IntPtr Callback(int nCode, IntPtr wParam, IntPtr lParam)
        {
            if (nCode >= 0)
            {
                try
                {
                    int msg = wParam.ToInt32();
                    if (msg == Native.WM_MOUSEWHEEL || msg == Native.WM_MBUTTONDOWN || msg == Native.WM_MBUTTONUP)
                    {
                        bool ctrl = Native.IsDown(Native.VK_CONTROL);
                        bool shift = Native.IsDown(Native.VK_SHIFT);
                        if (msg == Native.WM_MOUSEWHEEL)
                        {
                            Native.MSLLHOOKSTRUCT d = (Native.MSLLHOOKSTRUCT)Marshal.PtrToStructure(lParam, typeof(Native.MSLLHOOKSTRUCT));
                            int delta = (short)((d.mouseData >> 16) & 0xFFFF);
                            Func<int, bool, bool, bool> w = Wheel;
                            if (w != null && w(delta, ctrl, shift)) return new IntPtr(1);
                        }
                        else
                        {
                            if (msg == Native.WM_MBUTTONUP)
                            {
                                Action<bool, bool> m = MiddleClick;
                                if (m != null) m(ctrl, shift);
                            }
                            return new IntPtr(1);
                        }
                    }
                }
                catch (Exception) { }
            }
            return Native.CallNextHookEx(hook, nCode, wParam, lParam);
        }

        public void Dispose() { Stop(); }
    }

    /// <summary>
    /// Détecte un double appui « seul » sur Ctrl, sans hook clavier et sans lire l'état des autres touches.
    /// Toutes les 30 ms : GetLastInputInfo (horodatage de la dernière entrée, comme un détecteur d'inactivité).
    /// Tant qu'aucune entrée n'a eu lieu, rien d'autre n'est lu. Sinon, seul l'état de Ctrl est consulté.
    /// Une entrée survenue pendant l'appui ou entre les deux appuis, sans déplacement du pointeur,
    /// est forcément une autre touche, la molette ou un clic (Ctrl+C, Ctrl+V, Ctrl+molette…) : ce n'est pas un « tap ».
    /// Aucune touche n'est identifiée ni mémorisée.
    /// </summary>
    internal sealed class CtrlDoubleTap : IDisposable
    {
        private const int MaxPressMs = 350;   // durée max. d'un « tap »
        private const int MaxGapMs = 450;     // délai max. entre les deux taps
        private readonly Timer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private bool wasDown, polluted;
        private long downAt, lastTapAt = -1;
        private uint lastInput;
        private Point lastCursor;

        public event EventHandler DoubleTap;

        public CtrlDoubleTap()
        {
            timer = new Timer();
            timer.Interval = 30;
            timer.Tick += Tick;
        }

        public bool Enabled
        {
            get { return timer.Enabled; }
            set
            {
                wasDown = false;
                lastTapAt = -1;
                lastInput = Native.LastInputTick();
                lastCursor = Cursor.Position;
                timer.Enabled = value;
            }
        }

        private void Tick(object sender, EventArgs e)
        {
            long now = clock.ElapsedMilliseconds;
            if (lastTapAt >= 0 && now - lastTapAt > MaxGapMs) lastTapAt = -1;

            uint input = Native.LastInputTick();
            bool newInput = input != lastInput;
            // Aucune entrée depuis le dernier passage : l'état de Ctrl n'a pas pu changer.
            // (Pendant un appui, Ctrl est relu à chaque passage pour ne jamais rater le relâchement.)
            if (!newInput && !wasDown) return;
            lastInput = input;

            bool down = Native.IsDown(Native.VK_CONTROL);
            bool other = false;
            if (newInput)
            {
                Point cursor = Cursor.Position;
                // Entrée sans déplacement du pointeur (ou bouton de souris enfoncé) : autre touche, molette ou clic.
                other = cursor == lastCursor || Native.MouseButtonDown();
                lastCursor = cursor;
            }

            if (down && !wasDown)
            {
                downAt = now;
                polluted = false;
            }
            else if (down)
            {
                if (other) polluted = true;
            }
            else if (wasDown)
            {
                bool tap = !polluted && now - downAt <= MaxPressMs;
                if (!tap) lastTapAt = -1;
                else if (lastTapAt >= 0)
                {
                    lastTapAt = -1;
                    EventHandler h = DoubleTap;
                    if (h != null) h(this, EventArgs.Empty);
                }
                else lastTapAt = now;
            }
            else if (other)
            {
                lastTapAt = -1;   // autre entrée entre les deux taps
            }
            wasDown = down;
        }

        public void Dispose() { timer.Dispose(); }
    }
}
