namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    // Vendor-specific work between the download and the run (the HP engine reads the CVA and builds the install line).
    public interface IVendorInstallPrep
    {
        CatalogUpdate Prepare(CatalogUpdate u, string dir, ICatalogSource src, CancellationToken c);
    }

    public sealed class InstallOptions
    {
        // The device as scanned; its RebootPending is used when the PC cannot be asked again.
        public DeviceInfo Device;
        public bool SuspendBitLocker = true;
        // Dell and others: passed with the package's PasswordArgument. Kept in memory only, never logged.
        public string BiosPassword;
        // HP: the .bin file made with HpqPswd, used for %PWDBIN%.
        public string BiosPasswordBinFile;
        public bool AllowBiosOnBattery;
        public int MinBatteryPercent = 30;
        // PatchVice never restarts the PC itself. With NoReboot an update that restarts the PC by itself is skipped.
        public bool NoReboot;
        // A package that restarts or shuts down the PC by itself (Lenovo reboot type 1 or 4) may run although NoReboot is on.
        // Smart updates set it only when nobody is signed in.
        public bool AllowPackageReboot;
        // Asked right before such a package runs (with AllowPackageReboot): false skips it. Null: AllowPackageReboot alone decides.
        public Func<bool> PackageRebootOk;
        // Stop vendor installers from restarting the PC: restart switches are taken out of the install command, and a restart that
        // an installer starts anyway is stopped (see RestartWatch).
        public bool BlockVendorRestarts;
        // Makes the watch for one install; the Installer gives it what to do when a restart was stopped. Null: no watch.
        public Func<Action<string>, RestartWatch> Watch;
        // 1.6 review: asked before each update of the list, and once more after its download, right before it installs. A text stops
        // the list: this update and the rest are skipped with it. Null (every manual install): never asked.
        public Func<string> StopBefore;
        // 1.6 (R): the CVE numbers the advisories of an update name, kept in the history of its install. Null: none are kept.
        public Func<CatalogUpdate, List<string>> Cves;
        // Asked right before a package whose script (.cmd or .bat) may restart the PC runs (BlockVendorRestarts on): true only in the
        // restart window with nobody signed in, or when the only signed-in user chose "Restart now". Null: such a script is refused.
        public Func<bool> ScriptRestartOk;
        // Policy DisableBiosUpdates.
        public bool DisableBiosUpdates;
        public bool IgnorePendingReboot;
        // The log of the run. Default: <LogFolder>\PatchVice-Install-<time>.log.
        public string LogFile;
        public string LogFolder;
        // Plan and log only: nothing is downloaded or run, and nothing goes to the history.
        public bool DryRun;
        public int DriverTimeoutMinutes = 30;
        // 0: wait for a BIOS or firmware flash however long it takes; stopping a flasher can leave the PC unable to start.
        public int BiosTimeoutMinutes = 0;
        // For the vendor hooks (HP reads the CVA through it).
        public ICatalogSource Source;
        public Dictionary<Vendor, IVendorInstallPrep> Prep = new Dictionary<Vendor, IVendorInstallPrep>();
        // Reads the installed version again right before each item runs (never install an older or the same version).
        // Null: the real Windows reader is used when the environment is the real one, no check in tests with fake environments.
        public IInstalledVersionReader VersionReader;
        // Waits between the reads that check what Windows uses after an install (milliseconds). Null: Thread.Sleep.
        public Action<int> Sleep;
    }

    public sealed class InstallProgress
    {
        public int Index;
        public int Count;
        public UpdateFinding Finding;
        // "Waiting", "Downloading", "Checking", "Preparing", "Unpacking", "Installing", "Done".
        public string Step;
        public int Percent;
        public string Message;
    }

    // Installs the chosen updates one by one: download, check, run, read the exit code. Writes a log and the history.
    public sealed class Installer
    {
        readonly Downloader downloader;
        readonly IProcessRunner runner;
        readonly IInstallEnvironment env;
        readonly History history;
        // The installs that wait for a restart. An item with an entry here is not installed again; a new SuccessReboot is written to it.
        // Null: no list (tests, demo).
        public PendingStore Pending;
        // 1.3 rollback (marked edit): notes the driver a device has before a driver, dock or firmware install. Null: nothing is noted.
        public IRollbackCapture Capture;

        public Installer(Downloader downloader, IProcessRunner runner, IInstallEnvironment env, History history)
        {
            if (downloader == null) throw new ArgumentNullException("downloader");
            this.downloader = downloader;
            this.runner = runner ?? new PatchProcess();
            this.env = env ?? new WindowsInstallEnvironment();
            this.history = history;
        }

        sealed class Run_
        {
            public InstallOptions O;
            public InstallLog Log;
            public Action<InstallProgress> Progress;
            public CancellationToken Cancel;
            public bool BitLockerSuspended;
            // A restart was already waiting when the run started; drivers and software finish with it.
            public bool PendingAtStart;
            public HashSet<string> Failed = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public int Index, Count;
            // 1.3 rollback: the driver that was there before, per finding.
            public Dictionary<UpdateFinding, RollbackRecord> Records = new Dictionary<UpdateFinding, RollbackRecord>();
        }

        public List<InstallOutcome> Run(List<UpdateFinding> items, InstallOptions o, Action<InstallProgress> progress, CancellationToken cancel)
        {
            if (o == null) o = new InstallOptions();
            List<InstallOutcome> outcomes = new List<InstallOutcome>();
            if (items == null || items.Count == 0) return outcomes;
            List<UpdateFinding> ordered = InstallerRules.Order(items);
            DateTime start = env.Now;
            string logFile = o.LogFile;
            if (string.IsNullOrEmpty(logFile))
                logFile = WinPath.Combine(o.LogFolder ?? ProgramDataAcl.Logs, "PatchVice-Install-" + start.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture) + ".log");
            Run_ r = new Run_();
            r.O = o; r.Progress = progress; r.Cancel = cancel; r.Count = ordered.Count;
            r.Log = new InstallLog(logFile);
            r.Log.SetSecret(o.BiosPassword);
            r.Log.Info("PatchVice install run on " + env.ComputerName + (o.DryRun ? " (dry run)" : "") + ": " + ordered.Count + " update(s).");
            foreach (UpdateFinding f in ordered)
                r.Log.Info("  " + Vendors.KindName(f.Update.Kind) + " " + f.Update.Id + " " + f.Update.Title + " " + f.Update.Version);

            // A restart that is already waiting blocks only BIOS and firmware: a flash on top of a half-finished change is the risk.
            // Drivers, software and docks install and finish with that same restart (managed PCs often have one waiting for days).
            if (!o.IgnorePendingReboot && !o.DryRun)
            {
                bool? pending = env.RebootPending();
                if (pending == null && o.Device != null) pending = o.Device.RebootPending;
                if (pending == true)
                {
                    List<UpdateFinding> keep = new List<UpdateFinding>();
                    foreach (UpdateFinding f in ordered)
                    {
                        if (InstallerRules.BlockedByPendingRestart(f.Update.Kind))
                        {
                            string msg = InstallerRules.PendingRestartBlockText(f.Update.Kind);
                            r.Log.Error(f.Update.Title + ": " + msg);
                            outcomes.Add(Finish(r, f, Begin(f), InstallResult.Failed, 0, msg, false));
                        }
                        else keep.Add(f);
                    }
                    if (keep.Count > 0) r.Log.Info("A restart is already waiting on this PC. Drivers and software install now and finish with that restart.");
                    ordered = keep;
                    r.Count = ordered.Count;
                    r.PendingAtStart = true;
                }
            }

            bool stopped = false;
            bool cancelled = false;
            string stopReason = null;
            for (int i = 0; i < ordered.Count; i++)
            {
                UpdateFinding f = ordered[i];
                r.Index = i + 1;
                if (stopped)
                {
                    outcomes.Add(Finish(r, f, Begin(f), cancelled ? InstallResult.Cancelled : InstallResult.Skipped, 0, stopReason, cancelled));
                    continue;
                }
                if (cancel.IsCancellationRequested)
                {
                    stopped = true;
                    cancelled = true;
                    stopReason = "Cancelled before it started.";
                    outcomes.Add(Finish(r, f, Begin(f), InstallResult.Cancelled, 0, stopReason, true));
                    continue;
                }
                string stop = StopText(o); // 1.6 review
                if (stop != null)
                {
                    stopped = true;
                    stopReason = stop;
                    outcomes.Add(Finish(r, f, Begin(f), InstallResult.Skipped, 0, stopReason, false));
                    continue;
                }
                InstallOutcome oc;
                try { oc = One(r, f); }
                catch (OperationCanceledException)
                {
                    oc = Finish(r, f, Begin(f), InstallResult.Cancelled, 0, "Cancelled.", true);
                }
                catch (Exception ex)
                {
                    r.Log.Error("Unexpected error: " + ex);
                    oc = Finish(r, f, Begin(f), InstallResult.Failed, 0, "Unexpected error: " + ex.Message, true);
                }
                outcomes.Add(oc);
                if (oc.Result == InstallResult.Failed || oc.Result == InstallResult.HashMismatch || oc.Result == InstallResult.Cancelled)
                    r.Failed.Add(f.Update.Id ?? "");
                if (oc.Result == InstallResult.Cancelled) { stopped = true; cancelled = true; stopReason = "Cancelled before it started."; }
                else if (oc.Result == InstallResult.RebootInitiated) { stopped = true; stopReason = "Not run: the PC is restarting. Run PatchVice again after the restart."; }
            }
            r.Log.Info("Run finished: " + Summary(outcomes));
            return outcomes;
        }

        // 1.6 review
        static string StopText(InstallOptions o)
        {
            if (o.StopBefore == null) return null;
            try { return o.StopBefore(); }
            catch (Exception) { return null; }
        }

        static string Summary(List<InstallOutcome> l)
        {
            int ok = 0, reboot = 0, bad = 0, other = 0;
            foreach (InstallOutcome o in l)
            {
                if (o.Result == InstallResult.Success) ok++;
                else if (o.RebootNeeded) reboot++;
                else if (o.Result == InstallResult.Failed || o.Result == InstallResult.HashMismatch || o.Result == InstallResult.Cancelled) bad++;
                else other++;
            }
            return ok + " installed, " + reboot + " need a restart, " + bad + " failed, " + other + " other.";
        }

        InstallOutcome Begin(UpdateFinding f)
        {
            InstallOutcome o = new InstallOutcome();
            o.Finding = f;
            o.Started = env.Now;
            return o;
        }

        // Sets the end of an outcome, logs it, and (not for a dry run) writes the history.
        InstallOutcome Finish(Run_ r, UpdateFinding f, InstallOutcome o, InstallResult result, int exitCode, string message, bool record)
        {
            o.Finding = f;
            o.Result = result;
            o.ExitCode = exitCode;
            // The message goes to the history and the screen; it never carries the password.
            message = InstallerRules.Mask(message, r.O.BiosPassword);
            if (r.PendingAtStart && (result == InstallResult.SuccessReboot || result == InstallResult.Success) && message != null && message.IndexOf("already waiting", StringComparison.Ordinal) < 0)
                message = message.TrimEnd() + InstallerRules.PendingRestartNote;
            o.Message = message;
            o.Ended = env.Now;
            o.LogFile = r.Log.FilePath;
            string line = (f.Update.Id ?? "") + ": " + result + ". " + message;
            if (result == InstallResult.Failed || result == InstallResult.HashMismatch) r.Log.Error(line);
            else r.Log.Info(line);
            if (!r.O.DryRun && history != null && result != InstallResult.Skipped)
            {
                HistoryEntry e = History.FromOutcome(env.ComputerName, o);
                // 1.3 rollback (marked edit): the earlier driver goes into a finished install's entry.
                RollbackRecord rec;
                if (o.Success && r.Records.TryGetValue(f, out rec)) e.Rollback = rec;
                // 1.6 (R): the advisories are only known now, so their numbers are kept with a finished install.
                if (o.Success && r.O.Cves != null)
                {
                    try { e.Cves = r.O.Cves(f.Update); }
                    catch (Exception) { e.Cves = null; }
                }
                history.Append(e);
            }
            Report(r, f, "Done", 100, message);
            return o;
        }

        void Report(Run_ r, UpdateFinding f, string step, int percent, string message)
        {
            if (r.Progress == null) return;
            InstallProgress p = new InstallProgress();
            p.Index = r.Index; p.Count = r.Count; p.Finding = f; p.Step = step; p.Percent = percent; p.Message = message;
            try { r.Progress(p); } catch (Exception) { }
        }

        InstallOutcome One(Run_ r, UpdateFinding f)
        {
            InstallOptions o = r.O;
            CatalogUpdate u = f.Update;
            InstallOutcome oc = Begin(f);
            r.Log.Info("--- " + Vendors.KindName(u.Kind) + " " + u.Id + " " + u.Title + " (" + (f.InstalledVersion ?? "?") + " -> " + (u.Version ?? "?") + ")");

            // Installed already, waiting for the restart that makes Windows use it.
            string waiting = WaitsForRestart(f);
            if (waiting != null) return Finish(r, f, oc, InstallResult.Skipped, 0, waiting, false);

            // A package this one needs has failed.
            if (u.Requires != null)
                foreach (string req in u.Requires)
                    if (r.Failed.Contains(req))
                        return Finish(r, f, oc, InstallResult.Skipped, 0, "Not run: it needs " + req + ", which did not install.", false);

            if (o.NoReboot && !o.AllowPackageReboot && (u.Reboot == RebootBehavior.PackageReboots || u.Reboot == RebootBehavior.Shutdown))
                return Finish(r, f, oc, InstallResult.Skipped, 0, "Not run: this package restarts the PC by itself and restarts are switched off.", false);
            if (o.NoReboot && o.AllowPackageReboot && o.PackageRebootOk != null && (u.Reboot == RebootBehavior.PackageReboots || u.Reboot == RebootBehavior.Shutdown))
            {
                bool ok = false;
                try { ok = o.PackageRebootOk(); }
                catch (Exception) { ok = false; }
                if (!ok) return Finish(r, f, oc, InstallResult.Skipped, 0, "Not run: this package restarts the PC by itself, and someone is signed in now.", false);
            }

            bool bios = u.Kind == UpdateKind.Bios;
            // BIOS and firmware (TPM, ME, Thunderbolt) flash the hardware: both need power and a BitLocker suspend.
            bool flash = bios || u.Kind == UpdateKind.Firmware;
            if (bios && o.DisableBiosUpdates)
                return Finish(r, f, oc, InstallResult.Skipped, 0, "BIOS updates are switched off by policy.", false);
            if (flash)
            {
                string power = InstallerRules.BiosPowerProblem(env.ReadPower(), o.MinBatteryPercent, o.AllowBiosOnBattery);
                if (power != null) return Finish(r, f, oc, InstallResult.Failed, 0, power, true);
            }
            if (!InstallerRules.PasswordUsable(o.BiosPassword) && u.PasswordArgument != null)
                return Finish(r, f, oc, InstallResult.Failed, 0, "The BIOS password has a character that cannot be passed on a command line (a space, a quote or a control character).", true);

            int timeoutMs = (flash ? o.BiosTimeoutMinutes : o.DriverTimeoutMinutes) * 60 * 1000;
            string dir = downloader.DirFor(u);
            string file = null;

            if (o.DryRun)
            {
                string mainFile = WinPath.Combine(dir, Downloader.FileNameFor(u.FileName, u.DownloadUrl));
                r.Log.Info("Dry run: would download " + u.DownloadUrl + " (" + u.Size + " bytes) to " + dir);
                Plan(r, u, flash, mainFile, dir);
                return Finish(r, f, oc, InstallResult.Skipped, 0, "Dry run: would install " + (u.Title ?? u.Id) + " " + (u.Version ?? "") + ".", false);
            }

            // Download and check.
            Report(r, f, "Downloading", 0, null);
            DownloadResult dl;
            try
            {
                dl = downloader.Download(u, delegate (DownloadProgress dp) { Report(r, f, "Downloading", dp.Percent, dp.FileName); }, r.Cancel);
            }
            catch (HashMismatchException ex)
            {
                return Finish(r, f, oc, InstallResult.HashMismatch, 0, ex.Message, true);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                return Finish(r, f, oc, InstallResult.Failed, 0, "Download failed: " + ex.Message, true);
            }
            dir = dl.Dir;
            file = dl.MainFile;
            r.Log.Info("Downloaded " + file + (dl.Reused ? " (already there, checksum matched)" : ""));
            Report(r, f, "Checking", 100, null);
            try { downloader.VerifyAgain(file, u); }
            catch (HashMismatchException ex) { return Finish(r, f, oc, InstallResult.HashMismatch, 0, ex.Message, true); }
            catch (Exception ex) { return Finish(r, f, oc, InstallResult.Failed, 0, "The file could not be checked: " + ex.Message, true); }

            // Vendor preparation.
            IVendorInstallPrep prep;
            if (o.Prep != null && o.Prep.TryGetValue(u.Vendor, out prep) && prep != null)
            {
                Report(r, f, "Preparing", 100, null);
                try
                {
                    CatalogUpdate p = prep.Prepare(u, dir, o.Source, r.Cancel);
                    if (p != null) u = p;
                }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex)
                {
                    return Finish(r, f, oc, InstallResult.Failed, 0, "The package could not be prepared: " + ex.Message, true);
                }
            }
            if (string.IsNullOrEmpty(u.InstallCommand))
                return Finish(r, f, oc, InstallResult.Failed, 0, "The catalog gives no install command for this update.", true);

            // PatchVice only ever installs a strictly higher version: read what is installed now and compare once more.
            IInstalledVersionReader reader = o.VersionReader ?? (env as IInstalledVersionReader);
            if (reader == null) r.Log.Info("Version check before the install: not available here.");
            else
            {
                string now = null;
                try { now = reader.Read(f); }
                catch (OperationCanceledException) { throw; }
                catch (Exception ex) { r.Log.Warn("The installed version could not be read again: " + ex.Message); }
                string note;
                string refuse = NeverOlder.Check(f, now, out note);
                if (note != null) r.Log.Info(note);
                if (refuse != null) return Finish(r, f, oc, InstallResult.Skipped, 0, refuse, false);
            }

            string stop = StopText(o); // 1.6 review: a download can take long
            if (stop != null) return Finish(r, f, oc, InstallResult.Skipped, 0, stop, false);

            string logPath = WinPath.Combine(WinPath.GetDirectoryName(WinPath.GetFullPath(r.Log.FilePath)), Downloader.SafeName(Vendors.Name(u.Vendor) + "-" + u.Id, "update") + "-" + env.Now.ToString("HHmmss", CultureInfo.InvariantCulture) + ".log");

            string suffix = "";
            bool suspendedNow = false;
            if (flash)
            {
                bool before = r.BitLockerSuspended;
                string bl = SuspendBitLocker(r, u);
                if (bl != null && bl.StartsWith("FAIL:", StringComparison.Ordinal))
                    return Finish(r, f, oc, InstallResult.Failed, 0, bl.Substring(5), true);
                if (bl != null) suffix = " " + bl;
                // Only the update that suspended BitLocker turns it on again; an earlier BIOS of this run may be waiting for its restart.
                suspendedNow = !before && r.BitLockerSuspended;
            }

            // From here on BitLocker is turned on again unless the update was staged.
            bool staged = false;
            FileStream held = null;
            try
            {
                // The checked file is held open (others may only read it) until the installer has ended, so it cannot be
                // swapped between the check and the run.
                held = downloader.OpenVerified(file, f.Update);

                // Unpack, then install.
                if (!string.IsNullOrEmpty(u.ExtractCommand))
                {
                    Report(r, f, "Unpacking", 100, null);
                    string real = InstallerRules.Substitute(u.ExtractCommand, file, dir, logPath, null, null);
                    ProcessResult xr = Execute(r, real, real, dir, timeoutMs, r.Cancel);
                    if (xr.Cancelled) throw new OperationCanceledException();
                    if (!xr.Started) return Finish(r, f, oc, InstallResult.Failed, 0, "The package could not be unpacked: " + xr.Error, true);
                    if (xr.TimedOut) return Finish(r, f, oc, InstallResult.Failed, 0, "Unpacking took too long and was stopped.", true);
                    if (xr.ExitCode != 0) return Finish(r, f, oc, InstallResult.Failed, xr.ExitCode, "The package could not be unpacked (exit code " + xr.ExitCode + ").", true);
                }

                string template = u.InstallCommand;
                if (o.BlockVendorRestarts)
                {
                    List<string> changes = new List<string>();
                    template = VendorRestartRules.Neutralize(template, u.Vendor, changes);
                    if (changes.Count > 0) r.Log.Info("The install command was changed so the installer does not restart the PC: " + string.Join(", ", changes.ToArray()) + ".");
                }
                string pwdText = null;
                string binText = null;
                if (!string.IsNullOrEmpty(u.PasswordArgument))
                {
                    bool wantsText = u.PasswordArgument.IndexOf("%PASSWORD%", StringComparison.OrdinalIgnoreCase) >= 0;
                    bool wantsBin = u.PasswordArgument.IndexOf("%PWDBIN%", StringComparison.OrdinalIgnoreCase) >= 0;
                    if (wantsText && !string.IsNullOrEmpty(o.BiosPassword)) { template += " " + u.PasswordArgument; pwdText = o.BiosPassword; }
                    else if (wantsBin && !string.IsNullOrEmpty(o.BiosPasswordBinFile) && File.Exists(o.BiosPasswordBinFile)) { template += " " + u.PasswordArgument; binText = o.BiosPasswordBinFile; }
                    else if (!string.IsNullOrEmpty(o.BiosPassword) || !string.IsNullOrEmpty(o.BiosPasswordBinFile))
                        r.Log.Warn("A BIOS password was given, but this package takes it in another form; it was not used.");
                }
                else if (bios && (!string.IsNullOrEmpty(o.BiosPassword) || !string.IsNullOrEmpty(o.BiosPasswordBinFile)))
                    r.Log.Warn("A BIOS password was given, but this package cannot take one; it was not used.");

                string cmd = InstallerRules.Substitute(template, file, dir, logPath, pwdText, binText);
                // A script that restarts the PC (a .cmd or .bat wrapper with shutdown /r, or HpFirmwareUpdRec -r) is read before it runs.
                bool packageRestarts = o.AllowPackageReboot && (u.Reboot == RebootBehavior.PackageReboots || u.Reboot == RebootBehavior.Shutdown);
                bool scriptRestartAllowed = false;
                if (o.BlockVendorRestarts && !packageRestarts)
                {
                    string refused = CheckScript(r, cmd, dir, o, out scriptRestartAllowed);
                    if (refused != null) return Finish(r, f, oc, InstallResult.Failed, 0, refused, true);
                }
                string shown = InstallerRules.Substitute(template, file, dir, logPath, pwdText == null ? null : "****", binText);
                // 1.3 rollback (marked edit): note the current driver (and copy it) before the new one goes in.
                if (Capture != null && !r.O.DryRun && (u.Kind == UpdateKind.Driver || u.Kind == UpdateKind.Dock || u.Kind == UpdateKind.Firmware))
                {
                    RollbackRecord before = Capture.Capture(f);
                    if (before != null) r.Records[f] = before;
                }
                Report(r, f, "Installing", 100, null);
                // A running installer is never stopped by Cancel: a BIOS or firmware flash must not be cut off. The run stops after it.
                ProcessResult pr;
                // A package that restarts the PC by itself and was allowed to (nobody signed in) is not watched: its restart is the plan.
                bool ownRestart = packageRestarts || scriptRestartAllowed;
                RestartWatch watch = o.BlockVendorRestarts && o.Watch != null && !ownRestart ? o.Watch(delegate (string package) { RestartStopped(r, package); }) : null;
                if (watch != null)
                {
                    string label = (u.Title ?? u.Id) + (string.IsNullOrEmpty(u.Version) ? "" : " " + u.Version);
                    pr = watch.Around(label, delegate { return Execute(r, cmd, shown, dir, timeoutMs, CancellationToken.None); });
                }
                else pr = Execute(r, cmd, shown, dir, timeoutMs, CancellationToken.None);
                oc.InstallerRan = pr.Started; // 1.6.2
                if (pr.Cancelled) throw new OperationCanceledException();
                if (!pr.Started) return Finish(r, f, oc, InstallResult.Failed, 0, "The installer could not start: " + pr.Error, true);
                if (pr.TimedOut) return Finish(r, f, oc, InstallResult.Failed, 0, "The installer took longer than " + (timeoutMs / 60000) + " minutes and was stopped.", true);
                string msg;
                InstallResult res = InstallerRules.MapExit(u, pr.ExitCode, out msg);
                if (res == InstallResult.Success || res == InstallResult.SuccessReboot)
                {
                    // Does Windows use the new version now? A driver often does only after a restart (BIOS is never checked here).
                    IInstalledVersionReader after = o.VersionReader ?? (env as IInstalledVersionReader);
                    if (after != null && InstallVerify.Applies(u.Kind))
                    {
                        Report(r, f, "Installing", 100, null);
                        Action<int> sleep = o.Sleep ?? new Action<int>(Thread.Sleep);
                        VerifyResult vr = InstallVerify.Check(f, res, msg, after, sleep, delegate { return r.Cancel.IsCancellationRequested; });
                        if (vr.Log != null) { if (vr.Warn) r.Log.Warn(vr.Log); else r.Log.Info(vr.Log); }
                        res = vr.Result;
                        msg = vr.Message;
                    }
                }
                if (res == InstallResult.Success || res == InstallResult.SuccessReboot || res == InstallResult.RebootInitiated)
                {
                    // A BIOS waits for the restart; firmware that needs none can have BitLocker back now.
                    staged = bios || res != InstallResult.Success;
                    msg += suffix;
                }
                if (res == InstallResult.SuccessReboot || res == InstallResult.RebootInitiated)
                {
                    env.MarkRebootPending("PatchVice " + u.Id);
                    RememberPending(r, f);
                }
                return Finish(r, f, oc, res, pr.ExitCode, msg, true);
            }
            catch (HashMismatchException ex)
            {
                return Finish(r, f, oc, InstallResult.HashMismatch, 0, ex.Message, true);
            }
            catch (IOException ex)
            {
                if (held != null) throw;
                return Finish(r, f, oc, InstallResult.Failed, 0, "The file could not be checked: " + ex.Message, true);
            }
            finally
            {
                if (held != null) held.Dispose();
                if (suspendedNow && !staged) ResumeBitLocker(r);
            }
        }

        // Null when the update may be installed; else why not: it was installed before and waits for the restart.
        string WaitsForRestart(UpdateFinding f)
        {
            const string text = "Installed already; waits for a restart.";
            if (f.RestartPending) return text;
            if (Pending == null) return null;
            try
            {
                string w;
                DateTime? boot = env.LastBootTime();
                foreach (PendingEntry e in Pending.Load(out w))
                    if (PendingStore.Matches(e, f.Update) && !PendingStore.Restarted(e, boot)) return text;
            }
            catch (Exception) { }
            return null;
        }

        void RememberPending(Run_ r, UpdateFinding f)
        {
            if (Pending == null || r.O.DryRun) return;
            try
            {
                string err = Pending.Add(PendingStore.For(f, env.Now, env.LastBootTime()));
                if (err != null) r.Log.Warn("The restart could not be noted for the next scan: " + err);
            }
            catch (Exception ex) { r.Log.Warn("The restart could not be noted for the next scan: " + ex.Message); }
        }

        // Null when the script of the command (if any) may run; else the reason it does not. allowed: the script restarts the PC and may.
        string CheckScript(Run_ r, string cmd, string dir, InstallOptions o, out bool allowed)
        {
            allowed = false;
            string script = VendorRestartRules.ScriptOf(cmd);
            if (script == null) return null;
            string path = WinPath.IsPathRooted(script) ? script : WinPath.Combine(dir, script);
            string text;
            try
            {
                if (!File.Exists(path)) return null;
                FileInfo fi = new FileInfo(path);
                if (fi.Length > 1024 * 1024) return VendorRestartRules.ScriptRestartMessage;
                text = File.ReadAllText(path);
            }
            catch (Exception) { return VendorRestartRules.ScriptRestartMessage; }
            if (!VendorRestartRules.ScriptMayRestart(text)) return null;
            bool ok = false;
            try { ok = o.ScriptRestartOk != null && o.ScriptRestartOk(); }
            catch (Exception) { ok = false; }
            if (!ok)
            {
                r.Log.Warn("The script " + WinPath.GetFileName(path) + " restarts the PC and is not run now.");
                return VendorRestartRules.ScriptRestartMessage;
            }
            r.Log.Info("The script " + WinPath.GetFileName(path) + " may restart the PC. It runs now: nobody else is affected.");
            allowed = true;
            return null;
        }

        // The watch stopped a restart that an installer started: the log and the history say so.
        void RestartStopped(Run_ r, string package)
        {
            string text = VendorRestartRules.StoppedText(package);
            r.Log.Warn(text + ".");
            if (history == null) return;
            HistoryEntry e = new HistoryEntry();
            e.Time = env.Now;
            e.Computer = env.ComputerName;
            e.Vendor = "";
            e.Id = VendorRestartRules.HistoryId;
            e.Title = text;
            e.Kind = "smart";
            e.Result = "Blocked";
            e.Message = text + ". The PC restarts when the restart window or the deadline comes.";
            e.LogFile = r.Log.FilePath;
            history.Append(e);
        }

        void Plan(Run_ r, CatalogUpdate u, bool bios, string file, string dir)
        {
            string log = WinPath.Combine(WinPath.GetDirectoryName(WinPath.GetFullPath(r.Log.FilePath)), "item.log");
            if (bios)
            {
                if (r.O.SuspendBitLocker && !InstallerRules.ExtraTrue(u, "SuspendsBitLocker"))
                    r.Log.Info("Dry run: would suspend BitLocker on " + env.SystemDrive + " for 2 restarts.");
            }
            if (!string.IsNullOrEmpty(u.ExtractCommand)) r.Log.Info("Dry run: unpack: " + InstallerRules.Substitute(u.ExtractCommand, file, dir, log, null, null));
            string template = u.InstallCommand ?? "(set after the download)";
            if (!string.IsNullOrEmpty(u.PasswordArgument) && (!string.IsNullOrEmpty(r.O.BiosPassword) || !string.IsNullOrEmpty(r.O.BiosPasswordBinFile)))
                template += " " + u.PasswordArgument;
            r.Log.Info("Dry run: install: " + InstallerRules.Substitute(template, file, dir, log, "****", r.O.BiosPasswordBinFile));
        }

        // Returns null (nothing done), a plain sentence to add to the message, or "FAIL:<message>".
        string SuspendBitLocker(Run_ r, CatalogUpdate u)
        {
            if (!r.O.SuspendBitLocker) return null;
            if (InstallerRules.ExtraTrue(u, "SuspendsBitLocker"))
            {
                r.Log.Info("The package suspends BitLocker itself.");
                return null;
            }
            if (r.BitLockerSuspended) return "BitLocker was suspended for 2 restarts.";
            bool? on = env.BitLockerOn();
            if (on == false)
            {
                r.Log.Info("BitLocker protection is off on " + env.SystemDrive + "; nothing to suspend.");
                return null;
            }
            string exe = env.SystemTool("manage-bde.exe");
            string args = "-protectors -disable " + env.SystemDrive + " -RebootCount 2";
            r.Log.Info("Suspending BitLocker: " + exe + " " + args);
            ProcessResult pr = runner.Run(exe, args, null, 120000, r.Cancel, delegate (string line) { r.Log.Info("  " + line); });
            if (pr.Cancelled) throw new OperationCanceledException();
            if (pr.Started && !pr.TimedOut && pr.ExitCode == 0)
            {
                r.BitLockerSuspended = true;
                r.Log.Info("BitLocker is suspended for 2 restarts.");
                return "BitLocker was suspended for 2 restarts.";
            }
            string why = pr.Started ? "exit code " + pr.ExitCode : pr.Error;
            if (on == true)
            {
                r.Log.Error("BitLocker could not be suspended (" + why + "). The BIOS update was not started.");
                return "FAIL:BitLocker could not be suspended (" + why + "), so the BIOS update did not start. After a BIOS change the PC would ask for the recovery key.";
            }
            r.Log.Warn("BitLocker could not be suspended (" + why + "); its state is not known, so the update goes on.");
            return null;
        }

        void ResumeBitLocker(Run_ r)
        {
            try
            {
                string exe = env.SystemTool("manage-bde.exe");
                r.Log.Info("The BIOS update was not staged; turning BitLocker protection on again.");
                runner.Run(exe, "-protectors -enable " + env.SystemDrive, null, 120000, CancellationToken.None, delegate (string line) { r.Log.Info("  " + line); });
                r.BitLockerSuspended = false;
            }
            catch (Exception ex) { r.Log.Warn("BitLocker could not be turned on again: " + ex.Message); }
        }

        // Runs a command line in the package folder. real is run, shown is logged (the password masked).
        ProcessResult Execute(Run_ r, string real, string shown, string dir, int timeoutMs, CancellationToken cancel)
        {
            string exe, args, sexe, sargs;
            PatchProcessRules.Split(real, out exe, out args);
            PatchProcessRules.Split(shown, out sexe, out sargs);
            exe = env.SystemTool(exe);
            // A program of the package folder (setup.exe after unpacking) is found there, not on the search path.
            if (!WinPath.IsPathRooted(exe))
            {
                string local = WinPath.Combine(dir, exe);
                if (File.Exists(local)) exe = local;
            }
            r.Log.Info("Run: \"" + exe + "\" " + sargs);
            ProcessResult pr = runner.Run(exe, args, dir, timeoutMs, cancel, delegate (string line) { r.Log.Info("  " + line); });
            if (pr.Started) r.Log.Info("Exit code " + pr.ExitCode + (pr.TimedOut ? " (stopped after the time limit)" : "") + (pr.Cancelled ? " (cancelled)" : ""));
            else r.Log.Error("Did not start: " + pr.Error);
            return pr;
        }
    }
}
