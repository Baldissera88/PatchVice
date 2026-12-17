namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    public sealed class RollbackPlan
    {
        public bool Can;
        // Why not, in plain words (also set for a plan that can, when a note matters).
        public string Reason;
        public HistoryEntry Entry;
        public RollbackRecord Record;
        // The INF to install from: the driver store or the backup folder. Null when only Device Manager's backup is left.
        public string InfPath;
        public bool FromBackup;
        public bool DeviceManagerOnly;
        public List<string> Warnings = new List<string>();
    }

    public sealed class RollbackOutcome
    {
        public bool Success;
        public bool RestartNeeded;
        public bool NeedsConfirm;
        public bool UsedDeviceManager;
        public bool Automatic;
        public string Message;
        public List<string> Warnings = new List<string>();
        public HistoryEntry Entry;
    }

    // Puts the driver back that a device had before PatchVice installed another one. The one documented exception to "never older":
    // only by a person's explicit confirm, or by the AutoRollback policy. Pure orchestration; the Windows calls are behind interfaces.
    public sealed class RollbackService
    {
        public const string ResultName = "RolledBack";
        const string Marker = "rollback of ";

        readonly IDriverStore store;
        readonly IRollbackDriver driver;
        readonly History history;
        readonly IRollbackHolds holds;

        public Func<bool> ReadOnly = delegate { return Policy.ReadOnly; };
        public Func<bool> AutoRollbackOn = delegate { return Policy.AutoRollback; };
        public Func<DateTime> Now = delegate { return DateTime.Now; };
        public Func<string> ComputerName = delegate { return Environment.MachineName; };
        // A restart is needed: remember it (WindowsInstallEnvironment.MarkRebootPending).
        public Action<string> MarkRebootPending;
        public string StoreRoot = DriverStoreRules.StoreRoot();
        public string BackupRoot = DriverBackupStore.Root;

        public RollbackService(IDriverStore store, IRollbackDriver driver, History history, IRollbackHolds holds)
        {
            this.store = store;
            this.driver = driver;
            this.history = history;
            this.holds = holds;
        }

        public static bool IsInstalledResult(string result)
        {
            return string.Equals(result, "Success", StringComparison.OrdinalIgnoreCase)
                || string.Equals(result, "SuccessReboot", StringComparison.OrdinalIgnoreCase)
                || string.Equals(result, "RebootInitiated", StringComparison.OrdinalIgnoreCase);
        }

        // Cheap check for the History page: the entry is a finished install that noted the earlier driver. No device is touched.
        public static bool HasUsableRecord(HistoryEntry e)
        {
            return e != null && e.Rollback != null && !string.IsNullOrEmpty(e.EntryId) && IsInstalledResult(e.Result)
                && !string.IsNullOrEmpty(e.Rollback.DeviceInstanceId) && !string.IsNullOrEmpty(e.Rollback.Version);
        }

        public static bool IsDriverKind(string kind)
        {
            return string.Equals(kind, "driver", StringComparison.OrdinalIgnoreCase)
                || string.Equals(kind, "dock", StringComparison.OrdinalIgnoreCase)
                || string.Equals(kind, "firmware", StringComparison.OrdinalIgnoreCase);
        }

        // The entry whose id is entryId (a GUID with or without braces and dashes), or null.
        public static HistoryEntry Find(List<HistoryEntry> entries, string entryId)
        {
            string want = NormalizeId(entryId);
            if (want == null || entries == null) return null;
            foreach (HistoryEntry e in entries)
                if (NormalizeId(e.EntryId) == want) return e;
            return null;
        }

        public static string NormalizeId(string id)
        {
            Guid g;
            if (string.IsNullOrEmpty(id) || !Guid.TryParse(id.Trim(), out g)) return null;
            return g.ToString("D");
        }

        // ---------- plan ----------

        public RollbackPlan Plan(HistoryEntry entry)
        {
            RollbackPlan p = new RollbackPlan();
            p.Entry = entry;
            if (entry == null) return No(p, "That history entry was not found.");
            if (string.Equals(entry.Result, ResultName, StringComparison.OrdinalIgnoreCase)) return No(p, "This line is a rollback, not an install.");
            if (!IsInstalledResult(entry.Result)) return No(p, "This install did not finish, so there is nothing to roll back.");
            if (!IsDriverKind(entry.Kind)) return No(p, "Only drivers can be rolled back.");
            if (entry.Rollback == null) return No(p, "PatchVice did not note the earlier driver when it installed this one.");
            string bad = DriverStoreRules.ValidateRecord(entry.Rollback, StoreRoot, BackupRoot);
            if (bad != null) return No(p, bad);
            if (string.IsNullOrEmpty(entry.EntryId)) return No(p, "This line has no id, so it cannot be rolled back.");
            p.Record = entry.Rollback;
            if (AlreadyRolledBack(entry)) return No(p, "This install was already rolled back.");

            RollbackRecord now = store == null ? null : store.CurrentDriverOf(p.Record.DeviceInstanceId);
            if (now == null) return No(p, "The device is not on this PC now.");
            if (DriverStoreRules.SameDriver(now, p.Record)) return No(p, "The device already uses the earlier driver.");

            string inf = store.Exists(p.Record) ? store.ResolveInfPath(p.Record) : null;
            if (inf != null) p.InfPath = inf;
            else
            {
                string bk = BackupInf(p.Record);
                if (bk != null) { p.InfPath = bk; p.FromBackup = true; }
                else if (driver != null && driver.HasDeviceManagerBackup(p.Record.DeviceInstanceId))
                {
                    p.DeviceManagerOnly = true;
                    p.Warnings.Add("The earlier driver is no longer in the driver store. PatchVice will ask Windows to go back to the driver it kept (one step).");
                }
                else return No(p, "The earlier driver is no longer on this PC.");
            }
            p.Can = true;
            p.Warnings.Add("A device of the same kind that is added later, or a PC that is set up again, may still take the newer driver.");
            p.Warnings.Add("Smart updates will not install this update again on this PC until the hold is released (PatchVice.exe /smartreset holds).");
            return p;
        }

        static RollbackPlan No(RollbackPlan p, string why)
        {
            p.Can = false;
            p.Reason = why;
            return p;
        }

        string BackupInf(RollbackRecord r)
        {
            if (string.IsNullOrEmpty(r.BackupFolder)) return null;
            if (!DriverStoreRules.IsUnder(r.BackupFolder, BackupRoot)) return null;
            string inf = DriverBackupStore.FindInf(r.BackupFolder, r.OriginalInf);
            if (inf == null) return null;
            // The copy must be the earlier driver, not another one.
            return DriverStoreRules.InfMatches(inf, r) ? inf : null;
        }

        bool AlreadyRolledBack(HistoryEntry entry)
        {
            if (history == null) return false;
            string id = NormalizeId(entry.EntryId);
            foreach (HistoryEntry h in history.Read(500))
            {
                if (!string.Equals(h.Result, ResultName, StringComparison.OrdinalIgnoreCase) || h.Message == null) continue;
                if (h.Message.IndexOf(Marker + id, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            }
            return false;
        }

        // ---------- execute ----------

        // A person's rollback: confirm must be true (the CLI /confirm, or the page's question).
        public RollbackOutcome Execute(HistoryEntry entry, bool confirm)
        {
            return Run(entry, confirm, false);
        }

        // The AutoRollback policy is the confirm. Does nothing when the policy is off.
        public RollbackOutcome ExecuteAuto(HistoryEntry entry)
        {
            if (AutoRollbackOn == null || !AutoRollbackOn())
            {
                RollbackOutcome o = new RollbackOutcome();
                o.Message = "Automatic rollback is not switched on.";
                return o;
            }
            return Run(entry, true, true);
        }

        // The hook for the Smart agent: a health finding held an update for a broken device. Rolls that device back when the
        // AutoRollback policy is on. Returns null when nothing was done (policy off, or no install of that update is recorded).
        public RollbackOutcome AutoRollbackFor(HealthFinding finding, History hist)
        {
            if (hist == null) return null;
            return AutoRollbackFor(finding, hist.Read(500));
        }

        public RollbackOutcome AutoRollbackFor(HealthFinding finding, List<HistoryEntry> entries)
        {
            if (finding == null || finding.Update == null || string.IsNullOrEmpty(finding.Update.Id)) return null;
            if (AutoRollbackOn == null || !AutoRollbackOn()) return null;
            HistoryEntry e = FindInstallFor(finding, entries);
            if (e == null) return null;
            return Run(e, true, true);
        }

        // The newest install of the held update that noted a driver, for the broken device when the finding names one.
        public HistoryEntry FindInstallFor(HealthFinding finding, List<HistoryEntry> entries)
        {
            if (finding == null || finding.Update == null || entries == null) return null;
            string vendor = Vendors.Name(finding.Update.Vendor);
            string deviceId = finding.Device == null ? null : finding.Device.DeviceId;
            HistoryEntry any = null;
            foreach (HistoryEntry e in entries)   // newest first
            {
                if (!HasUsableRecord(e)) continue;
                if (!string.Equals(e.Id, finding.Update.Id, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(vendor) && !string.IsNullOrEmpty(e.Vendor) && !string.Equals(vendor, e.Vendor, StringComparison.OrdinalIgnoreCase)) continue;
                if (!string.IsNullOrEmpty(deviceId))
                {
                    if (string.Equals(e.Rollback.DeviceInstanceId, deviceId, StringComparison.OrdinalIgnoreCase)) return e;
                    continue;
                }
                if (any == null) any = e;
            }
            return any;
        }

        RollbackOutcome Run(HistoryEntry entry, bool confirm, bool automatic)
        {
            RollbackOutcome o = new RollbackOutcome();
            o.Automatic = automatic;
            RollbackPlan plan = Plan(entry);
            o.Warnings.AddRange(plan.Warnings);
            if (!plan.Can) { o.Message = plan.Reason; return o; }
            if (!confirm)
            {
                o.NeedsConfirm = true;
                o.Message = "This puts the earlier driver " + Label(plan.Record) + " back on the device. Confirm to go on.";
                return o;
            }
            if (ReadOnly != null && ReadOnly()) { o.Message = "Rolling back is switched off by your administrator (read only mode)."; return o; }
            if (driver == null || !driver.IsAdmin) { o.Message = "Rolling back a driver needs administrator rights. Start PatchVice as an administrator."; return o; }

            string device = plan.Record.DeviceInstanceId;
            RollbackApiResult r = null;
            string firstError = null;
            if (plan.InfPath != null)
            {
                r = driver.InstallPackage(device, plan.InfPath, plan.Record);
                if (!r.Ok) firstError = r.Error;
            }
            if (r == null || !r.Ok)
            {
                // The package did not work or is gone: Device Manager's own one-step backup.
                if (plan.DeviceManagerOnly || r != null)
                {
                    RollbackApiResult dm = driver.DeviceManagerRollback(device);
                    if (dm.Ok) { r = dm; o.UsedDeviceManager = true; }
                    else if (r == null) r = dm;
                }
            }
            if (r == null || !r.Ok)
            {
                string why = r != null && r.Error != null ? r.Error : firstError;
                o.Message = "The earlier driver could not be put back: " + (why ?? "Windows did not say why.");
                o.Entry = WriteHistory(entry, plan.Record, "Failed", o.Message, false);
                return o;
            }

            o.Success = true;
            o.RestartNeeded = r.RestartNeeded;
            string who = automatic ? "Rolled back automatically (the health check found a problem after the install)" : "Rolled back";
            StringBuilder m = new StringBuilder();
            m.Append(who).Append(" to the earlier driver ").Append(Label(plan.Record));
            if (o.UsedDeviceManager) m.Append(" (the driver Windows kept)");
            else if (plan.FromBackup) m.Append(" (from the PatchVice backup)");
            m.Append(".");
            if (o.RestartNeeded) m.Append(" A restart is needed to finish.");
            string holdErr = holds == null ? "No hold was written." : holds.AddHold(entry.Vendor, entry.Id);
            if (holdErr != null) o.Warnings.Add(holdErr);
            else m.Append(" Smart updates will not install it again on this PC.");
            o.Message = m.ToString();
            if (o.RestartNeeded && MarkRebootPending != null)
            {
                try { MarkRebootPending("Driver rollback"); } catch (Exception) { }
            }
            o.Entry = WriteHistory(entry, plan.Record, ResultName, o.Message, o.RestartNeeded);
            return o;
        }

        static string Label(RollbackRecord r)
        {
            string v = r.Version ?? "";
            if (r.Date.HasValue) v += " (" + r.Date.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture) + ")";
            return v.Trim();
        }

        HistoryEntry WriteHistory(HistoryEntry src, RollbackRecord rec, string result, string message, bool restart)
        {
            HistoryEntry e = new HistoryEntry();
            e.Time = Now();
            e.Computer = ComputerName();
            e.Vendor = src.Vendor;
            e.Id = src.Id;
            e.Title = src.Title;
            e.Kind = src.Kind;
            e.FromVersion = src.ToVersion;
            e.ToVersion = result == ResultName ? rec.Version : src.ToVersion;
            e.Result = result;
            e.ExitCode = result == ResultName ? (restart ? 3010 : 0) : 1;
            e.Message = message + " (" + Marker + NormalizeId(src.EntryId) + ")";
            e.EntryId = Guid.NewGuid().ToString("D");
            if (history != null) history.Append(e);
            return e;
        }
    }
}
