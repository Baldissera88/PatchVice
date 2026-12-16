namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    public static class SmartAgentTests
    {
        // Wednesday 16 December 2026, 17:30.
        static readonly DateTime Now = new DateTime(2026, 12, 16, 17, 30, 0);

        sealed class FakeStore : ISmartStore
        {
            public SmartState State = new SmartState();
            public SmartStatus Status;
            public TonightRequest Tonight;
            public int Saves;
            public SmartState Load() { return State; }
            public void Save(SmartState s) { State = s; Saves++; }
            public SmartStatus LoadStatus() { return Status; }
            public void SaveStatus(SmartStatus s) { Status = s; }
            public TonightRequest LoadTonight() { return Tonight; }
            public void SaveTonight(TonightRequest t) { Tonight = t; }
        }

        sealed class FakePlanner : ISmartPlanner
        {
            public Func<List<UpdateFinding>, SmartState, SmartPlan> F;
            public int Calls;
            public SmartPlan Plan(List<UpdateFinding> findings, SmartSettings s, SmartState st, SmartSignals sig, DeviceInfo d)
            {
                Calls++;
                if (F != null) return F(findings, st);
                SmartPlan p = new SmartPlan();
                foreach (UpdateFinding f in findings)
                {
                    PlannedUpdate pu = new PlannedUpdate();
                    pu.Finding = f; pu.Action = SmartAction.InstallNow; pu.NeedsRestart = f.Update.RebootRequired;
                    p.Items.Add(pu);
                }
                return p;
            }
        }

        sealed class FakeHealth : ISmartHealth
        {
            public int Compares;
            public List<ProblemDevice> LastBefore, LastAfter;
            public List<HealthFinding> Result = new List<HealthFinding>();
            public List<HealthFinding> Compare(List<ProblemDevice> before, List<ProblemDevice> after, List<TouchedUpdate> touched, DateTime now)
            {
                Compares++; LastBefore = before; LastAfter = after;
                return Result;
            }
            public List<string> HoldKeysFor(List<HealthFinding> f)
            {
                List<string> l = new List<string>();
                foreach (HealthFinding h in f) l.Add(SmartKeys.Of(h.Update));
                return l;
            }
            public bool NeedsRestart(CatalogUpdate u) { return u.RebootRequired; }
        }

        sealed class FakeSignals : ISmartSignalsSource
        {
            public SmartSignals S = new SmartSignals();
            public List<UserChoice> C = new List<UserChoice>();
            public SmartSignals Read() { S.Now = Now; return S; }
            public List<UserChoice> Choices { get { return C; } }
        }

        sealed class FakeDevices : ISmartDevices
        {
            public int Reads;
            public List<ProblemDevice> Problems = new List<ProblemDevice>();
            public bool Fail;
            public List<ProblemDevice> ReadProblems() { Reads++; return Fail ? null : Problems; }
        }

        sealed class FakeInstaller : IInstallRunner
        {
            public List<UpdateFinding> Items;
            public InstallOptions Options;
            public int Runs;
            public Func<UpdateFinding, InstallResult> Result = delegate (UpdateFinding f) { return InstallResult.Success; };
            public List<InstallOutcome> Run(List<UpdateFinding> items, InstallOptions o, Action<InstallProgress> progress, CancellationToken cancel)
            {
                Runs++; Items = items; Options = o;
                List<InstallOutcome> l = new List<InstallOutcome>();
                foreach (UpdateFinding f in items)
                {
                    InstallOutcome oc = new InstallOutcome();
                    oc.Finding = f; oc.Result = Result(f); oc.Message = oc.Result == InstallResult.Failed ? "exit 5" : "ok";
                    l.Add(oc);
                }
                return l;
            }
        }

        sealed class FakeSystem : ISmartSystem
        {
            public List<int> Restarts = new List<int>();
            public string RestartError;
            public int MarkerCleared;
            public List<string> History = new List<string>();
            public List<DateTime> Scheduled = new List<DateTime>();
            public int TonightRemoved;
            public DateTime Now { get { return SmartAgentTests.Now; } }
            public string StartRestart(int seconds, string comment) { Restarts.Add(seconds); return RestartError; }
            public void ClearRebootMarker() { MarkerCleared++; }
            public void AddHistory(string title, string message) { History.Add(title); }
            public string ScheduleTonight(DateTime at) { Scheduled.Add(at); return null; }
            public void RemoveTonight() { TonightRemoved++; }
        }

        sealed class FakeRegistry : ISmartRegistry
        {
            public Dictionary<string, object> Values;
            public void Write(Dictionary<string, object> v) { Values = v; }
        }

        sealed class FakeLock : ISmartLock
        {
            public bool Free = true;
            public int Released;
            public bool TryEnter() { return Free; }
            public void Release() { Released++; }
        }

        sealed class Rig
        {
            public FakeStore Store = new FakeStore();
            public FakePlanner Planner = new FakePlanner();
            public FakeHealth Health = new FakeHealth();
            public FakeSignals Signals = new FakeSignals();
            public FakeDevices Devices = new FakeDevices();
            public FakeInstaller Installer = new FakeInstaller();
            public FakeSystem System = new FakeSystem();
            public FakeRegistry Registry = new FakeRegistry();
            public FakeLock Lock = new FakeLock();
            public SmartSettings Settings = new SmartSettings();
            public ScanResult Scan = new ScanResult();
            public int Scans;
            public bool ReadOnly;
            // Use the planner's window test (as the real agent does) instead of the simple one.
            public bool PlannerWindow;
            public List<string> Log = new List<string>();

            public Rig()
            {
                Settings.Enabled = true;
                Settings.Ring = Ring.Early;
                Scan.Device = new DeviceInfo();
                Scan.Device.Vendor = Vendor.Dell;
            }

            public int Run()
            {
                SmartAgentDeps d = new SmartAgentDeps();
                d.Settings = delegate { return Settings; };
                d.Store = Store; d.Planner = Planner; d.Health = Health; d.Signals = Signals; d.Devices = Devices;
                d.Scan = delegate { Scans++; return Scan; };
                d.Installer = Installer;
                d.Options = delegate (DeviceInfo dev) { return new InstallOptions(); };
                d.System = System; d.Registry = Registry; d.Lock = Lock;
                d.ReadOnly = delegate { return ReadOnly; };
                d.Log = delegate (string s) { Log.Add(s); };
                if (PlannerWindow) d.InWindow = delegate (DateTime t, SmartSettings s, SmartState st) { return SmartPlanner.InWindow(t, s, st); };
                return SmartAgent.RunCycle(d);
            }

            public UpdateFinding Add(string id, UpdateKind kind, bool restart)
            {
                UpdateFinding f = new UpdateFinding();
                f.Update = new CatalogUpdate();
                f.Update.Vendor = Vendor.Dell; f.Update.Id = id; f.Update.Title = "Update " + id; f.Update.Kind = kind;
                f.Update.RebootRequired = restart;
                f.Update.HardwareIds.Add("PCI\\VEN_8086&DEV_1");
                f.State = UpdateState.Available;
                Scan.Findings.Add(f);
                return f;
            }
        }

        static UserChoice Choice(string restart, int minutesAgo)
        {
            UserChoice c = new UserChoice();
            c.Sid = "S-1-5-21-1-2-3-1001"; c.WrittenAt = Now.AddMinutes(-minutesAgo); c.Restart = restart;
            return c;
        }

        static void Pending(SmartState st, DateTime since, DateTime deadline)
        {
            st.RestartPendingSince = since;
            st.RestartDeadline = deadline;
        }

        public static void TestDisabledWritesStatusAndStops()
        {
            Rig r = new Rig();
            r.Settings.Enabled = false;
            T.Equal(0, r.Run(), "exit");
            T.Equal(0, r.Scans, "no scan");
            T.Equal(0, r.Installer.Runs, "no install");
            T.Check(r.Store.Status != null && !r.Store.Status.Enabled, "status says off");
            T.Equal(0, r.Registry.Values["Enabled"], "registry says off");
            T.Equal(1, r.Lock.Released, "lock released");
        }

        public static void TestLockedOutDoesNothing()
        {
            Rig r = new Rig();
            r.Lock.Free = false;
            T.Equal(0, r.Run(), "exit");
            T.Equal(0, r.Scans, "no scan");
            T.Equal(0, r.Lock.Released, "no release of a lock that was not taken");
        }

        public static void TestScanErrorInstallsNothing()
        {
            Rig r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.Scan.Error = "The catalog could not be loaded.";
            T.Equal(2, r.Run(), "exit 2");
            T.Equal(0, r.Installer.Runs, "no install");
            T.Check(r.Store.Status.LastError.Contains("catalog"), "error in status");
            T.Check(((string)r.Registry.Values["LastError"]).Contains("catalog"), "error in registry");
            T.Equal(1, r.Store.Saves, "state saved");
        }

        public static void TestScanThrowing()
        {
            Rig r = new Rig();
            SmartAgentDeps d = new SmartAgentDeps();
            d.Settings = delegate { return r.Settings; };
            d.Store = r.Store; d.Signals = r.Signals; d.System = r.System; d.Registry = r.Registry; d.Lock = r.Lock; d.Health = r.Health;
            d.Scan = delegate { throw new InvalidOperationException("boom"); };
            T.Equal(2, SmartAgent.RunCycle(d), "exit 2");
            T.Check(r.Store.Status.LastError.Contains("boom"), "reason kept");
        }

        public static void TestNoRestartInstallUpdatesState()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Devices.Problems.Add(new ProblemDevice { DeviceId = "X", Name = "Old", Code = 10 });
            r.Add("A", UpdateKind.Driver, false);
            T.Equal(0, r.Run(), "exit");
            T.Equal(1, r.Installer.Runs, "installed");
            T.Check(r.Installer.Options.NoReboot, "no reboot");
            T.Check(!r.Installer.Options.AllowBiosOnBattery, "no BIOS on battery");
            T.Check(r.Installer.Options.IgnorePendingReboot, "ignores waiting restart");
            T.Equal(1, r.Store.State.AwaitingCheck.Count, "awaiting check");
            T.Equal(Now.AddDays(-2), r.Store.State.BootAtInstall, "boot remembered");
            T.Equal(1, r.Store.State.ProblemsBefore.Count, "devices with a problem saved before");
            T.Check(!r.Store.State.RestartPendingSince.HasValue, "no restart pending");
            T.Equal(1, r.Store.Status.Installed, "status installed");
            T.Equal(Now, r.Store.State.LastRun, "last run");
            T.Equal(2, r.Planner.Calls, "planned again after the install");
            T.Equal(1, r.Registry.Values["Installed"], "registry");
            T.Equal(0, r.Registry.Values["RestartPending"], "registry restart");
            T.Equal(0, r.System.Restarts.Count, "no restart");
        }

        public static void TestRestartUpdateSetsPendingAndExit3010()
        {
            Rig r = new Rig();
            r.Signals.S.UserSignedIn = true;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Add("B", UpdateKind.Bios, true);
            r.Installer.Result = delegate (UpdateFinding f) { return InstallResult.SuccessReboot; };
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st)
            {
                SmartPlan p = new SmartPlan();
                p.RestartDeadline = Now.AddHours(48);
                foreach (UpdateFinding f in l) p.Items.Add(new PlannedUpdate { Finding = f, Action = SmartAction.InstallNow, NeedsRestart = true });
                return p;
            };
            T.Equal(3010, r.Run(), "exit 3010");
            SmartState s = r.Store.State;
            T.Equal(Now, s.RestartPendingSince, "pending since");
            T.Equal(Now.AddHours(48), s.RestartDeadline, "deadline from the plan");
            T.Equal(Now, s.LastRestartRequested, "weekly rule starts");
            T.Equal(1, r.Registry.Values["RestartPending"], "registry");
            T.Check(s.AwaitingCheck[0].NeedsRestart, "touched needs restart");
            T.Equal(0, r.System.Restarts.Count, "no restart before the deadline");
        }

        public static void TestRidingAlongDoesNotCountAgainstTheWeeklyLimit()
        {
            Rig r = new Rig();
            r.Settings.RestartDay = DayOfWeek.Friday;
            r.Signals.S.WindowsRestartPending = true;
            r.Add("F", UpdateKind.Firmware, true);
            r.Run();
            T.Check(r.Store.State.RestartPendingSince.HasValue, "still waits for the restart");
            T.Check(!r.Store.State.LastRestartRequested.HasValue, "weekly limit untouched");
            T.Equal(Now.AddHours(r.Settings.RestartDeadlineHours), r.Store.State.RestartDeadline, "firmware (BitLocker suspended): deadline from the settings");
        }

        public static void TestRidingAlongSoftwareOutsideTheWindowGetsTheWindowDeadline()
        {
            Rig r = new Rig();
            r.Settings.RestartDay = DayOfWeek.Friday;
            r.Signals.S.WindowsRestartPending = true;
            r.Add("S", UpdateKind.Software, true);
            r.Run();
            T.Check(!r.Store.State.LastRestartRequested.HasValue, "weekly limit untouched");
            // Outside the window PatchVice does not force the restart before its own next window (Friday 18 Dec 17:00) and the deadline.
            T.Equal(new DateTime(2026, 12, 18, 17, 0, 0).AddHours(r.Settings.RestartDeadlineHours), r.Store.State.RestartDeadline, "deadline after the next window");
        }

        public static void TestFailureIsCounted()
        {
            Rig r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.Installer.Result = delegate (UpdateFinding f) { return InstallResult.Failed; };
            T.Equal(0, r.Run(), "a failed update is not a failed run");
            T.Equal(1, r.Store.State.Failures["Dell:A"], "failures");
            T.Equal(Now, r.Store.State.LastFailure["Dell:A"], "last failure");
            T.Equal(0, r.Store.State.AwaitingCheck.Count, "nothing to check");
            T.Check(r.Store.Status.LastError.Contains("exit 5"), "error text");
            T.Check(!r.Store.State.RestartPendingSince.HasValue, "no restart");
        }

        public static void TestSuccessClearsOldFailures()
        {
            Rig r = new Rig();
            r.Store.State.Failures["Dell:A"] = 2;
            r.Store.State.LastFailure["Dell:A"] = Now.AddDays(-3);
            r.Add("A", UpdateKind.Driver, false);
            r.Run();
            T.Check(!r.Store.State.Failures.ContainsKey("Dell:A"), "failures cleared");
            T.Check(!r.Store.State.LastFailure.ContainsKey("Dell:A"), "last failure cleared");
        }

        public static void TestNotApplicableChangesNothing()
        {
            Rig r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.Installer.Result = delegate (UpdateFinding f) { return InstallResult.NotApplicable; };
            r.Run();
            T.Equal(0, r.Store.State.AwaitingCheck.Count, "nothing touched");
            T.Equal(0, r.Store.State.Failures.Count, "no failure");
            T.Equal(0, r.Store.Status.Installed, "not counted");
        }

        public static void TestBiosPasswordIsSkipped()
        {
            Rig r = new Rig();
            r.Scan.Device.BiosPasswordSet = true;
            UpdateFinding bios = r.Add("B", UpdateKind.Bios, true);
            bios.Update.PasswordArgument = "/p=%PASSWORD%";
            r.Add("D", UpdateKind.Driver, false);
            r.Run();
            T.Equal(1, r.Installer.Items.Count, "only the driver goes in");
            T.Equal("D", r.Installer.Items[0].Update.Id, "the driver");
            PlannedUpdate p = null;
            foreach (PlannedUpdate x in r.Store.Status.Items) if (x.Finding != null && x.Finding.Update.Id == "B") p = x;
            T.Check(p != null && p.Action == SmartAction.Wait && p.Text.Contains("BIOS password"), "status says why");
            T.Check(!r.Store.State.RestartPendingSince.HasValue, "no restart for something not installed");
        }

        public static void TestReadOnlyPolicyInstallsNothing()
        {
            Rig r = new Rig();
            r.ReadOnly = true;
            r.Add("A", UpdateKind.Driver, false);
            r.Run();
            T.Equal(0, r.Installer.Runs, "no install");
            T.Check(r.Store.Status.Items[0].Text.Contains("read only"), "told why");
        }

        public static void TestUnsupportedPc()
        {
            Rig r = new Rig();
            r.Scan.Supported = false;
            r.Scan.UnsupportedReason = "No catalog for this PC.";
            T.Equal(0, r.Run(), "exit");
            T.Equal("No catalog for this PC.", r.Store.Status.Summary, "summary");
        }

        public static void TestHealthCheckWaitsForTheBoot()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-1);
            TouchedUpdate t = new TouchedUpdate { Vendor = Vendor.Dell, Id = "B", Title = "BIOS", InstalledAt = Now.AddHours(-1), NeedsRestart = true };
            r.Store.State.AwaitingCheck.Add(t);
            r.Store.State.BootAtInstall = Now.AddDays(-1);
            Pending(r.Store.State, Now.AddHours(-1), Now.AddHours(47));
            r.Run();
            T.Equal(0, r.Health.Compares, "no check before the restart");
            T.Equal(1, r.Store.State.AwaitingCheck.Count, "still waiting");
            T.Check(r.Store.State.RestartPendingSince.HasValue, "still pending");
        }

        public static void TestHealthCheckAfterRestart()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddMinutes(-20);
            TouchedUpdate t = new TouchedUpdate { Vendor = Vendor.Dell, Id = "N1", Title = "Network driver", InstalledAt = Now.AddHours(-3), NeedsRestart = true };
            r.Store.State.AwaitingCheck.Add(t);
            r.Store.State.BootAtInstall = Now.AddDays(-1);
            r.Store.State.ProblemsBefore.Add(new ProblemDevice { Name = "Before" });
            Pending(r.Store.State, Now.AddHours(-3), Now.AddHours(45));
            r.Devices.Problems.Add(new ProblemDevice { Name = "Wi-Fi", Code = 43 });
            HealthFinding h = new HealthFinding { Update = t, CheckedAt = Now, Text = "Wi-Fi stopped working after Network driver." };
            r.Health.Result.Add(h);
            r.Run();
            T.Equal(1, r.Health.Compares, "checked once");
            T.Equal("Wi-Fi", r.Health.LastAfter[0].Name, "after list");
            T.Equal("Before", r.Health.LastBefore[0].Name, "before list");
            SmartState s = r.Store.State;
            T.Equal(1, s.Health.Count, "finding kept");
            T.Check(s.LocalHolds.Contains("Dell:N1"), "update held on this PC");
            T.Equal(0, s.AwaitingCheck.Count, "check cleared");
            T.Equal(0, s.ProblemsBefore.Count, "before list cleared");
            T.Check(!s.RestartPendingSince.HasValue && !s.RestartDeadline.HasValue, "restart no longer pending");
            T.Equal(1, r.System.MarkerCleared, "marker removed");
            T.Equal(1, r.System.History.Count, "history note");
            T.Equal(1, r.Registry.Values["HealthProblems"], "registry count");
            T.Equal("Wi-Fi stopped working after Network driver.", r.Registry.Values["LastHealthText"], "registry text");
            T.Equal(0, r.Run() == 0 ? 0 : 1, "next run is quiet");
        }

        public static void TestHealthCheckWithoutRestartAfterTenMinutes()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Store.State.BootAtInstall = Now.AddDays(-2);
            r.Store.State.AwaitingCheck.Add(new TouchedUpdate { Vendor = Vendor.Dell, Id = "A", InstalledAt = Now.AddMinutes(-5) });
            r.Run();
            T.Equal(0, r.Health.Compares, "5 minutes is too soon");
            r.Store.State.AwaitingCheck[0].InstalledAt = Now.AddMinutes(-11);
            r.Run();
            T.Equal(1, r.Health.Compares, "11 minutes is enough for a no-restart update");
        }

        public static void TestHealthCheckOffStillClears()
        {
            Rig r = new Rig();
            r.Settings.HealthCheck = false;
            r.Signals.S.LastBoot = Now.AddMinutes(-5);
            r.Store.State.BootAtInstall = Now.AddDays(-1);
            r.Store.State.AwaitingCheck.Add(new TouchedUpdate { Vendor = Vendor.Dell, Id = "A", InstalledAt = Now.AddHours(-2), NeedsRestart = true });
            r.Run();
            T.Equal(0, r.Health.Compares, "not compared");
            T.Equal(0, r.Store.State.AwaitingCheck.Count, "cleared");
        }

        public static void TestHealthListKeepsTwenty()
        {
            Rig r = new Rig();
            for (int i = 0; i < 25; i++) r.Store.State.Health.Add(new HealthFinding { Text = "old " + i });
            r.Signals.S.LastBoot = Now.AddMinutes(-5);
            r.Store.State.BootAtInstall = Now.AddDays(-1);
            r.Store.State.AwaitingCheck.Add(new TouchedUpdate { Vendor = Vendor.Dell, Id = "A", InstalledAt = Now.AddHours(-2), NeedsRestart = true });
            r.Health.Result.Add(new HealthFinding { Update = r.Store.State.AwaitingCheck[0], Text = "new" });
            r.Run();
            T.Equal(20, r.Store.State.Health.Count, "last 20");
            T.Equal("new", r.Store.State.Health[19].Text, "newest last");
        }

        static Rig PendingRig(DateTime deadline)
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-3);
            r.Signals.S.UserSignedIn = true;
            Pending(r.Store.State, Now.AddDays(-2), deadline);
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st)
            {
                SmartPlan p = new SmartPlan();
                p.ForceRestart = true;
                p.ForceRestartSeconds = 900;
                p.RestartDeadline = deadline;
                return p;
            };
            return r;
        }

        public static void TestCountdownStartsOnceAfterTheDeadline()
        {
            Rig r = PendingRig(Now.AddHours(-1));
            T.Equal(3010, r.Run(), "exit");
            T.Equal(1, r.System.Restarts.Count, "restart asked");
            T.Equal(900, r.System.Restarts[0], "15 minutes");
            T.Check(r.Store.Status.CountdownStarted, "status says countdown");
            T.Equal(Now.AddSeconds(900), r.Store.Status.CountdownEnds, "ends");
            T.Equal(NoticeLevel.Countdown, r.Store.Status.Notice, "notice");
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "not started a second time while it runs");
            T.Check(r.Store.Status.CountdownStarted, "still counting");
            T.Equal(Now.AddSeconds(900), r.Store.Status.CountdownEnds, "same end");
        }

        public static void TestNoForcedRestartBeforeTheDeadline()
        {
            Rig r = PendingRig(Now.AddHours(5));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "the plan said force, but the deadline has not passed");
        }

        public static void TestNoForcedRestartWithoutAPendingRestart()
        {
            Rig r = PendingRig(Now.AddHours(-1));
            r.Store.State.RestartPendingSince = null;
            r.Store.State.RestartDeadline = null;
            T.Equal(0, r.Run(), "exit");
            T.Equal(0, r.System.Restarts.Count, "nothing waits for a restart");
        }

        public static void TestCallBlocksTheForcedRestartUntilTheGrace()
        {
            Rig r = PendingRig(Now.AddHours(-1));
            r.Signals.S.UserBusy = true;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no restart in a call");
            r = PendingRig(Now.AddHours(-9));
            r.Signals.S.UserBusy = true;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "past the grace even a call does not stop it");
        }

        public static void TestRestartErrorIsReported()
        {
            Rig r = PendingRig(Now.AddHours(-1));
            r.System.RestartError = "denied";
            r.Run();
            T.Check(!r.Store.Status.CountdownStarted, "no countdown");
            T.Equal("denied", r.Store.Status.LastError, "error");
        }

        public static void TestChoiceNowRestartsInOneMinute()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.C.Add(Choice("now", 2));
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "restart");
            T.Equal(60, r.System.Restarts[0], "one minute");
        }

        public static void TestOldOrEarlierChoiceNowIsIgnored()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.C.Add(Choice("now", 40));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "40 minutes old");
            r = PendingRig(Now.AddHours(30));
            r.Signals.C.Add(Choice("now", 60 * 24 * 3));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "from before the restart began to wait");
        }

        public static void TestChoiceTonightIsSavedAndScheduled()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.C.Add(Choice("tonight", 1));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "not now");
            T.Check(r.Store.Tonight != null, "saved");
            T.Equal(new DateTime(2026, 12, 16, 22, 0, 0), r.Store.Tonight.At, "22:00");
            T.Equal(1, r.System.Scheduled.Count, "one-shot task made");
            T.Equal(new DateTime(2026, 12, 16, 22, 0, 0), r.System.Scheduled[0], "at 22:00");
            r.Run();
            T.Equal(1, r.System.Scheduled.Count, "the same choice is not scheduled again");
        }

        public static void TestTonightDueStartsFiveMinutes()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Store.Tonight = new TonightRequest { At = Now.AddMinutes(-1), ChoiceWrittenAt = Now.AddHours(-4) };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "restart");
            T.Equal(300, r.System.Restarts[0], "five minutes");
            T.Equal(null, r.Store.Tonight, "request used up");
            T.Equal(1, r.System.TonightRemoved, "task removed");
        }

        public static void TestTonightNotYetDue()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Store.Tonight = new TonightRequest { At = Now.AddHours(4), ChoiceWrittenAt = Now.AddHours(-1) };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "waits");
            T.Check(r.Store.Tonight != null, "kept");
        }

        public static void TestTonightWaitsForACall()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserBusy = true;
            r.Store.Tonight = new TonightRequest { At = Now.AddMinutes(-1), ChoiceWrittenAt = Now.AddHours(-4) };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no restart in a call");
            T.Equal(Now.AddMinutes(15), r.Store.Tonight.At, "tried again in 15 minutes");
        }

        public static void TestTonightRequestIsDroppedAfterTheRestart()
        {
            Rig r = new Rig();
            r.Store.Tonight = new TonightRequest { At = Now.AddHours(2), ChoiceWrittenAt = Now };
            r.Run();
            T.Equal(null, r.Store.Tonight, "nothing waits for a restart");
        }

        public static void TestNobodySignedInInTheWindowRestartsInOneMinute()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "restart");
            T.Equal(60, r.System.Restarts[0], "one minute");
        }

        public static void TestNobodySignedInOutsideTheWindow()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Friday;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "not in the window");
        }

        public static void TestWindowRules()
        {
            SmartSettings s = new SmartSettings();
            s.RestartDay = DayOfWeek.Wednesday;
            s.RestartWindowStartMinutes = 17 * 60;
            s.Schedule = RestartSchedule.Daily;
            T.Check(SmartRestart.InWindow(new DateTime(2026, 12, 17, 18, 0, 0), s), "daily: Thursday evening");
            T.Check(!SmartRestart.InWindow(new DateTime(2026, 12, 17, 9, 0, 0), s), "daily: before the start");
            s.Schedule = RestartSchedule.Weekly;
            T.Check(!SmartRestart.InWindow(new DateTime(2026, 12, 17, 18, 0, 0), s), "weekly: Thursday");
            T.Check(SmartRestart.InWindow(new DateTime(2026, 12, 16, 17, 0, 0), s), "weekly: Wednesday 17:00");
            s.Schedule = RestartSchedule.Monthly;
            s.MonthlyWeek = 3;
            T.Check(SmartRestart.InWindow(new DateTime(2026, 12, 16, 18, 0, 0), s), "monthly: 3rd Wednesday of Dec 2026 is the 16th");
            T.Check(!SmartRestart.InWindow(new DateTime(2026, 12, 9, 18, 0, 0), s), "monthly: the 2nd");
            s.MonthlyWeek = 5;
            T.Check(SmartRestart.InWindow(new DateTime(2026, 12, 30, 18, 0, 0), s), "monthly: the last Wednesday");
            T.Check(!SmartRestart.InWindow(new DateTime(2026, 12, 23, 18, 0, 0), s), "monthly: not the last");
        }

        public static void TestNextTonight()
        {
            T.Equal(new DateTime(2026, 12, 16, 22, 0, 0), SmartRestart.NextTonight(new DateTime(2026, 12, 16, 17, 0, 0), 22 * 60), "same evening");
            T.Equal(new DateTime(2026, 12, 17, 22, 0, 0), SmartRestart.NextTonight(new DateTime(2026, 12, 16, 23, 0, 0), 22 * 60), "next evening");
            T.Check(SmartRestart.ShutdownArguments(300, Now).Contains("/r /t 300") && SmartRestart.ShutdownArguments(300, Now).Contains("/d p:2:17"), "shutdown line");
            T.Check(SmartRestart.Comment(new DateTime(2026, 12, 16, 17, 45, 0)).Contains("17:45"), "time in the comment");
        }

        public static void TestTonightFileRoundTrip()
        {
            string p = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pv-tonight-" + Guid.NewGuid().ToString("N") + ".json");
            TonightRequest t = new TonightRequest { At = new DateTime(2026, 12, 16, 22, 0, 0), ChoiceWrittenAt = new DateTime(2026, 12, 16, 17, 31, 2) };
            TonightRequest.Save(p, t);
            TonightRequest b = TonightRequest.Load(p);
            T.Check(b != null && b.At == t.At && b.ChoiceWrittenAt == t.ChoiceWrittenAt, "round trip");
            TonightRequest.Save(p, null);
            T.Equal(null, TonightRequest.Load(p), "deleted");
            System.IO.File.WriteAllText(p, "not json");
            T.Equal(null, TonightRequest.Load(p), "garbage");
            System.IO.File.Delete(p);
        }

        public static void TestStatusItemsAndCounts()
        {
            Rig r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.Add("B", UpdateKind.Driver, false);
            r.Add("C", UpdateKind.Driver, false);
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st)
            {
                SmartPlan p = new SmartPlan();
                p.Summary = "Plan summary.";
                foreach (UpdateFinding f in l)
                {
                    PlannedUpdate pu = new PlannedUpdate { Finding = f };
                    if (f.Update.Id == "A") pu.Action = SmartAction.InstallNow;
                    else { pu.Action = SmartAction.Wait; pu.Reason = f.Update.Id == "B" ? WaitReason.Held : WaitReason.RingWait; }
                    p.Items.Add(pu);
                }
                return p;
            };
            r.Run();
            T.Equal(1, r.Store.Status.Installed, "installed");
            T.Equal(1, r.Store.Status.Held, "held");
            T.Equal(1, r.Store.Status.Waiting, "waiting");
            T.Equal(2, r.Store.Status.Items.Count, "the installed one is not listed again");
            T.Equal(1, r.Installer.Items.Count, "one installed");
            T.Check(r.Store.Status.Summary.Contains("Installed 1 update") && r.Store.Status.Summary.Contains("Plan summary."), "summary: " + r.Store.Status.Summary);
            T.Equal(1, r.Registry.Values["Held"], "registry held");
            T.Equal(1, r.Registry.Values["Waiting"], "registry waiting");
            T.Equal("Weekly", r.Registry.Values["Schedule"], "registry schedule");
            T.Equal("Early", r.Registry.Values["Ring"], "registry ring");
        }

        public static void TestCrashIsExit2AndReleasesTheLock()
        {
            Rig r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { throw new InvalidOperationException("planner broke"); };
            T.Equal(2, r.Run(), "exit 2");
            T.Equal(1, r.Lock.Released, "lock released");
            T.Check(r.Store.Status.LastError.Contains("planner broke"), "error in status");
        }

        // ---------- command line ----------

        public static void TestCliSwitchesParse()
        {
            T.Equal(CliMode.Agent, PatchCli.Parse(new string[] { "/agent" }).Mode, "/agent");
            T.Equal(CliMode.Register, PatchCli.Parse(new string[] { "/register" }).Mode, "/register");
            T.Equal(CliMode.Unregister, PatchCli.Parse(new string[] { "-unregister" }).Mode, "-unregister");
            T.Equal(CliMode.SmartStatus, PatchCli.Parse(new string[] { "--smartstatus" }).Mode, "--smartstatus");
            T.Check(PatchCli.Parse(new string[] { "/agent", "/scan" }).Error != null, "two modes are an error");
            T.Equal(CliMode.Scan, PatchCli.Parse(new string[] { "/scan" }).Mode, "scan still works");
            T.Check(Cli.Handles(new string[] { "/agent" }) && Cli.Handles(new string[] { "/register" }) && Cli.Handles(new string[] { "/unregister" }) && Cli.Handles(new string[] { "/smartstatus" }), "Cli handles them");
            T.Check(PatchCli.Usage().Contains("/agent") && PatchCli.Usage().Contains("/register") && PatchCli.Usage().Contains("/smartstatus"), "help text");
        }

        public static void TestCliRunsTheSmartHook()
        {
            CliDeps d = new CliDeps();
            List<string> said = new List<string>();
            d.Stdout = delegate (string s) { said.Add(s); };
            CliMode seen = CliMode.None;
            d.Smart = delegate (CliMode m) { seen = m; return 3010; };
            T.Equal(3010, PatchCli.Run(new string[] { "/agent" }, d), "exit code passes through");
            T.Equal(CliMode.Agent, seen, "mode");
            d.Smart = null;
            T.Equal(PatchCli.ExitFailed, PatchCli.Run(new string[] { "/register" }, d), "no hook");
        }
    
        // ---------- review fixes ----------

        // A driver that should need no restart returns 3010 on a Wednesday while the window is on Friday: the restart is pending,
        // but the deadline comes after Friday's window, not 48 hours from now.
        public static void TestUnexpectedRestartOutsideTheWindowWaitsForTheWindow()
        {
            Rig r = new Rig();
            r.Settings.RestartDay = DayOfWeek.Friday;
            r.Signals.S.UserSignedIn = true;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Add("D", UpdateKind.Driver, false);
            r.Installer.Result = delegate (UpdateFinding f) { return InstallResult.SuccessReboot; };
            T.Equal(3010, r.Run(), "restart pending");
            SmartState s = r.Store.State;
            T.Equal(Now, s.RestartPendingSince, "pending");
            T.Equal(new DateTime(2026, 12, 20, 17, 0, 0), s.RestartDeadline, "Friday 17:00 + 48 h");
            T.Equal(0, r.System.Restarts.Count, "no restart");
            r.Store.Status = null;
            r.Scan.Findings.Clear();
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "still no restart on the next run");
        }

        public static void TestRidingAlongInTheWindowCountsAsTheWindowRestart()
        {
            Rig r = new Rig();
            r.Signals.S.WindowsRestartPending = true;
            r.Signals.S.UserSignedIn = true;
            r.Add("F", UpdateKind.Firmware, true);
            r.Run();
            T.Equal(Now, r.Store.State.LastRestartRequested, "the window is used, so no second batch after the restart tonight");
            T.Equal(Now.AddHours(r.Settings.RestartDeadlineHours), r.Store.State.RestartDeadline, "deadline from now in the window");
        }

        // Restart updates installed in the window with nobody signed in: the restart follows at once. The window test of the planner
        // closes the window once a restart was asked for, but that request is this very restart.
        public static void TestNobodySignedInRestartsAfterAnInstallInTheWindow()
        {
            Rig r = new Rig();
            r.PlannerWindow = true;
            r.Signals.S.UserSignedIn = false;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Add("B", UpdateKind.Bios, true);
            r.Installer.Result = delegate (UpdateFinding f) { return InstallResult.SuccessReboot; };
            r.Run();
            T.Equal(Now, r.Store.State.LastRestartRequested, "window used");
            T.Equal(1, r.System.Restarts.Count, "restarted in the window");
            T.Equal(60, r.System.Restarts[0], "one minute");
        }

        public static void TestNobodySignedInDoesNotRestartForAnOldRequestInTheSameWindow()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.PlannerWindow = true;
            r.Signals.S.UserSignedIn = false;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Store.State.RestartPendingSince = Now.AddMinutes(-20);
            r.Store.State.LastRestartRequested = Now.AddMinutes(-20);
            r.Store.State.LastCountdownAt = Now.AddMinutes(-15);
            r.Signals.S.LastBoot = Now.AddDays(-3);
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "already asked for this restart; no second one");
        }

        // The boot time cannot be read: the pending restart cannot end, so the deadline would restart the PC after every boot.
        public static void TestAutomaticRestartIsNotRepeatedWhenTheBootIsUnknown()
        {
            Rig r = PendingRig(Now.AddHours(-1));
            r.Signals.S.LastBoot = null;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "first restart");
            T.Equal(Now, r.Store.State.LastCountdownAt, "remembered");
            r.Store.Status.CountdownEnds = Now.AddMinutes(-1);
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "not again after the boot");
            T.Check(r.Store.State.RestartPendingSince.HasValue, "still pending");
            r.Store.State.LastCountdownAt = Now.AddHours(-13);
            r.Store.Status.CountdownEnds = Now.AddHours(-13);
            r.Run();
            T.Equal(2, r.System.Restarts.Count, "asked again after 12 hours");
        }

        public static void TestUserChoiceNowIsNotBlockedByTheGap()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Store.State.LastCountdownAt = Now.AddHours(-1);
            r.Signals.C.Add(Choice("now", 1));
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "the user asked");
        }

        // "Tonight" was chosen, the laptop slept at 22:00 and wakes at 8:00: no restart in the morning.
        public static void TestMissedTonightIsDroppedNotDoneInTheMorning()
        {
            Rig r = PendingRig(Now.AddHours(30));
            TonightRequest t = new TonightRequest();
            t.At = Now.AddHours(-10);
            t.ChoiceWrittenAt = Now.AddHours(-12);
            r.Store.Tonight = t;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no restart");
            T.Check(r.Store.Tonight == null, "request dropped");
            T.Equal(1, r.System.TonightRemoved, "one-shot task removed");
        }

        public static void TestTonightAFewMinutesLateStillRestarts()
        {
            Rig r = PendingRig(Now.AddHours(30));
            TonightRequest t = new TonightRequest();
            t.At = Now.AddMinutes(-20);
            r.Store.Tonight = t;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "restart");
        }

        // The devices could not be read before the install: every problem after would look new, so nothing is compared or held.
        public static void TestHealthBaselineMissingGivesNoHold()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Devices.Fail = true;
            r.Add("A", UpdateKind.Driver, false);
            r.Run();
            T.Check(r.Store.State.BaselineMissing, "baseline missing");
            r.Devices.Fail = false;
            r.Devices.Problems.Add(new ProblemDevice { DeviceId = "X", Name = "Old problem", Code = 10 });
            r.Health.Result.Add(new HealthFinding { Update = r.Store.State.AwaitingCheck[0], Text = "x" });
            r.Store.State.AwaitingCheck[0].InstalledAt = Now.AddMinutes(-11);
            r.Scan.Findings.Clear();
            r.Run();
            T.Equal(0, r.Health.Compares, "not compared");
            T.Equal(0, r.Store.State.LocalHolds.Count, "no hold");
            T.Equal(0, r.Store.State.AwaitingCheck.Count, "cleared");
            T.Check(!r.Store.State.BaselineMissing, "reset");
        }

        public static void TestHealthAfterListUnreadableGivesNoHold()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddMinutes(-5);
            r.Store.State.BootAtInstall = Now.AddDays(-1);
            r.Store.State.AwaitingCheck.Add(new TouchedUpdate { Vendor = Vendor.Dell, Id = "A", InstalledAt = Now.AddHours(-2), NeedsRestart = true });
            r.Health.Result.Add(new HealthFinding { Update = r.Store.State.AwaitingCheck[0], Text = "x" });
            r.Devices.Fail = true;
            r.Run();
            T.Equal(0, r.Health.Compares, "not compared");
            T.Equal(0, r.Store.State.LocalHolds.Count, "no hold");
        }

        // A boot time worked out from the uptime moves a little between two reads; that is not a restart.
        public static void TestBootTimeJitterIsNotARestart()
        {
            Rig r = new Rig();
            r.Store.State.BootAtInstall = Now.AddDays(-1);
            r.Signals.S.LastBoot = Now.AddDays(-1).AddSeconds(1);
            r.Store.State.AwaitingCheck.Add(new TouchedUpdate { Vendor = Vendor.Dell, Id = "B", InstalledAt = Now.AddHours(-1), NeedsRestart = true });
            r.Run();
            T.Equal(0, r.Health.Compares, "no check");
            T.Equal(1, r.Store.State.AwaitingCheck.Count, "still waiting");
        }

        public static void TestStateKeepsTheNewFields()
        {
            SmartState st = new SmartState();
            st.LastCountdownAt = Now;
            st.BaselineMissing = true;
            SmartState back = SmartJson.ReadState(SmartJson.WriteState(st));
            T.Equal(Now, back.LastCountdownAt, "countdown time");
            T.Check(back.BaselineMissing, "baseline flag");
            back = SmartJson.ReadState(SmartJson.WriteState(new SmartState()));
            T.Check(!back.LastCountdownAt.HasValue && !back.BaselineMissing, "defaults");
        }

        // A crash after the installs must not lose them (and the restart they need).
        public static void TestInstallsAreSavedBeforeTheRestOfTheRun()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Add("B", UpdateKind.Bios, true);
            r.Installer.Result = delegate (UpdateFinding f) { return InstallResult.SuccessReboot; };
            int calls = 0;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st)
            {
                if (++calls == 2) throw new InvalidOperationException("planner broke");
                SmartPlan p = new SmartPlan();
                foreach (UpdateFinding f in l) p.Items.Add(new PlannedUpdate { Finding = f, Action = SmartAction.InstallNow, NeedsRestart = true });
                return p;
            };
            T.Equal(2, r.Run(), "the run broke");
            T.Check(r.Store.Saves >= 1, "saved");
            T.Check(r.Store.State.RestartPendingSince.HasValue, "pending restart kept");
            T.Equal(1, r.Store.State.AwaitingCheck.Count, "install kept for the health check");
        }

        // The network was down in the window: the window is not used up, so the next run still sees it as missed.
        public static void TestScanFailureKeepsLastRun()
        {
            Rig r = new Rig();
            r.Store.State.LastRun = Now.AddHours(-7);
            r.Scan.Error = "offline";
            r.Run();
            T.Equal(Now.AddHours(-7), r.Store.State.LastRun, "last run unchanged");
            T.Check(r.Registry.Values["LastRun"] != null, "the report still shows this run");
        }

        public static void TestRecentlyAskedRule()
        {
            SmartState st = new SmartState();
            T.Check(!SmartRestart.RecentlyAsked(st, Now), "nothing pending");
            st.RestartPendingSince = Now.AddHours(-5);
            st.LastCountdownAt = Now.AddHours(-6);
            T.Check(!SmartRestart.RecentlyAsked(st, Now), "a countdown for an earlier restart does not count");
            st.LastCountdownAt = Now.AddHours(-4);
            T.Check(SmartRestart.RecentlyAsked(st, Now), "asked 4 hours ago");
            st.RestartPendingSince = Now.AddHours(-20);
            st.LastCountdownAt = Now.AddHours(-12).AddMinutes(-1);
            T.Check(!SmartRestart.RecentlyAsked(st, Now), "more than 12 hours ago");
        }
    }
}
