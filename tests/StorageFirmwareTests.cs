namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // SSD firmware packages: the model extractor, matching the drives of this PC, and the verdict.
    public static class StorageFirmwareTests
    {
        const string Url = "https://download.lenovo.com/pccbbs/mobiles/fwnva70_2_.xml";

        static CatalogUpdate Pkg(string id, string title, string desc, string version)
        {
            string xml = "<Package id=\"" + id + "\"><Title><Desc id=\"EN\">" + title + "</Desc></Title><Version>" + version + "</Version>"
                + (desc == null ? "" : "<Description><Desc id=\"EN\">" + desc + "</Desc></Description>")
                + "<ReleaseDate>2026-12-01</ReleaseDate><Severity type=\"1\"/><PackageType type=\"4\"/>"
                + "<Files><Installer><File><Name>" + id + ".exe</Name><CRC>" + new string('C', 64) + "</CRC><Size>1000</Size></File></Installer></Files>"
                + "<Install rc=\"0\"><Cmdline>" + id + ".exe /s</Cmdline></Install>"
                + "<DetectInstall><_ExternalDetection><Command>%PACKAGEPATH%\\" + id + "_detect.exe</Command><ReturnCode>0</ReturnCode></_ExternalDetection></DetectInstall></Package>";
            return LenovoCatalog.ParsePackage(xml, Url, "Storage", new List<string>());
        }

        static DiskInfo Disk(string model, string fw)
        {
            DiskInfo d = new DiskInfo();
            d.Model = model; d.FirmwareRevision = fw; d.BusType = "NVMe";
            return d;
        }

        static List<DiskInfo> One(string model, string fw)
        {
            List<DiskInfo> l = new List<DiskInfo>();
            l.Add(Disk(model, fw));
            return l;
        }

        static bool Has(List<StorageModelRef> l, string key)
        {
            foreach (StorageModelRef r in l) if (r.Key == key) return true;
            return false;
        }

        public static void TestExtractorRealisticTexts()
        {
            List<StorageModelRef> r = StorageModels.Extract("Firmware update for Samsung PM9A1a MZVL2512HDJD");
            T.Check(Has(r, "PM9A1A") && Has(r, "MZVL2512HDJD"), "Samsung name and code");
            T.Check(StorageModels.Brands("Samsung PM9A1a MZVL2512HDJD").Contains(StorageModels.Samsung), "Samsung brand");
            r = StorageModels.Extract("SK hynix PC801 HFS512GEJ9X115N");
            T.Check(Has(r, "PC801") && Has(r, "HFS512GEJ9X115N"), "SK hynix: " + r.Count);
            T.Check(StorageModels.Brands("SK hynix PC801 HFS512GEJ9X").Contains(StorageModels.Hynix), "SK hynix brand");
            r = StorageModels.Extract("KIOXIA XG8 KXG8AZNV512G");
            T.Check(Has(r, "XG8") && Has(r, "KXG8AZNV512G"), "KIOXIA");
            T.Check(StorageModels.Brands("TOSHIBA KXG60ZNV512G").Contains(StorageModels.Kioxia), "Toshiba is KIOXIA");
            r = StorageModels.Extract("Micron 3400 MTFDKBA512TFH");
            T.Check(Has(r, "3400") && Has(r, "MTFDKBA512TFH"), "Micron");
            T.Check(!Has(StorageModels.Extract("Version 3400 of the tool"), "3400"), "a number alone is no Micron model");
            r = StorageModels.Extract("WDC PC SN740 SDDPNQD-512G-1002");
            T.Check(Has(r, "SN740") && Has(r, "SDDPNQD512G1002".Substring(0, 7)) == false || Has(r, "SN740"), "WD name");
            T.Check(StorageModels.Brands("WDC PC SN740").Contains(StorageModels.Wd), "WD brand");
            r = StorageModels.Extract("NVMe\\SAMSUNG_MZVL2512HDJD-00BL7");
            T.Check(Has(r, "MZVL2512HDJD"), "from a hardware id style text");
            r = StorageModels.Extract("Micron_3400_MTFDKBA512TFH");
            T.Check(Has(r, "3400") && Has(r, "MTFDKBA512TFH"), "underscores");
            T.Equal(0, StorageModels.Extract("Lenovo NVMe Solid State Drive Firmware Update Utility").Count, "no model in a generic title");
            T.Equal(0, StorageModels.Brands("Lenovo NVMe Solid State Drive Firmware Update Utility").Count, "no maker in a generic title");
            T.Check(StorageModels.Same(StorageModels.Extract("MZVL2512")[0], StorageModels.Extract("MZVL2512HDJD")[0]), "a code prefix of 8 is the same family");
            T.Check(!StorageModels.Same(StorageModels.Extract("PM9A1")[0], StorageModels.Extract("PM9A1a")[0]), "PM9A1 is not PM9A1a");
        }

        public static void TestIsStoragePackage()
        {
            T.Check(StorageFirmware.IsStoragePackage(Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility - 11", null, "70.0")), "by title");
            CatalogUpdate u = Pkg("x", "Some Drive Tool", null, "1.0");
            T.Check(!StorageFirmware.IsStoragePackage(u), "category Storage alone is not enough");
            u.Title = "Samsung SSD Firmware Utility";
            T.Check(StorageFirmware.IsStoragePackage(u), "category Storage and SSD firmware");
            u.Category = "Audio";
            T.Check(!StorageFirmware.IsStoragePackage(u), "another category");
            u.Vendor = Vendor.Dell; u.Title = "Solid State Drive Firmware";
            T.Check(StorageFirmware.IsStoragePackage(u), "Dell too");
            u.Vendor = Vendor.Unknown;
            T.Check(!StorageFirmware.IsStoragePackage(u), "not for an unknown maker");
            CatalogUpdate dell = Other(Vendor.Dell, "Dell", "SK hynix PC711 NVMe SSD Firmware", "Storage", UpdateKind.Firmware, "11.2");
            T.Check(StorageFirmware.IsStoragePackage(dell), "Dell title with the drive and Firmware");
            dell.Title = "Intel Rapid Storage Technology Driver"; dell.Category = "Storage"; dell.Kind = UpdateKind.Driver;
            T.Check(!StorageFirmware.IsStoragePackage(dell), "a storage driver is not drive firmware");
            T.Check(!StorageFirmware.IsStoragePackage(Other(Vendor.HP, "sp1", "Intel Graphics Driver", "Graphics", UpdateKind.Driver, "1.0")), "HP driver");
        }

        public static void TestOtherMakerIsNotApplicable()
        {
            CatalogUpdate u = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a MZVL2512HDJD drives.", "70.0");
            StorageVerdict v = StorageFirmware.Check(u, One("SK hynix PC801 HFS512GEJ9X115N", "80001C00"), null);
            T.Equal(StorageResult.NotApplicable, v.Result, "another maker: " + v.Reason);
            T.Check(v.Reason.StartsWith("This update is for a Samsung SSD; this PC has an SK hynix SSD."), "plain words: " + v.Reason);
            T.Check(v.YourDrive.StartsWith("Your drive: SK hynix PC801 HFS512GEJ9X115N, firmware 80001C00."), "your drive: " + v.YourDrive);
        }

        public static void TestSameMakerOtherModel()
        {
            CatalogUpdate u = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a MZVL2512HDJD", "70.0");
            StorageVerdict v = StorageFirmware.Check(u, One("SAMSUNG MZVL21T0HCLR-00BL7", "GXA7801Q"), null);
            T.Equal(StorageResult.NotApplicable, v.Result, "same maker, other ordering code: " + v.Reason);
            v = StorageFirmware.Check(u, One("SAMSUNG SSD", "GXA7801Q"), null);
            T.Equal(StorageResult.Unsure, v.Result, "the drive gives no model to compare: " + v.Reason);
            // Name against code: not decisive.
            CatalogUpdate n = Pkg("fwnva71", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a", "70.0");
            v = StorageFirmware.Check(n, One("SAMSUNG MZVL2512HDJD-00BL7", "GXA7801Q"), null);
            T.Equal(StorageResult.Unsure, v.Result, "name against ordering code is not decisive: " + v.Reason);
        }

        public static void TestTwoDrivesOneMatches()
        {
            CatalogUpdate u = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a MZVL2512HDJD", "GXA7102Q");
            List<DiskInfo> two = One("SK hynix PC801 HFS512GEJ9X115N", "80001C00");
            two.Add(Disk("SAMSUNG MZVL2512HDJD-00BL7", "GXA7001Q"));
            StorageVerdict v = StorageFirmware.Check(u, two, null);
            T.Equal(StorageResult.Available, v.Result, "the Samsung drive matches and is older: " + v.Reason);
            T.Check(v.YourDrive.StartsWith("Your drives: "), "both drives shown: " + v.YourDrive);
        }

        public static void TestFirmwareCompare()
        {
            CatalogUpdate u = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a MZVL2512HDJD", "GXA7301Q");
            StorageVerdict v = StorageFirmware.Check(u, One("SAMSUNG MZVL2512HDJD-00BL7", "GXA7102Q"), null);
            T.Equal(StorageResult.Available, v.Result, "older firmware: " + v.Reason);
            T.Check(v.Reason.Contains("GXA7102Q") && v.Reason.Contains("GXA7301Q"), "both versions named: " + v.Reason);
            v = StorageFirmware.Check(u, One("SAMSUNG MZVL2512HDJD-00BL7", "GXA7301Q"), null);
            T.Equal(StorageResult.Installed, v.Result, "same firmware: " + v.Reason);
            v = StorageFirmware.Check(u, One("SAMSUNG MZVL2512HDJD-00BL7", "gxa7301q"), null);
            T.Equal(StorageResult.Installed, v.Result, "case does not matter");
            v = StorageFirmware.Check(u, One("SAMSUNG MZVL2512HDJD-00BL7", "GXA7401Q"), null);
            T.Equal(StorageResult.Installed, v.Result, "newer firmware: " + v.Reason);
            // Another family of letters: not comparable, falls through to the detection program.
            v = StorageFirmware.Check(u, One("SAMSUNG MZVL2512HDJD-00BL7", "HXA1000Q"), null);
            T.Equal(StorageResult.Unsure, v.Result, "different letters do not compare: " + v.Reason);
            v = StorageFirmware.Check(u, One("SAMSUNG MZVL2512HDJD-00BL7", null), null);
            T.Equal(StorageResult.Unsure, v.Result, "no firmware revision");
            // The package version is a number that has nothing to do with the firmware revision.
            CatalogUpdate p = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung MZVL2512HDJD", "70.0");
            v = StorageFirmware.Check(p, One("SAMSUNG MZVL2512HDJD-00BL7", "GXA7102Q"), null);
            T.Equal(StorageResult.Unsure, v.Result, "cannot compare 70.0 with GXA7102Q: " + v.Reason);
            T.Check(v.Reason.Contains("cannot compare"), "says so: " + v.Reason);
            p = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung MZVL2512HDJD. Firmware version GXA7301Q.", "70.0");
            v = StorageFirmware.Check(p, One("SAMSUNG MZVL2512HDJD-00BL7", "GXA7102Q"), null);
            T.Equal(StorageResult.Available, v.Result, "firmware version from the description: " + v.Reason);
        }

        public static void TestReadmeIsUsedOnlyWhenTheXmlNamesNoDrive()
        {
            CatalogUpdate u = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", null, "70.0");
            int asked = 0;
            Func<CatalogUpdate, string> readme = delegate (CatalogUpdate x) { asked++; return "This tool updates KIOXIA XG8 KXG8AZNV512G drives."; };
            StorageVerdict v = StorageFirmware.Check(u, One("Micron_3400_MTFDKBA512TFH", "P6CR"), readme);
            T.Equal(1, asked, "readme read");
            T.Equal(StorageResult.NotApplicable, v.Result, "KIOXIA package, Micron drive: " + v.Reason);
            T.Check(v.Reason.Contains("KIOXIA") && v.Reason.Contains("Micron"), "both makers named: " + v.Reason);
            CatalogUpdate named = Pkg("fwnva71", "Lenovo NVMe Solid State Drive Firmware Update Utility", "Samsung PM9A1a", "70.0");
            StorageFirmware.Check(named, One("Micron_3400_MTFDKBA512TFH", "P6CR"), readme);
            T.Equal(1, asked, "the XML names a drive: no readme");
            v = StorageFirmware.Check(u, One("Micron_3400_MTFDKBA512TFH", "P6CR"), null);
            T.Equal(StorageResult.Unsure, v.Result, "no readme, no model: Unsure");
            T.Check(v.YourDrive.Contains("Micron_3400_MTFDKBA512TFH, firmware P6CR"), "your drive is still shown: " + v.YourDrive);
        }

        public static void TestNoDisksOrNotStorage()
        {
            CatalogUpdate u = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "Samsung PM9A1a", "70.0");
            T.Check(StorageFirmware.Check(u, new List<DiskInfo>(), null) == null, "no disks known: nothing said");
            CatalogUpdate o = Pkg("x", "Lenovo Base Utility", null, "1.0");
            o.Category = "Utilities";
            T.Check(StorageFirmware.Check(o, One("SAMSUNG MZVL2512HDJD", "x"), null) == null, "not a storage package");
        }

        sealed class FakeDisks : IStorageInfo
        {
            public List<DiskInfo> L = new List<DiskInfo>();
            public bool Throw;
            public List<DiskInfo> Disks() { if (Throw) throw new InvalidOperationException("wmi"); return L; }
        }

        sealed class NullProbe : IDeviceProbe
        {
            public bool FileExists(string path) { return false; }
            public string FileVersion(string path) { return null; }
            public string RegistryValue(string key, string name, bool view64) { return null; }
            public bool RegistryKeyExists(string key, bool view64) { return false; }
        }

        static List<UpdateFinding> Scan(FakeDisks disks, params CatalogUpdate[] pkgs)
        {
            DeviceInfo dev = new DeviceInfo();
            dev.Vendor = Vendor.Lenovo; dev.SystemId = "21KS"; dev.OsBuild = 26200; dev.IsWindows11 = true;
            CatalogResult r = new CatalogResult();
            foreach (CatalogUpdate u in pkgs) r.Updates.Add(u);
            IStorageInfo saved = StorageFirmware.Source;
            try
            {
                StorageFirmware.Source = disks;
                return new LenovoCatalog().Evaluate(dev, r, new NullProbe());
            }
            finally { StorageFirmware.Source = saved; }
        }

        public static void TestCatalogShowsOnlyThePackageForThisDrive()
        {
            FakeDisks d = new FakeDisks();
            d.L.Add(Disk("SK hynix PC801 HFS512GEJ9X115N", "80001C00"));
            CatalogUpdate a = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a MZVL2512HDJD", "70.0");
            CatalogUpdate b = Pkg("fwnva80", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For SK hynix PC801 HFS512GEJ9X115N", "80.0");
            List<UpdateFinding> l = Scan(d, a, b);
            UpdateFinding fa = null, fb = null;
            foreach (UpdateFinding f in l) { if (f.Update.Id == "fwnva70") fa = f; if (f.Update.Id == "fwnva80") fb = f; }
            T.Check(fa != null && fa.State == UpdateState.NotApplicable, "the Samsung package is not applicable: " + (fa == null ? "missing" : fa.State + " " + fa.Reason));
            T.Check(fb != null && fb.State == UpdateState.Unknown, "the SK hynix package falls through to the detection program: " + (fb == null ? "missing" : fb.State + " " + fb.Reason));
            T.Check(fb != null && fb.Reason.Contains("Your drive: SK hynix PC801 HFS512GEJ9X115N, firmware 80001C00."), "your drive in the details: " + (fb == null ? "" : fb.Reason));
            T.Check(fb != null && fb.Update.Extra.ContainsKey("YourDrive"), "kept on the update too");
        }

        public static void TestCatalogAvailableIsNotPreselected()
        {
            FakeDisks d = new FakeDisks();
            d.L.Add(Disk("SAMSUNG MZVL2512HDJD-00BL7", "GXA7001Q"));
            CatalogUpdate a = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a MZVL2512HDJD", "GXA7301Q");
            List<UpdateFinding> l = Scan(d, a);
            T.Equal(1, l.Count, "one finding");
            T.Equal(UpdateState.Available, l[0].State, l[0].Reason);
            T.Check(!l[0].Selected, "drive firmware is never preselected");
            T.Equal("GXA7001Q", l[0].InstalledVersion, "installed firmware");
            d.L[0].FirmwareRevision = "GXA7301Q";
            l = Scan(d, Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a MZVL2512HDJD", "GXA7301Q"));
            T.Equal(UpdateState.UpToDate, l[0].State, l[0].Reason);
            T.Check(l[0].Reason.Contains("Your drive: SAMSUNG MZVL2512HDJD-00BL7, firmware GXA7301Q."), "your drive: " + l[0].Reason);
        }

        static CatalogUpdate Other(Vendor v, string id, string title, string cat, UpdateKind kind, string version)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = v; u.Id = id; u.Title = title; u.Category = cat; u.Kind = kind; u.Version = version;
            u.Severity = Severity.Recommended;
            return u;
        }

        static UpdateFinding Run(Vendor v, FakeDisks disks, CatalogUpdate u)
        {
            DeviceInfo dev = new DeviceInfo();
            dev.Vendor = v; dev.SystemId = "0BDA"; dev.OsBuild = 26200; dev.IsWindows11 = true;
            CatalogResult r = new CatalogResult();
            r.Updates.Add(u);
            IStorageInfo saved = StorageFirmware.Source;
            try
            {
                StorageFirmware.Source = disks;
                IVendorCatalog c = v == Vendor.Dell ? (IVendorCatalog)new DellCatalog() : new HpCatalog();
                List<UpdateFinding> l = c.Evaluate(dev, r, new NullProbe());
                return l.Count == 1 ? l[0] : null;
            }
            finally { StorageFirmware.Source = saved; }
        }

        public static void TestDellAndHpOtherMakerIsNotApplicable()
        {
            FakeDisks d = new FakeDisks();
            d.L.Add(Disk("SAMSUNG MZVL2512HDJD-00BL7", "GXA7001Q"));
            CatalogUpdate dell = Other(Vendor.Dell, "ABC12", "SK hynix PC711 NVMe SSD Firmware", "Storage", UpdateKind.Firmware, "11.2");
            UpdateFinding f = Run(Vendor.Dell, d, dell);
            T.Check(f != null && f.State == UpdateState.NotApplicable, "Dell, other maker: " + (f == null ? "none" : f.State + " " + f.Reason));
            T.Check(f != null && f.Reason.Contains("this PC has a Samsung SSD") && f.Reason.Contains("Your drive: SAMSUNG MZVL2512HDJD-00BL7, firmware GXA7001Q."), "Dell text: " + (f == null ? "" : f.Reason));
            CatalogUpdate hp = Other(Vendor.HP, "sp160999", "SK hynix PC711 NVMe SSD Firmware", "Storage", UpdateKind.Firmware, "11.2");
            f = Run(Vendor.HP, d, hp);
            T.Check(f != null && f.State == UpdateState.NotApplicable, "HP, other maker: " + (f == null ? "none" : f.State + " " + f.Reason));
        }

        public static void TestDellAndHpMatchingDriveIsComparedAndNotPreselected()
        {
            FakeDisks d = new FakeDisks();
            d.L.Add(Disk("SAMSUNG MZVL2512HDJD-00BL7", "GXA7001Q"));
            foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP })
            {
                CatalogUpdate u = Other(v, "X1", "Samsung PM9A1a MZVL2512HDJD SSD Firmware", "Storage", UpdateKind.Firmware, "GXA7301Q");
                UpdateFinding f = Run(v, d, u);
                T.Check(f != null && f.State == UpdateState.Available, v + " available: " + (f == null ? "none" : f.State + " " + f.Reason));
                T.Check(f != null && !f.Selected, v + " drive firmware is never preselected");
                T.Check(f != null && f.InstalledVersion == "GXA7001Q", v + " installed firmware");
                CatalogUpdate same = Other(v, "X2", "Samsung PM9A1a MZVL2512HDJD SSD Firmware", "Storage", UpdateKind.Firmware, "GXA7001Q");
                f = Run(v, d, same);
                T.Check(f != null && f.State == UpdateState.UpToDate && f.Reason.Contains("Your drive:"), v + " same firmware: " + (f == null ? "none" : f.State + " " + f.Reason));
            }
        }

        public static void TestDellAndHpWithoutDiskInfoGoOnAsBefore()
        {
            CatalogUpdate dell = Other(Vendor.Dell, "ABC12", "SK hynix PC711 NVMe SSD Firmware", "Storage", UpdateKind.Firmware, "11.2");
            UpdateFinding f = Run(Vendor.Dell, new FakeDisks(), dell);
            T.Check(f != null && f.State == UpdateState.Unknown, "no disks: the old check decides: " + (f == null ? "none" : f.State + " " + f.Reason));
            CatalogUpdate bios = Other(Vendor.Dell, "B1", "Dell Latitude BIOS", "BIOS", UpdateKind.Bios, "1.5.0");
            FakeDisks d = new FakeDisks();
            d.L.Add(Disk("SAMSUNG MZVL2512HDJD-00BL7", "GXA7001Q"));
            f = Run(Vendor.Dell, d, bios);
            T.Check(f != null && f.Reason != null && !f.Reason.Contains("Your drive"), "a BIOS is not touched");
        }

        public static void TestDiskReadFailureIsHarmless()
        {
            FakeDisks d = new FakeDisks();
            d.Throw = true;
            CatalogUpdate a = Pkg("fwnva70", "Lenovo NVMe Solid State Drive Firmware Update Utility", "For Samsung PM9A1a", "70.0");
            List<UpdateFinding> l = Scan(d, a);
            T.Equal(UpdateState.Unknown, l[0].State, "falls through: " + l[0].Reason);
        }

        public static void TestPatcherWithEmptyCheck()
        {
            // Empty DetectInstall: plain words about System Update.
            string xml = "<Package id=\"tpqm\"><Title><Desc id=\"EN\">TrackPoint Quick Menu Assistant Patcher</Desc></Title><Version>1.1.29.0</Version><PackageType type=\"2\"/>"
                + "<Files><Installer><File><Name>tpqm.exe</Name><CRC>" + new string('C', 64) + "</CRC><Size>1000</Size></File></Installer></Files>"
                + "<Install rc=\"0\"><Cmdline>tpqm.exe /s</Cmdline></Install><DetectInstall/><Dependencies><_OS>WIN11</_OS></Dependencies></Package>";
            CatalogUpdate u = LenovoCatalog.ParsePackage(xml, "https://download.lenovo.com/pccbbs/mobiles/tpqm.xml", "Input", new List<string>());
            List<UpdateFinding> l = Scan(new FakeDisks(), u);
            T.Equal(UpdateState.Unknown, l[0].State, "still Not sure: " + l[0].Reason);
            T.Check(l[0].Reason.Contains("Lenovo System Update") && l[0].Reason.Contains("never installs it on its own"), "plain words: " + l[0].Reason);

            // A patcher whose Dependencies hold an upper version bound on a file that is there now: still needed, never preselected.
            string dep = "<Dependencies><_OS>WIN11</_OS><_FileVersion><File>%PROGRAMFILES%\\Lenovo\\tp.exe</File><Version>^1.2</Version></_FileVersion></Dependencies>";
            xml = xml.Replace("<Dependencies><_OS>WIN11</_OS></Dependencies>", dep);
            u = LenovoCatalog.ParsePackage(xml, "https://download.lenovo.com/pccbbs/mobiles/tpqm.xml", "Input", new List<string>());
            DeviceInfo dev = new DeviceInfo();
            dev.Vendor = Vendor.Lenovo; dev.SystemId = "21KS"; dev.OsBuild = 26200; dev.IsWindows11 = true;
            CatalogResult r = new CatalogResult();
            r.Updates.Add(u);
            List<UpdateFinding> l2 = new LenovoCatalog().Evaluate(dev, r, new FileProbe("1.1"));
            T.Equal(UpdateState.Available, l2[0].State, "version marker says it is needed: " + l2[0].Reason);
            T.Check(!l2[0].Selected, "not selected");
            l2 = new LenovoCatalog().Evaluate(dev, r, new FileProbe("1.5"));
            T.Equal(UpdateState.Unknown, l2[0].State, "file above the bound: left Not sure: " + l2[0].Reason);
        }

        sealed class FileProbe : IDeviceProbe
        {
            readonly string version;
            public FileProbe(string v) { version = v; }
            public bool FileExists(string path) { return true; }
            public string FileVersion(string path) { return version; }
            public string RegistryValue(string key, string name, bool view64) { return null; }
            public bool RegistryKeyExists(string key, bool view64) { return false; }
        }
    }
}
