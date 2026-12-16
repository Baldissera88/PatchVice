namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The HP engine against the fixtures in tests/fixtures/hp/: reference catalog, CVA, platform list, driver packs.
    public static class HpTests
    {
        const string Base = "https://hpia.hpcloud.hp.com/ref";

        // ---------- helpers ----------

        static void Ok(bool ok, string what)
        {
            if (!ok) throw new Exception("HP test failed: " + what);
        }

        static void Eq(object expected, object actual, string what)
        {
            if (!Equals(expected, actual)) throw new Exception("HP test failed: " + what + ": expected " + (expected ?? "null") + ", got " + (actual ?? "null"));
        }

        static string Fixture(string name)
        {
            string here = Path.GetDirectoryName(typeof(HpTests).Assembly.Location);
            string[] roots = { ".", "..", here, Path.Combine(here, "..") };
            foreach (string r in roots)
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(r, "tests"), "fixtures"), "hp"), name);
                if (File.Exists(p)) return File.ReadAllText(p, Encoding.UTF8);
            }
            throw new FileNotFoundException("Fixture not found: " + name);
        }

        sealed class FakeSource : ICatalogSource
        {
            public Dictionary<string, string> Cabs = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Requested = new List<string>();
            public List<string> Inner = new List<string>();
            public bool LastFromCache { get { return false; } }
            public bool LastSignatureChecked { get { return true; } }
            public bool CheckedSignature = true;

            public string GetText(string url, CancellationToken cancel) { throw new Exception("no text: " + url); }

            public string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel)
            {
                Requested.Add(url);
                Inner.Add(innerName);
                if (!checkSignature) CheckedSignature = false;
                string xml;
                if (Cabs.TryGetValue(url, out xml)) return xml;
                throw new Exception("404 " + url);
            }
        }

        static FakeSource Source24h2()
        {
            FakeSource s = new FakeSource();
            s.Cabs[Base + "/8b41/8b41_64_11.0.24h2.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            return s;
        }

        static DeviceInfo Device()
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.HP;
            d.Manufacturer = "HP";
            d.Model = "HP EliteBook 840 G10 Notebook PC";
            d.SystemId = "8B41";
            d.BiosVersionRaw = "T37 Ver. 01.15.00";
            d.BiosVersion = "01.15.00";
            d.IsWindows11 = true;
            d.OsBuild = 26100;
            d.OsDisplayVersion = "24H2";
            d.OsArchitecture = "x64";
            d.Drivers.Add(Drv("Intel(R) Iris(R) Xe Graphics", "PCI\\VEN_8086&DEV_46A6&SUBSYS_8B418086&REV_0C", "31.0.101.4502"));
            d.Drivers.Add(Drv("Realtek High Definition Audio", "HDAUDIO\\FUNC_01&VEN_10EC&DEV_0245&SUBSYS_103C8B41&REV_1001", "6.0.9704.1"));
            d.Drivers.Add(Drv("Intel(R) Wi-Fi 6E AX211 160MHz", "PCI\\VEN_8086&DEV_51F1&SUBSYS_00948086&REV_01", "23.40.0.5"));
            d.Drivers.Add(Drv("Intel(R) Management Engine Interface", "PCI\\VEN_8086&DEV_51E0&SUBSYS_8B418086&REV_01", "2406.5.4.0"));
            d.Drivers.Add(Drv("Standard SATA AHCI Controller", "PCI\\VEN_8086&DEV_51D3&SUBSYS_8B418086&REV_01", "10.0.26100.1"));
            d.Apps.Add(App("HP Notifications", "1.1.0.0"));
            d.Apps.Add(App("HP Hotkey Support", "1.7.9.1"));
            d.Apps.Add(App("Microsoft Edge", "132.0.1"));
            return d;
        }

        static InstalledDriver Drv(string name, string hwid, string version)
        {
            InstalledDriver d = new InstalledDriver();
            d.DeviceName = name;
            d.DeviceId = hwid + "\\3&11583659&0&A3";
            d.HardwareIds.Add(hwid);
            d.DriverVersion = version;
            return d;
        }

        static InstalledApp App(string name, string version)
        {
            InstalledApp a = new InstalledApp();
            a.Name = name;
            a.Version = version;
            return a;
        }

        static CatalogResult LoadFixture(out DeviceInfo device)
        {
            device = Device();
            return new HpCatalog().Load(device, Source24h2(), CancellationToken.None);
        }

        static CatalogUpdate Find(CatalogResult r, string id)
        {
            foreach (CatalogUpdate u in r.Updates) if (u.Id == id) return u;
            return null;
        }

        static UpdateFinding FindingFor(List<UpdateFinding> l, string id)
        {
            foreach (UpdateFinding f in l) if (f.Update.Id == id) return f;
            throw new Exception("HP test failed: no finding for " + id);
        }

        static List<UpdateFinding> Evaluate(DeviceInfo d, CatalogResult r)
        {
            return new HpCatalog().Evaluate(d, r, null);
        }

        // ---------- tests ----------

        public static void TestSupports()
        {
            HpCatalog c = new HpCatalog();
            Ok(c.Supports(Device()), "HP with 8B41");
            DeviceInfo d = Device(); d.SystemId = "8b41"; Ok(c.Supports(d), "lower case id");
            d = Device(); d.SystemId = null; Ok(!c.Supports(d), "no id");
            d = Device(); d.SystemId = "8B4"; Ok(!c.Supports(d), "short id");
            d = Device(); d.SystemId = "ZZZZ"; Ok(!c.Supports(d), "not hex");
            d = Device(); d.Vendor = Vendor.Dell; Ok(!c.Supports(d), "Dell");
            Ok(!c.Supports(null), "null");
            Eq(Vendor.HP, c.Vendor, "vendor");
        }

        public static void TestLoadUrlsAndFields()
        {
            FakeSource src = Source24h2();
            DeviceInfo dev = Device();
            HpCatalog c = new HpCatalog();
            CatalogResult r = c.Load(dev, src, CancellationToken.None);
            Eq(Base + "/8b41/8b41_64_11.0.24h2.cab", r.SourceUrl, "source url");
            Ok(src.Requested.Contains(Base + "/8b41/8b41_64_11.0.24h2.cab"), "requested the reference cab");
            Ok(src.Inner.Contains("8b41_64_11.0.24h2.xml"), "inner xml name");
            Ok(src.CheckedSignature, "signature check asked for");
            Ok(r.SignatureChecked, "signature flag");
            Eq("2026.03.12.1", r.CatalogVersion, "catalog version");
            Eq(0, r.Warnings.Count, "no warnings: " + string.Join("; ", r.Warnings.ToArray()));
            Eq(Vendor.HP, r.Vendor, "result vendor");

            // 13 entries in the file: the driver pack is skipped, sp159700 is superseded, sp157000 is an older sibling.
            Eq(10, r.Updates.Count, "update count");
            Ok(Find(r, "sp159999") == null, "driver pack skipped");
            Ok(Find(r, "sp159700") == null, "superseded removed");
            Ok(Find(r, "sp157000") == null, "older family member removed");
            Ok(Find(r, "sp158001") != null, "newest audio kept");
            Ok(Find(r, "sp159500") != null, "superseding wifi kept");

            CatalogUpdate bios = Find(r, "sp160123");
            Eq(UpdateKind.Bios, bios.Kind, "bios kind");
            Eq("01.17.00 Rev.A", bios.Version, "bios version");
            Eq(Severity.Critical, bios.Severity, "bios severity");
            Eq("https://ftp.hp.com/pub/softpaq/sp160001-160500/sp160123.exe", bios.DownloadUrl, "bios url");
            Eq("sp160123.exe", bios.FileName, "file name");
            Eq("https://ftp.hp.com/pub/softpaq/sp160001-160500/sp160123.cva", bios.MetadataUrl, "cva url");
            Eq("https://ftp.hp.com/pub/softpaq/sp160001-160500/sp160123.html", bios.ReleaseNotesUrl, "notes url from http");
            Eq(16777216L, bios.Size, "size");
            Eq("00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF", bios.Sha256, "sha256");
            Eq("0123456789ABCDEF0123456789ABCDEF", bios.Md5, "md5");
            Eq(new DateTime(2026, 3, 12), bios.ReleaseDate.Value, "date");
            Eq("%FILE% /s /e /f \"%DIR%\"", bios.ExtractCommand, "extract");
            Ok(bios.InstallCommand == null, "install command waits for the CVA");
            Eq(RebootBehavior.Required, bios.Reboot, "bios reboot");
            Ok(bios.RebootRequired, "bios reboot flag");
            Eq("-p\"%PWDBIN%\"", bios.PasswordArgument, "password argument");
            Eq("true", bios.Extra["SuspendsBitLocker"], "bitlocker note");
            Ok(bios.SuccessCodes.Contains(0), "success 0");
            Ok(bios.RebootCodes.Contains(3010) && bios.RebootCodes.Contains(1641) && bios.RebootCodes.Contains(273), "reboot codes");
            Ok(bios.NotApplicableCodes.Contains(282), "282 not applicable");
            foreach (int code in new int[] { 0, 273, 282, 3010, 1641, 1602, 1603 }) Ok(bios.ExitCodeText.ContainsKey(code), "exit text " + code);
            Eq("x64", bios.Architecture, "arch");

            CatalogUpdate gfx = Find(r, "sp159876");
            Eq("https://ftp.hp.com/pub/softpaq/sp159501-160000/sp159876.exe", gfx.DownloadUrl, "http normalised");
            Eq(Severity.Recommended, gfx.Severity, "recommended");
            Eq(UpdateKind.Driver, gfx.Kind, "driver kind");
            Eq(RebootBehavior.None, gfx.Reboot, "driver reboot");
            Ok(!gfx.NotApplicableCodes.Contains(282), "no 282 on a driver");
            Eq(2, gfx.RebootCodes.Count, "driver reboot codes");
            Eq("true", gfx.Extra["SSMCompliant"], "ssm kept");
            Eq("31.0.101.5333", gfx.CompareVersion, "driver version from device list");
            Ok(gfx.HardwareIds.Contains("PCI\\VEN_8086&DEV_46A6&SUBSYS_8B418086"), "hardware id");
            // No CVA tag in the file: next to the exe.
            Eq("https://ftp.hp.com/pub/softpaq/sp159501-160000/sp159876.cva", gfx.MetadataUrl, "cva url");
            Ok(gfx.Sha256 == null && gfx.Md5 != null, "md5 only");

            CatalogUpdate dock = Find(r, "sp158900");
            Eq(UpdateKind.Dock, dock.Kind, "dock kind");
            Eq(Severity.Optional, dock.Severity, "routine is optional");
            Ok(dock.CompareVersion == null, "dock has no driver version");
            Eq(UpdateKind.Driver, Find(r, "sp158800").Kind, "operating system category is a driver");
            Eq(UpdateKind.Firmware, Find(r, "sp158200").Kind, "firmware kind");
            Eq(UpdateKind.Software, Find(r, "sp158700").Kind, "software kind");
            Ok(Find(r, "sp158001").HardwareIds.Count == 1 && Find(r, "sp158001").CompareVersion == "6.0.9704.1", "audio ids and version");
        }

        public static void TestMirrorBaseUrl()
        {
            FakeSource src = new FakeSource();
            src.Cabs["https://mirror.example.com/hp/ref/8b41/8b41_64_11.0.24h2.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            HpCatalog c = new HpCatalog();
            c.BaseUrl = "https://mirror.example.com/hp/ref/";
            Eq("https://mirror.example.com/hp/ref", c.BaseUrl, "trailing slash trimmed");
            CatalogResult r = c.Load(Device(), src, CancellationToken.None);
            Eq(10, r.Updates.Count, "loaded from mirror");
            c.BaseUrl = null;
            Eq(HpCatalog.DefaultBaseUrl, c.BaseUrl, "default again");
        }

        public static void TestStepBackWhenReleaseMissing()
        {
            // The PC runs 25H2, HP has 24H2 only.
            DeviceInfo dev = Device(); dev.OsDisplayVersion = "25H2"; dev.OsBuild = 26200;
            FakeSource src = Source24h2();
            CatalogResult r = new HpCatalog().Load(dev, src, CancellationToken.None);
            Eq(10, r.Updates.Count, "loaded from 24h2");
            Eq(Base + "/8b41/8b41_64_11.0.24h2.cab", r.SourceUrl, "used 24h2");
            Eq(1, r.Warnings.Count, "one warning");
            Ok(r.Warnings[0].Contains("Windows 11 25H2") && r.Warnings[0].Contains("Windows 11 24H2"), "warning names both: " + r.Warnings[0]);
            Eq(Base + "/8b41/8b41_64_11.0.25h2.cab", src.Requested[src.Requested.Count - 2], "tried 25h2 first");

            // 24H2 missing, 23H2 there: two steps from 25H2 is not needed here; from 24H2 one step.
            FakeSource s2 = new FakeSource();
            s2.Cabs[Base + "/8b41/8b41_64_11.0.23h2.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            r = new HpCatalog().Load(Device(), s2, CancellationToken.None);
            Eq(Base + "/8b41/8b41_64_11.0.23h2.cab", r.SourceUrl, "stepped back to 23h2");
            Ok(r.Warnings.Count == 1 && r.Warnings[0].Contains("24H2") && r.Warnings[0].Contains("23H2"), "warning for 24h2 to 23h2");
            Ok(s2.Inner.Contains("8b41_64_11.0.23h2.xml"), "inner name of the used release");

            // Windows 10 22H2 -> 21H2.
            FakeSource s3 = new FakeSource();
            s3.Cabs[Base + "/8b41/8b41_64_10.0.21h2.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            DeviceInfo w10 = Device(); w10.IsWindows11 = false; w10.OsBuild = 19045; w10.OsDisplayVersion = "22H2";
            r = new HpCatalog().Load(w10, s3, CancellationToken.None);
            Ok(r.Warnings.Count == 1 && r.Warnings[0].Contains("Windows 10 22H2") && r.Warnings[0].Contains("Windows 10 21H2"), "win10 step back: " + (r.Warnings.Count > 0 ? r.Warnings[0] : ""));

            // Windows 10 20H2 file name is 2009, and 22H2 falls through 21H2 and 21H1 to it.
            FakeSource s4 = new FakeSource();
            s4.Cabs[Base + "/8b41/8b41_64_10.0.2009.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            r = new HpCatalog().Load(w10, s4, CancellationToken.None);
            Ok(r.Warnings.Count == 1 && r.Warnings[0].Contains("Windows 10 20H2"), "20H2 name");
            DeviceInfo w10b = Device(); w10b.IsWindows11 = false; w10b.OsBuild = 19042; w10b.OsDisplayVersion = "20H2";
            FakeSource s5 = new FakeSource();
            s5.Cabs[Base + "/8b41/8b41_64_10.0.2009.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            r = new HpCatalog().Load(w10b, s5, CancellationToken.None);
            Eq(0, r.Warnings.Count, "20H2 exact has no warning");

            // Nothing there at all.
            try { new HpCatalog().Load(Device(), new FakeSource(), CancellationToken.None); throw new Exception("no throw"); }
            catch (InvalidOperationException ex) { Ok(ex.Message.Contains("8B41"), "message names the model: " + ex.Message); }

            // The Windows 11 chain never mixes in Windows 10 files.
            FakeSource s6 = new FakeSource();
            s6.Cabs[Base + "/8b41/8b41_64_10.0.22h2.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            try { new HpCatalog().Load(Device(), s6, CancellationToken.None); throw new Exception("no throw"); }
            catch (InvalidOperationException) { }
        }

        public static void TestReleaseFromBuildAndCandidates()
        {
            DeviceInfo d = Device(); d.OsDisplayVersion = null; d.OsBuild = 22631;
            FakeSource s = new FakeSource();
            s.Cabs[Base + "/8b41/8b41_64_11.0.23h2.cab"] = Fixture("8b41_64_11.0.24h2.xml");
            CatalogResult r = new HpCatalog().Load(d, s, CancellationToken.None);
            Eq(0, r.Warnings.Count, "build 22631 is 23H2");
            List<string> c = HpCatalog.Candidates("24h2", true);
            Eq("24h2,23h2,22h2,21h2", string.Join(",", c.ToArray()), "win11 chain from 24h2");
            Eq("25h2,24h2,23h2,22h2,21h2", string.Join(",", HpCatalog.Candidates("25h2", true).ToArray()), "from 25h2");
            Eq("26h1,25h2,24h2,23h2,22h2,21h2", string.Join(",", HpCatalog.Candidates("26h1", true).ToArray()), "unknown newer release first");
            Eq("22h2,21h2,21h1,2009,2004", string.Join(",", HpCatalog.Candidates("22h2", false).ToArray()), "win10 chain");
        }

        public static void TestPlatformListPicksSupportedRelease()
        {
            // The list says 8B41 has 24H2 and 23H2 only; the PC runs 25H2: 25h2 is not even asked for.
            FakeSource src = Source24h2();
            src.Cabs[Base + "/platformList.cab"] = Fixture("platformList.xml");
            DeviceInfo dev = Device(); dev.OsDisplayVersion = "25H2"; dev.OsBuild = 26200;
            CatalogResult r = new HpCatalog().Load(dev, src, CancellationToken.None);
            Ok(!src.Requested.Contains(Base + "/8b41/8b41_64_11.0.25h2.cab"), "no request for 25h2");
            Eq(Base + "/8b41/8b41_64_11.0.24h2.cab", r.SourceUrl, "24h2 used");
            Eq(1, r.Warnings.Count, "still tells that 24H2 was used");
            // A list that does not know the platform changes nothing.
            FakeSource src2 = Source24h2();
            src2.Cabs[Base + "/platformList.cab"] = "<ImagePal><Platform><SystemID>1111</SystemID></Platform></ImagePal>";
            r = new HpCatalog().Load(Device(), src2, CancellationToken.None);
            Eq(0, r.Warnings.Count, "unknown platform in list");
        }

        public static void TestArm64AndNoRef()
        {
            DeviceInfo d = Device(); d.OsArchitecture = "arm64";
            FakeSource src = Source24h2();
            CatalogResult r = new HpCatalog().Load(d, src, CancellationToken.None);
            Eq(0, r.Updates.Count, "no updates on arm64");
            Eq(1, r.Warnings.Count, "arm64 warning");
            Eq(0, src.Requested.Count, "nothing downloaded");
            // Evaluate on an arm64 PC with a catalog from elsewhere: not applicable.
            CatalogResult full = new HpCatalog().Load(Device(), Source24h2(), CancellationToken.None);
            foreach (UpdateFinding f in Evaluate(d, full)) Eq(UpdateState.NotApplicable, f.State, "arm64 " + f.Update.Id);
        }

        public static void TestCancelled()
        {
            CancellationTokenSource cts = new CancellationTokenSource();
            cts.Cancel();
            try { new HpCatalog().Load(Device(), Source24h2(), cts.Token); throw new Exception("no throw"); }
            catch (OperationCanceledException) { }
        }

        public static void TestUrlNormalization()
        {
            Eq("https://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe", HpCatalog.NormalizeUrl("ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe"), "no scheme");
            Eq("https://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe", HpCatalog.NormalizeUrl("http://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe"), "http");
            Eq("https://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe", HpCatalog.NormalizeUrl("HTTP://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe"), "HTTP");
            Eq("https://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe", HpCatalog.NormalizeUrl("ftp://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe"), "ftp");
            Eq("https://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe", HpCatalog.NormalizeUrl("//ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe"), "protocol relative");
            Eq("https://ftp.hp.com/pub/x.exe", HpCatalog.NormalizeUrl("/pub/x.exe"), "path only");
            Eq("https://ftp.hp.com/a.exe", HpCatalog.NormalizeUrl("  https://ftp.hp.com/a.exe \n"), "https kept, trimmed");
            Ok(HpCatalog.NormalizeUrl("") == null && HpCatalog.NormalizeUrl(null) == null && HpCatalog.NormalizeUrl("sp123.exe") == null, "nothing");
            Eq("https://ftp.hp.com/pub/softpaq/sp150001-150500/sp150123.exe", HpCatalog.SoftPaqUrl("sp150123"), "built url");
            Eq("https://ftp.hp.com/pub/softpaq/sp150001-150500/sp150500.exe", HpCatalog.SoftPaqUrl("sp150500"), "range end");
            Eq("https://ftp.hp.com/pub/softpaq/sp150501-151000/sp150501.exe", HpCatalog.SoftPaqUrl("sp150501"), "range start");
            Eq("https://ftp.hp.com/pub/softpaq/sp000001-000500/sp000099.exe", HpCatalog.SoftPaqUrl("sp99"), "small id");
            Eq("sp150123", HpCatalog.NormalizeId("SP150123"), "id upper");
            Eq("sp150123", HpCatalog.NormalizeId("150123"), "id digits");
            Ok(HpCatalog.NormalizeId("abc") == null, "id junk");
            Eq(1234567L, HpCatalog.ParseSize("1,234,567"), "size commas");
            Eq("sp1.exe", HpCatalog.FileNameOf("https://ftp.hp.com/a/sp1.exe?x=1"), "file name");
        }

        public static void TestCategoryMapping()
        {
            bool skip;
            Eq(UpdateKind.Bios, HpCatalog.MapCategory("BIOS", out skip), "BIOS");
            Eq(UpdateKind.Bios, HpCatalog.MapCategory("BIOS - System", out skip), "BIOS -");
            Eq(UpdateKind.Bios, HpCatalog.MapCategory("bios", out skip), "bios lower");
            Eq(UpdateKind.Driver, HpCatalog.MapCategory("Driver - Audio", out skip), "Driver - Audio");
            Eq(UpdateKind.Driver, HpCatalog.MapCategory("Driver", out skip), "Driver");
            Eq(UpdateKind.Driver, HpCatalog.MapCategory("Driver-Graphics", out skip), "Driver-Graphics");
            Eq(UpdateKind.Firmware, HpCatalog.MapCategory("Firmware", out skip), "Firmware");
            Eq(UpdateKind.Dock, HpCatalog.MapCategory("Dock", out skip), "Dock");
            Eq(UpdateKind.Dock, HpCatalog.MapCategory("Docks", out skip), "Docks");
            Eq(UpdateKind.Driver, HpCatalog.MapCategory("Operating System - Enhancements", out skip), "Operating System");
            Eq(UpdateKind.Software, HpCatalog.MapCategory("Software - Solutions", out skip), "Software");
            Eq(UpdateKind.Software, HpCatalog.MapCategory("Utility - Tools", out skip), "Utility");
            Eq(UpdateKind.Software, HpCatalog.MapCategory("Diagnostic", out skip), "Diagnostic");
            Eq(UpdateKind.Software, HpCatalog.MapCategory("Manageability - Client Management", out skip), "Manageability");
            Ok(!skip, "manageability not skipped");
            HpCatalog.MapCategory("Manageability - Driver Pack", out skip); Ok(skip, "driver pack skipped");
            HpCatalog.MapCategory("Manageability - UWP Pack", out skip); Ok(skip, "uwp pack skipped");
            Eq(UpdateKind.Other, HpCatalog.MapCategory("Something new", out skip), "other");
            Eq(UpdateKind.Other, HpCatalog.MapCategory(null, out skip), "null");
            Eq(Severity.Critical, HpCatalog.ParseSeverity("Critical"), "critical");
            Eq(Severity.Recommended, HpCatalog.ParseSeverity("recommended"), "recommended");
            Eq(Severity.Optional, HpCatalog.ParseSeverity("Routine"), "routine");
            Eq(Severity.Optional, HpCatalog.ParseSeverity(null), "missing is optional");
        }

        public static void TestBadEntriesAreSkipped()
        {
            string xml = "<ImagePal><Solutions>" +
                "<UpdateInfo><Name>No id here</Name><Category>Driver</Category><Url>ftp.hp.com/a.exe</Url></UpdateInfo>" +
                "<UpdateInfo><Id>sp100</Id><Name>No url</Name><Category>Driver</Category></UpdateInfo>" +
                "<UpdateInfo><Id>sp101</Id><Name>Fine</Name><Category>Driver - Audio</Category><Version>1.0</Version><Url>ftp.hp.com/pub/softpaq/sp000001-000500/sp000101.exe</Url><MD5>zz</MD5></UpdateInfo>" +
                "<UpdateInfo><Id>sp102</Id><Name>Hash only</Name><Category>Driver - Audio</Category><Version>1.0</Version><MD5>0123456789abcdef0123456789abcdef</MD5></UpdateInfo>" +
                "</Solutions></ImagePal>";
            List<string> w = new List<string>();
            List<CatalogUpdate> l = HpCatalog.Parse(xml, w);
            Eq(2, l.Count, "two usable");
            Eq(2, w.Count, "two warnings");
            Ok(l[0].Md5 == null && l[0].Sha256 == null, "bad hash dropped");
            Eq("https://ftp.hp.com/pub/softpaq/sp000001-000500/sp000102.exe", l[1].DownloadUrl, "url built when the catalog has a hash");
            try { HpCatalog.Parse("<not xml", new List<string>()); throw new Exception("no throw"); }
            catch (System.Xml.XmlException) { }
            try { HpCatalog.Parse("<!DOCTYPE a [<!ENTITY x SYSTEM \"file:///etc/passwd\">]><a>&x;</a>", new List<string>()); throw new Exception("no throw"); }
            catch (System.Xml.XmlException) { }
        }

        public static void TestLenientDeviceMapping()
        {
            // Other shapes of the device list: ids in a list with the update by IdRef, namespace, other case.
            string xml = "<?xml version=\"1.0\"?><ImagePal xmlns=\"urn:hp\"><Solutions>" +
                "<UpdateInfo><id>SP200</id><NAME>Intel Bluetooth Driver</NAME><CATEGORY>Driver - Bluetooth</CATEGORY><Version>23.60.0.2</Version><Url>ftp.hp.com/a/sp200.exe</Url><MD5>00000000000000000000000000000001</MD5></UpdateInfo>" +
                "<UpdateInfo><Id>sp201</Id><Name>Intel Chipset</Name><Category>Driver - Chipset</Category><Version>10.1</Version><Url>ftp.hp.com/a/sp201.exe</Url><MD5>00000000000000000000000000000002</MD5>" +
                "<HardwareIds><HardwareId>pci\\ven_8086&amp;dev_51a3</HardwareId><HardwareId>PCI\\VEN_8086&amp;DEV_51A4</HardwareId></HardwareIds><Supersedes>sp199</Supersedes></UpdateInfo>" +
                "</Solutions><InstalledDrivers><Driver><HardwareId>BTH\\MS_BTHPAN</HardwareId><HardwareId>USB\\VID_8087&amp;PID_0033</HardwareId><DriverVersion>23.60.0.2</DriverVersion>" +
                "<UpdateInfo IdRef=\"sp200\" /></Driver></InstalledDrivers>" +
                "<Software><InstalledSoftware><Software><Name>HP Notifications</Name><Version>1.0</Version></Software></InstalledSoftware></Software></ImagePal>";
            List<string> w = new List<string>();
            List<CatalogUpdate> l = HpCatalog.Parse(xml, w);
            Eq(2, l.Count, "two updates: " + string.Join("; ", w.ToArray()));
            CatalogUpdate bt = l[0], chip = l[1];
            Eq("sp200", bt.Id, "id lower cased");
            Ok(bt.HardwareIds.Contains("USB\\VID_8087&PID_0033") && bt.HardwareIds.Contains("BTH\\MS_BTHPAN"), "ids from the driver list");
            Eq("23.60.0.2", bt.CompareVersion, "version from the driver list");
            Eq(2, chip.HardwareIds.Count, "ids listed inside the update");
            Ok(chip.HardwareIds.Contains("PCI\\VEN_8086&DEV_51A3"), "id upper cased");
            Ok(chip.CompareVersion == null, "no driver version");
            Ok(!chip.HardwareIds.Contains("sp199"), "superseded ids are not hardware ids");
            // Two devices with different versions for one SoftPaq: the lowest decides, so nothing is called new by mistake.
            string two = "<ImagePal><Solutions><UpdateInfo><Id>sp300</Id><Name>X</Name><Category>Driver</Category><Version>2</Version><Url>ftp.hp.com/a/sp300.exe</Url><MD5>00000000000000000000000000000003</MD5></UpdateInfo></Solutions>" +
                "<Devices><Device><DeviceId>PCI\\VEN_1&amp;DEV_1</DeviceId><SolutionId>sp300</SolutionId><DriverVersion>1.5.0</DriverVersion></Device>" +
                "<Device><DeviceId>PCI\\VEN_1&amp;DEV_2</DeviceId><SolutionId>sp300</SolutionId><DriverVersion>1.2.0</DriverVersion></Device></Devices></ImagePal>";
            l = HpCatalog.Parse(two, new List<string>());
            Eq("1.2.0", l[0].CompareVersion, "lowest version");
            Eq(2, l[0].HardwareIds.Count, "both ids");
        }

        public static void TestFamilyDedupe()
        {
            string xml = "<ImagePal><Solutions>" +
                "<UpdateInfo><Id>sp10</Id><Name>Foo Driver</Name><Category>Driver</Category><Version>1.0</Version><DateReleased>2024-01-01</DateReleased><Url>ftp.hp.com/a/sp10.exe</Url><MD5>00000000000000000000000000000001</MD5></UpdateInfo>" +
                "<UpdateInfo><Id>sp11</Id><Name>Foo Driver</Name><Category>Driver</Category><Version>2.0</Version><DateReleased>2025-01-01</DateReleased><Url>ftp.hp.com/a/sp11.exe</Url><MD5>00000000000000000000000000000002</MD5></UpdateInfo>" +
                // Same name, different devices: both stay.
                "<UpdateInfo><Id>sp12</Id><Name>Bar Driver</Name><Category>Driver</Category><Version>1.0</Version><Url>ftp.hp.com/a/sp12.exe</Url><MD5>00000000000000000000000000000003</MD5><HardwareIds><HardwareId>PCI\\VEN_1&amp;DEV_1</HardwareId></HardwareIds></UpdateInfo>" +
                "<UpdateInfo><Id>sp13</Id><Name>Bar Driver</Name><Category>Driver</Category><Version>2.0</Version><Url>ftp.hp.com/a/sp13.exe</Url><MD5>00000000000000000000000000000004</MD5><HardwareIds><HardwareId>PCI\\VEN_2&amp;DEV_2</HardwareId></HardwareIds></UpdateInfo>" +
                // Two that supersede each other: both stay.
                "<UpdateInfo><Id>sp14</Id><Name>Baz One</Name><Category>Software</Category><Version>1.0</Version><Supersedes>sp15</Supersedes><Url>ftp.hp.com/a/sp14.exe</Url><MD5>00000000000000000000000000000005</MD5></UpdateInfo>" +
                "<UpdateInfo><Id>sp15</Id><Name>Baz Two</Name><Category>Software</Category><Version>1.0</Version><Supersedes>sp14</Supersedes><Url>ftp.hp.com/a/sp15.exe</Url><MD5>00000000000000000000000000000006</MD5></UpdateInfo>" +
                // The family name ignores a version in the name.
                "<UpdateInfo><Id>sp16</Id><Name>Qux Tool 1.2.3</Name><Category>Software</Category><Version>1.2.3</Version><Url>ftp.hp.com/a/sp16.exe</Url><MD5>00000000000000000000000000000007</MD5></UpdateInfo>" +
                "<UpdateInfo><Id>sp17</Id><Name>Qux Tool 1.3.0</Name><Category>Software</Category><Version>1.3.0</Version><Url>ftp.hp.com/a/sp17.exe</Url><MD5>00000000000000000000000000000008</MD5></UpdateInfo>" +
                "</Solutions></ImagePal>";
            List<CatalogUpdate> l = HpCatalog.Parse(xml, new List<string>());
            List<string> ids = new List<string>();
            foreach (CatalogUpdate u in l) ids.Add(u.Id);
            Eq("sp11,sp12,sp13,sp14,sp15,sp17", string.Join(",", ids.ToArray()), "kept");
            Eq("qux tool", HpCatalog.FamilyName("Qux Tool 1.2.3"), "family name");
            Eq("hp notifications", HpCatalog.FamilyName("HP Notifications Ver. 1.2.30.1"), "family name with Ver.");
        }

        public static void TestBiosCompare()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            UpdateFinding f = FindingFor(Evaluate(dev, r), "sp160123");
            Eq(UpdateState.Available, f.State, "01.15.00 against 01.17.00");
            Ok(f.Selected, "critical available bios is selected");
            Eq("01.15.00", f.InstalledVersion, "installed");
            Eq("Installed 01.15.00. This is 01.17.00 Rev.A from 12 Mar 2026.", f.Reason, "reason");

            dev.BiosVersion = "01.17.00"; dev.BiosVersionRaw = "T37 Ver. 01.17.00";
            f = FindingFor(Evaluate(dev, r), "sp160123");
            Eq(UpdateState.UpToDate, f.State, "same version");
            Ok(!f.Selected, "not selected");

            dev.BiosVersion = "01.18.01";
            Eq(UpdateState.UpToDate, FindingFor(Evaluate(dev, r), "sp160123").State, "newer installed");

            // Leading zeros and sizes: 1.9.0 is older than 01.17.00, 1.100 newer.
            dev.BiosVersion = "1.9.0";
            Eq(UpdateState.Available, FindingFor(Evaluate(dev, r), "sp160123").State, "1.9.0 older");
            dev.BiosVersion = "1.100.0";
            Eq(UpdateState.UpToDate, FindingFor(Evaluate(dev, r), "sp160123").State, "1.100.0 newer");

            // Only the raw string is known.
            dev.BiosVersion = null; dev.BiosVersionRaw = "T37 Ver. 01.15.00";
            Eq(UpdateState.Available, FindingFor(Evaluate(dev, r), "sp160123").State, "from raw");

            // Nothing known.
            dev.BiosVersion = null; dev.BiosVersionRaw = null;
            f = FindingFor(Evaluate(dev, r), "sp160123");
            Eq(UpdateState.Unknown, f.State, "no bios version");
            Ok(!f.Selected, "unknown not selected");

            // An old letter form (F.62) against a number form: not comparable.
            dev.BiosVersion = "F.62"; dev.BiosVersionRaw = "68ICF Ver. F.62";
            f = FindingFor(Evaluate(dev, r), "sp160123");
            Eq(UpdateState.Unknown, f.State, "F.62 against 01.17.00");
            Ok(f.Reason.Contains("F.62"), "reason names it");

            // Letter against letter works.
            CatalogUpdate old = new CatalogUpdate();
            old.Vendor = Vendor.HP; old.Id = "sp1"; old.Kind = UpdateKind.Bios; old.Version = "F.70"; old.Severity = Severity.Recommended;
            CatalogResult one = new CatalogResult(); one.Updates.Add(old);
            f = FindingFor(Evaluate(dev, one), "sp1");
            Eq(UpdateState.Available, f.State, "F.62 against F.70");
            old.Version = "F.62";
            Eq(UpdateState.UpToDate, FindingFor(Evaluate(dev, one), "sp1").State, "F.62 against F.62");
            // A version with the family text in front.
            old.Version = "T37 Ver. 01.17.00"; dev.BiosVersion = "01.15.00";
            Eq(UpdateState.Available, FindingFor(Evaluate(dev, one), "sp1").State, "Ver. text stripped");
        }

        public static void TestDriverMatching()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            List<UpdateFinding> l = Evaluate(dev, r);

            UpdateFinding gfx = FindingFor(l, "sp159876");
            Eq(UpdateState.Available, gfx.State, "graphics newer");
            Eq("31.0.101.4502", gfx.InstalledVersion, "graphics installed");
            Ok(gfx.Selected, "recommended available is selected");
            Eq(3, gfx.MatchRank, "SUBSYS match: rank");
            Ok(gfx.MatchedDriver != null && gfx.MatchedDriver.DeviceName.StartsWith("Intel(R) Iris"), "matched device");
            Ok(gfx.Reason.StartsWith("Installed 31.0.101.4502. This is 31.0.101.5333 from 20 Feb 2026"), "reason: " + gfx.Reason);
            Ok(gfx.MatchRank >= 2 && gfx.MatchedHardwareId != null, "match fields");

            UpdateFinding audio = FindingFor(l, "sp158001");
            Eq(UpdateState.UpToDate, audio.State, "audio same");
            Ok(!audio.Selected, "up to date not selected");

            UpdateFinding wifi = FindingFor(l, "sp159500");
            Eq(UpdateState.Available, wifi.State, "wifi newer");
            Ok(wifi.Selected, "critical selected");
            Eq("23.40.0.5", wifi.InstalledVersion, "wifi installed");

            // Firmware: ME interface 2406.5.4.0 is what the catalog lists, so it is current.
            UpdateFinding me = FindingFor(l, "sp158200");
            Eq(UpdateState.UpToDate, me.State, "ME current");
            Ok(me.MatchedDriver != null, "device named");

            // No hardware id: unknown.
            UpdateFinding os = FindingFor(l, "sp158800");
            Eq(UpdateState.Unknown, os.State, "no ids");
            Eq("PatchVice could not tell if this PC has the device.", os.Reason, "reason");
            // Optional drivers are Available but not selected.
            Ok(!os.Selected, "not selected");
            dev.Drivers[1].DriverVersion = "6.0.9000.1";
            audio = FindingFor(Evaluate(dev, r), "sp158001");
            Eq(UpdateState.Available, audio.State, "older audio");
            Ok(!audio.Selected, "routine is not selected");

            // The device is not in the PC.
            dev.Drivers.RemoveAt(2);
            Eq(UpdateState.NotApplicable, FindingFor(Evaluate(dev, r), "sp159500").State, "no wifi");
            // The driver inventory failed.
            dev.Drivers.Clear();
            Eq(UpdateState.Unknown, FindingFor(Evaluate(dev, r), "sp159876").State, "empty inventory");
            // Version of another form.
            dev.Drivers.Add(Drv("Intel(R) Iris(R) Xe Graphics", "PCI\\VEN_8086&DEV_46A6&SUBSYS_8B418086&REV_0C", "unknown-build"));
            Eq(UpdateState.Unknown, FindingFor(Evaluate(dev, r), "sp159876").State, "not comparable");
            dev.Drivers[0].DriverVersion = null;
            Eq(UpdateState.Unknown, FindingFor(Evaluate(dev, r), "sp159876").State, "no installed version");
            // Only a compatible id matches.
            dev.Drivers.Clear();
            InstalledDriver g = new InstalledDriver(); g.DeviceName = "Generic"; g.DriverVersion = "1.0";
            g.HardwareIds.Add("PCI\\VEN_8086&DEV_9999"); g.CompatibleIds.Add("PCI\\VEN_8086&DEV_46A6&SUBSYS_8B418086");
            dev.Drivers.Add(g);
            UpdateFinding weak = FindingFor(Evaluate(dev, r), "sp159876");
            Eq(UpdateState.Unknown, weak.State, "compatible id only");
            Eq(1, weak.MatchRank, "rank 1");
        }

        public static void TestTwoDevicesOneSoftPaq()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            // A second Wi-Fi device with a current driver does not hide the old one.
            dev.Drivers.Add(Drv("Intel(R) Wi-Fi 6E AX211 160MHz #2", "PCI\\VEN_8086&DEV_51F1&SUBSYS_00948086&REV_01", "23.60.0.7"));
            UpdateFinding f = FindingFor(Evaluate(dev, r), "sp159500");
            Eq(UpdateState.Available, f.State, "old one decides");
            Eq("23.40.0.5", f.InstalledVersion, "oldest installed");
            dev.Drivers[2].DriverVersion = "23.60.0.7";
            Eq(UpdateState.UpToDate, FindingFor(Evaluate(dev, r), "sp159500").State, "both current");
        }

        public static void TestSoftwareMatching()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            List<UpdateFinding> l = Evaluate(dev, r);
            UpdateFinding n = FindingFor(l, "sp158700");
            Eq(UpdateState.Available, n.State, "HP Notifications older");
            Eq("1.1.0.0", n.InstalledVersion, "installed");
            Ok(n.Selected, "recommended software selected");
            Eq(UpdateState.UpToDate, FindingFor(l, "sp158710").State, "hotkey same");
            UpdateFinding w = FindingFor(l, "sp158720");
            Eq(UpdateState.NotApplicable, w.State, "wolf not installed");
            Ok(w.Reason.Contains("did not find"), "reason");
            // Name with a trademark and a version still matches; a longer product name that only starts the same way matches too (prefix at a word).
            dev.Apps.Add(App("HP Wolf Security - Console", "5.0.0.1"));
            Eq(UpdateState.Available, FindingFor(Evaluate(dev, r), "sp158720").State, "prefix at a word boundary");
            dev.Apps.Clear();
            dev.Apps.Add(App("HP Notifications 1.1", "1.1.0.0"));
            Eq(UpdateState.Available, FindingFor(Evaluate(dev, r), "sp158700").State, "version in name ignored");
            dev.Apps.Clear();
            dev.Apps.Add(App("HP Notificationsx", "1.1.0.0"));
            Eq(UpdateState.NotApplicable, FindingFor(Evaluate(dev, r), "sp158700").State, "no partial word match");
            dev.Apps.Clear();
            Eq(UpdateState.Unknown, FindingFor(Evaluate(dev, r), "sp158700").State, "no app list");
            dev.Apps.Add(App("HP Notifications", null));
            Eq(UpdateState.Unknown, FindingFor(Evaluate(dev, r), "sp158700").State, "no installed version");
        }

        public static void TestDock()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            UpdateFinding f = FindingFor(Evaluate(dev, r), "sp158900");
            Eq(UpdateState.Unknown, f.State, "no dock");
            Ok(!f.Selected, "not selected");
            dev.Drivers.Add(Drv("HP Thunderbolt Dock G4", "USB\\VID_03F0&PID_0667&REV_0100", "1.0.40.0"));
            f = FindingFor(Evaluate(dev, r), "sp158900");
            Eq(UpdateState.Unknown, f.State, "dock there but HP gives no version");
            Ok(f.Reason.Contains("HP gives no driver version"), "reason: " + f.Reason);
            Ok(f.MatchedDriver != null, "dock device named");
            // With a version the normal comparison runs.
            r.Updates.Find(delegate (CatalogUpdate u) { return u.Id == "sp158900"; }).CompareVersion = "1.0.55.1";
            f = FindingFor(Evaluate(dev, r), "sp158900");
            Eq(UpdateState.Available, f.State, "dock firmware newer");
            Ok(!f.Selected, "routine dock not selected");
        }

        public static void TestOtherKindIsUnknown()
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.HP; u.Id = "sp5"; u.Kind = UpdateKind.Other; u.Version = "1";
            CatalogResult r = new CatalogResult(); r.Updates.Add(u);
            Eq(UpdateState.Unknown, FindingFor(Evaluate(Device(), r), "sp5").State, "other");
        }

        public static void TestCvaParse()
        {
            HpCva c = HpCva.Parse(Fixture("sp160123.cva"));
            Eq("HP Elite/Pro Notebook System BIOS (T37) Ver. 01.17.00", c.Title, "title");
            Eq("01.17.00", c.Version, "version");
            Eq("BIOS", c.Category, "category");
            Eq("HpFirmwareUpdRec64.exe -s -r -b", c.SilentInstall, "silent install");
            Eq("HPBIOSUPDREC.exe", c.Install, "install");
            Eq(2, c.SystemIds.Count, "system ids");
            Eq("8B41", c.SystemIds[0], "sys id 0");
            Ok(c.IsForSystem("8b42") && c.IsForSystem("8B41") && !c.IsForSystem("8B43"), "is for system");
            Eq("00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF", c.Sha256, "sha256 upper");
            Eq("0123456789ABCDEF0123456789ABCDEF", c.Md5, "md5");

            HpCva w = HpCva.Parse(Fixture("sp159500.cva"));
            Eq(2, w.DeviceIds.Count, "device ids, duplicates removed");
            Eq("PCI\\VEN_8086&DEV_51F1&SUBSYS_00948086", w.DeviceIds[0], "first device id");
            Eq("23.60.0.7", w.DriverVersion, "driver version");
            Eq(2, w.DetailLines.Count, "detail lines");
            Ok(w.IsForSystem("1234"), "no system ids: for any");

            HpCva e = HpCva.Parse(null);
            Ok(e.Title == null && e.SilentInstall == null && e.DeviceIds.Count == 0, "empty");
            e = HpCva.Parse("garbage without sections\n[General\nVersion=1\n[General]\n;comment\nVersion = 2.0 \r\nCategory=\n");
            Eq("2.0", e.Version, "lenient version");
            Ok(e.Category == null, "empty value is null");
            e = HpCva.Parse("[SoftPaq]\nSoftPaqSHA256=xyz\nSoftPaqMD5=12\n");
            Ok(e.Sha256 == null && e.Md5 == null, "bad hashes dropped");
            e = HpCva.Parse("[System Information]\nSysId0=0x8B41\nSysId1=8b42\nSysId2=0x8B43,0x8B44\n");
            Eq("8B41,8B42,8B43,8B44", string.Join(",", e.SystemIds.ToArray()), "sys id forms");
        }

        public static void TestPrepareInstallBios()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            CatalogUpdate bios = Find(r, "sp160123");
            Ok(HpCatalog.PrepareInstall(bios, Fixture("sp160123.cva")), "prepared");
            Eq("\"%DIR%\\HpFirmwareUpdRec64.exe\" -s -b", bios.InstallCommand, "install command (-r is taken out: PatchVice decides when the PC restarts)");
            Eq("HpFirmwareUpdRec64.exe -s -r -b", bios.Extra["SilentInstall"], "silent line kept");
            Eq("00112233445566778899AABBCCDDEEFF00112233445566778899AABBCCDDEEFF", bios.Sha256, "hash unchanged");
            Eq("8B41,8B42", bios.Extra["CvaSystemIds"], "systems noted");
            Eq(RebootBehavior.Required, bios.Reboot, "still reboots");
            Ok(HpCatalog.CvaIsForSystem(Fixture("sp160123.cva"), "8B41"), "for this system");
            Ok(!HpCatalog.CvaIsForSystem(Fixture("sp160123.cva"), "9999"), "not for another system");
        }

        public static void TestPrepareInstallFillsMissing()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            CatalogUpdate wifi = Find(r, "sp159500");
            Ok(HpCatalog.PrepareInstall(wifi, Fixture("sp159500.cva")), "prepared");
            Eq("\"%DIR%\\Setup.exe\" -s -norestart", wifi.InstallCommand, "quoted program with arguments");
            Ok(!wifi.Extra.ContainsKey("CvaHashDiffers"), "same sha256");
            Eq(1, wifi.HardwareIds.Count, "catalog ids kept, CVA ids not added");

            // A catalog without hash, ids or driver version takes them from the CVA.
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.HP; u.Id = "sp159500"; u.Kind = UpdateKind.Driver;
            Ok(HpCatalog.PrepareInstall(u, Fixture("sp159500.cva")), "prepared bare");
            Eq("FFEEDDCCBBAA99887766554433221100FFEEDDCCBBAA99887766554433221100", u.Sha256, "sha256 from CVA");
            Eq(2, u.HardwareIds.Count, "ids from CVA");
            Eq("23.60.0.7", u.CompareVersion, "version from CVA");
            Eq("23.60.0.7", u.Version, "display version from CVA");

            // A different hash in the CVA is flagged and does not replace the catalog's.
            u.Sha256 = "AA" + u.Sha256.Substring(2);
            HpCatalog.PrepareInstall(u, Fixture("sp159500.cva"));
            Eq("true", u.Extra["CvaHashDiffers"], "flag");
            Ok(u.Sha256.StartsWith("AA"), "catalog hash kept");

            // No silent install: false and the command stays empty.
            CatalogUpdate n = new CatalogUpdate(); n.Id = "sp1";
            Ok(!HpCatalog.PrepareInstall(n, "[Install Execution]\nInstall=Setup.exe\n"), "no silent line");
            Ok(n.InstallCommand == null, "no command");
            Ok(!HpCatalog.PrepareInstall(n, null), "null text");
        }

        public static void TestBuildInstallCommand()
        {
            Eq("\"%DIR%\\Setup.exe\" /s", HpCatalog.BuildInstallCommand("Setup.exe /s"), "plain");
            Eq("\"%DIR%\\Setup.exe\" /s", HpCatalog.BuildInstallCommand(".\\Setup.exe /s"), "dot slash");
            Eq("\"%DIR%\\Setup.exe\" /s /v\"/qn\"", HpCatalog.BuildInstallCommand("Setup.exe /s /v\"/qn\""), "quote in arguments");
            Eq("\"%DIR%\\Setup.exe\" /s", HpCatalog.BuildInstallCommand("\"Setup.exe /s\""), "whole line quoted");
            Eq("\"%DIR%\\My Setup.exe\" /s", HpCatalog.BuildInstallCommand("\"My Setup.exe\" /s"), "program with space");
            Eq("\"%DIR%\\Sub Dir\\Setup.exe\" /s", HpCatalog.BuildInstallCommand("Sub Dir\\Setup.exe /s"), "folder with space");
            Eq("\"%DIR%\\Setup.exe\"", HpCatalog.BuildInstallCommand("Setup.exe"), "no arguments");
            Eq("msiexec /i \"%DIR%\\x.msi\" /qn", HpCatalog.BuildInstallCommand("msiexec /i \"%DIR%\\x.msi\" /qn"), "system tool");
            Eq("pnputil.exe /add-driver \"%DIR%\\x.inf\" /install", HpCatalog.BuildInstallCommand("pnputil.exe /add-driver \"%DIR%\\x.inf\" /install"), "pnputil");
            Eq("cmd.exe /c \"\"%DIR%\\install.bat\" /s\"", HpCatalog.BuildInstallCommand("install.bat /s"), "batch file");
            Eq("\"%SystemRoot%\\System32\\x.exe\" /q", HpCatalog.BuildInstallCommand("%SystemRoot%\\System32\\x.exe /q"), "variable path kept");
            Ok(HpCatalog.BuildInstallCommand("") == null && HpCatalog.BuildInstallCommand("\"unclosed") == null, "empty and broken");
        }

        public static void TestDriverPacks()
        {
            List<string> w = new List<string>();
            List<DriverPackInfo> l = HpDriverPacks.Parse(Fixture("HPClientDriverPackCatalog.xml"), w);
            Eq(2, l.Count, "two packs");
            Eq(1, w.Count, "one warning for the pack without details");
            DriverPackInfo p = l[0];
            Eq(Vendor.HP, p.Vendor, "vendor");
            Eq("HP EliteBook 840 G10 Notebook PC", p.Model, "model");
            Eq("8B41,8B42", string.Join(",", p.SystemIds.ToArray()), "system ids");
            Eq("Windows 11 24H2", p.Os, "os");
            Eq("x64", p.Arch, "arch");
            Eq("24.12.1", p.Version, "version");
            Eq(new DateTime(2026, 2, 28), p.ReleaseDate.Value, "date");
            Eq("https://ftp.hp.com/pub/softpaq/sp160001-160500/sp160200.exe", p.Url, "url");
            Eq("sp160200.exe", p.FileName, "file name");
            Eq(1983456789L, p.Size, "size");
            Eq("1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A1A", p.Sha256, "sha256");
            Eq("0A0A0A0A0A0A0A0A0A0A0A0A0A0A0A0A", p.Md5, "md5");
            Eq("%FILE% /s /e /f \"%DIR%\"", p.ExtractCommand, "extract");
            Eq("Windows 10 22H2", l[1].Os, "second os");
            Eq("https://ftp.hp.com/pub/softpaq/sp160001-160500/sp160201.exe", l[1].Url, "http normalised");
            Ok(l[1].Sha256 == null, "no sha256");

            List<DriverPackInfo> mine = HpDriverPacks.ForSystem(l, "8b42", "Windows 11");
            Eq(1, mine.Count, "for system and os");
            Eq(2, HpDriverPacks.ForSystem(l, "8B41", null).Count, "both for system");
            Eq(0, HpDriverPacks.ForSystem(l, "0000", null).Count, "none");
            Eq("Windows 11 24H2", HpDriverPacks.ForSystem(l, "8B41", null)[0].Os, "newest os first");
            Eq("Windows 11 24H2", HpDriverPacks.CleanOs("Windows 11 64-bit, 24H2"), "clean os");

            // Through the source, with a mirror url.
            FakeSource src = new FakeSource();
            src.Cabs[HpDriverPacks.DefaultCatalogUrl] = Fixture("HPClientDriverPackCatalog.xml");
            Eq(2, HpDriverPacks.Load(src, null, CancellationToken.None, new List<string>()).Count, "load default");
            src.Cabs["https://m.example.com/c.cab"] = Fixture("HPClientDriverPackCatalog.xml");
            Eq(2, HpDriverPacks.Load(src, "https://m.example.com/c.cab", CancellationToken.None, new List<string>()).Count, "load mirror");
        }

        public static void TestPlatforms()
        {
            HpPlatforms p = HpPlatforms.Parse(Fixture("platformList.xml"));
            Eq(3, p.Platforms.Count, "platforms");
            HpPlatform a = p.Find("8b41");
            Ok(a != null, "find lower case");
            Eq(2, a.ProductNames.Count, "names");
            Eq("24h2,23h2", string.Join(",", p.OsReleases("8B41", true).ToArray()), "win11 releases");
            Eq("22h2,2009", string.Join(",", p.OsReleases("8B41", false).ToArray()), "win10 releases, 20H2 as 2009");
            Eq(0, p.OsReleases("FFFF", true).Count, "unknown platform");
            Ok(p.Find("zzzz") == null && p.Find(null) == null, "find nothing");

            // Intune model names.
            List<HpPlatform> m = p.FindByProductName("HP EliteBook 840 G10 Notebook PC");
            Eq(1, m.Count, "exact model");
            Eq("8B41", m[0].SystemId, "model to id");
            Eq("8B41", p.FindByProductName("EliteBook 840 G10")[0].SystemId, "without HP and PC");
            Eq("8B41", p.FindByProductName("hp elitebook 840 14 inch g10 notebook pc")[0].SystemId, "other name");
            Eq("8A3B", p.FindByProductName("HP ProDesk 400 G9 Small Form Factor PC")[0].SystemId, "desktop");
            Eq(0, p.FindByProductName("HP EliteBook 840 G9 Notebook PC").Count, "different model");
            Eq(0, p.FindByProductName("").Count, "empty");
            Eq(0, p.FindByProductName("HP PC").Count, "too general");
            Eq("elitebook 840 g10", HpPlatforms.NormalizeProductName("HP EliteBook 840 G10 Notebook PC"), "normalised");
            Eq("2009", HpPlatforms.NormalizeRelease("20H2"), "20H2");
            Eq("24h2", HpPlatforms.NormalizeRelease("Win11_24H2"), "24H2 in text");
            Ok(HpPlatforms.NormalizeRelease("") == null && HpPlatforms.NormalizeRelease("none") == null, "no release");

            // Load through the source.
            FakeSource src = new FakeSource();
            src.Cabs[Base + "/platformList.cab"] = Fixture("platformList.xml");
            Eq(3, HpPlatforms.Load(Base + "/", src, CancellationToken.None).Platforms.Count, "load");
            Ok(src.Inner[0] == null, "first xml in the cab");
        }

        public static void TestEvaluateOrderAndSelection()
        {
            DeviceInfo dev; CatalogResult r = LoadFixture(out dev);
            List<UpdateFinding> l = Evaluate(dev, r);
            Eq(r.Updates.Count, l.Count, "one finding per update");
            foreach (UpdateFinding f in l)
            {
                Ok(f.Reason != null && f.Reason.Length > 0, "reason for " + f.Update.Id);
                if (f.State != UpdateState.Available) Ok(!f.Selected, "only available are selected: " + f.Update.Id);
                if (f.Selected) Ok(f.Update.Severity != Severity.Optional, "optional not selected " + f.Update.Id);
            }
            Ok(Evaluate(null, r).Count == 0 && Evaluate(dev, null).Count == 0, "null input");
        }
    }
}
