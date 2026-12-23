namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    public sealed class HoldFeedEntry
    {
        // "lenovo:n3xgt12w" (vendor:id) or the id alone.
        public string Key;
        public string Reason;
        // UTC; null: no end.
        public DateTime? Until;
    }

    // The hold feed, schema 1: {"schema":1,"generated":"2026-12-18T09:30:00Z","holds":[{"key":"lenovo:n3xgt12w","reason":"...","until":"..."}]}.
    // A feed only adds holds. Data, never commands: the reader accepts nothing but this shape.
    public sealed class HoldFeed
    {
        public const int Schema = 1;
        public const int MaxBytes = 64 * 1024;
        public const int MaxHolds = 1000;
        public const int MaxKeyLength = 200;
        public const int MaxReasonLength = 200;
        public const string FileName = "PatchVice-holds.json";

        public DateTime Generated;
        public readonly List<HoldFeedEntry> Holds = new List<HoldFeedEntry>();

        static readonly string[] DateFormats = { "yyyy-MM-ddTHH:mm:ssZ", "yyyy-MM-ddTHH:mm:ss.fffZ", "yyyy-MM-ddTHH:mm:ss", "yyyy-MM-dd", "yyyy-MM-ddTHH:mmZ" };

        public static bool HasControl(string s)
        {
            foreach (char c in s) if (c < ' ' || c == '\u007F' || (c >= '\u0080' && c <= '\u009F') || IsHiddenMark(c)) return true;
            return false;
        }

        // 1.5 review: line and paragraph separators and the marks that turn the reading direction; they change how a text is shown.
        public static bool IsHiddenMark(char c)
        {
            return c == '\u2028' || c == '\u2029' || (c >= '\u202A' && c <= '\u202E') || (c >= '\u2066' && c <= '\u2069') || c == '\u200E' || c == '\u200F';
        }

        // A reason for the feed: one line, no control characters, at most 200 characters.
        public static string CleanReason(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder();
            foreach (char c in s) b.Append(c < ' ' || c == '\u007F' || (c >= '\u0080' && c <= '\u009F') ? ' ' : c);
            string t = System.Text.RegularExpressions.Regex.Replace(b.ToString(), "\\s+", " ").Trim();
            return t.Length > MaxReasonLength ? t.Substring(0, MaxReasonLength).Trim() : t;
        }

        static bool ParseDate(string s, out DateTime d)
        {
            d = DateTime.MinValue;
            if (string.IsNullOrEmpty(s) || s.Length > 30) return false;
            if (!DateTime.TryParseExact(s, DateFormats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out d)) return false;
            return d.Year >= 2000 && d.Year <= 2200;
        }

        // The strict reader. Null and an error sentence when the text is not a valid feed; nothing of it is used then.
        public static HoldFeed Parse(string text, out string error)
        {
            error = null;
            if (string.IsNullOrEmpty(text)) { error = "The hold feed is empty."; return null; }
            if (Encoding.UTF8.GetByteCount(text) > MaxBytes) { error = "The hold feed is larger than " + MaxBytes / 1024 + " KB."; return null; }
            string t = text.TrimStart('\uFEFF');
            int end;
            bool complete;
            object root = Json.Parse(t, 0, true, out end, out complete);
            Dictionary<string, object> d = root as Dictionary<string, object>;
            if (d == null || !complete || t.Substring(end).Trim().Length > 0) { error = "The hold feed is not valid JSON."; return null; }
            long? schema = Json.Long(Json.Get(d, "schema"));
            if (!schema.HasValue || schema.Value != Schema) { error = "The hold feed has an unknown schema (only schema 1 is read)."; return null; }
            HoldFeed f = new HoldFeed();
            string gen = Json.Get(d, "generated") as string;
            if (!ParseDate(gen, out f.Generated)) { error = "The hold feed has no valid \"generated\" time."; return null; }
            List<object> list = Json.Get(d, "holds") as List<object>;
            if (list == null) { error = "The hold feed has no \"holds\" list."; return null; }
            if (list.Count > MaxHolds) { error = "The hold feed has more than " + MaxHolds + " holds."; return null; }
            int n = 0;
            foreach (object item in list)
            {
                n++;
                Dictionary<string, object> m = item as Dictionary<string, object>;
                if (m == null) { error = "Hold " + n + " of the feed is not an object."; return null; }
                HoldFeedEntry e = new HoldFeedEntry();
                string key = Json.Get(m, "key") as string;
                if (key == null || key.Trim().Length == 0 || key.Length > MaxKeyLength || HasControl(key)) { error = "Hold " + n + " of the feed has no valid key."; return null; }
                e.Key = key.Trim();
                object r = Json.Get(m, "reason");
                if (r != null && !(r is string)) { error = "Hold " + n + " of the feed has a reason that is not text."; return null; }
                string reason = (string)r ?? "";
                if (reason.Length > MaxReasonLength || HasControl(reason)) { error = "Hold " + n + " of the feed has a reason that is too long or has control characters."; return null; }
                e.Reason = reason.Trim();
                object u = Json.Get(m, "until");
                if (u != null && !(u is string)) { error = "Hold " + n + " of the feed has an end time that is not text."; return null; }
                string us = (string)u;
                if (!string.IsNullOrEmpty(us))
                {
                    DateTime ud;
                    if (!ParseDate(us, out ud)) { error = "Hold " + n + " of the feed has an end time that cannot be read."; return null; }
                    e.Until = ud;
                }
                f.Holds.Add(e);
            }
            return f;
        }

        // The JSON of the feed; the last holds are left out when the text would pass 64 KB, so the clients can read it.
        public string ToJson()
        {
            int max = Holds.Count;
            string text = Render(max);
            while (max > 0 && Encoding.UTF8.GetByteCount(text) > MaxBytes)
            {
                max = Math.Max(0, max - Math.Max(1, max / 10));
                text = Render(max);
            }
            return text;
        }

        string Render(int limit)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null).Num("schema", Schema).Str("generated", Generated.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture)).BeginArray("holds");
            int count = 0;
            foreach (HoldFeedEntry e in Holds)
            {
                if (count >= MaxHolds || count >= limit || e == null || string.IsNullOrEmpty(e.Key) || e.Key.Length > MaxKeyLength || HasControl(e.Key)) continue;
                w.Begin(null).Str("key", e.Key).Str("reason", CleanReason(e.Reason));
                if (e.Until.HasValue) w.Str("until", e.Until.Value.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                w.End();
                count++;
            }
            w.End().End();
            return w.ToString() + "\n";
        }

        // The holds that have not ended at nowUtc.
        public List<HoldFeedEntry> Active(DateTime nowUtc)
        {
            List<HoldFeedEntry> l = new List<HoldFeedEntry>();
            foreach (HoldFeedEntry e in Holds)
                if (!e.Until.HasValue || e.Until.Value > nowUtc) l.Add(e);
            return l;
        }
    }
}
