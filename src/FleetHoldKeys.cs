namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // Update keys of the fleet auto-hold: "vendor:id" in lower case (SmartKeys, lower case), as a PC reports them in the PV1 line
    // (hf= failed in the last 14 days, hi= installed in the last 14 days) and as the hold feed names them.
    public static class FleetHoldKeys
    {
        public const int MaxEntries = 8;
        public const int MaxKeyLength = 80;
        public const int WindowDays = 14;

        // The key of an update as the feed and the PV1 line write it; null when it has no id.
        public static string Make(string vendor, string id)
        {
            if (string.IsNullOrEmpty(vendor) || string.IsNullOrEmpty(id)) return null;
            return Clean(vendor.Trim() + ":" + id.Trim());
        }

        // Lower case, only letters, digits and : . _ - ; exactly one colon with text on both sides. Null when it does not fit.
        public static string Clean(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength) return null;
            string k = key.Trim().ToLowerInvariant();
            if (k.Length == 0 || k.Length > MaxKeyLength) return null;
            int colon = -1;
            for (int i = 0; i < k.Length; i++)
            {
                char c = k[i];
                if (c == ':') { if (colon >= 0) return null; colon = i; continue; }
                bool ok = (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '.' || c == '_' || c == '-';
                if (!ok) return null;
            }
            if (colon <= 0 || colon >= k.Length - 1) return null;
            return k;
        }

        // The keys of a comma list (the PV1 value), cleaned, no repeats, at most MaxEntries.
        public static List<string> ParseList(string v)
        {
            List<string> l = new List<string>();
            if (string.IsNullOrEmpty(v) || v.Length > 2000) return l;
            foreach (string part in v.Split(','))
            {
                string k = Clean(part);
                if (k != null && !l.Contains(k) && l.Count < MaxEntries) l.Add(k);
            }
            return l;
        }

        // The comma list of the first keys (newest first) that fit in room characters, whole entries only, at most MaxEntries.
        public static string Fit(IList<string> keys, int room)
        {
            StringBuilder b = new StringBuilder();
            if (keys == null) return "";
            int n = 0;
            foreach (string raw in keys)
            {
                string k = Clean(raw);
                if (k == null) continue;
                int add = k.Length + (b.Length > 0 ? 1 : 0);
                if (n >= MaxEntries || b.Length + add > room) break;
                if (b.Length > 0) b.Append(',');
                b.Append(k);
                n++;
            }
            return b.ToString();
        }
    }

    // What one PC reports: the updates that failed (hf=) and the ones installed (hi=) in the last 14 days, newest first.
    public sealed class FleetHoldReport
    {
        public List<string> Failed = new List<string>();
        public List<string> Installed = new List<string>();

        sealed class Seen { public DateTime LastAt; public bool LastOk; public DateTime? OkAt; }

        // From the history (any order), the Smart state (failures and health findings) and now. A key whose newest event is a
        // success is not reported as failed. Pure.
        public static FleetHoldReport Build(IList<HistoryEntry> history, SmartState state, DateTime now)
        {
            DateTime from = now.AddDays(-FleetHoldKeys.WindowDays);
            Dictionary<string, Seen> seen = new Dictionary<string, Seen>(StringComparer.Ordinal);
            if (history != null)
                foreach (HistoryEntry e in history)
                {
                    if (e == null || e.Time < from || e.Time > now.AddDays(1)) continue;
                    if (e.Id == VendorRestartRules.HistoryId) continue;
                    bool ok;
                    if (!IsSuccess(e.Result, out ok)) continue;
                    Add(seen, FleetHoldKeys.Make(e.Vendor, e.Id), e.Time, ok);
                }
            if (state != null)
            {
                foreach (KeyValuePair<string, int> f in state.Failures)
                {
                    DateTime at;
                    if (f.Value > 0 && state.LastFailure.TryGetValue(f.Key, out at) && at >= from) Add(seen, FleetHoldKeys.Clean(f.Key), at, false);
                }
                foreach (HealthFinding h in state.Health)
                    if (h != null && h.Update != null && h.CheckedAt >= from)
                        Add(seen, FleetHoldKeys.Make(Vendors.Name(h.Update.Vendor), h.Update.Id), h.CheckedAt, false);
            }
            List<KeyValuePair<string, Seen>> all = new List<KeyValuePair<string, Seen>>(seen);
            all.Sort(delegate (KeyValuePair<string, Seen> a, KeyValuePair<string, Seen> b)
            {
                int c = b.Value.LastAt.CompareTo(a.Value.LastAt);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            FleetHoldReport r = new FleetHoldReport();
            foreach (KeyValuePair<string, Seen> kv in all)
                if (!kv.Value.LastOk && r.Failed.Count < FleetHoldKeys.MaxEntries) r.Failed.Add(kv.Key);
            all.Sort(delegate (KeyValuePair<string, Seen> a, KeyValuePair<string, Seen> b)
            {
                DateTime x = a.Value.OkAt ?? DateTime.MinValue, y = b.Value.OkAt ?? DateTime.MinValue;
                int c = y.CompareTo(x);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            foreach (KeyValuePair<string, Seen> kv in all)
                if (kv.Value.OkAt.HasValue && r.Installed.Count < FleetHoldKeys.MaxEntries) r.Installed.Add(kv.Key);
            return r;
        }

        static void Add(Dictionary<string, Seen> seen, string key, DateTime at, bool ok)
        {
            if (key == null) return;
            Seen s;
            if (!seen.TryGetValue(key, out s)) { s = new Seen(); s.LastAt = DateTime.MinValue; seen[key] = s; }
            if (at >= s.LastAt) { s.LastAt = at; s.LastOk = ok; }
            if (ok && (!s.OkAt.HasValue || at > s.OkAt.Value)) s.OkAt = at;
        }

        // Success results count as installed, Failed and HashMismatch as failed; the rest says nothing.
        static bool IsSuccess(string result, out bool ok)
        {
            ok = false;
            if (string.IsNullOrEmpty(result)) return false;
            switch (result)
            {
                case "Success": case "SuccessReboot": case "RebootInitiated": ok = true; return true;
                case "Failed": case "HashMismatch": return true;
                default: return false;
            }
        }
    }

    // The two Smart status values that the status remediation turns into hf= and hi= (registry HKLM\SOFTWARE\PatchVice\Smart:
    // FailedKeys and InstalledKeys, comma lists). The real agent sets History; without it the state alone is used.
    public static class FleetHoldStatus
    {
        public const string FailedName = "FailedKeys";
        public const string InstalledName = "InstalledKeys";
        public static Func<List<HistoryEntry>> History;

        public static void Fill(Dictionary<string, object> values, SmartState st, DateTime now)
        {
            FleetHoldReport r;
            try
            {
                List<HistoryEntry> h = null;
                Func<List<HistoryEntry>> src = History;
                if (src != null) { try { h = src(); } catch (Exception) { h = null; } }
                r = FleetHoldReport.Build(h, st, now);
            }
            catch (Exception) { r = new FleetHoldReport(); }
            values[FailedName] = FleetHoldKeys.Fit(r.Failed, 1000);
            values[InstalledName] = FleetHoldKeys.Fit(r.Installed, 1000);
        }
    }
}
