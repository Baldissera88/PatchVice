namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text.RegularExpressions;
    using System.Xml;

    // Small helpers for the Dell catalog XML: names are matched without regard to case, and a bad entry never stops the rest.
    static class DellXml
    {
        public static XmlReader Open(string xml)
        {
            XmlReaderSettings s = new XmlReaderSettings();
            s.DtdProcessing = DtdProcessing.Prohibit;
            s.XmlResolver = null;
            s.IgnoreComments = true;
            s.IgnoreProcessingInstructions = true;
            return XmlReader.Create(new StringReader((xml ?? "").TrimStart('﻿', ' ', '\t', '\r', '\n')), s);
        }

        public static string Attr(XmlNode n, string name)
        {
            if (n == null || n.Attributes == null) return null;
            foreach (XmlAttribute a in n.Attributes)
                if (string.Equals(a.LocalName, name, StringComparison.OrdinalIgnoreCase)) return a.Value;
            return null;
        }

        public static bool Is(XmlNode n, string name)
        {
            return n != null && n.NodeType == XmlNodeType.Element && string.Equals(n.LocalName, name, StringComparison.OrdinalIgnoreCase);
        }

        public static XmlNode Child(XmlNode n, string name)
        {
            if (n == null) return null;
            foreach (XmlNode c in n.ChildNodes) if (Is(c, name)) return c;
            return null;
        }

        public static List<XmlNode> Children(XmlNode n, string name)
        {
            List<XmlNode> l = new List<XmlNode>();
            if (n == null) return l;
            foreach (XmlNode c in n.ChildNodes) if (Is(c, name)) l.Add(c);
            return l;
        }

        public static List<XmlNode> Desc(XmlNode n, string name)
        {
            List<XmlNode> l = new List<XmlNode>();
            Collect(n, name, l);
            return l;
        }

        static void Collect(XmlNode n, string name, List<XmlNode> l)
        {
            if (n == null) return;
            foreach (XmlNode c in n.ChildNodes)
            {
                if (c.NodeType != XmlNodeType.Element) continue;
                if (Is(c, name)) l.Add(c);
                Collect(c, name, l);
            }
        }

        // The text of a Display child (English first), or the node's own text.
        public static string Display(XmlNode n)
        {
            if (n == null) return null;
            string first = null;
            foreach (XmlNode c in n.ChildNodes)
            {
                if (!Is(c, "Display")) continue;
                string t = c.InnerText.Trim();
                if (t.Length == 0) continue;
                string lang = Attr(c, "lang");
                if (lang != null && lang.StartsWith("en", StringComparison.OrdinalIgnoreCase)) return t;
                if (first == null) first = t;
            }
            if (first != null) return first;
            bool hasElements = false;
            foreach (XmlNode c in n.ChildNodes) if (c.NodeType == XmlNodeType.Element) hasElements = true;
            if (!hasElements)
            {
                string own = n.InnerText.Trim();
                if (own.Length > 0) return own;
            }
            return null;
        }

        public static bool IsHex(string s, int length)
        {
            if (s == null || s.Length != length) return false;
            foreach (char c in s)
                if (!((c >= '0' && c <= '9') || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))) return false;
            return true;
        }

        public static string LastSegment(string path)
        {
            if (path == null) return null;
            int i = path.LastIndexOfAny(new char[] { '/', '\\' });
            return i >= 0 ? path.Substring(i + 1) : path;
        }

        // A relative catalog path as a safe URL part: forward slashes, no leading slash, no "..", no scheme.
        public static string CleanPath(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return null;
            string p = path.Trim().Replace('\\', '/').TrimStart('/');
            if (p.Length == 0 || p.Contains("://") || p.Contains("..") || p.Contains("?") || p.Contains("#") || p.Contains(":")) return null;
            return p.Replace(" ", "%20");
        }

        // "downloads.dell.com/catalog" or "https://downloads.dell.com" -> host and the path after it (no slashes at the ends).
        public static void SplitBase(string baseLocation, out string host, out string sub)
        {
            host = null; sub = "";
            if (string.IsNullOrWhiteSpace(baseLocation)) return;
            string s = baseLocation.Trim();
            int i = s.IndexOf("://", StringComparison.Ordinal);
            if (i >= 0) s = s.Substring(i + 3);
            s = s.Trim('/');
            int slash = s.IndexOf('/');
            if (slash < 0) { host = s; return; }
            host = s.Substring(0, slash);
            sub = s.Substring(slash + 1).Trim('/');
        }

        public static bool IsDellHost(string host)
        {
            if (string.IsNullOrEmpty(host)) return false;
            host = host.ToLowerInvariant();
            int colon = host.IndexOf(':');
            if (colon >= 0) host = host.Substring(0, colon);
            return host == "dell.com" || host.EndsWith(".dell.com", StringComparison.Ordinal);
        }

        static readonly Regex VersionToken = new Regex(@"\b[vV]?[0-9]+(?:\.[0-9]+)+\b", RegexOptions.CultureInvariant);

        // A name without its version, lower case, for the family of an update.
        public static string NameStem(string name)
        {
            string s = VersionToken.Replace(name ?? "", " ");
            s = Regex.Replace(s.ToLowerInvariant(), @"[^a-z0-9]+", " ").Trim();
            return s;
        }
    }
}
