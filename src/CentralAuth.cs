namespace PatchVice
{
    using System;

    // The Entra sign-in for the storage account of the central store. It is the same sign-in as for Intune (browser with
    // PKCE, or a code), with another permission, its own app (client ID) and its own saved entry.
    public static class CentralAuth
    {
        public const string Scope = "https://storage.azure.com/user_impersonation offline_access";
        // The saved sign-in is central-<tenant>.bin beside the account-<tenant>.bin files of the Intune sign-in.
        public const string StorePrefix = "central-";

        static readonly object Gate = new object();
        static Account current;

        // The signed-in storage account of this run, or null. The window that signs in sets it.
        public static Account Current
        {
            get { lock (Gate) return current; }
            set { lock (Gate) current = value; }
        }

        // The policy, then the store's own description, then the setting, then the client ID of the Intune sign-in.
        public static string ResolveClientId(string policy, string fromFile, string setting, string graph)
        {
            foreach (string id in new string[] { policy, fromFile, setting })
                if (Guids.IsGuid(id)) return Guids.Clean(id);
            return SignInConfig.ResolveClientId(graph, null);
        }

        // The same order for the tenant.
        public static string ResolveTenant(string policy, string fromFile, string setting, string graph)
        {
            foreach (string tenant in new string[] { policy, fromFile, setting })
            {
                string t = SignInConfig.NormalizeTenant(tenant);
                if (t != "organizations") return t;
            }
            return SignInConfig.NormalizeTenant(graph);
        }

        // known is the description of the store when it has been read, else null.
        public static string CurrentClientId(CentralDescription known)
        {
            known = known ?? Remembered(CentralSettingsKeys.CurrentStore());
            return ResolveClientId(Policy.CentralClientId, known == null ? null : known.ClientId,
                Settings.Get(CentralSettingsKeys.ClientId), SignInConfig.CurrentClientId());
        }

        public static string CurrentTenant(CentralDescription known)
        {
            known = known ?? Remembered(CentralSettingsKeys.CurrentStore());
            return ResolveTenant(Policy.CentralTenant, known == null ? null : known.TenantId,
                Settings.Get(CentralSettingsKeys.Tenant), SignInConfig.CurrentTenant());
        }

        // Keeps the app and tenant of a description that was read, for the next start. Only for the store it came from.
        public static void Remember(string store, CentralDescription d)
        {
            if (string.IsNullOrEmpty(store) || d == null) return;
            Settings.Set(CentralSettingsKeys.KnownStore, store);
            Settings.Set(CentralSettingsKeys.KnownClientId, d.ClientId);
            Settings.Set(CentralSettingsKeys.KnownTenant, d.TenantId);
        }

        static CentralDescription Remembered(string store)
        {
            if (string.IsNullOrEmpty(store) || !string.Equals(Settings.Get(CentralSettingsKeys.KnownStore), store, StringComparison.OrdinalIgnoreCase)) return null;
            CentralDescription d = new CentralDescription();
            d.ClientId = Settings.Get(CentralSettingsKeys.KnownClientId) ?? "";
            d.TenantId = Settings.Get(CentralSettingsKeys.KnownTenant) ?? "";
            return d;
        }

        public static AccountStore DefaultStore()
        {
            return AccountStore.Default().WithPrefix(StorePrefix);
        }

        // A new, signed-out account for the storage scope.
        public static Account NewAccount(CentralDescription known)
        {
            return NewAccount(new GraphTokenEndpoint(), DefaultStore(), CurrentClientId(known), CurrentTenant(known));
        }

        public static Account NewAccount(ITokenEndpoint endpoint, AccountStore store, string clientId, string tenant)
        {
            return new Account(endpoint, store, clientId, tenant, Scope);
        }

        // The signed-in account: the one of this run, else the saved sign-in. Null when the person has to sign in.
        public static Account Restore(CentralDescription known)
        {
            Account a = Current;
            if (a != null && a.SignedIn) return a;
            a = NewAccount(known);
            if (!a.TryRestore()) return null;
            Current = a;
            return a;
        }

        // 1.5 review: true when the Intune sign-in and the store sign-in are the same person in the same tenant. Only then do
        // the groups Graph gives say anything about what the store allows.
        public static bool SamePerson(string upnA, string tenantA, string upnB, string tenantB)
        {
            if (string.IsNullOrEmpty(upnA) || string.IsNullOrEmpty(upnB) || string.IsNullOrEmpty(tenantA) || string.IsNullOrEmpty(tenantB)) return false;
            return string.Equals(upnA.Trim(), upnB.Trim(), StringComparison.OrdinalIgnoreCase) && string.Equals(tenantA.Trim(), tenantB.Trim(), StringComparison.OrdinalIgnoreCase);
        }

        public static bool SamePerson(Account graph, Account store)
        {
            return graph != null && store != null && graph.SignedIn && store.SignedIn && SamePerson(graph.Upn, graph.TenantId, store.Upn, store.TenantId);
        }

        public const string OtherAccount = "Reading works. The sign-in to Intune is another account than the sign-in to the store, so your role cannot be looked up; changes are tried and the store decides. Sign in to both with the same account to see your role.";

        // The token source for AzureCentralStore: the signed-in account of this run.
        public static string Token()
        {
            Account a = Current;
            if (a == null || !a.SignedIn) throw new GraphException("You are not signed in to the central store. Sign in first.");
            return a.AccessToken();
        }

        // The text of a failed storage sign-in. The missing consent sentence of the shared code speaks of publishing apps.
        public static string ErrorText(Exception ex)
        {
            if (ex != null && ex.Message == SignInConfig.Explain(null, "AADSTS65001"))
                return "The tenant has not given this app access to Azure Storage. Ask an administrator to consent to it for the app \"" + CentralSetup.AppName + "\", or to set the policy CentralClientId to that app.";
            return ex == null ? "The sign-in failed." : GraphErrors.Sentence(ex);
        }
    }
}
