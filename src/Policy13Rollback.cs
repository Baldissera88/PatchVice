namespace PatchVice
{
    using System;

    // Policies of driver rollback (1.3).
    //   HKLM\SOFTWARE\Policies\PatchVice\Smart  AutoRollback        DWORD 1 = on (default off)
    //   HKLM\SOFTWARE\Policies\PatchVice        DriverBackup        DWORD 0 = off (default on)
    //   HKLM\SOFTWARE\Policies\PatchVice        DriverBackupMaxMB   DWORD, total size of all backups (default 2048, 64 to 20480)
    public static partial class Policy
    {
        public const string AutoRollbackName = "AutoRollback";
        public const string DriverBackupName = "DriverBackup";
        public const string DriverBackupMaxMBName = "DriverBackupMaxMB";
        public const int DriverBackupDefaultMB = 2048;
        public const int DriverBackupMinMB = 64;
        public const int DriverBackupMaxMBLimit = 20480;

        // When the health check holds an update for a broken device, roll that device back on its own. Default off.
        public static bool AutoRollback
        {
            get { return Truthy(SmartValue(AutoRollbackName)); }
        }

        // Keep a copy of the driver that is replaced (pnputil /export-driver). Default on.
        public static bool DriverBackup
        {
            get
            {
                object v = Read(DriverBackupName);
                if (v == null) return true;
                return Truthy(v);
            }
        }

        public static int DriverBackupMaxMB
        {
            get
            {
                object v = Read(DriverBackupMaxMBName);
                long n;
                if (v is int) n = (int)v;
                else if (v is uint) n = (uint)v;
                else if (v is long) n = (long)v;
                else return DriverBackupDefaultMB;
                if (n < DriverBackupMinMB) return DriverBackupMinMB;
                if (n > DriverBackupMaxMBLimit) return DriverBackupMaxMBLimit;
                return (int)n;
            }
        }

        static bool Truthy(object v)
        {
            if (v is int) return (int)v == 1;
            if (v is uint) return (uint)v == 1;
            if (v is long) return (long)v == 1;
            return false;
        }
    }
}
