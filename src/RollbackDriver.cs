namespace PatchVice
{
    using System;

    public sealed class RollbackApiResult
    {
        public bool Ok;
        public bool RestartNeeded;
        // No driver node of that INF fits the record (version and date): the caller may try the Device Manager backup.
        public bool NodeNotFound;
        public int Win32Error;
        public string Error;

        public static RollbackApiResult Success(bool restart)
        {
            RollbackApiResult r = new RollbackApiResult();
            r.Ok = true; r.RestartNeeded = restart;
            return r;
        }

        public static RollbackApiResult Fail(string error)
        {
            RollbackApiResult r = new RollbackApiResult();
            r.Error = error;
            return r;
        }
    }

    // The two Windows ways to put an older driver back on one device. Behind an interface for tests.
    public interface IRollbackDriver
    {
        bool IsAdmin { get; }
        // DiInstallDevice for exactly this device instance, with the driver node of infPath that matches the record.
        RollbackApiResult InstallPackage(string deviceInstanceId, string infPath, RollbackRecord record);
        // True when Device Manager's own one-step backup may exist for the device (the answer can be a guess: true).
        bool HasDeviceManagerBackup(string deviceInstanceId);
        // DiRollbackDriver: Device Manager's "Roll Back Driver".
        RollbackApiResult DeviceManagerRollback(string deviceInstanceId);
    }
}
