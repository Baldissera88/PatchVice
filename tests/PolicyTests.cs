namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // The typed policies of PatchVice (src/Policy.cs) with a fake registry, and the hosts WebHttp trusts.
    public static class PolicyTests
    {
        static Dictionary<string, object> fake;

        static void With(Dictionary<string, object> values, Action body)
        {
            Func<string, object> saved = Policy.Source;
            fake = values;
            try
            {
                Policy.Source = delegate (string n) { object v; return fake.TryGetValue(n, out v) ? v : null; };
                body();
            }
            finally { Policy.Source = saved; }
        }

        public static void TestDefaults()
        {
            With(new Dictionary<string, object>(), delegate
            {
                T.Check(!Policy.ReadOnly && !Policy.DisableBiosUpdates && !Policy.RequireAcPower, "policy: nothing is on by default");
                T.Check(Policy.AllowedKinds == null && Policy.AllowedKindList == null, "policy: AllowedKinds is not set");
                T.Check(Policy.AllowsKind("bios") && Policy.AllowsKind(UpdateKind.Driver) && Policy.AllowsKind(UpdateKind.Other), "policy: every kind is allowed by default");
                T.Check(Policy.DellCatalogUrl == null && Policy.HpCatalogUrl == null && Policy.LenovoCatalogUrl == null, "policy: no mirrors by default");
                T.Equal(0, Policy.MirrorHosts().Count, "policy: no mirror hosts");
            });
        }

        public static void TestSwitches()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d[PolicyNames.ReadOnly] = 1;
            d[PolicyNames.DisableBiosUpdates] = 1;
            d[PolicyNames.RequireAcPower] = 1;
            With(d, delegate
            {
                T.Check(Policy.ReadOnly && Policy.DisableBiosUpdates && Policy.RequireAcPower, "policy: switches read");
                T.Check(!Policy.AllowsKind("bios") && !Policy.AllowsKind(UpdateKind.Bios), "policy: DisableBiosUpdates refuses bios");
                T.Check(Policy.AllowsKind(UpdateKind.Driver), "policy: drivers stay");
            });
        }

        public static void TestAllowedKinds()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d[PolicyNames.AllowedKinds] = " Driver, firmware ;DOCKS, nonsense, driver ";
            With(d, delegate
            {
                string[] l = Policy.AllowedKindList;
                T.Equal("driver,firmware,dock", string.Join(",", l), "policy: kinds parsed, lower case, no duplicates");
                T.Check(Policy.AllowsKind("driver") && Policy.AllowsKind(UpdateKind.Dock) && Policy.AllowsKind(UpdateKind.Firmware), "policy: named kinds allowed");
                T.Check(!Policy.AllowsKind(UpdateKind.Bios) && !Policy.AllowsKind(UpdateKind.Software) && !Policy.AllowsKind(UpdateKind.Other), "policy: other kinds refused");
            });
            d[PolicyNames.AllowedKinds] = "bios";
            d[PolicyNames.DisableBiosUpdates] = 1;
            With(d, delegate { T.Check(!Policy.AllowsKind("bios"), "policy: DisableBiosUpdates wins over AllowedKinds"); });
            d.Clear();
            d[PolicyNames.AllowedKinds] = "junk";
            With(d, delegate
            {
                T.Equal(0, Policy.AllowedKindList.Length, "policy: only unknown words gives an empty list");
                T.Check(!Policy.AllowsKind("driver"), "policy: an empty list allows nothing");
            });
        }

        public static void TestCatalogUrls()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d[PolicyNames.DellCatalogUrl] = "https://mirror.example.com/dell/CatalogIndexPC.cab";
            d[PolicyNames.HpCatalogUrl] = "http://insecure.example.com/hp";
            d[PolicyNames.LenovoCatalogUrl] = "https://user:pw@evil.example.com/x";
            With(d, delegate
            {
                T.Equal("https://mirror.example.com/dell/CatalogIndexPC.cab", Policy.DellCatalogUrl, "policy: https mirror is kept");
                T.Equal(null, Policy.HpCatalogUrl, "policy: http mirror is refused");
                T.Equal(null, Policy.LenovoCatalogUrl, "policy: an address with a user name is refused");
                T.Equal("https://mirror.example.com/dell/CatalogIndexPC.cab", Policy.CatalogUrl(Vendor.Dell), "policy: CatalogUrl(Dell)");
                T.Equal(null, Policy.CatalogUrl(Vendor.Unknown), "policy: CatalogUrl(Unknown)");
                T.Check(WebHttp.IsAllowListed("https://mirror.example.com/dell/file.cab"), "http: the mirror host is trusted");
                T.Check(!WebHttp.IsAllowListed("https://insecure.example.com/hp"), "http: a refused mirror is not trusted");
            });
            With(new Dictionary<string, object>(), delegate { T.Check(!WebHttp.IsAllowListed("https://mirror.example.com/dell/file.cab"), "http: without the policy the host is not trusted"); });
        }

        public static void TestVendorHosts()
        {
            string[] good = { "https://downloads.dell.com/catalog/CatalogIndexPC.cab", "https://dl.dell.com/FOLDER/x.exe", "https://hpia.hpcloud.hp.com/ref/8a1c/8a1c_64_11.0.22631.cab",
                "https://ftp.hp.com/pub/softpaq/sp1/sp1.exe", "https://ftp.ext.hp.com/pub/softpaq/sp2.exe", "https://download.lenovo.com/catalog/20XW_Win11.xml" };
            foreach (string u in good)
            {
                T.Check(WebHttp.IsAllowListed(u), "http: vendor host allowed " + u);
                T.Check(NetSafety.IsVendorUrl(u), "netsafety: vendor url " + u);
                T.Check(!NetSafety.IsTokenUrl(u), "netsafety: no token to " + u);
            }
            string[] bad = { "http://downloads.dell.com/x", "https://downloads.dell.com.evil.example/x", "https://evil.example/downloads.dell.com", "https://user@dl.dell.com/x", "https://dl.dell.com:8443/x" };
            foreach (string u in bad) T.Check(!WebHttp.IsAllowListed(u) && !NetSafety.IsVendorUrl(u), "http: refused " + u);
            T.Check(WebHttp.IsAllowListed("https://api.github.com/repos/Baldissera88/PatchVice/releases/latest"), "http: GitHub stays allowed");
            T.Check(NetSafety.IsTokenUrl("https://graph.microsoft.com/beta/deviceManagement/managedDevices") && NetSafety.IsTokenUrl("https://login.microsoftonline.com/x/oauth2/v2.0/token"), "netsafety: Graph and login take tokens");
        }

        public static void TestHashedDownloadIsRefusedBeforeTheNetwork()
        {
            WebHttp http = new WebHttp();
            string file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pv-never-" + Guid.NewGuid().ToString("N"));
            HttpResult r = http.Download("https://dl.dell.com/x.exe", file, "not a hash", 0, null, System.Threading.CancellationToken.None);
            T.Check(r.Status == -1 && r.Error != null && r.Error.Contains("SHA256"), "download: a bad SHA256 value is refused");
            r = http.DownloadMd5("https://dl.dell.com/x.exe", file, new string('a', 64), 0, null, System.Threading.CancellationToken.None, null);
            T.Check(r.Status == -1 && r.Error != null && r.Error.Contains("MD5"), "download: a SHA256 value is not an MD5");
            r = http.Download("http://dl.dell.com/x.exe", file, new string('a', 64), 0, null, System.Threading.CancellationToken.None);
            T.Check(r.Status == -1, "download: http is refused");
            r = http.Download("https://vendor.example.com/x.exe", file, null, 0, null, System.Threading.CancellationToken.None);
            T.Check(r.Status == -1 && !System.IO.File.Exists(file), "download: another host without a hash is refused");
        }
    }
}
