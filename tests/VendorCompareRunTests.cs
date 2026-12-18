namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    public static class VendorCompareRunTests
    {
        const string DcuDir = @"C:\Program Files\Dell\CommandUpdate\dcu-cli.exe";
        const string Work = @"C:\ProgramData\PatchVice\Compare\abc";

        static VendorCompareService Svc(VendorFx.FakeFiles f, VendorFx.FakeRunner r, bool admin)
        {
            return new VendorCompareService(f, r, VendorFx.Env(admin));
        }

        static List<VendorToolStatus> DellTools(VendorFx.FakeFiles f, bool admin)
        {
            return VendorTools.Detect(Vendor.Dell, VendorFx.Env(admin), f, new FakeReg(), new FakeTasks(), new FakeApps());
        }

        sealed class FakeReg : IConflictRegistry
        {
            public object Get(string path, string name) { return null; }
            public List<string> ValueNames(string path) { return new List<string>(); }
            public bool KeyExists(string path) { return false; }
        }

        sealed class FakeTasks : IConflictTasks
        {
            public List<string> L = new List<string>();
            public List<string> Names() { return L; }
        }

        sealed class FakeApps : IConflictApps
        {
            public List<InstalledApp> L = new List<InstalledApp>();
            public List<InstalledApp> Apps() { return L; }
        }

        public static void TestCommands()
        {
            T.Equal("/scan -report=\"C:\\x y\"", VendorCommands.DellScan(@"C:\x y"), "commands: dell scan");
            T.Check(VendorCommands.IsReadOnly(VendorCommands.DellScan(@"C:\Users\Ann Lee\AppData\Local\PatchVice\Compare\1")), "commands: dell scan with a folder with spaces is fine");
            T.Check(VendorCommands.IsReadOnly(VendorCommands.HpiaList(@"C:\x")), "commands: hpia list is fine");
            T.Check(VendorCommands.IsReadOnly(VendorCommands.LenovoList), "commands: thin installer list is fine");
            T.Check(VendorCommands.IsReadOnly(VendorCommands.DellExportSettings(@"C:\x")), "commands: dell export is fine");
            T.Check(!VendorCommands.IsReadOnly("/applyUpdates"), "commands: apply is refused");
            T.Check(!VendorCommands.IsReadOnly("/scan -report=\"C:\\x\" /applyUpdates"), "commands: a scan with apply added is refused");
            T.Check(!VendorCommands.IsReadOnly("/Operation:Analyze /Action:Install /Category:All /Silent /ReportFolder:\"C:\\x\""), "commands: hpia install is refused");
            T.Check(!VendorCommands.IsReadOnly("/Operation:Analyze /Action:List /Category:All /Silent /ReportFolder:\"C:\\x\" /Action:Install"), "commands: hpia with install added is refused");
            T.Check(!VendorCommands.IsReadOnly("/CM -search A -action INSTALL -noicon"), "commands: thin installer install is refused");
            T.Check(!VendorCommands.IsReadOnly("/CM -search A -action LIST -includerebootpackages 1,3,4 -noicon -noreboot -action INSTALL"), "commands: thin installer with install added is refused");
            T.Check(!VendorCommands.IsReadOnly("/configure -scheduleManual"), "commands: configure is refused");
            T.Check(!VendorCommands.IsReadOnly(""), "commands: empty is refused");
            T.Check(VendorCommands.HasForbiddenWord("/x -action INSTALL"), "commands: forbidden word seen");
            T.Check(!VendorCommands.HasForbiddenWord("/scan -report=\"C:\\Installers\\x\""), "commands: the word in a quoted folder does not count");
        }

        public static void TestToolStatus()
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            List<VendorToolStatus> none = DellTools(f, true);
            T.Equal(1, none.Count, "tools: one dell tool listed");
            T.Check(!none[0].Installed && none[0].Note != null, "tools: not installed says so");
            f.Text[DcuDir] = "";
            List<VendorToolStatus> t = DellTools(f, false);
            T.Check(t[0].Installed && t[0].CanList && t[0].CliPath == DcuDir, "tools: found by path");
            T.Check(t[0].Note != null && t[0].Note.IndexOf("administrator", StringComparison.Ordinal) >= 0, "tools: not admin says Dell needs admin");
            T.Equal("5.4.0.1", t[0].Version, "tools: version from the file");

            // HP: policy path, and a default path.
            VendorFx.FakeFiles h = new VendorFx.FakeFiles();
            VendorEnv env = VendorFx.Env(true);
            env.HpiaPath = @"D:\Tools\HPIA";
            h.Text[@"D:\Tools\HPIA\HPImageAssistant.exe"] = "";
            List<VendorToolStatus> hp = VendorTools.Detect(Vendor.HP, env, h, new FakeReg(), new FakeTasks(), new FakeApps());
            T.Check(hp[0].Id == SmartConflicts.HpImageAssistant && hp[0].CanList && hp[0].CliPath == @"D:\Tools\HPIA\HPImageAssistant.exe", "tools: HPIA from the policy folder");
            T.Equal(2, hp.Count, "tools: HP also lists HP Support Assistant");
            VendorFx.FakeFiles h2 = new VendorFx.FakeFiles();
            h2.Text[@"C:\HPIA\HPImageAssistant.exe"] = "";
            T.Check(VendorTools.Detect(Vendor.HP, VendorFx.Env(true), h2, new FakeReg(), new FakeTasks(), new FakeApps())[0].CanList, "tools: HPIA in C:\\HPIA");

            // Lenovo: Thin Installer, System Update, Vantage.
            FakeApps apps = new FakeApps();
            InstalledApp su = new InstalledApp(); su.Name = "Lenovo System Update"; su.Version = "5.08.02.25"; su.Publisher = "Lenovo";
            apps.L.Add(su);
            List<VendorToolStatus> len = VendorTools.Detect(Vendor.Lenovo, VendorFx.Env(true), new VendorFx.FakeFiles(), new FakeReg(), new FakeTasks(), apps);
            T.Equal(3, len.Count, "tools: three Lenovo tools");
            T.Check(len[1].Installed && !len[1].CanList && len[1].Version == "5.08.02.25", "tools: System Update found, no list mode");
            T.Check(VendorCompareService.Pick(len) == len[1], "tools: Pick falls back to a Lenovo tool with history");
            T.Check(VendorCompareService.Pick(none) == null, "tools: Pick finds nothing");

            // A scheduled task of Dell shows as scheduled (the conflict check).
            FakeTasks tk = new FakeTasks();
            tk.L.Add(@"\Lenovo\System Update\TVSUUpdateTask");
            List<VendorToolStatus> len2 = VendorTools.Detect(Vendor.Lenovo, VendorFx.Env(true), new VendorFx.FakeFiles(), new FakeReg(), tk, apps);
            T.Check(len2[1].Scheduled && len2[1].Evidence != null, "tools: a scheduled task is reported");
        }

        public static void TestRunDell()
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            f.Text[DcuDir] = "";
            VendorFx.FakeRunner r = new VendorFx.FakeRunner();
            r.OnRun = delegate { f.Text[Work + @"\DCUApplicableUpdates.xml"] = VendorFx.Fixture("dell-DCUApplicableUpdates.xml"); };
            VendorReport rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error == null, "run dell: no error");
            T.Equal(6, rep.Items.Count, "run dell: six items");
            T.Equal(1, r.Calls.Count, "run dell: one process");
            T.Equal("\"" + "" + "\"", "\"\"", "sanity");
            T.Check(r.Calls[0].EndsWith("/scan -report=\"" + Work + "\"", StringComparison.Ordinal), "run dell: the scan command with the work folder");
            T.Equal(1, f.Deleted.Count, "run dell: the work folder is removed afterwards");
            T.Check(rep.ReportFolder == null, "run dell: no folder kept");
            T.Equal("Dell Command Update", rep.ToolName, "run dell: tool name");
        }

        public static void TestRunDellOutcomes()
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            f.Text[DcuDir] = "";
            VendorFx.FakeRunner r = new VendorFx.FakeRunner();
            r.Exit = 500;
            VendorReport rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error == null && rep.Items.Count == 0 && rep.Notes.Count == 1, "dell 500: no updates is an answer, not an error");
            r.Exit = 4;
            rep = Svc(f, r, false).Run(Vendor.Dell, DellTools(f, false), CancellationToken.None, null);
            T.Check(rep.Error != null && rep.Error.IndexOf("administrator", StringComparison.Ordinal) >= 0, "dell fail: not admin says it needs admin");
            rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error != null && rep.Error.IndexOf("code 4", StringComparison.Ordinal) >= 0, "dell fail: exit code shown");
            r.Exit = 0; r.TimedOut = true;
            rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error != null && rep.Error.IndexOf("10 minutes", StringComparison.Ordinal) >= 0, "dell timeout: says 10 minutes");
            r.TimedOut = false; r.NotStarted = true;
            rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error != null && rep.Error.IndexOf("did not start", StringComparison.Ordinal) >= 0, "dell: not started");
            r.NotStarted = false;
            rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error != null, "dell: success without a report is an error");
            f.NoWork = true;
            int before = r.Calls.Count;
            rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error != null && r.Calls.Count == before, "dell: no work folder, no process");
        }

        public static void TestRunNothingInstalled()
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            VendorFx.FakeRunner r = new VendorFx.FakeRunner();
            VendorReport rep = Svc(f, r, true).Run(Vendor.Dell, DellTools(f, true), CancellationToken.None, null);
            T.Check(rep.Error != null && rep.Error.IndexOf("not installed", StringComparison.Ordinal) >= 0, "none: says the tool is not installed");
            T.Equal(0, r.Calls.Count, "none: nothing run");
        }

        public static void TestRunHp()
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            f.Text[@"C:\HPIA\HPImageAssistant.exe"] = "";
            VendorFx.FakeRunner r = new VendorFx.FakeRunner();
            r.OnRun = delegate { f.Text[Work + @"\Analysis\report.json"] = VendorFx.Fixture("hpia-report.json"); };
            List<VendorToolStatus> tools = VendorTools.Detect(Vendor.HP, VendorFx.Env(true), f, new FakeReg(), new FakeTasks(), new FakeApps());
            VendorReport rep = Svc(f, r, true).Run(Vendor.HP, tools, CancellationToken.None, null);
            T.Check(rep.Error == null, "run hp: no error");
            T.Equal(4, rep.Items.Count, "run hp: four items");
            T.Check(r.Calls[0].Contains("/Operation:Analyze /Action:List /Category:All /Silent /ReportFolder:"), "run hp: the list command");
            T.Check(!r.Calls[0].ToLowerInvariant().Contains("install"), "run hp: no install in the command");
            // 256: no recommendations and no file.
            VendorFx.FakeFiles f2 = new VendorFx.FakeFiles();
            f2.Text[@"C:\HPIA\HPImageAssistant.exe"] = "";
            VendorFx.FakeRunner r2 = new VendorFx.FakeRunner();
            r2.Exit = 256;
            rep = Svc(f2, r2, true).Run(Vendor.HP, VendorTools.Detect(Vendor.HP, VendorFx.Env(true), f2, new FakeReg(), new FakeTasks(), new FakeApps()), CancellationToken.None, null);
            T.Check(rep.Error == null && rep.Items.Count == 0 && rep.Notes.Count == 1, "run hp: 256 means no recommendations");
            r2.Exit = 8;
            rep = Svc(f2, r2, true).Run(Vendor.HP, VendorTools.Detect(Vendor.HP, VendorFx.Env(true), f2, new FakeReg(), new FakeTasks(), new FakeApps()), CancellationToken.None, null);
            T.Check(rep.Error != null, "run hp: another code is an error");
        }

        // As an administrator the tool runs elevated: the check of its folder and signature decides first; not elevated, no check.
        public static void TestElevatedToolCheck()
        {
            Func<string, Vendor, string> saved = VendorCompareService.ElevatedToolCheck;
            try
            {
                List<string> asked = new List<string>();
                VendorCompareService.ElevatedToolCheck = delegate (string exe, Vendor v) { asked.Add(exe + "|" + v); return "users can change the folder"; };
                VendorFx.FakeFiles f = new VendorFx.FakeFiles();
                f.Text[@"C:\HPIA\HPImageAssistant.exe"] = "";
                VendorFx.FakeRunner r = new VendorFx.FakeRunner();
                VendorReport rep = Svc(f, r, true).Run(Vendor.HP, VendorTools.Detect(Vendor.HP, VendorFx.Env(true), f, new FakeReg(), new FakeTasks(), new FakeApps()), CancellationToken.None, null);
                T.Equal(0, r.Calls.Count, "elevated: a tool that fails the check is not run");
                T.Check(rep.Error != null && rep.Error.Contains("users can change the folder"), "elevated: the reason is shown: " + rep.Error);
                T.Check(asked.Count == 1 && asked[0] == @"C:\HPIA\HPImageAssistant.exe|HP", "elevated: checked with the path and the maker");
                asked.Clear();
                rep = Svc(f, r, false).Run(Vendor.HP, VendorTools.Detect(Vendor.HP, VendorFx.Env(false), f, new FakeReg(), new FakeTasks(), new FakeApps()), CancellationToken.None, null);
                T.Equal(0, asked.Count, "not elevated: no check (it runs as the user)");
                T.Equal(1, r.Calls.Count, "not elevated: runs");
                VendorCompareService.ElevatedToolCheck = delegate (string exe, Vendor v) { return null; };
                T.Check(VendorCompareService.CheckElevated("x.exe", Vendor.Dell, true) == null, "a passing check lets it run");
            }
            finally { VendorCompareService.ElevatedToolCheck = saved; }
        }

        public static void TestRunLenovo()
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            string ti = @"C:\Program Files (x86)\Lenovo\ThinInstaller\ThinInstaller.exe";
            f.Text[ti] = "";
            VendorFx.FakeRunner r = new VendorFx.FakeRunner();
            r.Output = VendorFx.Fixture("thininstaller-list.log");
            VendorReport rep = Svc(f, r, true).Run(Vendor.Lenovo, VendorTools.Detect(Vendor.Lenovo, VendorFx.Env(true), f, new FakeReg(), new FakeTasks(), new FakeApps()), CancellationToken.None, null);
            T.Check(rep.Error == null && !rep.HistoryOnly, "run lenovo: ok");
            T.Equal(5, rep.Items.Count, "run lenovo: five from the output");
            T.Equal(ti + " " + VendorCommands.LenovoList, r.Calls[0], "run lenovo: the list command");
            r.Output = "";
            r.Exit = 3010;
            f.Text[@"C:\ProgramData\Lenovo\ThinInstaller\logs\ti.log"] = VendorFx.Fixture("thininstaller-list.log");
            rep = Svc(f, r, true).Run(Vendor.Lenovo, VendorTools.Detect(Vendor.Lenovo, VendorFx.Env(true), f, new FakeReg(), new FakeTasks(), new FakeApps()), CancellationToken.None, null);
            T.Equal(5, rep.Items.Count, "run lenovo: the list from the log file, restart code is fine");
            r.Exit = 1;
            rep = Svc(f, r, true).Run(Vendor.Lenovo, VendorTools.Detect(Vendor.Lenovo, VendorFx.Env(true), f, new FakeReg(), new FakeTasks(), new FakeApps()), CancellationToken.None, null);
            T.Check(rep.Error != null, "run lenovo: another code is an error");
        }

        public static void TestRunLenovoHistory()
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            VendorFx.FakeRunner r = new VendorFx.FakeRunner();
            FakeApps apps = new FakeApps();
            InstalledApp su = new InstalledApp(); su.Name = "Lenovo System Update"; su.Publisher = "Lenovo";
            apps.L.Add(su);
            f.Text[@"C:\ProgramData\Lenovo\SystemUpdate\logs\su.log"] = VendorFx.Fixture("thininstaller-list.log");
            List<VendorToolStatus> tools = VendorTools.Detect(Vendor.Lenovo, VendorFx.Env(true), f, new FakeReg(), new FakeTasks(), apps);
            VendorReport rep = Svc(f, r, true).Run(Vendor.Lenovo, tools, CancellationToken.None, null);
            T.Check(rep.HistoryOnly && rep.Error == null, "history: history only");
            T.Equal(0, r.Calls.Count, "history: no process is run");
            T.Equal(5, rep.Items.Count, "history: items from the log");
            T.Check(rep.Notes.Count > 0 && rep.Notes[0].Contains("no list mode"), "history: the note says so");
        }
    }
}
