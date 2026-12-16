namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Xml;

    // One Windows release a platform has a reference catalog for.
    public sealed class HpPlatformOs
    {
        public bool Windows11;
        // Lower case as in the file names: "24h2", "23h2", "22h2", "21h2", "2009" (Windows 10 20H2), "2004".
        public string Release;
    }

    public sealed class HpPlatform
    {
        public string SystemId;
        public List<string> ProductNames = new List<string>();
        public List<HpPlatformOs> Os = new List<HpPlatformOs>();
    }

    // ref/platformList.cab: which HP platform ids exist, their product names and the Windows releases they have catalogs for.
    public sealed class HpPlatforms
    {
        static readonly Regex Release = new Regex(@"(\d{2}h[12])|(?<![0-9])(2009|2004|1909|1903|1809|1803)(?![0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        public List<HpPlatform> Platforms = new List<HpPlatform>();

        public static HpPlatforms Parse(string xml)
        {
            HpPlatforms result = new HpPlatforms();
            XmlDocument doc = HpXml.Load(xml);
            foreach (XmlElement p in HpXml.Desc(doc.DocumentElement, "Platform"))
            {
                List<string> ids = new List<string>();
                foreach (XmlElement k in HpXml.Kids(p))
                    if (HpXml.Is(k, "SystemID") || HpXml.Is(k, "SystemId"))
                        foreach (string part in (k.InnerText ?? "").Split(new char[] { ',', ';', ' ', '\t', '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries))
                            if (Regex.IsMatch(part, "^[0-9A-Fa-f]{4}$")) ids.Add(part.ToUpperInvariant());
                if (ids.Count == 0) continue;
                List<string> names = new List<string>();
                foreach (XmlElement n in HpXml.Desc(p, "ProductName"))
                {
                    string t = (n.InnerText ?? "").Trim();
                    if (t.Length > 0 && !names.Contains(t)) names.Add(t);
                }
                List<HpPlatformOs> oses = new List<HpPlatformOs>();
                foreach (XmlElement o in HpXml.Desc(p, "OS"))
                {
                    string rel = NormalizeRelease(HpXml.Text(o, "OSReleaseIdFileName", "OSReleaseId", "ReleaseId", "OSVersion"));
                    if (rel == null) continue;
                    string name = HpXml.Text(o, "OSName", "Name") ?? "";
                    HpPlatformOs os = new HpPlatformOs();
                    os.Windows11 = Regex.IsMatch(name, @"(?<![0-9])11(?![0-9])");
                    os.Release = rel;
                    bool dup = false;
                    foreach (HpPlatformOs x in oses) if (x.Windows11 == os.Windows11 && x.Release == os.Release) dup = true;
                    if (!dup) oses.Add(os);
                }
                // The same platform may be listed more than once (several system ids): one entry per id.
                foreach (string id in ids)
                {
                    HpPlatform pl = result.Find(id);
                    if (pl == null) { pl = new HpPlatform(); pl.SystemId = id; result.Platforms.Add(pl); }
                    foreach (string n in names) if (!pl.ProductNames.Contains(n)) pl.ProductNames.Add(n);
                    foreach (HpPlatformOs os in oses)
                    {
                        bool dup = false;
                        foreach (HpPlatformOs x in pl.Os) if (x.Windows11 == os.Windows11 && x.Release == os.Release) dup = true;
                        if (!dup) pl.Os.Add(os);
                    }
                }
            }
            return result;
        }

        public static HpPlatforms Load(string baseUrl, ICatalogSource source, CancellationToken cancel)
        {
            string b = string.IsNullOrEmpty(baseUrl) ? HpCatalog.DefaultBaseUrl : baseUrl.TrimEnd('/');
            return Parse(source.GetCabXml(b + "/platformList.cab", null, true, cancel));
        }

        public HpPlatform Find(string systemId)
        {
            if (string.IsNullOrEmpty(systemId)) return null;
            string id = systemId.Trim().ToUpperInvariant();
            foreach (HpPlatform p in Platforms) if (p.SystemId == id) return p;
            return null;
        }

        // The platforms whose product name is this model name, as Intune or Windows reports it. Exact (after cleaning) first;
        // when there is none, a name that holds the other as whole words.
        public List<HpPlatform> FindByProductName(string model)
        {
            List<HpPlatform> exact = new List<HpPlatform>(), loose = new List<HpPlatform>();
            string m = NormalizeProductName(model);
            if (m.Length == 0) return exact;
            foreach (HpPlatform p in Platforms)
            {
                bool isExact = false, isLoose = false;
                foreach (string name in p.ProductNames)
                {
                    string n = NormalizeProductName(name);
                    if (n.Length == 0) continue;
                    if (n == m) { isExact = true; break; }
                    if (Math.Min(n.Length, m.Length) >= 6 && ((" " + n + " ").Contains(" " + m + " ") || (" " + m + " ").Contains(" " + n + " "))) isLoose = true;
                }
                if (isExact) exact.Add(p); else if (isLoose) loose.Add(p);
            }
            return exact.Count > 0 ? exact : loose;
        }

        // The releases (lower case, as in file names) this platform has catalogs for, for Windows 11 or Windows 10.
        public List<string> OsReleases(string systemId, bool windows11)
        {
            List<string> l = new List<string>();
            HpPlatform p = Find(systemId);
            if (p == null) return l;
            foreach (HpPlatformOs o in p.Os) if (o.Windows11 == windows11 && !l.Contains(o.Release)) l.Add(o.Release);
            return l;
        }

        // "24H2" -> "24h2"; "20H2" -> "2009" (HP names the Windows 10 20H2 files 2009); null when there is no release in the text.
        public static string NormalizeRelease(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            Match m = Release.Match(s);
            if (!m.Success) return null;
            string r = m.Value.ToLowerInvariant();
            if (r == "20h2") r = "2009";
            return r;
        }

        // Lower case words without "HP", "Notebook", "Laptop" and "PC", so "HP EliteBook 840 G10 Notebook PC" and "EliteBook 840 G10" are the same.
        public static string NormalizeProductName(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            StringBuilder b = new StringBuilder();
            foreach (char ch in s.ToLowerInvariant()) b.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
            List<string> words = new List<string>();
            foreach (string w in b.ToString().Split(new char[] { ' ' }, StringSplitOptions.RemoveEmptyEntries))
                if (w != "hp" && w != "notebook" && w != "laptop" && w != "pc") words.Add(w);
            return string.Join(" ", words.ToArray());
        }
    }
}
