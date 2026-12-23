namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    public static class FleetSmartTests
    {
        static readonly DateTime Now = DemoFleet.Now;

        public static void TestDemoSummary()
        {
            List<SmartDevice> l = DemoFleetSmart.Devices();
            T.Equal(120, l.Count, "120 demo devices");
            SmartSummary s = SmartFleet.Summarize(l, Now);
            T.Equal(120, s.Devices, "devices");
            T.Equal(120, s.Reporting + s.NotReporting, "reporting plus silent");
            int silent = 0, restart = 0, overdue = 0, health = 0, errors = 0;
            for (int i = 1; i <= 120; i++)
            {
                bool dark = i % 37 == 5, stale = i % 23 == 7;
                if (dark || stale) silent++;
                if (!dark && i % 4 == 0) restart++;
                if (!dark && i % 4 == 0 && i % 17 == 0) overdue++;
                if (!dark && i % 29 == 3) health++;
                if (!dark && i % 41 == 6) errors++;
            }
            T.Equal(silent, s.NotReporting, "not reporting");
            T.Equal(restart, s.RestartPending, "restart pending");
            T.Equal(overdue, s.Overdue, "overdue");
            T.Equal(health, s.Health, "health problems");
            T.Equal(errors, s.Errors, "errors");
            T.Check(s.Overdue > 0 && s.Overdue < s.RestartPending, "some but not all restarts are overdue");
            T.Check(silent > 3, "there are devices that do not report");
            T.Equal(120, l.FindAll(delegate (SmartDevice d) { return d.Name.StartsWith("VL-"); }).Count, "made-up names");
        }

        public static void TestFilters()
        {
            List<SmartDevice> l = DemoFleetSmart.Devices();
            SmartSummary s = SmartFleet.Summarize(l, Now);
            T.Equal(120, SmartFleet.Filter(l, 0, 0, "", Now).Count, "all");
            T.Equal(s.RestartPending, SmartFleet.Filter(l, 1, 0, "", Now).Count, "restart filter");
            T.Equal(s.Overdue, SmartFleet.Filter(l, 2, 0, "", Now).Count, "overdue filter");
            T.Equal(s.Health, SmartFleet.Filter(l, 3, 0, "", Now).Count, "health filter");
            T.Equal(s.Errors, SmartFleet.Filter(l, 4, 0, "", Now).Count, "error filter");
            T.Equal(s.NotReporting, SmartFleet.Filter(l, 5, 0, "", Now).Count, "not reporting filter");
            int rings = SmartFleet.Filter(l, 0, 1, "", Now).Count + SmartFleet.Filter(l, 0, 2, "", Now).Count + SmartFleet.Filter(l, 0, 3, "", Now).Count + SmartFleet.Filter(l, 0, 4, "", Now).Count;
            T.Equal(120, rings, "every device is in one ring filter");
            T.Equal(1, SmartFleet.Filter(l, 0, 0, "vl-d74001", Now).Count, "search by name");
            T.Equal(0, SmartFleet.Filter(l, 0, 0, "no such device", Now).Count, "search finds nothing");
        }

        public static void TestOverdue()
        {
            SmartDevice d = new SmartDevice();
            d.Name = "x";
            d.Status = Pv1.Parse("PV1|ring=Early|restart=1|deadline=2026-12-16T09:00");
            T.Check(SmartFleet.IsOverdue(d, Now), "a deadline in the past is overdue");
            T.Check(SmartFleet.DeadlineText(d, Now).StartsWith("Overdue since"), "overdue text");
            d.Status = Pv1.Parse("PV1|ring=Early|restart=1|deadline=2026-12-17T09:00");
            T.Check(!SmartFleet.IsOverdue(d, Now), "a deadline in the future is not overdue");
            d.Status = Pv1.Parse("PV1|ring=Early|restart=0|deadline=2026-12-10T09:00");
            T.Check(!SmartFleet.IsOverdue(d, Now) && SmartFleet.DeadlineText(d, Now) == "", "no restart pending, nothing overdue");
            d.Status = null;
            T.Check(!SmartFleet.IsOverdue(d, Now) && SmartFleet.IsStale(d, Now.ToUniversalTime()), "no status is stale");
        }

        public static void TestCsv()
        {
            List<SmartDevice> l = new List<SmartDevice>();
            SmartDevice d = new SmartDevice();
            d.Name = "=cmd|' /C calc'!A0";
            d.User = "+bob@example.com";
            d.Model = "Latitude, 7440";
            d.LastReport = Now.ToUniversalTime();
            d.Status = Pv1.Parse("PV1|ring=Broad|sched=Monthly|on=1|waiting=2|restart=1|deadline=2026-12-15T17:00|health=1|run=2026-12-16T10:00|err=@oops|sum=-minus");
            l.Add(d);
            SmartDevice e = new SmartDevice();
            e.Name = "NoStatus";
            l.Add(e);
            string csv = SmartFleet.Csv(l, ",", Now);
            string[] lines = csv.TrimEnd().Split(new string[] { "\r\n" }, StringSplitOptions.None);
            T.Equal(3, lines.Length, "header and two rows");
            T.Check(lines[0].StartsWith("Device,User,Manufacturer,Model,Ring,Schedule,"), "header");
            T.Check(lines[1].StartsWith("'=cmd"), "formula in the name is guarded");
            T.Check(lines[1].Contains(",'+bob@example.com,"), "formula in the user is guarded");
            T.Check(lines[1].Contains("\"Latitude, 7440\""), "a comma is quoted");
            T.Check(lines[1].Contains(",'@oops,") && lines[1].EndsWith(",'-minus"), "formulas in the error and summary are guarded");
            T.Check(lines[1].Contains(",Broad,Monthly,Yes,,2,"), "ring, schedule, on, no mode (older agent) and counts");
            T.Check(lines[1].Contains(",Yes,2026-12-15 17:00,Yes,1,"), "restart, deadline, overdue, health");
            T.Check(lines[2].Contains("No status line"), "a device without a line says so");
            T.Check(SmartFleet.Csv(l, ";", Now).Contains("Device;User;"), "separator");
        }

        public static void TestAutoPick()
        {
            List<SmartScript> l = new List<SmartScript>();
            T.Check(SmartFleet.AutoPick(l) == null, "none");
            l.Add(new SmartScript { Id = "1", Name = "Disk cleanup" });
            T.Check(SmartFleet.AutoPick(l) == null, "no PatchVice");
            l.Add(new SmartScript { Id = "2", Name = "PatchVice updates" });
            T.Equal("2", SmartFleet.AutoPick(l).Id, "the first with PatchVice");
            l.Add(new SmartScript { Id = "3", Name = "patchvice SMART status" });
            T.Equal("3", SmartFleet.AutoPick(l).Id, "the one with status wins");
        }

        const string ScriptId = "5b1c0a10-2d3e-4f50-8a61-7b8c9d0e1f21";

        public static void TestReadThroughGraph()
        {
            FakeGraph g = new FakeGraph();
            g.Handler = delegate (string m, string p, string body)
            {
                if (p.Contains("deviceHealthScripts?"))
                    return "{\"value\":[{\"id\":\"" + ScriptId + "\",\"displayName\":\"PatchVice Smart updates status\",\"publisher\":\"x\",\"version\":\"1.1.0\"},{\"id\":\"not-a-guid\",\"displayName\":\"bad\"}]}";
                if (p.Contains("/deviceRunStates?"))
                {
                    if (p.Contains("page2"))
                        return "{\"value\":[{\"id\":\"b\",\"lastStateUpdateDateTime\":\"2026-12-16T08:00:00Z\",\"preRemediationDetectionScriptOutput\":\"hello\",\"managedDevice\":{\"deviceName\":\"PC2\"}}]}";
                    return "{\"@odata.nextLink\":\"https://graph.microsoft.com/beta/deviceManagement/deviceHealthScripts/" + ScriptId + "/deviceRunStates?page2\",\"value\":[" +
                        "{\"id\":\"a\",\"lastStateUpdateDateTime\":\"2026-12-16T08:00:00Z\",\"detectionState\":\"fail\",\"preRemediationDetectionScriptOutput\":\"PV1|ring=Pilot|sched=Daily|restart=1|health=0|deadline=2026-12-17T17:00\\r\\n\",\"managedDevice\":{\"deviceName\":\"PC1\",\"model\":\"Latitude 7440\",\"manufacturer\":\"Dell Inc.\",\"userPrincipalName\":\"a@b.c\"}}," +
                        "{\"id\":\"a\",\"managedDevice\":{\"deviceName\":\"dup\"}}," +
                        "{\"id\":\"c\",\"preRemediationDetectionScriptOutput\":null}]}";
                }
                throw new AdminGraphException(404, "no");
            };
            List<SmartScript> scripts = SmartFleet.ListScripts(g, CancellationToken.None);
            T.Equal(1, scripts.Count, "one valid remediation");
            T.Equal(ScriptId, scripts[0].Id, "its id");
            T.Check(g.Calls[0].Contains("$select=id,displayName,publisher,version"), "the list asks for four fields");
            List<SmartDevice> d = SmartFleet.ReadDevices(g, ScriptId, CancellationToken.None);
            T.Equal(3, d.Count, "three devices over two pages, no duplicate");
            T.Check(g.Calls[1].Contains("$expand=managedDevice($select=deviceName,manufacturer,model,userPrincipalName)"), "the states are expanded with the device");
            SmartDevice pc1 = d.Find(delegate (SmartDevice x) { return x.Name == "PC1"; });
            T.Check(pc1 != null && pc1.Status != null && pc1.Status.Schedule == "Daily" && pc1.Status.RestartPending == true, "PC1 status");
            T.Equal("Latitude 7440", pc1.Model, "PC1 model");
            SmartDevice pc2 = d.Find(delegate (SmartDevice x) { return x.Name == "PC2"; });
            T.Check(pc2 != null && pc2.Status == null, "output that is no status line");
            T.Check(d.Find(delegate (SmartDevice x) { return x.Name == "(unknown device)"; }) != null, "a device without a name");
            try { SmartFleet.ReadDevices(g, "../x", CancellationToken.None); T.Check(false, "a bad id is refused"); }
            catch (ArgumentException) { T.Check(true, "a bad id is refused"); }
        }

        public static void TestSortAndText()
        {
            List<SmartDevice> l = DemoFleetSmart.Devices();
            for (int col = 0; col <= 8; col++)
            {
                int c = col;
                List<SmartDevice> copy = new List<SmartDevice>(l);
                copy.Sort(delegate (SmartDevice a, SmartDevice b) { return SmartFleet.Compare(a, b, c, true); });
                T.Equal(120, copy.Count, "sorted by column " + col);
            }
            T.Equal("No report", SmartFleet.RingText(new SmartDevice()), "no report");
            T.Equal("Early (off)", SmartFleet.RingText(new SmartDevice { Status = Pv1.Parse("PV1|ring=Early|on=0") }), "ring off");
            T.Check(SmartFleet.Filters.Length == 9 && SmartFleet.RingFilters.Length == 5, "filter lists");
        }
    }
}
