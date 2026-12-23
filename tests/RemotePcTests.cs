namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class RemotePcTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 23, 11, 0, 0);
        const string Root = @"\\PC-0123\C$\";
        const string Smart = Root + @"ProgramData\PatchVice\Smart\";
        const string Data = Root + @"ProgramData\PatchVice\";
        const string Exe = Root + @"Program Files\PatchVice\PatchVice.exe";

        static RemotePcReader Reader(IRemoteFiles f)
        {
            RemotePcReader r = new RemotePcReader(f);
            r.PathHost = null;
            r.Now = delegate { return Now; };
            return r;
        }

        static RemotePc Read(IRemoteFiles f)
        {
            return Reader(f).Read("PC-0123", "C", CancellationToken.None);
        }

        static MemoryRemoteFiles Demo()
        {
            return DemoRemotePc.Files("PC-0123", "C", Now);
        }

        static void PutStatus(MemoryRemoteFiles f, Action<SmartStatus> change)
        {
            SmartStatus s = DemoSmart.Status(Now);
            change(s);
            f.Put(Smart + "status.json", SmartJson.WriteStatus(s));
        }

        static void Fail(MemoryRemoteFiles f, string part, RemoteFilesError error, int code)
        {
            f.Before = delegate (string path)
            {
                if (part == null || path.IndexOf(part, StringComparison.OrdinalIgnoreCase) >= 0) throw new RemoteFilesException(error, code, "made up");
            };
        }

        public static void TestNames()
        {
            foreach (string ok in new string[] { "PC-0123", "pc-0123.contoso.example", "10.1.2.3", "a", "  PC-0123  " })
            {
                string e;
                T.Check(RemotePcName.Check(ok, out e) == ok.Trim() && e == null, "remote name: accepted " + ok);
            }
            string[] bad =
            {
                null, "", "   ", @"\\PC-0123", @"PC-0123\share", "PC-0123/x", "C:", "PC:445", "..", "a..b", ".", ".PC", "PC.", "-PC", "PC-",
                "PC 1", "PC\t1", "PC*", "PC?", "PC$", "PC|1", "PC<1", "PC\"1", "PC%1", "PC_1", "PC@80", "PC\u0000", "PC\n\\x", @"\\?\UNC\PC", "PC\u00e9",
                "\uff30\uff23", "PC\u2024com", new string('a', 254)
            };
            foreach (string b in bad)
            {
                string e;
                T.Check(RemotePcName.Check(b, out e) == null && !string.IsNullOrEmpty(e), "remote name: refused " + b);
                T.Check(!RemotePcName.IsValid(b), "remote name: not valid " + b);
                T.Check(Reader(new MemoryRemoteFiles()).Root(b, "C") == null, "remote name: no path for " + b);
            }
            T.Check(RemotePcName.IsValid(new string('a', 253)), "remote name: 253 characters");
            T.Equal("D", RemotePcName.Drive("d:"), "remote drive: d:");
            foreach (string d in new string[] { null, "", "CC", "1", "..", @"C\", "C/" }) T.Check(RemotePcName.Drive(d) == null, "remote drive: refused " + d);
            T.Equal(Root, Reader(null).Root("PC-0123", "C"), "remote root");
            RemotePcReader r = Reader(null);
            r.PathHost = delegate { return @"evil\share"; };
            T.Equal(Root, r.Root("PC-0123", "C"), "remote root: a bad alias is not used");
        }

        public static void TestBadNameReadsNothing()
        {
            MemoryRemoteFiles f = new MemoryRemoteFiles();
            RemotePc pc = Reader(f).Read(@"PC\..\x", "C", CancellationToken.None);
            T.Equal(RemotePcProblem.BadName, pc.Problem, "remote: bad name");
            T.Equal(0, f.Asked.Count, "remote: a bad name touches no path");
        }

        public static void TestRead()
        {
            MemoryRemoteFiles f = Demo();
            RemotePc pc = Read(f);
            T.Equal(RemotePcProblem.None, pc.Problem, "remote: the demo PC reads: " + pc.Sentence);
            T.Equal("1.5.0", pc.Version, "remote: version");
            T.Check(pc.Status != null && pc.Status.Items.Count == 12, "remote: plan");
            T.Equal(5, pc.History.Count, "remote: history");
            T.Check(pc.History[0].Time >= pc.History[1].Time, "remote: history newest first");
            T.Check(pc.HasService && pc.LogLines.Count == 6, "remote: log");
            T.Check(pc.LogLines[0].StartsWith("2026-12-22 23:00:00  PatchVice Service"), "remote: log line form: " + pc.LogLines[0]);
            T.Equal(3, pc.ReportDays.Count, "remote: report days");
            T.Equal("2026-12-22", pc.ReportDays[0], "remote: newest report day");
            T.Check(pc.NewestReport != null, "remote: newest report read");
            T.Equal(0, f.Created.Count, "remote: reading writes nothing");
            foreach (string p in f.Asked) T.Check(p.StartsWith(Root), "remote: only paths of that PC: " + p);
        }

        public static void TestProblems()
        {
            MemoryRemoteFiles f = new MemoryRemoteFiles();
            RemotePc pc = Read(f);
            T.Equal(RemotePcProblem.NotReachable, pc.Problem, "remote: no root");
            T.Equal("PC-0123 does not answer.", pc.Sentence, "remote: does not answer");

            f = Demo();
            Fail(f, null, RemoteFilesError.NotReachable, 53);
            T.Equal(RemotePcProblem.NotReachable, Read(f).Problem, "remote: network path not found");

            f = Demo();
            Fail(f, null, RemoteFilesError.Denied, 5);
            pc = Read(f);
            T.Equal(RemotePcProblem.AccessDenied, pc.Problem, "remote: denied");
            T.Equal("PC-0123 did not let you in.", pc.Sentence, "remote: denied sentence");
            T.Check(pc.Todo.Length > 0 && pc.ErrorCode == 5, "remote: denied says what to do");

            f = Demo();
            Fail(f, "History.jsonl", RemoteFilesError.Denied, 5);
            T.Equal(RemotePcProblem.AccessDenied, Read(f).Problem, "remote: denied on a later file");

            f = new MemoryRemoteFiles();
            f.Folders.Add(Root + "Windows");
            pc = Read(f);
            T.Equal(RemotePcProblem.NoPatchVice, pc.Problem, "remote: no PatchVice");
            T.Equal("PatchVice is not installed on PC-0123.", pc.Sentence, "remote: no PatchVice sentence");

            f = new MemoryRemoteFiles();
            f.Versions[Exe] = "1.5.0";
            pc = Read(f);
            T.Equal(RemotePcProblem.SmartOff, pc.Problem, "remote: no status");
            T.Equal("Smart updates are off on PC-0123, or have not run yet.", pc.Sentence, "remote: no status sentence");

            f = Demo();
            PutStatus(f, delegate (SmartStatus s) { s.Enabled = false; });
            pc = Read(f);
            T.Equal(RemotePcProblem.SmartOff, pc.Problem, "remote: off");
            T.Equal("Smart updates are off on PC-0123.", pc.Sentence, "remote: off sentence");

            f = Demo();
            PutStatus(f, delegate (SmartStatus s) { s.WrittenAt = Now.AddDays(-12); });
            pc = Read(f);
            T.Equal(RemotePcProblem.StatusTooOld, pc.Problem, "remote: old");
            T.Equal("The status of PC-0123 is 12 days old.", pc.Sentence, "remote: old sentence");
            T.Check(pc.Status != null, "remote: an old status is still shown");

            foreach (string corrupt in new string[] { "{\"Enabled\":true", "not json", "[1]", "" })
            {
                f = Demo();
                f.Put(Smart + "status.json", corrupt);
                pc = Read(f);
                T.Equal(RemotePcProblem.StatusUnreadable, pc.Problem, "remote: corrupt status " + corrupt);
                T.Check(pc.Status == null && pc.StatusText == null && pc.History.Count == 5, "remote: the rest is still read " + corrupt);
            }

            f = Demo();
            f.Before = delegate (string p) { if (p.EndsWith("Service.log")) throw new IOException("made up"); };
            pc = Read(f);
            T.Check(pc.Problem == RemotePcProblem.None && pc.Notes.Count == 1, "remote: a log that cannot be read is a note");

            f = Demo();
            f.Before = delegate { throw new InvalidOperationException("made up"); };
            T.Equal(RemotePcProblem.Failed, Read(f).Problem, "remote: any other error");
        }

        public static void TestCaps()
        {
            MemoryRemoteFiles f = Demo();
            f.Content[Smart + "status.json"] = new byte[RemotePcReader.MaxStatus + 1];
            T.Equal(RemotePcProblem.StatusUnreadable, Read(f).Problem, "remote: a status over 2 MB is not read");

            f = Demo();
            StringBuilder h = new StringBuilder();
            string line = History.ToLine(DemoSmart.History(Now)[0]);
            while (h.Length <= RemotePcReader.MaxHistory + 100000) h.Append(line).Append('\n');
            f.Put(Data + "History.jsonl", h.ToString());
            StringBuilder log = new StringBuilder();
            for (int i = 0; i < 20000; i++) log.Append("line ").Append(i).Append(" of the log\n");
            f.Put(Data + @"Logs\Service.log", log.ToString());
            f.Put(Smart + @"Reports\report-2026-12-23.json", new string('x', (int)RemotePcReader.MaxReport + 1));
            f.Put(Smart + @"Reports\report-9999-99-99.json.bak", "x");
            f.Put(Smart + @"Reports\report-..x.json", "x");
            RemotePc pc = Read(f);
            T.Equal(RemotePcReader.HistoryCount, pc.History.Count, "remote: history is capped");
            T.Equal(200, pc.LogLines.Count, "remote: the last 200 log lines");
            T.Equal("line 19999 of the log", pc.LogLines[199], "remote: newest last");
            T.Equal(4, pc.ReportDays.Count, "remote: only report file names count");
            T.Check(pc.NewestReport == null && pc.Notes.Count == 1, "remote: a report over 256 KB is not read");

            T.Equal(1, RemotePcReader.ParseHistory(line.Substring(5) + "\n" + line + "\n", true, 10).Count, "remote: a cut first line is dropped");
            T.Equal("a b c d", RemotePcReader.Clean("a\u001bb\u202ec\nd", 100), "remote: control and direction marks");
            T.Equal("abc...", RemotePcReader.Clean("abcdef", 3), "remote: long text is cut");
        }

        public static void TestHeldNames()
        {
            MemoryRemoteFiles f = Demo();
            SmartState st = new SmartState();
            st.LocalHolds.Add("dell:sp40");
            f.Put(Smart + "state.json", SmartJson.WriteState(st));
            RemotePc pc = Read(f);
            T.Equal(1, pc.HeldNames.Count, "remote: held on that PC");
        }

        public static void TestTimeoutAndCancel()
        {
            ManualResetEvent release = new ManualResetEvent(false);
            MemoryRemoteFiles f = Demo();
            f.Before = delegate { release.WaitOne(5000); };
            RemotePcReader r = Reader(f);
            r.TimeoutMs = 100;
            DateTime t = DateTime.UtcNow;
            RemotePc pc = r.Read("PC-0123", "C", CancellationToken.None);
            T.Equal(RemotePcProblem.NotReachable, pc.Problem, "remote: a PC that hangs");
            T.Equal("PC-0123 does not answer.", pc.Sentence, "remote: hang sentence");
            T.Check((DateTime.UtcNow - t).TotalSeconds < 3, "remote: does not wait for the hanging call");

            CancellationTokenSource cts = new CancellationTokenSource(100);
            r.TimeoutMs = 10000;
            bool cancelled = false;
            t = DateTime.UtcNow;
            try { r.Read("PC-0123", "C", cts.Token); }
            catch (OperationCanceledException) { cancelled = true; }
            T.Check(cancelled && (DateTime.UtcNow - t).TotalSeconds < 3, "remote: cancel ends the reading");
            release.Set();
        }

        public static void TestCheckNow()
        {
            MemoryRemoteFiles f = Demo();
            RemotePc pc = Read(f);
            string why;
            T.Check(RemotePcText.CanCheckNow(pc, out why), "remote check: offered: " + why);
            T.Check(Reader(f).AskCheckNow("PC-0123", "C", CancellationToken.None) == null, "remote check: asked");
            T.Equal(1, f.Created.Count, "remote check: one file");
            T.Equal(Smart + "run-now.request", f.Created[0], "remote check: the request file");
            T.Equal(0, f.Content[f.Created[0]].Length, "remote check: empty");
            T.Check(Reader(f).AskCheckNow(@"a\b", "C", CancellationToken.None) != null && f.Created.Count == 1, "remote check: bad name writes nothing");
            Fail(f, "run-now", RemoteFilesError.Denied, 5);
            T.Check(Reader(f).AskCheckNow("PC-0123", "C", CancellationToken.None).Contains("administrator"), "remote check: denied");

            pc.Version = "1.4.7";
            T.Check(!RemotePcText.CanCheckNow(pc, out why) && why.Contains("1.5"), "remote check: an older PatchVice");
            pc.Version = "1.5.0";
            pc.HasService = false;
            T.Check(!RemotePcText.CanCheckNow(pc, out why), "remote check: no service");
            T.Check(!RemotePcText.CanCheckNow(null, out why), "remote check: nothing connected");
        }

        public static void TestPlanCsv()
        {
            RemotePc pc = Read(Demo());
            pc.Status.Items[0].Finding.Update.Title = "=cmd;\"x\"";
            string csv = RemotePcText.PlanCsv(pc, ";");
            string[] lines = csv.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            T.Equal(13, lines.Length, "remote csv: a heading and one line per item");
            T.Equal("Computer;State;Title;Kind;Version;Why;Not before;Needs restart", lines[0], "remote csv: heading");
            T.Check(lines[1].StartsWith("PC-0123;Waiting period;\"'=cmd;\"\"x\"\"\";Driver;1.0;"), "remote csv: no formula, quoted: " + lines[1]);
            T.Equal(1, RemotePcText.PlanCsv(null, ",").Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries).Length, "remote csv: nothing read");
        }

        public static void TestWindowsErrors()
        {
            T.Equal(RemoteFilesError.Denied, UncRemoteFiles.Classify(5), "remote errors: 5");
            T.Equal(RemoteFilesError.Denied, UncRemoteFiles.Classify(1326), "remote errors: 1326");
            T.Equal(RemoteFilesError.NotReachable, UncRemoteFiles.Classify(53), "remote errors: 53");
            T.Equal(RemoteFilesError.NotReachable, UncRemoteFiles.Classify(67), "remote errors: 67");
            T.Equal(RemoteFilesError.Other, UncRemoteFiles.Classify(32), "remote errors: 32");
        }

        // The real class on local files: what is not there, the caps and the tail.
        public static void TestUncRemoteFilesOnDisk()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-remote-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                UncRemoteFiles u = new UncRemoteFiles();
                string a = Path.Combine(dir, "a.txt");
                File.WriteAllText(a, "0123456789");
                bool cut;
                T.Check(u.Exists(a) && u.Exists(dir) && !u.Exists(Path.Combine(dir, "no")) && !u.Exists(Path.Combine(dir, "no", "no")), "remote disk: exists");
                T.Check(u.Read(Path.Combine(dir, "no"), 100) == null, "remote disk: missing is null");
                T.Equal("789", Encoding.ASCII.GetString(u.ReadTail(a, 3, out cut)), "remote disk: tail");
                T.Check(cut, "remote disk: cut");
                bool big = false;
                try { u.Read(a, 9); }
                catch (RemoteFilesException ex) { big = ex.Error == RemoteFilesError.TooBig; }
                T.Check(big, "remote disk: too big");
                T.Equal(0, u.Files(Path.Combine(dir, "no"), "*.json").Length, "remote disk: no folder");
                string req = Path.Combine(dir, "run-now.request");
                u.CreateEmpty(req);
                u.CreateEmpty(req);
                T.Check(File.Exists(req) && new FileInfo(req).Length == 0, "remote disk: empty file, twice is fine");
                u.CreateEmpty(a);
                T.Equal("0123456789", File.ReadAllText(a), "remote disk: a file that is there is left");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestPage()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                T.Skip("RemotePcTests: no display, the page is not made");
                return;
            }
            if (Fonts.Ui == null) Fonts.Init();
            using (RemotePage page = new RemotePage())
            {
                T.Check(!page.CheckNowButton.Enabled, "remote page: nothing to check before a PC is read");
                RemotePc pc = Read(Demo());
                page.ShowPc(pc);
                T.Check(page.CheckNowButton.Enabled, "remote page: Check now for a PC that was read");
                T.Check(page.WaitCard.Rows.Count > 12, "remote page: what waits");
                page.ShowPc(null);
                T.Equal(0, page.WaitCard.Rows.Count, "remote page: cleared");
            }
        }
    }

    public static class SvcRunNowTests
    {
        sealed class Fake
        {
            public bool There;
            public bool CannotDelete;
            public int Deleted;
            public List<string> Log = new List<string>();
            public SvcRunNow Gate;

            public Fake()
            {
                Gate = new SvcRunNow("run-now.request");
                Gate.Exists = delegate { return There; };
                Gate.Delete = delegate { if (CannotDelete) throw new IOException("in use"); There = false; Deleted++; };
            }

            public bool Ask(DateTime now, bool enabled, bool running)
            {
                There = true;
                return Gate.Check(now, enabled, running, Log.Add);
            }
        }

        static readonly DateTime Now = new DateTime(2026, 12, 23, 11, 0, 0);

        public static void TestRunAndLimit()
        {
            Fake f = new Fake();
            T.Check(!f.Gate.Check(Now, true, false, f.Log.Add) && f.Log.Count == 0, "run now: no file, nothing");
            T.Check(f.Ask(Now, true, false), "run now: starts");
            T.Equal(1, f.Deleted, "run now: the file is deleted");
            T.Check(!f.Ask(Now.AddMinutes(4), true, false), "run now: not twice in 5 minutes");
            T.Check(f.Deleted == 2 && !f.There, "run now: a refused request is deleted");
            T.Check(f.Log[f.Log.Count - 1].Contains("Not started"), "run now: and logged");
            T.Check(f.Ask(Now.AddMinutes(5), true, false), "run now: again after 5 minutes");
            T.Check(f.Ask(Now.AddHours(-1), true, false), "run now: a clock set back does not block");
        }

        public static void TestRefused()
        {
            Fake f = new Fake();
            T.Check(!f.Ask(Now, false, false) && !f.There && f.Log.Count == 1, "run now: Smart updates off");
            T.Check(!f.Ask(Now, true, true) && !f.There && f.Log.Count == 2, "run now: the agent runs");
            T.Check(f.Ask(Now, true, false), "run now: a refused request does not count against the limit");
            f.CannotDelete = true;
            f.Log.Clear();
            T.Check(!f.Ask(Now.AddMinutes(10), true, false), "run now: a file that stays starts nothing");
            T.Check(!f.Ask(Now.AddMinutes(11), true, false) && f.Log.Count == 1, "run now: and is logged once in a while");
        }

        sealed class Agent : ISvcAgent
        {
            public int Starts;
            public bool IsRunning() { return false; }
            public bool Start(out string error) { error = null; Starts++; return true; }
        }

        sealed class NoSessions : ISvcSessionApi
        {
            public List<SvcSession> Sessions() { return new List<SvcSession>(); }
            public List<SvcProc> Processes() { return new List<SvcProc>(); }
            public bool StartTray(int sessionId, string exe) { return false; }
        }

        public static void TestWorkerStarts()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-runnow-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, SvcRunNow.FileName);
                Agent agent = new Agent();
                SvcWorkerDeps d = new SvcWorkerDeps();
                d.Now = delegate { return new DateTime(2026, 12, 23, 1, 0, 0); };
                d.SmartEnabled = delegate { return true; };
                d.TrayWanted = delegate { return false; };
                d.Agent = agent;
                d.Sessions = new NoSessions();
                d.Random = new Random(1);
                d.RunNow = new SvcRunNow(file);
                SvcWorker w = new SvcWorker(d);
                w.Step();
                T.Equal(0, agent.Starts, "run now worker: nothing due");
                File.WriteAllText(file, "anything at all");
                w.Step();
                T.Equal(1, agent.Starts, "run now worker: the request starts one run");
                T.Check(!File.Exists(file), "run now worker: the file is gone");
                w.Step();
                T.Equal(1, agent.Starts, "run now worker: once");
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
