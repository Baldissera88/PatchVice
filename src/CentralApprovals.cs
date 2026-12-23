namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // One update on the Approvals tab: how it went on the test PCs, and what the approval list says.
    public sealed class ApprovalRow
    {
        public const string Approved = "Approved", Held = "Held", NotApproved = "Not approved";

        public string Key;
        // Null when no report says which version.
        public string Version;
        public string Title, Kind;
        // Test PCs (rings that need no approval) where it is installed, failed, or still waits.
        public int Installed, Failed, Waiting;
        // PCs of any ring where it waits for approval, and failures reported by PCs of the other rings.
        public int ForApproval, OtherFailures;
        // 1.5 review: the test PCs behind Installed, by name, so that a person sees which PCs the number rests on.
        public List<string> InstalledOn = new List<string>();
        // The first install or failure the test PCs report (UTC).
        public DateTime? SinceUtc;
        public bool IsHeld;
        public string HoldReason;
        // The entry that approves it, or null.
        public ApprovalEntry Approval;
        // True when the approval was changed here and is not saved yet.
        public bool Unsaved;

        public string State { get { return IsHeld ? Held : Approval != null ? Approved : NotApproved; } }

        public string StateText { get { return State + (Unsaved ? " (not saved)" : ""); } }

        // "anna@contoso.example, 20 Dec"
        public string ByText
        {
            get
            {
                if (Approval == null) return "";
                string s = Approval.By ?? "";
                if (Approval.At.HasValue) s += (s.Length > 0 ? ", " : "") + Approval.At.Value.ToLocalTime().ToString("d MMM", CultureInfo.InvariantCulture);
                if (Approval.Version == null && Version != null) s += (s.Length > 0 ? ", " : "") + "any version";
                return s;
            }
        }
    }

    // A change to the approval list that is not saved yet.
    public sealed class ApprovalChange
    {
        public bool Approve;
        public string Key;
        // Approve: the version that is approved, null for any. Withdraw: the version of the row.
        public string Version;
        public string Note;
        // For the texts only.
        public string Title;
    }

    // Every decision of the Approvals tab, without a window.
    public static class CentralApprovals
    {
        internal static bool Same(string a, string b) // 1.6 (R): shared with the rollout view
        {
            return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        }

        // An entry counts for a row the way the planner of the PC counts it (ApprovalMerge).
        public static bool Covers(ApprovalEntry e, string key, string version)
        {
            return e != null && Same(e.Key, key) && (e.Version == null || Same(e.Version, version));
        }

        public static bool IsTestRing(string ring, ICollection<Ring> needApproval)
        {
            Ring r;
            if (string.IsNullOrEmpty(ring) || !Enum.TryParse<Ring>(ring, out r)) return false;
            return needApproval == null || !needApproval.Contains(r);
        }

        // "Pilot", "Pilot and Early" or "none".
        public static string TestRings(ICollection<Ring> needApproval)
        {
            List<string> l = new List<string>();
            foreach (Ring r in new Ring[] { Ring.Pilot, Ring.Early, Ring.Broad })
                if (needApproval == null || !needApproval.Contains(r)) l.Add(r.ToString());
            return l.Count == 0 ? "none" : string.Join(" and ", l.ToArray());
        }

        sealed class Tally
        {
            public ApprovalRow Row = new ApprovalRow();
            public Dictionary<string, bool> Installed = new Dictionary<string, bool>(), Failed = new Dictionary<string, bool>(),
                Waiting = new Dictionary<string, bool>(), ForApproval = new Dictionary<string, bool>(), OtherFailures = new Dictionary<string, bool>();
        }

        static Tally Get(Dictionary<string, Tally> table, string key, string version)
        {
            string id = key.ToLowerInvariant() + "|" + (version ?? "").ToLowerInvariant();
            Tally t;
            if (!table.TryGetValue(id, out t))
            {
                table[id] = t = new Tally();
                t.Row.Key = key;
                t.Row.Version = version;
            }
            return t;
        }

        static string Text(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        static string Version(string v)
        {
            v = Text(v);
            return v != null && ApprovalFeed.ValidVersion(v) ? v : null;
        }

        // The rows: every update that the test PCs installed, failed or still wait for, every update that any PC holds back for
        // approval, and every entry of the list that no report mentions. holds may be null.
        public static List<ApprovalRow> Rows(IList<FleetReport> reports, ApprovalFeed list, HoldFeed holds, ICollection<Ring> needApproval, DateTime nowUtc)
        {
            Dictionary<string, Tally> table = new Dictionary<string, Tally>(StringComparer.Ordinal);
            // What the updates are first, so that a failure without a version can be put on the versions that are known.
            foreach (FleetReport r in reports)
            {
                bool test = IsTestRing(r.Ring, needApproval);
                foreach (FleetReportItem i in r.Items)
                {
                    if (i.Action != SmartAction.Wait.ToString() && !test) continue;
                    bool forApproval = i.Reason == WaitReason.NeedsApproval.ToString();
                    if (!test && !forApproval) continue;
                    if (!ApprovalFeed.ValidKey(i.Key)) continue;
                    Tally t = Get(table, i.Key, Version(i.Version));
                    if (t.Row.Title == null) t.Row.Title = Text(i.Title);
                    if (t.Row.Kind == null) t.Row.Kind = Text(i.Kind);
                    if (forApproval) t.ForApproval[r.Device] = true;
                    if (test && i.Action == SmartAction.Wait.ToString()) t.Waiting[r.Device] = true;
                }
                if (!test) continue;
                foreach (FleetReportRecent e in r.Recent)
                {
                    if (!ApprovalFeed.ValidKey(e.Key) || (Version(e.Version) == null && e.Result != FleetReportRecent.Installed)) continue;
                    Tally t = Get(table, e.Key, Version(e.Version));
                    if (t.Row.Title == null) t.Row.Title = Text(e.Title);
                }
            }
            Dictionary<string, List<Tally>> byKey = new Dictionary<string, List<Tally>>(StringComparer.OrdinalIgnoreCase);
            foreach (Tally t in table.Values) Add(byKey, t);
            foreach (FleetReport r in reports)
            {
                bool test = IsTestRing(r.Ring, needApproval);
                // Newest first: the newest result of a PC for an update is the one that counts.
                List<FleetReportRecent> recent = new List<FleetReportRecent>(r.Recent);
                recent.Sort(delegate (FleetReportRecent a, FleetReportRecent b) { return b.When.CompareTo(a.When); });
                Dictionary<Tally, bool> decided = new Dictionary<Tally, bool>();
                foreach (FleetReportRecent e in recent)
                {
                    if (!ApprovalFeed.ValidKey(e.Key)) continue;
                    bool ok = e.Result == FleetReportRecent.Installed;
                    string version = Version(e.Version);
                    List<Tally> rows;
                    byKey.TryGetValue(e.Key, out rows);
                    List<Tally> hit = new List<Tally>();
                    if (rows != null)
                        foreach (Tally t in rows)
                            if (version == null ? !ok : Same(t.Row.Version, version)) hit.Add(t);
                    if (hit.Count == 0 && test && (ok || version == null))
                    {
                        Tally t = Get(table, e.Key, version);
                        if (t.Row.Title == null) t.Row.Title = Text(e.Title);
                        Add(byKey, t);
                        hit.Add(t);
                    }
                    foreach (Tally t in hit)
                    {
                        if (!test)
                        {
                            if (!ok) t.OtherFailures[r.Device] = true;
                            continue;
                        }
                        if (!t.Row.SinceUtc.HasValue || e.When < t.Row.SinceUtc.Value) t.Row.SinceUtc = e.When;
                        if (decided.ContainsKey(t)) continue;
                        decided[t] = true;
                        (ok ? t.Installed : t.Failed)[r.Device] = true;
                        if (ok) t.Waiting.Remove(r.Device);
                    }
                }
            }
            if (list != null)
                foreach (ApprovalEntry a in list.Approved)
                {
                    bool mentioned = false;
                    foreach (Tally t in table.Values) if (Covers(a, t.Row.Key, t.Row.Version)) mentioned = true;
                    if (!mentioned) Get(table, a.Key, a.Version);
                }
            Dictionary<string, HoldFeedEntry> held = ActiveHolds(holds, nowUtc); // 1.6 (R)
            List<ApprovalRow> result = new List<ApprovalRow>();
            foreach (Tally t in table.Values)
            {
                ApprovalRow row = t.Row;
                row.Installed = t.Installed.Count;
                row.InstalledOn = new List<string>(t.Installed.Keys);
                row.InstalledOn.Sort(StringComparer.OrdinalIgnoreCase);
                row.Failed = t.Failed.Count;
                row.Waiting = t.Waiting.Count;
                row.ForApproval = t.ForApproval.Count;
                row.OtherFailures = t.OtherFailures.Count;
                if (row.Title == null) row.Title = row.Key;
                HoldFeedEntry hold = HoldOf(held, row.Key); // 1.6 (R)
                if (hold != null)
                {
                    row.IsHeld = true;
                    row.HoldReason = hold.Reason;
                }
                if (list != null)
                    foreach (ApprovalEntry a in list.Approved)
                        if (Covers(a, row.Key, row.Version) && (row.Approval == null || a.Version != null)) row.Approval = a;
                result.Add(row);
            }
            result.Sort(Compare);
            return result;
        }

        // 1.6 (R): the holds in force, by key.
        internal static Dictionary<string, HoldFeedEntry> ActiveHolds(HoldFeed holds, DateTime nowUtc)
        {
            Dictionary<string, HoldFeedEntry> held = new Dictionary<string, HoldFeedEntry>(StringComparer.OrdinalIgnoreCase);
            if (holds != null)
                foreach (HoldFeedEntry h in holds.Active(nowUtc))
                    if (h.Key != null) held[h.Key] = h;
            return held;
        }

        // The hold of an update, or null. The keys of the hold feed are cleaned (lower case, no odd characters), so both forms
        // are tried.
        internal static HoldFeedEntry HoldOf(Dictionary<string, HoldFeedEntry> held, string key)
        {
            HoldFeedEntry hold;
            return held.TryGetValue(key, out hold) || held.TryGetValue(FleetHoldKeys.Clean(key) ?? key, out hold) ? hold : null;
        }

        static void Add(Dictionary<string, List<Tally>> byKey, Tally t)
        {
            List<Tally> l;
            if (!byKey.TryGetValue(t.Row.Key, out l)) byKey[t.Row.Key] = l = new List<Tally>();
            l.Add(t);
        }

        // What waits for a decision first, then what is held, then what is approved.
        static int Compare(ApprovalRow a, ApprovalRow b)
        {
            int c = Rank(a).CompareTo(Rank(b));
            if (c != 0) return c;
            c = b.ForApproval.CompareTo(a.ForApproval);
            if (c != 0) return c;
            c = b.Installed.CompareTo(a.Installed);
            if (c != 0) return c;
            c = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : string.CompareOrdinal(a.Version, b.Version);
        }

        static int Rank(ApprovalRow r) { return r.State == ApprovalRow.NotApproved ? 0 : r.State == ApprovalRow.Held ? 1 : 2; }

        // What "Approve all that installed on N or more test PCs without a failure" would approve. A failure on any PC keeps an
        // update out, and so does an unknown version: that would approve every version.
        public static List<ApprovalRow> Bulk(IList<ApprovalRow> rows, int minInstalled)
        {
            List<ApprovalRow> l = new List<ApprovalRow>();
            foreach (ApprovalRow r in rows)
                if (!r.IsHeld && r.Approval == null && r.Version != null && r.Installed >= Math.Max(1, minInstalled) && r.Failed == 0 && r.OtherFailures == 0)
                    l.Add(r);
            return l;
        }

        // 1.5 review: "PC-1, PC-2, PC-3 and 4 more" for the preview of approving many at once. Reports can be written by any PC,
        // so the names are shown and the person decides.
        public static string PcNames(IList<string> names, int max)
        {
            if (names == null || names.Count == 0) return "";
            List<string> l = new List<string>();
            for (int i = 0; i < names.Count && i < max; i++) l.Add(names[i]);
            string s = string.Join(", ", l.ToArray());
            return names.Count > max ? s + " and " + FleetView.N(names.Count - max) + " more" : s;
        }

        // The list with the changes on top. The list itself is not changed.
        public static ApprovalFeed Apply(ApprovalFeed list, IList<ApprovalChange> changes, string by, DateTime nowUtc)
        {
            ApprovalFeed f = new ApprovalFeed();
            f.Generated = nowUtc;
            if (list != null) f.Approved.AddRange(list.Approved);
            foreach (ApprovalChange c in changes)
            {
                if (c.Approve)
                {
                    f.Approved.RemoveAll(delegate (ApprovalEntry e) { return Same(e.Key, c.Key) && Same(e.Version, c.Version); });
                    ApprovalEntry n = new ApprovalEntry();
                    n.Key = c.Key;
                    n.Version = c.Version;
                    n.Note = Cut(c.Note, ApprovalFeed.MaxNoteLength);
                    n.By = Cut(by, ApprovalFeed.MaxByLength);
                    n.At = nowUtc;
                    f.Approved.Add(n);
                }
                else f.Approved.RemoveAll(delegate (ApprovalEntry e) { return Covers(e, c.Key, c.Version); });
            }
            return f;
        }

        static string Cut(string s, int max)
        {
            if (s == null) return null;
            string t = HoldFeed.CleanReason(s);
            if (string.IsNullOrEmpty(t)) return null;
            return t.Length > max ? t.Substring(0, max).Trim() : t;
        }

        static string Id(ApprovalEntry e) { return e.Key.ToLowerInvariant() + "|" + (e.Version ?? "").ToLowerInvariant(); }

        static string Name(ApprovalEntry e, IDictionary<string, string> titles)
        {
            string title;
            if (titles == null || !titles.TryGetValue(e.Key, out title) || string.IsNullOrEmpty(title)) title = e.Key;
            return title + (e.Version == null ? " (any version)" : " " + e.Version);
        }

        // What another person changed between two readings of the list, one sentence each.
        public static List<string> Differences(ApprovalFeed before, ApprovalFeed after, IDictionary<string, string> titles)
        {
            List<string> l = new List<string>();
            Dictionary<string, ApprovalEntry> old = new Dictionary<string, ApprovalEntry>(StringComparer.Ordinal);
            if (before != null) foreach (ApprovalEntry e in before.Approved) old[Id(e)] = e;
            Dictionary<string, bool> now = new Dictionary<string, bool>(StringComparer.Ordinal);
            if (after != null)
                foreach (ApprovalEntry e in after.Approved)
                {
                    now[Id(e)] = true;
                    ApprovalEntry had;
                    if (!old.TryGetValue(Id(e), out had))
                        l.Add("Approved" + (string.IsNullOrEmpty(e.By) ? "" : " by " + e.By) + ": " + Name(e, titles));
                    else if (had.Note != e.Note)
                        l.Add("Note changed: " + Name(e, titles));
                }
            foreach (KeyValuePair<string, ApprovalEntry> kv in old)
                if (!now.ContainsKey(kv.Key)) l.Add("Approval withdrawn: " + Name(kv.Value, titles));
            return l;
        }
    }

    // The approval list of the store with the changes that are not saved yet.
    public sealed class ApprovalDraft
    {
        // The list as it was last read; empty when there is no file or it cannot be read.
        public ApprovalFeed Base = new ApprovalFeed();
        public string ETag;
        public bool Exists;
        // Why the file in the store cannot be read, or null. Saving then replaces it.
        public string Problem;
        public readonly List<ApprovalChange> Changes = new List<ApprovalChange>();

        public bool Changed { get { return Changes.Count > 0; } }

        // Reads the list again. The changes that are not saved stay.
        public void Load(ICentralStore store)
        {
            CentralFile f = store.Read(CentralPart.Control, CentralNames.Approvals);
            Base = new ApprovalFeed();
            Problem = null;
            Exists = f != null;
            ETag = f == null ? null : f.ETag;
            if (f == null) return;
            string error;
            ApprovalFeed feed = ApprovalFeed.Parse(f.Text, out error);
            if (feed != null) Base = feed;
            else Problem = error;
        }

        public ApprovalFeed Current(string by, DateTime nowUtc)
        {
            return CentralApprovals.Apply(Base, Changes, by, nowUtc);
        }

        // Puts a change on top. A later change for the same update replaces an earlier one, and a change that leaves the list
        // as it was read is forgotten.
        public void Add(ApprovalChange c)
        {
            Changes.RemoveAll(delegate (ApprovalChange x)
            {
                return string.Equals(x.Key, c.Key, StringComparison.OrdinalIgnoreCase) && string.Equals(x.Version, c.Version, StringComparison.OrdinalIgnoreCase);
            });
            // An approval of any version made here is withdrawn from the row of one version.
            if (!c.Approve) Changes.RemoveAll(delegate (ApprovalChange x)
            {
                return x.Approve && x.Version == null && string.Equals(x.Key, c.Key, StringComparison.OrdinalIgnoreCase);
            });
            if (!c.Approve && !Base.Approved.Exists(delegate (ApprovalEntry e) { return CentralApprovals.Covers(e, c.Key, c.Version); })) return;
            Changes.Add(c);
        }

        public bool IsChanged(string key, string version)
        {
            return Changes.Exists(delegate (ApprovalChange x)
            {
                return string.Equals(x.Key, key, StringComparison.OrdinalIgnoreCase) && (x.Version == null || string.Equals(x.Version, version, StringComparison.OrdinalIgnoreCase));
            });
        }

        // Writes the list with the changes. Throws CentralConflictException when someone else saved since it was read, and
        // InvalidOperationException when the result would not be read by the PCs.
        public void Save(ICentralStore store, string by, DateTime nowUtc)
        {
            ApprovalFeed next = Current(by, nowUtc);
            string text = next.ToJson();
            string error;
            if (ApprovalFeed.Parse(text, out error) == null) throw new InvalidOperationException(error);
            CentralNames.CheckTag(Exists, ETag);   // 1.5 review
            CentralActions.RefuseWhenReadOnly(); // 1.5 review
            store.Write(CentralPart.Control, CentralNames.Approvals, text, Exists ? ETag : null);
            Changes.Clear();
            try { Load(store); }
            catch (CentralException)
            {
                // Saved. The version is not known, so the next save finds a conflict and reads again.
                Base = next;
                Exists = true;
                ETag = CentralNames.UnknownTag;
            }
        }
    }
}
