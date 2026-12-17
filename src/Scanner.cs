namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Threading;

    public sealed class ScanResult
    {
        public DeviceInfo Device;
        public CatalogResult Catalog;
        public List<UpdateFinding> Findings = new List<UpdateFinding>();
        // False for a PC without a vendor catalog (other make, no model id): see UnsupportedReason.
        public bool Supported = true;
        public string UnsupportedReason;
        // Set when the catalog could not be loaded; Findings is then empty.
        public string Error;
        public Dictionary<UpdateState, int> CountByState = new Dictionary<UpdateState, int>();
        // Updates that are Available, by kind.
        public Dictionary<UpdateKind, int> AvailableByKind = new Dictionary<UpdateKind, int>();
        public int AvailableCount;
        // Available updates that PatchVice installed already and that finish after a restart; they are not in AvailableCount.
        public int RestartCount;
        public List<string> Warnings = new List<string>();
        public TimeSpan Duration;

        public int Count(UpdateState s)
        {
            int n;
            return CountByState.TryGetValue(s, out n) ? n : 0;
        }

        public int AvailableOf(UpdateKind k)
        {
            int n;
            return AvailableByKind.TryGetValue(k, out n) ? n : 0;
        }
    }

    // Inventory + catalog -> findings. The vendor engines are given in the constructor, so this class knows no vendor.
    public sealed class Scanner
    {
        readonly Dictionary<Vendor, IVendorCatalog> catalogs;

        // Only these kinds are kept. Null or empty: all.
        public List<UpdateKind> AllowedKinds;
        // Keep NotApplicable findings (with their reason). The window hides them by default.
        public bool IncludeNotApplicable = true;
        // The installs that wait for a restart. Matching Available findings get RestartPending and are not ticked. Null: none.
        public PendingStore Pending;

        public Scanner(Dictionary<Vendor, IVendorCatalog> catalogs)
        {
            this.catalogs = catalogs ?? new Dictionary<Vendor, IVendorCatalog>();
        }

        public ScanResult Scan(DeviceInfo d, ICatalogSource src, IDeviceProbe probe, CancellationToken c, Action<string> log)
        {
            if (log == null) log = delegate (string s) { };
            Stopwatch sw = Stopwatch.StartNew();
            ScanResult r = new ScanResult();
            r.Device = d;
            try
            {
                if (d == null) { Unsupported(r, "No device information."); return r; }
                r.Warnings.AddRange(d.Warnings);
                IVendorCatalog cat;
                if (d.Vendor == Vendor.Unknown || !catalogs.TryGetValue(d.Vendor, out cat))
                {
                    Unsupported(r, d.Vendor == Vendor.Unknown
                        ? "This PC is not a Dell, HP or Lenovo (" + (d.Manufacturer ?? "unknown maker") + "), so there is no vendor catalog for it."
                        : "There is no update catalog for " + Vendors.Name(d.Vendor) + " in this version.");
                    return r;
                }
                if (!cat.Supports(d))
                {
                    Unsupported(r, "The " + Vendors.Name(d.Vendor) + " model " + (d.FriendlyModel ?? d.Model ?? "of this PC") + " cannot be matched to a catalog entry (model id " + (d.SystemId ?? "not found") + ").");
                    return r;
                }
                c.ThrowIfCancellationRequested();
                log("Loading the " + Vendors.Name(d.Vendor) + " catalog...");
                try { r.Catalog = cat.Load(d, src, c); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    r.Error = "The " + Vendors.Name(d.Vendor) + " catalog could not be loaded: " + ex.Message;
                    r.Warnings.Add(r.Error);
                    log(r.Error);
                    return r;
                }
                if (r.Catalog == null) { r.Error = "The catalog is empty."; return r; }
                r.Warnings.AddRange(r.Catalog.Warnings);
                c.ThrowIfCancellationRequested();
                log("Comparing " + r.Catalog.Updates.Count + " catalog entries with this PC...");
                List<UpdateFinding> all;
                try { all = cat.Evaluate(d, r.Catalog, probe) ?? new List<UpdateFinding>(); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    r.Error = "The catalog could not be compared with this PC: " + ex.Message;
                    r.Warnings.Add(r.Error);
                    log(r.Error);
                    return r;
                }
                foreach (UpdateFinding f in all)
                {
                    if (f == null || f.Update == null) continue;
                    if (!KindAllowed(f.Update.Kind)) continue;
                    if (!IncludeNotApplicable && f.State == UpdateState.NotApplicable) continue;
                    f.Selected = DefaultSelected(f);
                    r.Findings.Add(f);
                }
                ApplyPending(r.Findings, d, Pending, r.Warnings);
                Sort(r.Findings);
                Recount(r);
                log(r.AvailableCount + " update(s) available.");
                return r;
            }
            finally
            {
                sw.Stop();
                r.Duration = sw.Elapsed;
            }
        }

        static void Unsupported(ScanResult r, string why)
        {
            r.Supported = false;
            r.UnsupportedReason = why;
            r.Warnings.Add(why);
        }

        bool KindAllowed(UpdateKind k)
        {
            if (AllowedKinds == null || AllowedKinds.Count == 0) return true;
            return AllowedKinds.Contains(k);
        }

        // Marks the Available findings that were installed before the last restart of the PC and drops the entries that are done.
        public static void ApplyPending(List<UpdateFinding> findings, DeviceInfo d, PendingStore store, List<string> warnings)
        {
            if (store == null || findings == null) return;
            try
            {
                string warn;
                store.Load(out warn);
                if (warn != null && warnings != null) warnings.Add(warn);
                DateTime now = d != null ? d.ScannedAt : DateTime.Now;
                List<PendingEntry> waiting = store.Refresh(d != null ? d.LastBoot : null, now, findings);
                foreach (UpdateFinding f in findings)
                {
                    if (f.State != UpdateState.Available) continue;
                    foreach (PendingEntry e in waiting)
                        if (PendingStore.Matches(e, f.Update))
                        {
                            f.RestartPending = true;
                            f.PendingInstalledAt = e.InstalledAt;
                            f.Reason = PendingStore.ReasonText(e.InstalledAt, now);
                            f.Selected = false;
                            break;
                        }
                }
            }
            catch (Exception ex)
            {
                if (warnings != null) warnings.Add("The list of installs that wait for a restart could not be used: " + ex.Message);
            }
        }

        // Pre-selected: Available and not Optional; a BIOS is shown selected too. Anything else is not.
        public static bool DefaultSelected(UpdateFinding f)
        {
            if (f.State != UpdateState.Available || f.RestartPending) return false;
            if (f.Update.Kind == UpdateKind.Bios) return true;
            return f.Update.Severity != Severity.Optional;
        }

        // Available first, then the other states; inside a state by kind (install order), severity high to low, title.
        public static void Sort(List<UpdateFinding> l)
        {
            List<KeyValuePair<int, UpdateFinding>> idx = new List<KeyValuePair<int, UpdateFinding>>();
            for (int i = 0; i < l.Count; i++) idx.Add(new KeyValuePair<int, UpdateFinding>(i, l[i]));
            idx.Sort(delegate (KeyValuePair<int, UpdateFinding> a, KeyValuePair<int, UpdateFinding> b)
            {
                int x = StateRank(a.Value.State).CompareTo(StateRank(b.Value.State));
                if (x != 0) return x;
                x = ((int)a.Value.Update.Kind).CompareTo((int)b.Value.Update.Kind);
                if (x != 0) return x;
                x = ((int)b.Value.Update.Severity).CompareTo((int)a.Value.Update.Severity);
                if (x != 0) return x;
                x = string.Compare(a.Value.Update.Title ?? "", b.Value.Update.Title ?? "", StringComparison.OrdinalIgnoreCase);
                if (x != 0) return x;
                return a.Key.CompareTo(b.Key);
            });
            l.Clear();
            foreach (KeyValuePair<int, UpdateFinding> p in idx) l.Add(p.Value);
        }

        static int StateRank(UpdateState s)
        {
            switch (s)
            {
                case UpdateState.Available: return 0;
                case UpdateState.Unknown: return 1;
                case UpdateState.UpToDate: return 2;
                default: return 3;
            }
        }

        // Makes the counts of a result again from its findings.
        public static void Recount(ScanResult r)
        {
            r.CountByState.Clear();
            r.AvailableByKind.Clear();
            r.AvailableCount = 0;
            r.RestartCount = 0;
            foreach (UpdateFinding f in r.Findings)
            {
                int n;
                r.CountByState[f.State] = r.CountByState.TryGetValue(f.State, out n) ? n + 1 : 1;
                if (f.State == UpdateState.Available)
                {
                    if (f.RestartPending) { r.RestartCount++; continue; }
                    r.AvailableByKind[f.Update.Kind] = r.AvailableByKind.TryGetValue(f.Update.Kind, out n) ? n + 1 : 1;
                    r.AvailableCount++;
                }
            }
        }
    }
}
