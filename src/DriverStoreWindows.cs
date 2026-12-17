namespace PatchVice
{
    using System;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using System.Text;
    using System.Threading;

    // The real driver store (Windows). Reads with SetupAPI, copies with pnputil /export-driver.
    public sealed class DriverStoreWindows : IDriverStore
    {
        readonly IProcessRunner runner;
        readonly IInstallEnvironment env;
        readonly string storeRoot;

        public DriverStoreWindows(IProcessRunner runner, IInstallEnvironment env)
        {
            this.runner = runner ?? new PatchProcess();
            this.env = env ?? new WindowsInstallEnvironment();
            storeRoot = DriverStoreRules.StoreRoot();
        }

        public RollbackRecord CurrentDriverOf(string deviceInstanceId)
        {
            if (string.IsNullOrEmpty(deviceInstanceId)) return null;
            IntPtr set = IntPtr.Zero;
            try
            {
                DriverStoreNative.SP_DEVINFO_DATA data;
                if (!DriverStoreNative.OpenDevice(deviceInstanceId, out set, out data)) return null;
                RollbackRecord r = new RollbackRecord();
                r.DeviceInstanceId = deviceInstanceId;
                r.PublishedInf = DriverStoreNative.GetString(set, ref data, DriverStoreNative.DriverInfPath);
                r.MatchingDeviceId = DriverStoreNative.GetString(set, ref data, DriverStoreNative.MatchingDeviceId);
                r.Version = DriverStoreNative.GetString(set, ref data, DriverStoreNative.DriverVersion);
                r.Provider = DriverStoreNative.GetString(set, ref data, DriverStoreNative.DriverProvider);
                long? ft = DriverStoreNative.GetFileTime(set, ref data, DriverStoreNative.DriverDate);
                if (ft.HasValue) { try { r.Date = DateTime.FromFileTimeUtc(ft.Value).Date; } catch (Exception) { } }
                if (string.IsNullOrEmpty(r.PublishedInf) || string.IsNullOrEmpty(r.Version)) return null;
                string inf = StoreInfOf(r.PublishedInf);
                if (inf != null)
                {
                    r.StoreFolder = Path.GetDirectoryName(inf);
                    r.OriginalInf = Path.GetFileName(inf);
                }
                return r;
            }
            catch (Exception) { return null; }
            finally { if (set != IntPtr.Zero) DriverStoreNative.SetupDiDestroyDeviceInfoList(set); }
        }

        public string StoreFolderOf(string oemInf)
        {
            string inf = StoreInfOf(oemInf);
            return inf == null ? null : Path.GetDirectoryName(inf);
        }

        // The full path of the INF inside its store folder (SetupGetInfDriverStoreLocation), or null.
        string StoreInfOf(string oemInf)
        {
            try
            {
                if (!DriverStoreRules.IsBareInfName(oemInf)) return null;
                string win = Environment.GetEnvironmentVariable("SystemRoot");
                if (string.IsNullOrEmpty(win)) return null;
                string full = win.TrimEnd('\\') + "\\INF\\" + oemInf;
                StringBuilder sb = new StringBuilder(520);
                uint req;
                if (!DriverStoreNative.SetupGetInfDriverStoreLocation(full, IntPtr.Zero, null, sb, (uint)sb.Capacity, out req)) return null;
                return sb.ToString();
            }
            catch (Exception) { return null; }
        }

        public bool Exists(RollbackRecord record)
        {
            return ResolveInfPath(record) != null;
        }

        public string ResolveInfPath(RollbackRecord record)
        {
            return DriverStoreRules.ResolveInf(record, storeRoot);
        }

        public string Export(RollbackRecord record, string folder, long maxBytes, out string error)
        {
            error = null;
            try
            {
                if (record == null || !DriverStoreRules.IsOemName(record.PublishedInf)) { error = "This driver is not an installed package (no oem INF)."; return null; }
                string nowFolder = StoreFolderOf(record.PublishedInf);
                if (nowFolder == null || !DriverStoreRules.SameFolder(nowFolder, record.StoreFolder)) { error = "The driver package changed while it was copied."; return null; }
                long size = DriverStoreRules.FolderSize(record.StoreFolder);
                if (size > maxBytes) { error = "The driver is " + (size / (1024 * 1024)) + " MB, more than the backup limit."; return null; }
                string parent = Path.GetDirectoryName(folder);
                // A link (junction) made by a user before PatchVice would send the copy, and the access rules below, somewhere else.
                if (IsLink(parent) || IsLink(Path.GetDirectoryName(parent))) { error = parent + " is a link to another folder, so no backup was made."; return null; }
                Directory.CreateDirectory(parent);
                SecureFolder(parent);
                Directory.CreateDirectory(folder);
                string pnp = env.SystemTool("pnputil.exe");
                ProcessResult pr = runner.Run(pnp, "/export-driver " + record.PublishedInf + " \"" + folder + "\"", null, 120000, CancellationToken.None, null);
                if (!pr.Started) { error = "pnputil did not start: " + pr.Error; return null; }
                if (pr.TimedOut) { error = "pnputil took too long."; return null; }
                if (pr.ExitCode != 0) { error = "pnputil could not copy the driver (exit code " + pr.ExitCode + ")."; return null; }
                if (DriverBackupStore.FindInf(folder, record.OriginalInf) == null) { error = "The copy has no INF file."; return null; }
                return folder;
            }
            catch (Exception ex) { error = ex.Message; return null; }
        }

        static bool IsLink(string dir)
        {
            try { return !string.IsNullOrEmpty(dir) && Directory.Exists(dir) && (File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0; }
            catch (Exception) { return true; }
        }

        // SYSTEM and Administrators only (as the Cache folder), no inheritance. Windows administrators only.
        public static void SecureFolder(string dir)
        {
            try
            {
                if (Path.DirectorySeparatorChar != '\\' || !ProgramDataAcl.IsAdmin() || !Directory.Exists(dir)) return;
                DirectorySecurity ds = new DirectorySecurity();
                ds.SetAccessRuleProtection(true, false);
                InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
                ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
                Directory.SetAccessControl(dir, ds);
                DirectorySecurity o = new DirectorySecurity();
                o.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
                Directory.SetAccessControl(dir, o);
            }
            catch (Exception) { }
        }
    }
}
