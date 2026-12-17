namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Made-up BIOS settings for --demo and --shot: a few that match, some that differ, one that is refused and the read only ones.
    public sealed class DemoBiosProvider : IBiosSettingsProvider
    {
        readonly Vendor vendor;
        readonly List<BiosRawSetting> settings = new List<BiosRawSetting>();
        readonly bool adminPassword;

        public DemoBiosProvider(Vendor vendor)
        {
            this.vendor = vendor;
            string[] en = { "Enabled", "Disabled" };
            switch (vendor)
            {
                case Vendor.HP:
                    adminPassword = true;
                    string[] ed = { "Enable", "Disable" };
                    Add("Secure Boot", "Enable", ed);
                    Add("TPM Device", "Available", "Available", "Hidden");
                    Add("TPM State", "Enable", ed);
                    Add("Virtualization Technology (VTx)", "Disable", ed);
                    Add("Virtualization Technology for Directed I/O (VTd)", "Enable", ed);
                    Add("USB Storage Boot", "Enable", ed);
                    Add("Network (PXE) Boot", "Enable", ed);
                    Add("Wake On LAN", "Disable", "Disable", "Boot to Network", "Follow Boot Order");
                    Add("Thunderbolt Security Level", "User Authorization", "No Security", "User Authorization", "Secure Connect", "Display Port and USB Only");
                    Add("UEFI Boot Order", "USB > NVMe > Network", null).ReadOnly = true;
                    Add("Legacy Support", "Disable", ed);
                    break;
                case Vendor.Lenovo:
                    adminPassword = false;
                    string[] el = { "Enable", "Disable" };
                    Add("SecureBoot", "Disable", el);
                    Add("SecurityChip", "Active", "Active", "Inactive", "Disable");
                    Add("VirtualizationTechnology", "Enable", el);
                    Add("KernelDMAProtection", "Enable", el);
                    Add("WakeOnLAN", "ACOnly", "Disable", "ACOnly", "ACandBattery");
                    Add("BootOrder", "NVMe0:USBHDD:PXEBOOT", null).ReadOnly = true;
                    Add("CSMSupport", "Disable", el);
                    break;
                default:
                    adminPassword = false;
                    Add("SecureBoot", "Disabled", en);
                    Add("TpmSecurity", "Enabled", en);
                    Add("TpmActivation", "Enabled", en);
                    Add("Virtualization", "Disabled", en);
                    Add("VtForDirectIo", "Enabled", en);
                    Add("KernelDmaProtection", "Enabled", en);
                    Add("UsbBootSupport", "Enabled", en);
                    Add("UefiNwStack", "Enabled", "Enabled", "Disabled");
                    Add("WakeOnLan", "LanOnly", "Disabled", "LanOnly", "LanWlan", "WlanOnly");
                    Add("BootSequence", "UEFI: NVMe, USB, Network", null).ReadOnly = true;
                    Add("LegacyOrom", "Enabled", en);
                    break;
            }
        }

        BiosRawSetting Add(string name, string current, params string[] allowed)
        {
            BiosRawSetting s = new BiosRawSetting(name, current, allowed);
            settings.Add(s);
            return s;
        }

        public Vendor Vendor { get { return vendor; } }

        public BiosReadResult Read()
        {
            BiosReadResult r = new BiosReadResult();
            r.Vendor = vendor;
            foreach (BiosRawSetting s in settings)
            {
                BiosRawSetting c = new BiosRawSetting(s.Name, s.Current, s.Allowed.ToArray());
                c.ReadOnly = s.ReadOnly;
                r.Settings.Add(c);
            }
            r.AdminPasswordSet = adminPassword;
            BiosRawSetting p = new BiosRawSetting(BiosSettingsMap.AdminPasswordRaw, adminPassword ? "Yes" : "No", "Yes", "No");
            p.ReadOnly = true;
            r.Settings.Add(p);
            return r;
        }

        public BiosApplyResult Apply(string vendorName, string vendorValue, string password)
        {
            if (adminPassword && string.IsNullOrEmpty(password)) return BiosProviderText.Result(BiosCode.AccessDenied);
            foreach (BiosRawSetting s in settings)
                if (string.Equals(s.Name, vendorName, StringComparison.OrdinalIgnoreCase) && s.Allowed.Contains(vendorValue))
                {
                    s.Current = vendorValue;
                    return BiosProviderText.Result(BiosCode.Ok);
                }
            return BiosProviderText.Result(BiosCode.Invalid);
        }
    }

    public sealed class DemoBiosBitLocker : IBiosBitLocker
    {
        public bool? ProtectionOn() { return true; }
        public string SuspendOneRestart() { return null; }
        public string Resume() { return null; }
    }

    sealed class DemoBiosPlatform : IBiosPlatform
    {
        public bool? BootedUefi() { return true; }
    }

    public static class DemoBiosSettings
    {
        static DemoBiosProvider provider;

        // The wanted values of the demo policy, by vendor.
        public static Dictionary<string, string> Desired(Vendor v)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            d[BiosNames.SecureBoot] = "On";
            d[BiosNames.Tpm] = "On";
            d[BiosNames.Virtualization] = "On";
            d[BiosNames.VtD] = "On";
            d[BiosNames.KernelDmaProtection] = "On";
            d[BiosNames.BootFromUsb] = "Off";
            d[BiosNames.BootFromNetwork] = "Off";
            d[BiosNames.WakeOnLan] = "Off";
            if (v == Vendor.HP) d[BiosNames.ThunderboltSecurity] = "Secure Connect";
            return d;
        }

        // Points the BIOS service at the demo PC. Used in --demo and --shot runs only.
        public static void Install(Vendor v)
        {
            if (provider == null || provider.Vendor != v) provider = new DemoBiosProvider(v);
            DemoBiosProvider p = provider;
            BiosSettingsService.ProviderFactory = delegate (Vendor x) { return p; };
            BiosSettingsService.PlatformFactory = delegate { return new DemoBiosPlatform(); };
            BiosSettingsService.BitLockerFactory = delegate { return new DemoBiosBitLocker(); };
            BiosSettingsService.DesiredSource = delegate { return Desired(p.Vendor); };
            BiosSettingsService.EnforceSource = delegate { return p.Vendor == Vendor.HP; };
            BiosSettingsService.PasswordFileSource = delegate { return null; };
        }
    }
}
