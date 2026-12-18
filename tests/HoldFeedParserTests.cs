namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    public static class HoldFeedParserTests
    {
        const string Good = "{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[{\"key\":\"lenovo:n3xgt12w\",\"reason\":\"failed on 3 of 12 Pilot PCs\",\"until\":\"2027-01-01T00:00:00Z\"},{\"key\":\"dell:abc\",\"reason\":\"\"}]}";

        static HoldFeed Ok(string text)
        {
            string err;
            HoldFeed f = HoldFeed.Parse(text, out err);
            T.Check(f != null, "feed should parse: " + err);
            return f;
        }

        static void Bad(string text, string what)
        {
            string err;
            HoldFeed f = HoldFeed.Parse(text, out err);
            T.Check(f == null && !string.IsNullOrEmpty(err), what + " should be refused");
        }

        static string Feed(string holds) { return "{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[" + holds + "]}"; }

        public static void TestGoodFeed()
        {
            HoldFeed f = Ok(Good);
            T.Equal(2, f.Holds.Count, "two holds");
            T.Equal("lenovo:n3xgt12w", f.Holds[0].Key, "key");
            T.Equal("failed on 3 of 12 Pilot PCs", f.Holds[0].Reason, "reason");
            T.Check(f.Holds[0].Until.HasValue && f.Holds[0].Until.Value == new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc), "until");
            T.Check(f.Holds[1].Until == null, "no end");
            T.Equal(new DateTime(2026, 12, 18, 9, 30, 0), f.Generated, "generated");
            T.Check(Ok("\uFEFF" + Good) != null, "a byte order mark is fine");
            T.Check(Ok(Feed("")) != null, "no holds is fine");
        }

        public static void TestShapeIsStrict()
        {
            Bad("", "empty");
            Bad("[]", "an array");
            Bad("{\"schema\":2,\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[]}", "schema 2");
            Bad("{\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[]}", "no schema");
            Bad("{\"schema\":1,\"holds\":[]}", "no generated");
            Bad("{\"schema\":1,\"generated\":\"yesterday\",\"holds\":[]}", "bad generated");
            Bad("{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\"}", "no holds");
            Bad(Good + " trailing", "text after the feed");
            Bad(Good.Substring(0, Good.Length - 3), "cut off");
            Bad(Feed("42"), "a hold that is a number");
            Bad(Feed("{\"reason\":\"x\"}"), "a hold without a key");
            Bad(Feed("{\"key\":\"\"}"), "an empty key");
            Bad(Feed("{\"key\":5}"), "a key that is a number");
            Bad(Feed("{\"key\":\"a:b\",\"reason\":7}"), "a reason that is a number");
            Bad(Feed("{\"key\":\"a:b\",\"until\":\"soon\"}"), "an end time that cannot be read");
            Bad(Feed("{\"key\":\"a:b\",\"until\":5}"), "an end time that is a number");
        }

        public static void TestLimits()
        {
            Bad(Feed("{\"key\":\"" + new string('k', 201) + "\"}"), "key of 201 characters");
            T.Check(Ok(Feed("{\"key\":\"" + new string('k', 200) + "\"}")) != null, "key of 200 characters");
            Bad(Feed("{\"key\":\"a:b\",\"reason\":\"" + new string('r', 201) + "\"}"), "reason of 201 characters");
            T.Check(Ok(Feed("{\"key\":\"a:b\",\"reason\":\"" + new string('r', 200) + "\"}")) != null, "reason of 200 characters");
            Bad(Feed("{\"key\":\"a\\u0001b\"}"), "control character in a key");
            Bad(Feed("{\"key\":\"a:b\",\"reason\":\"x\\ny\"}"), "line break in a reason");
            Bad(Feed("{\"key\":\"a\u0085b\"}"), "next-line character in a key");

            StringBuilder b = new StringBuilder();
            for (int i = 0; i < 1000; i++) { if (i > 0) b.Append(','); b.Append("{\"key\":\"v:" + i + "\"}"); }
            T.Equal(1000, Ok(Feed(b.ToString())).Holds.Count, "1000 holds");
            b.Append(",{\"key\":\"v:x\"}");
            Bad(Feed(b.ToString()), "1001 holds");

            string big = Feed("{\"key\":\"a:b\",\"reason\":\"" + new string('r', 150) + "\"}") + new string(' ', HoldFeed.MaxBytes);
            Bad(big, "more than 64 KB");
            string edge = Feed("{\"key\":\"a:b\"}");
            T.Check(Ok(edge + new string(' ', HoldFeed.MaxBytes - Encoding.UTF8.GetByteCount(edge))) != null, "exactly 64 KB");
        }

        public static void TestNothingExecutableIsRead()
        {
            Bad("MZ\u0090\u0000\u0003\u0000\u0000\u0000", "an executable");
            Bad("<?xml version=\"1.0\"?><holds/>", "xml");
            Bad("@echo off\r\ndel *.*", "a script");
            Bad("{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[],\"run\":\"calc.exe\"}".Replace("\"run\":\"calc.exe\"", "\"holds\":5"), "a duplicate field that is not a list");
        }

        public static void TestWriter()
        {
            HoldFeed f = new HoldFeed();
            f.Generated = new DateTime(2026, 12, 18, 9, 30, 0, DateTimeKind.Utc);
            HoldFeedEntry a = new HoldFeedEntry(); a.Key = "lenovo:n3xgt12w"; a.Reason = "failed on 3 of 12 Pilot PCs\r\n  and more"; a.Until = new DateTime(2027, 1, 1, 0, 0, 0, DateTimeKind.Utc);
            HoldFeedEntry b = new HoldFeedEntry(); b.Key = "dell:abc"; b.Reason = new string('x', 500);
            HoldFeedEntry bad = new HoldFeedEntry(); bad.Key = "a\u0001b";
            f.Holds.Add(a); f.Holds.Add(b); f.Holds.Add(bad);
            string json = f.ToJson();
            HoldFeed r = Ok(json);
            T.Equal(2, r.Holds.Count, "an entry with a bad key is left out");
            T.Equal("failed on 3 of 12 Pilot PCs and more", r.Holds[0].Reason, "reason on one line");
            T.Equal(200, r.Holds[1].Reason.Length, "reason cut at 200");
            T.Check(json.Contains("\"schema\": 1"), "schema in the file");
        }

        public static void TestWriterStaysUnder64Kb()
        {
            HoldFeed f = new HoldFeed();
            f.Generated = DateTime.UtcNow;
            for (int i = 0; i < 1500; i++)
            {
                HoldFeedEntry e = new HoldFeedEntry(); e.Key = "vendor:" + i + new string('k', 150); e.Reason = new string('r', 200); f.Holds.Add(e);
            }
            string json = f.ToJson();
            T.Check(Encoding.UTF8.GetByteCount(json) <= HoldFeed.MaxBytes, "the feed fits 64 KB");
            HoldFeed r = Ok(json);
            T.Check(r.Holds.Count > 100 && r.Holds.Count <= 1000, "most holds are kept: " + r.Holds.Count);
            T.Equal(f.Holds[0].Key, r.Holds[0].Key, "the first ones are kept");
        }

        public static void TestActiveLeavesEndedHoldsOut()
        {
            HoldFeed f = Ok(Good);
            T.Equal(2, f.Active(new DateTime(2026, 12, 20, 0, 0, 0, DateTimeKind.Utc)).Count, "both active");
            T.Equal(1, f.Active(new DateTime(2027, 1, 2, 0, 0, 0, DateTimeKind.Utc)).Count, "the one with an end is out after it");
        }
    }
}
