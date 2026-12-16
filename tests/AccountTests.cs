namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The sign-in settings, the token store and the account, with a fake sign-in service and a fake protector.
    public static class AccountTests
    {
        const string Tenant = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";
        const string Tenant2 = "1a2b3c4d-5e6f-4a7b-8c9d-0e1f2a3b4c5d";
        const string Alex = "alex@example.onmicrosoft.com";

        sealed class FakeEndpoint : ITokenEndpoint
        {
            public readonly List<string> Calls = new List<string>();
            public readonly Queue<string> Answers = new Queue<string>();

            public Dictionary<string, object> Post(string url, string form)
            {
                Calls.Add(url + " " + form);
                return Json.Parse(Answers.Dequeue()) as Dictionary<string, object>;
            }
        }

        sealed class ThrowingEndpoint : ITokenEndpoint
        {
            public Dictionary<string, object> Post(string url, string form) { throw new GraphException("offline"); }
        }

        sealed class FakeProtector : ISecretProtector
        {
            public byte[] Protect(byte[] d) { byte[] r = (byte[])d.Clone(); for (int i = 0; i < r.Length; i++) r[i] ^= 0x5A; return r; }
            public byte[] Unprotect(byte[] d) { return Protect(d); }
        }

        public static void Run()
        {
            Config();
            Tenants();
            Claims();
            Flow();
            Latest();
        }

        static string Jwt(string json)
        {
            string p = Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return "e30." + p + ".sig";
        }

        static string TokenAnswer(string access, string refresh, string upn)
        {
            return "{\"access_token\":\"" + access + "\",\"refresh_token\":\"" + refresh + "\",\"expires_in\":3599,\"id_token\":\"" +
                Jwt("{\"preferred_username\":\"" + upn + "\",\"name\":\"Alex Example\",\"tid\":\"" + Tenant + "\"}") + "\"}";
        }

        static void Config()
        {
            T.Equal(SignInConfig.DefaultClientId, SignInConfig.ResolveClientId(null, null), "default client ID");
            T.Equal("14d82eec-204b-4c2f-b7e8-296a70dab67e", SignInConfig.DefaultClientId, "the default client is Microsoft Graph Command Line Tools");
            T.Equal("aaaaaaaa-0000-4000-8000-000000000001", SignInConfig.ResolveClientId("not a guid", "AAAAAAAA-0000-4000-8000-000000000001"), "settings client ID");
            T.Equal("bbbbbbbb-0000-4000-8000-000000000002", SignInConfig.ResolveClientId("{BBBBBBBB-0000-4000-8000-000000000002}", "AAAAAAAA-0000-4000-8000-000000000001"), "policy client ID wins");
            string scopes = SignInConfig.Scopes;
            T.Check(scopes.StartsWith("openid profile offline_access https://graph.microsoft.com/DeviceManagementApps.ReadWrite.All"), "scopes: " + scopes);
            T.Check(SignInConfig.Explain("x", "AADSTS65001: no consent").Contains("DeviceManagementApps.ReadWrite.All") && SignInConfig.Explain("x", "AADSTS65001").Contains("Intune role"), "consent text names the permission and the role");
            T.Check(SignInConfig.Explain("x", "something else") == null, "an unknown error has no text");
            T.Check(SignInConfig.Explain("x", "AADSTS7000218: client_assertion").Contains("public client"), "public client text");
            T.Check(SignInConfig.Authority(Tenant) == "https://login.microsoftonline.com/" + Tenant + "/oauth2/v2.0/", "tenant authority");
            T.Check(SignInConfig.Authority("not a tenant!").Contains("/organizations/"), "an unknown tenant uses organizations");

            Func<string, object> real = Policy.Source;
            try
            {
                Policy.Source = delegate (string n)
                {
                    if (n == PolicyNames.GraphClientId) return "CCCCCCCC-0000-4000-8000-000000000003";
                    if (n == PolicyNames.GraphTenant) return "example.onmicrosoft.com";
                    if (n == PolicyNames.DisableGraphSignIn) return 1;
                    return null;
                };
                T.Equal("cccccccc-0000-4000-8000-000000000003", SignInConfig.CurrentClientId(), "the policy client ID is used");
                T.Equal("example.onmicrosoft.com", SignInConfig.CurrentTenant(), "the policy tenant is used");
                T.Check(SignInConfig.Disabled, "DisableGraphSignIn is read");
                Policy.Source = delegate (string n) { return null; };
                T.Check(!SignInConfig.Disabled, "sign-in is not disabled by default");
            }
            finally { Policy.Source = real; }
        }

        static void Tenants()
        {
            T.Equal("organizations", SignInConfig.NormalizeTenant(null), "no tenant");
            T.Equal(Tenant, SignInConfig.NormalizeTenant("{" + Tenant.ToUpperInvariant() + "}"), "a tenant ID is cleaned");
            T.Equal("example.onmicrosoft.com", SignInConfig.NormalizeTenant(" Example.OnMicrosoft.com "), "a tenant domain is kept");
            T.Equal("organizations", SignInConfig.NormalizeTenant("example/../x"), "a path is not a tenant");
            T.Equal("organizations", SignInConfig.NormalizeTenant("example.com/oauth2"), "a slash is not a tenant");
            T.Equal("organizations", SignInConfig.NormalizeTenant("x@example.com"), "an at sign is not a tenant");
            T.Equal(Tenant, SignInConfig.ResolveTenant(Tenant, "example.onmicrosoft.com"), "the policy tenant wins");
            T.Equal("example.onmicrosoft.com", SignInConfig.ResolveTenant(null, "example.onmicrosoft.com"), "the setting is used without a policy");
            T.Equal("organizations", SignInConfig.ResolveTenant("bad value", null), "a bad policy and no setting: organizations");
            T.Check(Guids.IsGuid(Tenant) && Guids.IsGuid("{" + Tenant + "}") && !Guids.IsGuid("nope") && !Guids.IsGuid(null), "Guids.IsGuid");
        }

        static void Claims()
        {
            TokenClaims c = TokenClaims.Parse(Jwt("{\"upn\":\"" + Alex + "\",\"name\":\"Alex\",\"tid\":\"" + Tenant + "\",\"exp\":2000000000}"));
            T.Check(c.Upn == Alex && c.Name == "Alex" && c.TenantId == Tenant && c.ExpiresUtc.HasValue && c.ExpiresUtc.Value.Year == 2033, "claims");
            T.Check(TokenClaims.Parse("garbage").Upn == null && TokenClaims.Parse(null).Upn == null, "a bad token gives empty claims");
        }

        static void Flow()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-account-" + Guid.NewGuid().ToString("N"));
            try
            {
                AccountStore store = new AccountStore(dir, new FakeProtector());
                FakeEndpoint ep = new FakeEndpoint();
                Account a = new Account(ep, store, null, Tenant);
                ep.Answers.Enqueue("{\"device_code\":\"DC\",\"user_code\":\"ABCD1234\",\"verification_uri\":\"https://microsoft.com/devicelogin\",\"expires_in\":900,\"interval\":5,\"message\":\"m\"}");
                DeviceCode code = a.Start();
                T.Check(code.UserCode == "ABCD1234" && code.Interval == 5 && ep.Calls[0].Contains("/" + Tenant + "/oauth2/v2.0/devicecode") && ep.Calls[0].Contains("scope=openid"), "device code request: " + ep.Calls[0]);
                ep.Answers.Enqueue("{\"error\":\"authorization_pending\"}");
                ep.Answers.Enqueue("{\"error\":\"slow_down\"}");
                ep.Answers.Enqueue(TokenAnswer("AT1", "RT1", Alex));
                List<int> waits = new List<int>();
                a.Wait(code, null, delegate (int s) { waits.Add(s); return false; });
                T.Check(a.SignedIn && a.Upn == Alex && a.DisplayName == "Alex Example" && a.TenantId == Tenant, "signed in after the device code");
                T.Check(waits.Count == 3 && waits[2] == 10, "slow_down adds five seconds");
                T.Equal("AT1", a.AccessToken(), "the token is kept");
                T.Check(a.ExpiresUtc > DateTime.UtcNow.AddMinutes(50), "expiry");
                T.Check(!store.Exists(Tenant), "nothing is saved by default");

                a.SetStaySignedIn(true);
                string upn;
                T.Check(store.Exists(Tenant) && store.Load(Tenant, a.ClientId, out upn) == "RT1" && upn == Alex, "stay signed in saves the refresh token");
                T.Check(!File.ReadAllText(store.PathFor(Tenant)).Contains("RT1"), "the saved file is not plain text");
                T.Equal("account-" + Tenant + ".bin", Path.GetFileName(store.PathFor(Tenant)), "file name");
                T.Check(store.Load(Tenant, "cccccccc-0000-4000-8000-000000000003", out upn) == null, "the saved sign-in of another app is not used");

                // Silent sign-in at the next start.
                FakeEndpoint ep2 = new FakeEndpoint();
                Account b = new Account(ep2, store, null, Tenant);
                ep2.Answers.Enqueue(TokenAnswer("AT2", "RT2", Alex));
                T.Check(b.TryRestore() && b.AccessToken() == "AT2" && b.StaySignedIn && b.Upn == Alex, "restore from the saved sign-in");
                T.Check(ep2.Calls[0].Contains("grant_type=refresh_token") && ep2.Calls[0].Contains("refresh_token=RT1"), "restore uses the saved token");
                T.Equal("RT2", store.Load(Tenant, b.ClientId, out upn), "the new refresh token is saved");

                // A refusal removes the file, a network error does not.
                FakeEndpoint ep3 = new FakeEndpoint();
                Account c3 = new Account(ep3, store, null, Tenant);
                ep3.Answers.Enqueue("{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS70008\"}");
                T.Check(!c3.TrySilent(Tenant) && !store.Exists(Tenant) && !c3.SignedIn, "a refused refresh token is dropped");
                store.Save(Tenant, SignInConfig.DefaultClientId, Alex, "RT3");
                Account d = new Account(new ThrowingEndpoint(), store, null, Tenant);
                T.Check(!d.TrySilent(Tenant) && store.Exists(Tenant), "a network error keeps the saved token");

                // Renewal when the token is about to expire.
                FakeEndpoint ep4 = new FakeEndpoint();
                Account e = new Account(ep4, store, null, Tenant);
                ep4.Answers.Enqueue(TokenAnswer("AT-short", "RT4", Alex).Replace("3599", "60"));
                ep4.Answers.Enqueue(TokenAnswer("AT-new", "RT5", Alex));
                T.Check(e.TrySilent(Tenant), "silent sign-in for the renewal test");
                T.Check(e.AccessToken() == "AT-new" && ep4.Calls.Count == 2 && ep4.Calls[1].Contains("refresh_token=RT4"), "the token is renewed when it is near its end");

                // After a 401 the next call renews the token even when it has time left.
                ep4.Answers.Enqueue(TokenAnswer("AT-401", "RT6", Alex));
                e.ExpireAccessToken();
                T.Check(e.AccessToken() == "AT-401" && ep4.Calls.Count == 3, "ExpireAccessToken forces a renewal");

                // Sign out removes everything.
                e.SignOut();
                T.Check(!e.SignedIn && !store.Exists(Tenant), "sign out removes the saved file");
                bool threw = false;
                try { e.AccessToken(); } catch (GraphException) { threw = true; }
                T.Check(threw, "no token after sign out");

                // Declined and refused codes.
                FakeEndpoint ep5 = new FakeEndpoint();
                Account f = new Account(ep5, store, null, Tenant);
                ep5.Answers.Enqueue("{\"error\":\"authorization_declined\"}");
                threw = false;
                try { f.Wait(code, null, delegate (int s) { return false; }); } catch (GraphException ex) { threw = ex.Message.Contains("declined"); }
                T.Check(threw, "declined");
                ep5.Answers.Enqueue("{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS65001: no consent\"}");
                threw = false;
                try { f.Wait(code, null, delegate (int s) { return false; }); } catch (GraphException ex) { threw = ex.Message.Contains("consent"); }
                T.Check(threw, "the consent error is explained");

                // Cancel while waiting for the code.
                threw = false;
                try { f.Wait(code, null, delegate (int s) { return true; }); } catch (OperationCanceledException) { threw = true; }
                T.Check(threw, "cancel stops the wait for the code");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        static void Latest()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-account-" + Guid.NewGuid().ToString("N"));
            try
            {
                AccountStore store = new AccountStore(dir, new FakeProtector());
                T.Check(store.LatestTenant() == null, "no saved sign-in: no tenant");
                store.Save(Tenant, SignInConfig.DefaultClientId, Alex, "RT-A");
                File.SetLastWriteTimeUtc(store.PathFor(Tenant), DateTime.UtcNow.AddHours(-2));
                store.Save(Tenant2, SignInConfig.DefaultClientId, Alex, "RT-B");
                store.Save("organizations", SignInConfig.DefaultClientId, Alex, "RT-C");
                T.Equal(Tenant2, store.LatestTenant(), "the newest saved tenant is found, a name that is not a tenant ID is not");
                FakeEndpoint ep = new FakeEndpoint();
                Account a = new Account(ep, store, null, null);
                ep.Answers.Enqueue(TokenAnswer("AT", "RT-B2", Alex));
                T.Check(a.TryRestore() && ep.Calls[0].Contains("/" + Tenant2 + "/oauth2/v2.0/token") && ep.Calls[0].Contains("refresh_token=RT-B"), "TryRestore of an account without a tenant takes the newest saved one");
                Account none = new Account(new FakeEndpoint(), null, null, null);
                T.Check(!none.TryRestore(), "no store: nothing to restore");
            }
            finally
            {
                try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch (Exception) { }
            }
        }
    }
}
