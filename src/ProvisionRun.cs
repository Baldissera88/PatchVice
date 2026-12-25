namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Threading;

    // Installs one update of a provisioning run. The real one wraps Installer; tests give a fake.
    public interface IProvisionInstaller
    {
        InstallOutcome InstallOne(UpdateFinding f, InstallOptions o);
    }

    public sealed class InstallerProvisionInstaller : IProvisionInstaller
    {
        readonly Installer inst;
        public InstallerProvisionInstaller(Installer inst) { this.inst = inst; }

        public InstallOutcome InstallOne(UpdateFinding f, InstallOptions o)
        {
            List<UpdateFinding> one = new List<UpdateFinding>();
            one.Add(f);
            List<InstallOutcome> l = inst.Run(one, o, null, CancellationToken.None);
            return l.Count > 0 ? l[0] : null;
        }
    }

    public sealed class ProvisionDeps
    {
        public IProvisionSystem Sys;
        // Null when there is no task sequence.
        public ITsEnvironment Ts;
        // Device, catalog source, scanner, probe, prep and policy come from the command line deps.
        public CliDeps Cli;
        public Func<IProvisionInstaller> Installer;
        // The install options of the run (BitLocker suspend, vendor restarts blocked). Null: plain options.
        public Func<DeviceInfo, ICatalogSource, InstallOptions> Options;
        // 1.3: right before the restart that the caller makes (exit code 3010): writes BIOS settings when the policy BiosSettingsEnforce
        // is 1. Returns the outcome text or null. Null: not used. A failure is logged and never changes the exit code.
        public Func<DeviceInfo, Action<string>, string> BiosEnforce;
        // 1.6.2: whether the PC has a network, and the pause between two looks. Null: the wait after a network driver is left out.
        public Func<bool> NetworkUp;
        public Action<int> Sleep;
        public Action<string> Say;
        public string Version;
        public int DefaultTimeoutMinutes = Policy.ProvisionTimeoutDefault;
        public int DefaultMaxSizeMb = Policy.ProvisionMaxSizeDefault;
    }

    // PatchVice.exe /provision: bring BIOS, firmware, drivers (and docks, software when asked) current before the user gets the PC.
    public static class ProvisionRun
    {
        public static int Run(string[] args, ProvisionDeps d)
        {
            Action<string> say = d.Say ?? new Action<string>(Console.WriteLine);
            ProvisionArgs a = ProvisionArgs.Parse(args, d.DefaultTimeoutMinutes, d.DefaultMaxSizeMb);
            if (a.Error != null)
            {
                say("PatchVice: " + a.Error);
                say("Use: PatchVice.exe /provision [/kind bios,driver,firmware,dock,software] [/nobios] [/timeout <minutes>] [/maxsize <MB>] [/log <file>]");
                return ProvisionRules.ExitFailed;
            }
            IProvisionSystem sys = d.Sys;
            ProvisionContext ctx = ProvisionContext.Detect(sys, d.Ts);
            ProvisionLog log = new ProvisionLog(ctx.LogFiles(a.LogFile), sys, say);
            DateTime start = sys.Now;
            string version = d.Version ?? AppInfo.Version;
            log.Info("PatchVice " + version + " provisioning mode on " + Environment.MachineName + ". Context: " + ctx.Name
                + (ctx.Esp ? " (enrollment tracking found, provisioning not completed" + (ctx.FirstSyncPending ? ", first sync running" : "") + ")" : "")
                + ". Time budget " + a.TimeoutMinutes + " min, size cap " + a.MaxSizeMb + " MB per item.");

            if (ctx.WinPe)
            {
                log.Error("PatchVice cannot run in Windows PE. Run it in the full Windows part of the task sequence, after the first restart.");
                log.Copy();
                return ProvisionRules.ExitWinPe;
            }
            if (!sys.IsAdmin)
            {
                log.Error("Provisioning needs administrator rights. Run it as the system account (Intune, Configuration Manager) or from an elevated prompt.");
                log.Copy();
                return ProvisionRules.ExitFailed;
            }

            ProvisionRecord rec = new ProvisionRecord();
            rec.Version = version;
            rec.Context = ctx.Name;
            CliPolicy policy = d.Cli.Policy ?? new CliPolicy();
            if (policy.ReadOnly)
            {
                log.Warn("Read only mode is on (policy), so nothing is installed.");
                return Finish(d, ctx, log, rec, start, ProvisionResult.Partial, "Read only mode (policy)", false);
            }
            List<UpdateKind> kinds = ProvisionRules.Kinds(a, policy);
            if (kinds.Count == 0)
            {
                log.Info("No kind of update is chosen or allowed, so there is nothing to do.");
                return Finish(d, ctx, log, rec, start, ProvisionResult.Done, "No kind of update chosen", false);
            }
            log.Info("Kinds: " + KindList(kinds) + ".");

            DeviceInfo device;
            try { device = d.Cli.ReadDevice(); }
            catch (Exception ex)
            {
                log.Error("This PC could not be read: " + ex.Message);
                return Finish(d, ctx, log, rec, start, ProvisionResult.Partial, "PC could not be read", false);
            }

            ScanResult scan;
            ICatalogSource src;
            try
            {
                src = d.Cli.Source();
                Scanner scanner = d.Cli.Scanner();
                scanner.AllowedKinds = kinds;
                scanner.IncludeNotApplicable = false;
                IDeviceProbe probe = d.Cli.Probe != null ? d.Cli.Probe() : new DeviceProbe();
                scan = scanner.Scan(device, src, probe, CancellationToken.None, delegate (string s) { log.Info(s); });
            }
            catch (Exception ex)
            {
                log.Error("The scan failed: " + ex.Message + " Smart updates will try again later.");
                return Finish(d, ctx, log, rec, start, ProvisionResult.Partial, "Scan failed", false);
            }
            if (!scan.Supported)
            {
                // Not an error: a PC of another make must not fail the Enrollment Status Page.
                log.Info((scan.UnsupportedReason ?? "This PC is not supported.") + " Nothing to do; exit code 0 so that provisioning goes on.");
                return Finish(d, ctx, log, rec, start, ProvisionResult.Done, "PC not supported: " + (scan.UnsupportedReason ?? "no vendor catalog"), false);
            }
            if (scan.Error != null)
            {
                log.Error(scan.Error + " Smart updates will try again later.");
                return Finish(d, ctx, log, rec, start, ProvisionResult.Partial, "Catalog not available", false);
            }

            List<UpdateFinding> items = ProvisionRules.Order(scan.Findings, kinds);
            bool waitingRestart = scan.RestartCount > 0;
            log.Info(items.Count + " update(s) available" + (waitingRestart ? "; " + scan.RestartCount + " installed earlier and waiting for a restart" : "") + ".");
            foreach (UpdateFinding f in items)
                log.Info("  " + Vendors.KindName(f.Update.Kind) + " " + f.Update.Id + " " + f.Update.Title + " " + f.Update.Version + " (" + Mb(f.Update.Size) + ")");

            bool? pending = null;
            try { pending = sys.RebootPending; } catch (Exception) { }
            if (pending == null && device != null) pending = device.RebootPending;
            bool fresh = ProvisionRules.FreshBoot(sys.Now, sys.LastBoot);
            bool flashBlocked = ProvisionRules.FlashBlocked(pending, fresh);
            if (pending == true)
                log.Info(flashBlocked ? "A restart is already waiting. BIOS and firmware wait for it; drivers go on."
                    : "A restart is waiting, but this PC started less than " + ProvisionRules.FreshBootMinutes + " minutes ago, so BIOS and firmware may go on.");

            InstallOptions o = d.Options != null ? d.Options(device, src) : new InstallOptions();
            o.Device = device;
            o.Source = src;
            o.NoReboot = true;
            o.AllowPackageReboot = false;
            o.IgnorePendingReboot = true;
            o.LogFile = log.FilePath;
            o.SuspendBitLocker = true;
            o.DisableBiosUpdates = policy.DisableBiosUpdates;
            IProvisionInstaller installer = d.Installer();

            int installed = 0, failed = 0, skipped = 0;
            bool flashFailed = false, restart = waitingRestart, skippedByRun = false;
            HashSet<string> failedIds = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            bool stop = false;
            string stopWhy = null;
            foreach (UpdateFinding f in items)
            {
                CatalogUpdate u = f.Update;
                string what = Vendors.KindName(u.Kind) + " " + (u.Title ?? u.Id);
                if (stop) { skipped++; skippedByRun = true; log.Info("Skipped " + what + ": " + stopWhy); continue; }
                if (ProvisionRules.OutOfTime(start, sys.Now, a.TimeoutMinutes))
                {
                    stop = true;
                    stopWhy = "the time budget of " + a.TimeoutMinutes + " minutes is used. Smart updates install the rest later.";
                    log.Warn("Stopping: " + stopWhy);
                    skipped++; skippedByRun = true; log.Info("Skipped " + what + ": " + stopWhy);
                    continue;
                }
                if (ProvisionRules.OverSizeCap(u, a.MaxSizeMb))
                {
                    log.Warn("Skipped " + what + ": " + Mb(u.Size) + " is over the size cap of " + a.MaxSizeMb + " MB.");
                    skipped++; skippedByRun = true;
                    continue;
                }
                if (ProvisionRules.IsFlash(u.Kind) && flashBlocked)
                {
                    log.Warn("Skipped " + what + ": a restart is already waiting. Restart first, then run PatchVice again.");
                    skipped++; skippedByRun = true; restart = true;
                    continue;
                }
                string missing = MissingRequirement(u, failedIds);
                if (missing != null)
                {
                    log.Warn("Skipped " + what + ": it needs " + missing + ", which failed.");
                    skipped++; skippedByRun = true;
                    continue;
                }
                log.Info("Installing " + what + " " + (u.Version ?? "") + ".");
                InstallOutcome oc;
                try { oc = installer.InstallOne(f, o); }
                catch (Exception ex)
                {
                    log.Error(what + ": unexpected error: " + ex.Message);
                    oc = new InstallOutcome();
                    oc.Finding = f;
                    oc.Result = InstallResult.Failed;
                    oc.InstallerRan = true; // not known, so the careful answer
                    oc.Message = ex.Message;
                }
                if (oc == null) { skipped++; continue; }
                if (ProvisionRules.Failed(oc.Result))
                {
                    if (ProvisionRules.IsFlash(u.Kind) && ProvisionRules.IsPowerProblem(oc.Message))
                    {
                        log.Warn(what + ": " + oc.Message + " Not installed now; Smart updates try again later.");
                        skipped++; skippedByRun = true;
                        continue;
                    }
                    // 1.6.2: nothing was flashed (a download that failed, a file that did not match): no reason to stop the setup of the PC.
                    if (ProvisionRules.IsFlash(u.Kind) && !oc.InstallerRan)
                    {
                        log.Warn(what + ": " + oc.Message + " Nothing was flashed. Smart updates try again later.");
                        skipped++; skippedByRun = true;
                        failedIds.Add(u.Id ?? "");
                        continue;
                    }
                    failed++;
                    failedIds.Add(u.Id ?? "");
                    if (ProvisionRules.IsFlash(u.Kind)) flashFailed = true;
                    log.Error(what + " failed: " + oc.Message);
                }
                else if (ProvisionRules.Installed(oc.Result))
                {
                    installed++;
                    // A flash is staged and runs at the next restart.
                    if (oc.RebootNeeded || ProvisionRules.IsFlash(u.Kind)) restart = true;
                    log.Info(what + ": " + oc.Result + ". " + oc.Message);
                    if (oc.Result == InstallResult.RebootInitiated) { stop = true; stopWhy = "the PC is restarting."; }
                }
                else
                {
                    skipped++;
                    log.Info(what + ": " + oc.Result + ". " + oc.Message);
                }
                if (oc.InstallerRan && ProvisionRules.IsNetworkDriver(f)) WaitForNetwork(d, log); // 1.6.2
            }

            rec.Installed = installed;
            rec.Failed = failed;
            rec.Skipped = skipped;
            ProvisionResult result = ProvisionRules.Decide(flashFailed, restart, failed > 0 || skippedByRun);
            if (result == ProvisionResult.RestartNeeded && d.BiosEnforce != null)
            {
                // The caller restarts the PC now: the BIOS settings of the policy are written right before (BitLocker is suspended once).
                try
                {
                    string t = d.BiosEnforce(device, delegate (string line) { log.Info(line); });
                    if (!string.IsNullOrEmpty(t)) log.Info("BIOS settings: " + t);
                }
                catch (Exception ex) { log.Warn("BIOS settings could not be written before the restart: " + ex.Message); }
            }
            return Finish(d, ctx, log, rec, start, result, null, restart);
        }

        // 1.6.2: a network driver drops the connection. The next download, and the setup of Windows itself, need it back.
        public const int NetworkWaitSeconds = 180;

        static void WaitForNetwork(ProvisionDeps d, ProvisionLog log)
        {
            if (d.NetworkUp == null || d.Sleep == null) return;
            for (int waited = 5; waited <= NetworkWaitSeconds; waited += 5)
            {
                d.Sleep(5000);
                bool up = false;
                try { up = d.NetworkUp(); }
                catch (Exception) { }
                if (!up) continue;
                log.Info("The network is there after the network driver (" + waited + " s).");
                return;
            }
            log.Warn("The network did not come back within " + NetworkWaitSeconds + " seconds after the network driver.");
        }

        // Writes the result, sets the task sequence variable, copies the log and returns the exit code.
        static int Finish(ProvisionDeps d, ProvisionContext ctx, ProvisionLog log, ProvisionRecord rec, DateTime start, ProvisionResult result, string note, bool restart)
        {
            IProvisionSystem sys = d.Sys;
            rec.Result = result;
            rec.Note = note;
            rec.LastRun = sys.Now;
            rec.DurationSeconds = (int)Math.Max(0, (sys.Now - start).TotalSeconds);
            try { sys.WriteRecord(rec.ToValues()); }
            catch (Exception ex) { log.Warn("The result could not be written to the registry: " + ex.Message); }
            if (restart && d.Ts != null && !ctx.WinPe)
            {
                try { d.Ts.Set("SMSTSRebootRequested", "true"); log.Info("Task sequence: restart requested (SMSTSRebootRequested)."); }
                catch (Exception ex) { log.Warn("The task sequence variable could not be set: " + ex.Message); }
            }
            int code = ProvisionRules.ExitCode(result);
            log.Info("Result " + result + ": " + rec.Installed + " installed, " + rec.Failed + " failed, " + rec.Skipped + " skipped, " + rec.DurationSeconds.ToString(CultureInfo.InvariantCulture) + " s. Exit code " + code + ".");
            log.Copy();
            return code;
        }

        static string MissingRequirement(CatalogUpdate u, HashSet<string> failedIds)
        {
            if (u.Requires == null) return null;
            foreach (string r in u.Requires) if (failedIds.Contains(r)) return r;
            return null;
        }

        static string KindList(List<UpdateKind> kinds)
        {
            List<string> l = new List<string>();
            foreach (UpdateKind k in kinds) l.Add(Vendors.KindName(k).ToLowerInvariant());
            return string.Join(", ", l.ToArray());
        }

        static string Mb(long bytes)
        {
            if (bytes <= 0) return "size unknown";
            return (bytes / 1048576.0).ToString("0.#", CultureInfo.InvariantCulture) + " MB";
        }
    }
}
