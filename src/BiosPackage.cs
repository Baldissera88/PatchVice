namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;

    public enum BiosPasswordMode { None, DellPlain, HpBin }

    public sealed class BiosPackageRequest
    {
        public Vendor Vendor;
        // The model as people know it, for the names and the README.
        public string Model;
        // The ids the model check accepts: Dell SystemSKU, HP baseboard product, Lenovo machine type (first 4 characters of the model).
        public List<string> SystemIds = new List<string>();
        // The BIOS from the vendor catalog (Kind Bios).
        public CatalogUpdate Update;
        // The downloaded and verified file.
        public string DownloadedFile;
        // The source folder to create. It must be empty or not exist.
        public string OutputFolder;
        public BiosPasswordMode PasswordMode;
        // Optional: a password file to copy into the package (Dell: text file with the password, HP: the .bin file).
        public string PasswordFilePath;
        // The name of that file inside the package. Default BiosPassword.txt (Dell) or BiosPassword.bin (HP).
        public string PasswordFileName;
    }

    public sealed class BiosPackageResult
    {
        public string Folder;
        // The file to give to the IntuneWin packer as the setup file.
        public string SetupFile;
        public string InstallCommand;
        public string UninstallCommand;
        public string DetectionScriptPath;
        public string RequirementScriptPath;
        public string ReadmePath;
        public string DisplayName;
        public string Description;
        public string Publisher;
        // The BIOS version the detection script wants (comparable form).
        public string TargetVersion;
        // The text of both rule scripts, ready for the app JSON.
        public string DetectionScript;
        public string RequirementScript;
        // win32LobAppPowerShellScriptRule JSON objects (see BiosPackageBuilder).
        public string DetectionRuleJson;
        public string RequirementRuleJson;
        // The returnCodes array of the app (0 and 1707 success, 3010 soft reboot, 1641 hard reboot, 1618 retry).
        public string ReturnCodesJson;
        public List<string> Warnings = new List<string>();
    }

    // Builds the source folder of an Intune Win32 app (or a ConfigMgr application) that installs one BIOS for one model.
    // Folder contents: the BIOS file, Install-PatchViceBios.ps1, Uninstall-PatchViceBios.ps1, Detect-PatchViceBios.ps1,
    // Requirement-PatchViceModel.ps1 and README.txt.
    public static class BiosPackageBuilder
    {
        public const string InstallName = "Install-PatchViceBios.ps1";
        public const string UninstallName = "Uninstall-PatchViceBios.ps1";
        public const string DetectName = "Detect-PatchViceBios.ps1";
        public const string RequirementName = "Requirement-PatchViceModel.ps1";
        public const string ReadmeName = "README.txt";
        const string PsHost = "powershell.exe -ExecutionPolicy Bypass -NoProfile -File ";

        public static BiosPackageResult Build(BiosPackageRequest r)
        {
            Validate(r);
            BiosPackageResult res = new BiosPackageResult();
            string target = Versions.BiosComparable(string.IsNullOrEmpty(r.Update.CompareVersion) ? r.Update.Version : r.Update.CompareVersion);
            if (string.IsNullOrEmpty(target) || !Regex.IsMatch(target, "[0-9A-Za-z]")) throw new ArgumentException("The BIOS has no version number.");

            string hashNote = VerifyFile(r);
            if (hashNote != null) res.Warnings.Add(hashNote);

            Directory.CreateDirectory(r.OutputFolder);
            string biosName = SafeFileName(Path.GetFileName(r.DownloadedFile));
            File.Copy(r.DownloadedFile, Path.Combine(r.OutputFolder, biosName), false);

            string pwName = null;
            if (r.PasswordMode != BiosPasswordMode.None)
            {
                pwName = SafeFileName(string.IsNullOrEmpty(r.PasswordFileName) ? (r.PasswordMode == BiosPasswordMode.HpBin ? "BiosPassword.bin" : "BiosPassword.txt") : r.PasswordFileName);
                if (!string.IsNullOrEmpty(r.PasswordFilePath))
                {
                    if (!File.Exists(r.PasswordFilePath)) throw new FileNotFoundException("The BIOS password file was not found.", r.PasswordFilePath);
                    File.Copy(r.PasswordFilePath, Path.Combine(r.OutputFolder, pwName), false);
                }
                else res.Warnings.Add("Copy the BIOS password file into the folder as " + pwName + " before you pack it.");
                if (r.PasswordMode == BiosPasswordMode.DellPlain)
                    res.Warnings.Add("The Dell password is a plain text file inside the package. Anyone who can read the package can read it. Prefer a model without a password, or limit who can read the app.");
            }

            string install = Crlf(InstallScript(r, biosName, target));
            string detect = Crlf(DetectScript(target));
            string require = Crlf(RequirementScript(r));
            string uninstall = Crlf(UninstallScript());
            Write(r.OutputFolder, InstallName, install);
            Write(r.OutputFolder, UninstallName, uninstall);
            Write(r.OutputFolder, DetectName, detect);
            Write(r.OutputFolder, RequirementName, require);

            res.Folder = r.OutputFolder;
            res.SetupFile = Path.Combine(r.OutputFolder, InstallName);
            res.InstallCommand = PsHost + InstallName + (pwName == null ? "" : " -PasswordFile \"" + pwName + "\"");
            res.UninstallCommand = PsHost + UninstallName;
            res.DetectionScriptPath = Path.Combine(r.OutputFolder, DetectName);
            res.RequirementScriptPath = Path.Combine(r.OutputFolder, RequirementName);
            res.ReadmePath = Path.Combine(r.OutputFolder, ReadmeName);
            res.TargetVersion = target;
            res.DisplayName = "BIOS " + r.Update.Version + " for " + r.Model;
            res.Publisher = Vendors.Name(r.Vendor);
            res.Description = "Installs the " + Vendors.Name(r.Vendor) + " BIOS " + r.Update.Version + " on " + r.Model + ". It checks the model and AC power, suspends BitLocker when needed, and never restarts the PC by itself: it asks Intune for a restart.";
            res.DetectionScript = detect;
            res.RequirementScript = require;
            res.DetectionRuleJson = DetectionRuleJson(detect);
            res.RequirementRuleJson = RequirementRuleJson(require, "Model is " + r.Model);
            res.ReturnCodesJson = ReturnCodesJson();
            Write(r.OutputFolder, ReadmeName, Readme(r, res, biosName, pwName));
            return res;
        }

        static void Validate(BiosPackageRequest r)
        {
            if (r == null) throw new ArgumentNullException("r");
            if (r.Update == null) throw new ArgumentException("No BIOS update was given.");
            if (r.Vendor != Vendor.Dell && r.Vendor != Vendor.HP && r.Vendor != Vendor.Lenovo) throw new ArgumentException("Only Dell, HP and Lenovo BIOS updates can be packaged.");
            if (r.Update.Kind != UpdateKind.Bios) throw new ArgumentException("This update is not a BIOS.");
            if (string.IsNullOrEmpty(r.Update.Version)) throw new ArgumentException("The BIOS has no version.");
            if (string.IsNullOrEmpty(r.Model)) throw new ArgumentException("Give the model name.");
            if (string.IsNullOrEmpty(r.DownloadedFile) || !File.Exists(r.DownloadedFile)) throw new FileNotFoundException("The BIOS file was not found.", r.DownloadedFile);
            if (string.IsNullOrEmpty(r.OutputFolder)) throw new ArgumentException("Give a folder for the package.");
            if (Directory.Exists(r.OutputFolder) && Directory.GetFileSystemEntries(r.OutputFolder).Length > 0) throw new ArgumentException("The package folder is not empty: " + r.OutputFolder);
            if (CleanIds(r).Count == 0) throw new ArgumentException("The package needs the system id of the model (for Lenovo, the first 4 characters of the model), so that it never installs on another model.");
            if (r.PasswordMode == BiosPasswordMode.DellPlain && r.Vendor != Vendor.Dell) throw new ArgumentException("A plain password file is for Dell only.");
            if (r.PasswordMode == BiosPasswordMode.HpBin && r.Vendor != Vendor.HP) throw new ArgumentException("A password .bin file is for HP only.");
            if (r.PasswordMode != BiosPasswordMode.None && r.Vendor == Vendor.Lenovo) throw new ArgumentException("A BIOS password cannot be passed to a Lenovo BIOS package.");
        }

        static List<string> CleanIds(BiosPackageRequest r)
        {
            List<string> ids = new List<string>();
            if (r.SystemIds != null)
                foreach (string s in r.SystemIds)
                {
                    string t = Ascii((s ?? "").Trim());
                    if (t.Length > 0 && t.IndexOf('?') < 0 && !ids.Contains(t)) ids.Add(t);
                }
            if (ids.Count == 0 && r.Vendor == Vendor.Lenovo && r.Model != null && Regex.IsMatch(r.Model.Trim(), "^[0-9A-Za-z]{4}"))
                ids.Add(r.Model.Trim().Substring(0, 4));
            return ids;
        }

        // Checks the file against the catalog hash. Returns a warning when the catalog gave no hash, throws on a mismatch.
        static string VerifyFile(BiosPackageRequest r)
        {
            string sha = r.Update.Sha256, md5 = r.Update.Md5;
            if (!string.IsNullOrEmpty(sha))
            {
                using (SHA256 h = SHA256.Create())
                using (FileStream f = File.OpenRead(r.DownloadedFile))
                    if (!string.Equals(Hex(h.ComputeHash(f)), sha.Trim(), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The BIOS file does not match its SHA256 from the catalog. It was not packaged.");
                return null;
            }
            if (!string.IsNullOrEmpty(md5))
            {
                using (MD5 h = MD5.Create())
                using (FileStream f = File.OpenRead(r.DownloadedFile))
                    if (!string.Equals(Hex(h.ComputeHash(f)), md5.Trim(), StringComparison.OrdinalIgnoreCase))
                        throw new InvalidDataException("The BIOS file does not match its MD5 from the catalog. It was not packaged.");
                return null;
            }
            return "The catalog gave no hash for this BIOS, so the file could not be checked.";
        }

        static string Hex(byte[] b)
        {
            StringBuilder s = new StringBuilder();
            foreach (byte x in b) s.Append(x.ToString("X2"));
            return s.ToString();
        }

        // ---------- rule JSON for the Intune publisher ----------

        // The detection rule: a script, 64-bit, no signature check; found when the script exits 0 and writes something.
        public static string DetectionRuleJson(string scriptText)
        {
            return new AdminJsonObject()
                .Add("@odata.type", "#microsoft.graph.win32LobAppPowerShellScriptRule")
                .Add("ruleType", "detection")
                .Add("enforceSignatureCheck", false)
                .Add("runAs32Bit", false)
                .Add("scriptContent", Convert.ToBase64String(new UTF8Encoding(false).GetBytes(scriptText ?? "")))
                .Add("operationType", "notConfigured")
                .Add("operator", "notConfigured")
                .Add("comparisonValue", null).ToString();
        }

        // The requirement rule: the script writes True or False; the app applies when the output equals "True". Runs as SYSTEM.
        public static string RequirementRuleJson(string scriptText, string displayName)
        {
            return new AdminJsonObject()
                .Add("@odata.type", "#microsoft.graph.win32LobAppPowerShellScriptRule")
                .Add("ruleType", "requirement")
                .Add("displayName", displayName)
                .Add("enforceSignatureCheck", false)
                .Add("runAs32Bit", false)
                .Add("runAsAccount", "system")
                .Add("scriptContent", Convert.ToBase64String(new UTF8Encoding(false).GetBytes(scriptText ?? "")))
                .Add("operationType", "string")
                .Add("operator", "equal")
                .Add("comparisonValue", "True").ToString();
        }

        public static string ReturnCodesJson()
        {
            List<object> l = new List<object>();
            l.Add(new AdminJsonObject().Add("returnCode", 0).Add("type", "success"));
            l.Add(new AdminJsonObject().Add("returnCode", 1707).Add("type", "success"));
            l.Add(new AdminJsonObject().Add("returnCode", 3010).Add("type", "softReboot"));
            l.Add(new AdminJsonObject().Add("returnCode", 1641).Add("type", "hardReboot"));
            l.Add(new AdminJsonObject().Add("returnCode", 1618).Add("type", "retry"));
            return AdminJson.Write(l);
        }

        // ---------- text helpers ----------

        // Plain ASCII only: other characters become ?. PowerShell treats typographic quotes as quotes, so none may get through.
        public static string Ascii(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder(s.Length);
            foreach (char c in s) b.Append(c >= ' ' && c <= '~' ? c : '?');
            return b.ToString();
        }

        public static string PsQuote(string s) { return "'" + Ascii(s).Replace("'", "''") + "'"; }

        static string SafeFileName(string s)
        {
            string t = Regex.Replace(Ascii(s ?? ""), "[^A-Za-z0-9._+-]", "_");
            if (t.Length == 0 || t.StartsWith(".")) t = "bios" + t;
            return t;
        }

        static string Crlf(string text) { return Regex.Replace(text, "\r?\n", "\r\n"); }

        static void Write(string folder, string name, string text)
        {
            File.WriteAllText(Path.Combine(folder, name), Crlf(text), new UTF8Encoding(false));
        }

        // Fills @@NAME@@ tokens in one pass, so a value can never be taken for a token.
        static string Fill(string template, params string[] pairs)
        {
            Dictionary<string, string> map = new Dictionary<string, string>(StringComparer.Ordinal);
            for (int i = 0; i + 1 < pairs.Length; i += 2) map[pairs[i]] = pairs[i + 1];
            return Regex.Replace(template, "@@([A-Z]+)@@", delegate (Match m)
            {
                string v;
                if (!map.TryGetValue(m.Groups[1].Value, out v)) throw new InvalidOperationException("A script template was not filled in: " + m.Value);
                return v;
            });
        }

        static string Codes(IEnumerable<int> codes)
        {
            List<string> l = new List<string>();
            List<int> seen = new List<int>();
            foreach (int c in codes) if (!seen.Contains(c)) { seen.Add(c); l.Add(c.ToString()); }
            return string.Join(", ", l.ToArray());
        }

        // ---------- scripts ----------

        const string BiosFunctions = @"function Get-ComparableBios([string]$Raw) {
    if (-not $Raw) { return '' }
    $m = [regex]::Match($Raw, '\(\s*([0-9]+(?:\.[0-9]+)+)\s*\)')
    if ($m.Success) { return $m.Groups[1].Value }
    $m = [regex]::Match($Raw, 'Ver\.?\s*([A-Za-z]?\.?[0-9]+(?:\.[0-9]+)*)', [System.Text.RegularExpressions.RegexOptions]::IgnoreCase)
    if ($m.Success) { return $m.Groups[1].Value }
    $m = [regex]::Match($Raw, '[0-9]+(?:\.[0-9]+)+')
    if ($m.Success) { return $m.Value }
    return $Raw.Trim()
}

function Split-Version([string]$V) {
    $list = New-Object System.Collections.Generic.List[string]
    foreach ($m in [regex]::Matches($V, '[0-9]+|[A-Za-z]+')) { $list.Add($m.Value) }
    return ,$list
}

# -1, 0 or 1; $null when the two versions have different forms.
function Compare-Version([string]$A, [string]$B) {
    $x = Split-Version $A
    $y = Split-Version $B
    if ($x.Count -eq 0 -or $y.Count -eq 0) { return $null }
    $n = [Math]::Max($x.Count, $y.Count)
    for ($i = 0; $i -lt $n; $i++) {
        $p = '0'
        $q = '0'
        if ($i -lt $x.Count) { $p = $x[$i] }
        if ($i -lt $y.Count) { $q = $y[$i] }
        $pn = $p -match '^[0-9]'
        $qn = $q -match '^[0-9]'
        if ($pn -ne $qn) { return $null }
        if ($pn) {
            $p = $p.TrimStart('0')
            $q = $q.TrimStart('0')
            if ($p.Length -ne $q.Length) { if ($p.Length -lt $q.Length) { return -1 } else { return 1 } }
            $c = [string]::CompareOrdinal($p, $q)
        } else {
            $c = [string]::Compare($p, $q, $true)
        }
        if ($c -ne 0) { if ($c -lt 0) { return -1 } else { return 1 } }
    }
    return 0
}

function Test-BiosCurrent {
    $raw = [string](Get-CimInstance -ClassName Win32_BIOS | Select-Object -First 1).SMBIOSBIOSVersion
    $have = Get-ComparableBios $raw
    $want = Get-ComparableBios $TargetVersion
    if (-not $have -or -not $want) { return $false }
    $c = Compare-Version $have $want
    if ($null -eq $c) { return ($have.Trim() -ieq $want.Trim()) }
    return ($c -ge 0)
}
";

        static string ModelFunctions(Vendor v)
        {
            string id;
            string match;
            switch (v)
            {
                case Vendor.Dell:
                    id = "[string](Get-CimInstance -ClassName Win32_ComputerSystem | Select-Object -First 1).SystemSKUNumber";
                    match = "if ($id -ieq $want) { return $true }";
                    break;
                case Vendor.HP:
                    id = "[string](Get-CimInstance -ClassName Win32_BaseBoard | Select-Object -First 1).Product";
                    match = "if ($id -ieq $want) { return $true }";
                    break;
                default:
                    id = "[string](Get-CimInstance -ClassName Win32_ComputerSystem | Select-Object -First 1).Model";
                    match = "if ($id.StartsWith($want, [StringComparison]::OrdinalIgnoreCase)) { return $true }";
                    break;
            }
            return Fill(@"# True when this PC is one of the models the package is for.
function Test-Model {
    $id = (@@ID@@).Trim()
    if (-not $id) { return $false }
    foreach ($want in $SystemIds) {
        @@MATCH@@
    }
    return $false
}
", "ID", id, "MATCH", match);
        }

        static string Header(string title)
        {
            return "# " + title + "\n# Built by PatchVice.\n";
        }

        static string Data(BiosPackageRequest r, string target, bool withTarget, bool withIds)
        {
            StringBuilder b = new StringBuilder();
            b.Append("$Vendor = ").Append(PsQuote(Vendors.Name(r.Vendor))).Append("\n");
            b.Append("$Model = ").Append(PsQuote(r.Model)).Append("\n");
            if (withIds)
            {
                List<string> q = new List<string>();
                foreach (string id in CleanIds(r)) q.Add(PsQuote(id));
                b.Append("$SystemIds = @(").Append(string.Join(", ", q.ToArray())).Append(")\n");
            }
            if (withTarget) b.Append("$TargetVersion = ").Append(PsQuote(target)).Append("\n");
            return b.ToString();
        }

        public static string DetectScript(string target)
        {
            return Fill(Header("Detection: writes Installed and exits 0 when this PC has the BIOS or a newer one.") + @"Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$TargetVersion = @@TARGET@@

@@FUNCS@@
try {
    if (Test-BiosCurrent) {
        Write-Output 'Installed'
        exit 0
    }
} catch {
}
exit 1
", "TARGET", PsQuote(target), "FUNCS", BiosFunctions);
        }

        public static string RequirementScript(BiosPackageRequest r)
        {
            return Fill(Header("Requirement: writes True when this PC is the model of the package, else False.") + @"Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

@@DATA@@
@@MODEL@@
try {
    if (Test-Model) { Write-Output 'True' } else { Write-Output 'False' }
} catch {
    Write-Output 'False'
}
exit 0
", "DATA", Data(r, null, false, true), "MODEL", ModelFunctions(r.Vendor));
        }

        public static string UninstallScript()
        {
            return Header("Uninstall: nothing to do.") + @"# A BIOS cannot be uninstalled. This script only exists so that the app has an uninstall command.
# To go back to an older BIOS, deploy that BIOS as a new package.
exit 0
";
        }

        // The vendor's own way to run the update and what its exit codes mean. Placeholders:
        // %FILE% the BIOS file, %DIR% the work folder, %LOG% the log file, %TOOL% the update tool found in %DIR%,
        // %PASSWORD% / %PWDBIN% the password text / password file.
        sealed class Plan
        {
            public string Extract = "";
            public string Install = "";
            public string Tools = "";
            public string PasswordArg = "";
            public List<int> Done = new List<int>(), Reboot = new List<int>(), Current = new List<int>();
        }

        static Plan MakePlan(BiosPackageRequest r)
        {
            Plan p = new Plan();
            CatalogUpdate u = r.Update;
            switch (r.Vendor)
            {
                case Vendor.Dell:
                    p.Install = "\"%FILE%\" /s /l=\"%LOG%\"";
                    p.PasswordArg = "/p=%PASSWORD%";
                    p.Done.Add(0);
                    p.Reboot.Add(2); p.Reboot.Add(6);
                    p.Current.Add(3);
                    break;
                case Vendor.HP:
                    p.Extract = "\"%FILE%\" -s -e -f\"%DIR%\"";
                    p.Install = "\"%TOOL%\" -s -b";
                    p.Tools = "HpFirmwareUpdRec64.exe, HpFirmwareUpdRec.exe";
                    p.PasswordArg = "-p\"%PWDBIN%\"";
                    p.Done.Add(0);
                    p.Reboot.Add(273); p.Reboot.Add(3010); p.Reboot.Add(1641);
                    p.Current.Add(282);
                    break;
                default:
                    p.Extract = string.IsNullOrEmpty(u.ExtractCommand) ? "\"%FILE%\" /VERYSILENT /DIR=\"%DIR%\" /EXTRACT=\"YES\"" : u.ExtractCommand;
                    p.Install = string.IsNullOrEmpty(u.InstallCommand) ? "\"%TOOL%\" -s" : u.InstallCommand;
                    p.Tools = "Winuptp64.exe, winuptp.exe";
                    p.Done.Add(0);
                    p.Reboot.Add(3010); p.Reboot.Add(1);
                    break;
            }
            p.Extract = QuoteFile(p.Extract.Replace("%PACKAGEPATH%", "%DIR%"));
            p.Install = QuoteFile(p.Install.Replace("%PACKAGEPATH%", "%DIR%"));
            // The package never restarts the PC itself: Intune or Configuration Manager decides when (the exit code says it is needed).
            p.Install = VendorRestartRules.Neutralize(p.Install, r.Vendor, null);
            if (u.SuccessCodes != null) foreach (int c in u.SuccessCodes) if (!p.Reboot.Contains(c) && !p.Current.Contains(c) && !p.Done.Contains(c)) p.Done.Add(c);
            if (u.RebootCodes != null) foreach (int c in u.RebootCodes) if (!p.Reboot.Contains(c) && !p.Current.Contains(c)) { p.Done.Remove(c); p.Reboot.Add(c); }
            return p;
        }

        // %FILE% is a path that can have spaces (the package folder); one that is not between quotes gets them.
        public static string QuoteFile(string command)
        {
            if (string.IsNullOrEmpty(command)) return command;
            return Regex.Replace(command, "(?<!\")%FILE%(?!\")", "\"%FILE%\"", RegexOptions.IgnoreCase);
        }

        static string ToolList(string tools)
        {
            if (string.IsNullOrEmpty(tools)) return "@()";
            List<string> l = new List<string>();
            foreach (string t in tools.Split(',')) l.Add(PsQuote(t.Trim()));
            return "@(" + string.Join(", ", l.ToArray()) + ")";
        }

        static string BitLockerFunction(Vendor v)
        {
            if (v == Vendor.HP)
                return @"# HpFirmwareUpdRec suspends BitLocker itself (-b).
function Suspend-BitLockerForBios {
    Write-Log 'BitLocker: left to HpFirmwareUpdRec.'
}
";
            return @"# One BIOS update needs BitLocker suspended for the restarts it takes.
function Suspend-BitLockerForBios {
    if (-not (Get-Command -Name Get-BitLockerVolume -ErrorAction SilentlyContinue)) {
        Write-Log 'BitLocker: the BitLocker commands are not on this PC. Not changed.'
        return
    }
    $vol = Get-BitLockerVolume -MountPoint $env:SystemDrive -ErrorAction Stop
    if ([string]$vol.ProtectionStatus -ne 'On') {
        Write-Log 'BitLocker: protection is off. Not changed.'
        return
    }
    Suspend-BitLocker -MountPoint $env:SystemDrive -RebootCount 2 | Out-Null
    $script:BitLockerSuspended = $true
    Write-Log 'BitLocker: suspended for 2 restarts.'
}
";
        }

        public static string InstallScript(BiosPackageRequest r, string biosName, string target)
        {
            Plan p = MakePlan(r);
            if (r.PasswordMode == BiosPasswordMode.None) p.PasswordArg = "";
            return Fill(Header("Install: one BIOS update for one model. Exit 0 done or already current, 3010 restart needed, 1618 try again later, 1 failed.") + @"param(
    # A file with the BIOS password (Dell: text, HP: .bin). Not logged.
    [string]$PasswordFile = ''
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Run in 64-bit PowerShell: the Intune agent starts a 32-bit one.
if ($env:PROCESSOR_ARCHITEW6432) {
    $sysnative = Join-Path $env:SystemRoot 'Sysnative\WindowsPowerShell\v1.0\powershell.exe'
    $again = @('-ExecutionPolicy', 'Bypass', '-NoProfile', '-File', $PSCommandPath)
    if ($PasswordFile) { $again += @('-PasswordFile', $PasswordFile) }
    & $sysnative @again
    exit $LASTEXITCODE
}

@@DATA@@$BiosFile = @@FILE@@
$ExtractCommand = @@EXTRACT@@
$InstallCommand = @@INSTALL@@
$PasswordArgument = @@PWARG@@
$ToolNames = @@TOOLS@@
$DoneCodes = @(@@DONE@@)
$RebootCodes = @(@@REBOOT@@)
$CurrentCodes = @(@@CURRENT@@)

$LogDir = Join-Path $env:ProgramData 'PatchVice\Logs'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$LogFile = Join-Path $LogDir ('Bios-' + $Vendor + '-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')
# A new folder that only SYSTEM and Administrators can write, so no user can put a file (a DLL) next to the vendor tool.
$WorkDir = Join-Path $env:SystemRoot ('Temp\PatchVice-Bios-' + [guid]::NewGuid().ToString('N'))
$script:Password = ''
$script:BitLockerSuspended = $false
$script:PasswordPath = ''

function Write-Log([string]$Message) {
    Add-Content -LiteralPath $LogFile -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $Message)
}

function New-SecureFolder([string]$Path) {
    $sec = New-Object System.Security.AccessControl.DirectorySecurity
    $sec.SetAccessRuleProtection($true, $false)
    $inherit = [System.Security.AccessControl.InheritanceFlags]'ContainerInherit, ObjectInherit'
    foreach ($sid in @('S-1-5-18', 'S-1-5-32-544')) {
        $id = New-Object System.Security.Principal.SecurityIdentifier($sid)
        $rule = New-Object System.Security.AccessControl.FileSystemAccessRule($id, [System.Security.AccessControl.FileSystemRights]::FullControl, $inherit, [System.Security.AccessControl.PropagationFlags]::None, [System.Security.AccessControl.AccessControlType]::Allow)
        $sec.AddAccessRule($rule)
    }
    [System.IO.Directory]::CreateDirectory($Path, $sec) | Out-Null
}

@@MODEL@@
@@FUNCS@@
# True on AC power with at least 30 percent charge. A PC without a battery counts as on AC power.
function Test-Power {
    $status = @(Get-CimInstance -Namespace root\wmi -ClassName BatteryStatus -ErrorAction SilentlyContinue)
    if ($status.Count -gt 0) {
        $online = $false
        foreach ($s in $status) { if ($s.PowerOnline) { $online = $true } }
        if (-not $online) { Write-Log 'The PC is on battery power.'; return $false }
    }
    foreach ($b in @(Get-CimInstance -ClassName Win32_Battery -ErrorAction SilentlyContinue)) {
        if ($null -ne $b.EstimatedChargeRemaining -and $b.EstimatedChargeRemaining -lt 30) { Write-Log ('The battery is at ' + $b.EstimatedChargeRemaining + ' percent.'); return $false }
    }
    return $true
}

@@BITLOCKER@@
# Fills in the placeholders of a command line. The password is only put in when $Real is true.
function Expand-Command([string]$Text, [string]$Tool, [bool]$Real) {
    $pw = '<hidden>'
    if ($Real) { $pw = $script:Password }
    $t = $Text.Replace('%FILE%', (Join-Path $PSScriptRoot $BiosFile))
    $t = $t.Replace('%DIR%', $WorkDir).Replace('%LOG%', $LogFile).Replace('%TOOL%', $Tool)
    $t = $t.Replace('%PASSWORD%', $pw)
    $t = $t.Replace('%PWDBIN%', $script:PasswordPath)
    return $t
}

# Runs a command line and waits. Returns the exit code.
function Start-VendorTool([string]$Line) {
    $exe = ''
    $rest = ''
    if ($Line.StartsWith('""')) {
        $end = $Line.IndexOf('""', 1)
        if ($end -lt 0) { throw 'The command line is not valid.' }
        $exe = $Line.Substring(1, $end - 1)
        $rest = $Line.Substring($end + 1).Trim()
    } else {
        $sp = $Line.IndexOf(' ')
        if ($sp -lt 0) { $exe = $Line } else { $exe = $Line.Substring(0, $sp); $rest = $Line.Substring($sp + 1).Trim() }
    }
    if (-not [System.IO.Path]::IsPathRooted($exe)) {
        $local = Join-Path $WorkDir $exe
        if (Test-Path -LiteralPath $local) { $exe = $local }
    }
    $dir = Split-Path -Parent $exe
    if (-not $dir -or -not (Test-Path -LiteralPath $dir)) { $dir = $PSScriptRoot }
    if (-not $rest) { $rest = ' ' }
    $proc = Start-Process -FilePath $exe -ArgumentList $rest -WorkingDirectory $dir -Wait -PassThru -WindowStyle Hidden
    return [int]$proc.ExitCode
}

function Install-Bios {
    Write-Log ('PatchVice BIOS package: ' + $Vendor + ' ' + $Model + ' to ' + $TargetVersion)
    if (-not (Test-Model)) {
        Write-Log 'This PC is not the model of this package. Nothing was done.'
        return 1
    }
    if (Test-BiosCurrent) {
        Write-Log 'The BIOS is already this version or newer.'
        return 0
    }
    if (-not (Test-Power)) {
        Write-Log 'A BIOS update needs AC power and a charged battery. Try again later.'
        return 1618
    }
    $file = Join-Path $PSScriptRoot $BiosFile
    if (-not (Test-Path -LiteralPath $file)) { throw ('The BIOS file is missing: ' + $BiosFile) }

    $script:PasswordPath = ''
    $extraArgument = ''
    if ($PasswordFile) {
        if (-not $PasswordArgument) { throw 'This package was built without BIOS password support.' }
        $pwPath = $PasswordFile
        if (-not [System.IO.Path]::IsPathRooted($pwPath)) { $pwPath = Join-Path $PSScriptRoot $pwPath }
        if (-not (Test-Path -LiteralPath $pwPath)) { throw 'The BIOS password file is missing.' }
        $script:PasswordPath = $pwPath
        if ($PasswordArgument.Contains('%PASSWORD%')) {
            $script:Password = ((Get-Content -LiteralPath $pwPath -Raw) -replace '[\r\n]+$', '')
            if ($script:Password -match '[\s""]') { throw 'The BIOS password has a space or a quote. It cannot be passed on the command line.' }
        }
        $extraArgument = ' ' + $PasswordArgument
        Write-Log 'A BIOS password file is used.'
    }

    New-SecureFolder $WorkDir

    $tool = ''
    if ($ExtractCommand) {
        $line = Expand-Command $ExtractCommand '' $false
        Write-Log ('Extract: ' + $line)
        $rc = Start-VendorTool (Expand-Command $ExtractCommand '' $true)
        Write-Log ('Extract exit code ' + $rc)
        if ($rc -ne 0) { return 1 }
    }
    if ($InstallCommand.Contains('%TOOL%')) {
        foreach ($name in $ToolNames) {
            $found = Get-ChildItem -LiteralPath $WorkDir -Recurse -File -Filter $name -ErrorAction SilentlyContinue | Select-Object -First 1
            if ($found) { $tool = $found.FullName; break }
        }
        if (-not $tool) { throw 'The update tool was not found in the extracted files.' }
    }

    Suspend-BitLockerForBios

    $command = $InstallCommand + $extraArgument
    Write-Log ('Install: ' + (Expand-Command $command $tool $false))
    $rc = Start-VendorTool (Expand-Command $command $tool $true)
    Write-Log ('Install exit code ' + $rc)

    if ($CurrentCodes -contains $rc) { Write-Log 'The vendor tool says the BIOS is already current.'; return 0 }
    if ($RebootCodes -contains $rc) { Write-Log 'The BIOS is ready. It is applied at the next restart.'; return 3010 }
    if ($DoneCodes -contains $rc) {
        if (Test-BiosCurrent) { return 0 }
        Write-Log 'The BIOS is ready. It is applied at the next restart.'
        return 3010
    }
    Write-Log 'The update failed.'
    return 1
}

$exitCode = 1
try {
    $exitCode = Install-Bios
} catch {
    Write-Log ('Failed: ' + $_.Exception.Message)
    $exitCode = 1
}
if ($exitCode -ne 0 -and $exitCode -ne 3010 -and $script:BitLockerSuspended) {
    try {
        Resume-BitLocker -MountPoint $env:SystemDrive | Out-Null
        Write-Log 'BitLocker: protection is on again, as the BIOS was not staged.'
    } catch {
        Write-Log ('BitLocker: could not turn protection on again: ' + $_.Exception.Message)
    }
}
if (Test-Path -LiteralPath $WorkDir) { Remove-Item -LiteralPath $WorkDir -Recurse -Force -ErrorAction SilentlyContinue }
Write-Log ('Exit ' + $exitCode)
exit $exitCode
",
                "DATA", Data(r, target, true, true),
                "FILE", PsQuote(biosName),
                "EXTRACT", PsQuote(p.Extract),
                "INSTALL", PsQuote(p.Install),
                "PWARG", PsQuote(p.PasswordArg),
                "TOOLS", ToolList(p.Tools),
                "DONE", Codes(p.Done),
                "REBOOT", Codes(p.Reboot),
                "CURRENT", Codes(p.Current),
                "MODEL", ModelFunctions(r.Vendor),
                "FUNCS", BiosFunctions,
                "BITLOCKER", BitLockerFunction(r.Vendor));
        }

        // ---------- README ----------

        static string Readme(BiosPackageRequest r, BiosPackageResult res, string biosName, string pwName)
        {
            string vendor = Vendors.Name(r.Vendor);
            StringBuilder b = new StringBuilder();
            b.Append("PatchVice BIOS package\n");
            b.Append("======================\n\n");
            b.Append(res.DisplayName).Append("\n");
            b.Append("Vendor: ").Append(vendor).Append("   Models (system ids): ").Append(string.Join(", ", CleanIds(r).ToArray())).Append("\n");
            b.Append("BIOS file: ").Append(biosName).Append("\n");
            b.Append("Target version: ").Append(res.TargetVersion).Append("\n\n");
            b.Append("What it does\n------------\n");
            b.Append("1. Checks the model. On any other model it does nothing and exits 1.\n");
            b.Append("2. Exits 0 when the BIOS is already this version or newer.\n");
            b.Append("3. Needs AC power and at least 30 percent battery. Otherwise it exits 1618 (Intune tries again later).\n");
            b.Append("4. Suspends BitLocker for 2 restarts when it is on").Append(r.Vendor == Vendor.HP ? " (for HP the vendor tool does this)" : "").Append(".\n");
            b.Append("5. Runs the vendor tool. It never restarts the PC itself. It exits 3010 and Intune or the user restarts.\n");
            b.Append("6. Writes a log to %ProgramData%\\PatchVice\\Logs\\Bios-").Append(vendor).Append("-<time>.log. The password is never written to it.\n\n");
            b.Append("Exit codes\n----------\n");
            b.Append("0     done, or the BIOS was already current\n");
            b.Append("3010  the BIOS is staged and needs a restart (Intune: soft reboot)\n");
            b.Append("1618  no AC power or battery too low (Intune: retry)\n");
            b.Append("1     failed, or not this model. See the log.\n\n");
            b.Append("Intune Win32 app\n----------------\n");
            b.Append("Pack this folder with the IntuneWin packer. Setup file: ").Append(InstallName).Append("\n");
            b.Append("Install command:   ").Append(res.InstallCommand).Append("\n");
            b.Append("Uninstall command: ").Append(res.UninstallCommand).Append("  (a BIOS cannot be uninstalled)\n");
            b.Append("Install behavior:  System. Device restart behavior: determine behavior based on return codes.\n");
            b.Append("Return codes:      0 and 1707 success, 3010 soft reboot, 1641 hard reboot, 1618 retry (the Intune defaults).\n");
            b.Append("Requirement rule:  script ").Append(RequirementName).Append(", run as System, 64-bit, output type String, equals True.\n");
            b.Append("Detection rule:    script ").Append(DetectName).Append(", 64-bit, no signature check. Found when it exits 0 and writes Installed.\n");
            b.Append("Until the PC has restarted, Intune sees the app as not detected. That is expected for a BIOS.\n\n");
            b.Append("Configuration Manager\n---------------------\n");
            b.Append("Create an application with a script deployment type. Install: ").Append(res.InstallCommand).Append("\n");
            b.Append("Detection: the script ").Append(DetectName).Append(". Requirement: a global condition from ").Append(RequirementName).Append(" (string, equals True).\n");
            b.Append("Set the exit code 3010 to Success (reboot required) and 1618 to Failure (retry).\n\n");
            if (pwName != null)
            {
                b.Append("BIOS password\n-------------\n");
                b.Append("The install command passes -PasswordFile \"").Append(pwName).Append("\". ");
                b.Append(r.PasswordMode == BiosPasswordMode.DellPlain ? "The file holds the password as plain text on one line (no space or quote)." : "The file is the HP password .bin made with the HP BIOS Configuration Utility.");
                b.Append("\nThe file is part of the package. Limit who can read the app.\n\n");
            }
            b.Append("Test first\n----------\n");
            b.Append("Try it on one PC of the model, as SYSTEM (for example with PsExec -s), with the PC on AC power:\n");
            b.Append("  ").Append(res.InstallCommand).Append("\n");
            b.Append("Then read the log, restart, and run ").Append(DetectName).Append(" to see Installed.\n");
            return b.ToString();
        }
    }
}
