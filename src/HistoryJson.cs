namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // A very small JSON writer and reader for flat history lines (strings, whole numbers, true/false/null).
    public static class HistoryJson
    {
        public static string Quote(string s)
        {
            if (s == null) return "null";
            StringBuilder sb = new StringBuilder(s.Length + 2);
            sb.Append('"');
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < 0x20 || c == 0x2028 || c == 0x2029) sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            }
            sb.Append('"');
            return sb.ToString();
        }

        // ---- 1.3: the entry id and the rollback record, as flat keys (rbDevice, rbMatching, rbInf, rbStore, rbOrig, rbVersion, rbDate, rbProvider, rbBackup) ----

        public static void AppendRollback(StringBuilder sb, RollbackRecord r)
        {
            sb.Append(",\"rbDevice\":").Append(Quote(r.DeviceInstanceId));
            sb.Append(",\"rbMatching\":").Append(Quote(r.MatchingDeviceId));
            sb.Append(",\"rbInf\":").Append(Quote(r.PublishedInf));
            sb.Append(",\"rbStore\":").Append(Quote(r.StoreFolder));
            sb.Append(",\"rbOrig\":").Append(Quote(r.OriginalInf));
            sb.Append(",\"rbVersion\":").Append(Quote(r.Version));
            sb.Append(",\"rbDate\":").Append(Quote(r.Date.HasValue ? r.Date.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null));
            sb.Append(",\"rbProvider\":").Append(Quote(r.Provider));
            sb.Append(",\"rbBackup\":").Append(Quote(r.BackupFolder));
        }

        // A GUID in the "D" form, or null (also for text that is not a GUID).
        public static string ReadEntryId(string s)
        {
            Guid g;
            if (string.IsNullOrEmpty(s) || s.Length != 36 || !Guid.TryParseExact(s, "D", out g)) return null;
            return g.ToString("D");
        }

        // The record, or null when the line has none or it is not complete (a device and a version are needed).
        public static RollbackRecord ReadRollback(Dictionary<string, object> d)
        {
            string dev = Str(d, "rbDevice"), ver = Str(d, "rbVersion");
            if (string.IsNullOrEmpty(dev) || string.IsNullOrEmpty(ver) || dev.Length > 400 || ver.Length > 64) return null;
            RollbackRecord r = new RollbackRecord();
            r.DeviceInstanceId = dev;
            r.Version = ver;
            r.MatchingDeviceId = Str(d, "rbMatching");
            r.PublishedInf = Str(d, "rbInf");
            r.StoreFolder = Str(d, "rbStore");
            r.OriginalInf = Str(d, "rbOrig");
            r.Provider = Str(d, "rbProvider");
            r.BackupFolder = Str(d, "rbBackup");
            string ds = Str(d, "rbDate");
            DateTime t;
            if (ds != null && DateTime.TryParseExact(ds, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) r.Date = t;
            return r;
        }

        static string Str(Dictionary<string, object> d, string k)
        {
            object v;
            if (!d.TryGetValue(k, out v) || !(v is string)) return null;
            string s = (string)v;
            return s.Length == 0 ? null : s;
        }

        // Reads one flat object. Values come back as string, long, bool or null. Returns null when the text is not a flat object.
        public static Dictionary<string, object> ParseFlat(string text)
        {
            if (text == null) return null;
            int i = 0;
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            Skip(text, ref i);
            if (i >= text.Length || text[i] != '{') return null;
            i++;
            Skip(text, ref i);
            if (i < text.Length && text[i] == '}') return d;
            while (i < text.Length)
            {
                Skip(text, ref i);
                string key;
                if (!ReadString(text, ref i, out key)) return null;
                Skip(text, ref i);
                if (i >= text.Length || text[i] != ':') return null;
                i++;
                Skip(text, ref i);
                object v;
                if (!ReadValue(text, ref i, out v)) return null;
                d[key] = v;
                Skip(text, ref i);
                if (i >= text.Length) return null;
                if (text[i] == ',') { i++; continue; }
                if (text[i] == '}') return d;
                return null;
            }
            return null;
        }

        static void Skip(string s, ref int i)
        {
            while (i < s.Length && char.IsWhiteSpace(s[i])) i++;
        }

        static bool ReadValue(string s, ref int i, out object v)
        {
            v = null;
            if (i >= s.Length) return false;
            char c = s[i];
            if (c == '"')
            {
                string str;
                if (!ReadString(s, ref i, out str)) return false;
                v = str;
                return true;
            }
            if (string.CompareOrdinal(s, i, "true", 0, 4) == 0) { v = true; i += 4; return true; }
            if (string.CompareOrdinal(s, i, "false", 0, 5) == 0) { v = false; i += 5; return true; }
            if (string.CompareOrdinal(s, i, "null", 0, 4) == 0) { v = null; i += 4; return true; }
            int start = i;
            while (i < s.Length && (char.IsDigit(s[i]) || s[i] == '-' || s[i] == '+' || s[i] == '.' || s[i] == 'e' || s[i] == 'E')) i++;
            if (i == start) return false;
            long l;
            if (long.TryParse(s.Substring(start, i - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out l)) { v = l; return true; }
            double db;
            if (double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out db)) { v = (long)db; return true; }
            return false;
        }

        static bool ReadString(string s, ref int i, out string result)
        {
            result = null;
            if (i >= s.Length || s[i] != '"') return false;
            i++;
            StringBuilder sb = new StringBuilder();
            while (i < s.Length)
            {
                char c = s[i++];
                if (c == '"') { result = sb.ToString(); return true; }
                if (c != '\\') { sb.Append(c); continue; }
                if (i >= s.Length) return false;
                char e = s[i++];
                switch (e)
                {
                    case '"': sb.Append('"'); break;
                    case '\\': sb.Append('\\'); break;
                    case '/': sb.Append('/'); break;
                    case 'n': sb.Append('\n'); break;
                    case 'r': sb.Append('\r'); break;
                    case 't': sb.Append('\t'); break;
                    case 'b': sb.Append('\b'); break;
                    case 'f': sb.Append('\f'); break;
                    case 'u':
                        if (i + 4 > s.Length) return false;
                        int code;
                        if (!int.TryParse(s.Substring(i, 4), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out code)) return false;
                        sb.Append((char)code);
                        i += 4;
                        break;
                    default: return false;
                }
            }
            return false;
        }
    }
}
