namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class HoldFeedClientTests
    {
        const string Url = "https://feeds.example.com/PatchVice-holds.json";

        static string Feed(string key, string until)
        {
            return "{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[{\"key\":\"" + key + "\",\"reason\":\"failed on 3 of 12 Pilot PCs\"" + (until == null ? "" : ",\"until\":\"" + until + "\"") + "}]}";
        }

        sealed class FakeHttp : IFileFetcher
        {
            public string Text;
            public Exception Fail;
            public int Calls;
            public string LastUrl;
            public long LastMax;
            public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                Calls++; LastUrl = url; LastMax = maxBytes;
                if (Fail != null) throw Fail;
                File.WriteAllBytes(destFile, new UTF8Encoding(false).GetBytes(Text));
            }
        }

        sealed class Rig : IDisposable
        {
            public string Dir = Path.Combine(Path.GetTempPath(), "pv-feed-" + Guid.NewGuid().ToString("N"));
            public DateTime Now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
            public FakeHttp Http = new FakeHttp();
            public List<string> Logs = new List<string>();
            public string Cache { get { return Path.Combine(Dir, "Smart", "holdfeed.json"); } }
            public HoldFeedClient Client()
            {
                return new HoldFeedClient(Cache, delegate { return Now; }, delegate (string u) { return Http; }, delegate (string t) { Logs.Add(t); });
            }
            public void Dispose() { try { Directory.Delete(Dir, true); } catch (Exception) { } }
        }

        public static void TestNoPolicyNoWork()
        {
            using (Rig r = new Rig())
            {
                HoldFeedResult x = r.Client().Read(null, 14);
                T.Equal("none", x.Source, "no feed policy");
                T.Equal(0, x.Holds.Count, "no holds");
                T.Equal(0, r.Http.Calls, "nothing asked");
                T.Check(!File.Exists(r.Cache), "no cache");
            }
        }

        public static void TestHttpsFeedIsReadAndCached()
        {
            using (Rig r = new Rig())
            {
                r.Http.Text = Feed("lenovo:n3xgt12w", null);
                HoldFeedResult x = r.Client().Read(Url, 14);
                T.Equal("fresh", x.Source, "read now");
                T.Equal(1, x.Holds.Count, "one hold");
                T.Equal(Url, r.Http.LastUrl, "asked the policy address");
                T.Equal((long)HoldFeed.MaxBytes, r.Http.LastMax, "size cap of 64 KB passed to the downloader");
                T.Check(File.Exists(r.Cache), "copy saved");
                T.Check(!File.Exists(Path.Combine(r.Dir, "Smart", "holdfeed.download.tmp")), "the download file is removed");
            }
        }

        public static void TestHttpIsRefusedAndCacheUsed()
        {
            using (Rig r = new Rig())
            {
                r.Http.Text = Feed("lenovo:n3xgt12w", null);
                r.Client().Read(Url, 14);
                int calls = r.Http.Calls;
                HoldFeedResult x = r.Client().Read("http://feeds.example.com/x.json", 14);
                T.Equal(calls, r.Http.Calls, "http is not even tried");
                T.Equal("none", x.Source, "a copy of another source is not used");
                T.Check(x.Note != null && x.Note.Contains("https"), "says why: " + x.Note);
                x = r.Client().Read("https://user:pw@feeds.example.com/x.json", 14);
                T.Equal("none", x.Source, "an address with a user name is refused");
                x = r.Client().Read("https://feeds.example.com:8443/x.json", 14);
                T.Equal("none", x.Source, "another port is refused");
            }
        }

        public static void TestFailureUsesLastGoodCopy()
        {
            using (Rig r = new Rig())
            {
                r.Http.Text = Feed("lenovo:n3xgt12w", null);
                r.Client().Read(Url, 14);
                r.Http.Fail = new System.Net.WebException("The server answered 503.");
                r.Now = r.Now.AddDays(5);
                HoldFeedResult x = r.Client().Read(Url, 14);
                T.Equal("cache", x.Source, "the copy is used");
                T.Equal(1, x.Holds.Count, "its hold stays");
                T.Check(x.Note != null && x.Note.Contains("503"), "note names the problem: " + x.Note);
                T.Check(r.Logs.Count == 1, "logged once");
                r.Now = r.Now.AddDays(10);
                x = r.Client().Read(Url, 14);
                // 1.5 review: a hold only blocks, so the holds of the copy stay however old it is.
                T.Equal("cache", x.Source, "15 days old: the holds stay");
                T.Equal(1, x.Holds.Count, "the hold is kept");
                T.Check(x.Note.Contains("older than 14 days"), "the note says how old: " + x.Note);
                x = r.Client().Read(Url, 30);
                T.Equal("cache", x.Source, "a longer age policy keeps it");
            }
        }

        public static void TestBadFeedUsesLastGoodCopy()
        {
            using (Rig r = new Rig())
            {
                r.Http.Text = Feed("dell:abc", null);
                r.Client().Read(Url, 14);
                r.Http.Text = "{\"schema\":9}";
                HoldFeedResult x = r.Client().Read(Url, 14);
                T.Equal("cache", x.Source, "a feed that is not valid does not replace the copy");
                T.Equal("dell:abc", x.Holds[0].Key, "old hold");
                r.Http.Text = new string('x', 10);
                T.Equal("cache", r.Client().Read(Url, 14).Source, "garbage too");
                T.Check(File.ReadAllText(r.Cache).Contains("dell:abc"), "the copy is still the good one");
            }
        }

        public static void TestEndedHoldsAreIgnored()
        {
            using (Rig r = new Rig())
            {
                r.Http.Text = Feed("dell:abc", "2026-12-17T00:00:00Z");
                T.Equal(0, r.Client().Read(Url, 14).Holds.Count, "an end in the past: ignored");
                r.Http.Text = Feed("dell:abc", "2026-12-19T00:00:00Z");
                T.Equal(1, r.Client().Read(Url, 14).Holds.Count, "an end in the future: kept");
                r.Http.Fail = new Exception("down");
                r.Now = r.Now.AddDays(2);
                HoldFeedResult x = r.Client().Read(Url, 14);
                T.Equal("cache", x.Source, "from the copy");
                T.Equal(0, x.Holds.Count, "the end passed while the copy was used: ignored");
            }
        }

        public static void TestCopyFromAnotherSourceOrFutureIsNotUsed()
        {
            using (Rig r = new Rig())
            {
                r.Http.Text = Feed("dell:abc", null);
                r.Client().Read(Url, 14);
                r.Http.Fail = new Exception("down");
                T.Equal("none", r.Client().Read("https://other.example.com/x.json", 14).Source, "another address: the copy is not used");
                r.Now = r.Now.AddDays(-3);
                T.Equal("cache", r.Client().Read(Url, 14).Source, "1.5 review: a clock that jumped does not drop the holds");
                File.WriteAllText(r.Cache, "{ broken");
                r.Now = r.Now.AddDays(3);
                T.Equal("none", r.Client().Read(Url, 14).Source, "a broken copy gives none");
            }
        }

        public static void TestSharePathAndFolder()
        {
            using (Rig r = new Rig())
            {
                string share = Path.Combine(r.Dir, "share");
                Directory.CreateDirectory(share);
                File.WriteAllText(Path.Combine(share, "PatchVice-holds.json"), Feed("hp:sp1", null));
                HoldFeedResult x = r.Client().Read(share, 14);
                T.Equal("fresh", x.Source, "a folder: PatchVice-holds.json in it");
                T.Equal("hp:sp1", x.Holds[0].Key, "hold");
                T.Equal(0, r.Http.Calls, "no network for a path");
                x = r.Client().Read(Path.Combine(share, "PatchVice-holds.json"), 14);
                T.Equal("fresh", x.Source, "the file itself");
                File.WriteAllText(Path.Combine(share, "tool.exe"), Feed("hp:sp1", null));
                x = r.Client().Read(Path.Combine(share, "tool.exe"), 14);
                T.Check(x.Source != "fresh" && x.Note != null && x.Note.Contains(".json"), "only .json files are read: " + x.Note);
                x = r.Client().Read("relative\\feed.json", 14);
                T.Check(x.Source != "fresh", "a relative path is not used");
                r.Client().Read(share, 14);
                File.WriteAllText(Path.Combine(share, "PatchVice-holds.json"), Feed("hp:sp1", null) + new string(' ', HoldFeed.MaxBytes));
                x = r.Client().Read(share, 14);
                T.Equal("cache", x.Source, "a file over 64 KB is refused, the copy is used");
                File.Delete(Path.Combine(share, "PatchVice-holds.json"));
                x = r.Client().Read(share, 14);
                T.Equal("cache", x.Source, "a missing file: the copy is used");
            }
        }

        public static void TestPolicyGetters()
        {
            Func<string, object> saved = Policy.SmartSource;
            try
            {
                Dictionary<string, object> fake = new Dictionary<string, object>();
                Policy.SmartSource = delegate (string n) { object v; return fake.TryGetValue(n, out v) ? v : null; };
                T.Check(Policy.HoldFeed == null, "no feed by default");
                T.Equal(14, Policy.HoldFeedMaxAgeDays, "14 days by default");
                fake["HoldFeed"] = "  https://feeds.example.com/h.json ";
                fake["HoldFeedMaxAgeDays"] = 30;
                T.Equal("https://feeds.example.com/h.json", Policy.HoldFeed, "trimmed");
                T.Equal(30, Policy.HoldFeedMaxAgeDays, "30 days");
                fake["HoldFeedMaxAgeDays"] = 0;
                T.Equal(14, Policy.HoldFeedMaxAgeDays, "0 falls back");
                fake["HoldFeed"] = "   ";
                T.Check(Policy.HoldFeed == null, "blank is none");
            }
            finally { Policy.SmartSource = saved; }
        }
    }
}
