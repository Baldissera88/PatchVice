namespace PatchVice
{
    using System;

    // The window that shows a notice (SmartNoticeHost), and the thing that restarts Windows. Fakes in the tests.
    public interface INoticeSurface
    {
        bool Visible { get; }
        NoticeLevel Level { get; }
        void Show(NoticeModel m);
        void Hide();
        // The user pressed Restart now and confirmed: say that the restart is on its way (error: why it is not).
        void ShowRestarting(int seconds, string error);
    }

    public interface IRestarter
    {
        // Null when Windows was asked to restart, else a sentence.
        string Restart(int seconds);
        string Cancel();
    }

    public sealed class ShutdownRestarter : IRestarter
    {
        public string Restart(int seconds)
        {
            return Run("/r /t " + seconds.ToString(System.Globalization.CultureInfo.InvariantCulture) + " /c \"PatchVice: restarting to finish updates.\"", "Windows could not be asked to restart: ");
        }

        public string Cancel()
        {
            return Run("/a", "The restart could not be stopped: ");
        }

        static string Run(string args, string failure)
        {
            try
            {
                string exe = PatchProcessRules.ResolveSystemTool("shutdown.exe");
                System.Diagnostics.ProcessStartInfo psi = new System.Diagnostics.ProcessStartInfo(exe, args);
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                System.Diagnostics.Process.Start(psi);
                return null;
            }
            catch (Exception ex) { return failure + ex.Message; }
        }
    }

    // One check per minute: take a reading of the user, read the status, decide, show. Choices from the card come back here.
    public sealed class SmartNotifyEngine
    {
        public const int RestartSeconds = 60;

        readonly SmartPresence presence;
        readonly SmartUserState user;
        readonly Func<SmartStatus> loadStatus;
        readonly Func<SmartSettings> loadSettings;
        readonly INoticeSurface surface;
        readonly IRestarter restarter;
        readonly Func<DateTime> clock;
        readonly Func<DateTime?> lastBoot;
        readonly NoticeMemory memory;

        SmartStatus status;
        bool busy;
        bool restarting;

        public SmartNotifyEngine(SmartPresence presence, SmartUserState user, Func<SmartStatus> loadStatus, Func<SmartSettings> loadSettings,
            INoticeSurface surface, IRestarter restarter, Func<DateTime> clock, Func<DateTime?> lastBoot, NoticeMemory memory)
        {
            this.presence = presence;
            this.user = user;
            this.loadStatus = loadStatus;
            this.loadSettings = loadSettings;
            this.surface = surface;
            this.restarter = restarter;
            this.clock = clock ?? delegate { return DateTime.Now; };
            this.lastBoot = lastBoot ?? delegate { return null; };
            this.memory = memory ?? new NoticeMemory();
        }

        public SmartStatus Status { get { return status; } }
        // True after the user's own Restart now, until it is cancelled.
        public bool Restarting { get { return restarting; } }
        public bool Busy { get { return busy; } }
        public NoticeMemory Memory { get { return memory; } }

        // True while a restart is pending (the tray menu shows Restart now).
        public bool RestartPending
        {
            get
            {
                return status != null && status.Enabled && (status.Notice == NoticeLevel.RestartNeeded || status.Notice == NoticeLevel.DeadlineSoon || status.Notice == NoticeLevel.Countdown);
            }
        }

        SmartSettings Settings()
        {
            try { return loadSettings() ?? new SmartSettings(); }
            catch (Exception) { return new SmartSettings(); }
        }

        public void Tick()
        {
            if (presence != null)
            {
                PresenceReading r = presence.Sample();
                busy = r.Busy;
                if (user != null) user.Presence(r);
            }
            try { status = loadStatus(); }
            catch (Exception) { status = null; }
            Evaluate();
        }

        // Decides from the status and the busy flag as they are now.
        public void Evaluate()
        {
            DateTime now = clock();
            DateTime? snooze = user != null ? user.Snapshot().SnoozeUntil : null;
            NoticeModel m = SmartNoticeRules.Decide(status, busy, now, memory, snooze, lastBoot());
            if (surface.Visible)
            {
                if (restarting) return;
                NoticeLevel showing = surface.Level;
                // A countdown replaces any notice, also while busy; a notice replaces the small "installed" one.
                if (m != null && showing != m.Level && (m.Level == NoticeLevel.Countdown || (showing == NoticeLevel.Info && !busy)))
                {
                    SmartNoticeRules.Offer(m, Settings(), now);
                    SmartNoticeRules.MarkShown(m, memory, now);
                    surface.Show(m);
                    return;
                }
                // A notice on screen goes away when the PC gets busy, and comes back when it is free again.
                if (busy && showing != NoticeLevel.Countdown)
                {
                    surface.Hide();
                    if (showing == NoticeLevel.RestartNeeded) memory.RestartShownAt = null;
                    if (showing == NoticeLevel.DeadlineSoon) memory.DeadlineShownAt = null;
                    return;
                }
                if (showing == NoticeLevel.Countdown && (status == null || status.Notice != NoticeLevel.Countdown)) surface.Hide();
                return;
            }
            if (m == null) return;
            SmartNoticeRules.Offer(m, Settings(), now);
            SmartNoticeRules.MarkShown(m, memory, now);
            surface.Show(m);
        }

        // ---------- what the card does ----------

        // The user confirmed "Restart now" on the card, or chose it in the tray menu.
        public string RestartNow()
        {
            if (user != null) user.ChooseNow();
            string err = restarter.Restart(RestartSeconds);
            restarting = err == null;
            surface.ShowRestarting(RestartSeconds, err);
            return err;
        }

        // Stop the restart that RestartNow started.
        public string CancelRestart()
        {
            string err = restarter.Cancel();
            if (err == null)
            {
                restarting = false;
                if (user != null) user.ClearRestart();
                surface.Hide();
                // Ask again later, not at once.
                memory.RestartShownAt = clock();
            }
            return err;
        }

        public DateTime? Tonight()
        {
            DateTime now = clock();
            SmartSettings s = Settings();
            DateTime? until = SmartChoiceRules.Tonight(now, s.TonightMinutes, Deadline());
            if (until.HasValue && user != null) user.ChooseUntil(SmartChoiceRules.RestartTonight, until);
            if (until.HasValue) surface.Hide();
            return until;
        }

        // key: 1h, 4h, tomorrow or deadline (LaterOption.Key).
        public DateTime? Later(string key)
        {
            DateTime now = clock();
            DateTime? until = null;
            foreach (LaterOption o in SmartChoiceRules.LaterOptions(now, Deadline()))
                if (o.Key == key) until = SmartChoiceRules.Clamp(o.Until, now, Deadline());
            if (until.HasValue && user != null) user.ChooseUntil(SmartChoiceRules.RestartLater, until);
            if (until.HasValue) surface.Hide();
            return until;
        }

        DateTime? Deadline()
        {
            return status != null ? status.RestartDeadline : null;
        }

        // The card was closed with the X (allowed while a countdown has more than 5 minutes left, or any other notice).
        public void Dismissed()
        {
            surface.Hide();
        }
    }
}
