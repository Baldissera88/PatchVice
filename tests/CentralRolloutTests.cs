namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using System.Windows.Forms;

    // 1.6 (R): the Rollout tab, the report for a customer and the fields that the fleet report got for them.
    public static class CentralRolloutTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);

        static FleetReport Pc(string name, string ring)
        {
            FleetReport r = new FleetReport();
            r.Device = name;
            r.Ring = ring;
            r.Mode = "On";
            r.Written = Now;
            r.RecentCut = false;
            return r;
        }

        static FleetReport Ran(FleetReport r, string key, string version, string result, int daysAgo)
        {
            FleetReportRecent e = new FleetReportRecent();
            e.Key = key;
            e.Title = "Update " + key;
            e.Version = version;
            e.When = Now.AddDays(-daysAgo);
            e.Result = result;
            e.Kind = "Driver";
            r.Recent.Add(e);
            return r;
        }

        static FleetReport Waits(FleetReport r, string key, string version, string reason)
        {
            FleetReportItem i = new FleetReportItem();
            i.Key = key;
            i.Title = "Update " + key;
            i.Version = version;
            i.Kind = "Driver";
            i.Action = SmartAction.Wait.ToString();
            i.Reason = reason;
            i.Text = "Waits.";
            r.Items.Add(i);
            return r;
        }

        const string Ok = FleetReportRecent.Installed, Bad = FleetReportRecent.Failed;

        static RolloutRow One(HoldFeed holds, params FleetReport[] reports)
        {
            RolloutData d = CentralRollout.Build(reports, holds, Now);
            T.Equal(1, d.Rows.Count, "rollout: one row");
            return d.Rows[0];
        }

        public static void TestEachState()
        {
            T.Equal(RolloutRow.NotStarted, One(null, Waits(Pc("A", "Broad"), "dell:a", "1", "RingWait")).State, "nothing installed");
            T.Equal(RolloutRow.Done, One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 2), Ran(Pc("B", "Broad"), "dell:a", "1", Ok, 3)).State, "everywhere");
            T.Equal(RolloutRow.RollingOut, One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 2), Waits(Pc("B", "Broad"), "dell:a", "1", "RingWait")).State, "some");
            T.Equal(RolloutRow.RollingOut, One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Bad, 2)).State, "one failure only");
            T.Equal(RolloutRow.Stuck, One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Bad, 2), Ran(Pc("B", "Pilot"), "dell:a", "1", Bad, 2)).State, "two failures");
            T.Equal(RolloutRow.Paused, One(null, Waits(Pc("A", "Broad"), "dell:a", "1", "Paused")).State, "paused");
            T.Equal(RolloutRow.Held, One(null, Waits(Pc("A", "Broad"), "dell:a", "1", "Held")).State, "held by the plan");
            HoldFeed holds = new HoldFeed();
            holds.Holds.Add(new HoldFeedEntry { Key = "dell:a", Reason = "bad" });
            RolloutRow held = One(holds, Ran(Pc("A", "Pilot"), "Dell:A", "1", Ok, 2));
            T.Equal(RolloutRow.Held, held.State, "held by the list");
            T.Equal("bad", held.HoldReason, "the reason of the hold");
            holds.Holds[0].Until = Now.AddDays(-1);
            T.Equal(RolloutRow.Done, One(holds, Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 2)).State, "a hold that ended");
        }

        public static void TestStuckWindow()
        {
            T.Equal(RolloutRow.Stuck, One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 14), Waits(Pc("B", "Broad"), "dell:a", "1", "RestartWindow")).State, "14 days without an install");
            T.Equal(RolloutRow.RollingOut, One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 13), Waits(Pc("B", "Broad"), "dell:a", "1", "RestartWindow")).State, "13 days");
            T.Equal(RolloutRow.RollingOut, One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 20), Waits(Pc("B", "Broad"), "dell:a", "1", "RingWait")).State, "not waiting for the window");
            FleetReport w = Waits(Pc("B", "Broad"), "dell:a", "1", "RestartWindow");
            T.Equal(RolloutRow.NotStarted, One(null, w).State, "no release date: not called stuck");
            w.Items[0].Released = Now.Date.AddDays(-20);
            T.Equal(RolloutRow.Stuck, One(null, w).State, "released long ago and nowhere installed");
            w.Items[0].Released = Now.Date.AddDays(-3);
            T.Equal(RolloutRow.NotStarted, One(null, w).State, "just released");
        }

        public static void TestCountsRingsAndReasons()
        {
            FleetReport ro = Waits(Pc("F", "Broad"), "dell:a", "1", "RingWait");
            ro.Mode = "ReportOnly";
            RolloutRow r = One(null, Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 2), Ran(Pc("B", "Early"), "dell:a", "1", Ok, 4), Waits(Pc("C", "Early"), "dell:a", "1", "NeedsApproval"),
                Waits(Pc("D", "Broad"), "dell:a", "1", "RestartWindow"), Waits(Pc("E", "Broad"), "dell:a", "1", "Optional"), ro,
                Ran(Pc("G", null), "dell:a", "1", FleetReportRecent.RolledBack, 1));
            T.Equal("1 / 1", r.Pilot.Text, "pilot");
            T.Equal("1 / 2", r.Early.Text, "early");
            T.Equal("0 / 2", r.Broad.Text, "broad");
            T.Equal(2, r.Installed, "installed");
            T.Equal(1, r.Failed, "rolled back counts as failed, also without a ring");
            T.Equal(3, r.Waiting, "waiting");
            T.Equal(1, r.LeftOut, "an optional update is left out, not needed");
            T.Equal("1 approval, 1 window, 1 report only", r.WhyText, "why");
            T.Equal(Now.AddDays(-4), r.FirstInstalledUtc, "first installed");
            T.Equal(7, r.Pcs.Count, "every PC is listed");
        }

        public static void TestVersionsAndKeyCase()
        {
            RolloutData d = CentralRollout.Build(new FleetReport[] {
                Waits(Ran(Pc("A", "Pilot"), "Dell:A", "1.0", Ok, 5), "dell:a", "1.1", "RingWait"),
                Ran(Pc("B", "Pilot"), "dell:a", "1.1", Ok, 2),
                Ran(Pc("C", "Broad"), "DELL:A", "1.0", Ok, 2) }, null, Now);
            T.Equal(2, d.Rows.Count, "one row per version, whatever the case of the key");
            RolloutRow one = d.Rows.Find(delegate (RolloutRow x) { return x.Version == "1.0"; }), two = d.Rows.Find(delegate (RolloutRow x) { return x.Version == "1.1"; });
            T.Equal(2, one.Installed, "1.0");
            T.Equal(2, two.Total, "1.1");
            T.Equal(1, two.Installed, "1.1 installed");
        }

        public static void TestNewestResultAndFailureWithoutVersion()
        {
            T.Equal(1, One(null, Ran(Ran(Pc("A", "Pilot"), "dell:a", "1", Bad, 5), "dell:a", "1", Ok, 2)).Installed, "a later install counts");
            RolloutRow r = One(null, Ran(Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 5), "dell:a", null, Bad, 2));
            T.Check(r.Failed == 1 && r.Installed == 0, "a later problem without a version belongs to the version the PC has");
            r = One(null, Waits(Pc("A", "Pilot"), "dell:a", "1", "Failed"));
            T.Check(r.Failed == 1 && r.Waiting == 0, "a plan that says the install failed");
        }

        public static void TestPcThatMovedRingAndReportedTwice()
        {
            // The same PC, first in Pilot, then in Early: one report per PC, the newest one.
            FleetReport old = Waits(Pc("PC-0001", "Pilot"), "dell:a", "1", "RingWait");
            old.Written = Now.AddDays(-9);
            FleetReport now = Ran(Pc("pc-0001", "Early"), "dell:a", "1", Ok, 3);
            RolloutData d = CentralRollout.Build(new FleetReport[] { now, old }, null, Now);
            T.Equal(1, d.Pcs, "one PC");
            T.Equal("1 / 1", d.Rows[0].Early.Text, "counted in the ring it is in now");
            T.Equal("", d.Rows[0].Pilot.Text, "not in the old one");
        }

        public static void TestBasisFilterAndCsv()
        {
            FleetReport old = Ran(Pc("A", "Pilot"), "dell:a", "1", Ok, 2);
            old.RecentCut = null;
            FleetReport cut = Ran(Pc("B", "Pilot"), "hp:b", "2", Bad, 2);
            cut.RecentCut = true;
            cut.Recent[0].Title = "=cmd";
            RolloutData d = CentralRollout.Build(new FleetReport[] { old, cut }, null, Now);
            T.Check(d.Basis().Contains("1 PC has an older PatchVice") && d.Basis().Contains("1 PC left entries out") && !d.Basis().Contains("%"), "basis: " + d.Basis());
            T.Equal(1, CentralRollout.Filter(d.Rows, CentralRollout.WithFailures, null, null).Count, "with failures");
            T.Equal(1, CentralRollout.Filter(d.Rows, RolloutRow.Done, null, null).Count, "done");
            T.Equal(1, CentralRollout.Filter(d.Rows, null, null, "hp:").Count, "search key");
            T.Equal(1, CentralRollout.Filter(d.Rows, null, null, "a").Count == 0 ? 0 : 1, "search");
            T.Equal(0, CentralRollout.Filter(d.Rows, null, "BIOS", null).Count, "kind");
            T.Check(CentralRollout.Csv(d.Rows, ",").Contains("'=cmd"), "csv: no formula");
            T.Equal("No PC has reported yet.", new RolloutData().Basis(), "no data");
        }

        // ---------- the fleet report ----------

        public static void TestNewFieldsRoundTripAndAreStrict()
        {
            FleetReport r = Ran(Pc("PC-0001", "Pilot"), "dell:a", "1", Ok, 2);
            r.Recent[0].Cves.AddRange(new string[] { "cve-2026-1234", "not a number", "CVE-2026-1234" });
            r.Recent[0].Released = new DateTime(2026, 11, 3, 0, 0, 0, DateTimeKind.Utc);
            r.RecentCut = true;
            r.ItemsCut = true;
            string json = r.ToJson(), error;
            FleetReport b = FleetReport.Parse(json, out error);
            T.Check(b != null, "parses: " + error);
            T.Equal("CVE-2026-1234", string.Join(",", b.Recent[0].Cves.ToArray()), "cves");
            T.Check(b.RecentCut == true && b.ItemsCut && b.Recent[0].Kind == "Driver" && b.Recent[0].Released == r.Recent[0].Released, "fields: " + json);
            T.Equal(json, b.ToJson(), "the same text again");
            string good = "{\"schema\":1,\"device\":\"PC-0001\",\"written\":\"2026-12-18T12:00:00Z\",";
            T.Check(FleetReport.Parse(good + "\"recentCut\":\"yes\"}", out error) == null, "recentCut must be a bool");
            string entry = good + "\"recent\":[{\"key\":\"a:b\",\"when\":\"2026-12-18T12:00:00Z\",\"result\":\"installed\",";
            T.Check(FleetReport.Parse(entry + "\"cves\":[\"<script>\"]}]}", out error) == null, "a cve must be a cve");
            T.Check(FleetReport.Parse(entry + "\"cves\":\"CVE-2026-1234\"}]}", out error) == null, "cves must be a list");
            T.Check(FleetReport.Parse(entry + "\"released\":\"soon\"}]}", out error) == null, "a date");
            T.Check(FleetReport.Parse(entry + "\"kind\":\"Magic\"}]}", out error) == null, "a kind");
            StringBuilder many = new StringBuilder();
            for (int i = 0; i <= FleetReport.MaxCves; i++) many.Append(i == 0 ? "" : ",").Append("\"CVE-2026-" + (1000 + i) + "\"");
            T.Check(FleetReport.Parse(entry + "\"cves\":[" + many + "]}]}", out error) == null, "at most 20");
        }

        public static void TestReportOf15IsStillRead()
        {
            string error;
            FleetReport r = FleetReport.Parse("{\"schema\":1,\"device\":\"PC-0001\",\"written\":\"2026-12-18T12:00:00Z\",\"ring\":\"Pilot\",\"recent\":[{\"key\":\"dell:a\",\"version\":\"1\",\"when\":\"2026-12-15T12:00:00Z\",\"result\":\"installed\"}]}", out error);
            T.Check(r != null, "read: " + error);
            T.Check(!r.RecentCut.HasValue && !r.ItemsCut && r.Recent[0].Cves.Count == 0, "nothing is made up");
            T.Check(!r.ToJson().Contains("recentCut"), "not said later either");
            T.Equal(1, One(null, r).Installed, "counted");
        }

        public static void TestFromKeeps45DaysAndTheCap()
        {
            List<HistoryEntry> h = new List<HistoryEntry>();
            DateTime now = new DateTime(2026, 12, 18, 12, 0, 0);
            for (int i = 0; i < 120; i++)
            {
                HistoryEntry e = new HistoryEntry { Time = now.AddHours(-i * 6), Vendor = "Lenovo", Id = "u" + i, Title = new string('t', 200), ToVersion = "1", Kind = "BIOS", Result = "Success" };
                e.Cves = new List<string>();
                for (int c = 0; c < 20; c++) e.Cves.Add("CVE-2026-" + (10000 + c));
                e.Released = new DateTime(2026, 11, 1);
                h.Add(e);
            }
            FleetReport r = FleetReport.From(new SmartStatus(), null, null, h, now);
            T.Check(r.Recent.Count == FleetReport.MaxRecent && r.RecentCut == true, "at most 100, and it says so");
            T.Equal("Bios", r.Recent[0].Kind, "kind from the history");
            T.Equal(20, r.Recent[0].Cves.Count, "cves");
            T.Check(Encoding.UTF8.GetByteCount(r.ToJson()) <= FleetReport.MaxBytes, "fits the file");
            r = FleetReport.From(new SmartStatus(), null, null, h.GetRange(0, 3), now);
            T.Check(r.RecentCut == false, "nothing cut");
            h = new List<HistoryEntry> { new HistoryEntry { Time = now.AddDays(-30), Vendor = "Dell", Id = "x", Result = "Success" } };
            r = FleetReport.From(new SmartStatus(), null, null, h, now);
            T.Equal(1, r.Recent.Count, "30 days are kept");
            T.Equal(0, r.ToSmartDevice().Status.InstalledKeys.Count, "the Fleet lists and holds still count 14 days");
        }

        public static void TestHistoryKeepsCvesAndReleaseDate()
        {
            HistoryEntry e = new HistoryEntry { Time = new DateTime(2026, 12, 1, 8, 0, 0), Id = "a", Result = "Success" };
            e.Released = new DateTime(2026, 11, 3);
            e.Cves = new List<string> { "CVE-2026-1111", "CVE-2026-2222" };
            HistoryEntry b = History.FromLine(History.ToLine(e));
            T.Equal(e.Released, b.Released, "released");
            T.Equal("CVE-2026-1111,CVE-2026-2222", string.Join(",", b.Cves.ToArray()), "cves");
            using (InstallerTests.Rig r = new InstallerTests.Rig())
            {
                UpdateFinding d = TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "d");
                AdvisoryMap map = new AdvisoryMap();
                Advisory a = new Advisory { Id = "INTEL-SA-01234" };
                a.Cves.Add("CVE-2026-3333");
                map.ByUpdate[SmartKeys.Of(d.Update)] = new List<Advisory> { a };
                r.Options.Cves = delegate (CatalogUpdate u) { return FleetReport.CvesOf(map, u); };
                r.Run(d);
                T.Equal("CVE-2026-3333", string.Join(",", r.History.Read(5)[0].Cves.ToArray()), "the install keeps the numbers");
            }
        }

        // ---------- the report for a customer ----------

        static CustomerReportOptions Options()
        {
            CustomerReportOptions o = CustomerReportOptions.Last(Now.ToLocalTime());
            o.Culture = CultureInfo.GetCultureInfo("en-GB");
            return o;
        }

        public static void TestCustomerReportEncodesEverything()
        {
            const string evil = "<script>alert(\"x\")</script>'\u0001\u202E&";
            FleetReport r = Waits(Ran(Ran(Pc("PC-0001", "Pilot"), "dell:a", "1", Ok, 2), "dell:b", evil, Bad, 2), "dell:c", "1", "RingWait");
            r.Device = evil;
            r.Model = evil;
            r.Error = evil;
            r.RestartPending = true;
            foreach (FleetReportRecent e in r.Recent) { e.Title = evil; e.Cves.Add(evil); }
            HoldFeed holds = new HoldFeed();
            holds.Holds.Add(new HoldFeedEntry { Key = evil, Reason = evil });
            ApprovalFeed approvals = new ApprovalFeed();
            approvals.Approved.Add(new ApprovalEntry { Key = evil, Version = evil, Note = evil, By = evil, At = Now.AddDays(-1) });
            CustomerReportOptions o = Options();
            o.Customer = evil;
            string html = CustomerReport.Build(new FleetReport[] { r }, holds, approvals, o);
            T.Check(html.IndexOf("<script", StringComparison.OrdinalIgnoreCase) < 0, "no script");
            T.Check(html.Contains("&lt;script&gt;alert(&quot;x&quot;)&lt;/script&gt;&#39;"), "encoded");
            T.Check(html.IndexOf('\u0001') < 0 && html.IndexOf('\u202E') < 0, "no control characters");
            T.Check(!html.Contains("href=") && !html.Contains("src=") && !html.Contains("url(") && !html.Contains("http://") && !html.Contains("https://"), "nothing outside");
            T.Equal("a b\uFFFD", CustomerReport.Encode("a\nb\uD800"), "new line and half a character");
        }

        public static void TestCustomerReportFiguresAndCompleteness()
        {
            FleetReport a = Ran(Ran(Pc("PC-0001", "Pilot"), "dell:a", "1", Ok, 2), "dell:b", "#2", Bad, 3);
            a.Recent[0].Cves.Add("CVE-2026-1234");
            FleetReport b = Ran(Pc("PC-0002", "Broad"), "dell:a", "1", Ok, 4);
            b.RecentCut = null;
            CustomerReportOptions o = Options();
            o.From = Now.Date.AddDays(-100);
            string html = CustomerReport.Build(new FleetReport[] { a, b }, new HoldFeed(), new ApprovalFeed(), o);
            T.Check(html.Contains("<b>2</b><span>updates installed</span>"), "installs");
            T.Check(html.Contains("The period is longer than the data."), "said when the period is longer than the data");
            T.Check(html.Contains("the least that happened"), "lower numbers");
            T.Check(html.Contains("CVE-2026-1234"), "advisory");
            T.Check(html.Contains("<td>#2</td>"), "a version that starts with # stays");
            T.Check(html.Contains("1 PC has an older version"), "old reports");
            T.Check(html.Contains("PC-0001") && html.Contains("Appendix"), "appendix");
            o.IncludePcs = false;
            o.From = Now.Date.AddDays(-5);
            html = CustomerReport.Build(new FleetReport[] { a, b }, null, null, o);
            T.Check(!html.Contains("PC-0001") && !html.Contains("PC-0002"), "no PC names without the appendix");
            T.Check(!html.Contains("The period is longer than the data."), "a short period is covered");
            T.Check(html.Contains("list of held updates could not be read") && html.Contains("list of approvals could not be read"), "unknown is not none");
            b.RecentCut = null;
            a.RecentCut = null;
            html = CustomerReport.Build(new FleetReport[] { a, b }, null, null, o);
            T.Check(html.Contains("Not known: none of the PCs records advisory numbers yet."), "no figure when it cannot be known");
        }

        public static void TestCustomerReportWithoutData()
        {
            string html = CustomerReport.Build(new FleetReport[0], null, null, Options());
            T.Check(html.Contains("No PC has reported") && !html.Contains("class=\"tile\""), "no figures, not zeros");
        }

        public static void TestCli()
        {
            string dir = TestKit.TempDir();
            try
            {
                MemoryCentralStore store = new MemoryCentralStore();
                FleetReport r = Ran(Pc("PC-0001", "Pilot"), "dell:a", "1", Ok, 2);
                store.Put(CentralPart.Status, "PC-0001.json", r.ToJson());
                CentralCli.Deps deps = new CentralCli.Deps();
                deps.Store = delegate { return dir; };
                deps.Open = delegate { return store; };
                StringBuilder said = new StringBuilder();
                Action<string> say = delegate (string s) { said.AppendLine(s); };
                string file = Path.Combine(dir, "r.html");
                T.Equal(PatchCli.ExitOk, CentralCli.Run(new string[] { "/central", "/report", "/out", file, "/from", "2026-12-01", "/to", "2026-12-31", "/customer", "Contoso", "/nopcs" }, deps, say), "written: " + said);
                string html = File.ReadAllText(file);
                T.Check(html.Contains("Update report for Contoso") && !html.Contains("PC-0001"), "the report");
                foreach (string[] bad in new string[][] {
                    new string[] { "/central", "/report" },
                    new string[] { "/central", "/report", "/out", Path.Combine(dir, "r.txt") },
                    new string[] { "/central", "/report", "/out", file, "/from", "1/2/2026" },
                    new string[] { "/central", "/report", "/out", file, "/from", "2026-12-09", "/to", "2026-12-01" },
                    new string[] { "/central", "/report", "/out", file, "/what" },
                    new string[] { "/central", "/report", "/out", file, "/customer" } })
                    T.Equal(PatchCli.ExitFailed, CentralCli.Run(bad, deps, say), "refused: " + string.Join(" ", bad));
                T.Check(CentralCli.Usage().Contains("/report"), "usage");
            }
            finally { TestKit.Delete(dir); }
        }

        public static void TestPage()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("CentralRolloutTests: no display, the page is not made"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            bool? was = DemoMode.Force;
            DemoMode.Force = true;
            string dir = TestKit.TempDir();
            try
            {
                using (CentralPage p = new CentralPage())
                {
                    p.Activate(null, null);
                    p.Tab = CentralPage.TabRollout;
                    List<string> states = new List<string>();
                    foreach (RolloutRow r in p.Rollout.Rows) if (!states.Contains(r.State)) states.Add(r.State);
                    T.Equal(CentralRollout.States.Length, states.Count, "the demo shows each state");
                    p.FilterRollout(RolloutRow.Stuck, null);
                    T.Equal(1, p.RolloutShown.Count, "filter");
                    Control list = (Control)typeof(CentralPage).GetField("lvRollout", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(p);
                    T.Check(list.Handle != IntPtr.Zero, "the list has a window"); // a list without one keeps no selection
                    p.SelectRollout(0);
                    T.Check(p.SelectedRollout != null && p.SelectedRollout.State == RolloutRow.Stuck, "selected");
                    string file = Path.Combine(dir, "r.html");
                    p.SaveCustomerReport(Options(), file);
                    T.Check(File.ReadAllText(file).Contains("Update report"), "saved");
                }
            }
            finally { DemoMode.Force = was; TestKit.Delete(dir); }
        }
    }
}
