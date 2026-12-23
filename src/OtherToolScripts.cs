namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // 1.5.1: a ready pair of Intune remediation scripts for other tools that also update drivers or BIOS. The detection makes the
    // same checks as SmartConflicts and changes nothing. The remediation only disables scheduled tasks that VendorSwitch knows,
    // and only for the tools the administrator switches on at the top of the script. Keep the two in step with those classes.
    public static class OtherToolScripts
    {
        public const string DetectionName = "Detect-PatchViceOtherUpdateTools.ps1";
        public const string RemediationName = "Remediate-PatchViceOtherUpdateTools.ps1";
        public const string WindowsSetting = "Do not include drivers with Windows Updates";
        public const string WindowsWhere = "Intune: Settings catalog, Windows Update for Business. Group Policy: Computer Configuration, Administrative Templates, Windows Components, Windows Update, Manage updates offered from Windows Update.";
        public const string PageNote = "These scripts find Dell, HP and Lenovo tools that also update drivers or BIOS. PatchVice does not have to be installed. " +
            "The remediation changes nothing until you set a switch at the top of it to $true. Then it only disables that tool's scheduled update tasks: nothing is uninstalled. " +
            "For drivers from Windows Update no script sets anything: turn on the setting \"" + WindowsSetting + "\" yourself. " + WindowsWhere;

        // The switch of each tool in the remediation script.
        public static readonly string[][] Switches =
        {
            new string[] { SmartConflicts.DellCommandUpdate, "TurnOffDellCommandUpdate" },
            new string[] { SmartConflicts.HpSupportAssistant, "TurnOffHpSupportAssistant" },
            new string[] { SmartConflicts.HpImageAssistant, "TurnOffHpImageAssistant" },
            new string[] { SmartConflicts.LenovoVantage, "TurnOffLenovoVantage" },
            new string[] { SmartConflicts.LenovoSystemUpdate, "TurnOffLenovoSystemUpdate" },
            new string[] { SmartConflicts.LenovoThinInstaller, "TurnOffLenovoThinInstaller" }
        };

        public static string Detection()
        {
            return "# Intune remediation: detection of other tools that update drivers or BIOS on this PC. It changes nothing.\n" +
                "# Exit 1 when such a tool was found, 0 when none was.\n" + Common + DetectionBody.Replace("@@SETTING@@", WindowsSetting);
        }

        public static string Remediation()
        {
            StringBuilder s = new StringBuilder();
            s.Append("# Intune remediation: turns off the automatic updating of other update tools, by disabling their scheduled update tasks.\n");
            s.Append("# Nothing is uninstalled and no policy is set. To undo, enable the tasks named in the output again (Enable-ScheduledTask).\n");
            s.Append("# Exit 0 when done (also when nothing was to be done), 1 when a task could not be disabled.\n\n");
            s.Append("# Set a tool to $true to have its update tasks disabled. As delivered, nothing is changed.\n");
            foreach (string[] w in Switches) s.Append("$").Append(w[1]).Append(" = $false\n");
            s.Append(Common);
            s.Append("\n$wanted = @{\n");
            foreach (string[] w in Switches) s.Append("    '").Append(w[0]).Append("' = $").Append(w[1]).Append('\n');
            s.Append("}\n").Append(RemediationBody.Replace("@@SETTING@@", WindowsSetting));
            return s.ToString();
        }

        // Writes both files into the folder and returns their paths.
        public static List<string> Write(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("Give a folder.");
            Directory.CreateDirectory(folder);
            List<string> paths = new List<string>();
            foreach (string[] f in new string[][] { new string[] { DetectionName, Detection() }, new string[] { RemediationName, Remediation() } })
            {
                string path = Path.Combine(folder, f[0]);
                File.WriteAllText(path, Regex.Replace(f[1], "\r?\n", "\r\n"), new UTF8Encoding(false));
                paths.Add(path);
            }
            return paths;
        }

        // Reading the registry, the installed apps and the scheduled tasks. The 64-bit view, also from a 32-bit PowerShell.
        const string Common = @"
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Open-MachineKey([string]$Path) {
    $base = [Microsoft.Win32.RegistryKey]::OpenBaseKey([Microsoft.Win32.RegistryHive]::LocalMachine, [Microsoft.Win32.RegistryView]::Registry64)
    return $base.OpenSubKey($Path)
}

function Get-MachineValue([string]$Path, [string]$Name) {
    try {
        $key = Open-MachineKey $Path
        if (-not $key) { return $null }
        $value = $key.GetValue($Name)
        $key.Close()
        if ($null -eq $value) { return $null }
        return ([string]$value).Trim()
    } catch {
        return $null
    }
}

function Get-MachineValueName([string]$Path) {
    try {
        $key = Open-MachineKey $Path
        if (-not $key) { return }
        $names = $key.GetValueNames()
        $key.Close()
        return $names
    } catch {
        return
    }
}

function Test-MachineKey([string]$Path) {
    try {
        $key = Open-MachineKey $Path
        if (-not $key) { return $false }
        $key.Close()
        return $true
    } catch {
        return $false
    }
}

function Test-On([string]$Value) {
    return ($Value -eq '1' -or $Value -eq 'true')
}

function Test-Off([string]$Value) {
    return ($Value -eq '0' -or $Value -eq 'false')
}

function Get-AppName {
    foreach ($root in 'SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall', 'SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall') {
        try {
            $key = Open-MachineKey $root
            if (-not $key) { continue }
            foreach ($sub in $key.GetSubKeyNames()) {
                $name = Get-MachineValue ($root + '\' + $sub) 'DisplayName'
                if ($name) { $name }
            }
            $key.Close()
        } catch { }
    }
}

# True when one installed app has all the words in its name.
function Test-App([string[]]$Names, [string[]]$Words) {
    foreach ($name in $Names) {
        $all = $true
        foreach ($word in $Words) {
            if ($name.IndexOf($word, [System.StringComparison]::OrdinalIgnoreCase) -lt 0) { $all = $false }
        }
        if ($all) { return $true }
    }
    return $false
}

# The tool a scheduled task updates for, or nothing. Only update tasks that PatchVice knows by name.
function Get-ToolOfTask([string]$Path) {
    $p = $Path.ToLowerInvariant()
    if ($p.Contains('tvsuupdatetask') -or $p.Contains('tvsu_admincommandline') -or $p.Contains('\lenovo\system update\')) { return 'LenovoSystemUpdate' }
    if ($p.Contains('thininstaller')) { return 'LenovoThinInstaller' }
    if (($p.Contains('vantage') -and $p.Contains('update')) -or ($p.Contains('imcontroller') -and $p.Contains('update'))) { return 'LenovoVantage' }
    if (($p.Contains('\dell\') -and ($p.Contains('commandupdate') -or $p.Contains('command update') -or $p.Contains('dcu'))) -or $p.Contains('\dell command update')) { return 'DellCommandUpdate' }
    if ($p.Contains('hpia') -or $p.Contains('hp image assistant')) { return 'HpImageAssistant' }
    if (($p.Contains('hp support assistant') -or $p.Contains('hpsupportassistant')) -and $p.Contains('update')) {
        if ($p.Contains('image assistant')) { return 'HpImageAssistant' }
        return 'HpSupportAssistant'
    }
    return $null
}

function Get-UpdateTask {
    try {
        $all = Get-ScheduledTask
    } catch {
        return
    }
    foreach ($task in $all) {
        $full = $task.TaskPath + $task.TaskName
        $tool = Get-ToolOfTask $full
        if ($tool) {
            New-Object PSObject -Property @{ Tool = $tool; Full = $full; Path = $task.TaskPath; Name = $task.TaskName; Enabled = ([string]$task.State -ne 'Disabled') }
        }
    }
}

# Whether Windows Update installs drivers: the same checks as PatchVice makes.
function Test-WindowsUpdateDriver {
    $policy = 'SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate'
    if (Test-On (Get-MachineValue $policy 'ExcludeWUDriversInQualityUpdate')) { return $false }
    if (Test-On (Get-MachineValue 'SOFTWARE\Microsoft\PolicyManager\current\device\Update' 'ExcludeWUDriversInQualityUpdate')) { return $false }
    if (Test-On (Get-MachineValue $policy 'DisableWindowsUpdateAccess')) { return $false }
    if ((Get-MachineValue $policy 'WUServer') -and (Test-On (Get-MachineValue ($policy + '\AU') 'UseWUServer'))) {
        if (-not (Test-Off (Get-MachineValue $policy 'SetPolicyDrivenUpdateSourceForDriverUpdates'))) { return $false }
    }
    return $true
}
";

        // A tool whose update tasks are all disabled does not count. Dell Command | Update is judged by its own setting.
        const string DetectionBody = @"
function Test-DellCommandUpdate([string[]]$Apps) {
    if (-not ((Test-App $Apps 'Dell Command', 'Update') -or (Test-MachineKey 'SOFTWARE\Dell\UpdateService'))) { return $false }
    $mode = $null
    $auto = $null
    # The policy wins over the local setting.
    foreach ($path in 'SOFTWARE\Policies\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule', 'SOFTWARE\Policies\Dell\UpdateService', 'SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule') {
        if (-not $mode) { $mode = Get-MachineValue $path 'ScheduleMode' }
        if (-not $auto) { $auto = Get-MachineValue $path 'AutomationMode' }
    }
    if ($mode -eq 'ManualUpdates' -or $mode -eq 'Manual' -or $mode -eq '0') { return $false }
    if ($auto) { return ($auto -like '*Apply*') }
    return [bool]$mode
}

# 'On', 'Off' or 'Unknown' from the Commercial Vantage policy.
function Get-VantagePolicy {
    $path = 'SOFTWARE\Policies\Lenovo\Commercial Vantage'
    $on = $false
    $off = $false
    foreach ($name in Get-MachineValueName $path) {
        if ($name -notlike '*AutoUpdate*') { continue }
        $value = Get-MachineValue $path $name
        if (Test-On $value) { $on = $true }
        if (Test-Off $value) { $off = $true }
    }
    if ($off) { return 'Off' }
    if ($on) { return 'On' }
    return 'Unknown'
}

try {
    $maker = ([string](Get-CimInstance -ClassName Win32_ComputerSystem).Manufacturer).Trim()
    $apps = @(Get-AppName)
    $tasks = @(Get-UpdateTask)
    $enabled = @($tasks | Where-Object { $_.Enabled } | ForEach-Object { $_.Tool })
    $known = @($tasks | ForEach-Object { $_.Tool })
    $found = @()

    if (Test-DellCommandUpdate $apps) { $found += 'Dell Command | Update' }
    if (($maker -eq 'HP' -or $maker -eq 'Hewlett-Packard') -and (Test-App $apps 'HP Support Assistant')) {
        if ($known -notcontains 'HpSupportAssistant' -or $enabled -contains 'HpSupportAssistant') { $found += 'HP Support Assistant' }
    }
    if ($enabled -contains 'HpImageAssistant') { $found += 'HP Image Assistant' }
    $vantage = Get-VantagePolicy
    $vantageApp = Test-App $apps 'Lenovo', 'Vantage'
    if ($vantage -eq 'On' -or ($vantage -eq 'Unknown' -and $maker -eq 'LENOVO' -and $vantageApp)) {
        if ($known -notcontains 'LenovoVantage' -or $enabled -contains 'LenovoVantage') { $found += 'Lenovo Vantage' }
    }
    if ($enabled -contains 'LenovoSystemUpdate') { $found += 'Lenovo System Update' }
    if ($enabled -contains 'LenovoThinInstaller') { $found += 'Lenovo Thin Installer' }

    $lines = @()
    if ($found.Count -gt 0) { $lines += 'Also update drivers or BIOS here: ' + ($found -join ', ') + '.' }
    if (Test-WindowsUpdateDriver) { $lines += 'Windows Update installs drivers: turn on ""@@SETTING@@"" in Intune or Group Policy.' }
    if ($lines.Count -eq 0) { Write-Output 'No other update tool was found.'; exit 0 }
    Write-Output ($lines -join ' ')
    exit 1
} catch {
    Write-Output ('Other update tools could not be checked: ' + $_.Exception.Message)
    exit 0
}
";

        const string RemediationBody = @"
$names = @($wanted.Keys | Where-Object { $wanted[$_] } | Sort-Object)
if ($names.Count -eq 0) {
    Write-Output 'Nothing was changed: no tool is switched on at the top of the script.'
    exit 0
}

$done = @()
$failed = @()
$seen = @()
foreach ($task in @(Get-UpdateTask)) {
    if (-not $wanted[$task.Tool]) { continue }
    $seen += $task.Tool
    if (-not $task.Enabled) { continue }
    # A name with a wildcard character could match other tasks.
    if ($task.Full.IndexOfAny([char[]]'*?[]') -ge 0) { $failed += $task.Full; continue }
    try {
        Disable-ScheduledTask -TaskPath $task.Path -TaskName $task.Name | Out-Null
        $done += $task.Full
    } catch {
        $failed += $task.Full
    }
}

$lines = @()
if ($done.Count -gt 0) { $lines += 'Disabled: ' + ($done -join '; ') + '.' }
if ($failed.Count -gt 0) { $lines += 'Could not disable: ' + ($failed -join '; ') + '.' }
$none = @($names | Where-Object { $seen -notcontains $_ })
if ($none.Count -gt 0) { $lines += 'No update task found for ' + ($none -join ', ') + ': if it is installed, turn off automatic updates in the tool.' }
if ($lines.Count -eq 0) { $lines += 'The update tasks were disabled already.' }
if (Test-WindowsUpdateDriver) { $lines += 'Windows Update drivers are not changed here: turn on ""@@SETTING@@"" in Intune or Group Policy.' }
Write-Output ($lines -join ' ')
if ($failed.Count -gt 0) { exit 1 }
exit 0
";
    }
}
