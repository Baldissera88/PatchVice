namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using System.Threading;

    // The small view of Microsoft Graph that the administrator features need (fleet, driver approvals).
    // The UI adapts the shared Graph client to it. Paths are relative to the Graph root and start with the
    // version, for example "beta/deviceManagement/managedDevices?$top=10"; a full https URL (a nextLink) is used as it is.
    // Both methods return the JSON text (empty for 204) and throw AdminGraphException on an HTTP error.
    public interface IAdminGraph
    {
        string Get(string pathOrUrl, CancellationToken c);
        string Post(string pathOrUrl, string json, CancellationToken c);
        string Patch(string pathOrUrl, string json, CancellationToken c); // 1.5 (E)
    }

    // An HTTP error from Graph. Status is the HTTP status; RetryAfterSeconds is the Retry-After header (0 when none).
    public sealed class AdminGraphException : Exception
    {
        public int Status;
        public int RetryAfterSeconds;
        public string Body;

        public AdminGraphException(int status, string message) : base(message) { Status = status; }

        public AdminGraphException(int status, string message, string body, int retryAfter) : base(message)
        {
            Status = status;
            Body = body;
            RetryAfterSeconds = retryAfter;
        }

        // Plain words for a person, with what to do about it.
        public static string Explain(Exception ex)
        {
            AdminGraphException g = ex as AdminGraphException;
            if (g == null) return ex == null ? "Unknown error." : ex.Message;
            string detail = null;
            try
            {
                Dictionary<string, object> d = AdminJson.Obj(AdminJson.Parse(g.Body));
                Dictionary<string, object> e = d == null ? null : AdminJson.Obj(AdminJson.Get(d, "error"));
                if (e != null) detail = AdminJson.Str(e, "message");
            }
            catch (FormatException) { }
            string head;
            switch (g.Status)
            {
                case 401: head = "You are not signed in, or the sign-in has expired. Sign in again."; break;
                case 403: head = "This account is not allowed to do this. It needs an Intune role with read access, and the permission DeviceManagementManagedDevices.Read.All (devices) or DeviceManagementConfiguration.ReadWrite.All (driver approvals)."; break;
                case 404: head = "Intune did not find it. It may have been deleted, or this tenant has no such feature."; break;
                case 429: head = "Intune asked us to slow down and did not accept the request in time. Try again in a minute."; break;
                case 503:
                case 504: head = "Intune is busy right now. Try again in a minute."; break;
                default: head = "Intune answered with error " + g.Status + "."; break;
            }
            return string.IsNullOrEmpty(detail) ? head : head + " (" + detail + ")";
        }
    }

    // A small JSON reader and writer. Objects are Dictionary<string,object> (names compare case-insensitively),
    // arrays are List<object>, numbers are double, plus string, bool and null.
    public static class AdminJson
    {
        const int MaxDepth = 64;

        public static object Parse(string text)
        {
            if (text == null) return null;
            int i = 0;
            SkipWs(text, ref i);
            if (i >= text.Length) return null;
            object v = ReadValue(text, ref i, 0);
            SkipWs(text, ref i);
            if (i != text.Length) throw new FormatException("Unexpected text after the JSON value at " + i + ".");
            return v;
        }

        public static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        public static List<object> Arr(object o) { return o as List<object>; }

        public static object Get(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || key == null || !d.TryGetValue(key, out v)) return null;
            return v;
        }

        // A string, number or bool as text; null for null, a missing name, an object or an array.
        public static string Str(Dictionary<string, object> d, string key)
        {
            object v = Get(d, key);
            if (v == null) return null;
            string s = v as string;
            if (s != null) return s;
            if (v is double) return ((double)v).ToString("R", CultureInfo.InvariantCulture);
            if (v is bool) return (bool)v ? "true" : "false";
            return null;
        }

        public static long? Int(Dictionary<string, object> d, string key)
        {
            object v = Get(d, key);
            if (v is double) return (long)Math.Round((double)v);
            string s = v as string;
            long n;
            if (s != null && long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) return n;
            return null;
        }

        public static bool? Bool(Dictionary<string, object> d, string key)
        {
            object v = Get(d, key);
            if (v is bool) return (bool)v;
            string s = v as string;
            if (s != null)
            {
                if (string.Equals(s, "true", StringComparison.OrdinalIgnoreCase)) return true;
                if (string.Equals(s, "false", StringComparison.OrdinalIgnoreCase)) return false;
            }
            return null;
        }

        // A Graph date-time as UTC; null when missing or not a date. Graph's "0001-01-01T00:00:00Z" means "none".
        public static DateTime? Date(Dictionary<string, object> d, string key)
        {
            string s = Str(d, key);
            if (string.IsNullOrEmpty(s)) return null;
            DateTime t;
            if (!DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) return null;
            if (t.Year <= 1) return null;
            return t;
        }

        // ---------- reader ----------

        static void SkipWs(string s, ref int i)
        {
            while (i < s.Length && (s[i] == ' ' || s[i] == '\t' || s[i] == '\r' || s[i] == '\n' || (int)s[i] == 0xFEFF)) i++;
        }

        static object ReadValue(string s, ref int i, int depth)
        {
            if (depth > MaxDepth) throw new FormatException("The JSON is nested too deep.");
            SkipWs(s, ref i);
            if (i >= s.Length) throw new FormatException("The JSON ends too early.");
            char ch = s[i];
            if (ch == '{') return ReadObject(s, ref i, depth);
            if (ch == '[') return ReadArray(s, ref i, depth);
            if (ch == '"') return ReadString(s, ref i);
            if (Literal(s, ref i, "true")) return true;
            if (Literal(s, ref i, "false")) return false;
            if (Literal(s, ref i, "null")) return null;
            return ReadNumber(s, ref i);
        }

        static bool Literal(string s, ref int i, string word)
        {
            if (string.CompareOrdinal(s, i, word, 0, word.Length) != 0) return false;
            i += word.Length;
            return true;
        }

        static object ReadObject(string s, ref int i, int depth)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == '}') { i++; return d; }
            while (true)
            {
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != '"') throw new FormatException("A property name was expected at " + i + ".");
                string key = ReadString(s, ref i);
                SkipWs(s, ref i);
                if (i >= s.Length || s[i] != ':') throw new FormatException("A colon was expected at " + i + ".");
                i++;
                d[key] = ReadValue(s, ref i, depth + 1);
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("The JSON ends too early.");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == '}') { i++; return d; }
                throw new FormatException("A comma or } was expected at " + i + ".");
            }
        }

        static object ReadArray(string s, ref int i, int depth)
        {
            List<object> l = new List<object>();
            i++;
            SkipWs(s, ref i);
            if (i < s.Length && s[i] == ']') { i++; return l; }
            while (true)
            {
                l.Add(ReadValue(s, ref i, depth + 1));
                SkipWs(s, ref i);
                if (i >= s.Length) throw new FormatException("The JSON ends too early.");
                if (s[i] == ',') { i++; continue; }
                if (s[i] == ']') { i++; return l; }
                throw new FormatException("A comma or ] was expected at " + i + ".");
            }
        }

        static string ReadString(string s, ref int i)
        {
            StringBuilder b = new StringBuilder();
            i++;
            while (true)
            {
                if (i >= s.Length) throw new FormatException("A string is not closed.");
                char ch = s[i++];
                if (ch == '"') return b.ToString();
                if (ch != '\\') { b.Append(ch); continue; }
                if (i >= s.Length) throw new FormatException("A string is not closed.");
                char e = s[i++];
                switch (e)
                {
                    case '"': b.Append('"'); break;
                    case '\\': b.Append('\\'); break;
                    case '/': b.Append('/'); break;
                    case 'b': b.Append('\b'); break;
                    case 'f': b.Append('\f'); break;
                    case 'n': b.Append('\n'); break;
                    case 'r': b.Append('\r'); break;
                    case 't': b.Append('\t'); break;
                    case 'u':
                        {
                            int code;
                            if (i + 4 > s.Length || !int.TryParse(s.Substring(i, 4), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out code))
                                throw new FormatException("A \\u escape is not valid at " + i + ".");
                            b.Append((char)code);
                            i += 4;
                            break;
                        }
                    default: throw new FormatException("An escape is not valid at " + i + ".");
                }
            }
        }

        static object ReadNumber(string s, ref int i)
        {
            int start = i;
            while (i < s.Length && ("+-0123456789.eE".IndexOf(s[i]) >= 0)) i++;
            double d;
            if (i == start || !double.TryParse(s.Substring(start, i - start), NumberStyles.Float, CultureInfo.InvariantCulture, out d))
                throw new FormatException("A value was expected at " + start + ".");
            return d;
        }

        // ---------- writer ----------

        public static string Escape(string s)
        {
            if (s == null) return "";
            StringBuilder b = new StringBuilder(s.Length + 8);
            foreach (char c in s)
            {
                switch (c)
                {
                    case '"': b.Append("\\\""); break;
                    case '\\': b.Append("\\\\"); break;
                    case '\n': b.Append("\\n"); break;
                    case '\r': b.Append("\\r"); break;
                    case '\t': b.Append("\\t"); break;
                    case '\b': b.Append("\\b"); break;
                    case '\f': b.Append("\\f"); break;
                    default:
                        if (c < ' ' || (int)c == 0x2028 || (int)c == 0x2029) b.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                        else b.Append(c);
                        break;
                }
            }
            return b.ToString();
        }

        public static string Quote(string s) { return s == null ? "null" : "\"" + Escape(s) + "\""; }

        // Writes strings, bool, numbers, null, AdminJsonObject, Dictionary<string,object> and IEnumerable<object>/List<string>.
        public static string Write(object v)
        {
            StringBuilder b = new StringBuilder();
            WriteValue(b, v);
            return b.ToString();
        }

        static void WriteValue(StringBuilder b, object v)
        {
            if (v == null) { b.Append("null"); return; }
            string s = v as string;
            if (s != null) { b.Append('"').Append(Escape(s)).Append('"'); return; }
            if (v is bool) { b.Append((bool)v ? "true" : "false"); return; }
            if (v is int || v is long || v is short || v is byte) { b.Append(Convert.ToInt64(v, CultureInfo.InvariantCulture).ToString(CultureInfo.InvariantCulture)); return; }
            if (v is double) { b.Append(((double)v).ToString("R", CultureInfo.InvariantCulture)); return; }
            if (v is DateTime) { b.Append('"').Append(((DateTime)v).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture)).Append('"'); return; }
            AdminJsonObject o = v as AdminJsonObject;
            if (o != null)
            {
                b.Append('{');
                for (int i = 0; i < o.Pairs.Count; i++)
                {
                    if (i > 0) b.Append(',');
                    b.Append('"').Append(Escape(o.Pairs[i].Key)).Append("\":");
                    WriteValue(b, o.Pairs[i].Value);
                }
                b.Append('}');
                return;
            }
            Dictionary<string, object> d = v as Dictionary<string, object>;
            if (d != null)
            {
                b.Append('{');
                bool first = true;
                foreach (KeyValuePair<string, object> p in d)
                {
                    if (!first) b.Append(',');
                    first = false;
                    b.Append('"').Append(Escape(p.Key)).Append("\":");
                    WriteValue(b, p.Value);
                }
                b.Append('}');
                return;
            }
            System.Collections.IEnumerable list = v as System.Collections.IEnumerable;
            if (list != null)
            {
                b.Append('[');
                bool first = true;
                foreach (object x in list)
                {
                    if (!first) b.Append(',');
                    first = false;
                    WriteValue(b, x);
                }
                b.Append(']');
                return;
            }
            b.Append('"').Append(Escape(Convert.ToString(v, CultureInfo.InvariantCulture))).Append('"');
        }
    }

    // A JSON object that keeps the order in which names were added.
    public sealed class AdminJsonObject
    {
        public List<KeyValuePair<string, object>> Pairs = new List<KeyValuePair<string, object>>();

        public AdminJsonObject Add(string name, object value)
        {
            Pairs.Add(new KeyValuePair<string, object>(name, value));
            return this;
        }

        public override string ToString() { return AdminJson.Write(this); }
    }

    // One answer inside a $batch response.
    public sealed class AdminBatchItem
    {
        public string Id;
        public int Status;
        public Dictionary<string, object> Body;
        public int RetryAfterSeconds;
        public bool Ok { get { return Status >= 200 && Status < 300; } }
        // Graph's error text for a failed item, else null.
        public string Error;
    }

    // Calls Graph with paging, throttling (429, 503, 504 with Retry-After) and JSON batching. The sleep hook
    // takes seconds; tests give one that does not wait.
    public sealed class AdminGraphSession
    {
        readonly IAdminGraph graph;
        readonly Action<int> sleep;
        // The Graph version used for $batch, and the most that one batch holds.
        public string Version = "beta";
        public const int MaxBatch = 20;
        public int MaxRetries = 5;
        public int MaxPages = 2000;

        public AdminGraphSession(IAdminGraph g, Action<int> sleepHook)
        {
            if (g == null) throw new ArgumentNullException("g");
            graph = g;
            sleep = sleepHook ?? DefaultSleep;
        }

        static void DefaultSleep(int seconds) { Thread.Sleep(seconds * 1000); }

        public static int Backoff(int attempt, int retryAfter)
        {
            if (retryAfter > 0) return Math.Min(retryAfter, 120);
            return Math.Min(2 << attempt, 60);
        }

        static bool Transient(AdminGraphException g) { return g.Status == 429 || g.Status == 503 || g.Status == 504; }

        public string Get(string path, CancellationToken c)
        {
            CheckUrl(path);
            return Retry(delegate { return graph.Get(path, c); }, c);
        }

        public string Post(string path, string json, CancellationToken c)
        {
            CheckUrl(path);
            return Retry(delegate { return graph.Post(path, json, c); }, c);
        }

        // 1.5 (E)
        public string Patch(string path, string json, CancellationToken c)
        {
            CheckUrl(path);
            return Retry(delegate { return graph.Patch(path, json, c); }, c);
        }

        string Retry(Func<string> call, CancellationToken c)
        {
            int attempt = 0;
            while (true)
            {
                c.ThrowIfCancellationRequested();
                try { return call(); }
                catch (AdminGraphException ex)
                {
                    if (!Transient(ex) || attempt >= MaxRetries) throw;
                    sleep(Backoff(attempt, ex.RetryAfterSeconds));
                    attempt++;
                }
            }
        }

        // A full URL is only followed when it is on a Microsoft Graph host, so the token never goes anywhere else.
        public static bool IsGraphUrl(string url)
        {
            Uri u;
            if (!Uri.TryCreate(url, UriKind.Absolute, out u)) return false;
            if (u.Scheme != Uri.UriSchemeHttps) return false;
            string h = u.Host.ToLowerInvariant();
            return h == "graph.microsoft.com" || h == "graph.microsoft.us" || h == "dod-graph.microsoft.us" || h == "microsoftgraph.chinacloudapi.cn";
        }

        static void CheckUrl(string pathOrUrl)
        {
            if (string.IsNullOrEmpty(pathOrUrl)) throw new ArgumentException("No Graph path.");
            if (pathOrUrl.StartsWith("http", StringComparison.OrdinalIgnoreCase) && !IsGraphUrl(pathOrUrl))
                throw new InvalidOperationException("Refusing to send the sign-in to a host that is not Microsoft Graph.");
        }

        // The "value" items of a list, following @odata.nextLink. maxItems 0 means all; the result is cut at maxItems + 1
        // so the caller can tell that there is more. Items that are not objects are skipped.
        public List<Dictionary<string, object>> GetAll(string path, CancellationToken c, int maxItems)
        {
            List<Dictionary<string, object>> all = new List<Dictionary<string, object>>();
            string next = path;
            Dictionary<string, bool> seen = new Dictionary<string, bool>(StringComparer.Ordinal);
            int pages = 0;
            while (!string.IsNullOrEmpty(next))
            {
                if (seen.ContainsKey(next)) break;
                seen[next] = true;
                if (++pages > MaxPages) break;
                string text = Get(next, c);
                Dictionary<string, object> page;
                try { page = AdminJson.Obj(AdminJson.Parse(text)); }
                catch (FormatException) { throw new InvalidOperationException("Intune answered with something that is not JSON."); }
                if (page == null) break;
                List<object> values = AdminJson.Arr(AdminJson.Get(page, "value"));
                if (values != null)
                    foreach (object o in values)
                    {
                        Dictionary<string, object> d = AdminJson.Obj(o);
                        if (d != null) all.Add(d);
                    }
                if (maxItems > 0 && all.Count > maxItems) { all.RemoveRange(maxItems + 1, all.Count - maxItems - 1); break; }
                next = AdminJson.Str(page, "@odata.nextLink");
            }
            return all;
        }

        public Dictionary<string, object> GetObject(string path, CancellationToken c)
        {
            string text = Get(path, c);
            if (string.IsNullOrEmpty(text)) return null;
            try { return AdminJson.Obj(AdminJson.Parse(text)); }
            catch (FormatException) { throw new InvalidOperationException("Intune answered with something that is not JSON."); }
        }

        // The body for POST {version}/$batch. Each item is (id, url) with the url relative to the version root,
        // for example "/deviceManagement/managedDevices/{id}?$select=id".
        public static string BuildBatch(IList<KeyValuePair<string, string>> items)
        {
            if (items == null || items.Count == 0) throw new ArgumentException("An empty batch.");
            if (items.Count > MaxBatch) throw new ArgumentException("A batch holds at most " + MaxBatch + " requests.");
            List<object> l = new List<object>();
            foreach (KeyValuePair<string, string> it in items)
            {
                string url = it.Value.StartsWith("/") ? it.Value : "/" + it.Value;
                l.Add(new AdminJsonObject().Add("id", it.Key).Add("method", "GET").Add("url", url));
            }
            return AdminJson.Write(new AdminJsonObject().Add("requests", l));
        }

        public static Dictionary<string, AdminBatchItem> ParseBatch(string json)
        {
            Dictionary<string, AdminBatchItem> map = new Dictionary<string, AdminBatchItem>(StringComparer.Ordinal);
            Dictionary<string, object> root;
            try { root = AdminJson.Obj(AdminJson.Parse(json)); }
            catch (FormatException) { throw new InvalidOperationException("Intune answered the batch with something that is not JSON."); }
            List<object> rs = root == null ? null : AdminJson.Arr(AdminJson.Get(root, "responses"));
            if (rs == null) return map;
            foreach (object o in rs)
            {
                Dictionary<string, object> r = AdminJson.Obj(o);
                if (r == null) continue;
                string id = AdminJson.Str(r, "id");
                if (id == null) continue;
                AdminBatchItem it = new AdminBatchItem();
                it.Id = id;
                long? st = AdminJson.Int(r, "status");
                it.Status = st.HasValue ? (int)st.Value : 0;
                it.Body = AdminJson.Obj(AdminJson.Get(r, "body"));
                Dictionary<string, object> h = AdminJson.Obj(AdminJson.Get(r, "headers"));
                long? ra = AdminJson.Int(h, "Retry-After");
                if (ra.HasValue) it.RetryAfterSeconds = (int)Math.Min(ra.Value, 3600);
                if (!it.Ok && it.Body != null)
                {
                    Dictionary<string, object> e = AdminJson.Obj(AdminJson.Get(it.Body, "error"));
                    it.Error = e == null ? null : AdminJson.Str(e, "message");
                }
                map[id] = it;
            }
            return map;
        }

        // Runs the items as JSON batches of up to 20, as one call each. Items answered 429/503/504 are sent again after
        // the wait Graph asks for. Every id gets an answer; an id the server did not answer gets status 0.
        public Dictionary<string, AdminBatchItem> RunBatch(IList<KeyValuePair<string, string>> items, CancellationToken c)
        {
            Dictionary<string, AdminBatchItem> result = new Dictionary<string, AdminBatchItem>(StringComparer.Ordinal);
            List<KeyValuePair<string, string>> pending = new List<KeyValuePair<string, string>>(items);
            int attempt = 0;
            while (pending.Count > 0)
            {
                c.ThrowIfCancellationRequested();
                for (int start = 0; start < pending.Count; start += MaxBatch)
                {
                    int n = Math.Min(MaxBatch, pending.Count - start);
                    List<KeyValuePair<string, string>> part = pending.GetRange(start, n);
                    Dictionary<string, AdminBatchItem> got = ParseBatch(Post(Version + "/$batch", BuildBatch(part), c));
                    foreach (KeyValuePair<string, string> p in part)
                    {
                        AdminBatchItem it;
                        if (!got.TryGetValue(p.Key, out it)) { it = new AdminBatchItem(); it.Id = p.Key; it.Status = 0; it.Error = "No answer."; }
                        result[p.Key] = it;
                    }
                }
                List<KeyValuePair<string, string>> again = new List<KeyValuePair<string, string>>();
                int wait = 0;
                foreach (KeyValuePair<string, string> p in pending)
                {
                    AdminBatchItem it = result[p.Key];
                    if (it.Status == 429 || it.Status == 503 || it.Status == 504)
                    {
                        again.Add(p);
                        wait = Math.Max(wait, it.RetryAfterSeconds);
                    }
                }
                if (again.Count == 0 || attempt >= MaxRetries) break;
                sleep(Backoff(attempt, wait));
                attempt++;
                pending = again;
            }
            return result;
        }
    }
}
