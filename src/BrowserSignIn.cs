namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Net.Sockets;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // A sign-in through the system browser: the authorization code flow with PKCE (RFC 7636) and a redirect to
    // http://localhost on a free port. On a PC joined to Entra ID the browser signs in with the device's
    // Primary Refresh Token, so it is often one click.

    // The PKCE pair of one sign-in.
    public static class Pkce
    {
        const string Unreserved = "ABCDEFGHIJKLMNOPQRSTUVWXYZabcdefghijklmnopqrstuvwxyz0123456789-._~";

        // 64 characters from [A-Za-z0-9-._~], from a cryptographic random generator.
        public static string NewVerifier()
        {
            return Random(64);
        }

        // A random text for state and nonce.
        public static string Random(int length)
        {
            if (length < 1) length = 1;
            StringBuilder b = new StringBuilder(length);
            byte[] one = new byte[1];
            using (RandomNumberGenerator rng = new RNGCryptoServiceProvider())
            {
                while (b.Length < length)
                {
                    rng.GetBytes(one);
                    // 256 is not a multiple of 66, so values above 197 are skipped to keep every character equally likely.
                    if (one[0] >= 198) continue;
                    b.Append(Unreserved[one[0] % Unreserved.Length]);
                }
            }
            return b.ToString();
        }

        // BASE64URL(SHA256(ASCII(verifier))) without padding.
        public static string Challenge(string verifier)
        {
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.ASCII.GetBytes(verifier ?? ""));
                return Convert.ToBase64String(h).TrimEnd('=').Replace('+', '-').Replace('/', '_');
            }
        }

        public static bool VerifierOk(string v)
        {
            if (v == null || v.Length < 43 || v.Length > 128) return false;
            foreach (char c in v) if (Unreserved.IndexOf(c) < 0) return false;
            return true;
        }
    }

    public enum BrowserReplyKind
    {
        // Not the answer of the sign-in (a favicon, another path, junk): close it and keep waiting.
        Ignore,
        Code,
        Error,
        // The state is not the one of this sign-in.
        StateMismatch
    }

    // What the browser sent to the loopback address.
    public sealed class BrowserReply
    {
        public BrowserReplyKind Kind;
        public string Code;
        public string Error;
        public string Description;
    }

    public static class BrowserAuth
    {
        public const int MaxRequestLine = 8192;

        // The address the browser opens: the sign-in page of Entra ID. loginHint is a user name that is already known,
        // or null. selectAccount asks the person to pick an account (Use another account); with no prompt, single sign-on can happen.
        public static string AuthorizeUrl(string tenant, string clientId, string redirectUri, string scopes, string state, string nonce, string challenge, string loginHint, bool selectAccount)
        {
            StringBuilder b = new StringBuilder(SignInConfig.Authority(tenant)).Append("authorize");
            b.Append("?client_id=").Append(Uri.EscapeDataString(clientId ?? ""));
            b.Append("&response_type=code");
            b.Append("&redirect_uri=").Append(Uri.EscapeDataString(redirectUri ?? ""));
            b.Append("&response_mode=query");
            b.Append("&scope=").Append(Uri.EscapeDataString(scopes ?? ""));
            b.Append("&state=").Append(Uri.EscapeDataString(state ?? ""));
            if (!string.IsNullOrEmpty(nonce)) b.Append("&nonce=").Append(Uri.EscapeDataString(nonce));
            b.Append("&code_challenge=").Append(Uri.EscapeDataString(challenge ?? ""));
            b.Append("&code_challenge_method=S256");
            if (selectAccount) b.Append("&prompt=select_account");
            else if (!string.IsNullOrEmpty(loginHint) && loginHint.IndexOf('@') > 0) b.Append("&login_hint=").Append(Uri.EscapeDataString(loginHint));
            return b.ToString();
        }

        // Reads the request line ("GET /?code=... HTTP/1.1") from the stream. Null when the line is longer than max bytes,
        // the stream ends or times out before a line ends.
        public static string ReadRequestLine(Stream s, int max)
        {
            StringBuilder b = new StringBuilder();
            byte[] one = new byte[1];
            try
            {
                while (b.Length <= max)
                {
                    if (s.Read(one, 0, 1) != 1) return null;
                    if (one[0] == (byte)'\n') return b.ToString().TrimEnd('\r');
                    b.Append((char)one[0]);
                }
            }
            catch (IOException) { return null; }
            return null;
        }

        // Reads what a request line means for the sign-in with this state. Only GET of the path "/" counts.
        public static BrowserReply Parse(string requestLine, string state)
        {
            BrowserReply r = new BrowserReply();
            r.Kind = BrowserReplyKind.Ignore;
            if (requestLine == null || requestLine.Length > MaxRequestLine) return r;
            string[] parts = requestLine.Split(' ');
            if (parts.Length != 3 || parts[0] != "GET" || !parts[2].StartsWith("HTTP/", StringComparison.Ordinal)) return r;
            string target = parts[1];
            int q = target.IndexOf('?');
            string path = q < 0 ? target : target.Substring(0, q);
            if (path != "/" || q < 0) return r;
            Dictionary<string, string> p = Query(target.Substring(q + 1));
            string code, error, got, desc;
            p.TryGetValue("code", out code);
            p.TryGetValue("error", out error);
            p.TryGetValue("state", out got);
            p.TryGetValue("error_description", out desc);
            if (string.IsNullOrEmpty(code) && string.IsNullOrEmpty(error)) return r;
            if (string.IsNullOrEmpty(state) || got == null || !FixedEquals(got, state))
            {
                r.Kind = BrowserReplyKind.StateMismatch;
                return r;
            }
            if (!string.IsNullOrEmpty(error))
            {
                r.Kind = BrowserReplyKind.Error;
                r.Error = error;
                r.Description = desc;
                return r;
            }
            r.Kind = BrowserReplyKind.Code;
            r.Code = code;
            return r;
        }

        static bool FixedEquals(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int d = 0;
            for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i];
            return d == 0;
        }

        // The parameters of a query string, at most 32. The first of a name wins.
        public static Dictionary<string, string> Query(string query)
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.Ordinal);
            if (string.IsNullOrEmpty(query)) return d;
            int n = 0;
            foreach (string pair in query.Split('&'))
            {
                if (pair.Length == 0) continue;
                if (++n > 32) break;
                int eq = pair.IndexOf('=');
                string k = Decode(eq < 0 ? pair : pair.Substring(0, eq));
                string v = eq < 0 ? "" : Decode(pair.Substring(eq + 1));
                if (!d.ContainsKey(k)) d[k] = v;
            }
            return d;
        }

        static string Decode(string s)
        {
            try { return Uri.UnescapeDataString(s.Replace('+', ' ')); }
            catch (Exception) { return s; }
        }

        public static string HtmlEncode(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder(s.Length + 16);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '&': b.Append("&amp;"); break;
                    case '<': b.Append("&lt;"); break;
                    case '>': b.Append("&gt;"); break;
                    case '"': b.Append("&quot;"); break;
                    case '\'': b.Append("&#39;"); break;
                    default: b.Append(c); break;
                }
            }
            return b.ToString();
        }

        // The page the browser shows when the sign-in ends: no script, nothing from another site.
        public static string Page(string app, bool ok, string message)
        {
            string title = ok ? "Signed in" : "Sign-in failed";
            string text = ok ? "Signed in. You can close this tab and go back to " + app + "." : message;
            string accent = ok ? "#e0457b" : "#e5484d";
            return "<!DOCTYPE html><html lang=\"en\"><head><meta charset=\"utf-8\">" +
                "<meta http-equiv=\"Content-Security-Policy\" content=\"default-src 'none'; style-src 'unsafe-inline'\">" +
                "<meta name=\"viewport\" content=\"width=device-width, initial-scale=1\">" +
                "<title>" + HtmlEncode(app) + ": " + HtmlEncode(title) + "</title>" +
                "<style>body{margin:0;min-height:100vh;display:flex;align-items:center;justify-content:center;background:#14121f;color:#ece9f7;font:16px Segoe UI,Arial,sans-serif}" +
                ".c{max-width:30em;margin:1em;padding:2em 2.2em;background:#1d1a2e;border-radius:12px;border-top:4px solid " + accent + "}" +
                "h1{margin:0 0 .5em;font-size:1.4em}p{margin:0;line-height:1.5}</style></head><body><div class=\"c\"><h1>" +
                HtmlEncode(title) + "</h1><p>" + HtmlEncode(text) + "</p></div></body></html>";
        }

        // A plain sentence for an error that came back to the browser address.
        public static string ErrorText(string error, string description)
        {
            string known = SignInConfig.Explain(error, description);
            if (known != null) return known;
            if (string.Equals(error, "access_denied", StringComparison.OrdinalIgnoreCase) && (description ?? "").IndexOf("AADSTS", StringComparison.Ordinal) < 0)
                return "The sign-in was cancelled in the browser.";
            string d = (description ?? "").Trim();
            int t = d.IndexOf("Trace ID", StringComparison.OrdinalIgnoreCase);
            if (t > 0) d = d.Substring(0, t).Trim();
            if (d.Length > 300) d = d.Substring(0, 300) + "…";
            if (d.Length > 0) return d;
            return string.IsNullOrEmpty(error) ? "The sign-in failed." : "The sign-in failed (" + error + ").";
        }

        // The browser is only sent to the Microsoft sign-in page: https, no user name or port, host login.microsoftonline.com.
        public static bool IsLoginLink(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || url.Length > 4096 || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            foreach (char c in url) if (c <= ' ' || c > '~' || c == '"' || c == '<' || c == '>' || c == '^' || c == '`' || c == '|') return false;
            return u.Scheme == Uri.UriSchemeHttps && u.IsDefaultPort && string.IsNullOrEmpty(u.UserInfo) &&
                string.Equals(u.Host, NetSafety.LoginHost, StringComparison.OrdinalIgnoreCase);
        }

        public static byte[] HttpAnswer(string html, int status)
        {
            byte[] body = Encoding.UTF8.GetBytes(html);
            string head = "HTTP/1.1 " + status + (status == 200 ? " OK" : " Bad Request") + "\r\n" +
                "Content-Type: text/html; charset=utf-8\r\n" +
                "Content-Length: " + body.Length + "\r\n" +
                "Cache-Control: no-store\r\n" +
                "X-Content-Type-Options: nosniff\r\n" +
                "Referrer-Policy: no-referrer\r\n" +
                "Connection: close\r\n\r\n";
            byte[] h = Encoding.ASCII.GetBytes(head);
            byte[] all = new byte[h.Length + body.Length];
            Buffer.BlockCopy(h, 0, all, 0, h.Length);
            Buffer.BlockCopy(body, 0, all, h.Length, body.Length);
            return all;
        }
    }

    // A TCP listener on the loopback interface, on a free port, that waits for the one answer of a sign-in.
    public sealed class LoopbackListener : IDisposable
    {
        readonly TcpListener listener;
        readonly string app;

        public LoopbackListener(string app)
        {
            this.app = app;
            listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start(4);
        }

        public int Port
        {
            get { return ((IPEndPoint)listener.LocalEndpoint).Port; }
        }

        // The redirect address of this sign-in. Entra ID matches any port for http://localhost.
        public string RedirectUri
        {
            get { return "http://localhost:" + Port + "/"; }
        }

        // Waits for the answer of the browser. Other requests are closed and the wait goes on. Returns the code or the error
        // reply, or throws OperationCanceledException when cancel is set and TimeoutException after timeoutSeconds.
        public BrowserReply Wait(string state, WaitHandle cancel, int timeoutSeconds)
        {
            DateTime until = DateTime.UtcNow.AddSeconds(timeoutSeconds);
            while (true)
            {
                if (cancel != null && cancel.WaitOne(0)) throw new OperationCanceledException();
                if (DateTime.UtcNow >= until) throw new TimeoutException();
                if (!listener.Pending())
                {
                    Thread.Sleep(40);
                    continue;
                }
                TcpClient c = null;
                try
                {
                    c = listener.AcceptTcpClient();
                    c.ReceiveTimeout = 2000;
                    c.SendTimeout = 2000;
                    NetworkStream s = c.GetStream();
                    string line = BrowserAuth.ReadRequestLine(s, BrowserAuth.MaxRequestLine);
                    BrowserReply r = BrowserAuth.Parse(line, state);
                    if (r.Kind == BrowserReplyKind.Ignore)
                    {
                        byte[] none = Encoding.ASCII.GetBytes("HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n");
                        s.Write(none, 0, none.Length);
                        continue;
                    }
                    string text = r.Kind == BrowserReplyKind.Code ? null :
                        r.Kind == BrowserReplyKind.StateMismatch ? "The answer did not belong to this sign-in. Start the sign-in again from " + app + "." :
                        BrowserAuth.ErrorText(r.Error, r.Description);
                    byte[] page = BrowserAuth.HttpAnswer(BrowserAuth.Page(app, r.Kind == BrowserReplyKind.Code, text), r.Kind == BrowserReplyKind.Code ? 200 : 400);
                    s.Write(page, 0, page.Length);
                    s.Flush();
                    return r;
                }
                catch (IOException) { }
                catch (SocketException) { }
                catch (ObjectDisposedException) { }
                finally
                {
                    if (c != null) { try { c.Close(); } catch (Exception) { } }
                }
            }
        }

        public void Dispose()
        {
            try { listener.Stop(); } catch (Exception) { }
        }
    }

    // One browser sign-in that was started: the address to open, and what is needed to finish it.
    public sealed class BrowserSession : IDisposable
    {
        public string Url;
        internal LoopbackListener Listener;
        internal string Verifier;
        internal string State;
        internal string Nonce;
        internal string RedirectUri;

        public void Dispose()
        {
            if (Listener != null) Listener.Dispose();
        }
    }

    // A sign-in problem where the person can still sign in with a code.
    public sealed class SignInFallbackException : Exception
    {
        public SignInFallbackException(string message) : base(message) { }
    }

    // How a person signs in: through the browser, or with a code.
    public static class SignInMethods
    {
        public const string Browser = "Browser";
        public const string DeviceCode = "DeviceCode";

        // Browser or DeviceCode for a text, ignoring case, or null when it is neither.
        public static string Normalize(string v)
        {
            string t = (v ?? "").Trim();
            if (string.Equals(t, Browser, StringComparison.OrdinalIgnoreCase)) return Browser;
            if (string.Equals(t, DeviceCode, StringComparison.OrdinalIgnoreCase) || string.Equals(t, "Code", StringComparison.OrdinalIgnoreCase)) return DeviceCode;
            return null;
        }

        // The policy first, then the choice of the user, then the browser.
        public static string Resolve(string policy, string user)
        {
            return Normalize(policy) ?? Normalize(user) ?? Browser;
        }
    }
}
