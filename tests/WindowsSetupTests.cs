namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class WindowsSetupTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 25, 12, 0, 0, DateTimeKind.Utc);

        sealed class Reg : IProvisionSystem
        {
            public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, string[]> Subs = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public bool IsAdmin { get { return true; } }
            public string ProgramData { get { return ""; } }
            public DateTime Now { get { return DateTime.Now; } }
            public DateTime? LastBoot { get { return null; } }
            public bool? RebootPending { get { return null; } }
            public bool DirectoryExists(string p) { return false; }
            public bool FileExists(string p) { return false; }
            public object HklmValue(string k, string n) { object v; return Values.TryGetValue(k + "|" + n, out v) ? v : null; }
            public bool HklmKeyExists(string k) { return Keys.Contains(k); }
            public string[] HklmSubKeys(string k) { string[] v; return Subs.TryGetValue(k, out v) ? v : new string[0]; }
            public void WriteRecord(Dictionary<string, object> v) { }
            public void CopyFile(string a, string b) { }
        }

        const string First = @"SOFTWARE\Microsoft\Enrollments\{11111111-2222-3333-4444-555555555555}\FirstSync";
        const string Sid = "S-1-12-1-1111111111-2222222222-3333333333-4444444444";

        static SetupFacts Facts(bool? oobeDone, bool realUser)
        {
            SetupFacts f = new SetupFacts();
            f.NowUtc = Now;
            f.OobeDone = oobeDone;
            f.RealUser = realUser;
            return f;
        }

        static string Why(SetupFacts f)
        {
            DateTime? since;
            return WindowsSetup.Reason(f, out since);
        }

        static Reg Enrolled(object device, object user)
        {
            Reg r = new Reg();
            r.Subs[ProvisionContext.EnrollmentsKey] = new string[] { "Status", "{11111111-2222-3333-4444-555555555555}" };
            r.Keys.Add(First);
            r.Subs[First] = new string[] { "S-0-0-00-0000000000-0000000000-000000000-000", Sid };
            if (device != null) r.Values[First + "|IsSyncDone"] = device;
            if (user != null) r.Values[First + "\\" + Sid + "|IsSyncDone"] = user;
            return r;
        }

        static SetupFacts Read(Reg r)
        {
            SetupFacts f = Facts(true, true);
            WindowsSetup.ReadPhases(r, f);
            return f;
        }

        public static void TestAPcInUseIsNotHeld()
        {
            T.Equal(null, Why(Facts(true, true)), "setup: a PC in use");
            T.Equal(null, Why(Facts(true, false)), "setup: a PC in use with nobody signed in");
            T.Equal(null, Why(Facts(null, false)), "setup: Windows did not say, and there is no trace");
            T.Equal(null, Why(null), "setup: no facts");
            SetupFacts f = Read(Enrolled(1, 1));
            T.Check(!f.DevicePhase && !f.AccountPhase, "setup: both phases are done");
            T.Equal(null, Why(Read(new Reg())), "setup: a PC without Intune");
            // The flag in the registry can stay behind; the function of Windows wins.
            f = Facts(true, false); f.OobeFlag = true;
            T.Equal(null, Why(f), "setup: OOBEInProgress is not believed when Windows says it is done");
        }

        public static void TestTheDevicePhaseHoldsWithoutAnEnd()
        {
            DateTime? since;
            SetupFacts f = Facts(false, false);
            f.SinceUtc = Now.AddDays(-30);
            T.Equal("Windows is being set up", WindowsSetup.Reason(f, out since), "setup: a PC that lay in stock for a month after pre-provisioning still waits");
            f = Facts(null, false); f.OobeFlag = true;
            T.Check(Why(f) != null, "setup: the flag counts when the function gives nothing");
            f = Facts(true, true); f.TaskSequence = true; f.SinceUtc = Now.AddDays(-2);
            T.Equal("a task sequence runs", Why(f), "setup: a task sequence always holds");
            f = Facts(null, false); f.SetupFlag = true;
            T.Equal("Windows setup runs", Why(f), "setup: Windows setup");
        }

        public static void TestTheAccountPhaseHolds()
        {
            SetupFacts f = Read(Enrolled(1, 0));
            T.Check(f.AccountPhase && !f.DevicePhase, "setup: the account phase is read from the key of the user");
            DateTime? since;
            T.Check(WindowsSetup.Reason(f, out since).Contains("account setup"), "setup: the account phase holds");
            T.Equal(Now, since.Value, "setup: and is remembered from now");
            Reg r = Enrolled(1, 0);
            r.Values[First + "|SkipUserStatusPage"] = -1;
            T.Check(!Read(r).AccountPhase, "setup: a phase that the policy skips is not waited for");
            r = Enrolled(0, null);
            T.Check(Read(r).DevicePhase, "setup: the device phase");
            r.Values[First + "|SkipDeviceStatusPage"] = -1;
            T.Check(!Read(r).DevicePhase, "setup: a skipped device phase");
            r = new Reg();
            r.Keys.Add(ProvisionContext.EspSetupKey);
            T.Check(Read(r).DevicePhase, "setup: tracking that is not completed");
            r.Values[ProvisionContext.EspSetupKey + "|HasProvisioningCompleted"] = "true";
            T.Check(!Read(r).DevicePhase, "setup: tracking that is completed");
        }

        // A trace that stays for ever must not keep a PC without updates for ever.
        public static void TestAStaleTraceEnds()
        {
            DateTime? since;
            SetupFacts f = Read(Enrolled(1, 0));
            f.SinceUtc = Now.AddHours(-7);
            T.Check(WindowsSetup.Reason(f, out since) != null && since == f.SinceUtc, "setup: 7 hours still holds, from the first time");
            f.SinceUtc = Now.AddHours(-8);
            T.Check(WindowsSetup.Reason(f, out since) == null, "setup: 8 hours is the end");
            T.Equal(f.SinceUtc.Value, since.Value, "setup: and it stays ended");
            f = Facts(false, true);
            f.SinceUtc = Now.AddHours(-9);
            T.Equal(null, Why(f), "setup: a wrong 'not done' of Windows does not hold a PC that a person uses");
            f = Read(Enrolled(1, 0));
            f.SinceUtc = Now.AddYears(3);
            T.Check(WindowsSetup.Reason(f, out since) != null && since == Now, "setup: a time from a wrong clock is replaced");
            WindowsSetup.Reason(Facts(true, true), out since);
            T.Check(!since.HasValue, "setup: forgotten when nothing is left");
        }

        public static void TestTheSetupAccountIsNobody()
        {
            T.Check(WindowsSetup.IsSetupAccount("defaultuser0") && WindowsSetup.IsSetupAccount(@"PC-0123\defaultuser100000"), "setup: defaultuser0");
            T.Check(!WindowsSetup.IsSetupAccount("defaultuser") && !WindowsSetup.IsSetupAccount(@"CONTOSO\anna") && !WindowsSetup.IsSetupAccount("defaultusers1a") && !WindowsSetup.IsSetupAccount(null), "setup: others are people");
            T.Check(!WindowsSetup.AnyRealUser(new string[] { "S-1" }, delegate { return @"X\defaultuser0"; }), "setup: only the setup account");
            T.Check(WindowsSetup.AnyRealUser(new string[] { "S-1" }, delegate { throw new Exception("no name"); }), "setup: an account without a name is a person");
            T.Check(!WindowsSetup.AnyRealUser(new string[0], null), "setup: nobody");
        }

        // The agent stops before it reads a setting, a feed or the PC.
        public static void TestTheAgentDoesNothingDuringSetup()
        {
            SmartAgentDeps d = new SmartAgentDeps();
            List<string> log = new List<string>();
            d.Log = log.Add;
            d.WindowsSetup = delegate { return "Windows is being set up"; };
            // Everything else is null: any use of it would throw.
            T.Equal(SmartAgent.ExitOk, SmartAgent.RunCycle(d), "agent: waits during setup");
            T.Check(log.Count == 1 && log[0].StartsWith("Smart updates wait: Windows is being set up."), "agent: says why");
        }

        public static void TestTheRealAgentAndServiceLook()
        {
            T.Check(SmartAgentReal.Deps(delegate { }).WindowsSetup != null, "agent: the real one looks at Windows setup");
            string dir = AppDomain.CurrentDomain.BaseDirectory;
            while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir, "PatchVice.wxs"))) dir = System.IO.Path.GetDirectoryName(dir);
            if (dir == null) dir = System.IO.Directory.GetCurrentDirectory();
            T.Check(System.IO.File.ReadAllText(System.IO.Path.Combine(System.IO.Path.Combine(dir, "src-svc"), "SvcHost.cs")).Contains("d.WindowsSetup = PatchVice.WindowsSetup.ReasonHere;"), "service: the real one looks at Windows setup");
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
            public bool StartTray(int id, string exe) { return true; }
        }

        public static void TestTheServiceWaitsAndThenLetsThePcSettle()
        {
            DateTime now = new DateTime(2026, 12, 25, 12, 0, 0);
            string why = "Windows is being set up";
            Agent a = new Agent();
            List<string> log = new List<string>();
            SvcWorkerDeps d = new SvcWorkerDeps();
            d.Now = delegate { return now; };
            d.SmartEnabled = delegate { return true; };
            d.TrayWanted = delegate { return false; };
            d.WindowsSetup = delegate { return why; };
            d.Agent = a;
            d.Sessions = new NoSessions();
            d.TrayExe = @"C:\Program Files\PatchVice\PatchVice.exe";
            d.ProgramFiles = new string[] { @"C:\Program Files" };
            d.Log = log.Add;
            d.Random = new Random(3);
            SvcWorker w = new SvcWorker(d);
            for (int i = 0; i < 60; i++) { now = now.AddMinutes(3); w.Step(); }
            T.Equal(0, a.Starts, "service: three hours of setup, no agent");
            T.Equal(1, log.FindAll(delegate (string s) { return s.StartsWith("Smart updates wait"); }).Count, "service: said once");
            w.AskRunNow();
            now = now.AddMinutes(1); w.Step();
            T.Equal(0, a.Starts, "service: Run now waits too");
            why = null;
            now = now.AddMinutes(1); w.Step();
            now = now.AddMinutes(8); w.Step();
            T.Equal(0, a.Starts, "service: the desktop settles first");
            now = now.AddMinutes(3); w.Step();
            T.Equal(1, a.Starts, "service: then the agent runs");
            now = now.AddMinutes(1); w.Step();
            T.Equal(1, a.Starts, "service: once, for everything that was due");
        }
    }
}
