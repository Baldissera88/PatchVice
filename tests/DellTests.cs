namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The Dell engine: index and model catalog, fallback, kinds, dedupe, OS and architecture, BIOS, driver and app
    // answers, hashes, URLs, mirror, severity, and the driver pack catalog.
    public static class DellTests
    {
        const string Idx = "https://downloads.dell.com/catalog/CatalogIndexPC.cab";
        const string Model = "https://downloads.dell.com/catalog/FOLDER11800099M/1/Latitude_7440_0BDA_Win.cab";
        const string Big = "https://downloads.dell.com/catalog/CatalogPC.cab";
        const string Packs = "https://downloads.dell.com/catalog/DriverPackCatalog.cab";

        sealed class FakeSource : ICatalogSource
        {
            public readonly Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public readonly List<string> Requested = new List<string>();
            public readonly List<bool> Signed = new List<bool>();
            public string GetText(string url, CancellationToken cancel) { return GetCabXml(url, null, false, cancel); }
            public string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel)
            {
                Requested.Add(url);
                Signed.Add(checkSignature);
                string t;
                if (!Files.TryGetValue(url, out t)) throw new FileNotFoundException("not found: " + url);
                LastSignatureChecked = checkSignature;
                return t;
            }
            public bool LastFromCache { get { return false; } }
            public bool LastSignatureChecked { get; private set; }
        }

        static string Fx(string name)
        {
            string[] roots = { Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory };
            foreach (string root in roots)
            {
                string d = root;
                for (int i = 0; i < 8 && !string.IsNullOrEmpty(d); i++)
                {
                    string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(d, "tests"), "fixtures"), "dell"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    p = Path.Combine(Path.Combine(Path.Combine(d, "fixtures"), "dell"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    DirectoryInfo up = Directory.GetParent(d);
                    d = up == null ? null : up.FullName;
                }
            }
            throw new Exception("Fixture not found: " + name);
        }

        static FakeSource Source()
        {
            FakeSource s = new FakeSource();
            s.Files[Idx] = Fx("CatalogIndexPC.xml");
            s.Files[Model] = Fx("Latitude_7440_0BDA.xml");
            s.Files[Big] = Fx("CatalogPC.xml");
            s.Files[Packs] = Fx("DriverPackCatalog.xml");
            return s;
        }

        static InstalledDriver Drv(string name, string hw, string version, string provider)
        {
            InstalledDriver d = new InstalledDriver();
            d.DeviceName = name;
            d.DeviceId = hw;
            d.HardwareIds.Add(hw);
            d.DriverVersion = version;
            d.Provider = provider;
            return d;
        }

        static DeviceInfo Device()
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Dell;
            d.Manufacturer = "Dell Inc.";
            d.Model = "Latitude 7440";
            d.SystemId = "0BDA";
            d.BiosVersion = "1.15.0";
            d.BiosVersionRaw = "1.15.0";
            d.IsWindows11 = true;
            d.OsBuild = 26100;
            d.Is64BitOs = true;
            d.OsArchitecture = "x64";
            d.Drivers.Add(Drv("Intel(R) Iris(R) Xe Graphics", "PCI\\VEN_8086&DEV_A7A0&SUBSYS_0BDA1028&REV_04", "31.0.101.4502", "Intel Corporation"));
            d.Drivers.Add(Drv("Realtek High Definition Audio", "HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257&SUBSYS_10280BDA&REV_1001", "6.0.9600.1", "Realtek Semiconductor Corp."));
            d.Drivers.Add(Drv("Intel(R) Wi-Fi 6E AX211 160MHz", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086&REV_01", "22.250.1.2", "Intel Corporation"));
            d.Drivers.Add(Drv("Trusted Platform Module 2.0", "ACPI\\NTC0702", "10.0.26100.1", "Microsoft"));
            d.Drivers.Add(Drv("Intel(R) Thunderbolt(TM) 4 Controller", "PCI\\VEN_8086&DEV_A73E&SUBSYS_0BDA1028&REV_01", "1.40.998.0", "Intel Corporation"));
            d.Drivers.Add(Drv("Intel(R) RST VMD Controller", "PCI\\VEN_8086&DEV_A77F&SUBSYS_0BDA1028&REV_01", "19.0.0.1000", "Intel Corporation"));
            d.Drivers.Add(Drv("Intel(R) Serial IO I2C Host Controller", "PCI\\VEN_8086&DEV_51E8&SUBSYS_0BDA1028&REV_01", "30.100.1.1", "Intel Corporation"));
            InstalledApp a = new InstalledApp();
            a.Name = "Dell Command | Update for Windows Universal";
            a.Version = "5.3.0";
            a.Publisher = "Dell Inc.";
            d.Apps.Add(a);
            return d;
        }

        static CatalogResult LoadModel(DeviceInfo dev)
        {
            return new DellCatalog().Load(dev, Source(), CancellationToken.None);
        }

        static CatalogUpdate Find(CatalogResult r, string id)
        {
            foreach (CatalogUpdate u in r.Updates) if (u.Id == id) return u;
            return null;
        }

        static UpdateFinding Of(List<UpdateFinding> l, string id)
        {
            foreach (UpdateFinding f in l) if (f.Update.Id == id) return f;
            throw new Exception("No finding for " + id);
        }

        static void Check(bool ok, string message) { if (!ok) throw new Exception(message); }

        static void Eq(object expected, object actual, string what)
        {
            if (!object.Equals(expected, actual)) throw new Exception(what + ": expected <" + expected + "> but was <" + actual + ">");
        }

        // ---- manifests built in the test ----

        static string Manifest(string comps)
        {
            return "<?xml version=\"1.0\"?><Manifest baseLocation=\"downloads.dell.com\" version=\"1.0\">" + comps + "</Manifest>";
        }

        static string Comp(string id, string type, string name, string vv, string inner)
        {
            return "<SoftwareComponent releaseID=\"" + id + "\" path=\"FOLDER1/1/" + id + ".EXE\" dellVersion=\"A01\" vendorVersion=\"" + vv + "\" dateTime=\"2026-03-12T07:00:00+00:00\" size=\"100\" hashMD5=\"0123456789ABCDEF0123456789ABCDEF\" packageType=\"LW64\">"
                + "<Name><Display lang=\"en\"><![CDATA[" + name + "]]></Display></Name><ComponentType value=\"" + type + "\"/>"
                + "<SupportedSystems><Brand key=\"3\"><Model systemID=\"0BDA\"/></Brand></SupportedSystems>"
                + "<SupportedOperatingSystems><OperatingSystem osCode=\"W11P4\" osArch=\"x64\"/></SupportedOperatingSystems>"
                + inner + "</SoftwareComponent>";
        }

        static CatalogResult FromXml(string xml)
        {
            FakeSource s = new FakeSource();
            s.Files[Idx] = Fx("CatalogIndexPC.xml");
            s.Files[Model] = xml;
            return new DellCatalog().Load(Device(), s, CancellationToken.None);
        }

        // ---- load ----

        public static void TestSupports()
        {
            DellCatalog c = new DellCatalog();
            Check(c.Supports(Device()), "Dell with a SKU");
            DeviceInfo d = Device(); d.SystemId = "0bda";
            Check(c.Supports(d), "lower case SKU");
            d = Device(); d.SystemId = "";
            Check(!c.Supports(d), "no SKU");
            d = Device(); d.Vendor = Vendor.HP;
            Check(!c.Supports(d), "not Dell");
            d = Device(); d.SystemId = "0BDA1234567";
            Check(c.Supports(d), "a longer SKU is used as it is");
            Check(!c.Supports(null), "null device");
            Eq(Vendor.Dell, c.Vendor, "vendor");
        }

        public static void TestIndexLookupFindsModelCatalog()
        {
            FakeSource s = Source();
            CatalogResult r = new DellCatalog().Load(Device(), s, CancellationToken.None);
            Eq(Idx, s.Requested[0], "first request");
            Eq(Model, s.Requested[1], "second request");
            Eq(2, s.Requested.Count, "no fallback needed");
            Eq(Model, r.SourceUrl, "source url");
            Eq("26.03.01", r.CatalogVersion, "catalog version");
            Check(r.SignatureChecked, "signature checked");
            Check(s.Signed[0] && s.Signed[1], "both cabs asked with signature check");
            Eq(Vendor.Dell, r.Vendor, "result vendor");
        }

        public static void TestIndexLookupIsCaseInsensitiveAndFindsSecondModel()
        {
            DeviceInfo d = Device(); d.SystemId = "0bda";
            FakeSource s = Source();
            new DellCatalog().Load(d, s, CancellationToken.None);
            Eq(Model, s.Requested[1], "lower case id");
            d.SystemId = "0BDB";
            s = Source();
            new DellCatalog().Load(d, s, CancellationToken.None);
            Eq(Model, s.Requested[1], "second model of the same group");
        }

        public static void TestFallbackWhenIndexHasNoEntry()
        {
            DeviceInfo d = Device(); d.SystemId = "0C99";
            FakeSource s = Source();
            CatalogResult r = new DellCatalog().Load(d, s, CancellationToken.None);
            Eq(Big, s.Requested[s.Requested.Count - 1], "big catalog");
            Eq(1, r.Updates.Count, "one update for 0C99");
            Eq("N99B1", r.Updates[0].Id, "the Precision BIOS");
            Check(r.Warnings.Count > 0 && r.Warnings[0].Contains("0C99"), "warning names the id");
        }

        public static void TestFallbackWhenIndexFails()
        {
            FakeSource s = Source();
            s.Files.Remove(Idx);
            CatalogResult r = new DellCatalog().Load(Device(), s, CancellationToken.None);
            Eq(Big, r.SourceUrl, "source url");
            Eq(2, r.Updates.Count, "BIOS and audio only");
            Check(Find(r, "7K3NP") != null && Find(r, "RA7M1") != null, "the 0BDA items");
            Check(Find(r, "OT0Z0") == null, "no item of another model");
            Check(r.Warnings.Count > 0, "a warning");
        }

        public static void TestFallbackWhenModelCatalogFails()
        {
            FakeSource s = Source();
            s.Files.Remove(Model);
            CatalogResult r = new DellCatalog().Load(Device(), s, CancellationToken.None);
            Eq(Big, r.SourceUrl, "falls back");
            Eq(2, r.Updates.Count, "updates");
        }

        public static void TestNothingLoadsThrows()
        {
            FakeSource s = new FakeSource();
            try { new DellCatalog().Load(Device(), s, CancellationToken.None); }
            catch (InvalidOperationException) { return; }
            throw new Exception("Expected an exception when no catalog can be read");
        }

        public static void TestNoSystemIdGivesWarning()
        {
            DeviceInfo d = Device(); d.SystemId = null;
            CatalogResult r = new DellCatalog().Load(d, Source(), CancellationToken.None);
            Eq(0, r.Updates.Count, "no updates");
            Check(r.Warnings.Count == 1, "one warning");
        }

        public static void TestKindsAreMapped()
        {
            CatalogResult r = LoadModel(Device());
            Eq(UpdateKind.Bios, Find(r, "7K3NP").Kind, "BIOS");
            Eq(UpdateKind.Driver, Find(r, "GX9R2").Kind, "driver");
            Eq(UpdateKind.Firmware, Find(r, "TP2N5").Kind, "firmware");
            Eq(UpdateKind.Software, Find(r, "DC5T7").Kind, "application");
            Eq(UpdateKind.Dock, Find(r, "WD7D4").Kind, "dock");
            Eq(UpdateKind.Software, DellCatalog.MapKind("UTIL", null), "UTIL");
            Eq(UpdateKind.Other, DellCatalog.MapKind("SSTO", "Something"), "unknown type");
            Eq(UpdateKind.Driver, DellCatalog.MapKind(null, "Driver"), "type from text");
        }

        public static void TestOtherModelAndSupersededAreLeftOut()
        {
            CatalogResult r = LoadModel(Device());
            Check(Find(r, "OT0Z0") == null, "other model");
            Eq(12, r.Updates.Count, "update count");
        }

        public static void TestDedupeKeepsNewestInFamily()
        {
            CatalogResult r = LoadModel(Device());
            Check(Find(r, "RA7M1") != null, "newest audio kept");
            Check(Find(r, "RA3K8") == null, "superseded audio dropped");
            Eq("6.0.9650.1", Find(r, "RA7M1").CompareVersion, "version");
        }

        public static void TestDedupeDoesNotMixWindowsVersionsOrArchitectures()
        {
            string a = Comp("AAA11", "DRVR", "Test Driver", "2.0.0.0", "<SupportedDevices><Device componentID=\"C1\"><PCIInfo vendorID=\"8086\" deviceID=\"1111\"/></Device></SupportedDevices>");
            string b = Comp("BBB22", "DRVR", "Test Driver", "1.0.0.0", "<SupportedDevices><Device componentID=\"C1\"><PCIInfo vendorID=\"8086\" deviceID=\"1111\"/></Device></SupportedDevices>").Replace("W11P4", "WT64A");
            string c = Comp("CCC33", "DRVR", "Test Driver", "1.0.0.0", "<SupportedDevices><Device componentID=\"C1\"><PCIInfo vendorID=\"8086\" deviceID=\"1111\"/></Device></SupportedDevices>").Replace("W11P4", "W11A64").Replace("\"x64\"", "\"arm64\"");
            string d = Comp("DDD44", "DRVR", "Test Driver", "1.5.0.0", "<SupportedDevices><Device componentID=\"C1\"><PCIInfo vendorID=\"8086\" deviceID=\"1111\"/></Device></SupportedDevices>");
            CatalogResult r = FromXml(Manifest(a + b + c + d));
            Check(Find(r, "AAA11") != null, "newest for Windows 11 x64");
            Check(Find(r, "DDD44") == null, "older for the same Windows is dropped");
            Check(Find(r, "BBB22") != null, "Windows 10 one stays");
            Check(Find(r, "CCC33") != null, "ARM one stays");
        }

        public static void TestInstallerFollowsArchitectureWhenBothPackageTypesExist()
        {
            CatalogResult r = LoadModel(Device());
            CatalogUpdate g = Find(r, "GX9R2");
            Check(g.DownloadUrl.Contains("_WIN_31.0.101.5186"), "64-bit installer: " + g.DownloadUrl);
            Eq("LW64", g.Extra["PackageType"], "package type");
            DeviceInfo x86 = Device(); x86.Is64BitOs = false; x86.OsArchitecture = "x86";
            CatalogUpdate g2 = Find(LoadModel(x86), "GX9R2");
            Check(g2.DownloadUrl.Contains("WIN32"), "32-bit installer: " + g2.DownloadUrl);
        }

        public static void TestMalformedEntriesAreSkippedWithWarning()
        {
            CatalogResult r = LoadModel(Device());
            Check(Find(r, "BAD01") == null && Find(r, "BAD02") == null, "bad entries not listed");
            int n = 0;
            foreach (string w in r.Warnings) if (w.Contains("BAD01") || w.Contains("BAD02")) n++;
            Eq(2, n, "a warning per bad entry");
            Check(Find(r, "7K3NP") != null && Find(r, "NC1X1") != null, "entries after them still read");
        }

        public static void TestBrokenXmlKeepsWhatWasRead()
        {
            string good = Comp("GOOD1", "DRVR", "Good Driver", "1.0.0.0", "<SupportedDevices><Device componentID=\"G\"><PCIInfo vendorID=\"8086\" deviceID=\"2222\"/></Device></SupportedDevices>");
            CatalogResult r = FromXml("<Manifest baseLocation=\"downloads.dell.com\" version=\"9\">" + good + "<SoftwareComponent releaseID=\"X\"><Name>");
            Check(Find(r, "GOOD1") != null, "first entry kept");
            Check(r.Warnings.Count > 0, "warning");
        }

        public static void TestEntryWithoutAnyHashOrBadPathIsSkipped()
        {
            string noPath = Comp("NP1", "DRVR", "No Path", "1.0", "").Replace("path=\"FOLDER1/1/NP1.EXE\"", "path=\"\"");
            string evil = Comp("EV1", "DRVR", "Evil Path", "1.0", "").Replace("FOLDER1/1/EV1.EXE", "../../evil.exe");
            string scheme = Comp("EV2", "DRVR", "Scheme Path", "1.0", "").Replace("FOLDER1/1/EV2.EXE", "http://evil.example/x.exe");
            string noHash = Comp("NH1", "DRVR", "No Hash", "1.0", "").Replace("0123456789ABCDEF0123456789ABCDEF", "xyz");
            CatalogResult r = FromXml(Manifest(noPath + evil + scheme + noHash));
            Eq(0, r.Updates.Count, "none usable");
        }

        // ---- fields ----

        public static void TestHashesAreUpperCaseAndKept()
        {
            CatalogUpdate b = Find(LoadModel(Device()), "7K3NP");
            Eq("A1B2C3D4A1B2C3D4A1B2C3D4A1B2C3D4A1B2C3D4A1B2C3D4A1B2C3D4A1B2C3D4", b.Sha256, "SHA256");
            Eq("0123456789ABCDEF0123456789ABCDEF", b.Md5, "MD5 upper case");
            Eq(33554432L, b.Size, "size");
            Eq("Latitude_7X40_1.17.1.EXE", b.FileName, "file name");
        }

        public static void TestUrlsAreBuiltFromBaseLocation()
        {
            CatalogUpdate b = Find(LoadModel(Device()), "7K3NP");
            Eq("https://downloads.dell.com/FOLDER11800001M/1/Latitude_7X40_1.17.1.EXE", b.DownloadUrl, "download url");
            Check(b.ReleaseNotesUrl.StartsWith("https://www.dell.com/"), "release notes url");
        }

        public static void TestMirrorBaseUrlReplacesTheDellSite()
        {
            FakeSource s = new FakeSource();
            string mirror = "https://mirror.corp.example/dell";
            s.Files[mirror + "/catalog/CatalogIndexPC.cab"] = Fx("CatalogIndexPC.xml");
            s.Files[mirror + "/catalog/FOLDER11800099M/1/Latitude_7440_0BDA_Win.cab"] = Fx("Latitude_7440_0BDA.xml");
            DellCatalog c = new DellCatalog();
            c.BaseUrl = mirror + "/";
            Eq(mirror, c.BaseUrl, "trailing slash removed");
            CatalogResult r = c.Load(Device(), s, CancellationToken.None);
            Eq("https://mirror.corp.example/dell/FOLDER11800001M/1/Latitude_7X40_1.17.1.EXE", Find(r, "7K3NP").DownloadUrl, "mirror download url");
            Check(s.Requested[0].StartsWith(mirror), "index from the mirror");
            c.BaseUrl = "";
            Eq(DellCatalog.DefaultBaseUrl, c.BaseUrl, "default again");
        }

        public static void TestHttpBaseUrlIsRefused()
        {
            DellCatalog c = new DellCatalog();
            c.BaseUrl = "http://mirror.corp.example";
            try { c.Load(Device(), Source(), CancellationToken.None); }
            catch (InvalidOperationException) { return; }
            throw new Exception("http must be refused");
        }

        public static void TestForeignBaseLocationInCatalogIsIgnored()
        {
            string xml = Manifest(Comp("FX1", "DRVR", "Driver", "1.0.0.0", "<SupportedDevices><Device componentID=\"F\"><PCIInfo vendorID=\"8086\" deviceID=\"3333\"/></Device></SupportedDevices>"))
                .Replace("baseLocation=\"downloads.dell.com\"", "baseLocation=\"evil.example.net\"");
            CatalogResult r = FromXml(xml);
            Check(Find(r, "FX1").DownloadUrl.StartsWith("https://downloads.dell.com/"), "uses the configured site: " + Find(r, "FX1").DownloadUrl);
        }

        public static void TestHardwareIdsFromPciAndPnp()
        {
            CatalogResult r = LoadModel(Device());
            CatalogUpdate w = Find(r, "WF4Q6");
            Eq(1, w.HardwareIds.Count, "one id");
            Eq("PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086", w.HardwareIds[0], "PCI id with sub system");
            CatalogUpdate rs = Find(r, "RS1V9");
            Eq("PCI\\VEN_8086&DEV_A77F", rs.HardwareIds[0], "PCI id without sub system");
            Eq("ACPI\\NTC0702", Find(r, "TP2N5").HardwareIds[0], "PnP id");
            Eq("HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257&SUBSYS_10280BDA", Find(r, "RA7M1").HardwareIds[0], "HD audio id");
            Eq(0, Find(r, "DC5T7").HardwareIds.Count, "app has none");
        }

        public static void TestSeverityMapping()
        {
            Eq(Severity.Critical, DellCatalog.MapSeverity("Urgent", null), "Urgent");
            Eq(Severity.Recommended, DellCatalog.MapSeverity("Recommended", "2"), "text wins over number");
            Eq(Severity.Optional, DellCatalog.MapSeverity("Optional", null), "Optional");
            Eq(Severity.Recommended, DellCatalog.MapSeverity(null, "0"), "0");
            Eq(Severity.Critical, DellCatalog.MapSeverity(null, "1"), "1");
            Eq(Severity.Optional, DellCatalog.MapSeverity(null, "2"), "2");
            Eq(Severity.Unknown, DellCatalog.MapSeverity(null, null), "none");
            CatalogResult r = LoadModel(Device());
            Eq(Severity.Critical, Find(r, "7K3NP").Severity, "BIOS urgent");
            Eq(Severity.Recommended, Find(r, "GX9R2").Severity, "recommended");
            Eq(Severity.Optional, Find(r, "SI2B6").Severity, "optional");
            Eq(Severity.Recommended, Find(r, "NC1X1").Severity, "number only");
        }

        public static void TestInstallDataFollowsDellPackages()
        {
            CatalogResult r = LoadModel(Device());
            CatalogUpdate b = Find(r, "7K3NP");
            Eq("%FILE% /s /l=\"%LOG%\"", b.InstallCommand, "command");
            Eq("/p=%PASSWORD%", b.PasswordArgument, "password argument");
            Eq(RebootBehavior.Required, b.Reboot, "BIOS reboot");
            Check(b.RebootRequired, "reboot required");
            Check(!b.InstallCommand.Contains("/r"), "no /r");
            Check(b.SuccessCodes.Count == 1 && b.SuccessCodes[0] == 0, "success");
            Check(b.RebootCodes.Count == 1 && b.RebootCodes[0] == 2, "reboot code");
            Check(b.NotApplicableCodes.Contains(3) && b.NotApplicableCodes.Contains(4) && b.NotApplicableCodes.Contains(5), "not applicable codes");
            for (int i = 0; i <= 7; i++) Check(b.ExitCodeText.ContainsKey(i), "text for " + i);
            Eq("6", b.Extra["StopAfterCode"], "stop after");
            CatalogUpdate g = Find(r, "GX9R2");
            Check(g.PasswordArgument == null, "no password for drivers");
            Eq(RebootBehavior.None, g.Reboot, "driver reboot");
            Eq(Vendor.Dell, g.Vendor, "vendor");
            Eq("A12", g.Extra["DellVersion"], "dell version kept");
            Eq("31.0.101.5186", g.Version, "display version");
        }

        public static void TestArchitectureAndOsListAreRecorded()
        {
            CatalogResult r = LoadModel(Device());
            Eq("arm64", Find(r, "QC6W4").Architecture, "ARM");
            Eq("x64", Find(r, "7K3NP").Architecture, "x64");
            Eq("10:x64,11:x64", Find(r, "7K3NP").Extra["OsList"], "BIOS os list");
            Eq("10:x64", Find(r, "RS1V9").Extra["OsList"], "Windows 10 only");
        }

        // ---- evaluate ----

        static List<UpdateFinding> EvalFull(DeviceInfo d)
        {
            DellCatalog c = new DellCatalog();
            return c.Evaluate(d, c.Load(d, Source(), CancellationToken.None), null);
        }

        public static void TestEvaluateFullModelCatalog()
        {
            List<UpdateFinding> l = EvalFull(Device());
            Eq(12, l.Count, "one finding per update");
            Eq(UpdateState.Available, Of(l, "7K3NP").State, "BIOS");
            Eq(UpdateState.Available, Of(l, "GX9R2").State, "graphics");
            Eq(UpdateState.Available, Of(l, "RA7M1").State, "audio");
            Eq(UpdateState.Available, Of(l, "WF4Q6").State, "wifi");
            Eq(UpdateState.Unknown, Of(l, "TP2N5").State, "TPM is Windows' own driver");
            Eq(UpdateState.Available, Of(l, "TB8J3").State, "thunderbolt");
            Eq(UpdateState.Available, Of(l, "DC5T7").State, "Dell Command Update");
            Eq(UpdateState.NotApplicable, Of(l, "QC6W4").State, "ARM only");
            Eq(UpdateState.NotApplicable, Of(l, "RS1V9").State, "Windows 10 only");
            Eq(UpdateState.Available, Of(l, "SI2B6").State, "optional driver");
            Eq(UpdateState.NotApplicable, Of(l, "WD7D4").State, "no dock");
            Eq(UpdateState.NotApplicable, Of(l, "NC1X1").State, "app not installed");
        }

        public static void TestSelectedFollowsSeverity()
        {
            List<UpdateFinding> l = EvalFull(Device());
            Check(Of(l, "7K3NP").Selected, "critical BIOS selected");
            Check(Of(l, "GX9R2").Selected, "recommended driver selected");
            Check(!Of(l, "SI2B6").Selected, "optional driver not selected");
            Check(!Of(l, "TP2N5").Selected, "unknown not selected");
            Check(!Of(l, "QC6W4").Selected, "not applicable not selected");
        }

        public static void TestReasonsAreInPlainWords()
        {
            List<UpdateFinding> l = EvalFull(Device());
            Eq("Installed 31.0.101.4502. This is 31.0.101.5186 from 10 Mar 2026.", Of(l, "GX9R2").Reason, "graphics reason");
            Eq("Installed 1.15.0. This is 1.17.1 from 12 Mar 2026.", Of(l, "7K3NP").Reason, "BIOS reason");
            Eq("This PC has no matching device.", EvalOne(Syn(UpdateKind.Driver, "6.0", "PCI\\VEN_1&DEV_2"), Device()).Reason, "no device reason");
            Check(Of(l, "RS1V9").Reason.Contains("Windows 10"), "OS reason: " + Of(l, "RS1V9").Reason);
            Check(Of(l, "QC6W4").Reason.Contains("ARM64"), "arch reason: " + Of(l, "QC6W4").Reason);
            Check(Of(l, "NC1X1").Reason.Contains("already installed"), "app reason: " + Of(l, "NC1X1").Reason);
        }

        public static void TestWindows10DeviceGetsWindows10Items()
        {
            DeviceInfo w10 = Device(); w10.IsWindows11 = false; w10.OsBuild = 19045;
            List<UpdateFinding> l = EvalFull(w10);
            Eq(UpdateState.Available, Of(l, "GX9R2").State, "listed for both");
            Eq(UpdateState.Available, Of(l, "RS1V9").State, "Windows 10 item");
            Eq(UpdateState.NotApplicable, Of(l, "RA7M1").State, "Windows 11 only item");
            Check(Of(l, "RA7M1").Reason.Contains("Windows 11"), "reason: " + Of(l, "RA7M1").Reason);
        }

        public static void TestArm64DeviceGetsArmItemsOnly()
        {
            DeviceInfo arm = Device(); arm.OsArchitecture = "arm64";
            arm.Drivers.Add(Drv("Qualcomm(R) FastConnect(TM) 7800", "PCI\\VEN_17CB&DEV_1103&SUBSYS_010917CB&REV_01", "2.0.0.0", "Qualcomm"));
            List<UpdateFinding> l = EvalFull(arm);
            Eq(UpdateState.Available, Of(l, "QC6W4").State, "ARM item");
            Eq(UpdateState.NotApplicable, Of(l, "7K3NP").State, "x64 BIOS");
            Check(Of(l, "7K3NP").Reason.Contains("x64"), "reason: " + Of(l, "7K3NP").Reason);
        }

        public static void TestOtherModelUpdateInACachedCatalogIsNotApplicable()
        {
            CatalogUpdate u = Syn(UpdateKind.Bios, "9.9.9", null);
            u.Extra["SystemIds"] = "0C12";
            UpdateFinding f = EvalOne(u, Device());
            Eq(UpdateState.NotApplicable, f.State, "other model");
        }

        // A synthetic update, for the compare rules.
        static CatalogUpdate Syn(UpdateKind kind, string version, string hwId)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Dell;
            u.Id = "SYN01";
            u.Title = "Synthetic";
            u.Kind = kind;
            u.Version = version;
            u.CompareVersion = version;
            u.Severity = Severity.Recommended;
            u.Extra["OsList"] = "11:x64";
            if (hwId != null) u.HardwareIds.Add(hwId);
            return u;
        }

        static UpdateFinding EvalOne(CatalogUpdate u, DeviceInfo d)
        {
            CatalogResult r = new CatalogResult();
            r.Updates.Add(u);
            List<UpdateFinding> l = new DellCatalog().Evaluate(d, r, null);
            Eq(1, l.Count, "one finding");
            return l[0];
        }

        public static void TestBiosCompare()
        {
            DeviceInfo d = Device();
            Eq(UpdateState.Available, EvalOne(Syn(UpdateKind.Bios, "1.16.0", null), d).State, "newer");
            Eq(UpdateState.UpToDate, EvalOne(Syn(UpdateKind.Bios, "1.15.0", null), d).State, "same");
            Eq(UpdateState.UpToDate, EvalOne(Syn(UpdateKind.Bios, "1.14.2", null), d).State, "older");
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Bios, "A25", null), d).State, "different form");
            d.BiosVersion = null; d.BiosVersionRaw = null;
            UpdateFinding f = EvalOne(Syn(UpdateKind.Bios, "1.16.0", null), d);
            Eq(UpdateState.Unknown, f.State, "BIOS version not read");
            Check(f.Reason.Length > 0, "reason");
            d.BiosVersionRaw = "1.15.0";
            Eq(UpdateState.Available, EvalOne(Syn(UpdateKind.Bios, "1.16.0", null), d).State, "from the raw version");
            DeviceInfo old = Device(); old.BiosVersion = "A24";
            Eq(UpdateState.Available, EvalOne(Syn(UpdateKind.Bios, "A25", null), old).State, "older Dell letter versions");
        }

        public static void TestBiosSelectionRules()
        {
            DeviceInfo d = Device();
            CatalogUpdate u = Syn(UpdateKind.Bios, "1.16.0", null);
            u.Severity = Severity.Recommended;
            Check(EvalOne(u, d).Selected, "recommended BIOS");
            u.Severity = Severity.Critical;
            Check(EvalOne(u, d).Selected, "critical BIOS");
            u.Severity = Severity.Optional;
            Check(!EvalOne(u, d).Selected, "optional BIOS");
            u.Severity = Severity.Unknown;
            Check(!EvalOne(u, d).Selected, "BIOS with no severity");
            CatalogUpdate dr = Syn(UpdateKind.Driver, "99.0", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086");
            dr.Severity = Severity.Unknown;
            Check(EvalOne(dr, d).Selected, "driver with no severity is selected");
        }

        public static void TestDriverRankAndCompare()
        {
            DeviceInfo d = Device();
            UpdateFinding f = EvalOne(Syn(UpdateKind.Driver, "23.60.0.7", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086"), d);
            Eq(UpdateState.Available, f.State, "newer");
            Eq(3, f.MatchRank, "rank");
            Eq("22.250.1.2", f.InstalledVersion, "installed");
            Check(f.MatchedDriver != null && f.MatchedDriver.DeviceName.Contains("AX211"), "matched driver");
            Eq("PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086", f.MatchedHardwareId, "matched id");
            Eq(UpdateState.UpToDate, EvalOne(Syn(UpdateKind.Driver, "22.250.1.2", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086"), d).State, "same");
            Eq(UpdateState.UpToDate, EvalOne(Syn(UpdateKind.Driver, "22.0.0.1", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086"), d).State, "older");
            Eq(UpdateState.Available, EvalOne(Syn(UpdateKind.Driver, "23.60.0.7", "PCI\\VEN_8086&DEV_51F0"), d).State, "VEN&DEV is enough for a driver");
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Driver, "A12", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086"), d).State, "version of another form");
            Eq(UpdateState.NotApplicable, EvalOne(Syn(UpdateKind.Driver, "1.0", "PCI\\VEN_8086&DEV_9999"), d).State, "no device");
        }

        public static void TestCompatibleIdOnlyIsNotAMatch()
        {
            DeviceInfo d = Device();
            d.Drivers.Clear();
            InstalledDriver x = Drv("Generic", "PCI\\VEN_1111&DEV_2222", "1.0", "Acme");
            x.CompatibleIds.Add("PCI\\VEN_8086&DEV_51F0");
            d.Drivers.Add(x);
            Eq(UpdateState.NotApplicable, EvalOne(Syn(UpdateKind.Driver, "9.0", "PCI\\VEN_8086&DEV_51F0"), d).State, "rank 1 does not count");
        }

        public static void TestNoDeviceListGivesUnknownNotNotApplicable()
        {
            DeviceInfo d = Device(); d.Drivers.Clear();
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Driver, "9.0", "PCI\\VEN_8086&DEV_51F0"), d).State, "devices not read");
        }

        public static void TestDriverWithoutInstalledVersionIsUnknown()
        {
            DeviceInfo d = Device();
            d.Drivers[2].DriverVersion = null;
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Driver, "23.60.0.7", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086"), d).State, "no version");
        }

        public static void TestInboxDriverNeedsAnExactHardwareIdMatch()
        {
            DeviceInfo d = Device();
            d.Drivers.Add(Drv("Standard NVM Express Controller", "PCI\\VEN_144D&DEV_A80C&SUBSYS_A801144D&REV_00", "10.0.26100.1", "Microsoft"));
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Driver, "99.0.0.1", "PCI\\VEN_144D&DEV_A80C"), d).State, "VEN&DEV only: unknown");
            UpdateFinding f = EvalOne(Syn(UpdateKind.Driver, "99.0.0.1", "PCI\\VEN_144D&DEV_A80C&SUBSYS_A801144D"), d);
            Eq(UpdateState.Available, f.State, "Dell names that exact device");
            Check(f.Reason.Contains("own driver"), "reason says so: " + f.Reason);
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Driver, "6.0.0.1", "PCI\\VEN_144D&DEV_A80C&SUBSYS_A801144D"), d).State, "not newer than the inbox one: unknown, not up to date");
        }

        public static void TestFirmwareNeedsSubsystemMatch()
        {
            DeviceInfo d = Device();
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Firmware, "1.41.1054.0", "PCI\\VEN_8086&DEV_A73E"), d).State, "firmware with VEN&DEV only");
            Eq(UpdateState.Available, EvalOne(Syn(UpdateKind.Firmware, "1.41.1054.0", "PCI\\VEN_8086&DEV_A73E&SUBSYS_0BDA1028"), d).State, "firmware with SUBSYS");
        }

        public static void TestUpdateWithoutIdsIsUnknown()
        {
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Driver, "1.0", null), Device()).State, "driver");
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Other, "1.0", null), Device()).State, "other");
            Eq(UpdateState.Unknown, EvalOne(Syn(UpdateKind.Dock, "1.0", null), Device()).State, "dock");
        }

        public static void TestAppMatchByName()
        {
            DeviceInfo d = Device();
            CatalogUpdate u = Syn(UpdateKind.Software, "5.4.0", null);
            u.Title = "Dell Command | Update for Windows Universal";
            UpdateFinding f = EvalOne(u, d);
            Eq(UpdateState.Available, f.State, "older app");
            Eq("5.3.0", f.InstalledVersion, "installed");
            d.Apps[0].Version = "5.4.0";
            Eq(UpdateState.UpToDate, EvalOne(u, d).State, "same");
            d.Apps[0].Name = "Dell Command | Update";
            Eq(UpdateState.UpToDate, EvalOne(u, d).State, "shorter app name");
            d.Apps[0].Name = "Dell Command | Configure";
            f = EvalOne(u, d);
            Eq(UpdateState.NotApplicable, f.State, "another app");
            Check(f.Reason.Contains("only software that is already installed"), "reason: " + f.Reason);
            d.Apps.Clear();
            Eq(UpdateState.NotApplicable, EvalOne(u, d).State, "no apps");
            InstalledApp a = new InstalledApp(); a.Name = "Dell Optimizer"; a.Version = "";
            d.Apps.Add(a);
            u.Title = "Dell Optimizer";
            Eq(UpdateState.Unknown, EvalOne(u, d).State, "installed without a version");
            a.Version = "Beta";
            Eq(UpdateState.Unknown, EvalOne(u, d).State, "version of another form");
            DeviceInfo e = Device();
            e.Apps[0].Name = "Dell SupportAssist OS Recovery";
            u.Title = "Dell SupportAssist";
            Eq(UpdateState.NotApplicable, EvalOne(u, e).State, "a longer name is another app");
        }

        public static void TestEvaluateIgnoresOtherVendors()
        {
            DeviceInfo d = Device(); d.Vendor = Vendor.Lenovo;
            CatalogResult r = new CatalogResult(); r.Updates.Add(Syn(UpdateKind.Bios, "9.9.9", null));
            Eq(0, new DellCatalog().Evaluate(d, r, null).Count, "not Dell");
            Eq(0, new DellCatalog().Evaluate(Device(), null, null).Count, "no catalog");
        }

        // ---- driver packs ----

        public static void TestDriverPackCatalogParsing()
        {
            List<string> warnings = new List<string>();
            List<DriverPackInfo> l = DellDriverPacks.Load(Source(), null, CancellationToken.None, warnings);
            // 7440 win11, 7440 win10, 7440 winpe, 5450 win11 x64 and arm64.
            Eq(5, l.Count, "pack count");
            DriverPackInfo p = l[0];
            Eq(Vendor.Dell, p.Vendor, "vendor");
            Eq("Latitude 7440 / Latitude 7640", p.Model, "model");
            Check(p.SystemIds.Contains("0BDA") && p.SystemIds.Contains("0BDB"), "system ids");
            Eq("Windows 11", p.Os, "os");
            Eq("x64", p.Arch, "arch");
            Eq("A05", p.Version, "version");
            Eq(new DateTime(2026, 3, 1), p.ReleaseDate, "date");
            Eq("https://downloads.dell.com/FOLDER11800300M/1/Latitude-7440-7640-Win11-A05-ABCDE.cab", p.Url, "url");
            Eq("Latitude-7440-7640-Win11-A05-ABCDE.cab", p.FileName, "file name");
            Eq(1450000000L, p.Size, "size");
            Eq(64, p.Sha256.Length, "sha256");
            Eq(32, p.Md5.Length, "md5");
            Check(p.Sha256 == p.Sha256.ToUpperInvariant(), "upper case");
            Eq("Win", p.PackType, "pack type");
            Eq("Windows 10", l[1].Os, "second pack is Windows 10");
            Eq("WinPE", l[2].Os, "WinPE pack");
            Eq("WinPE", l[2].PackType, "pack type winpe");
            Eq("x64", l[3].Arch, "5450 x64");
            Eq("arm64", l[4].Arch, "5450 arm64");
            Check(l[3].ExtractCommand == "%FILE% /s /e=\"%DIR%\"", "exe pack extract command: " + l[3].ExtractCommand);
            Check(p.ExtractCommand.Contains("expand.exe"), "cab pack extract command: " + p.ExtractCommand);
            Eq(1, warnings.Count, "the broken entry is reported");
            Check(warnings[0].Contains("BADPK"), "warning names it");
        }

        public static void TestDriverPackMirrorUrl()
        {
            List<DriverPackInfo> l = DellDriverPacks.Parse(Fx("DriverPackCatalog.xml"), "https://mirror.corp.example/dell/", null);
            Eq("https://mirror.corp.example/dell/FOLDER11800300M/1/Latitude-7440-7640-Win11-A05-ABCDE.cab", l[0].Url, "mirror url");
        }

        public static void TestDriverPackBrokenXmlKeepsWhatWasRead()
        {
            string xml = Fx("DriverPackCatalog.xml");
            xml = xml.Substring(0, xml.IndexOf("</DriverPackage>", xml.IndexOf("Win10")) + 20) + "<DriverPackage path=";
            List<string> w = new List<string>();
            List<DriverPackInfo> l = DellDriverPacks.Parse(xml, null, w);
            Check(l.Count >= 2, "first packs kept");
            Check(w.Count > 0, "warning");
        }
    }
}
