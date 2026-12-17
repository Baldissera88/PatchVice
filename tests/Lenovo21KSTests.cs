namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // The 21KS (ThinkPad P16s Gen 3) scan from tests/fixtures/lenovo-real/21KS-scan-output.txt, rebuilt with package rules
    // written from LSUClient's reading of the Lenovo XML and the reasons in that scan. The package rules are reconstructions
    // (the real package XML could not be fetched), the installed versions, dates and BIOS are the ones the scan reports.
    public static class Lenovo21KSTests
    {
        const string Pcc = "https://download.lenovo.com/pccbbs/mobiles/";
        const string WinDeps = "<Dependencies><_OS>WIN11</_OS></Dependencies>";

        static CatalogUpdate Pkg(string id, string title, string version, string type, string detect, string deps, string category)
        {
            List<string> w = new List<string>();
            CatalogUpdate u = LenovoCatalog.ParsePackage("<Package id=\"" + id + "\"><Title><Desc id=\"EN\">" + title + "</Desc></Title><Version>" + version + "</Version>"
                + "<ReleaseDate>2026-12-11</ReleaseDate><Severity type=\"2\"/><PackageType type=\"" + type + "\"/>"
                + "<Files><Installer><File><Name>" + id + ".exe</Name><CRC>" + new string('C', 64) + "</CRC></File></Installer></Files>"
                + "<Install rc=\"0\"><Cmdline>" + id + ".exe /s</Cmdline></Install>"
                + detect + deps + "</Package>", Pcc + id + ".xml", category, w);
            if (u == null) throw new Exception("not parsed " + id);
            return u;
        }

        static void Add(InstalledDriver d, params string[] ids) { d.HardwareIds.AddRange(ids); }

        static InstalledDriver Drv(DeviceInfo dev, string name, string version, string date, params string[] ids)
        {
            InstalledDriver d = new InstalledDriver();
            d.DeviceName = name; d.DriverVersion = version; d.DriverDate = Versions.ParseDate(date);
            Add(d, ids);
            dev.Drivers.Add(d);
            return d;
        }

        static DeviceInfo Device()
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = Vendor.Lenovo; d.Manufacturer = "LENOVO"; d.Model = "21KS0012MX"; d.SystemId = "21KS";
            d.BiosVersionRaw = "R2DET44W (1.29 )"; d.BiosVersion = "1.29";
            d.OsBuild = 26200; d.IsWindows11 = true; d.OsCaption = "Microsoft Windows 11 Enterprise"; d.OsArchitecture = "x64"; d.OsLanguage = "en-US";
            Drv(d, "Lenovo Base Utility", "10.18.2609.3", "2026-10-27", "ACPI\\VEN_LEN&DEV_0001");
            Drv(d, "Lenovo Power and Battery", "10.2.5.3", "2026-06-03", "ACPI\\VEN_LEN&DEV_0002");
            Drv(d, "ThinkPad Monitor File", "6.14.32.0", "2026-04-22", "MONITOR\\LEN40A2");
            Drv(d, "Intel Smart Sound", "20.40.12741.9", "2026-03-01", "INTELAUDIO\\CTLR_DEV_7E28&LINKTYPE_01");
            Drv(d, "Intel HID Event Filter", "2.2.2.18", "2026-06-01", "ACPI\\VEN_INT&DEV_1052");
            Drv(d, "Intel Serial IO I2C", "30.100.2527.40", "2026-06-01", "PCI\\VEN_8086&DEV_7E78");
            Drv(d, "Intel Chipset", "10.1.47.12", "2026-06-01", "PCI\\VEN_8086&DEV_7E00");
            Drv(d, "Lenovo Smart Standby", "4.3.13.0", "2025-11-13", "ACPI\\VEN_LEN&DEV_0005");
            Drv(d, "Intel ME Interface", "2632.10.6.0", "2026-08-02", "PCI\\VEN_8086&DEV_7E70&SUBSYS_22F217AA&REV_20", "PCI\\VEN_8086&DEV_7E70&SUBSYS_22F217AA", "PCI\\VEN_8086&DEV_7E70");
            return d;
        }

        static string Hw(string id) { return "<HardwareID>" + id.Replace("&", "&amp;") + "</HardwareID>"; }
        static string Drv(string id, string rule) { return "<DetectInstall><_Driver>" + Hw(id) + rule + "</_Driver></DetectInstall>"; }

        static List<UpdateFinding> Scan()
        {
            CatalogResult r = new CatalogResult();
            string build = "<Dependencies><_OS>WIN11</_OS><_WindowsBuildVersion><Version>22621^</Version></_WindowsBuildVersion></Dependencies>";
            r.Updates.Add(Pkg("base", "Lenovo Base Utility - 10 (1607 or Later)/11", "10.17.2606.3", "2", Drv("ACPI\\VEN_LEN&DEV_0001", "<Date>2026-07-10</Date>"), WinDeps, "Utilities"));
            r.Updates.Add(Pkg("power", "Lenovo Power and Battery Driver - 10 (1703 or Later)/11", "10.2.4.15", "2", Drv("ACPI\\VEN_LEN&DEV_0002", "<Date>2026-02-04</Date>"), WinDeps, "Power"));
            r.Updates.Add(Pkg("monitor", "ThinkPad Monitor File - 10 (21H2 or Later)/11 (22H2 or Later)", "6.14.27.0", "2", Drv("MONITOR\\LEN40A2", "<Date>2025-08-01</Date>"), build, "Display"));
            r.Updates.Add(Pkg("realtek", "Realtek Audio Driver - 10 (21H2 or Later)/11 (22H2 or Later)", "6.0.10007.1",  "2",
                Drv("HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257", "<Version>6.0.10007.1^</Version>"),
                "<Dependencies><_WindowsBuildVersion><Version>22621^</Version></_WindowsBuildVersion><_PnPID>INTELAUDIO\\CTLR_DEV_7E28</_PnPID></Dependencies>".Replace("INTELAUDIO\\CTLR", "INTELAUDIO\\CTLR"), "Audio"));
            r.Updates.Add(Pkg("hid", "Intel HID Event Filter Driver - 11", "2.2.2.20", "2", Drv("ACPI\\VEN_INT&DEV_1052", "<Version>2.2.2.20^</Version>"), build, "System"));
            r.Updates.Add(Pkg("serialio", "Intel Serial IO Driver - 10 (22H2 or Later)/11", "30.100.2627.28", "2", Drv("PCI\\VEN_8086&DEV_7E78", "<Version>30.100.2627.28^</Version>"), build, "System"));
            r.Updates.Add(Pkg("chipset", "Intel(R) Chipset Device Software - 10 (20H2 or Later)/11 (21H2 or Later)", "10.1.19900.8599", "2", Drv("PCI\\VEN_8086&DEV_7E00", "<Version>10.1.47.12^</Version>"), build, "System"));
            r.Updates.Add(Pkg("standby", "Lenovo Smart Standby - 10 (1703 or Later)/11 (21H2 or Later)", "4.3.13.0", "2",
                "<DetectInstall><_Driver>" + Hw("ACPI\\VEN_LEN&DEV_0005") + "<Date>2025-11-13</Date></_Driver></DetectInstall>", build, "Power"));
            // Two ME firmware packages for the same device: the newer one stays.
            string me1 = "<DetectInstall><_Firmware><HardwareIDs>" + "PCI\\VEN_8086&amp;DEV_7E70&amp;SUBSYS_22F217AA&amp;REV_20" + "</HardwareIDs><Version hex2dec=\"True\">10^</Version></_Firmware></DetectInstall>";
            string me2 = me1.Replace("10^", "20^");
            r.Updates.Add(Pkg("me1", "Intel Management Engine Firmware - 10 (21H2 or Later)/11 (23H2 or Later)", "18.0.15.2515", "4", me1, build, "Firmware"));
            r.Updates.Add(Pkg("me2", "Intel Management Engine Firmware - 10 (21H2 or Later)/11 (23H2 or Later)", "18.1.21.2911", "4", me2, build, "Firmware"));
            // A firmware device this PC does not have.
            r.Updates.Add(Pkg("batt", "Lenovo Battery Firmware Update Utility - 10/11", "1.0.0", "4",
                "<DetectInstall><_Firmware><HardwareIDs>ACPI\\VEN_LEN&amp;DEV_BATT&amp;REV_01</HardwareIDs><Version>1</Version></_Firmware></DetectInstall>", WinDeps, "Firmware"));
            // Empty install check, own detection program: two SSD packages for different models stay, both unknown.
            string ext1 = "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">detect80.exe</_ExternalDetection></Dependencies>";
            string ext2 = "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">detect70.exe</_ExternalDetection></Dependencies>";
            r.Updates.Add(Pkg("ssd80", "Lenovo NVMe Solid State Drive Firmware Update Utility - 10 (21H1 or Later)/11", "80.0", "4", "<DetectInstall/>", ext1, "Firmware"));
            r.Updates.Add(Pkg("ssd70", "Lenovo NVMe Solid State Drive Firmware Update Utility - 10 (21H1 or Later)/11 (21H2 or Later)", "70.0", "4", "<DetectInstall/>", ext2, "Firmware"));
            // The same dock tool listed for two Windows ranges: one stays.
            r.Updates.Add(Pkg("dock1", "ThinkPad Thunderbolt 4 Smart Dock Firmware Update Tool - 10 (1809 or Later)/11 (21H2 or Later)", "v1.0.14", "4", "<DetectInstall/>",
                "<Dependencies><_OS>WIN10</_OS><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">dock.exe</_ExternalDetection></Dependencies>", "Dock Firmware"));
            r.Updates.Add(Pkg("dock2", "ThinkPad Thunderbolt 4 Smart Dock Firmware Update Tool - 11 (21H2 or Later)", "v1.0.14", "4", "<DetectInstall/>",
                "<Dependencies><_OS>WIN11</_OS><_ExternalDetection rc=\"0\">dock.exe</_ExternalDetection></Dependencies>", "Dock Firmware"));
            r.Updates.Add(Pkg("trackpoint", "TrackPoint Quick Menu Assistant Patcher - 10 (20H2 or Later)/11 (21H2 or Later)", "1.1.29.0", "2", "<DetectInstall/>", build, "Input"));
            return new LenovoCatalog().Evaluate(Device(), r, new NullProbe());
        }

        sealed class NullProbe : IDeviceProbe
        {
            public bool FileExists(string path) { return false; }
            public string FileVersion(string path) { return null; }
            public string RegistryValue(string key, string name, bool view64) { return null; }
            public bool RegistryKeyExists(string key, bool view64) { return false; }
        }

        static UpdateFinding F(List<UpdateFinding> l, string id)
        {
            foreach (UpdateFinding f in l) if (f.Update.Id == id) return f;
            return null;
        }

        static void State(List<UpdateFinding> l, string id, UpdateState want)
        {
            UpdateFinding f = F(l, id);
            T.Check(f != null, id + " is in the scan");
            if (f != null) T.Check(f.State == want, id + ": expected " + want + ", got " + f.State + " (" + f.Reason + ")");
        }

        public static void TestScan21KS()
        {
            List<UpdateFinding> l = Scan();
            State(l, "base", UpdateState.UpToDate);
            State(l, "power", UpdateState.UpToDate);
            State(l, "monitor", UpdateState.UpToDate);
            State(l, "realtek", UpdateState.NotApplicable);
            State(l, "hid", UpdateState.Available);
            State(l, "serialio", UpdateState.Available);
            State(l, "chipset", UpdateState.UpToDate);
            State(l, "standby", UpdateState.UpToDate);
            State(l, "batt", UpdateState.NotApplicable);
            State(l, "ssd80", UpdateState.Unknown);
            State(l, "ssd70", UpdateState.Unknown);
            State(l, "trackpoint", UpdateState.Unknown);
            T.Check(F(l, "realtek").Reason.Contains("no device with the hardware id HDAUDIO\\FUNC_01&VEN_10EC&DEV_0257"), "Realtek reason: " + F(l, "realtek").Reason);
            T.Check(F(l, "base").Reason.Contains("Driver date 27 Oct 2026 is 2026-07-10 or newer"), "date rule in words: " + F(l, "base").Reason);
            T.Check(F(l, "hid").Selected, "HID is selected, no check is missing any more: " + F(l, "hid").Reason);
            T.Check(F(l, "ssd80").Reason.Contains("Lenovo gives no install check for this package."), "empty DetectInstall: " + F(l, "ssd80").Reason);
            T.Check(!F(l, "hid").Reason.Contains("_WindowsBuildVersion"), "build rule is known now");
            // Duplicates: ME firmware (same device) and the dock tool (same detection) keep the newest / one; the SSDs differ.
            T.Check(F(l, "me1") == null && F(l, "me2") != null, "one ME firmware, the newer");
            T.Equal(UpdateState.UpToDate, F(l, "me2").State, "ME firmware revision 0x20 satisfies 20^ in hex");
            State(l, "dock1", UpdateState.NotApplicable);
            State(l, "dock2", UpdateState.NotApplicable);
            T.Equal("This dock is not connected to this PC.", F(l, "dock2").Reason, "no dock on this PC");
            T.Check(F(l, "ssd80") != null && F(l, "ssd70") != null, "both SSD tools stay");
            T.Equal("Intel HID Event Filter Driver", F(l, "hid").Update.Title, "friendly title");
            T.Equal("Lenovo Base Utility", F(l, "base").Update.Title, "friendly title with 10/11");
            T.Equal("Lenovo Base Utility - 10 (1607 or Later)/11", F(l, "base").Update.Extra["RawTitle"], "raw title kept");
        }

        public static void TestFriendlyTitle()
        {
            T.Equal("Lenovo Battery Firmware Update Utility", LenovoCatalog.FriendlyTitle("Lenovo Battery Firmware Update Utility - 10/11"), "10/11");
            T.Equal("Intel Graphics Driver", LenovoCatalog.FriendlyTitle("Intel Graphics Driver - 10 (21H2 or Later)/11"), "10 (..)/11");
            T.Equal("X", LenovoCatalog.FriendlyTitle("X - 11 (21H2 or Later)"), "11 (..)");
            T.Equal("BIOS Update Utility (Windows 10/11) - ThinkPad T14 Gen 4", LenovoCatalog.FriendlyTitle("BIOS Update Utility (Windows 10/11) - ThinkPad T14 Gen 4"), "no suffix");
        }

        static string Bld(string spec, int build, int? ubr)
        {
            DeviceInfo d = Device(); d.OsBuild = build; d.OsRevision = ubr;
            return LenovoRules.Evaluate("<_WindowsBuildVersion><Version>" + spec + "</Version></_WindowsBuildVersion>", d, new NullProbe()).Value.ToString();
        }

        public static void TestWindowsBuildVersionRule()
        {
            T.Equal("True", Bld("22621^", 26200, null), "build at least");
            T.Equal("False", Bld("26300^", 26200, null), "build too low");
            T.Equal("True", Bld("^26200", 26200, null), "build at most");
            T.Equal("True", Bld("22621^26100", 22631, null), "range");
            T.Equal("False", Bld("22621^26100", 26200, null), "range, above");
            T.Equal("True", Bld("10.0.22621.0^", 26200, null), "full form, build decides");
            T.Equal("Unsupported", Bld("10.0.26200.5000^", 26200, null), "revision unknown and it matters");
            T.Equal("True", Bld("10.0.26200.0^", 26200, null), "revision 0 or more is always true");
            T.Equal("True", Bld("10.0.26200.5000^", 26200, 8000), "revision known");
            T.Equal("False", Bld("10.0.26200.5000^", 26200, 4000), "revision known, too low");
        }

        public static void TestFirmwareRule()
        {
            DeviceInfo d = Device();
            string id = "PCI\\VEN_8086&amp;DEV_7E70&amp;SUBSYS_22F217AA&amp;REV_20";
            Func<string, string> run = delegate (string v) { return LenovoRules.Evaluate("<_Firmware><HardwareIDs>" + id + "</HardwareIDs><Version" + v + "</Version></_Firmware>", d, new NullProbe()).Value.ToString(); };
            T.Equal("True", run(" hex2dec=\"True\">20"), "hex equal");
            T.Equal("False", run(" hex2dec=\"True\">21^"), "hex at least, too low");
            T.Equal("True", run(" hex2dec=\"True\">1F^"), "hex at least");
            T.Equal("True", run(">32"), "decimal 32 is 0x20");
            T.Equal("True", run(">^32"), "at most");
            RuleResult none = LenovoRules.Evaluate("<_Firmware><HardwareIDs>PCI\\VEN_1&amp;DEV_2&amp;REV_01</HardwareIDs><Version>1</Version></_Firmware>", d, new NullProbe());
            T.Equal(RuleValue.False, none.Value, "no such device");
            T.Check(none.NoDevice, "marked as no device");
            Drv(d, "No revision", "1", "2026-01-01", "PCI\\VEN_9&DEV_9");
            RuleResult nrev = LenovoRules.Evaluate("<_Firmware><HardwareIDs>PCI\\VEN_9&amp;DEV_9</HardwareIDs><Version>1</Version></_Firmware>", d, new NullProbe());
            T.Equal(RuleValue.Unsupported, nrev.Value, "revision cannot be read");
            T.Check(nrev.Explanation.Contains("firmware version, which PatchVice can't read yet"), "reason: " + nrev.Explanation);
        }
    }
}
