// CKeeper - point d'entrée
using System;
using System.Threading;
using System.Windows.Forms;

namespace CKeeper
{
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            bool created;
            using (Mutex m = new Mutex(true, @"Local\CKeeper.SingleInstance", out created))
            {
                if (!created)
                {
                    MessageBox.Show("CKeeper est déjà lancé (icône dans la zone de notification).",
                        Settings.AppName, MessageBoxButtons.OK, MessageBoxIcon.Information);
                    return;
                }
                Application.EnableVisualStyles();
                Application.SetCompatibleTextRenderingDefault(false);
                Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
                Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e)
                {
                    // Volontairement : aucun journal sur disque (il pourrait contenir des données copiées).
                    MessageBox.Show("Erreur inattendue : " + e.Exception.Message, Settings.AppName,
                        MessageBoxButtons.OK, MessageBoxIcon.Error);
                };
                using (TrayApp app = new TrayApp())
                {
                    Application.Run(app);
                }
            }
        }
    }
}
