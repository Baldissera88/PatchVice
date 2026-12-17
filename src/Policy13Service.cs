namespace PatchVice
{
    using System;

    // 1.3 policies of the service and the tray. Both live under HKLM\SOFTWARE\Policies\PatchVice (and the same under HKCU; the machine wins).
    public static class PolicyNames13Service
    {
        // DWORD 1/0. Not set: on when Smart updates are set by policy, else off.
        public const string LockTray = "LockTray";
        // DWORD 1/0. Not set: on. 0 keeps the service from starting the tray.
        public const string ServiceTray = "ServiceTray";
    }

    public static partial class Policy
    {
        // 1 or 0 as the administrator set it; null when the policy is not set or holds something else.
        public static bool? FlagOrNull(string name)
        {
            object v = null;
            try { v = Source == null ? null : Source(name); }
            catch (Exception) { v = null; }
            long n;
            if (v is int) n = (int)v;
            else if (v is uint) n = (uint)v;
            else if (v is long) n = (long)v;
            else return null;
            if (n == 1) return true;
            if (n == 0) return false;
            return null;
        }

        // The LockTray policy as set, or null.
        public static bool? LockTrayPolicy { get { return FlagOrNull(PolicyNames13Service.LockTray); } }

        // The tray menu has no Exit. See TrayLockRules.
        public static bool LockTray
        {
            get { return TrayLockRules.IsLocked(LockTrayPolicy, TrayLockRules.SmartSetByPolicy()); }
        }

        // The service starts the tray in the sessions (default on).
        public static bool ServiceTray
        {
            get { return TrayLockRules.ServiceTrayOn(FlagOrNull(PolicyNames13Service.ServiceTray)); }
        }
    }
}
