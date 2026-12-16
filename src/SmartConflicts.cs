namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // What the detector reads. Real ones are in SmartConflictsReal.cs; tests use fakes. None of them may throw.
    public interface IConflictRegistry
    {
        // A value under HKLM (path without the hive), or null when the key or the value is missing.
        object Get(string path, string name);
        // The value names of a key; empty when the key is missing.
        List<string> ValueNames(string path);
        bool KeyExists(string path);
    }

    public interface IConflictTasks
    {
        // The scheduled tasks as paths like \Lenovo\System Update\TVSUUpdateTask.
        List<string> Names();
    }

    public interface IConflictApps
    {
        List<InstalledApp> Apps();
    }

    // Finds other tools that also install drivers, BIOS or firmware on this PC, so two update sources do not fight.
    // Read only. A source that cannot be read counts as "not found".
    public static class SmartConflicts
    {
        public const string PolicyName = "WarnUpdateSourceConflicts";

        public const string WindowsUpdateDrivers = "WindowsUpdateDrivers";
        public const string DellCommandUpdate = "DellCommandUpdate";
        public const string HpSupportAssistant = "HpSupportAssistant";
        public const string HpImageAssistant = "HpImageAssistant";
        public const string LenovoVantage = "LenovoVantage";
        public const string LenovoSystemUpdate = "LenovoSystemUpdate";
        public const string LenovoThinInstaller = "LenovoThinInstaller";

        const string WuPolicy = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        const string WuPolicyAu = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
        const string WuMdm = @"SOFTWARE\Microsoft\PolicyManager\current\device\Update";
        const string DellRoot = @"SOFTWARE\Dell\UpdateService";
        const string DellSchedule = @"SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule";
        const string DellPolicyRoot = @"SOFTWARE\Policies\Dell\UpdateService";
        const string DellPolicySchedule = @"SOFTWARE\Policies\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule";
        const string VantagePolicy = @"SOFTWARE\Policies\Lenovo\Commercial Vantage";

        // The policy WarnUpdateSourceConflicts (default on). Off only for 0 or "0".
        public static bool WarningsOn(Func<string, object> policy)
        {
            object v = null;
            try { if (policy != null) v = policy(PolicyName); }
            catch (Exception) { v = null; }
            int? n = Int(v);
            return !(n.HasValue && n.Value == 0);
        }

        public static List<UpdateSourceConflict> Detect(Vendor vendor, IConflictRegistry reg, IConflictTasks tasks, IConflictApps apps)
        {
            List<UpdateSourceConflict> l = new List<UpdateSourceConflict>();
            Safe(l, delegate { return WindowsUpdate(reg); });
            Safe(l, delegate { return Dell(reg, apps); });
            Safe(l, delegate { return HpSupport(vendor, apps); });
            Safe(l, delegate { return HpImage(tasks); });
            Safe(l, delegate { return Vantage(vendor, reg, apps); });
            Safe(l, delegate { return TaskConflict(tasks, LenovoSystemUpdate, new string[] { "tvsuupdatetask", "tvsu_admincommandline", "\\lenovo\\system update\\" },
                "Lenovo System Update also installs updates on a schedule.",
                "Remove the scheduled task, or uninstall Lenovo System Update (or its Thin Installer script) from PCs that use Smart updates.", "scheduled task "); });
            Safe(l, delegate { return TaskConflict(tasks, LenovoThinInstaller, new string[] { "thininstaller" },
                "Lenovo Thin Installer also installs updates on a schedule.",
                "Remove the scheduled task that runs ThinInstaller, or the script or package that makes it, on PCs that use Smart updates.", "scheduled task "); });
            return l;
        }

        delegate UpdateSourceConflict Finder();

        static void Safe(List<UpdateSourceConflict> l, Finder f)
        {
            try
            {
                UpdateSourceConflict c = f();
                if (c != null) l.Add(c);
            }
            catch (Exception) { }
        }

        // ---------- helpers ----------

        public static int? Int(object v)
        {
            if (v == null) return null;
            if (v is int) return (int)v;
            if (v is long) { long x = (long)v; return x < int.MinValue || x > int.MaxValue ? (int?)null : (int)x; }
            if (v is bool) return (bool)v ? 1 : 0;
            string s = (v as string);
            if (s == null) return null;
            s = s.Trim();
            int n;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return 1;
            if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return 0;
            return null;
        }

        static string Text(object v)
        {
            if (v == null) return null;
            string s = v as string;
            if (s == null && (v is int || v is long)) s = Convert.ToString(v, CultureInfo.InvariantCulture);
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 || s.Length > 200 ? null : s;
        }

        static object Get(IConflictRegistry r, string path, string name)
        {
            try { return r == null ? null : r.Get(path, name); }
            catch (Exception) { return null; }
        }

        static bool Has(string hay, string needle)
        {
            return hay != null && hay.IndexOf(needle, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        static string Show(string path, string name, object v)
        {
            return "registry HKLM\\" + path + "\\" + name + " = " + (Text(v) ?? "");
        }

        static UpdateSourceConflict Make(string source, string text, string fix, string evidence)
        {
            UpdateSourceConflict c = new UpdateSourceConflict();
            c.Source = source;
            c.Text = text;
            c.Fix = fix;
            c.Evidence = evidence;
            return c;
        }

        static InstalledApp FindApp(IConflictApps apps, params string[] words)
        {
            List<InstalledApp> l = null;
            try { l = apps == null ? null : apps.Apps(); }
            catch (Exception) { l = null; }
            if (l == null) return null;
            foreach (InstalledApp a in l)
            {
                if (a == null || string.IsNullOrEmpty(a.Name)) continue;
                bool all = true;
                foreach (string w in words) if (!Has(a.Name, w)) { all = false; break; }
                if (all) return a;
            }
            return null;
        }

        static string AppEvidence(InstalledApp a)
        {
            string n = (a.Name ?? "").Trim();
            string v = (a.Version ?? "").Trim();
            if (n.Length > 80) n = n.Substring(0, 80);
            if (v.Length > 30) v = v.Substring(0, 30);
            // The name often has the version already.
            return "installed: " + n + (v.Length > 0 && !Has(n, v) ? " " + v : "");
        }

        static string FirstTask(IConflictTasks tasks, params string[] words)
        {
            List<string> l = null;
            try { l = tasks == null ? null : tasks.Names(); }
            catch (Exception) { l = null; }
            if (l == null) return null;
            foreach (string t in l)
            {
                if (string.IsNullOrEmpty(t)) continue;
                string p = t.Replace('/', '\\');
                if (!p.StartsWith("\\", StringComparison.Ordinal)) p = "\\" + p;
                foreach (string w in words)
                    if (Has(p, w)) return p.Length > 120 ? p.Substring(0, 120) : p;
            }
            return null;
        }

        static UpdateSourceConflict TaskConflict(IConflictTasks tasks, string source, string[] words, string text, string fix, string prefix)
        {
            string t = FirstTask(tasks, words);
            return t == null ? null : Make(source, text, fix, prefix + t);
        }

        // ---------- 1. Windows Update drivers ----------

        static UpdateSourceConflict WindowsUpdate(IConflictRegistry reg)
        {
            // A registry that cannot be read says nothing: no finding (this read throws, and Safe drops it).
            if (reg == null) return null;
            int? gpo = Int(reg.Get(WuPolicy, "ExcludeWUDriversInQualityUpdate"));
            if (gpo.HasValue && gpo.Value == 1) return null;
            int? mdm = Int(Get(reg, WuMdm, "ExcludeWUDriversInQualityUpdate"));
            if (mdm.HasValue && mdm.Value == 1) return null;
            // Windows Update turned off for the PC.
            int? off = Int(Get(reg, WuPolicy, "DisableWindowsUpdateAccess"));
            if (off.HasValue && off.Value == 1) return null;
            // Updates come from a WSUS server, which seldom has drivers, unless the policy sends drivers to Windows Update (0).
            string server = Text(Get(reg, WuPolicy, "WUServer"));
            int? useWsus = Int(Get(reg, WuPolicyAu, "UseWUServer"));
            if (server != null && useWsus.HasValue && useWsus.Value == 1)
            {
                int? src = Int(Get(reg, WuPolicy, "SetPolicyDrivenUpdateSourceForDriverUpdates"));
                if (!(src.HasValue && src.Value == 0)) return null;
            }
            string evidence;
            if (gpo.HasValue) evidence = Show(WuPolicy, "ExcludeWUDriversInQualityUpdate", gpo.Value);
            else if (mdm.HasValue) evidence = Show(WuMdm, "ExcludeWUDriversInQualityUpdate", mdm.Value);
            else evidence = "registry HKLM\\" + WuPolicy + "\\ExcludeWUDriversInQualityUpdate is not set to 1";
            return Make(WindowsUpdateDrivers, "Windows Update also installs drivers on this PC.",
                "Turn on 'Do not include drivers with Windows quality updates' (Intune: Settings catalog > Windows Update for Business; Group Policy: Windows Update > Manage updates offered from Windows Update), or use a driver update policy with manual approval and approve nothing.",
                evidence);
        }

        // ---------- 2. Dell Command | Update ----------

        static bool ManualMode(string mode)
        {
            if (mode == null) return false;
            return string.Equals(mode, "ManualUpdates", StringComparison.OrdinalIgnoreCase) || string.Equals(mode, "Manual", StringComparison.OrdinalIgnoreCase) || mode == "0";
        }

        static UpdateSourceConflict Dell(IConflictRegistry reg, IConflictApps apps)
        {
            InstalledApp app = FindApp(apps, "Dell Command", "Update");
            bool there = app != null;
            try { there = there || (reg != null && reg.KeyExists(DellRoot)); }
            catch (Exception) { }
            if (!there) return null;
            // The policy wins over the local setting.
            string[] paths = { DellPolicySchedule, DellPolicyRoot, DellSchedule };
            string modePath = null, autoPath = null;
            string mode = null, auto = null;
            foreach (string p in paths)
            {
                if (mode == null) { mode = Text(Get(reg, p, "ScheduleMode")); if (mode != null) modePath = p; }
                if (auto == null) { auto = Text(Get(reg, p, "AutomationMode")); if (auto != null) autoPath = p; }
            }
            if (ManualMode(mode)) return null;
            bool applies = auto != null && Has(auto, "Apply");
            bool notifyOnly = auto != null && !applies;
            bool scheduled = mode != null;
            if (!(applies || (scheduled && !notifyOnly))) return null;
            string evidence = applies ? Show(autoPath, "AutomationMode", auto) : Show(modePath, "ScheduleMode", mode);
            if (app != null) evidence += "; " + AppEvidence(app);
            return Make(DellCommandUpdate, "Dell Command | Update also installs updates on a schedule.",
                "Set its update setting to 'Manual updates' (dcu-cli /configure -scheduleManual), or by its ADMX policy.", evidence);
        }

        // ---------- 3. HP ----------

        static UpdateSourceConflict HpSupport(Vendor vendor, IConflictApps apps)
        {
            if (vendor != Vendor.HP) return null;
            InstalledApp app = FindApp(apps, "HP Support Assistant");
            if (app == null) return null;
            return Make(HpSupportAssistant, "HP Support Assistant can also install drivers and updates on this PC.",
                "Turn off automatic updates in HP Support Assistant (Settings > Updates), or remove it from PCs that use Smart updates.", AppEvidence(app));
        }

        static UpdateSourceConflict HpImage(IConflictTasks tasks)
        {
            string t = FirstTask(tasks, "hpia", "hp image assistant");
            if (t == null) return null;
            return Make(HpImageAssistant, "HP Image Assistant runs on a schedule on this PC and can install updates.",
                "Remove the scheduled task (and the script or package that makes it) on PCs that use Smart updates.", "scheduled task " + t);
        }

        // ---------- 4. Lenovo ----------

        static UpdateSourceConflict Vantage(Vendor vendor, IConflictRegistry reg, IConflictApps apps)
        {
            bool auto = false, off = false;
            string evidence = null;
            List<string> names = null;
            try { names = reg == null ? null : reg.ValueNames(VantagePolicy); }
            catch (Exception) { names = null; }
            if (names != null)
                foreach (string n in names)
                {
                    if (!Has(n, "AutoUpdate")) continue;
                    object v = Get(reg, VantagePolicy, n);
                    int? i = Int(v);
                    if (i.HasValue && i.Value == 1) { auto = true; if (evidence == null) evidence = Show(VantagePolicy, n, i.Value); }
                    else if (i.HasValue && i.Value == 0) off = true;
                }
            InstalledApp app = FindApp(apps, "Vantage");
            if (app != null && !(Has(app.Name, "Lenovo"))) app = null;
            if (auto && !off)
                return Make(LenovoVantage, "Lenovo Commercial Vantage also installs updates automatically.",
                    "Turn off automatic updates in Lenovo Commercial Vantage (its policy, or Settings > System Update), so only Smart updates install.",
                    evidence + (app != null ? "; " + AppEvidence(app) : ""));
            if (auto || off) return null;
            // Installed on a Lenovo PC with no policy that turns updates off: it may install updates.
            if (app != null && vendor == Vendor.Lenovo)
                return Make(LenovoVantage, "Lenovo Vantage can also install updates on this PC.",
                    "Turn off automatic updates in Lenovo Commercial Vantage (policy: HKLM\\SOFTWARE\\Policies\\Lenovo\\Commercial Vantage), or remove it from PCs that use Smart updates.",
                    AppEvidence(app));
            return null;
        }

        // The words for the sample evidence of a value, used by the page.
        public static string Label(string source)
        {
            switch (source)
            {
                case WindowsUpdateDrivers: return "Windows Update";
                case DellCommandUpdate: return "Dell Command | Update";
                case HpSupportAssistant: return "HP Support Assistant";
                case HpImageAssistant: return "HP Image Assistant";
                case LenovoVantage: return "Lenovo Vantage";
                case LenovoSystemUpdate: return "Lenovo System Update";
                case LenovoThinInstaller: return "Lenovo Thin Installer";
                case "WufbDriverPolicy": return "Windows Update for Business driver policy";
                default: return source ?? "";
            }
        }

        // The names of the tools, "Windows Update and Dell Command | Update".
        public static string Names(IList<UpdateSourceConflict> list)
        {
            List<string> n = new List<string>();
            if (list != null)
                foreach (UpdateSourceConflict c in list)
                {
                    string x = Label(c == null ? null : c.Source);
                    if (x.Length > 0 && !n.Contains(x)) n.Add(x);
                }
            if (n.Count == 0) return "";
            if (n.Count == 1) return n[0];
            return string.Join(", ", n.GetRange(0, n.Count - 1).ToArray()) + " and " + n[n.Count - 1];
        }

        // One line for the Home page; empty when there is nothing to say.
        public static string HomeLine(IList<UpdateSourceConflict> list)
        {
            string n = Names(list);
            if (n.Length == 0) return "";
            return "Other update tools can also install updates on this PC: " + n + ". Two sources can undo each other and cause extra restarts.";
        }

        // For the registry value and the PV1 line: the sources as a comma list, no bar, no space.
        public static string SourceList(IList<UpdateSourceConflict> list)
        {
            List<string> s = new List<string>();
            if (list != null)
                foreach (UpdateSourceConflict c in list)
                {
                    string x = Clean(c == null ? null : c.Source);
                    if (x.Length > 0 && !s.Contains(x)) s.Add(x);
                }
            return string.Join(",", s.ToArray());
        }

        // A source id: letters and digits only, at most 40 characters.
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            foreach (char c in s)
            {
                if ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9')) b.Append(c);
                if (b.Length >= 40) break;
            }
            return b.ToString();
        }

        // The sources of a comma list (as the PV1 line carries them), cleaned, no repeats, at most 10.
        public static List<string> ParseList(string text)
        {
            List<string> l = new List<string>();
            if (string.IsNullOrEmpty(text) || text.Length > 400) return l;
            foreach (string p in text.Split(','))
            {
                string x = Clean(p.Trim());
                if (x.Length > 0 && !l.Contains(x) && l.Count < 10) l.Add(x);
            }
            return l;
        }
    }
}
