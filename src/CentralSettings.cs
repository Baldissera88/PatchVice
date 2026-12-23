namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // The central settings file (PatchVice-settings.json), schema 1:
    //   {"schema":1,"generated":"2026-12-23T09:30:00Z","by":"...","default":{...},"groups":{"Office":{...}},"devices":{"PC-0123":"Office"}}
    // A file on a share or in the cloud changes how every PC behaves, so it is data and nothing else: only the names below, each
    // with the value rules of the policy of the same name. Anything unknown or wrong makes the whole file invalid, and then nothing
    // of it is used. It cannot name an address, a program, a path or a script.
    public sealed class CentralSettings
    {
        public const int Schema = 1;
        public const int MaxBytes = 1024 * 1024;   // 1.5 (I): 20000 devices fit
        public const int MaxGroups = 200;
        public const int MaxDevices = 20000;
        public const int MaxGroupNameLength = 64;
        public const int MaxDeviceNameLength = 63;
        public const int MaxByLength = 120;
        public const string FileName = "PatchVice-settings.json";

        // The whole list. Do not add a name that points anywhere (a feed, a folder, a catalog source).
        static readonly string[] AllowedNames =
        {
            "SmartMode", "Ring", "RestartSchedule", "RestartDay", "MonthlyWeek", "RestartWindowStart", "RestartDeadlineHours",
            "RestartEnforcement", "IncludeOptional", "AllowBios", "ForceOutsideActiveHoursOnly", "BlockVendorRestarts", "Kinds", "Holds"
        };

        public static string[] Names { get { return (string[])AllowedNames.Clone(); } }

        static readonly string[] TopNames = { "schema", "generated", "by", "default", "groups", "devices" };
        static readonly string[] DateFormats = { "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd", "yyyy-MM-ddTHH:mmZ" };

        public DateTime Generated;
        public string By;
        // Setting name to value, in the form the policy readers take: text, long (switches are 0 or 1) or string[] (Holds).
        public readonly Dictionary<string, object> Default = NewValues();
        public readonly Dictionary<string, Dictionary<string, object>> Groups = new Dictionary<string, Dictionary<string, object>>(StringComparer.OrdinalIgnoreCase);
        // Computer name to group name.
        public readonly Dictionary<string, string> Devices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        public static Dictionary<string, object> NewValues()
        {
            return new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
        }

        // Letters, digits, space, - and _, at most 64, no space at the ends.
        public static bool IsGroupName(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > MaxGroupNameLength || s != s.Trim()) return false;
            foreach (char c in s)
                if (!char.IsLetterOrDigit(c) && c != ' ' && c != '-' && c != '_') return false;
            return true;
        }

        public static bool IsDeviceName(string s)
        {
            if (string.IsNullOrEmpty(s) || s.Length > MaxDeviceNameLength) return false;
            foreach (char c in s)
                if (!((c >= 'A' && c <= 'Z') || (c >= 'a' && c <= 'z') || (c >= '0' && c <= '9') || c == '-' || c == '_')) return false;
            return true;
        }

        // The setting name as it is spelled in the list, or null for a name that is not in it.
        public static string Canonical(string name)
        {
            foreach (string n in AllowedNames)
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return n;
            return null;
        }

        // Checks one value with the validators of the policies. A number outside the range is refused, not moved into it.
        public static bool TryValue(string name, object raw, out object value)
        {
            value = null;
            if (raw == null) return false;
            switch (Canonical(name))
            {
                case "SmartMode":
                {
                    SmartMode m;
                    if (!SmartSettingsReader.TryMode(raw, out m)) return false;
                    value = m.ToString();
                    return true;
                }
                case "Ring":
                {
                    Ring r;
                    if (!SmartSettingsReader.TryRing(raw, out r)) return false;
                    value = r.ToString();
                    return true;
                }
                case "RestartSchedule":
                {
                    RestartSchedule sc;
                    if (!SmartSettingsReader.TryScheduleValue(raw, out sc)) return false;
                    value = sc.ToString();
                    return true;
                }
                case "RestartDay":
                {
                    DayOfWeek d;
                    if (!SmartSettingsReader.TryDay(raw, out d)) return false;
                    value = d.ToString();
                    return true;
                }
                case "MonthlyWeek": return TryNumber(raw, 1, 5, out value);
                case "RestartDeadlineHours": return TryNumber(raw, 4, 336, out value);
                case "RestartWindowStart":
                {
                    int min;
                    if (!SmartSettingsReader.TryTime(raw, out min)) return false;
                    value = SmartText.Clock(min);
                    return true;
                }
                case "RestartEnforcement":
                {
                    RestartEnforcement e;
                    if (!SmartSettingsReader.TryEnforcement(raw, out e)) return false;
                    value = e.ToString();
                    return true;
                }
                case "IncludeOptional":
                case "AllowBios":
                case "ForceOutsideActiveHoursOnly":
                case "BlockVendorRestarts":
                {
                    bool b;
                    if (raw is bool) b = (bool)raw;
                    else if (!SmartSettingsReader.TryBool(raw, out b)) return false;
                    value = b ? 1L : 0L;
                    return true;
                }
                case "Kinds": return TryKinds(raw as string, out value);
                case "Holds": return TryHolds(raw, out value);
                default: return false;
            }
        }

        static bool TryNumber(object raw, int min, int max, out object value)
        {
            value = null;
            long n, clamped;
            if (!SmartSettingsReader.TryInt(raw, int.MinValue, int.MaxValue, out n)) return false;
            if (!SmartSettingsReader.TryInt(raw, min, max, out clamped) || clamped != n) return false;
            value = n;
            return true;
        }

        // At least one word, and every word a kind.
        static bool TryKinds(string text, out object value)
        {
            value = null;
            if (text == null) return false;
            foreach (string part in text.Split(new char[] { ',', ';', ' ', '\r', '\n', '\t' }, StringSplitOptions.RemoveEmptyEntries))
                if (SmartSettingsReader.ParseKinds(part).Count != 1) return false;
            List<UpdateKind> kinds = SmartSettingsReader.ParseKinds(text);
            if (kinds.Count == 0) return false;
            List<string> words = new List<string>();
            foreach (UpdateKind k in kinds) words.Add(k.ToString().ToLowerInvariant());
            value = string.Join(",", words.ToArray());
            return true;
        }

        // Text or a list of texts. Every entry has to be one the policy reader keeps; an empty list is allowed.
        static bool TryHolds(object raw, out object value)
        {
            value = null;
            List<string> parts = new List<string>();
            List<object> list = raw as List<object>;
            string[] arr = raw as string[];
            string text = raw as string;
            if (list != null)
            {
                foreach (object o in list)
                {
                    if (!(o is string)) return false;
                    parts.Add((string)o);
                }
            }
            else if (arr != null) parts.AddRange(arr);
            else if (text != null) parts.Add(text);
            else return false;
            Dictionary<string, bool> distinct = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            foreach (string part in parts)
            {
                if (part == null) return false;
                foreach (string piece in part.Split(';', '\r', '\n'))
                {
                    string e = piece.Trim();
                    if (e.Length == 0) continue;
                    if (SmartSettingsReader.ParseHolds(new string[] { e }).Count != 1) return false;
                    distinct[e] = true;
                }
            }
            List<string> holds = SmartSettingsReader.ParseHolds(parts.ToArray());
            // The reader stops at its limit; a longer list is refused, so no hold is lost without a word.
            if (holds.Count != distinct.Count) return false;
            value = holds.ToArray();
            return true;
        }

        // The strict reader. Null and an error sentence when the text is not a valid file; nothing of it is used then.
        public static CentralSettings Parse(string text, out string error)
        {
            return Parse(text, MaxBytes, out error);
        }

        internal static CentralSettings Parse(string text, int maxBytes, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text)) { error = "The settings file is empty."; return null; }
            if (text.Length > maxBytes || Encoding.UTF8.GetByteCount(text) > maxBytes) { error = "The settings file is larger than " + maxBytes / 1024 + " KB."; return null; }
            string t = text.TrimStart('\uFEFF');
            int end;
            bool complete;
            object root = Json.Parse(t, 0, true, out end, out complete);
            Dictionary<string, object> d = root as Dictionary<string, object>;
            if (d == null || !complete || t.Substring(end).Trim().Length > 0) { error = "The settings file is not valid JSON."; return null; }
            // The JSON reader keeps the last of two equal names, so a second one could hide what an administrator reads in the first.
            if (HasSameNameTwice(t)) { error = "The settings file has the same name twice."; return null; }
            foreach (string k in d.Keys)
                if (!IsTopName(k)) { error = "The settings file has a part that is not known."; return null; }
            object schema = Json.Get(d, "schema");
            if (!(schema is long) || (long)schema != Schema) { error = "The settings file has an unknown schema (only schema 1 is read)."; return null; }
            CentralSettings c = new CentralSettings();
            string gen = Json.Get(d, "generated") as string;
            if (gen == null || gen.Length > 30 || !DateTime.TryParseExact(gen, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out c.Generated))
            { error = "The settings file has no valid \"generated\" time."; return null; }
            if (d.ContainsKey("by"))
            {
                string by = d["by"] as string;
                if (by == null || by.Length > MaxByLength || HoldFeed.HasControl(by)) { error = "The settings file has a \"by\" that is not a short text."; return null; }
                c.By = by;
            }
            if (!ReadValues(Json.Get(d, "default"), c.Default, "default", out error)) return null;
            if (d.ContainsKey("groups"))
            {
                Dictionary<string, object> groups = d["groups"] as Dictionary<string, object>;
                if (groups == null) { error = "The \"groups\" of the settings file are not an object."; return null; }
                if (groups.Count > MaxGroups) { error = "The settings file has more than " + MaxGroups + " groups."; return null; }
                foreach (KeyValuePair<string, object> g in groups)
                {
                    if (!IsGroupName(g.Key)) { error = "A group of the settings file has a name that is not allowed."; return null; }
                    Dictionary<string, object> values = NewValues();
                    if (!ReadValues(g.Value, values, "group " + g.Key, out error)) return null;
                    c.Groups[g.Key] = values;
                }
            }
            if (d.ContainsKey("devices"))
            {
                Dictionary<string, object> devices = d["devices"] as Dictionary<string, object>;
                if (devices == null) { error = "The \"devices\" of the settings file are not an object."; return null; }
                if (devices.Count > MaxDevices) { error = "The settings file has more than " + MaxDevices + " devices."; return null; }
                foreach (KeyValuePair<string, object> v in devices)
                {
                    string group = v.Value as string;
                    if (!IsDeviceName(v.Key)) { error = "A device of the settings file has a name that is not a computer name."; return null; }
                    if (group == null || !c.Groups.ContainsKey(group)) { error = "The device " + v.Key + " of the settings file is in a group that does not exist."; return null; }
                    c.Devices[v.Key] = group;
                }
            }
            return c;
        }

        static bool IsTopName(string k)
        {
            foreach (string n in TopNames)
                if (string.Equals(n, k, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool ReadValues(object o, Dictionary<string, object> into, string where, out string error)
        {
            error = null;
            Dictionary<string, object> d = o as Dictionary<string, object>;
            if (d == null) { error = "The settings file has no settings object for " + where + "."; return false; }
            foreach (KeyValuePair<string, object> kv in d)
            {
                string name = Canonical(kv.Key);
                if (name == null) { error = "The settings of " + where + " have a name that central settings cannot set."; return false; }
                object value;
                if (!TryValue(name, kv.Value, out value)) { error = "The settings of " + where + " have a wrong value for " + name + "."; return false; }
                into[name] = value;
            }
            return true;
        }

        // For text that is already known to be valid JSON.
        internal static bool HasSameNameTwice(string t)
        {
            Stack<HashSet<string>> open = new Stack<HashSet<string>>();
            for (int i = 0; i < t.Length; i++)
            {
                char c = t[i];
                if (c == '{') open.Push(new HashSet<string>(StringComparer.OrdinalIgnoreCase));
                else if (c == '[') open.Push(null);
                else if (c == '}' || c == ']') { if (open.Count > 0) open.Pop(); }
                else if (c == '"')
                {
                    int from = i;
                    for (i++; i < t.Length && t[i] != '"'; i++)
                        if (t[i] == '\\') i++;
                    int next = i + 1;
                    while (next < t.Length && (char.IsWhiteSpace(t[next]) || t[next] == '\uFEFF')) next++;
                    if (next >= t.Length || t[next] != ':' || open.Count == 0 || open.Peek() == null) continue;
                    string name = Json.Parse(t.Substring(from, i - from + 1)) as string;
                    if (name != null && !open.Peek().Add(name)) return true;
                }
            }
            return false;
        }

        // The group of a PC: the policy CentralGroup, else the devices list, else none (null).
        public string GroupOf(string device, string policyGroup)
        {
            if (!string.IsNullOrEmpty(policyGroup)) return policyGroup;
            string g;
            return !string.IsNullOrEmpty(device) && Devices.TryGetValue(device, out g) ? g : null;
        }

        // The settings of one PC: default with the values of its group on top. A group the file does not have adds nothing.
        public Dictionary<string, object> For(string group)
        {
            Dictionary<string, object> result = NewValues();
            foreach (KeyValuePair<string, object> kv in Default) result[kv.Key] = kv.Value;
            Dictionary<string, object> g;
            if (!string.IsNullOrEmpty(group) && Groups.TryGetValue(group, out g))
                foreach (KeyValuePair<string, object> kv in g)
                {
                    // 1.5 review: holds add up (default and group); a group never takes a hold of the default away.
                    object before;
                    if (kv.Key == "Holds" && result.TryGetValue("Holds", out before)) result[kv.Key] = JoinHolds(before as string[], kv.Value as string[]);
                    else result[kv.Key] = kv.Value;
                }
            return result;
        }

        // Both lists, each hold once (case ignored), in that order.
        public static string[] JoinHolds(string[] first, string[] second)
        {
            List<string> all = new List<string>();
            foreach (string[] part in new string[][] { first, second })
            {
                if (part == null) continue;
                foreach (string h in part)
                {
                    if (string.IsNullOrEmpty(h)) continue;
                    bool have = false;
                    foreach (string x in all) if (string.Equals(x, h, StringComparison.OrdinalIgnoreCase)) have = true;
                    if (!have) all.Add(h);
                }
            }
            return all.ToArray();
        }

        // The same shape that Parse reads. Throws InvalidOperationException when the result would not be read by the PCs
        // (a wrong name or value, too many entries, more than 1 MB).
        public string ToJson()
        {
            string text = Render(false);
            string error;
            if (Parse(text, out error) == null) throw new InvalidOperationException(error);
            return text;
        }

        internal string Render(bool compact)
        {
            JsonWriter w = new JsonWriter(compact);
            w.Begin(null).Num("schema", Schema).Str("generated", Generated.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(By)) w.Str("by", By);
            WriteValues(w, "default", Default);
            w.Begin("groups");
            foreach (KeyValuePair<string, Dictionary<string, object>> g in Groups) WriteValues(w, g.Key, g.Value);
            w.End();
            w.Begin("devices");
            foreach (KeyValuePair<string, string> d in Devices) w.Str(d.Key, d.Value);
            w.End().End();
            return w.ToString() + "\n";
        }

        static void WriteValues(JsonWriter w, string key, Dictionary<string, object> values)
        {
            w.Begin(key);
            foreach (KeyValuePair<string, object> kv in values)
            {
                string name = Canonical(kv.Key);
                object v;
                if (name == null || !TryValue(name, kv.Value, out v)) throw new InvalidOperationException("The settings have a name or a value that central settings cannot set: " + kv.Key + ".");
                if (name == "IncludeOptional" || name == "AllowBios" || name == "ForceOutsideActiveHoursOnly" || name == "BlockVendorRestarts") w.Bool(name, (long)v == 1);
                else if (v is long) w.Num(name, (long)v);
                else if (v is string[])
                {
                    w.BeginArray(name);
                    foreach (string s in (string[])v) w.Str(null, s);
                    w.End();
                }
                else w.Str(name, (string)v);
            }
            w.End();
        }
    }
}
