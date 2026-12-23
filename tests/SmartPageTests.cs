namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class SmartPageTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 11, 0, 0);

        static bool NoDisplay()
        {
            return Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
        }

        public static void TestScheduleLines()
        {
            SmartSettings s = new SmartSettings();
            s.RestartDay = DayOfWeek.Wednesday;
            s.RestartWindowStartMinutes = 17 * 60;
            s.Schedule = RestartSchedule.Daily;
            T.Equal("Every day at 17:00", SmartPageText.ScheduleLine(s), "smart text: daily");
            s.Schedule = RestartSchedule.Weekly;
            T.Equal("Every Wednesday at 17:00", SmartPageText.ScheduleLine(s), "smart text: weekly");
            s.Schedule = RestartSchedule.Monthly;
            s.MonthlyWeek = 2;
            T.Equal("The 2nd Wednesday of each month at 17:00", SmartPageText.ScheduleLine(s), "smart text: monthly 2nd");
            s.MonthlyWeek = 5;
            s.RestartDay = DayOfWeek.Friday;
            s.RestartWindowStartMinutes = 6 * 60 + 30;
            T.Equal("The last Friday of each month at 06:30", SmartPageText.ScheduleLine(s), "smart text: monthly last");
            s.MonthlyWeek = 1;
            T.Equal("The 1st Friday of each month at 06:30", SmartPageText.ScheduleLine(s), "smart text: monthly 1st");
            s.MonthlyWeek = 3;
            T.Check(SmartPageText.ScheduleLine(s).StartsWith("The 3rd"), "smart text: 3rd");
            s.MonthlyWeek = 4;
            T.Check(SmartPageText.ScheduleLine(s).StartsWith("The 4th"), "smart text: 4th");
            T.Equal("Second", SmartPageText.WeekWord(2), "smart text: week word");
            T.Equal("Last", SmartPageText.WeekWord(5), "smart text: last word");
            T.Equal("First", SmartPageText.WeekWord(0), "smart text: week word is kept in range");
        }

        public static void TestNextWindowLine()
        {
            SmartSettings s = new SmartSettings();
            s.Schedule = RestartSchedule.Monthly;
            s.MonthlyWeek = 2;
            DateTime next = new DateTime(2027, 1, 13, 17, 0, 0);
            string line = SmartPageText.NextWindowLine(s, next, Now);
            T.Equal("The 2nd Wednesday of each month at 17:00 — next: Wednesday 13 Jan", line, "smart text: next window");
            s.Schedule = RestartSchedule.Daily;
            T.Equal("Every day at 17:00 — next: tonight at 17:00", SmartPageText.NextWindowLine(s, Now.Date.AddHours(17), Now), "smart text: next today");
            T.Equal("Every day at 17:00", SmartPageText.NextWindowLine(s, null, Now), "smart text: no next window known");
        }

        public static void TestGroupsAndRecent()
        {
            SmartStatus st = DemoSmart.Status(Now);
            DemoMode.Force = true;
            try
            {
                List<KeyValuePair<WaitReason, List<PlannedUpdate>>> g = SmartPageText.Groups(st);
                foreach (WaitReason r in Enum.GetValues(typeof(WaitReason)))
                {
                    if (r == WaitReason.None || r == WaitReason.Paused) continue; // 1.6 (P): a paused PC is not in the demo; PauseTests covers it
                    bool found = false;
                    foreach (KeyValuePair<WaitReason, List<PlannedUpdate>> k in g) if (k.Key == r && k.Value.Count > 0) found = true;
                    T.Check(found, "smart demo: an item with the reason " + r);
                    T.Check(SmartPageText.ReasonLabel(r).Length > 3, "smart text: label for " + r);
                }
            }
            finally { DemoMode.Force = null; }
            T.Equal(0, SmartPageText.Groups(null).Count, "smart text: no status, no groups");
            T.Check(st.RestartDeadline.HasValue && st.Notice == NoticeLevel.RestartNeeded && st.Health.Count == 1, "smart demo: pending restart and one health finding");
            List<HistoryEntry> h = DemoSmart.History(Now);
            List<HistoryEntry> recent = SmartPageText.Recent(h, Now);
            T.Equal(3, recent.Count, "smart text: last 7 days, successes only");
            T.Check(recent[0].Time >= recent[1].Time, "smart text: newest first");
        }

        public static void TestHeadlineAndTicket()
        {
            SmartSettings s = DemoSmart.Settings();
            SmartStatus st = DemoSmart.Status(Now);
            T.Equal("Smart updates are on. Ring: Early.", SmartPageText.Headline(s, st), "smart text: headline on");
            s.Enabled = false;
            T.Equal("Smart updates are off.", SmartPageText.Headline(s, null), "smart text: headline off");
            s.Enabled = true;
            string t = SmartPageText.Ticket(s, st, Now);
            T.Check(t.Contains("Every Wednesday at 17:00") && t.Contains("Health:") && t.Contains("System BIOS"), "smart text: ticket has the schedule, health and items");
            T.Check(SmartPageText.Ticket(s, null, Now).Contains("No status yet."), "smart text: ticket with no status");
        }

        public static void TestNoticeDemo()
        {
            foreach (string k in new string[] { "restart", "deadline", "countdown", "info" })
            {
                NoticeModel m = DemoSmart.Notice(k, Now);
                T.Check(m != null && !string.IsNullOrEmpty(m.Title) && !string.IsNullOrEmpty(m.Text), "smart demo: notice " + k);
            }
        }

        public static void TestPageConstructs()
        {
            if (NoDisplay()) { T.Skip("SmartPageTests: no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            DemoMode.Force = true;
            try
            {
                SmartPage p = new SmartPage();
                T.Equal(PageIds.Smart, p.Id, "smart page: id");
                T.Equal("Smart updates", p.Title, "smart page: title");
                p.Reload();
                T.Check(p.Status != null && p.Current.Enabled, "smart page: demo data loaded");
                T.Check(p.PendingCard.Visible, "smart page: restart pending card shows");
                T.Equal(13, CountWaiting(p), "smart page: an item per reason"); // 1.5 (A): waits for approval
                T.Check(p.HealthCard.Rows.Count == 1 && p.HealthCard.Rows[0].Chip == "Held on this PC", "smart page: health finding is held on this PC");
                T.Check(p.WindowCard.Lines[0].Text.StartsWith("Every Wednesday at 17:00"), "smart page: window line");
                T.Check(p.HeaderCard.Line.Headline == "Smart updates are on. Ring: Early.", "smart page: header");
                T.Check(p.ExportPlanButton.Enabled, "smart page: the plan can be exported"); // 1.5 (B1)
                p.Dispose();
            }
            finally { DemoMode.Force = null; }
        }

        static int CountWaiting(SmartPage p)
        {
            int n = 0;
            foreach (SmartRow r in p.WaitCard.Rows) if (!r.Header && r.Right != null || (!r.Header && r.Chip != null)) n++;
            return n;
        }

        public static void TestRegistry()
        {
            PageInfo info = PageRegistry.Find(PageIds.Smart);
            T.Check(info != null && info.Title == "Smart updates" && info.Group == PageGroups.Updates, "smart page: registered in This PC");
            int updates = -1, smart = -1;
            for (int i = 0; i < PageRegistry.All.Length; i++)
            {
                if (PageRegistry.All[i].Id == PageIds.Updates) updates = i;
                if (PageRegistry.All[i].Id == PageIds.Smart) smart = i;
            }
            T.Equal(updates + 1, smart, "smart page: right after Updates");
        }
    }
}
