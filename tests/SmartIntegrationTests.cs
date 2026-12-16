namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // The parts of Smart updates written by different pieces must read each other's files.
    public static class SmartIntegrationTests
    {
        public static void TestChoiceFromNotifierReadsInAgent()
        {
            DateTime now = new DateTime(2026, 12, 16, 14, 0, 0);
            UserChoice c = new UserChoice();
            c.Sid = "S-1-5-21-1111111111-2222222222-3333333333-1001";
            c.WrittenAt = now.AddMinutes(-1);
            c.Busy = true;
            c.BusyReason = "in a call";
            c.IdleMinutes = 3;
            c.Locked = false;
            c.Restart = "tonight";
            c.SnoozeUntil = now.AddHours(4);
            string text = SmartChoiceFile.ToJson(c);
            string error;
            UserChoice r = SmartJson.ReadChoice(text, now, c.Sid, out error);
            T.Check(r != null, "agent reads the notifier's file: " + error);
            if (r == null) return;
            T.Equal("tonight", r.Restart, "restart choice");
            T.Equal(true, r.Busy == true, "busy");
            T.Equal("in a call", r.BusyReason, "reason");
            T.Equal(3, r.IdleMinutes ?? -1, "idle");
            T.Check(r.SnoozeUntil.HasValue && Math.Abs((r.SnoozeUntil.Value - now.AddHours(4)).TotalMinutes) < 1, "snooze");
            T.Check(Math.Abs((r.WrittenAt - c.WrittenAt).TotalSeconds) < 2, "written at");
        }

        public static void TestChoiceWithNoRestartReadsInAgent()
        {
            DateTime now = new DateTime(2026, 12, 16, 14, 0, 0);
            UserChoice c = new UserChoice();
            c.Sid = "S-1-5-21-1111111111-2222222222-3333333333-1001";
            c.WrittenAt = now;
            string error;
            UserChoice r = SmartJson.ReadChoice(SmartChoiceFile.ToJson(c), now, c.Sid, out error);
            T.Check(r != null, "empty choice reads: " + error);
        }

        public static void TestStatusFromAgentReadsInNotifier()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-smart-int-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string path = Path.Combine(dir, "status.json");
                SmartStatus s = new SmartStatus();
                s.WrittenAt = new DateTime(2026, 12, 16, 14, 0, 0);
                s.Enabled = true;
                s.Ring = Ring.Early;
                s.Summary = "2 updates install now.";
                s.Notice = NoticeLevel.RestartNeeded;
                s.NoticeText = "Restart by Friday 18 Dec at 17:00 to finish 3 updates.";
                s.RestartDeadline = new DateTime(2026, 12, 18, 17, 0, 0);
                PlannedUpdate p = new PlannedUpdate();
                p.Finding = new UpdateFinding();
                p.Finding.Update = new CatalogUpdate();
                p.Finding.Update.Title = "Intel Wi-Fi driver";
                p.Finding.Update.Kind = UpdateKind.Driver;
                p.Action = SmartAction.Wait;
                p.Reason = WaitReason.RingWait;
                p.Text = "Waits until 20 Dec.";
                s.Items.Add(p);
                SmartStateStore.SaveStatus(path, s);
                SmartStatus r = SmartNotifyIo.LoadStatus(path);
                T.Check(r != null, "notifier reads the agent's status");
                if (r == null) return;
                T.Equal(NoticeLevel.RestartNeeded, r.Notice, "notice");
                T.Equal(s.NoticeText, r.NoticeText, "notice text");
                T.Check(r.RestartDeadline.HasValue && r.RestartDeadline.Value == s.RestartDeadline.Value, "deadline");
                T.Equal(1, r.Items.Count, "items reach the page");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }
    }
}
