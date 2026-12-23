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
        // 1.6 (P): "Pause everything"; null when the feed has no pause.
        public HoldPause Pause;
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
            // 1.6 (P): a pause that is not exactly right makes the whole feed invalid, so the PC keeps its last good copy.
            object pause;
            if (d.TryGetValue("pause", out pause))
            {
                f.Pause = ReadPause(pause, out error);
                if (f.Pause == null) return null;
            }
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

        // ---------- 1.6 (P): the pause ----------

        static HoldPause ReadPause(object value, out string error)
        {
            error = null;
            Dictionary<string, object> m = value as Dictionary<string, object>;
            if (m == null) { error = "The pause of the feed is not an object."; return null; }
            foreach (string name in m.Keys)
                if (!IsPauseName(name)) { error = "The pause of the feed has a name that is not known."; return null; }
            HoldPause p = new HoldPause();
            if (!ParseDate(Json.Get(m, "since") as string, out p.Since)) { error = "The pause of the feed has no valid \"since\" time."; return null; }
            object v;
            if (m.TryGetValue("by", out v))
            {
                string s = v as string;
                if (s == null || s.Length > HoldPause.MaxByLength || HasControl(s)) { error = "The pause of the feed has a wrong \"by\"."; return null; }
                p.By = s.Trim();
            }
            if (m.TryGetValue("reason", out v))
            {
                string s = v as string;
                if (s == null || s.Length > MaxReasonLength || HasControl(s)) { error = "The pause of the feed has a wrong \"reason\"."; return null; }
                p.Reason = s.Trim();
            }
            if (m.TryGetValue("until", out v))
            {
                DateTime until;
                if (!ParseDate(v as string, out until)) { error = "The pause of the feed has a wrong \"until\" time."; return null; }
                p.Until = until;
            }
            if (m.TryGetValue("rings", out v))
            {
                List<object> l = v as List<object>;
                if (l == null || l.Count == 0 || l.Count > 10) { error = "The pause of the feed has a wrong list of rings."; return null; }
                p.Rings = new List<Ring>();
                foreach (object o in l)
                {
                    Ring ring;
                    if (!HoldPause.TryRing(o as string, out ring)) { error = "The pause of the feed names a ring that is not known."; return null; }
                    if (!p.Rings.Contains(ring)) p.Rings.Add(ring);
                }
            }
            return p;
        }

        static bool IsPauseName(string name)
        {
            foreach (string n in new string[] { "since", "by", "reason", "until", "rings" })
                if (string.Equals(n, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // For a writer that finds a file it cannot read: the pause in it, read as far as possible, so a save does not end it.
        // mentioned: the file speaks of a pause. Null with mentioned true: there is one and it cannot be read.
        public static HoldPause SalvagePause(string text, out bool mentioned)
        {
            mentioned = text != null && text.IndexOf("\"pause\"", StringComparison.OrdinalIgnoreCase) >= 0;
            if (!mentioned) return null;
            int end;
            bool complete;
            Dictionary<string, object> d = Json.Parse(text.TrimStart('\uFEFF'), 0, true, out end, out complete) as Dictionary<string, object>;
            Dictionary<string, object> m = d == null || !complete ? null : Json.Get(d, "pause") as Dictionary<string, object>;
            if (m == null) return null;
            HoldPause p = new HoldPause();
            if (!ParseDate(Json.Get(m, "since") as string, out p.Since)) return null;
            p.By = HoldPause.CleanBy(Json.Get(m, "by") as string);
            p.Reason = CleanReason(Json.Get(m, "reason") as string);
            DateTime until;
            if (ParseDate(Json.Get(m, "until") as string, out until)) p.Until = until;
            // Rings that are not all known mean every ring: pausing more is the safe side.
            List<object> l = Json.Get(m, "rings") as List<object>;
            if (l != null && l.Count > 0)
            {
                List<Ring> rings = new List<Ring>();
                bool all = false;
                foreach (object o in l)
                {
                    Ring ring;
                    if (!HoldPause.TryRing(o as string, out ring)) all = true;
                    else if (!rings.Contains(ring)) rings.Add(ring);
                }
                if (!all) p.Rings = rings;
            }
            return p;
        }

        static string Stamp(DateTime t)
        {
            return t.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture);
        }

        void RenderPause(JsonWriter w)
        {
            if (Pause == null) return;
            w.Begin("pause").Str("since", Stamp(Pause.Since));
            string by = HoldPause.CleanBy(Pause.By);
            if (by.Length > 0) w.Str("by", by);
            string reason = CleanReason(Pause.Reason);
            if (reason.Length > 0) w.Str("reason", reason);
            if (Pause.Until.HasValue) w.Str("until", Stamp(Pause.Until.Value));
            if (Pause.Rings != null && Pause.Rings.Count > 0)
            {
                w.BeginArray("rings");
                foreach (Ring r in Pause.Rings) w.Str(null, r.ToString());
                w.End();
            }
            w.End();
        }

        // 1.6 review: when the text would pass 64 KB, the reasons are cut to these lengths, one after the other, before any hold is
        // left out.
        static readonly int[] ReasonLengths = { MaxReasonLength, 100, 50, 20, 0 };

        // The JSON of the feed. When the text would pass 64 KB, the reasons are shortened; when that is not enough, the last holds
        // are left out, so the clients can read it.
        public string ToJson()
        {
            string text = null;
            foreach (int length in ReasonLengths)
            {
                text = Render(Holds.Count, length);
                if (Encoding.UTF8.GetByteCount(text) <= MaxBytes) return text;
            }
            int max = Holds.Count;
            while (max > 0 && Encoding.UTF8.GetByteCount(text) > MaxBytes)
            {
                max = Math.Max(0, max - Math.Max(1, max / 10));
                text = Render(max, 0);
            }
            return text;
        }

        public const string FullText = "The hold list is full: with this change it would be larger than PCs read (64 KB or 1000 holds). Nothing was saved. Release holds that are no longer needed, then try again.";

        // 1.6 review: the JSON with every hold in it. Throws InvalidOperationException when they do not all fit: an administrator
        // is told, and no hold is lost without a word.
        public string ToJsonWhole()
        {
            string text = ToJson(), error;
            int wanted = 0;
            foreach (HoldFeedEntry e in Holds) if (Writable(e)) wanted++;
            HoldFeed back = Parse(text, out error);
            if (back == null) throw new InvalidOperationException(error);
            if (back.Holds.Count < wanted) throw new InvalidOperationException(FullText);
            return text;
        }

        // 1.6 review: for a writer that finds a file it cannot read: the holds in it, read as far as possible, so a save does not
        // release them. lost: some or all could not be read. An end that cannot be read becomes no end: holding longer is the safe side.
        public static List<HoldFeedEntry> SalvageHolds(string text, out bool lost)
        {
            List<HoldFeedEntry> l = new List<HoldFeedEntry>();
            lost = true;
            if (string.IsNullOrEmpty(text)) return l;
            int end;
            bool complete;
            Dictionary<string, object> d = Json.Parse(text.TrimStart('\uFEFF'), 0, true, out end, out complete) as Dictionary<string, object>;
            List<object> list = d == null || !complete ? null : Json.Get(d, "holds") as List<object>;
            if (list == null) return l;
            lost = false;
            foreach (object o in list)
            {
                Dictionary<string, object> m = o as Dictionary<string, object>;
                HoldFeedEntry e = new HoldFeedEntry();
                e.Key = m == null ? null : ((Json.Get(m, "key") as string) ?? "").Trim();
                if (!Writable(e)) { lost = true; continue; }
                e.Reason = CleanReason(Json.Get(m, "reason") as string);
                DateTime until;
                if (ParseDate(Json.Get(m, "until") as string, out until)) e.Until = until;
                l.Add(e);
            }
            return l;
        }

        static bool Writable(HoldFeedEntry e)
        {
            return e != null && !string.IsNullOrEmpty(e.Key) && e.Key.Length <= MaxKeyLength && !HasControl(e.Key);
        }

        static string Cut(string reason, int max)
        {
            string r = CleanReason(reason);
            if (r.Length <= max) return r;
            if (max > 0 && char.IsHighSurrogate(r[max - 1])) max--;
            return r.Substring(0, max).Trim();
        }

        string Render(int limit, int reasonLength)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null).Num("schema", Schema).Str("generated", Stamp(Generated));
            RenderPause(w); // 1.6 (P): first, and never left out for size
            w.BeginArray("holds");
            int count = 0;
            foreach (HoldFeedEntry e in Holds)
            {
                if (count >= MaxHolds || count >= limit || !Writable(e)) continue;
                w.Begin(null).Str("key", e.Key).Str("reason", Cut(e.Reason, reasonLength));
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
