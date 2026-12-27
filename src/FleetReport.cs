namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // One update of the plan of a PC.
    public sealed class FleetReportItem
    {
        public string Key, Title, Kind, Version, InstalledVersion, Severity, Action, Reason, Text;
        // UTC.
        public DateTime? NotBefore;
        public bool NeedsRestart;
        // 1.6 (R): the release date the vendor gives (a date, no time of day); null when not known.
        public DateTime? Released;
    }

    // An install or a failure of the last 45 days (14 days in a report of PatchVice 1.5).
    public sealed class FleetReportRecent
    {
        public const string Installed = "installed";
        public const string Failed = "failed";
        public const string RolledBack = "rolledback";

        public string Key, Title, Version;
        // UTC.
        public DateTime When;
        public string Result;
        // 1.6 (R): the kind (a name of UpdateKind) and the release date; null when not known.
        public string Kind;
        public DateTime? Released;
        // 1.6 (R): the CVE numbers that the advisories of an installed update named; empty when none are known.
        public List<string> Cves = new List<string>();
    }

    // The fleet report of one PC, schema 1 (docs/dev/ARCHITECTURE-1.5.md, part B1). It holds no user name, serial number or IP address.
    // What a PC wrote is information, never a command: the reader is strict and nothing in a report is run or opened.
    public sealed class FleetReport
    {
        public const int Schema = 1;
        public const int MaxBytes = 256 * 1024;
        public const int MaxItems = 200;
        public const int MaxRecent = 100;
        public const int RecentDays = 45; // 1.6 (R)
        // 1.6 (R): what a report of PatchVice 1.5 covers, and what the status line and the automatic holds count.
        public const int ShortRecentDays = 14;
        public const int MaxCves = 20; // 1.6 (R)
        public const int MaxConflicts = 10;
        const int MaxCount = 100000;
        const string DateFormat = "yyyy-MM-ddTHH:mm:ssZ";
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        const int DeviceLen = 63, NameLen = 100, ShortLen = 40, ModeLen = 12, BiosLen = 80, ErrorLen = 500, SummaryLen = 600;
        const int KeyLen = 200, TitleLen = 200, WordLen = 40, VersionLen = 80, TextLen = 400;

        public string Device, Vendor, Model, PatchVice;
        // UTC.
        public DateTime Written;
        public string Mode, Ring, Schedule;
        public bool On;
        public int Waiting, Installed, Held;
        // Updates that wait for approval; null when the ring of the PC needs none.
        public int? AwaitingApproval;
        // 1.6 (P): a pause covers the PC; the policy HoldFeed is set. Null: a report of an older version.
        public bool? Paused, HoldFeed;
        // 1.6 review: the "since" of the pause the PC follows; null when it is not paused.
        public DateTime? PausedSince;
        // 1.5 (I): the group the policy CentralGroup of the PC names, which wins over the central settings; null when not set.
        public string PolicyGroup;
        public bool RestartPending;
        // UTC.
        public DateTime? Deadline, NextWindow;
        // Open health problems.
        public int Health;
        public string Error, Summary;
        public List<string> Conflicts = new List<string>();
        public int? Cves, BiosDiffers;
        public string SecureBoot, Bios, Os;
        public List<FleetReportItem> Items = new List<FleetReportItem>();
        public List<FleetReportRecent> Recent = new List<FleetReportRecent>();
        // 1.6 (R): true when entries of Recent were left out. Null in a report of PatchVice 1.5, which covers 14 days and does not say.
        public bool? RecentCut;
        // 1.6 (R): true when updates of the plan were left out.
        public bool ItemsCut;

        // ---------- from the run of the agent ----------

        public static FleetReport From(SmartStatus status, SmartState state, DeviceInfo device, IEnumerable<HistoryEntry> history, DateTime now)
        {
            return From(status, state, device, history, now, null);
        }

        // now: the local time of the PC. Any of state, device, history may be null. schedule is not in the status, so the agent gives it.
        public static FleetReport From(SmartStatus status, SmartState state, DeviceInfo device, IEnumerable<HistoryEntry> history, DateTime now, RestartSchedule? schedule)
        {
            if (status == null) throw new ArgumentNullException("status");
            string serial = device != null ? device.SerialNumber : null;
            FleetReport r = new FleetReport();
            string name = device != null && !string.IsNullOrEmpty(device.ComputerName) ? device.ComputerName : Environment.MachineName;
            r.Device = StatusDropRules.DeviceName(name) ?? "UNKNOWN";
            string pc = name; // 1.5 review: the PC's own name is not cut out of the texts
            if (device != null)
            {
                r.Vendor = Plain(device.Vendor != global::PatchVice.Vendor.Unknown ? Vendors.Name(device.Vendor) : device.Manufacturer, NameLen, serial);
                r.Model = Plain(!string.IsNullOrEmpty(device.FriendlyModel) ? device.FriendlyModel : device.Model, NameLen, serial);
                r.Bios = Plain(!string.IsNullOrEmpty(device.BiosVersion) ? device.BiosVersion : device.BiosVersionRaw, BiosLen, serial);
                if (device.OsBuild > 0) r.Os = device.OsBuild.ToString(Inv) + (device.OsRevision.HasValue ? "." + device.OsRevision.Value.ToString(Inv) : "");
            }
            r.PatchVice = AppInfo.Version;
            r.Written = now.ToUniversalTime();
            r.Mode = status.Mode.ToString();
            r.Ring = status.Ring.ToString();
            r.Schedule = schedule.HasValue ? schedule.Value.ToString() : null;
            r.On = status.Enabled;
            r.Waiting = Count(status.Waiting);
            r.Installed = Count(status.Installed);
            r.Held = Count(status.Held);
            r.RestartPending = state != null && state.RestartPendingSince.HasValue;
            // 1.6 (P): a paused PC has no deadline.
            r.Paused = SmartStatusExtra.Paused(status);
            r.HoldFeed = SmartStatusExtra.HoldFeed(status);
            r.PausedSince = Utc(SmartStatusExtra.PauseSince(status)); // 1.6 review
            if (r.RestartPending && r.Paused != true) r.Deadline = Utc(state.RestartDeadline ?? status.RestartDeadline);
            r.NextWindow = Utc(status.NextWindowStart);
            r.Health = Count(status.Health != null ? status.Health.Count : 0);
            r.AwaitingApproval = ApprovalMerge.StatusCount(status); // 1.5 (I)
            string group = Policy.CentralGroup; // 1.5 (I)
            r.PolicyGroup = group != null && CentralSettings.IsGroupName(group) ? group : null;
            r.Error = ReportScrub.TextOf(status.LastError, ErrorLen, serial, pc, null);
            r.Summary = ReportScrub.TextOf(status.Summary, SummaryLen, serial, pc, null);
            if (status.Conflicts != null)
                foreach (UpdateSourceConflict c in status.Conflicts)
                {
                    // The id of the source only: the evidence text can name paths and users.
                    string id = SmartConflicts.Clean(c == null ? null : c.Source);
                    if (id.Length > 0 && !r.Conflicts.Contains(id) && r.Conflicts.Count < MaxConflicts) r.Conflicts.Add(id);
                }
            r.Cves = SmartSecurityStatus.Cves(status);
            r.BiosDiffers = SmartSecurityStatus.Bios(status);
            r.SecureBoot = SecureBootStatus.Code(status);
            if (status.Items != null)
                foreach (PlannedUpdate p in status.Items)
                {
                    if (p == null || p.Finding == null || p.Finding.Update == null) continue;
                    if (r.Items.Count >= MaxItems) { r.ItemsCut = true; break; } // 1.6 (R)
                    CatalogUpdate u = p.Finding.Update;
                    FleetReportItem i = new FleetReportItem();
                    i.Key = Name(SmartKeys.Of(u), KeyLen);
                    i.Title = Name(u.Title, TitleLen);
                    i.Kind = u.Kind.ToString();
                    i.Version = Name(u.Version, VersionLen);
                    i.InstalledVersion = Name(p.Finding.InstalledVersion, VersionLen);
                    i.Severity = u.Severity.ToString();
                    i.Action = p.Action.ToString();
                    i.Reason = p.Reason.ToString();
                    i.Text = ReportScrub.TextOf(p.Text, TextLen, serial, pc, new string[] { u.Version, p.Finding.InstalledVersion });
                    i.NotBefore = Utc(p.NotBefore);
                    i.NeedsRestart = p.NeedsRestart;
                    i.Released = Day(u.ReleaseDate); // 1.6 (R)
                    r.Items.Add(i);
                }
            bool cut; // 1.6 (R)
            r.Recent = RecentOf(state, history, now, out cut);
            r.RecentCut = cut;
            return r;
        }

        static List<FleetReportRecent> RecentOf(SmartState state, IEnumerable<HistoryEntry> history, DateTime now, out bool cut)
        {
            List<FleetReportRecent> l = new List<FleetReportRecent>();
            DateTime from = now.AddDays(-RecentDays), to = now.AddDays(1);
            Dictionary<string, bool> failed = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (history != null)
                foreach (HistoryEntry e in history)
                {
                    if (e == null || e.Time < from || e.Time > to || string.IsNullOrEmpty(e.Id)) continue;
                    if (e.Id == VendorRestartRules.HistoryId || e.Kind == "smart") continue;
                    string result;
                    switch (e.Result)
                    {
                        case "Success": case "SuccessReboot": case "RebootInitiated": result = FleetReportRecent.Installed; break;
                        case "Failed": case "HashMismatch": result = FleetReportRecent.Failed; break;
                        case RollbackService.ResultName: result = FleetReportRecent.RolledBack; break;
                        default: continue;
                    }
                    string key = (e.Vendor ?? "") + ":" + e.Id;
                    if (result != FleetReportRecent.Installed) failed[key] = true;
                    FleetReportRecent entry = RecentEntry(key, e.Title, e.ToVersion, e.Time, result);
                    // 1.6 (R)
                    entry.Kind = KindName(e.Kind);
                    entry.Released = Day(e.Released);
                    if (result == FleetReportRecent.Installed) entry.Cves = CveIds(e.Cves);
                    l.Add(entry);
                }
            if (state != null)
            {
                // Failures and health findings that the history does not show, as the status line counts them (hf=).
                foreach (KeyValuePair<string, int> f in state.Failures)
                {
                    DateTime at;
                    if (f.Value <= 0 || !state.LastFailure.TryGetValue(f.Key, out at) || at < from || at > to || failed.ContainsKey(f.Key)) continue;
                    l.Add(RecentEntry(f.Key, null, null, at, FleetReportRecent.Failed));
                }
                foreach (HealthFinding h in state.Health)
                {
                    if (h == null || h.Update == null || string.IsNullOrEmpty(h.Update.Id) || h.CheckedAt < from || h.CheckedAt > to) continue;
                    l.Add(RecentEntry(SmartKeys.Of(h.Update), h.Update.Title, null, h.CheckedAt, FleetReportRecent.Failed));
                }
            }
            l.Sort(delegate (FleetReportRecent a, FleetReportRecent b) { return b.When.CompareTo(a.When); });
            cut = l.Count > MaxRecent; // 1.6 (R)
            if (cut) l.RemoveRange(MaxRecent, l.Count - MaxRecent);
            return l;
        }

        static FleetReportRecent RecentEntry(string key, string title, string version, DateTime at, string result)
        {
            FleetReportRecent e = new FleetReportRecent();
            e.Key = Name(key, KeyLen);
            e.Title = Name(title, TitleLen);
            e.Version = Name(version, VersionLen);
            e.When = at.ToUniversalTime();
            e.Result = result;
            return e;
        }

        // 1.6 (R): CVE numbers only, upper case, each once, at most MaxCves.
        public static List<string> CveIds(IEnumerable<string> ids)
        {
            List<string> l = new List<string>();
            if (ids == null) return l;
            foreach (string id in ids)
            {
                if (l.Count >= MaxCves) break;
                if (!IsCve(id)) continue;
                string u = id.ToUpperInvariant();
                if (!l.Contains(u)) l.Add(u);
            }
            return l;
        }

        static bool IsCve(string s) { return s != null && s.Length <= 20 && AdvisoryExtractor.IsCveId(s) && !global::PatchVice.HoldFeed.HasControl(s); }

        // 1.6 (R): the CVE numbers that the advisories of one update name, for the history of its install.
        public static List<string> CvesOf(AdvisoryMap map, CatalogUpdate u)
        {
            List<string> all = new List<string>();
            if (map == null || u == null) return all;
            List<Advisory> found = new List<Advisory>(map.For(u));
            AdvisoryRules.Sort(found);
            foreach (Advisory a in found)
            {
                all.Add(a.Id);
                if (a.Cves != null) all.AddRange(a.Cves);
            }
            return CveIds(all);
        }

        static DateTime? Day(DateTime? t)
        {
            return t.HasValue && t.Value.Year >= 2000 && t.Value.Year <= 2100 ? (DateTime?)DateTime.SpecifyKind(t.Value.Date, DateTimeKind.Utc) : null;
        }

        // The history names a kind as Vendors.KindName does.
        static string KindName(string kind)
        {
            foreach (UpdateKind k in Enum.GetValues(typeof(UpdateKind)))
                if (string.Equals(kind, k.ToString(), StringComparison.OrdinalIgnoreCase)) return k.ToString();
            return null;
        }

        static int Count(int n) { return Math.Max(0, Math.Min(MaxCount, n)); }
        static DateTime? Utc(DateTime? t) { return t.HasValue && t.Value.Year >= 2000 && t.Value.Year <= 2100 ? (DateTime?)t.Value.ToUniversalTime() : null; }
        // Ids, titles and versions come from the vendor catalogs: addresses lose their secret, numbers stay as they are.
        static string Name(string s, int max) { return ReportScrub.Line(ReportScrub.Addresses(s), max); }
        static string Plain(string s, int max, string serial) { return ReportScrub.Text(s, max, serial); }

        // ---------- JSON ----------

        // At most 256 KB: the oldest installs and then the last updates of the plan are left out when it would be larger.
        public string ToJson()
        {
            int items = Math.Min(Items.Count, MaxItems), recent = Math.Min(Recent.Count, MaxRecent);
            string text = Render(items, recent);
            while (Encoding.UTF8.GetByteCount(text) > MaxBytes && (items > 0 || recent > 0))
            {
                if (recent > 0) recent = Math.Max(0, recent - Math.Max(1, recent / 5));
                else items = Math.Max(0, items - Math.Max(1, items / 10));
                text = Render(items, recent);
            }
            return text;
        }

        static void Str(JsonWriter w, string key, string value, int max)
        {
            if (!string.IsNullOrEmpty(value)) w.Str(key, ReportScrub.Line(value, max));
        }

        const string DayFormat = "yyyy-MM-dd"; // 1.6 (R)

        static void WriteDay(JsonWriter w, string key, DateTime? value)
        {
            if (value.HasValue) w.Str(key, value.Value.ToString(DayFormat, Inv));
        }

        static DateTime? ReadDay(Dictionary<string, object> d, string key)
        {
            string s = Read(d, key, 10);
            if (s == null) return null;
            DateTime t;
            if (!DateTime.TryParseExact(s, DayFormat, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) || t.Year < 2000 || t.Year > 2100)
                throw new Bad("The report has a wrong date for \"" + key + "\".");
            return t;
        }

        static void Date(JsonWriter w, string key, DateTime? value)
        {
            if (value.HasValue) w.Str(key, value.Value.ToUniversalTime().ToString(DateFormat, Inv));
        }

        string Render(int items, int recent)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null).Num("schema", Schema);
            w.Str("device", ReportScrub.Line(Device, DeviceLen));
            Str(w, "vendor", Vendor, NameLen);
            Str(w, "model", Model, NameLen);
            Str(w, "patchvice", PatchVice, ShortLen);
            Date(w, "written", Written);
            Str(w, "mode", Mode, ModeLen);
            Str(w, "ring", Ring, ModeLen);
            Str(w, "schedule", Schedule, ModeLen);
            w.Bool("on", On).Num("waiting", Count(Waiting)).Num("installed", Count(Installed)).Num("held", Count(Held));
            if (AwaitingApproval.HasValue) w.Num("awaitingApproval", Count(AwaitingApproval.Value));
            w.Bool("restartPending", RestartPending);
            if (Paused.HasValue) w.Bool("paused", Paused.Value); // 1.6 (P)
            if (HoldFeed.HasValue) w.Bool("holdFeed", HoldFeed.Value);
            Date(w, "pausedSince", PausedSince); // 1.6 review
            Date(w, "deadline", Deadline);
            Date(w, "nextWindow", NextWindow);
            w.Num("health", Count(Health));
            Str(w, "error", Error, ErrorLen);
            Str(w, "summary", Summary, SummaryLen);
            w.BeginArray("conflicts");
            for (int i = 0; i < Conflicts.Count && i < MaxConflicts; i++) w.Str(null, ReportScrub.Line(Conflicts[i], ShortLen));
            w.End();
            if (Cves.HasValue) w.Num("cves", Count(Cves.Value));
            if (BiosDiffers.HasValue) w.Num("biosDiffers", Count(BiosDiffers.Value));
            Str(w, "policyGroup", PolicyGroup, CentralSettings.MaxGroupNameLength); // 1.5 (I)
            Str(w, "secureBoot", SecureBoot, ModeLen);
            Str(w, "bios", Bios, BiosLen);
            Str(w, "os", Os, ShortLen);
            w.BeginArray("items");
            for (int n = 0; n < items; n++)
            {
                FleetReportItem i = Items[n];
                w.Begin(null).Str("key", ReportScrub.Line(i.Key, KeyLen));
                Str(w, "title", i.Title, TitleLen);
                Str(w, "kind", i.Kind, WordLen);
                Str(w, "version", i.Version, VersionLen);
                Str(w, "installedVersion", i.InstalledVersion, VersionLen);
                Str(w, "severity", i.Severity, WordLen);
                Str(w, "action", i.Action, WordLen);
                Str(w, "reason", i.Reason, WordLen);
                Str(w, "text", i.Text, TextLen);
                Date(w, "notBefore", i.NotBefore);
                w.Bool("needsRestart", i.NeedsRestart);
                WriteDay(w, "released", i.Released); // 1.6 (R)
                w.End();
            }
            w.End();
            w.BeginArray("recent");
            for (int n = 0; n < recent; n++)
            {
                FleetReportRecent e = Recent[n];
                w.Begin(null).Str("key", ReportScrub.Line(e.Key, KeyLen));
                Str(w, "title", e.Title, TitleLen);
                Str(w, "version", e.Version, VersionLen);
                Date(w, "when", e.When);
                w.Str("result", e.Result);
                // 1.6 (R)
                Str(w, "kind", e.Kind, WordLen);
                WriteDay(w, "released", e.Released);
                List<string> cves = CveIds(e.Cves);
                if (cves.Count > 0)
                {
                    w.BeginArray("cves");
                    foreach (string c in cves) w.Str(null, c);
                    w.End();
                }
                w.End();
            }
            w.End();
            // 1.6 (R): said when the list here is shorter than what the PC has.
            if (recent < Recent.Count) w.Bool("recentCut", true);
            else if (RecentCut.HasValue) w.Bool("recentCut", RecentCut.Value);
            if (ItemsCut || items < Items.Count) w.Bool("itemsCut", true);
            w.End();
            return w.ToString() + "\n";
        }

        // ---------- the strict reader ----------

        sealed class Bad : Exception
        {
            public Bad(string message) : base(message) { }
        }

        // Null and an error sentence when the text is not a valid report; nothing of it is used then. Names it does not know are
        // ignored, a known name with a wrong value refuses the file.
        public static FleetReport Parse(string text, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text)) { error = "The report is empty."; return null; }
            if (text.Length > MaxBytes || Encoding.UTF8.GetByteCount(text) > MaxBytes) { error = "The report is larger than " + MaxBytes / 1024 + " KB."; return null; }
            try
            {
                string t = text.TrimStart('\uFEFF');
                int end;
                bool complete;
                Dictionary<string, object> d = Json.Parse(t, 0, true, out end, out complete) as Dictionary<string, object>;
                if (d == null || !complete || t.Substring(end).Trim().Length > 0) throw new Bad("The report is not valid JSON.");
                object schema = Json.Get(d, "schema");
                if (!(schema is long) || (long)schema != Schema) throw new Bad("The report has an unknown schema (only schema 1 is read).");
                FleetReport r = new FleetReport();
                r.Device = Read(d, "device", DeviceLen);
                if (string.IsNullOrEmpty(r.Device)) throw new Bad("The report has no device name.");
                DateTime? written = ReadDate(d, "written");
                if (!written.HasValue) throw new Bad("The report has no valid \"written\" time.");
                r.Written = written.Value;
                r.Vendor = Read(d, "vendor", NameLen);
                r.Model = Read(d, "model", NameLen);
                r.PatchVice = Read(d, "patchvice", ShortLen);
                r.Mode = OneOf(d, "mode", "Off", "ReportOnly", "On");
                r.Ring = OneOf(d, "ring", "Pilot", "Early", "Broad");
                r.Schedule = OneOf(d, "schedule", "Daily", "Weekly", "Monthly");
                r.On = ReadBool(d, "on");
                r.Waiting = ReadCount(d, "waiting") ?? 0;
                r.Installed = ReadCount(d, "installed") ?? 0;
                r.Held = ReadCount(d, "held") ?? 0;
                r.AwaitingApproval = ReadCount(d, "awaitingApproval");
                r.RestartPending = ReadBool(d, "restartPending");
                if (d.ContainsKey("paused")) r.Paused = ReadBool(d, "paused"); // 1.6 (P)
                if (d.ContainsKey("holdFeed")) r.HoldFeed = ReadBool(d, "holdFeed");
                r.PausedSince = ReadDate(d, "pausedSince"); // 1.6 review
                r.Deadline = ReadDate(d, "deadline");
                r.NextWindow = ReadDate(d, "nextWindow");
                r.Health = ReadCount(d, "health") ?? 0;
                r.Error = Read(d, "error", ErrorLen);
                r.Summary = Read(d, "summary", SummaryLen);
                foreach (object o in ReadList(d, "conflicts", MaxConflicts))
                {
                    string s = o as string;
                    if (s == null || s.Length == 0 || s.Length > ShortLen || SmartConflicts.Clean(s) != s) throw new Bad("The report has a conflict that is not a source id.");
                    r.Conflicts.Add(s);
                }
                r.Cves = ReadCount(d, "cves");
                r.BiosDiffers = ReadCount(d, "biosDiffers");
                r.PolicyGroup = Read(d, "policyGroup", CentralSettings.MaxGroupNameLength); // 1.5 (I)
                r.SecureBoot = Read(d, "secureBoot", ModeLen);
                r.Bios = Read(d, "bios", BiosLen);
                r.Os = Read(d, "os", ShortLen);
                foreach (object o in ReadList(d, "items", MaxItems))
                {
                    Dictionary<string, object> m = o as Dictionary<string, object>;
                    if (m == null) throw new Bad("The report has an item that is not an object.");
                    FleetReportItem i = new FleetReportItem();
                    i.Key = Read(m, "key", KeyLen);
                    if (string.IsNullOrEmpty(i.Key)) throw new Bad("The report has an item without a key.");
                    i.Title = Read(m, "title", TitleLen);
                    i.Kind = Read(m, "kind", WordLen);
                    i.Version = Read(m, "version", VersionLen);
                    i.InstalledVersion = Read(m, "installedVersion", VersionLen);
                    i.Severity = Read(m, "severity", WordLen);
                    i.Action = Read(m, "action", WordLen);
                    i.Reason = Read(m, "reason", WordLen);
                    i.Text = Read(m, "text", TextLen);
                    i.NotBefore = ReadDate(m, "notBefore");
                    i.NeedsRestart = ReadBool(m, "needsRestart");
                    i.Released = ReadDay(m, "released"); // 1.6 (R)
                    r.Items.Add(i);
                }
                foreach (object o in ReadList(d, "recent", MaxRecent))
                {
                    Dictionary<string, object> m = o as Dictionary<string, object>;
                    if (m == null) throw new Bad("The report has a recent entry that is not an object.");
                    FleetReportRecent e = new FleetReportRecent();
                    e.Key = Read(m, "key", KeyLen);
                    if (string.IsNullOrEmpty(e.Key)) throw new Bad("The report has a recent entry without a key.");
                    e.Title = Read(m, "title", TitleLen);
                    e.Version = Read(m, "version", VersionLen);
                    DateTime? when = ReadDate(m, "when");
                    if (!when.HasValue) throw new Bad("The report has a recent entry without a time.");
                    e.When = when.Value;
                    e.Result = OneOf(m, "result", FleetReportRecent.Installed, FleetReportRecent.Failed, FleetReportRecent.RolledBack);
                    if (e.Result == null) throw new Bad("The report has a recent entry without a result.");
                    // 1.6 (R)
                    e.Kind = OneOf(m, "kind", Enum.GetNames(typeof(UpdateKind)));
                    e.Released = ReadDay(m, "released");
                    foreach (object c in ReadList(m, "cves", MaxCves))
                    {
                        string id = c as string;
                        if (!IsCve(id)) throw new Bad("The report has an advisory number that is not a CVE number.");
                        e.Cves.Add(id.ToUpperInvariant());
                    }
                    r.Recent.Add(e);
                }
                // 1.6 (R)
                if (Json.Get(d, "recentCut") != null) r.RecentCut = ReadBool(d, "recentCut");
                r.ItemsCut = ReadBool(d, "itemsCut");
                return r;
            }
            catch (Bad ex) { error = ex.Message; return null; }
            catch (Exception) { error = "The report cannot be read."; return null; }
        }

        static string Read(Dictionary<string, object> d, string key, int max)
        {
            object v = Json.Get(d, key);
            if (v == null) return null;
            string s = v as string;
            if (s == null || s.Length > max || global::PatchVice.HoldFeed.HasControl(s)) throw new Bad("The report has a wrong value for \"" + key + "\".");
            return s;
        }

        static string OneOf(Dictionary<string, object> d, string key, params string[] allowed)
        {
            string s = Read(d, key, 20);
            if (s == null) return null;
            foreach (string a in allowed) if (s == a) return a;
            throw new Bad("The report has a wrong value for \"" + key + "\".");
        }

        static bool ReadBool(Dictionary<string, object> d, string key)
        {
            object v = Json.Get(d, key);
            if (v == null) return false;
            if (!(v is bool)) throw new Bad("The report has a wrong value for \"" + key + "\".");
            return (bool)v;
        }

        static int? ReadCount(Dictionary<string, object> d, string key)
        {
            object v = Json.Get(d, key);
            if (v == null) return null;
            if (!(v is long) || (long)v < 0 || (long)v > MaxCount) throw new Bad("The report has a wrong value for \"" + key + "\".");
            return (int)(long)v;
        }

        static DateTime? ReadDate(Dictionary<string, object> d, string key)
        {
            string s = Read(d, key, 30);
            if (s == null) return null;
            DateTime t;
            if (!DateTime.TryParseExact(s, DateFormat, Inv, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t) || t.Year < 2000 || t.Year > 2100)
                throw new Bad("The report has a wrong time for \"" + key + "\".");
            return t;
        }

        static List<object> ReadList(Dictionary<string, object> d, string key, int max)
        {
            object v = Json.Get(d, key);
            if (v == null) return new List<object>();
            List<object> l = v as List<object>;
            if (l == null || l.Count > max) throw new Bad("The report has a wrong or too long list \"" + key + "\".");
            return l;
        }

        // ---------- as a Fleet device ----------

        static DateTime? Local(DateTime? utc) { return utc.HasValue ? (DateTime?)utc.Value.ToLocalTime() : null; }

        // The same object the status remediation gives, so the Fleet lists, filters, exports and hold rules work on reports.
        // Deadline and last run become the local time of this PC (the administrator's), LastReport stays UTC.
        public SmartDevice ToSmartDevice()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = Ring;
            s.Schedule = Schedule;
            s.On = On;
            s.Mode = Mode;
            s.Waiting = Waiting;
            s.Installed = Installed;
            s.Held = Held;
            s.Health = Health;
            s.AwaitingApproval = AwaitingApproval; // 1.5 (I)
            s.RestartPending = RestartPending;
            s.Deadline = Local(Deadline);
            s.Run = Local(Written);
            s.Error = Pv1.Clean(Error, 300);
            s.Summary = Pv1.Clean(Summary, SummaryLen);
            s.Conflicts = Conflicts.Count > 0 ? new List<string>(Conflicts) : null;
            s.Cves = Cves;
            s.Bios = BiosDiffers;
            s.Sbc = SecureBootCertRules.CleanCode(SecureBoot);
            Keys(out s.FailedKeys, out s.InstalledKeys);
            SmartDevice d = new SmartDevice();
            d.Id = Device;
            d.Name = Pv1.Clean(Device, NameLen);
            d.Model = Pv1.Clean(Model, NameLen);
            d.Manufacturer = Pv1.Clean(Vendor, NameLen);
            d.User = "";
            d.LastReport = Written;
            d.DetectionState = "";
            d.Status = s;
            return d;
        }

        // As the status line has them: a key whose newest event is a success is not failed; installed is every key that went in.
        void Keys(out List<string> failed, out List<string> installed)
        {
            List<FleetReportRecent> l = new List<FleetReportRecent>(Recent);
            l.Sort(delegate (FleetReportRecent a, FleetReportRecent b) { return b.When.CompareTo(a.When); });
            failed = new List<string>();
            installed = new List<string>();
            Dictionary<string, bool> newest = new Dictionary<string, bool>(StringComparer.Ordinal);
            DateTime from = Written.AddDays(-ShortRecentDays); // 1.6 (R): as the status line, although the report keeps 45 days
            foreach (FleetReportRecent e in l)
            {
                string k = FleetHoldKeys.Clean(e.Key);
                if (k == null || (Written != DateTime.MinValue && e.When < from)) continue;
                bool ok = e.Result == FleetReportRecent.Installed;
                if (!newest.ContainsKey(k))
                {
                    newest[k] = ok;
                    if (!ok) failed.Add(k);
                }
                if (ok && !installed.Contains(k)) installed.Add(k);
            }
        }
    }

    // Reads the status folder of the central store (or any folder of reports).
    public static class FleetReportFolder
    {
        public const int MaxFiles = 20000;
        const int MaxNotes = 20;

        // The newest report of each PC, by name. A file that does not parse is skipped. A report is named after its file: a PC
        // that writes another name into the file does not change which PC it is listed as. notes may be null.
        public static List<FleetReport> Read(string folder, List<string> notes)
        {
            return Read(folder, notes, MaxFiles);
        }

        public static List<FleetReport> Read(string folder, List<string> notes, int maxFiles)
        {
            Dictionary<string, FleetReport> byName = new Dictionary<string, FleetReport>(StringComparer.Ordinal);
            int skipped = 0, noted = 0, seen = 0;
            Action<string> say = delegate (string t) { if (notes != null && noted++ < MaxNotes) notes.Add(t); };
            try
            {
                if (string.IsNullOrEmpty(folder) || !WinPath.IsValid(folder) || !Directory.Exists(folder))
                {
                    say("The folder of the reports was not found.");
                    return new List<FleetReport>();
                }
                foreach (string file in Directory.EnumerateFiles(folder, "*.json"))
                {
                    if (!file.EndsWith(".json", StringComparison.OrdinalIgnoreCase)) continue;
                    if (++seen > maxFiles) { say("Only the first " + maxFiles + " files of the folder were read."); break; }
                    string name = Path.GetFileNameWithoutExtension(file).ToUpperInvariant();
                    string why = null;
                    FleetReport r = null;
                    if (!StatusDropRules.IsDeviceName(name)) why = "the name is not a computer name.";
                    else
                    {
                        try
                        {
                            string text = ReadCapped(file, out why);
                            if (text != null) r = FleetReport.Parse(text, out why);
                        }
                        catch (Exception ex) { why = ex.Message; }
                    }
                    if (r == null) { skipped++; say(ReportScrub.Line(Path.GetFileName(file), 80) + " was skipped: " + why); continue; }
                    r.Device = name;
                    FleetReport had;
                    if (!byName.TryGetValue(name, out had) || r.Written > had.Written) byName[name] = r;
                }
            }
            catch (Exception ex) { say("The folder of the reports could not be read: " + ex.Message); }
            if (skipped > 0 && notes != null) notes.Add(skipped + (skipped == 1 ? " file was" : " files were") + " skipped.");
            List<FleetReport> l = new List<FleetReport>(byName.Values);
            l.Sort(delegate (FleetReport a, FleetReport b) { return string.CompareOrdinal(a.Device, b.Device); });
            return l;
        }

        // The text of a file of at most 256 KB, or null and why. Never reads more, also when the file grows while it is read.
        static string ReadCapped(string file, out string why)
        {
            why = null;
            byte[] b;
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[8192];
                int n;
                while (ms.Length <= FleetReport.MaxBytes && (n = fs.Read(buf, 0, buf.Length)) > 0) ms.Write(buf, 0, n);
                b = ms.ToArray();
            }
            if (b.Length > FleetReport.MaxBytes) { why = "it is larger than " + FleetReport.MaxBytes / 1024 + " KB."; return null; }
            try { return new UTF8Encoding(false, true).GetString(b); }
            catch (Exception) { why = "it is not text."; return null; }
        }
    }
}
