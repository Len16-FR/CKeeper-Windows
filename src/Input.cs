// CKeeper - entrées « à l'ancienne » : molette globale et double appui sur Ctrl
using System;
using System.Diagnostics;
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
    /// Détecte un double appui « seul » sur Ctrl (sans hook clavier).
    /// Pas de hook clavier : lecture de l'état de la touche Ctrl toutes les 30 ms.
    /// Les autres touches ne sont examinées que pendant un appui sur Ctrl, pour ignorer Ctrl+C, Ctrl+V, Ctrl+clic…
    /// Aucune frappe n'est mémorisée.
    /// </summary>
    internal sealed class CtrlDoubleTap : IDisposable
    {
        private const int MaxPressMs = 350;   // durée max. d'un « tap »
        private const int MaxGapMs = 450;     // délai max. entre les deux taps
        private readonly Timer timer;
        private readonly Stopwatch clock = Stopwatch.StartNew();
        private bool wasDown, polluted;
        private long downAt, lastTapAt = -1;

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
            set { timer.Enabled = value; wasDown = false; lastTapAt = -1; }
        }

        private void Tick(object sender, EventArgs e)
        {
            long now = clock.ElapsedMilliseconds;
            bool down = Native.IsDown(Native.VK_CONTROL);
            bool pending = lastTapAt >= 0 && now - lastTapAt <= MaxGapMs;
            if (!pending) lastTapAt = -1;

            if (down || pending)
            {
                if (OtherInputDown()) { polluted = true; lastTapAt = -1; }
            }

            if (down && !wasDown)
            {
                downAt = now;
                polluted = false;
            }
            else if (!down && wasDown)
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
            wasDown = down;
        }

        private static bool OtherInputDown()
        {
            for (int vk = 0x01; vk <= 0xFE; vk++)
            {
                if (vk == 0x11 || vk == 0xA2 || vk == 0xA3) continue; // Ctrl, Ctrl gauche/droit
                if (vk == 0x07 || vk == 0x0A || vk == 0x0B || vk == 0xFF) continue; // non attribuées
                if (Native.IsDown(vk)) return true;
            }
            return false;
        }

        public void Dispose() { timer.Dispose(); }
    }
}
