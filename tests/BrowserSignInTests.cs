namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net.Sockets;
    using System.Text;
    using System.Threading;

    public static class BrowserSignInTests
    {
        const string Tenant = "0f9e8d7c-6b5a-4938-8271-a0b1c2d3e4f5";

        public static void Run()
        {
            LoginLink();
            Pkce_();
            Url();
            Parsing();
            Html();
            Errors();
            Method();
            Flow();
            Loopback();
        }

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

        static void LoginLink()
        {
            T.Check(BrowserAuth.IsLoginLink("https://login.microsoftonline.com/organizations/oauth2/v2.0/authorize?client_id=x&scope=a%20b"), "the sign-in page is a login link");
            T.Check(!BrowserAuth.IsLoginLink("http://login.microsoftonline.com/x"), "http is not a login link");
            T.Check(!BrowserAuth.IsLoginLink("https://login.microsoftonline.com.example.net/x"), "another host is not a login link");
            T.Check(!BrowserAuth.IsLoginLink("https://user@login.microsoftonline.com/x"), "a user name is not allowed");
            T.Check(!BrowserAuth.IsLoginLink("https://login.microsoftonline.com:444/x"), "a port is not allowed");
            T.Check(!BrowserAuth.IsLoginLink("https://login.microsoftonline.com/x y"), "a space is not allowed");
            T.Check(!BrowserAuth.IsLoginLink(null), "null is not a login link");
        }

        static void Pkce_()
        {
            T.Equal("E9Melhoa2OwvFrEMTJguCHaoeK1t8URWbuGJSstw-cM", Pkce.Challenge("dBjftJeZ4CVP-mB92K27uhbUJU1p1r_wW1gFWFOEjXk"), "RFC 7636 appendix B challenge");
            string v = Pkce.NewVerifier();
            T.Check(Pkce.VerifierOk(v), "a new verifier is 43 to 128 characters of the allowed set");
            T.Check(v != Pkce.NewVerifier(), "two verifiers differ");
            T.Check(!Pkce.VerifierOk("short") && !Pkce.VerifierOk(new string('a', 129)) && !Pkce.VerifierOk(new string('+', 50)), "verifier checks");
            string c = Pkce.Challenge(v);
            T.Check(c.Length == 43 && c.IndexOf('=') < 0 && c.IndexOf('+') < 0 && c.IndexOf('/') < 0, "the challenge is base64url without padding");
            T.Equal(32, Pkce.Random(32).Length, "random state length");
        }

        static void Url()
        {
            string u = BrowserAuth.AuthorizeUrl(Tenant, "14d82eec-204b-4c2f-b7e8-296a70dab67e", "http://localhost:5123/", "openid profile offline_access https://graph.microsoft.com/X.Read.All", "st&te=1", "nonce1", "CHAL", "alex@example.onmicrosoft.com", false);
            T.Check(u.StartsWith("https://login.microsoftonline.com/" + Tenant + "/oauth2/v2.0/authorize?"), "authorize address");
            T.Check(u.Contains("client_id=14d82eec-204b-4c2f-b7e8-296a70dab67e&response_type=code"), "client and response type");
            T.Check(u.Contains("redirect_uri=http%3A%2F%2Flocalhost%3A5123%2F"), "redirect is escaped");
            T.Check(u.Contains("response_mode=query") && u.Contains("code_challenge=CHAL&code_challenge_method=S256"), "mode and challenge");
            T.Check(u.Contains("scope=openid%20profile%20offline_access%20https%3A%2F%2Fgraph.microsoft.com%2FX.Read.All"), "scope is escaped");
            T.Check(u.Contains("state=st%26te%3D1") && u.Contains("nonce=nonce1"), "state is escaped, nonce is there");
            T.Check(u.Contains("login_hint=alex%40example.onmicrosoft.com") && !u.Contains("prompt="), "login hint and no prompt, so single sign-on can happen");
            string another = BrowserAuth.AuthorizeUrl("organizations", "c", "http://localhost:1/", "openid", "s", null, "x", "alex@example.onmicrosoft.com", true);
            T.Check(another.Contains("/organizations/oauth2/v2.0/authorize") && another.Contains("prompt=select_account") && !another.Contains("login_hint") && !another.Contains("nonce"), "another account: select_account, no hint, no nonce");
            T.Check(!BrowserAuth.AuthorizeUrl(Tenant, "c", "r", "s", "s", null, "x", "not-a-user", false).Contains("login_hint"), "a hint without @ is not sent");
        }

        static void Parsing()
        {
            BrowserReply r = BrowserAuth.Parse("GET /?code=abc%2Fdef&state=S1&session_state=x HTTP/1.1", "S1");
            T.Check(r.Kind == BrowserReplyKind.Code && r.Code == "abc/def", "code is read and decoded");
            r = BrowserAuth.Parse("GET /?error=access_denied&error_description=AADSTS65004%3A+The+user+declined&state=S1 HTTP/1.1", "S1");
            T.Check(r.Kind == BrowserReplyKind.Error && r.Error == "access_denied" && r.Description.StartsWith("AADSTS65004: The user"), "error is read");
            T.Equal(BrowserReplyKind.StateMismatch, BrowserAuth.Parse("GET /?code=abc&state=OTHER HTTP/1.1", "S1").Kind, "wrong state");
            T.Equal(BrowserReplyKind.StateMismatch, BrowserAuth.Parse("GET /?code=abc HTTP/1.1", "S1").Kind, "no state");
            T.Equal(BrowserReplyKind.StateMismatch, BrowserAuth.Parse("GET /?code=abc&state=S1 HTTP/1.1", "").Kind, "an empty expected state never matches");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse("GET /favicon.ico HTTP/1.1", "S1").Kind, "favicon is ignored");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse("GET /other?code=abc&state=S1 HTTP/1.1", "S1").Kind, "another path is ignored");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse("GET / HTTP/1.1", "S1").Kind, "no query is ignored");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse("GET /? HTTP/1.1", "S1").Kind, "an empty query is ignored");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse("POST /?code=abc&state=S1 HTTP/1.1", "S1").Kind, "POST is ignored");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse("junk", "S1").Kind, "junk is ignored");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse(null, "S1").Kind, "null is ignored");
            T.Equal(BrowserReplyKind.Ignore, BrowserAuth.Parse("GET /?code=" + new string('a', 9000) + "&state=S1 HTTP/1.1", "S1").Kind, "an oversized line is ignored");
            T.Equal(BrowserReplyKind.Code, BrowserAuth.Parse("GET /?state=S1&code=abc&code=zzz HTTP/1.1", "S1").Kind, "order does not matter");
            T.Equal("abc", BrowserAuth.Parse("GET /?state=S1&code=abc&code=zzz HTTP/1.1", "S1").Code, "the first value of a name wins");

            T.Equal("GET /?a=1 HTTP/1.1", BrowserAuth.ReadRequestLine(new MemoryStream(Encoding.ASCII.GetBytes("GET /?a=1 HTTP/1.1\r\nHost: x\r\n\r\n")), 8192), "request line is read");
            T.Check(BrowserAuth.ReadRequestLine(new MemoryStream(Encoding.ASCII.GetBytes(new string('a', 100))), 8192) == null, "no line end gives null");
            T.Check(BrowserAuth.ReadRequestLine(new MemoryStream(Encoding.ASCII.GetBytes(new string('a', 100) + "\r\n")), 50) == null, "a line over the limit gives null");
        }

        static void Html()
        {
            string ok = BrowserAuth.Page("PatchVice", true, null);
            T.Check(ok.Contains("Signed in. You can close this tab and go back to PatchVice.") && ok.Contains("Content-Security-Policy"), "success page");
            T.Check(ok.IndexOf("<script", StringComparison.OrdinalIgnoreCase) < 0 && ok.IndexOf("http://", StringComparison.OrdinalIgnoreCase) < 0 && ok.IndexOf("https://", StringComparison.OrdinalIgnoreCase) < 0, "no script and no remote content");
            string bad = BrowserAuth.Page("PatchVice", false, "<script>alert(\"x\")</script> & 'y'");
            T.Check(bad.IndexOf("<script>", StringComparison.OrdinalIgnoreCase) < 0 && bad.Contains("&lt;script&gt;alert(&quot;x&quot;)&lt;/script&gt; &amp; &#39;y&#39;"), "the message is escaped");
            string http = Encoding.UTF8.GetString(BrowserAuth.HttpAnswer(ok, 200));
            T.Check(http.StartsWith("HTTP/1.1 200 OK\r\n") && http.Contains("Content-Type: text/html; charset=utf-8") && http.Contains("\r\n\r\n<!DOCTYPE html>"), "http answer");
        }

        static void Errors()
        {
            T.Check(SignInConfig.Explain("x", "AADSTS50011: The redirect URI does not match").Contains("http://localhost"), "50011 names the redirect address");
            T.Check(SignInConfig.Explain("x", "AADSTS65001: no consent").Contains("Ask an administrator"), "65001 asks an administrator");
            T.Check(SignInConfig.Explain("x", "AADSTS53003: blocked").Contains("Conditional Access"), "53003");
            T.Check(SignInConfig.Explain("x", "AADSTS50076: mfa").Contains("multi-factor") && SignInConfig.Explain("x", "AADSTS50079: mfa").Contains("browser"), "50076 and 50079");
            T.Check(SignInConfig.Explain("x", "AADSTS700016: Application not found").Contains("not found in this tenant"), "700016 is its own text");
            T.Equal("The sign-in was cancelled in the browser.", BrowserAuth.ErrorText("access_denied", "The user cancelled"), "access_denied");
            T.Check(BrowserAuth.ErrorText("invalid_request", "Something odd.\r\nTrace ID: abc\r\nTimestamp: now") == "Something odd.", "the trace is cut off");
            T.Equal("The sign-in failed (server_error).", BrowserAuth.ErrorText("server_error", null), "no description");
            T.Check(BrowserAuth.ErrorText("x", new string('a', 600)).Length < 400, "a long description is cut");
        }

        static void Method()
        {
            T.Equal("Browser", SignInMethods.Resolve(null, null), "default is the browser");
            T.Equal("DeviceCode", SignInMethods.Resolve(null, "DeviceCode"), "the user's choice");
            T.Equal("Browser", SignInMethods.Resolve("browser", "DeviceCode"), "the policy wins, in any case");
            T.Equal("DeviceCode", SignInMethods.Resolve("DEVICECODE", "Browser"), "the policy wins, device code");
            T.Equal("DeviceCode", SignInMethods.Resolve("nonsense", "DeviceCode"), "a policy that is not a method is ignored");
            T.Equal("Browser", SignInMethods.Resolve(null, "nonsense"), "a choice that is not a method is ignored");
            T.Equal("DeviceCode", SignInMethods.Resolve(null, " code "), "code is the device code");
            T.Check(SignInConfig.CurrentMethod() == "Browser" || SignInConfig.CurrentMethod() == "DeviceCode", "the current method is a method");
        }

        static string Jwt(string json)
        {
            string p = Convert.ToBase64String(Encoding.UTF8.GetBytes(json)).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            return "e30." + p + ".sig";
        }

        // The browser part: the session, the answer on the loopback address and the trade of the code, with a fake sign-in service.
        static void Flow()
        {
            FakeEndpoint ep = new FakeEndpoint();
            Account acc = new Account(ep, null, null, Tenant);
            BrowserSession s = acc.StartBrowser("alex@example.onmicrosoft.com", false);
            try
            {
                T.Check(s.Url.Contains("redirect_uri=http%3A%2F%2Flocalhost%3A") && s.Url.Contains("state=" + s.State) && s.Url.Contains("nonce=" + s.Nonce), "the session address carries the redirect, state and nonce");
                T.Check(s.Url.Contains("code_challenge=" + Pkce.Challenge(s.Verifier)), "the challenge is from the verifier");
                T.Check(s.RedirectUri.StartsWith("http://localhost:") && s.RedirectUri.EndsWith("/"), "redirect address");
                int port = s.Listener.Port;
                string idToken = Jwt("{\"preferred_username\":\"alex@example.onmicrosoft.com\",\"name\":\"Alex Example\",\"tid\":\"" + Tenant + "\",\"nonce\":\"" + s.Nonce + "\"}");
                ep.Answers.Enqueue("{\"access_token\":\"AT\",\"refresh_token\":\"RT\",\"expires_in\":3600,\"id_token\":\"" + idToken + "\"}");
                Thread browser = new Thread(delegate ()
                {
                    Get(port, "GET /favicon.ico HTTP/1.1\r\nHost: localhost\r\n\r\n");
                    string page = Get(port, "GET /?code=THE_CODE&state=" + s.State + " HTTP/1.1\r\nHost: localhost\r\n\r\n");
                    T.Check(page.Contains("200 OK") && page.Contains("Signed in. You can close this tab"), "the browser gets the success page");
                });
                browser.Start();
                acc.WaitBrowser(s, new ManualResetEvent(false), 20);
                browser.Join();
                T.Check(acc.SignedIn && acc.Upn == "alex@example.onmicrosoft.com" && acc.DisplayName == "Alex Example" && acc.TenantId == Tenant, "signed in after the code was traded");
                string call = ep.Calls[0];
                T.Check(call.StartsWith("https://login.microsoftonline.com/" + Tenant + "/oauth2/v2.0/token grant_type=authorization_code"), "the code goes to the token endpoint");
                T.Check(call.Contains("&code=THE_CODE&") && call.Contains("&code_verifier=" + s.Verifier + "&") && call.Contains("redirect_uri=" + Uri.EscapeDataString(s.RedirectUri)), "code, verifier and the same redirect address");
                T.Check(acc.AccessToken() == "AT", "the access token is there");
                T.Check(Closed(port), "the listener is closed after the answer");
            }
            finally { s.Dispose(); }

            // A wrong state fails and shows an error page.
            Account a2 = new Account(new FakeEndpoint(), null, null, Tenant);
            BrowserSession s2 = a2.StartBrowser(null, false);
            int p2 = s2.Listener.Port;
            string page2 = null;
            Thread b2 = new Thread(delegate () { page2 = Get(p2, "GET /?code=x&state=WRONG HTTP/1.1\r\n\r\n"); });
            b2.Start();
            try { a2.WaitBrowser(s2, new ManualResetEvent(false), 20); T.Check(false, "a wrong state must fail"); }
            catch (GraphException ex) { T.Check(ex.Message.Contains("did not belong"), "a wrong state fails in plain words"); }
            b2.Join();
            T.Check(page2 != null && page2.Contains("400") && page2.Contains("Sign-in failed") && !a2.SignedIn, "a wrong state shows an error page and does not sign in");

            // An error from the sign-in page, such as Cancel in the browser.
            Account a3 = new Account(new FakeEndpoint(), null, null, Tenant);
            BrowserSession s3 = a3.StartBrowser(null, false);
            int p3 = s3.Listener.Port;
            Thread b3 = new Thread(delegate () { Get(p3, "GET /?error=access_denied&error_description=cancelled&state=" + s3.State + " HTTP/1.1\r\n\r\n"); });
            b3.Start();
            try { a3.WaitBrowser(s3, new ManualResetEvent(false), 20); T.Check(false, "access_denied must fail"); }
            catch (GraphException ex) { T.Equal("The sign-in was cancelled in the browser.", ex.Message, "access_denied is said in plain words"); }
            b3.Join();

            // A nonce that is not ours is refused.
            FakeEndpoint ep4 = new FakeEndpoint();
            Account a4 = new Account(ep4, null, null, Tenant);
            BrowserSession s4 = a4.StartBrowser(null, false);
            int p4 = s4.Listener.Port;
            ep4.Answers.Enqueue("{\"access_token\":\"AT\",\"id_token\":\"" + Jwt("{\"nonce\":\"other\",\"tid\":\"" + Tenant + "\"}") + "\"}");
            Thread b4 = new Thread(delegate () { Get(p4, "GET /?code=c&state=" + s4.State + " HTTP/1.1\r\n\r\n"); });
            b4.Start();
            try { a4.WaitBrowser(s4, new ManualResetEvent(false), 20); T.Check(false, "another nonce must fail"); }
            catch (GraphException) { T.Check(!a4.SignedIn, "another nonce is refused"); }
            b4.Join();

            // The service refuses the code.
            FakeEndpoint ep5 = new FakeEndpoint();
            Account a5 = new Account(ep5, null, null, Tenant);
            BrowserSession s5 = a5.StartBrowser(null, false);
            int p5 = s5.Listener.Port;
            ep5.Answers.Enqueue("{\"error\":\"invalid_grant\",\"error_description\":\"AADSTS50011: The redirect URI does not match.\"}");
            Thread b5 = new Thread(delegate () { Get(p5, "GET /?code=c&state=" + s5.State + " HTTP/1.1\r\n\r\n"); });
            b5.Start();
            try { a5.WaitBrowser(s5, new ManualResetEvent(false), 20); T.Check(false, "a refused code must fail"); }
            catch (GraphException ex) { T.Check(ex.Message.Contains("http://localhost"), "a refused code says why"); }
            b5.Join();
        }

        static void Loopback()
        {
            using (LoopbackListener l = new LoopbackListener("PatchVice"))
            {
                T.Check(l.Port > 0 && l.RedirectUri == "http://localhost:" + l.Port + "/", "redirect address of the listener");
                ManualResetEvent cancel = new ManualResetEvent(false);
                Thread t = new Thread(delegate () { Thread.Sleep(200); cancel.Set(); });
                t.Start();
                DateTime start = DateTime.UtcNow;
                try { l.Wait("S", cancel, 60); T.Check(false, "cancel must stop the wait"); }
                catch (OperationCanceledException) { T.Check((DateTime.UtcNow - start).TotalSeconds < 10, "Cancel stops the wait at once"); }
                t.Join();
                try { l.Wait("S", null, 1); T.Check(false, "the wait must time out"); }
                catch (TimeoutException) { T.Check(true, "the wait times out"); }
                // Junk and an oversized request do not end the wait.
                int port = l.Port;
                string okPage = null;
                Thread b = new Thread(delegate ()
                {
                    Get(port, new string('a', 20000));
                    Get(port, "garbage\r\n\r\n");
                    okPage = Get(port, "GET /?code=C&state=S HTTP/1.1\r\n\r\n");
                });
                b.Start();
                BrowserReply r = l.Wait("S", null, 30);
                b.Join();
                T.Check(r.Kind == BrowserReplyKind.Code && r.Code == "C" && okPage != null && okPage.Contains("200 OK"), "junk is skipped and the real answer is taken");
            }
        }

        static string Get(int port, string request)
        {
            try
            {
                using (TcpClient c = new TcpClient())
                {
                    c.Connect(System.Net.IPAddress.Loopback, port);
                    c.ReceiveTimeout = 5000;
                    NetworkStream s = c.GetStream();
                    byte[] b = Encoding.ASCII.GetBytes(request);
                    s.Write(b, 0, b.Length);
                    StringBuilder sb = new StringBuilder();
                    byte[] buf = new byte[4096];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) sb.Append(Encoding.UTF8.GetString(buf, 0, n));
                    return sb.ToString();
                }
            }
            catch (Exception) { return ""; }
        }

        static bool Closed(int port)
        {
            try
            {
                using (TcpClient c = new TcpClient()) { c.Connect(System.Net.IPAddress.Loopback, port); }
                return false;
            }
            catch (Exception) { return true; }
        }
    }
}
