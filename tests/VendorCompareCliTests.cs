namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    public static class VendorCompareCliTests
    {
        sealed class Reg : IConflictRegistry
        {
            public object Get(string path, string name) { return null; }
            public List<string> ValueNames(string path) { return new List<string>(); }
            public bool KeyExists(string path) { return false; }
        }

        sealed class Tn : IConflictTasks
        {
            public List<string> L = new List<string>();
            public List<string> Names() { return L; }
        }

        sealed class Ap : IConflictApps
        {
            public List<InstalledApp> Apps() { return new List<InstalledApp>(); }
        }

        sealed class Ctl : ITaskControl
        {
            public Dictionary<string, bool> T = new Dictionary<string, bool>();
            public List<SwitchTask> List() { List<SwitchTask> l = new List<SwitchTask>(); foreach (KeyValuePair<string, bool> kv in T) { SwitchTask t = new SwitchTask(); t.Path = kv.Key; t.Enabled = kv.Value; l.Add(t); } return l; }
            public bool SetEnabled(string path, bool enabled, out string error) { error = null; T[path] = enabled; return true; }
        }

        sealed class Svc : IServiceControl
        {
            public string StartType(string name) { return null; }
            public bool SetStartType(string name, string startType, out string error) { error = null; return true; }
        }

        sealed class Mem : ISwitchStore
        {
            public string Text;
            public string Read() { return Text; }
            public void Write(string t) { Text = t; }
            public void Delete() { Text = null; }
        }

        static UpdateFinding F(string id, string title, string version, UpdateKind kind)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = new CatalogUpdate();
            f.Update.Id = id; f.Update.Title = title; f.Update.Version = version; f.Update.Kind = kind;
            f.State = UpdateState.Available;
            return f;
        }

        static CompareDeps Deps(VendorFx.FakeFiles files, VendorFx.FakeRunner run, Ctl ctl, Mem store, bool admin)
        {
            CompareDeps d = new CompareDeps();
            d.Files = files;
            d.Runner = run;
            d.Env = VendorFx.Env(admin);
            d.Admin = admin;
            Tn tn = new Tn();
            foreach (string k in ctl.T.Keys) tn.L.Add(k);
            d.Registry = new Reg();
            d.TaskNames = tn;
            d.Apps = new Ap();
            d.Tasks = ctl;
            d.Services = new Svc();
            d.Store = store;
            d.Version = "1.4.0";
            d.Now = delegate { return new DateTime(2026, 3, 5, 10, 0, 0); };
            d.Scan = delegate (CancellationToken c)
            {
                ScanResult r = new ScanResult();
                r.Findings.Add(F("RYKP3", "Dell Latitude 7440 System BIOS", "1.12.0", UpdateKind.Bios));
                r.Findings.Add(F("NX92P", "Intel Wi-Fi 6E AX211 Wireless Driver", "23.60.0.5", UpdateKind.Driver));
                r.Findings.Add(F("OWN01", "Only PatchVice Thing Here", "1.0", UpdateKind.Driver));
                return r;
            };
            return d;
        }

        static VendorFx.FakeFiles DellFiles(VendorFx.FakeRunner run)
        {
            VendorFx.FakeFiles f = new VendorFx.FakeFiles();
            f.Text[@"C:\Program Files\Dell\CommandUpdate\dcu-cli.exe"] = "";
            run.OnRun = delegate { f.Text[f.Work + @"\DCUApplicableUpdates.xml"] = VendorFx.Fixture("dell-DCUApplicableUpdates.xml"); };
            return f;
        }

        static List<string> Said;
        static Action<string> Say() { Said = new List<string>(); return delegate (string s) { Said.Add(s); }; }
        static string All() { return string.Join("\n", Said.ToArray()); }

        public static void TestHandles()
        {
            T.Check(CompareCli.Handles(new string[] { "/compare" }) && CompareCli.Handles(new string[] { "-switch", "/report" }) && CompareCli.Handles(new string[] { "--COMPARE=x" }), "cli: compare and switch are taken");
            T.Check(!CompareCli.Handles(new string[] { "/scan" }) && !CompareCli.Handles(new string[0]) && !CompareCli.Handles(null) && !CompareCli.Handles(new string[] { "compare" }), "cli: other words are not");
        }

        public static void TestCompareWithoutRun()
        {
            VendorFx.FakeRunner run = new VendorFx.FakeRunner();
            CompareDeps d = Deps(DellFiles(run), run, new Ctl(), new Mem(), true);
            int code = CompareCli.Run(new string[] { "/compare" }, d, Say(), Vendor.Dell);
            T.Equal(0, code, "compare: status only is fine");
            T.Equal(0, run.Calls.Count, "compare: the vendor tool is not run without /run");
            T.Check(All().Contains("Dell Command Update: found") && All().Contains("Add /run"), "compare: says what it found and how to run");
            code = CompareCli.Run(new string[] { "/compare", "/json" }, d, Say(), Vendor.Dell);
            Dictionary<string, object> j = Json.Parse(All()) as Dictionary<string, object>;
            T.Check(code == 0 && j != null && (Json.Get(j, "tools") as List<object>).Count == 1, "compare: status as JSON");
            T.Equal(4, CompareCli.Run(new string[] { "/compare" }, d, Say(), Vendor.Unknown), "compare: another make is exit 4");
        }

        public static void TestCompareRunJsonAndFiles()
        {
            VendorFx.FakeRunner run = new VendorFx.FakeRunner();
            CompareDeps d = Deps(DellFiles(run), run, new Ctl(), new Mem(), true);
            string dir = Path.Combine(Path.GetTempPath(), "pvcmp" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string csv = Path.Combine(dir, "c.csv"), html = Path.Combine(dir, "c.html"), json = Path.Combine(dir, "c.json");
                int code = CompareCli.Run(new string[] { "/compare", "/run", "/json", json, "/csv", csv, "/html", html }, d, Say(), Vendor.Dell);
                T.Equal(1, code, "run: exit 1 when the lists differ: " + All());
                T.Equal(1, run.Calls.Count, "run: the tool was run once");
                T.Check(run.Calls[0].EndsWith("/scan -report=\"" + d.Files.MakeWorkFolder(true) + "\"", StringComparison.Ordinal), "run: with the scan command");
                Dictionary<string, object> j = Json.Parse(File.ReadAllText(json)) as Dictionary<string, object>;
                T.Check(j != null && (Json.Get(j, "summary") as string).StartsWith("PatchVice found 3, Dell Command Update found 6:", StringComparison.Ordinal), "run: summary in the JSON");
                T.Check(File.ReadAllText(csv).StartsWith("Result,Update", StringComparison.Ordinal), "run: csv written");
                string h = File.ReadAllText(html).ToLowerInvariant();
                T.Check(h.Contains("<style>") && !h.Contains("<script"), "run: html written without a script");
                T.Equal(0, CompareCli.Run(new string[] { "/compare", "/run", "/json" }, d, Say(), Vendor.Dell) == 1 ? 0 : 1, "run: /json to the console works");
                T.Check(Json.Parse(All()) is Dictionary<string, object>, "run: console JSON parses");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestCompareRunNoTool()
        {
            VendorFx.FakeRunner run = new VendorFx.FakeRunner();
            CompareDeps d = Deps(new VendorFx.FakeFiles(), run, new Ctl(), new Mem(), true);
            int code = CompareCli.Run(new string[] { "/compare", "/run" }, d, Say(), Vendor.Dell);
            T.Equal(4, code, "no tool: exit 4");
            T.Equal(0, run.Calls.Count, "no tool: nothing run");
            run.Exit = 4;
            VendorFx.FakeRunner run2 = new VendorFx.FakeRunner();
            run2.Exit = 4;
            VendorFx.FakeFiles f2 = new VendorFx.FakeFiles();
            f2.Text[@"C:\Program Files\Dell\CommandUpdate\dcu-cli.exe"] = "";
            T.Equal(2, CompareCli.Run(new string[] { "/compare", "/run" }, Deps(f2, run2, new Ctl(), new Mem(), true), Say(), Vendor.Dell), "tool failed: exit 2");
        }

        public static void TestBadArguments()
        {
            VendorFx.FakeRunner run = new VendorFx.FakeRunner();
            CompareDeps d = Deps(new VendorFx.FakeFiles(), run, new Ctl(), new Mem(), true);
            T.Equal(2, CompareCli.Run(new string[] { "/compare", "/bogus" }, d, Say(), Vendor.Dell), "args: unknown option");
            T.Equal(2, CompareCli.Run(new string[] { "/compare", "/csv" }, d, Say(), Vendor.Dell), "args: /csv needs a file");
            T.Equal(2, CompareCli.Run(new string[] { "/compare", "/switch" }, d, Say(), Vendor.Dell), "args: both modes");
            T.Equal(2, CompareCli.Run(new string[] { "/switch" }, d, Say(), Vendor.Dell), "args: /switch alone");
            T.Equal(2, CompareCli.Run(new string[] { "/switch", "/report", "/undo" }, d, Say(), Vendor.Dell), "args: two switch modes");
            T.Equal(2, CompareCli.Run(new string[] { "/compare", "stray" }, d, Say(), Vendor.Dell), "args: a stray word");
        }

        public static void TestSwitchCli()
        {
            VendorFx.FakeRunner run = new VendorFx.FakeRunner();
            Ctl ctl = new Ctl();
            ctl.T[@"\Dell\CommandUpdate\Dell Command Update"] = true;
            Mem store = new Mem();
            CompareDeps d = Deps(DellFiles(run), run, ctl, store, true);
            T.Equal(0, CompareCli.Run(new string[] { "/switch", "/report" }, d, Say(), Vendor.Dell), "switch report: exit 0");
            T.Check(All().Contains("disable task \\Dell\\CommandUpdate\\Dell Command Update") && All().Contains("Suggested PatchVice Smart updates settings"), "switch report: text");
            T.Equal(2, CompareCli.Run(new string[] { "/switch", "/apply" }, d, Say(), Vendor.Dell), "switch apply: without /confirm it fails");
            T.Check(ctl.T[@"\Dell\CommandUpdate\Dell Command Update"] && store.Text == null, "switch apply: nothing changed without /confirm");
            CompareDeps user = Deps(DellFiles(run), run, ctl, store, false);
            T.Equal(2, CompareCli.Run(new string[] { "/switch", "/apply", "/confirm" }, user, Say(), Vendor.Dell), "switch apply: not admin fails");
            T.Check(ctl.T[@"\Dell\CommandUpdate\Dell Command Update"], "switch apply: not admin changes nothing");
            T.Equal(0, CompareCli.Run(new string[] { "/switch", "/apply", "/confirm" }, d, Say(), Vendor.Dell), "switch apply: ok");
            T.Check(!ctl.T[@"\Dell\CommandUpdate\Dell Command Update"] && store.Text != null, "switch apply: the task is off and recorded");
            T.Equal(0, CompareCli.Run(new string[] { "/switch", "/apply", "/confirm" }, d, Say(), Vendor.Dell), "switch apply again: ok, nothing more");
            T.Equal(0, CompareCli.Run(new string[] { "/switch", "/undo" }, d, Say(), Vendor.Dell), "switch undo: ok");
            T.Check(ctl.T[@"\Dell\CommandUpdate\Dell Command Update"] && store.Text == null, "switch undo: restored");
        }

        public static void TestUsageInHelp()
        {
            string u = PatchCli.Usage();
            T.Check(u.Contains("/compare") && u.Contains("/switch /undo"), "help: compare and switch are in the usage");
        }

        public static void TestDemo()
        {
            CompareResult dell = VendorCompareDemo.Result(Vendor.Dell);
            T.Equal("PatchVice found 14, Dell Command Update found 12: 11 the same, 3 only PatchVice, 1 only Dell Command Update.", dell.Summary, "demo dell: the summary of the brief");
            CompareResult hp = VendorCompareDemo.Result(Vendor.HP);
            T.Check(hp.Different >= 1 && hp.OnlyVendor >= 1 && hp.OnlyPatchVice >= 1 && hp.Both >= 1, "demo hp: every kind of row");
            CompareResult len = VendorCompareDemo.Result(Vendor.Lenovo);
            T.Check(len.Different >= 1 && len.OnlyVendor >= 1 && len.Both >= 1, "demo lenovo: rows");
            foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP, Vendor.Lenovo })
            {
                CompareDeps d = VendorCompareDemo.Demo(v);
                List<VendorToolStatus> tools = d.Tools(v);
                T.Check(VendorCompareService.Pick(tools) != null, "demo " + v + ": a tool that can list");
                SwitchReport sr = d.SwitchReportWithState(v, null);
                T.Check(sr.Tasks.Count > 0 && sr.RegText.Contains("PatchVice\\Smart"), "demo " + v + ": switch report with tasks");
                SwitchOutcome o = d.TurnOff(sr, true);
                T.Check(o.Ok && o.Done.Count == sr.Tasks.Count, "demo " + v + ": turn off");
                T.Check(d.Undo().Ok && !VendorSwitchApply.HasRecord(d.Store), "demo " + v + ": undo");
            }
        }
    }
}
