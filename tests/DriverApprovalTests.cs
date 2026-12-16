namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    public static class DriverApprovalTests
    {
        static readonly Action<int> NoSleep = delegate (int s) { };

        static FakeGraph Tenant()
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string b)
            {
                if (m == "GET" && p.EndsWith("windowsDriverUpdateProfiles")) return AdminKit.Fixture("driver-profiles.json");
                if (m == "GET" && p.Contains("/driverInventories")) return AdminKit.Fixture("driver-inventory.json");
                return "";
            };
            return g;
        }

        public static void TestListProfiles()
        {
            FakeGraph g = Tenant();
            List<DriverProfile> l = DriverApprovals.ListProfiles(g, CancellationToken.None, NoSleep);
            AdminKit.Eq("GET beta/deviceManagement/windowsDriverUpdateProfiles", g.Calls[0], "path");
            AdminKit.Eq(2, l.Count, "two profiles");
            DriverProfile broad = l[0];
            AdminKit.Eq("Drivers - Broad (automatic)", broad.Name, "sorted by name");
            AdminKit.Ok(!broad.Manual, "automatic");
            AdminKit.Eq(14, broad.DeferralDays, "deferral");
            AdminKit.Eq("Sync is running", broad.SyncText, "pending sync in words");
            AdminKit.Ok(broad.LastSync == null, "0001 date is none");
            AdminKit.Eq("Approved automatically", broad.ApprovalText, "approval words");
            DriverProfile pilot = l[1];
            AdminKit.Ok(pilot.Manual, "manual");
            AdminKit.Eq(0, pilot.DeferralDays, "null deferral is 0");
            AdminKit.Eq(112, pilot.DeviceReporting, "devices");
            AdminKit.Eq(4, pilot.NewUpdates, "new updates");
            AdminKit.Eq("Synced 15 Dec 2026", pilot.SyncText, "sync date");
            AdminKit.Eq("You approve each driver", pilot.ApprovalText, "approval words");
        }

        public static void TestListInventory()
        {
            FakeGraph g = Tenant();
            List<DriverItem> l = DriverApprovals.ListInventory(g, "aaaaaaaa-0000-0000-0000-000000000001", CancellationToken.None, NoSleep);
            AdminKit.Ok(g.Calls[0].StartsWith("GET beta/deviceManagement/windowsDriverUpdateProfiles/aaaaaaaa-0000-0000-0000-000000000001/driverInventories"), "path");
            AdminKit.Eq(4, l.Count, "the entry without an id is skipped");
            AdminKit.Eq(DriverApprovalStatus.NeedsReview, l[0].Status, "needs review first");
            AdminKit.Eq("Needs review", l[0].StatusText, "plain status");
            AdminKit.Eq("Recommended", l[0].CategoryText, "plain category");
            AdminKit.Eq(87, l[0].DeviceCount, "devices");
            AdminKit.Eq("23.60.0.7", l[0].Version, "version");
            AdminKit.Eq("Net", l[0].DriverClass, "class");
            AdminKit.Ok(l[0].DeployDate == null, "no deploy date");
            DriverItem approved = l.Find(delegate (DriverItem x) { return x.Status == DriverApprovalStatus.Approved; });
            AdminKit.Eq("Approved before", approved.CategoryText, "previously approved");
            AdminKit.Eq(1, approved.DeployDate.Value.Day, "deploy date");
            DriverItem paused = l.Find(delegate (DriverItem x) { return x.Status == DriverApprovalStatus.Suspended; });
            AdminKit.Eq("Paused", paused.StatusText, "suspended is shown as paused");
            AdminKit.Eq("Declined", DriverApprovals.StatusName(DriverApprovalStatus.Declined), "declined");
            AdminKit.Eq(DriverApprovalStatus.Unknown, DriverApprovals.ParseStatus("somethingNew"), "unknown status is not guessed");
            AdminKit.Throws<ArgumentException>(delegate { DriverApprovals.ListInventory(g, "../x?y", CancellationToken.None, NoSleep); }, "odd profile id");
        }

        public static void TestActionJson()
        {
            AdminKit.Eq("{\"actionName\":\"approve\",\"driverIds\":[\"a\",\"b\"],\"deploymentDate\":\"2026-12-20T00:00:00Z\"}",
                DriverApprovals.BuildAction(DriverAction.Approve, new string[] { "a", "b" }, new DateTime(2026, 12, 20, 13, 45, 0)), "approve");
            AdminKit.Eq("{\"actionName\":\"decline\",\"driverIds\":[\"a\"]}", DriverApprovals.BuildAction(DriverAction.Decline, new string[] { "a" }, new DateTime(2026, 12, 20)), "decline has no date");
            AdminKit.Eq("{\"actionName\":\"suspend\",\"driverIds\":[\"a\"]}", DriverApprovals.BuildAction(DriverAction.Suspend, new string[] { "a" }, null), "suspend");
            AdminKit.Throws<ArgumentException>(delegate { DriverApprovals.BuildAction(DriverAction.Approve, new string[] { "a" }, null); }, "approve needs a date");
            AdminKit.Throws<ArgumentException>(delegate { DriverApprovals.BuildAction(DriverAction.Suspend, new string[0], null); }, "no drivers");
            AdminKit.Throws<ArgumentException>(delegate { DriverApprovals.BuildAction(DriverAction.Suspend, new string[] { "" }, null); }, "empty id");
        }

        static DriverProfile Manual() { DriverProfile p = new DriverProfile(); p.Id = "aaaaaaaa-0000-0000-0000-000000000001"; p.Name = "Pilot"; p.Manual = true; return p; }
        static DriverProfile Auto() { DriverProfile p = new DriverProfile(); p.Id = "aaaaaaaa-0000-0000-0000-000000000002"; p.Name = "Broad"; p.Manual = false; p.DeferralDays = 14; return p; }
        static DriverItem Item(string id, DriverApprovalStatus s) { DriverItem d = new DriverItem(); d.Id = id; d.Name = "Driver " + id; d.Version = "1.0"; d.Status = s; return d; }

        public static void TestApproveOnManualProfile()
        {
            FakeGraph g = Tenant();
            DriverActionResult r = DriverApprovals.Execute(g, Manual(), DriverAction.Approve,
                new DriverItem[] { Item("d1", DriverApprovalStatus.NeedsReview), Item("d2", DriverApprovalStatus.Approved), Item("d3", DriverApprovalStatus.Declined) },
                new DateTime(2026, 12, 20), new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(r.Ok, "ok: " + r.Message);
            AdminKit.Eq("POST beta/deviceManagement/windowsDriverUpdateProfiles/aaaaaaaa-0000-0000-0000-000000000001/executeAction", g.Calls[0], "path");
            AdminKit.Eq("{\"actionName\":\"approve\",\"driverIds\":[\"d1\",\"d3\"],\"deploymentDate\":\"2026-12-20T00:00:00Z\"}", g.Bodies[0], "body leaves out the approved one");
            AdminKit.Eq(1, r.Skipped.Count, "one left out");
            AdminKit.Ok(r.Skipped[0].Contains("already approved"), "reason");
            AdminKit.Ok(r.Message.Contains("Approved 2 drivers from 20 Dec 2026"), "message: " + r.Message);
        }

        public static void TestApproveRefusedOnAutomaticProfile()
        {
            FakeGraph g = Tenant();
            DriverActionResult r = DriverApprovals.Execute(g, Auto(), DriverAction.Approve, new DriverItem[] { Item("d1", DriverApprovalStatus.NeedsReview) },
                new DateTime(2026, 12, 20), new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok, "refused");
            AdminKit.Ok(r.Message.Contains("approves drivers by itself") && r.Message.Contains("14 days") && r.Message.Contains("manual"), "plain words: " + r.Message);
            AdminKit.Eq(0, g.Calls.Count, "nothing was sent");
            // Pause and decline are allowed on an automatic profile.
            DriverActionResult s = DriverApprovals.Execute(g, Auto(), DriverAction.Suspend, new DriverItem[] { Item("d2", DriverApprovalStatus.Approved) }, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(s.Ok && s.Message.Contains("Paused 1 driver in \"Broad\""), "suspend allowed: " + s.Message);
            DriverActionResult d = DriverApprovals.Execute(g, Auto(), DriverAction.Decline, new DriverItem[] { Item("d3", DriverApprovalStatus.NeedsReview) }, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(d.Ok, "decline allowed");
        }

        public static void TestActionGuards()
        {
            FakeGraph g = Tenant();
            DriverItem[] one = new DriverItem[] { Item("d1", DriverApprovalStatus.NeedsReview) };
            DriverActionResult r = DriverApprovals.Execute(g, Manual(), DriverAction.Approve, one, new DateTime(2026, 12, 1), new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok && r.Message.Contains("past"), "past date refused");
            r = DriverApprovals.Execute(g, Manual(), DriverAction.Approve, one, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok && r.Message.Contains("date"), "no date refused");
            r = DriverApprovals.Execute(g, Manual(), DriverAction.Approve, new DriverItem[0], new DateTime(2026, 12, 20), new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok && r.Message.Contains("at least one"), "empty selection");
            r = DriverApprovals.Execute(g, Manual(), DriverAction.Suspend, new DriverItem[] { Item("d1", DriverApprovalStatus.NeedsReview) }, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok && r.Message.Contains("nothing to pause"), "cannot pause what is not approved: " + r.Message);
            r = DriverApprovals.Execute(g, Manual(), DriverAction.Decline, new DriverItem[] { Item("d1", DriverApprovalStatus.Declined) }, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok && r.Message.StartsWith("Nothing to do"), "already declined");
            r = DriverApprovals.Execute(g, null, DriverAction.Decline, one, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok, "no profile");
            AdminKit.Eq(0, g.Calls.Count, "nothing sent for any of these");
            // Today is fine.
            r = DriverApprovals.Execute(g, Manual(), DriverAction.Approve, one, new DateTime(2026, 12, 16, 23, 0, 0), new DateTime(2026, 12, 16, 1, 0, 0), CancellationToken.None, NoSleep);
            AdminKit.Ok(r.Ok, "today is allowed");
        }

        public static void TestChunksAndErrors()
        {
            FakeGraph g = Tenant();
            List<DriverItem> many = new List<DriverItem>();
            for (int i = 0; i < 120; i++) many.Add(Item("d" + i, DriverApprovalStatus.NeedsReview));
            DriverActionResult r = DriverApprovals.Execute(g, Manual(), DriverAction.Decline, many, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(r.Ok, "ok");
            AdminKit.Eq(3, g.Calls.Count, "three calls");
            AdminKit.Eq(120, r.Sent.Count, "all sent");
            AdminKit.Eq(50, AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(g.Bodies[0])), "driverIds")).Count, "50 in the first");
            AdminKit.Eq(20, AdminJson.Arr(AdminJson.Get(AdminJson.Obj(AdminJson.Parse(g.Bodies[2])), "driverIds")).Count, "20 in the last");

            // The second call fails.
            FakeGraph g2 = new FakeGraph();
            int n = 0;
            g2.Handler = delegate (string m, string p, string b)
            {
                if (++n == 2) throw new AdminGraphException(403, "no", "{\"error\":{\"message\":\"Missing role\"}}", 0);
                return "";
            };
            r = DriverApprovals.Execute(g2, Manual(), DriverAction.Decline, many, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(!r.Ok, "failed");
            AdminKit.Ok(r.Message.StartsWith("Declined 50 of 120 drivers, then it stopped.") && r.Message.Contains("Missing role"), "says how far it got: " + r.Message);
            AdminKit.Eq(50, r.Sent.Count, "sent list is what went through");

            FakeGraph g3 = new FakeGraph();
            g3.Handler = delegate (string m, string p, string b) { throw new AdminGraphException(404, "gone"); };
            r = DriverApprovals.Execute(g3, Manual(), DriverAction.Decline, many, null, new DateTime(2026, 12, 16), CancellationToken.None, NoSleep);
            AdminKit.Ok(r.Message.StartsWith("Nothing was changed."), "first call failed");
        }

        public static void TestSync()
        {
            FakeGraph g = Tenant();
            DriverActionResult r = DriverApprovals.Sync(g, Manual(), CancellationToken.None, NoSleep);
            AdminKit.Ok(r.Ok, "ok");
            AdminKit.Eq("POST beta/deviceManagement/windowsDriverUpdateProfiles/aaaaaaaa-0000-0000-0000-000000000001/syncInventory", g.Calls[0], "path");
            AdminKit.Ok(r.Message.Contains("again"), "words");
            FakeGraph g2 = new FakeGraph();
            g2.Handler = delegate (string m, string p, string b) { throw new AdminGraphException(403, "no"); };
            AdminKit.Ok(!DriverApprovals.Sync(g2, Manual(), CancellationToken.None, NoSleep).Ok, "403");
        }
    }
}
