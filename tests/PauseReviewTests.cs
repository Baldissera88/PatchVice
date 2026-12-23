namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    // 1.6 review: the pause in a long run, a full list, two administrators and a list that cannot be read.
    public static partial class PauseTests
    {
        static Rig Three()
        {
            Rig r = new Rig();
            foreach (string id in new string[] { "A", "B", "C" }) r.Scan.Findings.Add(Finding(id, UpdateKind.Driver, false));
            return r;
        }

        public static void TestAPauseStopsARunningList()
        {
            Rig r = Three();
            r.Pause = delegate (int n) { return From(3, n); };
            r.Installer.OnInstall = delegate { r.System.Later += TimeSpan.FromMinutes(3); };
            r.Run();
            T.Equal(1, r.Installer.Installed.Count, "only the install that was already going on");
            T.Equal(3, r.Reads, "start, first install, second install");
            T.Check(SmartStatusExtra.Paused(r.Store.Status) && r.Report.Paused == true && r.Report.PausedSince.HasValue, "marked");
            T.Equal(2, r.Store.Status.Waiting, "the rest waits");
            foreach (PlannedUpdate p in r.Store.Status.Items) T.Equal(WaitReason.Paused, p.Reason, "paused, not failed: " + p.Text);
            T.Equal(0, r.Store.State.Failures.Count, "no failure");

            r = Three();
            r.Installer.OnInstall = delegate { r.System.Later += TimeSpan.FromSeconds(30); };
            r.Run();
            T.Equal(3, r.Installer.Installed.Count, "no pause");
            T.Equal(3, r.Reads, "quick installs do not read again");
        }

        public static void TestAFailedReadIsNotRepeatedBeforeEveryInstall()
        {
            Rig r = Three();
            r.Source = delegate (int n) { return n == 1 ? "fresh" : "cache"; };
            r.Installer.OnInstall = delegate { r.System.Later += TimeSpan.FromMinutes(3); };
            r.Run();
            T.Equal(3, r.Installer.Installed.Count, "a failed read does not stop the run");
            T.Equal(2, r.Reads, "start and first install; then ten minutes of rest");

            r = Three();
            r.Source = delegate (int n) { return n == 1 ? "fresh" : "cache"; };
            r.Pause = delegate (int n) { return From(3, n); };
            r.Installer.OnInstall = delegate { r.System.Later += TimeSpan.FromMinutes(10); };
            r.Run();
            T.Equal(1, r.Installer.Installed.Count, "after ten minutes it looks again");
        }

        public static void TestALongScanLooksAgainBeforeARestart()
        {
            foreach (bool paused in new bool[] { false, true })
            {
                Rig r = new Rig();
                r.Signals.SignedIn = false;
                r.Settings.RestartDay = Now.DayOfWeek;
                r.Waiting(Now.AddDays(1));
                r.OnScan = delegate { r.System.Later = TimeSpan.FromMinutes(6); };
                r.Pause = delegate (int n) { return paused ? From(2, n) : null; };
                r.Run();
                T.Equal(2, r.Reads, "read again after the scan");
                T.Equal(paused ? 0 : 1, r.System.Restarts.Count, paused ? "no restart under the pause" : "the restart window works without one");
            }
        }

        public static void TestTheEndOfAPauseIsNotForgottenByABrokenRun()
        {
            Rig r = new Rig();
            r.Waiting(Now.AddHours(-1));
            r.Pause = delegate (int n) { return n == 1 ? Pause("x") : null; };
            r.Run();
            r.Store.State.RestartDeadline = Now.AddHours(-1);
            r.Signals.Break = true;
            r.Run();
            T.Check(SmartStatusExtra.Paused(r.Store.Status), "the first run after the pause broke");
            r.Signals.Break = false;
            r.Run();
            T.Equal(0, r.System.Restarts.Count, "the next one still sets a new deadline first");
            T.Check(!SmartStatusExtra.Paused(r.Store.Status), "and says that the pause is over");
        }

        public static void TestTheRealInstallerStopsBetweenAndAfterADownload()
        {
            using (InstallerTests.Rig r = new InstallerTests.Rig())
            {
                UpdateFinding a = TestKit.Update(r.Fetcher, "A1", UpdateKind.Driver, "a"), b = TestKit.Update(r.Fetcher, "B1", UpdateKind.Driver, "b"), c = TestKit.Update(r.Fetcher, "C1", UpdateKind.Driver, "c");
                int asked = 0;
                // Asked for A before it and after its download, for B before it: the pause comes while B is downloaded.
                r.Options.StopBefore = delegate { return ++asked >= 4 ? "Not run: paused." : null; };
                List<InstallOutcome> o = r.Run(a, b, c);
                T.Equal(1, r.Runner.Calls.Count, "one installer ran");
                T.Equal(InstallResult.Success, o[0].Result, "the first is in");
                T.Check(o[1].Result == InstallResult.Skipped && o[2].Result == InstallResult.Skipped && o[2].Message == "Not run: paused.", "the rest is skipped");
                T.Equal(1, r.History.Read(10).Count, "a skipped update is no failure in the history");
                r.Options.StopBefore = delegate { throw new IOException("x"); };
                T.Equal(InstallResult.Success, r.Run(c)[0].Result, "a question that breaks stops nothing");
            }
        }

        public static void TestRollbackWhilePausedNeverRestarts()
        {
            Rig r = new Rig();
            r.Signals.SignedIn = false;
            r.Settings.RestartDay = Now.DayOfWeek;
            r.Pause = delegate (int n) { return From(1, n); };
            r.Store.State.AwaitingCheck.Add(new TouchedUpdate { Vendor = Vendor.Dell, Id = "A", InstalledAt = Now.AddHours(-2) });
            int asked = 0;
            r.AutoRollback = delegate (HealthFinding h, SmartState s) { asked++; return new RollbackOutcome { Success = true, RestartNeeded = true, Message = "back" }; };
            r.Run();
            T.Equal(0, asked, "nothing is rolled back without a finding");
            r.Store.State.AwaitingCheck.Add(new TouchedUpdate { Vendor = Vendor.Dell, Id = "A", InstalledAt = Now.AddHours(-2) });
            r.Health.Found.Add(new HealthFinding { Text = "A device stopped.", Update = new TouchedUpdate { Vendor = Vendor.Dell, Id = "A" } });
            r.Run();
            T.Equal(1, asked, "a driver that failed its check goes back, also while paused");
            T.Equal(0, r.System.Restarts.Count, "no restart");
            T.Equal(0, r.Installer.Runs, "no install");
        }

        // ---------- the list ----------

        static HoldFeed Many(int holds, int reason)
        {
            HoldFeed f = new HoldFeed();
            f.Generated = NowUtc;
            for (int i = 0; i < holds; i++) f.Holds.Add(new HoldFeedEntry { Key = "dell:" + new string('k', 60) + i.ToString("0000"), Reason = new string('r', reason) });
            return f;
        }

        public static void TestAPauseNeverDropsHolds()
        {
            // Just under the cap without a pause.
            int n = 1;
            while (Encoding.UTF8.GetByteCount(Many(n + 1, 150).ToJson()) <= HoldFeed.MaxBytes && Many(n + 1, 150).ToJson().Contains(new string('r', 150))) n++;
            MemoryCentralStore store = StoreWith(Many(n, 150).ToJson());
            HoldDraft draft = new HoldDraft();
            draft.Load(store);
            T.Equal(n, draft.Base.Holds.Count, "a list near the cap");
            CentralPause.Save(store, draft, Pause(new string('p', 200)), NowUtc);
            T.Check(InStore(store).Pause != null, "paused");
            T.Equal(n, InStore(store).Holds.Count, "every hold is there, with a shorter reason");

            // So full that even empty reasons do not help.
            n = 1;
            while (Ok(Many(n + 1, 0).ToJson()).Holds.Count == n + 1) n++;
            string full = Many(n, 0).ToJson();
            store = StoreWith(full);
            draft.Load(store);
            string error = null;
            try { CentralPause.Save(store, draft, Pause(new string('p', 200)), NowUtc); }
            catch (InvalidOperationException ex) { error = ex.Message; }
            T.Equal(HoldFeed.FullText, error, "refused in words");
            T.Equal(full, store.Read(CentralPart.Control, CentralNames.Holds).Text, "nothing was written");

            List<FleetHoldDecision> all = new List<FleetHoldDecision>();
            foreach (HoldFeedEntry e in Many(n + 5, 0).Holds) all.AddRange(OneHold(e.Key));
            draft.Load(store);
            error = null;
            try { draft.Save(store, all, null, NowUtc); }
            catch (InvalidOperationException ex) { error = ex.Message; }
            T.Equal(HoldFeed.FullText, error, "saving more holds than fit is refused too");

            string dir = TempDir();
            try
            {
                string path = Path.Combine(dir, HoldFeed.FileName);
                File.WriteAllText(path, Feed(Simple));
                string before = File.ReadAllText(path);
                error = null;
                try { HoldFeedFile.Write(path, Many(n, 0)); }
                catch (InvalidOperationException ex) { error = ex.Message; }
                T.Check(error == HoldFeed.FullText && File.ReadAllText(path) == before, "a file with a pause too");
            }
            finally { Directory.Delete(dir, true); }
        }

        public static void TestABrokenListKeepsItsHolds()
        {
            const string text = Head + "\"pause\":{\"since\":\"soon\"},\"holds\":[{\"key\":\"dell:a\",\"reason\":\"x\",\"until\":\"later\"},{\"key\":\"dell:b\",\"reason\":\"y\",\"until\":\"2027-01-01T00:00:00Z\"}]}";
            MemoryCentralStore store = StoreWith(text);
            HoldDraft draft = new HoldDraft();
            draft.Load(store);
            T.Check(draft.Problem != null && !draft.HoldsLost && draft.Base.Holds.Count == 2, "read as far as possible");
            CentralPause.Save(store, draft, Pause("x"), NowUtc);
            HoldFeed f = InStore(store);
            T.Check(f.Holds.Count == 2 && !f.Holds[0].Until.HasValue && f.Holds[1].Until.HasValue, "the pause replaces the list and keeps the holds");
            draft.Load(StoreWith("{\"schema\":1,"));
            T.Check(draft.HoldsLost && draft.ReplaceText.Contains("lost"), "half a file: said that holds are lost");
            draft.Load(StoreWith(Head + "\"holds\":[{\"key\":\"dell:a\"},{\"key\":\"\"}]}"));
            T.Check(draft.HoldsLost && draft.Base.Holds.Count == 1, "one that cannot be read");
        }

        public static void TestCommandsDoNotTouchAPauseTheyHaveNotSeen()
        {
            Func<bool> was = CentralActions.ReadOnlyPolicy;
            CentralActions.ReadOnlyPolicy = delegate { return false; };
            try
            {
                foreach (string verb in new string[] { "/resume", "/pause" })
                {
                    MemoryCentralStore store = StoreWith(Feed(Simple));
                    CentralCli.Deps d = new CentralCli.Deps();
                    d.Store = delegate { return Path.GetTempPath(); };
                    d.Open = delegate { return store; };
                    StringBuilder said = new StringBuilder();
                    Action<string> say = delegate (string s) { said.AppendLine(s); };
                    // Somebody saves right before the write of the command: first only holds, then a new pause.
                    bool once = false;
                    store.DenyWrite = delegate
                    {
                        if (!once) { once = true; store.Put(CentralPart.Control, CentralNames.Holds, Feed(Simple).Replace("dell:held", "dell:newer")); }
                        return false;
                    };
                    T.Equal(PatchCli.ExitOk, CentralCli.Run(new string[] { "/central", verb }, d, say), verb + " over new holds: " + said);
                    T.Equal("dell:newer", InStore(store).Holds[0].Key, "the holds of the other person stay");
                    T.Equal(verb == "/pause", InStore(store).Pause != null, "and the command did its work");
                    if (verb == "/pause") T.Check(said.ToString().Contains("This replaces the pause that was set. Before: "), "it says what it replaced");

                    store.DenyWrite = null;
                    store.Put(CentralPart.Control, CentralNames.Holds, Feed(Simple));
                    once = false;
                    store.DenyWrite = delegate
                    {
                        if (!once) { once = true; store.Put(CentralPart.Control, CentralNames.Holds, Feed(Simple.Replace("anna", "sam"))); }
                        return false;
                    };
                    T.Equal(PatchCli.ExitFailed, CentralCli.Run(new string[] { "/central", verb }, d, say), verb + " over a new pause");
                    T.Equal("sam@contoso.example", InStore(store).Pause.By, "the pause of the other person stays");
                    T.Check(said.ToString().Contains("somebody else changed the pause"), "and it is said");
                }
            }
            finally { CentralActions.ReadOnlyPolicy = was; }
        }

        // ---------- what Central says ----------

        public static void TestOnlyThisPauseIsConfirmed()
        {
            HoldPause old = Pause("old"), now = CentralPause.Make(null, "new", "anna@contoso.example", null, NowUtc.AddHours(-1));
            Rig r = new Rig();
            r.Pause = delegate { return old; };
            r.Run();
            string error;
            FleetReport back = FleetReport.Parse(r.Report.ToJson(), out error);
            T.Equal(old.Since, back.PausedSince, "the report names the pause " + error);
            // The PC cannot read the list since: it writes a newer report about the older pause from its copy.
            T.Check(back.Written > now.Since, "written after the new pause was set");
            T.Equal(0, CentralPause.Reach(new FleetReport[] { back }, now).Confirmed, "not a confirmation of the new pause");
            T.Equal(1, CentralPause.Reach(new FleetReport[] { back }, old).Confirmed, "but of the old one");
            back.Written = old.Since.AddDays(-1);
            T.Equal(1, CentralPause.Reach(new FleetReport[] { back }, old).Confirmed, "whatever the clock of the PC says");
            SmartStatus s = SmartJson.ReadStatus(SmartJson.WriteStatus(r.Store.Status));
            T.Equal(old.Since, SmartStatusExtra.PauseSince(s), "kept in the status, for a run that breaks");
        }

        public static void TestABrokenListIsNotShownAsAPauseThatReaches()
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
                    ((MemoryCentralStore)p.Store).Put(CentralPart.Control, CentralNames.Holds, Feed("{\"since\":\"2026-12-16T08:00:00Z\",\"newer\":1}"));
                    p.ReadNow();
                    T.Check(p.PauseBarText != null && p.PauseBarText.Contains("PCs do not read it") && !p.PauseBarText.Contains("confirmed"), "bar: " + p.PauseBarText);
                }
            }
            finally { DemoMode.Force = was; CentralActions.ReadOnlyPolicy = wasReadOnly; }
        }
    }
}
