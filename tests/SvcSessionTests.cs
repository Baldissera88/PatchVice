namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // The tray starter and watchdog: which sessions, when, how often. A fake session API stands for Windows.
    public static class SvcSessionTests
    {
        sealed class FakeApi : ISvcSessionApi
        {
            public List<SvcSession> Sess = new List<SvcSession>();
            public List<SvcProc> Procs = new List<SvcProc>();
            public List<int> Started = new List<int>();
            public bool StartOk = true;
            public List<SvcSession> Sessions() { return Sess; }
            public List<SvcProc> Processes() { return Procs; }
            public bool StartTray(int id, string exe) { Started.Add(id); return StartOk; }
        }

        const string Exe = @"C:\Program Files\PatchVice\PatchVice.exe";
        static readonly DateTime T0 = new DateTime(2026, 12, 18, 9, 0, 0);

        static SvcSession S(int id, int state) { SvcSession s = new SvcSession(); s.Id = id; s.State = state; return s; }

        static SvcProc P(int session, string name, string path) { SvcProc p = new SvcProc(); p.SessionId = session; p.Pid = 100 + session; p.Name = name; p.Path = path; return p; }

        static SvcTrayWatch Watch(FakeApi api, bool multi, Func<bool> wanted)
        {
            return new SvcTrayWatch(api, Exe, multi, wanted, delegate (string e) { return true; }, null);
        }

        public static void TestCandidatesSkipZeroAndDisconnected()
        {
            List<int> c = SvcTrayRules.Candidates(new SvcSession[] { S(0, 0), S(1, 0), S(2, 4), S(3, 1), S(4, 0), S(4, 0), S(65536, 6) });
            T.Equal("1,4", string.Join(",", c.ConvertAll(delegate (int i) { return i.ToString(); }).ToArray()), "tray: only active user sessions");
        }

        public static void TestMultiSessionHosts()
        {
            T.Check(!SvcTrayRules.IsMultiSession(1, "Professional"), "tray: a PC is not multi-session");
            T.Check(!SvcTrayRules.IsMultiSession(1, "Enterprise"), "tray: Enterprise is not multi-session");
            T.Check(SvcTrayRules.IsMultiSession(3, "ServerStandard"), "tray: a server is");
            T.Check(SvcTrayRules.IsMultiSession(2, null), "tray: a domain controller is");
            T.Check(SvcTrayRules.IsMultiSession(1, "ServerRdsh"), "tray: Windows multi-session (ServerRdsh) is");
            T.Check(SvcTrayRules.IsMultiSession(1, "Enterprise Multi-Session"), "tray: a Multi-Session edition is");
        }

        public static void TestTrayProcessMatching()
        {
            string dir = @"C:\Program Files\PatchVice";
            T.Check(SvcTrayRules.IsTray(P(1, "PatchVice-notify-1.2.9.exe", @"C:\Users\a\AppData\Local\PatchVice\Run\PatchVice-notify-1.2.9.exe"), dir), "tray: the notifier copy of the user");
            T.Check(SvcTrayRules.IsTray(P(1, "PatchVice-notify-1.2.9.exe", null), dir), "tray: the notifier copy, path not readable");
            T.Check(!SvcTrayRules.IsTray(P(1, "PatchVice-notify-1.2.9.exe", @"C:\Temp\Evil\PatchVice-notify-1.2.9.exe"), dir), "tray: a notifier name in a strange folder is not the tray");
            T.Check(SvcTrayRules.IsTray(P(1, "PatchVice.exe", Exe), dir), "tray: the installed exe (it hands over, or runs in place)");
            T.Check(!SvcTrayRules.IsTray(P(1, "PatchVice.exe", @"C:\Users\a\Downloads\PatchVice.exe"), dir), "tray: another PatchVice.exe is not it");
            T.Check(!SvcTrayRules.IsTray(P(1, "PatchVice.exe", null), dir), "tray: PatchVice.exe with an unknown path is not it");
            T.Check(!SvcTrayRules.IsTray(P(1, "PatchVice-app-1.2.9.exe", @"C:\Users\a\AppData\Local\PatchVice\Run\PatchVice-app-1.2.9.exe"), dir), "tray: the app window is not the tray");
            T.Check(!SvcTrayRules.IsTray(P(1, "PatchVice-agent-1.2.9.exe", null), dir), "tray: the agent is not the tray");
            List<SvcProc> l = new List<SvcProc>();
            l.Add(P(2, "PatchVice-notify-1.2.9.exe", null));
            T.Check(SvcTrayRules.HasTray(l, 2, dir) && !SvcTrayRules.HasTray(l, 1, dir), "tray: found per session");
        }

        public static void TestRestartsThreePerHour()
        {
            List<DateTime> l = new List<DateTime>();
            T.Check(SvcTrayRules.RestartAllowed(l, T0), "tray: the first restart is allowed");
            l.Add(T0.AddMinutes(-50)); l.Add(T0.AddMinutes(-30)); l.Add(T0.AddMinutes(-10));
            T.Check(!SvcTrayRules.RestartAllowed(l, T0), "tray: the fourth in an hour is not");
            T.Check(SvcTrayRules.RestartAllowed(l, T0.AddMinutes(11)), "tray: allowed again when the oldest is over an hour old");
        }

        public static void TestSafeExe()
        {
            string[] pf = { @"C:\Program Files", @"C:\Program Files (x86)" };
            T.Check(SvcTrayRules.IsSafeExe(Exe, pf), "tray: Program Files is safe");
            T.Check(!SvcTrayRules.IsSafeExe(@"C:\Users\a\PatchVice.exe", pf), "tray: a user folder is not");
            T.Check(!SvcTrayRules.IsSafeExe(@"C:\Program Files\..\Users\a\x.exe", pf), "tray: a path with .. is not");
            T.Check(!SvcTrayRules.IsSafeExe(@"C:\Program Files Evil\x.exe", pf), "tray: a folder that only starts like Program Files is not");
            T.Check(!SvcTrayRules.IsSafeExe(null, pf), "tray: no path is not");
        }

        public static void TestLogonStartsAfterTenSeconds()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            SvcTrayWatch w = Watch(api, true, null);
            w.OnSessionChange(SvcTrayRules.ReasonLogon, 2, T0);
            T.Equal(0, w.Tick(T0.AddSeconds(5)), "tray: not before 10 seconds");
            T.Equal(1, w.Tick(T0.AddSeconds(10)), "tray: 10 seconds after the logon");
            T.Equal("2", string.Join(",", api.Started.ConvertAll(delegate (int i) { return i.ToString(); }).ToArray()), "tray: started in that session");
            T.Equal(0, w.Tick(T0.AddSeconds(12)), "tray: only once");
        }

        public static void TestLogonSkipsSession0AndDisconnectedAndExisting()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(0, 0)); api.Sess.Add(S(2, 4)); api.Sess.Add(S(3, 0));
            api.Procs.Add(P(3, "PatchVice-notify-1.2.9.exe", null));
            SvcTrayWatch w = Watch(api, true, null);
            w.OnSessionChange(SvcTrayRules.ReasonLogon, 0, T0);
            w.OnSessionChange(SvcTrayRules.ReasonLogon, 2, T0);
            w.OnSessionChange(SvcTrayRules.ReasonLogon, 3, T0);
            T.Equal(0, w.Tick(T0.AddSeconds(11)), "tray: nothing for session 0, a disconnected one, or one that has a tray");
        }

        public static void TestUnlockStartsOnAPcNotOnAServer()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            SvcTrayWatch pc = Watch(api, false, null);
            pc.OnSessionChange(SvcTrayRules.ReasonUnlock, 2, T0);
            T.Equal(1, pc.Tick(T0.AddSeconds(10)), "tray: unlock starts the tray on a PC");
            api.Started.Clear();
            SvcTrayWatch host = Watch(api, true, null);
            host.OnSessionChange(SvcTrayRules.ReasonUnlock, 2, T0);
            T.Equal(0, host.Tick(T0.AddSeconds(10)), "tray: unlock does nothing on a multi-session host");
            T.Equal(0, host.Tick(T0.AddMinutes(5)), "tray: no watchdog on a multi-session host");
        }

        public static void TestWatchdogEveryMinute()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0)); api.Sess.Add(S(3, 0));
            api.Procs.Add(P(3, "PatchVice-notify-1.2.9.exe", null));
            SvcTrayWatch w = Watch(api, false, null);
            T.Equal(1, w.Tick(T0), "tray: the watchdog starts the tray in the session that has none");
            T.Equal(0, w.Tick(T0.AddSeconds(30)), "tray: not again within a minute");
            T.Equal(1, w.Tick(T0.AddSeconds(61)), "tray: after a minute it looks again");
        }

        public static void TestWatchdogStopsAfterThreeAnHour()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            SvcTrayWatch w = Watch(api, false, null);
            int total = 0;
            for (int i = 0; i < 6; i++) total += w.Tick(T0.AddMinutes(i * 2));
            T.Equal(3, total, "tray: at most 3 restarts per session per hour");
            T.Equal(1, w.Tick(T0.AddMinutes(62)), "tray: again when the hour has passed");
        }

        public static void TestUnlockedTrayThatTheUserEndedStaysGone()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            bool locked = false;
            SvcTrayWatch w = Watch(api, false, null);
            w.Locked = delegate { return locked; };
            T.Equal(1, w.Tick(T0), "tray unlocked: a session that never had a tray gets one");
            // The user chose Exit for this session: the tray is gone.
            T.Equal(0, w.Tick(T0.AddMinutes(2)), "tray unlocked: Exit for this session is kept");
            w.OnSessionChange(SvcTrayRules.ReasonUnlock, 2, T0.AddMinutes(3));
            T.Equal(1, w.Tick(T0.AddMinutes(3).AddSeconds(10)), "tray unlocked: the next unlock starts it again");
            locked = true;
            T.Equal(1, w.Tick(T0.AddMinutes(6)), "tray locked: the watchdog brings it back");
        }

        public static void TestNoStartDuringLogoff()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            SvcTrayWatch w = Watch(api, false, null);
            w.OnSessionChange(SvcTrayRules.ReasonLogon, 2, T0);
            w.OnSessionChange(SvcTrayRules.ReasonLogoff, 2, T0.AddSeconds(2));
            T.Equal(0, w.Tick(T0.AddSeconds(11)), "tray: a logoff cancels the pending start");
            T.Equal(0, w.Tick(T0.AddMinutes(2)), "tray: no watchdog start for a session that is logging off");
            w.OnSessionChange(SvcTrayRules.ReasonLogon, 2, T0.AddMinutes(3));
            T.Equal(1, w.Tick(T0.AddMinutes(3).AddSeconds(10)), "tray: a new logon starts it again");
        }

        public static void TestOnlyWhenWanted()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            bool want = false;
            SvcTrayWatch w = Watch(api, false, delegate { return want; });
            w.OnSessionChange(SvcTrayRules.ReasonLogon, 2, T0);
            T.Equal(0, w.Tick(T0.AddSeconds(20)), "tray: nothing when Smart updates are off and no policy wants it");
            want = true;
            T.Equal(1, w.Tick(T0.AddMinutes(2)), "tray: starts when wanted");
        }

        public static void TestSeedAtServiceStart()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(0, 0)); api.Sess.Add(S(5, 0));
            SvcTrayWatch w = Watch(api, true, null);
            w.Seed(T0);
            T.Equal(1, w.Tick(T0.AddSeconds(10)), "tray: users who are signed in when the service starts get the tray (also on a host)");
        }

        public static void TestUnsafeExeIsNotStarted()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            SvcTrayWatch w = new SvcTrayWatch(api, @"C:\Users\x\PatchVice.exe", false, null, delegate (string e) { return false; }, null);
            T.Equal(0, w.Tick(T0), "tray: an exe outside Program Files is never started");
            T.Equal(0, api.Started.Count, "tray: nothing was started");
        }

        public static void TestFailedStartIsNotCounted()
        {
            FakeApi api = new FakeApi();
            api.Sess.Add(S(2, 0));
            api.StartOk = false;
            SvcTrayWatch w = Watch(api, false, null);
            T.Equal(0, w.Tick(T0), "tray: a start that failed is not counted as started");
        }
    }
}
