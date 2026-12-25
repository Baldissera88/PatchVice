namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using Microsoft.Win32;

    // The real Windows side of provisioning mode.
    public sealed class WindowsProvisionSystem : IProvisionSystem
    {
        readonly WindowsInstallEnvironment env = new WindowsInstallEnvironment();

        public bool IsAdmin { get { return Wiring.IsAdmin; } }
        public string ProgramData { get { return Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData); } }
        public DateTime Now { get { return DateTime.Now; } }
        public DateTime? LastBoot { get { return env.LastBootTime(); } }
        public bool? RebootPending { get { return env.RebootPending(); } }
        public bool DirectoryExists(string path) { return Directory.Exists(path); }
        public bool FileExists(string path) { return File.Exists(path); }

        // Always the 64-bit registry, also when this process is 32-bit.
        static RegistryKey Open(string subKey, bool write)
        {
            RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            RegistryKey k = write ? hklm.CreateSubKey(subKey) : hklm.OpenSubKey(subKey);
            if (k == null) hklm.Dispose();
            return k;
        }

        public object HklmValue(string subKey, string name)
        {
            using (RegistryKey k = Open(subKey, false)) return k == null ? null : k.GetValue(name);
        }

        public bool HklmKeyExists(string subKey)
        {
            using (RegistryKey k = Open(subKey, false)) return k != null;
        }

        public string[] HklmSubKeys(string subKey)
        {
            using (RegistryKey k = Open(subKey, false)) return k == null ? new string[0] : k.GetSubKeyNames();
        }

        public void WriteRecord(Dictionary<string, object> values)
        {
            using (RegistryKey k = Open(ProvisionRecord.KeyPath, true))
            {
                foreach (KeyValuePair<string, object> p in values)
                {
                    if (p.Value is int) k.SetValue(p.Key, (int)p.Value, RegistryValueKind.DWord);
                    else k.SetValue(p.Key, Convert.ToString(p.Value), RegistryValueKind.String);
                }
            }
        }

        public void CopyFile(string from, string to) { File.Copy(from, to, true); }
    }

    // Microsoft.SMS.TSEnvironment by late binding (no reference to the Configuration Manager library).
    public sealed class ComTsEnvironment : ITsEnvironment
    {
        readonly object com;

        ComTsEnvironment(object com) { this.com = com; }

        // Null when this process is not part of a task sequence.
        public static ComTsEnvironment TryCreate()
        {
            try
            {
                Type t = Type.GetTypeFromProgID("Microsoft.SMS.TSEnvironment");
                if (t == null) return null;
                object o = Activator.CreateInstance(t);
                return o == null ? null : new ComTsEnvironment(o);
            }
            catch (Exception) { return null; }
        }

        public string Get(string name)
        {
            object v = com.GetType().InvokeMember("Value", BindingFlags.GetProperty, null, com, new object[] { name });
            return v == null ? null : Convert.ToString(v);
        }

        public void Set(string name, string value)
        {
            com.GetType().InvokeMember("Value", BindingFlags.SetProperty, null, com, new object[] { name, value });
        }
    }

    // The door from Cli.Run: PatchVice.exe /provision ...
    public static class ProvisionCli
    {
        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            string a = (args[0] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant();
            return a == "provision";
        }

        public static int Run(string[] args, CliDeps cli, Action<string> say)
        {
            ProvisionDeps d = new ProvisionDeps();
            d.Sys = new WindowsProvisionSystem();
            d.Ts = ComTsEnvironment.TryCreate();
            d.Cli = cli;
            d.Say = say;
            d.Version = cli.Version;
            d.DefaultTimeoutMinutes = Policy.ProvisionTimeoutMinutes;
            d.DefaultMaxSizeMb = Policy.ProvisionMaxItemMb;
            d.NetworkUp = System.Net.NetworkInformation.NetworkInterface.GetIsNetworkAvailable;
            d.Sleep = System.Threading.Thread.Sleep;
            d.Installer = delegate { return new InstallerProvisionInstaller(cli.Installer()); };
            d.BiosEnforce = delegate (DeviceInfo device, Action<string> line)
            {
                BiosApplyOutcome o = BiosSettingsService.EnforceBeforeRestart(device != null ? device.Vendor : Vendor.Unknown, System.Threading.CancellationToken.None, line);
                return o == null ? null : o.Text;
            };
            d.Options = delegate (DeviceInfo device, ICatalogSource source)
            {
                InstallOptions o = Wiring.NewInstallOptions(device, source);
                // No restarts from vendor installers while Windows is being set up; PatchVice asks the caller to restart instead.
                o.BlockVendorRestarts = true;
                o.SuspendBitLocker = true;
                o.AllowBiosOnBattery = false;
                if (cli.PrepFor != null) o.Prep = cli.PrepFor(device);
                else if (cli.Prep != null) o.Prep = cli.Prep;
                return o;
            };
            return ProvisionRun.Run(args, d);
        }
    }
}
