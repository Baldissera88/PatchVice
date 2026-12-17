namespace PatchVice
{
    using System;
    using System.Runtime.InteropServices;

    // The real rollback (Windows). One device instance only, never every device with the same hardware id.
    public sealed class RollbackDriverWindows : IRollbackDriver
    {
        public bool IsAdmin { get { return ProgramDataAcl.IsAdmin(); } }

        // Windows keeps no list we can ask cheaply; DiRollbackDriver itself says no when there is no backup.
        public bool HasDeviceManagerBackup(string deviceInstanceId) { return true; }

        public RollbackApiResult InstallPackage(string deviceInstanceId, string infPath, RollbackRecord record)
        {
            IntPtr set = IntPtr.Zero;
            DriverStoreNative.SP_DEVINFO_DATA data = new DriverStoreNative.SP_DEVINFO_DATA();
            bool listBuilt = false;
            try
            {
                if (!DriverStoreNative.OpenDevice(deviceInstanceId, out set, out data)) return RollbackApiResult.Fail("The device is not on this PC.");
                DriverStoreNative.SP_DEVINSTALL_PARAMS p = new DriverStoreNative.SP_DEVINSTALL_PARAMS();
                p.cbSize = (uint)Marshal.SizeOf(typeof(DriverStoreNative.SP_DEVINSTALL_PARAMS));
                if (!DriverStoreNative.SetupDiGetDeviceInstallParams(set, ref data, ref p)) return Fail("Windows would not give the install settings of the device");
                p.Flags |= DriverStoreNative.DI_ENUMSINGLEINF;
                p.FlagsEx |= DriverStoreNative.DI_FLAGSEX_ALLOWEXCLUDEDDRVS;
                p.DriverPath = infPath;
                if (!DriverStoreNative.SetupDiSetDeviceInstallParams(set, ref data, ref p)) return Fail("Windows would not take the driver file");
                if (!DriverStoreNative.SetupDiBuildDriverInfoList(set, ref data, DriverStoreNative.SPDIT_COMPATDRIVER)) return Fail("Windows could not read the driver file");
                listBuilt = true;
                DriverStoreNative.SP_DRVINFO_DATA node = new DriverStoreNative.SP_DRVINFO_DATA();
                bool found = false;
                for (uint i = 0; i < 512; i++)
                {
                    DriverStoreNative.SP_DRVINFO_DATA d = new DriverStoreNative.SP_DRVINFO_DATA();
                    d.cbSize = (uint)Marshal.SizeOf(typeof(DriverStoreNative.SP_DRVINFO_DATA));
                    if (!DriverStoreNative.SetupDiEnumDriverInfo(set, ref data, DriverStoreNative.SPDIT_COMPATDRIVER, i, ref d)) break;
                    if (DriverStoreRules.NodeMatches(record, d.DriverVersion, d.DriverDate)) { node = d; found = true; break; }
                }
                if (!found)
                {
                    RollbackApiResult nf = RollbackApiResult.Fail("The driver file has no driver of the earlier version for this device.");
                    nf.NodeNotFound = true;
                    return nf;
                }
                if (!DriverStoreNative.SetupDiSetSelectedDriver(set, ref data, ref node)) return Fail("Windows would not select the earlier driver");
                bool reboot;
                if (!DriverStoreNative.DiInstallDevice(IntPtr.Zero, set, ref data, ref node, 0, out reboot)) return Fail("Windows could not install the earlier driver");
                return RollbackApiResult.Success(reboot);
            }
            catch (Exception ex) { return RollbackApiResult.Fail("The rollback could not run: " + ex.Message); }
            finally
            {
                if (set != IntPtr.Zero)
                {
                    try { if (listBuilt) DriverStoreNative.SetupDiDestroyDriverInfoList(set, ref data, DriverStoreNative.SPDIT_COMPATDRIVER); } catch (Exception) { }
                    try { DriverStoreNative.SetupDiDestroyDeviceInfoList(set); } catch (Exception) { }
                }
            }
        }

        public RollbackApiResult DeviceManagerRollback(string deviceInstanceId)
        {
            IntPtr set = IntPtr.Zero;
            try
            {
                DriverStoreNative.SP_DEVINFO_DATA data;
                if (!DriverStoreNative.OpenDevice(deviceInstanceId, out set, out data)) return RollbackApiResult.Fail("The device is not on this PC.");
                bool reboot;
                if (!DriverStoreNative.DiRollbackDriver(set, ref data, IntPtr.Zero, 0, out reboot)) return Fail("Windows has no earlier driver to go back to for this device");
                return RollbackApiResult.Success(reboot);
            }
            catch (Exception ex) { return RollbackApiResult.Fail("The rollback could not run: " + ex.Message); }
            finally { if (set != IntPtr.Zero) { try { DriverStoreNative.SetupDiDestroyDeviceInfoList(set); } catch (Exception) { } } }
        }

        static RollbackApiResult Fail(string what)
        {
            int err = Marshal.GetLastWin32Error();
            RollbackApiResult r = RollbackApiResult.Fail(what + " (error " + err + ").");
            r.Win32Error = err;
            return r;
        }
    }
}
