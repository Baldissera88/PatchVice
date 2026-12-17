namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    public static class AdvisoryExposureTests
    {
        static FleetModel Model(Vendor v, string name, params object[] versionCounts)
        {
            FleetModel m = new FleetModel();
            m.Vendor = v;
            m.Model = name;
            for (int i = 0; i < versionCounts.Length; i += 2)
            {
                m.BiosVersions[(string)versionCounts[i]] = (int)versionCounts[i + 1];
                m.DeviceCount += (int)versionCounts[i + 1];
            }
            return m;
        }

        static Advisory Adv(string id, double cvss, bool kev, params string[] cves)
        {
            Advisory a = new Advisory();
            a.Id = id;
            a.Cvss = cvss;
            a.KnownExploited = kev;
            a.Cves.AddRange(cves);
            return a;
        }

        static string Temp()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-adv-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void TestEarliestVersionKept()
        {
            AdvisorySeenStore s = new AdvisorySeenStore(null);
            Advisory a = Adv("CVE-2026-1234", 8.1, false, "CVE-2026-1234");
            DateTime day = new DateTime(2026, 12, 1);
            T.Check(s.Record(a, "Dell|Latitude 7440", "1.15.0", day), "first sight is stored");
            T.Check(!s.Record(a, "Dell|Latitude 7440", "1.16.0", day), "a newer version changes nothing");
            T.Check(s.Record(a, "dell|latitude 7440", "1.14.0", day.AddDays(30)), "an older version lowers it (model key case-insensitive)");
            T.Equal(1, s.Items.Count, "one entry");
            T.Equal("1.14.0", s.Items[0].Version, "earliest version");
            T.Equal(day.AddDays(30), s.Items[0].SeenOn, "seen date follows");
            T.Check(!s.Record(null, "x|y", "1", day) && !s.Record(a, null, "1", day) && !s.Record(a, "x|y", null, day), "bad input is ignored");
        }

        public static void TestExposureAtMost()
        {
            AdvisorySeenStore s = new AdvisorySeenStore(null);
            DateTime day = new DateTime(2026, 12, 1);
            s.Record(Adv("DSA-2026-045", 9.3, true, "CVE-2026-1234"), "Dell|Latitude 7440", "1.15.0", day);
            s.Record(Adv("DSA-2026-045", 9.3, true, "CVE-2026-1234"), "Dell|Latitude 5440", "1.8.0", day);
            s.Record(Adv("CVE-2026-9", 5.0, false, "CVE-2026-9"), "HP|EliteBook 840", "01.10.00", day);
            List<FleetModel> fleet = new List<FleetModel>();
            fleet.Add(Model(Vendor.Dell, "Latitude 7440", "1.15.0", 10, "1.12.0", 4, "1.14.0", 2, "Not reported", 3));
            fleet.Add(Model(Vendor.Dell, "Latitude 5440", "1.8.0", 5, "1.7.2", 1));
            fleet.Add(Model(Vendor.Dell, "Latitude 9999", "1.0.0", 7));
            fleet.Add(Model(Vendor.HP, "EliteBook 840", "01.12.00", 8));
            List<AdvisoryExposure> x = AdvisoryExposureCalc.Compute(fleet, s);
            T.Equal(2, x.Count, "two advisories");
            AdvisoryExposure d = x[0];
            T.Equal("DSA-2026-045", d.Id, "known exploited first");
            T.Equal(6 + 1, d.AtMostExposed, "below the earliest version: 4 + 2 + 1");
            T.Equal(3, d.Unknown, "not reported counted apart");
            T.Equal(19 + 6, d.Total, "total of the models concerned only");
            T.Equal(2, d.Models.Count, "models");
            T.Equal("At most 7 of 25 PCs, 3 unknown", d.Text, "text");
            T.Equal(0, x[1].AtMostExposed, "HP: all at or above");
            T.Equal(1, AdvisoryExposureCalc.CountHigh(x), "one high or critical with exposed PCs");
        }

        public static void TestLenovoMachineType()
        {
            AdvisorySeenStore s = new AdvisorySeenStore(null);
            s.Record(Adv("LEN-123456", 0, false), "Lenovo|21HD", "1.30", DateTime.Today);
            FleetModel m = Model(Vendor.Lenovo, "21HD", "1.20", 3);
            m.ModelNames.Add("21HD0043MD");
            T.Equal(3, AdvisoryExposureCalc.Compute(new FleetModel[] { m }, s)[0].AtMostExposed, "Lenovo by machine type");
            FleetModel n = Model(Vendor.Lenovo, "Other", "1.20", 3);
            n.ModelNames.Add("21HD0043MD");
            T.Equal(3, AdvisoryExposureCalc.Compute(new FleetModel[] { n }, s)[0].AtMostExposed, "Lenovo by full model string");
        }

        public static void TestStoreRoundTripAndBadFile()
        {
            string dir = Temp();
            try
            {
                string file = Path.Combine(dir, "advisories-seen.json");
                AdvisorySeenStore s = new AdvisorySeenStore(file);
                T.Check(s.Load() && s.Items.Count == 0, "missing file loads empty");
                s.Record(Adv("INTEL-SA-01038", 7.1, true, "CVE-2026-3001", "CVE-2026-3002"), "Dell|Latitude 7440", "1.15.0", new DateTime(2026, 12, 2));
                s.Save();
                AdvisorySeenStore t = new AdvisorySeenStore(file);
                T.Check(t.Load(), "reload");
                T.Equal(1, t.Items.Count, "one item back");
                T.Equal("INTEL-SA-01038", t.Items[0].Id, "id back");
                T.Equal(2, t.Items[0].Cves.Count, "cves back");
                T.Equal(7.1, t.Items[0].Cvss, "cvss back");
                T.Check(t.Items[0].KnownExploited, "kev back");
                T.Equal(new DateTime(2026, 12, 2), t.Items[0].SeenOn, "date back");
                File.WriteAllText(file, "{ broken");
                AdvisorySeenStore u = new AdvisorySeenStore(file);
                T.Check(!u.Load() && u.Items.Count == 0, "a broken file gives an empty store");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestRecordScan()
        {
            UpdateFinding bios = AdvisoryFx.Finding(Vendor.Dell, "B1", "Latitude BIOS", UpdateKind.Bios, "1.15.0", "1.12.0", "Fixes CVE-2026-1111.");
            UpdateFinding drv = AdvisoryFx.Finding(Vendor.Dell, "D1", "Some driver", UpdateKind.Driver, "2.0", "1.0", "Fixes CVE-2026-2222.");
            ScanResult scan = AdvisoryFx.Scan(bios, drv);
            AdvisoryOptions o = new AdvisoryOptions();
            o.Online = false;
            AdvisoryMap map = AdvisoryService.Build(scan, null, o, CancellationToken.None);
            AdvisorySeenStore s = new AdvisorySeenStore(null);
            T.Check(s.RecordScan(scan, map, DateTime.Today), "scan recorded");
            T.Equal(1, s.Items.Count, "only the BIOS update counts");
            T.Equal("CVE-2026-1111", s.Items[0].Id, "bios advisory");
            T.Equal("Dell|Latitude 7440", s.Items[0].ModelKey, "model key");
            T.Check(!s.RecordScan(scan, map, DateTime.Today), "same scan again changes nothing");
        }
    }
}
