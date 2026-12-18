namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class SmartSignalsTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 12, 0, 0);

        static UserChoice Choice(string sid, int minutesAgo, bool? busy, bool? locked, int? idle)
        {
            UserChoice c = new UserChoice();
            c.Sid = sid; c.WrittenAt = Now.AddMinutes(-minutesAgo); c.Busy = busy; c.Locked = locked; c.IdleMinutes = idle;
            return c;
        }

        public static void TestMicAndCameraInUse()
        {
            T.Check(SmartSignalRules.InUse(132000000000000000L, 0), "start set, stop 0: in use");
            T.Check(!SmartSignalRules.InUse(132000000000000000L, 132000000100000000L), "stopped: not in use");
            T.Check(!SmartSignalRules.InUse(0, 0), "never used: not in use");
        }

        public static void TestChoiceFreshness()
        {
            T.Check(SmartSignalRules.IsFresh(Now.AddMinutes(-9), Now), "9 minutes old is fresh");
            T.Check(!SmartSignalRules.IsFresh(Now.AddMinutes(-11), Now), "11 minutes old is stale");
            T.Check(!SmartSignalRules.IsFresh(Now.AddMinutes(30), Now), "a file from the future is not fresh");
        }

        public static void TestMetered()
        {
            T.Equal(null, SmartSignalRules.IsMetered(0), "unknown cost");
            T.Equal(false, SmartSignalRules.IsMetered(1), "unrestricted");
            T.Equal(true, SmartSignalRules.IsMetered(2), "fixed");
            T.Equal(true, SmartSignalRules.IsMetered(4), "variable");
            T.Equal(true, SmartSignalRules.IsMetered(0x40000), "roaming");
            T.Equal(true, SmartSignalRules.IsMetered(0x10000 | 4), "over the data limit");
        }

        public static void TestPendingSources()
        {
            T.Check(!SmartSignalRules.WindowsPending(new PendingSources()), "nothing pending");
            T.Check(!SmartSignalRules.WindowsPending(null), "null is not pending");
            PendingSources own = new PendingSources();
            own.OwnMarker = true;
            T.Check(!SmartSignalRules.WindowsPending(own), "PatchVice's own marker is not Windows' restart");
            PendingSources p = new PendingSources(); p.Cbs = true;
            T.Check(SmartSignalRules.WindowsPending(p), "CBS");
            p = new PendingSources(); p.WindowsUpdate = true;
            T.Check(SmartSignalRules.WindowsPending(p), "Windows Update");
            p = new PendingSources(); p.Orchestrator = true;
            T.Check(SmartSignalRules.WindowsPending(p), "Orchestrator");
            p = new PendingSources(); p.FileRenames = new string[] { "\\??\\C:\\x", "\\??\\C:\\y" };
            T.Check(SmartSignalRules.WindowsPending(p), "pending file renames");
            p = new PendingSources(); p.FileRenames = new string[] { "\\??\\C:\\x", "" };
            T.Check(!SmartSignalRules.WindowsPending(p), "a pending delete alone is not a restart");
            p = new PendingSources(); p.FileRenames = new string[0];
            T.Check(!SmartSignalRules.WindowsPending(p), "empty renames");
            p = new PendingSources(); p.ConfigMgr = true;
            T.Check(SmartSignalRules.WindowsPending(p), "ConfigMgr client");
            p = new PendingSources(); p.ConfigMgr = null;
            T.Check(!SmartSignalRules.WindowsPending(p), "no ConfigMgr client is ignored");
        }

        public static void TestUsersFromChoices()
        {
            string a = "S-1-5-21-1-2-3-1001";
            List<string> sids = new List<string> { a };
            Dictionary<string, UserChoice> ch = new Dictionary<string, UserChoice>();
            SmartSignals s = new SmartSignals();

            SmartSignalRules.ApplyUsers(s, new List<string>(), ch, false, Now);
            T.Check(!s.UserSignedIn && s.UserBusy == null, "nobody signed in");

            SmartSignalRules.ApplyUsers(s, sids, ch, false, Now);
            T.Check(s.UserSignedIn && s.UserBusy == null, "signed in, no notifier: busy not known");

            ch[a] = Choice(a, 3, false, false, 20);
            SmartSignalRules.ApplyUsers(s, sids, ch, false, Now);
            T.Equal(false, s.UserBusy, "fresh not busy");
            T.Equal(false, s.SessionLocked, "unlocked");
            T.Equal(20, s.IdleMinutes, "idle");

            ch[a] = Choice(a, 15, true, true, 99);
            SmartSignalRules.ApplyUsers(s, sids, ch, false, Now);
            T.Check(s.UserBusy == null && s.IdleMinutes == null && s.SessionLocked == null, "stale file says nothing");

            ch[a] = Choice(a, 1, true, null, null);
            ch[a].BusyReason = "presenting";
            SmartSignalRules.ApplyUsers(s, sids, ch, false, Now);
            T.Equal(true, s.UserBusy, "busy");
            T.Equal("presenting", s.UserBusyReason, "reason");

            ch[a] = Choice(a, 1, false, true, 30);
            SmartSignalRules.ApplyUsers(s, sids, ch, true, Now);
            T.Equal(true, s.UserBusy, "a call from the registry wins over a notifier that says free");
            T.Equal("in a call", s.UserBusyReason, "call reason");
            T.Equal(true, s.SessionLocked, "locked");
        }

        public static void TestTwoUsersNeedBothAnswers()
        {
            string a = "S-1-5-21-1-2-3-1001", b = "S-1-5-21-1-2-3-1002";
            Dictionary<string, UserChoice> ch = new Dictionary<string, UserChoice>();
            ch[a] = Choice(a, 1, false, true, 40);
            SmartSignals s = new SmartSignals();
            SmartSignalRules.ApplyUsers(s, new List<string> { a, b }, ch, false, Now);
            T.Check(s.UserBusy == null && s.SessionLocked == null && s.IdleMinutes == null, "the second user has not answered");
            ch[b] = Choice(b, 1, false, true, 10);
            SmartSignalRules.ApplyUsers(s, new List<string> { a, b }, ch, false, Now);
            T.Equal(false, s.UserBusy, "both free");
            T.Equal(true, s.SessionLocked, "both locked");
            T.Equal(10, s.IdleMinutes, "the least idle");
        }

        public static void TestReasonIsCleaned()
        {
            T.Equal("ab", SmartSignalRules.CleanReason("a\u0001b"), "control characters dropped");
            T.Equal(null, SmartSignalRules.CleanReason("   "), "blank");
            T.Equal(60, SmartSignalRules.CleanReason(new string('x', 200)).Length, "cut to 60");
        }

        public static void TestSidsAndChoicePaths()
        {
            T.Check(SmartPaths.IsSid("S-1-5-21-1-2-3-1001"), "a SID");
            T.Check(!SmartPaths.IsSid("..\\evil"), "a path is not a SID");
            T.Check(!SmartPaths.IsSid("S-1-5-21-1\\..\\x"), "a SID with a path in it");
            T.Equal(null, SmartPaths.ChoiceFileIn("/x/Users", "../x"), "no file for a bad SID");
            T.Check(SmartPaths.ChoiceFileIn("/x/Users", "S-1-5-21-1-2-3-1001").EndsWith("S-1-5-21-1-2-3-1001.json"), "file name");
        }

        public static void TestProblemDeviceRules()
        {
            T.Check(SmartDevices.CountsAsProblem(10), "code 10");
            T.Check(!SmartDevices.CountsAsProblem(22), "disabled by the user");
            T.Check(!SmartDevices.CountsAsProblem(45), "not connected");
            T.Check(!SmartDevices.CountsAsProblem(0), "no problem");
            ProblemDevice p = SmartDevices.Make("PCI\\X", null, 43, new string[] { " pci\\ven_8086 ", "" });
            T.Equal("PCI\\X", p.Name, "name falls back to the id");
            T.Equal(1, p.HardwareIds.Count, "empty ids dropped");
            T.Equal("PCI\\VEN_8086", p.HardwareIds[0], "ids upper case");
        }

        public static void TestStatusValues()
        {
            SmartStatus s = new SmartStatus();
            s.Enabled = true; s.Ring = Ring.Early; s.Waiting = 4; s.Installed = 2; s.Held = 1; s.Summary = "ok"; s.LastError = "x";
            SmartState st = new SmartState();
            st.RestartPendingSince = Now; st.RestartDeadline = Now.AddHours(48);
            HealthFinding h = new HealthFinding(); h.Text = "Wi-Fi stopped working";
            // Only a finding of the last 7 days whose update is still held counts.
            h.CheckedAt = Now.AddDays(-1);
            h.Update = new TouchedUpdate(); h.Update.Vendor = Vendor.Dell; h.Update.Id = "w1";
            st.Health.Add(h);
            st.LocalHolds.Add("Dell:w1");
            Dictionary<string, object> v = SmartStatusWriter.Values(s, st, Now, RestartSchedule.Monthly);
            T.Equal("Early", v["Ring"], "ring");
            T.Equal("Monthly", v["Schedule"], "schedule");
            T.Equal(1, v["Enabled"], "enabled");
            T.Equal(4, v["Waiting"], "waiting");
            T.Equal(2, v["Installed"], "installed");
            T.Equal(1, v["Held"], "held");
            T.Equal(1, v["RestartPending"], "restart pending");
            T.Equal("2026-12-18T12:00:00", v["RestartDeadline"], "deadline iso");
            T.Equal(1, v["HealthProblems"], "problems");
            T.Equal("Wi-Fi stopped working", v["LastHealthText"], "health text");
            T.Equal("2026-12-16T12:00:00", v["LastRun"], "last run");
            T.Equal("x", v["LastError"], "error");
            st.RestartPendingSince = null;
            v = SmartStatusWriter.Values(s, st, Now, RestartSchedule.Weekly);
            T.Equal(0, v["RestartPending"], "none pending");
            T.Equal("", v["RestartDeadline"], "no deadline");
            T.Check(SmartStatusWriter.Describe(s, RestartSchedule.Weekly).Contains("ring Early"), "describe");
            T.Check(SmartStatusWriter.Describe(null, RestartSchedule.Weekly).Contains("No Smart updates status"), "describe none");
        }
    }
}
