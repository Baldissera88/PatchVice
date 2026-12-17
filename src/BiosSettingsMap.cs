namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // The normalized names of BIOS settings (Contract13: BiosSettingState.Name).
    public static class BiosNames
    {
        public const string SecureBoot = "SecureBoot";
        public const string Tpm = "Tpm";
        public const string TpmActivation = "TpmActivation";
        public const string Virtualization = "Virtualization";
        public const string VtD = "VtD";
        public const string KernelDmaProtection = "KernelDmaProtection";
        public const string BootFromUsb = "BootFromUsb";
        public const string BootFromNetwork = "BootFromNetwork";
        public const string WakeOnLan = "WakeOnLan";
        public const string ThunderboltSecurity = "ThunderboltSecurity";
        public const string AdminPasswordSet = "AdminPasswordSet";
        public const string BootOrder = "BootOrder";
        // Only read, to know whether legacy boot (CSM) is on. Not a policy value and not in the table of the page.
        public const string Csm = "Csm";

        // The settings the policy and the page know, in the order of the page.
        public static readonly string[] All =
        {
            SecureBoot, Tpm, TpmActivation, Virtualization, VtD, KernelDmaProtection, BootFromUsb, BootFromNetwork, WakeOnLan,
            ThunderboltSecurity, AdminPasswordSet, BootOrder
        };

        // PatchVice never writes these (the TPM is never cleared, passwords and the boot order are not changed in 1.3).
        public static bool IsReadOnly(string name)
        {
            return name == Tpm || name == TpmActivation || name == AdminPasswordSet || name == BootOrder || name == Csm;
        }

        // Changing it can raise a physical presence prompt at the next start.
        public static bool NeedsPresence(string name)
        {
            return name == Tpm || name == TpmActivation || name == SecureBoot;
        }

        // A setting that is On or Off. The others (Thunderbolt level, boot order) hold a vendor value.
        public static bool IsSwitch(string name)
        {
            return name != ThunderboltSecurity && name != BootOrder;
        }

        public static string Title(string name)
        {
            switch (name)
            {
                case SecureBoot: return "Secure Boot";
                case Tpm: return "TPM";
                case TpmActivation: return "TPM activation";
                case Virtualization: return "Virtualization (VT-x / AMD-V)";
                case VtD: return "Virtualization for I/O (VT-d / IOMMU)";
                case KernelDmaProtection: return "Kernel DMA protection";
                case BootFromUsb: return "Start from USB";
                case BootFromNetwork: return "Start from the network (PXE)";
                case WakeOnLan: return "Wake on LAN";
                case ThunderboltSecurity: return "Thunderbolt security";
                case AdminPasswordSet: return "BIOS administrator password";
                case BootOrder: return "Boot order";
                case Csm: return "Legacy boot (CSM)";
            }
            return name;
        }

        public static string Find(string name)
        {
            if (name == null) return null;
            string n = name.Trim();
            foreach (string x in All) if (string.Equals(x, n, StringComparison.OrdinalIgnoreCase)) return x;
            return null;
        }
    }

    // How one normalized setting is called by one vendor. VendorNames are tried in order and the first one the BIOS reports is used.
    // On and Off list the vendor values that mean on and off; the first one the BIOS allows is the one that is written.
    public sealed class BiosMapEntry
    {
        public string Name;
        public Vendor Vendor;
        public string[] VendorNames;
        public string[] On;
        public string[] Off;
        // The name or the values are from memory of the vendor's documents and not checked on a PC: a real-PC check is open.
        public bool Uncertain;
        public string Note;
    }

    // The mapping table. Plain data: one row per vendor and setting. A name that no row has is "not supported", and a value is only
    // written when it is in the Allowed list the BIOS itself gave. Nothing is guessed at write time.
    public static class BiosSettingsMap
    {
        // The pseudo setting that every provider adds for the administrator password (Yes / No).
        public const string AdminPasswordRaw = "(AdminPasswordSet)";

        static readonly string[] En = { "Enabled", "Enable", "On" };
        static readonly string[] Dis = { "Disabled", "Disable", "Off" };
        static readonly string[] Yes = { "Yes" };
        static readonly string[] No = { "No" };

        static BiosMapEntry E(Vendor v, string name, string[] names, string[] on, string[] off, bool uncertain, string note)
        {
            BiosMapEntry e = new BiosMapEntry();
            e.Vendor = v; e.Name = name; e.VendorNames = names; e.On = on; e.Off = off; e.Uncertain = uncertain; e.Note = note;
            return e;
        }

        public static readonly BiosMapEntry[] Table =
        {
            // ---- Dell (root\dcim\sysman\biosattributes, EnumerationAttribute) ----
            E(Vendor.Dell, BiosNames.SecureBoot, new[] { "SecureBoot" }, En, Dis, false, null),
            E(Vendor.Dell, BiosNames.Tpm, new[] { "TpmSecurity" }, En, Dis, false, "Read only."),
            E(Vendor.Dell, BiosNames.TpmActivation, new[] { "TpmActivation" }, En, Dis, false, "Read only."),
            E(Vendor.Dell, BiosNames.Virtualization, new[] { "Virtualization" }, En, Dis, false, null),
            E(Vendor.Dell, BiosNames.VtD, new[] { "VtForDirectIo" }, En, Dis, false, null),
            E(Vendor.Dell, BiosNames.KernelDmaProtection, new[] { "KernelDmaProtection" }, En, Dis, true, "Name from memory; newer models only."),
            E(Vendor.Dell, BiosNames.BootFromUsb, new[] { "UsbBootSupport" }, En, Dis, true, "Name from memory."),
            E(Vendor.Dell, BiosNames.BootFromNetwork, new[] { "UefiNwStack" }, new[] { "Enabled", "EnabledWithPxe", "EnabledWithoutPxe" }, new[] { "Disabled" }, true, "UEFI network stack; values from memory."),
            E(Vendor.Dell, BiosNames.WakeOnLan, new[] { "WakeOnLan" }, new[] { "LanOnly", "LanWlan", "WlanOnly", "Enabled" }, new[] { "Disabled" }, false, "On writes LanOnly when the BIOS allows it."),
            E(Vendor.Dell, BiosNames.ThunderboltSecurity, new[] { "ThunderboltSecurityLevel", "ThunderboltSecurity" }, null, null, true, "Name and values from memory."),
            E(Vendor.Dell, BiosNames.AdminPasswordSet, new[] { AdminPasswordRaw }, Yes, No, false, "From wmisecurity PasswordObject (Admin)."),
            E(Vendor.Dell, BiosNames.BootOrder, new[] { "BootSequence", "BootOrder" }, null, null, true, "Read only; name from memory."),
            E(Vendor.Dell, BiosNames.Csm, new[] { "LegacyOrom" }, En, Dis, true, "Legacy option ROMs."),

            // ---- HP (root\HP\InstrumentedBIOS, HP_BIOSEnumeration) ----
            E(Vendor.HP, BiosNames.SecureBoot, new[] { "Secure Boot" }, En, Dis, false, "Older models have one combined 'Configure Legacy Support and Secure Boot' setting; that is shown as not supported."),
            E(Vendor.HP, BiosNames.Tpm, new[] { "TPM Device" }, new[] { "Available", "Enable" }, new[] { "Hidden", "Disable" }, false, "Read only."),
            E(Vendor.HP, BiosNames.TpmActivation, new[] { "TPM State" }, En, Dis, false, "Read only."),
            E(Vendor.HP, BiosNames.Virtualization, new[] { "Virtualization Technology (VTx)", "Virtualization Technology (VTX)", "Virtualization Technology" }, En, Dis, false, null),
            E(Vendor.HP, BiosNames.VtD, new[] { "Virtualization Technology for Directed I/O (VTd)", "Virtualization Technology for Directed I/O (VTD)" }, En, Dis, false, null),
            E(Vendor.HP, BiosNames.KernelDmaProtection, new[] { "Kernel DMA Protection", "DMA Protection" }, En, Dis, true, "Name from memory."),
            E(Vendor.HP, BiosNames.BootFromUsb, new[] { "USB Storage Boot" }, En, Dis, false, null),
            E(Vendor.HP, BiosNames.BootFromNetwork, new[] { "Network (PXE) Boot", "Network Boot" }, En, Dis, true, "The name differs between generations."),
            E(Vendor.HP, BiosNames.WakeOnLan, new[] { "Wake On LAN" }, new[] { "Boot to Network", "Follow Boot Order", "Enable" }, new[] { "Disable" }, false, "On writes 'Boot to Network' when the BIOS allows it."),
            E(Vendor.HP, BiosNames.ThunderboltSecurity, new[] { "Thunderbolt Security Level" }, null, null, true, "Values such as 'No Security', 'User Authorization', 'Secure Connect'."),
            E(Vendor.HP, BiosNames.AdminPasswordSet, new[] { AdminPasswordRaw }, Yes, No, false, "From HP_BIOSPassword (Setup Password)."),
            E(Vendor.HP, BiosNames.BootOrder, new[] { "UEFI Boot Order", "Legacy Boot Order" }, null, null, false, "Read only (HP_BIOSOrderedList)."),
            E(Vendor.HP, BiosNames.Csm, new[] { "Legacy Support" }, En, Dis, true, "Legacy boot."),

            // ---- Lenovo (root\wmi, Lenovo_BiosSetting; names are case sensitive) ----
            E(Vendor.Lenovo, BiosNames.SecureBoot, new[] { "SecureBoot" }, En, Dis, false, null),
            E(Vendor.Lenovo, BiosNames.Tpm, new[] { "SecurityChip" }, new[] { "Active", "Enable" }, new[] { "Inactive", "Disable" }, true, "Read only; ThinkPad values Active / Inactive / Disabled."),
            E(Vendor.Lenovo, BiosNames.TpmActivation, new string[0], null, null, true, "No known Lenovo name: shown as not supported."),
            E(Vendor.Lenovo, BiosNames.Virtualization, new[] { "VirtualizationTechnology", "SVMSupport" }, En, Dis, true, "SVMSupport (AMD) from memory."),
            E(Vendor.Lenovo, BiosNames.VtD, new[] { "VTdFeature" }, En, Dis, true, "Name from memory."),
            E(Vendor.Lenovo, BiosNames.KernelDmaProtection, new[] { "KernelDMAProtection" }, En, Dis, true, "Name from memory."),
            E(Vendor.Lenovo, BiosNames.BootFromUsb, new[] { "USBBootSupport", "BootFromUSB" }, En, Dis, true, "Name from memory; USBBIOSSupport is legacy USB and is not used."),
            E(Vendor.Lenovo, BiosNames.BootFromNetwork, new[] { "PXEIPV4NetworkStack" }, En, Dis, true, "IPv4 network stack; from memory."),
            E(Vendor.Lenovo, BiosNames.WakeOnLan, new[] { "WakeOnLAN" }, new[] { "ACOnly", "ACandBattery", "Enable" }, new[] { "Disable" }, false, "On writes ACOnly when the BIOS allows it."),
            E(Vendor.Lenovo, BiosNames.ThunderboltSecurity, new[] { "ThunderboltSecurityLevel" }, null, null, true, "Name from memory."),
            E(Vendor.Lenovo, BiosNames.AdminPasswordSet, new[] { AdminPasswordRaw }, Yes, No, false, "From Lenovo_BiosPasswordSettings."),
            E(Vendor.Lenovo, BiosNames.BootOrder, new[] { "BootOrder" }, null, null, false, "Read only."),
            E(Vendor.Lenovo, BiosNames.Csm, new[] { "CSMSupport" }, En, Dis, true, "Name from memory.")
        };

        public static BiosMapEntry For(Vendor vendor, string name)
        {
            foreach (BiosMapEntry e in Table)
                if (e.Vendor == vendor && e.Name == name) return e;
            return null;
        }

        // Every vendor name of a vendor (for the Lenovo reader, which asks the allowed values only for these).
        public static List<string> VendorNames(Vendor vendor)
        {
            List<string> l = new List<string>();
            foreach (BiosMapEntry e in Table)
                if (e.Vendor == vendor) foreach (string n in e.VendorNames) if (!l.Contains(n)) l.Add(n);
            return l;
        }

        // The setting the BIOS reports for a normalized name, or null (not supported on this PC).
        public static BiosRawSetting Resolve(BiosMapEntry entry, BiosReadResult read)
        {
            if (entry == null || read == null) return null;
            foreach (string n in entry.VendorNames)
            {
                BiosRawSetting s = read.Find(n);
                if (s != null) return s;
            }
            return null;
        }

        static bool In(string[] list, string v)
        {
            if (list == null || v == null) return false;
            foreach (string x in list) if (string.Equals(x, v.Trim(), StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // "On", "Off" or the vendor value as it is.
        public static string Normalize(BiosMapEntry entry, string vendorValue)
        {
            if (vendorValue == null) return null;
            string v = vendorValue.Trim();
            if (entry != null && In(entry.On, v)) return "On";
            if (entry != null && In(entry.Off, v)) return "Off";
            return v;
        }

        // The value to write for a wanted value ("On", "Off" or a vendor value), taken only from what the BIOS allows. Null when the
        // BIOS does not allow it (or did not say what it allows).
        public static string ValueToWrite(BiosMapEntry entry, BiosRawSetting raw, string wanted)
        {
            if (entry == null || raw == null || string.IsNullOrWhiteSpace(wanted)) return null;
            string w = wanted.Trim();
            string[] pref = null;
            if (string.Equals(w, "On", StringComparison.OrdinalIgnoreCase)) pref = entry.On;
            else if (string.Equals(w, "Off", StringComparison.OrdinalIgnoreCase)) pref = entry.Off;
            if (pref != null)
            {
                foreach (string p in pref)
                    foreach (string a in raw.Allowed)
                        if (string.Equals(p, a == null ? null : a.Trim(), StringComparison.OrdinalIgnoreCase)) return a.Trim();
                return null;
            }
            foreach (string a in raw.Allowed)
                if (a != null && string.Equals(a.Trim(), w, StringComparison.OrdinalIgnoreCase)) return a.Trim();
            return null;
        }

        // Do the current value and a wanted value mean the same?
        public static bool Same(BiosMapEntry entry, string currentVendorValue, string wanted)
        {
            if (currentVendorValue == null || string.IsNullOrWhiteSpace(wanted)) return false;
            string cur = Normalize(entry, currentVendorValue);
            string w = wanted.Trim();
            if (string.Equals(w, "On", StringComparison.OrdinalIgnoreCase) || string.Equals(w, "Off", StringComparison.OrdinalIgnoreCase))
                return string.Equals(cur, w, StringComparison.OrdinalIgnoreCase);
            if (string.Equals(currentVendorValue.Trim(), w, StringComparison.OrdinalIgnoreCase)) return true;
            // A vendor value that is listed as On or Off ("Enabled") counts as that.
            return string.Equals(cur, Normalize(entry, w), StringComparison.OrdinalIgnoreCase);
        }
    }
}
