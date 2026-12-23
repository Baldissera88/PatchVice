namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class StatusDropTests
    {
        const string Sas = "https://acct.blob.core.windows.net/pv-status?sv=2021-08-06&si=pcs&sig=ab%2Fcd%3D";

        static string NewFolder()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-drop-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        static FleetReport Report()
        {
            SmartStatus s = new SmartStatus();
            s.Summary = "Nothing waits.";
            s.Enabled = true;
            DeviceInfo d = new DeviceInfo();
            d.ComputerName = "pc-0123"; d.Model = "21HD"; d.Vendor = Vendor.Lenovo;
            return FleetReport.From(s, new SmartState(), d, null, DateTime.Now);
        }

        public static void TestDeviceName()
        {
            T.Equal("PC-0123", StatusDropRules.DeviceName("pc-0123"), "drop name: upper case");
            T.Equal("PC_1___X", StatusDropRules.DeviceName(@"pc.1\..x"), "drop name: other characters");
            T.Equal(63, StatusDropRules.DeviceName(new string('a', 80)).Length, "drop name: at most 63");
            T.Equal(null, StatusDropRules.DeviceName("  "), "drop name: empty");
            T.Check(!StatusDropRules.IsDeviceName("pc") && !StatusDropRules.IsDeviceName("A B") && !StatusDropRules.IsDeviceName("..") && StatusDropRules.IsDeviceName("A_1-B"), "drop name: the rule");
        }

        public static void TestTargets()
        {
            StatusDropTarget t = StatusDropRules.Target(Sas, "PC-0123");
            T.Check(t.Error == null && t.IsHttps, "drop target: a container with a SAS");
            T.Equal("https://acct.blob.core.windows.net/pv-status/PC-0123.json?sv=2021-08-06&si=pcs&sig=ab%2Fcd%3D", t.Address, "drop target: the blob keeps the SAS as written");
            T.Equal(@"\\server\share\status" + Path.DirectorySeparatorChar + "PC-0123.json", StatusDropRules.Target(@"\\server\share\status", "PC-0123").Address, "drop target: a share");
            string[] bad =
            {
                "http://acct.blob.core.windows.net/c?sig=x", "https://acct.blob.core.windows.net:8443/c?sig=x", "https://10.0.0.1/c?sig=x", "https://[::1]/c?sig=x",
                "https://user@acct.blob.core.windows.net/c?sig=x", "https://acct.blob.core.windows.net/c", "https://acct.blob.core.windows.net/?sig=x",
                "https://acct.blob.core.windows.net/c?sig=x#f", "https://acct.blob.core.windows.net/c?xsig=x", "ftp://host/c?sig=x", "status", @"..\status", @"\\?\C:\x", "", null,
                "https://acct.blob.core.windows.net/c?sig=" + new string('a', 2100)
            };
            foreach (string b in bad) T.Check(StatusDropRules.Target(b, "PC").Error != null, "drop target refuses: " + (b == null ? "null" : b.Length > 80 ? b.Substring(0, 80) : b));
            T.Check(StatusDropRules.Target(Sas, "pc/1").Error != null, "drop target: a bad device name");
        }

        public static void TestForLog()
        {
            T.Equal("https://acct.blob.core.windows.net/pv-status", StatusDropRules.ForLog(Sas), "drop log: no query");
            T.Equal("https://host/c", StatusDropRules.ForLog("https://u:p@host/c?sig=1"), "drop log: no user");
            T.Equal(@"\\server\share", StatusDropRules.ForLog(@"\\server\share"), "drop log: a path as it is");
        }

        public static void TestHttpsPutOnce()
        {
            List<string> log = new List<string>(), urls = new List<string>();
            byte[] sent = null;
            int status = 201;
            StatusDropWriter w = new StatusDropWriter(delegate { return Sas; }, delegate (string u, byte[] b) { urls.Add(u); sent = b; return status; }, null, log.Add);
            w.Run(Report());
            T.Equal(1, urls.Count, "drop put: one PUT");
            T.Equal(0, log.Count, "drop put: nothing to log");
            string error;
            T.Check(FleetReport.Parse(Encoding.UTF8.GetString(sent), out error) != null && sent[0] == (byte)'{', "drop put: the report without a mark");
            foreach (int bad in new int[] { 403, 0, 307 })
            {
                log.Clear(); urls.Clear(); status = bad;
                w.Run(Report());
                T.Check(urls.Count == 1 && log.Count == 1 && !log[0].Contains("sig") && !log[0].Contains("ab%2F"), "drop put: one try, one line, no SAS (" + bad + ")");
            }
            log.Clear();
            w = new StatusDropWriter(delegate { return Sas; }, delegate (string u, byte[] b) { throw new IOException("Could not send to " + u); }, null, log.Add);
            w.Run(Report());
            T.Check(log.Count == 1 && !log[0].Contains("sig="), "drop put: a throwing send is one line without the query");
            log.Clear();
            w = new StatusDropWriter(delegate { return "http://host/c?sig=SECRET"; }, delegate (string u, byte[] b) { urls.Add(u); return 201; }, null, log.Add);
            w.Run(Report());
            T.Check(log.Count == 1 && !log[0].Contains("SECRET"), "drop put: a refused address is one line without the secret");
            urls.Clear(); log.Clear();
            new StatusDropWriter(delegate { return null; }, delegate (string u, byte[] b) { urls.Add(u); return 201; }, null, log.Add).Run(Report());
            T.Check(urls.Count == 0 && log.Count == 0, "drop put: no policy, nothing sent");
        }

        public static void TestShareWrite()
        {
            string dir = NewFolder();
            try
            {
                List<string> log = new List<string>();
                string file = Path.Combine(dir, "PC-0123.json");
                File.WriteAllText(file + ".tmp", "left over");
                StatusDropWriter w = new StatusDropWriter(delegate { return dir; }, null, null, log.Add);
                w.Run(Report());
                w.Run(Report());
                T.Equal(0, log.Count, "drop share: written twice");
                T.Check(File.Exists(file) && !File.Exists(file + ".tmp"), "drop share: the file, no tmp left");
                T.Equal(1, FleetReportFolder.Read(dir, null).Count, "drop share: the fleet reads it");
                StatusDropWriter gone = new StatusDropWriter(delegate { return Path.Combine(dir, "nowhere"); }, null, null, log.Add);
                gone.Run(Report());
                T.Equal(1, log.Count, "drop share: a missing folder is one line");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestHistoryKeeps30Days()
        {
            string dir = NewFolder();
            try
            {
                string folder = ReportHistory.FolderFor(dir);
                DateTime now = new DateTime(2026, 12, 16, 17, 0, 0);
                for (int i = 40; i >= 0; i--) ReportHistory.Save(folder, "{}", now.AddDays(-i));
                File.WriteAllText(Path.Combine(folder, "report-old.json"), "keep");
                ReportHistory.Save(folder, "{\"a\":1}", now);
                T.Equal(31, Directory.GetFiles(folder).Length, "report history: 30 days and the file of someone else");
                T.Check(File.Exists(ReportHistory.FileFor(folder, now.AddDays(-29))) && !File.Exists(ReportHistory.FileFor(folder, now.AddDays(-30))), "report history: the edge");
                T.Equal("{\"a\":1}", File.ReadAllText(ReportHistory.FileFor(folder, now)), "report history: the last of the day");
                T.Equal("report-2026-12-16.json", Path.GetFileName(ReportHistory.FileFor(folder, now)), "report history: the name");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestRunKeepsHistoryAndIdentity()
        {
            string dir = NewFolder();
            try
            {
                List<string> log = new List<string>();
                StatusDropWriter w = new StatusDropWriter(delegate { return null; }, null, dir, log.Add);
                w.Run(Report());
                SmartStatus off = new SmartStatus();
                off.Mode = SmartMode.Off;
                DeviceInfo d = new DeviceInfo();
                d.ComputerName = "PC-0123";
                FleetReport r = FleetReport.From(off, null, d, null, DateTime.Now);
                r.Model = null; r.Vendor = null;
                w.Run(r);
                FleetReport last = ReportHistory.Latest(dir);
                T.Check(last != null && last.Mode == "Off" && last.Model == "21HD" && last.Vendor == "Lenovo", "report history: a run without a scan keeps the model");
                T.Equal(0, log.Count, "report history: nothing to log");
                // A folder that cannot be made: one line, and the report is still sent.
                string blocker = Path.Combine(dir, "file");
                File.WriteAllText(blocker, "x");
                int puts = 0;
                new StatusDropWriter(delegate { return Sas; }, delegate (string u, byte[] b) { puts++; return 201; }, Path.Combine(blocker, "Reports"), log.Add).Run(Report());
                T.Check(puts == 1 && log.Count == 1, "report history: a failure does not stop the drop");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestPlanCsv()
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Dell; u.Id = "AB12"; u.Title = "=Audio, driver"; u.Version = "2.0"; u.Kind = UpdateKind.Driver;
            PlannedUpdate p = new PlannedUpdate();
            p.Finding = new UpdateFinding { Update = u, InstalledVersion = "1.0" };
            p.Action = SmartAction.Wait; p.Reason = WaitReason.RingWait; p.Text = "Waits; \"a bit\"."; p.NotBefore = new DateTime(2026, 12, 20, 8, 0, 0);
            SmartStatus s = new SmartStatus();
            s.Items.Add(p);
            string[] lines = PlanCsv.Make(s, ",").Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            T.Equal(2, lines.Length, "plan csv: head and one row");
            T.Equal("State,Why,Title,Kind,Severity,Installed version,New version,What it says,Not before,Restart,Id", lines[0], "plan csv: head");
            T.Check(lines[1].StartsWith("Waits,Waiting period,\"'=Audio, driver\",", StringComparison.Ordinal), "plan csv: why, and no formula: " + lines[1]);
            T.Check(lines[1].Contains("\"Waits; \"\"a bit\"\".\",2026-12-20 08:00,No,AB12"), "plan csv: quotes");
            T.Check(PlanCsv.Make(null, ";").StartsWith("State;Why;", StringComparison.Ordinal), "plan csv: no status");
        }

        public static void TestPolicyValue()
        {
            Func<string, object> was = Policy.SmartSource;
            try
            {
                Policy.SmartSource = delegate (string n) { return n == "StatusDrop" ? (object)"  \\\\server\\status  " : null; };
                T.Equal(@"\\server\status", Policy.StatusDrop, "drop policy: trimmed");
                T.Check(!SmartSettingsReader.AnyPolicy(), "drop policy: it is not a Smart setting");
                Policy.SmartSource = delegate (string n) { return n == "StatusDrop" ? (object)1 : null; };
                T.Equal(null, Policy.StatusDrop, "drop policy: not text");
            }
            finally { Policy.SmartSource = was; }
        }

        // ---------- the agent ----------

        sealed class Store : ISmartStore
        {
            public SmartStatus Status;
            public SmartState Load() { return new SmartState(); }
            public void Save(SmartState s) { }
            public SmartStatus LoadStatus() { return null; }
            public void SaveStatus(SmartStatus s) { Status = s; }
            public TonightRequest LoadTonight() { return null; }
            public void SaveTonight(TonightRequest t) { }
        }

        sealed class Planner : ISmartPlanner
        {
            public SmartPlan Plan(List<UpdateFinding> findings, SmartSettings s, SmartState st, SmartSignals sig, DeviceInfo d)
            {
                SmartPlan p = new SmartPlan();
                foreach (UpdateFinding f in findings) p.Items.Add(new PlannedUpdate { Finding = f, Action = SmartAction.InstallNow });
                return p;
            }
        }

        sealed class Signals : ISmartSignalsSource
        {
            public SmartSignals Read() { return new SmartSignals(); }
            public List<UserChoice> Choices { get { return new List<UserChoice>(); } }
        }

        sealed class Devices : ISmartDevices { public List<ProblemDevice> ReadProblems() { return new List<ProblemDevice>(); } }

        sealed class Sys : ISmartSystem
        {
            public DateTime Now { get { return new DateTime(2026, 12, 16, 17, 30, 0); } }
            public string StartRestart(int seconds, string comment) { return null; }
            public void ClearRebootMarker() { }
            public void AddHistory(string title, string message) { }
            public string CancelRestart() { return null; }
            public string ScheduleTonight(DateTime at) { return null; }
            public void RemoveTonight() { }
        }

        sealed class Reg : ISmartRegistry { public void Write(Dictionary<string, object> v) { } }
        sealed class Lock : ISmartLock { public bool TryEnter() { return true; } public void Release() { } }

        static SmartAgentDeps Deps(SmartMode mode, List<string> log)
        {
            SmartAgentDeps d = new SmartAgentDeps();
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Pilot);
            s.Enabled = true;
            s.Mode = mode;
            d.Settings = delegate { return s; };
            d.Store = new Store();
            d.Planner = new Planner();
            d.Signals = new Signals();
            d.Devices = new Devices();
            d.System = new Sys();
            d.Registry = new Reg();
            d.Lock = new Lock();
            d.Log = log.Add;
            d.Scan = delegate
            {
                ScanResult r = new ScanResult();
                r.Device = new DeviceInfo { ComputerName = "PC-0123", Model = "21HD", Vendor = Vendor.Lenovo };
                CatalogUpdate u = new CatalogUpdate { Vendor = Vendor.Lenovo, Id = "n3x", Title = "Audio driver", Version = "2" };
                r.Findings.Add(new UpdateFinding { Update = u, State = UpdateState.Available });
                return r;
            };
            return d;
        }

        public static void TestAgentDropsInEveryKindOfRun()
        {
            List<string> log = new List<string>();
            List<FleetReport> got = new List<FleetReport>();
            SmartAgentDeps d = Deps(SmartMode.ReportOnly, log);
            d.StatusDrop = got.Add;
            T.Equal(SmartAgent.ExitOk, SmartAgent.RunCycle(d), "drop agent: report only runs");
            T.Check(got.Count == 1 && got[0].Mode == "ReportOnly" && got[0].Items.Count == 1 && got[0].Device == "PC-0123" && got[0].Schedule == "Weekly",
                "drop agent: report only sends the plan");
            got.Clear();
            d = Deps(SmartMode.Off, log);
            d.StatusDrop = got.Add;
            SmartAgent.RunCycle(d);
            T.Check(got.Count == 1 && got[0].Mode == "Off" && !got[0].On, "drop agent: a run with Smart updates off");
            got.Clear();
            d = Deps(SmartMode.ReportOnly, log);
            d.StatusDrop = got.Add;
            d.Scan = delegate { throw new InvalidOperationException("no catalog"); };
            T.Equal(SmartAgent.ExitError, SmartAgent.RunCycle(d), "drop agent: a failed scan");
            T.Check(got.Count == 1 && got[0].Error.Contains("no catalog"), "drop agent: the failed scan is reported");
            got.Clear();
            d = Deps(SmartMode.ReportOnly, log);
            d.StatusDrop = got.Add;
            d.Signals = null;
            T.Equal(SmartAgent.ExitError, SmartAgent.RunCycle(d), "drop agent: a run that breaks");
            T.Check(got.Count == 1 && got[0].Ring == "Pilot" && got[0].Error.Length > 0, "drop agent: the broken run is reported");
        }

        public static void TestThrowingDropKeepsTheResult()
        {
            List<string> log = new List<string>();
            SmartAgentDeps d = Deps(SmartMode.ReportOnly, log);
            d.StatusDrop = delegate (FleetReport r) { throw new IOException("Could not send to " + Sas); };
            T.Equal(SmartAgent.ExitOk, SmartAgent.RunCycle(d), "drop agent: a throwing drop keeps the exit code");
            List<string> lines = log.FindAll(delegate (string l) { return l.Contains("status report"); });
            T.Check(lines.Count == 1 && !lines[0].Contains("sig="), "drop agent: one line without the query");
            T.Check(((Store)d.Store).Status.LastError == null, "drop agent: the status of the run is unchanged");
            d = Deps(SmartMode.ReportOnly, log);
            d.StatusDrop = delegate (FleetReport r) { throw new IOException("x"); };
            d.Scan = delegate { return null; };
            T.Equal(SmartAgent.ExitError, SmartAgent.RunCycle(d), "drop agent: a failed scan stays failed");
        }
    }
}
