namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // "Pause everything" (1.6, part P).
    public static partial class PauseTests
    {
        // Wednesday 16 December 2026, 17:30: inside the restart window of the defaults used here.
        static readonly DateTime Now = new DateTime(2026, 12, 16, 17, 30, 0);
        static DateTime NowUtc { get { return Now.ToUniversalTime(); } }

        const string Head = "{\"schema\":1,\"generated\":\"2026-12-16T09:00:00Z\",";
        const string Holds = "\"holds\":[{\"key\":\"dell:held\",\"reason\":\"broken\"}]}";

        static string Feed(string pause) { return Head + (pause == null ? "" : "\"pause\":" + pause + ",") + Holds; }

        const string Simple = "{\"since\":\"2026-12-16T08:00:00Z\",\"by\":\"anna@contoso.example\",\"reason\":\"Wi-Fi driver breaks docking\"}";

        static HoldPause Pause(string reason, params Ring[] rings)
        {
            HoldPause p = CentralPause.Make(rings.Length == 0 ? null : rings, reason, "anna@contoso.example", null, NowUtc.AddHours(-2));
            return p;
        }

        static HoldFeed Ok(string text)
        {
            string error;
            HoldFeed f = HoldFeed.Parse(text, out error);
            T.Check(f != null, "a feed is read: " + error);
            return f ?? new HoldFeed();
        }

        // ---------- the feed ----------

        public static void TestParser()
        {
            T.Check(Ok(Feed(null)).Pause == null, "no pause");
            HoldPause p = Ok(Feed("{\"since\":\"2026-12-23T22:00:00Z\",\"by\":\"anna@contoso.example\",\"reason\":\"Wi-Fi\",\"until\":\"2026-12-28T08:00:00Z\",\"rings\":[\"Early\",\"Broad\"]}")).Pause;
            T.Check(p != null && p.By == "anna@contoso.example" && p.Reason == "Wi-Fi", "by and reason");
            T.Equal(new DateTime(2026, 12, 23, 22, 0, 0, DateTimeKind.Utc), p.Since, "since");
            T.Equal(new DateTime(2026, 12, 28, 8, 0, 0, DateTimeKind.Utc), p.Until, "until");
            T.Check(!p.Covers(Ring.Pilot) && p.Covers(Ring.Early) && p.Covers(Ring.Broad), "rings");
            p = Ok(Feed("{\"since\":\"2026-12-16T08:00:00Z\"}")).Pause;
            T.Check(p != null && p.Rings == null && p.Covers(Ring.Pilot) && !p.Until.HasValue, "only since is needed; every ring");

            string s = "\"since\":\"2026-12-16T08:00:00Z\"";
            string[] bad =
            {
                "null", "[]", "\"yes\"", "true", "{}", "{\"reason\":\"x\"}",
                "{" + s + ",\"rings\":[]}", "{" + s + ",\"rings\":[\"Test\"]}", "{" + s + ",\"rings\":[\"broad\"]}", "{" + s + ",\"rings\":\"Broad\"}", "{" + s + ",\"rings\":[1]}", "{" + s + ",\"rings\":null}",
                "{" + s + ",\"extra\":1}", "{" + s + ",\"by\":1}", "{" + s + ",\"by\":null}", "{" + s + ",\"reason\":[]}", "{" + s + ",\"reason\":\"a\\nb\"}",
                "{" + s + ",\"reason\":\"" + new string('r', 201) + "\"}", "{" + s + ",\"by\":\"" + new string('b', 121) + "\"}",
                "{" + s + ",\"until\":\"tomorrow\"}", "{" + s + ",\"until\":\"\"}", "{" + s + ",\"until\":5}", "{\"since\":\"16/12/2026\"}", "{\"since\":1}"
            };
            foreach (string b in bad)
            {
                string error;
                T.Check(HoldFeed.Parse(Feed(b), out error) == null && error != null, "the whole feed is invalid: " + b);
            }
        }

        public static void TestPauseIsWrittenFirstAndNeverDropped()
        {
            HoldFeed f = new HoldFeed();
            f.Generated = NowUtc;
            for (int i = 0; i < HoldFeed.MaxHolds; i++)
                f.Holds.Add(new HoldFeedEntry { Key = "dell:" + i.ToString("0000"), Reason = new string('r', 150) });
            f.Pause = CentralPause.Make(new Ring[] { Ring.Broad }, new string('p', 200), "anna@contoso.example", NowUtc.AddDays(2), NowUtc);
            string text = f.ToJson();
            T.Check(Encoding.UTF8.GetByteCount(text) <= HoldFeed.MaxBytes, "fits");
            T.Check(text.IndexOf("\"pause\"", StringComparison.Ordinal) < text.IndexOf("\"holds\"", StringComparison.Ordinal), "pause first");
            HoldFeed back = Ok(text);
            T.Equal(HoldFeed.MaxHolds, back.Holds.Count, "no hold is left out: their reasons are cut");
            T.Check(HoldPause.Same(f.Pause, back.Pause), "the pause is whole");
        }

        sealed class Http : IFileFetcher
        {
            public string Text;
            public bool Fail;
            public void Fetch(string url, string destFile, long maxBytes, Action<long, long> progress, CancellationToken cancel)
            {
                if (Fail) throw new IOException("no network");
                File.WriteAllBytes(destFile, new UTF8Encoding(false).GetBytes(Text));
            }
        }

        static string TempDir()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-pause-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            return dir;
        }

        public static void TestClientCopyAndUntil()
        {
            string dir = TempDir();
            try
            {
                Http http = new Http();
                DateTime now = new DateTime(2026, 12, 16, 12, 0, 0, DateTimeKind.Utc);
                string cache = Path.Combine(dir, "holdfeed.json");
                Func<HoldFeedClient> client = delegate { return new HoldFeedClient(cache, delegate { return now; }, delegate (string u) { return http; }, null); };
                http.Text = Feed("{\"since\":\"2026-12-16T08:00:00Z\",\"until\":\"2026-12-18T08:00:00Z\"}");
                const string url = "https://contoso.example/h.json";

                HoldFeedClient peek = client();
                peek.LookOnly = true;
                T.Check(peek.Read(url, 14).Pause != null && !File.Exists(cache), "a page only looks: no copy is written");

                T.Check(client().Read(url, 14).Pause != null, "fresh");
                http.Fail = true;
                now = now.AddDays(1);
                HoldFeedResult r = client().Read(url, 14);
                T.Check(r.Source == "cache" && r.Pause != null, "the copy keeps the pause");
                now = now.AddDays(1);
                T.Check(client().Read(url, 14).Pause == null, "until ends it offline");

                peek = client();
                peek.LookOnly = true;
                peek.Read(null, 14);
                T.Check(File.Exists(cache), "a page removes nothing");
            }
            finally { Directory.Delete(dir, true); }
        }

        // ---------- every writer keeps the pause ----------

        static MemoryCentralStore StoreWith(string text)
        {
            MemoryCentralStore store = new MemoryCentralStore();
            store.Put(CentralPart.Control, CentralNames.Holds, text);
            return store;
        }

        static HoldFeed InStore(ICentralStore store)
        {
            return Ok(store.Read(CentralPart.Control, CentralNames.Holds).Text);
        }

        static List<FleetHoldDecision> OneHold(string key)
        {
            FleetHoldDecision d = new FleetHoldDecision();
            d.Key = key;
            d.Hold = true;
            d.Reason = "failed";
            return new List<FleetHoldDecision> { d };
        }

        public static void TestCentralHoldsKeepThePause()
        {
            MemoryCentralStore store = StoreWith(Feed(Simple));
            HoldDraft draft = new HoldDraft();
            draft.Load(store);
            draft.Save(store, OneHold("dell:new"), null, NowUtc);
            HoldFeed f = InStore(store);
            T.Check(f.Pause != null && f.Pause.Reason == "Wi-Fi driver breaks docking" && f.Holds.Count == 1, "saving holds keeps the pause");
        }

        public static void TestTwoSavesKeepTheNewerPause()
        {
            MemoryCentralStore store = StoreWith(Feed(Simple));
            HoldDraft mine = new HoldDraft(), theirs = new HoldDraft();
            mine.Load(store);
            theirs.Load(store);
            CentralPause.Save(store, theirs, CentralPause.Make(new Ring[] { Ring.Broad }, "newer", "sam@contoso.example", null, NowUtc), NowUtc);
            bool conflict = false;
            try { mine.Save(store, OneHold("dell:new"), null, NowUtc); }
            catch (CentralConflictException) { conflict = true; }
            T.Check(conflict, "the older view is not written");
            HoldFeed before = mine.Base;
            mine.Load(store);
            T.Check(HoldDraft.Differences(before, mine.Base)[0].Contains("sam@contoso.example"), "the change of the pause is told");
            mine.Save(store, OneHold("dell:new"), null, NowUtc);
            T.Equal("newer", InStore(store).Pause.Reason, "the newer pause stays");

            // And a resume by the other person stays a resume.
            theirs.Load(store);
            CentralPause.Save(store, theirs, null, NowUtc);
            try { mine.Save(store, OneHold("dell:other"), null, NowUtc); }
            catch (CentralConflictException) { mine.Load(store); }
            mine.Save(store, OneHold("dell:other"), null, NowUtc);
            T.Check(InStore(store).Pause == null, "an old view does not bring the pause back");
        }

        public static void TestCentralHoldsOverABrokenFile()
        {
            MemoryCentralStore store = StoreWith(Head + "\"pause\":{\"since\":\"2026-12-16T08:00:00Z\",\"newer\":1,\"rings\":[\"Ring9\"]}," + Holds);
            HoldDraft draft = new HoldDraft();
            draft.Load(store);
            T.Check(draft.Problem != null && !draft.PauseUnreadable, "the file is not read, the pause is");
            draft.Save(store, OneHold("dell:new"), null, NowUtc);
            T.Check(InStore(store).Pause != null && InStore(store).Pause.Rings == null, "kept, for every ring");

            store = StoreWith(Head + "\"pause\":{\"since\":\"soon\"}," + Holds);
            draft.Load(store);
            T.Check(draft.PauseUnreadable, "a pause that cannot be read");
            string error = null;
            try { draft.Save(store, OneHold("dell:new"), null, NowUtc); }
            catch (InvalidOperationException ex) { error = ex.Message; }
            T.Equal(HoldDraft.PauseUnreadableText, error, "holds are not saved over it");
        }

        // /fleetholds and Fleet Holds ("Save hold feed...") both write through HoldFeedFile.
        public static void TestFileWritersKeepThePause()
        {
            string dir = TempDir();
            try
            {
                string path = Path.Combine(dir, HoldFeed.FileName);
                File.WriteAllText(path, Feed(Simple));
                HoldFeed f = new HoldFeed();
                f.Generated = NowUtc;
                HoldFeedFile.Write(path, f);
                T.Check(Ok(File.ReadAllText(path)).Pause != null && Ok(File.ReadAllText(path)).Holds.Count == 0, "Fleet Holds keeps the pause");

                string csv = Path.Combine(dir, "in.csv");
                File.WriteAllText(csv, "Device,Ring,Failed updates (14 days),Installed updates (14 days)\r\nPC-0001,Pilot,dell:x,\r\n");
                List<string> said = new List<string>();
                File.WriteAllText(path, Feed(Simple));
                int code = FleetHoldCli.Run(new string[] { "/fleetholds", "/in", csv, "/out", dir, "/overrides", Path.Combine(dir, "none.json") }, said.Add, Now);
                T.Equal(PatchCli.ExitOk, code, "/fleetholds: " + string.Join(" ", said.ToArray()));
                T.Check(Ok(File.ReadAllText(path)).Pause != null, "/fleetholds keeps the pause");

                string broken = Head + "\"pause\":{}," + Holds;
                File.WriteAllText(path, broken);
                code = FleetHoldCli.Run(new string[] { "/fleetholds", "/in", csv, "/out", path }, said.Add, Now);
                T.Equal(PatchCli.ExitFailed, code, "a pause that cannot be read is not written over");
                T.Equal(broken, File.ReadAllText(path), "the file is as it was");
            }
            finally { Directory.Delete(dir, true); }
        }

        // ---------- the planner ----------

        static UpdateFinding Finding(string id, UpdateKind kind, bool restart)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = new CatalogUpdate();
            f.Update.Vendor = Vendor.Dell;
            f.Update.Id = id;
            f.Update.Title = "Update " + id;
            f.Update.Kind = kind;
            f.Update.RebootRequired = restart;
            f.Update.Severity = Severity.Critical;
            f.Update.ReleaseDate = Now.AddDays(-60);
            f.State = UpdateState.Available;
            return f;
        }

        static SmartSettings On()
        {
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Early);
            s.Enabled = true;
            s.Ring = Ring.Early;
            s.MinNoticesBeforeForce = 0; s.MinNoticeHoursBeforeForce = 0;
            s.ForceOutsideActiveHoursOnly = false; s.ActiveInputMinutes = 0;
            return s;
        }

        static SmartPlan PlanIt(SmartSettings s, SmartState st, params UpdateFinding[] f)
        {
            SmartSignals sig = new SmartSignals();
            sig.Now = Now;
            return SmartPlanner.Plan(new List<UpdateFinding>(f), s, st, sig, new DeviceInfo());
        }

        static PlannedUpdate Item(SmartPlan p, string id)
        {
            foreach (PlannedUpdate x in p.Items) if (x.Finding.Update.Id == id) return x;
            return new PlannedUpdate();
        }

        public static void TestPlannerGate()
        {
            SmartSettings s = On();
            s.CriticalSkipsWait = true;
            UpdateFinding fresh = Finding("fresh", UpdateKind.Driver, false), held = Finding("held", UpdateKind.Driver, false);
            UpdateFinding done = Finding("done", UpdateKind.Driver, true), optional = Finding("opt", UpdateKind.Driver, false);
            done.RestartPending = true;
            optional.Update.Severity = Severity.Optional;
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { new HoldFeedEntry { Key = "dell:held" } }, NowUtc);
            T.Equal(SmartAction.InstallNow, Item(PlanIt(s, new SmartState(), fresh), "fresh").Action, "installs without a pause");

            PauseMerge.Apply(s, Pause("Wi-Fi driver breaks docking."));
            SmartPlan plan = PlanIt(s, new SmartState(), fresh, held, done, optional);
            PlannedUpdate p = Item(plan, "fresh");
            T.Check(p.Action == SmartAction.Wait && p.Reason == WaitReason.Paused, "a critical update waits too");
            T.Equal("Paused by your administrator: Wi-Fi driver breaks docking.", p.Text, "the sentence");
            T.Equal(WaitReason.Held, Item(plan, "held").Reason, "a held one stays held");
            T.Equal(WaitReason.RestartAlreadyPending, Item(plan, "done").Reason, "an installed one stays as it is");
            T.Equal(WaitReason.Optional, Item(plan, "opt").Reason, "an optional one stays optional");
            T.Check(plan.Summary.Contains("for the pause to end"), "summary: " + plan.Summary);

            ApprovalMerge.Apply(s, null, true, new List<Ring> { Ring.Early });
            T.Equal(WaitReason.Paused, Item(PlanIt(s, new SmartState(), fresh), "fresh").Reason, "pause wins over approve first");
            s.Mode = SmartMode.ReportOnly;
            T.Equal(WaitReason.Paused, Item(PlanIt(s, new SmartState(), fresh), "fresh").Reason, "report only plans the same");

            SmartSettings other = On();
            PauseMerge.Apply(other, Pause("x", Ring.Broad));
            T.Equal(SmartAction.InstallNow, Item(PlanIt(other, new SmartState(), fresh), "fresh").Action, "another ring is not paused");
            HoldPause ended = Pause("x");
            ended.Until = NowUtc.AddMinutes(-1);
            PauseMerge.Apply(other, ended);
            T.Equal(SmartAction.InstallNow, Item(PlanIt(other, new SmartState(), fresh), "fresh").Action, "an ended pause is none");
        }

        public static void TestPlannerShowsNoDeadline()
        {
            SmartSettings s = On();
            SmartState st = new SmartState();
            st.RestartPendingSince = Now.AddDays(-9);
            st.RestartDeadline = Now.AddDays(-1);
            T.Check(PlanIt(s, st).ForceRestart, "overdue without a pause");
            PauseMerge.Apply(s, Pause("x"));
            SmartPlan p = PlanIt(s, st);
            T.Check(!p.ForceRestart && !p.RestartDeadline.HasValue && p.Notice == NoticeLevel.RestartNeeded && p.NoticeText == PauseMerge.RestartText, "no countdown, no date");
        }

        // ---------- the restart rules ----------

        static RestartInput Input(bool signedIn)
        {
            RestartInput i = new RestartInput();
            i.Now = Now;
            i.Settings = On();
            i.State = new SmartState();
            i.State.RestartPendingSince = Now.AddDays(-9);
            i.State.RestartDeadline = Now.AddDays(-1);
            i.Signals = new SmartSignals();
            i.Signals.UserSignedIn = signedIn;
            i.Plan = new SmartPlan();
            i.Plan.ForceRestart = true;
            i.InWindow = delegate (DateTime t) { return true; };
            i.Paused = true;
            return i;
        }

        static UserChoice Choice(string what, DateTime at)
        {
            UserChoice c = new UserChoice();
            c.Sid = "S-1-5-21-1-2-3-1001";
            c.Restart = what;
            c.WrittenAt = at;
            return c;
        }

        public static void TestRestartRules()
        {
            T.Equal(RestartKind.None, SmartRestart.Decide(Input(true)).Kind, "no restart at a passed deadline");
            T.Equal(RestartKind.None, SmartRestart.Decide(Input(false)).Kind, "no restart in the window with nobody signed in");

            RestartInput i = Input(true);
            i.Tonight = new TonightRequest { At = Now.AddMinutes(-1), ChoiceWrittenAt = Now.AddHours(-3) };
            RestartDecision d = SmartRestart.Decide(i);
            T.Check(d.Kind == RestartKind.None && d.ChangeTonight && d.Tonight == null, "tonight is dropped");

            i = Input(true);
            i.Choices.Add(Choice("tonight", Now.AddMinutes(-1)));
            d = SmartRestart.Decide(i);
            T.Check(d.Kind == RestartKind.None && d.Tonight == null, "no new tonight either");

            i = Input(true);
            i.Choices.Add(Choice("now", Now.AddMinutes(-1)));
            d = SmartRestart.Decide(i);
            T.Check(d.Kind == RestartKind.Countdown && d.UserAsked && d.Seconds == SmartRestart.NowSeconds, "Restart now still works");

            i = Input(true);
            i.Paused = false;
            i.PauseEnded = true;
            i.State.RestartDeadline = Now.AddDays(3);
            i.Plan.ForceRestart = false;
            i.Tonight = new TonightRequest { At = Now.AddMinutes(-10), ChoiceWrittenAt = Now.AddHours(-3) };
            d = SmartRestart.Decide(i);
            T.Check(d.Kind == RestartKind.None && d.ChangeTonight && d.Tonight == null, "an evening that passed during the pause is not made up for");
        }

        // ---------- the agent ----------

        sealed class Store : ISmartStore
        {
            public SmartState State = new SmartState();
            public SmartStatus Status;
            public TonightRequest Tonight;
            public SmartState Load() { return State; }
            public void Save(SmartState s) { State = s; }
            public SmartStatus LoadStatus() { return Status; }
            public void SaveStatus(SmartStatus s) { Status = s; }
            public TonightRequest LoadTonight() { return Tonight; }
            public void SaveTonight(TonightRequest t) { Tonight = t; }
        }

        sealed class Health : ISmartHealth
        {
            public List<HealthFinding> Found = new List<HealthFinding>();
            public List<HealthFinding> Compare(List<ProblemDevice> before, List<ProblemDevice> after, List<TouchedUpdate> touched, DateTime now) { return Found; }
            public List<string> HoldKeysFor(List<HealthFinding> f) { return new List<string>(); }
            public bool NeedsRestart(CatalogUpdate u) { return u.RebootRequired; }
        }

        sealed class Signals : ISmartSignalsSource
        {
            public bool SignedIn = true, Break;
            public List<UserChoice> C = new List<UserChoice>();
            public SmartSignals Read() { if (Break) throw new InvalidOperationException("broken"); SmartSignals s = new SmartSignals(); s.UserSignedIn = SignedIn; s.LastBoot = Now.AddDays(-30); return s; }
            public List<UserChoice> Choices { get { return C; } }
        }

        sealed class Devices : ISmartDevices
        {
            public List<ProblemDevice> ReadProblems() { return new List<ProblemDevice>(); }
        }

        sealed class Installer : IInstallRunner
        {
            public int Runs;
            // What the real installer does: asks before each update.
            public Action<UpdateFinding> OnInstall;
            public List<string> Installed = new List<string>();
            public List<InstallOutcome> Run(List<UpdateFinding> items, InstallOptions o, Action<InstallProgress> progress, CancellationToken cancel)
            {
                Runs++;
                List<InstallOutcome> l = new List<InstallOutcome>();
                foreach (UpdateFinding f in items)
                {
                    string stop = o.StopBefore == null ? null : o.StopBefore();
                    if (stop != null) { l.Add(new InstallOutcome { Finding = f, Result = InstallResult.Skipped, Message = stop }); continue; }
                    if (OnInstall != null) OnInstall(f);
                    Installed.Add(f.Update.Id);
                    l.Add(new InstallOutcome { Finding = f, Result = InstallResult.Success, Message = "ok" });
                }
                return l;
            }
        }

        // A planner that knows nothing about pauses, to check what the agent does by itself.
        sealed class Eager : ISmartPlanner
        {
            public SmartPlan Plan(List<UpdateFinding> findings, SmartSettings s, SmartState st, SmartSignals sig, DeviceInfo d)
            {
                SmartPlan p = new SmartPlan();
                p.ForceRestart = true;
                foreach (UpdateFinding f in findings) p.Items.Add(new PlannedUpdate { Finding = f, Action = SmartAction.InstallNow, NeedsRestart = f.Update.RebootRequired });
                return p;
            }
        }

        sealed class Sys : ISmartSystem
        {
            public List<int> Restarts = new List<int>();
            public int Cancels, TonightRemoved;
            public TimeSpan Later;
            public DateTime Now { get { return PauseTests.Now + Later; } }
            public string StartRestart(int seconds, string comment) { Restarts.Add(seconds); return null; }
            public void ClearRebootMarker() { }
            public void AddHistory(string title, string message) { }
            public string CancelRestart() { Cancels++; return null; }
            public string ScheduleTonight(DateTime at) { return null; }
            public void RemoveTonight() { TonightRemoved++; }
        }

        sealed class Registry : ISmartRegistry
        {
            public Dictionary<string, object> Values;
            public void Write(Dictionary<string, object> v) { Values = v; }
        }

        sealed class Lock : ISmartLock
        {
            public bool TryEnter() { return true; }
            public void Release() { }
        }

        sealed class Rig
        {
            public Store Store = new Store();
            public Signals Signals = new Signals();
            public Installer Installer = new Installer();
            public Sys System = new Sys();
            public Registry Registry = new Registry();
            public SmartSettings Settings = On();
            public ScanResult Scan = new ScanResult();
            public ISmartPlanner Planner = new SmartPlannerAdapter();
            public FleetReport Report;
            public int Reads, BiosWrites;
            // What each read of the feed gives, by the number of the read (1 is the start of the run).
            public Func<int, HoldPause> Pause = delegate { return null; };
            public bool BiosEnforced;
            public Func<int, string> Source = delegate { return "fresh"; };
            public Health Health = new Health();
            public Func<HealthFinding, SmartState, RollbackOutcome> AutoRollback;
            public Action OnScan;

            public Rig()
            {
                Scan.Device = new DeviceInfo();
                Scan.Device.Vendor = Vendor.Dell;
                Scan.Device.ComputerName = "PC-0123";
            }

            public void Waiting(DateTime deadline)
            {
                Store.State.RestartPendingSince = Now.AddDays(-9);
                Store.State.RestartDeadline = deadline;
            }

            public void Run()
            {
                SmartAgentDeps d = new SmartAgentDeps();
                d.Settings = delegate { return Settings; };
                d.Store = Store; d.Planner = Planner; d.Health = Health; d.AutoRollback = AutoRollback; d.Signals = Signals; d.Devices = new Devices();
                d.Scan = delegate { if (OnScan != null) OnScan(); return Scan; };
                d.Installer = Installer;
                d.Options = delegate (DeviceInfo dev) { return new InstallOptions(); };
                d.System = System; d.Registry = Registry; d.Lock = new Lock();
                d.HoldFeedSet = delegate { return true; };
                d.HoldFeed = delegate
                {
                    HoldFeedResult r = new HoldFeedResult();
                    r.Pause = Pause(++Reads);
                    r.Source = Source(Reads);
                    return r;
                };
                if (BiosEnforced) d.BiosInfo = delegate { return new SmartBiosInfo { HasPolicy = true, Enforce = true, Changes = 2, Signature = "a" }; };
                d.BiosEnforce = delegate { BiosWrites++; return null; };
                d.StatusDrop = delegate (FleetReport r) { Report = r; };
                SmartAgent.RunCycle(d);
            }
        }

        static HoldPause From(int n, int read) { return read >= n ? Pause("Wi-Fi driver breaks docking") : null; }

        public static void TestAgentInstallsNothingWhilePaused()
        {
            foreach (ISmartPlanner planner in new ISmartPlanner[] { new SmartPlannerAdapter(), new Eager() })
            {
                Rig r = new Rig();
                r.Planner = planner;
                r.Pause = delegate (int n) { return From(1, n); };
                r.Scan.Findings.Add(Finding("A", UpdateKind.Driver, false));
                r.Run();
                T.Equal(0, r.Installer.Runs, "nothing installed (" + planner.GetType().Name + ")");
                T.Equal(1, r.Reads, "no second read is needed");
                T.Equal(WaitReason.Paused, r.Store.Status.Items[0].Reason, "the status says paused");
                T.Check(r.Store.Status.Summary.StartsWith("Paused by your administrator: Wi-Fi driver breaks docking.", StringComparison.Ordinal), "summary");
                T.Check(r.Report.Paused == true && r.Report.HoldFeed == true, "the report says paused");
                T.Equal(1, r.Store.Status.Waiting, "it waits");
            }
        }

        public static void TestSecondReadBeforeTheFirstInstall()
        {
            Rig r = new Rig();
            r.Pause = delegate (int n) { return From(2, n); };
            r.Scan.Findings.Add(Finding("A", UpdateKind.Driver, false));
            r.Run();
            T.Equal(2, r.Reads, "read once more");
            T.Equal(0, r.Installer.Runs, "nothing starts under the pause");
            T.Equal(WaitReason.Paused, r.Store.Status.Items[0].Reason, "status");
            T.Check(SmartStatusExtra.Paused(r.Store.Status) && r.Report.Paused == true, "marked");

            r = new Rig();
            r.Scan.Findings.Add(Finding("A", UpdateKind.Driver, false));
            r.Scan.Findings.Add(Finding("B", UpdateKind.Driver, false));
            r.Run();
            T.Equal(1, r.Installer.Runs, "installs without a pause");
            T.Equal(3, r.Reads, "once before the installs, once after them");
            T.Check(r.Report.Paused == false, "not paused");

            // The network goes away between the reads: the run goes on.
            r = new Rig();
            r.Pause = delegate (int n) { if (n > 1) throw new IOException("gone"); return null; };
            r.Scan.Findings.Add(Finding("A", UpdateKind.Driver, false));
            r.Run();
            T.Equal(1, r.Installer.Runs, "a failed read does not fail the run");
            T.Check(r.Store.Status.LastError == null, "no error");
        }

        public static void TestPauseSetDuringTheInstallsHoldsTheRestart()
        {
            Rig r = new Rig();
            r.Signals.SignedIn = false;
            r.Pause = delegate (int n) { return From(3, n); };
            r.Scan.Findings.Add(Finding("A", UpdateKind.Driver, true));
            r.Settings.RestartDay = Now.DayOfWeek;
            r.Run();
            T.Equal(1, r.Installer.Runs, "installed before the pause");
            T.Equal(0, r.System.Restarts.Count, "but no restart");
            T.Check(r.Store.State.RestartPendingSince.HasValue, "it waits");
        }

        public static void TestAgentStopsItsCountdown()
        {
            Rig r = new Rig();
            r.Waiting(Now.AddHours(-1));
            r.Store.State.LastCountdownAt = Now.AddMinutes(-5);
            r.Store.Status = new SmartStatus { CountdownStarted = true, CountdownEnds = Now.AddMinutes(10), WrittenAt = Now.AddMinutes(-5) };
            r.Store.Tonight = new TonightRequest { At = Now.AddHours(4), ChoiceWrittenAt = Now.AddHours(-1) };
            r.Pause = delegate (int n) { return From(1, n); };
            r.Run();
            T.Equal(1, r.System.Cancels, "the countdown is stopped");
            T.Check(!r.Store.Status.CountdownStarted && r.Store.State.LastCountdownAt == null, "and forgotten");
            T.Check(r.Store.Tonight == null && r.System.TonightRemoved == 1, "tonight is removed");
            T.Equal(0, r.System.Restarts.Count, "no restart");
        }

        public static void TestAgentDeadlineDuringAndAfterAPause()
        {
            Rig r = new Rig();
            r.Planner = new Eager();
            r.Waiting(Now.AddHours(-1));
            r.Pause = delegate (int n) { return From(1, n); };
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no forced restart while paused");
            T.Equal(Now.AddHours(r.Settings.RestartDeadlineHours), r.Store.State.RestartDeadline, "the deadline moves");
            T.Check(!r.Store.Status.RestartDeadline.HasValue && r.Store.Status.Notice == NoticeLevel.RestartNeeded && r.Store.Status.NoticeText == PauseMerge.RestartText, "no date is shown");
            T.Equal("", r.Registry.Values["RestartDeadline"], "nor in the registry");
            T.Check(r.Report.Deadline == null && r.Report.RestartPending, "nor in the report");

            // The PC slept through the rest of the pause: the deadline of the last paused run has passed too.
            r.Store.State.RestartDeadline = Now.AddDays(-2);
            r.Pause = delegate { return null; };
            r.Planner = new SmartPlannerAdapter();
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "no restart at once when the pause ends");
            T.Equal(Now.AddHours(r.Settings.RestartDeadlineHours), r.Store.State.RestartDeadline, "a new deadline");
            T.Check(r.Store.Status.Notice == NoticeLevel.RestartNeeded && r.Store.Status.RestartDeadline.HasValue, "and the notice again");

            // Later the normal countdown comes.
            r.Store.State.RestartDeadline = Now.AddMinutes(-1);
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "then the deadline counts again");
        }

        public static void TestAgentRestartNowAndBios()
        {
            Rig r = new Rig();
            r.Waiting(Now.AddDays(1));
            r.BiosEnforced = true;
            r.Signals.C.Add(Choice("now", Now.AddMinutes(-1)));
            r.Pause = delegate (int n) { return From(1, n); };
            r.Run();
            T.Equal(1, r.System.Restarts.Count, "the user's Restart now");
            T.Equal(0, r.BiosWrites, "nothing is written before it while paused");

            r = new Rig();
            r.Signals.SignedIn = false;
            r.BiosEnforced = true;
            r.Settings.RestartDay = Now.DayOfWeek;
            r.Pause = delegate (int n) { return From(1, n); };
            r.Run();
            T.Check(!r.Store.State.RestartPendingSince.HasValue && r.System.Restarts.Count == 0, "BIOS settings ask for no restart while paused");
        }

        public static void TestFailedRunKeepsThePause()
        {
            Rig r = new Rig();
            r.Waiting(Now.AddHours(-1));
            r.Pause = delegate (int n) { return From(1, n); };
            r.Scan.Error = "no catalog";
            r.Run();
            T.Check(SmartStatusExtra.Paused(r.Store.Status) && r.Report.Paused == true, "a failed scan still says paused");
            T.Equal(0, r.System.Restarts.Count, "no restart");
            r.Scan = null;
            r.Run();
            T.Check(SmartStatusExtra.Paused(r.Store.Status), "a broken run too");
        }

        // ---------- status, notices and reports ----------

        public static void TestStatusFileAndNotices()
        {
            SmartStatus s = new SmartStatus();
            s.WrittenAt = Now;
            s.Enabled = true;
            s.Notice = NoticeLevel.RestartNeeded;
            s.Items.Add(new PlannedUpdate { Reason = WaitReason.Paused, Action = SmartAction.Wait });
            SmartStatusExtra.SetPause(s, true, "Paused by your administrator.", NowUtc.AddDays(1));
            SmartStatus back = SmartJson.ReadStatus(SmartJson.WriteStatus(s));
            T.Check(SmartStatusExtra.Paused(back) && SmartStatusExtra.PauseText(back) == "Paused by your administrator.", "read back");
            T.Equal(NowUtc.AddDays(1), SmartStatusExtra.PauseUntil(back), "until");
            T.Equal(WaitReason.Paused, back.Items[0].Reason, "reason");
            T.Equal("Paused", SmartPageText.ReasonLabel(WaitReason.Paused), "label");
            T.Check(SmartPageText.Groups(back)[0].Key == WaitReason.Paused, "grouped");

            NoticeModel m = SmartNoticeRules.TrayOffer(back, On(), Now);
            T.Check(m != null && m.TonightLabel == null, "Tonight is not offered while paused");

            string none = PausedHere.Message(new HoldFeedResult { Source = "none" }, Ring.Broad, back, NowUtc);
            T.Check(none != null && none.StartsWith("Paused by your administrator.", StringComparison.Ordinal), "the page falls back to the last run");
            HoldFeedResult feed = new HoldFeedResult { Source = "fresh", Pause = Pause("Wi-Fi", Ring.Broad) };
            T.Check(PausedHere.Message(feed, Ring.Broad, null, NowUtc).StartsWith("Paused by your administrator: Wi-Fi.", StringComparison.Ordinal), "from the feed");
            T.Check(PausedHere.Message(feed, Ring.Pilot, back, NowUtc) == null, "another ring, and the feed counts over the old status");
        }

        static FleetReport Pc(string name, string ring, bool? holdFeed, bool? paused, DateTime written)
        {
            FleetReport r = new FleetReport { Device = name, Ring = ring, On = true, Mode = "On", HoldFeed = holdFeed, Paused = paused, Written = written };
            if (paused == true) r.PausedSince = NowUtc.AddHours(-2);
            return r;
        }

        public static void TestReportFieldsAndReach()
        {
            FleetReport r = Pc("PC-0001", "Broad", true, true, NowUtc);
            string error;
            FleetReport back = FleetReport.Parse(r.ToJson(), out error);
            T.Check(back != null && back.Paused == true && back.HoldFeed == true, "round trip " + error);
            back = FleetReport.Parse(Pc("PC-0001", "Broad", null, null, NowUtc).ToJson(), out error);
            T.Check(back.Paused == null && back.HoldFeed == null, "an older report");
            T.Check(FleetReport.Parse("{\"schema\":1,\"device\":\"A\",\"written\":\"2026-12-16T09:00:00Z\",\"paused\":\"yes\"}", out error) == null, "strict");

            HoldPause p = Pause("x", Ring.Early, Ring.Broad);
            PauseReach reach = CentralPause.Reach(new FleetReport[]
            {
                Pc("A", "Broad", true, true, NowUtc), Pc("B", "Early", true, false, NowUtc), new FleetReport { Device = "C", Ring = "Broad", On = true, Mode = "On", HoldFeed = true, Paused = true, Written = NowUtc, PausedSince = p.Since.AddHours(-1) },
                Pc("D", "Broad", false, false, NowUtc), Pc("E", "Broad", null, null, NowUtc), Pc("F", "Pilot", true, false, NowUtc),
                new FleetReport { Device = "G", Ring = "Broad", On = false, HoldFeed = false, Written = NowUtc }
            }, p);
            T.Check(reach.Targets == 3 && reach.Confirmed == 1 && reach.NoHoldFeed == 1 && reach.OldVersion == 1, "reach");
            string text = CentralPause.ReachText(reach);
            T.Check(text.Contains("1 of 3 PCs has confirmed") && text.Contains("1 PC does not read the hold list"), text);
            T.Check(CentralPause.Sentence(p, Now).StartsWith("Updates are paused for the Early and Broad rings since", StringComparison.Ordinal), "sentence");
        }

        // ---------- the command line ----------

        public static void TestCommandLine()
        {
            MemoryCentralStore store = StoreWith(Feed(null));
            CentralCli.Deps d = new CentralCli.Deps();
            d.Store = delegate { return Path.GetTempPath(); };
            d.Open = delegate { return store; };
            List<string> said = new List<string>();
            Func<bool> was = CentralActions.ReadOnlyPolicy;
            try
            {
                CentralActions.ReadOnlyPolicy = delegate { return false; };
                string until = DateTime.Now.AddDays(2).ToString("yyyy-MM-ddTHH:mm", System.Globalization.CultureInfo.InvariantCulture);
                int code = CentralCli.Run(new string[] { "/central", "/pause", "/reason", "Wi-Fi driver", "/until", until, "/ring", "broad", "/ring", "Early" }, d, said.Add);
                T.Equal(PatchCli.ExitOk, code, string.Join(" ", said.ToArray()));
                HoldFeed f = InStore(store);
                T.Check(f.Pause != null && f.Pause.Reason == "Wi-Fi driver" && f.Pause.Until.HasValue && !f.Pause.Covers(Ring.Pilot), "paused");
                T.Equal(1, f.Holds.Count, "holds stay");

                CentralActions.ReadOnlyPolicy = delegate { return true; };
                T.Equal(PatchCli.ExitFailed, CentralCli.Run(new string[] { "/central", "/resume" }, d, said.Add), "read only refuses resume");
                T.Equal(PatchCli.ExitFailed, CentralCli.Run(new string[] { "/central", "/pause" }, d, said.Add), "read only refuses pause");
                T.Check(InStore(store).Pause != null, "unchanged");
                CentralActions.ReadOnlyPolicy = delegate { return false; };
                T.Equal(PatchCli.ExitOk, CentralCli.Run(new string[] { "/central", "/resume" }, d, said.Add), "resume");
                T.Check(InStore(store).Pause == null && InStore(store).Holds.Count == 1, "resumed, holds stay");

                foreach (string[] bad in new string[][]
                {
                    new string[] { "/central", "/pause", "/until", "2020-01-01T00:00" }, new string[] { "/central", "/pause", "/until", "soon" },
                    new string[] { "/central", "/pause", "/ring", "2" }, new string[] { "/central", "/pause", "/reason" },
                    new string[] { "/central", "/resume", "/ring", "Broad" }, new string[] { "/central", "/pause", "/frob", "x" }
                })
                    T.Equal(PatchCli.ExitFailed, CentralCli.Run(bad, d, said.Add), string.Join(" ", bad));
                T.Check(InStore(store).Pause == null, "nothing written");
                T.Check(PatchCli.Usage().Contains("/central /pause"), "usage");
            }
            finally { CentralActions.ReadOnlyPolicy = was; }
        }

        // ---------- the Central page ----------

        public static void TestCentralPage()
        {
            if (Environment.OSVersion.Platform == PlatformID.Unix && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            bool? was = DemoMode.Force;
            Func<bool> wasReadOnly = CentralActions.ReadOnlyPolicy;
            DemoMode.Force = true;
            try
            {
                CentralActions.ReadOnlyPolicy = delegate { return false; };
                using (CentralPage p = new CentralPage())
                {
                    p.Activate(null, null);
                    T.Check(p.StorePause == null && p.PauseBarText == null && p.CanPause, "the demo has no pause");
                    int holds = p.Holds.Base.Holds.Count;
                    p.AskPause = delegate { return new PauseRequest { Reason = "Dock firmware" }; };
                    p.PauseUpdates();
                    T.Check(p.StorePause != null && p.PauseBarText.Contains("Dock firmware") && p.PauseBarText.Contains("PC"), "bar: " + p.PauseBarText);
                    T.Equal(holds, InStore(p.Store).Holds.Count, "holds stay");
                    p.Ask = delegate { return 1; };
                    p.ResumeUpdates();
                    T.Check(p.StorePause != null, "cancelled");
                    p.Ask = delegate { return 0; };
                    p.ResumeUpdates();
                    T.Check(p.StorePause == null && p.PauseBarText == null && InStore(p.Store).Pause == null, "resumed");

                    CentralActions.ReadOnlyPolicy = delegate { return true; };
                    p.ReadNow();
                    T.Check(!p.CanPause, "read only offers no pause");
                    p.PauseUpdates();
                    T.Check(InStore(p.Store).Pause == null, "and writes none");
                }
            }
            finally { DemoMode.Force = was; CentralActions.ReadOnlyPolicy = wasReadOnly; }
        }
    }
}
