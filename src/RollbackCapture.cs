namespace PatchVice
{
    using System;
    using System.IO;

    // Notes the driver a device has now, just before PatchVice installs another one (see Installer.Capture).
    public interface IRollbackCapture
    {
        // Null when the update is not a driver of one device, or the device has no driver. Never throws.
        RollbackRecord Capture(UpdateFinding f);
    }

    public sealed class RollbackCapture : IRollbackCapture
    {
        readonly IDriverStore store;
        public Func<bool> BackupOn = delegate { return Policy.DriverBackup; };
        public Func<long> MaxBytes = delegate { return DriverBackupStore.MaxBytes(Policy.DriverBackupMaxMB); };
        public string BackupRoot = DriverBackupStore.Root;
        public Action<string> Log;

        public RollbackCapture(IDriverStore store)
        {
            this.store = store;
        }

        public static bool Applies(UpdateFinding f)
        {
            if (f == null || f.Update == null || f.MatchedDriver == null || string.IsNullOrEmpty(f.MatchedDriver.DeviceId)) return false;
            UpdateKind k = f.Update.Kind;
            // Firmware counts only when it comes as a driver package of a device (the finding matched an installed driver).
            return k == UpdateKind.Driver || k == UpdateKind.Dock || k == UpdateKind.Firmware;
        }

        public RollbackRecord Capture(UpdateFinding f)
        {
            try
            {
                if (store == null || !Applies(f)) return null;
                RollbackRecord r = store.CurrentDriverOf(f.MatchedDriver.DeviceId);
                if (r == null) return null;
                if (BackupOn != null && BackupOn() && !string.IsNullOrEmpty(r.StoreFolder) && DriverStoreRules.IsOemName(r.PublishedInf))
                {
                    long cap = MaxBytes();
                    string folder = DriverBackupStore.NewFolder(BackupRoot);
                    string err;
                    string made = store.Export(r, folder, cap, out err);
                    if (made != null)
                    {
                        r.BackupFolder = made;
                        DriverBackupStore.Prune(BackupRoot, cap, made);
                    }
                    else
                    {
                        TryDelete(folder);
                        if (Log != null) Log("No backup of the current driver was made: " + err);
                    }
                }
                return r;
            }
            catch (Exception) { return null; }
        }

        static void TryDelete(string folder)
        {
            try { if (Directory.Exists(folder)) Directory.Delete(folder, true); } catch (Exception) { }
        }
    }
}
