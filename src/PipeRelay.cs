namespace PatchVice
{
    using System;
    using System.Threading;

    // The tray tells the service about a choice it has already written to its own file (the file stays the fallback). When the
    // service answers, it writes the same file with its own rights, so a choice also arrives where the user's file cannot be written.
    // Runs in the background: a slow or missing service never holds the tray.
    public static class PipeRelay
    {
        public static void Mirror(string restart, DateTime? until)
        {
            if (restart != SmartChoiceRules.RestartNow && !until.HasValue) return;
            ThreadPool.QueueUserWorkItem(delegate
            {
                try { PipeClient.Choose(restart, until); }
                catch (Exception) { }
            });
        }

        // The service's own line for the tray text, or null when it does not answer.
        public static string ServiceLine()
        {
            try
            {
                SvcStatus s = PipeClient.Status();
                if (s == null) return null;
                return s.SmartEnabled ? (s.AgentRunning ? "PatchVice Service: updating now" : "PatchVice Service: running") : "PatchVice Service: Smart updates are off";
            }
            catch (Exception) { return null; }
        }
    }
}
