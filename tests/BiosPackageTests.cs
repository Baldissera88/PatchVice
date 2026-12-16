namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;

    public static class BiosPackageTests
    {
        static string Sha(byte[] b)
        {
            using (SHA256 h = SHA256.Create())
            {
                StringBuilder s = new StringBuilder();
                foreach (byte x in h.ComputeHash(b)) s.Append(x.ToString("X2"));
                return s.ToString();
            }
        }

        // Builds a package for a vendor into a new temp folder.
        static BiosPackageResult Build(Vendor v, string root, Action<BiosPackageRequest> tweak)
        {
            byte[] data = Encoding.ASCII.GetBytes("bios-bytes-" + v);
            string src = Path.Combine(root, "download");
            Directory.CreateDirectory(src);
            string name = v == Vendor.Dell ? "Latitude_7X40_1.16.0.exe" : v == Vendor.HP ? "sp150123.exe" : "n3qur23w.exe";
            File.WriteAllBytes(Path.Combine(src, name), data);
            BiosPackageRequest r = new BiosPackageRequest();
            r.Vendor = v;
            r.Model = v == Vendor.Dell ? "Latitude 7440" : v == Vendor.HP ? "HP EliteBook 840 G10" : "ThinkPad T14 Gen 4";
            r.SystemIds.Add(v == Vendor.Dell ? "0BDA" : v == Vendor.HP ? "8B41" : "21HD");
            r.Update = new CatalogUpdate();
            r.Update.Vendor = v;
            r.Update.Kind = UpdateKind.Bios;
            r.Update.Version = v == Vendor.Dell ? "1.16.0" : v == Vendor.HP ? "01.17.00 Rev.A" : "1.43";
            r.Update.Sha256 = Sha(data);
            r.DownloadedFile = Path.Combine(src, name);
            r.OutputFolder = Path.Combine(root, "pkg-" + v);
            if (tweak != null) tweak(r);
            return BiosPackageBuilder.Build(r);
        }

        static string Read(BiosPackageResult b, string name) { return File.ReadAllText(Path.Combine(b.Folder, name)); }

        static void Has(string text, string part, string what) { AdminKit.Ok(text.Contains(part), what + ": missing " + part); }

        static void CommonChecks(BiosPackageResult b)
        {
            foreach (string f in new string[] { "Install-PatchViceBios.ps1", "Uninstall-PatchViceBios.ps1", "Detect-PatchViceBios.ps1", "Requirement-PatchViceModel.ps1", "README.txt" })
            {
                AdminKit.Ok(File.Exists(Path.Combine(b.Folder, f)), f + " exists");
                string t = Read(b, f);
                AdminKit.Plain(t, f);
                if (f.EndsWith(".ps1")) AdminKit.Ok(t.Contains("\r\n") && !Regex.IsMatch(t, "[^\r]\n"), f + " has CRLF line ends only");
            }
            string install = Read(b, "Install-PatchViceBios.ps1");
            Has(install, "Set-StrictMode -Version Latest", "strict mode");
            Has(install, "Sysnative\\WindowsPowerShell\\v1.0\\powershell.exe", "64-bit relaunch");
            Has(install, "PROCESSOR_ARCHITEW6432", "32-bit check");
            Has(install, "root\\wmi -ClassName BatteryStatus", "AC power from root\\wmi");
            Has(install, "PowerOnline", "AC power property");
            Has(install, "EstimatedChargeRemaining -lt 30", "battery level");
            Has(install, "PatchVice\\Logs", "log folder");
            Has(install, "return 3010", "reboot code");
            Has(install, "return 1618", "retry code");
            Has(install, "[string]$PasswordFile", "password parameter");
            AdminKit.Ok(!install.Contains("Restart-Computer") && !install.Contains("shutdown"), "never restarts");
            Has(Read(b, "Uninstall-PatchViceBios.ps1"), "exit 0", "uninstall is a no-op");
            Has(Read(b, "Uninstall-PatchViceBios.ps1"), "cannot be uninstalled", "uninstall comment");
            AdminKit.Ok(b.InstallCommand.StartsWith("powershell.exe -ExecutionPolicy Bypass -NoProfile -File Install-PatchViceBios.ps1"), "install command");
            AdminKit.Eq("powershell.exe -ExecutionPolicy Bypass -NoProfile -File Uninstall-PatchViceBios.ps1", b.UninstallCommand, "uninstall command");
            AdminKit.Eq(Path.Combine(b.Folder, "Install-PatchViceBios.ps1"), b.SetupFile, "setup file");
        }

        public static void TestDellPackage()
        {
            string root = AdminKit.TempDir();
            try
            {
                BiosPackageResult b = Build(Vendor.Dell, root, null);
                CommonChecks(b);
                AdminKit.Eq("BIOS 1.16.0 for Latitude 7440", b.DisplayName, "display name");
                AdminKit.Eq("Dell", b.Publisher, "publisher");
                AdminKit.Eq("1.16.0", b.TargetVersion, "target");
                AdminKit.Ok(File.Exists(Path.Combine(b.Folder, "Latitude_7X40_1.16.0.exe")), "bios file copied");
                string i = Read(b, "Install-PatchViceBios.ps1");
                Has(i, "$Vendor = 'Dell'", "vendor");
                Has(i, "$SystemIds = @('0BDA')", "ids");
                Has(i, "$BiosFile = 'Latitude_7X40_1.16.0.exe'", "file");
                Has(i, "$InstallCommand = '\"%FILE%\" /s /l=\"%LOG%\"'", "dell command");
                Has(i, "$ExtractCommand = ''", "no extract");
                Has(i, "$RebootCodes = @(2, 6)", "dell reboot codes");
                Has(i, "$CurrentCodes = @(3)", "dell already current");
                Has(i, "$DoneCodes = @(0)", "dell done");
                Has(i, "Win32_ComputerSystem | Select-Object -First 1).SystemSKUNumber", "dell id");
                Has(i, "Suspend-BitLocker -MountPoint $env:SystemDrive -RebootCount 2", "bitlocker");
                Has(i, "ProtectionStatus", "bitlocker only when protected");
                AdminKit.Ok(!i.Contains("/p="), "no password argument without a password");
                AdminKit.Ok(!b.InstallCommand.Contains("-PasswordFile"), "install command has no password file");
                AdminKit.Eq(0, b.Warnings.Count, "no warnings: " + string.Join("|", b.Warnings.ToArray()));
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestDellPassword()
        {
            string root = AdminKit.TempDir();
            try
            {
                string pw = Path.Combine(root, "pw.txt");
                File.WriteAllText(pw, "Secret123");
                BiosPackageResult b = Build(Vendor.Dell, root, delegate (BiosPackageRequest r) { r.PasswordMode = BiosPasswordMode.DellPlain; r.PasswordFilePath = pw; });
                CommonChecks(b);
                string i = Read(b, "Install-PatchViceBios.ps1");
                Has(i, "$PasswordArgument = '/p=%PASSWORD%'", "dell password argument");
                Has(i, "<hidden>", "log shows hidden");
                AdminKit.Ok(!i.Contains("Secret123") && !Read(b, "README.txt").Contains("Secret123"), "password is only in its own file");
                AdminKit.Ok(File.Exists(Path.Combine(b.Folder, "BiosPassword.txt")), "password file copied");
                Has(b.InstallCommand, "-PasswordFile \"BiosPassword.txt\"", "install command");
                AdminKit.Ok(b.Warnings.Exists(delegate (string w) { return w.Contains("plain text"); }), "warns about plain text");
                Has(Read(b, "README.txt"), "-PasswordFile", "readme");
                AdminKit.Ok(i.IndexOf("Write-Log ('Install: ' + (Expand-Command $command $tool $false))", StringComparison.Ordinal) > 0, "the logged line is the hidden form");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestHpPackage()
        {
            string root = AdminKit.TempDir();
            try
            {
                string bin = Path.Combine(root, "pw.bin");
                File.WriteAllBytes(bin, new byte[] { 1, 2, 3 });
                BiosPackageResult b = Build(Vendor.HP, root, delegate (BiosPackageRequest r) { r.PasswordMode = BiosPasswordMode.HpBin; r.PasswordFilePath = bin; });
                CommonChecks(b);
                AdminKit.Eq("BIOS 01.17.00 Rev.A for HP EliteBook 840 G10", b.DisplayName, "display name uses the catalog version");
                AdminKit.Eq("01.17.00", b.TargetVersion, "comparable target");
                string i = Read(b, "Install-PatchViceBios.ps1");
                Has(i, "$ExtractCommand = '\"%FILE%\" -s -e -f\"%DIR%\"'", "softpaq extract");
                Has(i, "$InstallCommand = '\"%TOOL%\" -s -b'", "HpFirmwareUpdRec");
                T.Check(i.IndexOf("-s -r", StringComparison.Ordinal) < 0 && i.IndexOf("/r ", StringComparison.Ordinal) < 0, "the HP BIOS script has no restart switch");
                Has(i, "$ToolNames = @('HpFirmwareUpdRec64.exe', 'HpFirmwareUpdRec.exe')", "64-bit tool first");
                Has(i, "$PasswordArgument = '-p\"%PWDBIN%\"'", "password .bin");
                Has(i, "$RebootCodes = @(273, 3010, 1641)", "hp reboot codes");
                Has(i, "$CurrentCodes = @(282)", "hp already current");
                Has(i, "Win32_BaseBoard | Select-Object -First 1).Product", "hp id");
                Has(i, "$SystemIds = @('8B41')", "ids");
                AdminKit.Ok(!i.Contains("Suspend-BitLocker "), "HP does not suspend BitLocker itself");
                Has(i, "left to HpFirmwareUpdRec", "log says why");
                Has(b.InstallCommand, "-PasswordFile \"BiosPassword.bin\"", "install command");
                AdminKit.Ok(File.Exists(Path.Combine(b.Folder, "BiosPassword.bin")), "bin copied");
                AdminKit.Ok(!b.Warnings.Exists(delegate (string w) { return w.Contains("plain text"); }), "no plain text warning for a bin");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestLenovoPackage()
        {
            string root = AdminKit.TempDir();
            try
            {
                BiosPackageResult b = Build(Vendor.Lenovo, root, null);
                CommonChecks(b);
                string i = Read(b, "Install-PatchViceBios.ps1");
                Has(i, "$ExtractCommand = '\"%FILE%\" /VERYSILENT /DIR=\"%DIR%\" /EXTRACT=\"YES\"'", "extract");
                Has(i, "$InstallCommand = '\"%TOOL%\" -s'", "winuptp");
                Has(i, "$ToolNames = @('Winuptp64.exe', 'winuptp.exe')", "tools");
                Has(i, "$RebootCodes = @(3010, 1)", "lenovo reboot codes");
                Has(i, "Win32_ComputerSystem | Select-Object -First 1).Model", "lenovo model");
                Has(i, "StartsWith($want, [StringComparison]::OrdinalIgnoreCase)", "machine type is a prefix of the model");
                Has(i, "Suspend-BitLocker -MountPoint $env:SystemDrive -RebootCount 2", "bitlocker");
                AdminKit.Eq("1.43", b.TargetVersion, "target");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestLenovoUsesCatalogCommands()
        {
            string root = AdminKit.TempDir();
            try
            {
                BiosPackageResult b = Build(Vendor.Lenovo, root, delegate (BiosPackageRequest r)
                {
                    r.Update.ExtractCommand = "\"%FILE%\" /SILENT /DIR=\"%PACKAGEPATH%\"";
                    r.Update.InstallCommand = "%PACKAGEPATH%\\WINUPTP64.EXE -s";
                    r.Update.SuccessCodes.Add(0); r.Update.SuccessCodes.Add(3010);
                    r.Update.RebootCodes.Add(3010);
                });
                string i = Read(b, "Install-PatchViceBios.ps1");
                Has(i, "$ExtractCommand = '\"%FILE%\" /SILENT /DIR=\"%DIR%\"'", "catalog extract with %DIR%");
                Has(i, "$InstallCommand = '%DIR%\\WINUPTP64.EXE -s'", "catalog install");
                Has(i, "$RebootCodes = @(3010, 1)", "reboot codes not duplicated");
                Has(i, "$DoneCodes = @(0)", "3010 is a reboot code, not success");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestDetectionAndRequirementScripts()
        {
            string root = AdminKit.TempDir();
            try
            {
                BiosPackageResult b = Build(Vendor.HP, root, null);
                string d = Read(b, "Detect-PatchViceBios.ps1");
                Has(d, "$TargetVersion = '01.17.00'", "target");
                Has(d, "Win32_BIOS", "reads Win32_BIOS");
                Has(d, "SMBIOSBIOSVersion", "SMBIOS version");
                Has(d, "Write-Output 'Installed'", "writes Installed");
                Has(d, "exit 0", "exits 0");
                Has(d, "function Compare-Version", "compare");
                Has(d, "$null -eq $c", "different forms fall back to equality");
                string q = Read(b, "Requirement-PatchViceModel.ps1");
                Has(q, "Write-Output 'True'", "True");
                Has(q, "Write-Output 'False'", "False");
                Has(q, "$SystemIds = @('8B41')", "ids");
                AdminKit.Eq(d, b.DetectionScript, "result carries the detection text");
                AdminKit.Eq(q, b.RequirementScript, "result carries the requirement text");
                AdminKit.Eq(Path.Combine(b.Folder, "Detect-PatchViceBios.ps1"), b.DetectionScriptPath, "detection path");
                AdminKit.Eq(Path.Combine(b.Folder, "Requirement-PatchViceModel.ps1"), b.RequirementScriptPath, "requirement path");
            }
            finally { Directory.Delete(root, true); }
        }

        // The version patterns in the scripts give the same answer as Versions.BiosComparable.
        public static void TestScriptPatternsMatchVersions()
        {
            string root = AdminKit.TempDir();
            try
            {
                BiosPackageResult b = Build(Vendor.Dell, root, null);
                string d = Read(b, "Detect-PatchViceBios.ps1");
                MatchCollection ms = Regex.Matches(d, @"\[regex\]::Match\(\$Raw, '([^']+)'");
                AdminKit.Eq(3, ms.Count, "three patterns");
                string p1 = ms[0].Groups[1].Value, p2 = ms[1].Groups[1].Value, p3 = ms[2].Groups[1].Value;
                foreach (string raw in new string[] { "1.15.0", "T76 Ver. 01.15.00", "68ICF Ver. F.62", "N3QET43W (1.43 )", "M4EKT28A", "A12", "  2.3.4 " })
                {
                    string got;
                    Match m = Regex.Match(raw, p1);
                    if (m.Success) got = m.Groups[1].Value;
                    else if ((m = Regex.Match(raw, p2, RegexOptions.IgnoreCase)).Success) got = m.Groups[1].Value;
                    else if ((m = Regex.Match(raw, p3)).Success) got = m.Value;
                    else got = raw.Trim();
                    AdminKit.Eq(Versions.BiosComparable(raw), got, "pattern for " + raw);
                }
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestRuleJson()
        {
            string root = AdminKit.TempDir();
            try
            {
                BiosPackageResult b = Build(Vendor.Dell, root, null);
                Dictionary<string, object> det = AdminJson.Obj(AdminJson.Parse(b.DetectionRuleJson));
                AdminKit.Eq("#microsoft.graph.win32LobAppPowerShellScriptRule", AdminJson.Str(det, "@odata.type"), "detection type");
                AdminKit.Eq("detection", AdminJson.Str(det, "ruleType"), "detection rule type");
                AdminKit.Eq(false, AdminJson.Bool(det, "runAs32Bit").Value, "64-bit");
                AdminKit.Eq(false, AdminJson.Bool(det, "enforceSignatureCheck").Value, "no signature check");
                AdminKit.Eq("notConfigured", AdminJson.Str(det, "operationType"), "detection has no comparison");
                AdminKit.Eq(b.DetectionScript, Encoding.UTF8.GetString(Convert.FromBase64String(AdminJson.Str(det, "scriptContent"))), "script content is base64 of the script");
                Dictionary<string, object> req = AdminJson.Obj(AdminJson.Parse(b.RequirementRuleJson));
                AdminKit.Eq("requirement", AdminJson.Str(req, "ruleType"), "requirement rule type");
                AdminKit.Eq("system", AdminJson.Str(req, "runAsAccount"), "runs as system");
                AdminKit.Eq("string", AdminJson.Str(req, "operationType"), "string output");
                AdminKit.Eq("equal", AdminJson.Str(req, "operator"), "equal");
                AdminKit.Eq("True", AdminJson.Str(req, "comparisonValue"), "True");
                AdminKit.Eq("Model is Latitude 7440", AdminJson.Str(req, "displayName"), "display name");
                AdminKit.Eq(b.RequirementScript, Encoding.UTF8.GetString(Convert.FromBase64String(AdminJson.Str(req, "scriptContent"))), "requirement content");
                List<object> codes = AdminJson.Arr(AdminJson.Parse(b.ReturnCodesJson));
                AdminKit.Eq(5, codes.Count, "five return codes");
                Dictionary<string, string> map = new Dictionary<string, string>();
                foreach (object o in codes) map[AdminJson.Str(AdminJson.Obj(o), "returnCode")] = AdminJson.Str(AdminJson.Obj(o), "type");
                AdminKit.Eq("softReboot", map["3010"], "3010");
                AdminKit.Eq("retry", map["1618"], "1618");
                AdminKit.Eq("success", map["0"], "0");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestValuesAreQuotedSafely()
        {
            string root = AdminKit.TempDir();
            try
            {
                BiosPackageResult b = Build(Vendor.Dell, root, delegate (BiosPackageRequest r)
                {
                    r.Model = "Dell's ‘Pro’ @@FUNCS@@ '; calc; '";
                    r.SystemIds.Clear(); r.SystemIds.Add("0B'DA");
                });
                string i = Read(b, "Install-PatchViceBios.ps1");
                Has(i, "$Model = 'Dell''s ?Pro? @@FUNCS@@ ''; calc; '''", "quotes doubled, smart quotes removed");
                Has(i, "$SystemIds = @('0B''DA')", "id quoted");
                AdminKit.Eq(1, Regex.Matches(i, "function Get-ComparableBios").Count, "a value is never taken for a template token");
                AdminKit.Ok(AdminKit.Balanced(i), "still balanced");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestRefusals()
        {
            string root = AdminKit.TempDir();
            try
            {
                AdminKit.Throws<ArgumentException>(delegate { Build(Vendor.Dell, Path.Combine(root, "a"), delegate (BiosPackageRequest r) { r.SystemIds.Clear(); }); }, "no system id");
                AdminKit.Throws<InvalidDataException>(delegate { Build(Vendor.Dell, Path.Combine(root, "b"), delegate (BiosPackageRequest r) { r.Update.Sha256 = new string('0', 64); }); }, "hash mismatch");
                AdminKit.Throws<ArgumentException>(delegate { Build(Vendor.Dell, Path.Combine(root, "c"), delegate (BiosPackageRequest r) { r.PasswordMode = BiosPasswordMode.HpBin; }); }, "HP password on Dell");
                AdminKit.Throws<ArgumentException>(delegate { Build(Vendor.HP, Path.Combine(root, "d"), delegate (BiosPackageRequest r) { r.PasswordMode = BiosPasswordMode.DellPlain; }); }, "Dell password on HP");
                AdminKit.Throws<ArgumentException>(delegate { Build(Vendor.Lenovo, Path.Combine(root, "e"), delegate (BiosPackageRequest r) { r.PasswordMode = BiosPasswordMode.DellPlain; }); }, "password on Lenovo");
                AdminKit.Throws<ArgumentException>(delegate { Build(Vendor.Dell, Path.Combine(root, "f"), delegate (BiosPackageRequest r) { r.Update.Kind = UpdateKind.Driver; }); }, "not a BIOS");
                AdminKit.Throws<ArgumentException>(delegate { Build(Vendor.Dell, Path.Combine(root, "g"), delegate (BiosPackageRequest r) { r.Update.Version = ""; }); }, "no version");
                AdminKit.Throws<FileNotFoundException>(delegate { Build(Vendor.Dell, Path.Combine(root, "h"), delegate (BiosPackageRequest r) { r.DownloadedFile = Path.Combine(root, "nope.exe"); }); }, "no file");
                string full = Path.Combine(root, "full");
                Directory.CreateDirectory(full);
                File.WriteAllText(Path.Combine(full, "x.txt"), "x");
                AdminKit.Throws<ArgumentException>(delegate { Build(Vendor.Dell, Path.Combine(root, "i"), delegate (BiosPackageRequest r) { r.OutputFolder = full; }); }, "folder not empty");
                // No catalog hash: allowed, with a warning. Lenovo may use the machine type from the model.
                BiosPackageResult b = Build(Vendor.Lenovo, Path.Combine(root, "j"), delegate (BiosPackageRequest r) { r.Update.Sha256 = null; r.SystemIds.Clear(); r.Model = "21HD0043MD"; });
                AdminKit.Ok(b.Warnings.Exists(delegate (string w) { return w.Contains("no hash"); }), "warns without a hash");
                Has(Read(b, "Install-PatchViceBios.ps1"), "$SystemIds = @('21HD')", "machine type from the model");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestBalancedHelperWorks()
        {
            AdminKit.Ok(AdminKit.Balanced("if ($a) { $b = @(1) } # }"), "balanced with comment");
            AdminKit.Ok(!AdminKit.Balanced("if ($a) { $b = @(1) "), "open");
            AdminKit.Ok(AdminKit.Balanced("$x = '{' + '[' + 'it''s ('"), "quoted brackets are ignored");
        }
    }
}
