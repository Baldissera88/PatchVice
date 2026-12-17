namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Text.RegularExpressions;

    // Small readers for the JSON of the advisory sources. Pure; a bad document gives null or an empty result, never an exception.
    public static class AdvisoryJson
    {
        public static Dictionary<string, object> Obj(object v) { return v as Dictionary<string, object>; }

        public static List<object> Arr(object v) { return v as List<object>; }

        public static string Str(object v)
        {
            string s = v as string;
            return s == null ? null : s.Trim();
        }

        public static double Num(object v)
        {
            if (v is long) return (long)v;
            if (v is double) return (double)v;
            string s = v as string;
            double d;
            if (s != null && double.TryParse(s.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return 0;
        }

        public static DateTime? Date(object v)
        {
            string s = Str(v);
            DateTime d;
            if (s != null && DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d)) return d.Date;
            return null;
        }

        static object Parse(string text)
        {
            if (string.IsNullOrEmpty(text)) return null;
            try { return Json.Parse(text); }
            catch (Exception) { return null; }
        }

        // ---------- CISA KEV ----------

        // The CVE ids (upper case) of the known exploited vulnerabilities catalog; null when the text is not that file.
        public static HashSet<string> ParseKev(string text)
        {
            Dictionary<string, object> root = Obj(Parse(text));
            List<object> list = root == null ? null : Arr(Json.Get(root, "vulnerabilities"));
            if (list == null) return null;
            HashSet<string> set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (object o in list)
            {
                string id = Str(Json.Get(Obj(o), "cveID"));
                if (id != null && AdvisoryExtractor.IsCveId(id)) set.Add(id.ToUpperInvariant());
            }
            return set;
        }

        // ---------- CVE JSON 5 ----------

        public sealed class CveScore
        {
            public double Score;
            public string Severity;
            // "3.1", "3.0" or "4.0"
            public string Version;
        }

        // The CNA's own score; the ADP score when the CNA gives none. Null when there is none.
        public static CveScore ParseCve(string text)
        {
            Dictionary<string, object> root = Obj(Parse(text));
            Dictionary<string, object> cont = root == null ? null : Obj(Json.Get(root, "containers"));
            if (cont == null) return null;
            CveScore s = ScoreOf(Obj(Json.Get(cont, "cna")));
            if (s != null) return s;
            List<object> adp = Arr(Json.Get(cont, "adp"));
            if (adp != null)
                foreach (object o in adp)
                {
                    s = ScoreOf(Obj(o));
                    if (s != null) return s;
                }
            return null;
        }

        static CveScore ScoreOf(Dictionary<string, object> container)
        {
            List<object> metrics = container == null ? null : Arr(Json.Get(container, "metrics"));
            if (metrics == null) return null;
            string[] keys = { "cvssV3_1", "cvssV3_0", "cvssV4_0" };
            string[] vers = { "3.1", "3.0", "4.0" };
            for (int k = 0; k < keys.Length; k++)
                foreach (object m in metrics)
                {
                    Dictionary<string, object> c = Obj(Json.Get(Obj(m), keys[k]));
                    if (c == null) continue;
                    double b = Num(Json.Get(c, "baseScore"));
                    if (b <= 0 || b > 10) continue;
                    CveScore s = new CveScore();
                    s.Score = b;
                    s.Severity = Str(Json.Get(c, "baseSeverity"));
                    s.Version = vers[k];
                    return s;
                }
            return null;
        }

        // cves/2026/1xxx/CVE-2026-1234.json
        public static string CveRawUrl(string cve)
        {
            Match m = Regex.Match(cve ?? "", @"^CVE-(\d{4})-(\d{4,7})$", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string n = m.Groups[2].Value;
            return AdvisorySources.CveRawBase + m.Groups[1].Value + "/" + n.Substring(0, n.Length - 3) + "xxx/CVE-" + m.Groups[1].Value + "-" + n + ".json";
        }

        // ---------- Intel CSAF ----------

        public sealed class CsafFix
        {
            // The product as the advisory names it, without the version words: "Intel(R) Wireless Bluetooth(R)".
            public string Product;
            // The first fixed version: "23.60".
            public string FixedVersion;
        }

        public sealed class CsafDoc
        {
            public string Id;
            public string Title;
            public DateTime? Published;
            public List<string> Cves = new List<string>();
            // The highest base score of the document; 0 when none.
            public double Cvss;
            public List<CsafFix> Fixes = new List<CsafFix>();
        }

        sealed class CsafProduct
        {
            public string FullName, ProductName, VersionName;
        }

        static readonly Regex RxBefore = new Regex(@"(?:before|prior\s+to|earlier\s+than|older\s+than|below|<)\s*(?:version\s*|ver\.?\s*|v)?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
        static readonly Regex RxVersion = new Regex(@"(?:version\s*|ver\.?\s*|\bv)?(\d+(?:\.\d+)+)", RegexOptions.IgnoreCase);
        static readonly Regex RxVersionWords = new Regex(@"\s*[,\-\u2013(]?\s*(?:all\s+versions|versions?\b.*|before\b.*|prior\s+to\b.*|earlier\s+than\b.*|below\b.*|<.*|\d+(?:\.\d+)+\b.*)$", RegexOptions.IgnoreCase);

        // A CSAF 2.0 document of Intel (document.tracking.id INTEL-SA-xxxxx). Null when it is not one.
        public static CsafDoc ParseCsaf(string text)
        {
            Dictionary<string, object> root = Obj(Parse(text));
            if (root == null) return null;
            Dictionary<string, object> doc = Obj(Json.Get(root, "document"));
            Dictionary<string, object> tracking = doc == null ? null : Obj(Json.Get(doc, "tracking"));
            string id = tracking == null ? null : Str(Json.Get(tracking, "id"));
            if (id == null || !Regex.IsMatch(id, @"^INTEL-SA-\d{5}$", RegexOptions.IgnoreCase)) return null;
            CsafDoc r = new CsafDoc();
            r.Id = id.ToUpperInvariant();
            r.Title = Str(Json.Get(doc, "title"));
            r.Published = Date(Json.Get(tracking, "initial_release_date"));

            Dictionary<string, CsafProduct> products = new Dictionary<string, CsafProduct>(StringComparer.OrdinalIgnoreCase);
            Dictionary<string, object> tree = Obj(Json.Get(root, "product_tree"));
            if (tree != null)
            {
                Walk(Arr(Json.Get(tree, "branches")), null, null, products, 0);
                List<object> full = Arr(Json.Get(tree, "full_product_names"));
                if (full != null) foreach (object o in full) AddProduct(Obj(o), null, null, products);
            }

            List<object> vulns = Arr(Json.Get(root, "vulnerabilities"));
            if (vulns != null)
                foreach (object vo in vulns)
                {
                    Dictionary<string, object> v = Obj(vo);
                    if (v == null) continue;
                    string cve = Str(Json.Get(v, "cve"));
                    if (cve != null && AdvisoryExtractor.IsCveId(cve) && !r.Cves.Contains(cve.ToUpperInvariant())) r.Cves.Add(cve.ToUpperInvariant());
                    List<object> scores = Arr(Json.Get(v, "scores"));
                    if (scores != null)
                        foreach (object so in scores)
                        {
                            Dictionary<string, object> sc = Obj(so);
                            foreach (string k in new string[] { "cvss_v3", "cvss_v4", "cvss_v2" })
                            {
                                double b = Num(Json.Get(Obj(Json.Get(sc, k)), "baseScore"));
                                if (b > r.Cvss && b <= 10) r.Cvss = b;
                            }
                        }
                    List<object> rems = Arr(Json.Get(v, "remediations"));
                    bool anyFix = false;
                    if (rems != null)
                        foreach (object ro in rems)
                        {
                            Dictionary<string, object> rem = Obj(ro);
                            if (rem == null || !string.Equals(Str(Json.Get(rem, "category")), "vendor_fix", StringComparison.OrdinalIgnoreCase)) continue;
                            string details = Str(Json.Get(rem, "details"));
                            List<object> pids = Arr(Json.Get(rem, "product_ids"));
                            if (pids == null) continue;
                            foreach (object po in pids)
                            {
                                CsafProduct p;
                                if (!products.TryGetValue(Str(po) ?? "", out p)) continue;
                                string ver = FixedVersionOf(p, details);
                                string name = ProductNameOf(p);
                                if (ver != null && name != null) { AddFix(r, name, ver); anyFix = true; }
                            }
                        }
                    // No vendor_fix remediation: "before version X" in the affected products names the first fixed version.
                    if (!anyFix)
                    {
                        Dictionary<string, object> st = Obj(Json.Get(v, "product_status"));
                        List<object> aff = st == null ? null : Arr(Json.Get(st, "known_affected"));
                        if (aff != null)
                            foreach (object po in aff)
                            {
                                CsafProduct p;
                                if (!products.TryGetValue(Str(po) ?? "", out p)) continue;
                                Match m = RxBefore.Match((p.VersionName ?? "") + " " + (p.FullName ?? ""));
                                string name = ProductNameOf(p);
                                if (m.Success && name != null) AddFix(r, name, m.Groups[1].Value);
                            }
                    }
                }
            return r;
        }

        static void AddFix(CsafDoc r, string name, string ver)
        {
            foreach (CsafFix f in r.Fixes)
                if (string.Equals(f.Product, name, StringComparison.OrdinalIgnoreCase) && f.FixedVersion == ver) return;
            CsafFix n = new CsafFix();
            n.Product = name;
            n.FixedVersion = ver;
            r.Fixes.Add(n);
        }

        static void Walk(List<object> branches, string productName, string versionName, Dictionary<string, CsafProduct> products, int depth)
        {
            if (branches == null || depth > 12) return;
            foreach (object bo in branches)
            {
                Dictionary<string, object> b = Obj(bo);
                if (b == null) continue;
                string cat = Str(Json.Get(b, "category"));
                string name = Str(Json.Get(b, "name"));
                string pn = productName, vn = versionName;
                if (string.Equals(cat, "product_name", StringComparison.OrdinalIgnoreCase)) pn = name;
                else if (string.Equals(cat, "product_version", StringComparison.OrdinalIgnoreCase) || string.Equals(cat, "product_version_range", StringComparison.OrdinalIgnoreCase)) vn = name;
                AddProduct(Obj(Json.Get(b, "product")), pn, vn, products);
                Walk(Arr(Json.Get(b, "branches")), pn, vn, products, depth + 1);
            }
        }

        static void AddProduct(Dictionary<string, object> p, string pn, string vn, Dictionary<string, CsafProduct> products)
        {
            if (p == null) return;
            string pid = Str(Json.Get(p, "product_id"));
            if (pid == null) return;
            CsafProduct c = new CsafProduct();
            c.FullName = Str(Json.Get(p, "name"));
            c.ProductName = pn;
            c.VersionName = vn;
            products[pid] = c;
        }

        static string FixedVersionOf(CsafProduct p, string details)
        {
            // The product is the fixed version itself ("23.60.0", "version 23.60 and later") or an affected range with a remediation text.
            Match m = RxVersion.Match(p.VersionName ?? "");
            if (m.Success && !RxBefore.IsMatch(p.VersionName)) return m.Groups[1].Value;
            m = RxBefore.Match(p.VersionName ?? "");
            if (m.Success) return m.Groups[1].Value;
            m = RxVersion.Match(p.FullName ?? "");
            if (m.Success) return m.Groups[1].Value;
            m = RxBefore.Match(details ?? "");
            if (m.Success) return m.Groups[1].Value;
            m = RxVersion.Match(details ?? "");
            return m.Success ? m.Groups[1].Value : null;
        }

        static string ProductNameOf(CsafProduct p)
        {
            string n = p.ProductName;
            if (string.IsNullOrEmpty(n)) n = RxVersionWords.Replace(p.FullName ?? "", "");
            n = (n ?? "").Trim();
            return n.Length < 3 ? null : n;
        }

        // ---------- the repository tree ----------

        // The raw https addresses of the newest CSAF documents (highest INTEL-SA number first), at most max. Null when the text is not a tree.
        public static List<string> ParseTree(string text, int max)
        {
            Dictionary<string, object> root = Obj(Parse(text));
            List<object> tree = root == null ? null : Arr(Json.Get(root, "tree"));
            if (tree == null) return null;
            List<KeyValuePair<int, string>> found = new List<KeyValuePair<int, string>>();
            foreach (object o in tree)
            {
                Dictionary<string, object> e = Obj(o);
                string path = Str(Json.Get(e, "path"));
                if (path == null || !string.Equals(Str(Json.Get(e, "type")) ?? "blob", "blob", StringComparison.OrdinalIgnoreCase)) continue;
                Match m = Regex.Match(path, @"^advisories/(?:[A-Za-z0-9._-]+/)*intel-sa-(\d{5})\.json$", RegexOptions.IgnoreCase);
                if (!m.Success || path.Contains("..")) continue;
                found.Add(new KeyValuePair<int, string>(int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), path));
            }
            found.Sort(delegate (KeyValuePair<int, string> a, KeyValuePair<int, string> b) { return b.Key.CompareTo(a.Key); });
            List<string> urls = new List<string>();
            foreach (KeyValuePair<int, string> kv in found)
            {
                if (urls.Count >= max) break;
                urls.Add(AdvisorySources.IntelRawBase + kv.Value);
            }
            return urls;
        }
    }
}
