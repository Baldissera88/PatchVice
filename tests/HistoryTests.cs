namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class HistoryTests
    {
        static HistoryEntry Entry(int n, string msg)
        {
            HistoryEntry e = new HistoryEntry();
            e.Time = new DateTime(2026, 3, 12, 10, 0, n);
            e.Computer = "PC001"; e.Vendor = "Dell"; e.Id = "ID" + n; e.Title = "Title " + n; e.Kind = "BIOS";
            e.FromVersion = "1.0"; e.ToVersion = "2.0"; e.Result = "Success"; e.ExitCode = n; e.Message = msg; e.LogFile = "C:\\ProgramData\\PatchVice\\Logs\\x.log";
            return e;
        }

        public static void TestRoundTripWithAwkwardText()
        {
            string t = TestKit.TempDir();
            try
            {
                History h = new History(Path.Combine(t, "sub", "History.jsonl"));
                string nasty = "He said \"stop\"\r\nline two\ttab \\ back \u0001 control, \u00e6\u00f8\u00e5 \u2028 end";
                T.Check(h.Append(Entry(1, nasty)), "append");
                List<HistoryEntry> l = h.Read(10);
                T.Equal(1, l.Count, "one");
                T.Equal(nasty, l[0].Message, "message back exactly");
                T.Equal("C:\\ProgramData\\PatchVice\\Logs\\x.log", l[0].LogFile, "backslashes");
                T.Equal(1, l[0].ExitCode, "exit code");
                T.Equal(new DateTime(2026, 3, 12, 10, 0, 1), l[0].Time, "time");
                string raw = File.ReadAllText(h.Path);
                T.Equal(1, raw.Split('\n').Length - 1, "one physical line");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestNewestFirstMaxAndBadLines()
        {
            string t = TestKit.TempDir();
            try
            {
                string p = Path.Combine(t, "History.jsonl");
                History h = new History(p);
                for (int i = 1; i <= 5; i++) h.Append(Entry(i, "m" + i));
                File.AppendAllText(p, "this is not json\n{\"time\":\"bad\"}\n\n");
                h.Append(Entry(6, "m6"));
                List<HistoryEntry> l = h.Read(3);
                T.Equal(3, l.Count, "max");
                T.Equal("ID6", l[0].Id, "newest first");
                T.Equal("ID5", l[1].Id, "then");
                T.Equal(6, h.Read(100).Count, "bad lines skipped");
                T.Equal(0, h.Read(0).Count, "zero");
                T.Equal(0, new History(Path.Combine(t, "none.jsonl")).Read(5).Count, "missing file");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestFromOutcomeAndJson()
        {
            UpdateFinding f = TestKit.Update(new FakeFetcher(), "X1", UpdateKind.Bios, "x");
            InstallOutcome o = new InstallOutcome();
            o.Finding = f; o.Result = InstallResult.SuccessReboot; o.ExitCode = 2; o.Message = "Installed."; o.LogFile = "l.log"; o.Ended = new DateTime(2026, 1, 2, 3, 4, 5);
            HistoryEntry e = History.FromOutcome("PC9", o);
            T.Equal("Dell", e.Vendor, "vendor");
            T.Equal("BIOS", e.Kind, "kind");
            T.Equal("1.0.0", e.FromVersion, "from");
            T.Equal("1.2.3", e.ToVersion, "to");
            T.Equal("SuccessReboot", e.Result, "result");
            Dictionary<string, object> d = HistoryJson.ParseFlat("{\"a\":\"x\\u0041\\n\",\"n\":-5,\"b\":true,\"z\":null, \"d\": 1.0}");
            T.Equal("xA\n", d["a"], "string");
            T.Equal(-5L, d["n"], "number");
            T.Equal(true, d["b"], "bool");
            T.Check(d["z"] == null, "null");
            T.Check(HistoryJson.ParseFlat("{\"a\":") == null, "cut object");
            T.Check(HistoryJson.ParseFlat("[1]") == null, "array");
            T.Equal("null", HistoryJson.Quote(null), "null quote");
            T.Equal("\"a\\\"b\"", HistoryJson.Quote("a\"b"), "quote");
        }

        public static void TestAppendNeverThrows()
        {
            // A folder where the file should be: the write fails and says so.
            string t = TestKit.TempDir();
            try
            {
                string p = Path.Combine(t, "History.jsonl");
                Directory.CreateDirectory(p);
                T.Check(!new History(p).Append(Entry(1, "x")), "false, no exception");
            }
            finally { TestKit.Delete(t); }
        }
    }
}
