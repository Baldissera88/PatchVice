namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // The storage sign-in: the order of client ID and tenant, its scope and its own saved entry.
    public static class CentralAuthTests
    {
        const string Tenant = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";
        const string P = "aaaaaaaa-0000-4000-8000-000000000001";
        const string F = "bbbbbbbb-0000-4000-8000-000000000002";
        const string S = "cccccccc-0000-4000-8000-000000000003";
        const string G = "dddddddd-0000-4000-8000-000000000004";

        sealed class FakeEndpoint : ITokenEndpoint
        {
            public readonly List<string> Calls = new List<string>();
            public Dictionary<string, object> Post(string url, string form)
            {
                Calls.Add(url + " " + form);
                string json = url.EndsWith("devicecode") ? "{\"device_code\":\"d\",\"user_code\":\"U\",\"interval\":1}"
                    : "{\"access_token\":\"storage-token\",\"refresh_token\":\"storage-refresh\",\"expires_in\":3600}";
                return Json.Parse(json) as Dictionary<string, object>;
            }
        }

        sealed class Plain : ISecretProtector
        {
            public byte[] Protect(byte[] d) { return d; }
            public byte[] Unprotect(byte[] d) { return d; }
        }

        public static void TestOrder()
        {
            T.Equal(P, CentralAuth.ResolveClientId(P, F, S, G), "policy first");
            T.Equal(F, CentralAuth.ResolveClientId("junk", F, S, G), "then the file");
            T.Equal(S, CentralAuth.ResolveClientId(null, "", S, G), "then the setting");
            T.Equal(G, CentralAuth.ResolveClientId(null, null, null, G), "then the Graph one");
            T.Equal(SignInConfig.DefaultClientId, CentralAuth.ResolveClientId(null, null, null, null), "the default");
            T.Equal("p.contoso.example", CentralAuth.ResolveTenant("p.contoso.example", "f.contoso.example", "s.contoso.example", "g.contoso.example"), "tenant: policy");
            T.Equal("f.contoso.example", CentralAuth.ResolveTenant(null, "f.contoso.example", "s.contoso.example", "g.contoso.example"), "tenant: file");
            T.Equal("s.contoso.example", CentralAuth.ResolveTenant("", "bad tenant!", "s.contoso.example", "g.contoso.example"), "tenant: setting");
            T.Equal("g.contoso.example", CentralAuth.ResolveTenant(null, null, null, "g.contoso.example"), "tenant: Graph");
            T.Equal("organizations", CentralAuth.ResolveTenant(null, null, null, null), "tenant: any");

            Func<string, object> saved = Policy.Source;
            try
            {
                CentralDescription d = new CentralDescription();
                d.ClientId = F;
                d.TenantId = Tenant;
                Policy.Source = delegate (string n) { return n == PolicyNames.GraphClientId ? G : null; };
                T.Equal(F, CentralAuth.CurrentClientId(d), "current: the file before the Graph policy");
                T.Equal(Tenant, CentralAuth.CurrentTenant(d), "current: tenant from the file");
                Policy.Source = delegate (string n) { return n == "CentralClientId" ? P : n == "CentralTenant" ? "p.contoso.example" : null; };
                T.Equal(P, CentralAuth.CurrentClientId(d), "current: policy");
                T.Equal("p.contoso.example", CentralAuth.CurrentTenant(d), "current: policy tenant");
            }
            finally { Policy.Source = saved; }
        }

        public static void TestSignIn()
        {
            string folder = Path.Combine(Path.GetTempPath(), "pv-auth-" + Guid.NewGuid().ToString("N"));
            try
            {
                AccountStore graph = new AccountStore(folder, new Plain());
                AccountStore central = graph.WithPrefix(CentralAuth.StorePrefix);
                graph.Save(Tenant, G, "alex@contoso.example", "graph-refresh");
                FakeEndpoint ep = new FakeEndpoint();
                Account a = CentralAuth.NewAccount(ep, central, P, Tenant);
                DeviceCode code = a.Start();
                a.Wait(code, null, delegate { return false; });
                a.SetStaySignedIn(true);
                string scope = "scope=" + Uri.EscapeDataString("https://storage.azure.com/user_impersonation offline_access");
                T.Check(ep.Calls[0].EndsWith(scope) && ep.Calls[0].Contains("client_id=" + P), "device code asks for storage");
                T.Equal("storage-token", a.AccessToken(), "token");
                string upn;
                T.Equal("storage-refresh", central.Load(Tenant, P, out upn), "saved in its own entry");
                T.Equal("graph-refresh", graph.Load(Tenant, G, out upn), "the Intune entry is untouched");
                T.Check(File.Exists(Path.Combine(folder, "central-" + Tenant + ".bin")), "file name");

                FakeEndpoint ep2 = new FakeEndpoint();
                Account b = CentralAuth.NewAccount(ep2, central, P, "organizations");
                T.Check(b.TryRestore(), "restored from its own entry");
                T.Check(ep2.Calls[0].Contains("grant_type=refresh_token") && ep2.Calls[0].EndsWith(scope), "renewed for storage");
                a.SignOut();
                T.Check(central.Load(Tenant, P, out upn) == null && graph.Load(Tenant, G, out upn) == "graph-refresh", "signing out leaves Intune signed in");
                T.Equal(Tenant, graph.LatestTenant(), "Intune finds its own");
                T.Check(central.LatestTenant() == null, "and the storage one is gone");

                Account old = new Account(new FakeEndpoint(), null, G, Tenant);
                FakeEndpoint ep3 = new FakeEndpoint();
                new Account(ep3, null, G, Tenant).Start();
                T.Check(old != null && ep3.Calls[0].Contains(Uri.EscapeDataString("https://graph.microsoft.com/")) && !ep3.Calls[0].Contains("storage.azure.com"), "the Intune sign-in keeps its scopes");

                BrowserSession s = CentralAuth.NewAccount(new FakeEndpoint(), null, P, Tenant).StartBrowser(null, false);
                T.Check(s.Url.Contains(Uri.EscapeDataString(CentralAuth.Scope)) && s.Url.Contains("code_challenge=") && !s.Url.Contains("nonce="), "browser sign-in for storage");
                s.Dispose();
            }
            finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
            string consent = SignInConfig.Explain("x", "AADSTS65001");
            T.Check(CentralAuth.ErrorText(new GraphException(consent)).Contains("Azure Storage"), "consent text for storage");
            T.Equal("The code expired. Start again.", CentralAuth.ErrorText(new GraphException("The code expired. Start again.")), "other texts stay");
        }
    }
}
