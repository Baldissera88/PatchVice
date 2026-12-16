namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // Tests for the F1a platform pieces: Json, Settings, Policy, SafeIo, WebHttp and AppInfo. No network, no real registry writes.
    public static class PlatformTests
    {
        public static void Run()
        {
            JsonRoundTrip();
            JsonEscapes();
            JsonWriterForms();
            JsonDeepNesting();
            SettingsReadOnly();
            PolicyFakeSource();
            SafeIoFiles();
            WebHttpUrlChecks();
            WebHttpRedirects();
            WebHttpRefusals();
            AppInfoFacts();
        }

        static Dictionary<string, object> Obj(object v)
        {
            return v as Dictionary<string, object>;
        }

        static void JsonRoundTrip()
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("name", "Example Notes");
            w.Num("size", 48213504L);
            w.Num("ratio", 0.5);
            w.Bool("on", true);
            w.Null("none");
            w.Raw("raw", "{\"a\":[1,2]}");
            w.BeginArray("list").Str(null, "x").Num(null, 7L).End();
            w.Begin("inner").Str("k", "v").End();
            w.End();
            string text = w.ToString();

            bool complete;
            Dictionary<string, object> d = Obj(Json.Parse(text, out complete));
            T.Check(complete && d != null, "json: output parses completely");
            T.Equal("Example Notes", Json.Text(d["name"]), "json: string");
            T.Equal(48213504L, Json.Long(d["size"]), "json: long");
            T.Equal("0.5", Json.Text(d["ratio"]), "json: double");
            T.Equal("true", Json.Text(d["on"]), "json: bool");
            T.Check(d.ContainsKey("none") && d["none"] == null, "json: Null writes null");
            Dictionary<string, object> raw = Obj(d["raw"]);
            T.Check(raw != null && ((List<object>)raw["a"]).Count == 2, "json: Raw is kept as it is");
            List<object> list = d["list"] as List<object>;
            T.Check(list != null && list.Count == 2 && (string)list[0] == "x" && (long)list[1] == 7L, "json: array");
            T.Equal("v", Json.Text(Obj(d["inner"])["k"]), "json: nested object");
            T.Equal("Example Notes", Json.Text(Json.Get(d, "NAME")), "json: keys are case-insensitive");
            T.Check(text.IndexOf('\n') > 0, "json: default output is indented");

            JsonWriter c = new JsonWriter(true);
            c.Begin(null).Str("a", "b").Num("n", 1L).BeginArray("l").Num(null, 1L).Num(null, 2L).End().Begin("o").End().End();
            T.Equal("{\"a\":\"b\",\"n\":1,\"l\":[1,2],\"o\":{}}", c.ToString(), "json: compact output");

            T.Check(Json.Parse("{\"a\":1") != null && !Complete("{\"a\":1"), "json: cut-off text is not complete");
            T.Check(!Complete("{\"a\":1} x"), "json: trailing text is not complete");
            T.Check(Json.Parse(null) == null, "json: null text");
            T.Equal(null, Json.Long("abc"), "json: Long of text that is no number");
            T.Equal(12L, Json.Long(" 12 "), "json: Long of numeric text");
        }

        static bool Complete(string s)
        {
            bool c;
            Json.Parse(s, out c);
            return c;
        }

        static void JsonEscapes()
        {
            string tricky = "line1\nline2\r\n\ttab \"quote\" back\\slash \u0001 \b \f unicode \u00E9\u4E2D end";
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Str("s", tricky).End();
            string text = w.ToString();
            T.Check(text.IndexOf('\n') < 0 && text.IndexOf('\t') < 0, "json: control characters are escaped in the output");
            T.Check(text.IndexOf("\\u0001", StringComparison.Ordinal) > 0, "json: low control character as \\u escape");
            Dictionary<string, object> d = Obj(Json.Parse(text));
            T.Equal(tricky, (string)d["s"], "json: string with escapes round trip");

            T.Equal("a\"b", (string)Json.Parse("\"a\\\"b\""), "json: parse escaped quote");
            T.Equal("A\u00E9", (string)Json.Parse("\"\\u0041\\u00e9\""), "json: parse \\u escapes");
            T.Equal("a/b", (string)Json.Parse("\"a\\/b\""), "json: parse escaped slash");
            T.Equal("null", JsonWriter.Quote(null), "json: Quote(null)");
        }

        static void JsonWriterForms()
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Num("nan", double.NaN).Num("big", 1.5e10).Raw("empty", null).Str("n", null).End();
            Dictionary<string, object> d = Obj(Json.Parse(w.ToString()));
            T.Check(d != null && d["nan"] == null, "json: NaN is written as null");
            T.Equal(15000000000L, Json.Long(d["big"]), "json: double that is whole reads as long");
            T.Check(d["empty"] == null && d["n"] == null, "json: empty Raw and null Str are null");
        }

        static void JsonDeepNesting()
        {
            int ok = 30;
            string good = new string('[', ok) + new string(']', ok);
            T.Check(Complete(good), "json: nesting of 30 is read");

            int deep = 5000;
            string arrays = new string('[', deep) + new string(']', deep);
            T.Check(!Complete(arrays), "json: deep arrays are refused");
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < deep; i++) b.Append("{\"a\":");
            b.Append("1");
            for (int i = 0; i < deep; i++) b.Append('}');
            T.Check(!Complete(b.ToString()), "json: deep objects are refused");

            string text = Json.Text(NestedList(200));
            T.Check(text != null && text.Length < 2000, "json: Text of a deep value stops");
        }

        static object NestedList(int depth)
        {
            List<object> l = new List<object>();
            if (depth > 0) l.Add(NestedList(depth - 1));
            return l;
        }

        static void SettingsReadOnly()
        {
            bool before = Settings.ReadOnly;
            Settings.ReadOnly = true;
            try
            {
                string name = "PlatformTestsOnly" + Guid.NewGuid().ToString("N");
                Settings.Set(name, "value");
                Settings.SetBool(name + "b", true);
                Settings.SetList(name + "l", new List<string>(new string[] { "a", "b" }));
                Settings.Remove(name);
                Settings.ResetAll();
                T.Equal("fallback", Settings.Get(name, "fallback"), "settings: ReadOnly Set writes nothing");
                T.Equal(null, Settings.Get(name), "settings: ReadOnly Get without fallback");
                T.Check(Settings.GetBool(name + "b", false) == false, "settings: ReadOnly SetBool writes nothing");
                T.Check(Settings.GetList(name + "l").Count == 0, "settings: ReadOnly SetList writes nothing");
                T.Equal(7, Settings.GetInt(name + "i", 7, 1, 10), "settings: GetInt fallback");
                T.Equal(@"HKEY_CURRENT_USER\Software\PatchVice", Settings.Location, "settings: Location");
            }
            finally { Settings.ReadOnly = before; }
        }

        static void PolicyFakeSource()
        {
            Func<string, object> saved = Policy.Source;
            try
            {
                Dictionary<string, object> fake = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
                fake[PolicyNames.DisableUpdateCheck] = 1;
                fake[PolicyNames.DisableUsageData] = 0;
                fake[PolicyNames.DisableGraphSignIn] = "1";
                fake[PolicyNames.GraphTenant] = "  example.onmicrosoft.com  ";
                fake[PolicyNames.GraphClientId] = "   ";
                fake[PolicyNames.GraphClientId + "2"] = 5;
                Policy.Source = delegate (string n)
                {
                    object v;
                    return fake.TryGetValue(n, out v) ? v : null;
                };
                T.Check(Policy.IsOn(PolicyNames.DisableUpdateCheck), "policy: DWORD 1 is on");
                T.Check(!Policy.IsOn(PolicyNames.DisableUsageData), "policy: DWORD 0 is off");
                T.Check(!Policy.IsOn(PolicyNames.DisableGraphSignIn), "policy: text is not a DWORD");
                T.Check(!Policy.IsOn(PolicyNames.ReadOnly), "policy: missing is off");
                T.Check(!Policy.IsOn(null), "policy: null name is off");
                T.Equal("example.onmicrosoft.com", Policy.Text(PolicyNames.GraphTenant), "policy: text is trimmed");
                T.Equal(null, Policy.Text(PolicyNames.GraphClientId), "policy: blank text is null");
                T.Equal(null, Policy.Text(PolicyNames.GraphClientId + "2"), "policy: a DWORD is not text");
                T.Equal(null, Policy.Text(PolicyNames.DellCatalogUrl), "policy: missing text is null");
                T.Check(Policy.Has(PolicyNames.DisableUsageData), "policy: Has for a set value");
                T.Check(!Policy.Has(PolicyNames.RequireAcPower), "policy: Has for a missing value");

                Policy.Source = delegate (string n) { throw new InvalidOperationException("broken"); };
                T.Check(!Policy.IsOn(PolicyNames.DisableUpdateCheck) && !Policy.Has("x") && Policy.Text("x") == null, "policy: a failing source counts as not set");
                Policy.Source = null;
                T.Check(!Policy.IsOn(PolicyNames.DisableUpdateCheck), "policy: no source counts as not set");
            }
            finally { Policy.Source = saved; }
        }

        static void SafeIoFiles()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-platform-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            try
            {
                string file = Path.Combine(dir, "sub", "a.json");
                SafeIo.WriteAtomic(file, "one", new UTF8Encoding(false));
                SafeIo.WriteAtomic(file, "two", new UTF8Encoding(false));
                T.Equal("two", File.ReadAllText(file), "safeio: atomic write replaces the file");
                T.Equal(1, Directory.GetFiles(Path.GetDirectoryName(file)).Length, "safeio: no temp file is left");
                T.Equal(3, SafeIo.ReadLimited(file, 10).Length, "safeio: ReadLimited reads a small file");
                bool refused = false;
                try { SafeIo.ReadLimited(file, 2); }
                catch (InvalidDataException) { refused = true; }
                T.Check(refused, "safeio: ReadLimited refuses a large file");

                string moved = SafeIo.Quarantine(file);
                T.Check(moved != null && File.Exists(moved) && !File.Exists(file), "safeio: Quarantine moves the file aside");

                T.Equal("'=1+1", SafeIo.CsvCell("=1+1", ","), "safeio: csv formula guard");
                T.Equal("\"a,b\"", SafeIo.CsvCell("a,b", ","), "safeio: csv quotes a comma");
                T.Equal("\"say \"\"hi\"\"\"", SafeIo.CsvCell("say \"hi\"", ","), "safeio: csv doubles quotes");
                T.Equal("", SafeIo.CsvCell(null, ","), "safeio: csv null");

                byte[] data = new byte[100];
                bool limited = false;
                try
                {
                    using (Stream s = SafeIo.Limit(new MemoryStream(data), 50))
                    {
                        byte[] buf = new byte[200];
                        while (s.Read(buf, 0, buf.Length) > 0) { }
                    }
                }
                catch (InvalidDataException) { limited = true; }
                T.Check(limited, "safeio: Limit stops a large stream");
            }
            finally
            {
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        static void WebHttpUrlChecks()
        {
            string[] good =
            {
                "https://api.github.com/repos/Baldissera88/PatchVice/releases/latest",
                "https://github.com/Baldissera88/PatchVice",
                "https://raw.githubusercontent.com/Baldissera88/PatchVice/main/CHANGELOG.md",
                "https://objects.githubusercontent.com/abc",
                "https://release-assets.githubusercontent.com/abc",
                "https://codeload.github.com/Baldissera88/PatchVice/zip/refs/tags/v1.0.0",
                "https://downloads.dell.com/catalog/CatalogIndexPC.cab",
                "https://dl.dell.com/FOLDER/1/setup.exe",
                "https://hpia.hpcloud.hp.com/ref/platformList.cab",
                "https://ftp.hp.com/pub/softpaq/sp1/sp1.exe",
                "https://ftp.ext.hp.com/pub/softpaq/sp1/sp1.exe",
                "https://download.lenovo.com/catalog/20XW_Win11.xml",
                "HTTPS://API.GITHUB.COM/x"
            };
            foreach (string u in good) T.Check(WebHttp.IsAllowListed(u), "http: allowed " + u);

            string[] bad =
            {
                "http://api.github.com/x",
                "https://example.com/x",
                "https://github.com.example.com/x",
                "https://example.com/github.com",
                "https://notgithub.com/x",
                "https://evil.githubusercontent.com/x",
                "https://user@github.com/x",
                "https://github.com:8443/x",
                "ftp://github.com/x",
                "file:///c:/x",
                "//github.com/x",
                "github.com/x",
                "https://127.0.0.1/x",
                "",
                null
            };
            foreach (string u in bad) T.Check(!WebHttp.IsAllowListed(u), "http: refused " + (u ?? "null"));

            T.Check(WebHttp.IsAllowed("https://vendor.example.com/setup.exe", true), "http: any https host with a hash");
            T.Check(!WebHttp.IsAllowed("https://vendor.example.com/setup.exe", false), "http: other host without a hash");
            T.Check(!WebHttp.IsAllowed("http://vendor.example.com/setup.exe", true), "http: http is refused even with a hash");
            T.Check(!WebHttp.IsAllowed("https://u:p@vendor.example.com/setup.exe", true), "http: user name refused with a hash");
            T.Check(WebHttp.AllowedHosts.Length == 12, "http: twelve allowed hosts (GitHub and the vendors)");
        }

        static string Next(string url, string loc, bool any)
        {
            try { return WebHttp.NextUrl(url, loc, any); }
            catch (System.Net.WebException) { return null; }
        }

        static void WebHttpRedirects()
        {
            string from = "https://github.com/a/b/releases/download/v1/x.msi";
            T.Equal("https://objects.githubusercontent.com/x?y=1", Next(from, "https://objects.githubusercontent.com/x?y=1", false), "redirect: to an allowed host");
            T.Equal("https://github.com/other", Next(from, "/other", false), "redirect: relative address");
            T.Equal(null, Next(from, "https://example.com/x", false), "redirect: to another host is refused");
            T.Equal(null, Next(from, "http://github.com/x", false), "redirect: to http is refused");
            T.Equal(null, Next(from, "http://example.com/x", true), "redirect: to http is refused with a hash too");
            T.Equal("https://vendor.example.com/x", Next(from, "https://vendor.example.com/x", true), "redirect: other https host with a hash");
            T.Equal(null, Next(from, "", false), "redirect: no address");
            T.Equal(null, Next(from, null, false), "redirect: null address");
            T.Equal(null, Next(from, "https://github.com:444/x", false), "redirect: other port is refused");
        }

        static void WebHttpRefusals()
        {
            WebHttp http = new WebHttp();
            CancellationToken none = CancellationToken.None;

            HttpResult r = http.GetText("http://api.github.com/x", null, 1000, none);
            T.Equal(-1, r.Status, "get: http is refused");
            T.Check(!r.Ok && !string.IsNullOrEmpty(r.Error) && r.Text == null, "get: refused result has an error and no text");

            r = http.GetText("https://example.com/x", null, 1000, none);
            T.Equal(-1, r.Status, "get: host that is not on the list is refused");

            r = http.GetText(null, null, 1000, none);
            T.Equal(-1, r.Status, "get: no address is refused");

            string dir = Path.Combine(Path.GetTempPath(), "pv-http-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            string target = Path.Combine(dir, "x.bin");
            string hash = new string('A', 64);

            r = http.Download("http://vendor.example.com/x.bin", target, hash, 1000, null, none);
            T.Equal(-1, r.Status, "download: http is refused even with a hash");

            r = http.Download("https://vendor.example.com/x.bin", target, null, 1000, null, none);
            T.Equal(-1, r.Status, "download: other host without a hash is refused");

            r = http.Download("https://vendor.example.com/x.bin", target, "not-a-hash", 1000, null, none);
            T.Equal(-1, r.Status, "download: a bad hash value is refused");

            r = http.Download("https://github.com/x", "", null, 1000, null, none);
            T.Equal(-1, r.Status, "download: no target file is refused");

            T.Check(!File.Exists(target) && !Directory.Exists(dir), "download: refused calls make no file or folder");
        }

        static void AppInfoFacts()
        {
            T.Check(System.Text.RegularExpressions.Regex.IsMatch(AppInfo.Version, @"^\d+\.\d+\.\d+$"), "appinfo: version is major.minor.patch");
            T.Equal("PatchVice", AppInfo.Name, "appinfo: name");
            T.Equal("Daniel L. Baldissera", AppInfo.Developer, "appinfo: developer");
            T.Equal("Baldissera88/PatchVice", AppInfo.RepoSlug, "appinfo: repo slug");
            T.Equal("https://github.com/Baldissera88/PatchVice", AppInfo.Repo, "appinfo: repo");
            T.Check(AppInfo.BuildDate.Length == 0 || AppInfo.BuildDate.Length == 10, "appinfo: build date form");
        }
    }
}
