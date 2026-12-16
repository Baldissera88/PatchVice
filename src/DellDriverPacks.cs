namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;
    using System.Xml;

    // Dell driver packs for OS deployment: catalog/DriverPackCatalog.cab -> one DriverPackInfo per pack and Windows.
    public static class DellDriverPacks
    {
        public static List<DriverPackInfo> Load(ICatalogSource source, string baseUrl, CancellationToken cancel, List<string> warnings)
        {
            string b = string.IsNullOrWhiteSpace(baseUrl) ? DellCatalog.DefaultBaseUrl : baseUrl.Trim().TrimEnd('/');
            if (!b.StartsWith("https://", StringComparison.OrdinalIgnoreCase)) throw new InvalidOperationException("The Dell catalog address must start with https://.");
            string xml = source.GetCabXml(b + "/catalog/DriverPackCatalog.cab", null, true, cancel);
            return Parse(xml, b, warnings ?? new List<string>(), cancel);
        }

        public static List<DriverPackInfo> Parse(string xml, string baseUrl, List<string> warnings)
        {
            return Parse(xml, baseUrl, warnings, CancellationToken.None);
        }

        public static List<DriverPackInfo> Parse(string xml, string baseUrl, List<string> warnings, CancellationToken cancel)
        {
            List<DriverPackInfo> list = new List<DriverPackInfo>();
            if (warnings == null) warnings = new List<string>();
            string b = string.IsNullOrWhiteSpace(baseUrl) ? DellCatalog.DefaultBaseUrl : baseUrl.Trim().TrimEnd('/');
            bool mirror = !string.Equals(b, DellCatalog.DefaultBaseUrl, StringComparison.OrdinalIgnoreCase);
            int skipped = 0;
            try
            {
                using (XmlReader reader = DellXml.Open(xml))
                {
                    XmlDocument doc = new XmlDocument();
                    doc.XmlResolver = null;
                    reader.MoveToContent();
                    string cbase = b;
                    bool first = true;
                    while (!reader.EOF)
                    {
                        cancel.ThrowIfCancellationRequested();
                        if (reader.NodeType != XmlNodeType.Element) { reader.Read(); continue; }
                        if (first)
                        {
                            first = false;
                            string bl = reader.GetAttribute("baseLocation");
                            string host, sub;
                            DellXml.SplitBase(bl, out host, out sub);
                            if (!mirror && DellXml.IsDellHost(host)) cbase = "https://" + host + (sub.Length > 0 ? "/" + sub : "");
                        }
                        if (string.Equals(reader.LocalName, "DriverPackage", StringComparison.OrdinalIgnoreCase))
                        {
                            XmlNode n = doc.ReadNode(reader);
                            try
                            {
                                string why;
                                if (!ParsePack(n, cbase, list, out why)) { skipped++; warnings.Add(why); }
                            }
                            catch (OperationCanceledException) { throw; }
                            catch (Exception ex)
                            {
                                skipped++;
                                warnings.Add("A Dell driver pack entry was skipped (" + ex.Message + ").");
                            }
                        }
                        else reader.Read();
                    }
                }
            }
            catch (XmlException ex)
            {
                warnings.Add("The Dell driver pack catalog ends with an error (" + ex.Message + "). Only what was read before it is used.");
            }
            return list;
        }

        static bool ParsePack(XmlNode n, string cbase, List<DriverPackInfo> list, out string why)
        {
            why = null;
            string name = DellXml.Display(DellXml.Child(n, "Name")) ?? DellXml.Attr(n, "name");
            string rid = DellXml.Attr(n, "releaseID") ?? "?";
            string path = DellXml.CleanPath(DellXml.Attr(n, "path"));
            if (path == null) { why = "Dell driver pack " + rid + " has no usable download path and was skipped."; return false; }

            string sha = null, md5 = DellXml.Attr(n, "hashMD5");
            XmlNode crypto = DellXml.Child(n, "Cryptography");
            if (crypto != null)
                foreach (XmlNode h in DellXml.Children(crypto, "Hash"))
                {
                    string alg = (DellXml.Attr(h, "algorithm") ?? "").Replace("-", "").Trim().ToUpperInvariant();
                    string val = h.InnerText.Trim();
                    if (alg == "SHA256" && DellXml.IsHex(val, 64)) sha = val.ToUpperInvariant();
                    else if (alg == "MD5" && md5 == null) md5 = val;
                }
            md5 = md5 != null && DellXml.IsHex(md5.Trim(), 32) ? md5.Trim().ToUpperInvariant() : null;
            if (sha == null && md5 == null) { why = "Dell driver pack " + rid + " has no usable checksum and was skipped."; return false; }

            List<string> ids = new List<string>();
            List<string> names = new List<string>();
            XmlNode ss = DellXml.Child(n, "SupportedSystems");
            if (ss != null)
                foreach (XmlNode m in DellXml.Desc(ss, "Model"))
                {
                    string sid = (DellXml.Attr(m, "systemID") ?? "").Trim().ToUpperInvariant();
                    if (sid.Length > 0 && !ids.Contains(sid)) ids.Add(sid);
                    string mn = (DellXml.Attr(m, "name") ?? DellXml.Display(m) ?? "").Trim();
                    if (mn.Length > 0 && !names.Contains(mn)) names.Add(mn);
                }
            if (ids.Count == 0) { why = "Dell driver pack " + rid + " names no models and was skipped."; return false; }

            string type = (DellXml.Attr(n, "type") ?? "Win").Trim();
            bool pe = type.StartsWith("winpe", StringComparison.OrdinalIgnoreCase);
            string version = (DellXml.Attr(n, "vendorVersion") ?? DellXml.Attr(n, "dellVersion") ?? "").Trim();
            long size;
            long.TryParse(DellXml.Attr(n, "size"), NumberStyles.Integer, CultureInfo.InvariantCulture, out size);
            DateTime? date = Versions.ParseDate(DellXml.Attr(n, "dateTime")) ?? Versions.ParseDate(DellXml.Attr(n, "releaseDate"));
            string file = DellXml.LastSegment(path);
            string extract = file.EndsWith(".cab", StringComparison.OrdinalIgnoreCase)
                ? "expand.exe \"%FILE%\" -F:* \"%DIR%\""
                : "%FILE% /s /e=\"%DIR%\"";
            string model = names.Count > 0 ? string.Join(" / ", names.ToArray()) : (name ?? ids[0]);

            List<string> seen = new List<string>();
            XmlNode sos = DellXml.Child(n, "SupportedOperatingSystems");
            List<XmlNode> oses = sos != null ? DellXml.Desc(sos, "OperatingSystem") : new List<XmlNode>();
            if (oses.Count == 0) oses.Add(null);
            foreach (XmlNode o in oses)
            {
                string code = DellXml.Attr(o, "osCode");
                string os = OsName(code, pe);
                string arch = DellCatalog.OsArch(DellXml.Attr(o, "osArch"), code);
                if (seen.Contains(os + "|" + arch)) continue;
                seen.Add(os + "|" + arch);
                DriverPackInfo p = new DriverPackInfo();
                p.Vendor = Vendor.Dell;
                p.Model = model;
                p.SystemIds = new List<string>(ids);
                p.Os = os;
                p.Arch = arch;
                p.Version = version;
                p.ReleaseDate = date;
                p.Url = cbase.TrimEnd('/') + "/" + path;
                p.FileName = file;
                p.Size = size;
                p.Sha256 = sha;
                p.Md5 = md5;
                p.ExtractCommand = extract;
                p.PackType = pe ? "WinPE" : "Win";
                list.Add(p);
            }
            return true;
        }

        // "Windows11" -> "Windows 11"; WinPE packs are "WinPE".
        static string OsName(string code, bool pe)
        {
            if (pe) return "WinPE";
            string c = (code ?? "").Trim().ToLowerInvariant().Replace(" ", "");
            if (c.StartsWith("windows11") || c.StartsWith("w11")) return "Windows 11";
            if (c.StartsWith("windows10") || c.StartsWith("w10") || c.StartsWith("wt")) return "Windows 10";
            if (c.StartsWith("winpe")) return "WinPE";
            return string.IsNullOrEmpty(code) ? "Windows" : code.Trim();
        }
    }
}
