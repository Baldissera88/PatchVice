namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // What one PV1 line says (see Report-PatchViceSmartStatus.ps1). Missing fields stay null. Dates are the local time of the PC.
    public sealed class Pv1Status
    {
        public string Ring;
        // "Daily", "Weekly" or "Monthly"
        public string Schedule;
        public bool? On;
        // "Off", "ReportOnly" or "On" (1.2 and later). Null: the line has no mode (an older agent): On tells on or off.
        public string Mode;
        public int? Waiting, Installed, Held, Health;
        public bool? RestartPending;
        public DateTime? Deadline, Run;
        public string Error, Summary;
        // The other update tools on the PC (SmartConflicts source ids). Null: the line has no such key (none, or an older agent).
        public List<string> Conflicts;
        // 1.3: open high or critical security advisories (cves=) and BIOS settings that differ from the policy (bios=). Null: not in the line.
        public int? Cves, Bios;
        // 1.4 (A): the state of the 2023 Secure Boot certificates (sbc=): upd, prog, bios, none, task, off, legacy, err or unk. Null: not in the line.
        public string Sbc;
        // 1.4 (B, fleet hold): the updates that failed (hf=) and that were installed (hi=) in the last 14 days, vendor:id, newest first,
        // at most 8 each. Null: not in the line (an older agent).
        public List<string> FailedKeys, InstalledKeys;
        // 1.5 (A): updates that wait for approval (apw=). Null: approval is not required, or an older agent.
        public int? AwaitingApproval;
    }

    // The PV1 line of the status remediation: the mirror of the script (Line) and the strict reader (Parse).
    public static class Pv1
    {
        public const string Prefix = "PV1|";
        const string DateFormat = "yyyy-MM-ddTHH:mm";
        static readonly string[] DateFormats = { "yyyy-MM-ddTHH:mm", "yyyy-MM-ddTHH:mm:ss" };
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        public static readonly string[] Modes = { "Off", "ReportOnly", "On" };

        // Text for a field: no bar, no line break, no control character, cut at max (as Get-Text of the script does).
        public static string Clean(string s, int max)
        {
            if (s == null) return "";
            string t = Regex.Replace(s, "[|\u0000-\u001F\u007F\\s]+", " ").Trim();
            if (t.Length > max) t = t.Substring(0, max).Trim();
            return t;
        }

        static string Num(int? n) { return Math.Max(0, Math.Min(100000, n ?? 0)).ToString(Inv); }
        static string When(DateTime? d) { return d.HasValue ? d.Value.ToString(DateFormat, Inv) : ""; }

        // The line the script writes for these values, at most SmartRollout.MaxLine characters.
        public static string Line(Pv1Status s)
        {
            string ring = Canon(s.Ring, new string[] { "Pilot", "Early", "Broad" }) ?? "";
            string sched = Canon(s.Schedule, new string[] { "Daily", "Weekly", "Monthly" }) ?? "Weekly";
            string mode = Canon(s.Mode, Modes);
            string head = "PV1|ring=" + ring + "|sched=" + sched + "|on=" + (s.On == true ? "1" : "0") + (mode != null ? "|mode=" + mode : "") +
                "|waiting=" + Num(s.Waiting) + "|installed=" + Num(s.Installed) + "|held=" + Num(s.Held) +
                "|restart=" + (s.RestartPending == true ? "1" : "0") + "|deadline=" + When(s.Deadline) +
                "|health=" + Num(s.Health) + "|run=" + When(s.Run) + "|err=" + Clean(s.Error, 160);
            string conflicts = SmartConflicts.SourceList(ToSources(s.Conflicts));
            if (conflicts.Length > 0) head += "|conflicts=" + conflicts;
            if (s.Cves.HasValue) head += "|cves=" + Num(s.Cves);
            if (s.Bios.HasValue) head += "|bios=" + Num(s.Bios);
            string sbc = SecureBootCertRules.CleanCode(s.Sbc); // 1.4 (A)
            if (sbc != null) head += "|sbc=" + sbc;
            if (s.AwaitingApproval.HasValue) head += "|apw=" + Num(s.AwaitingApproval); // 1.5 (A)
            // 1.4 (B, fleet hold): hf= and hi=, whole entries that fit; 60 characters stay free for the other fields and the summary.
            if (s.FailedKeys != null || s.InstalledKeys != null)
            {
                int keyRoom = SmartRollout.MaxLine - head.Length - 60 - 14;
                if (s.FailedKeys != null) { string hf = FleetHoldKeys.Fit(s.FailedKeys, keyRoom); head += "|hf=" + hf; keyRoom -= hf.Length; }
                if (s.InstalledKeys != null) head += "|hi=" + FleetHoldKeys.Fit(s.InstalledKeys, keyRoom);
            }
            head += "|sum=";
            int room = Math.Max(0, SmartRollout.MaxLine - head.Length);
            string sum = Clean(s.Summary, SmartRollout.MaxLine);
            if (sum.Length > room) sum = sum.Substring(0, room).Trim();
            return head + sum;
        }

        static List<UpdateSourceConflict> ToSources(List<string> l)
        {
            List<UpdateSourceConflict> r = new List<UpdateSourceConflict>();
            if (l != null) foreach (string x in l) { UpdateSourceConflict c = new UpdateSourceConflict(); c.Source = x; r.Add(c); }
            return r;
        }

        static string Canon(string v, string[] allowed)
        {
            if (v == null) return null;
            foreach (string a in allowed) if (string.Equals(a, v.Trim(), StringComparison.OrdinalIgnoreCase)) return a;
            return null;
        }

        static int? Int(string v)
        {
            if (string.IsNullOrEmpty(v) || v.Length > 6) return null;
            foreach (char c in v) if (c < '0' || c > '9') return null;
            int n;
            if (!int.TryParse(v, NumberStyles.None, Inv, out n) || n > 100000) return null;
            return n;
        }

        static bool? Flag(string v)
        {
            if (v == "1") return true;
            if (v == "0") return false;
            return null;
        }

        static DateTime? Date(string v)
        {
            DateTime d;
            if (string.IsNullOrEmpty(v) || v.Length > 19) return null;
            if (!DateTime.TryParseExact(v, DateFormats, Inv, DateTimeStyles.None, out d)) return null;
            return d.Year < 2000 || d.Year > 2100 ? (DateTime?)null : d;
        }

        // The first valid PV1 line in the output of a detection script; null when there is none. Other lines are ignored. A line
        // longer than the limit, or one that does not start with "PV1|", is not a status line.
        public static Pv1Status Parse(string output)
        {
            if (string.IsNullOrEmpty(output) || output.Length > 100000) return null;
            foreach (string raw in output.Split('\n'))
            {
                string line = raw.TrimEnd('\r');
                if (line.Length > SmartRollout.MaxLine || !line.StartsWith(Prefix, StringComparison.Ordinal)) continue;
                Pv1Status s = ParseLine(line);
                if (s != null) return s;
            }
            return null;
        }

        public static Pv1Status ParseLine(string line)
        {
            if (line == null || line.Length > SmartRollout.MaxLine || !line.StartsWith(Prefix, StringComparison.Ordinal)) return null;
            Pv1Status s = new Pv1Status();
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.Ordinal);
            // The summary is the last field and may not hold a bar, so a plain split is exact.
            string[] parts = line.Split('|');
            for (int i = 1; i < parts.Length; i++)
            {
                int eq = parts[i].IndexOf('=');
                if (eq <= 0) continue;
                string k = parts[i].Substring(0, eq);
                string v = parts[i].Substring(eq + 1);
                if (seen.ContainsKey(k)) continue;
                seen[k] = true;
                switch (k)
                {
                    case "ring": s.Ring = Canon(v, new string[] { "Pilot", "Early", "Broad" }); break;
                    case "sched": s.Schedule = Canon(v, new string[] { "Daily", "Weekly", "Monthly" }); break;
                    case "on": s.On = Flag(v); break;
                    case "mode": s.Mode = Canon(v, Modes); break;
                    case "waiting": s.Waiting = Int(v); break;
                    case "installed": s.Installed = Int(v); break;
                    case "held": s.Held = Int(v); break;
                    case "restart": s.RestartPending = Flag(v); break;
                    case "deadline": s.Deadline = Date(v); break;
                    case "health": s.Health = Int(v); break;
                    case "run": s.Run = Date(v); break;
                    case "err": s.Error = Clean(v, 300); break;
                    case "conflicts": s.Conflicts = SmartConflicts.ParseList(v); break;
                    case "cves": s.Cves = Int(v); break;
                    case "bios": s.Bios = Int(v); break;
                    case "sbc": s.Sbc = SecureBootCertRules.CleanCode(v); break; // 1.4 (A)
                    case "apw": s.AwaitingApproval = Int(v); break; // 1.5 (A)
                    case "hf": s.FailedKeys = FleetHoldKeys.ParseList(v); break;
                    case "hi": s.InstalledKeys = FleetHoldKeys.ParseList(v); break;
                    case "sum": s.Summary = Clean(v, SmartRollout.MaxLine); break;
                }
            }
            return s;
        }
    }

    // A remediation of the tenant.
    public sealed class SmartScript
    {
        public string Id, Name, Publisher, Version;
    }

    // One device of the status remediation.
    public sealed class SmartDevice
    {
        public string Id, Name, Model, Manufacturer, User;
        // When Intune last got a result from the PC (UTC).
        public DateTime? LastReport;
        public string DetectionState;
        // Null when the PC sent no valid PV1 line.
        public Pv1Status Status;
    }

    public sealed class SmartSummary
    {
        public int Devices, Reporting, RestartPending, Overdue, Health, Errors, NotReporting, Conflicts, ReportOnly;
        // 1.4 (A): PCs that report a Secure Boot certificate state that is not done (see SecureBootCertRules.NeedsAttention).
        public int SecureBoot;
        // 1.5 (I): PCs with updates that wait for approval.
        public int AwaitingApproval;
    }

    public static class SmartFleet
    {
        public const int StaleDays = 3;
        static readonly Regex Guid36 = new Regex("^[0-9A-Fa-f]{8}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{4}-[0-9A-Fa-f]{12}$", RegexOptions.CultureInvariant);
        public const string ScriptsPath = "beta/deviceManagement/deviceHealthScripts?$select=id,displayName,publisher,version&$top=100";

        public static string StatesPath(string scriptId)
        {
            if (scriptId == null || !Guid36.IsMatch(scriptId)) throw new ArgumentException("That is not the id of a remediation.");
            return "beta/deviceManagement/deviceHealthScripts/" + scriptId + "/deviceRunStates?$expand=managedDevice($select=deviceName,manufacturer,model,userPrincipalName)&$top=200";
        }

        static AdminGraphSession Session(IAdminGraph g) { return new AdminGraphSession(g, null); }

        public static List<SmartScript> ListScripts(IAdminGraph g, CancellationToken c)
        {
            List<SmartScript> l = new List<SmartScript>();
            foreach (Dictionary<string, object> d in Session(g).GetAll(ScriptsPath, c, 0))
            {
                string id = AdminJson.Str(d, "id");
                if (id == null || !Guid36.IsMatch(id)) continue;
                SmartScript s = new SmartScript();
                s.Id = id;
                s.Name = AdminJson.Str(d, "displayName") ?? "";
                s.Publisher = AdminJson.Str(d, "publisher") ?? "";
                s.Version = AdminJson.Str(d, "version") ?? "";
                l.Add(s);
            }
            l.Sort(delegate (SmartScript a, SmartScript b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return l;
        }

        // The remediation whose name has "PatchVice" and "status" in it; else the first one with "PatchVice"; else null.
        public static SmartScript AutoPick(IList<SmartScript> all)
        {
            SmartScript first = null;
            if (all == null) return null;
            foreach (SmartScript s in all)
            {
                string n = (s.Name ?? "").ToLowerInvariant();
                if (n.IndexOf("patchvice", StringComparison.Ordinal) < 0) continue;
                if (n.IndexOf("status", StringComparison.Ordinal) >= 0) return s;
                if (first == null) first = s;
            }
            return first;
        }

        public static List<SmartDevice> ParseStates(IEnumerable<Dictionary<string, object>> items)
        {
            List<SmartDevice> l = new List<SmartDevice>();
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (Dictionary<string, object> d in items)
            {
                Dictionary<string, object> m = AdminJson.Obj(AdminJson.Get(d, "managedDevice"));
                SmartDevice x = new SmartDevice();
                x.Id = AdminJson.Str(d, "id") ?? "";
                if (x.Id.Length > 0) { if (seen.ContainsKey(x.Id)) continue; seen[x.Id] = true; }
                x.Name = Pv1.Clean(AdminJson.Str(m, "deviceName"), 100);
                if (x.Name.Length == 0) x.Name = "(unknown device)";
                x.Model = Pv1.Clean(AdminJson.Str(m, "model"), 100);
                x.Manufacturer = Pv1.Clean(AdminJson.Str(m, "manufacturer"), 100);
                x.User = Pv1.Clean(AdminJson.Str(m, "userPrincipalName"), 120);
                x.LastReport = AdminJson.Date(d, "lastStateUpdateDateTime");
                x.DetectionState = Pv1.Clean(AdminJson.Str(d, "detectionState"), 40);
                x.Status = Pv1.Parse(AdminJson.Str(d, "preRemediationDetectionScriptOutput"));
                l.Add(x);
            }
            l.Sort(delegate (SmartDevice a, SmartDevice b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return l;
        }

        public static List<SmartDevice> ReadDevices(IAdminGraph g, string scriptId, CancellationToken c)
        {
            return ParseStates(Session(g).GetAll(StatesPath(scriptId), c, 0));
        }

        // The deadline has passed. Deadlines are the local time of the PC; "now" is the local time of the administrator.
        public static bool IsOverdue(SmartDevice d, DateTime now)
        {
            Pv1Status s = d.Status;
            return s != null && s.RestartPending == true && s.Deadline.HasValue && s.Deadline.Value < now;
        }

        public static bool IsStale(SmartDevice d, DateTime nowUtc)
        {
            return d.Status == null || !d.LastReport.HasValue || d.LastReport.Value < nowUtc.AddDays(-StaleDays);
        }

        public static bool HasHealth(SmartDevice d) { return d.Status != null && d.Status.Health.GetValueOrDefault() > 0; }
        public static bool HasError(SmartDevice d) { return d.Status != null && !string.IsNullOrEmpty(d.Status.Error); }
        public static bool HasConflicts(SmartDevice d) { return d.Status != null && d.Status.Conflicts != null && d.Status.Conflicts.Count > 0; }
        // 1.4 (A): the PC reports Secure Boot certificates that are not done (Legacy BIOS and Secure Boot off do not count).
        public static bool HasSecureBootWork(SmartDevice d)
        {
            SecureBootCertStatus? c = d.Status == null ? null : SecureBootCertRules.FromCode(d.Status.Sbc);
            return c.HasValue && SecureBootCertRules.NeedsAttention(c.Value);
        }

        // "Updated", "Needs BIOS", "In progress"...; empty when the PC does not say (the check is off, an older agent).
        public static string SecureBootText(SmartDevice d)
        {
            SecureBootCertStatus? c = d.Status == null ? null : SecureBootCertRules.FromCode(d.Status.Sbc);
            return c.HasValue ? SecureBootCertRules.Label(c.Value) : "";
        }

        // 1.5 (I)
        public static bool IsWaitingForApproval(SmartDevice d) { return d.Status != null && d.Status.AwaitingApproval.GetValueOrDefault() > 0; }
        public static bool IsRestart(SmartDevice d) { return d.Status != null && d.Status.RestartPending == true; }
        // The PC only reports (policy SmartMode = ReportOnly): it installs nothing and never restarts.
        public static bool IsReportOnly(SmartDevice d) { return d.Status != null && d.Status.Mode == "ReportOnly" && d.Status.On != false; }

        public static SmartSummary Summarize(IList<SmartDevice> all, DateTime now)
        {
            SmartSummary r = new SmartSummary();
            DateTime utc = now.ToUniversalTime();
            foreach (SmartDevice d in all)
            {
                r.Devices++;
                if (IsStale(d, utc)) r.NotReporting++; else r.Reporting++;
                if (IsRestart(d)) r.RestartPending++;
                if (IsOverdue(d, now)) r.Overdue++;
                if (HasHealth(d)) r.Health++;
                if (HasError(d)) r.Errors++;
                if (HasConflicts(d)) r.Conflicts++;
                if (IsReportOnly(d)) r.ReportOnly++;
                if (HasSecureBootWork(d)) r.SecureBoot++; // 1.4 (A)
                if (IsWaitingForApproval(d)) r.AwaitingApproval++; // 1.5 (I)
            }
            return r;
        }

        public static readonly string[] Filters = { "All devices", "Restart pending", "Restart overdue", "Health problems", "Errors", "Not reporting in 3 days", "Other update tools", "Report only", "Waits for approval" };   // 1.5 (I)
        public static readonly string[] RingFilters = { "All rings", "Pilot", "Early", "Broad", "No ring" };

        public static bool Matches(SmartDevice d, int filter, int ring, string search, DateTime now)
        {
            switch (filter)
            {
                case 1: if (!IsRestart(d)) return false; break;
                case 2: if (!IsOverdue(d, now)) return false; break;
                case 3: if (!HasHealth(d)) return false; break;
                case 4: if (!HasError(d)) return false; break;
                case 5: if (!IsStale(d, now.ToUniversalTime())) return false; break;
                case 6: if (!HasConflicts(d)) return false; break;
                case 7: if (!IsReportOnly(d)) return false; break;
                case 8: if (!IsWaitingForApproval(d)) return false; break; // 1.5 (I)
            }
            if (ring > 0)
            {
                string r = d.Status == null ? null : d.Status.Ring;
                if (ring == 4) { if (r != null) return false; }
                else if (r != RingFilters[ring]) return false;
            }
            string[] words = (search ?? "").Trim().ToLowerInvariant().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
            if (words.Length == 0) return true;
            string hay = ((d.Name ?? "") + " " + (d.Model ?? "") + " " + (d.User ?? "")).ToLowerInvariant();
            foreach (string w in words) if (hay.IndexOf(w, StringComparison.Ordinal) < 0) return false;
            return true;
        }

        public static List<SmartDevice> Filter(IList<SmartDevice> all, int filter, int ring, string search, DateTime now)
        {
            List<SmartDevice> l = new List<SmartDevice>();
            foreach (SmartDevice d in all) if (Matches(d, filter, ring, search, now)) l.Add(d);
            return l;
        }

        static string Dt(DateTime? d) { return d.HasValue ? d.Value.ToString("d MMM HH:mm", CultureInfo.InvariantCulture) : ""; }

        public static string DeadlineText(SmartDevice d, DateTime now)
        {
            if (!IsRestart(d)) return "";
            Pv1Status s = d.Status;
            if (!s.Deadline.HasValue) return "Pending";
            return IsOverdue(d, now) ? "Overdue since " + Dt(s.Deadline) : Dt(s.Deadline);
        }

        // "Dell Command | Update, Windows Update" for a device with other update tools; empty for none.
        public static string ConflictsText(SmartDevice d)
        {
            if (!HasConflicts(d)) return "";
            List<string> l = new List<string>();
            foreach (string c in d.Status.Conflicts) l.Add(SmartConflicts.Label(c));
            return string.Join(", ", l.ToArray());
        }

        // "OK" when no BIOS setting differs from the policy, "2 differ"; empty when the PC does not say (no policy, older agent).
        public static string BiosText(SmartDevice d)
        {
            if (d.Status == null || !d.Status.Bios.HasValue) return "";
            int n = d.Status.Bios.Value;
            return n == 0 ? "OK" : n + " differ";
        }

        public static string LastRunText(SmartDevice d) { return d.Status == null ? "" : Dt(d.Status.Run); }

        public static string LastReportText(SmartDevice d)
        {
            return d.LastReport.HasValue ? d.LastReport.Value.ToLocalTime().ToString("d MMM HH:mm", CultureInfo.InvariantCulture) : "";
        }

        public static string RingText(SmartDevice d)
        {
            if (d.Status == null) return "No report";
            return (d.Status.Ring ?? "None") + (d.Status.On == false || d.Status.Mode == "Off" ? " (off)" : IsReportOnly(d) ? " (report only)" : "");
        }

        // "Report only", "On", "Off"; empty for an older agent that does not say.
        public static string ModeText(Pv1Status s)
        {
            if (s == null) return "";
            if (s.On == false || s.Mode == "Off") return "Off";
            if (s.Mode == "ReportOnly") return "Report only";
            if (s.Mode == "On") return "On";
            return "";
        }

        static string N(int? n) { return n.HasValue ? n.Value.ToString(CultureInfo.InvariantCulture) : ""; }

        public static string Csv(IList<SmartDevice> list, string sep, DateTime now)
        {
            char c = string.IsNullOrEmpty(sep) ? ',' : sep[0];
            StringBuilder b = new StringBuilder();
            AddRow(b, c, "Device", "User", "Manufacturer", "Model", "Ring", "Schedule", "Smart updates on", "Mode", "Waiting", "Installed", "Held", "Restart pending",
                "Restart deadline", "Overdue", "Health problems", "Other update tools", "BIOS settings differing", "Open high advisories", "Last run", "Last report (UTC)", "Secure Boot certificates", "Failed updates (14 days)", "Installed updates (14 days)", "Waiting for approval", "Error", "Summary");
            foreach (SmartDevice d in list)
            {
                Pv1Status s = d.Status;
                string iso = "yyyy-MM-dd HH:mm";
                AddRow(b, c, d.Name, d.User, d.Manufacturer, d.Model, s == null ? "" : s.Ring, s == null ? "" : s.Schedule,
                    s == null || !s.On.HasValue ? "" : (s.On.Value ? "Yes" : "No"), s == null ? "" : ModeText(s), s == null ? "" : N(s.Waiting), s == null ? "" : N(s.Installed), s == null ? "" : N(s.Held),
                    s == null || !s.RestartPending.HasValue ? "" : (s.RestartPending.Value ? "Yes" : "No"),
                    s == null || !s.Deadline.HasValue ? "" : s.Deadline.Value.ToString(iso, CultureInfo.InvariantCulture),
                    IsOverdue(d, now) ? "Yes" : "No", s == null ? "" : N(s.Health), ConflictsText(d), s == null ? "" : N(s.Bios), s == null ? "" : N(s.Cves),
                    s == null || !s.Run.HasValue ? "" : s.Run.Value.ToString(iso, CultureInfo.InvariantCulture),
                    d.LastReport.HasValue ? d.LastReport.Value.ToUniversalTime().ToString(iso, CultureInfo.InvariantCulture) : "",
                    SecureBootText(d),
                    s == null || s.FailedKeys == null ? "" : string.Join(" ", s.FailedKeys.ToArray()), s == null || s.InstalledKeys == null ? "" : string.Join(" ", s.InstalledKeys.ToArray()),
                    s == null || !s.AwaitingApproval.HasValue ? "" : N(s.AwaitingApproval),   // 1.5 (I)
                    s == null ? "No status line" : s.Error, s == null ? "" : s.Summary);
            }
            return b.ToString();
        }

        static void AddRow(StringBuilder b, char sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) b.Append(sep);
                b.Append(FleetCsv.Cell(cells[i], sep));
            }
            b.Append("\r\n");
        }

        public static int Compare(SmartDevice a, SmartDevice b, int col, bool desc)
        {
            int r;
            Pv1Status x = a.Status, y = b.Status;
            switch (col)
            {
                case 1: r = string.Compare(a.Model, b.Model, StringComparison.OrdinalIgnoreCase); break;
                case 2: r = string.Compare(RingText(a), RingText(b), StringComparison.OrdinalIgnoreCase); break;
                case 3: r = string.Compare(x == null ? "" : x.Schedule, y == null ? "" : y.Schedule, StringComparison.OrdinalIgnoreCase); break;
                case 4: r = (x == null ? -1 : x.Waiting.GetValueOrDefault()).CompareTo(y == null ? -1 : y.Waiting.GetValueOrDefault()); break;
                case 5: r = Dl(a).CompareTo(Dl(b)); break;
                case 6: r = (x == null ? -1 : x.Health.GetValueOrDefault()).CompareTo(y == null ? -1 : y.Health.GetValueOrDefault()); break;
                case 7: r = (x == null || x.Conflicts == null ? 0 : x.Conflicts.Count).CompareTo(y == null || y.Conflicts == null ? 0 : y.Conflicts.Count); break;
                case 8: r = (x == null ? -1 : x.Bios.GetValueOrDefault(-1)).CompareTo(y == null ? -1 : y.Bios.GetValueOrDefault(-1)); break;
                case 10: r = string.Compare(SecureBootText(a), SecureBootText(b), StringComparison.OrdinalIgnoreCase); break; // 1.4 (A): the column Secure Boot
                case 9: r = (x == null || !x.Run.HasValue ? DateTime.MinValue : x.Run.Value).CompareTo(y == null || !y.Run.HasValue ? DateTime.MinValue : y.Run.Value); break;
                default: r = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); break;
            }
            if (r == 0 && col != 0) r = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return desc ? -r : r;
        }

        static DateTime Dl(SmartDevice d)
        {
            if (!IsRestart(d)) return DateTime.MinValue;
            return d.Status.Deadline ?? DateTime.MaxValue;
        }
    }
}
