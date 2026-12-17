namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // The note text that the catalogs already download is kept in CatalogUpdate.Extra, so the security advisories can read it.
    public static class CatalogNotesTests
    {
        sealed class Src : ICatalogSource
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public int Requests;
            public string GetText(string url, CancellationToken cancel) { return GetCabXml(url, null, false, cancel); }
            public string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel)
            {
                Requests++;
                string t;
                if (!Files.TryGetValue(url, out t)) throw new FileNotFoundException("not found: " + url);
                return t;
            }
            public bool LastFromCache { get { return false; } }
            public bool LastSignatureChecked { get { return false; } }
        }

        static string Dell(string name)
        {
            string here = Path.GetDirectoryName(typeof(CatalogNotesTests).Assembly.Location);
            foreach (string r in new string[] { ".", "..", here, Path.Combine(here, "..") })
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(r, "tests"), "fixtures"), "dell"), name);
                if (File.Exists(p)) return File.ReadAllText(p);
            }
            throw new FileNotFoundException(name);
        }

        static DeviceInfo DellPc()
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Dell; d.Manufacturer = "Dell Inc."; d.Model = "Latitude 7440"; d.SystemId = "0BDA";
            d.BiosVersion = "1.15.0"; d.BiosVersionRaw = "1.15.0"; d.IsWindows11 = true; d.OsBuild = 26100; d.Is64BitOs = true; d.OsArchitecture = "x64";
            return d;
        }

        static string Comp(string id, string info)
        {
            return "<SoftwareComponent releaseID=\"" + id + "\" path=\"FOLDER1/1/" + id + ".EXE\" dellVersion=\"A01\" vendorVersion=\"1.16.0\" dateTime=\"2026-03-12T07:00:00+00:00\" size=\"100\" hashMD5=\"0123456789ABCDEF0123456789ABCDEF\" packageType=\"LW64\">"
                + "<Name><Display lang=\"en\"><![CDATA[Dell Latitude 7440 System BIOS " + id + "]]></Display></Name><ComponentType value=\"DRVR\"/>"
                + "<Description><Display lang=\"en\"><![CDATA[This update fixes CVE-2026-4242 in the firmware.]]></Display></Description>"
                + "<SupportedSystems><Brand key=\"3\"><Model systemID=\"0BDA\"/></Brand></SupportedSystems>"
                + "<SupportedOperatingSystems><OperatingSystem osCode=\"W11P4\" osArch=\"x64\"/></SupportedOperatingSystems>"
                + info + "</SoftwareComponent>";
        }

        public static void TestDellImportantInfoTextIsKept()
        {
            Src s = new Src();
            s.Files["https://downloads.dell.com/catalog/CatalogIndexPC.cab"] = Dell("CatalogIndexPC.xml");
            string info = "<ImportantInfo URL=\"https://www.dell.com/support/home/en-us/drivers/driversdetails?driverid=X1\"><Display lang=\"en\"><![CDATA[See DSA-2026-777 for the security fixes.]]></Display></ImportantInfo>";
            s.Files["https://downloads.dell.com/catalog/FOLDER11800099M/1/Latitude_7440_0BDA_Win.cab"] =
                "<?xml version=\"1.0\"?><Manifest baseLocation=\"downloads.dell.com\" version=\"1.0\">" + Comp("X1", info) + Comp("X2", "<ImportantInfo URL=\"https://www.dell.com/support/home/en-us/drivers/driversdetails?driverid=X2\"/>") + "</Manifest>";
            CatalogResult r = new DellCatalog().Load(DellPc(), s, CancellationToken.None);
            CatalogUpdate x1 = null, x2 = null;
            foreach (CatalogUpdate u in r.Updates) { if (u.Id == "X1") x1 = u; if (u.Id == "X2") x2 = u; }
            T.Check(x1 != null && x2 != null, "both updates loaded: " + r.Updates.Count + " " + string.Join("; ", r.Warnings.ToArray()));
            if (x1 == null || x2 == null) return;
            T.Equal("See DSA-2026-777 for the security fixes.", x1.Extra["ImportantInfo"], "the note text is kept");
            T.Check(!x2.Extra.ContainsKey("ImportantInfo"), "no text, no entry (the URL stays in ReleaseNotesUrl)");
            T.Check(x2.ReleaseNotesUrl != null && x2.ReleaseNotesUrl.StartsWith("https://"), "the URL is still kept");
            ExtractedAdvisories a = AdvisoryExtractor.Extract(x1);
            T.Check(a.Cves.Contains("CVE-2026-4242"), "the description gives the CVE");
            T.Equal("DSA-2026-777", a.VendorIds[0].Id, "the note text gives the Dell advisory");
            T.Equal(2, s.Requests, "no extra download: the index and the model catalog only");
        }

        public static void TestHpCvaNotesAreKept()
        {
            string cva = "[General]\nVersion=01.15.00\n[Software Title]\nTitle1=BIOS\n" + AdvisoryFx.Fixture("hp-cva-notes.txt") + "\n[Install Execution]\nSilentInstall=HpFirmwareUpdRec64.exe -s -r -b\n";
            HpCva p = HpCva.Parse(cva);
            T.Check(p.Notes != null && p.Notes.Contains("Version 01.15.00") && p.Notes.Contains("CVE-2026-3333"), "notes read from [US.Enhancements] and [US.Fixes]");
            T.Check(p.Notes.IndexOf("Improves", StringComparison.Ordinal) < 0 && p.Notes.Contains("Provides improved Secure Boot key handling."), "the lines are as written");
            T.Check(p.Notes.IndexOf("[US.", StringComparison.Ordinal) < 0 && p.Notes.IndexOf("SilentInstall", StringComparison.Ordinal) < 0, "only the notes, not other sections");
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.HP; u.Id = "sp160123"; u.Title = "HP BIOS"; u.Kind = UpdateKind.Bios; u.Version = "01.15.00";
            HpCatalog.PrepareInstall(u, cva);
            T.Check(u.Extra.ContainsKey("CvaNotes"), "stored in Extra[CvaNotes]");
            ExtractedAdvisories a = AdvisoryExtractor.Extract(u);
            T.Check(a.Cves.Contains("CVE-2026-3333") && a.Cves.Contains("CVE-2026-3334"), "the fixes of this version are found");
            T.Check(!a.Cves.Contains("CVE-2024-8888"), "an earlier release is dropped");
            CatalogUpdate none = new CatalogUpdate();
            none.Vendor = Vendor.HP; none.Id = "sp1"; none.Title = "x";
            HpCatalog.PrepareInstall(none, "[General]\nVersion=1.0\n");
            T.Check(!none.Extra.ContainsKey("CvaNotes"), "no notes, no entry");
            T.Check(HpCva.Parse(null).Notes == null && HpCva.Parse("").Notes == null, "empty text");
            string big = "[US.Fixes]\n" + new string('x', 9000) + "\n";
            T.Check(HpCva.Parse(big).Notes.Length <= 4000, "cut at 4000");
        }
    }
}
