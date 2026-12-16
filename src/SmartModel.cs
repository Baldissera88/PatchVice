namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // The shared model of Smart updates (docs/SMART-UPDATES.md). C# 5, .NET Framework 4.5.

    public enum Ring { Pilot, Early, Broad }

    public enum RestartSchedule { Daily, Weekly, Monthly }

    // The settings that steer Smart updates, from policy (HKLM\SOFTWARE\Policies\PatchVice\Smart) or the local setting.
    public sealed class SmartSettings
    {
        public bool Enabled;
        // True when the values come from policy (the page then shows them read only).
        public bool FromPolicy;
        public Ring Ring = Ring.Broad;
        // Days to wait after the release date, per kind. Filled from the ring defaults, then policy overrides.
        public Dictionary<UpdateKind, int> WaitDays = new Dictionary<UpdateKind, int>();
        public bool CriticalSkipsWait;
        // Vendor ids or words in titles, one per entry.
        public List<string> Holds = new List<string>();
        public List<UpdateKind> Kinds = new List<UpdateKind>();
        public bool IncludeOptional;
        // How often the restart window comes. Daily: every day (RestartDay ignored). Weekly: every RestartDay.
        // Monthly: the MonthlyWeek'th RestartDay of the month (1-4, 5 = the last), e.g. the 2nd Wednesday.
        public RestartSchedule Schedule = RestartSchedule.Weekly;
        public int MonthlyWeek = 2;
        public DayOfWeek RestartDay = DayOfWeek.Wednesday;
        // Minutes after midnight, local time.
        public int RestartWindowStartMinutes = 17 * 60;
        public int RestartEveryDays = 7;
        public int RestartDeadlineHours = 48;
        public int DeadlineGraceHours = 8;
        // The time "Restart tonight" means, minutes after midnight.
        public int TonightMinutes = 22 * 60;
        public int MinBatteryPercent = 50;
        public long MeteredMaxBytes = 200L * 1024 * 1024;
        public int IdleMinutes = 15;
        public bool HealthCheck = true;
        public bool AllowBios = true;

        public static readonly int[] PilotDays = { 0, 0, 0, 0 };   // driver, firmware, bios, software
        public static readonly int[] EarlyDays = { 3, 7, 14, 3 };
        public static readonly int[] BroadDays = { 7, 14, 30, 7 };
    }

    // What the agent knows about the PC and its user right now.
    public sealed class SmartSignals
    {
        public DateTime Now = DateTime.Now;
        public bool UserSignedIn;
        // From /notify: true while in a call, presenting or full screen. Null: no notifier answered.
        public bool? UserBusy;
        public string UserBusyReason;
        public bool? SessionLocked;
        public int? IdleMinutes;
        public bool? OnAc;
        public bool? HasBattery;
        public int? BatteryPercent;
        public bool? Metered;
        // Windows already needs a restart for something else (Windows Update, an installer).
        public bool WindowsRestartPending;
        // The last boot time, to know a restart happened.
        public DateTime? LastBoot;
    }

    // Why an update is not installed now.
    public enum WaitReason
    {
        None,
        Held,
        KindNotIncluded,
        Optional,
        RingWait,
        RestartWindow,
        Disruptive,
        UserBusy,
        Power,
        Metered,
        RestartAlreadyPending,
        NotSure,
        Failed
    }

    public enum SmartAction { InstallNow, Wait }

    public sealed class PlannedUpdate
    {
        public UpdateFinding Finding;
        public SmartAction Action;
        public WaitReason Reason;
        // When it can go at the earliest (ring wait end, next window); null when not known.
        public DateTime? NotBefore;
        // Plain words: "Waits for the restart window on Wednesday 23 Dec at 17:00."
        public string Text;
        public bool NeedsRestart;
        public bool Disruptive;
    }

    // What the user should see.
    public enum NoticeLevel { None, Info, RestartNeeded, DeadlineSoon, Countdown }

    public sealed class SmartPlan
    {
        public List<PlannedUpdate> Items = new List<PlannedUpdate>();
        public DateTime? NextWindowStart;
        // Set when restart updates are installed and wait for a restart.
        public DateTime? RestartDeadline;
        public NoticeLevel Notice;
        public string NoticeText;
        // The agent should ask Windows to restart now (deadline reached), with this many seconds warning.
        public bool ForceRestart;
        public int ForceRestartSeconds = 900;
        public string Summary;
    }

    // An update that was installed by Smart updates and what it touched, for the health check.
    public sealed class TouchedUpdate
    {
        public Vendor Vendor;
        public string Id;
        public string Title;
        public string Family;
        public List<string> HardwareIds = new List<string>();
        public DateTime InstalledAt;
        public bool NeedsRestart;
    }

    public sealed class ProblemDevice
    {
        public string DeviceId;
        public string Name;
        public int Code;
        public List<string> HardwareIds = new List<string>();
    }

    public sealed class HealthFinding
    {
        public DateTime CheckedAt;
        public ProblemDevice Device;
        public TouchedUpdate Update;
        public string Text;
    }

    // Kept by the agent between runs.
    public sealed class SmartState
    {
        // Key: vendor + ":" + id. When PatchVice first saw an update (for updates with no release date).
        public Dictionary<string, DateTime> FirstSeen = new Dictionary<string, DateTime>();
        public DateTime? LastRun;
        public DateTime? LastRestartRequested;
        // Restart updates installed and waiting for the restart since then.
        public DateTime? RestartPendingSince;
        public DateTime? RestartDeadline;
        public DateTime? BootAtInstall;
        // When PatchVice last asked Windows to restart (a countdown it started). Automatic restarts keep a gap to it, so a PC whose
        // boot time cannot be read, or whose clock jumped, is not restarted again and again.
        public DateTime? LastCountdownAt;
        // The list of devices with a problem could not be read before the install, so the health check has nothing to compare with.
        public bool BaselineMissing;
        public List<TouchedUpdate> AwaitingCheck = new List<TouchedUpdate>();
        public List<ProblemDevice> ProblemsBefore = new List<ProblemDevice>();
        // Local holds from the health check: key vendor:id or family.
        public List<string> LocalHolds = new List<string>();
        public List<HealthFinding> Health = new List<HealthFinding>();
        // Failures per key, so a failing update is not retried every run (retry after 1, 2, 4... days, max 3).
        public Dictionary<string, int> Failures = new Dictionary<string, int>();
        public Dictionary<string, DateTime> LastFailure = new Dictionary<string, DateTime>();
    }

    // The user's answer, from /notify.
    public sealed class UserChoice
    {
        public string Sid;
        public DateTime WrittenAt;
        public bool? Busy;
        public string BusyReason;
        public int? IdleMinutes;
        public bool? Locked;
        // "now", "tonight", "later" or null.
        public string Restart;
        public DateTime? SnoozeUntil;
    }

    // Read by /notify and the Smart updates page.
    public sealed class SmartStatus
    {
        public DateTime WrittenAt;
        public bool Enabled;
        public Ring Ring;
        public string Summary;
        public int Installed;
        public int Waiting;
        public int Held;
        public DateTime? NextWindowStart;
        public DateTime? RestartDeadline;
        public NoticeLevel Notice;
        public string NoticeText;
        public bool CountdownStarted;
        public DateTime? CountdownEnds;
        public List<PlannedUpdate> Items = new List<PlannedUpdate>();
        public List<HealthFinding> Health = new List<HealthFinding>();
        public string LastError;
    }

    public static class SmartKeys
    {
        public static string Of(CatalogUpdate u) { return Vendors.Name(u.Vendor) + ":" + (u.Id ?? ""); }
        public static string Of(TouchedUpdate u) { return Vendors.Name(u.Vendor) + ":" + (u.Id ?? ""); }
    }
}
