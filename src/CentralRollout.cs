namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // 1.6 (R): how each update goes out, counted from the reports of the PCs. No window here.
    //
    // What "PCs that have or need it" means. A report only lists what a PC installed or failed recently (45 days, 14 days
    // from PatchVice 1.5, at most 100 entries) and what is in its plan now. So a PC is counted for one update and version when
    // its report
    //   - says it installed it (and no newer result of that version says it failed or was rolled back), or
    //   - says it failed or was rolled back (and no newer result says it installed), or the plan says the install failed, or
    //   - has it in the plan, waiting.
    // A PC that installed it earlier, or whose list was cut, does not show and is not counted. A PC that leaves an update out
    // by its own settings (optional, or a kind that is not included) does not need it and is not counted either; it is listed.
    // So the numbers are counts of what the reports say, never a share of all PCs, and no percentage is made from them.
    //
    // Stuck: failed on 2 or more PCs, or PCs wait for the restart window while no PC has installed it for 14 days. When no
    // report shows any install, the 14 days count from the release date; without a release date it is not called stuck.

    public enum RolloutWait { Approval, RingWait, Window, Hold, Paused, ReportOnly, Other }

    public enum RolloutPcStatus { Installed, Failed, RolledBack, Waiting, LeftOut }

    public sealed class RolloutPc
    {
        public string Device, Ring, Model;
        public RolloutPcStatus Status;
        // Set when waiting.
        public RolloutWait Wait;
        // The sentence of the plan of the PC, or null.
        public string Text;
        // When it installed or failed (UTC); null when waiting.
        public DateTime? When;

        public string StatusText
        {
            get
            {
                switch (Status)
                {
                    case RolloutPcStatus.Installed: return "Installed";
                    case RolloutPcStatus.Failed: return "Failed";
                    case RolloutPcStatus.RolledBack: return "Rolled back";
                    case RolloutPcStatus.LeftOut: return "Left out";
                    default: return "Waiting: " + CentralRollout.WaitName(Wait);
                }
            }
        }
    }

    // The count of one ring: installed of the PCs that have or need it.
    public sealed class RolloutRing
    {
        public int Installed, Total;
        public string Text { get { return Total == 0 ? "" : FleetView.N(Installed) + " / " + FleetView.N(Total); } }
    }

    public sealed class RolloutRow
    {
        public const string NotStarted = "Not started", RollingOut = "Rolling out", Stuck = "Stuck", Done = "Done", Held = "Held", Paused = "Paused";

        public string Key, Version, Title, Kind;
        public DateTime? Released;
        public readonly RolloutRing Pilot = new RolloutRing(), Early = new RolloutRing(), Broad = new RolloutRing();
        // All rings, also PCs whose report names none. Failed includes rolled back.
        public int Installed, Failed, Waiting, LeftOut;
        public readonly int[] Waits = new int[Enum.GetValues(typeof(RolloutWait)).Length];
        // UTC, as far as the reports show.
        public DateTime? FirstInstalledUtc, LastInstalledUtc;
        public string State;
        // The reason of the hold in the list of the store, or null.
        public string HoldReason;
        public readonly List<RolloutPc> Pcs = new List<RolloutPc>();

        public int Total { get { return Installed + Failed + Waiting; } }

        // "3 approval, 2 ring wait"
        public string WhyText
        {
            get
            {
                List<string> l = new List<string>();
                for (int i = 0; i < Waits.Length; i++)
                    if (Waits[i] > 0) l.Add(FleetView.N(Waits[i]) + " " + CentralRollout.WaitName((RolloutWait)i));
                return string.Join(", ", l.ToArray());
            }
        }
    }

    public sealed class RolloutData
    {
        public readonly List<RolloutRow> Rows = new List<RolloutRow>();
        // PCs counted, those with PatchVice 1.5 (14 days), and those that left entries of a list out.
        public int Pcs, OldPcs, CutPcs;

        // What the numbers rest on, in plain words.
        public string Basis()
        {
            if (Pcs == 0) return "No PC has reported yet.";
            string s = "Counted from the reports of " + FleetView.N(Pcs) + (Pcs == 1 ? " PC" : " PCs") + ": what waits now, and what was installed or failed in the last " + FleetReport.RecentDays + " days. " +
                "\"3 / 5\" means installed on 3 of the 5 PCs whose reports show that they have or need it. A PC that installed it earlier does not show.";
            if (OldPcs > 0) s += " " + FleetView.N(OldPcs) + (OldPcs == 1 ? " PC has an older PatchVice and reports " : " PCs have an older PatchVice and report ") + FleetReport.ShortRecentDays + " days only.";
            if (CutPcs > 0) s += " " + FleetView.N(CutPcs) + (CutPcs == 1 ? " PC left" : " PCs left") + " entries out of its report because a list was too long.";
            return s;
        }
    }

    public static class CentralRollout
    {
        public const int StuckDays = 14;
        public const int StuckFailures = 2;
        // The reason a paused update carries in a report.
        public const string PausedReason = "Paused";

        public static readonly string[] States = { RolloutRow.Stuck, RolloutRow.Held, RolloutRow.Paused, RolloutRow.RollingOut, RolloutRow.NotStarted, RolloutRow.Done };

        public static string WaitName(RolloutWait w)
        {
            switch (w)
            {
                case RolloutWait.Approval: return "approval";
                case RolloutWait.RingWait: return "ring wait";
                case RolloutWait.Window: return "window";
                case RolloutWait.Hold: return "hold";
                case RolloutWait.Paused: return "paused";
                case RolloutWait.ReportOnly: return "report only";
                default: return "other";
            }
        }

        public static RolloutWait WaitOf(FleetReport r, FleetReportItem i)
        {
            if (i.Reason == PausedReason) return RolloutWait.Paused;
            if (i.Reason == WaitReason.Held.ToString()) return RolloutWait.Hold;
            if (r.Mode == SmartMode.ReportOnly.ToString()) return RolloutWait.ReportOnly;
            if (i.Reason == WaitReason.NeedsApproval.ToString()) return RolloutWait.Approval;
            if (i.Reason == WaitReason.RingWait.ToString()) return RolloutWait.RingWait;
            if (i.Reason == WaitReason.RestartWindow.ToString() || i.Reason == WaitReason.Disruptive.ToString()) return RolloutWait.Window;
            return RolloutWait.Other;
        }

        // One report per PC: the newest one, whatever the case of its name.
        public static List<FleetReport> OnePerPc(IEnumerable<FleetReport> reports)
        {
            Dictionary<string, FleetReport> byName = new Dictionary<string, FleetReport>(StringComparer.OrdinalIgnoreCase);
            if (reports != null)
                foreach (FleetReport r in reports)
                {
                    if (r == null || string.IsNullOrEmpty(r.Device)) continue;
                    FleetReport had;
                    if (!byName.TryGetValue(r.Device, out had) || r.Written > had.Written) byName[r.Device] = r;
                }
            List<FleetReport> l = new List<FleetReport>(byName.Values);
            l.Sort(delegate (FleetReport a, FleetReport b) { return string.Compare(a.Device, b.Device, StringComparison.OrdinalIgnoreCase); });
            return l;
        }

        static string Clean(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? "" : s.Trim();
        }

        // What one report says about one version of one update.
        sealed class Seen
        {
            public string Key, Version;
            public FleetReportItem Item;
            public FleetReportRecent Newest;
            // Every install counts for these, also one that failed or was rolled back later.
            public DateTime? First, Last;
        }

        // holds: the hold list of the store, or null when there is none or it cannot be read.
        public static RolloutData Build(IEnumerable<FleetReport> reports, HoldFeed holds, DateTime nowUtc)
        {
            RolloutData data = new RolloutData();
            List<FleetReport> pcs = OnePerPc(reports);
            Dictionary<string, RolloutRow> rows = new Dictionary<string, RolloutRow>(StringComparer.OrdinalIgnoreCase);
            foreach (FleetReport r in pcs)
            {
                data.Pcs++;
                if (!r.RecentCut.HasValue) data.OldPcs++;
                if (r.RecentCut == true || r.ItemsCut) data.CutPcs++;
                foreach (Seen s in SeenBy(r)) Count(rows, r, s);
            }
            Dictionary<string, HoldFeedEntry> held = CentralApprovals.ActiveHolds(holds, nowUtc);
            foreach (RolloutRow row in rows.Values)
            {
                if (row.Total == 0) continue;
                if (row.Title == null) row.Title = row.Key;
                HoldFeedEntry h = CentralApprovals.HoldOf(held, row.Key);
                if (h != null) row.HoldReason = h.Reason ?? "";
                row.State = StateOf(row, nowUtc);
                data.Rows.Add(row);
            }
            data.Rows.Sort(Compare);
            return data;
        }

        static List<Seen> SeenBy(FleetReport r)
        {
            Dictionary<string, Seen> seen = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);
            Func<string, string, Seen> get = delegate (string key, string version)
            {
                string id = key + "|" + version;
                Seen s;
                if (!seen.TryGetValue(id, out s)) { seen[id] = s = new Seen(); s.Key = key; s.Version = version; }
                return s;
            };
            foreach (FleetReportItem i in r.Items)
            {
                if (string.IsNullOrEmpty(i.Key)) continue;
                Seen s = get(i.Key, Clean(i.Version));
                if (s.Item == null) s.Item = i;
            }
            List<FleetReportRecent> recent = new List<FleetReportRecent>(r.Recent);
            // Those with a version first, so that a failure without one can be put on them.
            recent.Sort(delegate (FleetReportRecent a, FleetReportRecent b)
            {
                int c = (Clean(a.Version).Length == 0).CompareTo(Clean(b.Version).Length == 0);
                return c != 0 ? c : b.When.CompareTo(a.When);
            });
            foreach (FleetReportRecent e in recent)
            {
                if (string.IsNullOrEmpty(e.Key)) continue;
                string version = Clean(e.Version);
                List<Seen> hit = new List<Seen>();
                // A failure without a version (from the state or a health check) belongs to the versions this PC has of the update.
                if (version.Length == 0 && e.Result != FleetReportRecent.Installed)
                    foreach (Seen s in seen.Values)
                        if (s.Version.Length > 0 && CentralApprovals.Same(s.Key, e.Key)) hit.Add(s);
                if (hit.Count == 0) hit.Add(get(e.Key, version));
                foreach (Seen s in hit)
                {
                    if (s.Newest == null || e.When > s.Newest.When) s.Newest = e;
                    if (e.Result != FleetReportRecent.Installed) continue;
                    if (!s.First.HasValue || e.When < s.First.Value) s.First = e.When;
                    if (!s.Last.HasValue || e.When > s.Last.Value) s.Last = e.When;
                }
            }
            return new List<Seen>(seen.Values);
        }

        static void Count(Dictionary<string, RolloutRow> rows, FleetReport r, Seen s)
        {
            string id = s.Key + "|" + s.Version;
            RolloutRow row;
            if (!rows.TryGetValue(id, out row))
            {
                rows[id] = row = new RolloutRow();
                row.Key = s.Key;
                row.Version = s.Version;
            }
            FleetReportItem i = s.Item;
            FleetReportRecent e = s.Newest;
            string title = Clean(i != null && !string.IsNullOrWhiteSpace(i.Title) ? i.Title : e == null ? null : e.Title);
            if (row.Title == null && title.Length > 0) row.Title = title;
            string kind = Clean(i != null && i.Kind != null ? i.Kind : e == null ? null : e.Kind);
            if (row.Kind == null && kind.Length > 0) row.Kind = kind;
            DateTime? released = i != null && i.Released.HasValue ? i.Released : e == null ? null : e.Released;
            if (released.HasValue && (!row.Released.HasValue || released.Value < row.Released.Value)) row.Released = released;
            if (s.First.HasValue && (!row.FirstInstalledUtc.HasValue || s.First.Value < row.FirstInstalledUtc.Value)) row.FirstInstalledUtc = s.First;
            if (s.Last.HasValue && (!row.LastInstalledUtc.HasValue || s.Last.Value > row.LastInstalledUtc.Value)) row.LastInstalledUtc = s.Last;

            RolloutPc pc = new RolloutPc();
            pc.Device = r.Device;
            pc.Ring = r.Ring;
            pc.Model = r.Model;
            bool planFailed = i != null && i.Reason == WaitReason.Failed.ToString();
            if (planFailed) { pc.Status = RolloutPcStatus.Failed; pc.When = e == null || e.Result == FleetReportRecent.Installed ? (DateTime?)null : e.When; }
            else if (e != null)
            {
                pc.Status = e.Result == FleetReportRecent.Installed ? RolloutPcStatus.Installed : e.Result == FleetReportRecent.RolledBack ? RolloutPcStatus.RolledBack : RolloutPcStatus.Failed;
                pc.When = e.When;
            }
            else if (i.Reason == WaitReason.Optional.ToString() || i.Reason == WaitReason.KindNotIncluded.ToString()) pc.Status = RolloutPcStatus.LeftOut;
            else
            {
                pc.Status = RolloutPcStatus.Waiting;
                pc.Wait = WaitOf(r, i);
            }
            if (i != null && pc.Status != RolloutPcStatus.Installed) pc.Text = i.Text;
            row.Pcs.Add(pc);

            if (pc.Status == RolloutPcStatus.LeftOut) { row.LeftOut++; return; }
            RolloutRing ring = r.Ring == "Pilot" ? row.Pilot : r.Ring == "Early" ? row.Early : r.Ring == "Broad" ? row.Broad : null;
            if (ring != null) ring.Total++;
            if (pc.Status == RolloutPcStatus.Installed)
            {
                row.Installed++;
                if (ring != null) ring.Installed++;
            }
            else if (pc.Status == RolloutPcStatus.Waiting)
            {
                row.Waiting++;
                row.Waits[(int)pc.Wait]++;
            }
            else row.Failed++;
        }

        static string StateOf(RolloutRow row, DateTime nowUtc)
        {
            int held = row.Waits[(int)RolloutWait.Hold];
            if (row.HoldReason != null || (row.Waiting > 0 && held == row.Waiting && row.Failed < StuckFailures)) return RolloutRow.Held;
            if (row.Waits[(int)RolloutWait.Paused] > 0) return RolloutRow.Paused;
            if (row.Failed >= StuckFailures) return RolloutRow.Stuck;
            if (row.Waits[(int)RolloutWait.Window] > 0)
            {
                DateTime? since = row.LastInstalledUtc ?? row.Released;
                if (since.HasValue && (nowUtc - since.Value).TotalDays >= StuckDays) return RolloutRow.Stuck;
            }
            if (row.Installed == 0 && row.Failed == 0) return RolloutRow.NotStarted;
            return row.Waiting == 0 && row.Failed == 0 ? RolloutRow.Done : RolloutRow.RollingOut;
        }

        static int Compare(RolloutRow a, RolloutRow b)
        {
            int c = Array.IndexOf(States, a.State).CompareTo(Array.IndexOf(States, b.State));
            if (c != 0) return c;
            c = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.Compare(a.Version, b.Version, StringComparison.OrdinalIgnoreCase);
        }

        // ---------- what the list shows ----------

        public const string AllStates = "All states", WithFailures = "With failures", AllKinds = "All kinds";

        // state: AllStates, WithFailures or a state. kind: AllKinds or a label of KindLabel. search: in the name, key, version and PCs.
        public static List<RolloutRow> Filter(IList<RolloutRow> rows, string state, string kind, string search)
        {
            List<RolloutRow> l = new List<RolloutRow>();
            string q = (search ?? "").Trim();
            foreach (RolloutRow r in rows)
            {
                if (state == WithFailures) { if (r.Failed == 0) continue; }
                else if (!string.IsNullOrEmpty(state) && state != AllStates && r.State != state) continue;
                if (!string.IsNullOrEmpty(kind) && kind != AllKinds && KindLabel(r.Kind) != kind) continue;
                if (q.Length > 0 && !Has(r.Title, q) && !Has(r.Key, q) && !Has(r.Version, q) && !r.Pcs.Exists(delegate (RolloutPc p) { return Has(p.Device, q); })) continue;
                l.Add(r);
            }
            return l;
        }

        static bool Has(string s, string q) { return s != null && s.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0; }

        public static string KindLabel(string kind)
        {
            UpdateKind k;
            return !string.IsNullOrEmpty(kind) && Enum.TryParse<UpdateKind>(kind, out k) && Enum.IsDefined(typeof(UpdateKind), k) ? SmartPageText.KindLabel(k) : "";
        }

        public static string Csv(IList<RolloutRow> rows, string sep)
        {
            char c = string.IsNullOrEmpty(sep) ? ',' : sep[0];
            StringBuilder b = new StringBuilder();
            Line(b, c, "Update", "Key", "Kind", "Version", "Released", "Pilot installed", "Pilot have or need", "Early installed", "Early have or need", "Broad installed", "Broad have or need",
                "Installed", "Failed or rolled back", "Waiting", "Waiting for approval", "Waiting for the ring", "Waiting for the window", "Waiting, held", "Waiting, paused", "Report only", "Waiting, other",
                "Left out by settings", "First installed (UTC)", "State", "Hold reason");
            foreach (RolloutRow r in rows)
            {
                List<string> cells = new List<string>();
                cells.AddRange(new string[] { r.Title, r.Key, KindLabel(r.Kind), r.Version, Iso(r.Released, "yyyy-MM-dd") });
                foreach (RolloutRing g in new RolloutRing[] { r.Pilot, r.Early, r.Broad }) { cells.Add(N(g.Installed)); cells.Add(N(g.Total)); }
                cells.Add(N(r.Installed));
                cells.Add(N(r.Failed));
                cells.Add(N(r.Waiting));
                foreach (int w in r.Waits) cells.Add(N(w));
                cells.Add(N(r.LeftOut));
                cells.Add(Iso(r.FirstInstalledUtc, "yyyy-MM-dd HH:mm"));
                cells.Add(r.State);
                cells.Add(r.HoldReason);
                Line(b, c, cells.ToArray());
            }
            return b.ToString();
        }

        static string N(int n) { return n.ToString(CultureInfo.InvariantCulture); }
        static string Iso(DateTime? t, string format) { return t.HasValue ? t.Value.ToString(format, CultureInfo.InvariantCulture) : ""; }

        static void Line(StringBuilder b, char sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) b.Append(sep);
                b.Append(FleetCsv.Cell(cells[i], sep));
            }
            b.Append("\r\n");
        }
    }
}
