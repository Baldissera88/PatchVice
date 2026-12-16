namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;
    using System.Text.RegularExpressions;

    // Starts a program and waits. The app gives a real one; tests give a fake.
    // Returns the exit code, or throws TimeoutException when the program did not end in time.
    public interface IExtractRunner
    {
        int Run(string exe, string args, string workDir, int timeoutMs);
    }

    public sealed class DriverPackExportRequest
    {
        public DriverPackInfo Pack;
        // The downloaded and verified file.
        public string DownloadedFile;
        // The folder that holds all exported packs: <root>\<Vendor>\<Model>\<Os>\<Version>\
        public string OutputRoot;
        public int TimeoutMinutes = 30;
    }

    public sealed class DriverPackExportResult
    {
        // The folder with the extracted drivers and the scripts.
        public string Folder;
        public string ImportScriptPath;
        public string InstallScriptPath;
        public string ReadmePath;
        public int FileCount;
        public int InfCount;
        // The command that was run to extract, without secrets.
        public string ExtractLine;
        public List<string> Warnings = new List<string>();
    }

    // Extracts a vendor driver pack for OS deployment and writes the scripts to use it:
    //   Import-PatchViceDriverPack.ps1  for Configuration Manager (driver package, or a standard package for DISM)
    //   Install-Drivers.ps1             for Intune or a task sequence step: pnputil with the 64-bit tool
    //   README.txt                      with the task sequence DISM command
    public static class DriverPackExporter
    {
        public const string ImportName = "Import-PatchViceDriverPack.ps1";
        public const string InstallName = "Install-Drivers.ps1";
        public const string ReadmeName = "README.txt";
        public const string DismCommand = "DISM /Image:%OSDTargetSystemDrive%\\ /Add-Driver /Driver:.\\ /Recurse";

        // <root>\<Vendor>\<Model>\<Os>\<Version>, each part made safe for a path.
        public static string TargetFolder(string root, DriverPackInfo p)
        {
            return Path.Combine(Path.Combine(Path.Combine(Path.Combine(root, Segment(Vendors.Name(p.Vendor))), Segment(p.Model)), Segment(p.Os)), Segment(p.Version));
        }

        public static string Segment(string s)
        {
            string t = Regex.Replace((s ?? "").Trim(), "[^A-Za-z0-9._ ()+-]", "_");
            t = Regex.Replace(t, "\\s+", " ").Trim(' ', '.');
            if (t.Length == 0) t = "unknown";
            if (t.Length > 60) t = t.Substring(0, 60).TrimEnd(' ', '.');
            return t;
        }

        // Fills %FILE%, %DIR% and %LOG% and splits the command into the program and its arguments.
        public static void BuildCommand(string template, string file, string dir, string log, out string exe, out string args)
        {
            string t = BiosPackageBuilder.QuoteFile((template ?? "").Trim())
                .Replace("%FILE%", file).Replace("%DIR%", dir).Replace("%PACKAGEPATH%", dir).Replace("%LOG%", log ?? "");
            if (t.Length == 0) throw new ArgumentException("The extract command is empty.");
            if (t[0] == '"')
            {
                int end = t.IndexOf('"', 1);
                if (end < 0) throw new ArgumentException("The extract command is not valid.");
                exe = t.Substring(1, end - 1);
                args = t.Substring(end + 1).Trim();
            }
            else
            {
                int sp = t.IndexOf(' ');
                exe = sp < 0 ? t : t.Substring(0, sp);
                args = sp < 0 ? "" : t.Substring(sp + 1).Trim();
            }
        }

        // The command to use when the pack has none: a cab by expand.exe, a zip by the app itself (null).
        static string DefaultCommand(string file)
        {
            string ext = (Path.GetExtension(file) ?? "").ToLowerInvariant();
            if (ext == ".cab") return "expand.exe -F:* \"%FILE%\" \"%DIR%\"";
            return null;
        }

        public static DriverPackExportResult Export(DriverPackExportRequest r, IExtractRunner runner)
        {
            if (r == null || r.Pack == null) throw new ArgumentException("No driver pack was given.");
            if (runner == null) throw new ArgumentNullException("runner");
            if (string.IsNullOrEmpty(r.DownloadedFile) || !File.Exists(r.DownloadedFile)) throw new FileNotFoundException("The driver pack file was not found.", r.DownloadedFile);
            if (string.IsNullOrEmpty(r.OutputRoot)) throw new ArgumentException("Give a folder to export to.");
            DriverPackInfo p = r.Pack;
            DriverPackExportResult res = new DriverPackExportResult();
            string dir = TargetFolder(r.OutputRoot, p);
            if (Directory.Exists(dir) && Directory.GetFileSystemEntries(dir).Length > 0)
                throw new InvalidOperationException("The folder already has files: " + dir + ". Choose another folder or remove it first.");
            Directory.CreateDirectory(dir);
            res.Folder = dir;

            string template = string.IsNullOrEmpty(p.ExtractCommand) ? DefaultCommand(r.DownloadedFile) : p.ExtractCommand;
            string ext = (Path.GetExtension(r.DownloadedFile) ?? "").ToLowerInvariant();
            if (template == null && ext == ".zip")
            {
                ExtractZip(r.DownloadedFile, dir);
                res.ExtractLine = "unzip to " + dir;
            }
            else if (template == null)
            {
                throw new InvalidOperationException("PatchVice does not know how to unpack this file (" + Path.GetFileName(r.DownloadedFile) + "). The catalog gave no extract command.");
            }
            else
            {
                string exe, args;
                BuildCommand(template, r.DownloadedFile, dir, Path.Combine(dir, "extract.log"), out exe, out args);
                res.ExtractLine = exe + " " + args;
                int rc;
                try { rc = runner.Run(exe, args, Path.GetDirectoryName(r.DownloadedFile), Math.Max(1, r.TimeoutMinutes) * 60000); }
                catch (TimeoutException) { throw new InvalidOperationException("Unpacking took longer than " + r.TimeoutMinutes + " minutes and was stopped."); }
                if (rc != 0 && rc != 3010) throw new InvalidOperationException("Unpacking failed with exit code " + rc + ".");
            }

            CountFiles(dir, res);
            if (res.InfCount == 0) throw new InvalidOperationException("The unpacked folder has no driver (.inf) files. The pack may need another extract command.");
            if (dir.Length > 150) res.Warnings.Add("The folder path is long (" + dir.Length + " characters). Windows may fail on long driver paths. Export closer to the drive root.");

            res.ImportScriptPath = Path.Combine(dir, ImportName);
            res.InstallScriptPath = Path.Combine(dir, InstallName);
            res.ReadmePath = Path.Combine(dir, ReadmeName);
            WriteText(res.ImportScriptPath, ImportScript(p));
            WriteText(res.InstallScriptPath, InstallScript(p));
            WriteText(res.ReadmePath, Readme(p, res));
            return res;
        }

        static void CountFiles(string dir, DriverPackExportResult res)
        {
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                res.FileCount++;
                if (f.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)) res.InfCount++;
            }
        }

        // Unzips without letting an entry write outside the folder.
        static void ExtractZip(string zip, string dir)
        {
            string root = Path.GetFullPath(dir);
            if (!root.EndsWith(Path.DirectorySeparatorChar.ToString())) root += Path.DirectorySeparatorChar;
            using (ZipArchive a = ZipFile.OpenRead(zip))
            {
                foreach (ZipArchiveEntry e in a.Entries)
                {
                    string target = Path.GetFullPath(Path.Combine(dir, e.FullName.Replace('/', Path.DirectorySeparatorChar)));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("The zip file has an entry outside its folder: " + e.FullName);
                    if (e.FullName.EndsWith("/") || e.FullName.EndsWith("\\")) { Directory.CreateDirectory(target); continue; }
                    Directory.CreateDirectory(Path.GetDirectoryName(target));
                    e.ExtractToFile(target, false);
                }
            }
        }

        static void WriteText(string path, string text)
        {
            File.WriteAllText(path, Regex.Replace(text, "\r?\n", "\r\n"), new UTF8Encoding(false));
        }

        static string Q(string s) { return BiosPackageBuilder.PsQuote(s); }

        static string PackName(DriverPackInfo p)
        {
            return (Vendors.Name(p.Vendor) + " " + p.Model + " " + p.Os + " " + p.Version).Trim();
        }

        // ---------- scripts ----------

        // For Configuration Manager. Creates a driver package and imports the drivers into it, or with -Standard a
        // standard package of the folder (used with a DISM step in the task sequence).
        public static string ImportScript(DriverPackInfo p)
        {
            string name = PackName(p);
            string category = (Vendors.Name(p.Vendor) + " " + p.Model).Trim();
            return @"# Imports the drivers of this pack into Configuration Manager.
# Run on a PC with the Configuration Manager console, as a user who can create driver packages.
#   Driver package (drivers are in the database):  .\Import-PatchViceDriverPack.ps1 -SiteCode ABC -SourcePath \\server\share\Drivers\Pack -PackagePath \\server\share\DriverPackages\Pack
#   Standard package (for a DISM step):            .\Import-PatchViceDriverPack.ps1 -SiteCode ABC -SourcePath \\server\share\Drivers\Pack -Standard
param(
    [Parameter(Mandatory = $true)][string]$SiteCode,
    # The folder with the extracted drivers, as a UNC path that the site server can read.
    [Parameter(Mandatory = $true)][string]$SourcePath,
    # The new, empty folder for the driver package content (UNC). Not used with -Standard.
    [string]$PackagePath = '',
    [string]$SiteServer = '',
    [string]$Name = " + Q(name) + @",
    [string]$Category = " + Q(category) + @",
    [string]$Manufacturer = " + Q(Vendors.Name(p.Vendor)) + @",
    [string]$Version = " + Q(p.Version) + @",
    # Send the package to this distribution point group when it is done.
    [string]$DistributionPointGroup = '',
    # A standard package of the source folder, with no driver import.
    [switch]$Standard
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

if (-not $SourcePath.StartsWith('\\')) { throw 'SourcePath must be a UNC path, for example \\server\share\folder.' }
if (-not (Test-Path -LiteralPath $SourcePath)) { throw ('The source folder was not found: ' + $SourcePath) }
if (-not $Standard) {
    if (-not $PackagePath) { throw 'Give -PackagePath, an empty UNC folder for the driver package.' }
    if (-not $PackagePath.StartsWith('\\')) { throw 'PackagePath must be a UNC path.' }
}

if (-not (Get-Module -Name ConfigurationManager)) {
    if (-not $env:SMS_ADMIN_UI_PATH) { throw 'The Configuration Manager console is not installed on this PC.' }
    Import-Module (Join-Path (Split-Path -Parent $env:SMS_ADMIN_UI_PATH) 'ConfigurationManager.psd1')
}
if (-not $SiteServer) { $SiteServer = $env:COMPUTERNAME }
if (-not (Get-PSDrive -Name $SiteCode -PSProvider CMSite -ErrorAction SilentlyContinue)) {
    New-PSDrive -Name $SiteCode -PSProvider CMSite -Root $SiteServer | Out-Null
}
Set-Location ($SiteCode + ':')

if ($Standard) {
    if (Get-CMPackage -Name $Name -Fast) { throw ('A package named ' + $Name + ' exists already.') }
    $package = New-CMPackage -Name $Name -Path $SourcePath -Manufacturer $Manufacturer -Version $Version -Description ('Drivers from PatchVice. Use with: ' + " + Q(DismCommand) + @")
    Write-Output ('Standard package created: ' + $package.PackageID)
    if ($DistributionPointGroup) { Start-CMContentDistribution -PackageId $package.PackageID -DistributionPointGroupName $DistributionPointGroup }
    exit 0
}

if (Get-CMDriverPackage -Name $Name -Fast) { throw ('A driver package named ' + $Name + ' exists already.') }
$cat = Get-CMCategory -CategoryType DriverCategories -Name $Category
if (-not $cat) { $cat = New-CMCategory -CategoryType DriverCategories -Name $Category }
$package = New-CMDriverPackage -Name $Name -Path $PackagePath -Version $Version -Description ('Drivers from PatchVice. ' + $Manufacturer)
Write-Output ('Driver package created: ' + $package.PackageID)

# One call for the whole folder. Drivers that exist already get the category added.
Import-CMDriver -UncFileLocation $SourcePath -ImportFolder -ImportDuplicateDriverOption AppendCategory -EnableAndAllowInstall $true -DriverPackage $package -AdministrativeCategory $cat
Write-Output 'Drivers imported.'

if ($DistributionPointGroup) {
    Start-CMContentDistribution -DriverPackageId $package.PackageID -DistributionPointGroupName $DistributionPointGroup
    Write-Output ('Sent to ' + $DistributionPointGroup)
}
";
        }

        // For Intune or a task sequence: runs pnputil on this folder.
        public static string InstallScript(DriverPackInfo p)
        {
            string name = PackName(p);
            return @"# Installs every driver in this folder and below with pnputil. Exit 0 done, 3010 restart needed, 1 failed.
# Intune Win32 app: install command  powershell.exe -ExecutionPolicy Bypass -NoProfile -File Install-Drivers.ps1
# Detection: registry value HKLM\SOFTWARE\PatchVice\DriverPacks\<pack name>  Version  equals the pack version.
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

# Run in 64-bit PowerShell: the Intune agent starts a 32-bit one, which would write the detection value under WOW6432Node.
if ($env:PROCESSOR_ARCHITEW6432) {
    & (Join-Path $env:SystemRoot 'Sysnative\WindowsPowerShell\v1.0\powershell.exe') -ExecutionPolicy Bypass -NoProfile -File $PSCommandPath
    exit $LASTEXITCODE
}

$PackName = " + Q(name) + @"
$PackVersion = " + Q(p.Version) + @"

$LogDir = Join-Path $env:ProgramData 'PatchVice\Logs'
New-Item -ItemType Directory -Force -Path $LogDir | Out-Null
$LogFile = Join-Path $LogDir ('Drivers-' + (Get-Date -Format 'yyyyMMdd-HHmmss') + '.log')

function Write-Log([string]$Message) {
    Add-Content -LiteralPath $LogFile -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $Message)
}

# The 32-bit Intune agent must use the 64-bit pnputil.
$system = Join-Path $env:SystemRoot 'System32'
if ($env:PROCESSOR_ARCHITEW6432) { $system = Join-Path $env:SystemRoot 'Sysnative' }
$pnputil = Join-Path $system 'pnputil.exe'

$exitCode = 1
try {
    Write-Log ('Installing ' + $PackName + ' from ' + $PSScriptRoot)
    $out = Join-Path $LogDir 'pnputil-output.txt'
    $proc = Start-Process -FilePath $pnputil -ArgumentList '/add-driver *.inf /subdirs /install' -WorkingDirectory $PSScriptRoot -Wait -PassThru -WindowStyle Hidden -RedirectStandardOutput $out
    $rc = [int]$proc.ExitCode
    Write-Log ('pnputil exit code ' + $rc + '. Its output is in ' + $out)
    # 259: pnputil went through the list; some drivers are not for this hardware. 3010: restart needed.
    if ($rc -eq 0 -or $rc -eq 259) { $exitCode = 0 }
    elseif ($rc -eq 3010) { $exitCode = 3010 }
    if ($exitCode -ne 1) {
        $key = 'HKLM:\SOFTWARE\PatchVice\DriverPacks'
        New-Item -Path $key -Force | Out-Null
        New-ItemProperty -Path $key -Name $PackName -Value $PackVersion -PropertyType String -Force | Out-Null
    }
} catch {
    Write-Log ('Failed: ' + $_.Exception.Message)
    $exitCode = 1
}
Write-Log ('Exit ' + $exitCode)
exit $exitCode
";
        }

        static string Readme(DriverPackInfo p, DriverPackExportResult res)
        {
            string name = PackName(p);
            StringBuilder b = new StringBuilder();
            b.Append("PatchVice driver pack\n=====================\n\n");
            b.Append(name).Append("\n");
            b.Append("Vendor: ").Append(Vendors.Name(p.Vendor)).Append("   Model: ").Append(p.Model).Append("   Windows: ").Append(p.Os).Append("   Architecture: ").Append(p.Arch ?? "").Append("\n");
            b.Append("Version: ").Append(p.Version).Append(p.ReleaseDate.HasValue ? "   Released: " + p.ReleaseDate.Value.ToString("d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) : "").Append("\n");
            if (p.SystemIds != null && p.SystemIds.Count > 0) b.Append("System ids: ").Append(string.Join(", ", p.SystemIds.ToArray())).Append("\n");
            b.Append("Files: ").Append(res.FileCount).Append(", drivers (.inf): ").Append(res.InfCount).Append("\n\n");
            b.Append("Configuration Manager: driver package\n-------------------------------------\n");
            b.Append("Copy this folder to a share the site server can read, then run on a PC with the console:\n");
            b.Append("  .\\").Append(ImportName).Append(" -SiteCode ABC -SourcePath \\\\server\\share\\Drivers\\<this folder> -PackagePath \\\\server\\share\\DriverPackages\\<new folder> [-DistributionPointGroup <group>]\n");
            b.Append("It creates the driver package, imports the drivers with category \"").Append((Vendors.Name(p.Vendor) + " " + p.Model).Trim()).Append("\" (drivers that exist already get the category added) and can send the package to a distribution point group.\n");
            b.Append("In the task sequence use the step Apply Driver Package with a condition on the model.\n\n");
            b.Append("Configuration Manager: standard package with DISM\n-------------------------------------------------\n");
            b.Append("  .\\").Append(ImportName).Append(" -SiteCode ABC -SourcePath \\\\server\\share\\Drivers\\<this folder> -Standard\n");
            b.Append("Then add a Run Command Line step that uses this package (Package: the new package) with this command line:\n");
            b.Append("  ").Append(DismCommand).Append("\n");
            b.Append("Add the condition: WMI query  SELECT * FROM Win32_ComputerSystem WHERE Model LIKE '%").Append(p.Model.Replace("'", "''")).Append("%'  (check the exact model string of a PC first).\n\n");
            b.Append("Intune: pnputil\n---------------\n");
            b.Append("Pack this folder as a Win32 app. Install command:\n");
            b.Append("  powershell.exe -ExecutionPolicy Bypass -NoProfile -File ").Append(InstallName).Append("\n");
            b.Append("Run as System. The script uses the 64-bit pnputil, writes a log to %ProgramData%\\PatchVice\\Logs and sets HKLM\\SOFTWARE\\PatchVice\\DriverPacks\\").Append(name).Append(" to ").Append(p.Version).Append(". Use that as the detection rule (string equals).\n");
            b.Append("Exit codes: 0 done, 3010 restart needed, 1 failed. Add a requirement rule for the model so that the pack only goes to it.\n");
            b.Append("A driver pack is large. Intune is not made for hundreds of megabytes per model: use it for small packs, or use Windows Update drivers.\n");
            return b.ToString();
        }
    }
}
