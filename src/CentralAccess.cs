namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // What the Central page offers for a role. It only hides or shows actions: the store decides every write.
    public sealed class CentralActions
    {
        public bool ApproveAndHold;
        public bool ChangeSettings;
        public bool RemoveReports;

        // assumed: only reading is known to work (no role could be looked up), so changes are offered and may be refused.
        public const string ReadOnlySentence = "This PC is read only by policy, so nothing is changed in the central store from here.";

        // 1.5 review: the policy ReadOnly. Tests replace it.
        public static Func<bool> ReadOnlyPolicy = delegate { return Policy.ReadOnly; };

        public static bool ReadOnlyNow()
        {
            try { return ReadOnlyPolicy != null && ReadOnlyPolicy(); }
            catch (Exception) { return true; }
        }

        // 1.5 review: called right before every write to the store, whatever the page offered.
        public static void RefuseWhenReadOnly()
        {
            if (ReadOnlyNow()) throw new CentralDeniedException(ReadOnlySentence);
        }

        // 1.5 review: under the policy ReadOnly no action that writes is offered, whatever the role.
        public static CentralActions For(CentralRole role, bool assumed, bool readOnly)
        {
            return readOnly ? new CentralActions() : For(role, assumed);
        }

        public static string Sentence(CentralRole role, bool assumed, bool readOnly)
        {
            if (!readOnly) return Sentence(role, assumed);
            if (!assumed && role == CentralRole.None) return Sentence(role, assumed);
            return ReadOnlySentence + " You can read everything your role lets you read.";
        }

        public static CentralActions For(CentralRole role, bool assumed)
        {
            CentralActions a = new CentralActions();
            a.ApproveAndHold = assumed || role == CentralRole.Operator || role == CentralRole.Admin;
            a.ChangeSettings = assumed || role == CentralRole.Admin;
            a.RemoveReports = assumed || role == CentralRole.Admin;
            return a;
        }

        public static string Sentence(CentralRole role, bool assumed)
        {
            if (assumed) return "Your role could not be checked. Reading works, changes are offered, and the store decides.";
            switch (role)
            {
                case CentralRole.Admin: return "You are a PatchVice admin: you can change the settings, approve and hold updates, remove reports, and read everything.";
                case CentralRole.Operator: return "You are a PatchVice operator: you can approve and hold updates, and read everything.";
                case CentralRole.Reader: return "You are a PatchVice reader: you can read everything and change nothing.";
                default: return "No PatchVice role was found for you.";
            }
        }
    }

    // The reports of the PCs in the store.
    public sealed class CentralReportSet
    {
        public List<FleetReport> Reports = new List<FleetReport>();
        // Files listed, and files that could not be read as a report.
        public int Listed, Skipped;
        // True when there are more reports than are read.
        public bool Capped;
        // 1.6 review: the PCs of the files that could not be read as a report.
        public readonly List<string> Unread = new List<string>();
        // Name to the report and the version of its file, so that "Read again" only fetches what changed.
        internal Dictionary<string, Seen> Files = new Dictionary<string, Seen>(StringComparer.OrdinalIgnoreCase);

        internal sealed class Seen
        {
            public DateTime Modified;
            public long Size;
            public FleetReport Report;
        }

        public List<SmartDevice> Devices()
        {
            List<SmartDevice> l = new List<SmartDevice>();
            foreach (FleetReport r in Reports) l.Add(r.ToSmartDevice());
            return l;
        }

        public FleetReport Find(string device)
        {
            foreach (FleetReport r in Reports)
                if (string.Equals(r.Device, device, StringComparison.OrdinalIgnoreCase)) return r;
            return null;
        }

        public string Summary()
        {
            string s = FleetView.N(Reports.Count) + (Reports.Count == 1 ? " report read." : " reports read.");
            if (Skipped > 0) s += " " + FleetView.N(Skipped) + (Skipped == 1 ? " file could not be read as a report." : " files could not be read as a report.");
            if (Capped) s += " There are more: only the first " + FleetView.N(CentralReports.MaxReports) + " are read.";
            return s;
        }
    }

    public static class CentralReports
    {
        public const int MaxReports = 20000;
        // So many failures in a row mean the store is gone, not that the files are bad.
        const int MaxFailuresInARow = 20;

        public static CentralReportSet Load(ICentralStore store, CentralReportSet before, int max, Action<int, int> progress, System.Threading.CancellationToken cancel)
        {
            CentralReportSet set = new CentralReportSet();
            List<CentralEntry> list = store.List(CentralPart.Status);
            list.Sort(delegate (CentralEntry a, CentralEntry b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            set.Listed = list.Count;
            if (list.Count > max) { set.Capped = true; list.RemoveRange(max, list.Count - max); }
            int done = 0, inARow = 0;
            foreach (CentralEntry e in list)
            {
                cancel.ThrowIfCancellationRequested();
                if (progress != null && done % 10 == 0) progress(done, list.Count);
                done++;
                // 1.5 review: the list says how large the file is; one that is too large to be a report is not fetched at all.
                string name = e.Name.Substring(0, e.Name.Length - ".json".Length).ToUpperInvariant();
                if (e.Size > FleetReport.MaxBytes) { set.Skipped++; set.Unread.Add(name); continue; }
                CentralReportSet.Seen seen = null;
                if (before != null && before.Files.TryGetValue(name, out seen) && (seen.Modified != e.ModifiedUtc || seen.Size != e.Size)) seen = null;
                FleetReport r = seen == null ? null : seen.Report;
                if (r == null)
                {
                    try
                    {
                        CentralFile f = store.Read(CentralPart.Status, e.Name);
                        // Removed since the list was made.
                        if (f == null) continue;
                        string error;
                        r = FleetReport.Parse(f.Text, out error);
                        inARow = 0;
                    }
                    catch (CentralDeniedException) { throw; }
                    catch (CentralException)
                    {
                        if (++inARow >= MaxFailuresInARow) throw;
                    }
                }
                if (r == null) { set.Skipped++; set.Unread.Add(name); continue; }
                // A report is named after its file: a PC that writes another name into it does not change which PC it is.
                r.Device = name;
                set.Reports.Add(r);
                CentralReportSet.Seen s = new CentralReportSet.Seen();
                s.Modified = e.ModifiedUtc;
                s.Size = e.Size;
                s.Report = r;
                set.Files[name] = s;
            }
            if (progress != null) progress(list.Count, list.Count);
            return set;
        }

        // The plan of a report as a status of the Smart updates page, so that it is worded the same way.
        public static SmartStatus Plan(FleetReport r)
        {
            SmartStatus st = new SmartStatus();
            if (r == null) return st;
            foreach (FleetReportItem i in r.Items)
            {
                PlannedUpdate p = new PlannedUpdate();
                p.Finding = new UpdateFinding();
                p.Finding.Update = new CatalogUpdate();
                p.Finding.Update.Title = string.IsNullOrEmpty(i.Title) ? i.Key : i.Title;
                p.Finding.Update.Version = i.Version;
                p.Finding.Update.Kind = KindOf(i.Kind);
                p.Finding.InstalledVersion = i.InstalledVersion;
                SmartAction action;
                p.Action = Enum.TryParse<SmartAction>(i.Action, out action) && Enum.IsDefined(typeof(SmartAction), action) ? action : SmartAction.Wait;
                WaitReason reason;
                p.Reason = Enum.TryParse<WaitReason>(i.Reason, out reason) && Enum.IsDefined(typeof(WaitReason), reason) ? reason : WaitReason.None;
                p.Text = i.Text;
                p.NotBefore = i.NotBefore.HasValue ? (DateTime?)i.NotBefore.Value.ToLocalTime() : null;
                st.Items.Add(p);
            }
            return st;
        }

        public static UpdateKind KindOf(string kind)
        {
            UpdateKind k;
            return Enum.TryParse<UpdateKind>(kind, out k) && Enum.IsDefined(typeof(UpdateKind), k) ? k : UpdateKind.Driver;
        }

        public static string ResultText(string result)
        {
            return result == FleetReportRecent.Installed ? "Installed" : result == FleetReportRecent.RolledBack ? "Rolled back" : "Failed";
        }
    }
}
