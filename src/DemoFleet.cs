namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // Made-up data for screenshots and the demo: a tenant called "Vice Lab" with 120 devices of six models, two driver profiles
    // and a few BIOS and driver pack entries. Nothing is read from the network or this PC.
    public static class DemoFleet
    {
        public const string TenantName = "Vice Lab";
        public const string TenantId = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";

        sealed class Spec
        {
            public Vendor Vendor;
            public string Manufacturer, Model, Prefix, NewestBios;
            public int Count;
            // BIOS as Intune reports it, and how many devices have it.
            public string[] Bios;
            public int[] Counts;
        }

        static readonly Spec[] Specs =
        {
            new Spec { Vendor = Vendor.Dell, Manufacturer = "Dell Inc.", Model = "Latitude 7440", Prefix = "VL-D74", NewestBios = "1.15.0", Count = 34,
                Bios = new string[] { "1.15.0", "1.13.1", "1.11.0" }, Counts = new int[] { 26, 6, 2 } },
            new Spec { Vendor = Vendor.Dell, Manufacturer = "Dell Inc.", Model = "Latitude 5540", Prefix = "VL-D55", NewestBios = "1.18.1", Count = 22,
                Bios = new string[] { "1.18.1", "1.16.0" }, Counts = new int[] { 9, 13 } },
            new Spec { Vendor = Vendor.HP, Manufacturer = "HP", Model = "HP EliteBook 840 G10 Notebook PC", Prefix = "VL-H84", NewestBios = "01.15.00", Count = 20,
                Bios = new string[] { "T76 Ver. 01.15.00", "T76 Ver. 01.12.00" }, Counts = new int[] { 17, 3 } },
            new Spec { Vendor = Vendor.HP, Manufacturer = "HP", Model = "HP ProBook 450 G9 Notebook PC", Prefix = "VL-H45", NewestBios = "02.19.00", Count = 14,
                Bios = new string[] { "U82 Ver. 02.19.00", "U82 Ver. 02.14.00", "U82 Ver. 02.09.01" }, Counts = new int[] { 5, 7, 2 } },
            new Spec { Vendor = Vendor.Lenovo, Manufacturer = "LENOVO", Model = "21HD0043MD", Prefix = "VL-L14", NewestBios = "1.43", Count = 18,
                Bios = new string[] { "N3QET43W (1.43 )", "N3QET40W (1.40 )" }, Counts = new int[] { 11, 7 } },
            new Spec { Vendor = Vendor.Lenovo, Manufacturer = "LENOVO", Model = "21K30049MD", Prefix = "VL-L16", NewestBios = "1.22", Count = 12,
                Bios = new string[] { "R2VET22W (1.22 )", "R2VET20W (1.20 )", "" }, Counts = new int[] { 9, 2, 1 } }
        };

        static readonly string[] People = { "anna", "bo", "carl", "dina", "emil", "freja", "gustav", "hanne", "ib", "julie", "klaus", "lise", "mads", "nina", "ole", "pia", "rasmus", "sofie", "thor", "ulla" };

        public static DateTime Now { get { return new DateTime(2026, 12, 16, 10, 42, 0, DateTimeKind.Local); } }

        public static FleetResult Fleet()
        {
            FleetResult r = new FleetResult();
            r.ReadAt = Now.ToUniversalTime();
            int seq = 1;
            foreach (Spec s in Specs)
            {
                int k = 0;
                for (int b = 0; b < s.Bios.Length; b++)
                {
                    for (int i = 0; i < s.Counts[b]; i++, k++, seq++)
                    {
                        FleetDevice d = new FleetDevice();
                        d.Id = new Guid(seq, 1, 4, 0x80, 0, 0, 0, 0, 0, 0, 1).ToString();
                        d.Name = s.Prefix + (k + 1).ToString("000", CultureInfo.InvariantCulture);
                        d.Manufacturer = s.Manufacturer;
                        d.Model = s.Model;
                        d.Vendor = s.Vendor;
                        d.Serial = (s.Vendor == Vendor.Dell ? "D" : s.Vendor == Vendor.HP ? "5CG" : "PF") + (3000000 + seq * 37).ToString(CultureInfo.InvariantCulture);
                        d.User = People[(seq * 7) % People.Length] + (seq % 5 == 0 ? "." + People[(seq * 3) % People.Length] : "") + "@vicelab.example";
                        d.OsVersion = "10.0.26100." + (seq % 3 == 0 ? "4946" : "6899");
                        d.LastSync = Now.ToUniversalTime().AddHours(-(seq * 5 % 90) - 1);
                        d.BiosRaw = s.Bios[b];
                        d.BiosVersion = string.IsNullOrEmpty(d.BiosRaw) ? null : Versions.BiosComparable(d.BiosRaw);
                        d.BiosReadAt = Now.ToUniversalTime();
                        if (string.IsNullOrEmpty(d.BiosRaw)) d.BiosProblem = "Intune has no BIOS version for this device yet.";
                        d.FromCache = true;
                        r.Devices.Add(d);
                    }
                }
            }
            r.FromCacheCount = r.Devices.Count;
            FleetReader.Group(r);
            return r;
        }

        // The newest BIOS per model, as the vendor catalogs would say.
        public static string Newest(FleetModel m)
        {
            foreach (Spec s in Specs)
                if (s.Vendor == m.Vendor && (s.Model == m.Model || (s.Vendor == Vendor.Lenovo && s.Model.StartsWith(m.Model, StringComparison.OrdinalIgnoreCase)))) return s.NewestBios;
            return null;
        }

        public static string SystemIdOf(FleetModel m)
        {
            if (m.Vendor == Vendor.Lenovo) return m.SystemIdGuess;
            if (m.Model == "Latitude 7440") return "0BDA";
            if (m.Model == "Latitude 5540") return "0C03";
            if (m.Model.IndexOf("840 G10", StringComparison.Ordinal) >= 0) return "8B41";
            if (m.Model.IndexOf("450 G9", StringComparison.Ordinal) >= 0) return "8A74";
            return null;
        }

        // ---------- driver approvals ----------

        public static List<DriverProfile> Profiles()
        {
            List<DriverProfile> l = new List<DriverProfile>();
            DriverProfile a = new DriverProfile();
            a.Id = "3b1f0a52-6c1d-4f6e-9a0b-5d1c7e8f9a01";
            a.Name = "Drivers - Pilot (manual approval)";
            a.Description = "Pilot group. A person approves every driver.";
            a.Manual = true;
            a.ApprovalType = "manual";
            a.DeviceReporting = 38;
            a.NewUpdates = 9;
            a.LastSync = Now.ToUniversalTime().AddHours(-3);
            a.SyncText = "Synced 16 Dec 2026";
            a.SyncState = "success";
            l.Add(a);
            DriverProfile b = new DriverProfile();
            b.Id = "3b1f0a52-6c1d-4f6e-9a0b-5d1c7e8f9a02";
            b.Name = "Drivers - Everyone (automatic, 7 days)";
            b.Description = "Recommended drivers, approved after seven days.";
            b.Manual = false;
            b.ApprovalType = "automatic";
            b.DeferralDays = 7;
            b.DeviceReporting = 120;
            b.NewUpdates = 4;
            b.LastSync = Now.ToUniversalTime().AddHours(-5);
            b.SyncText = "Synced 16 Dec 2026";
            b.SyncState = "success";
            l.Add(b);
            return l;
        }

        static DriverItem Item(string id, string name, string ver, string maker, int y, int mo, int d, string cls, int devices, DriverApprovalStatus st, DriverCategory cat, int dy, int dm, int dd)
        {
            DriverItem x = new DriverItem();
            x.Id = "7a2c0000-0000-4000-8000-0000000000" + id;
            x.Name = name;
            x.Version = ver;
            x.Manufacturer = maker;
            x.ReleaseDate = new DateTime(y, mo, d, 0, 0, 0, DateTimeKind.Utc);
            x.DriverClass = cls;
            x.DeviceCount = devices;
            x.Status = st;
            x.Category = cat;
            if (dy > 0) x.DeployDate = new DateTime(dy, dm, dd, 0, 0, 0, DateTimeKind.Utc);
            return x;
        }

        public static List<DriverItem> Inventory(string profileId)
        {
            List<DriverItem> l = new List<DriverItem>();
            DriverApprovalStatus nr = DriverApprovalStatus.NeedsReview, ap = DriverApprovalStatus.Approved, de = DriverApprovalStatus.Declined, su = DriverApprovalStatus.Suspended;
            DriverCategory rec = DriverCategory.Recommended, oth = DriverCategory.Other;
            l.Add(Item("11", "Intel(R) Wi-Fi 6E AX211 160MHz", "23.60.0.7", "Intel Corporation", 2026, 11, 18, "Net", 52, nr, rec, 0, 0, 0));
            l.Add(Item("12", "Intel(R) Management Engine Interface", "2519.1.0.0", "Intel Corporation", 2026, 11, 4, "System", 74, nr, rec, 0, 0, 0));
            l.Add(Item("13", "Realtek High Definition Audio", "6.0.9741.1", "Realtek Semiconductor Corp.", 2026, 10, 27, "MEDIA", 38, nr, oth, 0, 0, 0));
            l.Add(Item("14", "Intel(R) Iris(R) Xe Graphics", "32.0.101.6881", "Intel Corporation", 2026, 11, 25, "Display", 66, nr, rec, 0, 0, 0));
            l.Add(Item("15", "Dell Latitude Thunderbolt 4 Controller", "1.0.31.0", "Dell Inc.", 2026, 9, 30, "System", 34, ap, rec, 2026, 12, 20));
            l.Add(Item("16", "Intel(R) Wireless Bluetooth(R)", "23.60.0.2", "Intel Corporation", 2026, 11, 18, "Bluetooth", 52, ap, rec, 2026, 12, 17));
            l.Add(Item("17", "Synaptics SMBus TouchPad", "19.5.35.59", "Synaptics", 2026, 8, 12, "HIDClass", 34, ap, oth, 2026, 11, 28));
            l.Add(Item("18", "Intel(R) Ethernet Connection (17) I219-LM", "12.19.2.65", "Intel Corporation", 2026, 7, 21, "Net", 46, de, oth, 0, 0, 0));
            l.Add(Item("19", "NVIDIA RTX A500 Laptop GPU", "32.0.15.6094", "NVIDIA", 2026, 6, 3, "Display", 12, de, oth, 0, 0, 0));
            l.Add(Item("20", "Realtek PCIe GbE Family Controller", "10.72.1115.2025", "Realtek", 2026, 11, 9, "Net", 21, su, rec, 2026, 12, 1));
            l.Add(Item("21", "Intel(R) Serial IO I2C Host Controller", "30.100.2430.1", "Intel Corporation", 2026, 10, 14, "System", 60, nr, oth, 0, 0, 0));
            l.Add(Item("22", "Intel(R) Smart Sound Technology", "10.30.00.8800", "Intel Corporation", 2026, 10, 14, "MEDIA", 58, nr, oth, 0, 0, 0));
            l.Add(Item("23", "Qualcomm FastConnect 7800 Wi-Fi", "3.5.0.1520", "Qualcomm", 2026, 11, 2, "Net", 18, nr, rec, 0, 0, 0));
            l.Add(Item("24", "Lenovo Vantage Service Driver", "1.8.0.0", "Lenovo", 2026, 9, 9, "System", 30, ap, oth, 2026, 10, 2));
            if (profileId != null && profileId.EndsWith("02", StringComparison.Ordinal))
            {
                // The automatic profile has the same drivers, but they are approved after the wait.
                foreach (DriverItem x in l)
                    if (x.Status == nr && x.Category == rec) { x.Status = ap; x.DeployDate = new DateTime(2026, 12, 23, 0, 0, 0, DateTimeKind.Utc); }
            }
            return l;
        }

        // ---------- packages ----------

        public static List<CatalogUpdate> BiosUpdates(Vendor v, string model)
        {
            List<CatalogUpdate> l = new List<CatalogUpdate>();
            string[] versions = v == Vendor.Dell ? new string[] { "1.15.0", "1.13.1", "1.11.0" } : v == Vendor.HP ? new string[] { "01.15.00", "01.12.00", "01.10.01" } : new string[] { "1.43", "1.40", "1.36" };
            Severity[] sev = { Severity.Critical, Severity.Recommended, Severity.Recommended };
            int[] mo = { 11, 8, 5 };
            for (int i = 0; i < versions.Length; i++)
            {
                CatalogUpdate u = new CatalogUpdate();
                u.Vendor = v;
                u.Id = (v == Vendor.Dell ? "DEMO" : v == Vendor.HP ? "sp15" : "n3qu") + (100 + i);
                u.Kind = UpdateKind.Bios;
                u.Title = (v == Vendor.Dell ? "Dell " : v == Vendor.HP ? "HP " : "Lenovo ") + model + " System BIOS";
                u.Version = versions[i];
                u.ReleaseDate = new DateTime(2026, mo[i], 12, 0, 0, 0, DateTimeKind.Utc);
                u.Severity = sev[i];
                u.Size = (14 + i) * 1024L * 1024 + 207000;
                u.FileName = v == Vendor.Dell ? "Latitude_7X40_" + versions[i] + ".exe" : v == Vendor.HP ? "sp15" + (100 + i) + ".exe" : "n3quj" + (40 - i * 3) + "w.exe";
                u.DownloadUrl = "https://example.invalid/" + u.FileName;
                u.Sha256 = new string('A', 64);
                u.RebootRequired = true;
                u.PasswordArgument = v == Vendor.Dell ? "/p=%PASSWORD%" : v == Vendor.HP ? HpCatalog.BiosPasswordArgument : null;
                l.Add(u);
            }
            return l;
        }

        public static List<DriverPackInfo> DriverPacks(Vendor v)
        {
            List<DriverPackInfo> l = new List<DriverPackInfo>();
            if (v == Vendor.Dell)
            {
                l.Add(Pack(v, "Latitude 7440", "0BDA", "Windows 11", "A07", 2026, 9, 14, 612, "Latitude-7440-Win11-A07.cab"));
                l.Add(Pack(v, "Latitude 7440", "0BDA", "Windows 10", "A05", 2026, 4, 2, 548, "Latitude-7440-Win10-A05.cab"));
                l.Add(Pack(v, "Latitude 5540", "0C03", "Windows 11", "A04", 2026, 8, 22, 701, "Latitude-5540-Win11-A04.cab"));
            }
            else if (v == Vendor.HP)
            {
                l.Add(Pack(v, "HP EliteBook 840 G10 Notebook PC", "8B41", "Windows 11 24H2", "1.00.06", 2026, 10, 7, 934, "sp155001.exe"));
                l.Add(Pack(v, "HP ProBook 450 G9 Notebook PC", "8A74", "Windows 11 23H2", "1.00.12", 2026, 7, 29, 877, "sp151982.exe"));
            }
            else
            {
                l.Add(Pack(v, "ThinkPad T14 Gen 4", "21HD", "Windows 11", "2026-10-21", 2026, 10, 21, 1180, "tp_t14_gen4_w11_2026.exe"));
                l.Add(Pack(v, "ThinkPad L14 Gen 5", "21K3", "Windows 11", "2026-09-18", 2026, 9, 18, 1022, "tp_l14_gen5_w11_2026.exe"));
            }
            return l;
        }

        static DriverPackInfo Pack(Vendor v, string model, string id, string os, string version, int y, int m, int d, int mb, string file)
        {
            DriverPackInfo p = new DriverPackInfo();
            p.Vendor = v;
            p.Model = model;
            p.SystemIds.Add(id);
            p.Os = os;
            p.Arch = "x64";
            p.Version = version;
            p.ReleaseDate = new DateTime(y, m, d, 0, 0, 0, DateTimeKind.Utc);
            p.Url = "https://example.invalid/" + file;
            p.FileName = file;
            p.Size = mb * 1024L * 1024;
            p.Sha256 = new string('B', 64);
            p.PackType = "Win";
            if (v == Vendor.HP) p.ExtractCommand = HpDriverPacks.ExtractCommand;
            else if (v == Vendor.Lenovo) p.ExtractCommand = LenovoDriverPacks.ExtractLine;
            return p;
        }
    }
}
