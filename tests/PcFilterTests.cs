namespace PatchVice.Tests
{
    using System.Collections.Generic;
    using System.Threading;

    public static class PcFilterTests
    {
        public static void TestDriverFilters()
        {
            ScanResult r = DemoDevice.Scan(Vendor.Dell, null, CancellationToken.None);
            List<InstalledDriver> all = r.Device.Drivers;
            T.Check(all.Count >= 15, "demo has drivers");
            T.Equal(all.Count, PcFilters.Drivers(all, r.Findings, "", false).Count, "no filter");
            List<InstalledDriver> withUpdate = PcFilters.Drivers(all, r.Findings, "", true);
            T.Check(withUpdate.Count > 0 && withUpdate.Count < all.Count, "only with update: " + withUpdate.Count);
            foreach (InstalledDriver d in withUpdate) T.Check(PcFilters.UpdateFor(d, r.Findings) != null, "has update " + d.DeviceName);
            List<InstalledDriver> intel = PcFilters.Drivers(all, r.Findings, "intel display", false);
            T.Check(intel.Count >= 1, "two words in different fields");
            foreach (InstalledDriver d in intel) T.Check(d.DeviceName.ToLowerInvariant().Contains("intel") || d.Provider.ToLowerInvariant().Contains("intel"), "intel");
            T.Equal(0, PcFilters.Drivers(all, r.Findings, "zzzz-no-such-thing", false).Count, "nothing");
            T.Equal(0, PcFilters.Drivers(null, null, "", false).Count, "null safe");
        }

        public static void TestAppAndHistoryFilters()
        {
            ScanResult r = DemoDevice.Scan(Vendor.Lenovo, null, CancellationToken.None);
            T.Check(PcFilters.Apps(r.Device.Apps, "chrome").Count >= 1, "chrome");
            T.Equal(r.Device.Apps.Count, PcFilters.Apps(r.Device.Apps, "  ").Count, "blank query");
            List<HistoryEntry> h = DemoDevice.History(Vendor.Dell);
            T.Equal(h.Count, PcFilters.History(h, "", false).Count, "all history");
            List<HistoryEntry> problems = PcFilters.History(h, "", true);
            T.Check(problems.Count > 0 && problems.Count < h.Count, "problems only");
            T.Check(PcFilters.History(h, "failed", false).Count >= 1, "search by result word");
            foreach (HistoryEntry e in PcFilters.History(h, "failed", false)) T.Check(PcFilters.IsFailure(e) || e.Message != null, "failed row");
        }
    }
}
