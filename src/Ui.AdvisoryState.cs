namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // The advisories of the last scan for the Updates page. The vendor text is read at once; the online part (Intel advisories,
    // scores, known exploited) follows in the background and then calls back. Never throws.
    public static class AdvisoryState
    {
        static readonly object gate = new object();
        static ScanResult forScan;
        static AdvisoryMap map = new AdvisoryMap();

        // Tests and the demo give a fetcher; null uses the real one.
        public static Func<IAdvisoryFetcher> FetcherFactory;

        public static AdvisoryMap Map { get { lock (gate) return map; } }

        public static List<Advisory> For(CatalogUpdate u)
        {
            AdvisoryMap m = Map;
            return m == null || u == null ? new List<Advisory>() : m.For(u);
        }

        // Builds the map for a scan once. changed is called (on a pool thread) when the online part has added something.
        public static void Ensure(ScanResult scan, Action changed)
        {
            if (scan == null) return;
            lock (gate)
            {
                if (ReferenceEquals(scan, forScan)) return;
                forScan = scan;
            }
            try
            {
                if (!Policy.Advisories)
                {
                    lock (gate) map = new AdvisoryMap();
                    return;
                }
                AdvisoryOptions o = AdvisoryOptions.FromPolicy();
                bool online = o.Online && !DemoMode.Active;
                AdvisoryOptions offline = AdvisoryOptions.FromPolicy();
                offline.Online = false;
                AdvisoryMap first = AdvisoryService.Build(scan, null, offline, CancellationToken.None);
                lock (gate) map = first;
                if (!online) return;
                ThreadPool.QueueUserWorkItem(delegate
                {
                    try
                    {
                        IAdvisoryFetcher f = FetcherFactory != null ? FetcherFactory() : AdvisoryService.NewFetcher();
                        AdvisoryMap full = AdvisoryService.Build(scan, f, o, CancellationToken.None);
                        lock (gate)
                        {
                            if (!ReferenceEquals(scan, forScan)) return;
                            map = full;
                        }
                        Remember(scan, full);
                        if (changed != null) changed();
                    }
                    catch (Exception) { }
                });
            }
            catch (Exception) { }
        }

        // The earliest BIOS version seen per advisory, for the fleet exposure; only an administrator writes it.
        static void Remember(ScanResult scan, AdvisoryMap full)
        {
            try
            {
                if (!ProgramDataAcl.IsAdmin()) return;
                AdvisorySeenStore s = new AdvisorySeenStore(AdvisorySeenStore.DefaultPath);
                s.Load();
                if (s.RecordScan(scan, full, DateTime.UtcNow.Date)) s.Save();
            }
            catch (Exception) { }
        }

        // The lines of the Copy details text.
        public static List<string> DetailLines(CatalogUpdate u)
        {
            List<string> l = new List<string>();
            foreach (Advisory a in For(u)) l.Add("Security: " + AdvisoryRules.DetailLine(a));
            return l;
        }

        // The https address to open for an advisory, or null.
        public static string OpenUrlOf(Advisory a)
        {
            string url = a == null ? null : (a.Url ?? AdvisorySources.PageUrl(a));
            return AdvisorySources.IsHttps(url) ? url : null;
        }
    }
}
