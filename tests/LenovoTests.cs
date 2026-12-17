namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The Lenovo engine against the fixtures in tests/fixtures/lenovo/ and small XML written in the tests.
    public static class LenovoTests
    {
        const string Cat = "https://download.lenovo.com/catalog/";
        const string Pcc = "https://download.lenovo.com/pccbbs/mobiles/";

        // ---------- helpers ----------

        static void Fail(string what) { throw new Exception(what); }
        static void Is(bool ok, string what) { if (!ok) Fail(what); }
        static void Eq(object expected, object actual, string what)
        {
            if (!Equals(expected, actual)) Fail(what + ": expected " + (expected ?? "null") + ", got " + (actual ?? "null"));
        }
        static void Has(string text, string part, string what)
        {
            if (text == null || text.IndexOf(part, StringComparison.Ordinal) < 0) Fail(what + ": '" + part + "' not in '" + (text ?? "null") + "'");
        }

        static string FixturePath(string name)
        {
            string asm = Path.GetDirectoryName(typeof(LenovoTests).Assembly.Location);
            string[] roots = { ".", "..", asm, Path.Combine(asm, "..") };
            foreach (string r in roots)
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(r, "tests"), "fixtures"), "lenovo"), name);
                if (File.Exists(p)) return p;
            }
            throw new FileNotFoundException("Fixture not found: " + name);
        }

        static string Fixture(string name) { return File.ReadAllText(FixturePath(name), Encoding.UTF8); }

        sealed class FakeSource : ICatalogSource
        {
            public Dictionary<string, string> Texts = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Requests = new List<string>();
            public bool LastFromCache { get; set; }
            public bool LastSignatureChecked { get; set; }

            public string GetText(string url, CancellationToken cancel)
            {
                Requests.Add(url);
                string t;
                if (!Texts.TryGetValue(url, out t)) throw new FileNotFoundException("404 " + url);
                return t;
            }

            public string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel)
            {
                throw new NotSupportedException();
            }
        }

        // The fixture folder as a vendor site: catalogs under /catalog/, package XML under /pccbbs/mobiles/.
        static FakeSource Site(bool win11Catalog)
        {
            FakeSource s = new FakeSource();
            foreach (string f in Directory.GetFiles(Path.GetDirectoryName(FixturePath("21HD_Win11.xml")), "*.xml"))
            {
                string n = Path.GetFileName(f);
                string t = File.ReadAllText(f, Encoding.UTF8);
                if (n.StartsWith("21HD_")) { if (n == "21HD_Win11.xml" && !win11Catalog) continue; s.Texts[Cat + n] = t; }
                else if (n.EndsWith("_2_.xml")) s.Texts[Pcc + n] = t;
            }
            return s;
        }

        sealed class FakeProbe : IDeviceProbe
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string> Values = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Keys = new List<string>();

            public bool FileExists(string path) { return Files.ContainsKey(path); }
            public string FileVersion(string path) { string v; return Files.TryGetValue(path, out v) && v.Length > 0 ? v : null; }
            public string RegistryValue(string key, string name, bool view64)
            {
                string v;
                return Values.TryGetValue((view64 ? "64|" : "32|") + key + "|" + name, out v) ? v : null;
            }
            public bool RegistryKeyExists(string key, bool view64) { return Keys.Contains((view64 ? "64|" : "32|") + key); }
        }

        static void AddDriver(DeviceInfo d, string name, string version, string date, params string[] ids)
        {
            InstalledDriver x = new InstalledDriver();
            x.DeviceName = name;
            x.DriverVersion = version;
            x.DriverDate = date == null ? (DateTime?)null : Versions.ParseDate(date);
            x.HardwareIds.AddRange(ids);
            d.Drivers.Add(x);
        }

        static DeviceInfo Dev()
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Lenovo;
            d.Manufacturer = "LENOVO";
            d.Model = "21HD00AUMX";
            d.SystemId = "21HD";
            d.BiosVersionRaw = "N3QET43W (1.43 )";
            d.BiosVersion = "1.43";
            d.EcVersion = "1.24";
            d.OsBuild = 26100;
            d.IsWindows11 = true;
            d.OsCaption = "Microsoft Windows 11 Pro";
            d.OsLanguage = "en-US";
            d.OsArchitecture = "x64";
            AddDriver(d, "Intel(R) UHD Graphics", "31.0.101.4502", "2025-01-10",
                "PCI\\VEN_8086&DEV_46A6&SUBSYS_22F217AA&REV_0C", "PCI\\VEN_8086&DEV_46A6&SUBSYS_22F217AA", "PCI\\VEN_8086&DEV_46A6");
            AddDriver(d, "Realtek Audio", "6.0.9500.1", "2025-06-01",
                "HDAUDIO\\FUNC_01&VEN_10EC&DEV_0287&SUBSYS_17AA22F2&REV_1001", "HDAUDIO\\FUNC_01&VEN_10EC&DEV_0287&SUBSYS_17AA22F2", "HDAUDIO\\FUNC_01&VEN_10EC&DEV_0287");
            AddDriver(d, "Intel(R) Wi-Fi 6E AX211", "23.80.0.5", "2026-01-15", "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086&REV_01", "PCI\\VEN_8086&DEV_51F0");
            AddDriver(d, "Intel Thunderbolt Controller", "1.0.2.5", "2025-05-05", "PCI\\VEN_8086&DEV_466D&SUBSYS_22F217AA&REV_01", "PCI\\VEN_8086&DEV_466D");
            return d;
        }

        static CatalogResult LoadFixture(DeviceInfo d)
        {
            return new LenovoCatalog().Load(d, Site(true), CancellationToken.None);
        }

        static CatalogUpdate Find(CatalogResult r, string id)
        {
            foreach (CatalogUpdate u in r.Updates) if (u.Id == id) return u;
            throw new Exception("No update " + id);
        }

        static UpdateFinding FindF(List<UpdateFinding> l, string id)
        {
            foreach (UpdateFinding f in l) if (f.Update.Id == id) return f;
            throw new Exception("No finding " + id);
        }

        static CatalogUpdate Pkg(string inner)
        {
            return Pkg(inner, "Audio");
        }

        static CatalogUpdate Pkg(string inner, string category)
        {
            List<string> w = new List<string>();
            CatalogUpdate u = LenovoCatalog.ParsePackage("<Package id=\"t1\" version=\"1.0\"><Title><Desc id=\"EN\">Test</Desc></Title><Version>1.0</Version><ReleaseDate>2026-01-02</ReleaseDate><Severity type=\"2\"/>"
                + inner + "</Package>", Pcc + "t1_2_.xml", category, w);
            if (u == null) throw new Exception("Not parsed: " + string.Join(" / ", w.ToArray()));
            return u;
        }

        static RuleValue Rule(string xml, DeviceInfo d, IDeviceProbe p)
        {
            return LenovoRules.Evaluate(xml, d, p).Value;
        }

        static RuleValue Rule(string xml) { return Rule(xml, Dev(), new FakeProbe()); }

        // ---------- supports ----------

        public static void TestSupports()
        {
            LenovoCatalog c = new LenovoCatalog();
            Is(c.Supports(Dev()), "Lenovo with machine type");
            DeviceInfo d = Dev(); d.Vendor = Vendor.Dell;
            Is(!c.Supports(d), "Dell is not supported");
            d = Dev(); d.SystemId = null;
            Is(!c.Supports(d), "no machine type");
            d = Dev(); d.SystemId = "21H";
            Is(!c.Supports(d), "machine type of 3 characters");
            Is(!c.Supports(null), "null device");
            Eq(Vendor.Lenovo, c.Vendor, "vendor");
        }

        // ---------- catalog ----------

        public static void TestCatalogLoadsAllPackages()
        {
            FakeSource s = Site(true);
            CatalogResult r = new LenovoCatalog().Load(Dev(), s, CancellationToken.None);
            Eq(Cat + "21HD_Win11.xml", r.SourceUrl, "source url");
            Eq(8, r.Updates.Count, "updates");
            Eq(Vendor.Lenovo, r.Vendor, "vendor");
            Eq(0, r.Warnings.Count, "warnings: " + string.Join("; ", r.Warnings.ToArray()));
            Eq(9, s.Requests.Count, "one catalog and eight packages");
            Is(!r.SignatureChecked, "no signature on Lenovo lists");

            CatalogUpdate bios = Find(r, "n3qet60w");
            Eq(UpdateKind.Bios, bios.Kind, "bios kind");
            Eq("BIOS UEFI", bios.Category, "category from the catalog");
            Eq("BIOS Update Utility (Windows 10/11) - ThinkPad T14 Gen 4", bios.Title, "English title");
            Eq("1.60", bios.Version, "version");
            Eq("1.60", bios.CompareVersion, "bios compare version");
            Eq(new DateTime(2026, 3, 12), bios.ReleaseDate.Value, "release date");
            Eq(Severity.Recommended, bios.Severity, "severity");
            Eq(RebootBehavior.Required, bios.Reboot, "reboot");
            Is(bios.RebootRequired, "reboot required");
            Eq(Pcc + "n3qet60w.exe", bios.DownloadUrl, "url is relative to the package xml");
            Eq("n3qet60w.exe", bios.FileName, "file name");
            Eq(16384000L, bios.Size, "size");
            Eq("2222222222222222222222222222222222222222222222222222222222222222", bios.Sha256, "sha256");
            Eq(null, bios.Md5, "no md5");
            Eq(Pcc + "n3qet60w.txt", bios.ReleaseNotesUrl, "readme is the release notes, not a download");
            Eq(0, bios.Files.Count, "readme is not an extra file");
            Eq(Pcc + "n3qet60w_2_.xml", bios.MetadataUrl, "metadata url");
            Is(bios.Extra.ContainsKey("DetectInstall") && bios.Extra["DetectInstall"].Contains("_Bios"), "detect rule kept");
            Is(bios.Extra.ContainsKey("Dependencies") && bios.Extra["Dependencies"].Contains("WIN11"), "dependencies kept");
            Is(!bios.Extra.ContainsKey("RunLast"), "bios does not run last by rule");
        }

        public static void TestCatalogChildAndAttributeForms()
        {
            FakeSource s = new FakeSource();
            s.Texts[Cat + "21HD_Win11.xml"] = "<packages>"
                + "<package><location>" + Pcc + "a_2_.xml</location><category>BIOS UEFI</category><checksum type=\"md5\">AA</checksum></package>"
                + "<package location=\"" + Pcc + "b_2_.xml\" category=\"Audio\" />"
                + "<PACKAGE><LOCATION>b_2_.xml</LOCATION><Category>Mouse</Category></PACKAGE>"
                + "<package><category>No location</category></package>"
                + "<package><location>ftp://download.lenovo.com/x.xml</location></package>"
                + "</packages>";
            string body = "<Package id=\"ID\"><Title><Desc id=\"EN\">T</Desc></Title><Version>1</Version><PackageType type=\"2\"/><Files><Installer><File><Name>x.exe</Name><CRC>00</CRC></File></Installer></Files></Package>";
            s.Texts[Pcc + "a_2_.xml"] = body.Replace("ID", "a");
            s.Texts[Pcc + "b_2_.xml"] = body.Replace("ID", "b");
            s.Texts[Cat + "b_2_.xml"] = body.Replace("ID", "c");
            CatalogResult r = new LenovoCatalog().Load(Dev(), s, CancellationToken.None);
            Eq(3, r.Updates.Count, "child form, attribute form, relative location");
            Eq("BIOS UEFI", Find(r, "a").Category, "category as child");
            Eq("Audio", Find(r, "b").Category, "category as attribute");
            Eq("Mouse", Find(r, "c").Category, "category in other case");
            Eq(Cat + "b_2_.xml", Find(r, "c").MetadataUrl, "relative location resolved against the catalog");
            int skips = 0;
            foreach (string w in r.Warnings) if (w.Contains("no usable https address")) skips++;
            Eq(2, skips, "entries without a usable address are warned about: " + string.Join("; ", r.Warnings.ToArray()));
        }

        public static void TestWin10Fallback()
        {
            FakeSource s = Site(false);
            CatalogResult r = new LenovoCatalog().Load(Dev(), s, CancellationToken.None);
            Eq(Cat + "21HD_Win10.xml", r.SourceUrl, "fell back to the Windows 10 list");
            Eq(2, r.Updates.Count, "packages of the Windows 10 list");
            Eq(Cat + "21HD_Win11.xml", s.Requests[0], "Windows 11 asked first");
            bool warned = false;
            foreach (string w in r.Warnings) if (w.Contains("Windows 11") && w.Contains("Windows 10")) warned = true;
            Is(warned, "a warning says that the Windows 10 list is used");
        }

        public static void TestWin10DeviceUsesWin10List()
        {
            FakeSource s = Site(true);
            DeviceInfo d = Dev(); d.IsWindows11 = false; d.OsBuild = 19045;
            CatalogResult r = new LenovoCatalog().Load(d, s, CancellationToken.None);
            Eq(Cat + "21HD_Win10.xml", r.SourceUrl, "Windows 10 PC gets the Windows 10 list");
            Eq(0, r.Warnings.Count, "no warning");
            Eq(Cat + "21HD_Win10.xml", s.Requests[0], "the Windows 11 list is not asked");
        }

        public static void TestNoListAtAll()
        {
            bool threw = false;
            try { new LenovoCatalog().Load(Dev(), new FakeSource(), CancellationToken.None); }
            catch (InvalidOperationException ex) { threw = true; Has(ex.Message, "21HD", "message names the machine type"); }
            Is(threw, "no list throws a clear error");
        }

        public static void TestMirrorAndLowerCaseType()
        {
            FakeSource s = new FakeSource();
            s.Texts["https://mirror.example.com/lenovo/21HD_Win11.xml"] = "<packages/>";
            DeviceInfo d = Dev(); d.SystemId = "21hd";
            CatalogResult r = new LenovoCatalog("https://mirror.example.com/lenovo/").Load(d, s, CancellationToken.None);
            Eq("https://mirror.example.com/lenovo/21HD_Win11.xml", r.SourceUrl, "mirror url");
            Eq(0, r.Updates.Count, "empty list is fine");
        }

        public static void TestOnePackageFailsOthersLoad()
        {
            FakeSource s = Site(true);
            s.Texts.Remove(Pcc + "n3pgp01w_2_.xml");
            s.Texts[Pcc + "n3paa12w_2_.xml"] = "<Package id=\"broken\"><Title>";
            CatalogResult r = new LenovoCatalog().Load(Dev(), s, CancellationToken.None);
            Eq(6, r.Updates.Count, "the two bad packages are skipped");
            Eq(2, r.Warnings.Count, "one warning each: " + string.Join("; ", r.Warnings.ToArray()));
            Has(string.Join(" ", r.Warnings.ToArray()), "n3pgp01w_2_.xml", "warning names the missing package");
            Has(string.Join(" ", r.Warnings.ToArray()), "n3paa12w_2_.xml", "warning names the broken package");
        }

        public static void TestCancelStopsLoading()
        {
            CancellationTokenSource cts = new CancellationTokenSource();
            cts.Cancel();
            bool threw = false;
            try { new LenovoCatalog().Load(Dev(), Site(true), cts.Token); }
            catch (OperationCanceledException) { threw = true; }
            Is(threw, "cancel before start");

            // Cancel while the packages load: the fake cancels after the third package.
            CancellationTokenSource c2 = new CancellationTokenSource();
            CancelAfter src = new CancelAfter(Site(true), c2, 4);
            threw = false;
            try { new LenovoCatalog().Load(Dev(), src, c2.Token); }
            catch (OperationCanceledException) { threw = true; }
            Is(threw, "cancel in the middle");
            Is(src.Requests.Count < 9, "loading stopped early, " + src.Requests.Count + " requests");
        }

        sealed class CancelAfter : ICatalogSource
        {
            readonly FakeSource inner; readonly CancellationTokenSource cts; readonly int n;
            public List<string> Requests = new List<string>();
            public CancelAfter(FakeSource f, CancellationTokenSource c, int after) { inner = f; cts = c; n = after; }
            public bool LastFromCache { get { return false; } }
            public bool LastSignatureChecked { get { return false; } }
            public string GetText(string url, CancellationToken cancel)
            {
                Requests.Add(url);
                if (Requests.Count == n) cts.Cancel();
                return inner.GetText(url, cancel);
            }
            public string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel) { throw new NotSupportedException(); }
        }

        // ---------- package parsing ----------

        public static void TestInstallCommands()
        {
            CatalogResult r = LoadFixture(Dev());
            CatalogUpdate bios = Find(r, "n3qet60w");
            Eq("%FILE% /VERYSILENT /DIR=%DIR% /EXTRACT=\"YES\"", bios.ExtractCommand, "extract command: file and PACKAGEPATH mapped");
            Eq("%DIR%\\winuptp.exe -s", bios.InstallCommand, "install command in the extracted folder");
            CollectionEq(new int[] { 0, 1, 3010 }, bios.SuccessCodes, "rc codes are success codes");
            Is(bios.RebootCodes.Contains(3010) && bios.RebootCodes.Contains(1641), "3010 and 1641 are reboot codes");

            CatalogUpdate audio = Find(r, "n3paa12w");
            Eq("pnputil /add-driver \"%DIR%\\HDXRT.inf\" /install", audio.InstallCommand, "inf type");
            Eq("%FILE% /VERYSILENT /DIR=%DIR% /EXTRACT=\"YES\"", audio.ExtractCommand, "extract of an inf package");

            CatalogUpdate tb = Find(r, "n3ptb05w");
            Eq("%FILE% /s", tb.InstallCommand, "command that starts with the installer is %FILE%");
            Eq(null, tb.ExtractCommand, "no extract command");

            CatalogUpdate van = Find(r, "n3pvs04w");
            Eq("%FILE% /VERYSILENT /NORESTART", van.InstallCommand, "installer with switches");
            Eq(1, van.Files.Count, "a second installer file is an extra file");
            Eq("vantage.cfg", van.Files[0].FileName, "extra file name");
            Eq(Pcc + "vantage.cfg", van.Files[0].Url, "extra file url");
            Is(!van.Files[0].External, "not an external file");
            Eq("8888888888888888888888888888888888888888888888888888888888888888", van.Files[0].Sha256, "extra file hash");

            Eq("%FILE% /s", Pkg("<Files><Installer><File><Name>setup.exe</Name></File></Installer></Files><Install rc=\"0\"><Cmdline>\"%PACKAGEPATH%\\setup.exe\" /s</Cmdline></Install>").InstallCommand, "quoted path to the installer");
            Eq("setup.exe.bak /s", Pkg("<Files><Installer><File><Name>setup.exe</Name></File></Installer></Files><Install rc=\"0\"><Cmdline>setup.exe.bak /s</Cmdline></Install>").InstallCommand, "another file with the same start is not the installer");
            Eq("cmd /c \"%DIR%\\go.cmd\"", Pkg("<Install rc=\"0\"><Cmdline>cmd /c \"%packagepath%\\go.cmd\"</Cmdline></Install>").InstallCommand, "PACKAGEPATH in any case, anywhere");
            Eq("pnputil /add-driver \"%DIR%\\x\\y.inf\" /install", Pkg("<Install rc=\"0\" type=\"inf\"><INFCmd INFfile=\"x\\y.inf\"/></Install>").InstallCommand, "inf in a subfolder");
        }

        static void CollectionEq(int[] expected, List<int> actual, string what)
        {
            Eq(string.Join(",", Array.ConvertAll<int, string>(expected, delegate (int i) { return i.ToString(); })),
               string.Join(",", actual.ConvertAll<string>(delegate (int i) { return i.ToString(); }).ToArray()), what);
        }

        public static void TestNoInstallStepIsReported()
        {
            List<string> w = new List<string>();
            CatalogUpdate u = LenovoCatalog.ParsePackage("<Package id=\"m\"><Title><Desc id=\"EN\">Manual</Desc></Title><Version>1</Version><PackageType type=\"2\"/><Files><Installer><File><Name>m.exe</Name><CRC>"
                + new string('A', 64) + "</CRC></File></Installer></Files><ManualInstall>Run it by hand.</ManualInstall></Package>", Pcc + "m_2_.xml", "Audio", w);
            Eq(null, u.InstallCommand, "no command");
            Eq("true", u.Extra["ManualInstall"], "manual install flagged");
            Is(w.Count == 1, "one warning");
            CollectionEq(new int[] { 0 }, u.SuccessCodes, "default success code is 0");
        }

        public static void TestRebootTypes()
        {
            Eq(RebootBehavior.None, Pkg("<Reboot type=\"0\"/>").Reboot, "type 0");
            Eq(RebootBehavior.None, Pkg("").Reboot, "no reboot element");
            Eq(RebootBehavior.PackageReboots, Pkg("<Reboot type=\"1\"/>").Reboot, "type 1");
            Eq(RebootBehavior.Required, Pkg("<Reboot type=\"3\"/>").Reboot, "type 3");
            Eq(RebootBehavior.Shutdown, Pkg("<Reboot type=\"4\"/>").Reboot, "type 4");
            Eq(RebootBehavior.Required, Pkg("<Reboot type=\"5\"/>").Reboot, "type 5 delayed forced");
            CatalogUpdate u = Pkg("<Reboot type=\"1\"/>");
            Eq("true", u.Extra["RunLast"], "a package that reboots itself runs last");
            Is(u.RebootRequired, "reboot flag set");
            Is(!Pkg("<Reboot type=\"3\"/>").Extra.ContainsKey("RunLast"), "required reboot does not run last");
            Is(!Pkg("<Reboot type=\"0\"/>").RebootRequired, "none: no reboot flag");
            Eq(RebootBehavior.PackageReboots, Find(LoadFixture(Dev()), "n3ptb05w").Reboot, "Thunderbolt firmware in the fixture");
        }

        public static void TestSeverityAndDates()
        {
            string[] types = { "1", "2", "3", "9" };
            Severity[] want = { Severity.Critical, Severity.Recommended, Severity.Optional, Severity.Unknown };
            for (int i = 0; i < types.Length; i++)
            {
                List<string> w = new List<string>();
                CatalogUpdate u = LenovoCatalog.ParsePackage("<Package id=\"s\"><Title><Desc id=\"EN\">S</Desc></Title><Version>1</Version><ReleaseDate>2026-03-12</ReleaseDate><Severity type=\"" + types[i] + "\"/></Package>", Pcc + "s_2_.xml", "Audio", w);
                Eq(want[i], u.Severity, "severity type " + types[i]);
                Eq(new DateTime(2026, 3, 12), u.ReleaseDate.Value, "release date");
            }
            List<string> w2 = new List<string>();
            CatalogUpdate n = LenovoCatalog.ParsePackage("<Package id=\"s\"><Title><Desc id=\"DE\">Nur Deutsch</Desc></Title><Version>1</Version></Package>", Pcc + "s_2_.xml", null, w2);
            Eq("Nur Deutsch", n.Title, "first language when there is no English");
            Eq(Severity.Unknown, n.Severity, "no severity");
            Eq(null, n.ReleaseDate, "no date");
            Eq("", n.Category, "no category");
        }

        public static void TestKindMapping()
        {
            Eq(UpdateKind.Software, Pkg("<PackageType type=\"1\"/>", "Audio").Kind, "type 1 software");
            Eq(UpdateKind.Driver, Pkg("<PackageType type=\"2\"/>", "Utilities").Kind, "type 2 driver");
            Eq(UpdateKind.Bios, Pkg("<PackageType type=\"3\"/>", "Audio").Kind, "type 3 BIOS");
            Eq(UpdateKind.Firmware, Pkg("<PackageType type=\"4\"/>", "Audio").Kind, "type 4 firmware");
            Eq(UpdateKind.Dock, Pkg("<PackageType type=\"4\"/>", "ThinkPad Dock").Kind, "firmware of a dock");
            Eq(UpdateKind.Bios, Pkg("", "BIOS UEFI").Kind, "category BIOS");
            Eq(UpdateKind.Firmware, Pkg("", "Thunderbolt").Kind, "category Thunderbolt");
            Eq(UpdateKind.Firmware, Pkg("", "Firmware").Kind, "category Firmware");
            Eq(UpdateKind.Dock, Pkg("", "Docking").Kind, "category dock");
            Eq(UpdateKind.Software, Pkg("", "Lenovo Vantage").Kind, "category Vantage");
            Eq(UpdateKind.Software, Pkg("", "Software and Utilities").Kind, "category Software");
            Eq(UpdateKind.Driver, Pkg("", "Networking: LAN").Kind, "anything else is a driver");
            CatalogResult r = LoadFixture(Dev());
            Eq(UpdateKind.Driver, Find(r, "n3pgp01w").Kind, "graphics");
            Eq(UpdateKind.Firmware, Find(r, "n3ptb05w").Kind, "Thunderbolt");
            Eq(UpdateKind.Software, Find(r, "n3pvs04w").Kind, "Vantage");
        }

        public static void TestHashForms()
        {
            string sha = new string('a', 64), md5 = new string('b', 32);
            CatalogUpdate a = Pkg("<Files><Installer><File><Name>x.exe</Name><CRC>" + sha + "</CRC><Size>5</Size></File></Installer></Files>");
            Eq(sha.ToUpperInvariant(), a.Sha256, "sha256 upper case");
            Eq(null, a.Md5, "no md5");
            CatalogUpdate b = Pkg("<Files><Installer><File><Name>x.exe</Name><CRC>" + md5 + "</CRC></File></Installer></Files>");
            Eq(md5.ToUpperInvariant(), b.Md5, "md5");
            Eq(null, b.Sha256, "no sha256");
            CatalogUpdate c = Pkg("<Files><Installer><File><Name>x.exe</Name><CRC>1A2B3C4D</CRC></File></Installer></Files>");
            Eq(null, c.Sha256, "crc32 is no hash");
            Eq(null, c.Md5, "crc32 is no md5");
            CatalogUpdate d = Pkg("<Files><Installer><File><Name>x.exe</Name><CRC>" + new string('z', 64) + "</CRC></File></Installer></Files>");
            Eq(null, d.Sha256, "not hex");
        }

        public static void TestExternalFilesAndHttp()
        {
            CatalogUpdate u = Find(LoadFixture(Dev()), "n3pex03w");
            Eq(Pcc + "n3pex03w.exe", u.DownloadUrl, "installer");
            Eq(1, u.Files.Count, "one extra file");
            Is(u.Files[0].External, "external detection file");
            Eq("n3pex03w_detect.exe", u.Files[0].FileName, "name");
            Eq(40000L, u.Files[0].Size, "size");
            Eq(new string('A', 64), u.Files[0].Sha256, "hash");
            CatalogUpdate h = Pkg("<Files><Installer><File><Name>http://download.lenovo.com/pccbbs/x.exe</Name></File></Installer></Files>");
            Eq("https://download.lenovo.com/pccbbs/x.exe", h.DownloadUrl, "http is upgraded to https");
            CatalogUpdate f = Pkg("<Files><Installer><File><Name>ftp://download.lenovo.com/pccbbs/x.exe</Name></File></Installer></Files>");
            Eq(null, f.DownloadUrl, "ftp is not accepted");
            CatalogUpdate sub = Pkg("<Files><Installer><File><Name>sub/dir/x.exe</Name></File></Installer></Files>");
            Eq(Pcc + "sub/dir/x.exe", sub.DownloadUrl, "relative path");
        }

        public static void TestHardwareIdsAndCompareVersion()
        {
            CatalogResult r = LoadFixture(Dev());
            CatalogUpdate g = Find(r, "n3pgp01w");
            Is(g.HardwareIds.Contains("PCI\\VEN_8086&DEV_46A6") && g.HardwareIds.Contains("PCI\\VEN_8086&DEV_46A8"), "ids from the rule, upper case");
            Eq("31.0.101.5186", g.CompareVersion, "driver compare version is the rule's version without ^");
            CatalogUpdate w = Find(r, "n3pwl07w");
            Is(w.HardwareIds.Contains("PCI\\VEN_8086&DEV_51F0"), "ids from Dependencies");
            Eq(1, w.HardwareIds.Count, "no duplicates");
            Eq(null, Find(r, "n3pvs04w").CompareVersion, "software has none");
            Eq("1.60", Find(r, "n3qet60w").CompareVersion, "BIOS compare version");
        }

        // ---------- rules ----------

        public static void TestRuleBiosWildcards()
        {
            Eq(RuleValue.True, Rule("<_Bios><Level>N3QET43W</Level></_Bios>"), "exact");
            Eq(RuleValue.True, Rule("<_Bios><Level>N3QET*</Level></_Bios>"), "star");
            Eq(RuleValue.True, Rule("<_Bios><Level>n3qet4?w</Level></_Bios>"), "question mark, any case");
            Eq(RuleValue.True, Rule("<_Bios><Level>*43W</Level></_Bios>"), "star first");
            Eq(RuleValue.False, Rule("<_Bios><Level>N3QET44W</Level></_Bios>"), "different level");
            Eq(RuleValue.False, Rule("<_Bios><Level>N3QET4?</Level></_Bios>"), "one char short");
            Eq(RuleValue.True, Rule("<_Bios><Level>N3QET60W</Level><Level>N3QET4*</Level></_Bios>"), "any of several levels");
            Eq(RuleValue.False, Rule("<_Bios><Level>N3Q.T43W</Level></_Bios>"), "dot is not a wildcard");
            DeviceInfo d = Dev(); d.BiosVersionRaw = null;
            Eq(RuleValue.Unsupported, Rule("<_Bios><Level>N3QET*</Level></_Bios>", d, new FakeProbe()), "BIOS not known");
            Eq(RuleValue.Unsupported, Rule("<_Bios/>"), "no level");
        }

        public static void TestRuleVersionCarets()
        {
            // Embedded controller 1.24.
            Eq(RuleValue.True, Rule("<_EmbeddedControllerVersion><Version>1.24</Version></_EmbeddedControllerVersion>"), "equal");
            Eq(RuleValue.False, Rule("<_EmbeddedControllerVersion><Version>1.25</Version></_EmbeddedControllerVersion>"), "not equal");
            Eq(RuleValue.True, Rule("<_EmbeddedControllerVersion><Version>^1.24</Version></_EmbeddedControllerVersion>"), "^x at most, equal");
            Eq(RuleValue.True, Rule("<_EmbeddedControllerVersion><Version>^1.30</Version></_EmbeddedControllerVersion>"), "^x at most, older");
            Eq(RuleValue.False, Rule("<_EmbeddedControllerVersion><Version>^1.23</Version></_EmbeddedControllerVersion>"), "^x at most, newer");
            Eq(RuleValue.True, Rule("<_EmbeddedControllerVersion><Version>1.24^</Version></_EmbeddedControllerVersion>"), "x^ at least, equal");
            Eq(RuleValue.True, Rule("<_EmbeddedControllerVersion><Version>1.9^</Version></_EmbeddedControllerVersion>"), "x^ numbers are numbers");
            Eq(RuleValue.False, Rule("<_EmbeddedControllerVersion><Version>1.25^</Version></_EmbeddedControllerVersion>"), "x^ at least, older");
            Eq(RuleValue.True, Rule("<_EmbeddedControllerVersion><Version>1.24.0</Version></_EmbeddedControllerVersion>"), "missing part is zero");
            Eq(RuleValue.Unsupported, Rule("<_EmbeddedControllerVersion><Version>N3QHT24W^</Version></_EmbeddedControllerVersion>"), "different form");
            Eq(RuleValue.Unsupported, Rule("<_EmbeddedControllerVersion><Version>^1.24^</Version></_EmbeddedControllerVersion>"), "both carets");
            DeviceInfo d = Dev(); d.EcVersion = null;
            Eq(RuleValue.Unsupported, Rule("<_EmbeddedControllerVersion><Version>1.24</Version></_EmbeddedControllerVersion>", d, new FakeProbe()), "no EC version");
            Is(LenovoRules.DescribeSpec("^1.2") == "1.2 or older" && LenovoRules.DescribeSpec("1.2^") == "1.2 or newer" && LenovoRules.DescribeSpec("1.2") == "exactly 1.2", "words for the carets");
        }

        public static void TestRuleDriver()
        {
            string id = "<HardwareID>PCI\\VEN_8086&amp;DEV_46A6</HardwareID>";
            Eq(RuleValue.True, Rule("<_Driver>" + id + "</_Driver>"), "presence only");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>31.0.101.4502</Version></_Driver>"), "equal version");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>31.0.101.4502^</Version></_Driver>"), "at least, equal");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Version>31.0.101.5186^</Version></_Driver>"), "at least, newer wanted");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>^31.0.101.5186</Version></_Driver>"), "at most, older installed");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Version>^31.0.101.4000</Version></_Driver>"), "at most, newer installed");
            // 10.0.19041.x style: more parts compare as numbers.
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>31.0.101.999^</Version></_Driver>"), "4502 is more than 999");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Date>2025-01-10</Date></_Driver>"), "date equal");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Date>2025-01-11</Date></_Driver>"), "date not equal");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Date>2025-01-10^</Date></_Driver>"), "date at least, equal");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Date>2025-01-11^</Date></_Driver>"), "date at least, newer wanted");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Date>^2025-02-01</Date></_Driver>"), "date at most");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Date>^2025-01-09</Date></_Driver>"), "date at most, too old");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>31.0.101.4502</Version><Date>2025-01-10</Date></_Driver>"), "version and date");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Version>31.0.101.4502</Version><Date>2025-06-01</Date></_Driver>"), "date fails");
            // Changed from exact to LSUClient's meaning: a plain Lenovo date is satisfied by the same or a newer installed driver date.
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Date>2024-01-10</Date></_Driver>"), "plain date: installed is newer");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>31.0.101.4502</Version><Date>2024-01-10</Date></_Driver>"), "version and an older date");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>31.0.101.1^31.0.101.9999</Version></_Driver>"), "version range");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Version>31.0.101.5000^31.0.101.9999</Version></_Driver>"), "version range, too old");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Date>2024-01-01^2025-06-01</Date></_Driver>"), "date range");
            Eq(RuleValue.False, Rule("<_Driver>" + id + "<Version>31.0.101.9999</Version><Date>2025-01-10</Date></_Driver>"), "version fails");
            Eq(RuleValue.False, Rule("<_Driver><HardwareID>PCI\\VEN_10DE&amp;DEV_1234</HardwareID><Version>1^</Version></_Driver>"), "no such device");
            Eq(RuleValue.True, Rule("<_Driver><HardwareID>PCI\\VEN_10DE&amp;DEV_1234</HardwareID><HardwareID>PCI\\VEN_8086&amp;DEV_46A6</HardwareID></_Driver>"), "any of several ids");
            Eq(RuleValue.False, Rule("<_Driver><HardwareID>PCI\\VEN_8086&amp;DEV_46</HardwareID></_Driver>"), "prefix only at a boundary");
            Eq(RuleValue.Unsupported, Rule("<_Driver>" + id + "<Version>^^</Version></_Driver>"), "bad version rule");
            Eq(RuleValue.Unsupported, Rule("<_Driver>" + id + "<Version>ABC</Version></_Driver>"), "different form");
            Eq(RuleValue.Unsupported, Rule("<_Driver>" + id + "<Date>soon</Date></_Driver>"), "bad date");
            Eq(RuleValue.Unsupported, Rule("<_Driver><Version>1</Version></_Driver>"), "no hardware id");
            DeviceInfo none = Dev(); none.Drivers.Clear();
            Eq(RuleValue.Unsupported, Rule("<_Driver>" + id + "</_Driver>", none, new FakeProbe()), "driver list unknown");
            DeviceInfo nov = Dev(); nov.Drivers[0].DriverVersion = null; nov.Drivers[0].DriverDate = null;
            Eq(RuleValue.Unsupported, Rule("<_Driver>" + id + "<Version>1^</Version></_Driver>", nov, new FakeProbe()), "driver version unknown");
            Eq(RuleValue.Unsupported, Rule("<_Driver>" + id + "<Date>2025-01-10</Date></_Driver>", nov, new FakeProbe()), "driver date unknown");
            // Several devices share the id: one that passes is enough.
            DeviceInfo two = Dev();
            AddDriver(two, "Second GPU", "1.0", "2020-01-01", "PCI\\VEN_8086&DEV_46A6&SUBSYS_1");
            Eq(RuleValue.True, Rule("<_Driver>" + id + "<Version>31.0.101.4502</Version></_Driver>", two, new FakeProbe()), "one of two devices matches");
            // Newline separated ids in one element.
            Eq(RuleValue.True, Rule("<_Driver><HardwareID>PCI\\VEN_1&amp;DEV_1\r\nPCI\\VEN_8086&amp;DEV_46A6</HardwareID></_Driver>"), "ids on lines");
            // Compatible ids do not count for presence tests.
            DeviceInfo comp = Dev(); comp.Drivers.Clear();
            InstalledDriver cd = new InstalledDriver(); cd.CompatibleIds.Add("PCI\\VEN_8086&DEV_9999"); cd.DriverVersion = "1.0"; comp.Drivers.Add(cd);
            Eq(RuleValue.True, Rule("<_Driver><HardwareID>PCI\\VEN_8086&amp;DEV_9999</HardwareID></_Driver>", comp, new FakeProbe()), "_Driver accepts a compatible id");
            Eq(RuleValue.False, Rule("<_PnPID>PCI\\VEN_8086&amp;DEV_9999</_PnPID>", comp, new FakeProbe()), "_PnPID wants a hardware id");
        }

        public static void TestRulePnPId()
        {
            Eq(RuleValue.True, Rule("<_PnPID>PCI\\VEN_8086&amp;DEV_51F0</_PnPID>"), "VEN and DEV");
            Eq(RuleValue.True, Rule("<_PnPID>PCI\\VEN_8086&amp;DEV_51F0&amp;SUBSYS_00948086</_PnPID>"), "with SUBSYS");
            Eq(RuleValue.True, Rule("<_PnPID>PCI\\VEN_8086&amp;DEV_51F0&amp;SUBSYS_00948086&amp;REV_01</_PnPID>"), "exact");
            Eq(RuleValue.False, Rule("<_PnPID>PCI\\VEN_8086&amp;DEV_51F</_PnPID>"), "not at a boundary");
            Eq(RuleValue.False, Rule("<_PnPID>PCI\\VEN_8086&amp;DEV_51F0&amp;SUBSYS_FFFFFFFF</_PnPID>"), "other subsystem");
            Eq(RuleValue.False, Rule("<_PnPID>PCI\\VEN_10DE&amp;DEV_2520</_PnPID>"), "other device");
            Eq(RuleValue.True, Rule("<_PnPID><HardwareID>PCI\\VEN_8086&amp;DEV_51F0</HardwareID></_PnPID>"), "id as child element");
            Eq(RuleValue.True, Rule("<_PnPID>pci\\ven_8086&amp;dev_51f0</_PnPID>"), "any case");
            DeviceInfo none = Dev(); none.Drivers.Clear();
            Eq(RuleValue.Unsupported, Rule("<_PnPID>PCI\\VEN_8086&amp;DEV_51F0</_PnPID>", none, new FakeProbe()), "no device list");
            Eq(RuleValue.Unsupported, Rule("<_PnPID/>"), "no id");
        }

        public static void TestRuleOs()
        {
            Eq(RuleValue.True, Rule("<_OS>WIN11</_OS>"), "Windows 11");
            Eq(RuleValue.False, Rule("<_OS>WIN10</_OS>"), "Windows 10 on Windows 11");
            Eq(RuleValue.True, Rule("<_OS><OS>WIN10</OS><OS>WIN11</OS></_OS>"), "list of systems");
            Eq(RuleValue.True, Rule("<_OS>WIN11-ENT</_OS>"), "edition suffix is ignored");
            Eq(RuleValue.True, Rule("<_OS>win10, win11</_OS>"), "comma list, any case");
            Eq(RuleValue.False, Rule("<_OS>WIN7</_OS>"), "Windows 7");
            Eq(RuleValue.Unsupported, Rule("<_OS>WS2022</_OS>"), "server is not known");
            Eq(RuleValue.Unsupported, Rule("<_OS/>"), "no system");
            DeviceInfo w10 = Dev(); w10.IsWindows11 = false; w10.OsBuild = 19045;
            Eq(RuleValue.True, Rule("<_OS>WIN10-ENT</_OS>", w10, new FakeProbe()), "Windows 10");
            Eq(RuleValue.False, Rule("<_OS>WIN11</_OS>", w10, new FakeProbe()), "Windows 11 rule on Windows 10");
            DeviceInfo unk = Dev(); unk.IsWindows11 = false; unk.OsBuild = 0; unk.OsCaption = null;
            Eq(RuleValue.Unsupported, Rule("<_OS>WIN11</_OS>", unk, new FakeProbe()), "Windows not known");
            RuleResult r = LenovoRules.Evaluate("<_OS>WIN10</_OS>", Dev(), new FakeProbe());
            Eq("Only for Windows 10, this PC runs Windows 11.", r.Explanation, "plain words");
        }

        public static void TestRuleLanguageAndWidth()
        {
            Eq(RuleValue.True, Rule("<_OSLang>EN</_OSLang>"), "neutral language");
            Eq(RuleValue.True, Rule("<_OSLang>en-US</_OSLang>"), "full language");
            Eq(RuleValue.False, Rule("<_OSLang>DA</_OSLang>"), "other language");
            Eq(RuleValue.True, Rule("<_OSLang>DA EN</_OSLang>"), "list");
            DeviceInfo d = Dev(); d.OsLanguage = null;
            Eq(RuleValue.Unsupported, Rule("<_OSLang>EN</_OSLang>", d, new FakeProbe()), "language not known");
            Eq(RuleValue.True, Rule("<_CPUAddressWidth><AddressWidth>64</AddressWidth></_CPUAddressWidth>"), "64-bit");
            Eq(RuleValue.False, Rule("<_CPUAddressWidth><AddressWidth>32</AddressWidth></_CPUAddressWidth>"), "32-bit rule on 64-bit");
            Eq(RuleValue.True, Rule("<_CPUAddressWidth>64</_CPUAddressWidth>"), "width as text");
            DeviceInfo x86 = Dev(); x86.Is64BitOs = false;
            Eq(RuleValue.False, Rule("<_CPUAddressWidth><AddressWidth>64</AddressWidth></_CPUAddressWidth>", x86, new FakeProbe()), "64-bit rule on 32-bit");
            Eq(RuleValue.Unsupported, Rule("<_CPUAddressWidth><AddressWidth>wide</AddressWidth></_CPUAddressWidth>"), "bad width");
        }

        public static void TestRuleFilesAndRegistry()
        {
            FakeProbe p = new FakeProbe();
            p.Files["%ProgramFiles%\\Lenovo\\a.exe"] = "2.1.0.5";
            p.Files["%ProgramFiles%\\Lenovo\\noversion.dll"] = "";
            DeviceInfo d = Dev();
            Eq(RuleValue.True, Rule("<_FileExists><File>%ProgramFiles%\\Lenovo\\a.exe</File></_FileExists>", d, p), "file exists");
            Eq(RuleValue.False, Rule("<_FileExists><File>%ProgramFiles%\\Lenovo\\b.exe</File></_FileExists>", d, p), "file missing");
            Eq(RuleValue.False, Rule("<_FileExists><File>%ProgramFiles%\\Lenovo\\a.exe</File><File>C:\\none.exe</File></_FileExists>", d, p), "all files must exist");
            Eq(RuleValue.True, Rule("<_FileExists>%ProgramFiles%\\Lenovo\\a.exe</_FileExists>", d, p), "file as text");
            string fv = "<_FileVersion><File>%ProgramFiles%\\Lenovo\\a.exe</File><Version>{0}</Version></_FileVersion>";
            Eq(RuleValue.True, Rule(string.Format(fv, "2.1.0.5"), d, p), "file version equal");
            Eq(RuleValue.True, Rule(string.Format(fv, "2.0^"), d, p), "file version at least");
            Eq(RuleValue.False, Rule(string.Format(fv, "2.2^"), d, p), "file version too old");
            Eq(RuleValue.True, Rule(string.Format(fv, "^2.1.0.5"), d, p), "file version at most");
            Eq(RuleValue.False, Rule(string.Format(fv, "^2.0"), d, p), "file version above the limit");
            Eq(RuleValue.False, Rule("<_FileVersion><File>%ProgramFiles%\\Lenovo\\b.exe</File><Version>1</Version></_FileVersion>", d, p), "file version of a missing file");
            Eq(RuleValue.Unsupported, Rule("<_FileVersion><File>%ProgramFiles%\\Lenovo\\noversion.dll</File><Version>1</Version></_FileVersion>", d, p), "file without a version");
            Eq(RuleValue.Unsupported, Rule("<_FileExists><File>C:\\a</File></_FileExists>", d, null), "no probe");

            p.Keys.Add("64|HKLM\\SOFTWARE\\Lenovo\\Vantage");
            p.Keys.Add("32|HKLM\\SOFTWARE\\WOW6432\\Only32");
            Eq(RuleValue.True, Rule("<_RegistryKey><Key>HKLM\\SOFTWARE\\Lenovo\\Vantage</Key></_RegistryKey>", d, p), "key exists");
            Eq(RuleValue.True, Rule("<_RegistryKey><Key>HKEY_LOCAL_MACHINE\\SOFTWARE\\Lenovo\\Vantage\\</Key></_RegistryKey>", d, p), "long hive name and trailing slash");
            Eq(RuleValue.True, Rule("<_RegistryKey><Key>HKLM\\SOFTWARE\\WOW6432\\Only32</Key></_RegistryKey>", d, p), "key in the 32-bit view");
            Eq(RuleValue.False, Rule("<_RegistryKey><Key>HKLM\\SOFTWARE\\Nope</Key></_RegistryKey>", d, p), "key missing");
            Eq(RuleValue.Unsupported, Rule("<_RegistryKey/>", d, p), "no key");

            p.Values["64|HKLM\\SOFTWARE\\Lenovo\\Vantage|Version"] = "3.12.4.0";
            p.Values["32|HKLM\\SOFTWARE\\Lenovo\\Vantage|Only32"] = "Yes";
            string rv = "<_RegistryKeyValue><Key>HKLM\\SOFTWARE\\Lenovo\\Vantage</Key><KeyName>{0}</KeyName><{2}>{1}</{2}></_RegistryKeyValue>";
            Eq(RuleValue.True, Rule(string.Format(rv, "Version", "3.12.4.0", "KeyValue"), d, p), "value equal");
            Eq(RuleValue.True, Rule(string.Format(rv, "Version", "3.12.0.0^", "KeyValue"), d, p), "value at least");
            Eq(RuleValue.False, Rule(string.Format(rv, "Version", "3.13^", "KeyValue"), d, p), "value too old");
            Eq(RuleValue.True, Rule(string.Format(rv, "Version", "^3.12.4.0", "Version"), d, p), "Version element at most");
            Eq(RuleValue.False, Rule(string.Format(rv, "Version", "3.12.3.0", "KeyValue"), d, p), "value differs");
            Eq(RuleValue.True, Rule(string.Format(rv, "Only32", "yes", "KeyValue"), d, p), "text value, any case, 32-bit view");
            Eq(RuleValue.False, Rule(string.Format(rv, "Missing", "1", "KeyValue"), d, p), "value missing");
            Eq(RuleValue.True, Rule("<_RegistryKeyValue><Key>HKLM\\SOFTWARE\\Lenovo\\Vantage</Key><KeyName>Version</KeyName></_RegistryKeyValue>", d, p), "value present");
            Eq(RuleValue.Unsupported, Rule("<_RegistryKeyValue><Key>HKLM\\SOFTWARE\\Lenovo\\Vantage</Key></_RegistryKeyValue>", d, p), "no value name");
        }

        public static void TestRuleContainers()
        {
            string t = "<_OS>WIN11</_OS>", f = "<_OS>WIN10</_OS>", u = "<_ExternalDetection/>";
            Eq(RuleValue.True, Rule("<And>" + t + t + "</And>"), "and: all true");
            Eq(RuleValue.False, Rule("<And>" + t + f + "</And>"), "and: one false");
            Eq(RuleValue.False, Rule("<And>" + u + f + "</And>"), "and: false beats unsupported");
            Eq(RuleValue.Unsupported, Rule("<And>" + t + u + "</And>"), "and: unsupported");
            Eq(RuleValue.True, Rule("<Or>" + f + t + "</Or>"), "or: one true");
            Eq(RuleValue.False, Rule("<Or>" + f + f + "</Or>"), "or: all false");
            Eq(RuleValue.True, Rule("<Or>" + u + t + "</Or>"), "or: true beats unsupported");
            Eq(RuleValue.Unsupported, Rule("<Or>" + u + f + "</Or>"), "or: unsupported");
            Eq(RuleValue.False, Rule("<Not>" + t + "</Not>"), "not true");
            Eq(RuleValue.True, Rule("<Not>" + f + "</Not>"), "not false");
            Eq(RuleValue.Unsupported, Rule("<Not>" + u + "</Not>"), "not unsupported");
            Eq(RuleValue.True, Rule("<And>" + t + "<Not>" + f + "</Not></And>"), "nested");
            Eq(RuleValue.True, Rule("<DetectInstall>" + f + t + "</DetectInstall>"), "any other container is an or");
            Eq(RuleValue.False, Rule("<Dependencies>" + f + "</Dependencies>"), "container with one false");
            Eq(RuleValue.True, Rule("<AND>" + t + "</AND>"), "any case");
            Eq(RuleValue.Unsupported, Rule("<And/>"), "empty group");
            Eq(RuleValue.True, Rule("<DetectInstall><!-- note -->" + t + "</DetectInstall>"), "comments are skipped");
        }

        public static void TestRuleUnsupported()
        {
            RuleResult r = LenovoRules.Evaluate("<_ExternalDetection><Command>x.exe</Command></_ExternalDetection>", Dev(), new FakeProbe());
            Eq(RuleValue.Unsupported, r.Value, "external detection");
            Has(r.Explanation, "does not run vendor programs", "says why");
            RuleResult q = LenovoRules.Evaluate("<_Quantum>1</_Quantum>", Dev(), new FakeProbe());
            Eq(RuleValue.Unsupported, q.Value, "unknown tag");
            Has(q.Explanation, "_Quantum", "names the tag");
            Eq(RuleValue.Unsupported, LenovoRules.Evaluate("<broken", Dev(), new FakeProbe()).Value, "broken xml");
            Eq(RuleValue.Unsupported, LenovoRules.Evaluate("", Dev(), new FakeProbe()).Value, "empty");
            Eq(RuleValue.Unsupported, LenovoRules.Evaluate((string)null, Dev(), new FakeProbe()).Value, "null");
        }

        public static void TestRuleHelpers()
        {
            System.Xml.XmlDocument doc = new System.Xml.XmlDocument();
            doc.LoadXml("<Dependencies><And><_PnPID>PCI\\VEN_1&amp;DEV_2</_PnPID><Not><_PnPID>PCI\\VEN_3&amp;DEV_4</_PnPID></Not>"
                + "<_Driver><HardwareID>pci\\ven_5&amp;dev_6</HardwareID><Version>^1.2.3</Version></_Driver></And></Dependencies>");
            List<string> ids = LenovoRules.HardwareIds(doc.DocumentElement);
            Eq(2, ids.Count, "ids not under Not");
            Eq("PCI\\VEN_1&DEV_2", ids[0], "first");
            Eq("PCI\\VEN_5&DEV_6", ids[1], "upper case");
            Eq("1.2.3", LenovoRules.DriverVersion(doc.DocumentElement), "driver version without caret");
        }

        // ---------- evaluate ----------

        public static void TestEvaluateFixture()
        {
            DeviceInfo d = Dev();
            CatalogResult r = LoadFixture(d);
            FakeProbe p = new FakeProbe();
            p.Values["64|HKLM\\SOFTWARE\\Lenovo\\VantageService|Version"] = "3.12.3.0";
            p.Files["%ProgramFiles%\\Lenovo\\VantageService\\LenovoVantageService.exe"] = "3.12.3.0";
            List<UpdateFinding> l = new LenovoCatalog().Evaluate(d, r, p);
            Eq(8, l.Count, "one finding per package");

            UpdateFinding bios = FindF(l, "n3qet60w");
            Eq(UpdateState.Available, bios.State, "BIOS newer");
            Eq("1.43", bios.InstalledVersion, "installed BIOS");
            Is(bios.Selected, "BIOS recommended is selected");
            Has(bios.Reason, "N3QET43W", "reason says what is installed");

            UpdateFinding gfx = FindF(l, "n3pgp01w");
            Eq(UpdateState.Available, gfx.State, "graphics newer");
            Eq("31.0.101.4502", gfx.InstalledVersion, "installed graphics");
            Is(gfx.MatchedDriver != null && gfx.MatchedDriver.DeviceName == "Intel(R) UHD Graphics", "matched device");
            Eq(4, gfx.MatchRank, "the bare VEN and DEV id is a hardware id of the device");
            Eq("PCI\\VEN_8086&DEV_46A6", gfx.MatchedHardwareId, "matched id");
            Has(gfx.Reason, "Installed 31.0.101.4502. This is 31.0.101.5186 from 20 Feb 2026.", "plain reason");
            Is(gfx.Selected, "graphics selected");

            UpdateFinding audio = FindF(l, "n3paa12w");
            Eq(UpdateState.Available, audio.State, "audio newer");
            Is(!audio.Selected, "optional is not selected");
            Eq("6.0.9500.1", audio.InstalledVersion, "installed audio");

            UpdateFinding wifi = FindF(l, "n3pwl07w");
            Eq(UpdateState.UpToDate, wifi.State, "wifi up to date");
            Is(!wifi.Selected, "up to date is not selected");

            UpdateFinding tb = FindF(l, "n3ptb05w");
            Eq(UpdateState.Available, tb.State, "Thunderbolt firmware newer");
            Is(tb.Selected, "critical selected");
            Eq("true", tb.Update.Extra["RunLast"], "runs last");

            UpdateFinding van = FindF(l, "n3pvs04w");
            Eq(UpdateState.Available, van.State, "Vantage older");
            Is(!van.Selected, "optional software not selected");

            UpdateFinding ext = FindF(l, "n3pex03w");
            Eq(UpdateState.Unknown, ext.State, "external detection");
            Is(!ext.Selected, "unknown is not selected");
            Has(ext.Reason, "does not run vendor programs", "says why");

            UpdateFinding w10 = FindF(l, "n3pw10w");
            Eq(UpdateState.NotApplicable, w10.State, "Windows 10 only");
            Has(w10.Reason, "Windows 10", "reason names the system");
            Is(!w10.Selected, "not applicable not selected");

            p.Values["64|HKLM\\SOFTWARE\\Lenovo\\VantageService|Version"] = "3.12.4.0";
            p.Files["%ProgramFiles%\\Lenovo\\VantageService\\LenovoVantageService.exe"] = "3.12.4.0";
            l = new LenovoCatalog().Evaluate(d, r, p);
            Eq(UpdateState.UpToDate, FindF(l, "n3pvs04w").State, "Vantage installed");
        }

        public static void TestEvaluateBiosAlreadyCurrent()
        {
            DeviceInfo d = Dev(); d.BiosVersionRaw = "N3QET60W (1.60 )"; d.BiosVersion = "1.60";
            List<UpdateFinding> l = new LenovoCatalog().Evaluate(d, LoadFixture(d), new FakeProbe());
            UpdateFinding b = FindF(l, "n3qet60w");
            Eq(UpdateState.UpToDate, b.State, "Lenovo's rule says installed");
            Has(b.Reason, "Lenovo's check says it is installed", "reason");
        }

        public static void TestEvaluateBiosNeverDowngrades()
        {
            // The rule says "not installed" because the PC has a newer BIOS than the package.
            DeviceInfo d = Dev(); d.BiosVersionRaw = "N3QET70W (1.70 )"; d.BiosVersion = "1.70";
            UpdateFinding b = FindF(new LenovoCatalog().Evaluate(d, LoadFixture(d), new FakeProbe()), "n3qet60w");
            Eq(UpdateState.UpToDate, b.State, "newer BIOS installed");
            Is(!b.Selected, "not selected");
            Has(b.Reason, "Installed 1.70", "reason");
        }

        static CatalogResult OnePackage(string id, string type, string version, string detect, string deps, string category, string files)
        {
            CatalogResult r = new CatalogResult();
            string x = "<Package id=\"" + id + "\"><Title><Desc id=\"EN\">Pack</Desc></Title><Version>" + version + "</Version><ReleaseDate>2026-03-12</ReleaseDate><Severity type=\"2\"/><PackageType type=\"" + type + "\"/>"
                + (files ?? "<Files><Installer><File><Name>p.exe</Name><CRC>" + new string('C', 64) + "</CRC></File></Installer></Files>")
                + "<Install rc=\"0\"><Cmdline>p.exe /s</Cmdline></Install>" + (detect == null ? "" : "<DetectInstall>" + detect + "</DetectInstall>") + (deps == null ? "" : "<Dependencies>" + deps + "</Dependencies>") + "</Package>";
            r.Updates.Add(LenovoCatalog.ParsePackage(x, Pcc + id + "_2_.xml", category, r.Warnings));
            return r;
        }

        public static void TestEvaluateBiosWithoutRule()
        {
            DeviceInfo d = Dev();
            LenovoCatalog c = new LenovoCatalog();
            UpdateFinding a = c.Evaluate(d, OnePackage("n3qet60w", "3", "1.60", null, null, "BIOS UEFI", null), new FakeProbe())[0];
            Eq(UpdateState.Available, a.State, "newer in the same series");
            Is(!a.Selected, "a BIOS found without Lenovo's rule is shown, not selected");
            Has(a.Reason, "Installed 1.43. This is 1.60 from 12 Mar 2026.", "reason");
            UpdateFinding same = c.Evaluate(d, OnePackage("n3qet43w", "3", "1.43", null, null, "BIOS UEFI", null), new FakeProbe())[0];
            Eq(UpdateState.UpToDate, same.State, "same version");
            UpdateFinding older = c.Evaluate(d, OnePackage("n3qet30w", "3", "1.30", null, null, "BIOS UEFI", null), new FakeProbe())[0];
            Eq(UpdateState.UpToDate, older.State, "older version");
            UpdateFinding other = c.Evaluate(d, OnePackage("r0xyz10w", "3", "1.60", null, null, "BIOS UEFI", null), new FakeProbe())[0];
            Eq(UpdateState.Unknown, other.State, "other series");
            DeviceInfo desk = Dev(); desk.BiosVersionRaw = "M4EKT28A"; desk.BiosVersion = "M4EKT28A";
            UpdateFinding dk = c.Evaluate(desk, OnePackage("m4ekt30a", "3", "1.60", null, null, "BIOS UEFI", null), new FakeProbe())[0];
            Eq(UpdateState.Unknown, dk.State, "versions of different forms cannot be compared");
            Is(!dk.Selected, "unknown is not selected");
        }

        public static void TestEvaluateNoHashOrNoCommandIsNotSelected()
        {
            DeviceInfo d = Dev();
            string det = "<_Driver><HardwareID>PCI\\VEN_8086&amp;DEV_46A6</HardwareID><Version>99^</Version></_Driver>";
            string nohash = "<Files><Installer><File><Name>p.exe</Name><CRC>1A2B3C4D</CRC></File></Installer></Files>";
            UpdateFinding f = new LenovoCatalog().Evaluate(d, OnePackage("g", "2", "99.0", det, null, "Display", nohash), new FakeProbe())[0];
            Eq(UpdateState.Available, f.State, "available");
            Is(!f.Selected, "no checksum: not selected");
            Has(f.Reason, "no checksum", "reason says so");
            UpdateFinding ok = new LenovoCatalog().Evaluate(d, OnePackage("g", "2", "99.0", det, null, "Display", null), new FakeProbe())[0];
            Is(ok.Selected, "with hash: selected");
        }

        public static void TestEvaluateHardwareAbsent()
        {
            DeviceInfo d = Dev();
            string det = "<_Driver><HardwareID>PCI\\VEN_10DE&amp;DEV_2520</HardwareID><Version>99^</Version></_Driver>";
            UpdateFinding f = new LenovoCatalog().Evaluate(d, OnePackage("nv", "2", "99.0", det, null, "Display", null), new FakeProbe())[0];
            Eq(UpdateState.NotApplicable, f.State, "hardware this PC does not have");
            Has(f.Reason, "no device with the hardware id PCI\\VEN_10DE&DEV_2520", "reason");
        }

        public static void TestEvaluateDriverListMissing()
        {
            DeviceInfo d = Dev(); d.Drivers.Clear();
            string det = "<_Driver><HardwareID>PCI\\VEN_8086&amp;DEV_46A6</HardwareID><Version>99^</Version></_Driver>";
            UpdateFinding f = new LenovoCatalog().Evaluate(d, OnePackage("g", "2", "99.0", det, null, "Display", null), new FakeProbe())[0];
            Eq(UpdateState.Unknown, f.State, "never Available without the driver list");
            Has(f.Reason, "cannot tell", "reason");
        }

        public static void TestEvaluateUnsupportedDependencyIsNoted()
        {
            DeviceInfo d = Dev();
            string det = "<_Driver><HardwareID>PCI\\VEN_8086&amp;DEV_46A6</HardwareID><Version>99^</Version></_Driver>";
            UpdateFinding f = new LenovoCatalog().Evaluate(d, OnePackage("g", "2", "99.0", det, "<_Quantum>1</_Quantum>", "Display", null), new FakeProbe())[0];
            Eq(UpdateState.Available, f.State, "evaluation continues");
            Is(!f.Selected, "but is not selected");
            Has(f.Reason, "Not all of Lenovo's checks could be run", "note in the reason");
        }

        public static void TestEvaluateArchitecture()
        {
            DeviceInfo d = Dev();
            CatalogResult r = OnePackage("g", "2", "1.0", null, null, "Display", null);
            r.Updates[0].Architecture = "arm64";
            UpdateFinding f = new LenovoCatalog().Evaluate(d, r, new FakeProbe())[0];
            Eq(UpdateState.NotApplicable, f.State, "other architecture");
            d.OsArchitecture = "arm64";
            Eq(UpdateState.Unknown, new LenovoCatalog().Evaluate(d, r, new FakeProbe())[0].State, "same architecture goes on");
        }

        public static void TestEvaluateSoftwareWithoutRuleIsUnknown()
        {
            UpdateFinding f = new LenovoCatalog().Evaluate(Dev(), OnePackage("sw", "1", "2.0", null, null, "Software", null), new FakeProbe())[0];
            Eq(UpdateState.Unknown, f.State, "no rule, no guess");
            Has(f.Reason, "no check", "reason");
        }

        // ---------- driver packs ----------

        public static void TestDriverPacks()
        {
            List<string> w = new List<string>();
            List<DriverPackInfo> l = LenovoDriverPacks.Parse(Fixture("catalogv2.xml"), w);
            Eq(4, l.Count, "three T14 entries and the X13s; ftp and the unnamed model are skipped");
            DriverPackInfo p = l[0];
            Eq(Vendor.Lenovo, p.Vendor, "vendor");
            Eq("ThinkPad T14 Gen 4 Type 21HD 21HE", p.Model, "model");
            Eq(2, p.SystemIds.Count, "two types");
            Is(p.SystemIds.Contains("21HD") && p.SystemIds.Contains("21HE"), "types");
            Eq("win11", p.Os, "os");
            Eq("24H2", p.Version, "version");
            Eq(new DateTime(2025, 3, 20), p.ReleaseDate.Value, "date attribute");
            Eq("https://download.lenovo.com/pccbbs/mobiles/tp_t14_gen4_mt21hd21he_w1164_24h2_202503.exe", p.Url, "url");
            Eq("tp_t14_gen4_mt21hd21he_w1164_24h2_202503.exe", p.FileName, "file name");
            Eq("x64", p.Arch, "architecture");
            Eq(new string('C', 64), p.Sha256, "sha256 from crc");
            Eq("%FILE% /VERYSILENT /DIR=\"%DIR%\" /EXTRACT=\"YES\"", p.ExtractCommand, "extract command");
            Eq(null, l[1].Sha256, "crc that is not a hash is ignored");
            Eq(null, l[1].ReleaseDate, "no date");
            Eq("win10", l[2].Os, "windows 10 pack");
            Eq(new string('D', 32), l[2].Md5, "md5 from crc");
            Is(l[2].Url.StartsWith("https://"), "http pack upgraded to https");
            Eq("arm64", l[3].Arch, "arm64 from the file name");
            Eq("ThinkPad X13s Gen 1", l[3].Model, "X13s");
            Eq(2, w.Count, "two warnings: " + string.Join("; ", w.ToArray()));
        }

        public static void TestDriverPacksForDevice()
        {
            List<DriverPackInfo> all = LenovoDriverPacks.Parse(Fixture("catalogv2.xml"), null);
            List<DriverPackInfo> mine = LenovoDriverPacks.ForDevice(all, Dev());
            Eq(3, mine.Count, "packs for 21HD");
            Eq("win11", mine[0].Os, "Windows 11 first");
            Eq("24H2", mine[0].Version, "newest first");
            Eq("23H2", mine[1].Version, "then older");
            Eq("win10", mine[2].Os, "Windows 10 last");
            DeviceInfo other = Dev(); other.SystemId = "ZZZZ";
            Eq(0, LenovoDriverPacks.ForDevice(all, other).Count, "no packs for another type");
            Eq(0, LenovoDriverPacks.ForDevice(null, Dev()).Count, "null list");
        }

        public static void TestDriverPacksLoadFromSource()
        {
            FakeSource s = new FakeSource();
            s.Texts[LenovoDriverPacks.DefaultUrl] = Fixture("catalogv2.xml");
            List<DriverPackInfo> l = LenovoDriverPacks.Load(s, null, CancellationToken.None, null);
            Eq(4, l.Count, "loaded");
            Eq("https://download.lenovo.com/cdrt/td/catalogv2.xml", s.Requests[0], "default address");
            List<string> w = new List<string>();
            Eq(0, LenovoDriverPacks.Parse("<ModelList><Model", w).Count, "broken list");
            Eq(1, w.Count, "warns");
        }
    }
}
