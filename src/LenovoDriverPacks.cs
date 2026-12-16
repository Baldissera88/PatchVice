namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text.RegularExpressions;
    using System.Threading;
    using System.Xml;

    // Lenovo's SCCM driver packs (for OS deployment) from the catalog of the Commercial Deployment Readiness team.
    public static class LenovoDriverPacks
    {
        public const string DefaultUrl = "https://download.lenovo.com/cdrt/td/catalogv2.xml";

        // The run line for a pack: a self-extracting installer that unpacks into %DIR%.
        public const string ExtractLine = "%FILE% /VERYSILENT /DIR=\"%DIR%\" /EXTRACT=\"YES\"";

        public static List<DriverPackInfo> Load(ICatalogSource source, string url, CancellationToken cancel, List<string> warnings)
        {
            if (source == null) throw new ArgumentNullException("source");
            string text = source.GetText(string.IsNullOrEmpty(url) ? DefaultUrl : url, cancel);
            return Parse(text, warnings);
        }

        // One entry for every <SCCM> element of every model. A broken model is skipped with a warning.
        public static List<DriverPackInfo> Parse(string xml, List<string> warnings)
        {
            if (warnings == null) warnings = new List<string>();
            List<DriverPackInfo> list = new List<DriverPackInfo>();
            XmlDocument doc;
            try { doc = LenovoXml.Load(xml); }
            catch (XmlException)
            {
                warnings.Add("The Lenovo driver pack list could not be read.");
                return list;
            }
            foreach (XmlElement m in LenovoXml.Descendants(doc, "Model"))
            {
                string name = LenovoXml.Attr(m, "name");
                if (name == null) { warnings.Add("A model in the Lenovo driver pack list has no name and is skipped."); continue; }
                List<string> types = new List<string>();
                foreach (XmlElement t in LenovoXml.Descendants(LenovoXml.Child(m, "Types"), "Type"))
                {
                    string v = t.InnerText.Trim().ToUpperInvariant();
                    if (v.Length > 0 && !types.Contains(v)) types.Add(v);
                }
                foreach (XmlElement s in LenovoXml.Children(m, "SCCM"))
                {
                    string url = LenovoXml.Https(DefaultUrl, s.InnerText.Trim());
                    if (url == null) { warnings.Add("The driver pack of " + name + " has no usable https address and is skipped."); continue; }
                    DriverPackInfo p = new DriverPackInfo();
                    p.Vendor = Vendor.Lenovo;
                    p.Model = name;
                    p.SystemIds.AddRange(types);
                    p.Os = (LenovoXml.Attr(s, "os") ?? "").ToLowerInvariant();
                    p.Version = LenovoXml.Attr(s, "version");
                    p.ReleaseDate = Versions.ParseDate(LenovoXml.Attr(s, "date"));
                    p.Url = url;
                    p.FileName = LenovoXml.FileNameOf(url);
                    p.Arch = url.IndexOf("arm64", StringComparison.OrdinalIgnoreCase) >= 0 ? "arm64" : "x64";
                    p.Size = LenovoXml.Long(LenovoXml.Attr(s, "size"));
                    // crc holds the SHA256 of the file; anything that is not a hash is ignored.
                    string crc = LenovoXml.Attr(s, "crc");
                    p.Sha256 = LenovoXml.Hex(crc, 64);
                    p.Md5 = LenovoXml.Hex(crc, 32);
                    p.ExtractCommand = ExtractLine;
                    list.Add(p);
                }
            }
            return list;
        }

        // The packs for this PC's machine type, newest Windows first.
        public static List<DriverPackInfo> ForDevice(List<DriverPackInfo> all, DeviceInfo device)
        {
            List<DriverPackInfo> l = new List<DriverPackInfo>();
            if (all == null || device == null || string.IsNullOrEmpty(device.SystemId)) return l;
            string id = device.SystemId.Trim().ToUpperInvariant();
            foreach (DriverPackInfo p in all)
                if (p.SystemIds.Contains(id)) l.Add(p);
            l.Sort(delegate (DriverPackInfo a, DriverPackInfo b)
            {
                int c = string.CompareOrdinal(b.Os ?? "", a.Os ?? "");
                if (c != 0) return c;
                return Versions.Compare(b.Version, a.Version);
            });
            return l;
        }
    }
}
