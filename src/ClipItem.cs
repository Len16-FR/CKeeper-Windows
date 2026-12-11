// CKeeper - un élément de l'historique
using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Globalization;
using System.IO;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace CKeeper
{
    internal enum ClipKind : byte
    {
        Text = 0,
        Url = 1,
        Color = 2,
        Image = 3,
        Files = 4
    }

    internal sealed class ClipItem
    {
        public ClipKind Kind;
        public string Text = "";       // texte, URL, couleur, ou chemins (séparés par \n) pour les fichiers
        public byte[] ImageData;       // PNG pour les images
        public bool Pinned;
        public DateTime Created;       // UTC
        public string Source = "";     // exécutable d'origine
        public string Hash = "";       // SHA-256 (dédoublonnage) - stocké uniquement dans le fichier chiffré

        private Bitmap thumb;

        private static readonly Regex UrlRx = new Regex(
            @"^((https?|ftp)://\S+|www\.[^\s/]+\.[a-z]{2,}\S*)$", RegexOptions.IgnoreCase);
        private static readonly Regex ColorRx = new Regex(
            @"^(#[0-9a-f]{3}|#[0-9a-f]{6}|0x[0-9a-f]{6})$", RegexOptions.IgnoreCase);
        private static readonly Regex Spaces = new Regex(@"\s+");

        public static ClipItem FromText(string text, string source)
        {
            ClipItem it = new ClipItem();
            it.Text = text;
            it.Source = source ?? "";
            it.Created = DateTime.UtcNow;
            string t = text.Trim();
            if (UrlRx.IsMatch(t)) it.Kind = ClipKind.Url;
            else if (ColorRx.IsMatch(t)) it.Kind = ClipKind.Color;
            else it.Kind = ClipKind.Text;
            it.ComputeHash();
            return it;
        }

        public static ClipItem FromImage(byte[] png, string source)
        {
            ClipItem it = new ClipItem();
            it.Kind = ClipKind.Image;
            it.ImageData = png;
            it.Source = source ?? "";
            it.Created = DateTime.UtcNow;
            it.ComputeHash();
            return it;
        }

        public static ClipItem FromFiles(string[] paths, string source)
        {
            ClipItem it = new ClipItem();
            it.Kind = ClipKind.Files;
            it.Text = string.Join("\n", paths);
            it.Source = source ?? "";
            it.Created = DateTime.UtcNow;
            it.ComputeHash();
            return it;
        }

        public void ComputeHash()
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] payload;
                byte prefix;
                if (Kind == ClipKind.Image) { prefix = (byte)'I'; payload = ImageData ?? new byte[0]; }
                else if (Kind == ClipKind.Files) { prefix = (byte)'F'; payload = Encoding.UTF8.GetBytes(Text); }
                else { prefix = (byte)'T'; payload = Encoding.UTF8.GetBytes(Text); }
                byte[] buf = new byte[payload.Length + 1];
                buf[0] = prefix;
                Buffer.BlockCopy(payload, 0, buf, 1, payload.Length);
                Hash = BitConverter.ToString(sha.ComputeHash(buf)).Replace("-", "");
            }
        }

        public string[] FilePaths
        {
            get { return Text.Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries); }
        }

        public Color ColorValue
        {
            get
            {
                string t = Text.Trim();
                if (t.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) t = t.Substring(2);
                t = t.TrimStart('#');
                if (t.Length == 3) t = new string(new char[] { t[0], t[0], t[1], t[1], t[2], t[2] });
                int v;
                if (t.Length == 6 && int.TryParse(t, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                    return Color.FromArgb(255, (v >> 16) & 0xFF, (v >> 8) & 0xFF, v & 0xFF);
                return Color.Gray;
            }
        }

        public Size ImageSize
        {
            get
            {
                byte[] d = ImageData;
                if (d == null || d.Length < 24 || d[0] != 0x89 || d[1] != 0x50) return Size.Empty;
                int w = (d[16] << 24) | (d[17] << 16) | (d[18] << 8) | d[19];
                int h = (d[20] << 24) | (d[21] << 16) | (d[22] << 8) | d[23];
                return new Size(w, h);
            }
        }

        public string Title
        {
            get
            {
                switch (Kind)
                {
                    case ClipKind.Image:
                        Size s = ImageSize;
                        return s.IsEmpty ? "Image" : "Image " + s.Width + " × " + s.Height;
                    case ClipKind.Files:
                        string[] f = FilePaths;
                        if (f.Length == 0) return "(fichiers)";
                        string first = SafeName(f[0]);
                        return f.Length == 1 ? first : f.Length + " éléments — " + first;
                    default:
                        string t = Text.Length > 400 ? Text.Substring(0, 400) : Text;
                        return Spaces.Replace(t, " ").Trim();
                }
            }
        }

        public string Subtitle
        {
            get
            {
                string kind;
                switch (Kind)
                {
                    case ClipKind.Url: kind = "Lien"; break;
                    case ClipKind.Color: kind = "Couleur"; break;
                    case ClipKind.Image: kind = "Image · " + FormatSize(ImageData == null ? 0 : ImageData.Length); break;
                    case ClipKind.Files:
                        string[] f = FilePaths;
                        kind = f.Length > 0 ? SafeDir(f[0]) : "Fichiers";
                        break;
                    default:
                        int lines = 1;
                        foreach (char c in Text) if (c == '\n') lines++;
                        kind = "Texte · " + Text.Length + " car." + (lines > 1 ? " · " + lines + " lignes" : "");
                        break;
                }
                string src = Source.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)
                    ? Source.Substring(0, Source.Length - 4) : Source;
                return kind + (src.Length > 0 ? " · " + src : "") + " · " + Relative(Created);
            }
        }

        public bool Matches(string q)
        {
            if (Text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (Source.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            if (Kind == ClipKind.Image && "image".IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        public Bitmap DecodeImage()
        {
            if (ImageData == null) return null;
            try
            {
                using (MemoryStream ms = new MemoryStream(ImageData))
                using (Image tmp = Image.FromStream(ms))
                {
                    return new Bitmap(tmp);
                }
            }
            catch { return null; }
        }

        public Bitmap GetThumb(int size)
        {
            if (thumb != null && thumb.Width == size) return thumb;
            DisposeThumb();
            Bitmap src = DecodeImage();
            if (src == null) return null;
            using (src)
            {
                Bitmap t = new Bitmap(size, size);
                using (Graphics g = Graphics.FromImage(t))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    float sc = Math.Max((float)size / src.Width, (float)size / src.Height);
                    float w = src.Width * sc, h = src.Height * sc;
                    g.DrawImage(src, (size - w) / 2f, (size - h) / 2f, w, h);
                }
                thumb = t;
            }
            return thumb;
        }

        public void DisposeThumb()
        {
            if (thumb != null) { thumb.Dispose(); thumb = null; }
        }

        public override string ToString() { return Title; }

        private static string SafeName(string path)
        {
            try
            {
                string n = Path.GetFileName(path.TrimEnd('\\'));
                return string.IsNullOrEmpty(n) ? path : n;
            }
            catch (Exception) { return path; }
        }

        private static string SafeDir(string path)
        {
            try
            {
                string d = Path.GetDirectoryName(path.TrimEnd('\\'));
                return string.IsNullOrEmpty(d) ? "Fichiers" : d;
            }
            catch (Exception) { return "Fichiers"; }
        }

        private static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes + " o";
            if (bytes < 1024 * 1024) return (bytes / 1024) + " Ko";
            return (bytes / (1024.0 * 1024.0)).ToString("0.0", CultureInfo.GetCultureInfo("fr-FR")) + " Mo";
        }

        private static string Relative(DateTime utc)
        {
            TimeSpan d = DateTime.UtcNow - utc;
            if (d.TotalSeconds < 60) return "à l'instant";
            if (d.TotalMinutes < 60) return "il y a " + (int)d.TotalMinutes + " min";
            if (d.TotalHours < 24) return "il y a " + (int)d.TotalHours + " h";
            if (d.TotalDays < 2) return "hier";
            return utc.ToLocalTime().ToString("dd/MM HH:mm");
        }
    }
}
