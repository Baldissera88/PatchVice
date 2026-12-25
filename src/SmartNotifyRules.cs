namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // What /notify shows and when. Pure rules over the status, the time and the user's state; the window is elsewhere.

    public static class SmartNotifyText
    {
        public static string Clock(DateTime t)
        {
            return t.ToString("HH:mm", CultureInfo.InvariantCulture);
        }

        // "14:32" today, "tomorrow 09:00", or "Wed 23 Dec 17:00".
        public static string When(DateTime t, DateTime now)
        {
            if (t.Date == now.Date) return Clock(t);
            if (t.Date == now.Date.AddDays(1)) return "tomorrow " + Clock(t);
            return t.ToString("ddd d MMM", CultureInfo.InvariantCulture) + " " + Clock(t);
        }

        public static string Countdown(TimeSpan left)
        {
            if (left < TimeSpan.Zero) left = TimeSpan.Zero;
            int total = (int)Math.Ceiling(left.TotalSeconds);
            return (total / 60).ToString("00", CultureInfo.InvariantCulture) + ":" + (total % 60).ToString("00", CultureInfo.InvariantCulture);
        }

        public static string UpdatesInstalled(int n)
        {
            return n == 1 ? "1 update was installed. No restart needed." : n.ToString(CultureInfo.InvariantCulture) + " updates were installed. No restart needed.";
        }

        static string Updates(int n)
        {
            return n == 1 ? "1 update" : n.ToString(CultureInfo.InvariantCulture) + " updates";
        }

        // The line in the tray menu, and after "PatchVice: " in the text that shows when the mouse rests on the icon.
        // Windows shows at most 63 characters there, so a line has at most 52.
        public static string TrayLine(SmartStatus st, DateTime now)
        {
            if (st == null) return "Smart updates: no status yet";
            if (!st.Enabled) return "Smart updates are off";
            if (st.Notice == NoticeLevel.Countdown && st.CountdownEnds.HasValue && st.CountdownEnds.Value > now) return "Restarts at " + Clock(st.CountdownEnds.Value);
            // 1.6.1: a pause that has ended is not told, also when the status is from before its end.
            DateTime? until = SmartStatusExtra.PauseUntil(st);
            if (until.HasValue) until = until.Value.ToLocalTime();
            if (SmartStatusExtra.Paused(st) && !(until.HasValue && until.Value <= now))
                return "Paused by your administrator" + (until.HasValue ? " until " + When(until.Value, now) : "");
            if (st.Mode == SmartMode.ReportOnly)
            {
                // Waiting does not count what On would install at once, and Held is counted apart.
                int found = st.Waiting + st.Held;
                foreach (PlannedUpdate p in st.Items) if (p != null && p.Action == SmartAction.InstallNow) found++;
                if (found > 0) return "Report only. " + Updates(found) + " found.";
                return string.IsNullOrEmpty(st.LastError) ? "Report only. No updates found." : "Report only. The last run had a problem.";
            }
            if (st.Notice == NoticeLevel.DeadlineSoon && st.RestartDeadline.HasValue && st.RestartDeadline.Value <= now) return "Restart overdue";
            if (st.Notice == NoticeLevel.RestartNeeded || st.Notice == NoticeLevel.DeadlineSoon)
                return st.RestartDeadline.HasValue ? "Restart needed before " + When(st.RestartDeadline.Value, now) : "Restart needed to finish updates";
            if (st.Waiting > 0)
                return Updates(st.Waiting) + (st.Waiting == 1 ? " waits" : " wait") +
                       (st.NextWindowStart.HasValue && st.NextWindowStart.Value > now ? ", next window " + When(st.NextWindowStart.Value, now) : ".");
            if (!string.IsNullOrEmpty(st.LastError)) return "Smart updates: the last run had a problem";
            return "Smart updates are on. Nothing to do.";
        }
    }

    // What the notices remember between two checks.
    public sealed class NoticeMemory
    {
        public DateTime? RestartShownAt;
        public DateTime? DeadlineShownAt;
        // The WrittenAt of the status whose Info notice was shown.
        public DateTime? InfoShownFor;
        // The pending restart (the status' RestartPendingSince) whose countdown the user already postponed once.
        public DateTime? PostponedFor;
    }

    // One notice to show.
    public sealed class NoticeModel
    {
        public NoticeLevel Level;
        public string Title, Text;
        // Countdown: when the PC restarts.
        public DateTime? Ends;
        public DateTime? Deadline;
        public int AutoHideSeconds;
        // The label of the "tonight" button, or null when tonight is past the deadline.
        public string TonightLabel;
        public List<LaterOption> Later = new List<LaterOption>();
        // Countdown after the deadline: the user may postpone it once, by one hour.
        public bool CanPostpone;
        // The pending restart that the notice is about.
        public DateTime? PendingSince;
        // The status this notice comes from.
        public DateTime StatusWrittenAt;
        // Another user is signed in: "Restart now" and "Tonight" are not offered, and the text says why.
        public bool OthersSignedIn;
        // 1.6 (P): updates are paused: "Tonight" is not offered, PatchVice starts no restart then.
        public bool Paused;
    }

    public static class SmartNoticeRules
    {
        public const int RestartRepeatMinutes = 120;
        public const int DeadlineRepeatMinutes = 60;
        public const int InfoSeconds = 10;
        // A countdown with less left than this cannot be closed.
        public const int CountdownLockMinutes = 5;
        public const int InfoMaxAgeHours = 6;
        // A countdown that ended this long ago is not shown any more.
        public const int CountdownGraceSeconds = 30;

        public const string RestartTitle = "Restart to finish updates";
        public const string DefaultRestartText = "Some updates are installed and finish with a restart. Please save your work and restart when it suits you.";

        public static bool CountdownLocked(DateTime ends, DateTime now)
        {
            return ends - now < TimeSpan.FromMinutes(CountdownLockMinutes);
        }

        // The notice to show now, or null. snoozeUntil: the user's own "remind me later". lastBoot: statuses older than the last
        // start of Windows are not about this session. Busy blocks everything but a countdown.
        public static NoticeModel Decide(SmartStatus st, bool busy, DateTime now, NoticeMemory mem, DateTime? snoozeUntil, DateTime? lastBoot)
        {
            if (st == null || !st.Enabled || mem == null) return null;
            if (st.Notice == NoticeLevel.None) return null;
            if (lastBoot.HasValue && st.WrittenAt < lastBoot.Value) return null;
            NoticeModel m = new NoticeModel();
            m.Level = st.Notice;
            m.StatusWrittenAt = st.WrittenAt;
            m.Deadline = st.RestartDeadline;
            m.PendingSince = st.RestartPendingSince;
            m.OthersSignedIn = SmartStatusExtra.OtherUsers(st);
            m.Paused = SmartStatusExtra.Paused(st); // 1.6 (P)
            switch (st.Notice)
            {
                case NoticeLevel.Countdown:
                    {
                        DateTime? ends = st.CountdownEnds;
                        if (!ends.HasValue || ends.Value < now.AddSeconds(-CountdownGraceSeconds)) return null;
                        m.Ends = ends;
                        m.CanPostpone = st.RestartDeadline.HasValue && st.RestartDeadline.Value <= now && st.RestartPendingSince.HasValue &&
                            !SmartForce.SameInstant(mem.PostponedFor, st.RestartPendingSince) && ends.Value > now.AddSeconds(30);
                        m.Title = "Your PC restarts at " + SmartNotifyText.Clock(ends.Value);
                        m.Text = Present(st.NoticeText) ?? "Save your work. Windows restarts to finish the updates.";
                        return m;
                    }
                case NoticeLevel.RestartNeeded:
                    if (busy) return null;
                    if (snoozeUntil.HasValue && snoozeUntil.Value > now) return null;
                    if (mem.RestartShownAt.HasValue && now - mem.RestartShownAt.Value < TimeSpan.FromMinutes(RestartRepeatMinutes)) return null;
                    m.Title = RestartTitle;
                    m.Text = WithOthers(Present(st.NoticeText) ?? DefaultRestartText, st, now);
                    return m;
                case NoticeLevel.DeadlineSoon:
                    {
                        if (busy) return null;
                        if (mem.DeadlineShownAt.HasValue && now - mem.DeadlineShownAt.Value < TimeSpan.FromMinutes(DeadlineRepeatMinutes)) return null;
                        m.Title = st.RestartDeadline.HasValue && st.RestartDeadline.Value <= now ? "Your PC still needs a restart" : RestartTitle;
                        string text = Present(st.NoticeText) ?? DefaultRestartText;
                        if (st.RestartDeadline.HasValue && st.RestartDeadline.Value > now)
                        {
                            string when = SmartNotifyText.When(st.RestartDeadline.Value, now);
                            if (text.IndexOf(SmartNotifyText.Clock(st.RestartDeadline.Value), StringComparison.Ordinal) < 0)
                                text = text.TrimEnd() + " Restart before " + when + ".";
                        }
                        m.Text = WithOthers(text, st, now);
                        return m;
                    }
                case NoticeLevel.Info:
                    if (busy) return null;
                    if (st.Installed <= 0) return null;
                    if (now - st.WrittenAt > TimeSpan.FromHours(InfoMaxAgeHours)) return null;
                    if (mem.InfoShownFor.HasValue && mem.InfoShownFor.Value == st.WrittenAt) return null;
                    m.Title = "Updates installed";
                    m.Text = SmartNotifyText.UpdatesInstalled(st.Installed);
                    m.AutoHideSeconds = InfoSeconds;
                    return m;
            }
            return null;
        }

        static string WithOthers(string text, SmartStatus st, DateTime now)
        {
            string others = SmartStatusExtra.OthersText(st, now);
            return others == null ? text : text.TrimEnd() + " " + others;
        }

        static string Present(string s)
        {
            return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
        }

        // The buttons that make sense with the deadline and the settings.
        public static void Offer(NoticeModel m, SmartSettings settings, DateTime now)
        {
            if (m == null || (m.Level != NoticeLevel.RestartNeeded && m.Level != NoticeLevel.DeadlineSoon)) return;
            int minutes = settings != null ? settings.TonightMinutes : 22 * 60;
            if (!m.OthersSignedIn && !m.Paused && SmartChoiceRules.TonightFits(now, minutes, m.Deadline))
                m.TonightLabel = "Tonight at " + SmartNotifyText.Clock(SmartChoiceRules.TonightTime(now, minutes));
            m.Later = SmartChoiceRules.LaterOptions(now, m.Deadline);
        }

        // The restart choices for the tray menu, which the keyboard can reach (the card never takes focus): Tonight and Remind me later
        // as the card would offer them now. Null when no restart notice applies (none pending, or a countdown that cannot be delayed).
        public static NoticeModel TrayOffer(SmartStatus st, SmartSettings settings, DateTime now)
        {
            if (st == null || !st.Enabled) return null;
            if (st.Notice != NoticeLevel.RestartNeeded && st.Notice != NoticeLevel.DeadlineSoon) return null;
            NoticeModel m = new NoticeModel();
            m.Level = st.Notice;
            m.Deadline = st.RestartDeadline;
            m.StatusWrittenAt = st.WrittenAt;
            m.OthersSignedIn = SmartStatusExtra.OtherUsers(st);
            m.Paused = SmartStatusExtra.Paused(st); // 1.6 (P)
            Offer(m, settings, now);
            return m;
        }

        // The notice was put on screen.
        public static void MarkShown(NoticeModel m, NoticeMemory mem, DateTime now)
        {
            if (m == null || mem == null) return;
            if (m.Level == NoticeLevel.RestartNeeded) mem.RestartShownAt = now;
            else if (m.Level == NoticeLevel.DeadlineSoon) { mem.DeadlineShownAt = now; mem.RestartShownAt = now; }
            else if (m.Level == NoticeLevel.Info) mem.InfoShownFor = m.StatusWrittenAt;
        }
    }
}
