// CKeeper - surveillance et lecture/écriture du presse-papiers
using System;
using System.Collections.Specialized;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace CKeeper
{
    /// <summary>
    /// Fenêtre « message-only » invisible : reçoit WM_CLIPBOARDUPDATE et WM_HOTKEY.
    /// Aucun hook ni scrutation : Windows notifie chaque changement.
    /// </summary>
    internal sealed class MessageWindow : NativeWindow, IDisposable
    {
        private readonly System.Collections.Generic.HashSet<int> registered = new System.Collections.Generic.HashSet<int>();

        public event EventHandler ClipboardChanged;
        public event Action<int> HotkeyPressed;

        public MessageWindow()
        {
            CreateParams cp = new CreateParams();
            cp.Parent = new IntPtr(-3); // HWND_MESSAGE
            CreateHandle(cp);
            Native.AddClipboardFormatListener(Handle);
        }

        public bool SetHotkey(int id, uint mods, uint vk, bool repeat)
        {
            ClearHotkey(id);
            bool ok = Native.RegisterHotKey(Handle, id, mods | (repeat ? 0u : Native.MOD_NOREPEAT), vk);
            if (ok) registered.Add(id);
            return ok;
        }

        public void ClearHotkey(int id)
        {
            if (registered.Remove(id)) Native.UnregisterHotKey(Handle, id);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Native.WM_CLIPBOARDUPDATE)
            {
                EventHandler h = ClipboardChanged;
                if (h != null) h(this, EventArgs.Empty);
            }
            else if (m.Msg == Native.WM_HOTKEY)
            {
                Action<int> h = HotkeyPressed;
                if (h != null) h(m.WParam.ToInt32());
            }
            base.WndProc(ref m);
        }

        public void Dispose()
        {
            if (Handle != IntPtr.Zero)
            {
                foreach (int id in registered) Native.UnregisterHotKey(Handle, id);
                registered.Clear();
                Native.RemoveClipboardFormatListener(Handle);
                DestroyHandle();
            }
        }
    }

    internal static class ClipIO
    {
        // Formats utilisés par les gestionnaires de mots de passe / applications sensibles
        // pour demander aux gestionnaires de presse-papiers de ne PAS conserver la donnée.
        private static readonly uint FmtExclude = Native.RegisterClipboardFormat("ExcludeClipboardContentFromMonitorProcessing");
        private static readonly uint FmtViewerIgnore = Native.RegisterClipboardFormat("Clipboard Viewer Ignore");
        private static readonly uint FmtCanHistory = Native.RegisterClipboardFormat("CanIncludeInClipboardHistory");

        /// <summary>Lit le presse-papiers courant. Renvoie null si vide, ignoré ou sensible.</summary>
        public static ClipItem Read(Settings s)
        {
            if (FmtExclude != 0 && Native.IsClipboardFormatAvailable(FmtExclude)) return null;
            if (FmtViewerIgnore != 0 && Native.IsClipboardFormatAvailable(FmtViewerIgnore)) return null;

            string source = OwnerProcessName();
            if (s.IsExcluded(source)) return null;

            IDataObject data;
            try { data = Clipboard.GetDataObject(); }
            catch (ExternalException) { return null; }
            catch (ThreadStateException) { return null; }
            if (data == null) return null;

            try
            {
                if (FmtCanHistory != 0 && Native.IsClipboardFormatAvailable(FmtCanHistory)
                    && !FlagAllows(data, "CanIncludeInClipboardHistory"))
                    return null;

                if (s.CaptureFiles && data.GetDataPresent(DataFormats.FileDrop))
                {
                    string[] files = data.GetData(DataFormats.FileDrop) as string[];
                    if (files != null && files.Length > 0) return ClipItem.FromFiles(files, source);
                }

                if (data.GetDataPresent(DataFormats.UnicodeText))
                {
                    string t = data.GetData(DataFormats.UnicodeText) as string;
                    if (!string.IsNullOrEmpty(t) && t.Trim().Length > 0)
                    {
                        if (t.Length > s.MaxTextKB * 1024) return null;
                        return ClipItem.FromText(t, source);
                    }
                }

                if (s.CaptureImages && s.MaxImageKB > 0 && data.GetDataPresent(DataFormats.Bitmap))
                {
                    byte[] png = null;
                    using (Image img = Clipboard.GetImage())
                    {
                        if (img != null)
                        {
                            using (MemoryStream ms = new MemoryStream())
                            {
                                img.Save(ms, ImageFormat.Png);
                                png = ms.ToArray();
                            }
                        }
                    }
                    if (png != null && png.Length <= s.MaxImageKB * 1024L)
                        return ClipItem.FromImage(png, source);
                }
            }
            catch (ExternalException) { }
            catch (OutOfMemoryException) { }
            catch (ArgumentException) { }
            return null;
        }

        /// <summary>
        /// Copie un texte sensible (clé de récupération) en demandant à Windows et aux autres gestionnaires
        /// de NE PAS l'historiser (ni Win+V, ni synchronisation cloud, ni CKeeper).
        /// </summary>
        public static bool WriteSensitive(string text)
        {
            try
            {
                DataObject dob = new DataObject();
                dob.SetData(DataFormats.UnicodeText, true, text);
                dob.SetData("ExcludeClipboardContentFromMonitorProcessing", false, new MemoryStream(new byte[] { 0, 0, 0, 0 }));
                dob.SetData("CanIncludeInClipboardHistory", false, new MemoryStream(BitConverter.GetBytes(0)));
                dob.SetData("CanUploadToCloudClipboard", false, new MemoryStream(BitConverter.GetBytes(0)));
                Clipboard.SetDataObject(dob, true, 10, 50);
                return true;
            }
            catch (ExternalException) { return false; }
        }

        /// <summary>Place un élément de l'historique dans le presse-papiers.</summary>
        public static bool Write(ClipItem item)
        {
            DataObject dob = new DataObject();
            Bitmap bmp = null;
            try
            {
                switch (item.Kind)
                {
                    case ClipKind.Image:
                        bmp = item.DecodeImage();
                        if (bmp == null) return false;
                        dob.SetData(DataFormats.Bitmap, true, bmp);
                        dob.SetData("PNG", false, new MemoryStream(item.ImageData));
                        break;
                    case ClipKind.Files:
                        StringCollection sc = new StringCollection();
                        sc.AddRange(item.FilePaths);
                        dob.SetFileDropList(sc);
                        dob.SetData("Preferred DropEffect", false, new MemoryStream(BitConverter.GetBytes(1))); // copier
                        break;
                    default:
                        dob.SetData(DataFormats.UnicodeText, true, item.Text);
                        break;
                }
                Clipboard.SetDataObject(dob, true, 10, 50);
                return true;
            }
            catch (ExternalException) { return false; }
            finally
            {
                if (bmp != null) bmp.Dispose();
            }
        }

        private static bool FlagAllows(IDataObject d, string format)
        {
            try
            {
                MemoryStream ms = d.GetData(format) as MemoryStream;
                if (ms != null && ms.Length >= 4)
                {
                    byte[] b = new byte[4];
                    ms.Position = 0;
                    ms.Read(b, 0, 4);
                    return BitConverter.ToInt32(b, 0) != 0;
                }
            }
            catch { }
            return true;
        }

        private static string OwnerProcessName()
        {
            try
            {
                IntPtr h = Native.GetClipboardOwner();
                if (h == IntPtr.Zero) return "";
                uint pid;
                Native.GetWindowThreadProcessId(h, out pid);
                if (pid == 0) return "";
                using (Process p = Process.GetProcessById((int)pid))
                {
                    return p.ProcessName + ".exe";
                }
            }
            catch { return ""; }
        }
    }
}
