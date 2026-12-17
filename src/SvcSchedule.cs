namespace PatchVice
{
    using System;

    public enum SvcTrigger { None, Resume, Startup, Daily, Every2h, RunNow }

    // What the scheduler knows. Kept in memory; only DailyMinutes is stored (see ISvcStore).
    public sealed class SvcSchedState
    {
        public DateTime ServiceStart;
        public DateTime? LastRun;
        public bool StartupDone;
        public DateTime? LastDailyDate;
        // Minutes after 10:00, 0..300; chosen once.
        public int DailyMinutes;
        public DateTime? ResumeAt;
        public bool RunNowAsked;
    }

    public interface ISvcStore
    {
        int? LoadDailyMinutes();
        void SaveDailyMinutes(int minutes);
    }

    // The triggers of the Smart updates scheduled task, in the service: a random time each day between 10:00 and 15:00 (chosen once),
    // 5 minutes after the service starts, every 2 hours, and after the PC wakes from sleep. Pure: tests give the time.
    public static class SvcSchedule
    {
        public const int StartupDelayMinutes = 5;
        public const int EveryMinutes = 120;
        public const int ResumeDelayMinutes = 2;
        public const int DailyMaxMinutes = 300;

        public static int ClampMinutes(int m)
        {
            return Math.Max(0, Math.Min(DailyMaxMinutes, m));
        }

        public static int ChooseMinutes(ISvcStore store, Random random)
        {
            int? old = null;
            try { old = store == null ? null : store.LoadDailyMinutes(); }
            catch (Exception) { }
            if (old.HasValue && old.Value >= 0 && old.Value <= DailyMaxMinutes) return old.Value;
            int m = (random ?? new Random()).Next(0, DailyMaxMinutes + 1);
            try { if (store != null) store.SaveDailyMinutes(m); }
            catch (Exception) { }
            return m;
        }

        public static DateTime DailyTime(DateTime day, int minutes)
        {
            return day.Date.AddHours(10).AddMinutes(ClampMinutes(minutes));
        }

        public static SvcSchedState NewState(DateTime now, int dailyMinutes)
        {
            SvcSchedState s = new SvcSchedState();
            s.ServiceStart = now;
            s.DailyMinutes = ClampMinutes(dailyMinutes);
            return s;
        }

        // What is due now, or None. Nothing runs when Smart updates are off, or while the agent of an earlier trigger still runs
        // (the task has MultipleInstancesPolicy IgnoreNew).
        public static SvcTrigger Due(SvcSchedState s, DateTime now, bool smartEnabled, bool agentRunning)
        {
            if (s == null || !smartEnabled || agentRunning) return SvcTrigger.None;
            if (s.RunNowAsked) return SvcTrigger.RunNow;
            if (s.ResumeAt.HasValue && now >= s.ResumeAt.Value.AddMinutes(ResumeDelayMinutes)) return SvcTrigger.Resume;
            if (!s.StartupDone && now >= s.ServiceStart.AddMinutes(StartupDelayMinutes)) return SvcTrigger.Startup;
            if ((!s.LastDailyDate.HasValue || s.LastDailyDate.Value.Date != now.Date) && now >= DailyTime(now, s.DailyMinutes)) return SvcTrigger.Daily;
            DateTime basis = s.LastRun ?? s.ServiceStart;
            if (now >= basis.AddMinutes(EveryMinutes)) return SvcTrigger.Every2h;
            return SvcTrigger.None;
        }

        // The agent was started: every trigger that was due counts as served, so one run answers them all.
        public static void Started(SvcSchedState s, DateTime now)
        {
            if (s == null) return;
            s.LastRun = now;
            s.RunNowAsked = false;
            if (!s.StartupDone && now >= s.ServiceStart.AddMinutes(StartupDelayMinutes)) s.StartupDone = true;
            if (now >= DailyTime(now, s.DailyMinutes)) s.LastDailyDate = now.Date;
            if (s.ResumeAt.HasValue && now >= s.ResumeAt.Value.AddMinutes(ResumeDelayMinutes)) s.ResumeAt = null;
        }

        public static void Resumed(SvcSchedState s, DateTime now)
        {
            if (s != null) s.ResumeAt = now;
        }

        public static void AskRunNow(SvcSchedState s)
        {
            if (s != null) s.RunNowAsked = true;
        }

        // The next time something becomes due, for the status (null when not known).
        public static DateTime? Next(SvcSchedState s, DateTime now)
        {
            if (s == null) return null;
            DateTime best = (s.LastRun ?? s.ServiceStart).AddMinutes(EveryMinutes);
            if (!s.StartupDone) { DateTime t = s.ServiceStart.AddMinutes(StartupDelayMinutes); if (t < best) best = t; }
            DateTime d = DailyTime(now, s.DailyMinutes);
            if (s.LastDailyDate.HasValue && s.LastDailyDate.Value.Date == now.Date)
                d = DailyTime(now.AddDays(1), s.DailyMinutes);
            if (d < best) best = d;
            return best;
        }
    }
}
