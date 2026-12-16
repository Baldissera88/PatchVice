namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    // The installer of the demo: it shows progress and outcomes like the real one, runs no process and changes nothing.
    public sealed class DemoInstallRunner : IInstallRunner
    {
        // Milliseconds per step; tests set 0.
        public int StepMs = 70;

        public List<InstallOutcome> Run(List<UpdateFinding> items, InstallOptions options, Action<InstallProgress> progress, CancellationToken cancel)
        {
            List<InstallOutcome> outcomes = new List<InstallOutcome>();
            if (items == null) return outcomes;
            List<UpdateFinding> ordered = InstallerRules.Order(items);
            string pc = options != null && options.Device != null ? options.Device.ComputerName : "PC-LAB-0142";
            bool stopped = false;
            for (int i = 0; i < ordered.Count; i++)
            {
                UpdateFinding f = ordered[i];
                InstallOutcome o = new InstallOutcome();
                o.Finding = f;
                o.Started = DateTime.Now;
                if (stopped || cancel.IsCancellationRequested)
                {
                    stopped = true;
                    o.Result = InstallResult.Cancelled;
                    o.Message = "Cancelled before it started.";
                    o.Ended = DateTime.Now;
                    outcomes.Add(o);
                    Report(progress, i + 1, ordered.Count, f, "Done", 100, o.Message);
                    continue;
                }
                CatalogUpdate u = f.Update;
                bool bios = u.Kind == UpdateKind.Bios;
                string[] steps = bios ? new string[] { "Downloading", "Checking", "Unpacking", "Installing" } : new string[] { "Downloading", "Checking", "Installing" };
                bool failed = false;
                foreach (string step in steps)
                {
                    int slices = step == "Downloading" ? 10 : step == "Installing" ? 8 : 3;
                    for (int s = 1; s <= slices; s++)
                    {
                        try { cancel.ThrowIfCancellationRequested(); }
                        catch (OperationCanceledException)
                        {
                            // As the real one: a download stops at once, an install in progress is finished.
                            if (step == "Downloading") { failed = true; stopped = true; break; }
                        }
                        Report(progress, i + 1, ordered.Count, f, step, step == "Downloading" ? s * 100 / slices : 100, null);
                        if (StepMs > 0) Thread.Sleep(StepMs * (step == "Installing" ? 6 : 1));
                    }
                    if (failed) break;
                }
                o.Ended = DateTime.Now;
                if (failed)
                {
                    o.Result = InstallResult.Cancelled;
                    o.Message = "Cancelled.";
                }
                else if (u.Extra != null && u.Extra.ContainsKey("DemoFail"))
                {
                    o.Result = InstallResult.Failed;
                    o.ExitCode = 1603;
                    o.Message = "The installer reported a fatal error (exit code 1603). The log has the details.";
                }
                else if (bios || u.RebootRequired)
                {
                    o.Result = InstallResult.SuccessReboot;
                    o.ExitCode = bios ? 2 : 3010;
                    o.Message = bios && options != null && options.SuspendBitLocker
                        ? "Installed. Restart the PC to finish. BitLocker was suspended for 2 restarts."
                        : "Installed. Restart the PC to finish.";
                }
                else
                {
                    o.Result = InstallResult.Success;
                    o.Message = "Installed.";
                }
                o.LogFile = System.IO.Path.Combine(Wiring.LogFolder, "PatchVice-Install-" + o.Started.ToString("yyyyMMdd-HHmmss") + ".log");
                outcomes.Add(o);
                if (o.Result == InstallResult.Success || o.Result == InstallResult.SuccessReboot) DemoDevice.MarkInstalled(u.Id);
                if (o.Result != InstallResult.Cancelled)
                {
                    HistoryEntry h = History.FromOutcome(pc, o);
                    DemoDevice.Record(h);
                }
                if (o.Result == InstallResult.Cancelled) stopped = true;
                Report(progress, i + 1, ordered.Count, f, "Done", 100, o.Message);
            }
            return outcomes;
        }

        static void Report(Action<InstallProgress> progress, int index, int count, UpdateFinding f, string step, int percent, string message)
        {
            if (progress == null) return;
            InstallProgress p = new InstallProgress();
            p.Index = index;
            p.Count = count;
            p.Finding = f;
            p.Step = step;
            p.Percent = percent;
            p.Message = message;
            progress(p);
        }
    }
}
