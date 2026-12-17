namespace PatchVice
{
    using System;
    using System.Globalization;
    using System.Management;
    using Microsoft.Win32;

    // What the installer asks of this PC. Tests give a fake.
    public interface IInstallEnvironment
    {
        PowerState ReadPower();
        // Protection of the system drive; null when not known.
        bool? BitLockerOn();
        bool? RebootPending();
        // "C:".
        string SystemDrive { get; }
        string ComputerName { get; }
        DateTime Now { get; }
        // A bare Windows tool name to its full path (Sysnative for a 32-bit process); other names unchanged.
        string SystemTool(string exe);
        // Remember that a restart is needed (HKLM\SOFTWARE\PatchVice\RebootPending), until the PC has restarted.
        void MarkRebootPending(string reason);
        // When Windows started; null when not known.
        DateTime? LastBootTime();
    }

    public sealed class WindowsInstallEnvironment : IInstallEnvironment, IInstalledVersionReader
    {
        readonly WindowsInstalledVersions versions = new WindowsInstalledVersions();
        public string Read(UpdateFinding f) { return versions.Read(f); }

        public PowerState ReadPower() { return Power.Read(); }

        public bool? BitLockerOn()
        {
            string w;
            return BitLocker.ReadSystemDrive(out w);
        }

        public bool? RebootPending()
        {
            try { return Inventory.ReadRebootPending(BootStamp()); }
            catch (Exception) { return null; }
        }

        public string SystemDrive { get { return BitLocker.SystemDrive(); } }
        public string ComputerName { get { return Environment.MachineName; } }
        public DateTime Now { get { return DateTime.Now; } }
        public string SystemTool(string exe) { return PatchProcessRules.ResolveSystemTool(exe); }

        public DateTime? LastBootTime()
        {
            try
            {
                string raw = BootStamp();
                return string.IsNullOrEmpty(raw) ? (DateTime?)null : ManagementDateTimeConverter.ToDateTime(raw);
            }
            catch (Exception) { return null; }
        }

        static string BootStamp()
        {
            try
            {
                string r = null;
                using (ManagementObjectSearcher s = new ManagementObjectSearcher("SELECT LastBootUpTime FROM Win32_OperatingSystem"))
                using (ManagementObjectCollection c = s.Get())
                    foreach (ManagementBaseObject o in c)
                        using (o) r = o["LastBootUpTime"] as string;
                return r;
            }
            catch (Exception) { return null; }
        }

        public void MarkRebootPending(string reason)
        {
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hklm.CreateSubKey(InventoryRules.RebootMarkerKey))
                {
                    string boot = BootStamp();
                    if (boot != null) k.SetValue("Boot", boot, RegistryValueKind.String);
                    k.SetValue("Time", DateTime.Now.ToString("s", CultureInfo.InvariantCulture), RegistryValueKind.String);
                    k.SetValue("Reason", reason ?? "", RegistryValueKind.String);
                }
            }
            catch (Exception) { }
        }
    }
}
