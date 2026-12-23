namespace PatchVice
{
    using System;

    // 1.5.1: the page of the vendor that a person can read for an update PatchVice cannot check. Catalog text is untrusted:
    // only https on a vendor host, and never a file that would be the installer itself.
    public static class VendorPage
    {
        public const string LinkText = "Open the vendor's page";

        // The support sites of the three makers, which release notes point at; the download hosts come from CatalogSourceRules.
        static readonly string[] SupportHosts = { "www.dell.com", "support.hp.com", "support.lenovo.com" };
        static readonly string[] Files = { ".exe", ".msi", ".msu", ".cab", ".zip", ".inf", ".bin", ".xml", ".cva", ".ps1", ".bat", ".cmd" };

        // The address to open, or null.
        public static string Of(CatalogUpdate u)
        {
            if (u == null) return null;
            Uri a = CatalogSourceRules.ParseHttps(u.ReleaseNotesUrl);
            if (a == null || !CatalogSourceRules.IsAllowedHost(a.Host, SupportHosts)) return null;
            if (string.Equals(u.ReleaseNotesUrl, u.DownloadUrl, StringComparison.OrdinalIgnoreCase)) return null;
            string path = a.AbsolutePath.TrimEnd('/');
            foreach (string x in Files)
                if (path.EndsWith(x, StringComparison.OrdinalIgnoreCase)) return null;
            return a.AbsoluteUri;
        }
    }
}
