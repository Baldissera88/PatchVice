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
        public Action<string> Log;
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
            if (!d.Lock.TryEnter())
            {
                Log(d, "Another Smart updates run is going on this PC. Nothing to do.");
                return ExitOk;
            }
            try { return Cycle(d); }
            catch (Exception ex)
            {
                Log(d, "Smart updates stopped: " + ex.Message);
                try
                {
                    SmartStatus s = new SmartStatus();
                    s.WrittenAt = d.System.Now;
                    s.LastError = ex.Message;
                    s.Summary = "Smart updates stopped with an error.";
                    d.Store.SaveStatus(s);
                }
                catch (Exception) { }
                return ExitError;
            }
            finally { d.Lock.Release(); }
        }

        static string Key(UpdateFinding f) { return SmartKeys.Of(f.Update); }

        static int Cycle(SmartAgentDeps d)
        {
            DateTime now = d.System.Now;
            SmartSettings settings = d.Settings();
            SmartState state = d.Store.Load() ?? new SmartState();
            SmartStatus previous = d.Store.LoadStatus();

            if (!settings.Enabled)
            {
                SmartStatus off = new SmartStatus();
                off.WrittenAt = now;
                off.Enabled = false;
                off.Ring = settings.Ring;
                off.Summary = "Smart updates are off on this PC.";
                d.Store.SaveStatus(off);
                d.Registry.Write(SmartStatusWriter.Values(off, state, now, settings.Schedule));
                Log(d, off.Summary);
                return ExitOk;
            }

            SmartSignals signals = d.Signals.Read();
            signals.Now = now;

            HealthStep(d, settings, state, signals, now);

            ScanResult scan = null;
            string scanError = null;
            try { scan = d.Scan(); }
            catch (Exception ex) { scanError = ex.Message; }
            if (scan == null || scan.Error != null || scanError != null)
            {
                string err = scanError ?? (scan == null ? "The scan gave no answer." : scan.Error);
                SmartStatus bad = Basic(settings, now, state);
                bad.LastError = "The scan failed: " + err;
                bad.Summary = "Smart updates could not read the update list. Nothing was installed.";
                // LastRun stays: a run that could not scan had no chance to use a restart window, so a window missed this way still
                // counts as missed on the next run (SmartPlanner.InWindow).
                Finish(d, settings, state, bad, now, false);
                Log(d, bad.LastError);
                return ExitError;
            }
            if (!scan.Supported)
            {
                SmartStatus un = Basic(settings, now, state);
                un.Summary = scan.UnsupportedReason ?? "This PC has no vendor update catalog.";
                Finish(d, settings, state, un, now);
                Log(d, un.Summary);
                return state.RestartPendingSince.HasValue ? ExitRestartPending : ExitOk;
            }

            DeviceInfo device = scan.Device;
            List<UpdateFinding> findings = new List<UpdateFinding>();
            foreach (UpdateFinding f in scan.Findings)
                if (f.Update != null && f.State == UpdateState.Available) findings.Add(f);

            SmartPlan plan = d.Planner.Plan(findings, settings, state, signals, device);
            Dictionary<string, string> notes = new Dictionary<string, string>();
            int installed = 0;
            string firstFailure = null;
            bool readOnly = d.ReadOnly != null && d.ReadOnly();

            // What goes in now.
            List<UpdateFinding> toInstall = new List<UpdateFinding>();
            foreach (PlannedUpdate p in plan.Items)
            {
                if (p.Action != SmartAction.InstallNow || p.Finding == null) continue;
                if (readOnly) { notes[Key(p.Finding)] = "Your administrator allows no installs on this PC (read only)."; continue; }
                if (!string.IsNullOrEmpty(p.Finding.Update.PasswordArgument) && device != null && device.BiosPasswordSet == true)
                {
                    notes[Key(p.Finding)] = "A BIOS password is set on this PC, so Smart updates cannot install this. Install it by hand with PatchVice.";
                    continue;
                }
                toInstall.Add(p.Finding);
            }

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
                o.NoReboot = true;
                o.AllowBiosOnBattery = false;
                // Smart updates decide when to install, also on top of a restart that is waiting (ours or Windows').
                o.IgnorePendingReboot = true;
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
                plan = d.Planner.Plan(left, settings, state, signals, device);
            }

            SmartStatus status = Basic(settings, now, state);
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
                string err = d.System.StartRestart(rd.Seconds, comment);
                if (err == null)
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
                    status.LastError = err;
                    Log(d, err);
                }
            }
            else if (rd.Reason != null) Log(d, rd.Reason);

            status.Summary = Summary(installed, status, plan, state);
            Finish(d, settings, state, status, now);
            Log(d, status.Summary);
            return state.RestartPendingSince.HasValue ? ExitRestartPending : ExitOk;
        }

        static string Summary(int installed, SmartStatus s, SmartPlan plan, SmartState state)
        {
            List<string> parts = new List<string>();
            if (installed > 0) parts.Add("Installed " + installed + " update" + (installed == 1 ? "" : "s") + " this run.");
            if (!string.IsNullOrEmpty(plan.Summary)) parts.Add(plan.Summary);
            else parts.Add(s.Waiting + " waiting, " + s.Held + " held.");
            if (state.RestartPendingSince.HasValue && s.RestartDeadline.HasValue)
                parts.Add("A restart is needed by " + s.RestartDeadline.Value.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture) + ".");
            return string.Join(" ", parts.ToArray());
        }

        static SmartStatus Basic(SmartSettings settings, DateTime now, SmartState state)
        {
            SmartStatus s = new SmartStatus();
            s.WrittenAt = now;
            s.Enabled = true;
            s.Ring = settings.Ring;
            s.Health = SmartHealth.ActiveProblems(state, now);
            s.RestartDeadline = state.RestartPendingSince.HasValue ? state.RestartDeadline : null;
            return s;
        }

        static void Finish(SmartAgentDeps d, SmartSettings settings, SmartState state, SmartStatus status, DateTime now)
        {
            Finish(d, settings, state, status, now, true);
        }

        static void Finish(SmartAgentDeps d, SmartSettings settings, SmartState state, SmartStatus status, DateTime now, bool ran)
        {
            if (ran) state.LastRun = now;
            d.Store.Save(state);
            d.Store.SaveStatus(status);
            d.Registry.Write(SmartStatusWriter.Values(status, state, now, settings.Schedule));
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
        static void HealthStep(SmartAgentDeps d, SmartSettings settings, SmartState state, SmartSignals signals, DateTime now)
        {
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
        }
    }
}
