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
    using System.Xml;

    // The answer to one call. Status 0: the host could not be reached.
    public sealed class CentralHttpReply
    {
        public int Status;
        public string Body;
        public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public string Header(string name)
        {
            string v;
            return Headers != null && Headers.TryGetValue(name, out v) ? v : null;
        }
    }

    // The wire to Azure Blob Storage. Tests replace it.
    public interface ICentralHttp
    {
        CentralHttpReply Send(string method, string url, IDictionary<string, string> headers, byte[] body);
    }

    // The real network. A redirect is not followed, and the call goes to a storage account address only.
    public sealed class HttpCentralHttp : ICentralHttp
    {
        const int TimeoutMs = 60000;

        public CentralHttpReply Send(string method, string url, IDictionary<string, string> headers, byte[] body)
        {
            if (!AzureAccountRules.IsStorageUrl(url)) throw new CentralException("PatchVice sends the sign-in only to an Azure storage account.");
            HttpWebRequest req = GraphHttp.Create(url, TimeoutMs);
            req.Method = method;
            if (headers != null)
                foreach (KeyValuePair<string, string> h in headers)
                    if (!string.Equals(h.Key, "Content-Type", StringComparison.OrdinalIgnoreCase)) req.Headers[h.Key] = h.Value;
            string type;
            if (headers == null || !headers.TryGetValue("Content-Type", out type)) type = "application/octet-stream";
            RawReply r;
            try { r = GraphHttp.Execute(req, body, type, CancellationToken.None); }
            catch (GraphException ex) { throw new CentralException(ex.Message); }
            CentralHttpReply reply = new CentralHttpReply();
            reply.Status = r.Status;
            reply.Body = r.Text;
            reply.Headers = r.Headers;
            return reply;
        }
    }

    // Which addresses are a storage account.
    public static class AzureAccountRules
    {
        // The blob hosts of the Azure clouds: public, US Government and China. Kept in this one place.
        public static readonly string[] BlobSuffixes =
        {
            NetSafety.BlobSuffix, ".blob.core.usgovcloudapi.net", ".blob.core.chinacloudapi.cn"
        };

        static readonly Regex RxAccount = new Regex(@"^[a-z0-9]{3,24}\z", RegexOptions.CultureInvariant);

        // An https address on the normal port, without a user name, whose host is <name> and one of the blob suffixes.
        public static bool IsStorageUrl(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !string.IsNullOrEmpty(u.UserInfo)) return false;
            string host = u.Host.ToLowerInvariant();
            foreach (string suffix in BlobSuffixes)
                if (host.EndsWith(suffix, StringComparison.Ordinal) && RxAccount.IsMatch(host.Substring(0, host.Length - suffix.Length))) return true;
            return false;
        }

        // "https://<name>.blob.core.windows.net" for the address of an account (nothing after the host), else null.
        public static string Normalize(string accountUrl)
        {
            string s = (accountUrl ?? "").Trim();
            if (!IsStorageUrl(s)) return null;
            Uri u = new Uri(s);
            if (u.AbsolutePath != "/" || u.Query.Length > 0 || u.Fragment.Length > 0) return null;
            return "https://" + u.Host.ToLowerInvariant();
        }
    }

    // A store in an Azure storage account, over the Blob REST interface with the sign-in of an administrator.
    // Containers: pv-status, pv-control, pv-config. Azure role assignments decide who may do what.
    public sealed class AzureCentralStore : ICentralStore
    {
        public const string ApiVersion = "2021-08-06";
        const int MaxPages = 500;

        public readonly string AccountUrl;
        readonly Func<string> token;
        readonly ICentralHttp http;

        public AzureCentralStore(string accountUrl, Func<string> tokenSource, ICentralHttp http)
        {
            AccountUrl = AzureAccountRules.Normalize(accountUrl);
            if (AccountUrl == null) throw new CentralException("That is not the address of an Azure storage account. " + CentralLocation.WhatIsAllowed);
            if (tokenSource == null) throw new ArgumentNullException("tokenSource");
            token = tokenSource;
            this.http = http ?? new HttpCentralHttp();
        }

        public string Describe()
        {
            return "Azure storage account " + AccountUrl;
        }

        public static string Container(CentralPart part)
        {
            return "pv-" + CentralNames.Folder(part);
        }

        string BlobUrl(CentralPart part, string name)
        {
            return AccountUrl + "/" + Container(part) + "/" + Uri.EscapeDataString(name);
        }

        public CentralFile Read(CentralPart part, string name)
        {
            CentralNames.Check(part, name);
            CentralHttpReply r = Call("GET", BlobUrl(part, name), null, null);
            if (r.Status == 404 && ErrorCode(r) != "ContainerNotFound") return null;
            if (r.Status != 200) throw Failure(r, part, false);
            string text = (r.Body ?? "").TrimStart('\uFEFF');
            CentralNames.CheckSize(part, Encoding.UTF8.GetByteCount(text));
            CentralFile f = new CentralFile();
            f.Name = name;
            f.Text = text;
            f.ETag = r.Header("ETag");
            f.ModifiedUtc = Time(r.Header("Last-Modified"));
            // Without a version a later save could not tell whether someone else saved first.
            if (string.IsNullOrEmpty(f.ETag)) throw new CentralException("Azure did not say which version of the file this is.");
            return f;
        }

        public void Write(CentralPart part, string name, string text, string ifMatch)
        {
            CentralNames.Check(part, name);
            byte[] body = new UTF8Encoding(false).GetBytes(text ?? "");
            CentralNames.CheckSize(part, body.Length);
            Dictionary<string, string> h = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            h["x-ms-blob-type"] = "BlockBlob";
            h["Content-Type"] = "application/json; charset=utf-8";
            if (ifMatch == null) h["If-None-Match"] = "*";
            else h["If-Match"] = ifMatch;
            CentralHttpReply r = Call("PUT", BlobUrl(part, name), h, body);
            if (r.Status != 201) throw Failure(r, part, true);
        }

        public void Delete(CentralPart part, string name)
        {
            CentralNames.Check(part, name);
            CentralHttpReply r = Call("DELETE", BlobUrl(part, name), null, null);
            if (r.Status == 404 && ErrorCode(r) != "ContainerNotFound") return;
            if (r.Status != 202) throw Failure(r, part, true);
        }

        public List<CentralEntry> List(CentralPart part)
        {
            List<CentralEntry> list = new List<CentralEntry>();
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.Ordinal);
            string marker = null;
            for (int page = 0; page < MaxPages; page++)
            {
                string url = AccountUrl + "/" + Container(part) + "?restype=container&comp=list";
                if (marker != null) url += "&marker=" + Uri.EscapeDataString(marker);
                CentralHttpReply r = Call("GET", url, null, null);
                if (r.Status != 200) throw Failure(r, part, false);
                marker = ReadPage(part, r.Body, list);
                if (string.IsNullOrEmpty(marker) || list.Count >= CentralNames.MaxListed || seen.ContainsKey(marker)) return list;
                seen[marker] = true;
            }
            return list;
        }

        // Adds the blobs of one page and gives the marker of the next one.
        static string ReadPage(CentralPart part, string body, List<CentralEntry> list)
        {
            XmlDocument doc = Xml(body);
            if (doc == null || doc.DocumentElement == null || doc.DocumentElement.Name != "EnumerationResults")
                throw new CentralException("The list Azure sent could not be read.");
            foreach (XmlNode blob in doc.SelectNodes("/EnumerationResults/Blobs/Blob"))
            {
                if (list.Count >= CentralNames.MaxListed) break;
                XmlElement name = blob["Name"];
                // An encoded name holds characters no file of PatchVice has.
                if (name == null || name.HasAttribute("Encoded") || !CentralNames.IsValid(part, name.InnerText)) continue;
                CentralEntry e = new CentralEntry();
                e.Name = name.InnerText;
                XmlElement p = blob["Properties"];
                if (p != null)
                {
                    XmlElement size = p["Content-Length"];
                    XmlElement time = p["Last-Modified"];
                    long n;
                    if (size != null && long.TryParse(size.InnerText, NumberStyles.None, CultureInfo.InvariantCulture, out n)) e.Size = n;
                    if (time != null) e.ModifiedUtc = Time(time.InnerText);
                }
                list.Add(e);
            }
            XmlElement next = doc.DocumentElement["NextMarker"];
            return next == null ? null : next.InnerText;
        }

        // No DTD and no outside references. Null when the text is not XML.
        static XmlDocument Xml(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            XmlReaderSettings s = new XmlReaderSettings();
            s.DtdProcessing = DtdProcessing.Prohibit;
            s.XmlResolver = null;
            s.CheckCharacters = false;
            try
            {
                XmlDocument doc = new XmlDocument();
                doc.XmlResolver = null;
                using (XmlReader r = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF')), s)) doc.Load(r);
                return doc;
            }
            catch (XmlException) { return null; }
        }

        static DateTime Time(string http)
        {
            DateTime d;
            return DateTime.TryParse(http, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d) ? d : DateTime.MinValue;
        }

        CentralHttpReply Call(string method, string url, Dictionary<string, string> headers, byte[] body)
        {
            // The token goes to the host of the configured account and nowhere else.
            if (!url.StartsWith(AccountUrl + "/", StringComparison.Ordinal)) throw new CentralException("The address is not in the storage account.");
            string t;
            try { t = token(); }
            catch (GraphException ex) { throw new CentralDeniedException(ex.Message); }
            if (string.IsNullOrEmpty(t)) throw new CentralDeniedException("You are not signed in. Sign in first.");
            Dictionary<string, string> h = headers ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            h["x-ms-version"] = ApiVersion;
            h["x-ms-date"] = DateTime.UtcNow.ToString("R", CultureInfo.InvariantCulture);
            h["Authorization"] = "Bearer " + t;
            CentralHttpReply r = http.Send(method, url, h, body);
            if (r == null || r.Status == 0) throw new CentralException(NetSafety.Unreachable(new Uri(AccountUrl).Host));
            return r;
        }

        // The error code of Azure, from the header or the XML body, or an empty text.
        static string ErrorCode(CentralHttpReply r)
        {
            string code = r.Header("x-ms-error-code");
            if (code == null)
            {
                XmlDocument doc = Xml(r.Body);
                XmlNode n = doc == null ? null : doc.SelectSingleNode("/Error/Code");
                code = n == null ? "" : n.InnerText;
            }
            return Regex.IsMatch(code, @"^[A-Za-z0-9]{1,80}\z") ? code : "";
        }

        static CentralException Failure(CentralHttpReply r, CentralPart part, bool write)
        {
            string code = ErrorCode(r);
            if (r.Status == 401)
                return new CentralDeniedException("The sign-in was not accepted. Sign in again. " + CentralNames.Denied(part, write));
            if (r.Status == 403)
            {
                // AuthorizationFailure is what the firewall of a storage account answers.
                string more = code == "AuthorizationFailure" ? " If you have the role, check that the firewall of the storage account allows this network." : "";
                return new CentralDeniedException(CentralNames.Denied(part, write) + more);
            }
            if (r.Status == 404)
                return new CentralNotSetUpException("The central store is not set up: the container " + Container(part) + " was not found.");
            if (r.Status == 409 || r.Status == 412) return new CentralConflictException(CentralNames.Changed);
            return new CentralException("Azure answered with error " + r.Status.ToString(CultureInfo.InvariantCulture) + (code.Length == 0 ? "" : " (" + code + ")") + ".");
        }
    }
}
