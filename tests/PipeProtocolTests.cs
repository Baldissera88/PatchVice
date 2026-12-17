namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // The pipe messages and who may send them. Fakes stand for the caller (session, pid, elevation) and for the service.
    public static class PipeProtocolTests
    {
        sealed class Caller : IPipeCaller
        {
            public int Session = 2, Pid = 4242, ProcSession = 2;
            public string SidText = "S-1-5-21-1-2-3-1001";
            public bool Admin;
            public int SessionId { get { return Session; } }
            public int ProcessId { get { return Pid; } }
            public int ProcessSessionId { get { return ProcSession; } }
            public string Sid { get { return SidText; } }
            public bool IsElevatedAdmin { get { return Admin; } }
        }

        sealed class Actions : IPipeActions
        {
            public bool RunNowOk = true;
            public int RunNowCalls;
            public DateTime? Deadline;
            public string WrittenSid, WrittenRestart;
            public DateTime? WrittenUntil;
            public bool WriteOk = true;
            public SvcStatus Info = new SvcStatus();
            public SvcStatus Status() { return Info; }
            public bool RunNow() { RunNowCalls++; return RunNowOk; }
            public DateTime? RestartDeadline() { return Deadline; }
            public PipeChoiceResult WriteChoice(string sid, string restart, DateTime? until)
            {
                WrittenSid = sid; WrittenRestart = restart; WrittenUntil = until;
                PipeChoiceResult r = new PipeChoiceResult();
                r.Written = WriteOk;
                return r;
            }
        }

        static readonly DateTime Now = new DateTime(2026, 12, 18, 14, 0, 0);

        static string Err(string line)
        {
            string e;
            PipeRequest r = PipeProtocol.Parse(line, out e);
            return r == null ? e : null;
        }

        public static void TestParseGood()
        {
            string e;
            PipeRequest r = PipeProtocol.Parse("{\"op\":\"status\"}", out e);
            T.Check(r != null && r.Op == "status" && e == null, "pipe: status");
            r = PipeProtocol.Parse("{\"op\":\"runnow\"}\n", out e);
            T.Check(r != null && r.Op == "runnow", "pipe: runnow");
            r = PipeProtocol.Parse("{\"op\":\"choice\",\"restart\":\"now\"}", out e);
            T.Check(r != null && r.Restart == "now" && !r.SnoozeUntil.HasValue, "pipe: choice now");
            r = PipeProtocol.Parse("{\"op\":\"choice\",\"restart\":\"tonight\",\"snoozeUntil\":\"2026-12-18T22:00:00\"}", out e);
            T.Check(r != null && r.Restart == "tonight" && r.SnoozeUntil.Value == new DateTime(2026, 12, 18, 22, 0, 0), "pipe: choice tonight with a time");
            r = PipeProtocol.Parse(PipeProtocol.ChoiceRequest("later", new DateTime(2026, 12, 19, 9, 0, 0)), out e);
            T.Check(r != null && r.Restart == "later", "pipe: the client's own request parses");
        }

        public static void TestParseStrict()
        {
            T.Check(Err(null) != null, "pipe: no request");
            T.Check(Err("") != null, "pipe: empty");
            T.Check(Err("status") != null, "pipe: not JSON");
            T.Check(Err("[1]") != null, "pipe: an array");
            T.Check(Err("{\"op\":\"status\"} extra") != null, "pipe: trailing text");
            T.Check(Err("{\"op\":\"format\"}") != null, "pipe: an op that is not known");
            T.Check(Err("{\"op\":1}") != null, "pipe: op is not text");
            T.Check(Err("{\"op\":\"status\",\"x\":1}") != null, "pipe: a field that is not known");
            T.Check(Err("{\"op\":\"status\",\"restart\":\"now\"}") != null, "pipe: status takes no fields");
            T.Check(Err("{\"op\":\"runnow\",\"restart\":\"now\"}") != null, "pipe: runnow takes no fields");
            T.Check(Err("{\"op\":\"choice\"}") != null, "pipe: choice needs a restart");
            T.Check(Err("{\"op\":\"choice\",\"restart\":\"reboot\"}") != null, "pipe: a restart that is not known");
            T.Check(Err("{\"op\":\"choice\",\"restart\":\"tonight\"}") != null, "pipe: tonight needs a time");
            T.Check(Err("{\"op\":\"choice\",\"restart\":\"later\",\"snoozeUntil\":\"tomorrow\"}") != null, "pipe: a time that is not a time");
            T.Check(Err("{\"op\":\"choice\",\"restart\":\"later\",\"snoozeUntil\":\"2026-12-18\"}") != null, "pipe: a date alone is not a time");
            T.Check(Err("{\"op\":\"choice\",\"restart\":\"now\",\"snoozeUntil\":\"2026-12-18T22:00:00\"}") != null, "pipe: now takes no time");
            T.Check(Err("{\"op\":\"choice\",\"restart\":\"later\",\"snoozeUntil\":5}") != null, "pipe: the time is text");
        }

        public static void TestMaxFourKilobytes()
        {
            string pad = new string('a', 5000);
            T.Check(Err("{\"op\":\"status\",\"pad\":\"" + pad + "\"}") != null, "pipe: more than 4 KB is refused");
            T.Equal(4096, PipeProtocol.MaxBytes, "pipe: the limit is 4 KB");
            // The size is in bytes: 2000 characters of 2 bytes each are too long, too.
            string wide = new string('\u00e6', 2100);
            T.Check(Err("{\"op\":\"status\",\"p\":\"" + wide + "\"}") != null, "pipe: the limit is counted in bytes");
        }

        public static void TestStatusForAnyone()
        {
            Caller c = new Caller();
            Actions a = new Actions();
            a.Info.Version = "1.3.0";
            a.Info.SmartEnabled = true;
            a.Info.LastRun = new DateTime(2026, 12, 18, 11, 0, 0);
            string answer = PipeHandler.Handle("{\"op\":\"status\"}", c, a, Now);
            PipeReply r = PipeHandler.ParseReply(answer);
            T.Check(r != null && r.Ok && r.Status != null, "pipe: status answers");
            T.Check(r.Status.SmartEnabled && r.Status.Version == "1.3.0" && r.Status.LastRun == a.Info.LastRun, "pipe: the status fields");
            c.Session = 0; c.ProcSession = 0;
            T.Check(PipeHandler.ParseReply(PipeHandler.Handle("{\"op\":\"status\"}", c, a, Now)).Ok, "pipe: status needs no session");
        }

        public static void TestRunNowOnlyForElevatedAdmins()
        {
            Caller c = new Caller();
            Actions a = new Actions();
            PipeReply r = PipeHandler.ParseReply(PipeHandler.Handle("{\"op\":\"runnow\"}", c, a, Now));
            T.Check(r != null && !r.Ok && a.RunNowCalls == 0, "pipe: a user cannot run now");
            c.Admin = true;
            r = PipeHandler.ParseReply(PipeHandler.Handle("{\"op\":\"runnow\"}", c, a, Now));
            T.Check(r != null && r.Ok && a.RunNowCalls == 1, "pipe: an elevated administrator can");
            a.RunNowOk = false;
            r = PipeHandler.ParseReply(PipeHandler.Handle("{\"op\":\"runnow\"}", c, a, Now));
            T.Check(r != null && !r.Ok && r.Error != null, "pipe: a run that cannot start says so");
        }

        public static void TestChoiceOnlyForOwnSession()
        {
            Caller c = new Caller();
            Actions a = new Actions();
            string line = "{\"op\":\"choice\",\"restart\":\"now\"}";
            T.Check(PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now)).Ok, "pipe: a choice from the own session");
            T.Equal(c.SidText, a.WrittenSid, "pipe: written for the SID of the caller");
            T.Equal("now", a.WrittenRestart, "pipe: restart now");
            a.WrittenSid = null;
            c.ProcSession = 3;
            T.Check(!PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now)).Ok && a.WrittenSid == null, "pipe: the process is in another session: refused");
            c.ProcSession = 2; c.Session = 0;
            T.Check(!PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now)).Ok && a.WrittenSid == null, "pipe: session 0 is refused");
            c.Session = 2; c.ProcSession = -1;
            T.Check(!PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now)).Ok && a.WrittenSid == null, "pipe: a process whose session is not known is refused");
        }

        public static void TestChoiceNeedsAValidSid()
        {
            Caller c = new Caller();
            Actions a = new Actions();
            string line = "{\"op\":\"choice\",\"restart\":\"now\"}";
            c.SidText = null;
            T.Check(!PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now)).Ok, "pipe: no SID, no choice");
            c.SidText = "..\\..\\evil";
            T.Check(!PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now)).Ok && a.WrittenSid == null, "pipe: a SID that is a path is refused");
            c.SidText = "S-1-5-21-1-2-3-1001/../x";
            T.Check(!PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now)).Ok && a.WrittenSid == null, "pipe: a SID with a slash is refused");
        }

        public static void TestChoiceKeepsTheOldChecks()
        {
            Caller c = new Caller();
            Actions a = new Actions();
            a.Deadline = Now.AddHours(6);
            string line = PipeProtocol.ChoiceRequest("later", Now.AddHours(30));
            PipeReply r = PipeHandler.ParseReply(PipeHandler.Handle(line, c, a, Now));
            T.Check(r.Ok && a.WrittenUntil.Value == a.Deadline.Value, "pipe: a snooze never goes past the deadline");
            a.Deadline = Now.AddMinutes(-1);
            a.WrittenUntil = null;
            r = PipeHandler.ParseReply(PipeHandler.Handle(PipeProtocol.ChoiceRequest("later", Now.AddHours(1)), c, a, Now));
            T.Check(!r.Ok && !a.WrittenUntil.HasValue, "pipe: nothing can be delayed after the deadline");
            a.Deadline = null;
            r = PipeHandler.ParseReply(PipeHandler.Handle(PipeProtocol.ChoiceRequest("tonight", Now.AddMinutes(-5)), c, a, Now));
            T.Check(!r.Ok, "pipe: a time in the past is refused");
            r = PipeHandler.ParseReply(PipeHandler.Handle(PipeProtocol.ChoiceRequest("tonight", Now.AddDays(300)), c, a, Now));
            T.Check(r.Ok && a.WrittenUntil.Value == Now.AddDays(PipeHandler.MaxSnoozeDays), "pipe: with no deadline a snooze is cut at a week");
        }

        public static void TestWriteFailureIsSaid()
        {
            Caller c = new Caller();
            Actions a = new Actions();
            a.WriteOk = false;
            PipeReply r = PipeHandler.ParseReply(PipeHandler.Handle("{\"op\":\"choice\",\"restart\":\"now\"}", c, a, Now));
            T.Check(r != null && !r.Ok && r.Error != null, "pipe: a choice that could not be saved says so");
        }

        public static void TestNoCallerNoAnswer()
        {
            PipeReply r = PipeHandler.ParseReply(PipeHandler.Handle("{\"op\":\"status\"}", null, new Actions(), Now));
            T.Check(r != null && !r.Ok, "pipe: without a caller there is no answer");
        }

        public static void TestReplyParsingIsStrict()
        {
            T.Check(PipeHandler.ParseReply(null) == null && PipeHandler.ParseReply("") == null, "pipe: no reply");
            T.Check(PipeHandler.ParseReply("hello") == null, "pipe: text is not a reply");
            T.Check(PipeHandler.ParseReply("{\"x\":1}") == null, "pipe: a reply has ok");
            T.Check(PipeHandler.ParseReply("{\"ok\":\"yes\"}") == null, "pipe: ok is a boolean");
            T.Check(PipeHandler.ParseReply(new string(' ', 5000) + "{\"ok\":true}") == null, "pipe: a reply over 4 KB is not read");
            T.Check(PipeHandler.ParseReply("{\"ok\":true}").Ok, "pipe: ok");
        }

        public static void TestSecurityDescriptor()
        {
            string s = PipeProtocol.Sddl;
            T.Check(s.StartsWith("D:(D;;GA;;;NU)", StringComparison.Ordinal), "pipe: the network is denied first");
            T.Check(s.Contains("(A;;GA;;;SY)") && s.Contains("(A;;GA;;;BA)"), "pipe: SYSTEM and Administrators have full access");
            T.Check(s.Contains("(A;;0x12019b;;;IU)"), "pipe: interactive users read and write");
            T.Check(!s.Contains("GW;;;IU") && !s.Contains("GA;;;IU"), "pipe: users cannot make instances of the pipe (no FILE_CREATE_PIPE_INSTANCE)");
            long mask = Convert.ToInt64(PipeProtocol.UserRights.Substring(2), 16);
            T.Equal(0L, mask & 0x4, "pipe: FILE_CREATE_PIPE_INSTANCE is not in the user rights");
            T.Equal(0x120089L, mask & 0x120089, "pipe: FILE_GENERIC_READ is");
            T.Equal(0x2L, mask & 0x2, "pipe: FILE_WRITE_DATA is");
            T.Check(!s.Contains("WD") && !s.Contains(";;;AU)") && !s.Contains(";;;BU)"), "pipe: nobody else");
            T.Equal(@"\\.\pipe\PatchVice", PipeProtocol.PipeName, "pipe: the name");
        }

        public static void TestRequestBuildersRoundTrip()
        {
            string e;
            PipeRequest r = PipeProtocol.Parse(PipeProtocol.Request("runnow"), out e);
            T.Check(r != null && r.Op == "runnow", "pipe: runnow builder");
            r = PipeProtocol.Parse(PipeProtocol.ChoiceRequest("now", null), out e);
            T.Check(r != null && r.Restart == "now", "pipe: choice builder");
        }
    }
}
