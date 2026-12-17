namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    public sealed class ProvisionPackageRequest
    {
        // The PatchVice.exe to put in the package (the portable program file).
        public string ExePath;
        // The source folder to create. It must be empty or not exist.
        public string OutputFolder;
        // Null or empty: the default kinds (bios, driver, firmware, dock).
        public List<UpdateKind> Kinds = new List<UpdateKind>();
        public bool NoBios;
        public int TimeoutMinutes = Policy.ProvisionTimeoutDefault;
        public int MaxSizeMb = Policy.ProvisionMaxSizeDefault;
    }

    public sealed class ProvisionPackageResult
    {
        public string Folder;
        public string SetupFile;
        public string InstallCommand;
        public string UninstallCommand;
        public string DetectionScript;
        public string DisplayName;
        public string Description;
        public string Publisher;
        public string Version;
        public int MaxRunMinutes;
        public string ProvisionArguments;
        public string TaskSequenceText;
        public List<string> Warnings = new List<string>();
    }

    // Builds the source folder of the Intune Win32 app that runs PatchVice /provision in the device phase of the Enrollment
    // Status Page: PatchVice.exe, Install-PatchViceProvision.ps1, Detect-PatchViceProvision.ps1 and README.txt.
    public static class ProvisionPackageBuilder
    {
        public const string InstallName = "Install-PatchViceProvision.ps1";
        public const string DetectName = "Detect-PatchViceProvision.ps1";
        public const string ReadmeName = "README.txt";
        public const string ExeName = "PatchVice.exe";
        public const string UninstallCommand = "cmd.exe /c exit 0";
        const string PsHost = "powershell.exe -ExecutionPolicy Bypass -NoProfile -File ";

        // The arguments after /provision, as the install script passes them.
        public static string Arguments(ProvisionPackageRequest r)
        {
            StringBuilder sb = new StringBuilder("/provision");
            List<string> kinds = new List<string>();
            if (r.Kinds != null)
                foreach (UpdateKind k in r.Kinds)
                {
                    string n = Vendors.KindName(k).ToLowerInvariant();
                    if (!kinds.Contains(n)) kinds.Add(n);
                }
            if (kinds.Count > 0) sb.Append(" /kind ").Append(string.Join(",", kinds.ToArray()));
            if (r.NoBios) sb.Append(" /nobios");
            sb.Append(" /timeout ").Append(Clamp(r.TimeoutMinutes, 1, 720, Policy.ProvisionTimeoutDefault));
            sb.Append(" /maxsize ").Append(Clamp(r.MaxSizeMb, 1, 102400, Policy.ProvisionMaxSizeDefault));
            return sb.ToString();
        }

        static int Clamp(int v, int min, int max, int fallback)
        {
            return v < min || v > max ? fallback : v;
        }

        public static ProvisionPackageResult Build(ProvisionPackageRequest r)
        {
            if (r == null) throw new ArgumentNullException("r");
            if (string.IsNullOrEmpty(r.ExePath) || !File.Exists(r.ExePath)) throw new FileNotFoundException("PatchVice.exe was not found.", r.ExePath);
            if (string.IsNullOrEmpty(r.OutputFolder)) throw new ArgumentException("Give a folder for the package.");
            if (Directory.Exists(r.OutputFolder) && Directory.GetFileSystemEntries(r.OutputFolder).Length > 0) throw new ArgumentException("The package folder is not empty: " + r.OutputFolder);
            ProvisionPackageResult res = new ProvisionPackageResult();
            res.ProvisionArguments = Arguments(r);
            Directory.CreateDirectory(r.OutputFolder);
            File.Copy(r.ExePath, Path.Combine(r.OutputFolder, ExeName), false);
            Write(r.OutputFolder, InstallName, InstallScript(res.ProvisionArguments));
            res.DetectionScript = Crlf(DetectScript());
            Write(r.OutputFolder, DetectName, res.DetectionScript);
            res.Folder = r.OutputFolder;
            res.SetupFile = Path.Combine(r.OutputFolder, InstallName);
            res.InstallCommand = PsHost + InstallName;
            res.UninstallCommand = UninstallCommand;
            res.Version = AppInfo.Version;
            res.DisplayName = "PatchVice provisioning (BIOS, firmware and drivers)";
            res.Publisher = "PatchVice";
            res.Description = "Brings BIOS, firmware and drivers current while Windows is being set up (Autopilot device phase). Runs once; later updates come from Smart updates. It never restarts the PC by itself: it asks Intune for a restart (return code 3010).";
            res.MaxRunMinutes = Math.Min(1440, Clamp(r.TimeoutMinutes, 1, 720, Policy.ProvisionTimeoutDefault) + 30);
            res.TaskSequenceText = TaskSequenceText(res.ProvisionArguments);
            Write(r.OutputFolder, ReadmeName, Readme(res));
            if (r.NoBios == false && (r.Kinds == null || r.Kinds.Count == 0 || r.Kinds.Contains(UpdateKind.Bios)))
                res.Warnings.Add("BIOS updates are included. Test with a pilot group first: a BIOS update restarts the PC for the flash.");
            return res;
        }

        // ---------- the app ----------

        public static AppPackage ToApp(ProvisionPackageResult b, string intuneWin)
        {
            AppPackage p = new AppPackage();
            p.Name = b.DisplayName;
            p.Publisher = b.Publisher;
            p.Version = b.Version;
            p.Description = b.Description;
            p.SourceFolder = b.Folder;
            p.SetupFile = Path.GetFileName(b.SetupFile);
            p.IntuneWinPath = intuneWin;
            p.InstallCommand = b.InstallCommand;
            p.UninstallCommand = b.UninstallCommand;
            p.Context = InstallContext.System;
            p.Restart = RestartBehavior.BasedOnReturnCode;
            p.MaxRunMinutes = b.MaxRunMinutes;
            p.AllowAvailableUninstall = false;
            p.ReturnCodes = ReturnCodes();
            p.Architectures = "x64";
            p.MinimumWindows = "v10_1607";
            AppRule det = new AppRule();
            det.Kind = RuleKind.Script;
            det.ScriptText = b.DetectionScript;
            det.RunAs32Bit = false;
            det.EnforceSignatureCheck = false;
            p.Detection.Add(det);
            return p;
        }

        // 0 success, 3010 soft reboot, 1 failed. No 1641: a restart is batched to the end of the device phase.
        public static List<ReturnCode> ReturnCodes()
        {
            List<ReturnCode> l = new List<ReturnCode>();
            l.Add(new ReturnCode(0, ReturnCodeKind.Success));
            l.Add(new ReturnCode(3010, ReturnCodeKind.SoftReboot));
            l.Add(new ReturnCode(1, ReturnCodeKind.Failed));
            return l;
        }

        // ---------- scripts ----------

        public static string InstallScript(string provisionArguments)
        {
            string args = Ascii(provisionArguments ?? "/provision");
            return Crlf(@"# Runs PatchVice in provisioning mode while Windows is being set up (Autopilot device phase).
# Exit codes: 0 done, 3010 restart needed, 1 failed.
$ErrorActionPreference = 'Stop'

# The Intune agent can start this script in 32-bit PowerShell. Start the 64-bit one and pass its exit code on.
if ($env:PROCESSOR_ARCHITEW6432 -eq 'AMD64') {
    $ps64 = Join-Path $env:windir 'sysnative\WindowsPowerShell\v1.0\powershell.exe'
    $run = Start-Process -FilePath $ps64 -ArgumentList @('-ExecutionPolicy', 'Bypass', '-NoProfile', '-File', ('""{0}""' -f $PSCommandPath)) -Wait -PassThru -WindowStyle Hidden
    exit $run.ExitCode
}

$exe = Join-Path $PSScriptRoot 'PatchVice.exe'
if (-not (Test-Path -LiteralPath $exe)) {
    Write-Output 'PatchVice.exe was not found next to this script.'
    exit 1
}

$logFolder = Join-Path $env:ProgramData 'Microsoft\IntuneManagementExtension\Logs'
if (-not (Test-Path -LiteralPath $logFolder)) { $logFolder = Join-Path $env:ProgramData 'PatchVice\Logs' }
$log = Join-Path $logFolder 'PatchVice-Provision.log'

$arguments = '" + args + @" /log ""{0}""' -f $log
$process = Start-Process -FilePath $exe -ArgumentList $arguments -Wait -PassThru -WindowStyle Hidden
$code = $process.ExitCode
Write-Output ('PatchVice provisioning finished with exit code {0}. Log: {1}' -f $code, $log)

switch ($code) {
    0 { exit 0 }
    3010 { exit 3010 }
    1641 { exit 3010 }
    default { exit 1 }
}
");
        }

        public static string DetectScript()
        {
            return Crlf(@"# True after any finished provisioning pass: PatchVice wrote HKLM\SOFTWARE\PatchVice\Provision (Done, RestartNeeded or Partial).
# What is left over is installed later by Smart updates.
$item = Get-ItemProperty -Path 'HKLM:\SOFTWARE\PatchVice\Provision' -ErrorAction SilentlyContinue
if ($item -and $item.LastRun -and (@('Done', 'RestartNeeded', 'Partial') -contains [string]$item.Result)) {
    Write-Output ('Provisioned {0}: {1}' -f $item.LastRun, $item.Result)
    exit 0
}
exit 1
");
        }

        // ---------- Configuration Manager ----------

        public static string TaskSequenceText(string provisionArguments)
        {
            string args = Ascii(provisionArguments ?? "/provision");
            return Crlf("Configuration Manager task sequence (the full Windows part, after Setup Windows and Configuration Manager; not Windows PE)\r\n\r\n"
                + "1. Make a package (without a program) from the folder that holds PatchVice.exe.\r\n"
                + "2. Add the step Run Command Line:\r\n"
                + "     Name:          PatchVice provisioning\r\n"
                + "     Command line:  PatchVice.exe " + args + "\r\n"
                + "     Package:       the package of step 1\r\n"
                + "     Success codes: 0 3010\r\n"
                + "     Options, Continue on error: off\r\n"
                + "   PatchVice writes PatchVice-Provision.log to the task sequence log folder (_SMSTSLogPath) and sets SMSTSRebootRequested when a restart is needed.\r\n"
                + "3. Add the step Restart Computer after it (restart to the currently installed default operating system), with the condition\r\n"
                + "   Task Sequence Variable SMSTSRebootRequested equals True.\r\n"
                + "   The restart runs the BIOS or firmware flash and finishes the drivers. Drivers that were not installed in the time budget are left to Smart updates.\r\n"
                + "4. Exit code 1 means a BIOS or firmware update failed: the step fails. Exit code 4 means Windows PE: move the step.\r\n");
        }

        static string Readme(ProvisionPackageResult r)
        {
            return Crlf("PatchVice provisioning app\r\n\r\n"
                + "What it does: runs PatchVice.exe " + r.ProvisionArguments + " as the system account. BIOS, firmware and drivers that are available are installed, BIOS last,\r\n"
                + "without notices and without questions. The result is written to HKLM\\SOFTWARE\\PatchVice\\Provision and the log to PatchVice-Provision.log.\r\n\r\n"
                + "Intune settings\r\n"
                + "  Install command:   " + r.InstallCommand + "\r\n"
                + "  Uninstall command: " + r.UninstallCommand + "\r\n"
                + "  Install behavior:  System\r\n"
                + "  Device restart behavior: Determine behavior based on return codes\r\n"
                + "  Return codes:      0 success, 3010 soft reboot, 1 failed\r\n"
                + "  Detection rule:    custom script " + DetectName + " (64-bit, no signature check)\r\n"
                + "  Assignment:        Required, to a DEVICE group (or All devices). A user assignment does not run in the device phase.\r\n\r\n"
                + "Enrollment Status Page: add the app to Blocking apps, so that the device phase waits for it. The maximum run time of the app is "
                + r.MaxRunMinutes + " minutes; set the ESP timeout higher than that.\r\n\r\n"
                + "Later updates come from Smart updates (the MSI and the policies). This app runs once: detection is true after any finished pass.\r\n");
        }

        // ---------- helpers ----------

        static string Ascii(string s) { return BiosPackageBuilder.Ascii(s); }

        static string Crlf(string text) { return Regex.Replace(text, "\r?\n", "\r\n"); }

        static void Write(string folder, string name, string text)
        {
            File.WriteAllText(Path.Combine(folder, name), Crlf(text), new UTF8Encoding(false));
        }
    }
}
