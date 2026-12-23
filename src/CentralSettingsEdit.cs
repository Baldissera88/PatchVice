namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // What a change of the central settings does to the PCs that are known.
    public sealed class SettingsImpact
    {
        public readonly List<string> TurnedOn = new List<string>();
        public readonly List<string> Shortened = new List<string>();

        public int Count
        {
            get
            {
                Dictionary<string, bool> d = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
                foreach (string s in TurnedOn) d[s] = true;
                foreach (string s in Shortened) d[s] = true;
                return d.Count;
            }
        }

        // True when the change turns Smart updates on or shortens the deadline, also when no PC is known yet.
        public bool TurnsOn, Shortens;

        public bool NeedsWarning { get { return TurnsOn || Shortens; } }

        // 1.5 review: the scopes ("All PCs" or a group name) whose PCs are turned on or get less time, All PCs first.
        public readonly List<string> Scopes = new List<string>();

        // 1.5 review: only the PCs that report can be counted, so the number is a lower bound and the text says so.
        public string Warning()
        {
            List<string> l = new List<string>();
            if (TurnsOn) l.Add("This turns Smart updates on for " + Pcs(TurnedOn.Count) + ". They install and restart by their restart window.");
            if (Shortens) l.Add("This shortens the restart deadline for " + Pcs(Shortened.Count) + ". They restart sooner after an install.");
            return string.Join(" ", l.ToArray());
        }

        static string Pcs(int n)
        {
            if (n == 0) return "every PC that reads these settings (no PC that reports is known there)";
            return "at least " + FleetView.N(n) + (n == 1 ? " PC that reports" : " PCs that report");
        }
    }

    // Every decision of the Settings tab, without a window. A scope is a group name, or null for All PCs.
    public static class CentralSettingsEdit
    {
        public const int DefaultDeadlineHours = 48;

        public static CentralSettings Empty()
        {
            CentralSettings c = new CentralSettings();
            c.Generated = new DateTime(2000, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            return c;
        }

        public static CentralSettings Clone(CentralSettings c)
        {
            CentralSettings r = new CentralSettings();
            r.Generated = c.Generated;
            r.By = c.By;
            foreach (KeyValuePair<string, object> kv in c.Default) r.Default[kv.Key] = kv.Value;
            foreach (KeyValuePair<string, Dictionary<string, object>> g in c.Groups)
            {
                Dictionary<string, object> v = CentralSettings.NewValues();
                foreach (KeyValuePair<string, object> kv in g.Value) v[kv.Key] = kv.Value;
                r.Groups[g.Key] = v;
            }
            foreach (KeyValuePair<string, string> d in c.Devices) r.Devices[d.Key] = d.Value;
            return r;
        }

        static Dictionary<string, object> Values(CentralSettings c, string scope)
        {
            if (scope == null) return c.Default;
            Dictionary<string, object> v;
            return c.Groups.TryGetValue(scope, out v) ? v : null;
        }

        // The value of a scope itself; null when it is not set there.
        public static object Get(CentralSettings c, string scope, string name)
        {
            Dictionary<string, object> v = Values(c, scope);
            object o;
            return v != null && v.TryGetValue(name, out o) ? o : null;
        }

        // value null: not set here. False when the value is not one central settings take.
        public static bool Set(CentralSettings c, string scope, string name, object value)
        {
            Dictionary<string, object> v = Values(c, scope);
            string n = CentralSettings.Canonical(name);
            if (v == null || n == null) return false;
            if (value == null) { v.Remove(n); return true; }
            object clean;
            if (!CentralSettings.TryValue(n, value, out clean)) return false;
            v[n] = clean;
            return true;
        }

        // Null when the name is good for a new group, else why not.
        public static string GroupProblem(CentralSettings c, string name, string renaming)
        {
            if (!CentralSettings.IsGroupName(name)) return "Use letters, digits, spaces, - and _, at most 64 characters.";
            if (string.Equals(name, "All PCs", StringComparison.OrdinalIgnoreCase)) return "That name is used for the settings of all PCs.";
            if (c.Groups.ContainsKey(name) && !string.Equals(name, renaming, StringComparison.OrdinalIgnoreCase)) return "There is already a group with that name.";
            if (renaming == null && c.Groups.Count >= CentralSettings.MaxGroups) return "There can be at most " + CentralSettings.MaxGroups + " groups.";
            return null;
        }

        public static void AddGroup(CentralSettings c, string name)
        {
            if (GroupProblem(c, name, null) == null) c.Groups[name] = CentralSettings.NewValues();
        }

        public static void RenameGroup(CentralSettings c, string from, string to)
        {
            Dictionary<string, object> v;
            if (from == null || !c.Groups.TryGetValue(from, out v) || GroupProblem(c, to, from) != null) return;
            c.Groups.Remove(from);
            c.Groups[to] = v;
            foreach (string d in new List<string>(c.Devices.Keys))
                if (string.Equals(c.Devices[d], from, StringComparison.OrdinalIgnoreCase)) c.Devices[d] = to;
        }

        public static void RemoveGroup(CentralSettings c, string name)
        {
            if (name == null || !c.Groups.Remove(name)) return;
            foreach (string d in new List<string>(c.Devices.Keys))
                if (string.Equals(c.Devices[d], name, StringComparison.OrdinalIgnoreCase)) c.Devices.Remove(d);
        }

        // group null: the PC is in no group. False when the name is not a computer name or the group does not exist.
        public static bool SetDevice(CentralSettings c, string device, string group)
        {
            if (!CentralSettings.IsDeviceName(device)) return false;
            if (group == null) { c.Devices.Remove(device); return true; }
            if (!c.Groups.ContainsKey(group) || (!c.Devices.ContainsKey(device) && c.Devices.Count >= CentralSettings.MaxDevices)) return false;
            c.Devices[device] = group;
            return true;
        }

        // The PCs that report and those that the list names.
        public static List<string> KnownDevices(CentralSettings c, IList<FleetReport> reports)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (reports != null) foreach (FleetReport r in reports) d[r.Device] = r.Device;
            foreach (string name in c.Devices.Keys) if (!d.ContainsKey(name)) d[name] = name;
            List<string> l = new List<string>(d.Values);
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        static Dictionary<string, FleetReport> ByName(IList<FleetReport> reports)
        {
            Dictionary<string, FleetReport> d = new Dictionary<string, FleetReport>(StringComparer.OrdinalIgnoreCase);
            if (reports != null) foreach (FleetReport r in reports) d[r.Device] = r;
            return d;
        }

        // The group a PC is in: the policy CentralGroup it reports, else the list.
        public static string GroupOf(CentralSettings c, string device, FleetReport report)
        {
            return c.GroupOf(device, report == null ? null : report.PolicyGroup);
        }

        // The known PCs that are in a group (scope null: all of them).
        public static List<string> PcsOf(CentralSettings c, string scope, IList<FleetReport> reports)
        {
            Dictionary<string, FleetReport> by = ByName(reports);
            List<string> l = new List<string>();
            foreach (string d in KnownDevices(c, reports))
            {
                FleetReport r;
                by.TryGetValue(d, out r);
                if (scope == null || string.Equals(GroupOf(c, d, r), scope, StringComparison.OrdinalIgnoreCase)) l.Add(d);
            }
            return l;
        }

        // "PC-7 has the policy CentralGroup = Office, which wins over this list." for each PC where it does.
        public static List<string> PolicyNotes(CentralSettings c, IList<FleetReport> reports)
        {
            List<string> l = new List<string>();
            if (reports == null) return l;
            foreach (FleetReport r in reports)
            {
                if (string.IsNullOrEmpty(r.PolicyGroup)) continue;
                string listed;
                c.Devices.TryGetValue(r.Device, out listed);
                if (listed != null && string.Equals(listed, r.PolicyGroup, StringComparison.OrdinalIgnoreCase)) continue;
                l.Add(r.Device + " has the policy CentralGroup = " + r.PolicyGroup + ", which wins over this list.");
            }
            l.Sort(StringComparer.OrdinalIgnoreCase);
            return l;
        }

        static object Effective(Dictionary<string, object> values, string name)
        {
            object o;
            return values.TryGetValue(name, out o) ? o : null;
        }

        // "Office: Smart updates On, ring Broad, restart window weekly on Wednesday at 17:00. 42 PCs."
        public static string Summary(CentralSettings c, string scope, int pcs)
        {
            Dictionary<string, object> v = c.For(scope);
            List<string> l = new List<string>();
            string mode = Effective(v, "SmartMode") as string;
            l.Add(mode == null ? "Smart updates as set on each PC" : "Smart updates " + (mode == "ReportOnly" ? "Report only" : mode));
            string ring = Effective(v, "Ring") as string;
            if (ring != null) l.Add("ring " + ring);
            string schedule = Effective(v, "RestartSchedule") as string, day = Effective(v, "RestartDay") as string, time = Effective(v, "RestartWindowStart") as string;
            object week = Effective(v, "MonthlyWeek");
            if (schedule != null || day != null || time != null)
            {
                string w = "restart window";
                if (schedule == "Daily") w += " daily";
                else
                {
                    if (schedule == "Weekly") w += " weekly";
                    else if (schedule == "Monthly") w += " monthly";
                    if (day != null)
                        w += " on " + (schedule == "Monthly" && week is long ? "the " + SmartPageText.WeekWord((int)(long)week).ToLowerInvariant() + " " : "") + day;
                }
                if (time != null) w += " at " + time;
                l.Add(w);
            }
            object hours = Effective(v, "RestartDeadlineHours");
            if (hours is long) l.Add("restart deadline " + ((long)hours).ToString(CultureInfo.InvariantCulture) + " hours");
            return (scope ?? "All PCs") + ": " + string.Join(", ", l.ToArray()) + ". " + FleetView.N(pcs) + (pcs == 1 ? " PC." : " PCs.");
        }

        // Which PCs a change turns on, or gives less time before a restart. A PC whose report already says On is not turned on.
        public static SettingsImpact Impact(CentralSettings before, CentralSettings after, IList<FleetReport> reports)
        {
            SettingsImpact x = new SettingsImpact();
            Dictionary<string, FleetReport> by = ByName(reports);
            Dictionary<string, bool> all = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in KnownDevices(before, reports)) all[d] = true;
            foreach (string d in KnownDevices(after, reports)) all[d] = true;
            foreach (string d in all.Keys)
            {
                FleetReport r;
                by.TryGetValue(d, out r);
                Dictionary<string, object> was = before.For(GroupOf(before, d, r)), now = after.For(GroupOf(after, d, r));
                bool on = TurnsOn(was, now) && (r == null || r.Mode != "On"), less = Shortens(was, now);
                if (on) x.TurnedOn.Add(d);
                if (less) x.Shortened.Add(d);
                if (on || less) AddScope(x, GroupOf(after, d, r));
            }
            x.TurnsOn = x.TurnedOn.Count > 0;
            x.Shortens = x.Shortened.Count > 0;
            // A value that changes in a scope warns also when no PC is known in it.
            foreach (string scope in Scopes(after))
            {
                Dictionary<string, object> was = before.For(scope), now = after.For(scope);
                if (TurnsOn(was, now) && PcsOf(after, scope, reports).Count == 0) x.TurnsOn = true;
                if (Shortens(was, now) && PcsOf(after, scope, reports).Count == 0) x.Shortens = true;
                if (TurnsOn(was, now) || Shortens(was, now)) AddScope(x, scope);
            }
            x.Scopes.Sort(delegate (string a, string b)
            {
                if (a == AllPcs || b == AllPcs) return a == b ? 0 : a == AllPcs ? -1 : 1;
                return string.Compare(a, b, StringComparison.OrdinalIgnoreCase);
            });
            x.TurnedOn.Sort(StringComparer.OrdinalIgnoreCase);
            x.Shortened.Sort(StringComparer.OrdinalIgnoreCase);
            return x;
        }

        public const string AllPcs = "All PCs";

        // 1.5 review: a group the file does not have gives the settings of All PCs.
        static void AddScope(SettingsImpact x, string group)
        {
            string name = string.IsNullOrEmpty(group) ? AllPcs : group;
            foreach (string s in x.Scopes) if (string.Equals(s, name, StringComparison.OrdinalIgnoreCase)) return;
            x.Scopes.Add(name);
        }

        static bool TurnsOn(Dictionary<string, object> was, Dictionary<string, object> now)
        {
            return Effective(now, "SmartMode") as string == "On" && Effective(was, "SmartMode") as string != "On";
        }

        // A deadline that was not set counts as the 48 hours a PC starts with.
        static bool Shortens(Dictionary<string, object> was, Dictionary<string, object> now)
        {
            object n = Effective(now, "RestartDeadlineHours"), w = Effective(was, "RestartDeadlineHours");
            return n is long && (long)n < (w is long ? (long)w : DefaultDeadlineHours);
        }

        public static List<string> Scopes(CentralSettings c)
        {
            List<string> groups = new List<string>(c.Groups.Keys);
            groups.Sort(StringComparer.OrdinalIgnoreCase);
            groups.Insert(0, null);
            return groups;
        }

        public static string ValueText(string name, object v)
        {
            if (v == null) return "not set";
            if (name == "IncludeOptional" || name == "AllowBios" || name == "ForceOutsideActiveHoursOnly" || name == "BlockVendorRestarts")
                return v is long && (long)v == 1 ? "on" : "off";
            string[] list = v as string[];
            if (list != null) return list.Length == 0 ? "none" : string.Join(", ", list);
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }

        static bool SameValue(object a, object b)
        {
            return (a == null) == (b == null) && (a == null || ValueText("", a) == ValueText("", b));
        }

        public static bool Same(CentralSettings a, CentralSettings b)
        {
            return Differences(a, b).Count == 0;
        }

        // What is different in b, one sentence each.
        public static List<string> Differences(CentralSettings a, CentralSettings b)
        {
            List<string> l = new List<string>();
            foreach (string g in Scopes(b))
                if (g != null && !a.Groups.ContainsKey(g)) l.Add("Group added: " + g);
            foreach (string g in Scopes(a))
                if (g != null && !b.Groups.ContainsKey(g)) l.Add("Group removed: " + g);
            foreach (string scope in Scopes(b))
                foreach (string name in CentralSettings.Names)
                {
                    object was = Get(a, scope, name), now = Get(b, scope, name);
                    if (!SameValue(was, now)) l.Add((scope ?? "All PCs") + ", " + name + ": " + ValueText(name, was) + " -> " + ValueText(name, now));
                }
            Dictionary<string, bool> pcs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in a.Devices.Keys) pcs[d] = true;
            foreach (string d in b.Devices.Keys) pcs[d] = true;
            foreach (string d in pcs.Keys)
            {
                string was, now;
                a.Devices.TryGetValue(d, out was);
                b.Devices.TryGetValue(d, out now);
                if (!string.Equals(was, now, StringComparison.OrdinalIgnoreCase)) l.Add(d + ": " + (was ?? "no group") + " -> " + (now ?? "no group"));
            }
            return l;
        }

        // Puts what was changed from "before" to "mine" on top of "theirs". Where both changed the same value, mine wins.
        public static CentralSettings Merge(CentralSettings before, CentralSettings mine, CentralSettings theirs)
        {
            CentralSettings r = Clone(theirs);
            foreach (string g in Scopes(before))
                if (g != null && !mine.Groups.ContainsKey(g)) RemoveGroup(r, g);
            foreach (string g in Scopes(mine))
                if (g != null && !before.Groups.ContainsKey(g) && !r.Groups.ContainsKey(g)) r.Groups[g] = CentralSettings.NewValues();
            foreach (string scope in Scopes(mine))
                foreach (string name in CentralSettings.Names)
                {
                    object was = Get(before, scope, name), now = Get(mine, scope, name);
                    if (SameValue(was, now)) continue;
                    // A group that the other person removed comes back with what was changed in it here.
                    if (scope != null && !r.Groups.ContainsKey(scope)) r.Groups[scope] = CentralSettings.NewValues();
                    Set(r, scope, name, now);
                }
            Dictionary<string, bool> pcs = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string d in before.Devices.Keys) pcs[d] = true;
            foreach (string d in mine.Devices.Keys) pcs[d] = true;
            foreach (string d in pcs.Keys)
            {
                string was, now;
                before.Devices.TryGetValue(d, out was);
                mine.Devices.TryGetValue(d, out now);
                if (!string.Equals(was, now, StringComparison.OrdinalIgnoreCase)) SetDevice(r, d, now != null && r.Groups.ContainsKey(now) ? now : null);
            }
            return r;
        }
    }

    // The central settings of the store with the changes that are not saved yet.
    public sealed class SettingsDraft
    {
        public CentralSettings Base = CentralSettingsEdit.Empty();
        public CentralSettings Work = CentralSettingsEdit.Empty();
        public string ETag;
        public bool Exists;
        public string Problem;

        public bool Changed { get { return !CentralSettingsEdit.Same(Base, Work); } }

        // Reads the file. keepChanges: what was changed here is put on top of what is read.
        public void Load(ICentralStore store, bool keepChanges)
        {
            CentralFile f = store.Read(CentralPart.Config, CentralNames.Settings);
            CentralSettings read = CentralSettingsEdit.Empty();
            string problem = null;
            if (f != null)
            {
                string error;
                CentralSettings c = CentralSettings.Parse(f.Text, out error);
                if (c != null) read = c;
                else problem = error;
            }
            Work = keepChanges ? CentralSettingsEdit.Merge(Base, Work, read) : CentralSettingsEdit.Clone(read);
            Base = read;
            Problem = problem;
            Exists = f != null;
            ETag = f == null ? null : f.ETag;
        }

        public void Discard()
        {
            Work = CentralSettingsEdit.Clone(Base);
        }

        // Throws CentralConflictException when someone else saved since the file was read, and InvalidOperationException when
        // the PCs would not read the result.
        public void Save(ICentralStore store, string by, DateTime nowUtc)
        {
            CentralSettings next = CentralSettingsEdit.Clone(Work);
            next.Generated = nowUtc;
            string name = HoldFeed.CleanReason(by) ?? "";
            next.By = name.Length == 0 ? null : name.Length > CentralSettings.MaxByLength ? name.Substring(0, CentralSettings.MaxByLength).Trim() : name;
            string text = next.ToJson();
            CentralNames.CheckTag(Exists, ETag);   // 1.5 review
            CentralActions.RefuseWhenReadOnly(); // 1.5 review
            store.Write(CentralPart.Config, CentralNames.Settings, text, Exists ? ETag : null);
            Base = CentralSettingsEdit.Clone(next);
            Work = next;
            Exists = true;
            ETag = CentralNames.UnknownTag;
            try { Load(store, false); }
            catch (CentralException) { }
        }
    }
}
