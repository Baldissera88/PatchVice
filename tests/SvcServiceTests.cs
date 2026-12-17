namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;
    using System.Xml;

    // The service as a whole: its settings, the MSI source, the worker step with fakes, /register with the service, the files it keeps.
    public static class SvcServiceTests
    {
        sealed class Agent : ISvcAgent
        {
            public bool Running;
            public int Starts;
            public bool Ok = true;
            public bool IsRunning() { return Running; }
            public bool Start(out string error) { error = Ok ? null : "no exe"; if (Ok) { Starts++; Running = true; } return Ok; }
        }

        sealed class Sess : ISvcSessionApi
        {
            public List<SvcSession> Sessions() { return new List<SvcSession>(); }
            public List<SvcProc> Processes() { return new List<SvcProc>(); }
            public bool StartTray(int id, string exe) { return true; }
        }

        sealed class Store : ISvcStore
        {
            public int? V;
            public int? LoadDailyMinutes() { return V; }
            public void SaveDailyMinutes(int m) { V = m; }
        }

        static string Temp()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-svc-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        public static void TestServiceConfigValues()
        {
            T.Equal("PatchViceSvc", SvcConfig.ServiceName, "service: name");
            T.Equal("PatchVice Service", SvcConfig.DisplayName, "service: display name");
            T.Check(SvcConfig.DelayedAutoStart, "service: delayed automatic start");
            T.Equal(86400, SvcConfig.FailureResetSeconds, "service: the failure count resets after a day");
            T.Equal(3, SvcConfig.FailureActionTypes.Length, "service: three failure actions");
            T.Check(SvcConfig.FailureActionTypes[0] == SvcConfig.SC_ACTION_RESTART && SvcConfig.FailureActionTypes[1] == SvcConfig.SC_ACTION_RESTART
                && SvcConfig.FailureActionTypes[2] == SvcConfig.SC_ACTION_NONE, "service: restart, restart, then nothing");
            T.Check(SvcConfig.FailureActionDelaysMs[0] == 60000 && SvcConfig.FailureActionDelaysMs[1] == 60000, "service: restart after 60 seconds");
            T.Check(SvcConfig.StopWaitMs <= 5000, "service: stop returns within 5 seconds");
            T.Equal("PatchViceSvc.exe", SvcConfig.ExeName, "service: exe name");
        }

        public static void TestHostFlags()
        {
            SvcHost h = new SvcHost();
            T.Check(h.CanHandleSessionChangeEvent, "service: handles session changes");
            T.Check(h.CanHandlePowerEvent, "service: handles power events");
            T.Check(h.CanStop && !h.CanPauseAndContinue, "service: can stop, not pause");
            T.Equal("PatchViceSvc", h.ServiceName, "service: the host has the service name");
        }

        public static void TestMsiSourceHasTheService()
        {
            string wxs = FindWxs();
            if (wxs == null) { T.Skip("service: PatchVice.wxs not found"); return; }
            XmlDocument d = new XmlDocument();
            d.Load(wxs);
            XmlNamespaceManager ns = new XmlNamespaceManager(d.NameTable);
            ns.AddNamespace("w", "http://schemas.microsoft.com/wix/2006/wi");
            XmlElement si = d.SelectSingleNode("//w:ServiceInstall", ns) as XmlElement;
            XmlElement sc = d.SelectSingleNode("//w:ServiceControl", ns) as XmlElement;
            T.Check(si != null && sc != null, "msi: ServiceInstall and ServiceControl are in PatchVice.wxs");
            if (si == null || sc == null) return;
            T.Equal("PatchViceSvc", si.GetAttribute("Name"), "msi: service name");
            T.Equal("PatchVice Service", si.GetAttribute("DisplayName"), "msi: display name");
            T.Check(si.GetAttribute("Description").Length > 10, "msi: description");
            T.Equal("auto", si.GetAttribute("Start"), "msi: automatic start");
            T.Equal("LocalSystem", si.GetAttribute("Account"), "msi: LocalSystem");
            T.Equal("normal", si.GetAttribute("ErrorControl"), "msi: error control normal");
            T.Equal("ownProcess", si.GetAttribute("Type"), "msi: own process");
            T.Equal("PatchViceSvc", sc.GetAttribute("Name"), "msi: control name");
            T.Equal("", sc.GetAttribute("Start"), "msi: the MSI does not start the service (/serviceconfig does, and a failed start is ignored)");
            T.Equal("both", sc.GetAttribute("Stop"), "msi: stop on install and uninstall");
            T.Equal("uninstall", sc.GetAttribute("Remove"), "msi: remove on uninstall");
            T.Equal("yes", sc.GetAttribute("Wait"), "msi: wait");
            XmlElement comp = si.ParentNode as XmlElement;
            XmlElement file = comp == null ? null : comp.SelectSingleNode("w:File", ns) as XmlElement;
            T.Check(file != null && file.GetAttribute("Source") == "PatchViceSvc.exe", "msi: the service component holds PatchViceSvc.exe");
            T.Check(d.SelectSingleNode("//w:ComponentRef[@Id='" + (comp == null ? "" : comp.GetAttribute("Id")) + "']", ns) != null, "msi: the service component is in the feature");
            // The old actions stay.
            T.Check(d.SelectSingleNode("//w:CustomAction[@Id='SmartRegister']", ns) != null, "msi: SmartRegister stays");
            T.Check(d.SelectSingleNode("//w:CustomAction[@Id='RestartNotices']", ns) != null, "msi: RestartNotices stays");
            XmlElement cfg = d.SelectSingleNode("//w:CustomAction[@Id='ServiceConfig']", ns) as XmlElement;
            T.Check(cfg != null && cfg.GetAttribute("ExeCommand") == "/serviceconfig", "msi: /serviceconfig action");
            // The service options and the clean-up of old tasks run after InstallServices (5800) and StartServices (5900).
            XmlElement seq = d.SelectSingleNode("//w:Custom[@Action='ServiceConfig']", ns) as XmlElement;
            T.Check(seq != null && int.Parse(seq.GetAttribute("Sequence")) > 5900, "msi: the service options are set after the service started");
        }

        static string FindWxs()
        {
            string d = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 5 && d != null; i++)
            {
                string f = Path.Combine(d, "PatchVice.wxs");
                if (File.Exists(f)) return f;
                d = Path.GetDirectoryName(d);
            }
            return File.Exists("PatchVice.wxs") ? "PatchVice.wxs" : null;
        }

        public static void TestBuildMakesTheServiceImage()
        {
            string root = Path.GetDirectoryName(FindWxs() ?? "");
            if (string.IsNullOrEmpty(root)) { T.Skip("service: root not found"); return; }
            string build = File.ReadAllText(Path.Combine(root, "build.sh"));
            T.Check(build.Contains("PatchViceSvc.exe") && build.Contains("-main:PatchVice.SvcProgram"), "build: build.sh makes PatchViceSvc.exe");
            T.Check(File.ReadAllText(Path.Combine(root, "sums.sh")).Contains("PatchViceSvc.exe"), "build: sums.sh lists PatchViceSvc.exe");
            T.Check(File.ReadAllText(Path.Combine(root, "build.ps1")).Contains("PatchViceSvc.exe"), "build: build.ps1 makes PatchViceSvc.exe");
            T.Check(File.ReadAllText(Path.Combine(root, "patch_msi.sh")).Contains("PatchViceSvcExe"), "build: patch_msi.sh gives the file its long name");
        }

        static SvcWorker Worker(Agent a, bool enabled, DateTime[] clock, Store store)
        {
            return Worker(a, enabled, clock, store, null);
        }

        static SvcWorker Worker(Agent a, bool enabled, DateTime[] clock, Store store, Action<string> log)
        {
            SvcWorkerDeps d = new SvcWorkerDeps();
            if (log != null) d.Log = log;
            d.Now = delegate { return clock[0]; };
            d.SmartEnabled = delegate { return enabled; };
            d.TrayWanted = delegate { return false; };
            d.Store = store ?? new Store();
            d.Agent = a;
            d.Sessions = new Sess();
            d.TrayExe = @"C:\Program Files\PatchVice\PatchVice.exe";
            d.ProgramFiles = new string[] { @"C:\Program Files" };
            d.Version = "1.3.0";
            d.Random = new Random(3);
            return new SvcWorker(d);
        }

        public static void TestWorkerStartsTheAgentWhenDue()
        {
            DateTime[] clock = new DateTime[] { new DateTime(2026, 12, 18, 9, 0, 0) };
            Agent a = new Agent();
            SvcWorker w = Worker(a, true, clock, null);
            w.Step();
            T.Equal(0, a.Starts, "worker: nothing at the start");
            clock[0] = clock[0].AddMinutes(5);
            w.Step();
            T.Equal(1, a.Starts, "worker: 5 minutes after the start the agent starts");
            clock[0] = clock[0].AddMinutes(1);
            w.Step();
            T.Equal(1, a.Starts, "worker: not while it runs");
            a.Running = false;
            clock[0] = clock[0].AddMinutes(1);
            w.Step();
            T.Equal(1, a.Starts, "worker: and not again at once");
            SvcStatus s = w.Snapshot();
            T.Check(s.SmartEnabled && s.LastRun.HasValue && s.NextRun.HasValue && s.Version == "1.3.0", "worker: the status");
        }

        public static void TestWorkerDoesNothingWhenSmartIsOff()
        {
            DateTime[] clock = new DateTime[] { new DateTime(2026, 12, 18, 9, 0, 0) };
            Agent a = new Agent();
            SvcWorker w = Worker(a, false, clock, null);
            clock[0] = clock[0].AddHours(5);
            w.Step();
            T.Equal(0, a.Starts, "worker: Smart updates off, no agent");
            T.Check(!w.AskRunNow(), "worker: run now is refused when Smart updates are off");
        }

        public static void TestWorkerRunNowAndFailure()
        {
            DateTime[] clock = new DateTime[] { new DateTime(2026, 12, 18, 9, 0, 0) };
            Agent a = new Agent();
            SvcWorker w = Worker(a, true, clock, null);
            T.Check(w.AskRunNow(), "worker: run now is taken");
            w.Step();
            T.Equal(1, a.Starts, "worker: run now starts the agent");
            a.Running = false;
            a.Ok = false;
            clock[0] = clock[0].AddHours(3);
            w.Step();
            T.Equal(1, a.Starts, "worker: a start that fails is not counted");
            clock[0] = clock[0].AddMinutes(1);
            w.Step();
            T.Equal(1, a.Starts, "worker: and is not tried every pass");
        }

        public static void TestWorkerStartupFailureIsNotTriedEveryPass()
        {
            DateTime[] clock = new DateTime[] { new DateTime(2026, 12, 18, 9, 0, 0) };
            Agent a = new Agent();
            a.Ok = false;
            int logged = 0;
            SvcWorker w = Worker(a, true, clock, null, delegate (string s) { if (s.Contains("could not be started")) logged++; });
            clock[0] = clock[0].AddMinutes(6);
            w.Step();
            clock[0] = clock[0].AddSeconds(2);
            w.Step();
            clock[0] = clock[0].AddSeconds(2);
            w.Step();
            T.Equal(1, logged, "worker: a startup trigger that fails is tried once, not every pass");
            a.Ok = true;
            clock[0] = clock[0].AddMinutes(11);
            w.Step();
            T.Equal(1, a.Starts, "worker: and again after 10 minutes");
        }

        public static void TestWorkerKeepsTheDailyTime()
        {
            Store st = new Store();
            DateTime[] clock = new DateTime[] { new DateTime(2026, 12, 18, 9, 0, 0) };
            SvcWorker w1 = Worker(new Agent(), true, clock, st);
            int first = w1.State.DailyMinutes;
            SvcWorker w2 = Worker(new Agent(), true, clock, st);
            T.Equal(first, w2.State.DailyMinutes, "worker: the daily time survives a restart of the service");
        }

        public static void TestStopDoesNotWaitForTheAgent()
        {
            DateTime[] clock = new DateTime[] { new DateTime(2026, 12, 18, 9, 0, 0) };
            Agent a = new Agent();
            a.Running = true;
            SvcWorker w = Worker(a, true, clock, null);
            w.Start();
            DateTime t0 = DateTime.UtcNow;
            w.Stop(1500);
            T.Check((DateTime.UtcNow - t0).TotalSeconds < 4, "worker: stop returns within seconds with an agent running");
        }

        public static void TestRegisterRefusesWithTheService()
        {
            string work = Temp();
            string pf = Path.Combine(work, "pf");
            List<string> calls = new List<string>();
            SmartTasks t = new SmartTasks(new TaskRunner(calls), delegate { return Path.Combine(pf, "PatchVice.exe"); }, new string[] { pf }, work, null, new Random(1));
            t.ServiceInstalled = delegate { return true; };
            string err = t.Register();
            T.Check(err != null && err.Contains("PatchVice Service"), "register: refuses with a plain message when the service is installed");
            bool created = false, deleted = false;
            foreach (string c in calls) { if (c.StartsWith("/create", StringComparison.Ordinal)) created = true; if (c.StartsWith("/delete", StringComparison.Ordinal)) deleted = true; }
            T.Check(!created, "register: no task is made");
            T.Check(deleted, "register: the old tasks are removed");
            calls.Clear();
            t.ServiceInstalled = delegate { return false; };
            T.Equal(null, t.Register(), "register: without the service it works as before");
            created = false;
            foreach (string c in calls) if (c.StartsWith("/create", StringComparison.Ordinal)) created = true;
            T.Check(created, "register: tasks are made without the service");
            Directory.Delete(work, true);
        }

        sealed class TaskRunner : IProcessRunner
        {
            readonly List<string> calls;
            public TaskRunner(List<string> calls) { this.calls = calls; }
            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                calls.Add(arguments);
                ProcessResult r = new ProcessResult();
                r.Started = true;
                r.ExitCode = 0;
                return r;
            }
        }

        public static void TestInstallProbe()
        {
            Func<bool> saved = SvcInstall.Probe;
            try
            {
                SvcInstall.Probe = delegate { return true; };
                T.Check(SvcInstall.IsInstalled(), "install: probe says installed");
                SvcInstall.Probe = delegate { throw new InvalidOperationException(); };
                T.Check(!SvcInstall.IsInstalled(), "install: a failing probe is not installed");
            }
            finally { SvcInstall.Probe = saved; }
        }

        public static void TestStoreAndLog()
        {
            string dir = Temp();
            SvcFileStore st = new SvcFileStore(Path.Combine(dir, "service.json"));
            T.Check(st.LoadDailyMinutes() == null, "store: nothing yet");
            st.SaveDailyMinutes(123);
            T.Equal(123, st.LoadDailyMinutes(), "store: saved");
            File.WriteAllText(Path.Combine(dir, "service.json"), "{\"dailyMinutes\": 9999}");
            T.Check(st.LoadDailyMinutes() == null, "store: out of range is ignored");
            File.WriteAllText(Path.Combine(dir, "service.json"), "garbage");
            T.Check(st.LoadDailyMinutes() == null, "store: garbage is ignored");
            SvcLog log = new SvcLog(dir);
            log.Write("PatchVice Service test line");
            string text = File.ReadAllText(log.FilePath);
            T.Check(text.Contains("<![LOG[PatchVice Service test line]LOG]!>"), "log: CMTrace line format");
            T.Equal("Service.log", Path.GetFileName(log.FilePath), "log: Service.log");
            Directory.Delete(dir, true);
        }

        public static void TestPipeHandlerWritesTheChoiceFile()
        {
            string dir = Temp();
            SvcWorker w = Worker(new Agent(), true, new DateTime[] { new DateTime(2026, 12, 18, 9, 0, 0) }, null);
            SvcPipeActions act = new SvcPipeActions(w, dir, Path.Combine(dir, "status.json"));
            string sid = "S-1-5-21-1-2-3-1001";
            PipeChoiceResult r = act.WriteChoice(sid, SmartChoiceRules.RestartNow, null);
            T.Check(r.Written, "choice: written");
            UserChoice c = SmartChoiceFile.Read(Path.Combine(dir, sid + ".json"));
            T.Check(c != null && c.Restart == "now" && c.Sid == sid, "choice: the file is as the tray writes it");
            DateTime until = DateTime.Now.AddHours(2);
            r = act.WriteChoice(sid, SmartChoiceRules.RestartLater, until);
            c = SmartChoiceFile.Read(Path.Combine(dir, sid + ".json"));
            T.Check(r.Written && c.Restart == "later" && c.SnoozeUntil.HasValue, "choice: later with a time");
            T.Check(!act.WriteChoice("..\\x", "now", null).Written, "choice: a SID that is not a SID writes nothing");
            T.Check(act.RestartDeadline() == null, "choice: no status file, no deadline");
            Directory.Delete(dir, true);
        }
    }
}
