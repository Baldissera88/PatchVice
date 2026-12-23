namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Threading;
    using System.Windows.Forms;

    // The integration pass of 1.5: the decisions of the Central page, the small integrations and the page itself.
    public static class CentralPageTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 18, 12, 0, 0, DateTimeKind.Utc);
        static readonly List<Ring> Need = new List<Ring> { Ring.Early, Ring.Broad };

        static FleetReport Pc(string name, string ring)
        {
            FleetReport r = new FleetReport();
            r.Device = name;
            r.Ring = ring;
            r.Written = Now;
            return r;
        }

        static FleetReport Ran(FleetReport r, string key, string version, string result)
        {
            FleetReportRecent e = new FleetReportRecent();
            e.Key = key;
            e.Title = "Update " + key;
            e.Version = version;
            e.When = Now.AddDays(-2);
            e.Result = result;
            r.Recent.Add(e);
            return r;
        }

        static FleetReport Waits(FleetReport r, string key, string version)
        {
            FleetReportItem i = new FleetReportItem();
            i.Key = key;
            i.Title = "Update " + key;
            i.Version = version;
            i.Kind = "Driver";
            i.Action = SmartAction.Wait.ToString();
            i.Reason = WaitReason.NeedsApproval.ToString();
            r.Items.Add(i);
            return r;
        }

        static List<FleetReport> Sample()
        {
            List<FleetReport> l = new List<FleetReport>();
            for (int n = 1; n <= 3; n++) l.Add(Ran(Pc("PC-010" + n, "Pilot"), "dell:good", "2.0", FleetReportRecent.Installed));
            l.Add(Ran(Ran(Pc("PC-0104", "Pilot"), "dell:bad", "1.0", FleetReportRecent.Failed), "dell:good", "2.0", FleetReportRecent.Installed));
            for (int n = 1; n <= 3; n++) Ran(l[n - 1], "dell:bad", "1.0", FleetReportRecent.Installed);
            l.Add(Waits(Waits(Pc("PC-0200", "Broad"), "dell:good", "2.0"), "dell:bad", "1.0"));
            return l;
        }

        static ApprovalRow Row(List<ApprovalRow> rows, string key)
        {
            foreach (ApprovalRow r in rows) if (r.Key == key) return r;
            return null;
        }

        public static void TestApprovalRowsAndBulk()
        {
            List<ApprovalRow> rows = CentralApprovals.Rows(Sample(), new ApprovalFeed(), null, Need, Now);
            ApprovalRow good = Row(rows, "dell:good"), bad = Row(rows, "dell:bad");
            T.Equal(4, good.Installed, "installed on four test PCs");
            T.Equal(0, good.Failed, "no failure");
            T.Equal(1, good.ForApproval, "one PC waits for approval");
            T.Equal(3, bad.Installed, "installed on three");
            T.Equal(1, bad.Failed, "failed on one");
            T.Equal(ApprovalRow.NotApproved, good.State, "not approved");
            List<ApprovalRow> bulk = CentralApprovals.Bulk(rows, 3);
            T.Check(bulk.Count == 1 && bulk[0].Key == "dell:good", "only the update without a failure is proposed");
            T.Equal(0, CentralApprovals.Bulk(rows, 5).Count, "not on enough PCs");

            HoldFeed holds = new HoldFeed();
            HoldFeedEntry h = new HoldFeedEntry();
            h.Key = "dell:good";
            h.Reason = "held by hand";
            holds.Holds.Add(h);
            rows = CentralApprovals.Rows(Sample(), new ApprovalFeed(), holds, Need, Now);
            T.Equal(ApprovalRow.Held, Row(rows, "dell:good").State, "holds win");
            T.Equal(0, CentralApprovals.Bulk(rows, 3).Count, "a held update is not proposed");

            ApprovalFeed list = new ApprovalFeed();
            ApprovalEntry a = new ApprovalEntry();
            a.Key = "hp:nobody";
            list.Approved.Add(a);
            ApprovalRow only = Row(CentralApprovals.Rows(Sample(), list, null, Need, Now), "hp:nobody");
            T.Check(only != null && only.State == ApprovalRow.Approved, "an approval that no report mentions has a row");
        }

        static ApprovalChange Approve(string key, string version)
        {
            ApprovalChange c = new ApprovalChange();
            c.Approve = true;
            c.Key = key;
            c.Version = version;
            return c;
        }

        public static void TestApprovalConflictKeepsBoth()
        {
            MemoryCentralStore store = new MemoryCentralStore();
            ApprovalDraft mine = new ApprovalDraft(), theirs = new ApprovalDraft();
            mine.Load(store);
            theirs.Load(store);
            theirs.Add(Approve("dell:theirs", "1.0"));
            theirs.Save(store, "sam@contoso.example", Now);
            mine.Add(Approve("dell:mine", "1.0"));
            bool conflict = false;
            try { mine.Save(store, "alex@contoso.example", Now); }
            catch (CentralConflictException) { conflict = true; }
            T.Check(conflict, "the second save finds the first");
            ApprovalFeed before = mine.Base;
            mine.Load(store);
            T.Equal(1, CentralApprovals.Differences(before, mine.Base, null).Count, "what the other person changed is listed");
            mine.Save(store, "alex@contoso.example", Now);
            T.Equal(2, mine.Base.Approved.Count, "both approvals are in the list");
        }

        static FleetHoldDecision Decision(string key)
        {
            FleetHoldDecision d = new FleetHoldDecision();
            d.Key = key;
            return d;
        }

        public static void TestHoldConflictKeepsBoth()
        {
            MemoryCentralStore store = new MemoryCentralStore();
            HoldDraft mine = new HoldDraft(), theirs = new HoldDraft();
            FleetHoldOptions options = new FleetHoldOptions();
            options.Now = Now;
            List<FleetHoldDevice> none = new List<FleetHoldDevice>();
            mine.Load(store);
            theirs.Load(store);
            theirs.Set(Decision("dell:theirs"), FleetHoldOverride.Hold, Now);
            theirs.Save(store, theirs.Decide(none, options, null), null, Now);
            mine.Set(Decision("dell:mine"), FleetHoldOverride.Hold, Now);
            bool conflict = false;
            try { mine.Save(store, mine.Decide(none, options, null), null, Now); }
            catch (CentralConflictException) { conflict = true; }
            T.Check(conflict, "the second save finds the first");
            mine.Load(store);
            mine.Save(store, mine.Decide(none, options, null), null, Now);
            T.Equal(2, mine.Base.Holds.Count, "both holds are in the feed");
            mine.Set(Decision("dell:theirs"), FleetHoldOverride.Release, Now);
            List<FleetHoldDecision> l = mine.Decide(none, options, null);
            T.Equal(1, mine.Removed(l, Now).Count, "a release takes a hold of the store away");
        }

        public static void TestSettingsSummaryWarningAndMerge()
        {
            CentralSettings before = CentralSettingsEdit.Empty();
            CentralSettingsEdit.AddGroup(before, "Office");
            T.Check(CentralSettingsEdit.SetDevice(before, "PC-0101", "Office"), "a PC in a group");
            T.Check(!CentralSettingsEdit.SetDevice(before, "not a name", "Office"), "not a computer name");
            CentralSettings after = CentralSettingsEdit.Clone(before);
            CentralSettingsEdit.Set(after, "Office", "SmartMode", "On");
            CentralSettingsEdit.Set(after, "Office", "Ring", "Broad");
            CentralSettingsEdit.Set(after, "Office", "RestartSchedule", "Weekly");
            CentralSettingsEdit.Set(after, "Office", "RestartDay", "Wednesday");
            CentralSettingsEdit.Set(after, "Office", "RestartWindowStart", "17:00");
            T.Equal("Office: Smart updates On, ring Broad, restart window weekly on Wednesday at 17:00. 42 PCs.", CentralSettingsEdit.Summary(after, "Office", 42), "summary sentence");

            List<FleetReport> reports = new List<FleetReport> { Pc("PC-0101", "Broad"), Pc("PC-0102", "Broad") };
            SettingsImpact x = CentralSettingsEdit.Impact(before, after, reports);
            T.Equal(1, x.Count, "only the PC of the group is turned on");
            T.Equal("This turns Smart updates on for at least 1 PC that reports. They install and restart by their restart window.", x.Warning(), "warning");
            reports[0].Mode = "On";
            T.Check(!CentralSettingsEdit.Impact(before, after, reports).NeedsWarning, "a PC that is on already is not turned on");

            CentralSettings shorter = CentralSettingsEdit.Clone(after);
            CentralSettingsEdit.Set(shorter, "Office", "RestartDeadlineHours", 12L);
            x = CentralSettingsEdit.Impact(after, shorter, reports);
            T.Check(x.Shortens && x.Shortened.Count == 1, "a shorter deadline warns");

            CentralSettings theirs = CentralSettingsEdit.Clone(before);
            CentralSettingsEdit.Set(theirs, null, "Ring", "Pilot");
            CentralSettings merged = CentralSettingsEdit.Merge(before, after, theirs);
            T.Equal("Pilot", CentralSettingsEdit.Get(merged, null, "Ring") as string, "their change stays");
            T.Equal("On", CentralSettingsEdit.Get(merged, "Office", "SmartMode") as string, "mine is on top");
        }

        public static void TestRoles()
        {
            CentralActions a = CentralActions.For(CentralRole.Reader, false);
            T.Check(!a.ApproveAndHold && !a.ChangeSettings && !a.RemoveReports, "a reader changes nothing");
            a = CentralActions.For(CentralRole.Operator, false);
            T.Check(a.ApproveAndHold && !a.ChangeSettings && !a.RemoveReports, "an operator approves and holds");
            a = CentralActions.For(CentralRole.Admin, false);
            T.Check(a.ApproveAndHold && a.ChangeSettings && a.RemoveReports, "an admin does all");
            T.Check(CentralActions.For(CentralRole.None, true).ChangeSettings, "an unchecked role offers, the store decides");
        }

        public static void TestTwentyThousandDevicesFit()
        {
            CentralSettings c = CentralSettingsEdit.Empty();
            CentralSettingsEdit.AddGroup(c, "Office");
            for (int i = 0; i < 20000; i++) c.Devices["PC-" + i.ToString("00000")] = "Office";
            string text = c.ToJson();
            string error;
            CentralSettings read = CentralSettings.Parse(text, out error);
            T.Check(read != null && read.Devices.Count == 20000, "20000 devices are written and read: " + error);
            T.Equal(CentralSettings.MaxBytes, CentralNames.MaxBytes(CentralPart.Config), "the store and the file agree on the size");
        }

        sealed class Fails : IFileFetcher
        {
            public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                throw new IOException("Could not reach " + url);
            }
        }

        const string Secret = "sv=2021-08-06&sig=abcSECRETabc";

        public static void TestNoQueryInNotes()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-q-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string url = "https://contoso.blob.core.windows.net/pv-control/x.json?" + Secret;
                List<string> log = new List<string>();
                Action<string> say = delegate (string t) { log.Add(t); };
                Func<string, IFileFetcher> http = delegate { return new Fails(); };
                HoldFeedResult h = new HoldFeedClient(Path.Combine(dir, "h.json"), null, http, say).Read(url, 14);
                ApprovalFeedResult a = new ApprovalFeedClient(Path.Combine(dir, "a.json"), null, http, say).Read(url, 14);
                CentralSettingsResult s = new CentralSettingsClient(Path.Combine(dir, "s.json"), null, http, say).Read(url, 14);
                new StatusDropWriter(delegate { return url; }, delegate { throw new IOException("Failed for " + url); }, null, say).Run(Pc("PC-0101", "Broad"));
                log.Add(h.Note);
                log.Add(a.Note);
                log.Add(s.Note);
                T.Check(log.Count >= 7, "something was said");
                foreach (string line in log) T.Check(line == null || line.IndexOf("SECRET", StringComparison.Ordinal) < 0, "no query: " + line);
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestHoldCopyHoldsNoAddress()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-h-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string url = "https://contoso.blob.core.windows.net/pv-control/x.json?" + Secret;
                string cache = Path.Combine(dir, "holdfeed.json");
                // A copy as 1.4 wrote it.
                JsonWriter w = new JsonWriter();
                w.Begin(null).Num("schema", 1).Str("fetched", Now.ToString("yyyy-MM-ddTHH:mm:ssZ")).Str("source", url)
                    .Str("feed", "{\"schema\":1,\"generated\":\"2026-12-18T09:30:00Z\",\"holds\":[{\"key\":\"dell:x\",\"reason\":\"r\"}]}").End();
                File.WriteAllText(cache, w.ToString());
                HoldFeedClient client = new HoldFeedClient(cache, delegate { return Now; }, delegate { return new Fails(); }, null);
                HoldFeedResult x = client.Read(url, 14);
                T.Equal("cache", x.Source, "an old copy is still read");
                T.Equal(1, x.Holds.Count, "with its hold");
                T.Check(File.ReadAllText(cache).IndexOf("SECRET", StringComparison.Ordinal) < 0, "and rewritten without the address");
                T.Equal("cache", client.Read(url, 14).Source, "and read again");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestReportCarriesApprovalAndGroup()
        {
            FleetReport r = Pc("PC-0101", "Broad");
            r.AwaitingApproval = 3;
            r.PolicyGroup = "Office";
            string error;
            FleetReport read = FleetReport.Parse(r.ToJson(), out error);
            T.Check(read != null, "read: " + error);
            T.Equal("Office", read.PolicyGroup, "policy group");
            T.Equal((int?)3, read.ToSmartDevice().Status.AwaitingApproval, "waits for approval");
            T.Check(SmartFleet.Filters[SmartFleet.Filters.Length - 1] == "Waits for approval", "filter");
        }

        public static void TestRemoteUsesReportWhenNoHistory()
        {
            RemotePc pc = new RemotePc();
            pc.NewestReport = Ran(Pc("PC-0101", "Broad"), "dell:x", "2.0", FleetReportRecent.Failed).ToJson();
            RemotePcReader.UseReportHistory(pc);
            T.Equal(0, pc.History.Count, "not used while the history could be read");
            pc.Notes.Add(RemotePcReader.HistoryNote);
            RemotePcReader.UseReportHistory(pc);
            T.Check(pc.History.Count == 1 && pc.History[0].Result == "Failed", "the report stands in");
            T.Check(pc.Notes.Contains(RemotePcReader.FromReportNote), "and says so");
        }

        public static void TestCloudAndScript()
        {
            T.Check(CentralLocation.WhatIsAllowed.Contains("blob.core.windows.net"), "the refusal names the cloud");
            T.Equal(CentralLocationKind.Invalid, CentralLocation.KindOf("https://contoso.blob.core.chinacloudapi.cn"), "another cloud");
        }

        public static void TestDemoStore()
        {
            MemoryCentralStore s = DemoCentral.Store();
            CentralReportSet set = CentralReports.Load(s, null, CentralReports.MaxReports, null, CancellationToken.None);
            T.Check(set.Reports.Count > 100 && set.Skipped == 0, "the made-up reports all parse");
            ApprovalDraft a = new ApprovalDraft();
            a.Load(s);
            HoldDraft h = new HoldDraft();
            h.Load(s);
            SettingsDraft c = new SettingsDraft();
            c.Load(s, false);
            T.Check(a.Problem == null && h.Problem == null && c.Problem == null, "the made-up files parse");
        }

        static bool NoDisplay()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY")))
            {
                T.Skip("CentralPageTests: no display, the page is not made");
                return true;
            }
            if (Fonts.Ui == null) Fonts.Init();
            return false;
        }

        public static void TestPageInDemo()
        {
            if (NoDisplay()) return;
            bool? was = DemoMode.Force;
            DemoMode.Force = true;
            try
            {
                using (CentralPage p = new CentralPage())
                {
                    p.Activate(null, null);
                    T.Check(p.Store != null && p.Reports != null && p.Reports.Reports.Count > 100, "the demo store is read");
                    T.Check(p.RoleText.StartsWith("You are a PatchVice admin", StringComparison.Ordinal), "role");
                    for (int tab = CentralPage.TabDevices; tab <= CentralPage.TabSetup; tab++) p.Tab = tab;

                    int approved = p.Approvals.Base.Approved.Count;
                    p.Ask = delegate { return 0; };
                    p.ApproveBulk();
                    T.Check(p.Approvals.Changed, "the bulk approval is a change");
                    T.Equal(approved, p.Approvals.Base.Approved.Count, "nothing is written before Save");
                    p.SaveApprovals();
                    T.Check(!p.Approvals.Changed && p.Approvals.Base.Approved.Count > approved, "saved in memory");

                    p.Tab = CentralPage.TabSettings;
                    p.Scope = "Office";
                    p.Change("RestartDeadlineHours", 24L);
                    T.Check(p.SettingsWarning.Contains("shortens"), "warning: " + p.SettingsWarning);
                    p.TypedAnswer = delegate { return "1"; };
                    p.SaveSettings();
                    T.Check(p.SettingsOfStore.Changed, "a wrong number saves nothing");
                    int n = CentralSettingsEdit.Impact(p.SettingsOfStore.Base, p.SettingsOfStore.Work, p.Reports.Reports).Count;
                    p.TypedAnswer = delegate { return n.ToString(); };
                    p.SaveSettings();
                    T.Check(!p.SettingsOfStore.Changed, "the right number saves");
                    p.AddGroup("Lab");
                    p.AddPc("PC-0123");
                    T.Equal("Lab", p.SettingsOfStore.Work.Devices["PC-0123"], "a typed PC is put in the group");

                    p.Tab = CentralPage.TabSetup;
                    T.Check(p.PolicyValuesText.Length > 0, "policy values");
                    T.Check(p.Script().Length > 100, "Azure script");
                    p.SetupKind = 1;
                    T.Check(p.Script().Length > 100, "share script");
                    T.Equal(7, p.Commands().Count, "commands"); // 1.6 (R): rollout
                }
            }
            finally { DemoMode.Force = was; }
        }

        public static void TestFleetReadsCentralStore()
        {
            if (NoDisplay()) return;
            bool? was = DemoMode.Force;
            DemoMode.Force = true;
            try
            {
                using (FleetPage p = new FleetPage())
                {
                    p.Activate(null, null);
                    // The Fleet page takes made-up data only in a screenshot run.
                    p.GetType().GetField("demo", BindingFlags.Instance | BindingFlags.NonPublic).SetValue(p, true);
                    ComboBox source = (ComboBox)Field(p, "cmbSmartSource");
                    source.SelectedIndex = 1;
                    typeof(FleetPage).GetMethod("ReadSmartStatus", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(p, null);
                    object list = Field(p, "smartList");
                    System.Collections.ICollection all = (System.Collections.ICollection)list.GetType().GetProperty("All").GetValue(list, null);
                    T.Check(all != null && all.Count > 100, "the reports of the store are listed");
                }
            }
            finally { DemoMode.Force = was; }
        }

        static object Field(object o, string name)
        {
            return o.GetType().GetField(name, BindingFlags.Instance | BindingFlags.NonPublic).GetValue(o);
        }
    }
}
