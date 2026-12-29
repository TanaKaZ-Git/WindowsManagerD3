// WindowsManagerD3 - gestionnaire de fenetres pour DOFUS 3 (Unity).
// Outil non officiel, sans lien avec Ankama.
//
// Regle de conception : WindowsManagerD3 choisit QUELLE fenetre est au premier plan, et rien d'autre.
//  - aucune touche ni aucun clic envoye (pas de SendInput, keybd_event, mouse_event, PostMessage)
//  - aucun hook clavier ou souris : Windows previent WindowsManagerD3 seulement pour les raccourcis choisis
//  - aucune ouverture du processus du jeu, aucune lecture de sa memoire, de ses fichiers ou du reseau
//  - une pression = au plus un changement de fenetre
// Compatible C# 5 : se compile avec le csc.exe fourni avec Windows (voir compiler.bat).

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

[assembly: AssemblyTitle("WindowsManagerD3")]
[assembly: AssemblyDescription("Gestionnaire de fenetres pour DOFUS 3 (outil non officiel)")]
[assembly: AssemblyProduct("WindowsManagerD3")]
[assembly: AssemblyVersion("1.5.2.0")]
[assembly: AssemblyFileVersion("1.5.2.0")]

namespace WindowsManagerD3
{
    // ---------------------------------------------------------------- Windows
    // Liste complete des fonctions systeme utilisees.
    static class Win
    {
        public delegate bool EnumProc(IntPtr hwnd, IntPtr l);
        public delegate void EventProc(IntPtr hook, uint ev, IntPtr hwnd, int obj, int child, uint thread, uint time);

        [DllImport("user32.dll")] public static extern bool EnumWindows(EnumProc cb, IntPtr l);
        [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetClassName(IntPtr h, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
        [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr h, int cmd);
        [DllImport("user32.dll", SetLastError = true)] public static extern bool RegisterHotKey(IntPtr h, int id, uint mods, uint vk);
        [DllImport("user32.dll")] public static extern bool UnregisterHotKey(IntPtr h, int id);
        [DllImport("user32.dll")] public static extern IntPtr SetWinEventHook(uint min, uint max, IntPtr mod, EventProc cb, uint pid, uint tid, uint flags);
        [DllImport("user32.dll")] public static extern bool UnhookWinEvent(IntPtr hook);
        [DllImport("user32.dll")] public static extern uint MapVirtualKey(uint code, uint type);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern int GetKeyNameText(int l, StringBuilder s, int n);
        [DllImport("user32.dll")] public static extern bool SetProcessDPIAware();

        public const int SW_RESTORE = 9, WM_HOTKEY = 0x312, WM_MOUSEACTIVATE = 0x21, MA_NOACTIVATE = 3;
        public const uint MOD_ALT = 1, MOD_CTRL = 2, MOD_SHIFT = 4, MOD_NOREPEAT = 0x4000;
        public const uint EVENT_FOREGROUND = 3, OUT_OF_CONTEXT = 0;

        public static string Title(IntPtr h) { var s = new StringBuilder(512); GetWindowText(h, s, 512); return s.ToString().Trim(); }
        public static string Class(IntPtr h) { var s = new StringBuilder(256); GetClassName(h, s, 256); return s.ToString(); }
    }

    // Barre des taches : on retire puis on remet les boutons dans l'ordre. Les fenetres du jeu ne bougent pas.
    [ComImport, Guid("56FDF342-FD6D-11d0-958A-006097C9A090"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface ITaskbarList
    {
        void HrInit();
        void AddTab(IntPtr hwnd);
        void DeleteTab(IntPtr hwnd);
        void ActivateTab(IntPtr hwnd);
        void SetActiveAlt(IntPtr hwnd);
    }
    [ComImport, Guid("56FDF344-FD6D-11d0-958A-006097C9A090")]
    class TaskbarList { }

    // --------------------------------------------------------------- Reglages
    public class Settings
    {
        public List<string> Order { get; set; }
        public List<string> Skipped { get; set; }
        public Dictionary<string, int> Teams { get; set; }
        public Dictionary<string, int> Keys { get; set; }
        public string Leader { get; set; }
        public string Prefix { get; set; }
        public int Team { get; set; }
        public bool Everywhere { get; set; }
        public bool Bar { get; set; }
        public bool TrayTold { get; set; }
        public int BarSize { get; set; }   // 0 compacte, 1 images seules, 2 grande
        public int BarX { get; set; }
        public int BarY { get; set; }

        public Settings()
        {
            Order = new List<string>(); Skipped = new List<string>();
            Teams = new Dictionary<string, int>(); Leader = ""; Prefix = ""; BarX = -99999; BarY = -99999;
            Keys = DefaultKeys();
        }

        public static Dictionary<string, int> DefaultKeys()
        {
            var k = new Dictionary<string, int>();
            k["next"] = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Tab);
            k["prev"] = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.Shift | System.Windows.Forms.Keys.Tab);
            k["leader"] = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.F9);
            k["team"] = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.F11);
            k["invite"] = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.F10);
            k["show"] = (int)(System.Windows.Forms.Keys.Control | System.Windows.Forms.Keys.F12);
            for (int i = 1; i <= 8; i++) k["slot" + i] = (int)(System.Windows.Forms.Keys.Control | (System.Windows.Forms.Keys.F1 + i - 1));
            return k;
        }

        static string FilePath
        {
            get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowsManagerD3", "reglages.json"); }
        }

        // Reprend les reglages et les images de l'ancien nom du logiciel (DoSwap). L'ancien dossier reste intact.
        static void ImportOld()
        {
            string dir = Path.GetDirectoryName(FilePath), old = Path.Combine(Path.GetDirectoryName(dir), "DoSwap");
            if (!File.Exists(Path.Combine(old, "reglages.json"))) return;
            Directory.CreateDirectory(Path.Combine(dir, "images"));
            if (Directory.Exists(Path.Combine(old, "images")))
                foreach (var f in Directory.GetFiles(Path.Combine(old, "images"), "*.png")) File.Copy(f, Path.Combine(dir, "images", Path.GetFileName(f)), true);
            File.Copy(Path.Combine(old, "reglages.json"), FilePath);
        }

        public static Settings Load()
        {
            try
            {
                if (!File.Exists(FilePath)) ImportOld();
                if (!File.Exists(FilePath)) return new Settings();
                var s = new JavaScriptSerializer().Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new Settings();
                if (s.Order == null) s.Order = new List<string>();
                if (s.Skipped == null) s.Skipped = new List<string>();
                if (s.Teams == null) s.Teams = new Dictionary<string, int>();
                if (s.Leader == null) s.Leader = "";
                if (s.Prefix == null) s.Prefix = "";
                if (s.BarSize < 0 || s.BarSize > 2) s.BarSize = 0;
                if (s.Team < 0 || s.Team > 2) s.Team = 0;
                var d = DefaultKeys();
                if (s.Keys != null) foreach (var id in d.Keys.ToList()) if (s.Keys.ContainsKey(id)) d[id] = s.Keys[id];
                s.Keys = d;
                return s;
            }
            catch (Exception)
            {
                // Fichier illisible : on le garde de cote et on repart des valeurs par defaut.
                try { File.Copy(FilePath, FilePath + ".illisible", true); } catch (Exception) { }
                return new Settings();
            }
        }

