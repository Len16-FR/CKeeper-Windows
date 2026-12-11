// CKeeper - paramètres (modifiables dans la fenêtre Paramètres, enregistrés dans %LOCALAPPDATA%\CKeeper\CKeeper.ini)
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace CKeeper
{
    internal sealed class Settings
    {
        public string Hotkey = "Ctrl+Shift+V";
        public string SearchHotkey = "Ctrl+Alt+V";
        public bool DoubleCtrl = true;
        public int WheelSpeed = 1;
        public int WheelRows = 12;
        public bool WheelPreview = false;
        public bool ShowDetails = true;
        public bool OldestFirst = false;
        public string AutoTypeHotkey = "Ctrl+Alt+T";
        public int AutoTypeDelayMs = 20;
        public string AutoTypeLayout = "Local";
        public int AutoTypeMaxChars = 5000;
        public int MaxItems = 100;
        public int RetentionDays = 7;
        public int MaxImageKB = 4096;
        public int MaxTextKB = 512;
        public bool CaptureImages = true;
        public bool CaptureFiles = true;
        public bool Persist = true;
        public bool PasteOnSelect = true;
        public string Theme = "Auto";
        /// <summary>Version qui a écrit ce fichier en dernier : sert seulement à signaler une nouvelle version.</summary>
        public string LastVersion = "";
        public string[] ExcludedApps = new string[]
        {
            "keepass.exe", "keepassxc.exe", "1password.exe", "bitwarden.exe",
            "lastpass.exe", "dashlane.exe", "enpass.exe", "passwordsafe.exe"
        };

        public const string AppName = "CKeeper";

        public static string DataDir
        {
            get
            {
                return Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), AppName);
            }
        }

        public static string IniPath { get { return Path.Combine(DataDir, AppName + ".ini"); } }
        public static string DbPath { get { return Path.Combine(DataDir, "historique.ckdb"); } }

        public Settings Clone()
        {
            Settings c = (Settings)MemberwiseClone();
            c.ExcludedApps = (string[])ExcludedApps.Clone();
            return c;
        }

        public static Settings Load()
        {
            Settings s = new Settings();
            Directory.CreateDirectory(DataDir);
            if (!File.Exists(IniPath))
            {
                s.Save();
                return s;
            }
            foreach (string raw in File.ReadAllLines(IniPath, Encoding.UTF8))
            {
                string line = raw.Trim();
                if (line.Length == 0 || line[0] == ';' || line[0] == '#' || line[0] == '[') continue;
                int eq = line.IndexOf('=');
                if (eq <= 0) continue;
                string k = line.Substring(0, eq).Trim().ToLowerInvariant();
                string v = line.Substring(eq + 1).Trim();
                switch (k)
                {
                    case "hotkey": s.Hotkey = v; break;
                    case "searchhotkey": s.SearchHotkey = v; break;
                    case "doublectrl": s.DoubleCtrl = Bool(v, s.DoubleCtrl); break;
                    case "wheelspeed": s.WheelSpeed = Int(v, s.WheelSpeed, 1, 10); break;
                    case "wheelrows": s.WheelRows = Int(v, s.WheelRows, 3, 40); break;
                    case "wheelpreview": s.WheelPreview = Bool(v, s.WheelPreview); break;
                    case "showdetails": s.ShowDetails = Bool(v, s.ShowDetails); break;
                    case "oldestfirst": s.OldestFirst = Bool(v, s.OldestFirst); break;
                    case "autotypehotkey": s.AutoTypeHotkey = v; break;
                    case "autotypedelayms": s.AutoTypeDelayMs = Int(v, s.AutoTypeDelayMs, 0, 500); break;
                    case "autotypelayout": s.AutoTypeLayout = v.Equals("US", StringComparison.OrdinalIgnoreCase) ? "US" : "Local"; break;
                    case "autotypemaxchars": s.AutoTypeMaxChars = Int(v, s.AutoTypeMaxChars, 1, 100000); break;
                    case "maxitems": s.MaxItems = Int(v, s.MaxItems, 5, 5000); break;
                    case "retentiondays": s.RetentionDays = Int(v, s.RetentionDays, 0, 3650); break;
                    case "maximagekb": s.MaxImageKB = Int(v, s.MaxImageKB, 0, 102400); break;
                    case "maxtextkb": s.MaxTextKB = Int(v, s.MaxTextKB, 1, 102400); break;
                    case "captureimages": s.CaptureImages = Bool(v, s.CaptureImages); break;
                    case "capturefiles": s.CaptureFiles = Bool(v, s.CaptureFiles); break;
                    case "persist": s.Persist = Bool(v, s.Persist); break;
                    case "pasteonselect": s.PasteOnSelect = Bool(v, s.PasteOnSelect); break;
                    case "theme": s.Theme = v; break;
                    case "lastversion": s.LastVersion = v; break;
                    case "excludedapps": s.ExcludedApps = SplitList(v); break;
                }
            }
            return s;
        }

        /// <summary>Enregistre les paramètres (écrits par la fenêtre Paramètres ; modification manuelle possible).</summary>
        public void Save()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("; CKeeper - paramètres");
            sb.AppendLine("; Utilisez de préférence la fenêtre Paramètres (clic droit sur l'icône > Paramètres…).");
            sb.AppendLine("[CKeeper]");
            sb.AppendLine("DoubleCtrl=" + B(DoubleCtrl));
            sb.AppendLine("Hotkey=" + Hotkey);
            sb.AppendLine("SearchHotkey=" + SearchHotkey);
            sb.AppendLine("WheelSpeed=" + WheelSpeed);
            sb.AppendLine("WheelRows=" + WheelRows);
            sb.AppendLine("WheelPreview=" + B(WheelPreview));
            sb.AppendLine("ShowDetails=" + B(ShowDetails));
            sb.AppendLine("OldestFirst=" + B(OldestFirst));
            sb.AppendLine("AutoTypeHotkey=" + AutoTypeHotkey);
            sb.AppendLine("AutoTypeDelayMs=" + AutoTypeDelayMs);
            sb.AppendLine("AutoTypeLayout=" + AutoTypeLayout);
            sb.AppendLine("AutoTypeMaxChars=" + AutoTypeMaxChars);
            sb.AppendLine("MaxItems=" + MaxItems);
            sb.AppendLine("RetentionDays=" + RetentionDays);
            sb.AppendLine("MaxImageKB=" + MaxImageKB);
            sb.AppendLine("MaxTextKB=" + MaxTextKB);
            sb.AppendLine("CaptureImages=" + B(CaptureImages));
            sb.AppendLine("CaptureFiles=" + B(CaptureFiles));
            sb.AppendLine("Persist=" + B(Persist));
            sb.AppendLine("PasteOnSelect=" + B(PasteOnSelect));
            sb.AppendLine("Theme=" + Theme);
            sb.AppendLine("ExcludedApps=" + string.Join(";", ExcludedApps));
            sb.AppendLine("LastVersion=" + LastVersion);
            Directory.CreateDirectory(DataDir);
            string tmp = IniPath + ".tmp";
            File.WriteAllText(tmp, sb.ToString(), new UTF8Encoding(true));
            if (File.Exists(IniPath)) File.Replace(tmp, IniPath, null);
            else File.Move(tmp, IniPath);
        }

        private static string B(bool v) { return v ? "1" : "0"; }

        public bool IsExcluded(string processName)
        {
            if (string.IsNullOrEmpty(processName)) return false;
            foreach (string ex in ExcludedApps)
            {
                if (string.Equals(ex, processName, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        /// <summary>Analyse "Ctrl+Shift+V" en modificateurs + code de touche virtuelle.</summary>
        public static bool TryParseHotkey(string text, out uint mods, out uint vk)
        {
            mods = 0;
            vk = 0;
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string raw in text.Split('+'))
            {
                string p = raw.Trim();
                if (p.Length == 0) continue;
                string l = p.ToLowerInvariant();
                if (l == "ctrl" || l == "control") mods |= Native.MOD_CONTROL;
                else if (l == "shift" || l == "maj") mods |= Native.MOD_SHIFT;
                else if (l == "alt") mods |= Native.MOD_ALT;
                else if (l == "win") mods |= Native.MOD_WIN;
                else if (p.Length == 1 && char.IsLetterOrDigit(p[0])) vk = char.ToUpperInvariant(p[0]);
                else if (char.IsDigit(p[0])) return false;
                else
                {
                    Keys k;
                    if (!Enum.TryParse<Keys>(p, true, out k)) return false;
                    vk = (uint)k;
                }
            }
            return vk != 0 && mods != 0;
        }

        private static int Int(string v, int def, int min, int max)
        {
            int r;
            if (!int.TryParse(v, out r)) return def;
            return Math.Max(min, Math.Min(max, r));
        }

        private static bool Bool(string v, bool def)
        {
            string l = v.ToLowerInvariant();
            if (l == "1" || l == "true" || l == "oui" || l == "yes") return true;
            if (l == "0" || l == "false" || l == "non" || l == "no") return false;
            return def;
        }

        private static string[] SplitList(string v)
        {
            List<string> r = new List<string>();
            foreach (string p in v.Split(new char[] { ';', ',' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string t = p.Trim();
                if (t.Length > 0) r.Add(t);
            }
            return r.ToArray();
        }
    }
}
