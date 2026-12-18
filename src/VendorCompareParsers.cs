namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    // Readers of the reports of the vendor tools. A report is untrusted data: sizes and counts are capped, a bad entry is skipped,
    // nothing is run or opened from it, and no reader throws.
    // The element names of the real reports are written from memory of the tools; where a name is a guess it is listed with its
    // other spellings, and the readers take the first spelling that is there.
    public static class VendorReports
    {
        public const int MaxChars = 8 * 1024 * 1024;
        public const int MaxItems = 2000;
        public const int MaxText = 300;

        // ---------- small helpers ----------

        public static string Clip(string s, int max)
        {
            if (s == null) return null;
            StringBuilder b = new StringBuilder();
            foreach (char c in s)
            {
                if (c < ' ' && c != ' ') { b.Append(' '); continue; }
                b.Append(c);
                if (b.Length >= max) break;
            }
            s = b.ToString().Trim();
            return s.Length == 0 ? null : s;
        }

        public static XmlDocument LoadXml(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxChars) return null;
            try
            {
                XmlReaderSettings s = new XmlReaderSettings();
                s.DtdProcessing = DtdProcessing.Prohibit;
                s.XmlResolver = null;
                s.IgnoreComments = true;
                s.IgnoreProcessingInstructions = true;
                XmlDocument d = new XmlDocument();
                d.XmlResolver = null;
                using (XmlReader r = XmlReader.Create(new StringReader(text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n')), s)) d.Load(r);
                return d;
            }
            catch (Exception) { return null; }
        }

        static bool Is(XmlNode n, string name)
        {
            return n != null && n.NodeType == XmlNodeType.Element && string.Equals(n.LocalName, name, StringComparison.OrdinalIgnoreCase);
        }

        // The text of the first attribute or element called one of the names: on the node, then below it (at most 3 levels).
        public static string Pick(XmlNode n, params string[] names)
        {
            if (n == null) return null;
            foreach (string name in names)
            {
                if (n.Attributes != null)
                    foreach (XmlAttribute a in n.Attributes)
                        if (string.Equals(a.LocalName, name, StringComparison.OrdinalIgnoreCase) && Clip(a.Value, MaxText) != null) return Clip(a.Value, MaxText);
            }
            foreach (string name in names)
            {
                string t = Down(n, name, 0);
                if (t != null) return t;
            }
            return null;
        }

        static string Down(XmlNode n, string name, int depth)
        {
            if (depth > 3) return null;
            foreach (XmlNode c in n.ChildNodes)
            {
                if (c.NodeType != XmlNodeType.Element) continue;
                if (Is(c, name))
                {
                    // A group has elements inside; only a value has text.
                    if (c.HasChildNodes && c.FirstChild.NodeType == XmlNodeType.Element) continue;
                    string t = Clip(c.InnerText, MaxText);
                    if (t != null) return t;
                }
            }
            foreach (XmlNode c in n.ChildNodes)
            {
                if (c.NodeType != XmlNodeType.Element) continue;
                string t = Down(c, name, depth + 1);
                if (t != null) return t;
            }
            return null;
        }

        static void Walk(XmlNode n, string name, List<XmlNode> into, int depth)
        {
            if (depth > 12 || into.Count >= MaxItems) return;
            foreach (XmlNode c in n.ChildNodes)
            {
                if (c.NodeType != XmlNodeType.Element) continue;
                if (Is(c, name)) { into.Add(c); if (into.Count >= MaxItems) return; }
                else Walk(c, name, into, depth + 1);
            }
        }

        public static DateTime? ParseDate(string s)
        {
            if (string.IsNullOrWhiteSpace(s)) return null;
            s = s.Trim();
            string[] formats = { "yyyy-MM-dd", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-dd HH:mm:ss", "MM/dd/yyyy", "M/d/yyyy", "M/d/yyyy h:mm:ss tt", "MM/dd/yyyy HH:mm:ss",
                "yyyyMMdd", "dd MMM yyyy", "d MMM yyyy", "MMMM d, yyyy", "MMM d, yyyy", "yyyy/MM/dd", "dd.MM.yyyy" };
            DateTime d;
            if (DateTime.TryParseExact(s, formats, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d)) return d.Date;
            if (DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AllowWhiteSpaces, out d)) return d.Date;
            return null;
        }

        // The kind of update from the words of the category, the type and the title.
        public static UpdateKind KindOf(string category, string type, string title)
        {
            string all = ((category ?? "") + " " + (type ?? "")).ToLowerInvariant();
            string t = (title ?? "").ToLowerInvariant();
            if (Regex.IsMatch(all, @"\bbios\b|uefi|system bios")) return UpdateKind.Bios;
            if (Regex.IsMatch(all + " " + t, @"\bdock|\bstand\b|thunderbolt dock|wd19|wd22|ud22")) return UpdateKind.Dock;
            if (all.Contains("firmware")) return UpdateKind.Firmware;
            if (Regex.IsMatch(t, @"\bbios\b|system bios")) return UpdateKind.Bios;
            if (t.Contains("firmware")) return UpdateKind.Firmware;
            if (Regex.IsMatch(all, @"driver|chipset|network|audio|video|graphics|storage|input|serial|security|bluetooth|wireless|wlan|lan\b|touchpad|display")) return UpdateKind.Driver;
            if (Regex.IsMatch(all, @"application|software|utilit|app\b|tool|diagnostic")) return UpdateKind.Software;
            if (Regex.IsMatch(t, @"driver")) return UpdateKind.Driver;
            return UpdateKind.Other;
        }

        // An id as the vendors write it, trimmed, or null.
        public static string CleanId(string s)
        {
            s = Clip(s, 60);
            if (s == null) return null;
            s = s.Trim('"', '\'', ' ');
            return s.Length == 0 ? null : s;
        }

        // ---------- Dell Command | Update: dcu-cli /scan -report=<folder> -> DCUApplicableUpdates.xml ----------

        // One <update> per update, with child elements (or attributes): name, version, date, category, type, release, urgency.
        // Guessed spellings: Name/Title, Version, Date/ReleaseDate, Category, Type/UpdateType, Release/ReleaseId/Id, Urgency/Severity/Criticality.
        public static List<VendorItem> ParseDell(string xml, out string error)
        {
            error = null;
            List<VendorItem> l = new List<VendorItem>();
            XmlDocument d = LoadXml(xml);
            if (d == null) { error = "The Dell Command | Update report could not be read."; return l; }
            List<XmlNode> nodes = new List<XmlNode>();
            Walk(d, "update", nodes, 0);
            foreach (XmlNode n in nodes)
            {
                // A group <updates> has update children; only the leaves are updates.
                bool leaf = true;
                foreach (XmlNode c in n.ChildNodes) if (Is(c, "update")) leaf = false;
                if (!leaf) continue;
                VendorItem it = new VendorItem();
                it.Title = Pick(n, "name", "title", "description");
                it.Id = CleanId(Pick(n, "release", "releaseid", "releaseID", "id", "updateid"));
                it.Version = CleanVersion(Pick(n, "version", "dellversion", "vendorversion"));
                it.Category = Pick(n, "category");
                it.Type = Pick(n, "type", "updatetype", "componenttype");
                it.Urgency = Pick(n, "urgency", "severity", "criticality", "priority");
                it.Date = ParseDate(Pick(n, "date", "releasedate", "releasedatetime"));
                if (it.Title == null && it.Id == null) continue;
                it.Kind = KindOf(it.Category, it.Type, it.Title);
                l.Add(it);
                if (l.Count >= MaxItems) break;
            }
            if (nodes.Count == 0) error = "The Dell Command | Update report has no updates in a form PatchVice knows.";
            return l;
        }

        // "1.12.0,A03" or " v1.2 " -> "1.12.0" / "1.2".
        public static string CleanVersion(string v)
        {
            v = Clip(v, 60);
            if (v == null) return null;
            int c = v.IndexOf(',');
            if (c > 0) v = v.Substring(0, c).Trim();
            if (v.Length > 1 && (v[0] == 'v' || v[0] == 'V') && char.IsDigit(v[1])) v = v.Substring(1);
            return v.Length == 0 ? null : v;
        }

        // ---------- HP Image Assistant: /Operation:Analyze /Action:List ... /ReportFolder -> JSON or XML report ----------

        // JSON: {"HPIA":{"Recommendations":[{"TargetComponent":"BIOS","TargetVersion":"..","ReferenceVersion":"..","Recommendation":"..",
        //        "SoftPaq":{"Id":"sp150123","Name":"..","Version":"..","Category":"..","ReleaseDate":".."}}]}}. Where the array sits and some names are guesses.
        public static List<VendorItem> ParseHpia(string text, out string error)
        {
            error = null;
            List<VendorItem> l = new List<VendorItem>();
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) { error = "The HP Image Assistant report is empty or too big."; return l; }
            string t = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (t.StartsWith("<", StringComparison.Ordinal)) return ParseHpiaXml(t, out error);
            object root = Json.Parse(t);
            List<object> recs = FindList(root, "recommendations", 0);
            if (recs == null) { error = "The HP Image Assistant report has no recommendations list in a form PatchVice knows."; return l; }
            foreach (object o in recs)
            {
                Dictionary<string, object> r = o as Dictionary<string, object>;
                if (r == null) continue;
                Dictionary<string, object> sp = Sub(r, "softpaq") ?? Sub(r, "solution");
                VendorItem it = new VendorItem();
                it.Id = CleanId(Str(sp, "id", "softpaqid", "number") ?? Str(r, "softpaqid", "softpaq", "id"));
                it.Title = Clip(Str(sp, "name", "title") ?? Str(r, "name", "title", "targetcomponent"), MaxText);
                it.Version = CleanVersion(Str(sp, "version") ?? Str(r, "targetversion", "version"));
                it.Installed = CleanVersion(Str(r, "referenceversion", "installedversion", "currentversion"));
                it.Category = Clip(Str(sp, "category") ?? Str(r, "category", "targetcomponent"), MaxText);
                it.Type = Clip(Str(r, "targetcomponent", "type"), MaxText);
                it.Urgency = Clip(Str(sp, "importance", "severity", "priority") ?? Str(r, "importance", "severity", "priority"), 40);
                it.Date = ParseDate(Str(sp, "releasedate", "date") ?? Str(r, "releasedate", "date"));
                string rec = Str(r, "recommendation", "recommendationvalue");
                if (rec != null && Regex.IsMatch(rec, @"^\s*(no recommendation|none|not recommended)", RegexOptions.IgnoreCase)) continue;
                if (it.Id == null && it.Title == null) continue;
                it.Kind = KindOf(it.Category, it.Type, it.Title);
                l.Add(it);
                if (l.Count >= MaxItems) break;
            }
            return l;
        }

        static List<VendorItem> ParseHpiaXml(string xml, out string error)
        {
            error = null;
            List<VendorItem> l = new List<VendorItem>();
            XmlDocument d = LoadXml(xml);
            if (d == null) { error = "The HP Image Assistant report could not be read."; return l; }
            List<XmlNode> nodes = new List<XmlNode>();
            Walk(d, "recommendation", nodes, 0);
            foreach (XmlNode n in nodes)
            {
                VendorItem it = new VendorItem();
                it.Id = CleanId(Pick(n, "softpaqid", "softpaq", "id", "number"));
                it.Title = Pick(n, "name", "title", "targetcomponent");
                it.Version = CleanVersion(Pick(n, "targetversion", "version"));
                it.Installed = CleanVersion(Pick(n, "referenceversion", "installedversion"));
                it.Category = Pick(n, "category", "targetcomponent");
                it.Type = Pick(n, "targetcomponent", "type");
                it.Urgency = Pick(n, "importance", "severity", "priority");
                it.Date = ParseDate(Pick(n, "releasedate", "date"));
                if (it.Id == null && it.Title == null) continue;
                it.Kind = KindOf(it.Category, it.Type, it.Title);
                l.Add(it);
                if (l.Count >= MaxItems) break;
            }
            if (nodes.Count == 0) error = "The HP Image Assistant report has no recommendations in a form PatchVice knows.";
            return l;
        }

        static Dictionary<string, object> Sub(Dictionary<string, object> d, string key)
        {
            if (d == null) return null;
            foreach (KeyValuePair<string, object> kv in d)
                if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase)) return kv.Value as Dictionary<string, object>;
            return null;
        }

        static string Str(Dictionary<string, object> d, params string[] keys)
        {
            if (d == null) return null;
            foreach (string k in keys)
                foreach (KeyValuePair<string, object> kv in d)
                {
                    if (!string.Equals(kv.Key, k, StringComparison.OrdinalIgnoreCase)) continue;
                    if (kv.Value == null || kv.Value is Dictionary<string, object> || kv.Value is List<object>) continue;
                    string s = Clip(Json.Text(kv.Value), MaxText);
                    if (s != null) return s;
                }
            return null;
        }

        static List<object> FindList(object o, string key, int depth)
        {
            if (depth > 8) return null;
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d != null)
            {
                foreach (KeyValuePair<string, object> kv in d)
                    if (string.Equals(kv.Key, key, StringComparison.OrdinalIgnoreCase) && kv.Value is List<object>) return (List<object>)kv.Value;
                foreach (KeyValuePair<string, object> kv in d)
                {
                    List<object> r = FindList(kv.Value, key, depth + 1);
                    if (r != null) return r;
                }
            }
            return null;
        }

        // ---------- Lenovo: Thin Installer LIST output (log text or XML), System Update and Vantage history ----------

        // The text of a Thin Installer log or of a list written as XML. Lines look like "Package ID: r1xku03w; Title: ...; Version: 1.2.3; Type: 3",
        // or one "key: value" per line with a blank line or a new "Package ID" between packages. The exact lines are not documented:
        // the reader takes any key that looks like an id, a title, a version or a type.
        public static List<VendorItem> ParseLenovo(string text, out string error)
        {
            error = null;
            List<VendorItem> l = new List<VendorItem>();
            if (string.IsNullOrWhiteSpace(text) || text.Length > MaxChars) { error = "The Lenovo list is empty or too big."; return l; }
            string t = text.TrimStart('\uFEFF', ' ', '\t', '\r', '\n');
            if (t.StartsWith("<", StringComparison.Ordinal))
            {
                XmlDocument d = LoadXml(t);
                if (d == null) { error = "The Lenovo list could not be read."; return l; }
                List<XmlNode> nodes = new List<XmlNode>();
                Walk(d, "package", nodes, 0);
                if (nodes.Count == 0) Walk(d, "update", nodes, 0);
                foreach (XmlNode n in nodes)
                {
                    VendorItem it = new VendorItem();
                    it.Id = CleanId(Pick(n, "id", "packageid", "package_id"));
                    it.Title = Pick(n, "title", "name", "description");
                    it.Version = CleanVersion(Pick(n, "version", "packageversion"));
                    it.Category = Pick(n, "category");
                    it.Type = Pick(n, "type", "packagetype");
                    it.Urgency = Pick(n, "severity", "reboottype");
                    it.Date = ParseDate(Pick(n, "releasedate", "date"));
                    if (it.Id == null && it.Title == null) continue;
                    it.Kind = KindOf(it.Category, LenovoTypeText(it.Type), it.Title);
                    l.Add(it);
                    if (l.Count >= MaxItems) break;
                }
                return l;
            }
            Regex pair = new Regex(@"(?<![A-Za-z])(package\s*id|packageid|id|title|name|description|version|package\s*version|type|package\s*type|category)\s*[:=]\s*(.*)$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
            VendorItem cur = null;
            int lines = 0;
            using (StringReader r = new StringReader(t))
            {
                string line;
                while ((line = r.ReadLine()) != null)
                {
                    if (++lines > 100000) break;
                    if (line.Trim().Length == 0 || line.StartsWith("----", StringComparison.Ordinal) || line.StartsWith("====", StringComparison.Ordinal)) { Flush(l, ref cur); continue; }
                    foreach (string seg in line.Split(';', '|', '\t'))
                    {
                        Match m = pair.Match(seg);
                        if (!m.Success) continue;
                        string key = Regex.Replace(m.Groups[1].Value.ToLowerInvariant(), @"\s+", "");
                        string val = Clip(m.Groups[2].Value, MaxText);
                        if (val == null) continue;
                        bool isId = key == "packageid" || key == "id";
                        if (isId && cur != null && cur.Id != null) Flush(l, ref cur);
                        if (cur == null) cur = new VendorItem();
                        if (isId) cur.Id = CleanId(val);
                        else if (key == "title" || key == "name" || key == "description") { if (cur.Title == null) cur.Title = val; }
                        else if (key == "version" || key == "packageversion") cur.Version = CleanVersion(val);
                        else if (key == "type" || key == "packagetype") cur.Type = val;
                        else if (key == "category") cur.Category = val;
                    }
                    if (l.Count >= MaxItems) break;
                }
            }
            Flush(l, ref cur);
            if (l.Count == 0) error = "No packages were found in the Lenovo list.";
            return l;
        }

        static void Flush(List<VendorItem> l, ref VendorItem cur)
        {
            if (cur != null && (cur.Id != null || cur.Title != null) && l.Count < MaxItems)
            {
                cur.Kind = KindOf(cur.Category, LenovoTypeText(cur.Type), cur.Title);
                l.Add(cur);
            }
            cur = null;
        }

        // Thin Installer package types: 1 application, 2 driver, 3 BIOS, 4 firmware.
        public static string LenovoTypeText(string type)
        {
            switch ((type ?? "").Trim())
            {
                case "1": return "application";
                case "2": return "driver";
                case "3": return "bios";
                case "4": return "firmware";
                default: return type;
            }
        }
    }
}
