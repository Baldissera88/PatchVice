namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class ApprovalFeedTests
    {
        const string Url = "https://feeds.contoso.example/PatchVice-approvals.json?sv=1&sig=SECRET123";

        static string List(string entries)
        {
            return "{\"schema\":1,\"generated\":\"2026-12-23T09:30:00Z\",\"approved\":[" + entries + "]}";
        }

        public static void TestParsesAGoodList()
        {
            string err;
            ApprovalFeed f = ApprovalFeed.Parse("\uFEFF" + List("{\"key\":\"lenovo:n3xgt12w\",\"version\":\"1.2.3\",\"note\":\"ok on 5 Pilot PCs\",\"by\":\"anna@contoso.example\",\"at\":\"2026-12-23T09:30:00Z\"},{\"key\":\"dell:abc\"}"), out err);
            T.Check(f != null && err == null, "read: " + err);
            T.Equal(2, f.Approved.Count, "two");
            T.Equal("1.2.3", f.Approved[0].Version, "version");
            T.Equal("anna@contoso.example", f.Approved[0].By, "by");
            T.Check(f.Approved[1].Version == null && f.Approved[1].At == null, "optional fields");
            ApprovalFeed again = ApprovalFeed.Parse(f.ToJson(), out err);
            T.Check(again != null, "round trip: " + err);
            T.Equal(f.ToJson(), again.ToJson(), "same text");
        }

        public static void TestRefusesEveryBadShape()
        {
            string[] bad =
            {
                null, "", "x", "[]", "{}", List("") + "x",
                "{\"schema\":2,\"generated\":\"2026-12-23T09:30:00Z\",\"approved\":[]}",
                "{\"schema\":\"1\",\"generated\":\"2026-12-23T09:30:00Z\",\"approved\":[]}",
                "{\"schema\":1,\"approved\":[]}",
                "{\"schema\":1,\"generated\":\"soon\",\"approved\":[]}",
                "{\"schema\":1,\"generated\":\"2026-12-23T09:30:00Z\"}",
                "{\"schema\":1,\"generated\":\"2026-12-23T09:30:00Z\",\"approved\":{}}",
                "{\"schema\":1,\"generated\":\"2026-12-23T09:30:00Z\",\"approved\":[],\"more\":1}",
                List("1"), List("{}"), List("{\"key\":\"abc\"}"), List("{\"key\":\":abc\"}"), List("{\"key\":\"dell:\"}"), List("{\"key\":5}"),
                List("{\"key\":\"dell:a\\nb\"}"), List("{\"key\":\"dell:" + new string('a', 200) + "\"}"),
                List("{\"key\":\"dell:a\",\"version\":\"\"}"), List("{\"key\":\"dell:a\",\"version\":null}"), List("{\"key\":\"dell:a\",\"version\":2}"),
                List("{\"key\":\"dell:a\",\"Version\":\"1\"}"), List("{\"key\":\"dell:a\",\"versions\":[\"1\"]}"),
                List("{\"key\":\"dell:a\",\"note\":\"" + new string('n', 201) + "\"}"), List("{\"key\":\"dell:a\",\"by\":\"" + new string('n', 121) + "\"}"),
                List("{\"key\":\"dell:a\",\"at\":\"yesterday\"}"),
                List("{\"key\":\"dell:a\"},{\"key\":\"bad\"}")
            };
            foreach (string text in bad)
            {
                string err;
                T.Check(ApprovalFeed.Parse(text, out err) == null && !string.IsNullOrEmpty(err), "refused: " + text);
            }
        }

        public static void TestCaps()
        {
            string err;
            StringBuilder b = new StringBuilder();
            for (int i = 0; i < 5000; i++) b.Append(i == 0 ? "" : ",").Append("{\"key\":\"dell:" + i + "\"}");
            T.Check(ApprovalFeed.Parse(List(b.ToString()), out err) != null, "5000 entries: " + err);
            b.Append(",{\"key\":\"dell:x\"}");
            T.Check(ApprovalFeed.Parse(List(b.ToString()), out err) == null && err.Contains("5000"), "5001 entries");
            T.Check(ApprovalFeed.Parse(List("") + new string(' ', ApprovalFeed.MaxBytes), out err) == null && err.Contains("256"), "over 256 KB");
        }

        sealed class FakeHttp : IFileFetcher
        {
            public string Text;
            public Exception Fail;
            public int Calls;
            public long LastMax;
            public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                Calls++; LastMax = maxBytes;
                if (Fail != null) throw Fail;
                File.WriteAllBytes(destFile, new UTF8Encoding(false).GetBytes(Text));
            }
        }

        sealed class Rig : IDisposable
        {
            public string Dir = Path.Combine(Path.GetTempPath(), "pv-appr-" + Guid.NewGuid().ToString("N"));
            public DateTime Now = new DateTime(2026, 12, 23, 12, 0, 0, DateTimeKind.Utc);
            public FakeHttp Http = new FakeHttp();
            public List<string> Logs = new List<string>();
            public string Cache { get { return Path.Combine(Dir, "Smart", "approvals.cache.json"); } }
            public ApprovalFeedClient Client()
            {
                return new ApprovalFeedClient(Cache, delegate { return Now; }, delegate (string u) { return Http; }, delegate (string t) { Logs.Add(t); });
            }
            public void Dispose() { try { Directory.Delete(Dir, true); } catch (Exception) { } }
        }

        public static void TestClientFreshCacheAndTooOld()
        {
            using (Rig r = new Rig())
            {
                r.Http.Text = List("{\"key\":\"dell:abc\"}");
                ApprovalFeedResult x = r.Client().Read(Url, 14);
                T.Equal("fresh", x.Source, "read now");
                T.Equal(1, x.Approved.Count, "one");
                T.Equal((long)ApprovalFeed.MaxBytes, r.Http.LastMax, "size cap passed on");
                T.Check(!File.ReadAllText(r.Cache).Contains("SECRET123"), "the SAS is not in the copy");
                r.Http.Fail = new System.Net.WebException("No answer from " + Url);
                r.Now = r.Now.AddDays(13);
                x = r.Client().Read(Url, 14);
                T.Equal("cache", x.Source, "the copy");
                T.Equal(1, x.Approved.Count, "its approval");
                r.Now = r.Now.AddDays(2);
                x = r.Client().Read(Url, 14);
                T.Equal("none", x.Source, "too old");
                T.Equal(0, x.Approved.Count, "nothing approved");
                T.Check(x.Note != null && x.Note.Contains("nothing is approved"), "says so: " + x.Note);
                foreach (string l in r.Logs) T.Check(!l.Contains("SECRET123") && !l.Contains("sig="), "no query in the log: " + l);
            }
        }

        public static void TestClientRefusesHttpBadListsAndOtherSources()
        {
            using (Rig r = new Rig())
            {
                T.Equal("none", r.Client().Read(null, 14).Source, "no list set");
                ApprovalFeedResult x = r.Client().Read("http://feeds.contoso.example/a.json", 14);
                T.Equal("none", x.Source, "http");
                T.Equal(0, r.Http.Calls, "not asked");
                r.Http.Text = List("{\"key\":\"dell:abc\"}");
                r.Client().Read(Url, 14);
                r.Http.Text = "{\"schema\":1}";
                T.Equal("cache", r.Client().Read(Url, 14).Source, "a bad list keeps the copy");
                r.Http.Fail = new Exception("down");
                T.Equal("none", r.Client().Read("https://other.contoso.example/a.json", 14).Source, "another address");
                r.Now = r.Now.AddDays(-3);
                T.Equal("none", r.Client().Read(Url, 14).Source, "a copy from the future");

                string share = Path.Combine(r.Dir, "share");
                Directory.CreateDirectory(share);
                File.WriteAllText(Path.Combine(share, ApprovalFeed.FileName), List("{\"key\":\"hp:sp1\"}"));
                x = r.Client().Read(share, 14);
                T.Equal("fresh", x.Source, "a folder");
                T.Equal("hp:sp1", x.Approved[0].Key, "entry");
            }
        }

        public static void TestPolicies()
        {
            Func<string, object> saved = Policy.SmartSource;
            try
            {
                Dictionary<string, object> v = new Dictionary<string, object>();
                Policy.SmartSource = delegate (string n) { object o; return v.TryGetValue(n, out o) ? o : null; };
                T.Check(!Policy.RequireApproval && Policy.ApprovalFeed == null, "off by default");
                T.Equal(14, Policy.ApprovalFeedMaxAgeDays, "14 days");
                T.Equal("Early,Broad", Rings(), "default rings");
                v["RequireApproval"] = 1;
                v["ApprovalFeed"] = " \\\\srv\\pv\\control ";
                v["ApprovalFeedMaxAgeDays"] = 365;
                T.Check(Policy.RequireApproval, "on");
                T.Equal("\\\\srv\\pv\\control", Policy.ApprovalFeed, "trimmed");
                T.Equal(365, Policy.ApprovalFeedMaxAgeDays, "365");
                v["ApprovalFeedMaxAgeDays"] = 366;
                T.Equal(365, Policy.ApprovalFeedMaxAgeDays, "1.5 review: out of range goes to the nearest limit");
                v["ApprovalFeedMaxAgeDays"] = 0;
                T.Equal(1, Policy.ApprovalFeedMaxAgeDays, "1.5 review: 0 is 1");
                v["ApprovalFeedMaxAgeDays"] = "soon";
                T.Equal(14, Policy.ApprovalFeedMaxAgeDays, "no number: the default");
                v["RequireApproval"] = 2;
                T.Check(Policy.RequireApproval, "1.5 review: a value that is not a plain no keeps approve first on");
                v["ApprovalRings"] = "broad";
                T.Equal("Broad", Rings(), "one ring");
                v["ApprovalRings"] = "Pilot; Early ;Broad";
                T.Equal("Pilot,Early,Broad", Rings(), "all");
                v["ApprovalRings"] = "Pilot,Brod";
                T.Equal("Pilot,Early,Broad", Rings(), "a mistake keeps the defaults too");
                v["ApprovalRings"] = "  ";
                T.Equal("Early,Broad", Rings(), "empty");
            }
            finally { Policy.SmartSource = saved; }
        }

        static string Rings()
        {
            List<string> l = new List<string>();
            foreach (Ring r in Policy.ApprovalRings) l.Add(r.ToString());
            return string.Join(",", l.ToArray());
        }
    }
}
