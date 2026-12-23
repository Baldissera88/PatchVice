namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    public sealed class ApprovalEntry
    {
        // "lenovo:n3xgt12w" (vendor:id, SmartKeys).
        public string Key;
        // Null: approved in any version. Else only this version of the update.
        public string Version;
        public string Note;
        public string By;
        // UTC; null: not said.
        public DateTime? At;
    }

    // The approval list, schema 1: {"schema":1,"generated":"2026-12-23T09:30:00Z","approved":[{"key":"lenovo:n3xgt12w","version":"1.2.3",
    // "note":"...","by":"...","at":"..."}]}. Data, never commands: the reader accepts nothing but this shape. A name it does not know
    // makes the whole list invalid, because a misspelled "version" would otherwise approve every version.
    public sealed class ApprovalFeed
    {
        public const int Schema = 1;
        public const int MaxBytes = 256 * 1024;
        public const int MaxEntries = 5000;
        public const int MaxKeyLength = 200;
        public const int MaxVersionLength = 100;
        public const int MaxNoteLength = 200;
        public const int MaxByLength = 120;
        public const string FileName = "PatchVice-approvals.json";

        public DateTime Generated;
        public readonly List<ApprovalEntry> Approved = new List<ApprovalEntry>();

        const string DateOut = "yyyy-MM-ddTHH:mm:ssZ";
        static readonly string[] DateFormats = { "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd", "yyyy-MM-ddTHH:mmZ" };
        static readonly string[] RootNames = { "schema", "generated", "approved" };
        static readonly string[] EntryNames = { "key", "version", "note", "by", "at" };

        // vendor:id, one line, no spaces around.
        public static bool ValidKey(string key)
        {
            if (string.IsNullOrEmpty(key) || key.Length > MaxKeyLength || HoldFeed.HasControl(key) || key != key.Trim()) return false;
            int colon = key.IndexOf(':');
            if (colon < 1 || colon == key.Length - 1) return false;
            for (int i = 0; i < colon; i++) if (!char.IsLetter(key[i])) return false;
            return true;
        }

        public static bool ValidVersion(string v)
        {
            return !string.IsNullOrEmpty(v) && v.Trim().Length > 0 && v.Length <= MaxVersionLength && !HoldFeed.HasControl(v);
        }

        static bool ParseDate(string s, out DateTime d)
        {
            d = DateTime.MinValue;
            if (string.IsNullOrEmpty(s) || s.Length > 30) return false;
            if (!DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d)) return false;
            return d.Year >= 2000 && d.Year <= 2200;
        }

        static bool Known(Dictionary<string, object> d, string[] names)
        {
            foreach (string k in d.Keys) if (Array.IndexOf(names, k) < 0) return false;
            return true;
        }

        // An optional text: absent or null gives null. False when it is something else, too long or has control characters.
        static bool Optional(Dictionary<string, object> d, string name, int max, out string value)
        {
            value = null;
            object v = Json.Get(d, name);
            if (v == null) return true;
            string s = v as string;
            if (s == null || s.Length > max || HoldFeed.HasControl(s)) return false;
            value = s.Trim().Length == 0 ? null : s.Trim();
            return true;
        }

        // The strict reader. Null and an error sentence when the text is not a valid list; nothing of it is used then.
        public static ApprovalFeed Parse(string text, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text)) { error = "The approval list is empty."; return null; }
            if (Encoding.UTF8.GetByteCount(text) > MaxBytes) { error = "The approval list is larger than " + MaxBytes / 1024 + " KB."; return null; }
            string t = text.TrimStart('\uFEFF');
            int end;
            bool complete;
            object root = Json.Parse(t, 0, true, out end, out complete);
            Dictionary<string, object> d = root as Dictionary<string, object>;
            if (d == null || !complete || t.Substring(end).Trim().Length > 0) { error = "The approval list is not valid JSON."; return null; }
            // 1.5 review: the JSON reader keeps the last of two equal names, so a second one could hide what a person reads in the first.
            if (CentralSettings.HasSameNameTwice(t)) { error = "The approval list has the same name twice."; return null; }
            long? schema = Json.Get(d, "schema") is string ? null : Json.Long(Json.Get(d, "schema"));
            if (!schema.HasValue || schema.Value != Schema) { error = "The approval list has an unknown schema (only schema 1 is read)."; return null; }
            if (!Known(d, RootNames)) { error = "The approval list has a field that is not known."; return null; }
            ApprovalFeed f = new ApprovalFeed();
            if (!ParseDate(Json.Get(d, "generated") as string, out f.Generated)) { error = "The approval list has no valid \"generated\" time."; return null; }
            List<object> list = Json.Get(d, "approved") as List<object>;
            if (list == null) { error = "The approval list has no \"approved\" list."; return null; }
            if (list.Count > MaxEntries) { error = "The approval list has more than " + MaxEntries + " entries."; return null; }
            int n = 0;
            foreach (object item in list)
            {
                n++;
                string at = "Entry " + n + " of the approval list ";
                Dictionary<string, object> m = item as Dictionary<string, object>;
                if (m == null) { error = at + "is not an object."; return null; }
                if (!Known(m, EntryNames)) { error = at + "has a field that is not known."; return null; }
                ApprovalEntry e = new ApprovalEntry();
                string key = Json.Get(m, "key") as string;
                if (key == null || !ValidKey(key.Trim()) || key.Length > MaxKeyLength) { error = at + "has no valid key (vendor:id)."; return null; }
                e.Key = key.Trim();
                // A version that is there must say which: an empty one would widen the approval.
                if (m.ContainsKey("version"))
                {
                    string v = Json.Get(m, "version") as string;
                    if (!ValidVersion(v)) { error = at + "has a version that cannot be read."; return null; }
                    e.Version = v.Trim();
                }
                if (!Optional(m, "note", MaxNoteLength, out e.Note)) { error = at + "has a note that cannot be read."; return null; }
                if (!Optional(m, "by", MaxByLength, out e.By)) { error = at + "has a name in \"by\" that cannot be read."; return null; }
                string when;
                if (!Optional(m, "at", 30, out when)) { error = at + "has a time that cannot be read."; return null; }
                if (when != null)
                {
                    DateTime w;
                    if (!ParseDate(when, out w)) { error = at + "has a time that cannot be read."; return null; }
                    e.At = w;
                }
                f.Approved.Add(e);
            }
            return f;
        }

        // The JSON of the list, all of it: nothing is left out to fit. A writer checks the text with Parse before it saves it.
        public string ToJson()
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null).Num("schema", Schema).Str("generated", Generated.ToUniversalTime().ToString(DateOut, CultureInfo.InvariantCulture)).BeginArray("approved");
            foreach (ApprovalEntry e in Approved)
            {
                if (e == null) continue;
                w.Begin(null).Str("key", e.Key);
                if (e.Version != null) w.Str("version", e.Version);
                if (!string.IsNullOrEmpty(e.Note)) w.Str("note", e.Note);
                if (!string.IsNullOrEmpty(e.By)) w.Str("by", e.By);
                if (e.At.HasValue) w.Str("at", e.At.Value.ToUniversalTime().ToString(DateOut, CultureInfo.InvariantCulture));
                w.End();
            }
            w.End().End();
            return w.ToString() + "\n";
        }
    }
}
