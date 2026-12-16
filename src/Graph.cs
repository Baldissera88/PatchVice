namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // GUID checks for tenant ids, client ids, group ids and app ids.
    public static class Guids
    {
        static readonly Regex RxGuid = new Regex(@"^\{?[0-9a-fA-F]{8}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{4}-[0-9a-fA-F]{12}\}?$", RegexOptions.Compiled);

        public static bool IsGuid(string s)
        {
            return !string.IsNullOrEmpty(s) && RxGuid.IsMatch(s.Trim());
        }

        // Lower case, without braces, or null when the text is not a GUID.
        public static string Clean(string s)
        {
            return IsGuid(s) ? s.Trim().Trim('{', '}').ToLowerInvariant() : null;
        }
    }

    // A failed call to Microsoft Graph or the sign-in service, with a plain sentence in Message.
    public sealed class GraphException : Exception
    {
        // The HTTP status of the answer when there was one, and the technical text for a Details link. Not for the status bar.
        public readonly int Status;
        public readonly string Technical;
        public string RequestId;

        public GraphException(string message) : base(message) { }

        public GraphException(string message, int status, string technical) : base(message)
        {
            Status = status;
            Technical = technical;
        }

        public bool Throttled
        {
            get { return Status == 429 || Status == 503; }
        }
    }

    // What the network gave back for one call, before Graph rules are applied.
    public sealed class RawReply
    {
        public int Status;
        public string Text;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Header(string name)
        {
            string v;
            return Headers.TryGetValue(name, out v) ? v : null;
        }
    }

    // Shared setup of the web requests that carry a sign-in or talk to Microsoft.
    internal static class GraphHttp
    {
        public const int MaxAnswer = 16 * 1024 * 1024;

        public static HttpWebRequest Create(string url, int timeoutMs)
        {
            // .NET Framework 4.5 does not offer TLS 1.2 by default.
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; } catch (Exception) { }
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.AllowAutoRedirect = false;
            req.Timeout = timeoutMs;
            req.ReadWriteTimeout = timeoutMs;
            req.UserAgent = "PatchVice/" + AppInfo.Version;
            try { req.ServicePoint.Expect100Continue = false; } catch (Exception) { }
            try
            {
                req.Proxy = WebRequest.GetSystemWebProxy();
                req.Proxy.Credentials = CredentialCache.DefaultCredentials;
            }
            catch (Exception) { }
            return req;
        }

        // Sends the request and gives status, headers and text. A 4xx or 5xx answer is a reply, not an exception.
        // Status 0 with Text null: the host could not be reached.
        public static RawReply Execute(HttpWebRequest req, byte[] body, string contentType, CancellationToken cancel)
        {
            RawReply r = new RawReply();
            if (body != null)
            {
                req.ContentType = contentType;
                req.ContentLength = body.Length;
            }
            else if (req.Method == "POST" || req.Method == "PUT" || req.Method == "PATCH")
            {
                req.ContentLength = 0;
            }
            CancellationTokenRegistration reg = cancel.Register(delegate () { try { req.Abort(); } catch (Exception) { } });
            try
            {
                if (body != null)
                {
                    using (Stream s = req.GetRequestStream()) s.Write(body, 0, body.Length);
                }
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException ex)
                {
                    if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                    resp = ex.Response as HttpWebResponse;
                    if (resp == null) return r;
                }
                using (resp)
                {
                    r.Status = (int)resp.StatusCode;
                    foreach (string k in resp.Headers.AllKeys)
                        if (k != null) r.Headers[k] = resp.Headers[k];
                    using (StreamReader sr = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                        r.Text = ReadLimited(sr);
                }
                return r;
            }
            catch (WebException)
            {
                if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                return r;
            }
            catch (IOException)
            {
                if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                return r;
            }
            catch (ObjectDisposedException)
            {
                if (cancel.IsCancellationRequested) throw new OperationCanceledException(cancel);
                return r;
            }
            finally { reg.Dispose(); }
        }

        // An answer larger than 16 MB is not read.
        static string ReadLimited(StreamReader r)
        {
            StringBuilder b = new StringBuilder();
            char[] buf = new char[8192];
            int n;
            while ((n = r.Read(buf, 0, buf.Length)) > 0)
            {
                b.Append(buf, 0, n);
                if (b.Length > MaxAnswer) throw new GraphException("The answer of the service was too large to read.");
            }
            return b.ToString();
        }

        // A reply that is not a JSON object (an HTML error page, an empty body) gives null, never an exception.
        public static Dictionary<string, object> ParseObject(string text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;
            try { return Json.Parse(text) as Dictionary<string, object>; }
            catch (Exception) { return null; }
        }
    }

    // The sign-in service (login.microsoftonline.com). Tests replace it with a fake ITokenEndpoint.
    public sealed class GraphTokenEndpoint : ITokenEndpoint
    {
        // Answers with the JSON body also for error responses, which carry the error code.
        public Dictionary<string, object> Post(string url, string form)
        {
            // The sign-in token and the refresh token go only to Microsoft's own hosts.
            if (!NetSafety.IsTokenUrl(url)) throw new GraphException("PatchVice sends the sign-in only to Microsoft Graph and the Microsoft sign-in service.");
            HttpWebRequest req = GraphHttp.Create(url, 60000);
            req.Method = "POST";
            req.Accept = "application/json";
            RawReply r = GraphHttp.Execute(req, Encoding.UTF8.GetBytes(form), "application/x-www-form-urlencoded", CancellationToken.None);
            if (r.Text == null) throw new GraphException(NetSafety.Unreachable(req.RequestUri.Host));
            Dictionary<string, object> d = GraphHttp.ParseObject(r.Text);
            if (d == null) throw new GraphException("Unexpected answer from " + req.RequestUri.Host + " (HTTP " + r.Status.ToString(CultureInfo.InvariantCulture) + ").");
            return d;
        }
    }

    // Microsoft Graph with the token of the signed-in account. The token goes only to graph.microsoft.com over HTTPS and
    // no call follows a redirect. 401 renews the token once; 429, 502, 503 and 504 are tried again within Retry.BudgetSeconds.
    public sealed class GraphClient : IGraphClient
    {
        public const string Root = "https://" + NetSafety.GraphHost;

        readonly Account account;
        readonly Random rng = new Random();

        // One line per call: method, path without query values, status and request id. Set by the page.
        public Action<string> Log;

        // The network. Tests replace it. Arguments: method, url, token, body, extra headers.
        internal Func<string, string, string, string, IDictionary<string, string>, CancellationToken, RawReply> Transport;
        // The wait between tries. Tests replace it.
        internal Action<TimeSpan, CancellationToken> Pause;

        public GraphClient(Account account)
        {
            if (account == null) throw new ArgumentNullException("account");
            this.account = account;
            Transport = RealTransport;
            Pause = RealPause;
        }

        public string TenantId { get { return account.TenantId; } }
        public string Upn { get { return account.Upn; } }

        // "/beta/deviceAppManagement/mobileApps" or a full graph.microsoft.com address (a nextLink).
        public static string Resolve(string pathOrUrl)
        {
            if (string.IsNullOrEmpty(pathOrUrl)) throw new GraphException("There is no address to call.");
            string url = pathOrUrl.StartsWith("/", StringComparison.Ordinal) ? Root + pathOrUrl : pathOrUrl;
            if (!NetSafety.IsGraphUrl(url)) throw new GraphException("PatchVice sends the sign-in only to Microsoft Graph.");
            return url;
        }

        public GraphResponse Send(string method, string pathOrUrl, string jsonBody, IDictionary<string, string> headers, CancellationToken cancel)
        {
            string url = Resolve(pathOrUrl);
            string logPath = NetSafety.LogPath(url);
            DateTime started = DateTime.UtcNow;
            bool renewed = false;
            int attempt = 0;
            while (true)
            {
                cancel.ThrowIfCancellationRequested();
                string token = account.AccessToken();
                RawReply raw = Transport(method, url, token, jsonBody, headers, cancel);
                if (raw == null || (raw.Status == 0 && raw.Text == null))
                {
                    Note(method + " " + logPath + " -> no answer");
                    throw new GraphException(NetSafety.Unreachable(NetSafety.GraphHost));
                }
                string rid = raw.Header("request-id") ?? raw.Header("client-request-id");
                Note(method + " " + logPath + " -> " + raw.Status.ToString(CultureInfo.InvariantCulture) + (rid == null ? "" : " (request-id " + rid + ")"));
                if (raw.Status == 401 && !renewed)
                {
                    renewed = true;
                    account.ExpireAccessToken();
                    continue;
                }
                if (Retry.IsRetryable(method, raw.Status))
                {
                    TimeSpan? wait = Retry.Delay(attempt, Retry.ParseRetryAfter(raw.Header("Retry-After"), DateTime.UtcNow), DateTime.UtcNow - started, rng);
                    if (wait.HasValue)
                    {
                        attempt++;
                        Note("Trying again in " + Math.Ceiling(wait.Value.TotalSeconds).ToString(CultureInfo.InvariantCulture) + " s");
                        Pause(wait.Value, cancel);
                        continue;
                    }
                }
                GraphResponse g = new GraphResponse();
                g.Status = raw.Status;
                g.Text = raw.Text;
                g.Json = GraphHttp.ParseObject(raw.Text);
                g.Location = raw.Header("Location");
                g.RequestId = rid;
                TimeSpan? ra = Retry.ParseRetryAfter(raw.Header("Retry-After"), DateTime.UtcNow);
                if (ra.HasValue) g.RetryAfterSeconds = (int)Math.Min(3600, Math.Ceiling(ra.Value.TotalSeconds));
                return g;
            }
        }

        void Note(string line)
        {
            Action<string> l = Log;
            if (l == null) return;
            try { l(line); }
            catch (Exception) { }
        }

        static void RealPause(TimeSpan wait, CancellationToken cancel)
        {
            if (cancel.WaitHandle.WaitOne(wait)) throw new OperationCanceledException(cancel);
        }

        static RawReply RealTransport(string method, string url, string token, string jsonBody, IDictionary<string, string> headers, CancellationToken cancel)
        {
            HttpWebRequest req = GraphHttp.Create(url, 60000);
            req.Method = method;
            req.Accept = "application/json";
            req.Headers[HttpRequestHeader.Authorization] = "Bearer " + token;
            if (headers != null)
                foreach (KeyValuePair<string, string> h in headers) req.Headers[h.Key] = h.Value;
            byte[] body = jsonBody == null ? null : Encoding.UTF8.GetBytes(jsonBody);
            return GraphHttp.Execute(req, body, "application/json", cancel);
        }
    }
}
