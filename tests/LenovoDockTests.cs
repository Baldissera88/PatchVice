namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // Lenovo packages listed twice with no usable check, and dock firmware on a PC without the dock.
    public static class LenovoDockTests
    {
        sealed class NullProbe : IDeviceProbe
        {
            public bool FileExists(string path) { return false; }
            public string FileVersion(string path) { return null; }
            public string RegistryValue(string key, string name, bool view64) { return null; }
            public bool RegistryKeyExists(string key, bool view64) { return false; }
        }

        static CatalogUpdate Pkg(string id, string title, string version, string deps)
        {
            List<string> w = new List<string>();
            CatalogUpdate u = LenovoCatalog.ParsePackage("<Package id=\"" + id + "\"><Title><Desc id=\"EN\">" + title + "</Desc></Title><Version>" + version + "</Version>"
                + "<ReleaseDate>2026-12-11</ReleaseDate><Severity type=\"2\"/><PackageType type=\"4\"/>"
                + "<Files><Installer><File><Name>" + id + ".exe</Name><CRC>" + new string('C', 64) + "</CRC></File></Installer></Files>"
                + "<Install rc=\"0\"><Cmdline>" + id + ".exe /s</Cmdline></Install><DetectInstall/>" + deps + "</Package>",
                "https://download.lenovo.com/pccbbs/mobiles/" + id + ".xml", "Dock Firmware", w);
            if (u == null) throw new Exception("not parsed " + id);
            return u;
        }

        static DeviceInfo Device(bool win11)
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Lenovo; d.Manufacturer = "LENOVO"; d.Model = "21KS0012MX"; d.SystemId = "21KS";
            d.OsBuild = win11 ? 26200 : 19045; d.IsWindows11 = win11; d.OsArchitecture = "x64"; d.OsLanguage = "en-US";
            InstalledDriver x = new InstalledDriver();
            x.DeviceName = "Intel Chipset"; x.DriverVersion = "1.0"; x.HardwareIds.Add("PCI\\VEN_8086&DEV_7E00");
            d.Drivers.Add(x);
            return d;
        }

        static InstalledDriver Usb(DeviceInfo d, string name, string maker, params string[] ids)
        {
            InstalledDriver x = new InstalledDriver();
            x.DeviceName = name; x.Manufacturer = maker; x.DriverVersion = "1.0";
            x.HardwareIds.AddRange(ids);
            d.Drivers.Add(x);
            return x;
        }

        static List<UpdateFinding> Scan(DeviceInfo d, params CatalogUpdate[] us)
        {
            CatalogResult r = new CatalogResult();
            r.Updates.AddRange(us);
            return new LenovoCatalog().Evaluate(d, r, new NullProbe());
        }

        const string Title = "ThinkPad Thunderbolt 4 Smart Dock Firmware Update Tool";

        public static void TestTwinsWithDifferentDetection()
        {
            CatalogUpdate a = Pkg("both", Title + " - 10 (1809 or Later)/11 (21H2 or Later)", "v1.0.14",
                "<Dependencies><_OS>WIN10</_OS><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">detect.exe /a</_ExternalDetection></Dependencies>");
            CatalogUpdate b = Pkg("w11", Title + " - 11 (21H2 or Later)", "v1.0.14",
                "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">detect.exe /b</_ExternalDetection></Dependencies>");
            DeviceInfo d = Device(true);
            Usb(d, "ThinkPad Thunderbolt 4 Dock", "Lenovo", "USB\\VID_17EF&PID_30B4");
            List<UpdateFinding> l = Scan(d, a, b);
            T.Equal(1, l.Count, "the same title and version is listed once");
            T.Check(l.Count == 1 && l[0].Update.Id == "w11" && l[0].State == UpdateState.Unknown, "the Windows 11 entry stays on Windows 11, still unknown with the dock connected");
            l = Scan(d, b, a);
            T.Check(l.Count == 1 && l[0].Update.Id == "w11", "the order does not matter");
            DeviceInfo d10 = Device(false);
            Usb(d10, "ThinkPad Thunderbolt 4 Dock", "Lenovo", "USB\\VID_17EF&PID_30B4");
            l = Scan(d10, b, a);
            T.Check(l.Count == 2 || (l.Count == 1 && l[0].Update.Id == "both"), "on Windows 10 the Windows 11 entry is not preferred");
            CatalogUpdate c = Pkg("newer", Title + " - 11 (21H2 or Later)", "v1.0.15",
                "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">detect.exe /b</_ExternalDetection></Dependencies>");
            l = Scan(d, a, c);
            T.Equal(2, l.Count, "another version is another package");
        }

        public static void TestDockNotConnected()
        {
            CatalogUpdate none = Pkg("nolist", Title + " - 11", "v1.0.14", "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">detect.exe</_ExternalDetection></Dependencies>");
            DeviceInfo d = Device(true);
            List<UpdateFinding> l = Scan(d, none);
            T.Check(l.Count == 1 && l[0].State == UpdateState.NotApplicable && l[0].Reason == "This dock is not connected to this PC.", "no dock: not applicable");
            Usb(d, "USB Composite Device", "Lenovo", "USB\\VID_17EF&PID_3070");
            l = Scan(d, none);
            T.Check(l[0].State == UpdateState.Unknown, "a Lenovo dock by its USB id: unknown");
            d = Device(true);
            Usb(d, "ThinkPad USB-C Dock Gen2", "Lenovo", "USB\\VID_9999&PID_0001");
            l = Scan(d, none);
            T.Check(l[0].State == UpdateState.Unknown, "a Lenovo dock by its name: unknown");
            d = Device(true);
            Usb(d, "Generic Dock", "Other", "USB\\VID_9999&PID_0001");
            Usb(d, "Lenovo mouse", "Lenovo", "USB\\VID_17EF&PID_6000");
            l = Scan(d, none);
            T.Check(l[0].State == UpdateState.NotApplicable, "another maker's dock and a Lenovo mouse are no Lenovo dock");

            // The package lists its ids: only those count.
            CatalogUpdate listed = Pkg("listed", Title + " - 11", "v1.0.14", "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">detect.exe VID_17EF&amp;PID_30B4</_ExternalDetection></Dependencies>");
            d = Device(true);
            Usb(d, "ThinkPad USB-C Dock Gen2", "Lenovo", "USB\\VID_17EF&PID_3070");
            l = Scan(d, listed);
            T.Check(l[0].State == UpdateState.NotApplicable, "a different Lenovo dock than the listed one");
            Usb(d, "ThinkPad Thunderbolt 4 Dock", "Lenovo", "USB\\VID_17EF&PID_30B4&REV_0123");
            l = Scan(d, listed);
            T.Check(l[0].State == UpdateState.Unknown, "the listed dock is connected");

            // No device list at all: nothing is hidden.
            DeviceInfo empty = Device(true);
            empty.Drivers.Clear();
            l = Scan(empty, none);
            T.Check(l[0].State == UpdateState.Unknown, "without a device list the update stays unknown");

            // Not a dock package: untouched.
            CatalogUpdate ssd = Pkg("ssd", "Lenovo NVMe Solid State Drive Firmware Update Utility - 11", "80.0", "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">d.exe</_ExternalDetection></Dependencies>");
            ssd.Category = "Firmware";
            l = Scan(Device(true), ssd);
            T.Check(l[0].State == UpdateState.Unknown, "other firmware without a check stays unknown");
        }
    }
}
