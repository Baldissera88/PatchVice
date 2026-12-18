namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class VendorSwitchTests
    {
        const string DellSched = @"SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule";
        const string DellGeneral = @"SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\General";
        const string SuSched = @"SOFTWARE\WOW6432Node\Lenovo\System Update\Preferences\UserSettings\Scheduler";
        const string Vantage = @"SOFTWARE\Policies\Lenovo\Commercial Vantage";

        sealed class Reg : IConflictRegistry
        {
            public Dictionary<string, object> V = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public void Set(string path, string name, object v) { V[path + "|" + name] = v; }
            public object Get(string path, string name) { object v; return V.TryGetValue(path + "|" + name, out v) ? v : null; }
            public List<string> ValueNames(string path)
            {
                List<string> l = new List<string>();
                foreach (string k in V.Keys) if (k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)) l.Add(k.Substring(path.Length + 1));
                return l;
            }
            public bool KeyExists(string path) { foreach (string k in V.Keys) if (k.StartsWith(path, StringComparison.OrdinalIgnoreCase)) return true; return false; }
        }

        sealed class TaskNames : IConflictTasks
        {
            public List<string> L = new List<string>();
            public List<string> Names() { return L; }
        }

        sealed class Apps : IConflictApps
        {
            public List<InstalledApp> L = new List<InstalledApp>();
            public void Add(string name, string key, string publisher)
            {
                InstalledApp a = new InstalledApp(); a.Name = name; a.Key = key; a.Publisher = publisher; a.Version = "1.0";
                L.Add(a);
            }
            public List<InstalledApp> Apps2() { return L; }
            List<InstalledApp> IConflictApps.Apps() { return L; }
        }

        sealed class FakeTasks : ITaskControl
        {
            public Dictionary<string, bool> T = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            public List<string> Log = new List<string>();
            public HashSet<string> Fail = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<SwitchTask> List()
            {
                List<SwitchTask> l = new List<SwitchTask>();
                foreach (KeyValuePair<string, bool> kv in T) { SwitchTask t = new SwitchTask(); t.Path = kv.Key; t.Enabled = kv.Value; l.Add(t); }
                return l;
            }
            public bool SetEnabled(string path, bool enabled, out string error)
            {
                error = null;
                if (Fail.Contains(path)) { error = "access denied"; return false; }
                Log.Add((enabled ? "enable " : "disable ") + path);
                T[path] = enabled;
                return true;
            }
        }

        sealed class FakeServices : IServiceControl
        {
            public Dictionary<string, string> S = new Dictionary<string, string>();
            public List<string> Log = new List<string>();
            public string StartType(string name) { string v; return S.TryGetValue(name, out v) ? v : null; }
            public bool SetStartType(string name, string startType, out string error)
            {
                error = null;
                Log.Add(name + " -> " + startType);
                S[name] = startType;
                return true;
            }
        }

        sealed class MemStore : ISwitchStore
        {
            public string Text;
            public int Writes;
            public bool FailWrite;
            public string Read() { return Text; }
            public void Write(string text) { if (FailWrite) throw new IOException("disk full"); Text = text; Writes++; }
            public void Delete() { Text = null; }
        }

        static readonly DateTime Now = new DateTime(2026, 3, 5, 10, 30, 0);

        static Reg DellReg()
        {
            Reg r = new Reg();
            r.Set(DellSched, "ScheduleMode", "Weekly");
            r.Set(DellSched, "AutomationMode", "DownloadInstallAndNotify");
            r.Set(DellGeneral, "UpdateType", "bios,firmware,driver");
            r.Set(DellGeneral, "UpdateSeverity", "security,critical,recommended");
            return r;
        }

        static SwitchReport DellReport(Reg reg, TaskNames tasks, FakeServices sv, bool servicesAllowed)
        {
            Apps apps = new Apps();
            apps.Add("Dell Command | Update for Windows Universal", "{6B5E1D8D-4A4F-4C8F-A0B0-3A5E2F7C1D11}", "Dell Inc.");
            return VendorSwitch.Build(Vendor.Dell, reg, tasks, apps, null, servicesAllowed, sv ?? new FakeServices());
        }

        public static void TestTaskNames()
        {
            T.Equal(SmartConflicts.LenovoSystemUpdate, VendorSwitch.ToolOfTask(@"\TVT\TVSUUpdateTask"), "tasks: System Update");
            T.Equal(SmartConflicts.LenovoVantage, VendorSwitch.ToolOfTask(@"\Lenovo\Vantage\Schedule\VantageUpdateCheck"), "tasks: Vantage update");
            T.Equal(SmartConflicts.DellCommandUpdate, VendorSwitch.ToolOfTask(@"\Dell\CommandUpdate\Dell Command Update"), "tasks: Dell");
            T.Equal(SmartConflicts.HpImageAssistant, VendorSwitch.ToolOfTask(@"\HP\HPIA Weekly Analyze"), "tasks: HPIA");
            T.Equal(SmartConflicts.LenovoThinInstaller, VendorSwitch.ToolOfTask(@"\Corp\ThinInstaller nightly"), "tasks: Thin Installer");
            T.Check(VendorSwitch.ToolOfTask(@"\Microsoft\Windows\WindowsUpdate\Scheduled Start") == null, "tasks: Windows Update is never touched");
            T.Check(VendorSwitch.ToolOfTask(@"\Lenovo\Vantage\Schedule\Telemetry") == null, "tasks: a Vantage task that is not an update stays");
            T.Check(VendorSwitch.ToolOfTask(@"\PatchVice\Agent") == null, "tasks: PatchVice's own task is not a vendor task");
            T.Check(VendorSwitch.ToolOfTask("") == null && VendorSwitch.ToolOfTask(null) == null, "tasks: empty");
        }

        public static void TestReportMapping()
        {
            TaskNames tn = new TaskNames();
            tn.L.Add(@"\Dell\CommandUpdate\Dell Command Update");
            tn.L.Add(@"\Microsoft\Windows\Defrag\ScheduledDefrag");
            SwitchReport r = DellReport(DellReg(), tn, null, false);
            T.Check(r.AnyVendorTool, "report: Dell Command Update found");
            T.Equal(RestartSchedule.Weekly, r.Suggestion.Schedule, "report: weekly schedule");
            T.Check(r.Suggestion.KindsGiven && r.Suggestion.Kinds.Contains(UpdateKind.Bios) && r.Suggestion.Kinds.Contains(UpdateKind.Driver) && r.Suggestion.Kinds.Contains(UpdateKind.Firmware) && !r.Suggestion.Kinds.Contains(UpdateKind.Software), "report: kinds from the update types");
            T.Equal(true, r.Suggestion.AllowBios, "report: BIOS allowed when Dell installs it");
            T.Equal(false, r.Suggestion.IncludeOptional, "report: no optional updates");
            T.Equal(1, r.Tasks.Count, "report: one vendor task, the Defrag task is not one");
            T.Check(r.RegText.Contains("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Policies\\PatchVice\\Smart]") && r.RegText.Contains("\"RestartSchedule\"=\"Weekly\"") && r.RegText.Contains("\"Kinds\"=\"bios,driver,firmware\"") && r.RegText.Contains("\"AllowBios\"=dword:00000001"), "report: .reg text");
            T.Check(r.RegText.Contains("\"SmartMode\"=\"ReportOnly\""), "report: .reg starts in report only mode");
            T.Check(r.PolicyText.Contains("RestartSchedule = Weekly") && r.PolicyText.Contains("AllowBios = Enabled") && r.PolicyText.Contains("IncludeOptional = Disabled"), "report: policy text");
            T.Check(ReportHasSetting(r, "ScheduleMode", false), "report: known name is not marked uncertain");
            T.Check(ReportHasSetting(r, "UpdateType", true), "report: guessed name is marked");
            T.Equal("msiexec.exe /x {6B5E1D8D-4A4F-4C8F-A0B0-3A5E2F7C1D11} /qn /norestart", r.Tools[0].UninstallText, "report: uninstall text from the product code (never run)");
            T.Check(VendorSwitch.ReportText(r).Contains("disable task \\Dell\\CommandUpdate\\Dell Command Update"), "report: text lists what would change");
        }

        static bool ReportHasSetting(SwitchReport r, string name, bool uncertain)
        {
            foreach (SwitchTool t in r.Tools)
                foreach (SwitchSetting s in t.Settings)
                    if (s.Name == name && s.Uncertain == uncertain) return true;
            return false;
        }

        public static void TestDailyMonthlyAndManual()
        {
            Reg r = new Reg();
            r.Set(DellSched, "ScheduleMode", "Daily");
            T.Equal(RestartSchedule.Daily, DellReport(r, new TaskNames(), null, false).Suggestion.Schedule, "daily");
            r = new Reg();
            r.Set(DellSched, "ScheduleMode", "Monthly");
            T.Equal(RestartSchedule.Monthly, DellReport(r, new TaskNames(), null, false).Suggestion.Schedule, "monthly");
            r = new Reg();
            r.Set(DellSched, "ScheduleMode", "ManualUpdates");
            SwitchReport m = DellReport(r, new TaskNames(), null, false);
            T.Check(m.Suggestion.Schedule == null, "manual: no schedule to carry over");
            T.Check(m.Services.Count == 0, "manual: Dell is not the scheduler, its service stays");
            // The policy wins over the local value.
            r = new Reg();
            r.Set(@"SOFTWARE\Policies\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule", "ScheduleMode", "Monthly");
            r.Set(DellSched, "ScheduleMode", "Daily");
            T.Equal(RestartSchedule.Monthly, DellReport(r, new TaskNames(), null, false).Suggestion.Schedule, "policy wins over the local setting");
        }

        public static void TestLenovoReport()
        {
            Reg r = new Reg();
            r.Set(SuSched, "SchedulerFreq", "WEEKLY");
            r.Set(Vantage, "AutoUpdateEnabled", 1);
            Apps apps = new Apps();
            apps.Add("Lenovo System Update", "{GUID-NOT}", "Lenovo");
            apps.Add("Lenovo Commercial Vantage", "x", "Lenovo");
            TaskNames tn = new TaskNames();
            tn.L.Add(@"\TVT\TVSUUpdateTask");
            SwitchReport rep = VendorSwitch.Build(Vendor.Lenovo, r, tn, apps, null, false, new FakeServices());
            T.Equal(RestartSchedule.Weekly, rep.Suggestion.Schedule, "lenovo: weekly from System Update");
            T.Check(rep.Tools.Count >= 2, "lenovo: System Update and Vantage listed");
            T.Equal(1, rep.Tasks.Count, "lenovo: the update task");
            T.Check(rep.Tools[0].UninstallText.Contains("Installed apps"), "lenovo: uninstall hint without a product code");
            T.Check(!rep.Services.Exists(delegate (SwitchService s) { return true; }), "lenovo: no service is ever targeted");
        }

        public static void TestHpReport()
        {
            Apps apps = new Apps();
            apps.Add("HP Support Assistant", "{x}", "HP Inc.");
            SwitchReport rep = VendorSwitch.Build(Vendor.HP, new Reg(), new TaskNames(), apps, null, false, new FakeServices());
            T.Check(rep.AnyVendorTool && rep.Tools[0].Notes.Count > 0, "hp: HP Support Assistant noted");
            T.Check(!rep.Suggestion.Any, "hp: nothing to carry over");
            T.Check(VendorSwitch.ReportText(rep).Contains("nothing to carry over"), "hp: text says so");
            SwitchReport none = VendorSwitch.Build(Vendor.HP, new Reg(), new TaskNames(), new Apps(), null, false, new FakeServices());
            T.Check(!none.AnyVendorTool && none.Notes.Count == 1, "none: says no tool found");
        }

        public static void TestDellExportSettings()
        {
            Apps apps = new Apps();
            apps.Add("Dell Command | Update", "{1}", "Dell");
            SwitchReport r = VendorSwitch.Build(Vendor.Dell, new Reg(), new TaskNames(), apps, VendorFx.Fixture("dcu-settings-export.xml"), false, new FakeServices());
            T.Equal(RestartSchedule.Weekly, r.Suggestion.Schedule, "export: schedule from the exported file");
            T.Check(r.Suggestion.KindsGiven && r.Suggestion.Kinds.Contains(UpdateKind.Bios), "export: kinds from the exported file");
            SwitchReport bad = VendorSwitch.Build(Vendor.Dell, new Reg(), new TaskNames(), apps, "<<not xml", false, new FakeServices());
            T.Check(bad.Tools[0].Notes.Exists(delegate (string n) { return n.Contains("could not be read"); }), "export: a bad file is noted");
        }

        public static void TestBiosPolicyWins()
        {
            Func<string, object> old = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return n == "DisableBiosUpdates" ? (object)1 : null; };
                SwitchReport r = DellReport(DellReg(), new TaskNames(), null, false);
                T.Equal(false, r.Suggestion.AllowBios, "bios policy: BIOS stays off");
                T.Check(r.RegText.Contains("\"AllowBios\"=dword:00000000"), "bios policy: in the .reg too");
            }
            finally { Policy.Source = old; }
        }

        static FakeTasks TasksWith(params string[] enabled)
        {
            FakeTasks t = new FakeTasks();
            foreach (string e in enabled) t.T[e] = true;
            t.T[@"\Microsoft\Windows\Defrag\ScheduledDefrag"] = true;
            return t;
        }

        static SwitchReport ReportFor(FakeTasks ft, FakeServices sv, bool servicesAllowed)
        {
            TaskNames tn = new TaskNames();
            foreach (string k in ft.T.Keys) tn.L.Add(k);
            return DellReport(DellReg(), tn, sv, servicesAllowed);
        }

        public static void TestApplyRefusals()
        {
            FakeTasks ft = TasksWith(@"\Dell\CommandUpdate\Dell Command Update");
            MemStore st = new MemStore();
            SwitchReport rep = ReportFor(ft, new FakeServices(), false);
            SwitchOutcome o = VendorSwitchApply.Apply(ft, new FakeServices(), st, rep, true, false, false, Now);
            T.Check(o.NeedsAdmin && !o.Ok && ft.Log.Count == 0 && st.Text == null, "apply: refused without admin");
            o = VendorSwitchApply.Apply(ft, new FakeServices(), st, rep, false, true, false, Now);
            T.Check(o.NeedsConfirm && !o.Ok && ft.Log.Count == 0 && st.Text == null, "apply: refused without confirm");
            o = VendorSwitchApply.Apply(ft, new FakeServices(), st, rep, true, true, true, Now);
            T.Check(o.Refused && ft.Log.Count == 0, "apply: refused in read only mode");
            T.Check(!VendorSwitchApply.Undo(ft, new FakeServices(), st, false).Ok, "undo: refused without admin");
        }

        public static void TestApplyAndUndoRestoresExactly()
        {
            FakeTasks ft = TasksWith(@"\Dell\CommandUpdate\Dell Command Update", @"\Dell\CommandUpdate\Dell Command Update Scan");
            ft.T[@"\Dell\CommandUpdate\Dell Command Update Scan"] = false;   // already off: not ours to turn on later
            MemStore st = new MemStore();
            FakeServices sv = new FakeServices();
            SwitchReport rep = ReportFor(ft, sv, false);
            T.Equal(2, rep.Tasks.Count, "apply: two dell tasks found");
            SwitchOutcome o = VendorSwitchApply.Apply(ft, sv, st, rep, true, true, false, Now);
            T.Check(o.Ok, "apply: ok");
            T.Equal(1, o.Done.Count, "apply: one task turned off");
            T.Equal(1, ft.Log.Count, "apply: one change made");
            T.Check(!ft.T[@"\Dell\CommandUpdate\Dell Command Update"], "apply: the task is off");
            T.Check(ft.T[@"\Microsoft\Windows\Defrag\ScheduledDefrag"], "apply: other tasks untouched");
            List<SwitchChange> rec = VendorSwitchApply.Parse(st.Text);
            T.Equal(1, rec.Count, "record: one entry");
            T.Check(rec[0].Kind == "task" && rec[0].Target == @"\Dell\CommandUpdate\Dell Command Update" && rec[0].WasEnabled && rec[0].At == "2026-03-05T10:30:00", "record: path, previous state and time");
            T.Check(st.Text.Contains("\"schema\": 1"), "record: schema");

            // Idempotent.
            int writes = st.Writes;
            SwitchOutcome again = VendorSwitchApply.Apply(ft, sv, st, ReportFor(ft, sv, false), true, true, false, Now);
            T.Check(again.Ok && again.Done.Count == 0 && ft.Log.Count == 1, "apply again: nothing more changed");
            T.Equal(writes, st.Writes, "apply again: the record is not rewritten");
            T.Equal(1, VendorSwitchApply.Parse(st.Text).Count, "apply again: the record keeps the first entry only");

            // Undo restores exactly.
            SwitchOutcome u = VendorSwitchApply.Undo(ft, sv, st, true);
            T.Check(u.Ok && u.Done.Count == 1, "undo: one item put back");
            T.Check(ft.T[@"\Dell\CommandUpdate\Dell Command Update"], "undo: the task is on again");
            T.Check(!ft.T[@"\Dell\CommandUpdate\Dell Command Update Scan"], "undo: the task that was off stays off");
            T.Check(st.Text == null, "undo: the record is gone");
            int log = ft.Log.Count;
            SwitchOutcome u2 = VendorSwitchApply.Undo(ft, sv, st, true);
            T.Check(u2.Ok && ft.Log.Count == log && u2.Text.StartsWith("Nothing to undo", StringComparison.Ordinal), "undo again: nothing to do");
        }

        public static void TestApplyFailureAndUndoSkips()
        {
            FakeTasks ft = TasksWith(@"\Dell\CommandUpdate\A Dell Command Update", @"\Dell\CommandUpdate\B Dell Command Update");
            ft.Fail.Add(@"\Dell\CommandUpdate\B Dell Command Update");
            MemStore st = new MemStore();
            FakeServices sv = new FakeServices();
            SwitchOutcome o = VendorSwitchApply.Apply(ft, sv, st, ReportFor(ft, sv, false), true, true, false, Now);
            T.Check(!o.Ok && o.Errors.Count == 1 && o.Done.Count == 1, "failure: one done, one failed");
            List<SwitchChange> rec = VendorSwitchApply.Parse(st.Text);
            T.Equal(1, rec.Count, "failure: only what was changed is recorded");
            T.Equal(@"\Dell\CommandUpdate\A Dell Command Update", rec[0].Target, "failure: the right one");
            // Somebody turned it on again by hand: undo leaves it, and drops the entry.
            ft.T[@"\Dell\CommandUpdate\A Dell Command Update"] = true;
            SwitchOutcome u = VendorSwitchApply.Undo(ft, sv, st, true);
            T.Check(u.Ok && u.Done.Count == 0 && u.Skipped.Count == 1 && st.Text == null, "undo: already as it was");
            // A record that cannot be saved stops the run before anything changes.
            FakeTasks ft2 = TasksWith(@"\Dell\CommandUpdate\Dell Command Update");
            MemStore bad = new MemStore();
            bad.FailWrite = true;
            SwitchOutcome o2 = VendorSwitchApply.Apply(ft2, sv, bad, ReportFor(ft2, sv, false), true, true, false, Now);
            T.Check(!o2.Ok && ft2.Log.Count == 0, "no record, no change");
        }

        public static void TestServices()
        {
            FakeTasks ft = TasksWith(@"\Dell\CommandUpdate\Dell Command Update");
            FakeServices sv = new FakeServices();
            sv.S[VendorSwitch.DellServiceName] = "delayed-auto";
            MemStore st = new MemStore();
            // Not allowed by policy: tasks only.
            SwitchReport rep = ReportFor(ft, sv, false);
            T.Equal(1, rep.Services.Count, "services: the Dell service is named in the report");
            SwitchOutcome o = VendorSwitchApply.Apply(ft, sv, st, rep, true, true, false, Now);
            T.Check(sv.Log.Count == 0 && sv.S[VendorSwitch.DellServiceName] == "delayed-auto", "services: untouched without the policy");
            VendorSwitchApply.Undo(ft, sv, st, true);
            // Allowed.
            FakeTasks ft2 = TasksWith(@"\Dell\CommandUpdate\Dell Command Update");
            st = new MemStore();
            rep = ReportFor(ft2, sv, true);
            o = VendorSwitchApply.Apply(ft2, sv, st, rep, true, true, false, Now);
            T.Check(o.Ok && sv.S[VendorSwitch.DellServiceName] == "disabled", "services: disabled with the policy");
            List<SwitchChange> rec = VendorSwitchApply.Parse(st.Text);
            T.Equal(2, rec.Count, "services: task and service recorded");
            T.Check(rec[1].Kind == "service" && rec[1].PreviousStart == "delayed-auto", "services: previous start type recorded");
            SwitchOutcome u = VendorSwitchApply.Undo(ft2, sv, st, true);
            T.Check(u.Ok && sv.S[VendorSwitch.DellServiceName] == "delayed-auto" && ft2.T[@"\Dell\CommandUpdate\Dell Command Update"], "services: undo puts both back");
            // A service that is not there is left alone.
            FakeServices none = new FakeServices();
            T.Equal(0, ReportFor(ft2, none, true).Services.Count, "services: not there, not listed");
        }

        public static void TestRecordIsData()
        {
            string bad = "{\"schema\":1,\"changes\":["
                + "{\"kind\":\"task\",\"target\":\"C:\\\\evil.exe\",\"wasEnabled\":true},"
                + "{\"kind\":\"task\",\"target\":\"\\\\a\\\\..\\\\b\",\"wasEnabled\":true},"
                + "{\"kind\":\"task\",\"target\":\"\\\\Dell\\\\CommandUpdate\\\\Dell Command Update\",\"wasEnabled\":true},"
                + "{\"kind\":\"task\",\"target\":\"\\\\Microsoft\\\\Windows\\\\Some Disabled Task\",\"wasEnabled\":true},"
                + "{\"kind\":\"service\",\"target\":\"bad name\",\"previousStart\":\"auto\"},"
                + "{\"kind\":\"service\",\"target\":\"DellClientManagementService\",\"previousStart\":\"boot\"},"
                + "{\"kind\":\"service\",\"target\":\"DellClientManagementService\",\"previousStart\":\"demand\"},"
                + "{\"kind\":\"service\",\"target\":\"RemoteRegistry\",\"previousStart\":\"auto\"},"
                + "{\"kind\":\"other\",\"target\":\"x\"},5,null]}";
            List<SwitchChange> l = VendorSwitchApply.Parse(bad);
            T.Equal(2, l.Count, "record data: only valid entries stay (a vendor update task and the Dell service; no other task or service)");
            T.Check(l.Count == 2 && l[0].Kind == "task" && l[1].Kind == "service" && l[1].Target == VendorSwitch.DellServiceName, "record data: the entries that stay");
            T.Equal(0, VendorSwitchApply.Parse("not json").Count, "record data: not json");
            T.Equal(0, VendorSwitchApply.Parse(null).Count, "record data: null");
            T.Check(!VendorSwitchApply.ValidTask("\\x\"y") && !VendorSwitchApply.ValidTask("x") && VendorSwitchApply.ValidTask("\\a b\\c"), "record data: task path rules");
        }

        public static void TestApplyIgnoresUnknownTasks()
        {
            // A report that names a task that is not a known vendor update task: refused at apply time.
            FakeTasks ft = TasksWith(@"\Evil\Task");
            SwitchReport rep = new SwitchReport();
            SwitchTask t = new SwitchTask(); t.Path = @"\Evil\Task"; rep.Tasks.Add(t);
            SwitchOutcome o = VendorSwitchApply.Apply(ft, new FakeServices(), new MemStore(), rep, true, true, false, Now);
            T.Check(ft.Log.Count == 0 && o.Skipped.Count == 1, "apply: an unknown task is skipped");
        }

        public static void TestRealParts()
        {
            T.Equal("auto", ScServiceControl.ParseStart("        START_TYPE         : 2   AUTO_START"), "sc: auto");
            T.Equal("delayed-auto", ScServiceControl.ParseStart("        START_TYPE         : 2   AUTO_START  (DELAYED)"), "sc: delayed");
            T.Equal("demand", ScServiceControl.ParseStart("START_TYPE         : 3   DEMAND_START"), "sc: manual");
            T.Equal("disabled", ScServiceControl.ParseStart("START_TYPE         : 4   DISABLED"), "sc: disabled");
            T.Check(ScServiceControl.ParseStart("START_TYPE         : 1   SYSTEM_START") == null, "sc: system start is never changed");
            T.Check(ScServiceControl.ParseStart("garbage") == null, "sc: garbage");
            List<string> f = SchtasksControl.Csv("\"\\TVT\\TVSUUpdateTask\",\"N/A\",\"Disabled\"");
            T.Check(f.Count == 3 && f[0] == "\\TVT\\TVSUUpdateTask" && f[2] == "Disabled", "schtasks: csv line");
            VendorFx.FakeRunner run = new VendorFx.FakeRunner();
            run.Output = "\"\\TVT\\TVSUUpdateTask\",\"N/A\",\"Disabled\"\r\n\"\\Dell\\CommandUpdate\\x\",\"3/6/2026\",\"Ready\"\r\nINFO: nothing\r\n";
            SchtasksControl sc = new SchtasksControl(run);
            List<SwitchTask> l = sc.List();
            T.Equal(2, l.Count, "schtasks: two tasks");
            T.Check(!l[0].Enabled && l[1].Enabled, "schtasks: state read");
            string err;
            T.Check(sc.SetEnabled(@"\Dell\CommandUpdate\x", false, out err) && run.Calls[run.Calls.Count - 1].EndsWith("/Change /TN \"\\Dell\\CommandUpdate\\x\" /DISABLE", StringComparison.Ordinal), "schtasks: the disable command");
            T.Check(!sc.SetEnabled("x\"; calc", true, out err), "schtasks: a bad path is refused");
            ScServiceControl svc = new ScServiceControl(run);
            T.Check(!svc.SetStartType("a b", "disabled", out err) && !svc.SetStartType("Svc", "boot", out err), "sc: a bad name or start type is refused");
        }

        public static void TestFileStore()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pvswitch" + Guid.NewGuid().ToString("N"));
            try
            {
                FileSwitchStore s = new FileSwitchStore(Path.Combine(Path.Combine(dir, "Switch"), "changes.json"));
                T.Check(s.Read() == null, "store: nothing yet");
                s.Write("{\"schema\":1,\"changes\":[]}");
                T.Equal("{\"schema\":1,\"changes\":[]}", s.Read(), "store: round trip");
                s.Delete();
                T.Check(s.Read() == null, "store: deleted");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }
    }
}
