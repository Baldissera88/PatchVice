namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // Installs a list of updates. The real one runs the Installer; the demo one pretends (DemoDevice.cs).
    public interface IInstallRunner
    {
        List<InstallOutcome> Run(List<UpdateFinding> items, InstallOptions options, Action<InstallProgress> progress, CancellationToken cancel);
    }

    // HP: the SoftPaq has no install line in the catalog. Before the install the CVA is read, checked against this model, and gives it.
    public sealed class HpInstallPrep : IVendorInstallPrep
    {
        readonly string systemId;

        public HpInstallPrep(string systemId)
        {
            this.systemId = systemId;
        }

        public CatalogUpdate Prepare(CatalogUpdate u, string dir, ICatalogSource src, CancellationToken c)
        {
            if (!string.IsNullOrEmpty(u.InstallCommand)) return u;
            if (string.IsNullOrEmpty(u.MetadataUrl))
                throw new InvalidOperationException("HP gives no install information (a .cva file) for this update, so PatchVice does not run it.");
            if (src == null) throw new InvalidOperationException("The HP install information could not be read: no catalog source.");
            string cva;
            try { cva = src.GetText(u.MetadataUrl, c); }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { throw new InvalidOperationException("The HP install information could not be downloaded: " + ex.Message); }
            if (!string.IsNullOrEmpty(systemId) && !HpCatalog.CvaIsForSystem(cva, systemId))
                throw new InvalidOperationException("HP says this update is not for this PC model (" + systemId + "), so it was not installed.");
            if (!HpCatalog.PrepareInstall(u, cva))
                throw new InvalidOperationException("HP gives no silent install command for this update, so PatchVice does not run it. Install it from the HP support page.");
            return u;
        }
    }

    // The one place that makes the real objects: catalogs, the source, the scanner, the downloader and the installer.
    public static class Wiring
    {
        // 1.4: the Windows sources that code in other files reads through a static hook. Called once at the start of the app and of the service.
        public static void UseWindowsSources()
        {
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return;
            if (StorageFirmware.Source == null) StorageFirmware.Source = new StorageInfoWmi();
            if (StorageFirmware.ReadmeSource == null) StorageFirmware.ReadmeSource = StorageReadme.ForUpdate;
        }

        // An administrator can install. The demo pretends to be one.
        public static bool IsAdmin
        {
            get { return DemoMode.Active || ProgramDataAcl.IsAdmin(); }
        }

        // The three vendor engines, with a mirror address from the policy when there is one.
        public static Dictionary<Vendor, IVendorCatalog> VendorRegistry()
        {
            Dictionary<Vendor, IVendorCatalog> d = new Dictionary<Vendor, IVendorCatalog>();
            DellCatalog dell = new DellCatalog();
            if (Policy.CatalogUrl(Vendor.Dell) != null) dell.BaseUrl = Policy.CatalogUrl(Vendor.Dell);
            HpCatalog hp = new HpCatalog();
            if (Policy.CatalogUrl(Vendor.HP) != null) hp.BaseUrl = Policy.CatalogUrl(Vendor.HP);
            LenovoCatalog lenovo = new LenovoCatalog();
            if (Policy.CatalogUrl(Vendor.Lenovo) != null) lenovo.BaseUrl = Policy.CatalogUrl(Vendor.Lenovo);
            d[Vendor.Dell] = dell;
            d[Vendor.HP] = hp;
            d[Vendor.Lenovo] = lenovo;
            return d;
        }

        // Cache for an administrator, one in the profile for a user.
        public static string CacheFolder
        {
            get { return ProgramDataAcl.IsAdmin() ? ProgramDataAcl.Cache : ProgramDataAcl.UserCache; }
        }

        public static CatalogSource NewSource()
        {
            if (ProgramDataAcl.IsAdmin()) ProgramDataAcl.Ensure();
            CatalogSource s = new CatalogSource(CacheFolder, Policy.MirrorHosts(), PcSettings.ProxyUrl);
            s.Ttl = TimeSpan.FromHours(PcSettings.CacheHours);
            return s;
        }

        public static Scanner NewScanner()
        {
            Scanner s = new Scanner(VendorRegistry());
            s.AllowedKinds = PcSettings.ScanKinds();
            s.Pending = NewPending();
            return s;
        }

        public static IDeviceProbe NewProbe()
        {
            return new DeviceProbe();
        }

        public static Downloader NewDownloader()
        {
            return new Downloader(new PatchHttp(Policy.MirrorHosts(), PcSettings.ProxyUrl), ProgramDataAcl.Downloads);
        }

        public static History NewHistory()
        {
            return new History(ProgramDataAcl.HistoryFile);
        }

        public static PendingStore NewPending()
        {
            return new PendingStore(ProgramDataAcl.PendingFile);
        }

        public static Installer NewInstaller()
        {
            Installer i = new Installer(NewDownloader(), new PatchProcess(), new WindowsInstallEnvironment(), NewHistory());
            i.Pending = NewPending();
            // 1.3 rollback: note (and copy) the driver that is replaced.
            i.Capture = new RollbackCapture(new DriverStoreWindows(new PatchProcess(), new WindowsInstallEnvironment()));
            return i;
        }

        public static Dictionary<Vendor, IVendorInstallPrep> Prep(DeviceInfo device)
        {
            Dictionary<Vendor, IVendorInstallPrep> d = new Dictionary<Vendor, IVendorInstallPrep>();
            d[Vendor.HP] = new HpInstallPrep(device != null ? device.SystemId : null);
            return d;
        }

        // The install options the window uses: the settings, the policy and the BIOS password the person typed.
        public static InstallOptions NewInstallOptions(DeviceInfo device, ICatalogSource source)
        {
            InstallOptions o = new InstallOptions();
            o.Device = device;
            o.Source = source;
            o.SuspendBitLocker = PcSettings.SuspendBitLocker;
            o.AllowBiosOnBattery = PcSettings.AllowBiosOnBattery;
            o.DisableBiosUpdates = Policy.DisableBiosUpdates;
            o.LogFolder = ProgramDataAcl.Logs;
            o.Prep = Prep(device);
            o.BlockVendorRestarts = PcSettings.BlockVendorRestarts;
            // A restart that the user asked for in this app (Restart now) is theirs: the watch does not stop it.
            o.Watch = delegate (Action<string> stopped) { return RestartWatch.ForThisPc(delegate { return PcService.UserRestartAsked(DateTime.Now); }, stopped); };
            return o;
        }

        // The real installer, or the demo one.
        public static IInstallRunner NewRunner()
        {
            if (DemoMode.Active) return new DemoInstallRunner();
            return new RealInstallRunner();
        }

        // The folder with the logs of the installs.
        public static string LogFolder
        {
            get { return DemoMode.Active ? Path.Combine(Path.GetTempPath(), "PatchVice-demo-logs") : ProgramDataAcl.Logs; }
        }

        // What the command line needs: the same objects as the window.
        public static CliDeps NewCliDeps()
        {
            CliDeps d = new CliDeps();
            d.ReadDevice = delegate { return Inventory.Read(null); };
            d.Source = delegate { return NewSource(); };
            d.Scanner = delegate { return NewScanner(); };
            d.Installer = delegate { return NewInstaller(); };
            d.Probe = delegate { return NewProbe(); };
            d.Policy = CliPolicyFromRegistry();
            d.Prep = Prep(null);
            d.PrepFor = Prep;
            d.Version = AppInfo.Version;
            return d;
        }

        public static CliPolicy CliPolicyFromRegistry()
        {
            CliPolicy p = new CliPolicy();
            p.ReadOnly = Policy.ReadOnly;
            p.DisableBiosUpdates = Policy.DisableBiosUpdates;
            string[] kinds = Policy.AllowedKindList;
            if (kinds != null)
            {
                p.AllowedKinds = new List<UpdateKind>();
                foreach (string k in kinds)
                    switch (k)
                    {
                        case "bios": p.AllowedKinds.Add(UpdateKind.Bios); break;
                        case "driver": p.AllowedKinds.Add(UpdateKind.Driver); break;
                        case "firmware": p.AllowedKinds.Add(UpdateKind.Firmware); break;
                        case "software": p.AllowedKinds.Add(UpdateKind.Software); break;
                        case "dock": p.AllowedKinds.Add(UpdateKind.Dock); break;
                    }
            }
            return p;
        }
    }

    // Runs the Installer. For HP the CVA is read through the catalog source of the options.
    public sealed class RealInstallRunner : IInstallRunner
    {
        public List<InstallOutcome> Run(List<UpdateFinding> items, InstallOptions options, Action<InstallProgress> progress, CancellationToken cancel)
        {
            if (options.Source == null) options.Source = Wiring.NewSource();
            if (options.Prep == null || options.Prep.Count == 0) options.Prep = Wiring.Prep(options.Device);
            Installer installer = Wiring.NewInstaller();
            return installer.Run(items, options, progress, cancel);
        }
    }
}
