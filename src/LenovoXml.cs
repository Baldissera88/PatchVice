namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using System.Xml;

    // Small helpers for the Lenovo XML files: names are matched without case, a value may be a child element or an attribute.
    static class LenovoXml
    {
        public static XmlDocument Load(string xml)
        {
            if (xml == null) throw new XmlException("Empty text.");
            xml = xml.TrimStart('﻿', ' ', '\t', '\r', '\n');
            XmlReaderSettings s = new XmlReaderSettings();
            s.DtdProcessing = DtdProcessing.Prohibit;
            s.XmlResolver = null;
            XmlDocument doc = new XmlDocument();
            doc.XmlResolver = null;
            using (XmlReader r = XmlReader.Create(new StringReader(xml), s)) doc.Load(r);
            return doc;
        }

        public static XmlElement Child(XmlNode e, string name)
        {
            if (e == null) return null;
            foreach (XmlNode n in e.ChildNodes)
            {
                XmlElement c = n as XmlElement;
                if (c != null && c.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) return c;
            }
            return null;
        }

        public static List<XmlElement> Children(XmlNode e, string name)
        {
            List<XmlElement> l = new List<XmlElement>();
            if (e == null) return l;
            foreach (XmlNode n in e.ChildNodes)
            {
                XmlElement c = n as XmlElement;
                if (c != null && c.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) l.Add(c);
            }
            return l;
        }

        public static List<XmlElement> Descendants(XmlNode e, string name)
        {
            List<XmlElement> l = new List<XmlElement>();
            Walk(e, name, l);
            return l;
        }

        static void Walk(XmlNode e, string name, List<XmlElement> l)
        {
            foreach (XmlNode n in e.ChildNodes)
            {
                XmlElement c = n as XmlElement;
                if (c == null) continue;
                if (c.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase)) l.Add(c);
                Walk(c, name, l);
            }
        }

        public static string Attr(XmlElement e, string name)
        {
            if (e == null) return null;
            foreach (XmlAttribute a in e.Attributes)
                if (a.LocalName.Equals(name, StringComparison.OrdinalIgnoreCase))
                {
                    string v = a.Value.Trim();
                    return v.Length > 0 ? v : null;
                }
            return null;
        }

        // The text of a child element, else the attribute of the same name, else null.
        public static string Value(XmlElement e, string name)
        {
            XmlElement c = Child(e, name);
            if (c != null)
            {
                string t = c.InnerText.Trim();
                if (t.Length > 0) return t;
            }
            return Attr(e, name);
        }

        // An absolute https URL: relative ones are resolved against baseUrl, http becomes https, anything else is null.
        public static string Https(string baseUrl, string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            Uri u;
            try
            {
                if (!Uri.TryCreate(url.Trim(), UriKind.Absolute, out u))
                {
                    Uri b;
                    if (string.IsNullOrEmpty(baseUrl) || !Uri.TryCreate(baseUrl, UriKind.Absolute, out b)) return null;
                    if (!Uri.TryCreate(b, url.Trim(), out u)) return null;
                }
            }
            catch (UriFormatException) { return null; }
            if (u.Scheme == Uri.UriSchemeHttp) return "https://" + u.Authority + u.PathAndQuery;
            if (u.Scheme != Uri.UriSchemeHttps) return null;
            return u.AbsoluteUri;
        }

        public static string FileNameOf(string url)
        {
            if (string.IsNullOrEmpty(url)) return null;
            int q = url.IndexOfAny(new char[] { '?', '#' });
            string p = q >= 0 ? url.Substring(0, q) : url;
            int i = p.LastIndexOf('/');
            string n = i >= 0 ? p.Substring(i + 1) : p;
            return n.Length > 0 ? Uri.UnescapeDataString(n) : null;
        }

        // Upper case hex, or null when the text is not a hash of that length (32 hex = MD5, 64 hex = SHA256).
        public static string Hex(string s, int length)
        {
            if (string.IsNullOrEmpty(s)) return null;
            s = s.Trim();
            if (s.Length != length || !Regex.IsMatch(s, "^[0-9A-Fa-f]+$")) return null;
            return s.ToUpperInvariant();
        }

        public static long Long(string s)
        {
            long v;
            if (!string.IsNullOrEmpty(s) && long.TryParse(s.Trim(), System.Globalization.NumberStyles.Integer, System.Globalization.CultureInfo.InvariantCulture, out v) && v > 0) return v;
            return 0;
        }
    }
}
