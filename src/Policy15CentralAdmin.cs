namespace PatchVice
{
    // Where the central store is, for the administrator's PC (PatchVice 1.5).
    //   HKLM\SOFTWARE\Policies\PatchVice    CentralStore (REG_SZ: folder or storage account address),
    //                                       CentralClientId (REG_SZ: GUID), CentralTenant (REG_SZ: tenant ID or domain)
    // Each has a setting of the same name in the local settings; a policy wins over the setting.
    public static partial class Policy
    {
        public const string CentralStoreName = "CentralStore";
        public const string CentralClientIdName = "CentralClientId";
        public const string CentralTenantName = "CentralTenant";

        public static string CentralStore { get { return Text(CentralStoreName); } }
        public static string CentralClientId { get { return Text(CentralClientIdName); } }
        public static string CentralTenant { get { return Text(CentralTenantName); } }
    }

    // The names of the local settings of the central store, and the store location in use.
    public static class CentralSettingsKeys
    {
        public const string Store = "CentralStore";
        public const string ClientId = "CentralClientId";
        public const string Tenant = "CentralTenant";
        // What PatchVice-central.json said last, so the next start can sign in with the same app. Kept with the store it came from.
        public const string KnownStore = "CentralKnownStore";
        public const string KnownClientId = "CentralKnownClientId";
        public const string KnownTenant = "CentralKnownTenant";

        public static string ResolveStore(string policy, string setting)
        {
            string p = (policy ?? "").Trim();
            if (p.Length > 0) return p;
            string s = (setting ?? "").Trim();
            return s.Length > 0 ? s : null;
        }

        // The store in use: the policy, else the setting, else null.
        public static string CurrentStore()
        {
            return ResolveStore(Policy.CentralStore, Settings.Get(Store));
        }
    }
}
