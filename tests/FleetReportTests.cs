namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class FleetReportTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 17, 30, 0);

        static PlannedUpdate Planned(string id, string text)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Lenovo; u.Id = id; u.Title = "Audio driver"; u.Kind = UpdateKind.Driver; u.Version = "6.0.9.2"; u.Severity = Severity.Critical;
            UpdateFinding f = new UpdateFinding();
            f.Update = u; f.InstalledVersion = "6.0.9.1"; f.State = UpdateState.Available;
            PlannedUpdate p = new PlannedUpdate();
            p.Finding = f; p.Action = SmartAction.Wait; p.Reason = WaitReason.RingWait; p.Text = text; p.NotBefore = Now.AddDays(3); p.NeedsRestart = true;
            return p;
        }

        static HistoryEntry Event(string id, string result, int daysAgo)
        {
            HistoryEntry e = new HistoryEntry();
            e.Time = Now.AddDays(-daysAgo); e.Vendor = "Lenovo"; e.Id = id; e.Title = "Update " + id; e.ToVersion = "2.0"; e.Kind = "Driver"; e.Result = result;
            return e;
        }

        static DeviceInfo Device()
        {
            DeviceInfo d = new DeviceInfo();
            d.ComputerName = "pc-0123"; d.Vendor = Vendor.Lenovo; d.Model = "21HD"; d.FriendlyModel = "ThinkPad T14 Gen 4";
            d.SerialNumber = "PF4XYZ99"; d.BiosVersion = "1.43"; d.OsBuild = 26100; d.OsRevision = 2033;
            return d;
        }

        static SmartStatus Status()
        {
            SmartStatus s = new SmartStatus();
            s.Enabled = true; s.Ring = Ring.Early; s.Mode = SmartMode.On; s.Waiting = 1; s.Installed = 2; s.Held = 3;
            s.Summary = "Installed 2 updates this run."; s.NextWindowStart = Now.AddDays(1);
            s.Items.Add(Planned("n3x", "Waits 3 days after the release."));
            UpdateSourceConflict c = new UpdateSourceConflict();
            c.Source = "LenovoVantage"; c.Text = "Lenovo Vantage installs drivers."; c.Evidence = @"C:\Users\anna.berg\AppData\vantage.exe";
            s.Conflicts.Add(c);
            return s;
        }

        static SmartState State()
        {
            SmartState st = new SmartState();
            st.RestartPendingSince = Now.AddHours(-2);
            st.RestartDeadline = Now.AddDays(2);
            return st;
        }

        static FleetReport Sample()
        {
            List<HistoryEntry> h = new List<HistoryEntry>();
            h.Add(Event("ok", "Success", 1));
            h.Add(Event("bad", "Failed", 2));
            h.Add(Event("back", "Success", 5));
            h.Add(Event("back", "RolledBack", 4));
            h.Add(Event("fixed", "Failed", 6));
            h.Add(Event("fixed", "SuccessReboot", 3));
            h.Add(Event("old", "Success", 46)); // 1.6 (R): older than the 45 days
            h.Add(Event("skip", "Skipped", 1));
            HistoryEntry smart = Event("smart", "Success", 1);
            smart.Kind = "smart";
            h.Add(smart);
            return FleetReport.From(Status(), State(), Device(), h, Now, RestartSchedule.Weekly);
        }

        public static void TestFromAndJsonRoundTrip()
        {
            FleetReport r = Sample();
            T.Equal("PC-0123", r.Device, "report: device name is upper case");
            T.Equal(null, r.AwaitingApproval, "report: awaiting approval is left to part A");
            T.Equal(6, r.Recent.Count, "report: installs and failures of 45 days only");
            string json = r.ToJson();
            T.Check(json.Contains("\"written\": \"" + Now.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ") + "\""), "report: written is UTC with Z");
            T.Check(!json.Contains("awaitingApproval"), "report: no awaitingApproval when not known");
            string error;
            FleetReport b = FleetReport.Parse(json, out error);
            T.Check(b != null, "report: parses: " + error);
            T.Equal("ThinkPad T14 Gen 4", b.Model, "report: model");
            T.Equal("Lenovo", b.Vendor, "report: vendor");
            T.Equal("26100.2033", b.Os, "report: os build");
            T.Equal("1.43", b.Bios, "report: bios");
            T.Equal("Weekly", b.Schedule, "report: schedule");
            T.Equal("LenovoVantage", string.Join(",", b.Conflicts.ToArray()), "report: source ids");
            T.Equal(1, b.Items.Count, "report: one item");
            T.Equal("Lenovo:n3x", b.Items[0].Key, "report: item key");
            T.Equal("RingWait", b.Items[0].Reason, "report: item reason");
            T.Equal("6.0.9.1", b.Items[0].InstalledVersion, "report: installed version");
            T.Check(b.Items[0].NeedsRestart && b.Items[0].NotBefore == Now.AddDays(3).ToUniversalTime(), "report: not before in UTC");
            T.Equal(json, b.ToJson(), "report: the same text again");
            b.AwaitingApproval = 4;
            T.Equal(4, FleetReport.Parse(b.ToJson(), out error).AwaitingApproval, "report: awaiting approval round trip");
        }

        public static void TestToSmartDevice()
        {
            string error;
            FleetReport r = FleetReport.Parse(Sample().ToJson(), out error);
            SmartDevice d = r.ToSmartDevice();
            T.Equal("PC-0123", d.Name, "report device: name");
            T.Equal("", d.User, "report device: no user");
            T.Equal(Now.ToUniversalTime(), d.LastReport, "report device: last report in UTC");
            Pv1Status s = d.Status;
            T.Equal(Now, s.Run, "report device: run in local time");
            T.Equal(Now.AddDays(2), s.Deadline, "report device: deadline in local time");
            T.Equal("Early", s.Ring, "report device: ring");
            T.Equal("On", s.Mode, "report device: mode");
            T.Check(s.On == true && s.RestartPending == true, "report device: flags");
            T.Equal("lenovo:bad,lenovo:back", Join(s.FailedKeys), "report device: failed keys");
            T.Equal("lenovo:ok,lenovo:fixed,lenovo:back", Join(s.InstalledKeys), "report device: installed keys");
            T.Check(SmartFleet.HasConflicts(d) && SmartFleet.IsRestart(d) && !SmartFleet.IsStale(d, Now.ToUniversalTime()), "report device: the Fleet filters work");
            T.Check(SmartFleet.IsOverdue(d, Now.AddDays(3)), "report device: overdue after the deadline");
        }

        static string Join(List<string> l) { return l == null ? null : string.Join(",", l.ToArray()); }

        public static void TestStateFailuresAndHealth()
        {
            SmartState st = new SmartState();
            st.Failures["Lenovo:x1"] = 2;
            st.LastFailure["Lenovo:x1"] = Now.AddDays(-1);
            HealthFinding h = new HealthFinding();
            h.CheckedAt = Now.AddDays(-2);
            h.Update = new TouchedUpdate { Vendor = Vendor.Dell, Id = "AB12", Title = "Dock firmware" };
            st.Health.Add(h);
            FleetReport r = FleetReport.From(new SmartStatus(), st, null, null, Now);
            T.Equal("lenovo:x1,dell:ab12", Join(r.ToSmartDevice().Status.FailedKeys), "report: failures and health findings of the state count");
            T.Check(StatusDropRules.IsDeviceName(r.Device), "report: a name without a device");
            T.Check(r.Model == null && !r.RestartPending && r.Deadline == null, "report: nothing made up");
        }

        public static void TestNothingPrivate()
        {
            const string sas = "https://acct.blob.core.windows.net/pv-status?sv=2021&sig=SECRETSIG%3D";
            string nasty = "Failed for CONTOSO\\anna.berg (anna.berg@contoso.example) at 10.1.2.3 and fe80::1ff:fe23:4567:890a%12, serial PF4XYZ99, " +
                @"C:\Users\anna.berg\AppData\Local\x.log S-1-5-21-111-222-333-1001 " + sas + " https://bob:pw@host.contoso.example/a?token=abc ?sig=LOOSE Service Tag: 9XK2TT4";
            SmartStatus s = Status();
            s.LastError = nasty;
            s.Summary = nasty;
            s.Items.Clear();
            s.Items.Add(Planned("p1", "The install failed: " + nasty));
            s.Items[0].Finding.Update.Title = "Driver " + sas;
            s.Conflicts[0].Text = nasty;
            s.Conflicts[0].Fix = nasty;
            s.Conflicts[0].Evidence = nasty;
            HistoryEntry e = Event("p1", "Failed", 1);
            e.Message = nasty; e.LogFile = @"C:\Users\anna.berg\x.log"; e.Computer = "PC-0123"; e.Title = "Driver " + sas;
            List<HistoryEntry> h = new List<HistoryEntry>();
            h.Add(e);
            string json = FleetReport.From(s, State(), Device(), h, Now).ToJson();
            foreach (string bad in new string[] { "anna", "contoso.example\\", "10.1.2.3", "fe80", "PF4XYZ99", "9XK2TT4", "SECRETSIG", "LOOSE", "abc", "bob:", "S-1-5-21", "@contoso" })
                T.Check(json.IndexOf(bad, StringComparison.OrdinalIgnoreCase) < 0, "report: does not hold " + bad);
            T.Check(json.Contains("https://acct.blob.core.windows.net/pv-status"), "report: the address stays without its query");
        }

        public static void TestScrubKeepsOrdinaryText()
        {
            string t = "Waits for the window at 17:00:00 on HKLM\\SOFTWARE\\PatchVice, PCI\\VEN_8086&DEV_1, version 1.2.3.4, installed 31.0.101.4502.";
            T.Equal(t, ReportScrub.Text(t, 400, "PF4XYZ99"), "report: ordinary text is kept");
            T.Equal("Installed 6.0.9.1, address (address).", ReportScrub.Text("Installed 6.0.9.1, address 6.0.9.7.", 400, null, "6.0.9.1"), "report: known versions stay");
            T.Equal("ab", ReportScrub.Line("ab\uD83D\uDE00", 3), "report: a cut never leaves half a character");
        }

        public static void TestCaps()
        {
            SmartStatus s = Status();
            s.Items.Clear();
            for (int i = 0; i < 300; i++) s.Items.Add(Planned("u" + i, new string('é', 900)));
            s.LastError = new string('x', 5000);
            s.Summary = new string('y', 5000);
            List<HistoryEntry> h = new List<HistoryEntry>();
            for (int i = 0; i < 150; i++) h.Add(Event("h" + i, "Success", 1));
            FleetReport r = FleetReport.From(s, State(), Device(), h, Now);
            T.Equal(200, r.Items.Count, "report: at most 200 items");
            T.Equal(100, r.Recent.Count, "report: at most 100 recent");
            T.Check(r.Items[0].Text.Length == 400 && r.Error.Length == 500 && r.Summary.Length == 600, "report: texts are cut");
            string json = r.ToJson();
            T.Check(Encoding.UTF8.GetByteCount(json) <= FleetReport.MaxBytes, "report: at most 256 KB");
            foreach (FleetReportItem i in r.Items) { i.Text = new string('€', 400); i.Title = new string('€', 200); i.Key = new string('€', 200); }
            json = r.ToJson();
            string error;
            T.Check(Encoding.UTF8.GetByteCount(json) <= FleetReport.MaxBytes, "report: still at most 256 KB with wide characters");
            FleetReport b = FleetReport.Parse(json, out error);
            T.Check(b != null && b.Items.Count < 200 && b.Items.Count > 50, "report: the last items are left out: " + error);
        }

        const string Head = "{\"schema\":1,\"device\":\"PC-0123\",\"written\":\"2026-12-16T10:00:00Z\"";

        public static void TestParserRefusesBadShapes()
        {
            string error;
            T.Check(FleetReport.Parse(Head + "}", out error) != null, "report parser: the smallest report");
            T.Check(FleetReport.Parse("\uFEFF" + Head + ",\"later\":{\"a\":1}}\r\n", out error) != null, "report parser: mark and unknown names");
            StringBuilder many = new StringBuilder();
            for (int i = 0; i < 201; i++) many.Append(i > 0 ? "," : "").Append("{\"key\":\"a:b\"}");
            StringBuilder recent = new StringBuilder();
            for (int i = 0; i < 101; i++) recent.Append(i > 0 ? "," : "").Append("{\"key\":\"a:b\",\"when\":\"2026-12-16T10:00:00Z\",\"result\":\"failed\"}");
            string[] bad =
            {
                "", "x", "[]", "1", "{", Head, Head + "} x", Head + "}{}",
                "{\"device\":\"A\",\"written\":\"2026-12-16T10:00:00Z\"}",
                "{\"schema\":2,\"device\":\"A\",\"written\":\"2026-12-16T10:00:00Z\"}",
                "{\"schema\":\"1\",\"device\":\"A\",\"written\":\"2026-12-16T10:00:00Z\"}",
                "{\"schema\":1,\"written\":\"2026-12-16T10:00:00Z\"}",
                "{\"schema\":1,\"device\":\"\",\"written\":\"2026-12-16T10:00:00Z\"}",
                "{\"schema\":1,\"device\":5,\"written\":\"2026-12-16T10:00:00Z\"}",
                "{\"schema\":1,\"device\":\"" + new string('A', 64) + "\",\"written\":\"2026-12-16T10:00:00Z\"}",
                "{\"schema\":1,\"device\":\"A\"}",
                "{\"schema\":1,\"device\":\"A\",\"written\":\"2026-12-16 10:00\"}",
                "{\"schema\":1,\"device\":\"A\",\"written\":\"1990-01-01T00:00:00Z\"}",
                Head + ",\"mode\":\"Sometimes\"}",
                Head + ",\"ring\":\"Late\"}",
                Head + ",\"schedule\":7}",
                Head + ",\"on\":\"true\"}",
                Head + ",\"waiting\":-1}",
                Head + ",\"waiting\":1.5}",
                Head + ",\"held\":\"3\"}",
                Head + ",\"installed\":100001}",
                Head + ",\"deadline\":\"soon\"}",
                Head + ",\"error\":\"" + new string('e', 501) + "\"}",
                Head + ",\"error\":\"a\\nb\"}",
                Head + ",\"model\":{}}",
                Head + ",\"conflicts\":\"x\"}",
                Head + ",\"conflicts\":[1]}",
                Head + ",\"conflicts\":[\"a b\"]}",
                Head + ",\"conflicts\":[\"a\",\"b\",\"c\",\"d\",\"e\",\"f\",\"g\",\"h\",\"i\",\"j\",\"k\"]}",
                Head + ",\"items\":{}}",
                Head + ",\"items\":[1]}",
                Head + ",\"items\":[{}]}",
                Head + ",\"items\":[{\"key\":\"a:b\",\"needsRestart\":1}]}",
                Head + ",\"items\":[{\"key\":\"a:b\",\"notBefore\":5}]}",
                Head + ",\"items\":[" + many + "]}",
                Head + ",\"recent\":[{\"key\":\"a:b\",\"result\":\"failed\"}]}",
                Head + ",\"recent\":[{\"key\":\"a:b\",\"when\":\"2026-12-16T10:00:00Z\"}]}",
                Head + ",\"recent\":[{\"key\":\"a:b\",\"when\":\"2026-12-16T10:00:00Z\",\"result\":\"maybe\"}]}",
                Head + ",\"recent\":[{\"when\":\"2026-12-16T10:00:00Z\",\"result\":\"failed\"}]}",
                Head + ",\"recent\":[" + recent + "]}",
                Head + ",\"x\":\"" + new string('a', FleetReport.MaxBytes) + "\"}"
            };
            foreach (string t in bad)
                T.Check(FleetReport.Parse(t, out error) == null && !string.IsNullOrEmpty(error), "report parser refuses: " + (t.Length > 120 ? t.Substring(0, 120) : t));
        }

        static string NewFolder()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-report-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        static string Json(string device, string written)
        {
            return "{\"schema\":1,\"device\":\"" + device + "\",\"written\":\"" + written + "\"}";
        }

        public static void TestFolderRead()
        {
            string dir = NewFolder();
            try
            {
                File.WriteAllText(Path.Combine(dir, "PC-B.json"), Json("PC-B", "2026-12-16T10:00:00Z"));
                File.WriteAllText(Path.Combine(dir, "PC-A.json"), Json("PC-OTHER", "2026-12-16T10:00:00Z"));
                File.WriteAllText(Path.Combine(dir, "BAD.json"), "{");
                File.WriteAllText(Path.Combine(dir, "BIG.json"), Json("BIG", "2026-12-16T10:00:00Z") + new string(' ', FleetReport.MaxBytes));
                File.WriteAllBytes(Path.Combine(dir, "BIN.json"), new byte[] { 0xff, 0xfe, 0xc0 });
                File.WriteAllText(Path.Combine(dir, "not a pc.json"), Json("X", "2026-12-16T10:00:00Z"));
                File.WriteAllText(Path.Combine(dir, "PC-C.json.tmp"), Json("PC-C", "2026-12-16T10:00:00Z"));
                File.WriteAllText(Path.Combine(dir, "notes.txt"), "x");
                List<string> notes = new List<string>();
                List<FleetReport> l = FleetReportFolder.Read(dir, notes);
                T.Equal(2, l.Count, "report folder: the good files only");
                T.Equal("PC-A", l[0].Device, "report folder: named by the file name");
                T.Equal("PC-B", l[1].Device, "report folder: sorted");
                T.Check(notes.Contains("4 files were skipped."), "report folder: notes count the skipped files");
                List<string> n2 = new List<string>();
                T.Check(FleetReportFolder.Read(dir, n2, 1).Count <= 1 && string.Join(" ", n2.ToArray()).Contains("first 1 files"), "report folder: the file cap");
                T.Equal(20000, FleetReportFolder.MaxFiles, "report folder: at most 20000 files");
                List<string> n3 = new List<string>();
                T.Equal(0, FleetReportFolder.Read(Path.Combine(dir, "nowhere"), n3).Count, "report folder: a missing folder");
                T.Equal(1, n3.Count, "report folder: and says so");
                T.Equal(2, FleetReportFolder.Read(dir, null).Count, "report folder: notes may be null");
            }
            finally { Directory.Delete(dir, true); }
        }
    }
}