        public string Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(FilePath));
                string tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer().Serialize(this));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
                return null;
            }
            catch (Exception e) { return e.Message; }
        }
    }

    // ------------------------------------------------------------ Personnages
    public class Hero
    {
        public IntPtr Hwnd;
        public string Name;
        public string Class;
        public bool Online;   // faux = ecran de connexion ou selection de personnage
    }

    class Roster
    {
        readonly Settings cfg;
        readonly Dictionary<IntPtr, bool> isGame = new Dictionary<IntPtr, bool>();
        public List<Hero> All = new List<Hero>();
        IntPtr last;

        public Roster(Settings c) { cfg = c; }

        // Titre d'une fenetre DOFUS 3 : "Pseudo - Classe - version - Release"
        public static Hero Parse(IntPtr h, string title)
        {
            var p = title.Split(new[] { " - " }, StringSplitOptions.None);
            bool login = title.Equals("Dofus", StringComparison.OrdinalIgnoreCase) || title.StartsWith("Dofus ", StringComparison.OrdinalIgnoreCase);
            if (login || p.Length < 2 || p[0].Trim() == "" || p[1].Trim() == "" || char.IsDigit(p[1].Trim()[0]))
                return new Hero { Hwnd = h, Name = "Connexion", Class = "", Online = false };
            return new Hero { Hwnd = h, Name = p[0].Trim(), Class = p[1].Trim(), Online = true };
        }

        bool IsGame(IntPtr h)
        {
            bool known;
            if (isGame.TryGetValue(h, out known)) return known;
            if (Win.Class(h) != "UnityWndClass") return false;
            uint pid; Win.GetWindowThreadProcessId(h, out pid);
            bool ok = false;
            try { using (var p = Process.GetProcessById((int)pid)) ok = p.ProcessName.StartsWith("dofus", StringComparison.OrdinalIgnoreCase); }
            catch (Exception) { return false; }
            isGame[h] = ok;
            return ok;
        }

        // Renvoie vrai si quelque chose a change.
        public bool Scan()
        {
            var found = new List<Hero>();
            Win.EnumWindows(delegate(IntPtr h, IntPtr l)
            {
                if (Win.IsWindowVisible(h) && IsGame(h)) found.Add(Parse(h, Win.Title(h)));
                return true;
            }, IntPtr.Zero);
            foreach (var h in isGame.Keys.ToList()) if (!Win.IsWindow(h)) isGame.Remove(h);

            bool added = false;
            foreach (var f in found.Where(x => x.Online).OrderBy(x => x.Name))
                if (!cfg.Order.Contains(f.Name)) { cfg.Order.Add(f.Name); added = true; }

            var sorted = found.OrderBy(f => f.Online ? cfg.Order.IndexOf(f.Name) : int.MaxValue).ThenBy(f => f.Hwnd.ToInt64()).ToList();
            var waiting = sorted.Where(f => !f.Online).ToList();
            if (waiting.Count > 1) for (int i = 0; i < waiting.Count; i++) waiting[i].Name = "Connexion " + (i + 1);
            bool same = sorted.Count == All.Count;
            for (int i = 0; same && i < sorted.Count; i++)
                same = sorted[i].Hwnd == All[i].Hwnd && sorted[i].Name == All[i].Name && sorted[i].Class == All[i].Class;
            All = sorted;
            if (added) cfg.Save();
            return !same;
        }

        public int TeamOf(string name) { int t; return cfg.Teams.TryGetValue(name, out t) && t == 2 ? 2 : 1; }
        public bool Skipped(string name) { return cfg.Skipped.Contains(name); }

        // Fenetres parcourues par les raccourcis : personnages dans l'ordre choisi, puis celles qui sont
        // encore au choix du serveur ou du personnage (leur equipe n'est pas connue, elles restent accessibles).
        public List<Hero> Cycle()
        {
            return All.Where(h => !h.Online || (!Skipped(h.Name) && (cfg.Team == 0 || TeamOf(h.Name) == cfg.Team))).ToList();
        }
        public List<Hero> InGame() { return Cycle().Where(h => h.Online).ToList(); }

        public void Move(Hero hero, int target)
        {
            var online = All.Where(h => h.Online).ToList();
            int from = online.IndexOf(hero);
            if (from < 0) return;
            target = Math.Max(0, Math.Min(online.Count - 1, target));
            if (from == target) return;
            online.RemoveAt(from); online.Insert(target, hero);
            // Les personnages hors ligne gardent leur place dans l'ordre enregistre.
            var places = online.Select(h => cfg.Order.IndexOf(h.Name)).OrderBy(i => i).ToList();
            for (int i = 0; i < places.Count; i++) cfg.Order[places[i]] = online[i].Name;
            All = online.Concat(All.Where(h => !h.Online)).ToList();
        }

        public bool Focus(IntPtr h)
        {
            if (h == IntPtr.Zero || !Win.IsWindow(h)) return false;
            if (Win.IsIconic(h)) Win.ShowWindowAsync(h, Win.SW_RESTORE);
            last = h;
            return Win.SetForegroundWindow(h);
        }

        public void Seen(IntPtr h) { if (All.Any(x => x.Hwnd == h)) last = h; }
        public IntPtr Last { get { return last; } }

        public Hero Step(int delta)
        {
            var c = Cycle();
            if (c.Count == 0) return null;
            int i = c.FindIndex(x => x.Hwnd == last);
            if (i < 0) return delta > 0 ? c[0] : c[c.Count - 1];
            return c[((i + delta) % c.Count + c.Count) % c.Count];
        }

        // Celui qui invite, donc exclu de la commande : le chef (etoile), sinon le premier de la liste.
        public Hero Inviter()
        {
            var c = InGame();
            return c.FirstOrDefault(h => h.Name == cfg.Leader) ?? c.FirstOrDefault();
        }
        public static string InviteText(List<string> names)
        {
            return string.Join("; ", names.Select(n => "/invite " + n));
        }

        public Hero Leader() { return All.FirstOrDefault(h => h.Online && h.Name == cfg.Leader); }

        public void SortTaskbar()
        {
            var list = All.Where(h => h.Online).ToList();
            var bar = (ITaskbarList)new TaskbarList();
            try
            {
                bar.HrInit();
                foreach (var h in list) bar.DeleteTab(h.Hwnd);
                Thread.Sleep(80);
            }
            finally
            {
                foreach (var h in list) { bar.AddTab(h.Hwnd); Thread.Sleep(30); }
                Marshal.ReleaseComObject(bar);
            }
        }
    }

    // -------------------------------------------------------- Noms raccourcis
    static class Prefix
    {
        // "Team" ou "Team-" : Team-Alba devient Alba. Le nom complet reste si rien ne subsiste.
        public static string Strip(string name, string setting)
        {
            foreach (var raw in setting.Split(',').Select(x => x.Trim()).Where(x => x != "").OrderByDescending(x => x.Length))
            {
                if (!name.StartsWith(raw, StringComparison.CurrentCultureIgnoreCase)) continue;
                var rest = name.Substring(raw.Length).TrimStart('-', ' ');
                return rest == "" ? name : rest;
            }
            return name;
        }

        // Debut partage par au moins deux personnages : jusqu'au tiret, sinon les lettres communes a tous.
        public static string Detect(List<string> names)
        {
            var g = names.Where(n => n.IndexOf('-') > 0).GroupBy(n => n.Substring(0, n.IndexOf('-') + 1).ToLowerInvariant())
                         .Where(x => x.Count() > 1).OrderByDescending(x => x.Count()).ToList();
            if (g.Count > 0) return string.Join(", ", g.Select(x => x.First().Substring(0, x.Key.Length)));
            if (names.Count < 2) return "";
            int k = 0;
            while (names.All(n => n.Length > k + 1 && char.ToLowerInvariant(n[k]) == char.ToLowerInvariant(names[0][k]))) k++;
            return k >= 3 ? names[0].Substring(0, k) : "";
        }
    }

    // --------------------------------------------------------------- Images
    // Ordre : image choisie pour le personnage, image choisie pour la classe, pictogramme fourni, initiales.
    static class Icons
    {
        static readonly Dictionary<string, Bitmap> cache = new Dictionary<string, Bitmap>();
        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "WindowsManagerD3", "images"); } }

        public static string Norm(string t)
        {
            var b = new StringBuilder();
            foreach (char c in t.Normalize(NormalizationForm.FormD)) if (char.IsLetterOrDigit(c)) b.Append(char.ToLowerInvariant(c));
            return b.ToString();
        }
        public static string ClassKey(Hero h) { return "classe-" + Norm(h.Class); }
        // Le nom exact est encode : deux pseudos proches ne partagent jamais la meme image.
        public static string HeroKey(Hero h) { return "perso-" + BitConverter.ToString(Encoding.UTF8.GetBytes(h.Name.ToLowerInvariant())).Replace("-", ""); }
        static string PathOf(string key) { return Path.Combine(Dir, key + ".png"); }
        public static bool Has(string key) { return Get(key) != null; }

        static Bitmap Get(string key)
        {
            Bitmap b;
            if (cache.TryGetValue(key, out b)) return b;
            try { if (File.Exists(PathOf(key))) using (var m = new MemoryStream(File.ReadAllBytes(PathOf(key)))) using (var i = Image.FromStream(m)) b = new Bitmap(i); }
            catch (Exception) { b = null; }
            cache[key] = b; return b;
        }
        public static Bitmap For(Hero h) { return h.Online ? Get(HeroKey(h)) ?? Get(ClassKey(h)) : null; }

        // Copie reduite dans le dossier de WindowsManagerD3 : l'image d'origine peut ensuite etre deplacee.
        public static void Set(string key, string file)
        {
            Directory.CreateDirectory(Dir);
            using (var m = new MemoryStream(File.ReadAllBytes(file))) using (var src = Image.FromStream(m))
            {
                float k = Math.Min(1f, 128f / Math.Max(src.Width, src.Height));
                using (var b = new Bitmap(Math.Max(1, (int)(src.Width * k)), Math.Max(1, (int)(src.Height * k))))
                {
                    using (var g = Graphics.FromImage(b)) { g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality; g.DrawImage(src, 0, 0, b.Width, b.Height); }
                    b.Save(PathOf(key), System.Drawing.Imaging.ImageFormat.Png);
                }
            }
            cache.Remove(key);
        }
        public static void Clear(string key) { File.Delete(PathOf(key)); cache.Remove(key); }

        // Retrouve la classe dans le nom du fichier : "iop.png", "logo_cra.png"...
        public static string ClassInFile(string file)
        {
            var n = Norm(Path.GetFileNameWithoutExtension(file));
            return Glyphs.Keys.Where(c => n.Contains(c)).OrderByDescending(c => c.Length).FirstOrDefault();
        }

        // Pictogrammes originaux, dessines sur une grille de 24. P polygone, C disque, O disque evide, E polygone evide, L trait.
        static readonly Dictionary<string, string> Glyphs = new Dictionary<string, string>
        {
            { "iop", "P 12,2 14,5 14,14 10,14 10,5|P 7,14 17,14 17,16 7,16|P 11,16 13,16 13,20 11,20|C 12,20.5 1.6" },
            { "cra", "L 1.8 8,3 13,6 15.5,12 13,18 8,21|L 1 8,3 8,21|L 1.6 4,12 19,12|P 18,9 22,12 18,15" },
            { "eniripsa", "C 8.3,9 4.3|C 15.7,9 4.3|P 4.6,11.2 19.4,11.2 12,20.5" },
            { "feca", "P 12,3 19,5.5 19,12 16.5,17 12,21 7.5,17 5,12 5,5.5|E 12,6 12,18 8.6,15 7.4,11.5 7.4,7.2" },
            { "osamodas", "C 12,15.5 4.6|C 5.8,10.5 2.3|C 9.8,6.4 2.4|C 14.2,6.4 2.4|C 18.2,10.5 2.3" },
            { "enutrof", "C 12,12 8.5|O 12,12 6.6|P 12,7 16,12 12,17 8,12" },
            { "sram", "P 12,21 9.5,14 9.5,10 14.5,10 14.5,14|P 6.5,8 17.5,8 17.5,10 6.5,10|P 11,3 13,3 13,8 11,8" },
            { "xelor", "P 6,3 18,3 18,5 13,12 18,19 18,21 6,21 6,19 11,12 6,5|E 8.6,5.4 15.4,5.4 14.2,7.2 9.8,7.2" },
            { "ecaflip", "P 5,5 19,5 19,19 5,19|O 8.8,8.8 1.6|O 15.2,8.8 1.6|O 12,12 1.6|O 8.8,15.2 1.6|O 15.2,15.2 1.6" },
            { "sadida", "P 19.5,4 19.5,11 16,16.5 10,18 6,14 7.5,8 13,4.5|L 1.6 4,20 8,16|E 8.4,15 15.6,7.6 16.2,8.2 9,15.6" },
            { "sacrieur", "C 12,14.8 5.8|P 12,2.5 17.1,12 6.9,12|O 10,15.5 1.7" },
            { "pandawa", "P 5,6 15,6 15,20 5,20|L 1.9 15,9 19,9 19,16 15,16|C 7,6 2.2|C 10.5,5 2.4|C 13.6,6 2" },
            { "roublard", "C 10.5,14 6.8|P 13,6 17,10 15,12 11,8|L 1.6 15,8.5 17.5,6 20,6.5|C 20.5,5 1.6" },
            { "zobal", "P 3,7 12,9 21,7 20,14 16,17.5 12,14.5 8,17.5 4,14|O 7.8,11.8 1.8|O 16.2,11.8 1.8" },
            { "steamer", "P 10.5,2.5 13.5,2.5 13.5,21.5 10.5,21.5|P 2.5,10.5 21.5,10.5 21.5,13.5 2.5,13.5|P 6.3,4.2 19.8,17.7 17.7,19.8 4.2,6.3|P 17.7,4.2 19.8,6.3 6.3,19.8 4.2,17.7|C 12,12 6.8|O 12,12 3" },
            { "eliotrope", "C 12,12 9|O 12,12 6.8|C 12,12 4.6|O 13.2,12 2.8" },
            { "huppermage", "P 12,2.5 15.5,7 12,11.5 8.5,7|P 12,12.5 15.5,17 12,21.5 8.5,17|P 7,7.5 10.5,12 7,16.5 3.5,12|P 17,7.5 20.5,12 17,16.5 13.5,12" },
            { "ouginak", "L 3.4 8,16 16,8|C 5.6,15.4 2.5|C 8.6,18.4 2.5|C 15.4,5.6 2.5|C 18.4,8.6 2.5" },
            { "bellaphone", "P 12,3 15.5,4.8 17,9 17.6,14 20,17.4 4,17.4 6.4,14 7,9 8.5,4.8|C 12,19.2 2.1" },
            { "forgelance", "L 1.9 4,20 15,9|P 21,3 18.5,11 13,5.5|L 1.8 9.5,10.5 13.5,14.5" }
        };
        public static bool Glyph(Graphics g, string cls, Rectangle r, Color ink, Color back)
        {
            string d;
            if (!Glyphs.TryGetValue(Norm(cls), out d)) return false;
            float k = r.Width * 0.74f / 24f, ox = r.X + r.Width * 0.13f, oy = r.Y + r.Height * 0.13f;
            var inv = System.Globalization.CultureInfo.InvariantCulture;
            foreach (var part in d.Split('|'))
            {
                var t = part.Split(' '); char op = t[0][0];
                Func<string, PointF> pt = delegate(string q) { var a = q.Split(','); return new PointF(ox + float.Parse(a[0], inv) * k, oy + float.Parse(a[1], inv) * k); };
                using (var b = new SolidBrush(op == 'O' || op == 'E' ? back : ink))
                {
                    if (op == 'P' || op == 'E') g.FillPolygon(b, t.Skip(1).Select(pt).ToArray());
                    else if (op == 'L') using (var pen = new Pen(ink, float.Parse(t[1], inv) * k)) g.DrawLines(pen, t.Skip(2).Select(pt).ToArray());
                    else { var c = pt(t[1]); float q = float.Parse(t[2], inv) * k; g.FillEllipse(b, c.X - q, c.Y - q, 2 * q, 2 * q); }
                }
            }
            return true;
        }
    }

    // ------------------------------------------------------------- Raccourcis
    static class Shortcut
    {
        public static string Text(int data)
        {
            if (data == 0) return "Aucun";
            var k = (Keys)data; var s = "";
            if ((k & Keys.Control) != 0) s += "Ctrl + ";
            if ((k & Keys.Alt) != 0) s += "Alt + ";
            if ((k & Keys.Shift) != 0) s += "Maj + ";
            return s + KeyName(k & Keys.KeyCode);
        }

        static string KeyName(Keys code)
        {
            if (code >= Keys.F1 && code <= Keys.F24) return code.ToString();
            if (code == Keys.Tab) return "Tab";
            if (code >= Keys.A && code <= Keys.Z) return code.ToString();
            uint scan = Win.MapVirtualKey((uint)code, 0);
            bool ext = code == Keys.Left || code == Keys.Right || code == Keys.Up || code == Keys.Down || code == Keys.Home ||
                       code == Keys.End || code == Keys.PageUp || code == Keys.PageDown || code == Keys.Insert || code == Keys.Delete;
            var s = new StringBuilder(64);
            if (scan != 0 && Win.GetKeyNameText((int)((scan << 16) | (ext ? 1u << 24 : 0)), s, 64) > 0) return s.ToString();
            return code.ToString();
        }

        // Un raccourci est retire au jeu : on refuse donc ce qui empecherait d'ecrire ou de jouer.
        public static string Problem(Keys data)
        {
            var code = data & Keys.KeyCode;
            bool strong = (data & (Keys.Control | Keys.Alt)) != 0;
            if (data == (Keys.Alt | Keys.F4) || data == (Keys.Alt | Keys.Tab) || code == Keys.LWin || code == Keys.RWin)
                return "Cette combinaison est réservée à Windows.";
            bool typing = (code >= Keys.A && code <= Keys.Z) || (code >= Keys.D0 && code <= Keys.D9) ||
                          (code >= Keys.NumPad0 && code <= Keys.Divide) || code == Keys.Space || code == Keys.Enter || code == Keys.Back;
            if (typing && !strong) return "Ajoute Ctrl ou Alt, sinon tu ne pourrais plus utiliser cette touche en jeu.";
            return null;
        }

        public static uint Mods(Keys k)
        {
            return ((k & Keys.Control) != 0 ? Win.MOD_CTRL : 0) | ((k & Keys.Alt) != 0 ? Win.MOD_ALT : 0) | ((k & Keys.Shift) != 0 ? Win.MOD_SHIFT : 0);
        }
    }

    // ------------------------------------------------------------------ Style
    static class Ui
    {
        public static float Scale = 1f;
        public static int S(float v) { return (int)Math.Round(v * Scale); }
        public static readonly Color Back = Color.FromArgb(28, 33, 31), Panel = Color.FromArgb(39, 46, 43), Raised = Color.FromArgb(52, 61, 57),
            Text = Color.FromArgb(238, 235, 225), Dim = Color.FromArgb(160, 170, 163), Accent = Color.FromArgb(232, 178, 66),
            Dark = Color.FromArgb(30, 26, 14), Bad = Color.FromArgb(240, 140, 118);

        public static Font F(float px, bool bold) { return new Font("Segoe UI", Math.Max(1, px * Scale), bold ? FontStyle.Bold : FontStyle.Regular, GraphicsUnit.Pixel); }
        public static readonly Dictionary<string, Font> cache = new Dictionary<string, Font>();
        public static Font Font(float px, bool bold)
        {
            string k = px + (bold ? "b" : ""); Font f;
            if (!cache.TryGetValue(k, out f)) cache[k] = f = F(px, bold);
            return f;
        }

        public static GraphicsPath Round(Rectangle r, int d)
        {
            var p = new GraphicsPath();
            d = Math.Max(1, Math.Min(d, Math.Min(r.Width, r.Height)));
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        public static void Fill(Graphics g, Rectangle r, int radius, Color c)
        {
            using (var p = Round(r, radius * 2)) using (var b = new SolidBrush(c)) g.FillPath(b, p);
        }
        public static void Line(Graphics g, Rectangle r, int radius, Color c, float w)
        {
            using (var p = Round(r, radius * 2)) using (var pen = new Pen(c, w)) g.DrawPath(pen, p);
        }
        public static void Write(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags align)
        {
            TextRenderer.DrawText(g, s, f, r, c, align | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.NoPadding);
        }

        public static Color ClassColor(string cls)
        {
            if (cls == "") return Raised;
            int h = 0; foreach (char ch in cls.ToLowerInvariant()) h = (h * 31 + ch) & 0xFFFFFF;
            double hue = h % 360, s = 0.42, v = 0.80, c = v * s, x = c * (1 - Math.Abs(hue / 60 % 2 - 1)), m = v - c, r, g, b;
            if (hue < 60) { r = c; g = x; b = 0; } else if (hue < 120) { r = x; g = c; b = 0; } else if (hue < 180) { r = 0; g = c; b = x; }
            else if (hue < 240) { r = 0; g = x; b = c; } else if (hue < 300) { r = x; g = 0; b = c; } else { r = c; g = 0; b = x; }
            return Color.FromArgb((int)((r + m) * 255), (int)((g + m) * 255), (int)((b + m) * 255));
        }
        public static void Badge(Graphics g, Rectangle r, Hero h)
        {
            var img = Icons.For(h);
            if (img != null)
            {
                float k = Math.Min((float)r.Width / img.Width, (float)r.Height / img.Height), w = img.Width * k, t = img.Height * k;
                g.InterpolationMode = InterpolationMode.HighQualityBicubic; g.PixelOffsetMode = PixelOffsetMode.HighQuality;
                g.DrawImage(img, r.X + (r.Width - w) / 2, r.Y + (r.Height - t) / 2, w, t);
                g.PixelOffsetMode = PixelOffsetMode.Default; return;
            }
            var back = ClassColor(h.Class);
            using (var b = new SolidBrush(back)) g.FillEllipse(b, r);
            if (h.Online && Icons.Glyph(g, h.Class, r, Dark, back)) return;
            Write(g, h.Class.Length > 1 ? h.Class.Substring(0, 2) : "?", Font(12, true), r, h.Online ? Dark : Dim, TextFormatFlags.HorizontalCenter);
        }
    }

    class Btn : Button
    {
        public bool On, Primary;
        bool hover;
        public Btn(string text)
        {
            Text = text; FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint, true);
        }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent.BackColor);
            var r = new Rectangle(1, 1, Width - 3, Height - 3);
            bool hot = On || Primary;
            Color c = hot ? Ui.Accent : (hover ? Color.FromArgb(66, 77, 72) : Ui.Raised);
            Ui.Fill(g, r, Ui.S(7), c);
            if (Focused && ShowFocusCues) Ui.Line(g, r, Ui.S(7), Ui.Text, Ui.S(2));
            Ui.Write(g, Text, Ui.Font(13, hot), new Rectangle(Ui.S(6), 0, Width - Ui.S(12), Height), hot ? Ui.Dark : Ui.Text, TextFormatFlags.HorizontalCenter);
        }
    }

    // Liste des personnages : clic = afficher, glisser = reordonner.
    class HeroList : Control
    {
        readonly App app;
        int sel = -1, drag = -1, downY; bool dragging;
        public HeroList(App a)
        {
            app = a; TabStop = true; BackColor = Ui.Back;
            SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.UserPaint | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
            AccessibleName = "Personnages. Entrée affiche la fenêtre, Alt+flèches change l'ordre.";
        }
        public int RowH { get { return Ui.S(54); } }
        Rectangle Row(int i) { return new Rectangle(0, i * RowH, Width - 1, RowH - Ui.S(6)); }
        Rectangle Skip(Rectangle r) { return new Rectangle(r.Right - Ui.S(52), r.Y + (r.Height - Ui.S(20)) / 2, Ui.S(38), Ui.S(20)); }
        Rectangle Star(Rectangle r) { return new Rectangle(r.Right - Ui.S(92), r.Y + (r.Height - Ui.S(28)) / 2, Ui.S(28), Ui.S(28)); }
        Rectangle Pic(Rectangle r) { return new Rectangle(r.X + Ui.S(34), r.Y + (r.Height - Ui.S(38)) / 2, Ui.S(38), Ui.S(38)); }
        Rectangle Team(Rectangle r) { return new Rectangle(r.Right - Ui.S(162), r.Y + (r.Height - Ui.S(26)) / 2, Ui.S(60), Ui.S(26)); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(BackColor);
            var all = app.Roster.All;
            if (all.Count == 0)
            {
                Ui.Write(g, "Aucune fenêtre DOFUS 3 ouverte", Ui.Font(16, true), new Rectangle(0, Ui.S(70), Width, Ui.S(28)), Ui.Text, TextFormatFlags.HorizontalCenter);
                Ui.Write(g, "Lance tes comptes, ils apparaîtront ici tout seuls.", Ui.Font(13, false), new Rectangle(0, Ui.S(100), Width, Ui.S(24)), Ui.Dim, TextFormatFlags.HorizontalCenter);
                return;
            }
            var cycle = app.Roster.Cycle();
            for (int i = 0; i < all.Count; i++)
            {
                var h = all[i]; var r = Row(i);
                bool inCycle = cycle.Contains(h);
                Ui.Fill(g, r, Ui.S(9), dragging && drag == i ? Ui.Raised : Ui.Panel);
                if (h.Hwnd == app.Roster.Last) Ui.Fill(g, new Rectangle(r.X, r.Y + Ui.S(10), Ui.S(4), r.Height - Ui.S(20)), Ui.S(2), Ui.Accent);
                if (Focused && sel == i) Ui.Line(g, new Rectangle(r.X + 1, r.Y + 1, r.Width - 2, r.Height - 2), Ui.S(9), Ui.Dim, 1);
                int n = cycle.IndexOf(h);
                Ui.Write(g, n < 0 ? "–" : (n + 1).ToString(), Ui.Font(14, true), new Rectangle(r.X + Ui.S(8), r.Y, Ui.S(22), r.Height), Ui.Dim, TextFormatFlags.HorizontalCenter);
                Ui.Badge(g, Pic(r), h);
                int w = Team(r).X - r.X - Ui.S(88);
                Ui.Write(g, h.Name, Ui.Font(15, true), new Rectangle(r.X + Ui.S(78), r.Y + Ui.S(5), w, Ui.S(21)), inCycle ? Ui.Text : Ui.Dim, TextFormatFlags.Left);
                Ui.Write(g, h.Online ? h.Class : "Choix du serveur ou du personnage", Ui.Font(12, false), new Rectangle(r.X + Ui.S(78), r.Y + Ui.S(25), w, Ui.S(17)), Ui.Dim, TextFormatFlags.Left);
                if (!h.Online) continue;

                var t = Team(r); Ui.Fill(g, t, Ui.S(6), Ui.Raised);
                Ui.Write(g, "Éq. " + app.Roster.TeamOf(h.Name), Ui.Font(12, false), t, Ui.Text, TextFormatFlags.HorizontalCenter);
                DrawStar(g, Star(r), h.Name == app.Cfg.Leader);
                var s = Skip(r); bool on = !app.Roster.Skipped(h.Name);
                Ui.Fill(g, s, s.Height / 2, on ? Ui.Accent : Ui.Raised);
                int d = s.Height - Ui.S(6);
                using (var b = new SolidBrush(on ? Ui.Dark : Ui.Dim)) g.FillEllipse(b, on ? s.Right - d - Ui.S(3) : s.X + Ui.S(3), s.Y + Ui.S(3), d, d);
            }
        }
        static void DrawStar(Graphics g, Rectangle r, bool on)
        {
            var p = new PointF[10]; float cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f, R = r.Width * 0.38f;
            for (int i = 0; i < 10; i++) { double a = -Math.PI / 2 + i * Math.PI / 5; float q = i % 2 == 0 ? R : R * 0.45f; p[i] = new PointF(cx + (float)Math.Cos(a) * q, cy + (float)Math.Sin(a) * q); }
            if (on) using (var b = new SolidBrush(Ui.Accent)) g.FillPolygon(b, p);
            else using (var pen = new Pen(Ui.Dim, Ui.S(1.4f))) g.DrawPolygon(pen, p);
        }
        int Hit(int y) { int i = y / RowH; return y >= 0 && i < app.Roster.All.Count ? i : -1; }

        protected override void OnMouseDown(MouseEventArgs e)
        {
            Focus(); if (e.Button != MouseButtons.Left) return;
            sel = drag = Hit(e.Y); downY = e.Y; dragging = false; Invalidate();
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            if (drag >= 0 && e.Button == MouseButtons.Left && drag < app.Roster.All.Count && app.Roster.All[drag].Online)
            {
                if (!dragging && Math.Abs(e.Y - downY) > Ui.S(8)) dragging = true;
                if (dragging)
                {
                    int online = app.Roster.All.Count(h => h.Online);
                    int to = Math.Max(0, Math.Min(online - 1, e.Y / RowH));
                    if (to != drag) { app.Roster.Move(app.Roster.All[drag], to); drag = sel = to; app.Changed(false); }
                    Invalidate();
                }
                return;
            }
            Cursor = Hit(e.Y) >= 0 ? Cursors.Hand : Cursors.Default;
            UpdateTip(e.Location);
        }
        readonly ToolTip tip = new ToolTip(); string tipText = "";
        void UpdateTip(Point p)
        {
            int i = Hit(p.Y); string t = "";
            if (i >= 0 && app.Roster.All[i].Online)
            {
                var r = Row(i);
                if (Skip(r).Contains(p)) t = "Inclure dans le défilement";
                else if (Star(r).Contains(p)) t = "Définir comme chef";
                else if (Team(r).Contains(p)) t = "Changer d'équipe";
                else if (Pic(r).Contains(p)) t = "Changer l'image";
                else t = "Clic : afficher. Glisser : changer l'ordre.";
            }
            if (t != tipText) { tipText = t; tip.SetToolTip(this, t); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            int i = drag; bool was = dragging; drag = -1; dragging = false; Invalidate();
            if (was) { app.Changed(true); return; }
            if (i < 0 || i != Hit(e.Y) || i >= app.Roster.All.Count) return;
            var h = app.Roster.All[i]; var r = Row(i);
            if (h.Online && Skip(r).Contains(e.Location)) app.ToggleSkip(h);
            else if (h.Online && Star(r).Contains(e.Location)) app.ToggleLeader(h);
            else if (h.Online && Team(r).Contains(e.Location)) app.ToggleTeam(h);
            else if (h.Online && Pic(r).Contains(e.Location)) app.ImageMenu(h, PointToScreen(e.Location));
            else app.Go(h);
        }
        protected override bool IsInputKey(Keys k) { var c = k & Keys.KeyCode; return c == Keys.Up || c == Keys.Down || base.IsInputKey(k); }
        protected override void OnKeyDown(KeyEventArgs e)
        {
            var all = app.Roster.All; if (all.Count == 0) return;
            int d = e.KeyCode == Keys.Up ? -1 : e.KeyCode == Keys.Down ? 1 : 0;
            sel = Math.Max(0, Math.Min(all.Count - 1, sel));
            if (d != 0 && e.Alt && all[sel].Online)
            {
                int to = Math.Max(0, Math.Min(all.Count(h => h.Online) - 1, sel + d));
                app.Roster.Move(all[sel], to); sel = to; app.Changed(true);
            }
            else if (d != 0) sel = Math.Max(0, Math.Min(all.Count - 1, sel + d));
            else if (e.KeyCode == Keys.Enter) app.Go(all[sel]);
            else if (e.KeyCode == Keys.Space && all[sel].Online) app.ToggleSkip(all[sel]);
            else return;
            e.Handled = true; Invalidate();
        }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    }

    // Petite barre toujours visible. Elle ne prend jamais le focus.
    class Bar : Form
    {
        readonly App app; Point grab; bool moving;
        public Bar(App a)
        {
            app = a; FormBorderStyle = FormBorderStyle.None; ShowInTaskbar = false; TopMost = true; StartPosition = FormStartPosition.Manual;
            AutoScaleMode = AutoScaleMode.None; BackColor = Ui.Back; Text = "WindowsManagerD3 - barre"; DoubleBuffered = true;
        }
        protected override bool ShowWithoutActivation { get { return true; } }
        protected override CreateParams CreateParams { get { var p = base.CreateParams; p.ExStyle |= 0x08000000 | 0x80 | 0x8; return p; } }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win.WM_MOUSEACTIVATE) { m.Result = (IntPtr)Win.MA_NOACTIVATE; return; }
            base.WndProc(ref m);
        }
        int Grip { get { return Ui.S(app.Cfg.BarSize == 2 ? 18 : 15); } }
        readonly List<Rectangle> cells = new List<Rectangle>();
        readonly ToolTip tip = new ToolTip { ShowAlways = true }; string tipText = "";
        Rectangle invite; bool done; System.Windows.Forms.Timer doneTimer;
        public void Copied()
        {
            if (doneTimer == null) { doneTimer = new System.Windows.Forms.Timer { Interval = 1500 }; doneTimer.Tick += delegate { doneTimer.Stop(); done = false; Invalidate(); }; }
            done = true; doneTimer.Stop(); doneTimer.Start(); Invalidate();
        }
        string Label(Hero h) { return Prefix.Strip(h.Name, app.Cfg.Prefix); }
        public void Fit()
        {
            var c = app.Roster.Cycle(); int size = app.Cfg.BarSize, x = Grip, gap = Ui.S(size == 2 ? 4 : 2);
            int h = Ui.S(size == 2 ? 69 : 30);
            cells.Clear();
            foreach (var hero in c)
            {
                int w = size == 2 ? Ui.S(72) : Ui.S(28);
                if (size == 0) w = Ui.S(37) + Math.Min(Ui.S(90), TextRenderer.MeasureText(Label(hero), Ui.Font(12, true), Size.Empty, TextFormatFlags.NoPadding | TextFormatFlags.NoPrefix).Width);
                cells.Add(new Rectangle(x, gap, w, h - 2 * gap - 1)); x += w + gap;
            }
            invite = Rectangle.Empty;
            if (c.Count == 0) x += Ui.S(60);
            else if (app.Roster.InGame().Count > 1) { invite = new Rectangle(x, gap, Ui.S(size == 2 ? 40 : 28), h - 2 * gap - 1); x += invite.Width + gap; }
            Size = new Size(x + Ui.S(1), h);
            var p = new Point(app.Cfg.BarX, app.Cfg.BarY);
            // Si l'ecran a change, on ramene la barre dans une zone visible.
            if (!Screen.AllScreens.Any(s => s.WorkingArea.Contains(new Point(p.X + Ui.S(8), p.Y + Ui.S(8)))))
            { var w = Screen.PrimaryScreen.WorkingArea; p = new Point(w.X + (w.Width - Width) / 2, w.Y); }
            if (!moving) Location = p;
            Invalidate();
        }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias; g.Clear(Ui.Back);
            int size = app.Cfg.BarSize, step = Ui.S(size == 2 ? 9 : 7), top = (Height - 2 * step - Ui.S(3)) / 2;
            using (var b = new SolidBrush(Ui.Dim)) for (int y = 0; y < 3; y++) for (int x = 0; x < 2; x++)
                g.FillEllipse(b, Ui.S(4 + x * 5), top + y * step, Ui.S(3), Ui.S(3));
            var c = app.Roster.Cycle();
            if (c.Count == 0) Ui.Write(g, "Aucun", Ui.Font(12, false), new Rectangle(Grip, 0, Width - Grip, Height), Ui.Dim, TextFormatFlags.HorizontalCenter);
            for (int i = 0; i < c.Count && i < cells.Count; i++)
            {
                var r = cells[i]; bool cur = c[i].Hwnd == app.Roster.Last;
                Ui.Fill(g, r, Ui.S(size == 2 ? 7 : 5), Ui.Panel);
                if (cur) Ui.Line(g, new Rectangle(r.X + 1, r.Y, r.Width - 2, r.Height), Ui.S(size == 2 ? 7 : 5), Ui.Accent, Ui.S(2));
                int d = Ui.S(size == 2 ? 34 : 21);
                if (size == 0) Ui.Badge(g, new Rectangle(r.X + Ui.S(4), r.Y + (r.Height - d) / 2, d, d), c[i]);
                else Ui.Badge(g, new Rectangle(r.X + (r.Width - d) / 2, size == 2 ? r.Y + Ui.S(4) : r.Y + (r.Height - d) / 2, d, d), c[i]);
                if (size == 0) Ui.Write(g, Label(c[i]), Ui.Font(12, cur), new Rectangle(r.X + Ui.S(30), r.Y, r.Width - Ui.S(33), r.Height), Ui.Text, TextFormatFlags.Left);
                if (size == 2) Ui.Write(g, Label(c[i]), Ui.Font(12, cur), new Rectangle(r.X + Ui.S(4), r.Y + Ui.S(39), r.Width - Ui.S(8), Ui.S(17)), Ui.Text, TextFormatFlags.HorizontalCenter);
            }
            if (!invite.IsEmpty) DrawInvite(g, invite);
        }
        // Deux silhouettes et un plus, ou une coche juste apres la copie.
        void DrawInvite(Graphics g, Rectangle r)
        {
            Ui.Fill(g, r, Ui.S(5), done ? Ui.Accent : Ui.Raised);
            float k = Ui.Scale, cx = r.X + r.Width / 2f, cy = r.Y + r.Height / 2f;
            using (var b = new SolidBrush(Ui.Text)) using (var pen = new Pen(done ? Ui.Dark : Ui.Text, 2 * k))
            {
                if (done) { g.DrawLines(pen, new[] { new PointF(cx - 6 * k, cy), new PointF(cx - 2 * k, cy + 4 * k), new PointF(cx + 6 * k, cy - 5 * k) }); return; }
                g.FillEllipse(b, cx - 8 * k, cy - 7 * k, 7 * k, 7 * k); g.FillPie(b, cx - 10.5f * k, cy + 1 * k, 12 * k, 13 * k, 180, 180);
                g.DrawLine(pen, cx + 6.5f * k, cy - 4 * k, cx + 6.5f * k, cy + 5 * k); g.DrawLine(pen, cx + 2 * k, cy + .5f * k, cx + 11 * k, cy + .5f * k);
            }
        }
        int Hit(int x) { return cells.FindIndex(r => x >= r.X && x < r.Right); }
        protected override void OnMouseDown(MouseEventArgs e)
        {
            if (e.Button != MouseButtons.Left) return;
            if (e.X < Grip) { moving = true; grab = e.Location; return; }
            if (invite.Contains(e.Location)) { app.CopyInvite(); return; }
            var c = app.Roster.Cycle(); int i = Hit(e.X);
            if (i >= 0 && i < c.Count) app.Go(c[i]);
        }
        protected override void OnMouseMove(MouseEventArgs e)
        {
            Cursor = moving || e.X < Grip ? Cursors.SizeAll : Cursors.Hand;
            if (moving) { Location = new Point(Left + e.X - grab.X, Top + e.Y - grab.Y); return; }
            var c = app.Roster.Cycle(); int i = Hit(e.X);
            var t = e.X < Grip ? "Glisser pour déplacer" : invite.Contains(e.Location) ? app.InviteTitle() : app.Cfg.BarSize == 1 && i >= 0 && i < c.Count ? Label(c[i]) : "";
            if (t != tipText) { tipText = t; tip.SetToolTip(this, t); }
        }
        protected override void OnMouseUp(MouseEventArgs e)
        {
            if (!moving) return; moving = false; app.Cfg.BarX = Left; app.Cfg.BarY = Top; app.SaveCfg();
        }
    }

    // ----------------------------------------------------- Fenetre principale
    class App : Form
    {
        public readonly Settings Cfg = Settings.Load();
        public readonly Roster Roster;
        static readonly string[] Ids = { "next", "prev", "leader", "team", "show", "invite", "slot1", "slot2", "slot3", "slot4", "slot5", "slot6", "slot7", "slot8" };
        static readonly string[] Names = { "Suivant", "Précédent", "Chef", "Changer d'équipe", "Montrer la fenêtre", "Copier invitation", "Personnage 1", "Personnage 2", "Personnage 3", "Personnage 4", "Personnage 5", "Personnage 6", "Personnage 7", "Personnage 8" };

        readonly List<int> registered = new List<int>();
        readonly HashSet<string> refused = new HashSet<string>();
        readonly Dictionary<string, Btn> keyBtns = new Dictionary<string, Btn>();
        readonly Btn[] tabs = new Btn[3]; readonly Panel[] pages = new Panel[3]; readonly Btn[] teams = new Btn[3], sizes = new Btn[3];
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly System.Windows.Forms.Timer msgTimer = new System.Windows.Forms.Timer();
        readonly HeroList list; readonly Panel scroll; readonly Label status; readonly Bar bar; readonly NotifyIcon tray; readonly TextBox prefix; readonly Btn inviteBtn;
        readonly Win.EventProc onForeground; readonly IntPtr hook;
        string capturing; bool quitting;

        public App()
        {
            using (var g = CreateGraphics()) Ui.Scale = g.DpiX / 96f;
            Roster = new Roster(Cfg);
            Text = "WindowsManagerD3"; AutoScaleMode = AutoScaleMode.None; BackColor = Ui.Back; ForeColor = Ui.Text; Font = Ui.Font(13, false);
            FormBorderStyle = FormBorderStyle.FixedSingle; MaximizeBox = false; StartPosition = FormStartPosition.CenterScreen; KeyPreview = true;
            ClientSize = new Size(Ui.S(480), Ui.S(630));
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { Icon = SystemIcons.Application; }

            string[] tn = { "Personnages", "Raccourcis", "Options" };
            for (int i = 0; i < 3; i++)
            {
                int k = i; tabs[i] = Put(new Btn(tn[i]), this, 16 + i * 151, 14, 146, 36); tabs[i].Click += delegate { Page(k); };
                pages[i] = new Panel { Bounds = new Rectangle(Ui.S(16), Ui.S(62), Ui.S(448), Ui.S(520)), BackColor = Ui.Back, Visible = false }; Controls.Add(pages[i]);
            }

            // Page 1
            string[] gn = { "Tous", "Équipe 1", "Équipe 2" };
            for (int i = 0; i < 3; i++) { int k = i; teams[i] = Put(new Btn(gn[i]), pages[0], i * 92, 0, 88, 32); teams[i].Click += delegate { SetTeam(k); }; }
            var sort = Put(new Btn("Trier la barre des tâches"), pages[0], 276, 0, 172, 32); sort.Click += delegate { SortBar(); };
            inviteBtn = Put(new Btn(""), pages[0], 0, 38, 448, 34); inviteBtn.Click += delegate { CopyInvite(); };
            scroll = new Panel { Bounds = new Rectangle(0, Ui.S(82), Ui.S(448), Ui.S(438)), AutoScroll = true, BackColor = Ui.Back };
            list = new HeroList(this); scroll.Controls.Add(list); pages[0].Controls.Add(scroll);

            // Page 2
            for (int i = 0; i < Ids.Length; i++)
            {
                string id = Ids[i]; int x = i < 6 ? 0 : 228, y = (i < 6 ? i : i - 6) * 46;
                Lab(pages[1], Names[i], x, y, 96, 38, Ui.Text);
                var b = Put(new Btn(""), pages[1], x + 98, y, 120, 38); b.AccessibleName = "Raccourci " + Names[i]; keyBtns[id] = b;
                b.Click += delegate { BeginCapture(id); };
            }
            Lab(pages[1], "Clique sur un raccourci, puis appuie sur la nouvelle combinaison.\nÉchap annule, Suppr retire le raccourci.", 0, 376, 448, 42, Ui.Dim);
            Put(new Btn("Remettre les raccourcis d'origine"), pages[1], 0, 430, 240, 36).Click += delegate { StopCapture(); Cfg.Keys = Settings.DefaultKeys(); SaveCfg(); Rekey(true); };

            // Page 3
            var bBar = Option("Barre flottante", "Change de personnage à la souris. Glisse les points à gauche pour la déplacer.", 0, Cfg.Bar);
            bBar.Click += delegate { Cfg.Bar = bBar.On = !Cfg.Bar; bBar.Text = Cfg.Bar ? "Oui" : "Non"; bBar.Invalidate(); SaveCfg(); ShowBar(); };
            string[] sn = { "Compacte", "Images seules", "Grande" };
            for (int i = 0; i < 3; i++)
            {
                int k = i; var z = sizes[i] = Put(new Btn(sn[i]), pages[2], i * 151, 68, 146, 32); z.On = i == Cfg.BarSize; z.AccessibleName = "Taille de la barre : " + sn[i];
                z.Click += delegate { Cfg.BarSize = k; for (int j = 0; j < 3; j++) { sizes[j].On = j == k; sizes[j].Invalidate(); } SaveCfg(); bar.Fit(); };
            }
                        var bAll = Option("Raccourcis actifs partout", "Sinon, ils ne marchent que dans DOFUS et ici, et restent libres ailleurs.", 118, Cfg.Everywhere);
            bAll.Click += delegate { Cfg.Everywhere = bAll.On = !Cfg.Everywhere; bAll.Text = Cfg.Everywhere ? "Oui" : "Non"; bAll.Invalidate(); SaveCfg(); Rekey(true); };
            Lab(pages[2], "Préfixe à masquer dans la barre", 0, 196, 270, 24, Ui.Text).Font = Ui.Font(15, true);
            Lab(pages[2], "Team-Alba devient Alba. Pour plusieurs préfixes, sépare-les par une virgule.", 0, 221, 270, 42, Ui.Dim);
            prefix = Put(new TextBox { Text = Cfg.Prefix, BorderStyle = BorderStyle.FixedSingle, BackColor = Ui.Raised, ForeColor = Ui.Text, Font = Ui.Font(14, false), AccessibleName = "Préfixe à masquer" }, pages[2], 288, 198, 160, 26);
            prefix.TextChanged += delegate { Cfg.Prefix = prefix.Text; SaveCfg(); bar.Fit(); };
            Put(new Btn("Détecter"), pages[2], 288, 230, 160, 32).Click += delegate
            {
                var found = Prefix.Detect(Roster.All.Where(h => h.Online).Select(h => h.Name).ToList());
                if (found == "") Say("Aucun début de nom en commun parmi les personnages en jeu", true); else prefix.Text = found;
            };
            Lab(pages[2], "Images des classes", 0, 278, 270, 24, Ui.Text).Font = Ui.Font(15, true);
            Lab(pages[2], "Importe tes logos (iop.png, cra.png…) ou clique sur une image de la liste.", 0, 303, 270, 42, Ui.Dim);
            Put(new Btn("Importer des images"), pages[2], 288, 286, 160, 36).Click += delegate { ImportImages(); };
            Lab(pages[2], "Règles du jeu", 0, 358, 448, 24, Ui.Text).Font = Ui.Font(15, true);
            Lab(pages[2], "Conçu pour respecter les CGU d'Ankama : cet outil n'envoie rien au jeu, ne touche à aucun de ses fichiers et ne fait aucune capture d'écran (ni OCR). Il n'est ni validé ni autorisé officiellement par Ankama. Pas de multicompte sur les serveurs monocomptes.", 0, 383, 448, 90, Ui.Dim);

            status = Lab(this, "", 16, 590, 448, 28, Ui.Dim);
            msgTimer.Interval = 4000; msgTimer.Tick += delegate { msgTimer.Stop(); Status(); };

            var menu = new ContextMenuStrip();
            menu.Items.Add("Ouvrir WindowsManagerD3", null, delegate { Reveal(); }); menu.Items.Add("Trier la barre des tâches", null, delegate { SortBar(); });
            menu.Items.Add(new ToolStripSeparator()); menu.Items.Add("Quitter", null, delegate { quitting = true; Close(); });
            tray = new NotifyIcon { Icon = Icon, Text = "WindowsManagerD3", ContextMenuStrip = menu, Visible = true }; tray.DoubleClick += delegate { Reveal(); };

            bar = new Bar(this);
            var force = Handle; // la fenetre doit exister avant d'enregistrer les raccourcis
            onForeground = delegate(IntPtr a, uint ev, IntPtr h, int o, int c, uint t, uint ms) { Foreground(Win.GetForegroundWindow()); };
            hook = Win.SetWinEventHook(Win.EVENT_FOREGROUND, Win.EVENT_FOREGROUND, IntPtr.Zero, onForeground, 0, 0, Win.OUT_OF_CONTEXT);
            timer.Interval = 1000; timer.Tick += delegate { Tick(); }; timer.Start();
            Page(0); Roster.Scan(); Changed(false); Rekey(true); ShowBar();
        }

        // --- construction
        static T Put<T>(T c, Control parent, int x, int y, int w, int h) where T : Control
        { c.Bounds = new Rectangle(Ui.S(x), Ui.S(y), Ui.S(w), Ui.S(h)); parent.Controls.Add(c); return c; }
        static Label Lab(Control p, string t, int x, int y, int w, int h, Color c)
        { return Put(new Label { Text = t, ForeColor = c, BackColor = Ui.Back, Font = Ui.Font(13, false), TextAlign = h > 40 ? ContentAlignment.TopLeft : ContentAlignment.MiddleLeft, UseMnemonic = false }, p, x, y, w, h); }
        Btn Option(string title, string help, int y, bool on)
        {
            Lab(pages[2], title, 0, y, 350, 24, Ui.Text).Font = Ui.Font(15, true); Lab(pages[2], help, 0, y + 25, 350, 42, Ui.Dim);
            var b = Put(new Btn(on ? "Oui" : "Non"), pages[2], 372, y + 6, 76, 36); b.On = on; b.AccessibleName = title; return b;
        }
        void Page(int n)
        {
            StopCapture();
            for (int i = 0; i < 3; i++) { pages[i].Visible = i == n; tabs[i].On = i == n; tabs[i].Invalidate(); }
        }

        // --- etat
        void Tick() { if (Roster.Scan()) Changed(false); Foreground(Win.GetForegroundWindow()); }
        void Foreground(IntPtr h)
        {
            var before = Roster.Last; Roster.Seen(h);
            if (before != Roster.Last) { list.Invalidate(); bar.Invalidate(); }
            Rekey(false);
        }
        public void SaveCfg() { var err = Cfg.Save(); if (err != null) Say("Réglages non enregistrés : " + err, true); }
        public void Changed(bool save)
        {
            if (save) SaveCfg();
            int h = Math.Max(scroll.Height, Roster.All.Count * list.RowH), w = scroll.Width - (h > scroll.Height ? SystemInformation.VerticalScrollBarWidth : 0);
            if (list.Width != w || list.Height != h) list.Size = new Size(w, h);
            for (int i = 0; i < 3; i++) { teams[i].On = i == Cfg.Team; teams[i].Invalidate(); }
            inviteBtn.Text = InviteTitle(); inviteBtn.Invalidate();
            list.Invalidate(); if (Cfg.Bar) bar.Fit(); if (!msgTimer.Enabled) Status();
        }
        void Status()
        {
            if (refused.Count > 0) { status.ForeColor = Ui.Bad; status.Text = "Déjà pris par un autre logiciel : " + string.Join(", ", refused.Select(id => Names[Array.IndexOf(Ids, id)])); return; }
            int n = Roster.All.Count(x => x.Online); status.ForeColor = Ui.Dim;
            status.Text = Roster.All.Count == 0 ? "En attente de DOFUS 3" : n + (n > 1 ? " personnages en jeu, " : " personnage en jeu, ") + Roster.Cycle().Count + " dans le défilement";
        }
        void Say(string t, bool bad) { status.Text = t; status.ForeColor = bad ? Ui.Bad : Ui.Accent; msgTimer.Stop(); msgTimer.Start(); }

        // --- actions
        public void Go(Hero h) { if (h != null && !Roster.Focus(h.Hwnd)) Say("Windows a refusé d'afficher " + h.Name, true); list.Invalidate(); bar.Invalidate(); }
        public void ToggleSkip(Hero h) { if (!Cfg.Skipped.Remove(h.Name)) Cfg.Skipped.Add(h.Name); Changed(true); }
        public void ToggleLeader(Hero h) { Cfg.Leader = Cfg.Leader == h.Name ? "" : h.Name; Changed(true); }
        public void ToggleTeam(Hero h) { Cfg.Teams[h.Name] = Roster.TeamOf(h.Name) == 1 ? 2 : 1; Changed(true); }
        public string InviteTitle()
        {
            var from = Roster.Inviter();
            return "Copier l'invitation de groupe" + (from == null ? "" : " (chef : " + Prefix.Strip(from.Name, Cfg.Prefix) + ")");
        }
        // Met la commande dans le presse-papiers. Rien n'est envoye au jeu : c'est au joueur de la coller.
        public void CopyInvite()
        {
            var from = Roster.Inviter();
            var names = Roster.InGame().Where(h => h != from).Select(h => h.Name).ToList();
            if (names.Count == 0) { Say("Il faut au moins deux personnages en jeu", true); return; }
            bool cut = names.Count > 7;
            try { Clipboard.SetDataObject(Roster.InviteText(names.Take(7).ToList()), true, 5, 60); }
            catch (Exception) { Say("Presse-papiers occupé, réessaie", true); return; }
            bar.Copied(); Say("Copié. Colle dans le chat de " + from.Name + (cut ? " (7 premiers seulement)" : ""), false);
        }
        void SetTeam(int t) { Cfg.Team = t; Changed(true); }
        void SortBar()
        {
            if (!Roster.All.Any(h => h.Online)) { Say("Aucun personnage en jeu à trier", true); return; }
            try { Roster.SortTaskbar(); Say("Barre des tâches triée", false); }
            catch (Exception e) { Say("Tri impossible : " + e.Message, true); }
        }
        // --- images
        const string ImageFilter = "Images|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico";
        void Redraw() { list.Invalidate(); bar.Invalidate(); }
        void Pick(string key, string title)
        {
            using (var d = new OpenFileDialog { Filter = ImageFilter, Title = title })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                try { Icons.Set(key, d.FileName); Say("Image enregistrée", false); }
                catch (Exception) { Say("Cette image n'a pas pu être lue", true); }
                Redraw();
            }
        }
        void Remove(string key)
        {
            try { Icons.Clear(key); } catch (Exception e) { Say("Image non retirée : " + e.Message, true); }
            Redraw();
        }
        public void ImageMenu(Hero h, Point at)
        {
            var m = new ContextMenuStrip(); string ck = Icons.ClassKey(h), hk = Icons.HeroKey(h);
            m.Items.Add("Image pour la classe " + h.Class + "…", null, delegate { Pick(ck, "Image pour la classe " + h.Class); });
            m.Items.Add("Image pour " + h.Name + " seulement…", null, delegate { Pick(hk, "Image pour " + h.Name); });
            if (Icons.Has(ck) || Icons.Has(hk)) m.Items.Add(new ToolStripSeparator());
            if (Icons.Has(ck)) m.Items.Add("Retirer l'image de la classe", null, delegate { Remove(ck); });
            if (Icons.Has(hk)) m.Items.Add("Retirer l'image de " + h.Name, null, delegate { Remove(hk); });
            m.Show(at);
        }
        void ImportImages()
        {
            using (var d = new OpenFileDialog { Filter = ImageFilter, Multiselect = true, Title = "Images nommées d'après les classes" })
            {
                if (d.ShowDialog(this) != DialogResult.OK) return;
                int ok = 0; var no = new List<string>();
                foreach (var f in d.FileNames)
                {
                    var c = Icons.ClassInFile(f);
                    try { if (c == null) throw new ArgumentException(); Icons.Set("classe-" + c, f); ok++; }
                    catch (Exception) { no.Add(Path.GetFileName(f)); }
                }
                Say(ok + (ok > 1 ? " images importées" : " image importée") + (no.Count > 0 ? ". Ignorées : " + string.Join(", ", no) : ""), no.Count > 0);
                Redraw();
            }
        }
        void ShowBar() { if (Cfg.Bar) { bar.Fit(); bar.Show(); bar.Fit(); } else bar.Hide(); }
        void Reveal() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }
        void Run(string id)
        {
            if (id == "next") Go(Roster.Step(1));
            else if (id == "prev") Go(Roster.Step(-1));
            else if (id == "leader") Go(Roster.Leader());
            else if (id == "invite") CopyInvite();
            else if (id == "team") SetTeam(Cfg.Team == 1 ? 2 : 1);
            else if (id == "show") { if (Visible && Win.GetForegroundWindow() == Handle) { var h = Roster.Last; Hide(); Roster.Focus(h); } else Reveal(); }
            else { var c = Roster.Cycle(); int i = id[4] - '1'; if (i < c.Count) Go(c[i]); }
        }

        // --- raccourcis
        void Rekey(bool force)
        {
            var fg = Win.GetForegroundWindow();
            bool want = capturing == null && (Cfg.Everywhere || fg == Handle || Roster.All.Any(h => h.Hwnd == fg));
            if (force || !want) { foreach (int id in registered) Win.UnregisterHotKey(Handle, id); registered.Clear(); }
            if (want && registered.Count == 0)
            {
                var was = refused.Count; refused.Clear();
                for (int i = 0; i < Ids.Length; i++)
                {
                    var k = (Keys)Cfg.Keys[Ids[i]]; if (k == Keys.None) continue;
                    if (Win.RegisterHotKey(Handle, i + 1, Shortcut.Mods(k) | Win.MOD_NOREPEAT, (uint)(k & Keys.KeyCode))) registered.Add(i + 1);
                    else refused.Add(Ids[i]);
                }
                if (was != refused.Count && !msgTimer.Enabled) Status();
            }
            if (force) foreach (var id in Ids) { keyBtns[id].Primary = capturing == id; keyBtns[id].Text = capturing == id ? "Appuie…" : Shortcut.Text(Cfg.Keys[id]); keyBtns[id].Invalidate(); }
        }
        void BeginCapture(string id) { capturing = capturing == id ? null : id; Rekey(true); }
        void StopCapture() { if (capturing != null) { capturing = null; Rekey(true); } }
        protected override bool ProcessCmdKey(ref Message m, Keys data)
        {
            if (capturing == null) return base.ProcessCmdKey(ref m, data);
            var code = data & Keys.KeyCode;
            if (code == Keys.ControlKey || code == Keys.ShiftKey || code == Keys.Menu) return true;
            if (data == Keys.Escape) { StopCapture(); return true; }
            if (data == Keys.Delete) { Cfg.Keys[capturing] = 0; SaveCfg(); StopCapture(); return true; }
            var why = Shortcut.Problem(data);
            if (why != null) { Say(why, true); return true; }
            foreach (var id in Ids) if (id != capturing && Cfg.Keys[id] == (int)data) { Cfg.Keys[id] = 0; Say("Raccourci retiré de « " + Names[Array.IndexOf(Ids, id)] + " »", false); }
            Cfg.Keys[capturing] = (int)data; SaveCfg(); StopCapture();
            return true;
        }
        protected override void OnDeactivate(EventArgs e) { StopCapture(); base.OnDeactivate(e); }
        protected override void WndProc(ref Message m)
        {
            if (m.Msg == Win.WM_HOTKEY) { int i = m.WParam.ToInt32() - 1; if (i >= 0 && i < Ids.Length) Run(Ids[i]); return; }
            if (m.Msg == Program.ShowMessage && m.Msg != 0) { Reveal(); return; }
            base.WndProc(ref m);
        }
        // La croix range WindowsManagerD3 a cote de l'heure. "Quitter" et l'arret de Windows le ferment vraiment.
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!quitting && e.CloseReason == CloseReason.UserClosing)
            {
                e.Cancel = true; StopCapture(); Hide();
                if (!Cfg.TrayTold)
                {
                    Cfg.TrayTold = true; SaveCfg();
                    tray.ShowBalloonTip(5000, "WindowsManagerD3 reste actif", "Double-clique sur son icône à côté de l'heure pour le rouvrir. Clic droit puis Quitter pour le fermer.", ToolTipIcon.Info);
                }
            }
            base.OnFormClosing(e);
        }
        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            timer.Stop(); Win.UnhookWinEvent(hook);
            foreach (int id in registered) Win.UnregisterHotKey(Handle, id);
            tray.Visible = false; tray.Dispose(); base.OnFormClosed(e);
        }
    }

    static class Program
    {
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int RegisterWindowMessage(string s);
        // Sert uniquement a reveiller une autre instance de WindowsManagerD3 (message prive, ignore par les autres programmes).
        [DllImport("user32.dll")] static extern bool SendNotifyMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindow(string cls, string title);
        public static int ShowMessage;

        [STAThread]
        static void Main()
        {
            ShowMessage = RegisterWindowMessage("WindowsManagerD3.Afficher");
            bool first;
            using (var mutex = new Mutex(true, "WindowsManagerD3.InstanceUnique", out first))
            {
                if (!first)
                {
                    var h = FindWindow(null, "WindowsManagerD3");
                    if (h != IntPtr.Zero) SendNotifyMessage(h, ShowMessage, IntPtr.Zero, IntPtr.Zero);
                    return;
                }
                Win.SetProcessDPIAware();
                Application.EnableVisualStyles(); Application.SetCompatibleTextRenderingDefault(false);
                Application.Run(new App());
            }
        }
    }
}
