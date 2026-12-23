namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;

    // "Restart tonight": when the user chose it and what that choice was. Kept in Smart\tonight.json.
    public sealed class TonightRequest
    {
        public DateTime At;
        // The WrittenAt of the choice that made this, so the same choice is not turned into a new request every cycle.
        public DateTime ChoiceWrittenAt;

        public static TonightRequest Load(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                Dictionary<string, object> d = Json.Parse(File.ReadAllText(path)) as Dictionary<string, object>;
                if (d == null) return null;
                DateTime at, w;
                if (!DateTime.TryParse(Json.Text(Json.Get(d, "at")), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out at)) return null;
                if (!DateTime.TryParse(Json.Text(Json.Get(d, "choice")), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out w)) w = DateTime.MinValue;
                TonightRequest t = new TonightRequest();
                t.At = at; t.ChoiceWrittenAt = w;
                return t;
            }
            catch (Exception) { return null; }
        }

        public static void Save(string path, TonightRequest t)
        {
            try
            {
                if (t == null) { if (File.Exists(path)) File.Delete(path); return; }
                JsonWriter w = new JsonWriter();
                w.Begin(null);
                w.Str("at", t.At.ToString("o", CultureInfo.InvariantCulture));
                w.Str("choice", t.ChoiceWrittenAt.ToString("o", CultureInfo.InvariantCulture));
                w.End();
                string dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                File.WriteAllText(path, w.ToString());
            }
            catch (Exception) { }
        }
    }

    public enum RestartKind { None, Countdown }

    public sealed class RestartDecision
    {
        public RestartKind Kind;
        public int Seconds;
        // Why, in words for the log and the status.
        public string Reason;
        // A countdown is already running; nothing to start.
        public bool AlreadyRunning;
        // Save this tonight request (null with ChangeTonight: delete it).
        public bool ChangeTonight;
        public TonightRequest Tonight;
        // 1.6 (P): the user's own "Restart now".
        public bool UserAsked;
        // The deadline has passed, but a safeguard holds the forced restart back: why, in plain words.
        public string ForceHeld;
    }

    public sealed class RestartInput
    {
        public DateTime Now;
        public SmartSettings Settings;
        public SmartState State;
        public SmartSignals Signals;
        public SmartPlan Plan;
        public List<UserChoice> Choices = new List<UserChoice>();
        public TonightRequest Tonight;
        // The end of a countdown that an earlier cycle started.
        public DateTime? PreviousCountdownEnds;
        // The planner's window test; when null the simple one in this class is used.
        public Func<DateTime, bool> InWindow;
        // Why a forced restart may not start now (SmartForce); null when it may.
        public string ForceHeld;
        // Another user is signed in (or one that Windows cannot name): a user's "now" and "tonight" choices are not honoured.
        public bool OthersSignedIn;
        // 1.6 (P): a pause covers this PC: only the user's own "Restart now" restarts it.
        public bool Paused;
        // 1.6 (P): the run before this one was paused and this one is not.
        public bool PauseEnded;
    }

    // When PatchVice asks Windows to restart. The rules are in docs/SMART-UPDATES.md; every restart goes through Decide.
    public static class SmartRestart
    {
        public const int NowSeconds = 60;
        public const int TonightSeconds = 300;
        public const int ChoiceNowMinutes = 15;
        public const int ChoiceTonightHours = 24;
        public const int PostponeMinutes = 15;
        // A "tonight" restart that is this late (the PC slept or was off at that time) is dropped, not done the next morning.
        public const int TonightLateMinutes = 60;
        // An automatic restart (deadline, nobody signed in) is not asked for again within this time after the last one.
        public const int AutoRestartGapHours = 12;
        // The reason of a restart that the deadline forces; the agent checks it before the countdown.
        public const string DeadlineReason = "The restart deadline has passed.";

        // True while an automatic restart must wait: PatchVice already asked Windows to restart for this pending restart, and the
        // PC has not (as far as the boot time shows) restarted since. Protects against a restart loop.
        public static bool RecentlyAsked(SmartState st, DateTime now)
        {
            if (st == null || !st.LastCountdownAt.HasValue || !st.RestartPendingSince.HasValue) return false;
            if (st.LastCountdownAt.Value < st.RestartPendingSince.Value) return false;
            return now - st.LastCountdownAt.Value < TimeSpan.FromHours(AutoRestartGapHours);
        }

        // True on a restart day from the window start until midnight (daily, weekly or the chosen week of the month).
        public static bool InWindow(DateTime now, SmartSettings s)
        {
            if (now.TimeOfDay.TotalMinutes < s.RestartWindowStartMinutes) return false;
            if (s.Schedule == RestartSchedule.Daily) return true;
            if (now.DayOfWeek != s.RestartDay) return false;
            if (s.Schedule == RestartSchedule.Weekly) return true;
            int week = (now.Day - 1) / 7 + 1;
            bool last = now.Day + 7 > DateTime.DaysInMonth(now.Year, now.Month);
            return s.MonthlyWeek >= 5 ? last : week == s.MonthlyWeek;
        }

        // The next time of day after "from", in minutes after midnight.
        public static DateTime NextTonight(DateTime from, int minutes)
        {
            if (minutes < 0 || minutes >= 24 * 60) minutes = 22 * 60;
            DateTime t = from.Date.AddMinutes(minutes);
            if (t <= from) t = t.AddDays(1);
            return t;
        }

        // The newest valid "now" or "tonight" answer written after the restart began to wait, else null.
        public static UserChoice PickChoice(List<UserChoice> choices, SmartState state, DateTime now, string what)
        {
            UserChoice best = null;
            if (choices == null || !state.RestartPendingSince.HasValue) return null;
            foreach (UserChoice c in choices)
            {
                if (c == null || c.Restart != what) continue;
                if (c.WrittenAt <= state.RestartPendingSince.Value) continue;
                if (c.WrittenAt > now.AddMinutes(2)) continue;
                TimeSpan age = now - c.WrittenAt;
                if (what == "now" && age > TimeSpan.FromMinutes(ChoiceNowMinutes)) continue;
                if (what == "tonight" && age > TimeSpan.FromHours(ChoiceTonightHours)) continue;
                if (best == null || c.WrittenAt > best.WrittenAt) best = c;
            }
            return best;
        }

        public static RestartDecision Decide(RestartInput i)
        {
            RestartDecision d = new RestartDecision();
            d.Kind = RestartKind.None;
            SmartState st = i.State;
            // Report only: PatchVice never restarts the PC, whatever the user or the clock says.
            if (i.Settings != null && i.Settings.Mode == SmartMode.ReportOnly)
            {
                d.Reason = "Report only: PatchVice does not restart the PC.";
                return d;
            }
            if (!st.RestartPendingSince.HasValue)
            {
                if (i.Tonight != null) { d.ChangeTonight = true; d.Tonight = null; }
                return d;
            }
            // 1.6 (P): no deadline, no window and no "tonight" while paused.
            if (i.Paused && i.Tonight != null) { d.ChangeTonight = true; d.Tonight = null; }
            if (i.PreviousCountdownEnds.HasValue && i.PreviousCountdownEnds.Value > i.Now)
            {
                d.AlreadyRunning = true;
                d.Reason = "A restart countdown is already running.";
                return d;
            }
            DateTime? deadline = st.RestartDeadline ?? i.Plan.RestartDeadline;
            bool pastGrace = deadline.HasValue && i.Now > deadline.Value.AddHours(i.Settings.DeadlineGraceHours);
            bool busyBlocks = i.Signals.UserBusy == true && !pastGrace;
            TonightRequest tonight = i.Tonight;

            // The user asked for it: now.
            UserChoice now = i.OthersSignedIn ? null : PickChoice(i.Choices, st, i.Now, "now");
            if (now != null && !(i.PreviousCountdownEnds.HasValue && i.PreviousCountdownEnds.Value >= now.WrittenAt))
            {
                d.Kind = RestartKind.Countdown;
                d.Seconds = NowSeconds;
                d.UserAsked = true; // 1.6 (P)
                d.Reason = "You chose to restart now.";
                if (tonight != null) { d.ChangeTonight = true; d.Tonight = null; }
                return d;
            }

            // 1.6 (P): everything below is a restart PatchVice starts.
            if (i.Paused)
            {
                d.Reason = "Updates are paused, so PatchVice does not restart the PC.";
                return d;
            }
            // 1.6 (P): an evening that passed during the pause is not made up for now.
            if (i.PauseEnded && tonight != null && tonight.At <= i.Now)
            {
                d.ChangeTonight = true;
                d.Tonight = null;
                return d;
            }

            // The user asked for it: tonight.
            UserChoice ton = i.OthersSignedIn ? null : PickChoice(i.Choices, st, i.Now, "tonight");
            if (i.PauseEnded && ton != null && NextTonight(ton.WrittenAt, i.Settings.TonightMinutes) <= i.Now) ton = null; // 1.6 (P)
            if (ton != null && (tonight == null || tonight.ChoiceWrittenAt < ton.WrittenAt))
            {
                tonight = new TonightRequest();
                tonight.ChoiceWrittenAt = ton.WrittenAt;
                tonight.At = NextTonight(ton.WrittenAt, i.Settings.TonightMinutes);
                d.ChangeTonight = true;
                d.Tonight = tonight;
            }
            if (tonight != null && i.Now - tonight.At > TimeSpan.FromMinutes(TonightLateMinutes))
            {
                // Missed (asleep or off then): the user chose the evening, not the next morning.
                d.ChangeTonight = true;
                d.Tonight = null;
                tonight = null;
            }
            if (tonight != null && i.OthersSignedIn)
            {
                // Someone else signed in since: the evening restart of one user is not done under them.
                d.ChangeTonight = true;
                d.Tonight = null;
                d.Reason = "The restart you chose for tonight is dropped: another user is signed in.";
                tonight = null;
            }
            if (tonight != null && tonight.At <= i.Now)
            {
                if (busyBlocks)
                {
                    TonightRequest later = new TonightRequest();
                    later.ChoiceWrittenAt = tonight.ChoiceWrittenAt;
                    later.At = i.Now.AddMinutes(PostponeMinutes);
                    d.ChangeTonight = true;
                    d.Tonight = later;
                    d.Reason = "The restart you chose for tonight waits: a call or presentation is going on.";
                    return d;
                }
                d.Kind = RestartKind.Countdown;
                d.Seconds = TonightSeconds;
                d.Reason = "The restart you chose for tonight.";
                d.ChangeTonight = true;
                d.Tonight = null;
                return d;
            }

            bool automaticWaits = RecentlyAsked(st, i.Now);

            // The deadline has passed.
            if (i.Plan.ForceRestart && (i.Settings == null || i.Settings.Enforcement == RestartEnforcement.Deadline) && deadline.HasValue && i.Now >= deadline.Value)
            {
                if (automaticWaits)
                {
                    d.Reason = "Windows was already asked to restart at " + st.LastCountdownAt.Value.ToString("HH:mm", CultureInfo.InvariantCulture) + ". PatchVice does not ask again so soon.";
                    return d;
                }
                if (busyBlocks)
                {
                    d.Reason = "The restart waits: a call or presentation is going on.";
                    return d;
                }
                if (i.ForceHeld != null)
                {
                    d.ForceHeld = i.ForceHeld;
                    d.Reason = i.ForceHeld;
                    return d;
                }
                d.Kind = RestartKind.Countdown;
                // Nobody signed in: a short countdown, so nobody signs in to a PC that restarts under them minutes later.
                d.Seconds = i.Signals.UserSignedIn ? Math.Max(60, Math.Min(3600, i.Plan.ForceRestartSeconds)) : NowSeconds;
                d.Reason = DeadlineReason;
                return d;
            }

            // Nobody is signed in and it is the restart window.
            if (!automaticWaits && !i.Signals.UserSignedIn && (i.InWindow != null ? i.InWindow(i.Now) : InWindow(i.Now, i.Settings)))
            {
                d.Kind = RestartKind.Countdown;
                d.Seconds = NowSeconds;
                d.Reason = "Nobody is signed in and it is the restart window.";
                return d;
            }
            return d;
        }

        public static string Comment(DateTime at)
        {
            return "PatchVice: updates need a restart. Save your work. The PC restarts at " + at.ToString("HH:mm", CultureInfo.InvariantCulture) + ".";
        }

        public static string ShutdownArguments(int seconds, DateTime at)
        {
            return "/r /t " + seconds.ToString(CultureInfo.InvariantCulture) + " /c \"" + Comment(at) + "\" /d p:2:17";
        }
    }
}
