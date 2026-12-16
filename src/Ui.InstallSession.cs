namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // What is shown while the updates install: one line per update, the overall percent and the rules of Cancel.
    public sealed class InstallSession
    {
        public sealed class Line
        {
            public UpdateFinding Finding;
            public string Step = "Waiting";
            public int Percent;
            public string Message;
            public bool Finished;
            public InstallOutcome Outcome;
        }

        public readonly List<Line> Lines = new List<Line>();
        public bool CancelRequested { get; private set; }
        int active = -1;

        public InstallSession(IList<UpdateFinding> items)
        {
            foreach (UpdateFinding f in items)
            {
                Line l = new Line();
                l.Finding = f;
                Lines.Add(l);
            }
        }

        public int Count { get { return Lines.Count; } }

        public Line Active { get { return active >= 0 && active < Lines.Count ? Lines[active] : null; } }

        // Takes a progress report of the installer. True: the run is to be cancelled now (Cancel was asked, and an update just ended).
        public bool Apply(InstallProgress p)
        {
            if (p == null) return false;
            Line l = Find(p);
            if (l == null) return false;
            active = Lines.IndexOf(l);
            l.Step = p.Step ?? l.Step;
            l.Percent = Math.Max(0, Math.Min(100, p.Percent));
            if (!string.IsNullOrEmpty(p.Message)) l.Message = p.Message;
            if (l.Step == "Done") { l.Finished = true; l.Percent = 100; }
            return CancelRequested && l.Step == "Done";
        }

        Line Find(InstallProgress p)
        {
            if (p.Finding != null) foreach (Line l in Lines) if (l.Finding == p.Finding || l.Finding.Update == p.Finding.Update) return l;
            if (p.Index >= 1 && p.Index <= Lines.Count) return Lines[p.Index - 1];
            return null;
        }

        // The person pressed Cancel. True when it is safe to stop now (nothing is installing: still waiting or downloading).
        // False: the running installer is left alone, and the run stops when it ends.
        public bool RequestCancel()
        {
            CancelRequested = true;
            Line a = Active;
            return a == null || a.Finished || a.Step == "Waiting" || a.Step == "Downloading";
        }

        // 0..100 over all updates.
        public int Overall
        {
            get
            {
                if (Lines.Count == 0) return 0;
                double sum = 0;
                foreach (Line l in Lines) sum += Fraction(l);
                return (int)Math.Round(sum / Lines.Count * 100);
            }
        }

        public static double Fraction(Line l)
        {
            if (l.Finished) return 1;
            switch (l.Step)
            {
                case "Downloading": return 0.5 * l.Percent / 100.0;
                case "Checking": return 0.5;
                case "Preparing": return 0.55;
                case "Unpacking": return 0.65;
                case "Installing": return 0.8;
                default: return 0;
            }
        }

        public void SetOutcomes(IList<InstallOutcome> outcomes)
        {
            if (outcomes == null) return;
            foreach (InstallOutcome o in outcomes)
                foreach (Line l in Lines)
                    if (o.Finding == l.Finding || (o.Finding != null && o.Finding.Update == l.Finding.Update)) { l.Outcome = o; l.Finished = true; }
        }

        public string Current()
        {
            Line a = Active;
            if (a == null) return "Starting";
            return PcText.StepText(a.Step) + " " + a.Finding.Update.Title + " (" + (Lines.IndexOf(a) + 1) + " of " + Lines.Count + ")";
        }

        public static InstallSummary Summarize(IList<InstallOutcome> outcomes, int planned)
        {
            InstallSummary s = new InstallSummary();
            if (outcomes != null)
                foreach (InstallOutcome o in outcomes)
                {
                    if (o.Result == InstallResult.Cancelled || o.Result == InstallResult.Skipped) s.NotRun++;
                    else if (o.Success) { s.Installed++; if (o.RebootNeeded) s.RestartNeeded = true; }
                    else s.Failed++;
                }
            int missing = planned - s.Installed - s.Failed - s.NotRun;
            if (missing > 0) s.NotRun += missing;
            if (s.Failed > 0)
            {
                s.Tone = StatusTone.Bad;
                s.Headline = s.Installed > 0 ? s.Installed + " of " + planned + " installed, " + s.Failed + " failed" : (s.Failed == 1 ? "The update failed" : s.Failed + " updates failed");
                s.Detail = "Open the log to see why. Nothing was changed by the failed ones.";
            }
            else if (s.Installed == 0)
            {
                s.Tone = StatusTone.Info;
                s.Headline = "Nothing was installed";
                s.Detail = s.NotRun > 0 ? "The run was stopped or the updates were skipped." : "";
            }
            else if (s.NotRun > 0)
            {
                s.Tone = StatusTone.Warn;
                s.Headline = s.Installed + " of " + planned + " installed";
                s.Detail = s.NotRun + " not installed: the run was stopped or they were skipped.";
            }
            else
            {
                s.Tone = StatusTone.Good;
                s.Headline = s.Installed == 1 ? "The update is installed" : "All " + s.Installed + " updates are installed";
                s.Detail = "";
            }
            if (s.RestartNeeded) s.Detail = (s.Detail.Length > 0 ? s.Detail + " " : "") + "Restart this PC to finish.";
            return s;
        }
    }

    public sealed class InstallSummary
    {
        public int Installed, Failed, NotRun;
        public bool RestartNeeded;
        public StatusTone Tone;
        public string Headline = "";
        public string Detail = "";
    }
}
