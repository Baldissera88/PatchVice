namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using System.Xml;

    // The command palette ranking, the recent list, the command line, the settings catalog, the policy files and the issue forms.
    public static class ShellPartsTests
    {
        public static void Run()
        {
            Ranking();
            Recents();
            Options();
            Catalog();
            PolicyFiles();
            IssueForms();
        }

        static CommandEntry E(string group, string title, string detail, string keywords)
        {
            CommandEntry e = new CommandEntry();
            e.Group = group;
            e.Title = title;
            e.Detail = detail;
            e.Keywords = keywords;
            return e;
        }

        static void Ranking()
        {
            List<CommandEntry> all = new List<CommandEntry>();
            all.Add(E(CommandGroups.GoTo, "Analyze", "Look at an installer", "inspect"));
            all.Add(E(CommandGroups.GoTo, "MSI editor", "Edit tables and transforms", "mst orca"));
            all.Add(E(CommandGroups.GoTo, "Build MSI", "Make an MSI package", "wix"));
            all.Add(E(CommandGroups.Actions, "Save project", "Save the form", ""));
            all.Add(E(CommandGroups.PatchVice, "Report a problem", "Open the form", "bug"));
            all.Add(E(CommandGroups.Settings, "Theme", "The colours of PatchVice", "dark light"));

            T.Check(CommandSearch.Score("", all[0]) == 0, "empty query scores 0");
            T.Check(CommandSearch.Score("zzz", all[0]) < 0, "no match is negative");
            T.Check(CommandSearch.Score("ana", all[0]) > CommandSearch.Score("inspect", all[0]), "title prefix beats keyword");
            T.Check(CommandSearch.Score("analyze", all[0]) > CommandSearch.Score("ana", all[0]), "whole title beats prefix");
            T.Check(CommandSearch.Score("msi", all[2]) > 0, "msi matches Build MSI");
            T.Check(CommandSearch.Score("msi edit", all[1]) > 0, "two words match");
            T.Check(CommandSearch.Score("msi zzz", all[1]) < 0, "every word is needed");
            T.Check(CommandSearch.InInitials("build msi", "bm"), "initials bm");
            T.Check(!CommandSearch.InInitials("build msi", "mb"), "initials keep order");

            List<CommandEntry> hits = CommandSearch.Search("msi", all, 12);
            T.Check(hits.Count >= 2, "msi finds entries");
            T.Equal("MSI editor", hits[0].Title, "MSI editor first for msi");
            hits = CommandSearch.Search("bug", all, 12);
            T.Check(hits.Count == 1 && hits[0].Title == "Report a problem", "keyword finds Report a problem");
            T.Check(CommandSearch.Search("msi", all, 1).Count == 1, "max is kept");
            List<CommandEntry> first = CommandSearch.Search("", all, 12);
            bool hasSetting = false;
            foreach (CommandEntry c in first) if (c.Group == CommandGroups.Settings) hasSetting = true;
            T.Check(!hasSetting, "settings only show for a search");
            T.Check(CommandGroups.Order(CommandGroups.GoTo) < CommandGroups.Order(CommandGroups.Settings), "group order");
        }

        static void Recents()
        {
            DateTime t0 = new DateTime(2026, 5, 1, 10, 0, 0, DateTimeKind.Utc);
            List<RecentItem> l = new List<RecentItem>();
            l = RecentFiles.Added(l, @"C:\Demo\Example Notes.msi", "msi-editor", t0);
            l = RecentFiles.Added(l, @"C:\Demo\Sample Sync.msi", "analyze", t0.AddMinutes(1));
            T.Equal(2, l.Count, "two items");
            T.Equal(@"C:\Demo\Sample Sync.msi", l[0].Path, "newest first");
            l = RecentFiles.Added(l, @"C:\Demo\Example Notes.msi", "msi-editor", t0.AddMinutes(2));
            T.Equal(@"C:\Demo\Example Notes.msi", l[0].Path, "opened again moves to top");
            T.Equal(2, l.Count, "no duplicate");
            l = RecentFiles.Pinned(l, @"C:\Demo\Sample Sync.msi", true);
            T.Equal(@"C:\Demo\Sample Sync.msi", l[0].Path, "pinned first");
            l = RecentFiles.Added(l, @"C:\Demo\Demo Viewer.msi", "analyze", t0.AddMinutes(3));
            T.Equal(@"C:\Demo\Sample Sync.msi", l[0].Path, "pinned stays first");
            T.Check(l[0].Pinned, "pin is kept");

            List<RecentItem> many = new List<RecentItem>();
            for (int i = 0; i < 30; i++) many = RecentFiles.Added(many, @"C:\Demo\f" + i + ".msi", "analyze", t0.AddMinutes(i));
            T.Equal(RecentFiles.Max, many.Count, "list is capped");
            T.Equal(@"C:\Demo\f29.msi", many[0].Path, "newest kept");

            RecentItem back = RecentFiles.Parse(RecentFiles.Format(l[0]));
            T.Check(back != null && back.Path == l[0].Path && back.Pinned && back.PageId == l[0].PageId && back.Utc == l[0].Utc, "format and parse round trip");
            RecentItem withBar = new RecentItem();
            withBar.Path = @"C:\Demo\a|b.msi";
            withBar.PageId = "analyze";
            withBar.Utc = t0;
            T.Equal(withBar.Path, RecentFiles.Parse(RecentFiles.Format(withBar)).Path, "a bar in the path survives");
            T.Check(RecentFiles.Parse("garbage") == null, "garbage does not parse");
            T.Equal(l.Count, RecentFiles.ParseAll(RecentFiles.FormatAll(l)).Count, "list round trip");
            T.Equal(1, RecentFiles.Removed(l, @"C:\Demo\Sample Sync.msi").Count < l.Count ? 1 : 0, "remove");
            List<RecentItem> cleared = RecentFiles.Cleared(l);
            T.Equal(1, cleared.Count, "clear keeps the pinned");
            T.Equal(1, RecentFiles.Search(l, "viewer").Count, "search by name");
            T.Equal("Demo Viewer.msi", RecentFiles.Search(l, "viewer")[0].Label, "label is the file name");
        }

        static void Options()
        {
            StartOptions o = StartOptions.Parse(new string[] { @"C:\Demo\Example.intunewin", "--page", "Updates", "--theme", "Vice", "--fold", "--size", "1200x800", "--shot", "a.png", "--select", "summary" });
            T.Equal(1, o.Paths.Length, "one path");
            T.Equal("updates", o.Page, "page lower case");
            T.Equal("Vice", o.Theme, "theme");
            T.Check(o.Fold, "fold");
            T.Equal(1200, o.Size.Width, "size width");
            T.Equal("a.png", o.Shot, "shot");
            T.Equal("summary", o.Select, "select");
            T.Equal(0, o.Ignored.Count, "nothing ignored");

            o = StartOptions.Parse(new string[] { "--compare", "a.msi", "b.msi" });
            T.Check(o.Ignored.Count == 1 && o.Paths.Length == 2, "--compare is not an option of PatchVice: noted, files kept");
            o = StartOptions.Parse(new string[] { "--page=updates" });
            T.Equal("updates", o.Page, "--key=value");
            o = StartOptions.Parse(new string[] { "--nonsense", "--size", "10x10" });
            T.Check(o.Ignored.Count >= 1 && o.IgnoredNote() != null, "unknown options are noted, not an error");
            T.Check(StartOptions.Parse(null).Paths.Length == 0, "null arguments");
        }

        static void Catalog()
        {
            Dictionary<string, bool> ids = new Dictionary<string, bool>();
            foreach (SettingDef d in SettingsCatalog.All)
            {
                T.Check(!ids.ContainsKey(d.Id), "setting id is unique: " + d.Id);
                ids[d.Id] = true;
                T.Check(SettingsCatalog.Page(d.Page) != null, "setting " + d.Id + " has a page");
                T.Check(!string.IsNullOrEmpty(d.Title), "setting " + d.Id + " has a title");
            }
            T.Check(SettingsCatalog.Search("theme").Count > 0, "search finds theme");
            T.Equal(0, SettingsCatalog.Search("").Count, "empty search");
            T.Check(SettingsCatalog.Search("usage").Count > 0, "search finds usage data");
        }

        static string Root()
        {
            string d = Directory.GetCurrentDirectory();
            for (int i = 0; i < 4 && d != null; i++)
            {
                if (File.Exists(Path.Combine(d, "policy" + Path.DirectorySeparatorChar + "PatchVice.admx"))) return d;
                d = Path.GetDirectoryName(d);
            }
            return null;
        }

        static void PolicyFiles()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            XmlDocument admx = new XmlDocument();
            admx.Load(Path.Combine(root, @"policy" + Path.DirectorySeparatorChar + "PatchVice.admx"));
            XmlDocument adml = new XmlDocument();
            adml.Load(Path.Combine(root, @"policy" + Path.DirectorySeparatorChar + "en-US" + Path.DirectorySeparatorChar + "PatchVice.adml"));
            XmlNamespaceManager na = new XmlNamespaceManager(admx.NameTable);
            na.AddNamespace("p", "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions");
            XmlNamespaceManager nl = new XmlNamespaceManager(adml.NameTable);
            nl.AddNamespace("p", "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions");

            Dictionary<string, string> values = new Dictionary<string, string>();
            foreach (XmlNode p in admx.SelectNodes("//p:policy", na))
            {
                string pk = p.Attributes["key"].Value;
                T.Check(pk == @"Software\Policies\PatchVice" || pk == @"Software\Policies\PatchVice\Smart" || pk == @"Software\Policies\PatchVice\BiosSettings", "policy key of " + p.Attributes["name"].Value);
                foreach (XmlNode v in p.SelectNodes("@valueName | .//@valueName", na)) values[v.Value] = p.Attributes["name"].Value;
                string dn = Regex.Match(p.Attributes["displayName"].Value, @"\$\(string\.(.+)\)").Groups[1].Value;
                string ex = Regex.Match(p.Attributes["explainText"].Value, @"\$\(string\.(.+)\)").Groups[1].Value;
                T.Check(adml.SelectSingleNode("//p:string[@id='" + dn + "']", nl) != null, "ADML has " + dn);
                T.Check(adml.SelectSingleNode("//p:string[@id='" + ex + "']", nl) != null, "ADML has " + ex);
            }
            foreach (System.Reflection.FieldInfo f in typeof(PolicyNames).GetFields())
            {
                if (!f.IsLiteral || f.Name == "Key") continue;
                string v = (string)f.GetRawConstantValue();
                T.Check(values.ContainsKey(v), "ADMX has a policy for " + v);
            }
            T.Equal(PolicyNames.Key, @"SOFTWARE\Policies\PatchVice", "policy key constant");
            // 1.3: every new policy is there, under the key its reader uses.
            string[] main13 = { "Advisories", "AdvisoryOnline", "ProvisionTimeoutMinutes", "ProvisionMaxItemMB", "DriverBackup", "DriverBackupMaxMB", "LockTray", "ServiceTray" };
            string[] smart13 = { "SecurityFixesSkipWait", "SecuritySkipWaitCvss", "AutoRollback" };
            string[] bios13 = { "SecureBoot", "Tpm", "TpmActivation", "Virtualization", "VtD", "KernelDmaProtection", "BootFromUsb", "BootFromNetwork", "WakeOnLan",
                "ThunderboltSecurity", "AdminPasswordSet", "BootOrder", "BiosSettingsEnforce", "BiosPasswordFile" };
            Check13(admx, na, main13, @"Software\Policies\PatchVice");
            Check13(admx, na, smart13, @"Software\Policies\PatchVice\Smart");
            Check13(admx, na, bios13, @"Software\Policies\PatchVice\BiosSettings");
            foreach (string c in new string[] { "PatchViceAdvisories", "PatchViceBios", "PatchViceRollback", "PatchViceProvisioning", "PatchViceService" })
                T.Check(admx.SelectSingleNode("//p:category[@name='" + c + "']", na) != null, "category " + c);
            // The names of the readers: the constants of the Policy partial classes are in the ADMX.
            T.Equal(Policy.SecurityFixesSkipWaitName, "SecurityFixesSkipWait", "reader name SecurityFixesSkipWait");
            T.Equal(Policy.BiosEnforceName, "BiosSettingsEnforce", "reader name BiosSettingsEnforce");
            T.Equal(Policy.ProvisionMaxSizeName, "ProvisionMaxItemMB", "reader name ProvisionMaxItemMB");
            T.Equal(Policy.BiosSubKey, "BiosSettings", "bios sub key");
            // The enum of a BIOS setting writes the strings On and Off.
            XmlNode sb = admx.SelectSingleNode("//p:policy[@name='SecureBoot']//p:enum", na);
            T.Check(sb != null && sb.SelectNodes(".//p:string", na).Count == 2 && sb.InnerText.Contains("On") && sb.InnerText.Contains("Off"), "SecureBoot is an On/Off list");
            // Limits of the numbers match the readers.
            XmlNode cv = admx.SelectSingleNode("//p:policy[@name='SecuritySkipWaitCvss']//p:decimal", na);
            T.Check(cv != null && cv.Attributes["minValue"].Value == "1" && cv.Attributes["maxValue"].Value == "10", "SecuritySkipWaitCvss 1 to 10");
            XmlNode pt = admx.SelectSingleNode("//p:policy[@name='ProvisionTimeoutMinutes']//p:decimal", na);
            T.Check(pt != null && pt.Attributes["minValue"].Value == "1" && pt.Attributes["maxValue"].Value == "720", "ProvisionTimeoutMinutes 1 to 720");
            // Every presentation the ADMX points to exists in the ADML.
            foreach (XmlNode p in admx.SelectNodes("//p:policy[@presentation]", na))
            {
                string pid = Regex.Match(p.Attributes["presentation"].Value, @"\$\(presentation\.(.+)\)").Groups[1].Value;
                T.Check(adml.SelectSingleNode("//p:presentation[@id='" + pid + "']", nl) != null, "ADML has presentation " + pid);
            }
            foreach (XmlNode ci in admx.SelectNodes("//p:category", na))
            {
                string cn = Regex.Match(ci.Attributes["displayName"].Value, @"\$\(string\.(.+)\)").Groups[1].Value;
                T.Check(adml.SelectSingleNode("//p:string[@id='" + cn + "']", nl) != null, "ADML has category text " + cn);
            }
            foreach (XmlNode s in adml.SelectNodes("//p:string", nl))
                T.Check(s.InnerText.IndexOf("Contoso", StringComparison.OrdinalIgnoreCase) < 0, "no real company in " + s.Attributes["id"].Value);
        }

        static void Check13(XmlDocument admx, XmlNamespaceManager na, string[] names, string key)
        {
            foreach (string n in names)
            {
                XmlNode p = admx.SelectSingleNode("//p:policy[@name='" + n + "']", na);
                T.Check(p != null, "ADMX has the policy " + n);
                if (p == null) continue;
                T.Equal(key, p.Attributes["key"].Value, "key of " + n);
                T.Check(p.SelectSingleNode("@valueName | .//@valueName", na) != null, "value name of " + n);
            }
        }

        static List<string> FormIds(string file)
        {
            List<string> ids = new List<string>();
            foreach (Match m in Regex.Matches(File.ReadAllText(file), @"^\s+id:\s*(\S+)\s*$", RegexOptions.Multiline)) ids.Add(m.Groups[1].Value);
            return ids;
        }

        static void IssueForms()
        {
            string root = Root();
            if (root == null) { T.Skip("issue forms not found"); return; }
            string dir = Path.Combine(root, ".github" + Path.DirectorySeparatorChar + "ISSUE_TEMPLATE");
            List<string> bug = FormIds(Path.Combine(dir, Feedback.BugTemplate));
            ProblemReport r = new ProblemReport();
            foreach (FeedbackField f in r.Fields()) T.Check(bug.Contains(f.Id), "bug form has field " + f.Id);
            List<string> feat = FormIds(Path.Combine(dir, Feedback.FeatureTemplate));
            foreach (FeedbackField f in new FeatureWish().Fields()) T.Check(feat.Contains(f.Id), "feature form has field " + f.Id);
        }
    }
}
