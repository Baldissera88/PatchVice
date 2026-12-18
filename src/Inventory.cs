namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Management;
    using System.Runtime.InteropServices;
    using System.Security.Principal;
    using Microsoft.Win32;

    // Reads the device from WMI and the registry. Every part is read on its own: when one fails, the others still count
    // and DeviceInfo.Warnings says in plain words what is missing.
    public static class Inventory
    {
        const string Cimv2 = @"root\cimv2";

        static class Native
        {
            [DllImport("kernel32.dll", SetLastError = true)]
            public static extern bool IsWow64Process2(IntPtr process, out ushort processMachine, out ushort nativeMachine);
        }

        static readonly object Gate = new object();

        // The read keeps some values in static fields while it runs, so two reads never overlap.
        public static DeviceInfo Read(Action<string> log)
        {
            lock (Gate) return ReadCore(log);
        }

        static DeviceInfo ReadCore(Action<string> log)
        {
            if (log == null) log = delegate (string s) { };
            DeviceInfo d = new DeviceInfo();
            d.ScannedAt = DateTime.Now;
            d.ComputerName = Environment.MachineName;
            string bootStamp = null;

            Part(d, log, "computer", delegate { ReadComputer(d); });
            Part(d, log, "BIOS", delegate { ReadBios(d); });
            Part(d, log, "baseboard", delegate { ReadBaseBoard(d); });
            Part(d, log, "system id", delegate { ReadSystemInformation(d); });
            Part(d, log, "Windows", delegate { bootStamp = ReadWindows(d); d.LastBoot = ParseBoot(bootStamp); });
            Part(d, log, "architecture", delegate { ReadArchitecture(d); });
            Part(d, log, "rights", delegate { d.IsAdmin = IsAdmin(); });
            Part(d, log, "ids", delegate { ChooseIds(d); });

            Part(d, log, "power", delegate
            {
                PowerState p = Power.Read();
                if (p == null) { d.Warnings.Add("Power state could not be read."); return; }
                d.OnAcPower = p.OnAc;
                d.HasBattery = p.HasBattery;
                d.BatteryPercent = p.Percent;
            });
            Part(d, log, "BitLocker", delegate
            {
                string w;
                d.BitLockerProtectionOn = BitLocker.ReadSystemDrive(out w);
                if (w != null) d.Warnings.Add(w);
            });
            Part(d, log, "pending restart", delegate { string why; d.RebootPending = ReadRebootPending(bootStamp, out why); d.RebootPendingReason = why; });
            log("Reading drivers...");
            Part(d, log, "drivers", delegate { ReadDrivers(d); });
            log("Reading installed software...");
            Part(d, log, "installed software", delegate { ReadApps(d); });
            log("Device read: " + (d.FriendlyModel ?? d.Model ?? "unknown model") + ", " + d.Drivers.Count + " drivers, " + d.Apps.Count + " programs.");
            return d;
        }

        static void Part(DeviceInfo d, Action<string> log, string name, Action work)
        {
            try { work(); }
            catch (Exception ex)
            {
                string m = "Could not read " + name + ": " + ex.Message;
                d.Warnings.Add(m);
                log(m);
            }
        }

        // ---------- WMI helpers ----------

        static void Each(string scope, string wql, Action<ManagementBaseObject> each)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, wql))
            {
                s.Options.Timeout = new TimeSpan(0, 2, 0);
                using (ManagementObjectCollection c = s.Get())
                {
                    foreach (ManagementBaseObject o in c)
                    {
                        using (o) each(o);
                    }
                }
            }
        }

        static object Prop(ManagementBaseObject o, string name)
        {
            try { return o[name]; }
            catch (Exception) { return null; }
        }

        static string Str(ManagementBaseObject o, string name)
        {
            object v = Prop(o, name);
            return v == null ? null : v.ToString();
        }

        static string[] Strs(ManagementBaseObject o, string name)
        {
            object v = Prop(o, name);
            if (v == null) return null;
            string[] s = v as string[];
            if (s != null) return s;
            Array a = v as Array;
            if (a == null) return new string[] { v.ToString() };
            List<string> l = new List<string>();
            foreach (object x in a)
                if (x != null) l.Add(x.ToString());
            return l.ToArray();
        }

        static int? Int(ManagementBaseObject o, string name)
        {
            object v = Prop(o, name);
            if (v == null) return null;
            try { return Convert.ToInt32(v, CultureInfo.InvariantCulture); }
            catch (Exception) { return null; }
        }

        // ---------- parts ----------

        static string productVersion, systemSku, wmiSku, baseBoard, wmiBaseBoard;

        static void ReadComputer(DeviceInfo d)
        {
            productVersion = null; systemSku = null; wmiSku = null; baseBoard = null; wmiBaseBoard = null;
            int? pcType = null;
            Each(Cimv2, "SELECT Manufacturer, Model, SystemSKUNumber, SystemFamily, PCSystemType FROM Win32_ComputerSystem", delegate (ManagementBaseObject o)
            {
                d.Manufacturer = InventoryRules.CleanText(Str(o, "Manufacturer"));
                d.Model = InventoryRules.CleanText(Str(o, "Model"));
                systemSku = Str(o, "SystemSKUNumber");
                pcType = Int(o, "PCSystemType");
            });
            Each(Cimv2, "SELECT Version, IdentifyingNumber FROM Win32_ComputerSystemProduct", delegate (ManagementBaseObject o)
            {
                productVersion = Str(o, "Version");
                if (d.SerialNumber == null) d.SerialNumber = InventoryRules.CleanSerial(Str(o, "IdentifyingNumber"));
            });
            if (!d.HasBattery.HasValue && pcType.HasValue && (pcType.Value == 2 || pcType.Value == 8)) d.HasBattery = true;
            d.Vendor = Vendors.FromManufacturer(d.Manufacturer);
            d.IsVirtual = InventoryRules.IsVirtual(d.Manufacturer, d.Model);
        }

        static void ReadBios(DeviceInfo d)
        {
            Each(Cimv2, "SELECT SMBIOSBIOSVersion, ReleaseDate, SerialNumber, EmbeddedControllerMajorVersion, EmbeddedControllerMinorVersion FROM Win32_BIOS", delegate (ManagementBaseObject o)
            {
                d.BiosVersionRaw = InventoryRules.CleanText(Str(o, "SMBIOSBIOSVersion"));
                d.BiosVersion = InventoryRules.BiosComparable(d.BiosVersionRaw);
                d.BiosDate = Versions.ParseDate(Str(o, "ReleaseDate"));
                string sn = InventoryRules.CleanSerial(Str(o, "SerialNumber"));
                if (sn != null) d.SerialNumber = sn;
                d.EcVersion = InventoryRules.EcVersion(Int(o, "EmbeddedControllerMajorVersion"), Int(o, "EmbeddedControllerMinorVersion"));
            });
        }

        static void ReadBaseBoard(DeviceInfo d)
        {
            Each(Cimv2, "SELECT Product, Manufacturer FROM Win32_BaseBoard", delegate (ManagementBaseObject o)
            {
                baseBoard = Str(o, "Product");
                d.BaseBoardManufacturer = InventoryRules.CleanText(Str(o, "Manufacturer"));
                if (d.Manufacturer == null) d.Manufacturer = InventoryRules.CleanText(Str(o, "Manufacturer"));
            });
        }

        static void ReadSystemInformation(DeviceInfo d)
        {
            try
            {
                Each(@"root\wmi", "SELECT SystemSKU, BaseBoardProduct FROM MS_SystemInformation", delegate (ManagementBaseObject o)
                {
                    wmiSku = Str(o, "SystemSKU");
                    wmiBaseBoard = Str(o, "BaseBoardProduct");
                });
            }
            catch (Exception)
            {
                // Not on every PC; the other sources are enough.
            }
        }

        static DateTime? ParseBoot(string stamp)
        {
            try { return string.IsNullOrEmpty(stamp) ? (DateTime?)null : ManagementDateTimeConverter.ToDateTime(stamp); }
            catch (Exception) { return null; }
        }

        // Returns the boot time stamp (CIM) for the restart marker.
        static string ReadWindows(DeviceInfo d)
        {
            string boot = null;
            string[] mui = null;
            int lcid = 0;
            string osArch = null;
            Each(Cimv2, "SELECT Caption, BuildNumber, OSArchitecture, OSLanguage, MUILanguages, LastBootUpTime FROM Win32_OperatingSystem", delegate (ManagementBaseObject o)
            {
                d.OsCaption = InventoryRules.CleanText(Str(o, "Caption"));
                int? b = Int(o, "BuildNumber");
                if (b.HasValue) d.OsBuild = b.Value;
                else
                {
                    int parsed;
                    if (int.TryParse(Str(o, "BuildNumber"), NumberStyles.Integer, CultureInfo.InvariantCulture, out parsed)) d.OsBuild = parsed;
                }
                osArch = Str(o, "OSArchitecture");
                mui = Strs(o, "MUILanguages");
                int? l = Int(o, "OSLanguage");
                if (l.HasValue) lcid = l.Value;
                boot = Str(o, "LastBootUpTime");
            });
            d.IsWindows11 = InventoryRules.IsWindows11(d.OsBuild);
            d.OsLanguage = InventoryRules.OsLanguage(mui, lcid);
            archFromWmi = InventoryRules.ArchFromOsArchitecture(osArch);
            string dv = null, rid = null;
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                {
                    if (k != null)
                    {
                        object v = k.GetValue("DisplayVersion");
                        if (v != null) dv = v.ToString();
                        object ubr = k.GetValue("UBR");
                        if (ubr is int) d.OsRevision = (int)ubr;
                        object r = k.GetValue("ReleaseId");
                        if (r != null) rid = r.ToString();
                    }
                }
            }
            catch (Exception) { }
            d.OsDisplayVersion = InventoryRules.DisplayVersion(dv, rid);
            return boot;
        }

        static string archFromWmi;

        static void ReadArchitecture(DeviceInfo d)
        {
            string a = null;
            try
            {
                ushort proc, native;
                if (Native.IsWow64Process2(System.Diagnostics.Process.GetCurrentProcess().Handle, out proc, out native))
                    a = InventoryRules.ArchFromMachine(native);
            }
            catch (Exception) { }
            if (a == null) a = archFromWmi;
            if (a == null) a = InventoryRules.ArchFromEnvironment(Environment.GetEnvironmentVariable("PROCESSOR_ARCHITECTURE"), Environment.GetEnvironmentVariable("PROCESSOR_ARCHITEW6432"));
            if (a == null) a = Environment.Is64BitOperatingSystem ? "x64" : "x86";
            d.OsArchitecture = a;
            d.Is64BitOs = a != "x86";
        }

        static bool IsAdmin()
        {
            using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                return new WindowsPrincipal(id).IsInRole(WindowsBuiltInRole.Administrator);
        }

        static void ChooseIds(DeviceInfo d)
        {
            d.SystemSku = InventoryRules.CleanText(systemSku) ?? InventoryRules.CleanText(wmiSku);
            d.BaseBoardProduct = InventoryRules.CleanText(baseBoard) ?? InventoryRules.CleanText(wmiBaseBoard);
            d.MachineType = d.Vendor == Vendor.Lenovo ? InventoryRules.LenovoMachineType(d.Model, d.SystemSku) : null;
            switch (d.Vendor)
            {
                case Vendor.Dell: d.SystemId = InventoryRules.DellSystemId(systemSku, wmiSku); break;
                case Vendor.HP: d.SystemId = InventoryRules.HpSystemId(baseBoard, wmiBaseBoard); break;
                case Vendor.Lenovo: d.SystemId = d.MachineType; break;
                default: d.SystemId = null; break;
            }
            d.FriendlyModel = InventoryRules.FriendlyModel(d.Vendor, d.Model, productVersion);
            if (d.Vendor != Vendor.Unknown && d.SystemId == null) d.Warnings.Add("The " + Vendors.Name(d.Vendor) + " model id could not be read, so no update list can be chosen.");
        }

        // CBS, Windows Update, pending file renames, and the marker of our own installer.
        public static bool? ReadRebootPending(string currentBoot)
        {
            string reason;
            return ReadRebootPending(currentBoot, out reason);
        }

        // reason: what asks for the restart, in words for the Home page ("Windows servicing", "Windows Update"...), or null.
        public static bool? ReadRebootPending(string currentBoot, out string reason)
        {
            List<string> why = new List<string>();
            bool any = false;
            bool read = false;
            using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                try
                {
                    using (RegistryKey k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\Component Based Servicing\RebootPending")) { read = true; if (k != null) { any = true; why.Add(InventoryRules.ReasonServicing); } }
                }
                catch (Exception) { }
                try
                {
                    using (RegistryKey k = hklm.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion\WindowsUpdate\Auto Update\RebootRequired")) { read = true; if (k != null) { any = true; why.Add(InventoryRules.ReasonWindowsUpdate); } }
                }
                catch (Exception) { }
                try
                {
                    using (RegistryKey k = hklm.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Session Manager"))
                    {
                        if (k != null)
                        {
                            read = true;
                            string[] v = k.GetValue("PendingFileRenameOperations") as string[];
                            if (InventoryRules.HasPendingRenames(v)) { any = true; why.Add(InventoryRules.ReasonRenames); }
                        }
                    }
                }
                catch (Exception) { }
                try
                {
                    using (RegistryKey k = hklm.OpenSubKey(InventoryRules.RebootMarkerKey))
                    {
                        read = true;
                        if (k != null)
                        {
                            object b = k.GetValue("Boot");
                            if (InventoryRules.MarkerStillPending(b == null ? null : b.ToString(), currentBoot)) { any = true; why.Add(InventoryRules.ReasonPatchVice); }
                        }
                    }
                }
                catch (Exception) { }
            }
            reason = why.Count == 0 ? null : string.Join(", ", why.ToArray());
            if (!read) return null;
            return any;
        }

        static void ReadDrivers(DeviceInfo d)
        {
            Dictionary<string, ManagementSignedDriver> signed = new Dictionary<string, ManagementSignedDriver>(StringComparer.OrdinalIgnoreCase);
            try
            {
                Each(Cimv2, "SELECT DeviceID, DeviceName, DriverVersion, DriverDate, InfName, DriverProviderName, DeviceClass, Manufacturer FROM Win32_PnPSignedDriver", delegate (ManagementBaseObject o)
                {
                    string id = Str(o, "DeviceID");
                    if (string.IsNullOrEmpty(id)) return;
                    ManagementSignedDriver s = new ManagementSignedDriver();
                    s.Name = Str(o, "DeviceName");
                    s.Version = InventoryRules.CleanText(Str(o, "DriverVersion"));
                    s.Date = Versions.ParseDate(Str(o, "DriverDate"));
                    s.Inf = Str(o, "InfName");
                    s.Provider = Str(o, "DriverProviderName");
                    s.Class = Str(o, "DeviceClass");
                    s.Manufacturer = Str(o, "Manufacturer");
                    signed[id] = s;
                });
            }
            catch (Exception ex)
            {
                d.Warnings.Add("Installed driver versions could not be read: " + ex.Message);
            }
            Each(Cimv2, "SELECT DeviceID, Name, PNPClass, Manufacturer, HardwareID, CompatibleID FROM Win32_PnPEntity", delegate (ManagementBaseObject o)
            {
                string id = Str(o, "DeviceID");
                if (string.IsNullOrEmpty(id)) return;
                InstalledDriver x = new InstalledDriver();
                x.DeviceId = id;
                x.DeviceName = InventoryRules.CleanText(Str(o, "Name"));
                string[] hw = Strs(o, "HardwareID");
                if (hw != null) foreach (string h in hw) if (!string.IsNullOrWhiteSpace(h)) x.HardwareIds.Add(h.Trim());
                string[] cm = Strs(o, "CompatibleID");
                if (cm != null) foreach (string h in cm) if (!string.IsNullOrWhiteSpace(h)) x.CompatibleIds.Add(h.Trim());
                x.Manufacturer = InventoryRules.CleanText(Str(o, "Manufacturer"));
                x.DeviceClass = Str(o, "PNPClass");
                ManagementSignedDriver s;
                if (signed.TryGetValue(id, out s))
                {
                    x.DriverVersion = s.Version;
                    x.DriverDate = s.Date;
                    x.InfName = InventoryRules.CleanText(s.Inf);
                    x.Provider = InventoryRules.CleanText(s.Provider);
                    if (!string.IsNullOrEmpty(s.Class)) x.DeviceClass = s.Class;
                    if (x.DeviceName == null) x.DeviceName = InventoryRules.CleanText(s.Name);
                    if (x.Manufacturer == null) x.Manufacturer = InventoryRules.CleanText(s.Manufacturer);
                }
                else if (x.HardwareIds.Count == 0) return;
                d.Drivers.Add(x);
            });
        }

        sealed class ManagementSignedDriver
        {
            public string Name, Version, Inf, Provider, Class, Manufacturer;
            public DateTime? Date;
        }

        static void ReadApps(DeviceInfo d)
        {
            HashSet<string> seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string path = @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall";
            RegistryHive[] hives = { RegistryHive.LocalMachine, RegistryHive.CurrentUser };
            RegistryView[] views = { RegistryView.Registry64, RegistryView.Registry32 };
            foreach (RegistryHive hive in hives)
            {
                foreach (RegistryView view in views)
                {
                    try
                    {
                        using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view))
                        using (RegistryKey un = root.OpenSubKey(path))
                        {
                            if (un == null) continue;
                            foreach (string name in un.GetSubKeyNames())
                            {
                                try
                                {
                                    using (RegistryKey k = un.OpenSubKey(name))
                                    {
                                        if (k == null) continue;
                                        InstalledApp a = ReadApp(k, name);
                                        if (a == null) continue;
                                        string key = (a.Name + "|" + a.Version + "|" + a.Publisher).ToLowerInvariant();
                                        if (seen.Add(key)) d.Apps.Add(a);
                                    }
                                }
                                catch (Exception) { }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        d.Warnings.Add("Installed software could not be fully read (" + hive + ", " + view + "): " + ex.Message);
                    }
                }
            }
        }

        static InstalledApp ReadApp(RegistryKey k, string keyName)
        {
            object dn = k.GetValue("DisplayName");
            if (dn == null) return null;
            string name = dn.ToString().Trim();
            if (name.Length == 0) return null;
            object sc = k.GetValue("SystemComponent");
            if (sc != null && Convert.ToString(sc, CultureInfo.InvariantCulture) == "1") return null;
            object parent = k.GetValue("ParentKeyName");
            if (parent != null && parent.ToString().Length > 0) return null;
            InstalledApp a = new InstalledApp();
            a.Name = name;
            object v = k.GetValue("DisplayVersion");
            a.Version = v == null ? null : v.ToString().Trim();
            object p = k.GetValue("Publisher");
            a.Publisher = p == null ? null : p.ToString().Trim();
            a.Key = keyName;
            return a;
        }
    }
}
