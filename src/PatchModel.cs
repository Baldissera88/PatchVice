namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // The shared model of PatchVice. Every engine (inventory, the Dell, HP and Lenovo catalogs, the installer,
    // Intune and Configuration Manager) builds on these types. C# 5 and .NET Framework 4.5 only.

    public enum Vendor { Unknown, Dell, HP, Lenovo }

    // What an update is for. The order is the install order: BIOS last, because it often reboots.
    public enum UpdateKind { Driver = 0, Firmware = 1, Software = 2, Dock = 3, Other = 4, Bios = 5 }

    public enum Severity { Unknown = 0, Optional = 1, Recommended = 2, Critical = 3 }

    public enum RebootBehavior { None, Required, PackageReboots, Shutdown }

    // How one install ended. Success/RebootNeeded in InstallOutcome derive from this.
    public enum InstallResult { Success, SuccessReboot, RebootInitiated, NotApplicable, Failed, HashMismatch, Cancelled, Skipped }

    // An extra file of a package (Lenovo packages can have several, plus External detection files).
    public sealed class PackageFile
    {
        public string Url;
        public string FileName;
        public long Size;
        public string Sha256;
        public string Md5;
        // True for Lenovo <External> detection files that are not installers.
        public bool External;
    }

    // What a vendor engine may ask the device while it evaluates detection rules (Lenovo DetectInstall/Dependencies).
    // Tests give a fake. Paths may hold environment variables; the probe expands them and reads the 64-bit view.
    public interface IDeviceProbe
    {
        bool FileExists(string path);
        // File version of an exe/dll, or null.
        string FileVersion(string path);
        // A registry value as text, or null. key like HKLM\SOFTWARE\Vendor. view64 false reads the 32-bit view.
        string RegistryValue(string key, string name, bool view64);
        bool RegistryKeyExists(string key, bool view64);
    }

    // The answer for one catalog update on this device.
    public enum UpdateState
    {
        // A newer version than the one installed, for hardware or software this device has.
        Available,
        // The installed version is the same or newer.
        UpToDate,
        // Not for this device: other hardware, other Windows, or its rules say no.
        NotApplicable,
        // It is for this model, but PatchVice cannot tell the installed version. Shown, not selected.
        Unknown
    }

    public sealed class InstalledDriver
    {
        public string DeviceName;
        // The PnP device instance id, for example PCI\VEN_8086&DEV_51F0&SUBSYS_...\3&11583659&0&A3.
        public string DeviceId;
        public List<string> HardwareIds = new List<string>();
        public List<string> CompatibleIds = new List<string>();
        public string DriverVersion;
        public DateTime? DriverDate;
        public string InfName;
        public string Provider;
        public string DeviceClass;
        public string Manufacturer;
    }

    public sealed class InstalledApp
    {
        public string Name;
        public string Version;
        public string Publisher;
        // The uninstall key name (product code for an MSI).
        public string Key;
    }

    public sealed class DeviceInfo
    {
        public Vendor Vendor;
        // As Windows reports them: Win32_ComputerSystem Manufacturer and Model.
        public string Manufacturer;
        public string Model;
        // A name people know, for example "Latitude 7440", "HP EliteBook 840 G10", "ThinkPad T14 Gen 4".
        public string FriendlyModel;
        // The id the vendor catalog uses: Dell SystemSKU (4 hex, e.g. 0BDA), HP baseboard product (4 hex, e.g. 8B41),
        // Lenovo machine type (first 4 characters of the model, e.g. 21HD).
        public string SystemId;
        public string SerialNumber;
        // Win32_BaseBoard Manufacturer, for PCs of other makers whose model is a placeholder ("System Product Name").
        public string BaseBoardManufacturer;
        // Win32_BIOS SMBIOSBIOSVersion as reported, e.g. "1.15.0", "T76 Ver. 01.15.00", "N3QET43W (1.43 )".
        public string BiosVersionRaw;
        // The comparable part, e.g. "1.15.0", "01.15.00", "1.43".
        public string BiosVersion;
        public DateTime? BiosDate;
        // Lenovo embedded controller version where known, e.g. "1.24".
        public string EcVersion;
        public string ComputerName;
        public string OsCaption;
        public int OsBuild;
        // Windows update revision (UBR, the part after the build number); null when not known.
        public int? OsRevision;
        // "23H2", "24H2", "25H2"; null when not known.
        public string OsDisplayVersion;
        public bool IsWindows11;
        public bool Is64BitOs = true;
        public bool IsVirtual;
        public bool IsAdmin;
        // Null when not known (for example no battery on a desktop means true).
        public bool? OnAcPower;
        public int? BatteryPercent;
        // System drive protection: null when not known.
        public bool? BitLockerProtectionOn;
        public List<InstalledDriver> Drivers = new List<InstalledDriver>();
        public List<InstalledApp> Apps = new List<InstalledApp>();
        public DateTime ScannedAt = DateTime.Now;
        // What could not be read, in plain words.
        public List<string> Warnings = new List<string>();
        // The ids the vendors use, read separately; SystemId is the one the catalog engine uses.
        public string SystemSku, BaseBoardProduct, MachineType;
        // "x64", "arm64" or "x86".
        public string OsArchitecture = "x64";
        // e.g. "en-US".
        public string OsLanguage;
        public bool? RebootPending;
        // What asks for the restart (see InventoryRules.Reason*), or null.
        public string RebootPendingReason;
        public bool? HasBattery;
        public bool? BiosPasswordSet;
        // When Windows started; null when not known.
        public DateTime? LastBoot;
    }

    public sealed class CatalogUpdate
    {
        public Vendor Vendor;
        // Dell releaseID, HP SoftPaq number (sp150123), Lenovo package id.
        public string Id;
        public string Title;
        public string Description;
        public UpdateKind Kind;
        // The vendor's own category text, e.g. "Network", "Driver - Audio", "BIOS UEFI".
        public string Category;
        public string Version;
        public DateTime? ReleaseDate;
        public Severity Severity;
        // https URL of the installer.
        public string DownloadUrl;
        public string FileName;
        public long Size;
        // Upper case hex. At least one of the hashes should be set; Sha256 is preferred.
        public string Sha256;
        public string Md5;
        public string ReleaseNotesUrl;
        // Lenovo package XML or HP CVA URL.
        public string MetadataUrl;
        public bool RebootRequired;
        // Hardware ids this update targets (upper case), when the catalog says.
        public List<string> HardwareIds = new List<string>();
        // Install: the command line after download. Placeholders: %FILE% (the downloaded file, quoted by the
        // installer), %DIR% (the folder it is extracted to or lives in; %PACKAGEPATH% means the same), %LOG% (a log
        // file path), %PASSWORD% / %PWDBIN% (only through PasswordArgument). Lenovo type="inf" is written as
        // pnputil /add-driver "%DIR%\<inf>" /install.
        public string InstallCommand;
        // When set, run first to extract the download into %DIR%.
        public string ExtractCommand;
        public List<int> SuccessCodes = new List<int>();
        public List<int> RebootCodes = new List<int>();
        public List<int> NotApplicableCodes = new List<int>();
        // Exit code -> plain words, for codes this vendor documents.
        public Dictionary<int, string> ExitCodeText = new Dictionary<int, string>();
        // The version compared with the installed driver/app/BIOS; Version stays the display version. Null: use Version.
        public string CompareVersion;
        // Extra files besides the main installer (DownloadUrl).
        public List<PackageFile> Files = new List<PackageFile>();
        public RebootBehavior Reboot;
        // How to pass a BIOS password, e.g. "/p=%PASSWORD%" (Dell) or "-p\"%PWDBIN%\"" (HP .bin file). Null: not supported.
        public string PasswordArgument;
        // For dedupe of superseded packages: one family keeps its newest.
        public string Family;
        // Ids of updates that must be installed first.
        public List<string> Requires = new List<string>();
        // "x64", "arm64", or null for any.
        public string Architecture;
        // Vendor data the vendor engine needs again when it evaluates or installs (for example the Lenovo
        // Dependencies/DetectInstall XML, the HP SilentInstall line). Not shown.
        public Dictionary<string, string> Extra = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
    }

    public sealed class UpdateFinding
    {
        public CatalogUpdate Update;
        public UpdateState State;
        public string InstalledVersion;
        // Why, in plain words: "Installed 31.0.101.4502, newer 31.0.101.5186 from 12 Mar 2026".
        public string Reason;
        public InstalledDriver MatchedDriver;
        // Pre-selected in the list: Available and not Optional, or BIOS/Critical.
        public bool Selected;
        // Installed by PatchVice already; Windows uses it after the next restart (Pending.json). State stays Available, Selected is false.
        public bool RestartPending;
        public DateTime? PendingInstalledAt;
        // 0 none; higher is a more specific hardware id match (4 exact/REV, 3 SUBSYS, 2 VEN&DEV, 1 compatible id).
        public int MatchRank;
        public string MatchedHardwareId;
    }

    public sealed class CatalogResult
    {
        public Vendor Vendor;
        public string SourceUrl;
        public DateTime FetchedAt = DateTime.Now;
        public bool FromCache;
        public string CatalogVersion;
        // True when the signature of the downloaded catalog was checked and is from the vendor.
        public bool SignatureChecked;
        public List<CatalogUpdate> Updates = new List<CatalogUpdate>();
        public List<string> Warnings = new List<string>();
    }

    // How a catalog engine reaches the network and cabinet files, so tests can feed fixtures.
    public interface ICatalogSource
    {
        // Text of an https URL, or throws. Uses the cache when it is fresh.
        string GetText(string url, CancellationToken cancel);
        // A .cab from an https URL, with its Authenticode signature checked when checkSignature is true,
        // then the named file inside it (or the only/first .xml when innerName is null) as text.
        string GetCabXml(string url, string innerName, bool checkSignature, CancellationToken cancel);
        // Set by GetCabXml/GetText: was the last answer from the cache, and was its signature checked.
        bool LastFromCache { get; }
        bool LastSignatureChecked { get; }
    }

    public interface IVendorCatalog
    {
        Vendor Vendor { get; }
        // True when the device is this vendor's and has the id the catalog needs.
        bool Supports(DeviceInfo device);
        CatalogResult Load(DeviceInfo device, ICatalogSource source, CancellationToken cancel);
        // One finding per update that is for this model; NotApplicable ones are included with a reason.
        List<UpdateFinding> Evaluate(DeviceInfo device, CatalogResult catalog, IDeviceProbe probe);
    }

    // The outcome of installing one update.
    public sealed class InstallOutcome
    {
        public UpdateFinding Finding;
        public InstallResult Result;
        public bool Success { get { return Result == InstallResult.Success || Result == InstallResult.SuccessReboot || Result == InstallResult.RebootInitiated || Result == InstallResult.NotApplicable; } }
        public bool RebootNeeded { get { return Result == InstallResult.SuccessReboot || Result == InstallResult.RebootInitiated; } }
        public int ExitCode;
        public string Message;
        public string LogFile;
        // 1.6.2: the installer of the vendor was started. False: the update failed before it (download, check, unpack), so nothing changed.
        public bool InstallerRan;
        public DateTime Started, Ended;
    }

    public static class Vendors
    {
        public static Vendor FromManufacturer(string manufacturer)
        {
            string m = (manufacturer ?? "").Trim().ToLowerInvariant();
            if (m.StartsWith("dell")) return Vendor.Dell;
            if (m.StartsWith("hp") || m.StartsWith("hewlett")) return Vendor.HP;
            if (m.StartsWith("lenovo")) return Vendor.Lenovo;
            return Vendor.Unknown;
        }

        public static string Name(Vendor v)
        {
            switch (v)
            {
                case Vendor.Dell: return "Dell";
                case Vendor.HP: return "HP";
                case Vendor.Lenovo: return "Lenovo";
                default: return "Unknown";
            }
        }

        public static string KindName(UpdateKind k)
        {
            switch (k)
            {
                case UpdateKind.Bios: return "BIOS";
                case UpdateKind.Driver: return "Driver";
                case UpdateKind.Firmware: return "Firmware";
                case UpdateKind.Software: return "Software";
                case UpdateKind.Dock: return "Dock";
                default: return "Other";
            }
        }
    }
}
