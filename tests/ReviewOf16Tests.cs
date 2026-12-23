namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // 1.6 review: alerts.
    public static partial class CentralAlertsTests
    {
        public static void TestABadFileIsToldOnceAndStopsNoRule()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Put(Pc("PC-0001", Start));
                rig.Run();
                rig.Store.Inner.Put(CentralPart.Status, "PC-0009.json", "not json");
                T.Equal(PatchCli.ExitOk, rig.Run(), "the run is not a failed one");
                T.Equal(2, rig.Http.Bodies.Count, "told");
                for (int day = 1; day <= 5; day++) { rig.Now = Start.AddDays(day); rig.Put(Pc("PC-0001", rig.Now)); rig.Run(); }
                T.Equal(2, rig.Http.Bodies.Count, "and not every day again");

                // The other rules go on, and what ends is forgotten although the file is still bad.
                Fail(rig, "dell:bad", 3, rig.Now.AddHours(-1));
                rig.Run();
                T.Check(rig.Http.Bodies.Count == 3 && rig.Last.Contains("Failed on 3 PCs"), "failures");
                for (int i = 1; i <= 3; i++) rig.Put(Pc("PC-000" + i, rig.Now));
                rig.Run();
                Fail(rig, "dell:bad", 3, rig.Now);
                rig.Run();
                T.Equal(4, rig.Http.Bodies.Count, "a failure that comes back is new");

                rig.Store.Inner.Put(CentralPart.Status, "PC-0008.json", "not json");
                rig.Run();
                T.Check(rig.Http.Bodies.Count == 5 && rig.Last.Contains("PC-0008") && !rig.Last.Contains("PC-0009"), "another bad file is new");
            }
        }

        public static void TestAFileThatIsBadForOneRunRepeatsNothing()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Put(Pc("PC-0001", Start.AddDays(-8)));
                Fail(rig, "dell:bad", 3, Start.AddDays(-1));
                rig.Put(Pc("PC-0007", Start.AddDays(-9)));
                rig.Run();
                rig.Store.Inner.Put(CentralPart.Status, "PC-0003.json", "half");
                rig.Store.Inner.Put(CentralPart.Status, "PC-0007.json", "half");
                rig.Run();
                T.Equal(2, rig.Http.Bodies.Count, "only the bad files");
                Fail(rig, "dell:bad", 3, Start.AddDays(-1));
                rig.Put(Pc("PC-0007", Start.AddDays(-9)));
                rig.Run();
                T.Equal(2, rig.Http.Bodies.Count, "neither the failure nor the silent PC is sent twice");
            }
        }

        public static void TestAnInvalidHoldListIsToldOnceUntilItChanges()
        {
            using (Rig rig = new Rig(false))
            {
                rig.Put(Pc("PC-0001", Start));
                rig.Run();
                rig.Store.Inner.Put(CentralPart.Control, CentralNames.Holds, "{\"schema\":1");
                for (int day = 0; day < 4; day++) { rig.Now = Start.AddDays(day); rig.Run(); }
                T.Equal(2, rig.Http.Bodies.Count, "once");
                T.Check(rig.Last.Contains("The hold list is not valid"), rig.Last);
                Holds(rig);
                rig.Run();
                rig.Store.Inner.Put(CentralPart.Control, CentralNames.Holds, "{\"schema\":1");
                rig.Run();
                T.Equal(3, rig.Http.Bodies.Count, "again after it was good");
            }
        }

        public static void TestAListThatIsCutKeepsTheRuleOff()
        {
            AlertInput i = new AlertInput();
            i.Reports = new List<FleetReport> { Pc("PC-0001", Start.AddDays(-9)) };
            i.ReportsComplete = false;
            AlertState s = new AlertState();
            s.Mark("silent|PC-0002", "teams");
            T.Equal(0, AlertRules.Evaluate(i, new AlertOptions(), s, Start).Count, "no silent PCs");
            T.Check(s.Has("silent|PC-0002", "teams"), "nothing is forgotten");
        }

        public static void TestCardFunctionsWithThreeBraces()
        {
            T.Check(!AlertText.Card("{{{DATE(2026-12-20T12:00:00Z)}}", 100).Contains("{{"), "no function is left");
        }

        public static void TestTaskRepeatsWithADuration()
        {
            foreach (bool azure in new bool[] { false, true })
            {
                string s = AlertTaskScript.Build("C:\\PatchVice.exe", azure);
                T.Check(s.Contains("$trigger = New-ScheduledTaskTrigger -Daily -At $at"), "a daily trigger");
                T.Check(s.Contains("$trigger.Repetition = (New-ScheduledTaskTrigger -Once -At $at -RepetitionInterval (New-TimeSpan -Hours $EveryHours) -RepetitionDuration (New-TimeSpan -Days 1)).Repetition"), "with a given duration");
            }
        }
    }

    // 1.6 review: the customer report and the guide.
    public static class ReviewOf16Tests
    {
        static FleetReportRecent Entry(string key, string result, DateTime when)
        {
            return new FleetReportRecent { Key = key, Title = key, Version = "1", When = when, Result = result };
        }

        public static void TestAnUndoneInstallClosesNoAdvisory()
        {
            DateTime now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
            FleetReport r = new FleetReport { Device = "PC-0001", Ring = "Pilot", Written = now, RecentCut = false };
            FleetReportRecent done = Entry("dell:a", FleetReportRecent.Installed, now.AddDays(-3)), kept = Entry("dell:b", FleetReportRecent.Installed, now.AddDays(-3));
            done.Cves.Add("CVE-2026-1111");
            kept.Cves.Add("CVE-2026-2222");
            r.Recent.Add(done);
            r.Recent.Add(kept);
            r.Recent.Add(Entry("dell:a", FleetReportRecent.RolledBack, now.AddDays(-2)));
            string html = CustomerReport.Build(new FleetReport[] { r }, null, null, CustomerReportOptions.Last(now.ToLocalTime()));
            T.Check(html.Contains("CVE-2026-2222") && !html.Contains("CVE-2026-1111"), "the advisory of a driver that was taken back is not listed");
            T.Check(html.Contains("install failed or undone"), "the tile says what it counts");
        }

        public static void TestALongListOfFailuresIsCut()
        {
            DateTime now = new DateTime(2026, 12, 20, 12, 0, 0, DateTimeKind.Utc);
            List<FleetReport> l = new List<FleetReport>();
            for (int i = 0; i < 6; i++)
            {
                FleetReport r = new FleetReport { Device = "PC-000" + i, Ring = "Pilot", Written = now, RecentCut = false };
                for (int k = 0; k < 100; k++) r.Recent.Add(Entry("dell:" + i + "x" + k, FleetReportRecent.Failed, now.AddDays(-1)));
                l.Add(r);
            }
            T.Check(CustomerReport.Build(l, null, null, CustomerReportOptions.Last(now.ToLocalTime())).Contains("100 more are not listed."), "said, not listed");
        }

        sealed class Unsure : IFolderRights
        {
            public FolderAccess Of(string folder) { return new FolderAccess { Read = false, Write = false, Unsure = true }; }
        }

        public static void TestARoleThatWasNotFoundIsNotOk()
        {
            string root = TestKit.TempDir();
            try
            {
                foreach (string part in new string[] { "status", "control", "config" }) System.IO.Directory.CreateDirectory(System.IO.Path.Combine(root, part));
                List<GuideCheck> l = CentralGuide.Check(root, delegate { return new FolderCentralStore(root); }, null, new Unsure(), CancellationToken.None);
                GuideCheck role = l[l.Count - 1];
                T.Check(role.Name == "Your role" && role.Result == GuideResult.NotRun && role.Line.StartsWith("Not checked", StringComparison.Ordinal), role.Line);
            }
            finally { TestKit.Delete(root); }
        }
    }
}
