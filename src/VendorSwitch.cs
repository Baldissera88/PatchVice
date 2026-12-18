namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    // 1.4 Switch: read how the vendor tools are set, say what PatchVice settings would do the same, and name the tasks that
    // "Turn off vendor updates" would disable. Nothing here changes anything; see VendorSwitchApply.cs for that.

    public sealed class SwitchSetting
    {
        public string Tool;
        public string Name;
        public string Value;
        // Where it was read: "registry HKLM\...", "policy", "exported settings".
        public string Where;
        // The name of this setting is a guess from memory of the tool (it may differ between versions).
        public bool Uncertain;
    }

    public sealed class SwitchTask
    {
        public string Path;
        public string Tool;
        public bool Enabled;
    }

    public sealed class SwitchService
    {
        public string Name;
        public string Tool;
        public string StartType;
    }

    public sealed class SwitchTool
    {
        public string Id;
        public string Name;
        public bool Installed;
        public List<SwitchSetting> Settings = new List<SwitchSetting>();
        public List<SwitchTask> Tasks = new List<SwitchTask>();
        public string UninstallText;
        // The uninstall key name and the name of the installed app (for the uninstall text).
        public string AppKey, AppName;
        public List<string> Notes = new List<string>();
    }

    // The PatchVice Smart settings that match the vendor tool. Null means: nothing to carry over.
    public sealed class SwitchSuggestion
    {
        public RestartSchedule? Schedule;
        public DayOfWeek? Day;
        public List<UpdateKind> Kinds = new List<UpdateKind>();
        public bool KindsGiven;
        public bool? AllowBios;
        public bool? IncludeOptional;
        public List<string> Why = new List<string>();

        public bool Any { get { return Schedule.HasValue || KindsGiven || AllowBios.HasValue || IncludeOptional.HasValue; } }
    }

    public sealed class SwitchReport
    {
        public List<SwitchTool> Tools = new List<SwitchTool>();
        public SwitchSuggestion Suggestion = new SwitchSuggestion();
        public List<SwitchTask> Tasks = new List<SwitchTask>();
        public List<SwitchService> Services = new List<SwitchService>();
        public bool ServicesAllowed;
        public string RegText;
        public string PolicyText;
        public List<string> Notes = new List<string>();
        public bool AnyVendorTool { get { foreach (SwitchTool t in Tools) if (t.Installed) return true; return false; } }
    }

    public static class VendorSwitch
    {
        const string DellSettings = @"SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings";
        const string DellPolicy = @"SOFTWARE\Policies\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings";
        const string LenovoSuPolicy = @"SOFTWARE\Policies\Lenovo\System Update";
        const string LenovoSuGeneral = @"SOFTWARE\WOW6432Node\Lenovo\System Update\Preferences\UserSettings\General";
        const string LenovoSuScheduler = @"SOFTWARE\WOW6432Node\Lenovo\System Update\Preferences\UserSettings\Scheduler";
        const string VantagePolicy = @"SOFTWARE\Policies\Lenovo\Commercial Vantage";

        public const string DellServiceName = "DellClientManagementService";

        // The tasks that each tool uses to update on a schedule, by path words (lower case). Conservative: only update tasks.
        // Task names are from memory of the tools and can differ between versions.
        static bool IsDellTask(string p)
        {
            return (p.Contains("\\dell\\") && (p.Contains("commandupdate") || p.Contains("command update") || p.Contains("dcu"))) || p.Contains("\\dell command update");
        }

        static bool IsLenovoSuTask(string p)
        {
            return p.Contains("tvsuupdatetask") || p.Contains("tvsu_admincommandline") || p.Contains("\\lenovo\\system update\\");
        }

        static bool IsVantageTask(string p)
        {
            return (p.Contains("vantage") && p.Contains("update")) || (p.Contains("imcontroller") && p.Contains("update"));
        }

        static bool IsHpTask(string p)
        {
            return p.Contains("hpia") || p.Contains("hp image assistant") || (p.Contains("hp support assistant") && p.Contains("update")) || (p.Contains("hpsupportassistant") && p.Contains("update"));
        }

        static bool IsThinTask(string p)
        {
            return p.Contains("thininstaller");
        }

        // The id of the tool a task path belongs to (SmartConflicts source ids), or null when it is not an update task of a vendor tool.
        public static string ToolOfTask(string path)
        {
            string p = (path ?? "").Replace('/', '\\').ToLowerInvariant();
            if (p.Length == 0) return null;
            if (IsLenovoSuTask(p)) return SmartConflicts.LenovoSystemUpdate;
            if (IsThinTask(p)) return SmartConflicts.LenovoThinInstaller;
            if (IsVantageTask(p)) return SmartConflicts.LenovoVantage;
            if (IsDellTask(p)) return SmartConflicts.DellCommandUpdate;
            if (IsHpTask(p)) return p.Contains("hpia") || p.Contains("image assistant") ? SmartConflicts.HpImageAssistant : SmartConflicts.HpSupportAssistant;
            return null;
        }

        // ---------- reading ----------

        static void Add(SwitchTool t, IConflictRegistry reg, string path, string where, bool uncertain, string[] known)
        {
            List<string> names = null;
            try { names = reg.ValueNames(path); }
            catch (Exception) { }
            if (names == null) return;
            int n = 0;
            foreach (string name in names)
            {
                if (++n > 60) break;
                object v = null;
                try { v = reg.Get(path, name); }
                catch (Exception) { }
                string text = Text(v);
                if (text == null) continue;
                SwitchSetting s = new SwitchSetting();
                s.Tool = t.Id;
                s.Name = name;
                s.Value = text;
                s.Where = where + " HKLM\\" + path;
                s.Uncertain = uncertain && Array.IndexOf(known, name) < 0;
                t.Settings.Add(s);
            }
        }

        static string Text(object v)
        {
            if (v == null) return null;
            string s = v as string;
            if (s == null)
            {
                if (v is int || v is long || v is uint || v is bool) s = Convert.ToString(v, CultureInfo.InvariantCulture);
                else if (v is string[]) s = string.Join(",", (string[])v);
                else return null;
            }
            s = s.Trim();
            if (s.Length == 0) return "";
            return VendorReports.Clip(s, 120) ?? "";
        }

        public static SwitchReport Build(Vendor vendor, IConflictRegistry reg, IConflictTasks tasks, IConflictApps apps, string dellExportXml, bool servicesAllowed, IServiceControl services)
        {
            SwitchReport r = new SwitchReport();
            r.ServicesAllowed = servicesAllowed;
            List<UpdateSourceConflict> found = new List<UpdateSourceConflict>();
            try { found = SmartConflicts.Detect(vendor, reg, tasks, apps); }
            catch (Exception) { }
            List<InstalledApp> installed = new List<InstalledApp>();
            try { installed = apps == null ? new List<InstalledApp>() : (apps.Apps() ?? new List<InstalledApp>()); }
            catch (Exception) { }

            SwitchTool dell = Tool(SmartConflicts.DellCommandUpdate, "Dell Command Update", installed, found, "Dell Command", "Update");
            bool dellThere = dell.Installed || KeyThere(reg, @"SOFTWARE\Dell\UpdateService");
            dell.Installed = dellThere;
            SwitchTool su = Tool(SmartConflicts.LenovoSystemUpdate, "Lenovo System Update", installed, found, "System Update");
            su.Installed = su.Installed || KeyThere(reg, @"SOFTWARE\WOW6432Node\Lenovo\System Update");
            SwitchTool van = Tool(SmartConflicts.LenovoVantage, "Lenovo Commercial Vantage", installed, found, "Vantage");
            SwitchTool thin = Tool(SmartConflicts.LenovoThinInstaller, "Lenovo Thin Installer", installed, found, "Thin Installer");
            SwitchTool hpia = Tool(SmartConflicts.HpImageAssistant, "HP Image Assistant", installed, found, "Image Assistant");
            SwitchTool hpsa = Tool(SmartConflicts.HpSupportAssistant, "HP Support Assistant", installed, found, "HP Support Assistant");

            if (dell.Installed)
            {
                string[] known = { "ScheduleMode", "AutomationMode" };
                foreach (string sub in new string[] { "\\Schedule", "", "\\General", "\\Updates" })
                {
                    Add(dell, reg, DellPolicy + sub, "policy", true, known);
                    Add(dell, reg, DellSettings + sub, "registry", true, known);
                }
                if (!string.IsNullOrEmpty(dellExportXml)) AddDellExport(dell, dellExportXml);
                dell.Notes.Add("The names of some Dell settings differ between versions of Dell Command | Update; PatchVice reads the ones it knows and lists the rest.");
            }
            if (su.Installed)
            {
                string[] none = new string[0];
                Add(su, reg, LenovoSuPolicy, "policy", true, none);
                Add(su, reg, LenovoSuScheduler, "registry", true, none);
                Add(su, reg, LenovoSuGeneral, "registry", true, none);
                su.Notes.Add("The names of the System Update values are from memory of the tool and may differ.");
            }
            if (van.Installed)
            {
                Add(van, reg, VantagePolicy, "policy", true, new string[0]);
                van.Notes.Add("Commercial Vantage is set by policy (Intune or Group Policy). Its update settings are listed as found.");
            }
            if (hpsa.Installed) hpsa.Notes.Add("HP Support Assistant has no policy that PatchVice reads. Turn off its automatic updates in its Settings > Updates, or remove it.");
            if (hpia.Installed) hpia.Notes.Add("HP Image Assistant runs only when something starts it. Remove the scheduled task or script that does.");
            if (thin.Installed) thin.Notes.Add("Thin Installer runs only when something starts it. Remove the scheduled task or script that does.");

            SwitchTool[] all = { dell, su, van, thin, hpia, hpsa };
            foreach (SwitchTool t in all)
            {
                t.UninstallText = UninstallText(t, installed);
                if (t.Installed || t.Tasks.Count > 0) r.Tools.Add(t);
            }

            // The tasks that "Turn off vendor updates" would disable (every update task of a vendor tool), with their state now.
            List<string> paths = new List<string>();
            try { paths = tasks == null ? new List<string>() : (tasks.Names() ?? new List<string>()); }
            catch (Exception) { }
            foreach (string p in paths)
            {
                string id = ToolOfTask(p);
                if (id == null) continue;
                string norm = p.Replace('/', '\\');
                if (!norm.StartsWith("\\", StringComparison.Ordinal)) norm = "\\" + norm;
                SwitchTask st = new SwitchTask();
                st.Path = norm;
                st.Tool = id;
                st.Enabled = true;
                r.Tasks.Add(st);
            }
            foreach (SwitchTask st in r.Tasks)
                foreach (SwitchTool t in r.Tools) if (t.Id == st.Tool) t.Tasks.Add(st);
            // Dell's service only counts when Dell Command | Update is the one that updates on a schedule.
            if (dell.Installed && DellSchedules(dell))
            {
                SwitchService sv = new SwitchService();
                sv.Name = DellServiceName;
                sv.Tool = SmartConflicts.DellCommandUpdate;
                try { sv.StartType = services == null ? null : services.StartType(DellServiceName); }
                catch (Exception) { sv.StartType = null; }
                if (sv.StartType != null) r.Services.Add(sv);
            }

            r.Suggestion = Suggest(dell, su, van);
            r.RegText = RegText(r.Suggestion);
            r.PolicyText = PolicyText(r.Suggestion);
            if (!r.AnyVendorTool) r.Notes.Add("No vendor update tool was found on this PC.");
            return r;
        }

        static bool KeyThere(IConflictRegistry reg, string path)
        {
            try { return reg != null && reg.KeyExists(path); }
            catch (Exception) { return false; }
        }

        static SwitchTool Tool(string id, string name, List<InstalledApp> apps, List<UpdateSourceConflict> found, params string[] words)
        {
            SwitchTool t = new SwitchTool();
            t.Id = id;
            t.Name = name;
            foreach (InstalledApp a in apps)
            {
                if (a == null || a.Name == null) continue;
                bool all = true;
                foreach (string w in words) if (a.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) { all = false; break; }
                if (id == SmartConflicts.LenovoSystemUpdate && a.Name.IndexOf("Lenovo", StringComparison.OrdinalIgnoreCase) < 0 && (a.Publisher ?? "").IndexOf("Lenovo", StringComparison.OrdinalIgnoreCase) < 0) all = false;
                if (!all) continue;
                t.Installed = true;
                t.AppKey = a.Key;
                t.AppName = a.Name;
                break;
            }
            foreach (UpdateSourceConflict c in found) if (c != null && c.Source == id) t.Installed = true;
            return t;
        }

        static bool DellSchedules(SwitchTool dell)
        {
            string mode = ValueOf(dell, "ScheduleMode");
            string auto = ValueOf(dell, "AutomationMode");
            if (mode != null && IsManual(mode)) return false;
            if (mode == null && auto == null) return dell.Tasks.Count > 0;
            return true;
        }

        static bool IsManual(string mode)
        {
            return string.Equals(mode, "ManualUpdates", StringComparison.OrdinalIgnoreCase) || string.Equals(mode, "Manual", StringComparison.OrdinalIgnoreCase) || mode == "0";
        }

        static string ValueOf(SwitchTool t, string name)
        {
            // The policy is listed first and wins.
            foreach (SwitchSetting s in t.Settings) if (string.Equals(s.Name, name, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(s.Value)) return s.Value;
            return null;
        }

        static string FirstContaining(SwitchTool t, params string[] words)
        {
            foreach (SwitchSetting s in t.Settings)
            {
                if (string.IsNullOrEmpty(s.Value)) continue;
                foreach (string w in words) if (s.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) >= 0) return s.Value;
            }
            return null;
        }

        // The settings of an exported Dell file: every leaf element becomes a setting by its name (the export is XML; its layout is from memory).
        static void AddDellExport(SwitchTool t, string xml)
        {
            XmlDocument d = VendorReports.LoadXml(xml);
            if (d == null) { t.Notes.Add("The exported settings of Dell Command | Update could not be read."); return; }
            int n = 0;
            Leaves(d.DocumentElement, t, ref n, 0);
        }

        static void Leaves(XmlNode node, SwitchTool t, ref int n, int depth)
        {
            if (node == null || depth > 8 || n > 80) return;
            foreach (XmlNode c in node.ChildNodes)
            {
                if (c.NodeType != XmlNodeType.Element) continue;
                bool group = false;
                foreach (XmlNode g in c.ChildNodes) if (g.NodeType == XmlNodeType.Element) { group = true; break; }
                if (group) { Leaves(c, t, ref n, depth + 1); continue; }
                string v = VendorReports.Clip(c.InnerText, 120);
                if (v == null && c.Attributes != null && c.Attributes["value"] != null) v = VendorReports.Clip(c.Attributes["value"].Value, 120);
                if (v == null) continue;
                SwitchSetting s = new SwitchSetting();
                s.Tool = t.Id;
                s.Name = c.LocalName;
                s.Value = v;
                s.Where = "exported settings";
                s.Uncertain = true;
                t.Settings.Add(s);
                n++;
            }
        }

        static string UninstallText(SwitchTool t, List<InstalledApp> apps)
        {
            if (!t.Installed) return null;
            if (t.AppKey != null && Regex.IsMatch(t.AppKey, @"^\{[0-9A-Fa-f\-]{36}\}$"))
                return "msiexec.exe /x " + t.AppKey + " /qn /norestart";
            if (t.AppName != null) return "Settings > Apps > Installed apps > " + t.AppName + " > Uninstall";
            return "Settings > Apps > Installed apps, then " + t.Name + " > Uninstall";
        }

        // ---------- mapping ----------

        public static SwitchSuggestion Suggest(SwitchTool dell, SwitchTool su, SwitchTool van)
        {
            SwitchSuggestion s = new SwitchSuggestion();
            if (dell != null && dell.Installed)
            {
                string mode = ValueOf(dell, "ScheduleMode") ?? FirstContaining(dell, "ScheduleMode", "Frequency");
                if (mode != null)
                {
                    string m = mode.ToLowerInvariant();
                    if (IsManual(mode)) s.Why.Add("Dell Command | Update is set to manual updates: no schedule to carry over.");
                    else if (m.Contains("daily")) { s.Schedule = RestartSchedule.Daily; s.Why.Add("Dell Command | Update checks every day: Daily."); }
                    else if (m.Contains("monthly")) { s.Schedule = RestartSchedule.Monthly; s.Why.Add("Dell Command | Update checks every month: Monthly."); }
                    else if (m.Contains("weekly") || m.Contains("auto")) { s.Schedule = RestartSchedule.Weekly; s.Why.Add("Dell Command | Update checks every week (or by itself): Weekly."); }
                }
                string types = FirstContaining(dell, "UpdateType", "UpdatesType", "UpdateTypes");
                if (types != null) MapKinds(types, s, "Dell Command | Update");
                string sev = FirstContaining(dell, "Severity", "Urgency");
                if (sev != null)
                {
                    s.IncludeOptional = sev.IndexOf("optional", StringComparison.OrdinalIgnoreCase) >= 0;
                    s.Why.Add("Dell Command | Update " + (s.IncludeOptional == true ? "includes" : "leaves out") + " optional updates: " + (s.IncludeOptional == true ? "optional updates on." : "optional updates off."));
                }
            }
            if (su != null && su.Installed)
            {
                string freq = FirstContaining(su, "Freq", "Frequency", "Schedule", "Interval");
                if (freq != null && !s.Schedule.HasValue)
                {
                    string m = freq.ToLowerInvariant();
                    if (m.Contains("daily")) s.Schedule = RestartSchedule.Daily;
                    else if (m.Contains("weekly")) s.Schedule = RestartSchedule.Weekly;
                    else if (m.Contains("monthly")) s.Schedule = RestartSchedule.Monthly;
                    if (s.Schedule.HasValue) s.Why.Add("Lenovo System Update is scheduled " + m.Trim() + ": " + s.Schedule.Value + ".");
                }
            }
            if (van != null && van.Installed && s.Schedule == null)
                s.Why.Add("Lenovo Commercial Vantage is set by policy; PatchVice keeps its own weekly default unless you choose another.");
            // BIOS stays allowed unless a vendor setting names the kinds without it.
            if (s.KindsGiven) s.AllowBios = s.Kinds.Contains(UpdateKind.Bios);
            if (Policy.DisableBiosUpdates)
            {
                s.AllowBios = false;
                s.Why.Add("BIOS updates are turned off for PatchVice by your policy, so BIOS stays off.");
            }
            return s;
        }

        static void MapKinds(string text, SwitchSuggestion s, string tool)
        {
            string t = text.ToLowerInvariant();
            List<UpdateKind> l = new List<UpdateKind>();
            if (t.Contains("bios")) l.Add(UpdateKind.Bios);
            if (t.Contains("driver")) l.Add(UpdateKind.Driver);
            if (t.Contains("firmware")) l.Add(UpdateKind.Firmware);
            if (t.Contains("application") || t.Contains("utilit") || t.Contains("software")) l.Add(UpdateKind.Software);
            if (t.Contains("dock")) l.Add(UpdateKind.Dock);
            if (l.Count == 0) return;
            s.Kinds = l;
            s.KindsGiven = true;
            List<string> names = new List<string>();
            foreach (UpdateKind k in l) names.Add(Vendors.KindName(k));
            s.Why.Add(tool + " installs " + string.Join(", ", names.ToArray()) + " updates: the same kinds.");
        }

        static string KindsText(List<UpdateKind> kinds)
        {
            List<string> l = new List<string>();
            foreach (UpdateKind k in kinds) if (k != UpdateKind.Other) l.Add(k.ToString().ToLowerInvariant());
            return string.Join(",", l.ToArray());
        }

        // The suggested policy values, as the names of the Smart policies (HKLM\SOFTWARE\Policies\PatchVice\Smart).
        public static List<KeyValuePair<string, string>> Values(SwitchSuggestion s)
        {
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
            if (s.Schedule.HasValue) l.Add(new KeyValuePair<string, string>("RestartSchedule", s.Schedule.Value.ToString()));
            if (s.Day.HasValue) l.Add(new KeyValuePair<string, string>("RestartDay", s.Day.Value.ToString()));
            if (s.KindsGiven) l.Add(new KeyValuePair<string, string>("Kinds", KindsText(s.Kinds)));
            if (s.AllowBios.HasValue) l.Add(new KeyValuePair<string, string>("AllowBios", s.AllowBios.Value ? "1" : "0"));
            if (s.IncludeOptional.HasValue) l.Add(new KeyValuePair<string, string>("IncludeOptional", s.IncludeOptional.Value ? "1" : "0"));
            return l;
        }

        static bool IsDword(string name) { return name == "AllowBios" || name == "IncludeOptional"; }

        public static string RegText(SwitchSuggestion s)
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("Windows Registry Editor Version 5.00");
            b.AppendLine();
            b.AppendLine("; Suggested PatchVice Smart updates settings, made from the settings of the vendor tool on this PC.");
            b.AppendLine("; Look at them before you use them. SmartMode ReportOnly first shows what PatchVice would do and installs nothing.");
            b.AppendLine("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Policies\\PatchVice\\Smart]");
            b.AppendLine("\"SmartMode\"=\"ReportOnly\"");
            foreach (KeyValuePair<string, string> kv in Values(s))
            {
                if (IsDword(kv.Key)) b.AppendLine("\"" + kv.Key + "\"=dword:" + (kv.Value == "1" ? "00000001" : "00000000"));
                else b.AppendLine("\"" + kv.Key + "\"=\"" + kv.Value.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\"");
            }
            return b.ToString();
        }

        // For an Intune settings catalog or a Group Policy: the policy name and the value, one per line.
        public static string PolicyText(SwitchSuggestion s)
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("PatchVice policy > Smart updates (HKLM\\SOFTWARE\\Policies\\PatchVice\\Smart):");
            b.AppendLine("  SmartMode = ReportOnly   (change it to On when the plan looks right)");
            foreach (KeyValuePair<string, string> kv in Values(s))
                b.AppendLine("  " + kv.Key + " = " + (IsDword(kv.Key) ? (kv.Value == "1" ? "Enabled" : "Disabled") : kv.Value));
            return b.ToString().TrimEnd();
        }

        // ---------- text for the page and /switch /report ----------

        public static string ReportText(SwitchReport r)
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("Vendor update tools on this PC");
            if (!r.AnyVendorTool) b.AppendLine("  none found");
            foreach (SwitchTool t in r.Tools)
            {
                b.AppendLine("  " + t.Name + (t.Installed ? "" : " (scheduled task only)"));
                foreach (SwitchSetting s in t.Settings) b.AppendLine("      " + s.Name + " = " + s.Value + (s.Uncertain ? "  (name may differ by version)" : ""));
                foreach (SwitchTask k in t.Tasks) b.AppendLine("      task " + k.Path);
                foreach (string n in t.Notes) b.AppendLine("      note: " + n);
                if (t.UninstallText != null) b.AppendLine("      to remove it (PatchVice never does): " + t.UninstallText);
            }
            b.AppendLine();
            b.AppendLine("Suggested PatchVice Smart updates settings");
            if (!r.Suggestion.Any) b.AppendLine("  nothing to carry over; PatchVice's defaults are fine");
            foreach (string w in r.Suggestion.Why) b.AppendLine("  " + w);
            b.AppendLine();
            b.AppendLine(r.PolicyText);
            b.AppendLine();
            b.AppendLine("What 'Turn off vendor updates' would change");
            if (r.Tasks.Count == 0 && r.Services.Count == 0) b.AppendLine("  nothing: no update task of a vendor tool was found");
            foreach (SwitchTask k in r.Tasks) b.AppendLine("  disable task " + k.Path);
            foreach (SwitchService sv in r.Services)
                b.AppendLine("  " + (r.ServicesAllowed ? "disable service " : "leave service ") + sv.Name + " (start type " + sv.StartType + ")" + (r.ServicesAllowed ? "" : "; only with the policy SwitchDisableServices = 1"));
            foreach (string n in r.Notes) b.AppendLine(n);
            return b.ToString().TrimEnd();
        }
    }
}
