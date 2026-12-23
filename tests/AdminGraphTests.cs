namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // Shared helpers of the administrator tests (not a test class: the name does not end in Tests).
    internal static class AdminKit
    {
        public static void Ok(bool ok, string what) { if (!ok) throw new Exception("FAIL: " + what); }

        public static void Eq(object expected, object actual, string what)
        {
            if (!Equals(expected, actual)) throw new Exception("FAIL: " + what + ": expected " + (expected ?? "null") + ", got " + (actual ?? "null"));
        }

        public static string Fixture(string name)
        {
            foreach (string start in new string[] { Directory.GetCurrentDirectory(), AppDomain.CurrentDomain.BaseDirectory })
            {
                string d = start;
                for (int i = 0; i < 6 && d != null; i++)
                {
                    string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(d, "tests"), "fixtures"), "admin"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    p = Path.Combine(Path.Combine(Path.Combine(d, "fixtures"), "admin"), name);
                    if (File.Exists(p)) return File.ReadAllText(p);
                    d = Path.GetDirectoryName(d);
                }
            }
            throw new FileNotFoundException("Fixture not found: " + name);
        }

        public static string TempDir()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-admin-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void Throws<T>(Action a, string what) where T : Exception
        {
            try { a(); }
            catch (T) { return; }
            throw new Exception("FAIL: " + what + ": expected " + typeof(T).Name);
        }

        // Brackets balance outside single-quoted strings and comments.
        public static bool Balanced(string ps)
        {
            Stack<char> st = new Stack<char>();
            bool q = false;
            for (int i = 0; i < ps.Length; i++)
            {
                char c = ps[i];
                if (q)
                {
                    if (c == '\'') { if (i + 1 < ps.Length && ps[i + 1] == '\'') i++; else q = false; }
                    continue;
                }
                if (c == '\'') { q = true; continue; }
                if (c == '#') { while (i < ps.Length && ps[i] != '\n') i++; continue; }
                if (c == '{' || c == '(' || c == '[') st.Push(c);
                else if (c == '}' || c == ')' || c == ']')
                {
                    if (st.Count == 0) return false;
                    char o = st.Pop();
                    if ((c == '}' && o != '{') || (c == ')' && o != '(') || (c == ']' && o != '[')) return false;
                }
            }
            return st.Count == 0 && !q;
        }

        // The script is plain: ASCII, CRLF or LF only, no tabs, no unfilled template tokens, no $( .
        public static void Plain(string text, string name)
        {
            foreach (char c in text)
            {
                if (c == '\t') throw new Exception("FAIL: " + name + " has a tab");
                if (c > '~' || (c < ' ' && c != '\r' && c != '\n')) throw new Exception("FAIL: " + name + " has an odd character " + (int)c);
            }
            Ok(!text.Contains("@@"), name + " has an unfilled token");
            Ok(!text.Contains("$("), name + " has $(");
            Ok(Balanced(text), name + " has unbalanced brackets");
        }
    }

    // A fake Graph: the handler answers by method and path, or throws.
    internal sealed class FakeGraph : IAdminGraph
    {
        public readonly List<string> Calls = new List<string>();
        public readonly List<string> Bodies = new List<string>();
        public Func<string, string, string, string> Handler;
        readonly object gate = new object();

        public string Get(string p, CancellationToken c) { return Run("GET", p, null); }
        public string Post(string p, string json, CancellationToken c) { return Run("POST", p, json); }
        public string Patch(string p, string json, CancellationToken c) { return Run("PATCH", p, json); } // 1.5 (E)

        string Run(string m, string p, string body)
        {
            lock (gate) { Calls.Add(m + " " + p); Bodies.Add(body); }
            return Handler(m, p, body);
        }

        public int Count(string prefix)
        {
            int n = 0;
            lock (gate) { foreach (string c in Calls) if (c.StartsWith(prefix, StringComparison.Ordinal)) n++; }
            return n;
        }
    }

    public static class AdminGraphTests
    {
        static readonly Action<int> NoSleep = delegate (int s) { };

        public static void TestJsonParseAndWrite()
        {
            object o = AdminJson.Parse("{\"a\":1,\"b\":[true,false,null,\"x\\ny\\u00e9\\\"\"],\"c\":{\"d\":-2.5e1}, \"E\":\"v\"}");
            Dictionary<string, object> d = AdminJson.Obj(o);
            AdminKit.Eq("1", AdminJson.Str(d, "a"), "number as text");
            AdminKit.Eq("v", AdminJson.Str(d, "e"), "names are not case sensitive");
            List<object> l = AdminJson.Arr(AdminJson.Get(d, "b"));
            AdminKit.Eq(4, l.Count, "array length");
            AdminKit.Eq(true, l[0], "true");
            AdminKit.Ok(l[2] == null, "null");
            AdminKit.Eq("x\n" + "y\u00e9\"", l[3], "escapes");
            AdminKit.Eq(-25.0, AdminJson.Get(AdminJson.Obj(AdminJson.Get(d, "c")), "d"), "exponent");
            AdminKit.Eq("\"a\\\"b\\\\c\\n\\u0001\"", AdminJson.Quote("a\"b\\c\n\u0001"), "quote");
            AdminKit.Eq("{\"z\":1,\"a\":[\"x\",true,null]}", new AdminJsonObject().Add("z", 1).Add("a", new object[] { "x", true, null }).ToString(), "ordered writer");
            AdminKit.Eq("null", AdminJson.Write(null), "null");
            Dictionary<string, object> back = AdminJson.Obj(AdminJson.Parse(AdminJson.Write(new AdminJsonObject().Add("k", "li\"ne\r\n\t"))));
            AdminKit.Eq("li\"ne\r\n\t", AdminJson.Str(back, "k"), "round trip");
            AdminKit.Ok(AdminJson.Parse("") == null && AdminJson.Parse(null) == null, "empty is null");
            AdminKit.Throws<FormatException>(delegate { AdminJson.Parse("{\"a\":"); }, "cut off");
            AdminKit.Throws<FormatException>(delegate { AdminJson.Parse("{\"a\" 1}"); }, "no colon");
            AdminKit.Throws<FormatException>(delegate { AdminJson.Parse("[1,2] x"); }, "trailing text");
            AdminKit.Throws<FormatException>(delegate { AdminJson.Parse("\"\\q\""); }, "bad escape");
            StringBuilder deep = new StringBuilder();
            for (int i = 0; i < 200; i++) deep.Append('[');
            AdminKit.Throws<FormatException>(delegate { AdminJson.Parse(deep.ToString()); }, "too deep");
        }

        public static void TestJsonDates()
        {
            Dictionary<string, object> d = AdminJson.Obj(AdminJson.Parse("{\"a\":\"2026-12-15T22:10:00Z\",\"b\":\"0001-01-01T00:00:00Z\",\"c\":\"x\",\"n\":\"7\"}"));
            AdminKit.Eq(new DateTime(2026, 12, 15, 22, 10, 0, DateTimeKind.Utc), AdminJson.Date(d, "a").Value.ToUniversalTime(), "date");
            AdminKit.Ok(AdminJson.Date(d, "b") == null, "min date is none");
            AdminKit.Ok(AdminJson.Date(d, "c") == null, "not a date");
            AdminKit.Eq(7L, AdminJson.Int(d, "n").Value, "int from text");
        }

        public static void TestPagingFollowsNextLink()
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b)
            {
                return p.Contains("skiptoken=page2") ? AdminKit.Fixture("managed-devices-2.json") : AdminKit.Fixture("managed-devices-1.json");
            };
            AdminGraphSession s = new AdminGraphSession(g, NoSleep);
            List<Dictionary<string, object>> all = s.GetAll("beta/deviceManagement/managedDevices?$top=999", CancellationToken.None, 0);
            AdminKit.Eq(6, all.Count, "items over two pages");
            AdminKit.Eq(2, g.Calls.Count, "two calls");
            AdminKit.Ok(g.Calls[1].StartsWith("GET https://graph.microsoft.com/"), "second call is the nextLink");
            AdminKit.Eq(4, s.GetAll("beta/x", CancellationToken.None, 3).Count, "stops at max + 1");
        }

        public static void TestPagingStopsOnLoopAndRefusesOtherHosts()
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b) { return "{\"value\":[{\"id\":\"1\"}],\"@odata.nextLink\":\"https://graph.microsoft.com/beta/loop\"}"; };
            AdminGraphSession s = new AdminGraphSession(g, NoSleep);
            AdminKit.Eq(2, s.GetAll("beta/loop", CancellationToken.None, 0).Count, "a repeated link ends the paging");
            g.Handler = delegate (string m, string p, string b) { return "{\"value\":[],\"@odata.nextLink\":\"https://evil.example/steal\"}"; };
            AdminKit.Throws<InvalidOperationException>(delegate { s.GetAll("beta/x", CancellationToken.None, 0); }, "foreign nextLink");
            AdminKit.Ok(g.Calls.Count == 1 + 2 && !g.Calls[g.Calls.Count - 1].Contains("evil"), "nothing was sent to the foreign host");
            AdminKit.Ok(!AdminGraphSession.IsGraphUrl("http://graph.microsoft.com/x"), "http refused");
            AdminKit.Ok(!AdminGraphSession.IsGraphUrl("https://graph.microsoft.com.evil.example/x"), "look-alike host refused");
            AdminKit.Ok(AdminGraphSession.IsGraphUrl("https://graph.microsoft.us/v1.0/x"), "US government cloud is fine");
        }

        public static void TestThrottleWaitsAndRetries()
        {
            int n = 0;
            List<int> waits = new List<int>();
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b)
            {
                if (++n <= 2) throw new AdminGraphException(429, "slow down", "{}", 3);
                return "{\"value\":[]}";
            };
            AdminGraphSession s = new AdminGraphSession(g, delegate (int sec) { waits.Add(sec); });
            s.Get("beta/x", CancellationToken.None);
            AdminKit.Eq(3, g.Calls.Count, "tried three times");
            AdminKit.Eq("3,3", string.Join(",", new string[] { waits[0].ToString(), waits[1].ToString() }), "waited Retry-After");

            waits.Clear();
            g.Handler = delegate (string m, string p, string b) { throw new AdminGraphException(503, "busy"); };
            AdminGraphException ex = null;
            try { s.Post("beta/x", "{}", CancellationToken.None); } catch (AdminGraphException e) { ex = e; }
            AdminKit.Ok(ex != null && ex.Status == 503, "gives up after the retries");
            AdminKit.Eq(5, waits.Count, "five waits");
            AdminKit.Ok(waits[1] > waits[0] && waits[4] <= 60, "backoff grows and is capped");

            g.Calls.Clear();
            g.Handler = delegate (string m, string p, string b) { throw new AdminGraphException(403, "no"); };
            AdminKit.Throws<AdminGraphException>(delegate { s.Get("beta/x", CancellationToken.None); }, "403 is not retried");
            AdminKit.Eq(1, g.Calls.Count, "one call for 403");
        }

        public static void TestCancelStopsRetry()
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b) { throw new AdminGraphException(429, "slow", "{}", 1); };
            CancellationTokenSource cts = new CancellationTokenSource();
            AdminGraphSession s = new AdminGraphSession(g, delegate (int sec) { cts.Cancel(); });
            AdminKit.Throws<OperationCanceledException>(delegate { s.Get("beta/x", cts.Token); }, "cancel");
        }

        public static void TestBatchBuildAndParse()
        {
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < 20; i++) items.Add(new KeyValuePair<string, string>(i.ToString(), "deviceManagement/managedDevices/x" + i + "?$select=id"));
            Dictionary<string, object> body = AdminJson.Obj(AdminJson.Parse(AdminGraphSession.BuildBatch(items)));
            List<object> rs = AdminJson.Arr(AdminJson.Get(body, "requests"));
            AdminKit.Eq(20, rs.Count, "20 requests");
            Dictionary<string, object> first = AdminJson.Obj(rs[0]);
            AdminKit.Eq("GET", AdminJson.Str(first, "method"), "method");
            AdminKit.Eq("/deviceManagement/managedDevices/x0?$select=id", AdminJson.Str(first, "url"), "url starts with a slash");
            items.Add(new KeyValuePair<string, string>("20", "/y"));
            AdminKit.Throws<ArgumentException>(delegate { AdminGraphSession.BuildBatch(items); }, "21 requests");
            AdminKit.Throws<ArgumentException>(delegate { AdminGraphSession.BuildBatch(new List<KeyValuePair<string, string>>()); }, "empty");

            Dictionary<string, AdminBatchItem> got = AdminGraphSession.ParseBatch(AdminKit.Fixture("batch-response.json"));
            AdminKit.Eq(6, got.Count, "six answers");
            AdminKit.Ok(got["0"].Ok && got["0"].Body != null, "200 has a body");
            AdminKit.Eq(404, got["4"].Status, "404");
            AdminKit.Ok(got["4"].Error.Contains("not found"), "error text");
            AdminKit.Eq(7, got["5"].RetryAfterSeconds, "Retry-After of an item");
            AdminKit.Eq(0, AdminGraphSession.ParseBatch("{}").Count, "no responses");
        }

        public static void TestBatchRetriesThrottledItems()
        {
            int posts = 0;
            List<int> waits = new List<int>();
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b)
            {
                posts++;
                List<object> rs = AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(b)), "requests"));
                List<object> outp = new List<object>();
                foreach (object o in rs)
                {
                    string id = AdminJson.Str(AdminJson.Obj(o), "id");
                    bool throttle = posts == 1 && id == "1";
                    outp.Add(new AdminJsonObject().Add("id", id).Add("status", throttle ? 429 : 200)
                        .Add("headers", new AdminJsonObject().Add("Retry-After", "4")).Add("body", new AdminJsonObject()));
                }
                return new AdminJsonObject().Add("responses", outp).ToString();
            };
            AdminGraphSession s = new AdminGraphSession(g, delegate (int sec) { waits.Add(sec); });
            List<KeyValuePair<string, string>> items = new List<KeyValuePair<string, string>>();
            for (int i = 0; i < 3; i++) items.Add(new KeyValuePair<string, string>(i.ToString(), "/d/" + i));
            Dictionary<string, AdminBatchItem> got = s.RunBatch(items, CancellationToken.None);
            AdminKit.Eq(2, posts, "the throttled item went again");
            AdminKit.Eq("4", string.Join(",", new string[] { waits[0].ToString() }), "waited as asked");
            AdminKit.Ok(got["0"].Ok && got["1"].Ok && got["2"].Ok, "all answered in the end");
            AdminKit.Eq(1, AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(g.Bodies[1])), "requests")).Count, "only that item in the second batch");
        }

        public static void TestExplainErrors()
        {
            AdminKit.Ok(AdminGraphException.Explain(new AdminGraphException(403, "x", "{\"error\":{\"message\":\"Forbidden by role\"}}", 0)).Contains("Forbidden by role"), "detail kept");
            AdminKit.Ok(AdminGraphException.Explain(new AdminGraphException(401, "x")).Contains("sign"), "401 words");
            AdminKit.Ok(AdminGraphException.Explain(new AdminGraphException(429, "x")).Contains("slow down"), "429 words");
            AdminKit.Ok(AdminGraphException.Explain(new AdminGraphException(500, "x", "not json", 0)).Contains("500"), "bad body is ignored");
            AdminKit.Eq("plain", AdminGraphException.Explain(new Exception("plain")), "other errors");
        }
    }
}
