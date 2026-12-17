namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Threading;

    public static class AdvisoryServiceTests
    {
        sealed class FakeFetcher : IAdvisoryFetcher
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Asked = new List<string>();
            public Dictionary<string, TimeSpan> Ttls = new Dictionary<string, TimeSpan>();
            public bool Offline;
            public string AnyCve;

            public string GetText(string url, TimeSpan ttl, CancellationToken cancel)
            {
                Asked.Add(url);
                Ttls[url] = ttl;
                if (Offline) throw new InvalidOperationException("no network");
                if (!AdvisorySources.IsAllowed(url)) throw new InvalidOperationException("host refused");
                string t;
                if (!Files.TryGetValue(url, out t) && AnyCve != null && url.Contains("/cvelistV5/")) return AnyCve;
                if (!Files.TryGetValue(url, out t)) throw new InvalidOperationException("404 " + url);
                return t;
            }
        }

        static FakeFetcher Net()
        {
            FakeFetcher f = new FakeFetcher();
            f.Files[AdvisorySources.KevUrl] = AdvisoryFx.Fixture("kev.json");
            f.Files[AdvisorySources.IntelTreeUrl] = AdvisoryFx.Fixture("intel-tree.json");
            f.Files[AdvisorySources.IntelRawBase + "advisories/intel-sa-01038.json"] = AdvisoryFx.Fixture("intel-sa-01038.json");
            f.Files[AdvisorySources.IntelRawBase + "advisories/intel-sa-01070.json"] = AdvisoryFx.Fixture("intel-sa-01070.json");
            f.Files[AdvisoryJson.CveRawUrl("CVE-2026-1234")] = AdvisoryFx.Fixture("cve-CVE-2026-1234.json");
            f.Files[AdvisoryJson.CveRawUrl("CVE-2026-4444")] = AdvisoryFx.Fixture("cve-CVE-2026-4444.json");
            f.Files[AdvisoryJson.CveRawUrl("CVE-2026-20111")] = AdvisoryFx.Fixture("cve-CVE-2026-20111.json");
            return f;
        }

        static UpdateFinding DellBios()
        {
            return AdvisoryFx.Finding(Vendor.Dell, "DELL1", "Dell Latitude 7440 System BIOS", UpdateKind.Bios, "1.15.0", "1.12.0", AdvisoryFx.Fixture("dell-notes.txt"));
        }

        static UpdateFinding IntelWifi(string installed)
        {
            UpdateFinding f = AdvisoryFx.Finding(Vendor.Dell, "DELL2", "Intel Wi-Fi 6E AX211 Driver", UpdateKind.Driver, "23.60.0.7", installed, "Intel wireless driver");
            f.Update.HardwareIds.Add("PCI\\VEN_8086&DEV_51F1");
            return f;
        }

        static UpdateFinding IntelBluetooth(string installed)
        {
            return AdvisoryFx.Finding(Vendor.Dell, "DELL3", "Intel Wireless Bluetooth Driver", UpdateKind.Driver, "23.60.1.2", installed, "Intel Bluetooth");
        }

        static Advisory Find(List<Advisory> l, string id)
        {
            foreach (Advisory a in l) if (a.Id == id) return a;
            return null;
        }

        public static void TestOfflineMentionsOnly()
        {
            ScanResult scan = AdvisoryFx.Scan(DellBios());
            AdvisoryOptions o = new AdvisoryOptions();
            o.Online = false;
            FakeFetcher net = Net();
            AdvisoryMap m = AdvisoryService.Build(scan, net, o, CancellationToken.None);
            List<Advisory> l = m.For(scan.Findings[0].Update);
            T.Equal(0, net.Asked.Count, "offline option: nothing fetched");
            T.Check(Find(l, "DSA-2026-045") != null, "mentions: DSA found");
            Advisory dsa = Find(l, "DSA-2026-045");
            T.Equal(AdvisoryConfidence.Mentions, dsa.Confidence, "mentions: confidence");
            T.Check(dsa.Cves.Contains("CVE-2026-1234"), "mentions: DSA has its CVEs");
            T.Check(Find(l, "CVE-2026-1234") == null, "mentions: a CVE under a DSA is not listed twice");
            T.Equal(0.0, dsa.Cvss, "mentions: no score offline");
            T.Equal(0, m.Warnings.Count, "offline option: no warnings");
        }

        public static void TestNoFetcherOrNetworkDown()
        {
            ScanResult scan = AdvisoryFx.Scan(DellBios(), IntelWifi("23.40.0.1"));
            AdvisoryMap m = AdvisoryService.Build(scan, null, new AdvisoryOptions(), CancellationToken.None);
            T.Check(m.For(scan.Findings[0].Update).Count > 0, "no fetcher: mentions still there");
            FakeFetcher net = Net();
            net.Offline = true;
            m = AdvisoryService.Build(scan, net, new AdvisoryOptions(), CancellationToken.None);
            T.Check(m.For(scan.Findings[0].Update).Count > 0, "network down: mentions still there");
            T.Check(m.Warnings.Count > 0, "network down: warnings");
            T.Check(m.For(scan.Findings[1].Update).Count == 0, "network down: no Intel fix claimed");
        }

        public static void TestOnlineScoresAndKev()
        {
            ScanResult scan = AdvisoryFx.Scan(DellBios());
            FakeFetcher net = Net();
            AdvisoryMap m = AdvisoryService.Build(scan, net, new AdvisoryOptions(), CancellationToken.None);
            Advisory dsa = Find(m.For(scan.Findings[0].Update), "DSA-2026-045");
            T.Check(dsa.KnownExploited, "kev: CVE-2026-1234 is known exploited");
            T.Equal(9.3, dsa.Cvss, "score: the highest of the DSA's CVEs (CVSS 4.0 record 9.3)");
            T.Equal(Severity.Critical, dsa.Severity, "severity: critical");
            T.Equal(AdvisoryBand.Critical, AdvisoryRules.BandOf(dsa), "band: critical");
            T.Check(net.Asked.Contains(AdvisorySources.KevUrl), "kev asked");
            T.Check(!net.Asked.Contains(AdvisorySources.IntelTreeUrl), "no Intel component: the Intel list is not fetched");
            T.Equal(TimeSpan.FromDays(7), net.Ttls[AdvisoryJson.CveRawUrl("CVE-2026-1234")], "cve cache: 7 days");
            T.Equal(TimeSpan.FromHours(24), net.Ttls[AdvisorySources.KevUrl], "kev cache: 24 hours");
        }

        public static void TestMissingCveRecordIsNotFatal()
        {
            ScanResult scan = AdvisoryFx.Scan(DellBios());
            FakeFetcher net = Net();
            net.Files.Remove(AdvisoryJson.CveRawUrl("CVE-2026-20111"));
            AdvisoryMap m = AdvisoryService.Build(scan, net, new AdvisoryOptions(), CancellationToken.None);
            Advisory dsa = Find(m.For(scan.Findings[0].Update), "DSA-2026-045");
            T.Equal(8.4, dsa.Cvss, "score: the one that could be read");
            T.Check(m.Warnings.Count > 0, "warning for the missing record");
        }

        public static void TestCveCap()
        {
            StringBuilder sb = new StringBuilder();
            for (int i = 0; i < 80; i++) sb.Append("Fixes CVE-2026-").Append((5000 + i).ToString()).Append(". ");
            UpdateFinding f = AdvisoryFx.Finding(Vendor.HP, "sp1", "HP BIOS", UpdateKind.Bios, "1.0", "0.9", sb.ToString());
            ScanResult scan = AdvisoryFx.Scan(f);
            FakeFetcher net = Net();
            net.AnyCve = AdvisoryFx.Fixture("cve-CVE-2026-1234.json");
            AdvisoryMap m = AdvisoryService.Build(scan, net, new AdvisoryOptions(), CancellationToken.None);
            int cveCalls = 0;
            foreach (string u in net.Asked) if (u.Contains("/cvelistV5/")) cveCalls++;
            T.Equal(50, cveCalls, "cap: 50 CVE records per scan");
            T.Check(m.Warnings.Count > 0, "cap: a warning says so");
        }

        public static void TestIntelFixes()
        {
            UpdateFinding wifi = IntelWifi("23.40.0.1");
            UpdateFinding bt = IntelBluetooth("23.50.0.5");
            ScanResult scan = AdvisoryFx.Scan(wifi, bt);
            FakeFetcher net = Net();
            AdvisoryMap m = AdvisoryService.Build(scan, net, new AdvisoryOptions(), CancellationToken.None);
            List<Advisory> w = m.For(wifi.Update);
            Advisory sa = Find(w, "INTEL-SA-01038");
            T.Check(sa != null, "intel: Wi-Fi driver fixes INTEL-SA-01038");
            T.Equal(AdvisoryConfidence.Fixes, sa.Confidence, "intel: confidence Fixes");
            T.Equal(7.1, sa.Cvss, "intel: score from the CSAF");
            T.Equal(2, sa.Cves.Count, "intel: CVEs");
            T.Check(Find(w, "INTEL-SA-01070") == null, "intel: the Wi-Fi driver is not a Bluetooth fix");
            List<Advisory> b = m.For(bt.Update);
            T.Check(Find(b, "INTEL-SA-01070") != null && Find(b, "INTEL-SA-01038") == null, "intel: Bluetooth driver fixes only the Bluetooth advisory");
            Advisory sb = Find(b, "INTEL-SA-01070");
            T.Check(sb.KnownExploited, "intel: CVE-2026-1234 in the CSAF is on the KEV list");
            T.Equal(Severity.Critical, sb.Severity, "intel: KEV makes it critical");
            T.Equal(new DateTime(2026, 12, 9), sb.Published.Value, "intel: published");
            T.Check(sb.Url != null && sb.Url.StartsWith("https://"), "intel: https url");
            T.Equal(TimeSpan.FromHours(24), net.Ttls[AdvisorySources.IntelTreeUrl], "intel tree cache 24 h");
        }

        public static void TestIntelConservative()
        {
            // Installed already at the fixed version: nothing to fix.
            UpdateFinding a = IntelWifi("23.60.0.1");
            // Installed version unknown: not claimed.
            UpdateFinding b = IntelBluetooth(null);
            // Update older than the fixed version: not claimed.
            UpdateFinding c = AdvisoryFx.Finding(Vendor.Dell, "X1", "Intel Wireless Bluetooth Driver", UpdateKind.Driver, "23.50.0.1", "23.40.0.1", "");
            // Not Intel: a Realtek Bluetooth driver.
            UpdateFinding d = AdvisoryFx.Finding(Vendor.Dell, "X2", "Realtek Bluetooth Driver", UpdateKind.Driver, "99.0.0.1", "1.0", "");
            // A model the advisory does not name (AX1650 only in the Killer product, no vendor_fix).
            ScanResult scan = AdvisoryFx.Scan(a, b, c, d);
            AdvisoryMap m = AdvisoryService.Build(scan, Net(), new AdvisoryOptions(), CancellationToken.None);
            foreach (UpdateFinding f in scan.Findings)
                T.Check(m.For(f.Update).Count == 0, "intel conservative: no claim for " + f.Update.Title);
        }

        public static void TestIntelMentionBecomesFix()
        {
            UpdateFinding wifi = IntelWifi("23.40.0.1");
            wifi.Update.Description = "Includes security updates for INTEL-SA-01038 (CVE-2026-3001).";
            ScanResult scan = AdvisoryFx.Scan(wifi);
            AdvisoryMap m = AdvisoryService.Build(scan, Net(), new AdvisoryOptions(), CancellationToken.None);
            List<Advisory> l = m.For(wifi.Update);
            T.Equal(1, l.Count, "dedupe: the mention and the fix are one");
            T.Equal(AdvisoryConfidence.Fixes, l[0].Confidence, "dedupe: the fix wins");
        }

        public static void TestDisabledAndNeverThrows()
        {
            ScanResult scan = AdvisoryFx.Scan(DellBios());
            AdvisoryOptions o = new AdvisoryOptions();
            o.Enabled = false;
            T.Equal(0, AdvisoryService.Build(scan, Net(), o, CancellationToken.None).ByUpdate.Count, "policy off: empty map");
            T.Check(AdvisoryService.Build(null, Net(), new AdvisoryOptions(), CancellationToken.None) != null, "null scan: map");
            ScanResult odd = AdvisoryFx.Scan(null, new UpdateFinding());
            T.Check(AdvisoryService.Build(odd, Net(), new AdvisoryOptions(), CancellationToken.None) != null, "odd findings: map");
            CancellationTokenSource cts = new CancellationTokenSource();
            cts.Cancel();
            AdvisoryMap m = AdvisoryService.Build(scan, Net(), new AdvisoryOptions(), cts.Token);
            T.Check(m != null && m.Warnings.Count > 0, "cancelled: a warning, no exception");
        }

        public static void TestVendorSeverityKeptWithoutScore()
        {
            UpdateFinding f = AdvisoryFx.Finding(Vendor.Lenovo, "L1", "BIOS", UpdateKind.Bios, "1.30", "1.20", "Addresses LEN-123456.");
            f.Update.Severity = Severity.Critical;
            ScanResult scan = AdvisoryFx.Scan(f);
            AdvisoryOptions o = new AdvisoryOptions();
            o.Online = false;
            AdvisoryMap m = AdvisoryService.Build(scan, null, o, CancellationToken.None);
            T.Equal(Severity.Critical, m.For(f.Update)[0].Severity, "no score: the vendor's rating stays");
        }

        public static void TestRulesTextAndSkipWait()
        {
            Advisory a = new Advisory();
            a.Id = "CVE-2026-1234";
            a.Cves.Add("CVE-2026-1234");
            a.Cvss = 8.1;
            a.KnownExploited = true;
            a.Confidence = AdvisoryConfidence.Mentions;
            T.Equal("CVE-2026-1234 \u00B7 8.1 \u00B7 known exploited", AdvisoryRules.ChipLine(a), "chip line");
            Advisory b = new Advisory();
            b.Id = "INTEL-SA-01038";
            b.Cves.Add("CVE-2026-3001");
            b.Cvss = 7.1;
            b.Confidence = AdvisoryConfidence.Fixes;
            List<Advisory> l = new List<Advisory> { b, a };
            T.Equal("Security: CVE-2026-1234 \u00B7 8.1 \u00B7 known exploited (+1)", AdvisoryRules.Chip(l), "chip: worst first, +N");
            T.Check(AdvisoryRules.ChipIsRed(l), "chip red for known exploited");
            T.Equal("Mentions CVE-2026-1234 (8.1, known exploited); Fixes INTEL-SA-01038 (CVE-2026-3001, 7.1)", AdvisoryRules.CliText(l, 3), "cli text");
            T.Equal("Fixes INTEL-SA-01038 (CVE-2026-3001) \u00B7 7.1 high", AdvisoryRules.DetailLine(b), "detail line");
            T.Check(AdvisoryRules.Chip(new List<Advisory>()) == null && AdvisoryRules.CliText(null, 3) == null, "nothing, no text");
            b.Cvss = 5.0;
            T.Check(!AdvisoryRules.ChipIsRed(new List<Advisory> { b }), "medium is amber");
            T.Check(AdvisoryRules.MeetsSkipWait(new List<Advisory> { a }, 9), "skip wait: KEV");
            T.Check(!AdvisoryRules.MeetsSkipWait(new List<Advisory> { b }, 9) && AdvisoryRules.MeetsSkipWait(new List<Advisory> { b }, 5), "skip wait: threshold");
            T.Equal(AdvisoryBand.High, AdvisoryRules.BandOf(7.0, false), "band: 7 is high");
            T.Equal(AdvisoryBand.Medium, AdvisoryRules.BandOf(6.9, false), "band: 6.9 is medium");
            T.Equal(AdvisoryBand.Critical, AdvisoryRules.BandOf(9.0, false), "band: 9 is critical");
        }

        public static void TestCountOpenHigh()
        {
            UpdateFinding wifi = IntelWifi("23.40.0.1");
            UpdateFinding bt = IntelBluetooth("23.50.0.5");
            ScanResult scan = AdvisoryFx.Scan(wifi, bt, DellBios());
            AdvisoryMap m = AdvisoryService.Build(scan, Net(), new AdvisoryOptions(), CancellationToken.None);
            T.Equal(3, AdvisoryRules.CountOpenHigh(scan, m), "cves=: high/critical open advisories (SA-01038 high 7.1, SA-01070 critical, the DSA critical)");
        }
    }
}
