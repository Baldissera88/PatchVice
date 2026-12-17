namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // /rollback <entryId> [/confirm]   and   /rollback /list
    public static class RollbackCli
    {
        // Parsing of the words after /rollback: an id (a GUID), /confirm, /list. Returns null when fine, else the problem.
        public static string Check(CliArgs a)
        {
            if (a.RollbackList && !string.IsNullOrEmpty(a.RollbackId)) return "/rollback /list does not take an id.";
            if (a.RollbackList && a.Confirm) return "/confirm goes with an id, not with /list.";
            if (!a.RollbackList && string.IsNullOrEmpty(a.RollbackId)) return "/rollback needs the id of a history line (see /rollback /list), or /list.";
            if (!a.RollbackList && RollbackService.NormalizeId(a.RollbackId) == null) return "\"" + a.RollbackId + "\" is not a history id. Use /rollback /list to see them.";
            return null;
        }

        public static int Run(CliArgs a, Action<string> say, RollbackService svc, History history)
        {
            string bad = Check(a);
            if (bad != null) { say("PatchVice: " + bad); return PatchCli.ExitFailed; }
            List<HistoryEntry> entries = history.Read(1000);
            if (a.RollbackList) return List(say, svc, entries);
            HistoryEntry e = RollbackService.Find(entries, a.RollbackId);
            RollbackPlan plan = svc.Plan(e);
            if (!plan.Can) { say("Cannot roll back: " + plan.Reason); return PatchCli.ExitFailed; }
            say("Roll back " + (e.Title ?? e.Id) + ": back to driver " + plan.Record.Version + " on " + plan.Record.DeviceInstanceId + ".");
            foreach (string w in plan.Warnings) say("Note: " + w);
            RollbackOutcome o = svc.Execute(e, a.Confirm);
            if (o.NeedsConfirm) { say("Nothing was changed. Add /confirm to roll back."); return PatchCli.ExitFailed; }
            say(o.Message);
            foreach (string w in o.Warnings) if (!plan.Warnings.Contains(w)) say("Note: " + w);
            if (!o.Success) return PatchCli.ExitFailed;
            return o.RestartNeeded ? PatchCli.ExitRebootNeeded : PatchCli.ExitOk;
        }

        static int List(Action<string> say, RollbackService svc, List<HistoryEntry> entries)
        {
            int n = 0;
            foreach (HistoryEntry e in entries)
            {
                if (!RollbackService.HasUsableRecord(e)) continue;
                if (++n > 50) break;
                RollbackPlan p = svc.Plan(e);
                say(e.EntryId + "  " + e.Time.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) + "  " + (e.Title ?? e.Id) + "  "
                    + e.FromVersion + " -> " + e.ToVersion + "  " + (p.Can ? "can roll back to " + p.Record.Version : "no: " + p.Reason));
            }
            if (n == 0) say("No install that PatchVice noted the earlier driver for.");
            return PatchCli.ExitOk;
        }

        // The real parts, for Cli.Run.
        public static RollbackService NewService()
        {
            return NewService(new SmartStateHolds(SmartPaths.StateFile));
        }

        // With other holds: the Smart agent keeps the hold in the state it is going to save.
        public static RollbackService NewService(IRollbackHolds holds)
        {
            IInstallEnvironment env = new WindowsInstallEnvironment();
            RollbackService s = new RollbackService(new DriverStoreWindows(new PatchProcess(), env), new RollbackDriverWindows(), Wiring.NewHistory(), holds);
            s.MarkRebootPending = env.MarkRebootPending;
            return s;
        }
    }
}
