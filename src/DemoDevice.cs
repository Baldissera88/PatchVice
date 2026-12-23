namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;

    // --demo and --shot: a made-up PC with made-up updates. Nothing is read from this PC, the network or the registry,
    // nothing is installed and nothing is written to the history.
    public static class DemoMode
    {
        // Set by tests; null follows the command line.
        public static bool? Force;
        public static Vendor? ForceVendor;

        public static bool Active
        {
            get
            {
                if (Force.HasValue) return Force.Value;
                StartOptions o = Program.Options;
                return o != null && (o.Demo || o.Shot != null);
            }
        }

        public static Vendor Vendor
        {
            get
            {
                if (ForceVendor.HasValue) return ForceVendor.Value;
                StartOptions o = Program.Options;
                string v = o != null ? o.DemoVendor : null;
                if (v == "hp") return Vendor.HP;
                if (v == "lenovo") return Vendor.Lenovo;
                return Vendor.Dell;
            }
        }
    }

    // The made-up Dell, HP and Lenovo PCs. The findings go through the real Scanner, so sorting, counts and the pre-selection are the real ones.
    public static class DemoDevice
    {
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

        // Installs of the demo run, newest first. The History page shows them with the made-up past.
        static readonly List<HistoryEntry> recorded = new List<HistoryEntry>();

        public static void Record(HistoryEntry e)
        {
            lock (recorded) recorded.Insert(0, e);
        }

        public static void ClearRecorded()
        {
            lock (recorded) { recorded.Clear(); installed.Clear(); }
        }

        // The updates the demo run "installed": the next scan shows them as up to date.
        static readonly HashSet<string> installed = new HashSet<string>();

        public static void MarkInstalled(string id)
        {
            lock (recorded) installed.Add(id ?? "");
        }

        static DateTime D(string s)
        {
            return DateTime.ParseExact(s, "yyyy-MM-dd", Inv);
        }

        // ---------- the devices ----------

        public static DeviceInfo Device(Vendor v)
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = v;
            d.ComputerName = v == Vendor.Dell ? "PC-LAB-0142" : v == Vendor.HP ? "PC-LAB-0207" : "PC-LAB-0318";
            d.ScannedAt = DateTime.Now;
            d.OsCaption = "Microsoft Windows 11 Enterprise";
            d.IsWindows11 = true;
            d.OsBuild = 26100;
            d.OsDisplayVersion = "24H2";
            d.OsArchitecture = "x64";
            d.Is64BitOs = true;
            d.OsLanguage = "en-US";
            d.IsAdmin = true;
            d.HasBattery = true;
            d.OnAcPower = true;
            d.BatteryPercent = v == Vendor.Dell ? 87 : v == Vendor.HP ? 100 : 64;
            d.BitLockerProtectionOn = true;
            d.RebootPending = v == Vendor.HP;
            d.BiosPasswordSet = false;
            switch (v)
            {
                case Vendor.Dell:
                    d.Manufacturer = "Dell Inc.";
                    d.Model = "Latitude 7440";
                    d.FriendlyModel = "Latitude 7440";
                    d.SystemId = d.SystemSku = "0BDA";
                    d.SerialNumber = "7K4M9X3";
                    d.BiosVersionRaw = d.BiosVersion = "1.15.0";
                    d.BiosDate = D("2025-11-04");
                    break;
                case Vendor.HP:
                    d.Manufacturer = "HP";
                    d.Model = "HP EliteBook 840 G10 Notebook PC";
                    d.FriendlyModel = "HP EliteBook 840 G10";
                    d.SystemId = d.BaseBoardProduct = "8B41";
                    d.SerialNumber = "5CG4180XQ2";
                    d.BiosVersionRaw = "V70 Ver. 01.15.00";
                    d.BiosVersion = "01.15.00";
                    d.BiosDate = D("2025-10-21");
                    break;
                default:
                    d.Manufacturer = "LENOVO";
                    d.Model = "21HDS0AB00";
                    d.FriendlyModel = "ThinkPad T14 Gen 4";
                    d.SystemId = d.MachineType = "21HD";
                    d.SerialNumber = "PF4XQ7ZK";
                    d.BiosVersionRaw = "R2DET45W (1.27 )";
                    d.BiosVersion = "1.27";
                    d.EcVersion = "1.14";
                    d.BiosDate = D("2025-09-16");
                    break;
            }
            d.Drivers = Drivers(v);
            d.Apps = Apps(v);
            d.Warnings.Add(v == Vendor.Lenovo ? "BitLocker could not be read in detail; it is shown from the drive status." : "The battery health is not shown by this PC.");
            return d;
        }

        static InstalledDriver Drv(string name, string cls, string provider, string version, string date, string inf, string hwid)
        {
            InstalledDriver d = new InstalledDriver();
            d.DeviceName = name;
            d.DeviceClass = cls;
            d.Provider = provider;
            d.Manufacturer = provider;
            d.DriverVersion = version;
            d.DriverDate = D(date);
            d.InfName = inf;
            d.DeviceId = hwid + "\\3&11583659&0&A3";
            d.HardwareIds.Add(hwid);
            return d;
        }

        static List<InstalledDriver> Drivers(Vendor v)
        {
            string sub = v == Vendor.Dell ? "0BDA1028" : v == Vendor.HP ? "8B41103C" : "22D617AA";
            List<InstalledDriver> l = new List<InstalledDriver>();
            l.Add(Drv("Intel(R) Wi-Fi 6E AX211 160MHz", "Net", "Intel Corporation", "23.60.1.2", "2025-06-12", "netwtw14.inf", "PCI\\VEN_8086&DEV_51F1&SUBSYS_00948086&REV_01"));
            l.Add(Drv("Intel(R) Iris(R) Xe Graphics", "Display", "Intel Corporation", "31.0.101.4502", "2024-02-27", "oem42.inf", "PCI\\VEN_8086&DEV_A7A1&SUBSYS_" + sub + "&REV_04"));
            l.Add(Drv("Realtek High Definition Audio(SST)", "MEDIA", "Realtek Semiconductor Corp.", "6.0.9547.1", "2023-11-20", "oem18.inf", "INTELAUDIO\\FUNC_01&VEN_10EC&DEV_0256&SUBSYS_" + sub));
            l.Add(Drv("Intel(R) Management Engine Interface #1", "System", "Intel Corporation", "2406.3.5.0", "2024-05-08", "oem12.inf", "PCI\\VEN_8086&DEV_51E0&SUBSYS_" + sub + "&REV_01"));
            l.Add(Drv("Intel(R) Wireless Bluetooth(R)", "Bluetooth", "Intel Corporation", "23.60.0.2", "2025-06-12", "ibtusb.inf", "USB\\VID_8087&PID_0033&REV_0001"));
            l.Add(Drv("Intel(R) Serial IO I2C Host Controller - 51E8", "System", "Intel Corporation", "30.100.2237.6", "2022-07-26", "iaLPSS2i_I2C_ADL.inf", "PCI\\VEN_8086&DEV_51E8&SUBSYS_" + sub + "&REV_01"));
            l.Add(Drv("Intel(R) Smart Sound Technology (SST) Audio Controller", "System", "Intel Corporation", "10.29.0.8460", "2023-04-18", "oem7.inf", "PCI\\VEN_8086&DEV_51CA&SUBSYS_" + sub + "&REV_01"));
            l.Add(Drv("Intel(R) Dynamic Platform and Thermal Framework Generic Participant", "System", "Intel Corporation", "9.0.11302.52630", "2024-01-30", "oem21.inf", "ACPI\\VEN_INT&DEV_3403"));
            l.Add(Drv("Intel(R) USB4 Host Router (Thunderbolt) - 1137", "System", "Intel Corporation", "1.41.1054.0", "2024-03-14", "oem33.inf", "PCI\\VEN_8086&DEV_A73E&SUBSYS_" + sub + "&REV_00"));
            l.Add(Drv("Intel(R) Volume Management Device NVMe RAID Controller", "SCSIAdapter", "Intel Corporation", "19.5.2.1049", "2023-09-21", "oem4.inf", "PCI\\VEN_8086&DEV_A77F&SUBSYS_" + sub + "&REV_01"));
            l.Add(Drv("Intel(R) GNA Scoring Accelerator", "System", "Intel Corporation", "3.0.0.1", "2022-06-17", "oem9.inf", "PCI\\VEN_8086&DEV_A74F&SUBSYS_" + sub + "&REV_01"));
            l.Add(Drv("Standard NVM Express Controller", "SCSIAdapter", "Microsoft", "10.0.26100.1", "2024-06-21", "stornvme.inf", "PCI\\VEN_144D&DEV_A80C&SUBSYS_A801144D&REV_00"));
            l.Add(Drv("PCI Express Root Port #1", "System", "Microsoft", "10.0.26100.1", "2024-06-21", "machine.inf", "PCI\\VEN_8086&DEV_51B8&SUBSYS_" + sub + "&REV_01"));
            l.Add(Drv("Realtek PCIE CardReader", "SDHost", "Realtek Semiconductor Corp.", "10.0.26100.21374", "2024-08-27", "rtsper.inf", "PCI\\VEN_10EC&DEV_5260&SUBSYS_" + sub + "&REV_01"));
            l.Add(Drv("Microsoft ACPI-Compliant Control Method Battery", "Battery", "Microsoft", "10.0.26100.1", "2024-06-21", "cmbatt.inf", "ACPI\\ACPI0003"));
            l.Add(Drv("Generic PnP Monitor", "Monitor", "Microsoft", "10.0.26100.1", "2024-06-21", "monitor.inf", "MONITOR\\LEN40A2"));
            l.Add(Drv("HID-compliant touch screen", "HIDClass", "Microsoft", "10.0.26100.1", "2024-06-21", "input.inf", "HID\\VID_04F3&PID_2B6C&COL01"));
            l.Add(Drv("Realtek USB GbE Family Controller", "Net", "Realtek", "10.69.0.2", "2023-12-11", "rtu53cx22x64sta.inf", "USB\\VID_0BDA&PID_8153&REV_3100"));
            if (v == Vendor.Dell)
            {
                l.Add(Drv("Dell Peripheral Manager Service Driver", "System", "Dell Inc.", "1.7.4.0", "2024-04-02", "oem30.inf", "ROOT\\DELLPERIPHERALMANAGER"));
                l.Add(Drv("Integrated Webcam", "Camera", "Microsoft", "10.0.26100.1", "2024-06-21", "usbvideo.inf", "USB\\VID_0C45&PID_6A11&MI_00"));
            }
            else if (v == Vendor.HP)
            {
                l.Add(Drv("HP Wide Vision FHD Camera", "Camera", "Microsoft", "10.0.26100.1", "2024-06-21", "usbvideo.inf", "USB\\VID_04F2&PID_B7E5&MI_00"));
                l.Add(Drv("HP System Event Utility Driver", "System", "HP Inc.", "1.5.20.0", "2023-10-05", "oem15.inf", "ACPI\\HPQ6001"));
            }
            else
            {
                l.Add(Drv("Lenovo Intelligent Thermal Solution Driver", "System", "Lenovo", "1.1.2.1", "2023-08-23", "oem27.inf", "ACPI\\VEN_LEN&DEV_0100"));
                l.Add(Drv("Integrated Camera", "Camera", "Microsoft", "10.0.26100.1", "2024-06-21", "usbvideo.inf", "USB\\VID_04F2&PID_B7B8&MI_00"));
            }
            return l;
        }

        static InstalledApp App(string name, string version, string publisher)
        {
            InstalledApp a = new InstalledApp();
            a.Name = name;
            a.Version = version;
            a.Publisher = publisher;
            a.Key = name;
            return a;
        }

        static List<InstalledApp> Apps(Vendor v)
        {
            List<InstalledApp> l = new List<InstalledApp>();
            l.Add(App("Microsoft 365 Apps for enterprise - en-us", "16.0.17928.20156", "Microsoft Corporation"));
            l.Add(App("Microsoft Edge", "131.0.2903.70", "Microsoft Corporation"));
            l.Add(App("Microsoft Edge WebView2 Runtime", "131.0.2903.70", "Microsoft Corporation"));
            l.Add(App("Microsoft Teams", "24335.206.3267.7604", "Microsoft Corporation"));
            l.Add(App("Microsoft OneDrive", "24.226.1124.0003", "Microsoft Corporation"));
            l.Add(App("Microsoft Visual C++ 2015-2022 Redistributable (x64) - 14.40.33816", "14.40.33816.0", "Microsoft Corporation"));
            l.Add(App("Microsoft Visual C++ 2015-2022 Redistributable (x86) - 14.40.33816", "14.40.33816.0", "Microsoft Corporation"));
            l.Add(App("Google Chrome", "131.0.6778.86", "Google LLC"));
            l.Add(App("Adobe Acrobat (64-bit)", "24.005.20320", "Adobe"));
            l.Add(App("7-Zip 24.09 (x64)", "24.09", "Igor Pavlov"));
            l.Add(App("Notepad++ (64-bit x64)", "8.7.2", "Notepad++ Team"));
            l.Add(App("Cisco Secure Client - AnyConnect VPN", "5.1.6.103", "Cisco Systems, Inc."));
            l.Add(App("Zoom Workplace (64-bit)", "6.2.10.31588", "Zoom Communications, Inc."));
            l.Add(App("Citrix Workspace 2409", "24.9.10.238", "Citrix Systems, Inc."));
            l.Add(App("PowerShell 7-x64", "7.4.6.0", "Microsoft Corporation"));
            l.Add(App("Intel(R) Driver & Support Assistant", "24.6.49.8", "Intel"));
            l.Add(App("Intel(R) Graphics Command Center", "1.100.5120.0", "Intel Corporation"));
            if (v == Vendor.Dell)
            {
                l.Add(App("Dell Command | Update for Windows Universal", "5.3.0", "Dell Inc."));
                l.Add(App("Dell Optimizer", "1.3.2.0", "Dell Inc."));
                l.Add(App("Dell Peripheral Manager", "1.7.4", "Dell Inc."));
            }
            else if (v == Vendor.HP)
            {
                l.Add(App("HP Support Assistant", "9.19.12.0", "HP Inc."));
                l.Add(App("HP Wolf Security", "11.1.1.1", "HP Inc."));
                l.Add(App("HP Client Security Manager", "11.1.9.0", "HP Inc."));
            }
            else
            {
                l.Add(App("Lenovo Vantage", "10.2409.30.0", "Lenovo Group Ltd."));
                l.Add(App("Lenovo System Interface Foundation", "1.1.24.1", "Lenovo"));
                l.Add(App("Lenovo Vantage Service", "3.12.13.0", "Lenovo Group Ltd."));
            }
            l.Sort(delegate (InstalledApp a, InstalledApp b) { return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase); });
            return l;
        }

        // ---------- the updates ----------

        sealed class Maker
        {
            public Vendor V;
            public DeviceInfo Dev;
            public List<UpdateFinding> List = new List<UpdateFinding>();
            int serial = 1;

            string Id(string prefix)
            {
                return prefix + (serial++).ToString("D5", Inv);
            }

            InstalledDriver Find(string name)
            {
                foreach (InstalledDriver d in Dev.Drivers) if (d.DeviceName.StartsWith(name, StringComparison.OrdinalIgnoreCase)) return d;
                return null;
            }

            CatalogUpdate Update(string title, UpdateKind kind, string category, string version, string date, Severity sev, double mb, string desc)
            {
                CatalogUpdate u = new CatalogUpdate();
                u.Vendor = V;
                u.Title = title;
                u.Kind = kind;
                u.Category = category;
                u.Version = version;
                u.ReleaseDate = D(date);
                u.Severity = sev;
                u.Size = (long)(mb * 1024 * 1024);
                u.Description = desc;
                string slug = Downloader.SafeName(title.Replace(' ', '-'), "update");
                string file = slug + "_" + version + ".exe";
                u.FileName = file;
                string host = V == Vendor.Dell ? "https://dl.dell.com/FOLDER" + (12000000 + serial * 137).ToString(Inv) + "M/1/" : V == Vendor.HP ? "https://ftp.hp.com/pub/softpaq/sp" + (150000 + serial * 211).ToString(Inv) + "/" : "https://download.lenovo.com/pccbbs/mobiles/";
                u.DownloadUrl = host + file;
                u.Id = V == Vendor.Dell ? Id("D") : V == Vendor.HP ? "sp" + (150000 + serial * 211).ToString(Inv) : Id("n3q");
                if (V == Vendor.HP) serial++;
                u.Sha256 = Hash(u.Id + version);
                u.ReleaseNotesUrl = V == Vendor.Dell ? "https://www.dell.com/support/home/drivers/driversdetails?driverid=" + u.Id.ToLowerInvariant()
                    : V == Vendor.HP ? "https://support.hp.com/us-en/drivers/selfservice/" + u.Id : "https://support.lenovo.com/downloads/" + u.Id;
                u.InstallCommand = "\"%FILE%\" /s";
                u.Reboot = kind == UpdateKind.Bios ? RebootBehavior.Required : RebootBehavior.None;
                if (kind == UpdateKind.Bios && V != Vendor.Lenovo) u.PasswordArgument = V == Vendor.HP ? "-p%PWDBIN%" : "/p=%PASSWORD%";
                u.RebootRequired = kind == UpdateKind.Bios;
                u.Architecture = "x64";
                return u;
            }

            static string Hash(string seed)
            {
                using (System.Security.Cryptography.SHA256 h = System.Security.Cryptography.SHA256.Create())
                {
                    byte[] b = h.ComputeHash(System.Text.Encoding.UTF8.GetBytes(seed));
                    System.Text.StringBuilder sb = new System.Text.StringBuilder();
                    foreach (byte x in b) sb.Append(x.ToString("X2", Inv));
                    return sb.ToString();
                }
            }

            UpdateFinding Add(CatalogUpdate u, UpdateState state, string installed, string reason, InstalledDriver drv)
            {
                UpdateFinding f = new UpdateFinding();
                f.Update = u;
                f.State = state;
                f.InstalledVersion = installed;
                f.Reason = reason;
                f.MatchedDriver = drv;
                if (drv != null && drv.HardwareIds.Count > 0)
                {
                    f.MatchedHardwareId = drv.HardwareIds[0];
                    f.MatchRank = 3;
                    u.HardwareIds.Add(drv.HardwareIds[0].ToUpperInvariant());
                }
                List.Add(f);
                return f;
            }

            // A newer version is out.
            public void New(string title, UpdateKind kind, string category, string installed, string version, string date, Severity sev, double mb, string desc, string driver)
            {
                CatalogUpdate u = Update(title, kind, category, version, date, sev, mb, desc);
                InstalledDriver drv = driver != null ? Find(driver) : null;
                string when = " from " + PcText.FormatDate(u.ReleaseDate);
                string reason = kind == UpdateKind.Bios
                    ? "Installed BIOS " + installed + " from " + PcText.FormatDate(Dev.BiosDate) + ". BIOS " + version + " is newer" + when + "."
                    : "Installed " + installed + ", newer " + version + when + ".";
                Add(u, UpdateState.Available, installed, reason, drv);
            }

            public void Current(string title, UpdateKind kind, string category, string installed, string version, string date, Severity sev, double mb, string desc, string driver)
            {
                CatalogUpdate u = Update(title, kind, category, version, date, sev, mb, desc);
                Add(u, UpdateState.UpToDate, installed, "Installed " + installed + ". This is " + version + " from " + PcText.FormatDate(u.ReleaseDate) + ", the same or older.", driver != null ? Find(driver) : null);
            }

            public void Elsewhere(string title, UpdateKind kind, string category, string version, string date, double mb, string why)
            {
                CatalogUpdate u = Update(title, kind, category, version, date, Severity.Recommended, mb, "");
                Add(u, UpdateState.NotApplicable, null, why, null);
            }

            public void NotSure(string title, UpdateKind kind, string category, string version, string date, Severity sev, double mb, string desc, string why)
            {
                CatalogUpdate u = Update(title, kind, category, version, date, sev, mb, desc);
                Add(u, UpdateState.Unknown, null, why, null);
            }
        }

        // 1.5.1: a shop drive in the demo PC, so the package of the PC maker cannot be checked.
        static string DemoDrive()
        {
            DiskInfo d = new DiskInfo();
            d.Model = "Samsung SSD 990 PRO 2TB";
            d.FirmwareRevision = "3B2QJXD7";
            List<DiskInfo> l = new List<DiskInfo>();
            l.Add(d);
            return StorageFirmware.MakerToolText(l) + " " + StorageFirmware.YourDriveText(l);
        }

        // The findings of the made-up catalog for the device.
        public static List<UpdateFinding> Findings(DeviceInfo d)
        {
            Maker m = new Maker();
            m.V = d.Vendor;
            m.Dev = d;
            switch (d.Vendor)
            {
                case Vendor.Dell:
                    m.New("Dell Latitude 7440 System BIOS", UpdateKind.Bios, "BIOS", "1.15.0", "1.17.1", "2026-11-18", Severity.Critical, 14.6, "Fixes a Thunderbolt dock reconnect problem and updates the Intel microcode. The PC restarts to finish the update.", null);
                    m.New("Intel Wi-Fi 6E AX211 Network Driver", UpdateKind.Driver, "Network", "23.60.1.2", "23.80.0.4", "2026-10-02", Severity.Recommended, 31.2, "Improves roaming between access points and fixes a disconnect after sleep.", "Intel(R) Wi-Fi 6E AX211");
                    m.New("Intel Iris Xe Graphics Driver", UpdateKind.Driver, "Video", "31.0.101.4502", "31.0.101.5186", "2026-03-12", Severity.Recommended, 612, "Graphics driver for 13th generation Intel Core processors.", "Intel(R) Iris(R) Xe Graphics");
                    m.New("Realtek High Definition Audio Driver", UpdateKind.Driver, "Audio", "6.0.9547.1", "6.0.9640.1", "2026-08-21", Severity.Recommended, 48.3, "Fixes low microphone volume in Teams calls.", "Realtek High Definition Audio");
                    m.New("Intel Management Engine Components Installer", UpdateKind.Driver, "Chipset", "2406.3.5.0", "2512.4.2.0", "2026-11-05", Severity.Optional, 9.8, "Updates the management engine interface driver.", "Intel(R) Management Engine Interface");
                    m.New("Dell Thunderbolt Controller Firmware", UpdateKind.Firmware, "Firmware", "62.0.3", "62.2.1", "2026-09-17", Severity.Recommended, 2.4, "Firmware for the Thunderbolt 4 controller.", null);
                    m.New("Dell Dock WD22TB4 Firmware", UpdateKind.Dock, "Docks/Stands", "01.00.30.02", "01.00.34.01", "2026-10-28", Severity.Optional, 11.9, "Firmware for the Dell Thunderbolt Dock WD22TB4. Keep the dock connected while it installs.", null);
                    m.New("Dell Command | Update for Windows Universal", UpdateKind.Software, "Application", "5.3.0", "5.4.0", "2026-06-24", Severity.Optional, 68.1, "Dell's own update tool. Not needed when PatchVice looks after the updates.", null);
                    m.Current("Intel Bluetooth Driver", UpdateKind.Driver, "Network", "23.60.0.2", "23.60.0.2", "2026-05-14", Severity.Recommended, 29.7, "", "Intel(R) Wireless Bluetooth");
                    m.Current("Intel Volume Management Device Driver", UpdateKind.Driver, "Storage", "19.5.2.1049", "19.5.2.1049", "2023-09-21", Severity.Recommended, 14.5, "", "Intel(R) Volume Management Device");
                    m.Current("Realtek Card Reader Driver", UpdateKind.Driver, "Input", "10.0.26100.21374", "10.0.26100.21374", "2024-08-27", Severity.Recommended, 7.2, "", "Realtek PCIE CardReader");
                    m.NotSure("Dell NVMe Solid State Drive Firmware", UpdateKind.Firmware, "Serial ATA", "4B2QJXD7", "2026-10-21", Severity.Recommended, 4.1, "", DemoDrive()); // 1.5.1
                    m.Elsewhere("Dell Latitude 7450 System BIOS", UpdateKind.Bios, "BIOS", "1.8.2", "2026-10-30", 15.1, "Not for this PC: it is for the Latitude 7450.");
                    m.Elsewhere("NVIDIA GeForce RTX 2050 Graphics Driver", UpdateKind.Driver, "Video", "32.0.15.6094", "2026-05-02", 780, "Not for this PC: it has no device with the hardware id PCI\\VEN_10DE&DEV_25AD.");
                    break;
                case Vendor.HP:
                    m.New("HP EliteBook 840 G10 System BIOS (V70)", UpdateKind.Bios, "BIOS", "01.15.00", "01.17.01", "2026-11-12", Severity.Critical, 18.2, "Security update for the system firmware. The PC restarts to finish the update.", null);
                    m.New("Intel Wi-Fi 6E AX211 Wireless LAN Driver", UpdateKind.Driver, "Driver-Network", "23.60.1.2", "23.80.0.4", "2026-10-09", Severity.Recommended, 30.1, "Wireless LAN driver for the Intel AX211.", "Intel(R) Wi-Fi 6E AX211");
                    m.New("Intel Iris Xe Graphics Driver", UpdateKind.Driver, "Driver-Graphics", "31.0.101.4502", "31.0.101.5445", "2026-08-07", Severity.Recommended, 598, "Graphics driver for 13th generation Intel Core processors.", "Intel(R) Iris(R) Xe Graphics");
                    m.New("Realtek High Definition Audio Driver", UpdateKind.Driver, "Driver-Audio", "6.0.9547.1", "6.0.9660.1", "2026-09-03", Severity.Recommended, 44.6, "Audio driver for the HP EliteBook 840 G10.", "Realtek High Definition Audio");
                    m.New("HP Intel Thunderbolt Controller Firmware", UpdateKind.Firmware, "Firmware", "62.0.3", "62.2.1", "2026-09-29", Severity.Recommended, 2.6, "Firmware for the Thunderbolt 4 controller.", null);
                    m.New("HP Client Security Manager", UpdateKind.Software, "Software-Security", "11.1.9.0", "11.1.11.0", "2026-07-15", Severity.Optional, 214, "Fingerprint, face and smart card sign-in for Windows.", null);
                    m.Current("HP System Event Utility", UpdateKind.Software, "Software-Utilities", "1.5.20.0", "1.5.20.0", "2023-10-05", Severity.Recommended, 5.4, "", null);
                    m.Current("Intel Bluetooth Driver", UpdateKind.Driver, "Driver-Network", "23.60.0.2", "23.60.0.2", "2026-05-14", Severity.Recommended, 29.7, "", "Intel(R) Wireless Bluetooth");
                    m.Current("Realtek PCIE Card Reader Driver", UpdateKind.Driver, "Driver-Storage", "10.0.26100.21374", "10.0.26100.21374", "2024-08-27", Severity.Recommended, 7.2, "", "Realtek PCIE CardReader");
                    m.NotSure("HP Wolf Security Update", UpdateKind.Software, "Software-Security", "11.1.12.0", "2026-10-14", Severity.Recommended, 160, "Security software for HP PCs.", "For this model, but PatchVice cannot tell which version is installed.");
                    m.Elsewhere("HP EliteBook 860 G10 System BIOS", UpdateKind.Bios, "BIOS", "01.12.01", "2026-10-02", 18.0, "Not for this PC: it is for the EliteBook 860 G10.");
                    break;
                default:
                    m.New("ThinkPad T14 Gen 4 BIOS Update", UpdateKind.Bios, "BIOS", "1.27", "1.31", "2026-11-09", Severity.Critical, 12.8, "Fixes a security issue in the system management mode. The PC restarts to finish the update.", null);
                    m.New("Intel Wi-Fi 6E AX211 Driver", UpdateKind.Driver, "Networking: Wireless LAN", "23.60.1.2", "23.80.0.4", "2026-10-11", Severity.Recommended, 29.8, "Wireless LAN driver for the Intel AX211.", "Intel(R) Wi-Fi 6E AX211");
                    m.New("Intel Iris Xe Graphics Driver", UpdateKind.Driver, "Display and Video Graphics", "31.0.101.4502", "31.0.101.5186", "2026-04-02", Severity.Recommended, 584, "Graphics driver for 13th generation Intel Core processors.", "Intel(R) Iris(R) Xe Graphics");
                    m.New("Realtek Audio Driver", UpdateKind.Driver, "Audio", "6.0.9547.1", "6.0.9620.1", "2026-07-30", Severity.Recommended, 45.2, "Audio driver for the ThinkPad T14 Gen 4.", "Realtek High Definition Audio");
                    m.New("Lenovo Intelligent Thermal Solution Driver", UpdateKind.Driver, "Chipset", "1.1.2.1", "1.1.4.0", "2026-08-18", Severity.Optional, 3.1, "Thermal management driver.", "Lenovo Intelligent Thermal Solution");
                    m.New("Intel Thunderbolt Firmware", UpdateKind.Firmware, "Thunderbolt", "62.0.3", "62.2.1", "2026-09-22", Severity.Recommended, 2.5, "Firmware for the Thunderbolt 4 controller.", null);
                    m.New("ThinkPad Embedded Controller Program", UpdateKind.Firmware, "BIOS/UEFI", "1.14", "1.16", "2026-11-09", Severity.Recommended, 1.2, "Updates the embedded controller together with the BIOS.", null);
                    m.New("Lenovo Vantage", UpdateKind.Software, "Applications and Software", "10.2409.30.0", "10.2511.12.0", "2026-11-20", Severity.Optional, 54.7, "Lenovo's own app for settings and support.", null);
                    m.Current("Intel Bluetooth Driver", UpdateKind.Driver, "Networking: Bluetooth", "23.60.0.2", "23.60.0.2", "2026-05-14", Severity.Recommended, 29.7, "", "Intel(R) Wireless Bluetooth");
                    m.Current("Realtek Card Reader Driver", UpdateKind.Driver, "Card Reader", "10.0.26100.21374", "10.0.26100.21374", "2024-08-27", Severity.Recommended, 7.2, "", "Realtek PCIE CardReader");
                    m.Current("Lenovo System Interface Foundation", UpdateKind.Software, "Applications and Software", "1.1.24.1", "1.1.24.1", "2024-06-04", Severity.Recommended, 18.1, "", null);
                    m.NotSure("Lenovo Solid State Drive Firmware Update", UpdateKind.Firmware, "Storage", "4B2QJXD7", "2026-10-21", Severity.Recommended, 4.1, "", DemoDrive()); // 1.5.1
                    m.Elsewhere("ThinkPad T14 Gen 4 (AMD) BIOS Update", UpdateKind.Bios, "BIOS", "1.19", "2026-09-04", 13.5, "Not for this PC: it is for machine type 21HG, and this PC is 21HD.");
                    break;
            }
            lock (recorded)
                foreach (UpdateFinding f in m.List)
                    if (f.State == UpdateState.Available && installed.Contains(f.Update.Id))
                    {
                        f.State = UpdateState.UpToDate;
                        f.InstalledVersion = f.Update.Version;
                        f.Reason = "Installed " + f.Update.Version + ". This is " + f.Update.Version + " from " + PcText.FormatDate(f.Update.ReleaseDate) + ", the same or older.";
                    }
            return m.List;
        }

        // The catalog engine of the demo: it knows the made-up findings, and the real Scanner does the rest.
        sealed class DemoCatalog : IVendorCatalog
        {
            readonly Vendor v;

            public DemoCatalog(Vendor v) { this.v = v; }

            public Vendor Vendor { get { return v; } }
            public bool Supports(DeviceInfo device) { return device != null && device.Vendor == v; }

            public CatalogResult Load(DeviceInfo device, ICatalogSource source, CancellationToken cancel)
            {
                CatalogResult r = new CatalogResult();
                r.Vendor = v;
                r.SourceUrl = v == Vendor.Dell ? "https://downloads.dell.com/catalog/CatalogIndexPC.cab" : v == Vendor.HP ? "https://hpia.hpcloud.hp.com/ref/8b41/8b41_64_11.0.24h2.cab" : "https://download.lenovo.com/catalog/21HD_Win11.xml";
                r.FromCache = true;
                r.SignatureChecked = v != Vendor.Lenovo;
                r.FetchedAt = DateTime.Now.AddHours(-3);
                r.CatalogVersion = "demo";
                foreach (UpdateFinding f in Findings(device)) r.Updates.Add(f.Update);
                return r;
            }

            public List<UpdateFinding> Evaluate(DeviceInfo device, CatalogResult catalog, IDeviceProbe probe)
            {
                return Findings(device);
            }
        }

        // A scan of the made-up PC, through the real Scanner.
        public static ScanResult Scan(Vendor v, List<UpdateKind> allowed, CancellationToken cancel)
        {
            DeviceInfo d = Device(v);
            Dictionary<Vendor, IVendorCatalog> cats = new Dictionary<Vendor, IVendorCatalog>();
            cats[v] = new DemoCatalog(v);
            Scanner s = new Scanner(cats);
            s.AllowedKinds = allowed;
            ScanResult r = s.Scan(d, null, new NoProbe(), cancel, null);
            r.Duration = TimeSpan.FromSeconds(4.2);
            return r;
        }

        sealed class NoProbe : IDeviceProbe
        {
            public bool FileExists(string path) { return false; }
            public string FileVersion(string path) { return null; }
            public string RegistryValue(string key, string name, bool view64) { return null; }
            public bool RegistryKeyExists(string key, bool view64) { return false; }
        }

        // ---------- the made-up past ----------

        static HistoryEntry H(Vendor v, string computer, string time, string kind, string title, string id, string from, string to, InstallResult result, int exit, string message)
        {
            HistoryEntry e = new HistoryEntry();
            e.Time = DateTime.ParseExact(time, "yyyy-MM-dd HH:mm", Inv);
            e.Computer = computer;
            e.Vendor = Vendors.Name(v);
            e.Kind = kind;
            e.Title = title;
            e.Id = id;
            e.FromVersion = from;
            e.ToVersion = to;
            e.Result = result.ToString();
            e.ExitCode = exit;
            e.Message = message;
            e.LogFile = "C:\\ProgramData\\PatchVice\\Logs\\PatchVice-Install-" + e.Time.ToString("yyyyMMdd-HHmmss", Inv) + ".log";
            return e;
        }

        // The demo history, newest first: the made-up past, and what the demo run installed after it.
        public static List<HistoryEntry> History(Vendor v)
        {
            string pc = Device(v).ComputerName;
            List<HistoryEntry> l = new List<HistoryEntry>();
            lock (recorded) l.AddRange(recorded);
            if (v == Vendor.Dell)
            {
                l.Add(H(v, pc, "2026-12-03 09:15", "Driver", "Intel Bluetooth Driver", "D00412", "23.40.0.3", "23.60.0.2", InstallResult.Success, 0, "Installed."));
                l.Add(H(v, pc, "2026-12-03 09:12", "Driver", "Intel Volume Management Device Driver", "D00398", "19.5.0.1030", "19.5.2.1049", InstallResult.Failed, 1603, "The installer reported a fatal error (exit code 1603). The log has the details."));
                l.Add(H(v, pc, "2026-11-04 17:42", "Bios", "Dell Latitude 7440 System BIOS", "D00377", "1.14.1", "1.15.0", InstallResult.SuccessReboot, 2, "Installed. Restart the PC to finish. BitLocker was suspended for 2 restarts."));
                l.Add(H(v, pc, "2026-10-21 08:03", "Firmware", "Dell Thunderbolt Controller Firmware", "D00311", "61.0.9", "62.0.3", InstallResult.SuccessReboot, 2, "Installed. Restart the PC to finish."));
                l.Add(H(v, pc, "2026-10-21 08:01", "Driver", "Realtek Card Reader Driver", "D00290", "10.0.22000.21355", "10.0.26100.21374", InstallResult.Success, 0, "Installed."));
            }
            else if (v == Vendor.HP)
            {
                l.Add(H(v, pc, "2026-12-02 13:30", "Driver", "Intel Bluetooth Driver", "sp151903", "23.40.0.3", "23.60.0.2", InstallResult.Success, 0, "Installed."));
                l.Add(H(v, pc, "2026-11-11 10:21", "Bios", "HP EliteBook 840 G10 System BIOS (V70)", "sp151244", "01.14.00", "01.15.00", InstallResult.SuccessReboot, 3010, "Installed. Restart the PC to finish. BitLocker was suspended for 2 restarts."));
                l.Add(H(v, pc, "2026-10-14 15:02", "Software", "HP System Event Utility", "sp150877", "1.5.18.0", "1.5.20.0", InstallResult.Success, 0, "Installed."));
            }
            else
            {
                l.Add(H(v, pc, "2026-12-01 11:05", "Driver", "Intel Bluetooth Driver", "n3qbt21w", "23.40.0.3", "23.60.0.2", InstallResult.Success, 0, "Installed."));
                l.Add(H(v, pc, "2026-11-02 16:48", "Bios", "ThinkPad T14 Gen 4 BIOS Update", "n3qur26w", "1.25", "1.27", InstallResult.SuccessReboot, 1, "Installed. Restart the PC to finish. BitLocker was suspended for 2 restarts."));
                l.Add(H(v, pc, "2026-10-06 09:30", "Software", "Lenovo System Interface Foundation", "n3qsi03w", "1.1.22.1", "1.1.24.1", InstallResult.Success, 0, "Installed."));
            }
            return l;
        }
    }
}
