namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using Microsoft.Win32;

    public static class InventoryTests
    {
        public static void TestDellSystemId()
        {
            T.Equal("0BDA", InventoryRules.DellSystemId("0bda", null), "plain sku");
            T.Equal("0BDA", InventoryRules.DellSystemId("", "0BDA"), "wmi fallback");
            T.Equal("0BDA", InventoryRules.DellSystemId("Latitude 7440 (0bda)", null), "sku in brackets");
            T.Equal("0BDA", InventoryRules.DellSystemId("Latitude 7440", "0BDA"), "second source hex wins over a name");
            T.Equal("Latitude 7440", InventoryRules.DellSystemId("Latitude 7440", null), "raw when nothing hex");
            T.Check(InventoryRules.DellSystemId(null, "To Be Filled By O.E.M.") == null, "placeholder is nothing");
        }

        public static void TestHpAndLenovoIds()
        {
            T.Equal("8B41", InventoryRules.HpSystemId("8b41", null), "hp board");
            T.Equal("8B41", InventoryRules.HpSystemId("Some Board", "8B41"), "hp wmi hex preferred");
            T.Equal("21HD", InventoryRules.LenovoMachineType("21HD0013GE", null), "mtm");
            T.Equal("20XW", InventoryRules.LenovoMachineType(null, "20xw0004ge"), "from sku");
            T.Check(InventoryRules.LenovoMachineType("AB", null) == null, "too short");
        }

        public static void TestFriendlyModel()
        {
            T.Equal("ThinkPad T14 Gen 4", InventoryRules.FriendlyModel(Vendor.Lenovo, "21HD0013GE", "ThinkPad T14 Gen 4"), "lenovo version");
            T.Equal("21HD0013GE", InventoryRules.FriendlyModel(Vendor.Lenovo, "21HD0013GE", "None"), "lenovo none");
            T.Equal("HP EliteBook 840 G10 Notebook PC", InventoryRules.FriendlyModel(Vendor.HP, "HP EliteBook 840 G10 Notebook PC", null), "hp");
            T.Equal("HP EliteBook 840 G10", InventoryRules.FriendlyModel(Vendor.HP, "HP HP EliteBook 840 G10", null), "hp duplicate");
            T.Equal("Latitude 7440", InventoryRules.FriendlyModel(Vendor.Dell, "Dell Inc. Latitude 7440", null), "dell inc prefix");
            T.Equal("Dell Pro 14", InventoryRules.FriendlyModel(Vendor.Dell, "Dell Pro 14", null), "dell pro stays");
        }

        public static void TestArchAndVirtual()
        {
            T.Equal("x64", InventoryRules.ArchFromProcessor("AMD64"), "amd64");
            T.Equal("arm64", InventoryRules.ArchFromProcessor("ARM64"), "arm64");
            T.Equal("x86", InventoryRules.ArchFromProcessor("x86"), "x86");
            T.Check(InventoryRules.ArchFromProcessor("weird") == null, "unknown");
            T.Equal("arm64", InventoryRules.ArchFromMachine(0xAA64), "machine arm64");
            T.Equal("x64", InventoryRules.ArchFromMachine(0x8664), "machine x64");
            T.Equal("x64", InventoryRules.ArchFromEnvironment("x86", "AMD64"), "wow64 env");
            T.Equal("arm64", InventoryRules.ArchFromOsArchitecture("ARM 64-bit Processor"), "os arm");
            T.Equal("x64", InventoryRules.ArchFromOsArchitecture("64-bit"), "os 64");
            T.Equal("x86", InventoryRules.ArchFromOsArchitecture("32-bit"), "os 32");
            T.Check(InventoryRules.IsVirtual("Microsoft Corporation", "Virtual Machine"), "hyper-v");
            T.Check(InventoryRules.IsVirtual("VMware, Inc.", "VMware7,1"), "vmware");
            T.Check(InventoryRules.IsVirtual("QEMU", "Standard PC"), "qemu");
            T.Check(!InventoryRules.IsVirtual("Dell Inc.", "Latitude 7440"), "real pc");
            T.Check(InventoryRules.IsWindows11(22631) && !InventoryRules.IsWindows11(19045), "win11 build");
        }

        public static void TestVersionsAndLanguage()
        {
            T.Equal("24H2", InventoryRules.DisplayVersion("24H2", "2009"), "display version");
            T.Equal("2009", InventoryRules.DisplayVersion(null, "2009"), "release id");
            T.Equal("en-US", InventoryRules.OsLanguage(new string[] { "en-US" }, 0), "mui");
            T.Equal("da-DK", InventoryRules.OsLanguage(null, 1030), "lcid");
            T.Equal("1.24", InventoryRules.EcVersion(1, 24), "ec");
            T.Check(InventoryRules.EcVersion(255, 255) == null, "ec unknown");
            T.Check(InventoryRules.EcVersion(0, 0) == null, "ec zero");
            T.Equal("01.15.00", InventoryRules.BiosComparable("T76 Ver. 01.15.00"), "hp bios");
            T.Equal("1.43", InventoryRules.BiosComparable("N3QET43W (1.43 )"), "lenovo bios");
            T.Check(InventoryRules.BatteryPercent(255) == null && InventoryRules.BatteryPercent(54) == 54, "battery percent");
        }

        public static void TestRebootRules()
        {
            T.Check(InventoryRules.ReasonServicing.Length > 0 && InventoryRules.ReasonWindowsUpdate.Length > 0 && InventoryRules.ReasonRenames.Length > 0 && InventoryRules.ReasonPatchVice.Length > 0, "restart reasons have words");
            T.Check(!InventoryRules.HasPendingRenames(null), "null renames");
            T.Check(!InventoryRules.HasPendingRenames(new string[] { "", "" }), "empty renames");
            T.Check(!InventoryRules.HasPendingRenames(new string[] { "\\??\\C:\\a.tmp", "" }), "a delete alone is not a restart");
            T.Check(!InventoryRules.HasPendingRenames(new string[] { "*1\\??\\C:\\Windows\\System32\\spool\\V4Dirs\\X\\a.BUD", "", "*2\\??\\C:\\Windows\\System32\\spool\\V4Dirs\\X\\a.gpd", "" }), "the print spooler leftovers are not a restart");
            T.Check(InventoryRules.HasPendingRenames(new string[] { "\\??\\C:\\a.tmp", "", "\\??\\C:\\new.dll", "\\??\\C:\\Program Files\\App\\a.dll" }), "a replacement is a restart");
            T.Check(InventoryRules.MarkerStillPending("20260312100000.000000+060", "20260312100030.500000+060"), "same boot");
            T.Check(!InventoryRules.MarkerStillPending("20260312100000.000000+060", "20260312123000.000000+060"), "later boot");
            T.Check(InventoryRules.MarkerStillPending("20260312100000.000000+060", null), "unknown boot stays pending");
            T.Check(!InventoryRules.MarkerStillPending(null, "20260312100000.000000+060"), "no marker value");
        }

        public static void TestPowerAndBitLockerRules()
        {
            PowerState p = PowerRules.Map(1, 8, 100);
            T.Check(p.OnAc == true && p.HasBattery == true && p.Percent == 100, "charging");
            p = PowerRules.Map(0, 1, 54);
            T.Check(p.OnAc == false && p.Percent == 54, "battery");
            p = PowerRules.Map(255, 128, 255);
            T.Check(p.HasBattery == false && p.OnAc == true && p.Percent == null, "desktop");
            p = PowerRules.Map(255, 255, 255);
            T.Check(p.OnAc == null && p.HasBattery == null, "unknown");
            T.Equal("On battery, 54 %", PowerRules.Describe(PowerRules.Map(0, 1, 54)), "describe");
            T.Check(BitLockerRules.Protection(1) == true && BitLockerRules.Protection(0) == false && BitLockerRules.Protection(2) == null, "protection status");
            T.Equal("D:", BitLockerRules.SystemDrive("d:", null), "drive var");
            T.Equal("C:", BitLockerRules.SystemDrive(null, @"C:\Windows"), "drive from windir");
            T.Equal("C:", BitLockerRules.SystemDrive(null, null), "drive default");
        }

        public static void TestDeviceProbeRules()
        {
            RegistryHive h; string sub;
            T.Check(DeviceProbeRules.ParseKey(@"HKLM\SOFTWARE\Lenovo\X", out h, out sub) && h == RegistryHive.LocalMachine && sub == @"SOFTWARE\Lenovo\X", "hklm");
            T.Check(DeviceProbeRules.ParseKey(@"HKEY_CURRENT_USER\Software\A", out h, out sub) && h == RegistryHive.CurrentUser, "hkcu long");
            T.Check(!DeviceProbeRules.ParseKey(@"FOO\Bar", out h, out sub), "bad root");
            T.Equal(@"C:\Windows\Sysnative\drivers\x.sys", DeviceProbeRules.RedirectSystem32(@"C:\Windows\System32\drivers\x.sys", @"C:\Windows", true, false), "sysnative");
            T.Equal(@"C:\Windows\System32\drivers\x.sys", DeviceProbeRules.RedirectSystem32(@"C:\Windows\System32\drivers\x.sys", @"C:\Windows", true, true), "64 bit process");
            T.Equal("a;b", DeviceProbeRules.ValueText(new string[] { "a", "b" }), "multi");
            T.Equal("0AFF", DeviceProbeRules.ValueText(new byte[] { 0x0A, 0xFF }), "binary");
            T.Equal("5", DeviceProbeRules.ValueText(5), "dword");
        }

        public static void TestCabinetRules()
        {
            T.Equal(@"C:\Windows\System32\expand.exe", CabinetRules.ExpandPath(@"C:\Windows", true, true), "64 on 64");
            T.Equal(@"C:\Windows\Sysnative\expand.exe", CabinetRules.ExpandPath(@"C:\Windows", true, false), "32 on 64");
            T.Equal("\"C:\\a b\\x.cab\" -F:* \"C:\\out\"", CabinetRules.Arguments(@"C:\a b\x.cab", @"C:\out\"), "arguments");
            string d = Path.Combine(Path.GetTempPath(), "pvx");
            T.Check(CabinetRules.IsInside(d, Path.Combine(d, "a.xml")), "inside");
            T.Check(!CabinetRules.IsInside(d, Path.Combine(d, Path.Combine("..", "evil.xml"))), "outside");
            T.Check(!CabinetRules.IsInside(d, d + "-other" + Path.DirectorySeparatorChar + "a.xml"), "sibling with same prefix");
        }

        // A fake that writes a file as expand.exe would.
        sealed class ExpandFake : IProcessRunner
        {
            public int Exit;
            public string LastArgs;
            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                LastArgs = arguments;
                ProcessResult r = new ProcessResult();
                r.Started = true;
                r.ExitCode = Exit;
                r.Output = "expand failed";
                if (Exit == 0) File.WriteAllText(Path.Combine(workDir, "Catalog.xml"), "<Manifest/>");
                return r;
            }
        }

        public static void TestCabinetExtractWithFake()
        {
            string t = TestKit.TempDir();
            IProcessRunner old = Cabinet.Runner;
            try
            {
                ExpandFake fake = new ExpandFake();
                Cabinet.Runner = fake;
                string cab = Path.Combine(t, "c.cab");
                File.WriteAllBytes(cab, new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9 });
                List<string> files = Cabinet.Extract(cab, Path.Combine(t, "out"), 1000, CancellationToken.None);
                T.Equal(1, files.Count, "one file");
                T.Check(files[0].EndsWith("Catalog.xml"), "name");
                T.Check(fake.LastArgs.Contains("-F:*"), "args");
                fake.Exit = 1;
                bool threw = false;
                try { Cabinet.Extract(cab, Path.Combine(t, "out2"), 1000, CancellationToken.None); } catch (IOException) { threw = true; }
                T.Check(threw, "exit code 1 throws");
                threw = false;
                try { Cabinet.Extract(new byte[2], Path.Combine(t, "out3"), 1000, CancellationToken.None); } catch (IOException) { threw = true; }
                T.Check(threw, "tiny cab refused");
            }
            finally { Cabinet.Runner = old; TestKit.Delete(t); }
        }

        public static void TestTrustRules()
        {
            T.Equal("The file is not signed.", TrustRules.MessageFor(unchecked((int)0x800B0100)), "unsigned");
            T.Check(TrustRules.MessageFor(unchecked((int)0x80096010)).Contains("changed"), "digest");
            T.Check(TrustRules.MessageFor(5).Contains("0x00000005"), "unknown code");
            string dell = "CN=Dell Inc., O=Dell Inc., L=Round Rock, S=Texas, C=US";
            string hp = "CN=\"HP Inc.\", O=HP Inc., L=Palo Alto, S=California, C=US";
            string len = "CN=Lenovo, O=Lenovo, L=Morrisville, S=North Carolina, C=US";
            string ms = "CN=Microsoft Corporation, O=Microsoft Corporation, L=Redmond, S=Washington, C=US";
            T.Check(TrustRules.SubjectMatchesVendor(Vendor.Dell, dell, null), "dell");
            T.Check(TrustRules.SubjectMatchesVendor(Vendor.HP, hp, null), "hp");
            T.Check(TrustRules.SubjectMatchesVendor(Vendor.HP, "CN=Hewlett-Packard Company, O=Hewlett-Packard Company", null), "hewlett");
            T.Check(TrustRules.SubjectMatchesVendor(Vendor.Lenovo, len, null), "lenovo");
            T.Check(!TrustRules.SubjectMatchesVendor(Vendor.Dell, hp, null), "dell vs hp");
            T.Check(!TrustRules.SubjectMatchesVendor(Vendor.Dell, "CN=Dellwood Ltd, O=Dellwood Ltd", null), "dellwood");
            T.Check(!TrustRules.SubjectMatchesVendor(Vendor.HP, ms, null), "ms not accepted without list");
            T.Check(TrustRules.SubjectMatchesVendor(Vendor.HP, ms, TrustRules.DefaultExtra(Vendor.HP)), "ms accepted for hp by default list");
            T.Check(!TrustRules.SubjectMatchesVendor(Vendor.Dell, ms, TrustRules.DefaultExtra(Vendor.Dell)), "ms not for dell");
            T.Check(!TrustRules.SubjectMatchesVendor(Vendor.Dell, null, null), "null subject");
            TrustResult r = Trust.Check(Path.Combine(Path.GetTempPath(), "does-not-exist-" + Guid.NewGuid().ToString("N")));
            T.Check(!r.Valid && r.Message != null, "missing file is not valid");
        }

        public static void TestProcessRules()
        {
            string exe, args;
            PatchProcessRules.Split("\"C:\\a b\\setup.exe\" /s /v\"/qn\"", out exe, out args);
            T.Equal("C:\\a b\\setup.exe", exe, "quoted exe");
            T.Equal("/s /v\"/qn\"", args, "args");
            PatchProcessRules.Split("pnputil /add-driver x.inf /install", out exe, out args);
            T.Equal("pnputil", exe, "bare exe");
            T.Equal("/add-driver x.inf /install", args, "bare args");
            PatchProcessRules.Split("setup.exe", out exe, out args);
            T.Check(exe == "setup.exe" && args == "", "no args");
            T.Equal(@"C:\Windows\System32\pnputil.exe", PatchProcessRules.ResolveSystemTool("pnputil", @"C:\Windows", true, true), "system32");
            T.Equal(@"C:\Windows\Sysnative\manage-bde.exe", PatchProcessRules.ResolveSystemTool("manage-bde.exe", @"C:\Windows", true, false), "sysnative");
            T.Equal("setup.exe", PatchProcessRules.ResolveSystemTool("setup.exe", @"C:\Windows", true, false), "other names untouched");
            T.Equal(@"C:\x\pnputil.exe", PatchProcessRules.ResolveSystemTool(@"C:\x\pnputil.exe", @"C:\Windows", true, false), "paths untouched");
        }

        public static void TestAclPaths()
        {
            T.Equal(Path.Combine(@"C:\PD", "PatchVice"), ProgramDataAcl.RootFor(@"C:\PD"), "root");
        }
    }
}
