namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // One value that the agent keeps under HKLM\SOFTWARE\PatchVice\Smart for reports: name, type (S text, D number) and the
    // key of the PV1 line that carries it.
    public sealed class SmartValue
    {
        public string Name;
        public bool Number;
        public string Pv1;
        public SmartValue(string name, bool number, string pv1) { Name = name; Number = number; Pv1 = pv1; }
    }

    // Generators for rolling Smart updates out: the Intune platform scripts, the status remediation, the ring files for
    // Intune, GPO and Configuration Manager, and the hardware inventory MOF. Strings only, plus Write(folder).
    public static class SmartRollout
    {
        public const string RegisterName = "Register-PatchViceSmartUpdates.ps1";
        public const string UnregisterName = "Unregister-PatchViceSmartUpdates.ps1";
        public const string StatusName = "Report-PatchViceSmartStatus.ps1";
        // The version of the status script text; raised when the text or the fields it writes change (1.4: hf, hi, sbc). Upload the new script to Intune when it is higher than the one there.
        public const string StatusVersion = "1.5"; // 1.5 review: the script writes apw=
        public const string RemediationDisplayName = "PatchVice Smart updates status";
        public const string RegKey = @"SOFTWARE\PatchVice\Smart";
        public const string PolicyKey = @"SOFTWARE\Policies\PatchVice\Smart";
        // Intune keeps at most this many characters of what a detection script writes.
        public const int MaxLine = 2048;

        // The status values of HKLM\SOFTWARE\PatchVice\Smart, written by the agent (SmartAgent) after every run.
        public static readonly SmartValue[] Values =
        {
            new SmartValue("Ring", false, "ring"),
            new SmartValue("Schedule", false, "sched"),
            new SmartValue("Enabled", true, "on"),
            new SmartValue("Mode", false, "mode"),
            new SmartValue("Waiting", true, "waiting"),
            new SmartValue("Installed", true, "installed"),
            new SmartValue("Held", true, "held"),
            new SmartValue("RestartPending", true, "restart"),
            new SmartValue("RestartDeadline", false, "deadline"),
            new SmartValue("HealthProblems", true, "health"),
            new SmartValue("LastRun", false, "run"),
            new SmartValue("LastError", false, "err"),
            new SmartValue("Conflicts", false, "conflicts"),
            new SmartValue("ConflictCount", true, "conflicts"),
            new SmartValue("Summary", false, "sum")
        };

        public static string Crlf(string s)
        {
            return Regex.Replace(s ?? "", "\r?\n", "\r\n");
        }

        // Finds the exe in the 64-bit registry view and Program Files, also from a 32-bit PowerShell.
        const string FindExe = @"function Get-PatchViceExe {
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
";

        static string Run(string verb, string what, string already)
        {
            return @"# " + (verb == "/register" ? RegisterName : UnregisterName) + @"
# Intune platform script (Devices, Scripts and remediations, Platform scripts).
# Run it as the system account, with the 64-bit PowerShell host, no signature check.
# " + what + @"
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

" + FindExe + @"
$exe = Get-PatchViceExe
if (-not $exe) {
    Write-Output 'PatchVice is not installed on this PC.'
    exit 2
}
try {
    $proc = Start-Process -FilePath $exe -ArgumentList '" + verb + @"' -Wait -PassThru -WindowStyle Hidden
    $code = [int]$proc.ExitCode
} catch {
    Write-Output ('PatchVice could not be started: ' + $_.Exception.Message)
    exit 1
}
Write-Output ('PatchVice " + verb + @" finished with exit code ' + $code + '.')
exit $code
";
        }

        public static string RegisterScript()
        {
            return Crlf(Run("/register", "Creates the scheduled tasks of Smart updates (the agent and the notices). Safe to run again.", ""));
        }

        public static string UnregisterScript()
        {
            return Crlf(Run("/unregister", "Removes the scheduled tasks of Smart updates. The PatchVice program stays.", ""));
        }

        // The status remediation: detection only. It writes one line and exits 1 when a restart is pending or the health check
        // found a problem, so Intune shows "with issues". The line is built as Pv1.Line does.
        public static string StatusScript()
        {
            string s = @"# " + StatusName + @"
# Script version " + StatusVersion + @" (PatchVice 1.5)
# Intune remediation (Devices, Scripts and remediations, Remediations): a detection script only, no remediation script.
# Run it as the system account, with the 64-bit PowerShell host, no signature check, once a day.
# It reads HKLM\SOFTWARE\PatchVice\Smart and writes ONE line (at most " + MaxLine + @" characters):
# PV1|ring=Early|sched=Weekly|on=1|waiting=3|installed=2|held=1|restart=1|deadline=2026-12-18T17:00|health=0|run=2026-12-16T13:12|err=|sum=text
# When other update tools are found on the PC, |conflicts=WindowsUpdateDrivers,DellCommandUpdate comes before |sum=.
# |cves=<open high advisories> and |bios=<BIOS settings that differ from the policy> (1.3) follow |conflicts= and are left out when not known.
# |hf=<failed updates> and |hi=<installed updates> (1.4, vendor:id keys of the last 14 days) follow the other fields and are left out when not known.
# |sbc=upd, prog, bios, none, task, off, legacy, err or unk (1.4, the 2023 Secure Boot certificates) follows |bios= and is left out when not known.
# |apw=<updates that wait for approval> (1.5, approve first) follows |sbc= and is left out when approval is not required.
# |mode=Off, ReportOnly or On follows |on= (1.2 and later; ReportOnly installs nothing and never restarts the PC).
# sched is the restart schedule: Daily, Weekly or Monthly (the Schedule value, else the policy RestartSchedule, else Weekly).
# Exit 0: no restart pending and no health problem. Exit 1: a restart is pending or a device has a problem.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$MaxLine = " + MaxLine + @"
$inv = [System.Globalization.CultureInfo]::InvariantCulture

function Get-SmartKey {
    try {
        $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
        return $base.OpenSubKey('" + RegKey + @"')
    } catch { return $null }
}

# Text for the line: no bar, no line break, no control character, cut at Max.
function Get-Text($Key, [string]$Name, [int]$Max) {
    $v = $null
    try { $v = $Key.GetValue($Name) } catch { }
    if ($null -eq $v) { return '' }
    $t = [string]$v
    $t = [regex]::Replace($t, '[|\u0000-\u001F\u007F\s]+', ' ').Trim()
    if ($t.Length -gt $Max) { $t = $t.Substring(0, $Max).Trim() }
    return $t
}

# A number or $null: the value is missing, not a number, or negative (-1 means not known).
function Get-Known($Key, [string]$Name) {
    $v = $null
    try { $v = $Key.GetValue($Name) } catch { }
    if ($null -eq $v) { return $null }
    $n = 0
    if ([int]::TryParse(([string]$v), [System.Globalization.NumberStyles]::Integer, $inv, [ref]$n)) {
        if ($n -lt 0) { return $null }
        if ($n -gt 100000) { return 100000 }
        return $n
    }
    return $null
}

function Get-Number($Key, [string]$Name) {
    $v = $null
    try { $v = $Key.GetValue($Name) } catch { }
    if ($null -eq $v) { return 0 }
    $n = 0
    if ([int]::TryParse(([string]$v), [System.Globalization.NumberStyles]::Integer, $inv, [ref]$n)) {
        if ($n -lt 0) { return 0 }
        if ($n -gt 100000) { return 100000 }
        return $n
    }
    return 0
}

# A date as local yyyy-MM-ddTHH:mm, or empty.
function Get-When($Key, [string]$Name) {
    $v = $null
    try { $v = $Key.GetValue($Name) } catch { }
    if ($null -eq $v) { return '' }
    $d = [datetime]::MinValue
    if ([datetime]::TryParse(([string]$v), $inv, [System.Globalization.DateTimeStyles]::RoundtripKind, [ref]$d)) {
        if ($d.Kind -eq [System.DateTimeKind]::Utc) { $d = $d.ToLocalTime() }
        if ($d.Year -lt 2000) { return '' }
        return $d.ToString('yyyy-MM-ddTHH:mm', $inv)
    }
    return ''
}

function Get-Schedule($Key) {
    $s = Get-Text $Key 'Schedule' 10
    if (-not $s) {
        try {
            $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
            $pk = $base.OpenSubKey('" + PolicyKey + @"')
            if ($pk) { $s = Get-Text $pk 'RestartSchedule' 10; $pk.Close() }
        } catch { }
    }
    if ($s -notin @('Daily', 'Weekly', 'Monthly')) { $s = 'Weekly' }
    return $s
}

$key = Get-SmartKey
if (-not $key) {
    Write-Output 'PV1|ring=|sched=|on=0|waiting=0|installed=0|held=0|restart=0|deadline=|health=0|run=|err=|sum=Smart updates have not run on this PC.'
    exit 0
}

$ring = Get-Text $key 'Ring' 10
if ($ring -notin @('Pilot', 'Early', 'Broad')) { $ring = '' }
$on = 0
if ((Get-Number $key 'Enabled') -ne 0) { $on = 1 }
$restart = 0
if ((Get-Number $key 'RestartPending') -ne 0) { $restart = 1 }
$health = Get-Number $key 'HealthProblems'
$mode = Get-Text $key 'Mode' 12
if ($mode -notin @('Off', 'ReportOnly', 'On')) { $mode = '' }
$head = 'PV1|ring=' + $ring +
    '|sched=' + (Get-Schedule $key) +
    '|on=' + $on
if ($mode) { $head += '|mode=' + $mode }
$head += '|waiting=' + (Get-Number $key 'Waiting') +
    '|installed=' + (Get-Number $key 'Installed') +
    '|held=' + (Get-Number $key 'Held') +
    '|restart=' + $restart +
    '|deadline=' + (Get-When $key 'RestartDeadline') +
    '|health=' + $health +
    '|run=' + (Get-When $key 'LastRun') +
    '|err=' + (Get-Text $key 'LastError' 160)
# Other update tools: source ids only (letters, digits, commas).
$conf = [regex]::Replace((Get-Text $key 'Conflicts' 200), '[^A-Za-z0-9,]', '')
if (-not $conf -and (Get-Number $key 'ConflictCount') -gt 0) { $conf = 'Other' }
if ($conf) { $head += '|conflicts=' + $conf }
$cves = Get-Known $key 'Cves'
if ($null -ne $cves) { $head += '|cves=' + $cves }
$bios = Get-Known $key 'BiosDiffering'
if ($null -ne $bios) { $head += '|bios=' + $bios }
# 1.4 (A): the state of the 2023 Secure Boot certificates, as the agent saw it (one of nine codes).
$sbc = Get-Text $key 'SecureBootCert' 8
if ($sbc -in @('upd', 'prog', 'bios', 'none', 'task', 'off', 'legacy', 'err', 'unk')) { $head += '|sbc=' + $sbc }
# 1.5 (A): updates that wait for approval.
$apw = Get-Known $key 'AwaitingApproval'
if ($null -ne $apw) { $head += '|apw=' + $apw }
# 1.4 (B, fleet hold): the updates that failed (hf) and that were installed (hi) in the last 14 days, as vendor:id, newest first.
# Whole entries only, at most 8 each, and they leave room (60 characters) for the other fields and the summary.
function Get-KeyList($Key, [string]$Name, [int]$Room) {
    $v = $null
    try { $v = $Key.GetValue($Name) } catch { }
    if ($null -eq $v) { return $null }
    $out = New-Object System.Collections.Generic.List[string]
    $len = 0
    foreach ($p in ([string]$v).Split(',')) {
        $k = $p.Trim().ToLowerInvariant()
        if ($k.Length -eq 0 -or $k.Length -gt 80 -or $k -notmatch '^[a-z0-9._-]+:[a-z0-9._-]+$') { continue }
        if ($out.Contains($k) -or $out.Count -ge 8) { continue }
        $add = $k.Length
        if ($out.Count -gt 0) { $add++ }
        if ($len + $add -gt $Room) { break }
        $out.Add($k)
        $len += $add
    }
    return ($out -join ',')
}
$room = $MaxLine - $head.Length - 60 - 14
$hf = Get-KeyList $key 'FailedKeys' $room
if ($null -ne $hf) { $head += '|hf=' + $hf; $room -= $hf.Length }
$hi = Get-KeyList $key 'InstalledKeys' $room
if ($null -ne $hi) { $head += '|hi=' + $hi }
$head += '|sum='
";
            s += @"$sum = Get-Text $key 'Summary' $MaxLine
$key.Close()
$room = $MaxLine - $head.Length
if ($room -lt 0) { $room = 0 }
if ($sum.Length -gt $room) { $sum = $sum.Substring(0, $room).Trim() }
Write-Output ($head + $sum)
if ($restart -ne 0 -or $health -gt 0) { exit 1 }
exit 0
";
            return Crlf(s);
        }

        // ---------- writing ----------

        static string Put(string folder, string name, string text)
        {
            Directory.CreateDirectory(folder);
            string path = Path.Combine(folder, name);
            File.WriteAllText(path, text, new UTF8Encoding(false));
            return path;
        }

        public static List<string> WritePlatformScripts(string folder)
        {
            Check(folder);
            List<string> l = new List<string>();
            l.Add(Put(folder, RegisterName, RegisterScript()));
            l.Add(Put(folder, UnregisterName, UnregisterScript()));
            return l;
        }

        public static List<string> WriteStatusRemediation(string folder)
        {
            Check(folder);
            List<string> l = new List<string>();
            l.Add(Put(folder, StatusName, StatusScript()));
            return l;
        }

        public static List<string> WriteRingFiles(string folder)
        {
            Check(folder);
            List<string> l = new List<string>();
            foreach (Ring r in SmartRings.All) l.Add(Put(folder, SmartRings.RegName(r), SmartRings.RegFile(r)));
            l.Add(Put(folder, SmartRings.CsvName, SmartRings.Csv(",")));
            l.Add(Put(folder, SmartRings.ReadmeName, SmartRings.Readme()));
            return l;
        }

        public static List<string> WriteMof(string folder)
        {
            Check(folder);
            List<string> l = new List<string>();
            l.Add(Put(folder, SmartMof.ConfigurationName, SmartMof.Configuration()));
            l.Add(Put(folder, SmartMof.ImportName, SmartMof.Import()));
            return l;
        }

        // Everything, in subfolders: scripts, remediation, rings, policy, mof.
        public static List<string> Write(string folder)
        {
            Check(folder);
            List<string> l = new List<string>();
            l.AddRange(WritePlatformScripts(Path.Combine(folder, "platform-scripts")));
            l.AddRange(WriteStatusRemediation(Path.Combine(folder, "status-remediation")));
            l.AddRange(WriteRingFiles(Path.Combine(folder, "rings")));
            l.AddRange(SmartPolicyFiles.Write(Path.Combine(folder, "policy")));
            l.AddRange(WriteMof(Path.Combine(folder, "configmgr")));
            return l;
        }

        static void Check(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("Give a folder.");
        }
    }
}
