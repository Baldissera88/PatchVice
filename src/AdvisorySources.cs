namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // Gives the text of one https address, from a cache that is fresh for ttl. The real one is AdvisoryHttpFetcher; tests give a fake.
    public interface IAdvisoryFetcher
    {
        // Throws when the address is refused or cannot be read.
        string GetText(string url, TimeSpan ttl, CancellationToken cancel);
    }

    // The addresses and hosts of the advisory sources. Only these hosts are asked for advisory data; the vendor catalog allow-list is not widened.
    public static class AdvisorySources
    {
        public const string KevUrl = "https://www.cisa.gov/sites/default/files/feeds/known_exploited_vulnerabilities.json";
        public const string IntelTreeUrl = "https://api.github.com/repos/intel/security-center/git/trees/main?recursive=1";
        public const string IntelRawBase = "https://raw.githubusercontent.com/intel/security-center/main/";
        public const string CveRawBase = "https://raw.githubusercontent.com/CVEProject/cvelistV5/main/cves/";

        public static readonly string[] Hosts = { "www.cisa.gov", "raw.githubusercontent.com", "api.github.com" };

        public static bool IsAllowed(string url)
        {
            Uri u = CatalogSourceRules.ParseHttps(url);
            if (u == null) return false;
            return Array.IndexOf(Hosts, u.Host.TrimEnd('.').ToLowerInvariant()) >= 0;
        }

        // The page of an advisory people can open (https only), or null.
        public static string PageUrl(Advisory a)
        {
            if (a == null || string.IsNullOrEmpty(a.Id)) return null;
            string id = a.Id.ToUpperInvariant();
            if (AdvisoryExtractor.IsCveId(id)) return "https://www.cve.org/CVERecord?id=" + id;
            if (id.StartsWith("INTEL-SA-", StringComparison.Ordinal)) return "https://www.intel.com/content/www/us/en/security-center/advisory/" + id.ToLowerInvariant() + ".html";
            if (id.StartsWith("LEN-", StringComparison.Ordinal)) return "https://support.lenovo.com/product_security/" + id;
            // Dell and HP bulletins have no address that can be built from the id: use the first CVE.
            if (a.Cves != null && a.Cves.Count > 0 && AdvisoryExtractor.IsCveId(a.Cves[0])) return "https://www.cve.org/CVERecord?id=" + a.Cves[0].ToUpperInvariant();
            return null;
        }

        public static bool IsHttps(string url)
        {
            Uri u;
            return !string.IsNullOrEmpty(url) && Uri.TryCreate(url, UriKind.Absolute, out u) && u.Scheme == Uri.UriSchemeHttps && string.IsNullOrEmpty(u.UserInfo);
        }
    }

    // The real fetcher: https to the three advisory hosts only, cached in its own folder.
    public sealed class AdvisoryHttpFetcher : IAdvisoryFetcher
    {
        readonly CatalogSource source;
        readonly object gate = new object();

        public AdvisoryHttpFetcher(string cacheFolder, string proxyUrl)
            : this(cacheFolder, new PatchHttp(AdvisorySources.Hosts, proxyUrl))
        {
        }

        // With another transport (tests).
        public AdvisoryHttpFetcher(string cacheFolder, IFileFetcher transport)
        {
            source = new CatalogSource(cacheFolder, AdvisorySources.Hosts, transport);
            source.MaxTextBytes = 16L * 1024 * 1024;
        }

        public bool ForceRefresh
        {
            get { return source.ForceRefresh; }
            set { source.ForceRefresh = value; }
        }

        public string GetText(string url, TimeSpan ttl, CancellationToken cancel)
        {
            if (!AdvisorySources.IsAllowed(url)) throw new InvalidOperationException("The host of " + NetSafety.LogPath(url) + " is not allowed for advisories.");
            lock (gate)
            {
                source.Ttl = ttl;
                return source.GetText(url, cancel);
            }
        }

        // The cache folder for advisories under a catalog cache folder.
        public static string FolderUnder(string cacheFolder)
        {
            return Path.Combine(cacheFolder, "advisories");
        }
    }
}
