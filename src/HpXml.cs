namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Xml;

    // Small helpers to read the HP XML files: names are matched without case, the namespace is ignored.
    internal static class HpXml
    {
        public static XmlDocument Load(string xml)
        {
            if (xml == null) throw new ArgumentNullException("xml");
            xml = xml.TrimStart('﻿', ' ', '\t', '\r', '\n');
            XmlReaderSettings s = new XmlReaderSettings();
            s.DtdProcessing = DtdProcessing.Prohibit;
            s.XmlResolver = null;
            XmlDocument doc = new XmlDocument();
            using (XmlReader r = XmlReader.Create(new StringReader(xml), s)) doc.Load(r);
            if (doc.DocumentElement == null) throw new XmlException("No root element.");
            return doc;
        }

        public static bool Is(XmlElement e, string name)
        {
            return e != null && string.Equals(e.LocalName, name, StringComparison.OrdinalIgnoreCase);
        }

        public static List<XmlElement> Kids(XmlElement e)
        {
            List<XmlElement> l = new List<XmlElement>();
            if (e == null) return l;
            foreach (XmlNode n in e.ChildNodes)
            {
                XmlElement k = n as XmlElement;
                if (k != null) l.Add(k);
            }
            return l;
        }

        public static List<XmlElement> Kids(XmlElement e, string name)
        {
            List<XmlElement> l = new List<XmlElement>();
            foreach (XmlElement k in Kids(e)) if (Is(k, name)) l.Add(k);
            return l;
        }

        public static bool IsLeaf(XmlElement e)
        {
            foreach (XmlNode n in e.ChildNodes) if (n is XmlElement) return false;
            return true;
        }

        // All elements below e with this name, in document order.
        public static List<XmlElement> Desc(XmlNode e, string name)
        {
            List<XmlElement> l = new List<XmlElement>();
            if (e == null) return l;
            Collect(e, name, l);
            return l;
        }

        static void Collect(XmlNode n, string name, List<XmlElement> l)
        {
            foreach (XmlNode c in n.ChildNodes)
            {
                XmlElement k = c as XmlElement;
                if (k == null) continue;
                if (Is(k, name)) l.Add(k);
                Collect(k, name, l);
            }
        }

        // The first non-empty text among the child elements, trying the names in the order given.
        public static string Text(XmlElement e, params string[] names)
        {
            if (e == null) return null;
            foreach (string name in names)
                foreach (XmlElement k in Kids(e, name))
                {
                    string t = (k.InnerText ?? "").Trim();
                    if (t.Length > 0) return t;
                }
            return null;
        }

        public static string Attr(XmlElement e, string name)
        {
            if (e == null) return null;
            foreach (XmlAttribute a in e.Attributes)
                if (string.Equals(a.LocalName, name, StringComparison.OrdinalIgnoreCase))
                {
                    string t = (a.Value ?? "").Trim();
                    if (t.Length > 0) return t;
                }
            return null;
        }
    }
}
