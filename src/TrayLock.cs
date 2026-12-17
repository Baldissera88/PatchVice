namespace PatchVice
{
    using System;

    // LockTray: on a managed PC the user cannot end the tray from its menu; the service starts it again anyway (see SvcTrayWatch).
    public static class TrayLockRules
    {
        public const string ManagedLine = "Managed by your organization";

        // The policy decides when it is set. When it is not set, the tray is locked when Smart updates are set by policy.
        public static bool IsLocked(bool? lockTrayPolicy, bool smartEnabledByPolicy)
        {
            if (lockTrayPolicy.HasValue) return lockTrayPolicy.Value;
            return smartEnabledByPolicy;
        }

        // Default on; only an explicit 0 turns the service's tray starting off.
        public static bool ServiceTrayOn(bool? serviceTrayPolicy)
        {
            return !serviceTrayPolicy.HasValue || serviceTrayPolicy.Value;
        }

        // The service starts and watches the tray only for a PC that wants one, and only when the policy has not switched it off.
        public static bool TrayWanted(bool serviceTray, bool smartEnabled, bool? lockTrayPolicy)
        {
            if (!serviceTray) return false;
            return smartEnabled || lockTrayPolicy == true;
        }

        // Smart updates are on, and an administrator's policy (not the local setting) made them so.
        public static bool SmartSetByPolicy()
        {
            try
            {
                SmartSettings s = SmartSettingsReader.Read();
                return s != null && s.FromPolicy && s.Enabled;
            }
            catch (Exception) { return false; }
        }

        public static bool SmartEnabled()
        {
            try
            {
                SmartSettings s = SmartSettingsReader.Read();
                return s != null && s.Enabled;
            }
            catch (Exception) { return false; }
        }

        // Whether the tray menu shows Exit, and whether it shows the "managed" line instead.
        public static bool ShowExit(bool locked) { return !locked; }
        public static bool ShowManagedLine(bool locked) { return locked; }
    }
}
