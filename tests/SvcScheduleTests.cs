namespace PatchVice.Tests
{
    using System;

    // The scheduler of the service: the triggers of the old scheduled task, as pure decisions.
    public static class SvcScheduleTests
    {
        sealed class Store : ISvcStore
        {
            public int? Value;
            public int Saved = -1;
            public int? LoadDailyMinutes() { return Value; }
            public void SaveDailyMinutes(int m) { Saved = m; Value = m; }
        }

        static readonly DateTime Day = new DateTime(2026, 12, 18, 0, 0, 0);

        public static void TestDailyMinutesChosenOnceAndStored()
        {
            Store s = new Store();
            int m = SvcSchedule.ChooseMinutes(s, new Random(5));
            T.Check(m >= 0 && m <= 300, "service: the daily time is between 10:00 and 15:00");
            T.Equal(m, s.Saved, "service: the daily time is stored");
            T.Equal(m, SvcSchedule.ChooseMinutes(s, new Random(99)), "service: the stored daily time is kept");
            s.Value = 9999;
            int again = SvcSchedule.ChooseMinutes(s, new Random(1));
            T.Check(again >= 0 && again <= 300, "service: a stored value out of range is replaced");
            T.Equal(Day.AddHours(15), SvcSchedule.DailyTime(Day, 300), "service: 300 minutes is 15:00");
            T.Equal(Day.AddHours(10), SvcSchedule.DailyTime(Day, -4), "service: below 0 is 10:00");
            T.Equal(Day.AddHours(15), SvcSchedule.DailyTime(Day, 900), "service: above 300 is 15:00");
        }

        public static void TestNothingWhenOffOrRunning()
        {
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(8), 60);
            DateTime late = Day.AddHours(20);
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, late, false, false), "service: Smart updates off, nothing runs");
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, late, true, true), "service: the agent runs, nothing starts");
            T.Equal(SvcTrigger.None, SvcSchedule.Due(null, late, true, false), "service: no state, nothing");
        }

        public static void TestStartupFiveMinutes()
        {
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(8), 60);
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, Day.AddHours(8).AddMinutes(4), true, false), "service: not before 5 minutes");
            T.Equal(SvcTrigger.Startup, SvcSchedule.Due(s, Day.AddHours(8).AddMinutes(5), true, false), "service: 5 minutes after the start");
            SvcSchedule.Started(s, Day.AddHours(8).AddMinutes(5));
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, Day.AddHours(8).AddMinutes(6), true, false), "service: the start run is done");
        }

        public static void TestDailyAtChosenTimeOnce()
        {
            DateTime at = Day.AddHours(11).AddMinutes(30);
            SvcSchedState d = SvcSchedule.NewState(Day.AddHours(10), 90);
            d.StartupDone = true;
            d.LastRun = Day.AddHours(10);
            T.Equal(SvcTrigger.None, SvcSchedule.Due(d, Day.AddHours(11).AddMinutes(29), true, false), "service: before the daily time");
            T.Equal(SvcTrigger.Daily, SvcSchedule.Due(d, at, true, false), "service: at the daily time");
            SvcSchedule.Started(d, at);
            T.Equal(SvcTrigger.None, SvcSchedule.Due(d, at.AddMinutes(30), true, false), "service: once a day");
            T.Equal(SvcTrigger.Daily, SvcSchedule.Due(d, Day.AddDays(1).AddHours(12), true, false), "service: again the next day");
        }

        public static void TestDailyCatchesUpLateStart()
        {
            // The PC was off at the daily time: the task has StartWhenAvailable, so the service runs it when it can.
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(16), 0);
            s.StartupDone = true;
            s.LastRun = Day.AddHours(16);
            T.Equal(SvcTrigger.Daily, SvcSchedule.Due(s, Day.AddHours(16).AddMinutes(1), true, false), "service: a missed daily run is made up");
        }

        public static void TestEveryTwoHours()
        {
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(1), 0);
            s.StartupDone = true;
            s.LastDailyDate = Day;
            s.LastRun = Day.AddHours(1);
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, Day.AddHours(2).AddMinutes(59), true, false), "service: not yet 2 hours");
            T.Equal(SvcTrigger.Every2h, SvcSchedule.Due(s, Day.AddHours(3), true, false), "service: every 2 hours");
        }

        public static void TestResumeAfterSleep()
        {
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(1), 0);
            s.StartupDone = true;
            s.LastDailyDate = Day;
            s.LastRun = Day.AddHours(1);
            SvcSchedule.Resumed(s, Day.AddHours(1).AddMinutes(30));
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, Day.AddHours(1).AddMinutes(31), true, false), "service: a moment is given after the wake");
            T.Equal(SvcTrigger.Resume, SvcSchedule.Due(s, Day.AddHours(1).AddMinutes(32), true, false), "service: runs after the wake");
            SvcSchedule.Started(s, Day.AddHours(1).AddMinutes(32));
            T.Check(s.ResumeAt == null, "service: the wake is answered");
        }

        public static void TestOneRunAnswersAllDueTriggers()
        {
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(9), 0);
            DateTime now = Day.AddHours(12);
            T.Check(SvcSchedule.Due(s, now, true, false) != SvcTrigger.None, "service: something is due");
            SvcSchedule.Started(s, now);
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, now.AddMinutes(1), true, false), "service: one run answers startup and daily");
        }

        public static void TestRunNowNeedsEnabled()
        {
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(9), 200);
            s.StartupDone = true;
            s.LastRun = Day.AddHours(9);
            SvcSchedule.AskRunNow(s);
            T.Equal(SvcTrigger.RunNow, SvcSchedule.Due(s, Day.AddHours(9).AddMinutes(1), true, false), "service: run now");
            T.Equal(SvcTrigger.None, SvcSchedule.Due(s, Day.AddHours(9).AddMinutes(1), false, false), "service: run now needs Smart updates on");
            SvcSchedule.Started(s, Day.AddHours(9).AddMinutes(1));
            T.Check(!s.RunNowAsked, "service: run now is taken");
        }

        public static void TestNextRun()
        {
            SvcSchedState s = SvcSchedule.NewState(Day.AddHours(9), 120);
            DateTime? n = SvcSchedule.Next(s, Day.AddHours(9).AddMinutes(1));
            T.Equal(Day.AddHours(9).AddMinutes(5), n.Value, "service: next is the start run");
            s.StartupDone = true;
            s.LastRun = Day.AddHours(9).AddMinutes(5);
            n = SvcSchedule.Next(s, Day.AddHours(9).AddMinutes(6));
            T.Equal(Day.AddHours(11).AddMinutes(5), n.Value, "service: next is in 2 hours");
            s.LastRun = Day.AddHours(10).AddMinutes(30);
            n = SvcSchedule.Next(s, Day.AddHours(10).AddMinutes(31));
            T.Equal(Day.AddHours(12), n.Value, "service: next is the daily time");
        }
    }
}
