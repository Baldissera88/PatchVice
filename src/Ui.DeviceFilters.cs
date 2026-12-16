namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // The filters of the Drivers, Software and History lists. No windows, so they can be tested.
    public static class PcFilters
    {
        static bool Has(string text, string q)
        {
            return !string.IsNullOrEmpty(text) && text.IndexOf(q, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Every word of the query must be in one of the fields.
        static bool All(string query, params string[] fields)
        {
            if (string.IsNullOrWhiteSpace(query)) return true;
            foreach (string w in query.Split(new char[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            {
                bool hit = false;
                foreach (string f in fields) if (Has(f, w)) { hit = true; break; }
                if (!hit) return false;
            }
            return true;
        }

        // The update that is waiting for a driver, or null. Matched by the driver itself, or by its device id.
        public static UpdateFinding UpdateFor(InstalledDriver d, IEnumerable<UpdateFinding> findings)
        {
            if (d == null || findings == null) return null;
            foreach (UpdateFinding f in findings)
            {
                if (f.State != UpdateState.Available || f.MatchedDriver == null) continue;
                if (f.MatchedDriver == d) return f;
                if (!string.IsNullOrEmpty(d.DeviceId) && f.MatchedDriver.DeviceId == d.DeviceId) return f;
            }
            return null;
        }

        public static List<InstalledDriver> Drivers(IEnumerable<InstalledDriver> all, IEnumerable<UpdateFinding> findings, string query, bool onlyWithUpdate)
        {
            List<InstalledDriver> l = new List<InstalledDriver>();
            if (all == null) return l;
            foreach (InstalledDriver d in all)
            {
                if (onlyWithUpdate && UpdateFor(d, findings) == null) continue;
                string hw = d.HardwareIds != null && d.HardwareIds.Count > 0 ? d.HardwareIds[0] : null;
                if (All(query, d.DeviceName, d.DeviceClass, d.Provider, d.DriverVersion, d.InfName, hw, d.Manufacturer)) l.Add(d);
            }
            return l;
        }

        public static List<InstalledApp> Apps(IEnumerable<InstalledApp> all, string query)
        {
            List<InstalledApp> l = new List<InstalledApp>();
            if (all == null) return l;
            foreach (InstalledApp a in all) if (All(query, a.Name, a.Version, a.Publisher)) l.Add(a);
            return l;
        }

        public static bool IsFailure(HistoryEntry h)
        {
            return PcText.ResultTone(h.Result) == 2;
        }

        public static List<HistoryEntry> History(IEnumerable<HistoryEntry> all, string query, bool onlyProblems)
        {
            List<HistoryEntry> l = new List<HistoryEntry>();
            if (all == null) return l;
            foreach (HistoryEntry h in all)
            {
                if (onlyProblems && PcText.ResultTone(h.Result) != 2 && PcText.ResultTone(h.Result) != 1) continue;
                if (All(query, h.Title, h.Kind, h.Vendor, h.Id, PcText.ResultText(h.Result), h.Result, h.Message, h.ToVersion, h.FromVersion)) l.Add(h);
            }
            return l;
        }
    }
}
