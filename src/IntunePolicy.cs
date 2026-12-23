namespace PatchVice
{
    // 1.5 (E): the settings of one ring as the OMA-URI settings of an Intune custom profile for an ADMX-backed policy.
    //
    // How Windows names an ingested ADMX (Policy CSP). Nothing below is typed per policy: it all comes from the ADMX.
    //   The ADMX itself:  ./Device/Vendor/MSFT/Policy/ConfigOperations/ADMXInstall/<AppName>/Policy/<UniqueId>
    //                     value: the text of the ADMX file. The ADML is not needed.
    //   One policy:       ./Device/Vendor/MSFT/Policy/Config/<AppName>~Policy~<category>~<child category>/<policy name>
    //     - "Policy" is the setting type of the ADMXInstall address.
    //     - The category path is the name attributes (never the display names) from the top category down to the parent
    //       category of the policy, joined with ~.
    //     - <policy name> is the name attribute of the policy. ./Device is for class Machine; only Machine is used here.
    //   The value of a policy that is on:   <enabled/> and one <data id="element id" value="..."/> per element
    //   The value of a policy that is off:  <disabled/>
    //     - text and decimal: the text or the number.  enum: the value of the chosen item, not its display name.
    //     - boolean: true or false.  list: name and value pairs, all parts joined with &#xF000; (a list without
    //       explicit value names repeats the item as name and value).
    //     - Every value is XML-escaped inside the string.
    // Limits: Windows refuses ingested policies that write under System, Software\Microsoft or Software\Policies\Microsoft
    // (apart from a short list of exceptions). All PatchVice keys are under Software\Policies\PatchVice. The ADMX must not
    // need another ADMX (no <using>). The ADMX has to reach a PC before its policies can be set; Intune tries again when
    // the first sync was too early.

    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Xml;

    // One setting of a custom profile.
    public sealed class IntuneOmaSetting
    {
        public string DisplayName;
        public string OmaUri;
        public string Value;
        // The setting in plain words, for the preview. For the ADMX itself it names the file, not its text.
        public string Plain;
    }

    public sealed class AdmxElement
    {
        public string Kind;          // text, decimal, enum, boolean, list
        public string Id;
        public string ValueName;
        public bool Required;
        public bool ExplicitValue;   // list
        public decimal? Min, Max;
        // enum: registry value as text -> display name
        public Dictionary<string, string> Items = new Dictionary<string, string>(StringComparer.Ordinal);
    }

    public sealed class AdmxPolicy
    {
        public string Name;
        public string Class;
        public string Key;
        public string ValueName;
        public string DisplayName;
        public string CategoryPath;              // PatchVice~PatchViceSmart
        public string EnabledValue, DisabledValue;
        public List<AdmxElement> Elements = new List<AdmxElement>();
    }

    // The parts of an ADMX (and the display names of its ADML) that the OMA-URI settings need.
    public sealed class AdmxFile
    {
        const string Ns = "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions";
        const int MaxChars = 1024 * 1024;

        public readonly Dictionary<string, AdmxPolicy> Policies = new Dictionary<string, AdmxPolicy>(StringComparer.Ordinal);
        public string Text;

        static XmlDocument Load(string text)
        {
            XmlReaderSettings s = new XmlReaderSettings();
            s.DtdProcessing = DtdProcessing.Prohibit;
            s.XmlResolver = null;
            s.MaxCharactersInDocument = MaxChars;
            XmlDocument x = new XmlDocument();
            x.XmlResolver = null;
            using (StringReader sr = new StringReader(text))
            using (XmlReader r = XmlReader.Create(sr, s)) x.Load(r);
            return x;
        }

        static string Attr(XmlNode n, string name)
        {
            if (n == null || n.Attributes == null) return null;
            XmlAttribute a = n.Attributes[name];
            return a == null ? null : a.Value;
        }

        // $(string.Id) as the text of the ADML, else the fallback.
        static string Resolve(Dictionary<string, string> strings, string reference, string fallback)
        {
            string v;
            if (reference != null && reference.StartsWith("$(string.", StringComparison.Ordinal) && reference.EndsWith(")", StringComparison.Ordinal)
                && strings.TryGetValue(reference.Substring(9, reference.Length - 10), out v)) return v;
            return fallback;
        }

        // <decimal value="1"/> or <string>On</string> under a value node, as text; null when there is none.
        static string ValueOf(XmlNode holder, XmlNamespaceManager n)
        {
            if (holder == null) return null;
            XmlNode d = holder.SelectSingleNode("p:decimal", n);
            if (d != null) return Attr(d, "value");
            XmlNode s = holder.SelectSingleNode("p:string", n);
            return s == null ? null : s.InnerText;
        }

        public static AdmxFile Parse(string admx, string adml)
        {
            if (string.IsNullOrEmpty(admx)) throw new FormatException("The policy file is empty.");
            try { return Read(admx.TrimStart('\uFEFF'), adml == null ? null : adml.TrimStart('\uFEFF')); }
            catch (XmlException ex) { throw new FormatException("The policy file could not be read. " + ex.Message); }
        }

        static AdmxFile Read(string admx, string adml)
        {
            AdmxFile f = new AdmxFile();
            f.Text = admx;
            XmlDocument x = Load(admx);
            XmlNamespaceManager n = new XmlNamespaceManager(x.NameTable);
            n.AddNamespace("p", Ns);

            Dictionary<string, string> strings = new Dictionary<string, string>(StringComparer.Ordinal);
            if (adml != null)
            {
                XmlDocument l = Load(adml);
                XmlNamespaceManager nl = new XmlNamespaceManager(l.NameTable);
                nl.AddNamespace("p", Ns);
                foreach (XmlNode s in l.SelectNodes("//p:stringTable/p:string", nl)) strings[Attr(s, "id") ?? ""] = s.InnerText;
            }

            Dictionary<string, string> parents = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (XmlNode c in x.SelectNodes("/p:policyDefinitions/p:categories/p:category", n))
                parents[Attr(c, "name") ?? ""] = Attr(c.SelectSingleNode("p:parentCategory", n), "ref");

            foreach (XmlNode p in x.SelectNodes("/p:policyDefinitions/p:policies/p:policy", n))
            {
                AdmxPolicy a = new AdmxPolicy();
                a.Name = Attr(p, "name");
                a.Class = Attr(p, "class");
                a.Key = Attr(p, "key");
                a.ValueName = Attr(p, "valueName");
                a.DisplayName = Resolve(strings, Attr(p, "displayName"), a.Name);
                a.CategoryPath = PathOf(parents, Attr(p.SelectSingleNode("p:parentCategory", n), "ref"), a.Name);
                a.EnabledValue = ValueOf(p.SelectSingleNode("p:enabledValue", n), n);
                a.DisabledValue = ValueOf(p.SelectSingleNode("p:disabledValue", n), n);
                foreach (XmlNode e in p.SelectNodes("p:elements/*", n))
                {
                    AdmxElement el = new AdmxElement();
                    el.Kind = e.LocalName;
                    el.Id = Attr(e, "id");
                    el.ValueName = Attr(e, "valueName") ?? Attr(e, "key");
                    el.Required = Attr(e, "required") == "true";
                    el.ExplicitValue = Attr(e, "explicitValue") == "true";
                    decimal d;
                    if (decimal.TryParse(Attr(e, "minValue"), NumberStyles.Integer, CultureInfo.InvariantCulture, out d)) el.Min = d;
                    if (decimal.TryParse(Attr(e, "maxValue"), NumberStyles.Integer, CultureInfo.InvariantCulture, out d)) el.Max = d;
                    // The defaults of the ADMX schema for a decimal.
                    if (el.Kind == "decimal") { if (!el.Min.HasValue) el.Min = 0; if (!el.Max.HasValue) el.Max = 9999; }
                    foreach (XmlNode item in e.SelectNodes("p:item", n))
                    {
                        string v = ValueOf(item.SelectSingleNode("p:value", n), n);
                        if (v != null) el.Items[v] = Resolve(strings, Attr(item, "displayName"), v);
                    }
                    a.Elements.Add(el);
                }
                if (string.IsNullOrEmpty(a.Name)) throw new FormatException("A policy has no name.");
                f.Policies[a.Name] = a;
            }
            if (f.Policies.Count == 0) throw new FormatException("The policy file has no policy.");
            return f;
        }

        static string PathOf(Dictionary<string, string> parents, string category, string policy)
        {
            List<string> path = new List<string>();
            string c = category;
            while (c != null)
            {
                if (!parents.ContainsKey(c) || path.Contains(c)) throw new FormatException("The category of the policy " + policy + " is not defined in the file.");
                path.Insert(0, c);
                c = parents[c];
            }
            if (path.Count == 0) throw new FormatException("The policy " + policy + " has no category.");
            return string.Join("~", path.ToArray());
        }

        // The policy that writes this registry value, and the element when the value belongs to one.
        public AdmxPolicy Find(string key, string valueName, out AdmxElement element)
        {
            element = null;
            foreach (AdmxPolicy p in Policies.Values)
            {
                if (!string.Equals(p.Key, key, StringComparison.OrdinalIgnoreCase)) continue;
                if (string.Equals(p.ValueName, valueName, StringComparison.OrdinalIgnoreCase)) return p;
                foreach (AdmxElement e in p.Elements)
                    if (string.Equals(e.ValueName, valueName, StringComparison.OrdinalIgnoreCase)) { element = e; return p; }
            }
            return null;
        }
    }

    public static class IntunePolicy
    {
        public const string AppName = "PatchVice";
        public const string SettingType = "Policy";
        public const string AdmxId = "PatchViceAdmx";
        const string StableNamespace = "Baldissera88.Policies.PatchVice";

        public static string IngestUri
        {
            get { return "./Device/Vendor/MSFT/Policy/ConfigOperations/ADMXInstall/" + AppName + "/" + SettingType + "/" + AdmxId; }
        }

        public static string PolicyUri(AdmxPolicy p)
        {
            return "./Device/Vendor/MSFT/Policy/Config/" + AppName + "~" + SettingType + "~" + p.CategoryPath + "/" + p.Name;
        }

        // The Intune copy of the ADMX, with the same two name changes as admx-pack.sh: its own namespace and prefix per version.
        public static string IntuneAdmx(string admx, string version)
        {
            string[] v = (version ?? "").Split('.');
            int major, minor;
            if (v.Length < 2 || !int.TryParse(v[0], NumberStyles.None, CultureInfo.InvariantCulture, out major)
                || !int.TryParse(v[1], NumberStyles.None, CultureInfo.InvariantCulture, out minor)) throw new ArgumentException("The version has no major and minor number.");
            string mm = major.ToString(CultureInfo.InvariantCulture) + "_" + minor.ToString(CultureInfo.InvariantCulture);
            return admx.TrimStart('\uFEFF')
                .Replace("namespace=\"" + StableNamespace + "\"", "namespace=\"" + StableNamespace + ".v" + mm + "\"")
                .Replace("<target prefix=\"patchvice\"", "<target prefix=\"patchvice" + mm.Replace("_", "") + "\"");
        }

        // The copy of the policy file inside the program. A file next to the program is not used: what goes to a tenant is
        // what this version was built with.
        public static string Resource(string name)
        {
            using (Stream s = typeof(IntunePolicy).Assembly.GetManifestResourceStream(name))
            {
                if (s == null) throw new FileNotFoundException("The policy file " + name + " is not part of this build.");
                using (StreamReader r = new StreamReader(s, Encoding.UTF8, true)) return r.ReadToEnd();
            }
        }

        public static AdmxFile Current()
        {
            return AdmxFile.Parse(IntuneAdmx(Resource(SmartPolicyFiles.AdmxName), AppInfo.Version), Resource(SmartPolicyFiles.AdmlName));
        }

        // Escapes a value for an attribute. Line breaks and tabs are written as numbers so they survive.
        public static string XmlEscape(string s)
        {
            StringBuilder b = new StringBuilder();
            string t = s ?? "";
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (c == '&') b.Append("&amp;");
                else if (c == '<') b.Append("&lt;");
                else if (c == '>') b.Append("&gt;");
                else if (c == '"') b.Append("&quot;");
                else if (c == '\'') b.Append("&apos;");
                else if (c == '\r') b.Append("&#xD;");
                else if (c == '\n') b.Append("&#xA;");
                else if (c == '\t') b.Append("&#x9;");
                else if (char.IsHighSurrogate(c) && i + 1 < t.Length && char.IsLowSurrogate(t[i + 1])) { b.Append(c).Append(t[i + 1]); i++; }
                else if (c < ' ' || char.IsSurrogate(c) || c == '\uFFFE' || c == '\uFFFF') throw new ArgumentException("A value holds a character that XML cannot carry.");
                else b.Append(c);
            }
            return b.ToString();
        }

        // The parts of a list value. A list is given as one item per line; with explicit value names each line is name=value.
        static string ListValue(AdmxElement e, string value)
        {
            List<string> parts = new List<string>();
            foreach (string line in (value ?? "").Split(new char[] { '\n' }, StringSplitOptions.RemoveEmptyEntries))
            {
                string item = line.TrimEnd('\r');
                if (item.Length == 0) continue;
                if (item.IndexOf('\uF000') >= 0) throw new ArgumentException("A list item holds the list separator.");
                if (e.ExplicitValue)
                {
                    int eq = item.IndexOf('=');
                    if (eq <= 0) throw new ArgumentException("A list item of " + e.Id + " has to be name=value.");
                    parts.Add(XmlEscape(item.Substring(0, eq)));
                    parts.Add(XmlEscape(item.Substring(eq + 1)));
                }
                else
                {
                    parts.Add(XmlEscape(item));
                    parts.Add(XmlEscape(item));
                }
            }
            return string.Join("&#xF000;", parts.ToArray());
        }

        // Checks one value against its element and gives the text of value="..." (escaped) and the value in plain words.
        static string DataValue(AdmxPolicy p, AdmxElement e, string value, out string plain)
        {
            plain = value;
            switch (e.Kind)
            {
                case "text":
                    return XmlEscape(value);
                case "decimal":
                    {
                        decimal d;
                        if (!decimal.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out d) || d < e.Min.Value || d > e.Max.Value)
                            throw new ArgumentException("The value of " + p.Name + " has to be a number from " + e.Min + " to " + e.Max + ".");
                        return d.ToString(CultureInfo.InvariantCulture);
                    }
                case "enum":
                    if (!e.Items.TryGetValue(value ?? "", out plain)) throw new ArgumentException("\"" + value + "\" is not one of the choices of " + p.Name + ".");
                    return XmlEscape(value);
                case "boolean":
                    {
                        bool on = value == "1" || string.Equals(value, "true", StringComparison.OrdinalIgnoreCase);
                        if (!on && value != "0" && !string.Equals(value, "false", StringComparison.OrdinalIgnoreCase)) throw new ArgumentException("The value of " + p.Name + " has to be true or false.");
                        plain = on ? "Yes" : "No";
                        return on ? "true" : "false";
                    }
                case "list":
                    plain = (value ?? "").Replace("\r", "").Replace("\n", ", ");
                    return ListValue(e, value);
                default:
                    throw new ArgumentException("The policy " + p.Name + " has a kind of value that PatchVice cannot write (" + e.Kind + ").");
            }
        }

        // One policy with the values of its elements (by element id), or with null to turn it off. A policy without elements is
        // turned on with an empty dictionary.
        public static IntuneOmaSetting Setting(AdmxPolicy p, IDictionary<string, string> data)
        {
            if (p.Class != "Machine") throw new ArgumentException("The policy " + p.Name + " is not a computer policy.");
            IntuneOmaSetting s = new IntuneOmaSetting();
            s.DisplayName = p.DisplayName;
            s.OmaUri = PolicyUri(p);
            if (data == null)
            {
                s.Value = "<disabled/>";
                s.Plain = p.DisplayName + ": Disabled";
                return s;
            }
            StringBuilder b = new StringBuilder("<enabled/>");
            List<string> words = new List<string>();
            int used = 0;
            foreach (AdmxElement e in p.Elements)
            {
                string value, plain;
                if (!data.TryGetValue(e.Id, out value))
                {
                    if (e.Required) throw new ArgumentException("The policy " + p.Name + " needs a value for " + e.Id + ".");
                    continue;
                }
                used++;
                b.Append("<data id=\"").Append(XmlEscape(e.Id)).Append("\" value=\"").Append(DataValue(p, e, value, out plain)).Append("\"/>");
                words.Add(plain);
            }
            if (used != data.Count) throw new ArgumentException("The policy " + p.Name + " has no such element.");
            s.Value = b.ToString();
            s.Plain = p.DisplayName + ": " + (words.Count == 0 ? "Enabled" : string.Join(", ", words.ToArray()));
            return s;
        }

        // A value in .reg syntax (dword:00000002 or "text") as plain text.
        static string RegText(string reg)
        {
            if (reg.StartsWith("dword:", StringComparison.Ordinal))
                return uint.Parse(reg.Substring(6), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture);
            if (reg.Length >= 2 && reg[0] == '"' && reg[reg.Length - 1] == '"') return reg.Substring(1, reg.Length - 2);
            throw new ArgumentException("A ring value has a kind that PatchVice cannot write.");
        }

        // The settings of registry values under the Smart policy key, the ADMX first.
        public static List<IntuneOmaSetting> Build(AdmxFile admx, IList<KeyValuePair<string, string>> regValues)
        {
            List<IntuneOmaSetting> list = new List<IntuneOmaSetting>();
            IntuneOmaSetting ingest = new IntuneOmaSetting();
            ingest.DisplayName = "PatchVice policy definitions (ADMX)";
            ingest.OmaUri = IngestUri;
            ingest.Value = admx.Text;
            ingest.Plain = "The policy definitions of PatchVice " + AppInfo.Version + " (ADMX)";
            list.Add(ingest);

            List<AdmxPolicy> order = new List<AdmxPolicy>();
            Dictionary<string, Dictionary<string, string>> data = new Dictionary<string, Dictionary<string, string>>(StringComparer.Ordinal);
            foreach (KeyValuePair<string, string> v in regValues)
            {
                AdmxElement element;
                AdmxPolicy p = admx.Find(SmartRollout.PolicyKey, v.Key, out element);
                if (p == null) throw new ArgumentException("The policy definitions have no setting for " + v.Key + ".");
                string text = RegText(v.Value);
                Dictionary<string, string> d;
                if (!data.TryGetValue(p.Name, out d)) { order.Add(p); data[p.Name] = d = new Dictionary<string, string>(StringComparer.Ordinal); }
                if (element != null) d[element.Id] = text;
                else if (text == p.EnabledValue) { }
                else if (text == p.DisabledValue) data[p.Name] = null;
                else throw new ArgumentException("The policy " + p.Name + " cannot hold the value " + text + ".");
            }
            foreach (AdmxPolicy p in order) list.Add(Setting(p, data[p.Name]));
            return list;
        }

        public static List<IntuneOmaSetting> ForRing(Ring ring)
        {
            return Build(Current(), SmartRings.RegValues(ring));
        }
    }
}
