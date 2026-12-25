namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    public static class ProvisionTests
    {
        // ---------- fakes ----------

        sealed class FakeSys : IProvisionSystem
        {
            public bool Admin = true;
            public string Pd = TestKit.TempDir();
            public DateTime Clock = new DateTime(2026, 3, 12, 10, 0, 0);
            public DateTime? Boot = new DateTime(2026, 3, 12, 6, 0, 0);
            public bool? Pending = false;
            public HashSet<string> Dirs = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, object> Values = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            public HashSet<string> Keys = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public Dictionary<string, object> Record;
            public bool IsAdmin { get { return Admin; } }
            public string ProgramData { get { return Pd; } }
            public DateTime Now { get { return Clock; } }
            public DateTime? LastBoot { get { return Boot; } }
            public bool? RebootPending { get { return Pending; } }
            public bool DirectoryExists(string path) { return Dirs.Contains(path) || Directory.Exists(path); }
            public bool FileExists(string path) { return File.Exists(path); }
            public object HklmValue(string subKey, string name) { object v; return Values.TryGetValue(subKey + "|" + name, out v) ? v : null; }
            public bool HklmKeyExists(string subKey) { return Keys.Contains(subKey); }
            public string[] HklmSubKeys(string subKey) { return new string[0]; }
            public void WriteRecord(Dictionary<string, object> values) { Record = values; }
            public void CopyFile(string from, string to) { File.Copy(from, to, true); }
        }

        sealed class FakeTs : ITsEnvironment
        {
            public Dictionary<string, string> Vars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string Get(string name) { string v; return Vars.TryGetValue(name, out v) ? v : ""; }
            public void Set(string name, string value) { Vars[name] = value; }
        }

        sealed class FakeInstaller : IProvisionInstaller
        {
            public FakeSys Sys;
            public int MinutesPerItem;
            public Dictionary<string, InstallResult> Results = new Dictionary<string, InstallResult>();
            public Dictionary<string, string> Messages = new Dictionary<string, string>();
            public List<string> Installed = new List<string>();
            public HashSet<string> NeverRan = new HashSet<string>();
            public InstallOptions Last;

            public InstallOutcome InstallOne(UpdateFinding f, InstallOptions o)
            {
                Last = o;
                Installed.Add(f.Update.Id);
                if (Sys != null) Sys.Clock = Sys.Clock.AddMinutes(MinutesPerItem);
                InstallOutcome oc = new InstallOutcome();
                oc.Finding = f;
                InstallResult r;
                oc.Result = Results.TryGetValue(f.Update.Id, out r) ? r : InstallResult.Success;
                oc.InstallerRan = !NeverRan.Contains(f.Update.Id);
                string m;
                oc.Message = Messages.TryGetValue(f.Update.Id, out m) ? m : "ok";
                return oc;
            }
        }

        sealed class Rig : IDisposable
        {
            public FakeSys Sys = new FakeSys();
            public FakeTs Ts;
            public FakeInstaller Inst = new FakeInstaller();
            public FakeFetcher Fetcher = new FakeFetcher();
            public FakeCatalog Catalog = new FakeCatalog();
            public DeviceInfo Device = TestKit.Device();
            public CliPolicy Policy = new CliPolicy();
            public List<string> Out = new List<string>();
            public CliDeps Cli = new CliDeps();

            public Rig()
            {
                Inst.Sys = Sys;
                Cli.ReadDevice = delegate { return Device; };
                Cli.Source = delegate { return new FakeSource(); };
                Cli.Scanner = delegate
                {
                    Dictionary<Vendor, IVendorCatalog> d = new Dictionary<Vendor, IVendorCatalog>();
                    d[Vendor.Dell] = Catalog;
                    return new Scanner(d);
                };
                Cli.Probe = delegate { return new FakeProbe(); };
                Cli.Version = "9.9.9";
            }

            public UpdateFinding Add(string id, UpdateKind k, long sizeMb)
            {
                UpdateFinding f = TestKit.Update(Fetcher, id, k, "c-" + id);
                f.Update.Size = sizeMb * 1024 * 1024;
                Catalog.Findings.Add(f);
                return f;
            }

            public int Run(params string[] args)
            {
                Cli.Policy = Policy;
                ProvisionDeps d = new ProvisionDeps();
                d.Sys = Sys;
                d.Ts = Ts;
                d.Cli = Cli;
                d.Installer = delegate { return Inst; };
                d.NetworkUp = NetworkUp;
                d.Sleep = Sleep;
                d.Say = delegate (string s) { Out.Add(s); };
                d.Version = "9.9.9";
                List<string> a = new List<string>();
                a.Add("/provision");
                a.AddRange(args);
                return ProvisionRun.Run(a.ToArray(), d);
            }

            public Func<bool> NetworkUp;
            public Action<int> Sleep;

            public string Result { get { return Sys.Record == null ? null : (string)Sys.Record["Result"]; } }
            public string AllOut() { return string.Join("\n", Out.ToArray()); }
            public void Dispose() { TestKit.Delete(Sys.Pd); }
        }

        // ---------- 1.6.2: the Enrollment Status Page ----------

        // A BIOS that was never flashed must not stop the setup of the PC; one whose installer failed does.
        public static void TestFlashThatNeverRanDoesNotFailTheSetup()
        {
            using (Rig r = new Rig())
            {
                r.Add("B1", UpdateKind.Bios, 10);
                r.Inst.Results["B1"] = InstallResult.Failed;
                r.Inst.Messages["B1"] = "Download failed: timed out";
                r.Inst.NeverRan.Add("B1");
                T.Equal(0, r.Run(), "BIOS that could not be downloaded: exit 0");
                T.Equal("Partial", r.Result, "BIOS that could not be downloaded: partial");
                T.Check(r.AllOut().Contains("Nothing was flashed"), "the log says that nothing was flashed");
            }
            using (Rig r = new Rig())
            {
                r.Add("F1", UpdateKind.Firmware, 10);
                r.Inst.Results["F1"] = InstallResult.HashMismatch;
                r.Inst.NeverRan.Add("F1");
                T.Equal(0, r.Run(), "firmware file that does not match: not run, exit 0");
            }
        }

        public static void TestNetworkDriversComeLateAndTheNetworkIsWaitedFor()
        {
            using (Rig r = new Rig())
            {
                r.Add("B1", UpdateKind.Bios, 10);
                r.Add("W1", UpdateKind.Driver, 10).Update.Title = "Intel Wi-Fi driver";
                r.Add("A1", UpdateKind.Driver, 10).Update.Title = "Audio driver";
                r.Add("T1", UpdateKind.Driver, 10).Update.Title = "Bluetooth driver";
                int looks = 0, slept = 0;
                r.NetworkUp = delegate { looks++; return looks >= 3; };
                r.Sleep = delegate (int ms) { slept += ms; };
                r.Run();
                string order = string.Join(",", r.Inst.Installed.ToArray());
                T.Check(order == "A1,T1,W1,B1" || order == "T1,A1,W1,B1", "the network driver comes after the other drivers and before the BIOS: " + order);
                T.Check(looks == 3 && slept == 15000, "waits until the network is back, once: " + looks + " looks");
            }
            // What needs the network driver still comes after it.
            List<UpdateFinding> l = new List<UpdateFinding>();
            FakeFetcher ff = new FakeFetcher();
            UpdateFinding w = TestKit.Update(ff, "W1", UpdateKind.Driver, "w"), n = TestKit.Update(ff, "N1", UpdateKind.Driver, "n");
            w.Update.Title = "Wireless LAN driver";
            n.Update.Title = "Management driver";
            n.Update.Requires = new List<string>(new string[] { "W1" });
            l.Add(w); l.Add(n);
            T.Check(ProvisionRules.NetworkLate(l)[0] == w, "an update that needs the network driver keeps its place after it");
        }

        // ---------- command line ----------

        public static void TestArgsParse()
        {
            ProvisionArgs a = ProvisionArgs.Parse(new string[] { "/provision" }, 30, 1024);
            T.Check(a.Error == null && !a.KindsGiven && !a.NoBios, "plain");
            T.Equal(30, a.TimeoutMinutes, "default timeout");
            T.Equal(1024L, a.MaxSizeMb, "default size cap");
            a = ProvisionArgs.Parse(new string[] { "/provision", "/kind", "driver,software", "/nobios", "/timeout", "45", "/maxsize=512", "/log", "C:\\x\\p.log" }, 30, 1024);
            T.Check(a.Error == null && a.KindsGiven && a.Kinds.Contains(UpdateKind.Software) && a.Kinds.Contains(UpdateKind.Driver), "kinds");
            T.Check(a.NoBios, "nobios");
            T.Equal(45, a.TimeoutMinutes, "timeout");
            T.Equal(512L, a.MaxSizeMb, "max size inline");
            T.Equal("C:\\x\\p.log", a.LogFile, "log");
            a = ProvisionArgs.Parse(new string[] { "--PROVISION", "-timeout:5" }, 30, 1024);
            T.Check(a.Error == null && a.TimeoutMinutes == 5, "dashes and case");
            T.Check(ProvisionArgs.Parse(new string[] { "/provision", "/timeout", "0" }, 30, 1024).Error != null, "timeout zero");
            T.Check(ProvisionArgs.Parse(new string[] { "/provision", "/timeout", "x" }, 30, 1024).Error != null, "timeout text");
            T.Check(ProvisionArgs.Parse(new string[] { "/provision", "/maxsize", "-3" }, 30, 1024).Error != null, "size negative");
            T.Check(ProvisionArgs.Parse(new string[] { "/provision", "/kind", "toaster" }, 30, 1024).Error != null, "bad kind");
            T.Check(ProvisionArgs.Parse(new string[] { "/provision", "/log" }, 30, 1024).Error != null, "log needs value");
            T.Check(ProvisionArgs.Parse(new string[] { "/provision", "/bogus" }, 30, 1024).Error != null, "unknown");
            T.Check(ProvisionArgs.Parse(new string[] { "/scan" }, 30, 1024).Error != null, "needs /provision");
            T.Check(ProvisionCli.Handles(new string[] { "/provision", "/nobios" }), "cli handles /provision");
            T.Check(!ProvisionCli.Handles(new string[] { "/scan" }), "cli ignores /scan");
        }

        public static void TestKindsAndPolicy()
        {
            ProvisionArgs a = ProvisionArgs.Parse(new string[] { "/provision" }, 30, 1024);
            List<UpdateKind> k = ProvisionRules.Kinds(a, null);
            T.Check(k.Contains(UpdateKind.Bios) && k.Contains(UpdateKind.Driver) && k.Contains(UpdateKind.Firmware) && k.Contains(UpdateKind.Dock), "default kinds");
            T.Check(!k.Contains(UpdateKind.Software), "software only when named");
            a = ProvisionArgs.Parse(new string[] { "/provision", "/nobios" }, 30, 1024);
            T.Check(!ProvisionRules.Kinds(a, null).Contains(UpdateKind.Bios), "nobios");
            a = ProvisionArgs.Parse(new string[] { "/provision", "/kind", "software" }, 30, 1024);
            k = ProvisionRules.Kinds(a, null);
            T.Check(k.Count == 1 && k[0] == UpdateKind.Software, "software named");
            a = ProvisionArgs.Parse(new string[] { "/provision", "/kind", "bios,driver" }, 30, 1024);
            CliPolicy p = new CliPolicy(); p.DisableBiosUpdates = true;
            T.Check(!ProvisionRules.Kinds(a, p).Contains(UpdateKind.Bios), "policy removes BIOS");
            p = new CliPolicy(); p.AllowedKinds = new List<UpdateKind> { UpdateKind.Driver };
            k = ProvisionRules.Kinds(a, p);
            T.Check(k.Count == 1 && k[0] == UpdateKind.Driver, "allowed kinds");
        }

        // ---------- plan ----------

        public static void TestPlanOrderAndSize()
        {
            using (Rig r = new Rig())
            {
                r.Add("B1", UpdateKind.Bios, 10);
                r.Add("D1", UpdateKind.Driver, 10);
                r.Add("F1", UpdateKind.Firmware, 10);
                r.Add("S1", UpdateKind.Software, 10);
                r.Add("K1", UpdateKind.Dock, 10);
                List<UpdateKind> kinds = ProvisionRules.Kinds(ProvisionArgs.Parse(new string[] { "/provision" }, 30, 1024), null);
                List<UpdateFinding> items = ProvisionRules.Order(r.Catalog.Findings, kinds);
                T.Equal(4, items.Count, "software left out");
                T.Equal(UpdateKind.Bios, items[items.Count - 1].Update.Kind, "BIOS last");
                T.Check(items[0].Update.Kind != UpdateKind.Bios, "driver side first");
                r.Catalog.Findings[1].RestartPending = true;
                T.Equal(3, ProvisionRules.Order(r.Catalog.Findings, kinds).Count, "restart pending item is not installed again");
                T.Check(ProvisionRules.OverSizeCap(r.Catalog.Findings[0].Update, 5), "10 MB over 5 MB cap");
                T.Check(!ProvisionRules.OverSizeCap(r.Catalog.Findings[0].Update, 10), "10 MB fits 10 MB cap");
                r.Catalog.Findings[0].Update.Size = 0;
                T.Check(!ProvisionRules.OverSizeCap(r.Catalog.Findings[0].Update, 1), "unknown size is not skipped");
            }
        }

        public static void TestRunInstallsBiosLast()
        {
            using (Rig r = new Rig())
            {
                r.Add("B1", UpdateKind.Bios, 10);
                r.Add("D1", UpdateKind.Driver, 10);
                r.Add("D2", UpdateKind.Driver, 10);
                int code = r.Run();
                T.Equal(3010, code, "BIOS staged means restart");
                T.Equal("B1", r.Inst.Installed[r.Inst.Installed.Count - 1], "BIOS installed last");
                T.Equal(3, r.Inst.Installed.Count, "all three");
                T.Check(r.Inst.Last.NoReboot && r.Inst.Last.IgnorePendingReboot && r.Inst.Last.SuspendBitLocker, "options: no reboot, own pending rule, BitLocker suspend");
                T.Equal("RestartNeeded", r.Result, "result");
            }
        }

        public static void TestSizeCapSkipsWithLog()
        {
            using (Rig r = new Rig())
            {
                r.Add("D1", UpdateKind.Driver, 10);
                r.Add("D2", UpdateKind.Driver, 2000);
                int code = r.Run();
                T.Equal(0, code, "skip is not an error");
                T.Equal(1, r.Inst.Installed.Count, "big one skipped");
                T.Equal("Partial", r.Result, "partial");
                T.Equal(1, (int)r.Sys.Record["Skipped"], "skipped counted");
                T.Check(File.ReadAllText(MainLog(r)).Contains("size cap"), "log line");
                r.Inst.Installed.Clear();
                r.Run("/maxsize", "4096");
                T.Equal(2, r.Inst.Installed.Count, "cap raised");
            }
        }

        public static void TestTimeBudgetStopsAfterCurrentItem()
        {
            using (Rig r = new Rig())
            {
                r.Inst.MinutesPerItem = 20;
                r.Add("D1", UpdateKind.Driver, 10);
                r.Add("D2", UpdateKind.Driver, 10);
                r.Add("D3", UpdateKind.Driver, 10);
                r.Add("B1", UpdateKind.Bios, 10);
                int code = r.Run("/timeout", "30");
                T.Equal(2, r.Inst.Installed.Count, "two items fit (the second starts at 20 min, ends at 40)");
                T.Equal(0, code, "drivers only: nothing staged, partial, exit 0");
                T.Equal("Partial", r.Result, "partial");
                T.Equal(2, (int)r.Sys.Record["Skipped"], "driver 3 and BIOS skipped");
                T.Check(File.ReadAllText(MainLog(r)).Contains("time budget"), "log says why");
            }
        }

        // ---------- the pending restart rule ----------

        public static void TestPendingRestartRule()
        {
            DateTime now = new DateTime(2026, 3, 12, 10, 0, 0);
            T.Check(ProvisionRules.FreshBoot(now, now.AddMinutes(-9)), "9 minutes after boot is fresh");
            T.Check(!ProvisionRules.FreshBoot(now, now.AddMinutes(-10)), "10 minutes is not");
            T.Check(!ProvisionRules.FreshBoot(now, null), "unknown boot is not fresh");
            T.Check(ProvisionRules.FlashBlocked(true, false), "pending blocks");
            T.Check(!ProvisionRules.FlashBlocked(true, true), "fresh boot lets it through");
            T.Check(!ProvisionRules.FlashBlocked(false, false), "nothing pending");
            T.Check(!ProvisionRules.FlashBlocked(null, false), "unknown pending does not block");
            using (Rig r = new Rig())
            {
                r.Sys.Pending = true;
                r.Add("B1", UpdateKind.Bios, 10);
                r.Add("F1", UpdateKind.Firmware, 10);
                r.Add("D1", UpdateKind.Driver, 10);
                int code = r.Run();
                T.Equal(3010, code, "restart needed");
                T.Equal(1, r.Inst.Installed.Count, "only the driver");
                T.Equal("D1", r.Inst.Installed[0], "the driver");
                T.Equal(2, (int)r.Sys.Record["Skipped"], "BIOS and firmware wait");
                T.Equal(0, (int)r.Sys.Record["Failed"], "waiting is not a failure");
            }
            using (Rig r = new Rig())
            {
                r.Sys.Pending = true;
                r.Sys.Boot = r.Sys.Clock.AddMinutes(-5);
                r.Add("B1", UpdateKind.Bios, 10);
                r.Run();
                T.Equal(1, r.Inst.Installed.Count, "BIOS runs right after boot");
            }
        }

        // ---------- context ----------

        public static void TestContextDetection()
        {
            FakeSys s = new FakeSys();
            try
            {
                ProvisionContext c = ProvisionContext.Detect(s, null);
                T.Check(!c.Esp && !c.Osd && !c.WinPe, "standalone");
                T.Equal("Standalone", c.Name, "name");
                s.Keys.Add(ProvisionContext.EspSetupKey);
                c = ProvisionContext.Detect(s, null);
                T.Check(c.Esp, "ESP key, not completed");
                s.Values[ProvisionContext.EspSetupKey + "|HasProvisioningCompleted"] = 1;
                c = ProvisionContext.Detect(s, null);
                T.Check(!c.Esp && c.HasProvisioningCompleted, "completed provisioning is not ESP");
                FakeTs ts = new FakeTs();
                ts.Vars["_SMSTSLogPath"] = Path.Combine(s.Pd, "ts");
                c = ProvisionContext.Detect(s, ts);
                T.Check(c.Osd && !c.WinPe, "OSD");
                T.Equal(Path.Combine(s.Pd, "ts"), c.OsdLogFolder, "TS log path");
                ts.Vars["_SMSTSInWinPE"] = "TRUE";
                T.Check(ProvisionContext.Detect(s, ts).WinPe, "WinPE from the variable");
                s.Keys.Add(ProvisionContext.MiniNtKey);
                T.Check(ProvisionContext.Detect(s, null).WinPe, "WinPE from MiniNT");
            }
            finally { TestKit.Delete(s.Pd); }
        }

        public static void TestLogLocations()
        {
            FakeSys s = new FakeSys();
            try
            {
                ProvisionContext c = ProvisionContext.Detect(s, null);
                string pdLog = Path.Combine(Path.Combine(Path.Combine(s.Pd, "PatchVice"), "Logs"), "PatchVice-Provision.log");
                T.Equal(pdLog, c.LogFiles(null)[0], "no IME folder: ProgramData\\PatchVice\\Logs");
                s.Dirs.Add(c.ImeLogs);
                c = ProvisionContext.Detect(s, null);
                T.Equal(Path.Combine(c.ImeLogs, "PatchVice-Provision.log"), c.LogFiles(null)[0], "IME folder exists: it");
                T.Equal(1, c.LogFiles(null).Count, "one file outside OSD");
                T.Equal("my.log", c.LogFiles("my.log")[0], "/log wins");
                FakeTs ts = new FakeTs();
                ts.Vars["_SMSTSLogPath"] = Path.Combine(s.Pd, "ts");
                c = ProvisionContext.Detect(s, ts);
                List<string> l = c.LogFiles(null);
                T.Equal(2, l.Count, "OSD adds a copy");
                T.Equal(Path.Combine(Path.Combine(s.Pd, "ts"), "PatchVice-Provision.log"), l[1], "in the TS log folder");
            }
            finally { TestKit.Delete(s.Pd); }
        }

        static string MainLog(Rig r)
        {
            return Path.Combine(Path.Combine(Path.Combine(r.Sys.Pd, "PatchVice"), "Logs"), "PatchVice-Provision.log");
        }

        public static void TestLogFileIsCmTrace()
        {
            using (Rig r = new Rig())
            {
                r.Add("D1", UpdateKind.Driver, 10);
                r.Run();
                string text = File.ReadAllText(MainLog(r));
                string[] lines = text.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
                T.Check(lines.Length >= 4, "several lines");
                Regex rx = new Regex("^<!\\[LOG\\[.*\\]LOG\\]!><time=\"\\d\\d:\\d\\d:\\d\\d\\.\\d{3}[+-]\\d{3}\" date=\"\\d{1,2}-\\d{1,2}-\\d{4}\" component=\"PatchVice\" context=\"\" type=\"[123]\" thread=\"\\d+\" file=\"\">$");
                bool all = true;
                foreach (string line in lines) if (!rx.IsMatch(line)) { all = false; Console.WriteLine("bad line: " + line); }
                T.Check(all, "every line is CMTrace format");
                T.Check(text.Contains("provisioning mode"), "header");
            }
        }

        public static void TestOsdLogCopyAndRestartVariable()
        {
            using (Rig r = new Rig())
            {
                r.Ts = new FakeTs();
                string tsDir = Path.Combine(r.Sys.Pd, "ts");
                r.Ts.Vars["_SMSTSLogPath"] = tsDir;
                r.Add("B1", UpdateKind.Bios, 10);
                T.Equal(3010, r.Run(), "restart needed");
                T.Equal("true", r.Ts.Vars["SMSTSRebootRequested"], "task sequence asked to restart");
                string copy = Path.Combine(tsDir, "PatchVice-Provision.log");
                T.Check(File.Exists(copy), "log copied to the TS folder");
                T.Equal(File.ReadAllText(MainLog(r)), File.ReadAllText(copy), "same content");
            }
            using (Rig r = new Rig())
            {
                r.Ts = new FakeTs();
                r.Add("D1", UpdateKind.Driver, 10);
                r.Run();
                T.Check(!r.Ts.Vars.ContainsKey("SMSTSRebootRequested"), "no restart, no variable");
            }
        }

        public static void TestWinPeRefusal()
        {
            using (Rig r = new Rig())
            {
                r.Ts = new FakeTs();
                r.Ts.Vars["_SMSTSInWinPE"] = "true";
                r.Add("D1", UpdateKind.Driver, 10);
                T.Equal(4, r.Run(), "WinPE is 4");
                T.Check(r.AllOut().Contains("cannot run in Windows PE"), "says so");
                T.Equal(0, r.Inst.Installed.Count, "nothing installed");
                T.Check(r.Sys.Record == null, "no registry record in WinPE");
            }
        }

        public static void TestNotAdminAndBadArguments()
        {
            using (Rig r = new Rig())
            {
                r.Sys.Admin = false;
                T.Equal(1, r.Run(), "not admin");
                T.Check(r.AllOut().Contains("administrator"), "says so");
                T.Equal(1, r.Run("/timeout", "x"), "bad command line is 1");
            }
        }

        // ---------- exit codes and result ----------

        public static void TestDecideMatrix()
        {
            T.Equal(ProvisionResult.Done, ProvisionRules.Decide(false, false, false), "done");
            T.Equal(ProvisionResult.Partial, ProvisionRules.Decide(false, false, true), "partial");
            T.Equal(ProvisionResult.RestartNeeded, ProvisionRules.Decide(false, true, false), "restart");
            T.Equal(ProvisionResult.RestartNeeded, ProvisionRules.Decide(false, true, true), "restart beats partial");
            T.Equal(ProvisionResult.Failed, ProvisionRules.Decide(true, true, true), "flash failure beats all");
            T.Equal(0, ProvisionRules.ExitCode(ProvisionResult.Done), "done 0");
            T.Equal(0, ProvisionRules.ExitCode(ProvisionResult.Partial), "partial 0");
            T.Equal(3010, ProvisionRules.ExitCode(ProvisionResult.RestartNeeded), "restart 3010");
            T.Equal(1, ProvisionRules.ExitCode(ProvisionResult.Failed), "failed 1");
            T.Check(ProvisionRecord.CountsAsRun("Done") && ProvisionRecord.CountsAsRun("RestartNeeded") && ProvisionRecord.CountsAsRun("Partial") && !ProvisionRecord.CountsAsRun("Failed"), "detection results");
        }

        public static void TestRunExitMatrix()
        {
            using (Rig r = new Rig())
            {
                T.Equal(0, r.Run(), "nothing to do");
                T.Equal("Done", r.Result, "done");
            }
            using (Rig r = new Rig())
            {
                r.Add("D1", UpdateKind.Driver, 10);
                T.Equal(0, r.Run(), "driver installed");
                T.Equal("Done", r.Result, "done");
                T.Equal(1, (int)r.Sys.Record["Installed"], "installed count");
            }
            using (Rig r = new Rig())
            {
                r.Add("D1", UpdateKind.Driver, 10);
                r.Inst.Results["D1"] = InstallResult.SuccessReboot;
                T.Equal(3010, r.Run(), "driver needs restart");
            }
            using (Rig r = new Rig())
            {
                r.Add("D1", UpdateKind.Driver, 10);
                r.Inst.Results["D1"] = InstallResult.Failed;
                T.Equal(0, r.Run(), "driver failed: optional, exit 0");
                T.Equal("Partial", r.Result, "partial");
                T.Equal(1, (int)r.Sys.Record["Failed"], "failed counted");
            }
            using (Rig r = new Rig())
            {
                r.Add("B1", UpdateKind.Bios, 10);
                r.Add("D1", UpdateKind.Driver, 10);
                r.Inst.Results["B1"] = InstallResult.Failed;
                r.Inst.Results["D1"] = InstallResult.SuccessReboot;
                T.Equal(1, r.Run(), "BIOS failed: 1");
                T.Equal("Failed", r.Result, "failed");
            }
            using (Rig r = new Rig())
            {
                r.Add("F1", UpdateKind.Firmware, 10);
                r.Inst.Results["F1"] = InstallResult.Failed;
                T.Equal(1, r.Run(), "firmware failed: 1");
            }
            using (Rig r = new Rig())
            {
                r.Add("B1", UpdateKind.Bios, 10);
                r.Inst.Results["B1"] = InstallResult.Failed;
                r.Inst.Messages["B1"] = "Connect the charger first. A BIOS or firmware update must not run on battery.";
                T.Equal(0, r.Run(), "no power: a wait, not a failure");
                T.Equal("Partial", r.Result, "partial");
            }
            using (Rig r = new Rig())
            {
                r.Add("B1", UpdateKind.Bios, 10);
                r.Run("/nobios");
                T.Equal(0, r.Inst.Installed.Count, "/nobios");
            }
            using (Rig r = new Rig())
            {
                r.Add("D1", UpdateKind.Driver, 10);
                r.Catalog.Findings[0].RestartPending = true;
                r.Catalog.Findings[0].State = UpdateState.Available;
                T.Equal(3010, r.Run(), "an install that waits for a restart keeps asking for it");
            }
        }

        public static void TestFailedRequirementSkipsDependent()
        {
            using (Rig r = new Rig())
            {
                r.Add("D1", UpdateKind.Driver, 10);
                UpdateFinding d2 = r.Add("D2", UpdateKind.Driver, 10);
                d2.Update.Requires = new List<string> { "D1" };
                r.Inst.Results["D1"] = InstallResult.Failed;
                r.Run();
                T.Equal(1, r.Inst.Installed.Count, "dependent not run");
                T.Equal(1, (int)r.Sys.Record["Skipped"], "skipped");
            }
        }

        public static void TestUnsupportedAndScanErrors()
        {
            using (Rig r = new Rig())
            {
                r.Device.Vendor = Vendor.Unknown; r.Device.Manufacturer = "ASUSTeK";
                T.Equal(0, r.Run(), "unsupported make: 0 so that ESP goes on");
                T.Equal("Done", r.Result, "recorded");
                T.Check(r.Sys.Record.ContainsKey("Note"), "note says why");
                T.Check(File.ReadAllText(MainLog(r)).Contains("Nothing to do"), "log line");
            }
            using (Rig r = new Rig())
            {
                r.Catalog.LoadError = new IOException("offline");
                T.Equal(0, r.Run(), "catalog down: 0, Smart updates retry");
                T.Equal("Partial", r.Result, "partial");
            }
            using (Rig r = new Rig())
            {
                r.Cli.ReadDevice = delegate { throw new InvalidOperationException("wmi"); };
                T.Equal(0, r.Run(), "device read failure: 0");
            }
            using (Rig r = new Rig())
            {
                r.Policy.ReadOnly = true;
                r.Add("D1", UpdateKind.Driver, 10);
                T.Equal(0, r.Run(), "read only policy");
                T.Equal(0, r.Inst.Installed.Count, "nothing installed");
            }
        }

        public static void TestRegistryRecordValues()
        {
            using (Rig r = new Rig())
            {
                r.Sys.Clock = new DateTime(2026, 3, 12, 10, 0, 0);
                r.Inst.MinutesPerItem = 2;
                r.Add("D1", UpdateKind.Driver, 10);
                r.Add("D2", UpdateKind.Driver, 10);
                r.Inst.Results["D2"] = InstallResult.Failed;
                r.Add("D3", UpdateKind.Driver, 2000);
                r.Run();
                Dictionary<string, object> v = r.Sys.Record;
                string[] names = { "LastRun", "Version", "Result", "Installed", "Failed", "Skipped", "Duration", "Context" };
                foreach (string n in names) T.Check(v.ContainsKey(n), "value " + n);
                T.Equal("9.9.9", v["Version"], "version");
                T.Equal("Partial", v["Result"], "result");
                T.Equal(1, v["Installed"], "installed");
                T.Equal(1, v["Failed"], "failed");
                T.Equal(1, v["Skipped"], "skipped");
                T.Equal(240, v["Duration"], "duration seconds");
                T.Equal("2026-03-12T10:04:00", v["LastRun"], "last run");
                T.Equal("Standalone", v["Context"], "context");
                T.Equal(@"SOFTWARE\PatchVice\Provision", ProvisionRecord.KeyPath, "key");
            }
        }

        public static void TestRealInstallerThroughTheWrapper()
        {
            string dir = TestKit.TempDir();
            try
            {
                FakeSys sys = new FakeSys();
                FakeFetcher fetcher = new FakeFetcher();
                FakeRunner runner = new FakeRunner();
                FakeEnv env = new FakeEnv();
                FakeCatalog cat = new FakeCatalog();
                cat.Findings.Add(TestKit.Update(fetcher, "D1", UpdateKind.Driver, "one"));
                cat.Findings.Add(TestKit.Update(fetcher, "B1", UpdateKind.Bios, "two"));
                History hist = new History(Path.Combine(dir, "h.jsonl"));
                ProvisionDeps d = new ProvisionDeps();
                d.Sys = sys;
                d.Cli = new CliDeps();
                d.Cli.ReadDevice = delegate { return TestKit.Device(); };
                d.Cli.Source = delegate { return new FakeSource(); };
                d.Cli.Scanner = delegate { Dictionary<Vendor, IVendorCatalog> m = new Dictionary<Vendor, IVendorCatalog>(); m[Vendor.Dell] = cat; return new Scanner(m); };
                d.Cli.Probe = delegate { return new FakeProbe(); };
                d.Cli.Policy = new CliPolicy();
                d.Installer = delegate { return new InstallerProvisionInstaller(new Installer(new Downloader(fetcher, Path.Combine(dir, "dl")), runner, env, hist)); };
                d.Say = delegate (string s) { };
                d.Version = "9.9.9";
                int code = ProvisionRun.Run(new string[] { "/provision" }, d);
                T.Equal(3010, code, "BIOS staged");
                T.Equal(2, runner.Without("manage-bde").Count, "driver and BIOS installers ran");
                T.Check(runner.Calls[runner.Calls.Count - 1].Args.Contains("B1"), "BIOS last");
                T.Check(File.ReadAllText(Path.Combine(Path.Combine(Path.Combine(sys.Pd, "PatchVice"), "Logs"), "PatchVice-Provision.log")).Contains("--- BIOS"), "installer lines in the same log");
                TestKit.Delete(sys.Pd);
            }
            finally { TestKit.Delete(dir); }
        }

        // 1.3: the BIOS settings of the policy are written right before the restart that exit code 3010 asks for.
        public static void TestBiosSettingsBeforeTheRestartExit()
        {
            for (int pass = 0; pass < 3; pass++)
            {
                string dir = TestKit.TempDir();
                try
                {
                    FakeSys sys = new FakeSys();
                    FakeFetcher fetcher = new FakeFetcher();
                    FakeRunner runner = new FakeRunner();
                    FakeEnv env = new FakeEnv();
                    FakeCatalog cat = new FakeCatalog();
                    // pass 0: a BIOS (restart needed), pass 1: the hook fails, pass 2: only a driver without restart (hook not called).
                    if (pass < 2) cat.Findings.Add(TestKit.Update(fetcher, "B1", UpdateKind.Bios, "two"));
                    else cat.Findings.Add(TestKit.Update(fetcher, "D1", UpdateKind.Driver, "one"));
                    History hist = new History(Path.Combine(dir, "h.jsonl"));
                    ProvisionDeps d = new ProvisionDeps();
                    d.Sys = sys;
                    d.Cli = new CliDeps();
                    d.Cli.ReadDevice = delegate { return TestKit.Device(); };
                    d.Cli.Source = delegate { return new FakeSource(); };
                    d.Cli.Scanner = delegate { Dictionary<Vendor, IVendorCatalog> m = new Dictionary<Vendor, IVendorCatalog>(); m[Vendor.Dell] = cat; return new Scanner(m); };
                    d.Cli.Probe = delegate { return new FakeProbe(); };
                    d.Cli.Policy = new CliPolicy();
                    d.Installer = delegate { return new InstallerProvisionInstaller(new Installer(new Downloader(fetcher, Path.Combine(dir, "dl")), runner, env, hist)); };
                    d.Say = delegate (string s) { };
                    d.Version = "9.9.9";
                    int calls = 0;
                    int p2 = pass;
                    d.BiosEnforce = delegate (DeviceInfo dev, Action<string> say)
                    {
                        calls++;
                        if (p2 == 1) throw new InvalidOperationException("access denied");
                        return "1 setting written";
                    };
                    int code = ProvisionRun.Run(new string[] { "/provision" }, d);
                    if (pass == 0) { T.Equal(3010, code, "restart asked for"); T.Equal(1, calls, "settings written once, right before"); }
                    else if (pass == 1) { T.Equal(3010, code, "a failing write does not change the exit code"); T.Equal(1, calls, "tried"); }
                    else { T.Equal(0, code, "no restart"); T.Equal(0, calls, "no restart, no write"); }
                    TestKit.Delete(sys.Pd);
                }
                finally { TestKit.Delete(dir); }
            }
        }

        public static void TestPolicyValues()
        {
            Func<string, object> old = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return null; };
                T.Equal(30, Policy.ProvisionTimeoutMinutes, "default timeout");
                T.Equal(1024, Policy.ProvisionMaxItemMb, "default size");
                Policy.Source = delegate (string n) { return n == "ProvisionTimeoutMinutes" ? (object)45 : n == "ProvisionMaxItemMB" ? (object)2048 : null; };
                T.Equal(45, Policy.ProvisionTimeoutMinutes, "policy timeout");
                T.Equal(2048, Policy.ProvisionMaxItemMb, "policy size");
                Policy.Source = delegate (string n) { return (object)0; };
                T.Equal(30, Policy.ProvisionTimeoutMinutes, "zero falls back");
                Policy.Source = delegate (string n) { return (object)"x"; };
                T.Equal(1024, Policy.ProvisionMaxItemMb, "text falls back");
            }
            finally { Policy.Source = old; }
        }
    }
}
