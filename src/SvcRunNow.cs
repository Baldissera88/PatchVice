namespace PatchVice
{
    using System;
    using System.IO;

    // "Check now" from another PC: an administrator puts an empty file Smart\run-now.request on this PC, and PatchVice Service
    // deletes it and starts one agent run, at most once in 5 minutes. Only SYSTEM and Administrators can make a file in the Smart
    // folder (SmartPaths.Ensure). The content of the file is never read.
    public sealed class SvcRunNow
    {
        public const string FileName = "run-now.request";
        public const int MinMinutes = 5;

        readonly string path;
        DateTime? last, complained;
        int failedInARow;
        public Func<string, bool> Exists = File.Exists;
        public Action<string> Delete = File.Delete;
        // 1.5 review: takes a read-only mark off the file, so it can be removed. Tests replace it.
        public Action<string> Unprotect = delegate (string p) { File.SetAttributes(p, FileAttributes.Normal); };

        public SvcRunNow(string path)
        {
            this.path = path;
        }

        static bool Within(DateTime? since, DateTime now)
        {
            // Both ways, so a clock that is set back does not close the door for hours.
            return since.HasValue && Math.Abs((now - since.Value).TotalMinutes) < MinMinutes;
        }

        // True when a run is to start now.
        public bool Check(DateTime now, bool smartEnabled, bool agentRunning, Action<string> log)
        {
            try { if (!Exists(path)) return false; }
            catch (Exception) { return false; }
            try
            {
                try { Delete(path); }
                catch (UnauthorizedAccessException)
                {
                    // 1.5 review: a file marked read-only cannot be removed as it is.
                    if (Unprotect != null) Unprotect(path);
                    Delete(path);
                }
                failedInARow = 0;
            }
            catch (Exception ex)
            {
                // A file that stays would ask again every 2 seconds: nothing starts, and the log says it once in a while.
                // 1.5 review: not at the first try, which only means that the other PC is still writing the file.
                failedInARow++;
                if (failedInARow >= 2 && !Within(complained, now))
                {
                    log("A request to check now could not be removed, so it is not followed: " + ex.Message);
                    complained = now;
                }
                return false;
            }
            if (!smartEnabled) { log("Asked to check now from another PC, but Smart updates are off."); return false; }
            if (Within(last, now)) { log("Asked to check now from another PC less than " + MinMinutes + " minutes after the last request. Not started."); return false; }
            if (agentRunning) { log("Asked to check now from another PC. The agent is already running."); return false; }
            last = now;
            log("Asked to check now from another PC.");
            return true;
        }
    }
}
