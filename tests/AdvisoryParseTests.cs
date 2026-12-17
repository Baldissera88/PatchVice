namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class AdvisoryParseTests
    {
        public static void TestCsafWifi()
        {
            AdvisoryJson.CsafDoc d = AdvisoryJson.ParseCsaf(AdvisoryFx.Fixture("intel-sa-01038.json"));
            T.Check(d != null, "csaf: parsed");
            T.Equal("INTEL-SA-01038", d.Id, "csaf: id");
            T.Equal("Intel(R) PROSet/Wireless WiFi Software Advisory", d.Title, "csaf: title");
            T.Equal(new DateTime(2026, 11, 11), d.Published.Value, "csaf: published");
            T.Equal(2, d.Cves.Count, "csaf: two CVEs");
            T.Equal(7.1, d.Cvss, "csaf: highest score");
            T.Equal(1, d.Fixes.Count, "csaf: one fix (vendor_fix of the PROSet product)");
            T.Equal("Intel(R) PROSet/Wireless WiFi Software", d.Fixes[0].Product, "csaf: product name");
            T.Equal("23.60", d.Fixes[0].FixedVersion, "csaf: fixed version");
        }

        public static void TestCsafBluetoothGraphics()
        {
            AdvisoryJson.CsafDoc d = AdvisoryJson.ParseCsaf(AdvisoryFx.Fixture("intel-sa-01070.json"));
            T.Equal(8.8, d.Cvss, "csaf2: score");
            T.Equal(2, d.Fixes.Count, "csaf2: two fixes");
            T.Equal("Intel(R) Wireless Bluetooth(R)", d.Fixes[0].Product, "csaf2: bluetooth product");
            T.Equal("23.60.0", d.Fixes[0].FixedVersion, "csaf2: bluetooth version");
            T.Equal("31.0.101.5186", d.Fixes[1].FixedVersion, "csaf2: graphics version");
        }

        public static void TestCsafBadInput()
        {
            T.Check(AdvisoryJson.ParseCsaf(null) == null, "csaf: null");
            T.Check(AdvisoryJson.ParseCsaf("not json") == null, "csaf: not json");
            T.Check(AdvisoryJson.ParseCsaf("{\"document\":{\"tracking\":{\"id\":\"OTHER-1\"}}}") == null, "csaf: not an Intel advisory");
            AdvisoryJson.CsafDoc d = AdvisoryJson.ParseCsaf("{\"document\":{\"tracking\":{\"id\":\"INTEL-SA-00001\"}}}");
            T.Check(d != null && d.Fixes.Count == 0 && d.Cvss == 0, "csaf: a document without a product tree has no fixes");
        }

        public static void TestTree()
        {
            List<string> u = AdvisoryJson.ParseTree(AdvisoryFx.Fixture("intel-tree.json"), 300);
            T.Equal(3, u.Count, "tree: three CSAF documents (no .md, no .., no other folder)");
            T.Equal(AdvisorySources.IntelRawBase + "advisories/intel-sa-01070.json", u[0], "tree: newest first");
            T.Equal(2, AdvisoryJson.ParseTree(AdvisoryFx.Fixture("intel-tree.json"), 2).Count, "tree: capped");
            T.Check(AdvisoryJson.ParseTree("{}", 5) == null, "tree: not a tree");
            foreach (string s in u) T.Check(AdvisorySources.IsAllowed(s), "tree: allowed host " + s);
        }

        public static void TestCve()
        {
            AdvisoryJson.CveScore s = AdvisoryJson.ParseCve(AdvisoryFx.Fixture("cve-CVE-2026-1234.json"));
            T.Equal(8.4, s.Score, "cve: the CNA's own score wins over ADP");
            T.Equal("HIGH", s.Severity, "cve: severity");
            T.Equal("3.1", s.Version, "cve: version");
            s = AdvisoryJson.ParseCve(AdvisoryFx.Fixture("cve-CVE-2026-4444.json"));
            T.Equal(6.7, s.Score, "cve: ADP score when the CNA has none");
            s = AdvisoryJson.ParseCve(AdvisoryFx.Fixture("cve-CVE-2026-20111.json"));
            T.Equal(9.3, s.Score, "cve: CVSS 4.0");
            T.Check(AdvisoryJson.ParseCve("{}") == null && AdvisoryJson.ParseCve("x") == null && AdvisoryJson.ParseCve(null) == null, "cve: nothing");
        }

        public static void TestCveUrl()
        {
            T.Equal("https://raw.githubusercontent.com/CVEProject/cvelistV5/main/cves/2026/1xxx/CVE-2026-1234.json", AdvisoryJson.CveRawUrl("CVE-2026-1234"), "cve url 4 digits");
            T.Equal("https://raw.githubusercontent.com/CVEProject/cvelistV5/main/cves/2024/12xxx/CVE-2024-12345.json", AdvisoryJson.CveRawUrl("CVE-2024-12345"), "cve url 5 digits");
            T.Equal("https://raw.githubusercontent.com/CVEProject/cvelistV5/main/cves/2021/0xxx/CVE-2021-0001.json", AdvisoryJson.CveRawUrl("CVE-2021-0001"), "cve url leading zeros");
            T.Check(AdvisoryJson.CveRawUrl("../../x") == null, "cve url refuses other text");
        }

        public static void TestKev()
        {
            HashSet<string> k = AdvisoryJson.ParseKev(AdvisoryFx.Fixture("kev.json"));
            T.Equal(2, k.Count, "kev: two valid ids");
            T.Check(k.Contains("cve-2026-1234"), "kev: case-insensitive");
            T.Check(AdvisoryJson.ParseKev("{}") == null && AdvisoryJson.ParseKev("garbage") == null, "kev: bad file");
        }

        public static void TestHostsAndUrls()
        {
            T.Check(AdvisorySources.IsAllowed(AdvisorySources.KevUrl) && AdvisorySources.IsAllowed(AdvisorySources.IntelTreeUrl), "hosts: advisory hosts allowed");
            T.Check(!AdvisorySources.IsAllowed("https://downloads.dell.com/x") && !AdvisorySources.IsAllowed("http://www.cisa.gov/x") && !AdvisorySources.IsAllowed("https://evil.example/x"), "hosts: vendor and other hosts are not advisory hosts");
            T.Check(!AdvisorySources.IsAllowed("https://www.cisa.gov:8443/x") && !AdvisorySources.IsAllowed("https://user@www.cisa.gov/x"), "hosts: port and user name refused");
            Advisory a = new Advisory();
            a.Id = "INTEL-SA-01038";
            T.Equal("https://www.intel.com/content/www/us/en/security-center/advisory/intel-sa-01038.html", AdvisorySources.PageUrl(a), "url: intel");
            a.Id = "LEN-123456";
            T.Equal("https://support.lenovo.com/product_security/LEN-123456", AdvisorySources.PageUrl(a), "url: lenovo");
            a.Id = "DSA-2026-045";
            T.Check(AdvisorySources.PageUrl(a) == null, "url: DSA without CVE has none");
            a.Cves.Add("CVE-2026-1234");
            T.Equal("https://www.cve.org/CVERecord?id=CVE-2026-1234", AdvisorySources.PageUrl(a), "url: DSA falls back to its CVE");
            T.Check(AdvisorySources.IsHttps("https://www.cve.org/x") && !AdvisorySources.IsHttps("http://x.y/") && !AdvisorySources.IsHttps("file:///c:/x") && !AdvisorySources.IsHttps(null), "https only");
        }
    }
}
