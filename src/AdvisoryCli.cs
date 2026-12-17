namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // The advisories of the scan the command line just made. Summary and BuildJson of PatchCli read it; before Prepare it is empty,
    // so the output of a plain call is the same as in 1.2.
    public static class AdvisoryCli
    {
        static AdvisoryMap map = new AdvisoryMap();

        public static void Reset() { map = new AdvisoryMap(); }

        public static List<Advisory> For(CatalogUpdate u) { return map.For(u); }

        public static List<string> Warnings { get { return map.Warnings; } }

        // Builds the map. The online part runs only with a fetcher from the caller or when the scan used the real catalog source
        // (so tests with fake sources never touch the network). Never throws.
        public static void Prepare(ScanResult scan, ICatalogSource source, Func<IAdvisoryFetcher> fetcher)
        {
            try
            {
                map = new AdvisoryMap();
                if (!Policy.Advisories) return;
                AdvisoryOptions o = AdvisoryOptions.FromPolicy();
                IAdvisoryFetcher f = null;
                if (o.Online)
                {
                    if (fetcher != null) f = fetcher();
                    else if (source is CatalogSource && !DemoMode.Active) f = AdvisoryService.NewFetcher();
                }
                map = AdvisoryService.Build(scan, f, o, CancellationToken.None);
            }
            catch (Exception) { map = new AdvisoryMap(); }
        }

        // The JSON array of an update's advisories: [{id, cves, cvss, severity, kev, confidence, url}].
        public static string JsonText(List<Advisory> l)
        {
            JsonWriter w = new JsonWriter(true);
            w.BeginArray(null);
            foreach (Advisory a in l ?? new List<Advisory>())
            {
                w.Begin(null);
                w.Str("id", a.Id);
                w.BeginArray("cves");
                foreach (string c in a.Cves) w.Str(null, c);
                w.End();
                if (a.Cvss > 0) w.Num("cvss", a.Cvss); else w.Null("cvss");
                w.Str("severity", a.Severity.ToString().ToLowerInvariant());
                w.Bool("kev", a.KnownExploited);
                w.Str("confidence", a.Confidence == AdvisoryConfidence.Fixes ? "fixes" : "mentions");
                w.Str("url", AdvisoryState.OpenUrlOf(a));
                w.End();
            }
            w.End();
            return w.ToString();
        }
    }
}
