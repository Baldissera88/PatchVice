namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Net;
    using System.Security.Cryptography;
    using System.Text;
    using System.Threading;

    // Plain HTTPS for GitHub (updates) and the vendor catalogs and downloads of Dell, HP and Lenovo. Only https, on the default port, without a user name.
    // GetText goes only to the allow-list. Download with a hash may go to any https host; without a hash only to the allow-list.
    // Every redirect is checked again. A cancelled call throws OperationCanceledException.
    public sealed class WebHttp : IQuarantineHttp
    {
        public const int MaxRedirects = 5;
        const int TextTimeoutMs = 20000;
        const int DownloadTimeoutMs = 60000;

        static readonly string[] Allowed = BuildAllowed();

        static string[] BuildAllowed()
        {
            List<string> l = new List<string>(NetSafety.GitHubHosts);
            l.AddRange(NetSafety.VendorHosts);
            return l.ToArray();
        }

        // The fixed allow-list: GitHub and the vendor hosts. The mirror hosts of the catalog policies come on top (see IsAllowListed).
        public static string[] AllowedHosts
        {
            get { return (string[])Allowed.Clone(); }
        }

        // ---------- address checks (no network) ----------

        static Uri ParseHttps(string url)
        {
            Uri u;
            // Some runtimes throw from TryCreate on odd text instead of saying no.
            try { if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return null; }
            catch (Exception) { return null; }
            if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !string.IsNullOrEmpty(u.UserInfo) || u.HostNameType != UriHostNameType.Dns) return null;
            return u;
        }

        // True for an https address on the default port, without a user name, on the allow-list.
        public static bool IsAllowListed(string url)
        {
            Uri u = ParseHttps(url);
            if (u == null) return false;
            string h = u.Host.ToLowerInvariant();
            foreach (string a in Allowed)
                if (h == a) return true;
            // An administrator's mirror of a vendor catalog (policy DellCatalogUrl, HpCatalogUrl, LenovoCatalogUrl).
            foreach (string m in Policy.MirrorHosts())
                if (h == m) return true;
            return false;
        }

        // True when the address may be asked. anyHttpsHost: any https host (a download with a hash), else the allow-list only.
        public static bool IsAllowed(string url, bool anyHttpsHost)
        {
            return anyHttpsHost ? ParseHttps(url) != null : IsAllowListed(url);
        }

        // Where a redirect from url leads, checked like the first address. Throws WebException when it leads anywhere else.
        public static string NextUrl(string url, string location, bool anyHttpsHost)
        {
            if (string.IsNullOrEmpty(location)) throw new WebException("The server sent a redirect without an address.");
            Uri next;
            bool ok;
            try { ok = Uri.TryCreate(new Uri(url), location.Trim(), out next); }
            catch (Exception) { throw new WebException("The server sent a redirect that cannot be read."); }
            if (!ok) throw new WebException("The server sent a redirect that cannot be read.");
            string s = next.AbsoluteUri;
            if (!IsAllowed(s, anyHttpsHost))
                throw new RefusedException("A request was sent on to " + next.Scheme + "://" + next.Host + ", which PatchVice does not trust, so it stopped.");
            return s;
        }

        // A redirect to an address that is not allowed. The result then has Status -1.
        sealed class RefusedException : WebException
        {
            public RefusedException(string message) : base(message) { }
        }

        static string Refusal(string url, bool anyHttpsHost)
        {
            Uri u;
            bool parsed = false;
            try { parsed = Uri.TryCreate(url, UriKind.Absolute, out u); }
            catch (Exception) { u = null; }
            if (!parsed || u == null) return "The address is not valid.";
            if (u.Scheme != Uri.UriSchemeHttps) return "PatchVice uses only https addresses.";
            if (anyHttpsHost) return "The address is not allowed.";
            return "The host " + u.Host + " is not on the list of hosts PatchVice may ask.";
        }

        // ---------- IHttp ----------

        public HttpResult GetText(string url, IDictionary<string, string> headers, long maxBytes, CancellationToken cancel)
        {
            HttpResult r = new HttpResult();
            r.FinalUrl = url;
            if (!IsAllowListed(url))
            {
                r.Status = -1;
                r.Error = Refusal(url, false);
                return r;
            }
            try
            {
                using (HttpWebResponse resp = Open(url, TextTimeoutMs, headers, false, cancel, r))
                {
                    Fill(r, resp);
                    using (Stream s = resp.GetResponseStream())
                    {
                        string text;
                        if (!ReadText(s, maxBytes, cancel, out text))
                        {
                            r.Status = 0;
                            r.Error = "The reply is larger than expected.";
                            return r;
                        }
                        r.Text = text;
                        r.Bytes = Encoding.UTF8.GetByteCount(text);
                    }
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex) { Fail(r, ex); }
            return r;
        }

        public HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel)
        {
            return Download(url, targetFile, expectedSha256, maxBytes, progress, cancel, null);
        }

        // With a quarantineFile a file that does not match the hash is moved there (Status -2) instead of being deleted.
        public HttpResult Download(string url, string targetFile, string expectedSha256, long maxBytes, Action<long, long> progress, CancellationToken cancel, string quarantineFile)
        {
            return DownloadCore(url, targetFile, expectedSha256, false, maxBytes, progress, cancel, quarantineFile);
        }

        // The same, checked with an MD5 value (32 hex characters), for a catalog that gives only MD5 (Dell). Use it only when the
        // catalog it came from was checked (Authenticode on the cab), and it is allowed on any https host like a SHA256 download.
        // HttpResult.Md5 and HttpResult.Sha256 both hold the real hashes of the file.
        public HttpResult DownloadMd5(string url, string targetFile, string expectedMd5, long maxBytes, Action<long, long> progress, CancellationToken cancel, string quarantineFile)
        {
            return DownloadCore(url, targetFile, expectedMd5, true, maxBytes, progress, cancel, quarantineFile);
        }

        HttpResult DownloadCore(string url, string targetFile, string expectedHash, bool md5Check, long maxBytes, Action<long, long> progress, CancellationToken cancel, string quarantineFile)
        {
            HttpResult r = new HttpResult();
            r.FinalUrl = url;
            bool hashed = !string.IsNullOrEmpty(expectedHash);
            if (hashed && !(md5Check ? IsHex32(expectedHash.Trim()) : IsHex64(expectedHash.Trim())))
            {
                r.Status = -1;
                r.Error = md5Check ? "The expected hash is not an MD5 value." : "The expected hash is not a SHA256 value.";
                return r;
            }
            if (!IsAllowed(url, hashed))
            {
                r.Status = -1;
                r.Error = Refusal(url, hashed) + (hashed ? "" : " Give the expected hash to download from other hosts.");
                return r;
            }
            if (string.IsNullOrEmpty(targetFile))
            {
                r.Status = -1;
                r.Error = "There is no target file.";
                return r;
            }
            string part = targetFile + "." + Guid.NewGuid().ToString("N").Substring(0, 8) + ".part";
            bool created = false;
            bool done = false;
            try
            {
                using (HttpWebResponse resp = Open(url, DownloadTimeoutMs, null, hashed, cancel, r))
                {
                    Fill(r, resp);
                    if (!r.Ok) return r;
                    if (maxBytes > 0 && resp.ContentLength > maxBytes)
                    {
                        r.Status = 0;
                        r.Error = "The download is larger than expected.";
                        return r;
                    }
                    string dir = Path.GetDirectoryName(Path.GetFullPath(targetFile));
                    Directory.CreateDirectory(dir);
                    using (SHA256 sha = SHA256.Create())
                    using (MD5 md5 = MD5.Create())
                    using (Stream src = resp.GetResponseStream())
                    {
                        long length = resp.ContentLength > 0 ? resp.ContentLength : 0;
                        long total = 0;
                        using (FileStream dst = new FileStream(part, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                        {
                            created = true;
                            byte[] buf = new byte[81920];
                            int n;
                            while ((n = src.Read(buf, 0, buf.Length)) > 0)
                            {
                                cancel.ThrowIfCancellationRequested();
                                total += n;
                                if (maxBytes > 0 && total > maxBytes)
                                {
                                    r.Status = 0;
                                    r.Error = "The download is larger than expected.";
                                    return r;
                                }
                                sha.TransformBlock(buf, 0, n, null, 0);
                                md5.TransformBlock(buf, 0, n, null, 0);
                                dst.Write(buf, 0, n);
                                if (progress != null) progress(total, length);
                            }
                            sha.TransformFinalBlock(buf, 0, 0);
                            md5.TransformFinalBlock(buf, 0, 0);
                        }
                        r.Bytes = total;
                        r.Sha256 = Hex(sha.Hash);
                        r.Md5 = Hex(md5.Hash);
                    }
                    if (hashed && !string.Equals(md5Check ? r.Md5 : r.Sha256, expectedHash.Trim(), StringComparison.OrdinalIgnoreCase))
                    {
                        r.Status = -2;
                        if (!string.IsNullOrEmpty(quarantineFile))
                        {
                            Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(quarantineFile)));
                            SafeIo.Commit(part, quarantineFile);
                            created = false;
                            r.Error = "The file does not match the expected " + (md5Check ? "MD5" : "SHA256") + ". It was kept to be checked.";
                        }
                        else r.Error = "The file does not match the expected " + (md5Check ? "MD5" : "SHA256") + ", so it was deleted.";
                        return r;
                    }
                    SafeIo.Commit(part, targetFile);
                    created = false;
                    done = true;
                }
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                Fail(r, ex);
                done = false;
            }
            finally
            {
                // Only the part file this call made is removed.
                if (created) try { File.Delete(part); } catch (Exception) { }
                if (!done && r.Ok) r.Status = 0;
            }
            return r;
        }

        // ---------- the way out ----------

        static HttpWebRequest Request(string url, int timeout, IDictionary<string, string> headers, string firstHost)
        {
            ServicePointManager.SecurityProtocol |= (SecurityProtocolType)3072;
            HttpWebRequest req = (HttpWebRequest)WebRequest.Create(url);
            req.UserAgent = "PatchVice/" + AppInfo.Version;
            req.Timeout = timeout;
            req.ReadWriteTimeout = timeout;
            // Redirects are followed by Open, so that each address is checked before it is asked.
            req.AllowAutoRedirect = false;
            IWebProxy proxy = WebRequest.GetSystemWebProxy();
            if (proxy != null) proxy.Credentials = CredentialCache.DefaultNetworkCredentials;
            req.Proxy = proxy;
            // Extra headers go only to the host that was asked first, never on to another host.
            if (headers != null && string.Equals(req.RequestUri.Host, firstHost, StringComparison.OrdinalIgnoreCase))
            {
                foreach (KeyValuePair<string, string> h in headers)
                {
                    if (string.IsNullOrEmpty(h.Key) || h.Value == null) continue;
                    if (string.Equals(h.Key, "Accept", StringComparison.OrdinalIgnoreCase)) req.Accept = h.Value;
                    else if (string.Equals(h.Key, "User-Agent", StringComparison.OrdinalIgnoreCase)) req.UserAgent = h.Value;
                    else req.Headers[h.Key] = h.Value;
                }
            }
            return req;
        }

        // Asks url and follows at most MaxRedirects redirects, each to an allowed address only.
        // Gives the answer for any status, also 4xx and 5xx, so the caller can read the status and headers.
        static HttpWebResponse Open(string url, int timeout, IDictionary<string, string> headers, bool anyHttpsHost, CancellationToken cancel, HttpResult r)
        {
            string firstHost = new Uri(url).Host;
            for (int hop = 0; hop <= MaxRedirects; hop++)
            {
                cancel.ThrowIfCancellationRequested();
                HttpWebRequest req = Request(url, timeout, headers, firstHost);
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException ex)
                {
                    resp = ex.Response as HttpWebResponse;
                    if (resp == null) throw;
                }
                r.FinalUrl = url;
                int code = (int)resp.StatusCode;
                if (code < 300 || code > 399 || code == 304) return resp;
                string location = resp.Headers["Location"];
                resp.Close();
                url = NextUrl(url, location, anyHttpsHost);
            }
            throw new WebException("The server sent too many redirects.");
        }

        static void Fill(HttpResult r, HttpWebResponse resp)
        {
            r.Status = (int)resp.StatusCode;
            foreach (string k in resp.Headers.AllKeys)
            {
                if (k != null) r.Headers[k] = resp.Headers[k];
            }
            if (!r.Ok) r.Error = "The server answered " + r.Status.ToString(CultureInfo.InvariantCulture) + " " + resp.StatusDescription + ".";
        }

        static void Fail(HttpResult r, Exception ex)
        {
            r.Status = 0;
            r.Error = ex.Message;
            if (ex is RefusedException) r.Status = -1;
        }

        // Reads UTF-8 text up to max bytes. False when the reply is longer.
        static bool ReadText(Stream s, long max, CancellationToken cancel, out string text)
        {
            text = null;
            using (MemoryStream ms = new MemoryStream())
            {
                byte[] buf = new byte[81920];
                int n;
                while ((n = s.Read(buf, 0, buf.Length)) > 0)
                {
                    cancel.ThrowIfCancellationRequested();
                    if (max > 0 && ms.Length + n > max) return false;
                    ms.Write(buf, 0, n);
                }
                text = new UTF8Encoding(false).GetString(ms.GetBuffer(), 0, (int)ms.Length);
                return true;
            }
        }

        static bool IsHex32(string s)
        {
            return s != null && s.Length == 32 && IsHexText(s);
        }

        static bool IsHex64(string s)
        {
            return s != null && s.Length == 64 && IsHexText(s);
        }

        static bool IsHexText(string s)
        {
            foreach (char c in s)
            {
                bool hex = (c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F');
                if (!hex) return false;
            }
            return true;
        }

        static string Hex(byte[] data)
        {
            StringBuilder b = new StringBuilder(data.Length * 2);
            foreach (byte x in data) b.Append(x.ToString("X2", CultureInfo.InvariantCulture));
            return b.ToString();
        }
    }
}
