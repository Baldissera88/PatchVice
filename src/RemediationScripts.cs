namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    public sealed class RemediationOptions
    {
        // The kinds to handle. Empty means driver, firmware, software and dock (never BIOS).
        public List<UpdateKind> Kinds = new List<UpdateKind>();
        // Optional, Recommended or Critical; Optional and Unknown mean all.
        public Severity MinSeverity = Severity.Recommended;
    }

    public sealed class RemediationPair
    {
        // Intune remediation: detection exits 1 when updates are available, remediation installs them.
        public string Detection;
        public string Remediation;
        // Configuration Manager configuration item: the discovery script writes True when nothing is available (compliant).
        public string ConfigMgrDiscovery;
        // The same remediation script, for the item's remediation of the noncompliant setting.
        public string ConfigMgrRemediation;
        public List<string> Warnings = new List<string>();
    }

    // Generates the PowerShell for Intune proactive remediations and a Configuration Manager configuration item
    // around PatchVice.exe /detect and /install. The exe path comes from HKLM\SOFTWARE\PatchVice InstallDir,
    // else %ProgramFiles%\PatchVice.
    public static class RemediationScriptBuilder
    {
        public const string DetectionName = "Detect-PatchViceUpdates.ps1";
        public const string RemediationName = "Remediate-PatchViceUpdates.ps1";
        public const string DiscoveryName = "Discover-PatchViceUpdates.ps1";

        public static string KindArgument(RemediationOptions o)
        {
            List<UpdateKind> kinds = o == null || o.Kinds == null ? new List<UpdateKind>() : o.Kinds;
            if (kinds.Count == 0) { kinds = new List<UpdateKind>(); kinds.Add(UpdateKind.Driver); kinds.Add(UpdateKind.Firmware); kinds.Add(UpdateKind.Software); kinds.Add(UpdateKind.Dock); }
            List<string> names = new List<string>();
            foreach (UpdateKind k in new UpdateKind[] { UpdateKind.Bios, UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock })
                if (kinds.Contains(k)) names.Add(k.ToString().ToLowerInvariant());
            if (names.Count == 0) throw new ArgumentException("Choose at least one kind of update.");
            return string.Join(",", names.ToArray());
        }

        public static string SeverityArgument(RemediationOptions o)
        {
            Severity s = o == null ? Severity.Recommended : o.MinSeverity;
            if (s == Severity.Critical) return "critical";
            if (s == Severity.Recommended) return "recommended";
            return "all";
        }

        public static RemediationPair Build(RemediationOptions o)
        {
            string kind = KindArgument(o);
            string sev = SeverityArgument(o);
            RemediationPair p = new RemediationPair();
            if (("," + kind + ",").Contains(",bios,"))
                p.Warnings.Add("BIOS is included. The remediation would flash the BIOS on PCs that nobody is watching, at any time Intune runs it. Make sure BitLocker, passwords and restarts are handled, and start with a small pilot group.");
            string common = Common(kind, sev);
            p.Detection = Detection(common, kind, sev, false);
            p.ConfigMgrDiscovery = Detection(common, kind, sev, true);
            p.Remediation = Remediation(common, kind, sev);
            p.ConfigMgrRemediation = p.Remediation;
            return p;
        }

        // Writes the four files into the folder and returns their paths.
        public static List<string> Write(string folder, RemediationPair p)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("Give a folder.");
            Directory.CreateDirectory(folder);
            List<string> paths = new List<string>();
            string[][] files = new string[][]
            {
                new string[] { DetectionName, p.Detection },
                new string[] { RemediationName, p.Remediation },
                new string[] { DiscoveryName, p.ConfigMgrDiscovery },
                new string[] { "ConfigMgr-" + RemediationName, p.ConfigMgrRemediation },
            };
            foreach (string[] f in files)
            {
                string path = Path.Combine(folder, f[0]);
                File.WriteAllText(path, Regex.Replace(f[1], "\r?\n", "\r\n"), new UTF8Encoding(false));
                paths.Add(path);
            }
            return paths;
        }

        static string Fill(string t, string kind, string sev, string common)
        {
            return t.Replace("@@COMMON@@", common).Replace("@@KIND@@", kind).Replace("@@SEVERITY@@", sev);
        }

        // Finds the exe in the 64-bit registry view and Program Files, also from a 32-bit PowerShell.
        static string Common(string kind, string sev)
        {
            return Fill(@"Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$Kinds = '@@KIND@@'
$Severity = '@@SEVERITY@@'

function Get-PatchViceExe {
    $dir = $null
    try {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
        $key = $base.OpenSubKey('SOFTWARE\PatchVice')
        if ($key) { $dir = [string]$key.GetValue('InstallDir'); $key.Close() }
    } catch { }
    if (-not $dir) {
        $pf = $env:ProgramW6432
        if (-not $pf) { $pf = $env:ProgramFiles }
        $dir = Join-Path $pf 'PatchVice'
    }
    $exe = Join-Path $dir 'PatchVice.exe'
    if (Test-Path -LiteralPath $exe) { return $exe }
    return $null
}

function Start-PatchVice([string]$Exe, [string]$Arguments) {
    $proc = Start-Process -FilePath $Exe -ArgumentList $Arguments -Wait -PassThru -WindowStyle Hidden
    return [int]$proc.ExitCode
}
", kind, sev, "");
        }

        // What /detect found, as one line. The JSON layout is read leniently: a list named updates, findings or items.
        const string SummaryFunction = @"function Get-Summary([string]$JsonFile) {
    try {
        $j = Get-Content -LiteralPath $JsonFile -Raw | ConvertFrom-Json
        $list = @()
        foreach ($name in 'updates', 'findings', 'items') {
            $prop = $j.PSObject.Properties[$name]
            if ($prop) { $list = @($prop.Value); break }
        }
        $found = @($list | Where-Object { -not $_.PSObject.Properties['state'] -or $_.state -eq 'Available' })
        if ($found.Count -eq 0) { return 'Updates are available.' }
        $names = @()
        foreach ($f in ($found | Select-Object -First 3)) {
            $title = ''
            if ($f.PSObject.Properties['title']) { $title = [string]$f.title }
            elseif ($f.PSObject.Properties['name']) { $title = [string]$f.name }
            if ($title) { $names += $title }
        }
        $text = [string]$found.Count + ' updates are available'
        if ($names.Count -gt 0) { $text += ': ' + ($names -join '; ') }
        if ($found.Count -gt $names.Count -and $names.Count -gt 0) { $text += '; and more' }
        return $text + '.'
    } catch {
        return 'Updates are available.'
    }
}
";

        static string Detection(string common, string kind, string sev, bool configMgr)
        {
            string head = configMgr
                ? "# Configuration Manager configuration item: discovery script, data type Boolean.\n# Writes True when PatchVice finds no updates of these kinds (or the PC is not supported), False when it does or cannot check.\n"
                : "# Intune remediation: detection. Exits 0 when nothing is available, 1 when PatchVice found updates of these kinds.\n";
            string body = configMgr
                ? @"$exe = Get-PatchViceExe
if (-not $exe) { Write-Output 'False'; exit 0 }
$json = Join-Path $env:TEMP ('PatchViceDetect-' + [guid]::NewGuid().ToString('N') + '.json')
try {
    $rc = Start-PatchVice $exe ('/detect /kind ' + $Kinds + ' /severity ' + $Severity + ' /json ""' + $json + '""')
} catch {
    Write-Output 'False'
    exit 0
} finally {
    if (Test-Path -LiteralPath $json) { Remove-Item -LiteralPath $json -Force -ErrorAction SilentlyContinue }
}
if ($rc -eq 0 -or $rc -eq 4) { Write-Output 'True' } else { Write-Output 'False' }
exit 0
"
                : @"@@SUMMARY@@
$exe = Get-PatchViceExe
if (-not $exe) {
    Write-Output 'PatchVice is not installed on this PC.'
    exit 0
}
$json = Join-Path $env:TEMP ('PatchViceDetect-' + [guid]::NewGuid().ToString('N') + '.json')
try {
    $rc = Start-PatchVice $exe ('/detect /kind ' + $Kinds + ' /severity ' + $Severity + ' /json ""' + $json + '""')
    if ($rc -eq 1) {
        Write-Output (Get-Summary $json)
        exit 1
    }
    if ($rc -eq 0) { Write-Output 'No updates are available.'; exit 0 }
    if ($rc -eq 4) { Write-Output 'This PC is not supported by PatchVice.'; exit 0 }
    Write-Output ('PatchVice could not check for updates (exit code ' + $rc + ').')
    exit 0
} catch {
    Write-Output ('PatchVice could not check for updates: ' + $_.Exception.Message)
    exit 0
} finally {
    if (Test-Path -LiteralPath $json) { Remove-Item -LiteralPath $json -Force -ErrorAction SilentlyContinue }
}
";
            string all = head + common + "\n" + (configMgr ? "" : "") + body;
            return Fill(all.Replace("@@SUMMARY@@", SummaryFunction), kind, sev, common);
        }

        static string Remediation(string common, string kind, string sev)
        {
            string text = "# Remediation: installs the updates that the detection found. Never restarts the PC.\n# Exit 0 when done (also when a restart is needed, 3010), 1 when it failed.\n"
                + common + @"
$exe = Get-PatchViceExe
if (-not $exe) {
    Write-Output 'PatchVice is not installed on this PC.'
    exit 1
}
$logDir = Join-Path $env:ProgramData 'PatchVice\Logs'
New-Item -ItemType Directory -Force -Path $logDir | Out-Null
$log = Join-Path $logDir ('Remediation-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')
try {
    $rc = Start-PatchVice $exe ('/install /kind ' + $Kinds + ' /severity ' + $Severity + ' /noreboot /log ""' + $log + '""')
} catch {
    Write-Output ('PatchVice could not install: ' + $_.Exception.Message)
    exit 1
}
if ($rc -eq 0) { Write-Output 'Updates installed.'; exit 0 }
if ($rc -eq 3010) { Write-Output 'Updates installed. A restart is needed.'; exit 0 }
Write-Output ('PatchVice install failed (exit code ' + $rc + '). See ' + $log)
exit 1
";
            return text;
        }
    }
}
