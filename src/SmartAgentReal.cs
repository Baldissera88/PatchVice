namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Threading;

    // The real objects behind the agent's interfaces: the planner, the state files, the health check, Windows.
    public sealed class SmartPlannerAdapter : ISmartPlannerSecurity
    {
        public SmartPlan Plan(List<UpdateFinding> findings, SmartSettings settings, SmartState state, SmartSignals signals, DeviceInfo device)
        {
            return SmartPlanner.Plan(findings, settings, state, signals, device);
        }

        public SmartPlan Plan(List<UpdateFinding> findings, SmartSettings settings, SmartState state, SmartSignals signals, DeviceInfo device, SmartSecurity security)
        {
            return SmartPlanner.Plan(findings, settings, state, signals, device, security);
        }
    }

    public sealed class SmartHealthAdapter : ISmartHealth
    {
        public List<HealthFinding> Compare(List<ProblemDevice> before, List<ProblemDevice> after, List<TouchedUpdate> touched, DateTime now)
        {
            return SmartHealth.Compare(before, after, touched, now);
        }

        public List<string> HoldKeysFor(List<HealthFinding> findings) { return SmartHealth.HoldKeysFor(findings); }
        public bool NeedsRestart(CatalogUpdate u) { return SmartDisruptive.NeedsRestart(u); }
    }

    public sealed class SmartStoreAdapter : ISmartStore
    {
        public string LastWarning;

        public SmartState Load()
        {
            string w;
            // Before anything is read: the folder and its files must be the agent's own (see SmartPaths.Ensure).
            SmartPaths.Ensure();
            SmartState st = SmartStateStore.Load(SmartPaths.StateFile, out w);
            LastWarning = w;
            return st;
        }

        public void Save(SmartState state)
        {
            SmartPaths.Ensure();
            SmartStateStore.Save(SmartPaths.StateFile, state);
        }

        public SmartStatus LoadStatus() { return SmartStateStore.LoadStatus(SmartPaths.StatusFile); }

        public void SaveStatus(SmartStatus status)
        {
            SmartPaths.Ensure();
            SmartStateStore.SaveStatus(SmartPaths.StatusFile, status);
            SmartPaths.MakeStatusReadable(SmartPaths.StatusFile);
        }

        public TonightRequest LoadTonight() { return TonightRequest.Load(SmartPaths.TonightFile); }
        public void SaveTonight(TonightRequest t) { TonightRequest.Save(SmartPaths.TonightFile, t); }
    }

    public sealed class WindowsSmartSystem : ISmartSystem
    {
        public DateTime Now { get { return DateTime.Now; } }

        public string StartRestart(int seconds, string comment)
        {
            try
            {
                string exe = PatchProcessRules.ResolveSystemTool("shutdown.exe");
                DateTime at = DateTime.Now.AddSeconds(seconds);
                ProcessStartInfo psi = new ProcessStartInfo(exe, SmartRestart.ShutdownArguments(seconds, at));
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return "Windows could not be asked to restart.";
                    p.WaitForExit(15000);
                    // 1190: a restart is already scheduled. That is what we want.
                    if (p.HasExited && p.ExitCode != 0 && p.ExitCode != 1190) return "Windows did not accept the restart (shutdown.exe exit code " + p.ExitCode + ").";
                }
                return null;
            }
            catch (Exception ex) { return "Windows could not be asked to restart: " + ex.Message; }
        }

        public string CancelRestart()
        {
            try
            {
                string exe = PatchProcessRules.ResolveSystemTool("shutdown.exe");
                ProcessStartInfo psi = new ProcessStartInfo(exe, "/a");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return "Windows could not be asked to stop the restart.";
                    p.WaitForExit(15000);
                    // 1116: no restart is on its way any more. That is what we want.
                    if (p.HasExited && p.ExitCode != 0 && p.ExitCode != 1116) return "Windows did not stop the restart (shutdown.exe exit code " + p.ExitCode + ").";
                }
                return null;
            }
            catch (Exception ex) { return "Windows could not be asked to stop the restart: " + ex.Message; }
        }

        public void ClearRebootMarker()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey hklm = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                    hklm.DeleteSubKeyTree(InventoryRules.RebootMarkerKey, false);
            }
            catch (Exception) { }
        }

        public void AddHistory(string title, string message)
        {
            HistoryEntry e = new HistoryEntry();
            e.Time = DateTime.Now;
            e.Computer = Environment.MachineName;
            e.Vendor = "";
            e.Id = "smart";
            e.Title = title;
            e.Kind = "smart";
            e.Result = "Success";
            e.Message = message;
            Wiring.NewHistory().Append(e);
        }

        public string ScheduleTonight(DateTime at) { return SmartTasks.ForThisPc().ScheduleOnce(at); }
        public void RemoveTonight() { SmartTasks.ForThisPc().RemoveOnce(); }
    }

    // A named mutex for the whole PC.
    public sealed class NamedMutexLock : ISmartLock
    {
        public const string Name = @"Global\PatchVice.Smart";
        Mutex m;
        bool held;

        public bool TryEnter()
        {
            try
            {
                m = new Mutex(false, Name);
                try { held = m.WaitOne(0); }
                catch (AbandonedMutexException) { held = true; }
                return held;
            }
            catch (Exception) { return false; }
        }

        public void Release()
        {
            try { if (held && m != null) m.ReleaseMutex(); }
            catch (Exception) { }
            try { if (m != null) m.Dispose(); }
            catch (Exception) { }
            held = false;
        }
    }

    public static class SmartAgentReal
    {
        public static SmartAgentDeps Deps(Action<string> log)
        {
            SmartAgentDeps d = new SmartAgentDeps();
            d.WindowsSetup = PatchVice.WindowsSetup.ReasonHere; // 1.6.2
            // 1.5 (B2): the central settings are fetched here, once per run; everyone else reads the copy this leaves.
            CentralSettingsResult central = null;
            d.Settings = delegate
            {
                string feed = Policy.SettingsFeed;
                if (central == null && feed != null && !SmartSettingsReader.AnyPolicy())
                {
                    SmartPaths.Ensure();
                    central = CentralSettingsClient.ForThisPc(log).Read(feed, Policy.SettingsFeedMaxAgeDays);
                }
                return SmartSettingsReader.Read(central);
            };
            d.Store = new SmartStoreAdapter();
            d.Planner = new SmartPlannerAdapter();
            d.Health = new SmartHealthAdapter();
            d.Signals = new SmartSignalsReader(delegate (string sid, string path, DateTime now)
            {
                string err;
                UserChoice c = SmartStateStore.LoadChoice(path, now, sid, out err);
                // Another user made this file first, so its own user could never write it: remove it.
                if (c == null && err == SmartStateStore.NotOwnError) { try { File.Delete(path); } catch (Exception) { } }
                return c;
            });
            d.Devices = new WindowsSmartDevices();
            d.Scan = Scan;
            d.Installer = new RealInstallRunner();
            d.Options = delegate (DeviceInfo device)
            {
                CatalogSource src = Wiring.NewSource();
                InstallOptions o = Wiring.NewInstallOptions(device, src);
                o.LogFolder = ProgramDataAcl.Logs;
                o.DisableBiosUpdates = Policy.DisableBiosUpdates;
                return o;
            };
            d.System = new WindowsSmartSystem();
            d.Registry = new WindowsSmartRegistry();
            d.Lock = new NamedMutexLock();
            d.ReadOnly = delegate { return Policy.ReadOnly; };
            d.Conflicts = SmartConflictsReal.Read;
            d.ActiveHours = delegate { return ActiveHoursReader.Read(); };
            d.BlockedRestarts = BlockedRestarts;
            d.UserAskedRestart = UserAskedRestart;
            d.NewWatch = delegate (Func<bool> asked, Action<string> stopped) { return RestartWatch.ForThisPc(asked, stopped); };
            d.InWindow = delegate (DateTime t, SmartSettings s, SmartState st) { return SmartPlanner.InWindow(t, s, st); };
            d.Postpone = SmartPostponeFile.ForThisPc();
            d.NobodySignedInNow = delegate { return SmartSignalsReader.CurrentSignedIn().Count == 0; };
            // 1.3: security advisories, BIOS settings, AutoRollback.
            d.Advisories = delegate (ScanResult scan)
            {
                return AdvisoryService.Build(scan, AdvisoryService.NewFetcher(), AdvisoryOptions.FromPolicy(), CancellationToken.None);
            };
            d.SecurityFixesSkipWait = delegate { return Policy.SecurityFixesSkipWait; };
            d.SecuritySkipWaitCvss = delegate { return Policy.SecuritySkipWaitCvss; };
            d.SecureBootInfo = SecureBootCertService.AgentInfo; // 1.4 (A)
            d.SecureBootStart = SecureBootCertService.StartForAgent;
            d.BiosInfo = BiosInfo;
            d.BiosEnforce = delegate (DeviceInfo device, Action<string> say)
            {
                BiosApplyOutcome o = BiosSettingsService.EnforceBeforeRestart(device != null ? device.Vendor : Vendor.Unknown, CancellationToken.None, say);
                return o == null ? null : o.Text;
            };
            d.BiosMayAskRestart = delegate (string signature) { return SmartBiosAsks.Take(System.IO.Path.Combine(SmartPaths.Root, SmartBiosAsks.FileName), signature); };
            d.AutoRollback = delegate (HealthFinding h, SmartState state)
            {
                if (!Policy.AutoRollback) return null;
                return RollbackCli.NewService(new StateHolds(state)).AutoRollbackFor(h, Wiring.NewHistory());
            };
            // 1.4 (B, fleet hold): the hold feed of the policy HoldFeed; this PC reports what it installed and what failed (hf=, hi=).
            d.HoldFeed = delegate { return HoldFeedClient.ForThisPc(log).Read(Policy.HoldFeed, Policy.HoldFeedMaxAgeDays); };
            d.HoldFeedSet = delegate { return !string.IsNullOrWhiteSpace(Policy.HoldFeed); }; // 1.6 (P)
            // 1.5 (A): the approval list of the policy ApprovalFeed.
            d.ApprovalFeed = delegate { return ApprovalFeedClient.ForThisPc(log).Read(Policy.ApprovalFeed, Policy.ApprovalFeedMaxAgeDays); };
            FleetHoldStatus.History = delegate { return Wiring.NewHistory().Read(1000); };
            // 1.5 (B1): the fleet report: kept on the PC and sent to the place of the policy StatusDrop.
            d.StatusDrop = delegate (FleetReport report)
            {
                SmartPaths.Ensure();
                StatusDropWriter.ForThisPc(log).Run(report);
            };
            d.RecentHistory = delegate { return Wiring.NewHistory().Read(1000); };
            d.Log = log;
            return d;
        }

        // The BIOS settings of this PC against the policy. Null when no value is configured or the BIOS has no interface.
        static SmartBiosInfo BiosInfo(DeviceInfo device)
        {
            if (device == null || device.Vendor == Vendor.Unknown) return null;
            if (BiosSettingsService.DesiredSource().Count == 0) return null;
            BiosReport rep = BiosSettingsService.Report(device.Vendor, null);
            if (rep == null || rep.Error != null || rep.NotSupported) return null;
            SmartBiosInfo i = new SmartBiosInfo();
            i.HasPolicy = true;
            i.Differing = rep.Differing;
            i.Changes = rep.Plan != null ? rep.Plan.Changes.Count : 0;
            i.Enforce = rep.Enforce;
            i.Signature = SmartBiosAsks.SignatureOf(rep.Plan);
            return i;
        }

        // A rollback's hold goes into the state of this run, so the agent's own save keeps it.
        sealed class StateHolds : IRollbackHolds
        {
            readonly SmartState state;
            public StateHolds(SmartState state) { this.state = state; }

            public string AddHold(string vendorName, string updateId)
            {
                if (string.IsNullOrEmpty(updateId)) return "The update has no id, so no hold was written.";
                string key = RollbackHolds.KeyOf(vendorName, updateId);
                foreach (string h in state.LocalHolds)
                    if (string.Equals(h, key, StringComparison.OrdinalIgnoreCase)) return null;
                state.LocalHolds.Add(key);
                return null;
            }
        }

        // Vendor installer restarts that were stopped in the last 30 days, from the history.
        static int BlockedRestarts(DateTime now)
        {
            int n = 0;
            try
            {
                foreach (HistoryEntry e in Wiring.NewHistory().Read(2000))
                    if (e != null && e.Id == VendorRestartRules.HistoryId && e.Time >= now.AddDays(-30)) n++;
            }
            catch (Exception) { }
            return n;
        }

        // A user chose "Restart now" in the last 15 minutes: the restart that follows is theirs, the watch leaves it alone.
        static bool UserAskedRestart()
        {
            try
            {
                string folder = SmartPaths.UsersFolder;
                if (!Directory.Exists(folder)) return false;
                DateTime now = DateTime.Now;
                foreach (string file in Directory.GetFiles(folder, "*.json"))
                {
                    string sid = Path.GetFileNameWithoutExtension(file);
                    if (!SmartPaths.IsSid(sid)) continue;
                    string err;
                    UserChoice c = SmartStateStore.LoadChoice(file, now, sid, out err);
                    // Only the one user who is signed in can ask for a restart; with two (or an unknown) it is not honoured.
                    List<string> signed = SmartSignalsReader.CurrentSignedIn();
                    if (signed.Count != 1 || !string.Equals(signed[0], sid, StringComparison.OrdinalIgnoreCase)) continue;
                    if (c != null && c.Restart == SmartChoiceRules.RestartNow && now - c.WrittenAt <= TimeSpan.FromMinutes(SmartRestart.ChoiceNowMinutes)) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        // The PC and the catalog, all kinds that the policy allows (Smart updates choose their own kinds), cache allowed.
        static ScanResult Scan()
        {
            DeviceInfo device = Inventory.Read(null);
            CatalogSource src = Wiring.NewSource();
            Scanner s = Wiring.NewScanner();
            s.AllowedKinds = new List<UpdateKind> { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Other, UpdateKind.Bios };
            s.IncludeNotApplicable = false;
            ScanResult r = s.Scan(device, src, Wiring.NewProbe(), CancellationToken.None, null);
            if (r == null || !r.Supported || r.Error != null) return r;
            List<UpdateFinding> keep = new List<UpdateFinding>();
            foreach (UpdateFinding f in r.Findings)
            {
                if (f.Update == null) continue;
                if (f.Update.Kind == UpdateKind.Bios && Policy.DisableBiosUpdates) continue;
                if (f.Update.Kind != UpdateKind.Other && !Policy.AllowsKind(f.Update.Kind)) continue;
                if (f.Update.Kind == UpdateKind.Other && Policy.AllowedKindList != null) continue;
                keep.Add(f);
            }
            r.Findings = keep;
            PcService.Recount(r);
            return r;
        }
    }

    // The command line: /agent, /register, /unregister, /smartstatus, /smartreset holds.
    public static class SmartCli
    {
        public static int Run(CliMode mode, Action<string> say)
        {
            switch (mode)
            {
                case CliMode.Agent:
                    {
                        if (!Wiring.IsAdmin) { say("Smart updates run as SYSTEM or an administrator. Start PatchVice from an elevated prompt."); return PatchCli.ExitFailed; }
                        return SmartAgent.RunCycle(SmartAgentReal.Deps(say));
                    }
                case CliMode.Register:
                    {
                        if (!Wiring.IsAdmin) { say("Registering the tasks needs administrator rights."); return PatchCli.ExitFailed; }
                        string err = SmartTasks.ForThisPc().Register();
                        if (err != null) { say(err); return PatchCli.ExitFailed; }
                        say("The Smart updates tasks are registered.");
                        return PatchCli.ExitOk;
                    }
                case CliMode.Unregister:
                    {
                        if (!Wiring.IsAdmin) { say("Removing the tasks needs administrator rights."); return PatchCli.ExitFailed; }
                        // The uninstall of the MSI runs this: the copies of the agent go too (one that runs stays, it is not in the way).
                        try { ShadowCleanup.RemoveAdminCopies(new RealShadowFs(true), SmartPaths.RunFolder); }
                        catch (Exception) { }
                        string err = SmartTasks.ForThisPc().Unregister();
                        if (err != null) { say(err); return PatchCli.ExitFailed; }
                        say("The Smart updates tasks are removed.");
                        return PatchCli.ExitOk;
                    }
                case CliMode.SmartStatus:
                    {
                        SmartStatus s = SmartStateStore.LoadStatus(SmartPaths.StatusFile);
                        say(SmartStatusWriter.Describe(s, SmartSettingsReader.Read().Schedule));
                        SmartTaskStatus t = SmartTasks.ForThisPc().Status();
                        say("Tasks: agent " + (t.Agent ? "registered" : "not registered") + ", notices " + (t.Notices ? "registered" : "not registered") + ".");
                        foreach (string line in SmartVersionRules.Lines(SmartVersionRules.ReadHere(s), DateTime.Now)) say(line);
                        return PatchCli.ExitOk;
                    }
                case CliMode.RestartNotices:
                    {
                        if (!Wiring.IsAdmin) { say("Starting the notices needs administrator rights."); return PatchCli.ExitFailed; }
                        return SmartRestartNotices.RunHere(say);
                    }
                case CliMode.SmartReset:
                    {
                        if (!Wiring.IsAdmin) { say("Releasing the holds needs administrator rights."); return PatchCli.ExitFailed; }
                        List<string> released;
                        string err = SmartReset.ReleaseHoldsOnThisPc(out released);
                        if (err != null) { say(err); return PatchCli.ExitFailed; }
                        say(SmartReset.Describe(released));
                        return PatchCli.ExitOk;
                    }
                default:
                    return PatchCli.ExitFailed;
            }
        }
    }
}
