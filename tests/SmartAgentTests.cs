namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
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
            // What the notice program would read back after the status was written (null: the status that was written).
            public SmartStatus ReadBack;
            public bool Written;
            public SmartState Load() { return State; }
            public void Save(SmartState s) { State = s; Saves++; }
            public SmartStatus LoadStatus() { return Written && ReadBack != null ? ReadBack : Status; }
            public void SaveStatus(SmartStatus s) { Status = s; Written = true; }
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

        sealed class FakeSignals : ISmartSignalsSource, ISmartSignalsUsers
        {
            public SmartSignals S = new SmartSignals();
            public List<UserChoice> C = new List<UserChoice>();
            // Null: the agent works from the choice files only.
            public List<string> Sids;
            public List<string> SignedInUsers { get { return Sids; } }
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
            public Action OnRestart;
            public int MarkerCleared;
            public List<string> History = new List<string>();
            public List<DateTime> Scheduled = new List<DateTime>();
            public int TonightRemoved;
            public int Cancels;
            public string CancelError = null;
            public DateTime Now { get { return SmartAgentTests.Now; } }
            public string CancelRestart() { Cancels++; return CancelError; }
            public string StartRestart(int seconds, string comment) { if (OnRestart != null) OnRestart(); Restarts.Add(seconds); return RestartError; }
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

        sealed class NeverShutdown : IShutdownProbe { public bool ShutdownPending() { return false; } }
        sealed class NeverAbort : IShutdownAbort { public bool Abort() { return false; } }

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
            public ActiveHours Hours;
            public int Blocked;
            public bool UserAsked = false;
            public bool WithWatch;
            public Action<string> StoppedCallback;
            public bool WatchMade;
            public Func<bool> Asked;
            public ISmartPostpone Postpone = new MemoryPostpone();
            public Func<bool> NobodyNow;
            // 1.3
            public bool RealPlanner;
            public Func<ScanResult, AdvisoryMap> Advisories;
            public bool SkipWait;
            public double Cvss = 9;
            public Func<DeviceInfo, SmartBiosInfo> BiosInfo;
            public Func<DeviceInfo, Action<string>, string> BiosEnforce;
            public Func<HealthFinding, SmartState, RollbackOutcome> AutoRollback;
            public Func<string, bool> BiosMayAsk;
            // 1.4 (A): Secure Boot certificates
            public Func<DeviceInfo, SmartSecureBootInfo> SecureBootInfo;
            public Func<DeviceInfo, Action<string>, string> SecureBootStart;

            public Rig()
            {
                Settings.Enabled = true;
                Settings.Ring = Ring.Early;
                // The old tests test the restart rules without the 1.2 safeguards; the safeguards have their own tests (Strict).
                Settings.MinNoticesBeforeForce = 0; Settings.MinNoticeHoursBeforeForce = 0;
                Settings.ForceOutsideActiveHoursOnly = false; Settings.ActiveInputMinutes = 0;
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
                if (Hours != null) d.ActiveHours = delegate { return Hours; };
                d.BlockedRestarts = delegate (DateTime t) { return Blocked; };
                d.UserAskedRestart = delegate { return UserAsked; };
                if (WithWatch) d.NewWatch = delegate (Func<bool> asked, Action<string> stopped) { WatchMade = true; Asked = asked; StoppedCallback = stopped; return new RestartWatch(new NeverShutdown(), new NeverAbort(), asked, stopped); };
                d.Postpone = Postpone;
                d.NobodySignedInNow = NobodyNow;
                if (RealPlanner) d.Planner = new SmartPlannerAdapter();
                d.Advisories = Advisories;
                d.SecurityFixesSkipWait = delegate { return SkipWait; };
                d.SecuritySkipWaitCvss = delegate { return Cvss; };
                d.BiosInfo = BiosInfo;
                d.BiosEnforce = BiosEnforce;
                d.SecureBootInfo = SecureBootInfo;
                d.SecureBootStart = SecureBootStart;
                d.AutoRollback = AutoRollback;
                d.BiosMayAskRestart = BiosMayAsk;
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

        // ---------- 1.2: no unintended restarts ----------

        const string Sid = "S-1-5-21-1-2-3-1001";

        // The safeguards on, as they are by default; the pending restart began 2 days ago.
        static Rig Strict(DateTime deadline)
        {
            Rig r = PendingRig(deadline);
            r.Settings.MinNoticesBeforeForce = 2; r.Settings.MinNoticeHoursBeforeForce = 24;
            r.Settings.ForceOutsideActiveHoursOnly = true; r.Settings.ActiveInputMinutes = 2;
            r.Hours = new ActiveHours();
            r.Signals.S.IdleMinutes = 30;
            return r;
        }

        // A notifier that has shown 2 notices, the first 30 hours ago, for the pending restart.
        static UserChoice Told(Rig r, int seen, int firstHoursAgo)
        {
            UserChoice c = new UserChoice();
            c.Sid = Sid; c.WrittenAt = Now.AddMinutes(-1); c.IdleMinutes = 30;
            c.NoticePendingSince = r.Store.State.RestartPendingSince; c.NoticesSeen = seen; c.FirstNoticeSeenAt = Now.AddHours(-firstHoursAgo);
            r.Signals.C.Add(c);
            return c;
        }

        public static void TestModeOffDoesNothing()
        {
            Rig r = new Rig();
            r.Settings.Mode = SmartMode.Off;
            r.Add("A", UpdateKind.Driver, false);
            T.Equal(0, r.Run(), "exit");
            T.Equal(0, r.Scans, "no scan");
            T.Equal(0, r.Installer.Runs, "no install");
            T.Equal(SmartMode.Off, r.Store.Status.Mode, "status says off");
            T.Equal("Off", r.Registry.Values["Mode"], "registry says off");
        }

        public static void TestReportOnlyScansPlansAndInstallsNothing()
        {
            Rig r = new Rig();
            r.Settings.Mode = SmartMode.ReportOnly;
            r.Devices.Problems.Add(new ProblemDevice { DeviceId = "X", Name = "Old", Code = 10 });
            r.Add("A", UpdateKind.Driver, false);
            r.Add("B", UpdateKind.Bios, true);
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st)
            {
                SmartPlan p = new SmartPlan();
                foreach (UpdateFinding f in l) p.Items.Add(new PlannedUpdate { Finding = f, Action = SmartAction.InstallNow, NeedsRestart = f.Update.RebootRequired, Text = "Installs now." });
                p.Summary = "2 updates install now.";
                return p;
            };
            T.Equal(0, r.Run(), "exit");
            T.Equal(1, r.Scans, "it scans");
            T.Equal(0, r.Installer.Runs, "nothing is installed");
            T.Equal(0, r.System.Restarts.Count, "no restart");
            T.Equal(SmartMode.ReportOnly, r.Store.Status.Mode, "status says report only");
            T.Check(r.Store.Status.Enabled, "report only is on for the status");
            T.Equal(2, r.Store.Status.Items.Count, "the plan is in the status");
            T.Check(r.Store.Status.Summary.Contains("Report only"), "the summary says report only");
            T.Check(r.Store.Status.Summary.Contains("would install"), "and what would be installed");
            T.Equal("ReportOnly", r.Registry.Values["Mode"], "registry says report only");
            T.Equal(1, r.Store.State.ProblemsBefore.Count, "the health baseline is saved");
            T.Check(!r.Store.State.RestartPendingSince.HasValue && r.Store.Status.Notice == NoticeLevel.None, "no restart waits and no notice");
            T.Equal(0, r.Store.State.AwaitingCheck.Count, "nothing awaits a check");
        }

        public static void TestReportOnlyNeverStartsACountdown()
        {
            Rig r = Strict(Now.AddHours(-100));
            r.Settings.Mode = SmartMode.ReportOnly;
            r.Settings.MinNoticesBeforeForce = 0; r.Settings.MinNoticeHoursBeforeForce = 0; r.Settings.ForceOutsideActiveHoursOnly = false;
            r.Signals.C.Add(Choice("now", 1));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no countdown, not even for Restart now");
            r = PendingRig(Now.AddHours(30));
            r.Settings.Mode = SmartMode.ReportOnly;
            r.Signals.S.UserSignedIn = false;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "none when nobody is signed in");
        }

        public static void TestRemindNeverForcesAndSaysOverdue()
        {
            Rig r = PendingRig(Now.AddHours(-30));
            r.Settings.Enforcement = RestartEnforcement.Remind;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "a forced restart never starts");
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Pilot);
            s.Enforcement = RestartEnforcement.Remind;
            SmartState st = new SmartState();
            st.RestartPendingSince = Now.AddDays(-3); st.RestartDeadline = Now.AddHours(-30);
            SmartSignals g = new SmartSignals(); g.Now = Now; g.UserSignedIn = true;
            SmartPlan plan = SmartPlanner.Plan(new List<UpdateFinding>(), s, st, g, new DeviceInfo());
            T.Equal(NoticeLevel.DeadlineSoon, plan.Notice, "the notice comes back every hour (DeadlineSoon)");
            T.Check(!plan.ForceRestart, "never forced");
            T.Check(plan.NoticeText.StartsWith("Your PC still needs a restart", StringComparison.Ordinal), "the words");
            // Deadline mode forces at the same moment.
            s.Enforcement = RestartEnforcement.Deadline;
            plan = SmartPlanner.Plan(new List<UpdateFinding>(), s, st, g, new DeviceInfo());
            T.Check(plan.ForceRestart && plan.Notice == NoticeLevel.Countdown, "deadline mode forces");
            // A user's own choice still works in Remind mode.
            r = PendingRig(Now.AddHours(30));
            r.Settings.Enforcement = RestartEnforcement.Remind;
            r.Signals.C.Add(Choice("now", 2));
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "Restart now is still the user's choice");
        }

        public static void TestRemindStatusIsOverdue()
        {
            Rig r = PendingRig(Now.AddHours(-30));
            r.Settings.Enforcement = RestartEnforcement.Remind;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st)
            {
                SmartPlan p = new SmartPlan();
                p.Notice = NoticeLevel.DeadlineSoon; p.NoticeText = SmartForce.RemindText; p.RestartDeadline = Now.AddHours(-30);
                return p;
            };
            r.Run();
            T.Check(r.Store.Status.Summary.Contains("Overdue"), "the status says overdue");
            T.Equal(NoticeLevel.DeadlineSoon, r.Store.Status.Notice, "hourly notice level");
        }

        public static void TestForcedRestartWaitsInsideActiveHours()
        {
            Rig r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Hours = new ActiveHours { StartHour = 8, EndHour = 18 };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "17:30 is inside 8-18");
            T.Check(r.Store.Status.ForceHeldBecause != null && r.Store.Status.ForceHeldBecause.Contains("outside your active hours (8:00\u201318:00)"), "the status says why");
            T.Equal(NoticeLevel.DeadlineSoon, r.Store.Status.Notice, "the user gets a notice, not a countdown");
            T.Check(!r.Store.Status.CountdownStarted, "no countdown");
            r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "17:30 is outside 8-17: it restarts");
            T.Check(r.Store.Status.ForceHeldBecause == null, "nothing holds it");
        }

        public static void TestForceAnyTimeAfterTheLimit()
        {
            Rig r = Strict(Now.AddHours(-80));
            Told(r, 2, 30);
            r.Hours = new ActiveHours { StartHour = 8, EndHour = 18 };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "80 hours late, ForceAnyTimeAfterHours is 72: now it may");
            r = Strict(Now.AddHours(-80));
            Told(r, 2, 30);
            r.Hours = new ActiveHours { StartHour = 8, EndHour = 18 };
            r.Settings.ForceAnyTimeAfterHours = 0;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "0 means never inside the active hours");
            r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Hours = new ActiveHours { StartHour = 8, EndHour = 18 };
            r.Settings.ForceOutsideActiveHoursOnly = false;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "the protection can be switched off");
        }

        public static void TestForcedRestartNeedsProofThatTheUserWasTold()
        {
            Rig r = Strict(Now.AddHours(-1));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no notifier: nobody could tell the user");
            T.Check(r.Store.Status.ForceHeldBecause.Contains("could not tell the signed-in user"), "the words: " + r.Store.Status.ForceHeldBecause);

            r = Strict(Now.AddHours(-1));
            Told(r, 1, 30);
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "one notice of two");
            T.Check(r.Store.Status.ForceHeldBecause.Contains("1 of 2"), "says how many: " + r.Store.Status.ForceHeldBecause);

            r = Strict(Now.AddHours(-1));
            Told(r, 3, 10);
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "the first notice was 10 hours ago, 24 are needed");
            T.Check(r.Store.Status.ForceHeldBecause.Contains("24 hours"), "says the hours: " + r.Store.Status.ForceHeldBecause);

            r = Strict(Now.AddHours(-1));
            UserChoice c = Told(r, 5, 40);
            c.NoticePendingSince = Now.AddDays(-9);
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "the notices belong to an older pending restart");
            T.Check(r.Store.Status.ForceHeldBecause.Contains("0 of 2"), "a new pending restart starts at 0");

            r = Strict(Now.AddHours(-1));
            c = Told(r, 2, 30);
            c.WrittenAt = Now.AddMinutes(-20);
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "a choice file that is 20 minutes old: the notifier is not running");

            r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "two notices, the first 30 hours ago: it restarts");
        }

        public static void TestEverySignedInUserMustHaveBeenTold()
        {
            Rig r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Signals.Sids = new List<string> { Sid, "S-1-5-21-1-2-3-1002" };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "the second user has no notifier");
            r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            UserChoice second = Told(r, 2, 30);
            second.Sid = "S-1-5-21-1-2-3-1002";
            r.Signals.Sids = new List<string> { Sid, "S-1-5-21-1-2-3-1002" };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "both were told");
        }

        public static void TestNobodySignedInNeedsNoProof()
        {
            Rig r = Strict(Now.AddHours(-1));
            r.Signals.S.UserSignedIn = false;
            r.Hours = new ActiveHours { StartHour = 8, EndHour = 18 };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "nobody to tell, nobody working");
        }

        public static void TestProofCanBeSwitchedOff()
        {
            Rig r = Strict(Now.AddHours(-1));
            r.Settings.MinNoticesBeforeForce = 0; r.Settings.MinNoticeHoursBeforeForce = 0;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "0 and 0: no proof is needed");
        }

        public static void TestActiveInputHoldsTheCountdown()
        {
            Rig r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Signals.S.IdleMinutes = 1;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "typed a minute ago");
            T.Check(r.Store.Status.ForceHeldBecause.Contains("You are working"), "the words: " + r.Store.Status.ForceHeldBecause);
            T.Check(r.Store.Status.NoticeText.Contains("next quiet moment"), "the notice says when: " + r.Store.Status.NoticeText);
            r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Signals.S.IdleMinutes = 2;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "two quiet minutes: it goes");
            r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Signals.S.IdleMinutes = 0;
            r.Signals.S.SessionLocked = true;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "a locked session is not typing");
        }

        public static void TestPostponeOnceForEachPendingRestart()
        {
            Rig r = Strict(Now.AddHours(-1));
            UserChoice later = Told(r, 2, 30);
            r.Store.State.LastCountdownAt = Now.AddMinutes(-10);
            later.Restart = "later";
            later.WrittenAt = Now;
            later.SnoozeUntil = Now.AddMinutes(50);
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "postponed: no new countdown");
            T.Check(r.Store.Status.ForceHeldBecause.Contains("postponed"), "the words: " + r.Store.Status.ForceHeldBecause);
            T.Check(!r.Store.State.LastCountdownAt.HasValue, "the stopped countdown does not hold the next one back for 12 hours");
            T.Check(r.Postpone.Used(r.Store.State.RestartPendingSince.Value).HasValue, "the postpone is recorded in its own store");
            T.Equal(0, r.Store.State.FirstSeen.Count, "and not in FirstSeen, where it could be taken for an update");

            // The hour is over: the restart goes on, and a second postpone is not honoured.
            Rig r2 = Strict(Now.AddHours(-1));
            UserChoice again = Told(r2, 2, 30);
            r2.Store.State = r.Store.State;
            r2.Postpone.Use(r2.Store.State.RestartPendingSince.Value, Now.AddMinutes(-5));
            r2.Store.State.LastCountdownAt = Now.AddHours(-13);
            again.Restart = "later";
            again.WrittenAt = Now;
            again.SnoozeUntil = Now.AddMinutes(50);
            r2.Run();
            T.Equal(1, r2.System.Restarts.Count, "a second postpone of the same restart is not honoured");
        }

        public static void TestPostponeNeedsACountdownThatStarted()
        {
            Rig r = Strict(Now.AddHours(-1));
            UserChoice later = Told(r, 2, 30);
            later.Restart = "later";
            later.SnoozeUntil = Now.AddMinutes(50);
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "a Remind me later before any countdown does not hold the deadline");
        }

        public static void TestStatusThatCannotBeReadBackHoldsTheRestart()
        {
            Rig r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            SmartStatus old = new SmartStatus(); old.WrittenAt = Now.AddMinutes(-30);
            r.Store.ReadBack = old;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "the notice program cannot see the countdown");
            T.Check(r.Store.Status.ForceHeldBecause.Contains("could not be updated"), "the words: " + r.Store.Status.ForceHeldBecause);
            T.Check(!r.Store.Status.CountdownStarted && r.Store.Status.Notice == NoticeLevel.DeadlineSoon, "no countdown in the status");
            r = Strict(Now.AddHours(-1));
            r.Signals.S.UserSignedIn = false;
            r.Store.ReadBack = old;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "nobody signed in: nothing to show");
        }

        public static void TestStatusCarriesTheModeAndThePendingRestart()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Blocked = 3;
            r.Run();
            T.Equal(SmartMode.On, r.Store.Status.Mode, "mode");
            T.Equal(Now.AddDays(-2), r.Store.Status.RestartPendingSince, "the pending restart the notices are about");
            T.Equal(3, r.Store.Status.BlockedVendorRestarts, "blocked restarts");
            T.Equal(3, r.Registry.Values["BlockedVendorRestarts"], "and in the registry");
            T.Equal("On", r.Registry.Values["Mode"], "mode in the registry");
        }

        public static void TestInstallOptionsBlockVendorRestarts()
        {
            Rig r = new Rig();
            r.WithWatch = true;
            r.Add("A", UpdateKind.Driver, false);
            r.Signals.S.UserSignedIn = true;
            r.Run();
            T.Check(r.Installer.Options.BlockVendorRestarts, "the policy default is on");
            T.Check(!r.Installer.Options.AllowPackageReboot, "a package that restarts the PC does not run with a user signed in");
            T.Check(r.Installer.Options.Watch != null, "a watch is made for each install");
            r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.Signals.S.UserSignedIn = false;
            r.Run();
            T.Check(r.Installer.Options.AllowPackageReboot, "nobody signed in: it may run");
            r = new Rig();
            r.Settings.BlockVendorRestarts = false;
            r.WithWatch = true;
            r.Add("A", UpdateKind.Driver, false);
            r.Signals.S.UserSignedIn = true;
            r.Run();
            T.Check(!r.Installer.Options.BlockVendorRestarts && r.Installer.Options.Watch == null && !r.Installer.Options.AllowPackageReboot, "switched off by the administrator: no watch, and still no self-restarting package with a user signed in");
        }
    
        // ---------- review 1.2 ----------

        public static void TestUnknownUserIsNotNobody()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = true;
            r.Signals.Sids = new List<string> { SmartSignalRules.UnknownUser };
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "the window path does not restart a PC where Windows could not say who is signed in");
            r = Strict(Now.AddHours(-1));
            r.Signals.Sids = new List<string> { SmartSignalRules.UnknownUser };
            Told(r, 2, 30);
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "nor the deadline: that user could not be told");
        }

        public static void TestDeadlineWithNobodySignedInIsShort()
        {
            Rig r = PendingRig(Now.AddHours(-1));
            r.Signals.S.UserSignedIn = false;
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "restart");
            T.Equal(60, r.System.Restarts[0], "one minute, not 15: nobody signs in to a PC that restarts under them");
            r = PendingRig(Now.AddHours(-1));
            r.Run();
            T.Equal(900, r.System.Restarts[0], "with a user signed in: 15 minutes");
        }

        public static void TestOldPostponeKeysAreNoUpdates()
        {
            Rig r = Strict(Now.AddHours(-1));
            Told(r, 2, 30);
            r.Store.State.FirstSeen["postpone:123"] = Now.AddMinutes(30);
            r.Store.State.FirstSeen["Dell:A"] = Now.AddDays(-3);
            r.Run();
            T.Check(!r.Store.State.FirstSeen.ContainsKey("postpone:123") && r.Store.State.FirstSeen.ContainsKey("Dell:A"), "the pseudo key is removed, updates stay");
            T.Equal(1, r.System.Restarts.Count, "an old pseudo key gives no postpone");
        }

        public static void TestSelfRestartingPackageIsAskedAgain()
        {
            Rig r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.Signals.S.UserSignedIn = false;
            bool someone = false;
            r.NobodyNow = delegate { return !someone; };
            r.Run();
            T.Check(r.Installer.Options.AllowPackageReboot && r.Installer.Options.PackageRebootOk != null, "the check is passed to the installer");
            T.Check(r.Installer.Options.PackageRebootOk(), "nobody yet");
            someone = true;
            T.Check(!r.Installer.Options.PackageRebootOk(), "someone signed in during the run");
            r.NobodyNow = delegate { throw new InvalidOperationException("WTS"); };
            r.Run();
            T.Check(!r.Installer.Options.PackageRebootOk(), "an error means someone");
        }

        public static void TestNoInstallWhileARestartIsOnItsWay()
        {
            Rig r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            SmartStatus old = new SmartStatus(); old.WrittenAt = Now.AddMinutes(-5); old.CountdownStarted = true; old.CountdownEnds = Now.AddMinutes(10);
            r.Store.Status = old;
            r.Run();
            T.Equal(0, r.Installer.Runs, "a countdown runs: no installer is started that the restart would cut off");
            bool said = false;
            foreach (PlannedUpdate p in r.Store.Status.Items) if (p.Text != null && p.Text.Contains("restart is on its way")) said = true;
            T.Check(said, "the item says why");
            r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            r.UserAsked = true;
            r.Run();
            T.Equal(0, r.Installer.Runs, "the user chose Restart now");
            r = new Rig();
            r.Add("A", UpdateKind.Driver, false);
            old = new SmartStatus(); old.WrittenAt = Now.AddHours(-1); old.CountdownStarted = true; old.CountdownEnds = Now.AddMinutes(-45);
            r.Store.Status = old;
            r.Run();
            T.Equal(1, r.Installer.Runs, "a countdown that is over holds nothing");
        }

        const string Sid1 = "S-1-5-21-1-2-3-1001", Sid2 = "S-1-5-21-1-2-3-1002";

        public static void TestSharedPcDoesNotHonourRestartNowOrTonight()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string> { Sid1, Sid2 };
            r.Signals.C.Add(Choice("now", 2));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "two users: a Restart now is ignored");
            T.Check(SmartStatusExtra.OtherUsers(r.Store.Status), "two users: the status tells the notice program");
            T.Check(SmartJson.WriteStatus(r.Store.Status).Contains("\"OtherUsersSignedIn\": true") || SmartJson.WriteStatus(r.Store.Status).Contains("\"OtherUsersSignedIn\":true"), "two users: it is in status.json");

            r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string> { Sid1, Sid2 };
            r.Signals.C.Add(Choice("tonight", 1));
            r.Run();
            T.Check(r.Store.Tonight == null && r.System.Scheduled.Count == 0, "two users: a Restart tonight is not kept");

            // A tonight request made while the user was alone is dropped when a second user signs in.
            r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string> { Sid1, Sid2 };
            TonightRequest tr = new TonightRequest(); tr.At = Now.AddMinutes(-1); tr.ChoiceWrittenAt = Now.AddHours(-3);
            r.Store.Tonight = tr;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "two users: the evening restart is not done under the other user");
            T.Check(r.Store.Tonight == null, "two users: and it is dropped");
        }

        public static void TestUnknownUserCountsAsAnotherUser()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string> { Sid1, SmartSignalRules.UnknownUser };
            r.Signals.C.Add(Choice("now", 2));
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "an unknown user: Restart now is ignored");
            T.Check(SmartStatusExtra.OtherUsers(r.Store.Status), "an unknown user: the flag is set");
            r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string> { SmartSignalRules.UnknownUser };
            r.Run();
            T.Check(SmartStatusExtra.OtherUsers(r.Store.Status), "only an unknown user: the flag is set");
        }

        public static void TestTheOnlySignedInUserStillChoosesRestartNow()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string> { Sid1 };
            r.Signals.C.Add(Choice("now", 2));
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "one user: Restart now is honoured");
            T.Check(!SmartStatusExtra.OtherUsers(r.Store.Status), "one user: no flag");
            r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string> { Sid1 };
            r.Signals.C.Add(Choice("tonight", 1));
            r.Run();
            T.Check(r.Store.Tonight != null, "one user: Restart tonight is honoured");
            r = PendingRig(Now.AddHours(30));
            r.Signals.Sids = new List<string>();
            r.Signals.S.UserSignedIn = false;
            r.Run();
            T.Check(!SmartStatusExtra.OtherUsers(r.Store.Status), "nobody signed in: no flag");
        }

        public static void TestSharedPcWatchDoesNotTreatARestartNowAsAsked()
        {
            Rig r = new Rig();
            r.WithWatch = true;
            r.Signals.S.UserSignedIn = true;
            r.Signals.Sids = new List<string> { Sid1, Sid2 };
            r.Signals.S.LastBoot = Now.AddDays(-3);
            Pending(r.Store.State, Now.AddDays(-2), Now.AddHours(30));
            r.Signals.C.Add(Choice("now", 2));
            r.Add("A", UpdateKind.Driver, false);
            r.Run();
            T.Check(r.Installer.Options.Watch != null, "the watch is given to the installer");
            r.Installer.Options.Watch(delegate (string p) { });
            T.Check(r.WatchMade && !r.Asked(), "two users: a Restart now that is not honoured does not protect a restart the installer starts");
            r = new Rig();
            r.WithWatch = true;
            r.Signals.S.UserSignedIn = true;
            r.Signals.Sids = new List<string> { Sid1 };
            r.Signals.S.LastBoot = Now.AddDays(-3);
            Pending(r.Store.State, Now.AddDays(-2), Now.AddHours(30));
            r.Signals.C.Add(Choice("now", 2));
            r.Add("A", UpdateKind.Driver, false);
            r.Run();
            r.Installer.Options.Watch(delegate (string p) { });
            T.Check(r.Asked(), "one user: the Restart now is the user's");
        }

        static SmartStatus Counting(int minutesLeft)
        {
            SmartStatus s = new SmartStatus();
            s.WrittenAt = Now.AddMinutes(-3); s.Enabled = true; s.CountdownStarted = true; s.CountdownEnds = Now.AddMinutes(minutesLeft); s.Notice = NoticeLevel.Countdown;
            return s;
        }

        public static void TestCountdownIsCancelledWhenThePolicyTurnsOff()
        {
            // Off.
            Rig r = PendingRig(Now.AddHours(-1));
            r.Settings.Enabled = false; r.Settings.Mode = SmartMode.Off;
            r.Store.Status = Counting(10);
            r.Run();
            T.Equal(1, r.System.Cancels, "off: shutdown /a is asked for");
            T.Check(!r.Store.Status.CountdownStarted && !r.Store.Status.CountdownEnds.HasValue, "off: the status no longer says a countdown runs");
            T.Equal(0, r.System.Restarts.Count, "off: no restart");
            bool logged = false;
            foreach (string l in r.Log) if (l.Contains("countdown was stopped")) logged = true;
            T.Check(logged, "off: it is logged");

            // Report only.
            r = PendingRig(Now.AddHours(-1));
            r.Settings.Mode = SmartMode.ReportOnly;
            r.Store.Status = Counting(10);
            r.Run();
            T.Equal(1, r.System.Cancels, "report only: cancelled");
            T.Check(!r.Store.Status.CountdownStarted && !r.Store.Status.CountdownEnds.HasValue, "report only: cleared");
            T.Equal(0, r.System.Restarts.Count, "report only: no new restart");

            // Remind.
            r = PendingRig(Now.AddHours(-1));
            r.Settings.Enforcement = RestartEnforcement.Remind;
            r.Store.Status = Counting(10);
            r.Run();
            T.Equal(1, r.System.Cancels, "remind: cancelled");
            T.Check(!r.Store.Status.CountdownStarted, "remind: the countdown is not carried over");
            T.Equal(0, r.System.Restarts.Count, "remind: nothing new is started");

            // On: a running countdown is kept and not cancelled.
            r = PendingRig(Now.AddHours(-1));
            r.Store.Status = Counting(10);
            r.Run();
            T.Equal(0, r.System.Cancels, "on: left alone");
            T.Check(r.Store.Status.CountdownStarted, "on: still counting");
        }

        public static void TestCountdownIsOnlyCancelledWhileItRuns()
        {
            Rig r = new Rig();
            r.Settings.Enabled = false; r.Settings.Mode = SmartMode.Off;
            r.Store.Status = Counting(-5);
            r.Run();
            T.Equal(0, r.System.Cancels, "a countdown that is over is not cancelled");
            r = new Rig();
            r.Settings.Enabled = false; r.Settings.Mode = SmartMode.Off;
            SmartStatus s = Counting(10); s.CountdownStarted = false;
            r.Store.Status = s;
            r.Run();
            T.Equal(0, r.System.Cancels, "the status says no countdown: nothing to cancel");
            r = new Rig();
            r.Settings.Enabled = false; r.Settings.Mode = SmartMode.Off;
            r.Run();
            T.Equal(0, r.System.Cancels, "no status: nothing to cancel");
            // The user's own Restart now is not undone.
            r = new Rig();
            r.Settings.Mode = SmartMode.ReportOnly;
            r.UserAsked = true;
            r.Store.Status = Counting(10);
            r.Run();
            T.Equal(0, r.System.Cancels, "a restart the user asked for stays");
            // A cancel that fails is logged and the countdown stays in the status, so the next run tries again.
            r = new Rig();
            r.Settings.Enabled = false; r.Settings.Mode = SmartMode.Off;
            r.System.CancelError = "access denied";
            r.Store.Status = Counting(10);
            r.Run();
            T.Equal(1, r.System.Cancels, "a failing cancel is tried");
            bool logged = false;
            foreach (string l in r.Log) if (l.Contains("could not be stopped") && l.Contains("access denied")) logged = true;
            T.Check(logged, "and logged");
        }

        static Func<bool> ScriptOk(Rig r)
        {
            r.Add("A", UpdateKind.Driver, false);
            r.Run();
            return r.Installer.Options.ScriptRestartOk;
        }

        public static void TestAScriptThatRestartsRunsOnlyInTheWindowWithNobodyOrOnRestartNow()
        {
            // Nobody signed in, in the restart window (Wednesday 17:30).
            Rig r = new Rig();
            r.Signals.Sids = new List<string>();
            T.Check(ScriptOk(r)(), "nobody signed in in the window: the script may run");
            // Nobody signed in, but not the restart window.
            r = new Rig();
            r.Settings.RestartDay = DayOfWeek.Thursday;
            T.Check(!ScriptOk(r)(), "nobody signed in outside the window: no");
            // A user is signed in, in the window.
            r = new Rig();
            r.Signals.S.UserSignedIn = true;
            r.Signals.Sids = new List<string> { Sid1 };
            T.Check(!ScriptOk(r)(), "a user signed in: no");
            // The only user chose Restart now.
            r = new Rig();
            r.Signals.S.UserSignedIn = true;
            r.Signals.Sids = new List<string> { Sid1 };
            r.Signals.C.Add(Choice("now", 2));
            r.Settings.RestartDay = DayOfWeek.Thursday;
            Pending(r.Store.State, Now.AddDays(-2), Now.AddHours(30));
            T.Check(ScriptOk(r)(), "the only user chose Restart now: yes, also outside the window");
            // Two users, one chose Restart now.
            r = new Rig();
            r.Signals.S.UserSignedIn = true;
            r.Signals.Sids = new List<string> { Sid1, Sid2 };
            r.Signals.C.Add(Choice("now", 2));
            Pending(r.Store.State, Now.AddDays(-2), Now.AddHours(30));
            T.Check(!ScriptOk(r)(), "two users: no");
            // Someone signs in during the run.
            r = new Rig();
            r.Signals.Sids = new List<string>();
            bool nobody = true;
            r.NobodyNow = delegate { return nobody; };
            Func<bool> ok = ScriptOk(r);
            T.Check(ok(), "nobody now: yes");
            nobody = false;
            T.Check(!ok(), "someone signed in during the run: no");
        }

        // ---------- 1.3 integration ----------

        static AdvisoryMap Map(UpdateFinding f, double cvss, bool kev)
        {
            AdvisoryMap m = new AdvisoryMap();
            Advisory a = new Advisory();
            a.Id = "CVE-2026-1234"; a.Cves.Add("CVE-2026-1234"); a.Cvss = cvss; a.KnownExploited = kev; a.Vendor = Vendor.Dell;
            m.ByUpdate[SmartKeys.Of(f.Update)] = new List<Advisory> { a };
            return m;
        }

        // A driver released yesterday, Broad ring (7 days wait), a user signed in.
        static Rig SecurityRig(out UpdateFinding f)
        {
            Rig r = new Rig();
            r.RealPlanner = true;
            r.Settings = SmartTestKit.S(Ring.Broad);
            r.Settings.MinNoticesBeforeForce = 0; r.Settings.MinNoticeHoursBeforeForce = 0;
            r.Signals.S.UserSignedIn = false;
            r.Signals.S.OnAc = true;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            f = r.Add("D1", UpdateKind.Driver, false);
            f.Update.ReleaseDate = Now.Date.AddDays(-1);
            f.Update.Severity = Severity.Recommended;
            return r;
        }

        public static void TestSecurityFixSkipsTheRingWaitInTheAgent()
        {
            UpdateFinding f;
            Rig r = SecurityRig(out f);
            r.Run();
            T.Equal(0, r.Installer.Runs, "without the policy the driver waits for its ring");
            r = SecurityRig(out f);
            UpdateFinding g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 9.8, false); };
            r.Run();
            T.Equal(0, r.Installer.Runs, "advisory but the policy is off: still waits");
            r = SecurityRig(out f);
            g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 9.8, false); };
            r.SkipWait = true;
            r.Run();
            T.Equal(1, r.Installer.Runs, "policy on and CVSS 9.8: installs now");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("Security fix (CVE-2026-1234, CVSS 9.8): no ring wait")) said = true;
            T.Check(said, "the reason is in the log");
            r = SecurityRig(out f);
            g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 7.5, false); };
            r.SkipWait = true;
            r.Run();
            T.Equal(0, r.Installer.Runs, "7.5 is under the threshold 9: waits");
            r = SecurityRig(out f);
            g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 7.5, false); };
            r.SkipWait = true; r.Cvss = 7;
            r.Run();
            T.Equal(1, r.Installer.Runs, "threshold 7: installs");
            r = SecurityRig(out f);
            g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 2.0, true); };
            r.SkipWait = true;
            r.Run();
            T.Equal(1, r.Installer.Runs, "known exploited skips whatever the score");
        }

        public static void TestSecurityFixDoesNotBeatAHoldOrReportOnly()
        {
            UpdateFinding f;
            Rig r = SecurityRig(out f);
            UpdateFinding g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 9.8, true); };
            r.SkipWait = true;
            r.Settings.Holds.Add("D1");
            r.Run();
            T.Equal(0, r.Installer.Runs, "a hold of the administrator wins");
            r = SecurityRig(out f);
            g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 9.8, true); };
            r.SkipWait = true;
            r.Store.State.LocalHolds.Add("Dell:D1");
            r.Run();
            T.Equal(0, r.Installer.Runs, "a hold of the health check wins");
            r = SecurityRig(out f);
            g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 9.8, true); };
            r.SkipWait = true;
            r.Settings.Mode = SmartMode.ReportOnly;
            r.Run();
            T.Equal(0, r.Installer.Runs, "report only installs nothing");
        }

        public static void TestAdvisoryFailureNeverFailsTheRun()
        {
            UpdateFinding f;
            Rig r = SecurityRig(out f);
            r.Advisories = delegate (ScanResult s) { throw new InvalidOperationException("no network"); };
            r.SkipWait = true;
            T.Equal(0, r.Run(), "exit 0");
            T.Check(r.Store.Status != null && r.Store.Status.LastError == null, "no error in the status");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("no network")) said = true;
            T.Check(said, "logged");
            T.Equal(-1, r.Registry.Values["Cves"], "cves not known");
        }

        public static void TestStatusCarriesCvesAndBios()
        {
            UpdateFinding f;
            Rig r = SecurityRig(out f);
            UpdateFinding g = f;
            r.Advisories = delegate (ScanResult s) { return Map(g, 8.1, false); };
            r.BiosInfo = delegate (DeviceInfo d) { SmartBiosInfo i = new SmartBiosInfo(); i.HasPolicy = true; i.Differing = 2; i.Changes = 2; return i; };
            r.Run();
            T.Equal(1, r.Registry.Values["Cves"], "one open high advisory");
            T.Equal(2, r.Registry.Values["BiosDiffering"], "two BIOS settings differ");
            T.Check(r.Store.Status.Summary.Contains("BIOS settings: 2 differ from the policy"), "report only text without the enforce policy");
            r = SecurityRig(out f);
            r.Run();
            T.Equal(-1, r.Registry.Values["BiosDiffering"], "no BIOS policy: not known");
            T.Equal(-1, r.Registry.Values["Cves"], "no advisories: not known");
        }

        static SmartBiosInfo Bios(int changes, bool enforce)
        {
            SmartBiosInfo i = new SmartBiosInfo();
            i.HasPolicy = true; i.Differing = changes; i.Changes = changes; i.Enforce = enforce;
            return i;
        }

        public static void TestBiosSettingsAreWrittenRightBeforeTheRestart()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            List<string> order = new List<string>();
            r.BiosEnforce = delegate (DeviceInfo d, Action<string> say) { order.Add("bios"); say("writing"); return "2 settings written"; };
            r.System.OnRestart = delegate { order.Add("restart"); };
            r.Run();
            T.Equal("bios,restart", string.Join(",", order.ToArray()), "settings first, then the restart");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("BIOS settings: 2 settings written")) said = true;
            T.Check(said, "outcome logged");
        }

        public static void TestBiosSettingsFailureNeverBlocksTheRestart()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.BiosEnforce = delegate (DeviceInfo d, Action<string> say) { throw new InvalidOperationException("access denied"); };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "the restart still starts");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("access denied")) said = true;
            T.Check(said, "the failure is logged");
        }

        // ---------- 1.4 (A): Secure Boot certificates ----------

        public static void TestSecureBootStartComesAfterBiosSettingsAndBeforeTheRestart()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            List<string> order = new List<string>();
            r.BiosEnforce = delegate (DeviceInfo d, Action<string> say) { order.Add("bios"); return null; };
            r.SecureBootStart = delegate (DeviceInfo d, Action<string> say) { order.Add("sbc"); return "Secure Boot certificates: update started."; };
            r.System.OnRestart = delegate { order.Add("restart"); };
            r.Run();
            T.Equal("bios,sbc,restart", string.Join(",", order.ToArray()), "settings, then the certificates, then the restart");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("Secure Boot certificates: update started.")) said = true;
            T.Check(said, "logged");
        }

        public static void TestSecureBootStartFailureNeverBlocksTheRestart()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.SecureBootStart = delegate (DeviceInfo d, Action<string> say) { throw new InvalidOperationException("no access"); };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "the restart still starts");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("no access")) said = true;
            T.Check(said, "the failure is logged");
        }

        public static void TestNoRestartMeansNoSecureBootStart()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Friday;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            int calls = 0;
            r.SecureBootStart = delegate (DeviceInfo d, Action<string> say) { calls++; return null; };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no restart outside the window");
            T.Equal(0, calls, "nothing started without a restart");
            r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Add("A", UpdateKind.Driver, false);
            calls = 0;
            r.SecureBootStart = delegate (DeviceInfo d, Action<string> say) { calls++; return null; };
            r.Run();
            T.Equal(0, calls, "not at install time");
        }

        public static void TestSecureBootCodeReachesTheRegistryAndStatus()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.SecureBootInfo = delegate (DeviceInfo d) { SmartSecureBootInfo i = new SmartSecureBootInfo(); i.Status = SecureBootCertStatus.NeedsBios; i.Code = "bios"; i.NeedsBios = true; return i; };
            r.Run();
            T.Equal("bios", r.Registry.Values["SecureBootCert"], "registry value for the remediation");
            r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Run();
            T.Equal("", r.Registry.Values["SecureBootCert"], "no hook: empty");
            r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.SecureBootInfo = delegate (DeviceInfo d) { throw new InvalidOperationException("boom"); };
            T.Check(r.Run() >= 0 && (string)r.Registry.Values["SecureBootCert"] == "", "a failing read never fails the run");
        }

        public static void TestSecureBootNeedsBiosSkipsTheBiosWait()
        {
            Rig r = new Rig();
            r.RealPlanner = true;
            r.SkipWait = true;
            r.Settings.Ring = Ring.Broad;
            r.Settings.Kinds = SmartSettingsReader.ParseKinds("driver,firmware,bios,software,dock,other");
            r.Settings.WaitDays[UpdateKind.Bios] = 30;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            UpdateFinding f = r.Add("B1", UpdateKind.Bios, true);
            f.Update.ReleaseDate = Now.Date.AddDays(-20);
            r.SecureBootInfo = delegate (DeviceInfo d) { SmartSecureBootInfo i = new SmartSecureBootInfo(); i.Status = SecureBootCertStatus.NeedsBios; i.Code = "bios"; i.NeedsBios = true; return i; };
            r.Run();
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("Secure Boot certificates")) said = true;
            T.Check(said, "the reason is logged for the BIOS that goes in now: " + string.Join(" | ", r.Log.ToArray()));
            r = new Rig();
            r.RealPlanner = true;
            r.SkipWait = false;
            r.Settings.Ring = Ring.Broad;
            r.Settings.Kinds = SmartSettingsReader.ParseKinds("driver,firmware,bios,software,dock,other");
            r.Settings.WaitDays[UpdateKind.Bios] = 30;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            f = r.Add("B1", UpdateKind.Bios, true);
            f.Update.ReleaseDate = Now.Date.AddDays(-20);
            r.SecureBootInfo = delegate (DeviceInfo d) { SmartSecureBootInfo i = new SmartSecureBootInfo(); i.Status = SecureBootCertStatus.NeedsBios; i.Code = "bios"; i.NeedsBios = true; return i; };
            r.Run();
            said = false;
            foreach (string l in r.Log) if (l.Contains("Secure Boot certificates")) said = true;
            T.Check(!said, "policy off: no skipping");
        }

        public static void TestNoRestartMeansNoBiosWrite()
        {
            Rig r = PendingRig(Now.AddHours(30));
            r.Signals.S.UserSignedIn = false;
            r.Settings.RestartDay = DayOfWeek.Friday;
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            int calls = 0;
            r.BiosEnforce = delegate (DeviceInfo d, Action<string> say) { calls++; return null; };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no restart outside the window");
            T.Equal(0, calls, "no BIOS write without a restart");
            // Installing alone does not write them either.
            r = new Rig();
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Add("A", UpdateKind.Driver, false);
            calls = 0;
            r.BiosEnforce = delegate (DeviceInfo d, Action<string> say) { calls++; return null; };
            r.Run();
            T.Equal(0, calls, "not at install time");
        }

        public static void TestBiosSettingsRideTheWindowOnlyWhenEnforced()
        {
            // Enforced, window open, nothing else pending: the settings ask for the window restart like a BIOS update.
            Rig r = new Rig();
            r.PlannerWindow = true;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Signals.S.UserSignedIn = true;
            r.BiosInfo = delegate (DeviceInfo d) { return Bios(2, true); };
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Check(r.Store.State.RestartPendingSince.HasValue, "enforced: the window restart is asked for");
            T.Equal(Now, r.Store.State.LastRestartRequested, "the window is used");
            // Not enforced: only shown.
            r = new Rig();
            r.PlannerWindow = true;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.BiosInfo = delegate (DeviceInfo d) { return Bios(2, false); };
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Check(!r.Store.State.RestartPendingSince.HasValue, "not enforced: no restart for settings");
            // Enforced but outside the window: no unscheduled restart.
            r = new Rig();
            r.PlannerWindow = true;
            r.Settings.RestartDay = DayOfWeek.Friday;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.BiosInfo = delegate (DeviceInfo d) { return Bios(2, true); };
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Check(!r.Store.State.RestartPendingSince.HasValue, "outside the window: no extra restart");
            // Report only never asks for a restart.
            r = new Rig();
            r.PlannerWindow = true;
            r.Settings.Mode = SmartMode.ReportOnly;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.BiosInfo = delegate (DeviceInfo d) { return Bios(2, true); };
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Check(!r.Store.State.RestartPendingSince.HasValue, "report only: nothing");
        }

        public static void TestBiosSettingsThatNeverTakeStopAskingForRestarts()
        {
            int c;
            T.Check(SmartBiosAsks.Decide(null, 0, "SecureBoot=Enabled", out c) && c == 1, "bios asks: first ask");
            T.Check(SmartBiosAsks.Decide("SecureBoot=Enabled", 1, "SecureBoot=Enabled", out c) && c == 2, "bios asks: second ask");
            T.Check(!SmartBiosAsks.Decide("SecureBoot=Enabled", 2, "SecureBoot=Enabled", out c), "bios asks: the same changes do not ask a third time");
            T.Check(SmartBiosAsks.Decide("SecureBoot=Enabled", 2, "SecureBoot=Enabled;WakeOnLan=Enabled", out c) && c == 1, "bios asks: other changes start again");
            string dir = Path.Combine(Path.GetTempPath(), "pv-biosasks-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string f = Path.Combine(dir, SmartBiosAsks.FileName);
                T.Check(SmartBiosAsks.Take(f, "A=1") && SmartBiosAsks.Take(f, "A=1") && !SmartBiosAsks.Take(f, "A=1"), "bios asks: the file keeps the count");
                T.Check(SmartBiosAsks.Take(f, "A=2"), "bios asks: a new plan may ask");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }

            // The agent: window open, enforced, but the same changes already asked twice: no restart of their own.
            Rig r = new Rig();
            r.PlannerWindow = true;
            r.Settings.RestartDay = DayOfWeek.Wednesday;
            r.Settings.RestartWindowStartMinutes = 17 * 60;
            r.Signals.S.LastBoot = Now.AddDays(-2);
            r.Signals.S.UserSignedIn = true;
            r.BiosInfo = delegate (DeviceInfo d) { return Bios(2, true); };
            r.BiosMayAsk = delegate (string sig) { return false; };
            r.Planner.F = delegate (List<UpdateFinding> l, SmartState st) { return new SmartPlan(); };
            r.Run();
            T.Check(!r.Store.State.RestartPendingSince.HasValue, "bios asks: no restart for changes that did not take");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("no longer ask for a restart")) said = true;
            T.Check(said, "bios asks: logged");
        }

        static Rig RollbackRig()
        {
            Rig r = new Rig();
            r.Signals.S.LastBoot = Now.AddMinutes(-20);
            TouchedUpdate t = new TouchedUpdate { Vendor = Vendor.Dell, Id = "N1", Title = "Network driver", InstalledAt = Now.AddHours(-3), NeedsRestart = true };
            r.Store.State.AwaitingCheck.Add(t);
            r.Store.State.BootAtInstall = Now.AddDays(-1);
            Pending(r.Store.State, Now.AddHours(-3), Now.AddHours(45));
            r.Devices.Problems.Add(new ProblemDevice { Name = "Wi-Fi", Code = 43 });
            r.Health.Result.Add(new HealthFinding { Update = t, CheckedAt = Now, Text = "Wi-Fi stopped working after Network driver." });
            return r;
        }

        public static void TestAutoRollbackKeepsTheHoldInTheSavedState()
        {
            Rig r = RollbackRig();
            int calls = 0;
            r.AutoRollback = delegate (HealthFinding h, SmartState st)
            {
                calls++;
                // The real hook adds the hold to this state object.
                if (!st.LocalHolds.Contains("Dell:N1")) st.LocalHolds.Add("Dell:N1");
                RollbackOutcome o = new RollbackOutcome();
                o.Success = true; o.Message = "Network driver is back at 22.1.";
                return o;
            };
            r.Run();
            T.Equal(1, calls, "rolled back once");
            T.Check(r.Store.State.LocalHolds.Contains("Dell:N1"), "the hold is in the saved state");
            T.Check(r.Store.Status.Summary.Contains("Rolled back: Network driver is back at 22.1."), "in the status");
            bool said = false;
            foreach (string l in r.Log) if (l.Contains("Rolled back: Network driver")) said = true;
            T.Check(said, "in the log");
        }

        public static void TestAutoRollbackOffOrFailingDoesNotStopTheRun()
        {
            Rig r = RollbackRig();
            r.Run();
            T.Check(r.Store.State.LocalHolds.Contains("Dell:N1"), "without the hook the hold of the health check stays");
            r = RollbackRig();
            r.AutoRollback = delegate (HealthFinding h, SmartState st) { throw new InvalidOperationException("driver store is busy"); };
            int code = r.Run();
            T.Check(code == 0 || code == 3010, "the run goes on (exit " + code + ")");
            T.Check(r.Store.State.LocalHolds.Contains("Dell:N1"), "the health hold stays");
            r = RollbackRig();
            r.AutoRollback = delegate (HealthFinding h, SmartState st) { return null; };
            r.Run();
            T.Check(!r.Store.Status.Summary.Contains("Rolled back"), "nothing done, nothing said");
        }
    }
}
