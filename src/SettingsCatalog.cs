namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Where settings are kept, so tests can use memory instead of HKCU\Software\PatchVice.
    public interface ISettingStore
    {
        string Get(string name);
        // A null value removes the setting, so its default applies again.
        void Set(string name, string value);
    }

    public sealed class MemorySettingStore : ISettingStore
    {
        public readonly Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Get(string name)
        {
            string v;
            return Values.TryGetValue(name, out v) ? v : null;
        }

        public void Set(string name, string value)
        {
            if (value == null) Values.Remove(name);
            else Values[name] = value;
        }
    }

    // One subject of the Settings window.
    public sealed class SettingPage
    {
        public string Id, Title, Summary;
    }

    // One setting as Settings shows and finds it.
    public sealed class SettingDef
    {
        public string Id, Page, Title, Summary, More, Keywords;
        // The title of the row when another part of PatchVice makes the row, such as Updates.
        public string Row;
        // The values under HKCU\Software\PatchVice and what each is when nothing is saved. Only settings with
        // defaults get the changed mark and are reset. Highlight rules, folders and recent files have none.
        public string[] Keys = new string[0];
        public string[] Defaults = new string[0];

        public bool Resettable
        {
            get { return Keys.Length > 0 && Defaults.Length == Keys.Length; }
        }

        public bool Changed(ISettingStore s)
        {
            if (!Resettable || s == null) return false;
            for (int i = 0; i < Keys.Length; i++)
            {
                if (!Same(s.Get(Keys[i]), Defaults[i])) return true;
            }
            return false;
        }

        // Removes the saved values, so the defaults apply again.
        public int Reset(ISettingStore s)
        {
            if (!Resettable || s == null) return 0;
            int n = 0;
            foreach (string k in Keys)
            {
                if (s.Get(k) == null) continue;
                s.Set(k, null);
                n++;
            }
            return n;
        }

        // Nothing saved is the default. Yes and no are kept as 1 and 0, and some older values as true and false.
        static bool Same(string value, string fallback)
        {
            if (value == null) return true;
            string v = value.Trim();
            if (fallback == "1" || fallback == "0")
            {
                bool on = v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
                bool off = v == "0" || string.Equals(v, "false", StringComparison.OrdinalIgnoreCase);
                if (on || off) return on == (fallback == "1");
            }
            return string.Equals(v, fallback, StringComparison.OrdinalIgnoreCase);
        }
    }

    // The settings sections of the Settings page that PatchVice itself has, and every setting on them, in the order they are shown.
    // The sections of the other pages (the Intune sign-in and so on) come from SettingsRegistry.
    public static class SettingsCatalog
    {
        public const string Appearance = "appearance", Files = "files", Updates = "updates", Privacy = "privacy";

        public static readonly SettingPage[] Pages =
        {
            P(Appearance, "Appearance", "The theme, the sidebar and the page PatchVice starts on."),
            P(Files, "Files", "Where output goes and the list of recent files."),
            P(Updates, "Updates", "The version you have and the newest one on GitHub."),
            P(Privacy, "Privacy", "What PatchVice keeps on this PC and what it sends."),
        };

        public static readonly SettingDef[] All =
        {
            // Appearance
            D("theme", Appearance, "Theme", "The colours of PatchVice.",
                "System follows the Windows app mode. Terminal and Amber look like old green and amber screens, with numbers in a monospace font.",
                "appearance colour color dark light vice terminal amber synthwave system", PrefKeys.Theme, Palettes.Default),
            D("sidebar", Appearance, "Fold the sidebar", "Show only the icons of the sidebar. It also folds by itself when the window is narrower than 1200 pixels.",
                "Ctrl+B folds or unfolds it.", "sidebar fold icons narrow collapse", PrefKeys.SidebarFolded, "0"),
            D("startpage", Appearance, "Start page", "Open Home, or the page you used last.",
                "A file on the command line opens on its own page instead.", "start open last home landing", PrefKeys.StartPage, "home"),

            // Files
            D("outputfolder", Files, "Default output folder", "Where reports, exports and .intunewin files are written when you do not choose a folder.",
                "Empty means the Documents folder.", "save build output folder directory path", PrefKeys.OutputFolder, null),
            D("recent", Files, "Recent files", "The files on the command palette.",
                "Clear removes them all, except the ones you pinned.", "history clear forget pins"),

            // Updates
            D("updatecheck", Updates, "Check for updates when PatchVice opens", "When PatchVice opens, and then every 6 hours while it is open, it asks GitHub for the latest version, but at most once in 4 hours.",
                "The Home page shows the version you have, how it was installed, when it last checked, and a note and an Update button when there is a newer one. Nothing is installed until you press Update. Nothing about you or your files is sent. Never in a screenshot run, as SYSTEM, in Windows PE, during Windows setup or the ESP, or while a task sequence runs. Administrators can turn it off for everyone with the DWORD DisableUpdateCheck = 1 under HKLM\\SOFTWARE\\Policies\\PatchVice.",
                "github version release policy", PrefKeys.UpdateCheck, "1"),
            Row(D("updates", Updates, "Updates", "The version you have and the newest on GitHub, with Check now and Install.", null, "github version release install download"), "Updates"),
            D("releasepage", Updates, "Release page", "The releases of PatchVice on GitHub.", null, "github download msi exe release"),
            D("whatsnew", Updates, "What's new", "Read what changed in this version and the ones before it.", null, "changelog notes release"),

            // Privacy
            D("settingsstore", Privacy, "Where settings are stored", "Settings are kept for your Windows account in the registry.", null, "registry hkcu"),
            D("sends", Privacy, "What PatchVice sends", "Only what a feature you use needs, to the place it needs.",
                "GitHub: which version is the latest, when PatchVice opens (at most once in 4 hours) and every 6 hours while it is open, and the download when you choose Install. The vendor catalogs and downloads go to Dell, HP or Lenovo only (downloads.dell.com, dl.dell.com, hpia.hpcloud.hp.com, ftp.hp.com, ftp.ext.hp.com, download.lenovo.com), or to the mirror your administrator set; the model of this PC is part of the catalog address, and every download is checked against the vendor's hash. Microsoft Graph: only what the Fleet and Packages pages read or publish after you sign in, and the group names you type when Look up groups is on. The author of PatchVice gets nothing, unless you turn on anonymous usage data below.",
                "privacy network github graph intune dell hp lenovo catalog download"),
            D("usagedata", Privacy, "Send anonymous usage data", UsageText.Setting, UsageText.SettingMore,
                "usage data telemetry analytics statistics anonymous crash privacy", "UsageData", null),
            D("usagesent", Privacy, "What is sent", "The exact text of the next message and your anonymous install ID.", null,
                "usage data telemetry analytics statistics anonymous json id"),
            D("report", Privacy, "Report a problem", "Fill in a short form that opens a GitHub issue, with what you see before anything leaves.", null,
                "bug issue feedback feature help github"),
            D("resetall", Privacy, "Reset all settings", "Put back every default. The recent files are removed too.",
                null, "delete registry clear everything"),
        };

        static SettingPage P(string id, string title, string summary)
        {
            SettingPage p = new SettingPage();
            p.Id = id;
            p.Title = title;
            p.Summary = summary;
            return p;
        }

        // keyDefault holds pairs of a key and its default. A null default means the value has none, so it is not reset.
        static SettingDef D(string id, string page, string title, string summary, string more, string keywords, params string[] keyDefault)
        {
            SettingDef d = new SettingDef();
            d.Id = id;
            d.Page = page;
            d.Title = title;
            d.Summary = summary;
            d.More = more;
            d.Keywords = keywords;
            List<string> keys = new List<string>(), defaults = new List<string>();
            for (int i = 0; i + 1 < keyDefault.Length; i += 2)
            {
                keys.Add(keyDefault[i]);
                if (keyDefault[i + 1] != null) defaults.Add(keyDefault[i + 1]);
            }
            d.Keys = keys.ToArray();
            d.Defaults = defaults.ToArray();
            return d;
        }

        static SettingDef Row(SettingDef d, string row)
        {
            d.Row = row;
            return d;
        }

        public static SettingPage Page(string id)
        {
            foreach (SettingPage p in Pages) if (string.Equals(p.Id, id, StringComparison.OrdinalIgnoreCase)) return p;
            return null;
        }

        public static SettingDef Find(string id)
        {
            foreach (SettingDef d in All) if (d.Id == id) return d;
            return null;
        }

        public static List<SettingDef> On(string page)
        {
            List<SettingDef> l = new List<SettingDef>();
            foreach (SettingDef d in All) if (d.Page == page) l.Add(d);
            return l;
        }

        public static bool Resettable(string page)
        {
            foreach (SettingDef d in On(page)) if (d.Resettable) return true;
            return false;
        }

        public static List<SettingDef> ChangedOn(string page, ISettingStore s)
        {
            List<SettingDef> l = new List<SettingDef>();
            foreach (SettingDef d in On(page)) if (d.Changed(s)) l.Add(d);
            return l;
        }

        // Puts back the defaults of one subject. Returns how many saved values were removed.
        public static int Reset(string page, ISettingStore s)
        {
            int n = 0;
            foreach (SettingDef d in On(page)) n += d.Reset(s);
            return n;
        }

        // Settings whose name, description or subject has every word of the text. Names that match come first.
        public static List<SettingDef> Search(string text)
        {
            List<SettingDef> hits = new List<SettingDef>();
            string q = (text ?? "").Trim().ToLowerInvariant();
            if (q.Length == 0) return hits;
            string[] words = q.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries);
            List<int> ranks = new List<int>();
            foreach (SettingDef d in All)
            {
                string title = d.Title.ToLowerInvariant();
                SettingPage p = Page(d.Page);
                string all = title + " " + (d.Summary ?? "") + " " + (d.More ?? "") + " " + (d.Keywords ?? "") + " " + (p != null ? p.Title : "");
                all = all.ToLowerInvariant();
                bool every = true, inTitle = true;
                foreach (string w in words)
                {
                    if (all.IndexOf(w, StringComparison.Ordinal) < 0) every = false;
                    if (title.IndexOf(w, StringComparison.Ordinal) < 0) inTitle = false;
                }
                if (!every) continue;
                int rank = title == q ? 0 : title.StartsWith(q, StringComparison.Ordinal) ? 1 : inTitle ? 2 : 3;
                int at = 0;
                while (at < hits.Count && ranks[at] <= rank) at++;
                hits.Insert(at, d);
                ranks.Insert(at, rank);
            }
            return hits;
        }
    }

    // The settings store of the user: HKCU\Software\PatchVice.
    public sealed class PrefsSettingStore : ISettingStore
    {
        public string Get(string name) { return Settings.Get(name); }

        public void Set(string name, string value)
        {
            if (value == null) Settings.Remove(name);
            else Settings.Set(name, value);
        }
    }
}
