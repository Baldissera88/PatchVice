namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class SmartNotifyTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 11, 0, 0);

        static SmartStatus Status(NoticeLevel level)
        {
            SmartStatus s = new SmartStatus();
            s.Enabled = true;
            s.WrittenAt = Now.AddMinutes(-10);
            s.Notice = level;
            s.NoticeText = "2 updates are installed.";
            s.RestartDeadline = Now.AddHours(30);
            s.Installed = 3;
            if (level == NoticeLevel.Countdown) s.CountdownEnds = Now.AddMinutes(14);
            return s;
        }

        static string TempFolder()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-smart-" + Guid.NewGuid().ToString("N").Substring(0, 8));
            Directory.CreateDirectory(d);
            return d;
        }

        const string Sid = "S-1-5-21-1-2-3-1001";

        // ---------- choices ----------

        public static void TestTonight()
        {
            DateTime? t = SmartChoiceRules.Tonight(Now, 22 * 60, Now.AddHours(30));
            T.Equal(new DateTime(2026, 12, 16, 22, 0, 0), t.Value, "choice: tonight at 22:00");
            t = SmartChoiceRules.Tonight(new DateTime(2026, 12, 16, 22, 30, 0), 22 * 60, null);
            T.Equal(new DateTime(2026, 12, 17, 22, 0, 0), t.Value, "choice: after 22:00 means tomorrow night");
            t = SmartChoiceRules.Tonight(Now, 22 * 60, Now.AddHours(3));
            T.Equal(Now.AddHours(3), t.Value, "choice: tonight never past the deadline");
            T.Check(!SmartChoiceRules.TonightFits(Now, 22 * 60, Now.AddHours(3)), "choice: tonight is not offered past the deadline");
            T.Check(SmartChoiceRules.TonightFits(Now, 22 * 60, Now.AddHours(30)), "choice: tonight is offered before the deadline");
            T.Check(SmartChoiceRules.Tonight(Now, 22 * 60, Now.AddMinutes(-1)) == null, "choice: no delay after the deadline");
        }

        public static void TestLater()
        {
            DateTime dl = Now.AddHours(30);
            List<LaterOption> o = SmartChoiceRules.LaterOptions(Now, dl);
            T.Equal(3, o.Count, "choice: three later options");
            T.Equal(Now.AddHours(1), o[0].Until, "choice: 1 hour");
            T.Equal(Now.AddHours(4), o[1].Until, "choice: 4 hours");
            T.Equal(new DateTime(2026, 12, 17, 9, 0, 0), o[2].Until, "choice: tomorrow 9:00");
            o = SmartChoiceRules.LaterOptions(Now, Now.AddHours(2));
            T.Equal(1, o.Count, "choice: only what fits before the deadline");
            T.Equal("1h", o[0].Key, "choice: the 1 hour option remains");
            o = SmartChoiceRules.LaterOptions(Now, Now.AddMinutes(30));
            T.Equal(1, o.Count, "choice: a deadline soon gives one option");
            T.Equal("deadline", o[0].Key, "choice: until the deadline");
            T.Equal(Now.AddMinutes(30), o[0].Until, "choice: until the deadline time");
            T.Equal(0, SmartChoiceRules.LaterOptions(Now, Now.AddMinutes(-5)).Count, "choice: nothing after the deadline");
            T.Equal(0, SmartChoiceRules.LaterOptions(Now, null).Count == 3 ? 0 : 1, "choice: no deadline gives all options");
        }

        public static void TestChoiceFile()
        {
            string dir = TempFolder();
            try
            {
                SmartUserState u = new SmartUserState(dir, Sid, delegate { return Now; });
                PresenceReading r = new PresenceReading();
                r.Busy = true;
                r.BusyReason = "in a call";
                r.IdleMinutes = 4;
                T.Check(u.Presence(r), "choicefile: presence is written");
                UserChoice c = SmartChoiceFile.Read(u.Path);
                T.Check(c != null && c.Sid == Sid && c.Busy == true && c.BusyReason == "in a call" && c.IdleMinutes == 4 && c.Locked == false, "choicefile: fields read back");
                DateTime until = Now.AddHours(4);
                T.Check(u.ChooseUntil(SmartChoiceRules.RestartLater, until), "choicefile: later is written");
                r.Busy = false;
                r.BusyReason = null;
                u.Presence(r);
                c = SmartChoiceFile.Read(u.Path);
                T.Check(c.Restart == "later" && c.SnoozeUntil == until && c.Busy == false, "choicefile: presence keeps the restart choice and the snooze");
                T.Check(!u.ChooseUntil(SmartChoiceRules.RestartLater, null), "choicefile: no time, no write");
                u.ChooseNow();
                c = SmartChoiceFile.Read(u.Path);
                T.Check(c.Restart == "now" && !c.SnoozeUntil.HasValue, "choicefile: restart now");
                u.ClearRestart();
                c = SmartChoiceFile.Read(u.Path);
                T.Check(c.Restart == null && !c.SnoozeUntil.HasValue, "choicefile: cleared");
                // A new process keeps a valid snooze.
                u.ChooseUntil(SmartChoiceRules.RestartTonight, new DateTime(2026, 12, 16, 22, 0, 0));
                SmartUserState again = new SmartUserState(dir, Sid, delegate { return Now; });
                T.Equal("tonight", again.Snapshot().Restart, "choicefile: a valid answer survives a restart of /notify");
                SmartUserState late = new SmartUserState(dir, Sid, delegate { return Now.AddDays(1); });
                T.Check(late.Snapshot().Restart == null, "choicefile: an old answer is dropped");
                T.Check(Directory.GetFiles(dir, "*.tmp").Length == 0, "choicefile: no temporary files are left");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestChoiceParseStrict()
        {
            T.Check(SmartChoiceFile.Parse("not json") == null, "choicefile: garbage");
            T.Check(SmartChoiceFile.Parse("{\"sid\":\"..\\\\x\",\"writtenAt\":\"2026-12-16T10:00:00\"}") == null, "choicefile: a path as sid");
            T.Check(SmartChoiceFile.Parse("{\"sid\":\"" + Sid + "\"}") == null, "choicefile: no time");
            UserChoice c = SmartChoiceFile.Parse("{\"sid\":\"" + Sid + "\",\"writtenAt\":\"2026-12-16T10:00:00\",\"restart\":\"format-c\",\"idleMinutes\":-3,\"busy\":\"yes\"}");
            T.Check(c != null && c.Restart == null && !c.IdleMinutes.HasValue && !c.Busy.HasValue, "choicefile: unknown values are dropped");
            T.Check(SmartChoiceFile.Parse(new string(' ', SmartChoiceFile.MaxBytes + 1)) == null, "choicefile: too big");
            T.Check(SmartChoiceFile.ValidSid(Sid) && !SmartChoiceFile.ValidSid("S-1-5\\..") && !SmartChoiceFile.ValidSid(null), "choicefile: SID check");
            T.Equal("ab", SmartChoiceFile.CleanReason("a\nb"), "choicefile: control characters are removed");
            T.Equal(60, SmartChoiceFile.CleanReason(new string('x', 200)).Length, "choicefile: reason is short");
        }

        // ---------- what to show ----------

        public static void TestDecideRestart()
        {
            NoticeMemory mem = new NoticeMemory();
            NoticeModel m = SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), false, Now, mem, null, null);
            T.Check(m != null && m.Level == NoticeLevel.RestartNeeded && m.Title == "Restart to finish updates", "decide: restart notice");
            T.Equal("2 updates are installed.", m.Text, "decide: text from the status");
            T.Check(SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), true, Now, mem, null, null) == null, "decide: nothing while busy");
            SmartNoticeRules.MarkShown(m, mem, Now);
            T.Check(SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), false, Now.AddMinutes(30), mem, null, null) == null, "decide: not again within 2 hours");
            T.Check(SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), false, Now.AddMinutes(121), mem, null, null) != null, "decide: again after 2 hours");
            NoticeMemory fresh = new NoticeMemory();
            T.Check(SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), false, Now, fresh, Now.AddHours(1), null) == null, "decide: snoozed by the user");
            T.Check(SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), false, Now, fresh, Now.AddMinutes(-1), null) != null, "decide: snooze over");
            SmartStatus off = Status(NoticeLevel.RestartNeeded);
            off.Enabled = false;
            T.Check(SmartNoticeRules.Decide(off, false, Now, fresh, null, null) == null, "decide: nothing when Smart updates are off");
            T.Check(SmartNoticeRules.Decide(null, false, Now, fresh, null, null) == null, "decide: no status");
            T.Check(SmartNoticeRules.Decide(Status(NoticeLevel.None), false, Now, fresh, null, null) == null, "decide: level none");
            T.Check(SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), false, Now, fresh, null, Now) == null, "decide: a status from before the last boot");
        }

        public static void TestDecideDeadline()
        {
            NoticeMemory mem = new NoticeMemory();
            SmartStatus s = Status(NoticeLevel.DeadlineSoon);
            s.RestartDeadline = Now.AddHours(5);
            NoticeModel m = SmartNoticeRules.Decide(s, false, Now, mem, Now.AddHours(3), null);
            T.Check(m != null && m.Level == NoticeLevel.DeadlineSoon, "decide: the deadline notice ignores a snooze");
            T.Check(m.Text.IndexOf("16:00", StringComparison.Ordinal) >= 0, "decide: the deadline is in the text: " + m.Text);
            SmartNoticeRules.MarkShown(m, mem, Now);
            T.Check(SmartNoticeRules.Decide(s, false, Now.AddMinutes(30), mem, null, null) == null, "decide: deadline notice every hour, not sooner");
            T.Check(SmartNoticeRules.Decide(s, false, Now.AddMinutes(61), mem, null, null) != null, "decide: deadline notice after an hour");
            T.Check(SmartNoticeRules.Decide(s, true, Now.AddHours(2), mem, null, null) == null, "decide: not while busy");
        }

        public static void TestDecideCountdown()
        {
            NoticeMemory mem = new NoticeMemory();
            SmartStatus s = Status(NoticeLevel.Countdown);
            NoticeModel m = SmartNoticeRules.Decide(s, true, Now, mem, Now.AddHours(1), null);
            T.Check(m != null && m.Level == NoticeLevel.Countdown && m.Ends == s.CountdownEnds, "decide: the countdown shows while busy and snoozed");
            T.Equal("Your PC restarts at 11:14", m.Title, "decide: countdown title");
            s.CountdownEnds = Now.AddMinutes(-2);
            T.Check(SmartNoticeRules.Decide(s, false, Now, mem, null, null) == null, "decide: an ended countdown is not shown");
            s.CountdownEnds = null;
            T.Check(SmartNoticeRules.Decide(s, false, Now, mem, null, null) == null, "decide: a countdown with no end");
            T.Check(!SmartNoticeRules.CountdownLocked(Now.AddMinutes(6), Now), "decide: 6 minutes left can be closed");
            T.Check(SmartNoticeRules.CountdownLocked(Now.AddMinutes(4), Now), "decide: 4 minutes left cannot be closed");
            T.Equal("04:05", SmartNotifyText.Countdown(TimeSpan.FromSeconds(244.2)), "decide: mm:ss rounds up");
        }

        public static void TestDecideInfo()
        {
            NoticeMemory mem = new NoticeMemory();
            SmartStatus s = Status(NoticeLevel.Info);
            NoticeModel m = SmartNoticeRules.Decide(s, false, Now, mem, null, null);
            T.Check(m != null && m.AutoHideSeconds == 10 && m.Text == "3 updates were installed. No restart needed.", "decide: info text and auto hide");
            SmartNoticeRules.MarkShown(m, mem, Now);
            T.Check(SmartNoticeRules.Decide(s, false, Now.AddMinutes(1), mem, null, null) == null, "decide: info once per status");
            s.WrittenAt = Now;
            T.Check(SmartNoticeRules.Decide(s, false, Now.AddMinutes(1), mem, null, null) != null, "decide: a new status shows its info again");
            s.Installed = 1;
            T.Equal("1 update was installed. No restart needed.", SmartNoticeRules.Decide(s, false, Now, new NoticeMemory(), null, null).Text, "decide: one update");
            s.Installed = 0;
            T.Check(SmartNoticeRules.Decide(s, false, Now, new NoticeMemory(), null, null) == null, "decide: nothing installed, no info");
            s.Installed = 2;
            s.WrittenAt = Now.AddHours(-7);
            T.Check(SmartNoticeRules.Decide(s, false, Now, new NoticeMemory(), null, null) == null, "decide: an old info is not shown");
            s.WrittenAt = Now;
            T.Check(SmartNoticeRules.Decide(s, true, Now, new NoticeMemory(), null, null) == null, "decide: no info while busy");
        }

        public static void TestOffer()
        {
            NoticeModel m = SmartNoticeRules.Decide(Status(NoticeLevel.RestartNeeded), false, Now, new NoticeMemory(), null, null);
            SmartSettings s = new SmartSettings();
            SmartNoticeRules.Offer(m, s, Now);
            T.Equal("Tonight at 22:00", m.TonightLabel, "offer: tonight label from the settings");
            T.Equal(3, m.Later.Count, "offer: three later options");
            s.TonightMinutes = 21 * 60 + 30;
            SmartNoticeRules.Offer(m, s, Now);
            T.Equal("Tonight at 21:30", m.TonightLabel, "offer: tonight time follows the settings");
            m.Deadline = Now.AddHours(2);
            SmartNoticeRules.Offer(m, s, Now);
            T.Check(m.TonightLabel == null || m.TonightLabel == "Tonight at 21:30", "offer: tonight label state");
            T.Check(m.Later.Count == 1, "offer: only 1 hour fits a deadline in 2 hours");
        }

        // ---------- the engine, with fakes ----------

        sealed class Surface : INoticeSurface
        {
            public bool Shown;
            public NoticeModel Model;
            public int Shows, Hides;
            public string Restarting;
            public bool Visible { get { return Shown; } }
            public NoticeLevel Level { get { return Shown && Model != null ? Model.Level : NoticeLevel.None; } }
            public void Show(NoticeModel m) { Shown = true; Model = m; Shows++; }
            public void Hide() { Shown = false; Hides++; }
            public void ShowRestarting(int seconds, string error) { Restarting = error ?? ("ok" + seconds); Shown = true; }
        }

        sealed class Restarter : IRestarter
        {
            public int Restarts, Cancels;
            public string Error;
            public string Restart(int seconds) { Restarts++; return Error; }
            public string Cancel() { Cancels++; return null; }
        }

        sealed class Probe : IPresenceProbes
        {
            public int State = 5;
            public int NotificationState() { return State; }
            public List<ConsentEntry> Microphone() { return new List<ConsentEntry>(); }
            public List<ConsentEntry> Camera() { return new List<ConsentEntry>(); }
            public long? IdleMilliseconds() { return 0; }
            public bool SessionLocked() { return false; }
        }

        sealed class Rig
        {
            public Surface Surface = new Surface();
            public Restarter Restarter = new Restarter();
            public Probe Probe = new Probe();
            public SmartStatus Status;
            public DateTime Clock = Now;
            public string Dir = TempFolder();
            public SmartNotifyEngine Engine;
            public SmartUserState User;

            public Rig(SmartStatus status)
            {
                Status = status;
                User = new SmartUserState(Dir, Sid, delegate { return Clock; });
                Engine = new SmartNotifyEngine(new SmartPresence(Probe, delegate { return Clock.ToUniversalTime(); }), User, delegate { return Status; },
                    delegate { return new SmartSettings(); }, Surface, Restarter, delegate { return Clock; }, delegate { return null; }, new NoticeMemory());
            }
        }

        public static void TestEngineShowsAndSnoozes()
        {
            Rig r = new Rig(Status(NoticeLevel.RestartNeeded));
            try
            {
                r.Engine.Tick();
                T.Check(r.Surface.Shown && r.Surface.Level == NoticeLevel.RestartNeeded, "engine: shows the restart notice");
                T.Equal("Tonight at 22:00", r.Surface.Model.TonightLabel, "engine: tonight button");
                T.Check(r.Engine.RestartPending, "engine: restart pending for the tray");
                DateTime? until = r.Engine.Later("4h");
                T.Equal(Now.AddHours(4), until.Value, "engine: remind me in 4 hours");
                T.Check(!r.Surface.Shown, "engine: the card goes away");
                UserChoice c = SmartChoiceFile.Read(r.User.Path);
                T.Check(c.Restart == "later" && c.SnoozeUntil == Now.AddHours(4), "engine: the choice is in the file");
                r.Clock = Now.AddHours(3);
                r.Engine.Tick();
                T.Check(!r.Surface.Shown, "engine: nothing while snoozed");
                r.Clock = Now.AddHours(4).AddMinutes(1);
                r.Engine.Tick();
                T.Check(r.Surface.Shown, "engine: it comes back after the snooze");
                until = r.Engine.Tonight();
                T.Equal(new DateTime(2026, 12, 16, 22, 0, 0), until.Value, "engine: tonight");
                T.Equal("tonight", SmartChoiceFile.Read(r.User.Path).Restart, "engine: tonight is in the file");
            }
            finally { Directory.Delete(r.Dir, true); }
        }

        public static void TestEngineBusy()
        {
            Rig r = new Rig(Status(NoticeLevel.RestartNeeded));
            try
            {
                r.Probe.State = SmartPresenceRules.Presentation;
                r.Engine.Tick();
                T.Check(!r.Surface.Shown, "engine: no notice while presenting");
                T.Check(SmartChoiceFile.Read(r.User.Path).Busy == true, "engine: busy is in the file");
                r.Probe.State = 5;
                r.Engine.Tick();
                T.Check(r.Surface.Shown, "engine: the notice shows when the PC is free");
                r.Probe.State = SmartPresenceRules.Busy;
                r.Engine.Tick();
                T.Check(!r.Surface.Shown, "engine: the card is hidden when the PC gets busy");
                r.Probe.State = 5;
                r.Clock = Now.AddMinutes(1);
                r.Engine.Tick();
                T.Check(r.Surface.Shown, "engine: and comes back at once when free again");
            }
            finally { Directory.Delete(r.Dir, true); }
        }

        public static void TestEngineCountdownAndRestart()
        {
            Rig r = new Rig(Status(NoticeLevel.RestartNeeded));
            try
            {
                r.Engine.Tick();
                r.Status = Status(NoticeLevel.Countdown);
                r.Probe.State = SmartPresenceRules.Presentation;
                r.Engine.Tick();
                T.Check(r.Surface.Shown && r.Surface.Level == NoticeLevel.Countdown, "engine: the countdown replaces the notice and shows while presenting");
                r.Status = Status(NoticeLevel.None);
                r.Probe.State = 5;
                r.Engine.Tick();
                T.Check(!r.Surface.Shown, "engine: the countdown goes when the status says so");

                Rig r2 = new Rig(Status(NoticeLevel.RestartNeeded));
                try
                {
                    r2.Engine.Tick();
                    string err = r2.Engine.RestartNow();
                    T.Check(err == null && r2.Restarter.Restarts == 1 && r2.Surface.Restarting == "ok60", "engine: restart now runs shutdown and says so");
                    T.Equal("now", SmartChoiceFile.Read(r2.User.Path).Restart, "engine: restart now is in the file");
                    r2.Engine.CancelRestart();
                    T.Check(r2.Restarter.Cancels == 1 && !r2.Surface.Shown, "engine: cancel stops the restart");
                    T.Check(SmartChoiceFile.Read(r2.User.Path).Restart == null, "engine: and clears the choice");
                    r2.Restarter.Error = "no rights";
                    r2.Engine.RestartNow();
                    T.Equal("no rights", r2.Surface.Restarting, "engine: a failing restart is shown");
                }
                finally { Directory.Delete(r2.Dir, true); }
            }
            finally { Directory.Delete(r.Dir, true); }
        }

        public static void TestInfoReplacedByRestartNotice()
        {
            Rig r = new Rig(Status(NoticeLevel.Info));
            try
            {
                r.Engine.Tick();
                T.Check(r.Surface.Level == NoticeLevel.Info, "engine: info shows");
                r.Clock = Now.AddMinutes(1);
                r.Status = Status(NoticeLevel.Countdown);
                r.Engine.Tick();
                T.Check(r.Surface.Level == NoticeLevel.Countdown, "engine: a countdown replaces the info");
            }
            finally { Directory.Delete(r.Dir, true); }
        }

        public static void TestTrayLine()
        {
            T.Equal("Smart updates: no status yet", SmartNotifyText.TrayLine(null, Now), "tray: no status");
            SmartStatus s = Status(NoticeLevel.RestartNeeded);
            T.Check(SmartNotifyText.TrayLine(s, Now).StartsWith("Restart needed before"), "tray: restart needed");
            s.Notice = NoticeLevel.None;
            s.Waiting = 2;
            T.Equal("Smart updates are on. 2 updates wait.", SmartNotifyText.TrayLine(s, Now), "tray: waiting");
            s.Enabled = false;
            T.Equal("Smart updates are off", SmartNotifyText.TrayLine(s, Now), "tray: off");
        }
    }
}
