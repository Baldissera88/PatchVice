namespace PatchVice
{
    using System;

    // Policies of provisioning mode (PatchVice.exe /provision). Names are under HKLM\SOFTWARE\Policies\PatchVice.
    // A switch on the command line (/timeout, /maxsize) wins over the policy.
    public static partial class Policy
    {
        public const string ProvisionTimeoutName = "ProvisionTimeoutMinutes";
        public const string ProvisionMaxSizeName = "ProvisionMaxItemMB";
        public const int ProvisionTimeoutDefault = 30;
        public const int ProvisionMaxSizeDefault = 1024;

        // Time budget of one provisioning run in minutes: 1 to 720, default 30.
        public static int ProvisionTimeoutMinutes
        {
            get { return Number(ProvisionTimeoutName, ProvisionTimeoutDefault, 1, 720); }
        }

        // Largest single download of a provisioning run in MB: 1 to 102400, default 1024.
        public static int ProvisionMaxItemMb
        {
            get { return Number(ProvisionMaxSizeName, ProvisionMaxSizeDefault, 1, 102400); }
        }

        static int Number(string name, int fallback, int min, int max)
        {
            object v = Read(name);
            long n;
            if (v is int) n = (int)v;
            else if (v is uint) n = (uint)v;
            else if (v is long) n = (long)v;
            else return fallback;
            if (n < min || n > max) return fallback;
            return (int)n;
        }
    }
}
