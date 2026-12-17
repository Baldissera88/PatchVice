namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class AdvisoryFx
    {
        public static string Fixture(string name)
        {
            string here = Path.GetDirectoryName(typeof(AdvisoryFx).Assembly.Location);
            string[] roots = { ".", "..", here, Path.Combine(here, "..") };
            foreach (string r in roots)
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(r, "tests"), "fixtures"), "advisories"), name);
                if (File.Exists(p)) return File.ReadAllText(p, Encoding.UTF8);
            }
            throw new FileNotFoundException("fixture " + name);
        }

        public static UpdateFinding Finding(Vendor v, string id, string title, UpdateKind kind, string version, string installed, string desc)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = v;
            u.Id = id;
            u.Title = title;
            u.Kind = kind;
            u.Version = version;
            u.Description = desc;
            u.Category = kind == UpdateKind.Bios ? "BIOS" : "Driver - Network";
            UpdateFinding f = new UpdateFinding();
            f.Update = u;
            f.State = UpdateState.Available;
            f.InstalledVersion = installed;
            return f;
        }

        public static ScanResult Scan(params UpdateFinding[] f)
        {
            ScanResult r = new ScanResult();
            r.Device = new DeviceInfo();
            r.Device.Vendor = Vendor.Dell;
            r.Device.FriendlyModel = "Latitude 7440";
            r.Device.SystemId = "0BDA";
            r.Findings.AddRange(f);
            return r;
        }
    }

    public static class AdvisoryExtractorTests
    {
        public static void TestDellNotes()
        {
            ExtractedAdvisories x = AdvisoryExtractor.Extract(AdvisoryFx.Fixture("dell-notes.txt"), "1.15.0");
            T.Check(x.Cves.Contains("CVE-2026-1234") && x.Cves.Contains("CVE-2026-20111"), "dell: the current CVEs are found");
            T.Check(!x.Cves.Contains("CVE-2025-9999"), "dell: 'does not fix' is dropped");
            T.Check(!x.Cves.Contains("CVE-2025-1111"), "dell: 'previous version' is dropped");
            T.Check(!x.Cves.Contains("CVE-2025-5555"), "dell: the section of version 1.14.0 is dropped");
            T.Equal(1, x.VendorIds.Count, "dell: one vendor id (DSA-2026-001 is 'not affected')");
            T.Equal("DSA-2026-045", x.VendorIds[0].Id, "dell: DSA id");
            T.Check(x.VendorIds[0].Cves.Contains("CVE-2026-1234") && x.VendorIds[0].Cves.Contains("CVE-2026-20111"), "dell: the DSA carries its sentence's CVEs");
        }

        public static void TestHpNotes()
        {
            ExtractedAdvisories x = AdvisoryExtractor.Extract(AdvisoryFx.Fixture("hp-cva-notes.txt"), "01.15.00");
            T.Check(x.Cves.Contains("CVE-2026-3333") && x.Cves.Contains("CVE-2026-3334"), "hp: current CVEs");
            T.Check(!x.Cves.Contains("CVE-2024-8888"), "hp: older version section dropped");
            bool bulletin = false, old = false;
            foreach (FoundAdvisoryId v in x.VendorIds) { if (v.Id == "HPSBHF03999") bulletin = true; if (v.Id == "HPSBPI03111" || v.Id == "HPSBHF03950") old = true; }
            T.Check(bulletin, "hp: HPSBHF bulletin found");
            T.Check(!old, "hp: older bulletins dropped");
        }

        public static void TestLenovoReadme()
        {
            ExtractedAdvisories x = AdvisoryExtractor.Extract(AdvisoryFx.Fixture("lenovo-readme.txt"), "1.30");
            T.Check(x.Cves.Contains("CVE-2026-4444"), "lenovo: CVE found");
            T.Check(!x.Cves.Contains("CVE-2022-4040") && !x.Cves.Contains("CVE-2026-9999"), "lenovo: 'not affected' and 'not fixed' dropped");
            T.Check(!x.Cves.Contains("CVE-2023-0001"), "lenovo: earlier version line dropped");
            T.Equal(1, x.VendorIds.Count, "lenovo: LEN id only once");
            T.Equal("LEN-123456", x.VendorIds[0].Id, "lenovo: id");
        }

        public static void TestIntelIdAndDedupe()
        {
            ExtractedAdvisories x = AdvisoryExtractor.Extract(AdvisoryFx.Fixture("intel-ws-notes.txt") + " cve-2026-3001. CVE-2026-3001 again.", "23.60.0.7");
            T.Equal("INTEL-SA-01038", x.VendorIds[0].Id, "intel id");
            T.Equal(1, x.Cves.Count, "cve deduped and upper cased");
            T.Equal("CVE-2026-3001", x.Cves[0], "cve upper case");
        }

        public static void TestNoIdsAndShapes()
        {
            T.Check(!AdvisoryExtractor.Extract("Improves stability. Version 1.2.3", "1.0").Any, "plain text has nothing");
            T.Check(!AdvisoryExtractor.Extract((string)null, null).Any, "null text");
            T.Check(AdvisoryExtractor.Extract("CVE-2026-123 is too short, CVE-2026-12345678 too long, CVE-26-1234 wrong", null).Cves.Count == 0, "shape of CVE id");
            ExtractedAdvisories v = AdvisoryExtractor.Extract("DSA-2026-12 short. INTEL-SA-123 short. LEN-123456 ok. HPSBHF03950 ok.", null);
            T.Equal(2, v.VendorIds.Count, "shape of vendor ids: DSA needs 3 digits, INTEL-SA 5");
        }

        public static void TestFromUpdateFields()
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Title = "Dell BIOS 1.15.0 (CVE-2026-1111)";
            u.Description = "Security update.";
            u.Version = "1.15.0";
            u.Extra["ImportantInfo"] = "See DSA-2026-777 and CVE-2026-2222.";
            u.Extra["Dependencies"] = "<x>no ids here</x>";
            ExtractedAdvisories x = AdvisoryExtractor.Extract(u);
            T.Check(x.Cves.Contains("CVE-2026-1111") && x.Cves.Contains("CVE-2026-2222"), "update: title and Extra text are read");
            T.Equal("DSA-2026-777", x.VendorIds[0].Id, "update: id from Extra");
        }

        public static void TestHeadingOfNewerVersionKept()
        {
            string t = "Version 1.16.0\nFixes CVE-2026-7777.\nVersion 1.15.0\nFixes CVE-2026-7778.";
            ExtractedAdvisories x = AdvisoryExtractor.Extract(t, "1.16.0");
            T.Check(x.Cves.Contains("CVE-2026-7777") && !x.Cves.Contains("CVE-2026-7778"), "the heading of the offered version is kept, an older one dropped");
        }
    }
}
