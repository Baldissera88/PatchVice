namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Management;

    // The disks of this PC from WMI: MSFT_PhysicalDisk (Storage namespace), else Win32_DiskDrive. No serial number is read.
    public sealed class StorageInfoWmi : IStorageInfo
    {
        List<DiskInfo> cached;

        public List<DiskInfo> Disks()
        {
            if (cached != null) return cached;
            List<DiskInfo> l = new List<DiskInfo>();
            if (Environment.OSVersion.Platform == PlatformID.Win32NT)
            {
                try { ReadStorage(l); } catch (Exception ex) { if (ex is OutOfMemoryException) throw; l.Clear(); }
                if (l.Count == 0)
                {
                    try { ReadWin32(l); } catch (Exception ex) { if (ex is OutOfMemoryException) throw; l.Clear(); }
                }
            }
            cached = l;
            return l;
        }

        // 3 ATA, 8 RAID, 10 SAS, 11 SATA, 17 NVMe. USB, SD and virtual disks are left out.
        static string BusName(int bus)
        {
            switch (bus)
            {
                case 17: return "NVMe";
                case 11: return "SATA";
                case 3: return "ATA";
                case 8: return "RAID";
                case 10: return "SAS";
            }
            return null;
        }

        static void ReadStorage(List<DiskInfo> l)
        {
            ManagementScope scope = new ManagementScope(@"\\.\root\Microsoft\Windows\Storage");
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(scope, new ObjectQuery("SELECT FriendlyName, Model, FirmwareVersion, BusType FROM MSFT_PhysicalDisk")))
            using (ManagementObjectCollection c = s.Get())
                foreach (ManagementBaseObject o in c)
                {
                    int bus;
                    try { bus = Convert.ToInt32(o["BusType"]); } catch (Exception) { continue; }
                    string name = BusName(bus);
                    if (name == null) continue;
                    DiskInfo d = new DiskInfo();
                    d.Model = Text(o["Model"]) ?? Text(o["FriendlyName"]);
                    d.FirmwareRevision = Text(o["FirmwareVersion"]);
                    d.BusType = name;
                    if (d.Model != null) l.Add(d);
                }
        }

        static void ReadWin32(List<DiskInfo> l)
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT Model, FirmwareRevision, InterfaceType FROM Win32_DiskDrive"))
            using (ManagementObjectCollection c = s.Get())
                foreach (ManagementBaseObject o in c)
                {
                    string bus = Text(o["InterfaceType"]);
                    if (bus != null && (bus.Equals("USB", StringComparison.OrdinalIgnoreCase) || bus.Equals("1394", StringComparison.OrdinalIgnoreCase))) continue;
                    DiskInfo d = new DiskInfo();
                    d.Model = Text(o["Model"]);
                    d.FirmwareRevision = Text(o["FirmwareRevision"]);
                    d.BusType = bus;
                    if (d.Model != null) l.Add(d);
                }
        }

        static string Text(object o)
        {
            string s = o as string;
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }
    }
}
