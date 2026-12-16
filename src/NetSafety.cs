namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // Rules for the network calls that carry a token, kept apart from the HTTP code so they can be tested.
    public static class NetSafety
    {
        public const string GraphHost = "graph.microsoft.com";
        public const string LoginHost = "login.microsoftonline.com";
        public const string BlobSuffix = ".blob.core.windows.net";

        // The hosts the three vendors publish catalogs and downloads on. WebHttp may ask them without a hash (a catalog), and a
        // download from them is still checked with SHA256 (or MD5 from a signed catalog) by the caller.
        public static readonly string[] VendorHosts =
        {
            "downloads.dell.com", "dl.dell.com",
            "hpia.hpcloud.hp.com", "ftp.hp.com", "ftp.ext.hp.com",
            "download.lenovo.com"
        };

        // The hosts a token never goes to but PatchVice may ask without a hash: GitHub (updates and releases) and the vendors.
        public static readonly string[] GitHubHosts =
        {
            "api.github.com", "github.com", "raw.githubusercontent.com", "objects.githubusercontent.com",
            "release-assets.githubusercontent.com", "codeload.github.com"
        };

        // True for an https address (default port, no user name) on one of the vendor hosts.
        public static bool IsVendorUrl(string url)
        {
            Uri u = Parse(url);
            if (u == null) return false;
            return Array.IndexOf(VendorHosts, u.Host.ToLowerInvariant()) >= 0;
        }

        // A token or a refresh token is only sent to Microsoft Graph and the Microsoft sign-in service, over HTTPS on the
        // default port, without a user name in the address.
        public static bool IsTokenUrl(string url)
        {
            Uri u = Parse(url);
            if (u == null) return false;
            return string.Equals(u.Host, GraphHost, StringComparison.OrdinalIgnoreCase) || string.Equals(u.Host, LoginHost, StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsGraphUrl(string url)
        {
            Uri u = Parse(url);
            return u != null && string.Equals(u.Host, GraphHost, StringComparison.OrdinalIgnoreCase);
        }

        // The upload address Intune gives: HTTPS and a host in Azure Blob Storage. No sign-in token ever goes there.
        public static bool IsBlobUrl(string url)
        {
            Uri u = Parse(url);
            if (u == null) return false;
            string h = u.Host.ToLowerInvariant();
            return h.Length > BlobSuffix.Length && h.EndsWith(BlobSuffix, StringComparison.Ordinal);
        }

        static Uri Parse(string url)
        {
            Uri u;
            if (string.IsNullOrEmpty(url) || !Uri.TryCreate(url, UriKind.Absolute, out u)) return null;
            if (u.Scheme != Uri.UriSchemeHttps || !u.IsDefaultPort || !string.IsNullOrEmpty(u.UserInfo)) return null;
            return u;
        }

        // The address for a log line: the host and path, and only the names of the query values, never the values
        // (a SAS address carries a signature, a filter can carry a name).
        public static string LogPath(string url)
        {
            if (string.IsNullOrEmpty(url)) return "";
            string t = url;
            if (t.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            {
                int slash = t.IndexOf('/', 8);
                t = slash < 0 ? "" : t.Substring(slash);
            }
            int q = t.IndexOf('?');
            if (q < 0) return t;
            StringBuilder b = new StringBuilder(t.Substring(0, q));
            string[] parts = t.Substring(q + 1).Split('&');
            bool first = true;
            foreach (string p in parts)
            {
                if (p.Length == 0) continue;
                int eq = p.IndexOf('=');
                b.Append(first ? '?' : '&').Append(eq < 0 ? p : p.Substring(0, eq));
                first = false;
            }
            return b.ToString();
        }

        // What to say when a host cannot be reached.
        public static string Unreachable(string host)
        {
            return "Could not reach " + host + ". Check the network, the proxy and the firewall (the proxy has to allow " + host + ") and try again.";
        }
    }

    // When to try a throttled or busy Microsoft Graph call again.
    public static class Retry
    {
        // Longest time one call may wait in all, over its retries.
        public const int BudgetSeconds = 60;
        public const int MaxAttempts = 5;

        public static bool IsRetryable(int status)
        {
            return status == 429 || status == 503 || status == 502 || status == 504;
        }

        // A POST may already have done its work when the answer is 502 or 504 (a second app would be made), so a POST is
        // tried again only for 429 and 503, where the service says it did not take the call.
        public static bool IsRetryable(string method, int status)
        {
            if (string.Equals(method, "POST", StringComparison.OrdinalIgnoreCase)) return status == 429 || status == 503;
            return IsRetryable(status);
        }

        // The Retry-After header: a number of seconds, or an HTTP date. Null when it is missing or makes no sense.
        public static TimeSpan? ParseRetryAfter(string header, DateTime nowUtc)
        {
            if (string.IsNullOrEmpty(header)) return null;
            string h = header.Trim();
            int sec;
            if (int.TryParse(h, NumberStyles.None, CultureInfo.InvariantCulture, out sec))
                return sec > 86400 ? (TimeSpan?)null : TimeSpan.FromSeconds(sec);
            DateTime when;
            if (DateTime.TryParse(h, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out when))
            {
                TimeSpan d = when - nowUtc.ToUniversalTime();
                if (d < TimeSpan.Zero) d = TimeSpan.Zero;
                return d.TotalSeconds > 86400 ? (TimeSpan?)null : d;
            }
            return null;
        }

        // How long to wait before attempt number attempt+1 (attempt counts from 0), or null when to give up: the wait the service
        // asks for would not fit in what is left of the budget. Without Retry-After it doubles from 2 seconds. A little random
        // time is added so many devices do not come back at the same second.
        public static TimeSpan? Delay(int attempt, TimeSpan? retryAfter, TimeSpan spent, Random rng)
        {
            if (attempt >= MaxAttempts - 1) return null;
            double baseSec = retryAfter.HasValue ? Math.Max(retryAfter.Value.TotalSeconds, 1) : Math.Min(2 * Math.Pow(2, attempt), 16);
            double jitter = (rng ?? new Random()).NextDouble() * Math.Min(1.0 + baseSec * 0.1, 3.0);
            double total = baseSec + jitter;
            if (spent.TotalSeconds + total > BudgetSeconds) return null;
            return TimeSpan.FromSeconds(total);
        }
    }

    // What went wrong with a Microsoft Graph call, in one short plain sentence. Never the raw answer of the service.
    public static class GraphErrors
    {
        // what: an action like "create the app", permission: "DeviceManagementApps.ReadWrite.All" (or null).
        public static string Explain(int status, string serviceMessage, string what, string permission)
        {
            what = string.IsNullOrEmpty(what) ? "do that" : what;
            string msg = Plain(serviceMessage, 200);
            string detail = msg == null ? "" : " Intune says: " + msg;
            switch (status)
            {
                case 429:
                    return "Intune is busy (too many requests), so PatchVice could not " + what + ". Try again in a minute.";
                case 502:
                case 503:
                case 504:
                    return "Intune is not answering right now (HTTP " + status.ToString(CultureInfo.InvariantCulture) + "), so PatchVice could not " + what + ". Try again in a minute.";
                case 401:
                    return "The sign-in has expired. Sign in again.";
                case 403:
                    return "Access denied: PatchVice could not " + what + ". An administrator has to consent to " + (string.IsNullOrEmpty(permission) ? "the permission" : permission) +
                        " for the app you signed in with, and your account needs an Intune role that can create and assign apps (Intune Administrator or Application Manager)." + detail;
                case 404:
                    return "Could not " + what + ": Intune did not find it.";
                case 400:
                    return "Intune refused to " + what + " (HTTP 400)." + detail;
            }
            if (status >= 300 && status < 400)
                return "Microsoft Graph sent PatchVice to another address, which it does not follow, so it could not " + what + ".";
            return "Could not " + what + " (HTTP " + status.ToString(CultureInfo.InvariantCulture) + (msg == null ? "" : ": " + msg) + ").";
        }

        // The message of the service in an error answer ({"error":{"message":"..."}}), or the plain text of the answer.
        public static string ServiceMessage(GraphResponse r)
        {
            if (r == null) return null;
            if (r.Json != null)
            {
                Dictionary<string, object> e = Json.Get(r.Json, "error") as Dictionary<string, object>;
                string m = e == null ? null : Json.Text(Json.Get(e, "message"));
                if (!string.IsNullOrEmpty(m)) return m;
            }
            return r.Text;
        }

        // The message of the service when it is plain text. JSON, HTML and long texts are dropped.
        public static string Plain(string s, int max)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            string t = s.Replace("\r", " ").Replace("\n", " ").Trim();
            if (t.Length == 0 || t[0] == '{' || t[0] == '[' || t[0] == '<') return null;
            if (t.IndexOf("\"_version\"", StringComparison.Ordinal) >= 0 || t.IndexOf("\":", StringComparison.Ordinal) >= 0) return null;
            return t.Length <= max ? t : t.Substring(0, Math.Max(0, max - 1)).TrimEnd() + "…";
        }

        // The text for the status bar: the sentence of a GraphException, or a short one for any other exception. Never JSON.
        public static string Sentence(Exception ex)
        {
            if (ex == null) return "Something went wrong.";
            string m = Plain(ex.Message, 300);
            if (m == null) return "Intune could not be reached.";
            return m;
        }

        // Joins problem sentences for the status bar. Each problem already ends with a full stop.
        public static string Join(IList<string> problems, int maxLength)
        {
            if (problems == null || problems.Count == 0) return "";
            StringBuilder b = new StringBuilder();
            foreach (string p in problems)
            {
                if (string.IsNullOrEmpty(p)) continue;
                if (b.Length > 0) b.Append(' ');
                b.Append(p.TrimEnd());
            }
            string s = b.ToString();
            return s.Length <= maxLength ? s : s.Substring(0, maxLength - 1).TrimEnd() + "…";
        }
    }
}
