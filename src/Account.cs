namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    public sealed class DeviceCode
    {
        public string Code;
        public string UserCode;
        public string VerificationUri;
        public string Message;
        public int Interval = 5;
        public int ExpiresIn = 900;
    }

    // The sign-in service (login.microsoftonline.com). Tests replace it, the app uses GraphTokenEndpoint in Graph.cs.
    public interface ITokenEndpoint
    {
        Dictionary<string, object> Post(string url, string form);
    }

    // Protects the saved refresh token. The app uses DPAPI for the current user, tests use a fake.
    public interface ISecretProtector
    {
        byte[] Protect(byte[] data);
        byte[] Unprotect(byte[] data);
    }

    public sealed class DpapiProtector : ISecretProtector
    {
        static readonly byte[] Entropy = Encoding.UTF8.GetBytes("PatchVice account v1");

        public byte[] Protect(byte[] data)
        {
            return ProtectedData.Protect(data, Entropy, DataProtectionScope.CurrentUser);
        }

        public byte[] Unprotect(byte[] data)
        {
            return ProtectedData.Unprotect(data, Entropy, DataProtectionScope.CurrentUser);
        }
    }

    // The claims PatchVice reads from the id_token or access token. The token is not validated here: it comes
    // straight from the sign-in service over TLS, and the service checks it again on every call.
    public sealed class TokenClaims
    {
        public string Upn;
        public string Name;
        public string TenantId;
        public string ObjectId;
        public string Nonce;
        public DateTime? ExpiresUtc;

        public static TokenClaims Parse(string jwt)
        {
            TokenClaims c = new TokenClaims();
            try
            {
                string[] parts = (jwt ?? "").Split('.');
                if (parts.Length < 2) return c;
                string p = parts[1].Replace('-', '+').Replace('_', '/');
                while (p.Length % 4 != 0) p += "=";
                Dictionary<string, object> d = Json.Parse(Encoding.UTF8.GetString(Convert.FromBase64String(p))) as Dictionary<string, object>;
                if (d == null) return c;
                c.Upn = Str(d, "preferred_username") ?? Str(d, "upn") ?? Str(d, "unique_name") ?? Str(d, "email");
                c.Name = Str(d, "name");
                c.TenantId = Str(d, "tid");
                c.ObjectId = Str(d, "oid");
                c.Nonce = Str(d, "nonce");
                long? exp = Json.Long(Json.Get(d, "exp"));
                if (exp.HasValue) c.ExpiresUtc = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddSeconds(exp.Value);
            }
            catch (Exception) { }
            return c;
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            object v = Json.Get(d, key);
            return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // The sign-in settings that do not depend on the network.
    public static class SignInConfig
    {
        // Microsoft Graph Command Line Tools, the app Microsoft Graph PowerShell signs in with.
        public const string DefaultClientId = "14d82eec-204b-4c2f-b7e8-296a70dab67e";

        public const string AppsPermission = "DeviceManagementApps.ReadWrite.All";
        public const string GroupsPermission = "GroupMember.Read.All";
        // The administrator pages: Fleet reads devices, driver approvals change Windows Update for Business driver profiles.
        public const string DevicesPermission = "DeviceManagementManagedDevices.Read.All";
        public const string ConfigurationPermission = "DeviceManagementConfiguration.ReadWrite.All";
        public const string AdminPermissionsKey = "AdminPermissions";

        // Settings (Fleet page): ask for the two permissions of the Fleet page at sign-in. On by default.
        public static bool AdminWanted
        {
            get { return Settings.GetBool(AdminPermissionsKey, true); }
        }

        static readonly Regex RxDomain = new Regex(@"^[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?(\.[A-Za-z0-9]([A-Za-z0-9-]*[A-Za-z0-9])?)+$", RegexOptions.Compiled);

        // Settings > Sign in > Look up groups. Takes effect at the next sign-in.
        public static bool GroupsWanted
        {
            get { return Settings.GetBool(PrefKeys.LookUpGroups, false); }
        }

        // The scopes of one sign-in: the account, a refresh token and the permission to create and assign apps.
        public static string Scopes
        {
            get
            {
                StringBuilder b = new StringBuilder("openid profile offline_access https://graph.microsoft.com/" + AppsPermission);
                if (AdminWanted) b.Append(" https://graph.microsoft.com/" + DevicesPermission + " https://graph.microsoft.com/" + ConfigurationPermission);
                if (GroupsWanted) b.Append(" https://graph.microsoft.com/" + GroupsPermission);
                return b.ToString();
            }
        }

        // The policy GraphClientId first, then the one in Settings, then the Microsoft Graph Command Line Tools app.
        public static string ResolveClientId(string policy, string settings)
        {
            if (Guids.IsGuid(policy)) return Guids.Clean(policy);
            if (Guids.IsGuid(settings)) return Guids.Clean(settings);
            return DefaultClientId;
        }

        public static string CurrentClientId()
        {
            return ResolveClientId(Policy.Text(PolicyNames.GraphClientId), Settings.Get(PrefKeys.GraphClientId));
        }

        // A tenant ID, a tenant domain, or "organizations".
        public static string NormalizeTenant(string tenant)
        {
            string t = (tenant ?? "").Trim();
            if (Guids.IsGuid(t)) return Guids.Clean(t);
            if (t.Length <= 253 && RxDomain.IsMatch(t)) return t.ToLowerInvariant();
            return "organizations";
        }

        // The policy GraphTenant first, then the one in Settings, then "organizations".
        public static string ResolveTenant(string policy, string settings)
        {
            string p = NormalizeTenant(policy);
            if (p != "organizations") return p;
            return NormalizeTenant(settings);
        }

        public static string CurrentTenant()
        {
            return ResolveTenant(Policy.Text(PolicyNames.GraphTenant), Settings.Get(PrefKeys.GraphTenant));
        }

        // Browser or DeviceCode. The user's choice; the browser by default.
        public static string CurrentMethod()
        {
            return SignInMethods.Resolve(null, Settings.Get(PrefKeys.SignInMethod));
        }

        // Policy DisableGraphSignIn: no sign-in, Publish to Intune is hidden.
        public static bool Disabled
        {
            get { return Policy.IsOn(PolicyNames.DisableGraphSignIn); }
        }

        // A new, signed-out account with the client ID and tenant of the policy and Settings.
        public static Account NewAccount()
        {
            return new Account(new GraphTokenEndpoint(), AccountStore.Default(), CurrentClientId(), CurrentTenant());
        }

        public static string Authority(string tenant)
        {
            return "https://login.microsoftonline.com/" + NormalizeTenant(tenant) + "/oauth2/v2.0/";
        }

        // Says what a refusal from the sign-in service means, or null for an error without a known cause.
        public static string Explain(string error, string description)
        {
            string d = description ?? "";
            if (Has(d, "AADSTS50011"))
                return "The app has no redirect address http://localhost. Add it under Mobile and desktop applications in the app registration, or sign in with a code.";
            if (Has(d, "AADSTS700016"))
                return "The app (client ID) was not found in this tenant. Check the client ID in Settings, or ask an administrator.";
            if (Has(d, "AADSTS65001") || Has(d, "AADSTS65002") || Has(d, "AADSTS90094"))
                return "The tenant has not given this app permission to publish apps. Ask an administrator: a Global Administrator or Intune Administrator has to consent to " + AppsPermission + " (and, for the Fleet page, " + DevicesPermission + " and " + ConfigurationPermission + ") for the app, or use your own app registration in Settings. Your account also needs an Intune role that can create and assign apps.";
            if (Has(d, "AADSTS53003") || Has(d, "AADSTS530003"))
                return "A Conditional Access policy blocked the sign-in from this device.";
            if (Has(d, "AADSTS7000218"))
                return "The app needs public client flows turned on (Allow public client flows) for the device code sign-in.";
            if (Has(d, "AADSTS50076") || Has(d, "AADSTS50079"))
                return "The sign-in needs multi-factor authentication. Sign in again and finish it in the browser.";
            return null;
        }

        static bool Has(string text, string code)
        {
            return text.IndexOf(code, StringComparison.Ordinal) >= 0;
        }
    }

    // A saved sign-in for Stay signed in: the refresh token, encrypted for this Windows user.
    public sealed class AccountStore
    {
        static readonly Regex RxClean = new Regex("[^0-9A-Za-z.-]", RegexOptions.Compiled);
        readonly string folder;
        readonly ISecretProtector protector;

        // 1.5 (D1): the first part of the file names; another sign-in keeps its own entries.
        string prefix = "account-";

        public AccountStore(string folder, ISecretProtector protector)
        {
            this.folder = folder;
            this.protector = protector;
        }

        // 1.5 (D1): the same folder and protection, with file names that start with another word.
        public AccountStore WithPrefix(string filePrefix)
        {
            AccountStore s = new AccountStore(folder, protector);
            s.prefix = RxClean.Replace(filePrefix, "");
            return s;
        }

        // %LOCALAPPDATA%\PatchVice\Accounts, protected with DPAPI for the current user.
        public static AccountStore Default()
        {
            string local = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
            return new AccountStore(Path.Combine(Path.Combine(local, "PatchVice"), "Accounts"), new DpapiProtector());
        }

        public string PathFor(string tenant)
        {
            string t = string.IsNullOrEmpty(tenant) ? "default" : RxClean.Replace(tenant, "");
            return Path.Combine(folder, prefix + t + ".bin");
        }

        public bool Exists(string tenant)
        {
            return File.Exists(PathFor(tenant));
        }

        public void Save(string tenant, string clientId, string upn, string refreshToken)
        {
            string text = "v1\n" + (clientId ?? "") + "\n" + (upn ?? "") + "\n" + refreshToken;
            SafeIo.WriteAtomic(PathFor(tenant), protector.Protect(Encoding.UTF8.GetBytes(text)));
        }

        // The saved sign-in, or null when there is none, it is for another app, or it cannot be decrypted
        // (another user or another PC). A file that cannot be used is left alone.
        public string Load(string tenant, string clientId, out string upn)
        {
            upn = null;
            try
            {
                string path = PathFor(tenant);
                if (!File.Exists(path)) return null;
                string[] l = Encoding.UTF8.GetString(protector.Unprotect(SafeIo.ReadLimited(path, SafeIo.MaxSmallFile))).Split(new char[] { '\n' }, 4);
                if (l.Length < 4 || l[0] != "v1") return null;
                if (!string.Equals(l[1], clientId, StringComparison.OrdinalIgnoreCase)) return null;
                upn = l[2].Length == 0 ? null : l[2];
                return l[3].Length == 0 ? null : l[3];
            }
            catch (Exception) { return null; }
        }

        public void Delete(string tenant)
        {
            try { File.Delete(PathFor(tenant)); } catch (Exception) { }
        }

        // The tenant ID of the saved sign-in that was written last, or null when there is none.
        public string LatestTenant()
        {
            try
            {
                if (!Directory.Exists(folder)) return null;
                string best = null;
                DateTime bestTime = DateTime.MinValue;
                foreach (string f in Directory.GetFiles(folder, prefix + "*.bin"))
                {
                    string name = Path.GetFileNameWithoutExtension(f).Substring(prefix.Length);
                    if (!Guids.IsGuid(name)) continue;
                    DateTime t = File.GetLastWriteTimeUtc(f);
                    if (best == null || t > bestTime) { best = name; bestTime = t; }
                }
                return best;
            }
            catch (Exception) { return null; }
        }
    }

    // The Entra sign-in of this run. Tokens stay in memory. With Stay signed in, the refresh token is also saved
    // encrypted for this Windows user. Safe to call from several threads.
    public sealed class Account
    {
        static readonly object Gate = new object();
        static Account current;

        readonly ITokenEndpoint endpoint;
        readonly AccountStore store;
        readonly object sync = new object();
        readonly object refreshLock = new object();
        string access, refresh;
        DateTime expires;
        bool stay;

        // 1.5 (D1): the scopes of this sign-in when it is not the Intune one; null follows the settings, as before.
        readonly string fixedScopes;

        string Scopes
        {
            get { return fixedScopes ?? SignInConfig.Scopes; }
        }

        public readonly string ClientId;
        // The tenant the sign-in was asked for: a tenant ID, a domain, or "organizations".
        public readonly string Tenant;
        public string Upn { get; private set; }
        public string DisplayName { get; private set; }
        // The tenant of the signed-in account, from the token.
        public string TenantId { get; private set; }

        public Account(ITokenEndpoint endpoint, AccountStore store, string clientId, string tenant)
        {
            this.endpoint = endpoint;
            this.store = store;
            ClientId = SignInConfig.ResolveClientId(clientId, null);
            Tenant = SignInConfig.NormalizeTenant(tenant);
        }

        // 1.5 (D1): a sign-in for another service, such as Azure Storage.
        public Account(ITokenEndpoint endpoint, AccountStore store, string clientId, string tenant, string scopes)
            : this(endpoint, store, clientId, tenant)
        {
            fixedScopes = scopes;
        }

        // The account of this run, set by the window after it signed in, or null.
        public static Account Current
        {
            get { lock (Gate) return current; }
            set { lock (Gate) current = value; }
        }

        public bool SignedIn
        {
            get { lock (sync) return access != null || refresh != null; }
        }

        // When the access token runs out, UTC. It is renewed on its own while a refresh token is there.
        public DateTime ExpiresUtc
        {
            get { lock (sync) return expires; }
        }

        public bool StaySignedIn
        {
            get { lock (sync) return stay; }
        }

        // Turning it on saves the refresh token now; turning it off deletes the file.
        public void SetStaySignedIn(bool on)
        {
            lock (sync)
            {
                stay = on;
                if (!on) { if (store != null) store.Delete(TenantId ?? Tenant); }
                else SaveLocked();
            }
        }

        string Authority
        {
            get { return SignInConfig.Authority(Tenant); }
        }

        public DeviceCode Start()
        {
            Dictionary<string, object> r = endpoint.Post(Authority + "devicecode", "client_id=" + Uri.EscapeDataString(ClientId) + "&scope=" + Uri.EscapeDataString(Scopes));
            string err = Str(r, "error_description") ?? Str(r, "error");
            if (err != null) throw new GraphException(SignInConfig.Explain(Str(r, "error"), err) ?? err);
            DeviceCode d = new DeviceCode();
            d.Code = Str(r, "device_code");
            d.UserCode = Str(r, "user_code");
            d.VerificationUri = Str(r, "verification_uri") ?? "https://microsoft.com/devicelogin";
            d.Message = Str(r, "message");
            long? i = Json.Long(Json.Get(r, "interval"));
            long? e = Json.Long(Json.Get(r, "expires_in"));
            if (i.HasValue && i.Value > 0) d.Interval = (int)i.Value;
            if (e.HasValue && e.Value > 0) d.ExpiresIn = (int)e.Value;
            if (string.IsNullOrEmpty(d.Code) || string.IsNullOrEmpty(d.UserCode)) throw new GraphException("The sign-in service did not return a code.");
            return d;
        }

        // Waits until the person has signed in.
        public void Wait(DeviceCode d, WaitHandle cancel)
        {
            Wait(d, cancel, null);
        }

        // pause is how long to wait between polls (true = cancelled); tests pass a short one.
        public void Wait(DeviceCode d, WaitHandle cancel, Func<int, bool> pause)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(d.ExpiresIn);
            int interval = d.Interval;
            while (DateTime.UtcNow < until)
            {
                bool cancelled = pause != null ? pause(interval) : cancel != null && cancel.WaitOne(TimeSpan.FromSeconds(interval));
                if (cancelled) throw new OperationCanceledException();
                Dictionary<string, object> r = endpoint.Post(Authority + "token",
                    "grant_type=urn%3Aietf%3Aparams%3Aoauth%3Agrant-type%3Adevice_code&client_id=" + Uri.EscapeDataString(ClientId) + "&device_code=" + Uri.EscapeDataString(d.Code));
                if (Take(r)) return;
                string err = Str(r, "error");
                if (err == "authorization_pending") continue;
                if (err == "slow_down") { interval += 5; continue; }
                if (err == "expired_token") throw new GraphException("The code expired. Start again.");
                string known = SignInConfig.Explain(err, Str(r, "error_description"));
                if (known != null) throw new GraphException(known);
                if (err == "authorization_declined" || err == "access_denied") throw new GraphException("The sign-in was declined.");
                throw new GraphException(Str(r, "error_description") ?? err ?? "The sign-in failed.");
            }
            throw new GraphException("The code expired. Start again.");
        }

        // Opens the loopback listener and builds the address for the browser. The caller opens Url and then calls
        // WaitBrowser. loginHint is a user name that is already known, or null. Throws SignInFallbackException when
        // the listener cannot be opened.
        public BrowserSession StartBrowser(string loginHint, bool selectAccount)
        {
            BrowserSession s = new BrowserSession();
            try
            {
                s.Listener = new LoopbackListener("PatchVice");
            }
            catch (Exception ex)
            {
                throw new SignInFallbackException("PatchVice could not listen on this PC for the browser (" + ex.Message + ").");
            }
            s.RedirectUri = s.Listener.RedirectUri;
            s.Verifier = Pkce.NewVerifier();
            s.State = Pkce.Random(32);
            string scopes = Scopes;
            s.Nonce = scopes.StartsWith("openid ", StringComparison.Ordinal) ? Pkce.Random(32) : null;
            s.Url = BrowserAuth.AuthorizeUrl(Tenant, ClientId, s.RedirectUri, scopes, s.State, s.Nonce, Pkce.Challenge(s.Verifier), loginHint, selectAccount);
            return s;
        }

        // Waits until the browser comes back, then trades the code for the tokens. The listener is closed on the way out.
        // Throws OperationCanceledException on cancel and GraphException with plain words on any other end.
        public void WaitBrowser(BrowserSession s, WaitHandle cancel, int timeoutSeconds)
        {
            BrowserReply r;
            try { r = s.Listener.Wait(s.State, cancel, timeoutSeconds); }
            catch (TimeoutException)
            {
                throw new GraphException("No answer came from the browser. If the page there shows AADSTS50011, the app needs the redirect address http://localhost; otherwise try again or sign in with a code.");
            }
            finally { s.Dispose(); }
            if (r.Kind == BrowserReplyKind.StateMismatch) throw new GraphException("The answer did not belong to this sign-in. Start again.");
            if (r.Kind == BrowserReplyKind.Error) throw new GraphException(BrowserAuth.ErrorText(r.Error, r.Description));
            Redeem(r.Code, s);
        }

        // Trades the code for the tokens. The code and the verifier are not kept or written anywhere.
        void Redeem(string code, BrowserSession s)
        {
            Dictionary<string, object> t = endpoint.Post(Authority + "token",
                "grant_type=authorization_code&client_id=" + Uri.EscapeDataString(ClientId) + "&code=" + Uri.EscapeDataString(code) +
                "&redirect_uri=" + Uri.EscapeDataString(s.RedirectUri) + "&code_verifier=" + Uri.EscapeDataString(s.Verifier) +
                "&scope=" + Uri.EscapeDataString(Scopes));
            if (!Take(t, s.Nonce))
            {
                string err = Str(t, "error");
                string desc = Str(t, "error_description");
                throw new GraphException(SignInConfig.Explain(err, desc) ?? (err == "access_denied" ? "The sign-in was declined." : null) ?? BrowserAuth.ErrorText(err, desc));
            }
        }

        // Signs in without the person, from the saved refresh token of the last tenant used (or of the tenant that was asked
        // for, when it is a tenant ID). False when none is saved or it no longer works.
        public bool TryRestore()
        {
            string t = Guids.IsGuid(Tenant) ? Tenant : (store == null ? null : store.LatestTenant());
            return t != null && TrySilent(t);
        }

        // Signs in without the person, from the saved refresh token. False when none is saved or it no longer works,
        // and then the saved file is removed so that it is not tried again.
        public bool TrySilent(string tenantId)
        {
            if (store == null || !Guids.IsGuid(tenantId)) return false;
            string upn;
            string saved = store.Load(tenantId, ClientId, out upn);
            if (saved == null) return false;
            lock (sync)
            {
                refresh = saved;
                Upn = upn;
                TenantId = tenantId.Trim().Trim('{', '}');
                stay = true;
            }
            try
            {
                Dictionary<string, object> r = endpoint.Post(SignInConfig.Authority(tenantId) + "token", RefreshForm(saved));
                if (Take(r)) return true;
                string err = Str(r, "error");
                // Only a refusal removes the file. A network error leaves it for the next start.
                if (err == "invalid_grant" || err == "interaction_required" || err == "invalid_client") store.Delete(tenantId);
            }
            catch (Exception) { }
            lock (sync)
            {
                refresh = null;
                access = null;
                stay = false;
            }
            return false;
        }

        string RefreshForm(string token)
        {
            return "grant_type=refresh_token&client_id=" + Uri.EscapeDataString(ClientId) + "&refresh_token=" + Uri.EscapeDataString(token) + "&scope=" + Uri.EscapeDataString(Scopes);
        }

        // The access token, renewed with the refresh token when it has five minutes or less left.
        public string AccessToken()
        {
            lock (sync)
            {
                if (access != null && DateTime.UtcNow.AddMinutes(5) < expires) return access;
                if (refresh == null)
                {
                    if (access != null) return access;
                    throw new GraphException("Not signed in.");
                }
            }
            // One renewal at a time: a second thread waits and then uses the new token, so the refresh token is not rotated twice.
            lock (refreshLock)
            {
                string rt;
                lock (sync)
                {
                    if (access != null && DateTime.UtcNow.AddMinutes(5) < expires) return access;
                    rt = refresh;
                    if (rt == null)
                    {
                        if (access != null) return access;
                        throw new GraphException("Not signed in.");
                    }
                }
                Dictionary<string, object> r = endpoint.Post(Authority + "token", RefreshForm(rt));
                if (!Take(r))
                {
                    string err = Str(r, "error");
                    if (err == "invalid_grant" || err == "interaction_required")
                    {
                        SignOut();
                        throw new GraphException("The sign-in has expired. Sign in again.");
                    }
                    throw new GraphException(Str(r, "error_description") ?? err ?? "The sign-in could not be renewed.");
                }
                lock (sync) return access;
            }
        }

        // Makes the next AccessToken() renew the token (after a 401). Without a refresh token the token stays as it is.
        public void ExpireAccessToken()
        {
            lock (sync) expires = DateTime.MinValue;
        }

        // Forgets the tokens and removes the saved sign-in.
        public void SignOut()
        {
            lock (sync)
            {
                if (store != null)
                {
                    store.Delete(TenantId ?? Tenant);
                    store.Delete(Tenant);
                }
                access = null;
                refresh = null;
                stay = false;
                expires = DateTime.MinValue;
            }
        }

        bool Take(Dictionary<string, object> r)
        {
            return Take(r, null);
        }

        // With a nonce, an id_token that carries another nonce is refused.
        bool Take(Dictionary<string, object> r, string nonce)
        {
            string token = Str(r, "access_token");
            if (string.IsNullOrEmpty(token)) return false;
            if (nonce != null)
            {
                string n = TokenClaims.Parse(Str(r, "id_token")).Nonce;
                if (n != null && n != nonce) throw new GraphException("The sign-in answer did not belong to this sign-in. Start again.");
            }
            lock (sync)
            {
                access = token;
                string rt = Str(r, "refresh_token");
                if (!string.IsNullOrEmpty(rt)) refresh = rt;
                long? e = Json.Long(Json.Get(r, "expires_in"));
                expires = DateTime.UtcNow.AddSeconds(e ?? 3600);
                TokenClaims c = TokenClaims.Parse(Str(r, "id_token"));
                if (c.Upn == null && c.TenantId == null) c = TokenClaims.Parse(token);
                if (c.Upn != null) Upn = c.Upn;
                if (c.Name != null) DisplayName = c.Name;
                if (c.TenantId != null) TenantId = c.TenantId;
                if (stay) SaveLocked();
            }
            return true;
        }

        void SaveLocked()
        {
            if (store == null || refresh == null) return;
            try { store.Save(TenantId ?? Tenant, ClientId, Upn, refresh); }
            catch (Exception) { }
        }

        static string Str(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            object v = Json.Get(d, key);
            return v == null ? null : Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
    }
}
