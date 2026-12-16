namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class CatalogSourceTests
    {
        public static void TestAllowList()
        {
            string[] none = new string[0];
            T.Check(CatalogSourceRules.IsAllowed("https://downloads.dell.com/catalog/CatalogIndexPC.cab", none), "dell");
            T.Check(CatalogSourceRules.IsAllowed("https://dl.dell.com/FOLDER/x.exe", none), "dl dell");
            T.Check(CatalogSourceRules.IsAllowed("https://hpia.hpcloud.hp.com/ref/8B41/x.cab", none), "hpia");
            T.Check(CatalogSourceRules.IsAllowed("https://ftp.hp.com/pub/softpaq/sp1/sp1.exe", none), "ftp.hp");
            T.Check(CatalogSourceRules.IsAllowed("https://ftp.ext.hp.com/pub/x", none), "ftp.ext.hp");
            T.Check(CatalogSourceRules.IsAllowed("https://download.lenovo.com/catalog/21HD_Win11.xml", none), "lenovo");
            T.Check(CatalogSourceRules.IsAllowed("https://DOWNLOADS.DELL.COM/x", none), "case");
            T.Check(!CatalogSourceRules.IsAllowed("http://downloads.dell.com/x", none), "http refused");
            T.Check(!CatalogSourceRules.IsAllowed("https://downloads.dell.com:8443/x", none), "port refused");
            T.Check(!CatalogSourceRules.IsAllowed("https://user:pw@downloads.dell.com/x", none), "user info refused");
            T.Check(!CatalogSourceRules.IsAllowed("https://evil.example.com/x", none), "other host");
            T.Check(!CatalogSourceRules.IsAllowed("https://downloads.dell.com.evil.com/x", none), "suffix trick");
            T.Check(!CatalogSourceRules.IsAllowed("https://evil.com/downloads.dell.com", none), "path trick");
            T.Check(!CatalogSourceRules.IsAllowed("https://10.0.0.1/x", none), "ip refused");
            T.Check(!CatalogSourceRules.IsAllowed("ftp://ftp.hp.com/x", none), "ftp scheme");
            T.Check(!CatalogSourceRules.IsAllowed("file:///c:/x", none), "file scheme");
            T.Check(!CatalogSourceRules.IsAllowed(null, none) && !CatalogSourceRules.IsAllowed("", none) && !CatalogSourceRules.IsAllowed("not a url", none), "junk");
            T.Check(CatalogSourceRules.IsAllowed("https://mirror.contoso.com/pv/x.cab", new string[] { "mirror.contoso.com" }), "mirror host");
            T.Check(!CatalogSourceRules.IsAllowed("https://mirror.contoso.com/pv/x.cab", none), "mirror not by default");
            T.Check(CatalogSourceRules.Refusal("http://x/", none).Contains("https"), "reason names https");
        }

        public static void TestRedirectAndVendorHost()
        {
            T.Equal("https://downloads.dell.com/b/c.cab", CatalogSourceRules.ResolveRedirect("https://downloads.dell.com/a/x", "/b/c.cab"), "relative");
            T.Equal("https://dl.dell.com/z", CatalogSourceRules.ResolveRedirect("https://downloads.dell.com/a/x", "https://dl.dell.com/z"), "absolute");
            T.Check(CatalogSourceRules.ResolveRedirect("https://downloads.dell.com/a", "") == null, "empty");
            // A redirect to a host that is not allowed is found by the rules before it is followed.
            string target = CatalogSourceRules.ResolveRedirect("https://downloads.dell.com/a", "https://evil.example.com/x");
            T.Check(!CatalogSourceRules.IsAllowed(target, null), "redirect to evil refused");
            string down = CatalogSourceRules.ResolveRedirect("https://downloads.dell.com/a", "http://downloads.dell.com/x");
            T.Check(!CatalogSourceRules.IsAllowed(down, null), "downgrade to http refused");
            T.Equal(Vendor.Dell, CatalogSourceRules.VendorForHost("downloads.dell.com"), "dell host");
            T.Equal(Vendor.HP, CatalogSourceRules.VendorForHost("hpia.hpcloud.hp.com"), "hp host");
            T.Equal(Vendor.Lenovo, CatalogSourceRules.VendorForHost("download.lenovo.com"), "lenovo host");
            T.Equal(Vendor.Unknown, CatalogSourceRules.VendorForHost("mirror.contoso.com"), "mirror");
        }

        public static void TestCacheKeyAndTtl()
        {
            string a = CatalogSourceRules.CacheKey("https://downloads.dell.com/catalog/CatalogIndexPC.cab");
            string b = CatalogSourceRules.CacheKey("https://downloads.dell.com/catalog/CatalogIndexPC.cab");
            string c = CatalogSourceRules.CacheKey("https://downloads.dell.com/catalog/CatalogPC.cab");
            T.Equal(a, b, "stable");
            T.Check(a != c, "different urls differ");
            T.Equal(32, a.Length, "length");
            foreach (char ch in a) T.Check(Uri.IsHexDigit(ch), "hex only");
            DateTime now = new DateTime(2026, 3, 12, 12, 0, 0);
            T.Check(CatalogSourceRules.IsFresh(now.AddHours(-23), now, TimeSpan.FromHours(24)), "23 h fresh");
            T.Check(!CatalogSourceRules.IsFresh(now.AddHours(-25), now, TimeSpan.FromHours(24)), "25 h old");
            T.Check(!CatalogSourceRules.IsFresh(now.AddHours(2), now, TimeSpan.FromHours(24)), "future file is not fresh");
        }

        public static void TestDecodeAndPick()
        {
            T.Equal("<a/>", CatalogSource.DecodeText(new byte[] { 0xEF, 0xBB, 0xBF, (byte)'<', (byte)'a', (byte)'/', (byte)'>' }), "utf8 bom");
            T.Equal("<a/>", CatalogSource.DecodeText(Encoding.Unicode.GetPreamble().Length == 2 ? Concat(Encoding.Unicode.GetPreamble(), Encoding.Unicode.GetBytes("<a/>")) : null), "utf16");
            T.Equal("æøå", CatalogSource.DecodeText(Encoding.UTF8.GetBytes("æøå")), "utf8 plain");
            List<string> files = new List<string> { "/x/readme.txt", "/x/Sub/CatalogPC.XML", "/x/other.xml" };
            T.Equal("/x/Sub/CatalogPC.XML", CatalogSource.Pick(files, "catalogpc.xml"), "named, case insensitive");
            T.Equal("/x/Sub/CatalogPC.XML", CatalogSource.Pick(files, null), "first xml");
            T.Check(CatalogSource.Pick(files, "nope.xml") == null, "missing name");
            T.Equal("/x/a.dat", CatalogSource.Pick(new List<string> { "/x/a.dat" }, null), "only file");
        }

        static byte[] Concat(byte[] a, byte[] b)
        {
            byte[] r = new byte[a.Length + b.Length];
            Array.Copy(a, r, a.Length);
            Array.Copy(b, 0, r, a.Length, b.Length);
            return r;
        }

        const string Url = "https://downloads.dell.com/catalog/Test.txt";

        static CatalogSource Make(string t, FakeFetcher f)
        {
            return new CatalogSource(Path.Combine(t, "cache"), new string[] { "mirror.contoso.com" }, f);
        }

        public static void TestCacheHitTtlAndRefresh()
        {
            string t = TestKit.TempDir();
            try
            {
                FakeFetcher f = new FakeFetcher();
                f.Files[Url] = Encoding.UTF8.GetBytes("one");
                CatalogSource s = Make(t, f);
                T.Equal("one", s.GetText(Url, CancellationToken.None), "first");
                T.Check(!s.LastFromCache, "first is from the network");
                f.Files[Url] = Encoding.UTF8.GetBytes("two");
                T.Equal("one", s.GetText(Url, CancellationToken.None), "second from cache");
                T.Check(s.LastFromCache && !s.LastStale, "cache flag");
                T.Equal(1, f.Fetched.Count, "one fetch");
                // Make the cache old.
                string file = Path.Combine(Path.Combine(t, "cache"), CatalogSourceRules.CacheKey(Url) + ".txt");
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddHours(-30));
                T.Equal("two", s.GetText(Url, CancellationToken.None), "old cache refetched");
                T.Equal(2, f.Fetched.Count, "second fetch");
                f.Files[Url] = Encoding.UTF8.GetBytes("three");
                s.ForceRefresh = true;
                T.Equal("three", s.GetText(Url, CancellationToken.None), "force refresh");
                s.ForceRefresh = false;
                s.Ttl = TimeSpan.FromMinutes(1);
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddMinutes(-5));
                f.Files[Url] = Encoding.UTF8.GetBytes("four");
                T.Equal("four", s.GetText(Url, CancellationToken.None), "short ttl");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestStaleCacheOnNetworkFailure()
        {
            string t = TestKit.TempDir();
            try
            {
                FakeFetcher f = new FakeFetcher();
                f.Files[Url] = Encoding.UTF8.GetBytes("one");
                CatalogSource s = Make(t, f);
                s.GetText(Url, CancellationToken.None);
                string file = Path.Combine(Path.Combine(t, "cache"), CatalogSourceRules.CacheKey(Url) + ".txt");
                File.SetLastWriteTimeUtc(file, DateTime.UtcNow.AddDays(-3));
                f.Fail = true;
                T.Equal("one", s.GetText(Url, CancellationToken.None), "stale copy used");
                T.Check(s.LastStale && s.LastFromCache, "stale flag");
                T.Check(s.LastWarning != null && s.LastWarning.Contains("could not be reached"), "warning in words");
                // No cache: the failure goes up.
                bool threw = false;
                try { s.GetText("https://downloads.dell.com/catalog/Other.txt", CancellationToken.None); } catch (IOException) { threw = true; }
                T.Check(threw, "no cache, network down: throws");
                // No temp file is left.
                foreach (string x in Directory.GetFiles(Path.Combine(t, "cache"))) T.Check(!x.EndsWith(".tmp"), "no temp file left");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestRefusedAddressNeverFetched()
        {
            string t = TestKit.TempDir();
            try
            {
                FakeFetcher f = new FakeFetcher();
                CatalogSource s = Make(t, f);
                bool threw = false;
                try { s.GetText("https://evil.example.com/x.xml", CancellationToken.None); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw && f.Fetched.Count == 0, "evil host: no request made");
                threw = false;
                try { s.Fetch("http://downloads.dell.com/x", Path.Combine(t, "o"), 10, null, CancellationToken.None); } catch (InvalidOperationException) { threw = true; }
                T.Check(threw && f.Fetched.Count == 0, "download over http refused");
                f.Files["https://mirror.contoso.com/a.txt"] = new byte[] { 65 };
                T.Equal("A", s.GetText("https://mirror.contoso.com/a.txt", CancellationToken.None), "mirror from constructor");
            }
            finally { TestKit.Delete(t); }
        }

        sealed class XmlExpand : IProcessRunner
        {
            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                File.WriteAllText(Path.Combine(workDir, "Inner.xml"), "<Manifest version=\"1\"/>");
                File.WriteAllText(Path.Combine(workDir, "readme.txt"), "x");
                ProcessResult r = new ProcessResult(); r.Started = true; return r;
            }
        }

        public static void TestCabXmlUnsignedMirrorAndVendorRefusal()
        {
            string t = TestKit.TempDir();
            IProcessRunner old = Cabinet.Runner;
            try
            {
                Cabinet.Runner = new XmlExpand();
                FakeFetcher f = new FakeFetcher();
                f.Files["https://mirror.contoso.com/c.cab"] = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
                f.Files["https://downloads.dell.com/c.cab"] = new byte[] { 1, 2, 3, 4, 5, 6, 7, 8, 9, 10 };
                CatalogSource s = Make(t, f);
                // Without the signature check the text comes back and the flag says nothing was checked.
                string xml = s.GetCabXml("https://mirror.contoso.com/c.cab", "inner.xml", false, CancellationToken.None);
                T.Equal("<Manifest version=\"1\"/>", xml, "inner file by name");
                T.Check(!s.LastSignatureChecked, "not checked");
                // A fake cab is not signed: a vendor host refuses it...
                bool threw = false;
                try { s.GetCabXml("https://downloads.dell.com/c.cab", null, true, CancellationToken.None); }
                catch (InvalidDataException ex) { threw = ex.Message.Contains("refused"); }
                T.Check(threw, "unsigned cab from the vendor host refused");
                string cached = Path.Combine(Path.Combine(t, "cache"), CatalogSourceRules.CacheKey("https://downloads.dell.com/c.cab") + ".cab");
                T.Check(!File.Exists(cached), "bad cab is not kept in the cache");
                // ...a mirror only when the setting allows it.
                threw = false;
                try { s.GetCabXml("https://mirror.contoso.com/c.cab", null, true, CancellationToken.None); } catch (InvalidDataException) { threw = true; }
                T.Check(threw, "mirror unsigned refused by default");
                s.AllowUnsignedMirror = true;
                xml = s.GetCabXml("https://mirror.contoso.com/c.cab", null, true, CancellationToken.None);
                T.Check(xml.Contains("Manifest"), "mirror accepted by setting");
                T.Check(!s.LastSignatureChecked && s.LastWarning != null, "warns about the unsigned mirror");
                // The unpack folder is removed.
                foreach (string d in Directory.GetDirectories(Path.Combine(t, "cache"))) T.Check(false, "unpack folder left: " + d);
            }
            finally { Cabinet.Runner = old; TestKit.Delete(t); }
        }
    }
}
