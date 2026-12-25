namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;

    // The pieces the agent leans on, as interfaces, so a cycle can be tested with fakes.
    public interface ISmartPlanner
    {
        SmartPlan Plan(List<UpdateFinding> findings, SmartSettings settings, SmartState state, SmartSignals signals, DeviceInfo device);
    }

    public interface ISmartStore
    {
        SmartState Load();
        void Save(SmartState state);
        SmartStatus LoadStatus();
        void SaveStatus(SmartStatus status);
        TonightRequest LoadTonight();
        // null deletes it.
        void SaveTonight(TonightRequest t);
    }

    public interface ISmartHealth
    {
        List<HealthFinding> Compare(List<ProblemDevice> before, List<ProblemDevice> after, List<TouchedUpdate> touched, DateTime now);
        List<string> HoldKeysFor(List<HealthFinding> findings);
        bool NeedsRestart(CatalogUpdate u);
    }

    // What the agent does to the PC besides installing.
    public interface ISmartSystem
    {
        DateTime Now { get; }
        // Asks Windows to restart in "seconds" with a comment on the screen. Returns null when it worked, else a sentence.
        string StartRestart(int seconds, string comment);
        // Removes HKLM\SOFTWARE\PatchVice\RebootPending.
        void ClearRebootMarker();
        void AddHistory(string title, string message);
        // shutdown.exe /a: stops the countdown PatchVice started. Returns null when it is stopped (or none was running), else a sentence.
        string CancelRestart();
        // The one-shot task for "restart tonight". Returns null or a sentence.
        string ScheduleTonight(DateTime at);
        void RemoveTonight();
    }

    // One cycle at a time on the PC.
    public interface ISmartLock
    {
        bool TryEnter();
        void Release();
    }

    public sealed class SmartAgentDeps
    {
        // 1.6.2: why the run waits because Windows is being set up (WindowsSetup.ReasonHere), or null. Null function: not looked at.
        public Func<string> WindowsSetup;
        public Func<SmartSettings> Settings;
        public ISmartStore Store;
        public ISmartPlanner Planner;
        public ISmartHealth Health;
        public ISmartSignalsSource Signals;
        public ISmartDevices Devices;
        // Reads the PC and the catalog; the answer holds the device and the findings (policy applied).
        public Func<ScanResult> Scan;
        public IInstallRunner Installer;
        public Func<DeviceInfo, InstallOptions> Options;
        public ISmartSystem System;
        public ISmartRegistry Registry;
        public ISmartLock Lock;
        // Policy ReadOnly: nothing is installed.
        public Func<bool> ReadOnly;
        // The planner's window test (SmartPlanner.InWindow); null uses the simple one.
        public Func<DateTime, SmartSettings, SmartState, bool> InWindow;
        // Other tools that also install updates on this PC; read once per run. Null: none looked for.
        public Func<List<UpdateSourceConflict>> Conflicts;
        // 1.2 restart safety. All optional: null means "not known" (the rules then use the defaults).
        // The user's active hours (Windows Update). Null: 8:00-17:00.
        public Func<ActiveHours> ActiveHours;
        // Vendor installer restarts that were stopped in the last 30 days (from the history). Null: 0.
        public Func<DateTime, int> BlockedRestarts;
        // True while a restart that a user asked for ("Restart now") is on its way, so the watch leaves it alone.
        public Func<bool> UserAskedRestart;
        // Makes the watch that stops a vendor installer's own restart: (is a restart asked for, what to do when one was stopped).
        public Func<Func<bool>, Action<string>, RestartWatch> NewWatch;
        // Where the one postpone of each pending restart is kept. Null: kept in memory for this run only.
        public ISmartPostpone Postpone;
        // Asked right before a package that restarts the PC by itself runs: true only when nobody is signed in now. Null: the
        // signals of the start of the run decide.
        public Func<bool> NobodySignedInNow;
        public Action<string> Log;
        // 1.3, all optional (null: not used).
        // The advisories of a scan (AdvisoryService.Build); must not fail the run.
        public Func<ScanResult, AdvisoryMap> Advisories;
        // Policy SecurityFixesSkipWait and SecuritySkipWaitCvss.
        public Func<bool> SecurityFixesSkipWait;
        public Func<double> SecuritySkipWaitCvss;
        // The BIOS settings against the policy; null result: nothing configured or no interface.
        public Func<DeviceInfo, SmartBiosInfo> BiosInfo;
        // Right before a restart PatchVice makes: writes BIOS settings when the policy enforces them. Returns the outcome text or null.
        public Func<DeviceInfo, Action<string>, string> BiosEnforce;
        // 1.4 (A, Secure Boot certificates): the state of the 2023 certificates (null result: the check is off), and, right before a restart
        // PatchVice makes, the optional start of their update (policy SecureBootCertUpdate; returns a log line or null).
        public Func<DeviceInfo, SmartSecureBootInfo> SecureBootInfo;
        public Func<DeviceInfo, Action<string>, string> SecureBootStart;
        // Policy AutoRollback: rolls back the driver behind a new health finding, with the hold added to the state. Null result: nothing done.
        public Func<HealthFinding, SmartState, RollbackOutcome> AutoRollback;
        // Enforced BIOS settings may ask for a restart of their own (signature of the changes): false when the same changes already
        // asked SmartBiosAsks.MaxAsks times and did not take. Null: always (tests of 1.3.0).
        public Func<string, bool> BiosMayAskRestart;
        // 1.6 (P): whether the policy HoldFeed is set, for the report. Null: not set.
        public Func<bool> HoldFeedSet;
        // 1.4 (B, fleet hold): the hold feed, read at the start of a run (HoldFeedClient). Null: not used. The feed only adds holds.
        // 1.6 (P): read once more before the first install, and before a later one when the last read is old, so nothing starts under a pause that could have been read.
        public Func<HoldFeedResult> HoldFeed;
        // 1.5 (A): the approval list, read once per run when approve first applies to this PC (ApprovalFeedClient). Null while approval
        // is required: nothing that needs approval installs.
        public Func<ApprovalFeedResult> ApprovalFeed;
        // 1.5 (B1): takes the fleet report at the end of every run, also in Report only (StatusDropWriter). Null: no report is made.
        public Action<FleetReport> StatusDrop;
        // 1.5 (B1): the history of this PC, for the installs and failures in the report.
        public Func<List<HistoryEntry>> RecentHistory;
    }

    public static class SmartAgent
    {
        public const int ExitOk = 0;
        public const int ExitError = 2;
        public const int ExitRestartPending = 3010;

        static void Log(SmartAgentDeps d, string text)
        {
            if (d.Log != null) { try { d.Log(text); } catch (Exception) { } }
        }

        // One run of Smart updates. Returns 0, 3010 (a restart is pending) or 2 (the scan failed or the run broke).
        public static int RunCycle(SmartAgentDeps d)
        {
            // 1.6.2: before anything else, so not even the feeds are read next to the Enrollment Status Page.
            string setup = null;
            try { if (d.WindowsSetup != null) setup = d.WindowsSetup(); }
            catch (Exception) { }
            if (setup != null)
            {
                Log(d, "Smart updates wait: " + setup + ". Nothing is installed and the PC is not restarted.");
                return ExitOk;
            }
            if (!d.Lock.TryEnter())
            {
                Log(d, "Another Smart updates run is going on this PC. Nothing to do.");
                return ExitOk;
            }
            RunNote seen = new RunNote(); // 1.5 (B1)
            try { return Cycle(d, seen); }
            catch (Exception ex)
            {
                Log(d, "Smart updates stopped: " + ex.Message);
                try
                {
                    SmartStatus s = new SmartStatus();
                    s.WrittenAt = d.System.Now;
                    s.LastError = ex.Message;
                    s.Summary = "Smart updates stopped with an error.";
                    // 1.5 (B1)
                    if (seen.Settings != null) { s.Enabled = seen.Settings.Enabled && seen.Settings.Mode != SmartMode.Off; s.Mode = seen.Settings.Mode; s.Ring = seen.Settings.Ring; } // 1.5 review: as the settings say
                    MarkPause(s, seen.Pause); SmartStatusExtra.SetHoldFeed(s, seen.HoldFeedSet); // 1.6 (P)
                    // 1.6 (P): a run that broke must not forget that the one before was paused.
                    if (seen.Pause == null && SmartStatusExtra.Paused(seen.Previous)) SmartStatusExtra.SetPause(s, true, SmartStatusExtra.PauseText(seen.Previous), SmartStatusExtra.PauseUntil(seen.Previous), SmartStatusExtra.PauseSince(seen.Previous));
                    seen.Status = s;
                    d.Store.SaveStatus(s);
                }
                catch (Exception) { }
                return ExitError;
            }
            finally
            {
                Report(d, seen); // 1.5 (B1)
                d.Lock.Release();
            }
        }

        // 1.5 (B1): what the run saw, for the fleet report.
        sealed class RunNote
        {
            public SmartSettings Settings;
            public SmartState State;
            public SmartStatus Status;
            public DeviceInfo Device;
            // 1.6 (P): the pause in force for this PC, the policy HoldFeed, and the status of the run before.
            public HoldPause Pause;
            public bool HoldFeedSet;
            public SmartStatus Previous;
        }

        // 1.6 (P)
        static void MarkPause(SmartStatus s, HoldPause pause)
        {
            SmartStatusExtra.SetPause(s, pause != null, pause == null ? null : PauseMerge.Text(pause), pause == null ? null : pause.Until, pause == null ? null : (DateTime?)pause.Since);
        }

        // While paused there is no deadline, and one that passed during a pause does not restart the PC at once: the deadline is
        // set as far ahead as after an install, so the notices and the countdown come again.
        static void PushDeadline(SmartState state, SmartSettings settings, DateTime now)
        {
            if (!state.RestartPendingSince.HasValue) return;
            DateTime fresh = now.AddHours(Math.Max(1, settings.RestartDeadlineHours));
            if (!state.RestartDeadline.HasValue || state.RestartDeadline.Value < fresh) state.RestartDeadline = fresh;
        }

        // Stops a countdown of PatchVice. One that was stopped does not start the gap between automatic restarts.
        static void StopForPause(SmartAgentDeps d, SmartState state, SmartStatus previous, SmartSettings settings, DateTime now)
        {
            bool running = previous != null && previous.CountdownStarted;
            CancelCountdown(d, previous, now, "updates are paused");
            if (running && !previous.CountdownStarted) state.LastCountdownAt = null;
            PushDeadline(state, settings, now);
        }

        // Reads the feed again in the middle of a run. It can only add a pause; a read that fails changes nothing.
        // 1.6 review: it also knows how old the last read is, so a long run looks again before each install and before a restart.
        sealed class PauseWatch
        {
            public const int AgainMinutes = 2;
            // A read that timed out took up to a minute: it is not repeated before every install.
            public const int AfterFailureMinutes = 10;

            readonly SmartAgentDeps d;
            readonly SmartSettings settings;
            DateTime last;
            bool failed;

            public PauseWatch(SmartAgentDeps d, SmartSettings settings, HoldFeedResult first)
            {
                this.d = d;
                this.settings = settings;
                Note(first);
            }

            void Note(HoldFeedResult r)
            {
                last = d.System.Now;
                failed = r == null || r.Source == "cache" || (r.Source != "fresh" && !string.IsNullOrEmpty(r.Note));
            }

            // A clock that was set back counts as old.
            bool Older(int minutes)
            {
                TimeSpan age = d.System.Now - last;
                return age < TimeSpan.Zero || age >= TimeSpan.FromMinutes(minutes);
            }

            public bool Due { get { return d.HoldFeed != null && Older(failed ? AfterFailureMinutes : AgainMinutes); } }
            // For the moments that always look again: not when the last read has just failed.
            public bool MayRead { get { return d.HoldFeed != null && (!failed || Due); } }
            public HoldPause Current { get { return PauseMerge.For(settings, d.System.Now); } }

            public HoldPause Read()
            {
                if (d.HoldFeed == null) return Current;
                HoldFeedResult r = null;
                try
                {
                    r = d.HoldFeed();
                    if (r != null && r.Pause != null && r.Pause.Covers(settings.Ring)) PauseMerge.Apply(settings, r.Pause);
                }
                catch (Exception ex) { Log(d, "The hold feed was not read again: " + ex.Message); }
                Note(r);
                return Current;
            }
        }

        // 1.5 (B1): best effort. A failure is one line in the log and never changes the result of the run.
        static void Report(SmartAgentDeps d, RunNote seen)
        {
            if (d.StatusDrop == null || seen.Status == null) return;
            try
            {
                List<HistoryEntry> history = null;
                try { if (d.RecentHistory != null) history = d.RecentHistory(); }
                catch (Exception) { history = null; }
                RestartSchedule? schedule = seen.Settings != null ? (RestartSchedule?)seen.Settings.Schedule : null;
                d.StatusDrop(FleetReport.From(seen.Status, seen.State, seen.Device, history, d.System.Now, schedule));
            }
            catch (Exception ex) { Log(d, "The status report could not be made: " + ReportScrub.Line(ReportScrub.Addresses(ex.Message), 200)); }
        }

        static string Key(UpdateFinding f) { return SmartKeys.Of(f.Update); }

        static int Cycle(SmartAgentDeps d, RunNote seen)
        {
            DateTime now = d.System.Now;
            SmartSettings settings = d.Settings();
            SmartState state = d.Store.Load() ?? new SmartState();
            SmartStatus previous = d.Store.LoadStatus();
            seen.Settings = settings; seen.State = state; // 1.5 (B1)
            seen.Previous = previous; // 1.6 (P)
            bool holdFeedSet = false;
            try { holdFeedSet = d.HoldFeedSet != null && d.HoldFeedSet(); }
            catch (Exception) { }
            seen.HoldFeedSet = holdFeedSet;

            if (!settings.Enabled || settings.Mode == SmartMode.Off)
            {
                CancelCountdown(d, previous, now, "Smart updates are turned off");
                SmartStatus off = new SmartStatus();
                off.WrittenAt = now;
                off.Enabled = false;
                off.Mode = SmartMode.Off;
                off.Ring = settings.Ring;
                off.Summary = "Smart updates are off on this PC.";
                SmartStatusExtra.SetHoldFeed(off, holdFeedSet); // 1.6 (P)
                d.Store.SaveStatus(off);
                seen.Status = off; // 1.5 (B1)
                d.Registry.Write(SmartStatusWriter.Values(off, state, now, settings.Schedule));
                Log(d, off.Summary);
                return ExitOk;
            }

            // 1.4 (B, fleet hold): holds from the hold feed, added to the holds of the policy for this run.
            HoldFeedResult feedResult = FleetHoldMerge.ApplyFeed(settings, d.HoldFeed, now, delegate (string t) { Log(d, t); });
            // 1.5 (A): approve first (policies RequireApproval and ApprovalRings).
            string approvalNote = Policy.RequireApprovalNote; // 1.5 review
            if (approvalNote != null) Log(d, approvalNote);
            ApprovalMerge.ApplyFeed(settings, d.ApprovalFeed, Policy.RequireApproval, Policy.ApprovalRings, delegate (string t) { Log(d, t); });
            // 1.6 (P): "Pause everything" from the hold feed.
            PauseMerge.Apply(settings, feedResult == null ? null : feedResult.Pause);
            PauseWatch watch = new PauseWatch(d, settings, feedResult); // 1.6 review
            HoldPause pause = PauseMerge.For(settings, now);
            seen.Pause = pause;
            bool pauseEnded = pause == null && SmartStatusExtra.Paused(previous);
            if (pause != null) { Log(d, PauseMerge.Text(pause)); StopForPause(d, state, previous, settings, now); }
            SmartSignals signals = d.Signals.Read();
            signals.Now = now;
            // Report only: scan, plan and write the status, but install nothing and never restart or start a countdown.
            bool reportOnly = settings.Mode == SmartMode.ReportOnly;
            // The users who are signed in. More than one (or one that Windows cannot name) means a user's "Restart now" and "Tonight"
            // are not honoured, and the notice program says so.
            ISmartSignalsUsers userList = d.Signals as ISmartSignalsUsers;
            List<string> sids = userList != null ? userList.SignedInUsers : null;
            if (sids == null)
            {
                // The list is not known: the users who left a choice file say who is there.
                sids = new List<string>();
                foreach (UserChoice c in d.Signals.Choices ?? new List<UserChoice>())
                    if (c != null && !sids.Contains(c.Sid ?? "")) sids.Add(c.Sid ?? "");
            }
            bool others = SmartStatusExtra.OthersFrom(sids, signals.UserSignedIn);
            // A policy that no longer lets PatchVice restart the PC (Report only, Remind) stops the countdown that is running.
            if (reportOnly) CancelCountdown(d, previous, now, "the policy is now Report only");
            else if (settings.Enforcement == RestartEnforcement.Remind) CancelCountdown(d, previous, now, "the policy is now Remind");

            List<string> rolledBack = HealthStep(d, settings, state, signals, now);
            if (pause != null || pauseEnded) PushDeadline(state, settings, now); // 1.6 (P)

            ScanResult scan = null;
            string scanError = null;
            try { scan = d.Scan(); }
            catch (Exception ex) { scanError = ex.Message; }
            if (scan == null || scan.Error != null || scanError != null)
            {
                string err = scanError ?? (scan == null ? "The scan gave no answer." : scan.Error);
                SmartStatus bad = Basic(settings, now, state, others);
                MarkPause(bad, pause); SmartStatusExtra.SetHoldFeed(bad, holdFeedSet); // 1.6 (P)
                if (pause != null) bad.RestartDeadline = null;
                bad.LastError = "The scan failed: " + err;
                bad.Summary = "Smart updates could not read the update list. Nothing was installed.";
                // LastRun stays: a run that could not scan had no chance to use a restart window, so a window missed this way still
                // counts as missed on the next run (SmartPlanner.InWindow).
                seen.Status = bad; // 1.5 (B1)
                Finish(d, settings, state, bad, now, false);
                Log(d, bad.LastError);
                return ExitError;
            }
            if (!scan.Supported)
            {
                SmartStatus un = Basic(settings, now, state, others);
                MarkPause(un, pause); SmartStatusExtra.SetHoldFeed(un, holdFeedSet); // 1.6 (P)
                if (pause != null) un.RestartDeadline = null;
                un.Summary = scan.UnsupportedReason ?? "This PC has no vendor update catalog.";
                seen.Status = un; seen.Device = scan.Device; // 1.5 (B1)
                Finish(d, settings, state, un, now);
                Log(d, un.Summary);
                return state.RestartPendingSince.HasValue ? ExitRestartPending : ExitOk;
            }

            DeviceInfo device = scan.Device;
            seen.Device = device; // 1.5 (B1)
            List<UpdateFinding> findings = new List<UpdateFinding>();
            foreach (UpdateFinding f in scan.Findings)
                if (f.Update != null && f.State == UpdateState.Available) findings.Add(f);

            AdvisoryMap advisories = BuildAdvisories(d, scan);
            SmartBiosInfo bios = ReadBios(d, device);
            SmartSecurity sec = new SmartSecurity();
            sec.Map = advisories;
            try
            {
                sec.SkipWait = d.SecurityFixesSkipWait != null && d.SecurityFixesSkipWait();
                if (d.SecuritySkipWaitCvss != null) sec.Cvss = d.SecuritySkipWaitCvss();
            }
            catch (Exception) { sec.SkipWait = false; }
            if (bios != null) { sec.BiosChanges = bios.Changes; sec.BiosEnforce = bios.Enforce; }
            SmartSecureBootInfo sbInfo = ReadSecureBoot(d, device); // 1.4 (A)
            sec.SecureBootNeedsBios = sbInfo != null && sbInfo.NeedsBios;

            SmartPlan plan = PlanWith(d, findings, settings, state, signals, device, sec);
            foreach (PlannedUpdate p in plan.Items)
                if (p.Action == SmartAction.InstallNow && SmartSecurityRules.IsSecurityText(p.Text) && p.Finding != null)
                    Log(d, p.Finding.Update.Id + ": " + p.Text);
            Dictionary<string, string> notes = new Dictionary<string, string>();
            int installed = 0;
            string firstFailure = null;
            bool readOnly = d.ReadOnly != null && d.ReadOnly();
            if (reportOnly) ReportBaseline(d, state, scan);

            // What goes in now.
            List<UpdateFinding> toInstall = new List<UpdateFinding>();
            foreach (PlannedUpdate p in plan.Items)
            {
                if (p.Action != SmartAction.InstallNow || p.Finding == null) continue;
                if (reportOnly) { p.Text = "Report only: PatchVice would install this now. " + (p.Text ?? ""); continue; }
                if (readOnly) { notes[Key(p.Finding)] = "Your administrator allows no installs on this PC (read only)."; continue; }
                if (!string.IsNullOrEmpty(p.Finding.Update.PasswordArgument) && device != null && device.BiosPasswordSet == true)
                {
                    notes[Key(p.Finding)] = "A BIOS password is set on this PC, so Smart updates cannot install this. Install it by hand with PatchVice.";
                    continue;
                }
                toInstall.Add(p.Finding);
            }
            // A restart is on its way (a countdown that is running, or a user's Restart now): nothing new starts, so no installer is cut
            // off by that restart. The updates go in at the next run.
            if (toInstall.Count > 0 && RestartOnItsWay(d, previous, now))
            {
                foreach (UpdateFinding f in toInstall) notes[Key(f)] = "A restart is on its way. This update installs after it.";
                toInstall.Clear();
            }
            // 1.6 (P): right before the first install the feed is read once more. Nothing starts under a pause.
            if (toInstall.Count > 0)
            {
                bool found = pause == null;
                if (found) pause = watch.Read();
                if (pause != null)
                {
                    toInstall.Clear();
                    notes.Clear();
                    seen.Pause = pause;
                    if (found) { Log(d, PauseMerge.Text(pause)); StopForPause(d, state, previous, settings, now); }
                    plan = PlanWith(d, findings, settings, state, signals, device, sec);
                    foreach (PlannedUpdate p in plan.Items)
                        if (p.Action == SmartAction.InstallNow) PauseMerge.Gate(p, pause);
                }
            }

            List<UpdateFinding> remaining = findings; // 1.6 review
            bool rideAlong = signals.WindowsRestartPending && !state.RestartPendingSince.HasValue;
            bool restartAdded = false;
            // A BIOS or firmware update suspends BitLocker until the restart: that restart is not put off to a later window.
            bool flashInstalled = false;
            if (toInstall.Count > 0)
            {
                if (state.AwaitingCheck.Count == 0)
                {
                    List<ProblemDevice> before = null;
                    try { before = d.Devices.ReadProblems(); }
                    catch (Exception) { before = null; }
                    // Without the list from before, every problem after would look new: no comparison then (no false holds).
                    state.BaselineMissing = before == null;
                    state.ProblemsBefore = before ?? new List<ProblemDevice>();
                }
                InstallOptions o = d.Options(device) ?? new InstallOptions();
                o.Device = device;
                if (advisories != null) o.Cves = delegate (CatalogUpdate u) { return FleetReport.CvesOf(advisories, u); }; // 1.6 (R)
                // 1.6 review: a pause stops a run that works through its list.
                o.StopBefore = delegate
                {
                    HoldPause p = watch.Due ? watch.Read() : watch.Current;
                    return p == null ? null : "Not run: " + PauseMerge.Text(p);
                };
                o.NoReboot = true;
                o.AllowBiosOnBattery = false;
                // Smart updates decide when to install, also on top of a restart that is waiting (ours or Windows').
                o.IgnorePendingReboot = true;
                // No vendor installer restarts the PC on its own. A package that does (Lenovo reboot type 1 or 4) runs only with nobody
                // signed in. A restart that a user asked for, or one that PatchVice started, is not touched by the watch.
                o.BlockVendorRestarts = settings.BlockVendorRestarts;
                o.AllowPackageReboot = !signals.UserSignedIn;
                if (o.AllowPackageReboot && d.NobodySignedInNow != null)
                {
                    Func<bool> nobody = d.NobodySignedInNow;
                    // Someone may sign in while the run goes on: asked again right before the package runs. An error means "someone".
                    o.PackageRebootOk = delegate { try { return nobody(); } catch (Exception) { return false; } };
                }
                // A script that restarts the PC runs only in the restart window with nobody signed in, or after the user's Restart now.
                o.ScriptRestartOk = delegate
                {
                    try
                    {
                        DateTime t = d.System.Now;
                        bool nobodyHere = d.NobodySignedInNow != null ? d.NobodySignedInNow() : !signals.UserSignedIn;
                        bool inWindow = (d.InWindow != null ? d.InWindow(t, settings, state) : SmartRestart.InWindow(t, settings)) && SmartPlanner.RuleOk(t, settings, state);
                        if (nobodyHere && inWindow) return true;
                        return !others && SmartRestart.PickChoice(d.Signals.Choices, state, t, "now") != null;
                    }
                    catch (Exception) { return false; }
                };
                if (settings.BlockVendorRestarts && d.NewWatch != null)
                {
                    DateTime? running = previous != null && previous.CountdownStarted ? previous.CountdownEnds : null;
                    Func<bool> asked = delegate
                    {
                        if (running.HasValue && running.Value > d.System.Now) return true;
                        if (d.UserAskedRestart != null && d.UserAskedRestart()) return true;
                        return !others && SmartRestart.PickChoice(d.Signals.Choices, state, d.System.Now, "now") != null;
                    };
                    o.Watch = delegate (Action<string> stopped) { return d.NewWatch(asked, stopped); };
                }
                Log(d, "Installing " + toInstall.Count + " update(s).");
                List<InstallOutcome> outcomes = d.Installer.Run(toInstall, o, delegate (InstallProgress p)
                {
                    if (p != null && p.Step == "Done") Log(d, (p.Finding != null ? p.Finding.Update.Id + ": " : "") + (p.Message ?? p.Step));
                }, CancellationToken.None);
                foreach (InstallOutcome oc in outcomes)
                {
                    if (oc.Finding == null || oc.Finding.Update == null) continue;
                    CatalogUpdate u = oc.Finding.Update;
                    string key = Key(oc.Finding);
                    switch (oc.Result)
                    {
                        case InstallResult.Success:
                        case InstallResult.SuccessReboot:
                        case InstallResult.RebootInitiated:
                            installed++;
                            state.Failures.Remove(key);
                            state.LastFailure.Remove(key);
                            TouchedUpdate t = Touch(d, oc, signals, now);
                            if (state.AwaitingCheck.Count == 0) state.BootAtInstall = signals.LastBoot;
                            state.AwaitingCheck.Add(t);
                            if (t.NeedsRestart) restartAdded = true;
                            if (u.Kind == UpdateKind.Bios || u.Kind == UpdateKind.Firmware) flashInstalled = true;
                            break;
                        case InstallResult.Failed:
                        case InstallResult.HashMismatch:
                            int n;
                            state.Failures[key] = state.Failures.TryGetValue(key, out n) ? n + 1 : 1;
                            state.LastFailure[key] = now;
                            notes[key] = "The install failed: " + (oc.Message ?? "no reason given") + " PatchVice tries again later.";
                            if (firstFailure == null) firstFailure = u.Title + ": " + (oc.Message ?? "failed");
                            break;
                        default:
                            break;
                    }
                }
                if (restartAdded && !state.RestartPendingSince.HasValue)
                {
                    // In a restart window that the every-days rule allows, the restart is due now. Otherwise (riding along with a
                    // restart Windows says it needs, or a driver that asked for a restart it was not expected to need) PatchVice does
                    // not force it sooner than its own schedule would: the deadline comes after the next allowed window. Not for BIOS
                    // and firmware, which leave BitLocker suspended until the restart.
                    bool windowNow = (d.InWindow != null ? d.InWindow(now, settings, state) : SmartRestart.InWindow(now, settings)) &&
                        SmartPlanner.RuleOk(now, settings, state);
                    DateTime deadline = plan.RestartDeadline ?? now.AddHours(settings.RestartDeadlineHours);
                    if (!windowNow && !flashInstalled)
                    {
                        DateTime? next = SmartPlanner.NextWindowStart(now, settings, state, true);
                        if (next.HasValue && next.Value.AddHours(settings.RestartDeadlineHours) > deadline) deadline = next.Value.AddHours(settings.RestartDeadlineHours);
                    }
                    state.RestartPendingSince = now;
                    state.RestartDeadline = deadline;
                    if (!rideAlong || windowNow) state.LastRestartRequested = now;
                }
                // What was installed (and a restart it needs) is kept at once, so a crash later in the run does not lose it.
                try { d.Store.Save(state); }
                catch (Exception ex) { Log(d, "The state could not be saved: " + ex.Message); }
                // Plan again for what is left, so the notice and the dates are right.
                List<UpdateFinding> left = new List<UpdateFinding>();
                foreach (UpdateFinding f in findings)
                {
                    bool done = false;
                    foreach (TouchedUpdate t in state.AwaitingCheck)
                        if (t.InstalledAt == now && SmartKeys.Of(t) == Key(f)) done = true;
                    if (!done) left.Add(f);
                }
                // 1.6 (P): installs take time. A pause set meanwhile holds back the restart.
                if (pause == null)
                {
                    pause = watch.Current ?? (watch.MayRead ? watch.Read() : null); // 1.6 review
                    if (pause != null) { seen.Pause = pause; Log(d, PauseMerge.Text(pause)); StopForPause(d, state, previous, settings, now); }
                }
                remaining = left;
                plan = PlanWith(d, left, settings, state, signals, device, sec);
                if (pause != null) foreach (PlannedUpdate p in plan.Items) if (p.Action == SmartAction.InstallNow) PauseMerge.Gate(p, pause); // 1.6 review
            }
            // 1.6 review: the scan can take long. Before PatchVice may ask for a restart by itself, an old read is made again.
            bool restartPossible = state.RestartPendingSince.HasValue || (bios != null && bios.Enforce && bios.Changes > 0);
            if (pause == null && !reportOnly && restartPossible && watch.Due)
            {
                pause = watch.Read();
                if (pause != null)
                {
                    seen.Pause = pause;
                    Log(d, PauseMerge.Text(pause));
                    StopForPause(d, state, previous, settings, now);
                    plan = PlanWith(d, remaining, settings, state, signals, device, sec);
                    foreach (PlannedUpdate p in plan.Items) if (p.Action == SmartAction.InstallNow) PauseMerge.Gate(p, pause);
                }
            }

            // BIOS settings that the policy enforces ride the restart window like a BIOS update: when the window is open and nothing else
            // asked for a restart yet, they ask for it. Outside the window nothing happens (no unscheduled restart), and without the
            // policy value BiosSettingsEnforce they are only shown.
            if (!reportOnly && !readOnly && pause == null && bios != null && bios.Enforce && bios.Changes > 0 && !state.RestartPendingSince.HasValue && !RestartOnItsWay(d, previous, now))
            {
                bool windowForBios = (d.InWindow != null ? d.InWindow(now, settings, state) : SmartRestart.InWindow(now, settings)) && SmartPlanner.RuleOk(now, settings, state);
                if (windowForBios && d.BiosMayAskRestart != null && !SafeMayAsk(d, bios.Signature))
                {
                    windowForBios = false;
                    Log(d, "BIOS settings: the same changes did not take after " + SmartBiosAsks.MaxAsks + " restarts, so they no longer ask for a restart of their own. They are written at the next restart PatchVice makes for an update.");
                }
                if (windowForBios)
                {
                    state.RestartPendingSince = now;
                    state.RestartDeadline = plan.RestartDeadline ?? now.AddHours(settings.RestartDeadlineHours);
                    state.LastRestartRequested = now;
                    Log(d, "BIOS settings: " + SmartText.Count(bios.Changes, "change") + " are written right before the restart in this window.");
                }
            }

            SmartStatus status = Basic(settings, now, state, others);
            if (sbInfo != null) SecureBootStatus.Set(status, sbInfo.Code); // 1.4 (A)
            SmartSecurityStatus.Set(status, advisories != null ? (int?)AdvisoryRules.CountOpenHigh(scan, advisories) : null, bios != null && bios.HasPolicy ? (int?)bios.Differing : null);
            status.Items = plan.Items;
            foreach (PlannedUpdate p in plan.Items)
            {
                string note;
                if (p.Finding != null && notes.TryGetValue(Key(p.Finding), out note))
                {
                    p.Action = SmartAction.Wait;
                    p.Reason = note.StartsWith("The install failed", StringComparison.Ordinal) ? WaitReason.Failed : WaitReason.NotSure;
                    p.Text = note;
                }
            }
            status.NextWindowStart = plan.NextWindowStart;
            status.RestartDeadline = state.RestartPendingSince.HasValue ? (state.RestartDeadline ?? plan.RestartDeadline) : plan.RestartDeadline;
            // 1.6 (P): no deadline and no countdown is shown while paused.
            MarkPause(status, pause); SmartStatusExtra.SetHoldFeed(status, holdFeedSet);
            if (pause != null)
            {
                status.RestartDeadline = null;
                plan.RestartDeadline = null;
                plan.ForceRestart = false;
                if (state.RestartPendingSince.HasValue) { plan.Notice = NoticeLevel.RestartNeeded; plan.NoticeText = PauseMerge.RestartText; }
            }
            status.BlockedVendorRestarts = BlockedCount(d, now);
            if (reportOnly && !state.RestartPendingSince.HasValue)
            {
                // Nothing was installed, so nothing waits for a restart.
                plan.Notice = NoticeLevel.None; plan.NoticeText = null; plan.RestartDeadline = null; status.RestartDeadline = null;
            }
            if (reportOnly && plan.Summary != null)
                plan.Summary = plan.Summary.Replace(" installs now.", " would install now.").Replace(" install now.", " would install now.");
            status.Notice = plan.Notice;
            status.NoticeText = plan.NoticeText;
            status.Installed = installed;
            foreach (PlannedUpdate p in plan.Items)
            {
                if (p.Action != SmartAction.Wait) continue;
                if (p.Reason == WaitReason.Held) status.Held++;
                else status.Waiting++;
            }
            if (firstFailure != null) status.LastError = firstFailure;

            // The restart.
            RestartInput ri = new RestartInput();
            ri.Now = now; ri.Settings = settings; ri.State = state; ri.Signals = signals; ri.Plan = plan;
            ri.Choices = d.Signals.Choices ?? new List<UserChoice>();
            ri.OthersSignedIn = others;
            ri.Paused = pause != null; ri.PauseEnded = pauseEnded; // 1.6 (P)
            ri.Tonight = d.Store.LoadTonight();
            if (previous != null && previous.CountdownStarted) ri.PreviousCountdownEnds = previous.CountdownEnds;
            if (d.InWindow != null)
            {
                // The window test of the planner closes the window once a restart was asked for since its start. The pending restart
                // itself is that request, so it must not close the window for its own restart.
                SmartState view = new SmartState();
                view.LastRun = state.LastRun;
                view.LastRestartRequested = state.LastRestartRequested;
                if (state.RestartPendingSince.HasValue && view.LastRestartRequested.HasValue && view.LastRestartRequested.Value >= state.RestartPendingSince.Value)
                    view.LastRestartRequested = null;
                ri.InWindow = delegate (DateTime t) { return d.InWindow(t, settings, view); };
            }
            // The safeguards of a forced restart: when it may not start, the user is told why and the PC waits.
            ri.Settings = settings;
            string forceHeld = null;
            DateTime? forceDeadline = state.RestartPendingSince.HasValue ? (state.RestartDeadline ?? plan.RestartDeadline) : null;
            bool forcing = !reportOnly && settings.Enforcement == RestartEnforcement.Deadline && plan.ForceRestart && forceDeadline.HasValue && now >= forceDeadline.Value;
            if (forcing)
            {
                DateTime? postponed = PostponeUntil(d.Postpone ?? new MemoryPostpone(), state, ri.Choices, now);
                if (postponed.HasValue && postponed.Value > now)
                {
                    forceHeld = "You postponed the restart until " + SmartText.Clock(postponed.Value) + ".";
                    // The countdown that was stopped is over, and the 12 hour gap of automatic restarts does not start from it.
                    ri.PreviousCountdownEnds = null;
                }
                else forceHeld = SmartForce.HeldBecause(ForceFor(d, settings, state, signals, ri.Choices, now, forceDeadline.Value));
            }
            ri.ForceHeld = forceHeld;
            RestartDecision rd = SmartRestart.Decide(ri);
            if (rd.ChangeTonight)
            {
                d.Store.SaveTonight(rd.Tonight);
                if (rd.Tonight != null)
                {
                    string e = d.System.ScheduleTonight(rd.Tonight.At);
                    if (e != null) Log(d, e);
                }
                else d.System.RemoveTonight();
            }
            if (forceHeld != null)
            {
                status.ForceHeldBecause = forceHeld;
                status.Notice = NoticeLevel.DeadlineSoon;
                status.NoticeText = SmartForce.WaitingNotice(forceHeld);
                Log(d, "The forced restart waits: " + forceHeld);
            }
            if (rd.AlreadyRunning && previous != null)
            {
                status.CountdownStarted = true;
                status.CountdownEnds = previous.CountdownEnds;
                status.Notice = NoticeLevel.Countdown;
            }
            else if (rd.Kind == RestartKind.Countdown)
            {
                DateTime at = now.AddSeconds(rd.Seconds);
                string comment = SmartRestart.Comment(at);
                string err = null;
                bool go = true;
                // A forced countdown must be on the status that the notice program reads, or the user cannot see it. The status is
                // written first and read back; when that fails the restart waits for the next run.
                if (rd.Reason == SmartRestart.DeadlineReason && signals.UserSignedIn)
                {
                    status.CountdownStarted = true; status.CountdownEnds = at; status.Notice = NoticeLevel.Countdown; status.NoticeText = comment;
                    string why = CheckStatusVisible(d, status, now, at);
                    if (why != null)
                    {
                        go = false;
                        status.CountdownStarted = false; status.CountdownEnds = null;
                        status.ForceHeldBecause = why;
                        status.Notice = NoticeLevel.DeadlineSoon;
                        status.NoticeText = SmartForce.WaitingNotice(why);
                        Log(d, "The forced restart waits: " + why);
                    }
                }
                if (go && pause == null) EnforceBios(d, device); // 1.6 (P): a restart of the user's own writes nothing while paused
                if (go && pause == null) StartSecureBoot(d, device); // 1.4 (A): the optional start of the certificate update, before a restart PatchVice makes
                if (go) err = d.System.StartRestart(rd.Seconds, comment);
                if (!go) { }
                else if (err == null)
                {
                    state.LastCountdownAt = now;
                    status.CountdownStarted = true;
                    status.CountdownEnds = at;
                    status.Notice = NoticeLevel.Countdown;
                    status.NoticeText = comment;
                    Log(d, rd.Reason + " " + comment);
                }
                else
                {
                    status.CountdownStarted = false; status.CountdownEnds = null;
                    status.LastError = err;
                    Log(d, err);
                }
            }
            else if (rd.Reason != null) Log(d, rd.Reason);

            status.Summary = Summary(installed, status, plan, state);
            if (pause != null) status.Summary = Cut(PauseMerge.Text(pause) + (installed > 0 ? " Nothing more is installed" : " Nothing is installed") + " and PatchVice does not restart the PC. " + status.Summary, 500); // 1.6 (P)
            if (rolledBack.Count > 0) status.Summary = Cut(status.Summary + " " + string.Join(" ", rolledBack.ToArray()), 500);
            if (feedResult != null && !string.IsNullOrEmpty(feedResult.Note)) status.Summary = Cut(status.Summary + " " + feedResult.Note, 500); // 1.4: the hold feed could not be read, say so
            // 1.5 review: the central settings could not be read and no copy is young enough: the status says why it only reports.
            string centralWhy = SmartSettingsOrigin.Of(settings).ReportOnlyBecause;
            if (centralWhy != null) status.Summary = Cut(centralWhy + " " + status.Summary, 500);
            seen.Status = status; // 1.5 (B1)
            Finish(d, settings, state, status, now);
            Log(d, status.Summary);
            return state.RestartPendingSince.HasValue ? ExitRestartPending : ExitOk;
        }

        // Stops the countdown that PatchVice started (the status says it runs and its end is still ahead) with shutdown.exe /a, and
        // clears it from the status that was read, so the rest of the cycle does not count it. A restart that a user asked for is left alone.
        static void CancelCountdown(SmartAgentDeps d, SmartStatus previous, DateTime now, string why)
        {
            if (previous == null || !previous.CountdownStarted || !previous.CountdownEnds.HasValue || previous.CountdownEnds.Value <= now) return;
            try { if (d.UserAskedRestart != null && d.UserAskedRestart()) return; }
            catch (Exception) { return; }
            string err;
            try { err = d.System.CancelRestart(); }
            catch (Exception ex) { err = ex.Message; }
            if (err != null) { Log(d, "The restart countdown could not be stopped (" + why + "): " + err); return; }
            previous.CountdownStarted = false;
            previous.CountdownEnds = null;
            Log(d, "The restart countdown was stopped: " + why + ".");
        }

        static bool RestartOnItsWay(SmartAgentDeps d, SmartStatus previous, DateTime now)
        {
            if (previous != null && previous.CountdownStarted && previous.CountdownEnds.HasValue && previous.CountdownEnds.Value > now) return true;
            try { return d.UserAskedRestart != null && d.UserAskedRestart(); }
            catch (Exception) { return false; }
        }

        static int BlockedCount(SmartAgentDeps d, DateTime now)
        {
            try { return d.BlockedRestarts == null ? 0 : Math.Max(0, d.BlockedRestarts(now)); }
            catch (Exception) { return 0; }
        }

        // Report only still takes the list of devices with a problem, so a later switch to On has a baseline to compare with.
        static void ReportBaseline(SmartAgentDeps d, SmartState state, ScanResult scan)
        {
            if (state.AwaitingCheck.Count > 0 || scan == null) return;
            try
            {
                List<ProblemDevice> before = d.Devices.ReadProblems();
                state.BaselineMissing = before == null;
                state.ProblemsBefore = before ?? new List<ProblemDevice>();
            }
            catch (Exception) { state.BaselineMissing = true; state.ProblemsBefore = new List<ProblemDevice>(); }
        }

        const string PostponePrefix = "postpone:";

        // "Postpone 1 hour" on the countdown: the user stopped the countdown and chose "later". It counts once for each pending restart,
        // and is kept in the state. Returns the time the restart waits until, or null.
        static DateTime? PostponeUntil(ISmartPostpone store, SmartState state, List<UserChoice> choices, DateTime now)
        {
            if (!state.RestartPendingSince.HasValue) return null;
            // Early 1.2 builds kept the postpone as a "postpone:<ticks>" entry in FirstSeen: those entries are removed, they are no updates.
            List<string> old = new List<string>();
            foreach (string k in state.FirstSeen.Keys) if (k.StartsWith(PostponePrefix, StringComparison.Ordinal)) old.Add(k);
            foreach (string k in old) state.FirstSeen.Remove(k);
            DateTime? used = null;
            try { used = store.Used(state.RestartPendingSince.Value); }
            catch (Exception) { used = state.RestartPendingSince; }
            if (used.HasValue) return used;
            if (!state.LastCountdownAt.HasValue || state.LastCountdownAt.Value < state.RestartPendingSince.Value) return null;
            UserChoice best = null;
            foreach (UserChoice c in choices)
            {
                if (c == null || c.Restart != SmartChoiceRules.RestartLater || !c.SnoozeUntil.HasValue || c.SnoozeUntil.Value <= now) continue;
                if (c.WrittenAt < state.LastCountdownAt.Value) continue;
                if (best == null || c.SnoozeUntil.Value < best.SnoozeUntil.Value) best = c;
            }
            if (best == null) return null;
            // One hour at most, from the moment it was asked for.
            DateTime until = best.SnoozeUntil.Value;
            DateTime cap = state.LastCountdownAt.Value.AddHours(1).AddMinutes(30);
            if (until > cap) until = cap;
            if (until <= now) return null;
            try { store.Use(state.RestartPendingSince.Value, until); }
            catch (Exception) { }
            state.LastCountdownAt = null;
            return until;
        }

        static ForceInput ForceFor(SmartAgentDeps d, SmartSettings settings, SmartState state, SmartSignals signals, List<UserChoice> choices, DateTime now, DateTime deadline)
        {
            ForceInput fi = new ForceInput();
            fi.Now = now;
            fi.Settings = settings;
            fi.PendingSince = state.RestartPendingSince;
            fi.Deadline = deadline;
            fi.UserSignedIn = signals.UserSignedIn;
            ISmartSignalsUsers users = d.Signals as ISmartSignalsUsers;
            fi.SignedInSids = users != null ? users.SignedInUsers : null;
            fi.Choices = choices;
            fi.IdleMinutes = signals.IdleMinutes;
            fi.SessionLocked = signals.SessionLocked;
            try { fi.Hours = d.ActiveHours != null ? (d.ActiveHours() ?? new ActiveHours()) : new ActiveHours(); }
            catch (Exception) { fi.Hours = new ActiveHours(); }
            return fi;
        }

        // The status is written and read back. Null when the notice program can read a fresh status with the countdown in it, else why not.
        static string CheckStatusVisible(SmartAgentDeps d, SmartStatus status, DateTime now, DateTime ends)
        {
            const string cannot = "The status that the notice program reads could not be updated, so the user cannot see the countdown. PatchVice tries again next run.";
            try
            {
                d.Store.SaveStatus(status);
                SmartStatus back = d.Store.LoadStatus();
                if (back == null) return cannot;
                if (now - back.WrittenAt > TimeSpan.FromMinutes(SmartForce.StatusMaxAgeMinutes)) return cannot;
                if (!back.CountdownStarted || !back.CountdownEnds.HasValue || Math.Abs((back.CountdownEnds.Value - ends).TotalSeconds) > 2) return cannot;
                return null;
            }
            catch (Exception) { return cannot; }
        }

        static string Summary(int installed, SmartStatus s, SmartPlan plan, SmartState state)
        {
            List<string> parts = new List<string>();
            if (installed > 0) parts.Add("Installed " + installed + " update" + (installed == 1 ? "" : "s") + " this run.");
            if (!string.IsNullOrEmpty(plan.Summary)) parts.Add(plan.Summary);
            else parts.Add(s.Waiting + " waiting, " + s.Held + " held.");
            if (state.RestartPendingSince.HasValue && s.RestartDeadline.HasValue)
            {
                if (s.Notice == NoticeLevel.DeadlineSoon && s.RestartDeadline.Value <= s.WrittenAt)
                    parts.Add("Overdue: the restart was needed by " + s.RestartDeadline.Value.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture) + ".");
                else
                    parts.Add("A restart is needed by " + s.RestartDeadline.Value.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture) + ".");
            }
            if (s.Mode == SmartMode.ReportOnly) parts.Insert(0, "Report only: nothing is installed and the PC is not restarted.");
            return string.Join(" ", parts.ToArray());
        }

        static string Cut(string t, int max) { return t.Length <= max ? t : t.Substring(0, max).Trim(); }

        static SmartStatus Basic(SmartSettings settings, DateTime now, SmartState state, bool others)
        {
            SmartStatus s = new SmartStatus();
            SmartStatusExtra.SetOtherUsers(s, others);
            SmartStatusExtra.SetAgentVersion(s, AppInfo.Version);
            s.WrittenAt = now;
            s.Enabled = true;
            s.Ring = settings.Ring;
            s.Health = SmartHealth.ActiveProblems(state, now);
            s.RestartDeadline = state.RestartPendingSince.HasValue ? state.RestartDeadline : null;
            s.RestartPendingSince = state.RestartPendingSince;
            s.Mode = settings.Mode;
            return s;
        }

        static void Finish(SmartAgentDeps d, SmartSettings settings, SmartState state, SmartStatus status, DateTime now)
        {
            Finish(d, settings, state, status, now, true);
        }

        static void Finish(SmartAgentDeps d, SmartSettings settings, SmartState state, SmartStatus status, DateTime now, bool ran)
        {
            if (ran) state.LastRun = now;
            status.Conflicts = ReadConflicts(d);
            if (SecureBootStatus.Code(status) == null) { SmartSecureBootInfo sb = ReadSecureBoot(d, null); if (sb != null) SecureBootStatus.Set(status, sb.Code); } // 1.4 (A)
            d.Store.Save(state);
            d.Store.SaveStatus(status);
            d.Registry.Write(SmartStatusWriter.Values(status, state, now, settings.Schedule));
        }

        public static List<UpdateSourceConflict> ReadConflicts(SmartAgentDeps d)
        {
            try { return d.Conflicts == null ? new List<UpdateSourceConflict>() : (d.Conflicts() ?? new List<UpdateSourceConflict>()); }
            catch (Exception) { return new List<UpdateSourceConflict>(); }
        }

        static TouchedUpdate Touch(SmartAgentDeps d, InstallOutcome oc, SmartSignals signals, DateTime now)
        {
            CatalogUpdate u = oc.Finding.Update;
            TouchedUpdate t = new TouchedUpdate();
            t.Vendor = u.Vendor;
            t.Id = u.Id;
            t.Title = u.Title;
            t.Family = u.Family;
            t.InstalledAt = now;
            foreach (string h in u.HardwareIds) if (!t.HardwareIds.Contains(h)) t.HardwareIds.Add(h);
            if (oc.Finding.MatchedDriver != null)
                foreach (string h in oc.Finding.MatchedDriver.HardwareIds)
                {
                    string up = (h ?? "").ToUpperInvariant();
                    if (up.Length > 0 && !t.HardwareIds.Contains(up)) t.HardwareIds.Add(up);
                }
            t.NeedsRestart = oc.RebootNeeded || d.Health.NeedsRestart(u);
            return t;
        }

        // The check after a restart (or a while after a no-restart install), and the end of a pending restart.
        // Returns what AutoRollback did (plain sentences), for the status.
        static List<string> HealthStep(SmartAgentDeps d, SmartSettings settings, SmartState state, SmartSignals signals, DateTime now)
        {
            List<string> rolledBack = new List<string>();
            if (state.AwaitingCheck.Count > 0)
            {
                bool needRestart = false;
                DateTime latest = DateTime.MinValue, earliest = DateTime.MaxValue;
                foreach (TouchedUpdate t in state.AwaitingCheck)
                {
                    if (t.NeedsRestart) needRestart = true;
                    if (t.InstalledAt > latest) latest = t.InstalledAt;
                    if (t.InstalledAt < earliest) earliest = t.InstalledAt;
                }
                DateTime reference = state.BootAtInstall ?? earliest;
                // Two minutes of tolerance: a boot time worked out from the uptime moves by a few milliseconds between two reads.
                bool booted = signals.LastBoot.HasValue && signals.LastBoot.Value > reference.AddMinutes(2);
                bool ready = needRestart ? booted : (booted || now - latest > TimeSpan.FromMinutes(10));
                if (ready)
                {
                    List<ProblemDevice> after = null;
                    if (settings.HealthCheck && !state.BaselineMissing)
                    {
                        try { after = d.Devices.ReadProblems(); }
                        catch (Exception) { after = null; }
                        if (after == null) Log(d, "Health check: the devices could not be read. Nothing is compared this time.");
                    }
                    else if (settings.HealthCheck) Log(d, "Health check: the devices could not be read before the install. Nothing is compared.");
                    if (after != null)
                    {
                        List<HealthFinding> found = d.Health.Compare(state.ProblemsBefore, after, state.AwaitingCheck, now) ?? new List<HealthFinding>();
                        foreach (HealthFinding h in found) { state.Health.Add(h); Log(d, "Health check: " + h.Text); }
                        while (state.Health.Count > 20) state.Health.RemoveAt(0);
                        foreach (string k in d.Health.HoldKeysFor(found) ?? new List<string>())
                            if (!string.IsNullOrEmpty(k) && !state.LocalHolds.Contains(k)) state.LocalHolds.Add(k);
                        AutoRollback(d, state, found, rolledBack);
                    }
                    state.AwaitingCheck.Clear();
                    state.ProblemsBefore = new List<ProblemDevice>();
                    state.BootAtInstall = null;
                    state.BaselineMissing = false;
                }
            }
            if (state.RestartPendingSince.HasValue && signals.LastBoot.HasValue && signals.LastBoot.Value > state.RestartPendingSince.Value)
            {
                state.RestartPendingSince = null;
                state.RestartDeadline = null;
                d.System.ClearRebootMarker();
                d.System.AddHistory("Restart after updates", "The PC restarted. The updates that waited for a restart are finished.");
                Log(d, "The PC restarted since the updates were installed.");
            }
            return rolledBack;
        }

        // Policy AutoRollback: for each new finding the driver goes back to the one before the install. The hold is added to the state in
        // memory (the agent saves it later). A failure is logged and never stops the run.
        // 1.6 review: this also runs while updates are paused. It installs no update: it takes back a driver that failed its health
        // check, and a restart it needs is only noted, never started.
        static void AutoRollback(SmartAgentDeps d, SmartState state, List<HealthFinding> found, List<string> said)
        {
            if (d.AutoRollback == null) return;
            foreach (HealthFinding h in found)
            {
                try
                {
                    RollbackOutcome o = d.AutoRollback(h, state);
                    if (o == null) continue;
                    string text = (o.Success ? "Rolled back: " : "Rollback failed: ") + (o.Message ?? (h.Update != null ? h.Update.Title : ""));
                    Log(d, text);
                    said.Add(text);
                }
                catch (Exception ex) { Log(d, "AutoRollback stopped: " + ex.Message); }
            }
        }

        static bool SafeMayAsk(SmartAgentDeps d, string signature)
        {
            try { return d.BiosMayAskRestart(signature); }
            catch (Exception) { return false; }
        }

        // The advisories of the scan. Never fails the run.
        static AdvisoryMap BuildAdvisories(SmartAgentDeps d, ScanResult scan)
        {
            if (d.Advisories == null) return null;
            try
            {
                AdvisoryMap map = d.Advisories(scan);
                if (map != null) foreach (string w in map.Warnings) Log(d, "Advisories: " + w);
                return map;
            }
            catch (Exception ex) { Log(d, "The security advisories could not be built: " + ex.Message); return null; }
        }

        static SmartBiosInfo ReadBios(SmartAgentDeps d, DeviceInfo device)
        {
            if (d.BiosInfo == null) return null;
            try { return d.BiosInfo(device); }
            catch (Exception ex) { Log(d, "BIOS settings could not be read: " + ex.Message); return null; }
        }

        // Right before a restart PatchVice makes. The result is logged; a failure never blocks the restart.
        static void EnforceBios(SmartAgentDeps d, DeviceInfo device)
        {
            if (d.BiosEnforce == null) return;
            try
            {
                string text = d.BiosEnforce(device, delegate (string line) { Log(d, line); });
                if (!string.IsNullOrEmpty(text)) Log(d, "BIOS settings: " + text);
            }
            catch (Exception ex) { Log(d, "BIOS settings could not be written before the restart: " + ex.Message); }
        }

        // 1.4 (A): the state of the 2023 Secure Boot certificates. Never fails a run.
        static SmartSecureBootInfo ReadSecureBoot(SmartAgentDeps d, DeviceInfo device)
        {
            if (d.SecureBootInfo == null) return null;
            try { return d.SecureBootInfo(device); }
            catch (Exception ex) { Log(d, "The Secure Boot certificates could not be read: " + ex.Message); return null; }
        }

        // 1.4 (A): right before a restart PatchVice makes. The result is logged; a failure never blocks the restart.
        static void StartSecureBoot(SmartAgentDeps d, DeviceInfo device)
        {
            if (d.SecureBootStart == null) return;
            try
            {
                string text = d.SecureBootStart(device, delegate (string line) { Log(d, line); });
                if (!string.IsNullOrEmpty(text)) Log(d, text);
            }
            catch (Exception ex) { Log(d, "The Secure Boot certificate update could not be started: " + ex.Message); }
        }

        static SmartPlan PlanWith(SmartAgentDeps d, List<UpdateFinding> findings, SmartSettings settings, SmartState state, SmartSignals signals, DeviceInfo device, SmartSecurity sec)
        {
            ISmartPlannerSecurity p = d.Planner as ISmartPlannerSecurity;
            return p != null ? p.Plan(findings, settings, state, signals, device, sec) : d.Planner.Plan(findings, settings, state, signals, device);
        }
    }
}
