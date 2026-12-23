namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Net;
    using System.Reflection;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // Fetches one https address into a file. The real one is PatchHttp; tests give a fake.
    public interface IFileFetcher
    {
        // Writes the answer to destFile (replacing it), or throws. progress(done, total) with total 0 when not known.
        void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel);
    }

    // The address rules of the catalog source: https only, default port, no user name, a name (not an IP), on the allow-list.
    public static class CatalogSourceRules
    {
        static readonly string[] Default =
        {
            "downloads.dell.com", "dl.dell.com", "hpia.hpcloud.hp.com", "ftp.hp.com", "ftp.ext.hp.com", "download.lenovo.com"
        };

        public const int MaxRedirects = 5;

        public static string[] DefaultHosts { get { return (string[])Default.Clone(); } }

        public static Uri ParseHttps(string url)
        {
            Uri u;
            try { if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return null; }
            catch (Exception) { return null; }
            if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !string.IsNullOrEmpty(u.UserInfo) || u.HostNameType != UriHostNameType.Dns) return null;
            return u;
        }

        public static bool IsAllowedHost(string host, IEnumerable<string> extraHosts)
        {
            if (string.IsNullOrEmpty(host)) return false;
            string h = host.Trim().TrimEnd('.').ToLowerInvariant();
            foreach (string a in Default)
                if (h == a) return true;
            if (extraHosts != null)
                foreach (string e in extraHosts)
                    if (!string.IsNullOrEmpty(e) && h == e.Trim().TrimEnd('.').ToLowerInvariant()) return true;
            return false;
        }

        // Null when the address may be asked, else the reason in plain words.
        public static string Refusal(string url, IEnumerable<string> extraHosts)
        {
            Uri u = ParseHttps(url);
            if (u == null) return "Only https addresses on the normal port are allowed: " + Shorten(url);
            if (!IsAllowedHost(u.Host, extraHosts)) return "The host " + u.Host + " is not on the list of vendor hosts.";
            return null;
        }

        public static bool IsAllowed(string url, IEnumerable<string> extraHosts)
        {
            return Refusal(url, extraHosts) == null;
        }

        // The absolute address of a Location header, or null.
        public static string ResolveRedirect(string from, string location)
        {
            if (string.IsNullOrEmpty(location)) return null;
            try
            {
                Uri baseUri = new Uri(from);
                Uri u;
                if (!Uri.TryCreate(baseUri, location, out u)) return null;
                return u.AbsoluteUri;
            }
            catch (Exception) { return null; }
        }

        // Which vendor owns a catalog host, to expect that vendor's signature; Unknown for a mirror.
        public static Vendor VendorForHost(string host)
        {
            string h = (host ?? "").ToLowerInvariant();
            if (h == "downloads.dell.com" || h == "dl.dell.com") return Vendor.Dell;
            if (h == "hpia.hpcloud.hp.com" || h == "ftp.hp.com" || h == "ftp.ext.hp.com") return Vendor.HP;
            if (h == "download.lenovo.com") return Vendor.Lenovo;
            return Vendor.Unknown;
        }

        // The file name in the cache: a hash of the address, so it is safe on any file system.
        public static string CacheKey(string url)
        {
            string n = (url ?? "").Trim();
            using (SHA256 sha = SHA256.Create())
            {
                byte[] h = sha.ComputeHash(Encoding.UTF8.GetBytes(n));
                StringBuilder sb = new StringBuilder();
                for (int i = 0; i < 16; i++) sb.Append(h[i].ToString("x2"));
                return sb.ToString();
            }
        }

        public static bool IsFresh(DateTime writtenUtc, DateTime nowUtc, TimeSpan ttl)
        {
            TimeSpan age = nowUtc - writtenUtc;
            return age >= TimeSpan.Zero && age < ttl;
        }

        static string Shorten(string s)
        {
            s = s ?? "";
            return s.Length > 80 ? s.Substring(0, 80) + "..." : s;
        }
    }

    // The real fetcher: system proxy (or the one given), TLS 1.2, redirects only to allowed hosts, size and time limits.
    public sealed class PatchHttp : IFileFetcher
    {
        readonly List<string> extraHosts = new List<string>();
        readonly string proxyUrl;
        public int TimeoutMs = 30000;
        // Whole-transfer limit for large downloads.
        public int MaxTransferMinutes = 60;
        // 1.5 review: when above 0, the whole fetch (every redirect, the answer and the file) is given up after so many seconds,
        // also when the server sends a little now and then. For the small feed files.
        public int TotalSeconds;
        public const int FeedSeconds = 60;
        public const string TooLong = "The download took too long and was stopped.";

        public PatchHttp(IEnumerable<string> extraHosts, string proxyUrl)
        {
            if (extraHosts != null)
                foreach (string h in extraHosts)
                    if (!string.IsNullOrEmpty(h)) this.extraHosts.Add(h);
            this.proxyUrl = proxyUrl;
            try { ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072; }
            catch (Exception) { }
        }

        public static string UserAgent()
        {
            Version v = typeof(PatchHttp).Assembly.GetName().Version;
            return "PatchVice/" + (v == null ? "1.0" : v.ToString(3));
        }

        IWebProxy Proxy()
        {
            if (!string.IsNullOrEmpty(proxyUrl))
            {
                WebProxy p = new WebProxy(proxyUrl);
                p.Credentials = CredentialCache.DefaultCredentials;
                return p;
            }
            IWebProxy sys = WebRequest.DefaultWebProxy;
            if (sys != null) sys.Credentials = CredentialCache.DefaultCredentials;
            return sys;
        }

        public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
        {
            string current = url;
            DateTime giveUp = TotalSeconds > 0 ? DateTime.UtcNow.AddSeconds(TotalSeconds) : DateTime.MaxValue;
            for (int hop = 0; hop <= CatalogSourceRules.MaxRedirects; hop++)
            {
                string refuse = CatalogSourceRules.Refusal(current, extraHosts);
                if (refuse != null) throw new WebException(refuse);
                cancel.ThrowIfCancellationRequested();
                HttpWebRequest rq = (HttpWebRequest)WebRequest.Create(current);
                rq.AllowAutoRedirect = false;
                rq.UserAgent = UserAgent();
                rq.Timeout = TimeoutMs;
                rq.ReadWriteTimeout = TimeoutMs;
                rq.Proxy = Proxy();
                rq.Accept = "*/*";
                Timer stopper = null;
                if (TotalSeconds > 0)
                {
                    double left = (giveUp - DateTime.UtcNow).TotalMilliseconds;
                    if (left <= 0) throw new WebException(TooLong);
                    HttpWebRequest toStop = rq;
                    stopper = new Timer(delegate { try { toStop.Abort(); } catch (Exception) { } }, null, (int)Math.Min(left, int.MaxValue - 1), Timeout.Infinite);
                }
                try
                {
                HttpWebResponse rs;
                try { rs = (HttpWebResponse)rq.GetResponse(); }
                catch (WebException ex)
                {
                    if (DateTime.UtcNow >= giveUp) throw new WebException(TooLong);
                    rs = ex.Response as HttpWebResponse;
                    if (rs == null) throw new WebException("Could not reach " + new Uri(current).Host + ": " + ex.Message, ex);
                }
                using (rs)
                {
                    int code = (int)rs.StatusCode;
                    if (code >= 300 && code < 400)
                    {
                        string next = CatalogSourceRules.ResolveRedirect(current, rs.Headers["Location"]);
                        if (next == null) throw new WebException("The server sent a redirect without a usable address.");
                        current = next;
                        continue;
                    }
                    if (code != 200) throw new WebException("The server answered " + code + " " + rs.StatusDescription + " for " + new Uri(current).Host + ".");
                    long total = rs.ContentLength;
                    if (maxBytes > 0 && total > maxBytes) throw new WebException("The file is larger than allowed (" + total + " bytes).");
                    string dir = Path.GetDirectoryName(destFile);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    DateTime end = DateTime.UtcNow.AddMinutes(MaxTransferMinutes);
                    long done = 0;
                    using (Stream s = rs.GetResponseStream())
                    using (FileStream o = new FileStream(destFile, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        byte[] buf = new byte[81920];
                        int n;
                        DateTime lastReport = DateTime.MinValue;
                        while ((n = s.Read(buf, 0, buf.Length)) > 0)
                        {
                            cancel.ThrowIfCancellationRequested();
                            if (DateTime.UtcNow > end || DateTime.UtcNow >= giveUp) throw new WebException(TooLong);
                            done += n;
                            if (maxBytes > 0 && done > maxBytes) throw new WebException("The file is larger than allowed.");
                            o.Write(buf, 0, n);
                            if (progress != null && (DateTime.UtcNow - lastReport).TotalMilliseconds > 150)
                            {
                                lastReport = DateTime.UtcNow;
                                progress(done, total > 0 ? total : 0);
                            }
                        }
                    }
                    if (total > 0 && done != total) throw new WebException("The download ended early (" + done + " of " + total + " bytes).");
                    if (progress != null) progress(done, total > 0 ? total : done);
                    return;
                }
                }
                catch (Exception)
                {
                    // The stopper ended the request: say that, not the error of the broken connection.
                    if (TotalSeconds > 0 && DateTime.UtcNow >= giveUp) throw new WebException(TooLong);
                    throw;
                }
                finally { if (stopper != null) stopper.Dispose(); }
            }
            throw new WebException("Too many redirects.");
        }
    }
}
