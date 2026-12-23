namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class SmartConflictsTests
    {
        const string Wu = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        const string WuAu = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate\AU";
        const string Mdm = @"SOFTWARE\Microsoft\PolicyManager\current\device\Update";
        const string DellSched = @"SOFTWARE\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule";
        const string DellPolSched = @"SOFTWARE\Policies\Dell\UpdateService\Clients\CommandUpdate\Preferences\Settings\Schedule";
        const string Vantage = @"SOFTWARE\Policies\Lenovo\Commercial Vantage";

        sealed class FakeReg : IConflictRegistry
        {
            public Dictionary<string, object> V = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public bool Throws;
            public void Set(string path, string name, object v) { V[path + "|" + name] = v; }
            public object Get(string path, string name)
            {
                if (Throws) throw new InvalidOperationException("registry");
                object v;
                return V.TryGetValue(path + "|" + name, out v) ? v : null;
            }
            public List<string> ValueNames(string path)
            {
                if (Throws) throw new InvalidOperationException("registry");
                List<string> l = new List<string>();
                foreach (string k in V.Keys) if (k.StartsWith(path + "|", StringComparison.OrdinalIgnoreCase)) l.Add(k.Substring(path.Length + 1));
                return l;
            }
            public bool KeyExists(string path)
            {
                if (Throws) throw new InvalidOperationException("registry");
                foreach (string k in V.Keys) if (k.StartsWith(path, StringComparison.OrdinalIgnoreCase)) return true;
                return false;
            }
        }

        sealed class FakeTasks : IConflictTasks
        {
            public List<string> L = new List<string>();
            public bool Throws;
            public List<string> Names() { if (Throws) throw new InvalidOperationException("tasks"); return L; }
        }

        sealed class FakeApps : IConflictApps
        {
            public List<InstalledApp> L = new List<InstalledApp>();
            public bool Throws;
            public List<InstalledApp> Apps() { if (Throws) throw new InvalidOperationException("apps"); return L; }
            public FakeApps Add(string name, string version) { InstalledApp a = new InstalledApp(); a.Name = name; a.Version = version; L.Add(a); return this; }
        }

        // A PC where Windows Update drivers are already excluded, so only the other sources show.
        static FakeReg Quiet()
        {
            FakeReg r = new FakeReg();
            r.Set(Wu, "ExcludeWUDriversInQualityUpdate", 1);
            return r;
        }

        static List<UpdateSourceConflict> Run(Vendor v, FakeReg r, FakeTasks t, FakeApps a)
        {
            return SmartConflicts.Detect(v, r, t ?? new FakeTasks(), a ?? new FakeApps());
        }

        static UpdateSourceConflict Find(List<UpdateSourceConflict> l, string source)
        {
            foreach (UpdateSourceConflict c in l) if (c.Source == source) return c;
            return null;
        }

        static void Complete(UpdateSourceConflict c, string what)
        {
            T.Check(c != null, what + ": found");
            if (c == null) return;
            T.Check(!string.IsNullOrEmpty(c.Text) && !string.IsNullOrEmpty(c.Fix) && !string.IsNullOrEmpty(c.Evidence), what + ": text, fix and evidence");
            T.Check(c.Text.Length < 200 && c.Evidence.Length < 400, what + ": short");
        }

        // ---------- Windows Update ----------

        public static void TestWindowsUpdateDefaultIsAConflict()
        {
            List<UpdateSourceConflict> l = Run(Vendor.Dell, new FakeReg(), null, null);
            UpdateSourceConflict c = Find(l, SmartConflicts.WindowsUpdateDrivers);
            Complete(c, "wu default");
            T.Equal(1, l.Count, "only Windows Update on a bare PC");
            T.Check(c.Text == "Windows Update also installs drivers on this PC.", "wu text");
            T.Check(c.Fix.Contains("Do not include drivers with Windows quality updates") && c.Fix.Contains("Intune") && c.Fix.Contains("Group Policy"), "wu fix names the setting");
        }

        public static void TestWindowsUpdateExcluded()
        {
            FakeReg g = new FakeReg();
            g.Set(Wu, "ExcludeWUDriversInQualityUpdate", 1);
            T.Equal(0, Run(Vendor.HP, g, null, null).Count, "excluded by policy");
            FakeReg m = new FakeReg();
            m.Set(Mdm, "ExcludeWUDriversInQualityUpdate", 1);
            T.Equal(0, Run(Vendor.HP, m, null, null).Count, "excluded by mdm");
            FakeReg s = new FakeReg();
            s.Set(Wu, "ExcludeWUDriversInQualityUpdate", "1");
            T.Equal(0, Run(Vendor.HP, s, null, null).Count, "excluded, value as text");
            FakeReg z = new FakeReg();
            z.Set(Wu, "ExcludeWUDriversInQualityUpdate", 0);
            UpdateSourceConflict c = Find(Run(Vendor.HP, z, null, null), SmartConflicts.WindowsUpdateDrivers);
            Complete(c, "explicit 0");
            T.Check(c.Evidence.Contains("ExcludeWUDriversInQualityUpdate = 0"), "evidence shows the value");
            FakeReg off = new FakeReg();
            off.Set(Wu, "DisableWindowsUpdateAccess", 1);
            T.Equal(0, Run(Vendor.HP, off, null, null).Count, "Windows Update turned off");
        }

        public static void TestWindowsUpdateWsus()
        {
            FakeReg w = new FakeReg();
            w.Set(Wu, "WUServer", "http://wsus.example.com:8530");
            w.Set(WuAu, "UseWUServer", 1);
            T.Equal(0, Run(Vendor.Dell, w, null, null).Count, "WSUS only: drivers come from WSUS");
            w.Set(Wu, "SetPolicyDrivenUpdateSourceForDriverUpdates", 0);
            T.Check(Find(Run(Vendor.Dell, w, null, null), SmartConflicts.WindowsUpdateDrivers) != null, "WSUS but drivers from Windows Update");
            FakeReg half = new FakeReg();
            half.Set(Wu, "WUServer", "http://wsus.example.com:8530");
            T.Check(Find(Run(Vendor.Dell, half, null, null), SmartConflicts.WindowsUpdateDrivers) != null, "a server name without UseWUServer is not WSUS");
        }

        // ---------- Dell ----------

        public static void TestDellNotInstalled()
        {
            FakeReg r = Quiet();
            r.Set(DellSched, "ScheduleMode", "Weekly");
            // The setting is there, so the key exists: that counts as installed.
            T.Check(Find(Run(Vendor.Dell, r, null, null), SmartConflicts.DellCommandUpdate) != null, "settings key counts as installed");
            T.Equal(0, Run(Vendor.Dell, Quiet(), null, null).Count, "nothing installed, nothing found");
            FakeApps a = new FakeApps().Add("Dell Command | Update", "5.4.0");
            T.Equal(0, Run(Vendor.Dell, Quiet(), null, a).Count, "installed without a schedule setting: not a conflict");
        }

        public static void TestDellSchedule()
        {
            FakeReg r = Quiet();
            r.Set(DellSched, "ScheduleMode", "Weekly");
            FakeApps a = new FakeApps().Add("Dell Command | Update for Windows Universal", "5.4.0");
            UpdateSourceConflict c = Find(Run(Vendor.Dell, r, null, a), SmartConflicts.DellCommandUpdate);
            Complete(c, "dell weekly");
            T.Check(c.Text == "Dell Command | Update also installs updates on a schedule.", "dell text");
            T.Check(c.Fix.Contains("Manual updates") && c.Fix.Contains("dcu-cli /configure -scheduleManual"), "dell fix");
            T.Check(c.Evidence.Contains("ScheduleMode = Weekly") && c.Evidence.Contains("installed: Dell Command | Update"), "dell evidence has the value and the app");
            foreach (string manual in new string[] { "ManualUpdates", "manualupdates", "0", "Manual" })
            {
                FakeReg m = Quiet();
                m.Set(DellSched, "ScheduleMode", manual);
                T.Equal(0, Run(Vendor.Dell, m, null, a).Count, "manual mode " + manual);
            }
            FakeReg d = Quiet();
            d.Set(DellSched, "ScheduleMode", 0);
            T.Equal(0, Run(Vendor.Dell, d, null, a).Count, "manual mode as a number 0");
        }

        public static void TestDellAutomationMode()
        {
            FakeApps a = new FakeApps().Add("Dell Command | Update", "5.4");
            FakeReg r = Quiet();
            r.Set(DellSched, "AutomationMode", "ScanDownloadApplyReboot");
            UpdateSourceConflict c = Find(Run(Vendor.Dell, r, null, a), SmartConflicts.DellCommandUpdate);
            Complete(c, "dell auto install");
            T.Check(c.Evidence.Contains("AutomationMode = ScanDownloadApplyReboot"), "automation evidence");
            FakeReg n = Quiet();
            n.Set(DellSched, "ScheduleMode", "Daily");
            n.Set(DellSched, "AutomationMode", "ScanNotify");
            T.Equal(0, Run(Vendor.Dell, n, null, a).Count, "scan and notify only does not install");
            FakeReg both = Quiet();
            both.Set(DellSched, "ScheduleMode", "ManualUpdates");
            both.Set(DellSched, "AutomationMode", "ScanDownloadApplyNotify");
            T.Equal(0, Run(Vendor.Dell, both, null, a).Count, "manual mode wins over the automation value");
        }

        public static void TestDellPolicyWinsOverLocal()
        {
            FakeApps a = new FakeApps().Add("Dell Command | Update", "5.4");
            FakeReg r = Quiet();
            r.Set(DellSched, "ScheduleMode", "Weekly");
            r.Set(DellPolSched, "ScheduleMode", "ManualUpdates");
            T.Equal(0, Run(Vendor.Dell, r, null, a).Count, "policy says manual");
            FakeReg p = Quiet();
            p.Set(DellSched, "ScheduleMode", "ManualUpdates");
            p.Set(DellPolSched, "ScheduleMode", "Daily");
            UpdateSourceConflict c = Find(Run(Vendor.Dell, p, null, a), SmartConflicts.DellCommandUpdate);
            Complete(c, "policy says daily");
            T.Check(c.Evidence.Contains("Policies\\Dell"), "evidence names the policy key");
        }

        // ---------- HP ----------

        public static void TestHpSupportAssistant()
        {
            FakeApps a = new FakeApps().Add("HP Support Assistant", "9.12.40.0");
            UpdateSourceConflict c = Find(Run(Vendor.HP, Quiet(), null, a), SmartConflicts.HpSupportAssistant);
            Complete(c, "hpsa");
            T.Check(c.Text.Contains("can also install") && c.Evidence == "installed: HP Support Assistant 9.12.40.0", "hpsa wording is careful and evidence is the app");
            T.Equal(0, Run(Vendor.Dell, Quiet(), null, a).Count, "HP tool on a Dell PC: not reported");
            T.Equal(0, Run(Vendor.HP, Quiet(), null, null).Count, "not installed");
        }

        public static void TestHpImageAssistantTask()
        {
            FakeTasks t = new FakeTasks();
            t.L.Add(@"\Microsoft\Windows\Defrag\ScheduledDefrag");
            t.L.Add(@"\HPIA Weekly Update");
            UpdateSourceConflict c = Find(Run(Vendor.HP, Quiet(), t, null), SmartConflicts.HpImageAssistant);
            Complete(c, "hpia");
            T.Check(c.Evidence == @"scheduled task \HPIA Weekly Update", "hpia evidence");
            FakeTasks t2 = new FakeTasks();
            t2.L.Add(@"\Corp\Run HP Image Assistant");
            T.Check(Find(Run(Vendor.Dell, Quiet(), t2, null), SmartConflicts.HpImageAssistant) != null, "a scheduled HPIA counts on any make");
            FakeTasks t3 = new FakeTasks();
            t3.L.Add(@"HPIA nightly");
            T.Equal(@"scheduled task \HPIA nightly", Find(Run(Vendor.HP, Quiet(), t3, null), SmartConflicts.HpImageAssistant).Evidence, "a name without the first bar gets one");
        }

        // ---------- Lenovo ----------

        public static void TestVantagePolicyAutoUpdate()
        {
            FakeReg r = Quiet();
            r.Set(Vantage, "AutoUpdateEnabled", 1);
            UpdateSourceConflict c = Find(Run(Vendor.Lenovo, r, null, new FakeApps().Add("Lenovo Commercial Vantage", "2.1")), SmartConflicts.LenovoVantage);
            Complete(c, "vantage auto");
            T.Check(c.Evidence.Contains("AutoUpdateEnabled = 1"), "vantage evidence");
            FakeReg off = Quiet();
            off.Set(Vantage, "AutoUpdateEnabled", 0);
            T.Equal(0, Run(Vendor.Lenovo, off, null, new FakeApps().Add("Lenovo Commercial Vantage", "2.1")).Count, "policy turns it off");
            FakeReg other = Quiet();
            other.Set(Vantage, "SomethingElse", 1);
            other.Set(Vantage, "AutoUpdateFeature", "1");
            T.Check(Find(Run(Vendor.Lenovo, other, null, null), SmartConflicts.LenovoVantage) != null, "any value name with AutoUpdate in it, as text 1");
        }

        public static void TestVantageInstalledOnly()
        {
            FakeApps a = new FakeApps().Add("Lenovo Vantage", "10.2");
            UpdateSourceConflict c = Find(Run(Vendor.Lenovo, Quiet(), null, a), SmartConflicts.LenovoVantage);
            Complete(c, "vantage installed");
            T.Check(c.Text.Contains("can also install"), "careful wording");
            T.Equal(0, Run(Vendor.Dell, Quiet(), null, a).Count, "Vantage on a Dell PC is not reported");
            T.Equal(0, Run(Vendor.Lenovo, Quiet(), null, new FakeApps().Add("Vantage Soundboard", "1")).Count, "an app named Vantage that is not Lenovo's");
        }

        public static void TestLenovoTasks()
        {
            FakeTasks t = new FakeTasks();
            t.L.Add(@"\TVSUUpdateTask");
            t.L.Add(@"\Lenovo\ThinInstaller\ThinInstaller Weekly");
            UpdateSourceConflict su = Find(Run(Vendor.Lenovo, Quiet(), t, null), SmartConflicts.LenovoSystemUpdate);
            Complete(su, "tvsu");
            T.Equal(@"scheduled task \TVSUUpdateTask", su.Evidence, "tvsu evidence");
            UpdateSourceConflict ti = Find(Run(Vendor.Lenovo, Quiet(), t, null), SmartConflicts.LenovoThinInstaller);
            Complete(ti, "thin installer");
            FakeTasks admin = new FakeTasks();
            admin.L.Add(@"\TVSU_AdminCommandLine_Daily");
            T.Check(Find(Run(Vendor.Lenovo, Quiet(), admin, null), SmartConflicts.LenovoSystemUpdate) != null, "TVSU_AdminCommandLine");
            FakeTasks folder = new FakeTasks();
            folder.L.Add(@"\Lenovo\System Update\Whatever");
            T.Check(Find(Run(Vendor.Lenovo, Quiet(), folder, null), SmartConflicts.LenovoSystemUpdate) != null, "the System Update task folder");
            T.Check(Find(Run(Vendor.Dell, Quiet(), admin, null), SmartConflicts.LenovoSystemUpdate) != null, "a scheduled task counts on any make");
            T.Equal(0, Run(Vendor.Lenovo, Quiet(), new FakeTasks(), null).Count, "no tasks");
        }

        // ---------- all together ----------

        public static void TestEverythingAtOnce()
        {
            FakeReg r = new FakeReg();
            r.Set(DellSched, "ScheduleMode", "Daily");
            r.Set(Vantage, "AutoUpdateEnabled", 1);
            FakeTasks t = new FakeTasks();
            t.L.Add(@"\HPIA"); t.L.Add(@"\TVSUUpdateTask"); t.L.Add(@"\ThinInstaller");
            FakeApps a = new FakeApps().Add("HP Support Assistant", "9").Add("Dell Command | Update", "5.4").Add("Lenovo Vantage", "1");
            List<UpdateSourceConflict> l = Run(Vendor.HP, r, t, a);
            string[] all = { SmartConflicts.WindowsUpdateDrivers, SmartConflicts.DellCommandUpdate, SmartConflicts.HpSupportAssistant, SmartConflicts.HpImageAssistant,
                SmartConflicts.LenovoVantage, SmartConflicts.LenovoSystemUpdate, SmartConflicts.LenovoThinInstaller };
            foreach (string s in all) Complete(Find(l, s), "all: " + s);
            T.Equal(7, l.Count, "seven sources, each once");
            T.Equal("Windows Update, Dell Command | Update, HP Support Assistant, HP Image Assistant, Lenovo Vantage, Lenovo System Update and Lenovo Thin Installer", SmartConflicts.Names(l), "names");
            T.Equal("WindowsUpdateDrivers,DellCommandUpdate,HpSupportAssistant,HpImageAssistant,LenovoVantage,LenovoSystemUpdate,LenovoThinInstaller", SmartConflicts.SourceList(l), "source list");
        }

        public static void TestNeverThrows()
        {
            FakeReg r = new FakeReg(); r.Throws = true;
            FakeTasks t = new FakeTasks(); t.Throws = true;
            FakeApps a = new FakeApps(); a.Throws = true;
            T.Equal(0, SmartConflicts.Detect(Vendor.Dell, r, t, a).Count, "everything throws: nothing found");
            T.Equal(0, SmartConflicts.Detect(Vendor.Unknown, null, null, null).Count, "no readers at all: nothing found");
            FakeReg ok = Quiet();
            FakeTasks bad = new FakeTasks(); bad.Throws = true;
            T.Equal(0, SmartConflicts.Detect(Vendor.Lenovo, ok, bad, new FakeApps()).Count, "a failing task list does not hide the others or throw");
            FakeApps nulls = new FakeApps(); nulls.L.Add(null); nulls.L.Add(new InstalledApp());
            T.Equal(0, SmartConflicts.Detect(Vendor.Lenovo, ok, new FakeTasks(), nulls).Count, "null and empty apps are skipped");
        }

        public static void TestOneFailingSourceKeepsTheRest()
        {
            FakeReg r = new FakeReg(); r.Throws = true;
            FakeTasks t = new FakeTasks();
            t.L.Add(@"\TVSUUpdateTask");
            List<UpdateSourceConflict> l = SmartConflicts.Detect(Vendor.Lenovo, r, t, new FakeApps());
            T.Check(Find(l, SmartConflicts.LenovoSystemUpdate) != null, "the task is found although the registry fails");
        }

        // ---------- the policy ----------

        public static void TestWarningPolicy()
        {
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { return null; }), "default on");
            T.Check(SmartConflicts.WarningsOn(null), "no reader: on");
            T.Check(!SmartConflicts.WarningsOn(delegate (string n) { return n == "WarnUpdateSourceConflicts" ? (object)0 : null; }), "0 is off");
            T.Check(!SmartConflicts.WarningsOn(delegate (string n) { return "0"; }), "text 0 is off");
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { return 1; }), "1 is on");
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { return "banana"; }), "junk is on");
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { throw new InvalidOperationException(); }), "a failing reader is on");
        }

        public static void TestRealReadersOffWindows()
        {
            T.Equal(0, new WindowsConflictRegistry().ValueNames("X").Count, "registry off Windows");
            T.Check(new WindowsConflictRegistry().Get("X", "Y") == null && !new WindowsConflictRegistry().KeyExists("X"), "registry get off Windows");
            T.Equal(0, new WindowsConflictApps().Apps().Count, "apps off Windows");
            T.Equal(0, new WindowsConflictTasks(Path.Combine(Path.GetTempPath(), "pv-no-such-folder-" + Guid.NewGuid().ToString("N"))).Names().Count, "a missing tasks folder");
            T.Equal(Vendor.Dell, SmartConflictsReal.FromName("Dell Inc."), "dell");
            T.Equal(Vendor.HP, SmartConflictsReal.FromName("HP"), "hp");
            T.Equal(Vendor.HP, SmartConflictsReal.FromName("Hewlett-Packard"), "hewlett");
            T.Equal(Vendor.Lenovo, SmartConflictsReal.FromName("LENOVO"), "lenovo");
            T.Equal(Vendor.Unknown, SmartConflictsReal.FromName("Acme"), "unknown");
            T.Equal(Vendor.Unknown, SmartConflictsReal.FromName(null), "null");
        }

        public static void TestTaskFolderIsWalked()
        {
            string root = Path.Combine(Path.GetTempPath(), "pv-tasks-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(Path.Combine(root, "Lenovo", "System Update"));
                File.WriteAllText(Path.Combine(root, "TVSUUpdateTask"), "x");
                File.WriteAllText(Path.Combine(root, "Lenovo", "System Update", "Weekly"), "x");
                List<string> n = new WindowsConflictTasks(root).Names();
                T.Check(n.Contains(@"\TVSUUpdateTask") && n.Contains(@"\Lenovo\System Update\Weekly"), "task paths from the folder");
            }
            finally { try { Directory.Delete(root, true); } catch (Exception) { } }
        }

        // ---------- the agent, the status, the registry ----------

        static List<UpdateSourceConflict> Sample()
        {
            return DemoSmart.Conflicts();
        }

        public static void TestAgentReadsConflictsOnce()
        {
            SmartAgentDeps d = new SmartAgentDeps();
            int calls = 0;
            d.Conflicts = delegate { calls++; return Sample(); };
            T.Equal(2, SmartAgent.ReadConflicts(d).Count, "the detector result");
            T.Equal(1, calls, "one call");
            d.Conflicts = delegate { throw new InvalidOperationException("boom"); };
            T.Equal(0, SmartAgent.ReadConflicts(d).Count, "a failing detector gives none");
            d.Conflicts = delegate { return null; };
            T.Equal(0, SmartAgent.ReadConflicts(d).Count, "null gives none");
            d.Conflicts = null;
            T.Equal(0, SmartAgent.ReadConflicts(d).Count, "no detector gives none");
        }

        public static void TestStatusJsonRoundTrip()
        {
            SmartStatus s = new SmartStatus();
            s.WrittenAt = new DateTime(2026, 12, 16, 10, 0, 0);
            s.Conflicts = Sample();
            SmartStatus back = SmartJson.ReadStatus(SmartJson.WriteStatus(s));
            T.Check(back != null && back.Conflicts.Count == 2, "two conflicts back");
            T.Equal(SmartConflicts.DellCommandUpdate, back.Conflicts[1].Source, "source");
            T.Equal(s.Conflicts[0].Fix, back.Conflicts[0].Fix, "fix kept");
            T.Equal(s.Conflicts[1].Evidence, back.Conflicts[1].Evidence, "evidence kept");
            SmartStatus none = SmartJson.ReadStatus(SmartJson.WriteStatus(new SmartStatus()));
            T.Equal(0, none.Conflicts.Count, "no conflicts");
            SmartStatus old = SmartJson.ReadStatus("{\"Version\":1,\"Enabled\":true}");
            T.Check(old != null && old.Conflicts.Count == 0, "an older status file has no conflicts");
            SmartStatus bad = SmartJson.ReadStatus("{\"Conflicts\":[1,\"x\",{\"Source\":\"\"},{\"Source\":\"A b|c\",\"Text\":\"t\"}]}");
            T.Check(bad != null && bad.Conflicts.Count == 1 && bad.Conflicts[0].Source == "Abc", "bad entries are dropped, the source id is cleaned");
        }

        public static void TestRegistryValues()
        {
            SmartStatus s = new SmartStatus();
            s.Conflicts = Sample();
            Dictionary<string, object> v = SmartStatusWriter.Values(s, new SmartState(), new DateTime(2026, 12, 16, 10, 0, 0), RestartSchedule.Weekly);
            T.Equal("WindowsUpdateDrivers,DellCommandUpdate", v["Conflicts"], "comma list");
            T.Equal(2, v["ConflictCount"], "count");
            Dictionary<string, object> e = SmartStatusWriter.Values(new SmartStatus(), new SmartState(), DateTime.Now, RestartSchedule.Weekly);
            T.Equal("", e["Conflicts"], "empty list");
            T.Equal(0, e["ConflictCount"], "zero");
            T.Check(SmartStatusWriter.Describe(s, RestartSchedule.Weekly).Contains("Other update tool: Windows Update also installs drivers"), "describe lists them");
            foreach (SmartValue sv in SmartRollout.Values) if (sv.Name == "Conflicts" || sv.Name == "ConflictCount") T.Check(v.ContainsKey(sv.Name), "the writer has " + sv.Name);
        }

        // ---------- PV1 and the Fleet tab ----------

        public static void TestPv1RoundTrip()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Early"; s.Schedule = "Weekly"; s.On = true; s.Waiting = 1; s.Summary = "ok";
            s.Conflicts = new List<string> { SmartConflicts.WindowsUpdateDrivers, SmartConflicts.DellCommandUpdate };
            string line = Pv1.Line(s);
            T.Check(line.Contains("|err=|conflicts=WindowsUpdateDrivers,DellCommandUpdate|sum=ok"), "the conflicts come before the summary");
            Pv1Status back = Pv1.Parse(line);
            T.Check(back.Conflicts != null && back.Conflicts.Count == 2 && back.Conflicts[1] == SmartConflicts.DellCommandUpdate, "parsed");
            T.Equal("ok", back.Summary, "summary after the conflicts");
            s.Conflicts = null;
            T.Check(!Pv1.Line(s).Contains("conflicts="), "no key without conflicts (an older line stays the same)");
            T.Check(Pv1.Parse(Pv1.Line(s)).Conflicts == null, "no conflicts key: null");
            Pv1Status hostile = Pv1.Parse("PV1|ring=Early|conflicts=A;B,C d,,<script>,Ok|sum=x");
            T.Equal(4, hostile.Conflicts.Count, "junk is cleaned and empties dropped");
            T.Equal("AB", hostile.Conflicts[0], "cleaned id");
            Pv1Status many = Pv1.Parse("PV1|conflicts=a,b,c,d,e,f,g,h,i,j,k,l,m|sum=x");
            T.Equal(10, many.Conflicts.Count, "at most ten");
            T.Check(Pv1.Parse("PV1|conflicts=" + new string('x', 500) + "|sum=y").Conflicts.Count == 0, "a too long list is ignored");
        }

        public static void TestStatusScriptCarriesConflicts()
        {
            string s = SmartRollout.StatusScript();
            T.Check(s.Contains("'Conflicts'") && s.Contains("'|conflicts='"), "script reads and writes the conflicts");
            T.Check(s.IndexOf("'|conflicts='", StringComparison.Ordinal) < s.IndexOf("'|sum='", StringComparison.Ordinal), "conflicts before the summary");
            T.Check(s.Contains("[^A-Za-z0-9,]"), "the script keeps only letters, digits and commas");
        }

        static SmartDevice Dev(string name, string line)
        {
            SmartDevice d = new SmartDevice();
            d.Name = name;
            d.LastReport = DateTime.UtcNow;
            d.Status = Pv1.Parse(line);
            return d;
        }

        public static void TestFleetSummaryFilterCsv()
        {
            List<SmartDevice> l = new List<SmartDevice>();
            l.Add(Dev("A", "PV1|ring=Early|conflicts=WindowsUpdateDrivers,DellCommandUpdate|sum=x"));
            l.Add(Dev("B", "PV1|ring=Early|sum=x"));
            l.Add(Dev("C", "PV1|ring=Broad|conflicts=LenovoVantage|sum=x"));
            l.Add(new SmartDevice { Name = "D" });
            DateTime now = DateTime.Now;
            T.Equal(2, SmartFleet.Summarize(l, now).Conflicts, "PCs with other update tools");
            T.Equal(2, SmartFleet.Filter(l, 6, 0, "", now).Count, "filter");
            T.Equal(9, SmartFleet.Filters.Length, "nine filters");   // 1.5 (I): waits for approval
            T.Equal("Windows Update, Dell Command | Update", SmartFleet.ConflictsText(l[0]), "text");
            T.Equal("", SmartFleet.ConflictsText(l[1]), "no text for none");
            T.Equal("", SmartFleet.ConflictsText(l[3]), "no text without a status");
            string csv = SmartFleet.Csv(l, ",", now);
            T.Check(csv.Contains("Health problems,Other update tools,BIOS settings differing,Open high advisories,Last run"), "csv column");
            T.Check(csv.Contains("\"Windows Update, Dell Command | Update\""), "csv cell, quoted");
            List<SmartDevice> sorted = new List<SmartDevice>(l);
            sorted.Sort(delegate (SmartDevice a, SmartDevice b) { return SmartFleet.Compare(a, b, 7, true); });
            T.Equal("A", sorted[0].Name, "sorted by the number of tools");
        }

        public static void TestDemoFleetHasSomeConflicts()
        {
            List<SmartDevice> l = DemoFleetSmart.Devices();
            int n = SmartFleet.Summarize(l, DemoFleet.Now).Conflicts;
            T.Check(n > 5 && n < l.Count, "some, not all, demo PCs have other update tools: " + n);
        }

        // ---------- the pages ----------

        static bool NoDisplay()
        {
            return Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"));
        }

        public static void TestHomeLine()
        {
            T.Equal("", SmartConflicts.HomeLine(null), "none");
            T.Equal("", SmartConflicts.HomeLine(new List<UpdateSourceConflict>()), "empty");
            string t = SmartConflicts.HomeLine(Sample());
            T.Check(t.StartsWith("Other update tools can also install updates on this PC: Windows Update and Dell Command | Update."), "home line: " + t);
        }

        public static void TestSmartPageShowsTheTools()
        {
            if (NoDisplay()) { T.Skip("SmartConflictsTests: no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            DemoMode.Force = true;
            try
            {
                SmartPage p = new SmartPage();
                p.Reload();
                T.Check(p.ToolsCard.Visible, "the card shows");
                T.Equal(2, p.ToolsCard.Rows.Count, "a row per tool");
                SmartRow r = p.ToolsCard.Rows[1];
                T.Check(r.Primary.Contains("Dell Command | Update") && r.Secondary.Contains("dcu-cli") && r.Secondary.Contains("ScheduleMode"), "row has text, fix and evidence");
                T.Check(p.ToolsCard.Measure(800) > 80, "the card has a height");
                p.Dispose();
                HomePage h = new HomePage();
                h.Activate(null, null);
                h.Dispose();
            }
            finally { DemoMode.Force = null; }
        }
    }
}
