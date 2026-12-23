namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // 1.5.1: "Starting" and "Updating" on the version rows of Smart updates.
    public static class VersionStartingTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 23, 10, 0, 0);

        static SmartVersionRow Tray(SmartVersionView v)
        {
            foreach (SmartVersionRow r in SmartVersionRules.Rows(v, Now)) if (r.Name == "Tray notifier") return r;
            return null;
        }

        public static void TestStarting()
        {
            DateTime? recent = Now.AddSeconds(-60), old = Now.AddMinutes(-3);
            T.Check(SmartVersionRules.IsStarting(true, recent, old, old, Now), "service");
            T.Check(SmartVersionRules.IsStarting(true, old, recent, old, Now), "boot");
            T.Check(SmartVersionRules.IsStarting(true, null, null, recent, Now), "session");
            T.Check(!SmartVersionRules.IsStarting(false, recent, recent, recent, Now), "no running service");
            T.Check(!SmartVersionRules.IsStarting(true, old, old, old, Now), "all long ago");
            T.Check(!SmartVersionRules.IsStarting(true, null, null, null, Now), "nothing known");
            T.Check(!SmartVersionRules.IsStarting(true, Now.AddMinutes(10), null, null, Now), "a time ahead");
            SmartVersionView v = new SmartVersionView();
            v.Installed = "1.5.1";
            T.Equal("not seen running", Tray(v).Version, "as before");
            v.ServiceRunning = true;
            v.ServiceStarted = recent;
            T.Equal("Starting", Tray(v).Version, "starting");
            T.Check(!Tray(v).Warn && !string.IsNullOrEmpty(Tray(v).Detail), "a sentence, no warning");
        }

        public static void TestUpdating()
        {
            SmartVersionView v = new SmartVersionView();
            v.Installed = "1.5.1";
            v.InstalledSince = Now.AddMinutes(-5);
            v.Agent = "1.5.0";
            RunningVersion n = new RunningVersion();
            n.Version = "1.5.0";
            n.At = Now;
            v.Notifiers.Add(n);
            List<SmartVersionRow> rows = SmartVersionRules.Rows(v, Now);
            T.Check(rows[1].Updating && !rows[1].Warn && rows[2].Updating && !rows[2].Warn, "neutral");
            T.Equal("Updating: 1.5.0 is still running and is replaced at its next start.", rows[1].Detail, "agent");
            T.Equal(rows[1].Detail, rows[2].Detail, "tray");
            v.InstalledSince = Now.AddMinutes(-11);
            rows = SmartVersionRules.Rows(v, Now);
            T.Check(!rows[1].Updating && rows[1].Warn && rows[2].Warn, "the warning after 10 minutes");
            T.Check(!SmartVersionRules.IsUpdating("1.5.1", "1.6.0", Now, Now), "a newer part is not updating");
            T.Check(!SmartVersionRules.IsUpdating("1.5.1", "1.5.1", Now, Now), "same");
            T.Check(!SmartVersionRules.IsUpdating("1.5.1", "1.5.0", null, Now), "install time not known");
        }

        public static void TestInstallTime()
        {
            string[] pf = { @"C:\Program Files" };
            DateTime built = Now.AddDays(-3), folder = Now.AddMinutes(-2);
            T.Equal((DateTime?)folder, SmartVersionRules.InstallTime(built, built, folder, @"C:\Program Files\PatchVice\PatchVice.exe", pf, Now), "the folder of an installed file");
            T.Equal((DateTime?)built, SmartVersionRules.InstallTime(built, built, folder, @"C:\Users\x\Downloads\PatchVice.exe", pf, Now), "not another folder");
            T.Equal((DateTime?)built, SmartVersionRules.InstallTime(built, Now.AddDays(2), null, @"C:\Program FilesX\PatchVice.exe", pf, Now), "a time ahead is left out");
        }

        public static void TestServiceStartFromLog()
        {
            string log = InstallLog.Format("PatchVice Service 1.5.0 started. Daily run 11:20.", 1, new DateTime(2026, 12, 22, 8, 0, 0), TimeSpan.FromHours(1), 4) + "\r\n"
                + InstallLog.Format("PatchVice Service 1.5.1 started. Daily run 11:20.", 1, new DateTime(2026, 12, 23, 9, 59, 30), TimeSpan.FromHours(1), 4) + "\r\n"
                + InstallLog.Format("Started the agent (Startup).", 1, Now, TimeSpan.FromHours(1), 4) + "\r\n";
            T.Equal((DateTime?)new DateTime(2026, 12, 23, 9, 59, 30), SmartStartFacts.LastServiceStart(log), "the last start");
            T.Check(SmartStartFacts.LastServiceStart("junk") == null && SmartStartFacts.LastServiceStart(null) == null, "none");
        }

        public static void TestFactsOnlyWithARunningService()
        {
            Func<int> pid = SmartStartFacts.ServicePid, up = SmartStartFacts.Uptime;
            Func<string> log = SmartStartFacts.ServiceLog;
            Func<DateTime?> session = SmartStartFacts.SessionStart;
            try
            {
                SmartStartFacts.ServicePid = delegate { return 0; };
                SmartStartFacts.Uptime = delegate { return 30000; };
                SmartStartFacts.ServiceLog = delegate { return null; };
                SmartStartFacts.SessionStart = delegate { throw new InvalidOperationException(); };
                SmartVersionView v = new SmartVersionView();
                SmartStartFacts.Fill(v, Now);
                T.Check(!v.ServiceRunning && !v.Booted.HasValue, "no service");
                SmartStartFacts.ServicePid = delegate { return 42; };
                SmartStartFacts.Fill(v, Now);
                T.Equal((DateTime?)Now.AddSeconds(-30), v.Booted, "boot time");
                T.Check(v.ServiceRunning && !v.SessionStarted.HasValue, "an unreadable fact stays unknown");
                SmartStartFacts.Uptime = delegate { return -5; };
                v = new SmartVersionView();
                SmartStartFacts.Fill(v, Now);
                T.Check(!v.Booted.HasValue, "a counter that turned over says nothing");
            }
            finally
            {
                SmartStartFacts.ServicePid = pid;
                SmartStartFacts.Uptime = up;
                SmartStartFacts.ServiceLog = log;
                SmartStartFacts.SessionStart = session;
            }
        }
    }
}
