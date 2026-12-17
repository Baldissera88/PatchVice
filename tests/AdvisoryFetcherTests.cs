namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class AdvisoryFetcherTests
    {
        sealed class FakeTransport : IFileFetcher
        {
            public int Calls;
            public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                Calls++;
                File.WriteAllText(destFile, "{\"vulnerabilities\":[]}", Encoding.UTF8);
            }
        }

        public static void TestStrictHostsAndCache()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-advf-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                FakeTransport tr = new FakeTransport();
                AdvisoryHttpFetcher f = new AdvisoryHttpFetcher(dir, tr);
                string t = f.GetText(AdvisorySources.KevUrl, TimeSpan.FromHours(24), CancellationToken.None);
                T.Check(t.Contains("vulnerabilities"), "fetcher: text back");
                f.GetText(AdvisorySources.KevUrl, TimeSpan.FromHours(24), CancellationToken.None);
                T.Equal(1, tr.Calls, "fetcher: the second ask comes from the cache");
                bool refused = false;
                try { f.GetText("https://downloads.dell.com/catalog/x.xml", TimeSpan.FromHours(1), CancellationToken.None); }
                catch (InvalidOperationException) { refused = true; }
                T.Check(refused && tr.Calls == 1, "fetcher: a vendor host is not an advisory host");
                refused = false;
                try { f.GetText("http://www.cisa.gov/x.json", TimeSpan.FromHours(1), CancellationToken.None); }
                catch (InvalidOperationException) { refused = true; }
                T.Check(refused, "fetcher: http refused");
                // A zero lifetime asks again.
                f.GetText(AdvisorySources.KevUrl, TimeSpan.Zero, CancellationToken.None);
                T.Equal(2, tr.Calls, "fetcher: ttl 0 fetches again");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestVendorCatalogListStaysStrict()
        {
            List<string> hosts = new List<string>(CatalogSourceRules.DefaultHosts);
            foreach (string h in AdvisorySources.Hosts) T.Check(!hosts.Contains(h), "vendor catalog list does not hold " + h);
            T.Check(!CatalogSourceRules.IsAllowed(AdvisorySources.KevUrl, null), "a catalog source without extra hosts refuses the advisory hosts");
        }

        public static void TestPolicy()
        {
            Func<string, object> saved = Policy.Source, savedSmart = Policy.SmartSource;
            try
            {
                Dictionary<string, object> g = new Dictionary<string, object>();
                Dictionary<string, object> sm = new Dictionary<string, object>();
                Policy.Source = delegate (string n) { object v; return g.TryGetValue(n, out v) ? v : null; };
                Policy.SmartSource = delegate (string n) { object v; return sm.TryGetValue(n, out v) ? v : null; };
                T.Check(Policy.Advisories && Policy.AdvisoryOnline, "policy: advisories and online default on");
                T.Check(!Policy.SecurityFixesSkipWait, "policy: skip wait default off");
                T.Equal(9.0, Policy.SecuritySkipWaitCvss, "policy: threshold default 9");
                g["Advisories"] = 0;
                g["AdvisoryOnline"] = 0;
                sm["SecurityFixesSkipWait"] = 1;
                sm["SecuritySkipWaitCvss"] = 7;
                T.Check(!Policy.Advisories && !Policy.AdvisoryOnline, "policy: switched off");
                T.Check(Policy.SecurityFixesSkipWait, "policy: skip wait on");
                T.Equal(7.0, Policy.SecuritySkipWaitCvss, "policy: threshold 7");
                sm["SecuritySkipWaitCvss"] = 0;
                T.Equal(9.0, Policy.SecuritySkipWaitCvss, "policy: bad threshold gives 9");
                sm["SecuritySkipWaitCvss"] = "7.5";
                T.Equal(7.5, Policy.SecuritySkipWaitCvss, "policy: text threshold");
                AdvisoryOptions o = AdvisoryOptions.FromPolicy();
                T.Check(!o.Enabled && !o.Online, "options follow the policy");
            }
            finally { Policy.Source = saved; Policy.SmartSource = savedSmart; }
        }

        public static void TestCliTextAndJson()
        {
            UpdateFinding f = AdvisoryFx.Finding(Vendor.Dell, "DELL1", "Latitude BIOS", UpdateKind.Bios, "1.15.0", "1.12.0", "Fixes CVE-2026-1234 and CVE-2026-5555.");
            ScanResult scan = AdvisoryFx.Scan(f);
            scan.Supported = true;
            f.Update.Severity = Severity.Recommended;
            scan.CountByState[UpdateState.Available] = 1;
            scan.AvailableCount = 1;
            try
            {
                AdvisoryCli.Reset();
                string plain = PatchCli.Summary(scan, Args(), new CliPolicy());
                T.Check(!plain.Contains("Mentions"), "cli: nothing before the advisories are built");
                AdvisoryCli.Prepare(scan, null, delegate { return new OfflineFetcher(); });
                string text = PatchCli.Summary(scan, Args(), new CliPolicy());
                T.Check(text.Contains("Mentions CVE-2026-1234") && text.Contains("Mentions CVE-2026-5555"), "cli: text line names the CVEs: " + text);
                string json = PatchCli.BuildJson(scan, null, Args(), new CliPolicy(), 0, null);
                object o = Json.Parse(json);
                T.Check(o != null, "cli: json parses");
                T.Check(json.Contains("\"advisories\"") && json.Contains("\"confidence\": \"mentions\"") || json.Contains("\"confidence\":\"mentions\""), "cli: json has the advisories array");
                T.Check(json.Contains("CVE-2026-5555"), "cli: json has the id");
            }
            finally { AdvisoryCli.Reset(); }
        }

        static CliArgs Args()
        {
            CliArgs a = new CliArgs();
            a.Mode = CliMode.Scan;
            return a;
        }

        sealed class OfflineFetcher : IAdvisoryFetcher
        {
            public string GetText(string url, TimeSpan ttl, CancellationToken cancel) { throw new InvalidOperationException("offline"); }
        }
    }
}
