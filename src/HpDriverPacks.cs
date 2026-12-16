namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Xml;

    // HPClientDriverPackCatalog.xml: the driver packs for OS deployment, one DriverPackInfo per model and Windows release.
    public static class HpDriverPacks
    {
        public const string DefaultCatalogUrl = "https://hpia.hpcloud.hp.com/downloads/driverpackcatalog/HPClientDriverPackCatalog.cab";
        public const string ExtractCommand = "%FILE% /s /e /f \"%DIR%\"";

        public static List<DriverPackInfo> Load(ICatalogSource source, string catalogUrl, CancellationToken cancel, List<string> warnings)
        {
            string url = string.IsNullOrEmpty(catalogUrl) ? DefaultCatalogUrl : catalogUrl;
            return Parse(source.GetCabXml(url, null, true, cancel), warnings);
        }

        public static List<DriverPackInfo> Parse(string xml, List<string> warnings)
        {
            if (warnings == null) warnings = new List<string>();
            List<DriverPackInfo> result = new List<DriverPackInfo>();
            XmlDocument doc = HpXml.Load(xml);
            Dictionary<string, XmlElement> soft = new Dictionary<string, XmlElement>(StringComparer.OrdinalIgnoreCase);
            foreach (XmlElement s in HpXml.Desc(doc.DocumentElement, "SoftPaq"))
            {
                string id = SoftPaqId(HpXml.Text(s, "Id", "SoftPaqId") ?? HpXml.Attr(s, "Id"));
                if (id != null && !soft.ContainsKey(id)) soft[id] = s;
            }
            HashSet<string> seen = new HashSet<string>();
            foreach (XmlElement p in HpXml.Desc(doc.DocumentElement, "ProductOSDriverPack"))
            {
                try
                {
                    string spId = SoftPaqId(HpXml.Text(p, "SoftPaqId", "SoftPaq"));
                    if (spId == null) continue;
                    XmlElement s;
                    if (!soft.TryGetValue(spId, out s)) { warnings.Add("HP driver pack " + spId + " is in the list but has no details. Skipped."); continue; }
                    DriverPackInfo d = new DriverPackInfo();
                    d.Vendor = Vendor.HP;
                    d.Model = HpXml.Text(p, "ProductName", "Product", "Model", "ProductId");
                    foreach (string part in (HpXml.Text(p, "SystemId", "SystemID") ?? "").Split(new char[] { ',', ';', ' ' }, StringSplitOptions.RemoveEmptyEntries))
                        if (Regex.IsMatch(part, "^[0-9A-Fa-f]{4}$") && !d.SystemIds.Contains(part.ToUpperInvariant())) d.SystemIds.Add(part.ToUpperInvariant());
                    if (d.SystemIds.Count == 0) continue;
                    string osName = HpXml.Text(p, "OSName", "OS") ?? "";
                    d.Os = CleanOs(osName);
                    d.Arch = Regex.IsMatch(osName, "arm", RegexOptions.IgnoreCase) ? "arm64" : "x64";
                    d.Version = HpXml.Text(s, "Version");
                    d.ReleaseDate = Versions.ParseDate(HpXml.Text(s, "DateReleased", "ReleaseDate"));
                    d.Url = HpCatalog.NormalizeUrl(HpXml.Text(s, "Url"));
                    if (d.Url == null) { warnings.Add("HP driver pack " + spId + " has no download address. Skipped."); continue; }
                    d.FileName = HpCatalog.FileNameOf(d.Url);
                    d.Size = HpCatalog.ParseSize(HpXml.Text(s, "Size"));
                    d.Sha256 = HpCva.Hex(HpXml.Text(s, "SHA256", "Sha256"), 64);
                    d.Md5 = HpCva.Hex(HpXml.Text(s, "MD5", "Md5"), 32);
                    d.ExtractCommand = ExtractCommand;
                    // The same pack can be listed twice for one model and release: keep the first.
                    string key = string.Join(",", d.SystemIds.ToArray()) + "|" + d.Os + "|" + d.Arch + "|" + spId;
                    if (!seen.Add(key)) continue;
                    result.Add(d);
                }
                catch (Exception ex)
                {
                    warnings.Add("One HP driver pack entry could not be read (" + ex.Message + "). Skipped.");
                }
            }
            return result;
        }

        // The packs for one system id, newest Windows release first; os like "Windows 11" limits to that Windows.
        public static List<DriverPackInfo> ForSystem(List<DriverPackInfo> packs, string systemId, string osContains)
        {
            List<DriverPackInfo> l = new List<DriverPackInfo>();
            if (packs == null || string.IsNullOrEmpty(systemId)) return l;
            string id = systemId.Trim().ToUpperInvariant();
            foreach (DriverPackInfo d in packs)
            {
                if (!d.SystemIds.Contains(id)) continue;
                if (!string.IsNullOrEmpty(osContains) && (d.Os ?? "").IndexOf(osContains, StringComparison.OrdinalIgnoreCase) < 0) continue;
                l.Add(d);
            }
            l.Sort(delegate (DriverPackInfo a, DriverPackInfo b)
            {
                int c = string.CompareOrdinal(b.Os ?? "", a.Os ?? "");
                if (c != 0) return c;
                return Versions.Compare(b.Version, a.Version);
            });
            return l;
        }

        // "Windows 11 64-bit, 24H2" -> "Windows 11 24H2".
        public static string CleanOs(string osName)
        {
            if (string.IsNullOrEmpty(osName)) return osName;
            string s = Regex.Replace(osName, @"\s*(?:64|32)-bit\s*,?", " ", RegexOptions.IgnoreCase);
            s = Regex.Replace(s, @"\s*,\s*", " ");
            return Regex.Replace(s, @"\s+", " ").Trim();
        }

        static string SoftPaqId(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim().ToLowerInvariant();
            if (Regex.IsMatch(s, @"^[0-9]+$")) s = "sp" + s;
            return Regex.IsMatch(s, @"^sp[0-9]+$") ? s : null;
        }
    }
}
