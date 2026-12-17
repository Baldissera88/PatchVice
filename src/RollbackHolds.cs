namespace PatchVice
{
    using System;

    // Keeps Smart updates from installing a rolled back update again: a local hold, the same one the health check writes.
    public interface IRollbackHolds
    {
        // Returns null when the hold was written, else the reason.
        string AddHold(string vendorName, string updateId);
    }

    public sealed class SmartStateHolds : IRollbackHolds
    {
        readonly string statePath;

        public SmartStateHolds(string statePath)
        {
            this.statePath = statePath;
        }

        public string AddHold(string vendorName, string updateId)
        {
            return RollbackHolds.Write(statePath, vendorName, updateId);
        }
    }

    public static class RollbackHolds
    {
        // The key as the Smart agent writes it into SmartState.LocalHolds: vendor:id (SmartKeys.Of).
        public static string KeyOf(string vendorName, string updateId)
        {
            return (vendorName ?? "") + ":" + (updateId ?? "");
        }

        // Adds the hold to the Smart state file (default SmartPaths.StateFile). Returns null when written, else the reason.
        public static string Write(string statePath, string vendorName, string updateId)
        {
            if (string.IsNullOrEmpty(updateId)) return "The update has no id, so no hold was written.";
            try
            {
                if (string.IsNullOrEmpty(statePath)) statePath = SmartPaths.StateFile;
                string warning;
                SmartState st = SmartStateStore.Load(statePath, out warning);
                string key = KeyOf(vendorName, updateId);
                foreach (string h in st.LocalHolds)
                    if (string.Equals(h, key, StringComparison.OrdinalIgnoreCase)) return null;
                st.LocalHolds.Add(key);
                string err = SmartStateStore.Save(statePath, st);
                return err == null ? null : "The hold could not be saved: " + err;
            }
            catch (Exception ex) { return "The hold could not be saved: " + ex.Message; }
        }
    }
}
