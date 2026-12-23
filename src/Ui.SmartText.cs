namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Text;

    // The words of the Smart updates page, as plain functions so they can be tested.
    public static class SmartPageText
    {
        public static readonly string[] WeekWords = { "First", "Second", "Third", "Fourth", "Last" };

        public static string WeekWord(int week)
        {
            int w = Math.Max(1, Math.Min(5, week));
            return WeekWords[w - 1];
        }

        static string Ordinal(int week)
        {
            switch (Math.Max(1, Math.Min(5, week)))
            {
                case 1: return "1st";
                case 2: return "2nd";
                case 3: return "3rd";
                case 4: return "4th";
                default: return "last";
            }
        }

        // "Every day at 17:00", "Every Wednesday at 17:00", "The 2nd Wednesday of each month at 17:00".
        public static string ScheduleLine(SmartSettings s)
        {
            string time = SmartText.Clock(s.RestartWindowStartMinutes);
            if (s.Schedule == RestartSchedule.Daily) return "Every day at " + time;
            if (s.Schedule == RestartSchedule.Monthly) return "The " + Ordinal(s.MonthlyWeek) + " " + s.RestartDay + " of each month at " + time;
            return "Every " + s.RestartDay + " at " + time;
        }

        // The schedule and the next window: "Every Wednesday at 17:00 - next: Wednesday 23 Dec".
        public static string NextWindowLine(SmartSettings s, DateTime? next, DateTime now)
        {
            string line = ScheduleLine(s);
            if (next.HasValue)
            {
                string day = SmartText.Day(next.Value, now);
                line += " \u2014 next: " + (day == "today" || day == "tomorrow" ? SmartText.At(next.Value, now) : day);
            }
            return line;
        }

        public static string ReasonLabel(WaitReason r)
        {
            switch (r)
            {
                case WaitReason.Held: return "On hold";
                case WaitReason.KindNotIncluded: return "Not part of Smart updates";
                case WaitReason.Optional: return "Optional";
                case WaitReason.RingWait: return "Waiting period";
                case WaitReason.RestartWindow: return "Restart window";
                case WaitReason.Disruptive: return "Waits for a quiet moment";
                case WaitReason.UserBusy: return "You are busy";
                case WaitReason.Power: return "Needs AC power";
                case WaitReason.Metered: return "Metered connection";
                case WaitReason.RestartAlreadyPending: return "Restart pending";
                case WaitReason.NotSure: return "Needs a decision";
                case WaitReason.Failed: return "Failed, tries again";
                case WaitReason.NeedsApproval: return "Waits for approval"; // 1.5 (A)
                case WaitReason.Paused: return "Paused"; // 1.6 (P)
                default: return "Waiting";
            }
        }

        public static int ReasonTone(WaitReason r)
        {
            switch (r)
            {
                case WaitReason.Held:
                case WaitReason.Failed: return Chips.Bad;
                case WaitReason.RestartWindow:
                case WaitReason.RestartAlreadyPending:
                case WaitReason.NeedsApproval: // 1.5 (A)
                case WaitReason.Paused: // 1.6 (P)
                case WaitReason.NotSure: return Chips.Warn;
                case WaitReason.KindNotIncluded:
                case WaitReason.Optional: return Chips.Neutral;
                default: return Chips.Accent;
            }
        }

        // 1.5.1: the right hand text of a waiting update says what its date is, so it is not read as a date of the driver.
        public static string WhenText(PlannedUpdate p)
        {
            if (p == null || !p.NotBefore.HasValue) return null;
            DateTime d = p.NotBefore.Value;
            string day = d.ToString("ddd d MMM", System.Globalization.CultureInfo.InvariantCulture);
            switch (p.Reason)
            {
                case WaitReason.RingWait: return "waits until " + day;
                case WaitReason.Paused: return "paused until " + day + " " + SmartText.Clock(d); // 1.6 (P)
                case WaitReason.Failed: return "tries again " + day;
                case WaitReason.RestartWindow:
                case WaitReason.RestartAlreadyPending:
                case WaitReason.Disruptive: return "next window " + day + " " + SmartText.Clock(d);
                default: return "from " + day;
            }
        }

        // 1.5.1: the second line of a waiting update: the vendor's release date (when known), then why it waits.
        public static string WaitLine(PlannedUpdate p, DateTime now)
        {
            string text = p == null ? null : p.Text;
            CatalogUpdate u = p == null || p.Finding == null ? null : p.Finding.Update;
            if (u == null || !u.ReleaseDate.HasValue) return text;
            DateTime r = u.ReleaseDate.Value;
            string released = "Released " + r.ToString(r.Year == now.Year ? "d MMM" : "d MMM yyyy", System.Globalization.CultureInfo.InvariantCulture) + ".";
            return string.IsNullOrEmpty(text) ? released : released + " " + text;
        }

        public static string KindLabel(UpdateKind k)
        {
            return k == UpdateKind.Bios ? "BIOS" : k.ToString();
        }

        // The items that wait, grouped by reason in the order of the enum. Installs now (None) are left out.
        public static List<KeyValuePair<WaitReason, List<PlannedUpdate>>> Groups(SmartStatus st)
        {
            List<KeyValuePair<WaitReason, List<PlannedUpdate>>> g = new List<KeyValuePair<WaitReason, List<PlannedUpdate>>>();
            if (st == null) return g;
            foreach (WaitReason r in Enum.GetValues(typeof(WaitReason)))
            {
                if (r == WaitReason.None) continue;
                List<PlannedUpdate> l = new List<PlannedUpdate>();
                foreach (PlannedUpdate p in st.Items) if (p != null && p.Action == SmartAction.Wait && p.Reason == r) l.Add(p);
                if (l.Count > 0) g.Add(new KeyValuePair<WaitReason, List<PlannedUpdate>>(r, l));
            }
            return g;
        }

        // The installs of the last 7 days that worked, newest first.
        public static List<HistoryEntry> Recent(List<HistoryEntry> all, DateTime now)
        {
            List<HistoryEntry> l = new List<HistoryEntry>();
            if (all == null) return l;
            foreach (HistoryEntry e in all)
                if (e != null && e.Time >= now.AddDays(-7) && e.Time <= now.AddMinutes(5) && (e.Result ?? "").StartsWith("Success", StringComparison.Ordinal)) l.Add(e);
            l.Sort(delegate (HistoryEntry a, HistoryEntry b) { return b.Time.CompareTo(a.Time); });
            return l;
        }

        public static string Headline(SmartSettings s, SmartStatus st)
        {
            if (s == null || !s.Enabled || s.Mode == SmartMode.Off) return "Smart updates are off.";
            if (s.Mode == SmartMode.ReportOnly) return "Smart updates are in report only mode. Ring: " + s.Ring + ".";
            return "Smart updates are on. Ring: " + s.Ring + ".";
        }

        // What the Restart card promises about the restart at the deadline.
        public static string RestartPromise(SmartSettings s, ActiveHours hours)
        {
            if (s == null) return "";
            if (s.Mode == SmartMode.ReportOnly) return "Report only: PatchVice does not restart this PC.";
            if (s.Enforcement == RestartEnforcement.Remind)
                return "PatchVice never restarts this PC by itself. After the deadline the reminder comes back every hour.";
            string text = "At the deadline PatchVice restarts the PC after a 15 minute countdown, never during a call or a presentation";
            if (s.ForceOutsideActiveHoursOnly && hours != null) text += ", and outside your active hours (" + hours.Text() + ")";
            return text + ".";
        }

        public static string Detail(SmartSettings s, SmartStatus st, DateTime now)
        {
            if (s != null && s.Enabled && s.Mode == SmartMode.ReportOnly)
            {
                string r = "PatchVice checks and plans, but installs nothing and never restarts the PC. Switch to On when the report looks right.";
                if (st != null && !string.IsNullOrEmpty(st.Summary)) r = st.Summary + " " + r;
                if (st != null && st.BlockedVendorRestarts > 0) r += " " + BlockedLine(st.BlockedVendorRestarts);
                return r + (st != null ? " Last run " + SmartText.Day(st.WrittenAt, now) + " at " + SmartText.Clock(st.WrittenAt) + "." : "");
            }
            if (s == null || !s.Enabled)
                return "PatchVice installs nothing by itself. Turn Smart updates on to install drivers and BIOS updates in the background, with one restart window.";
            if (st == null) return "No run yet. The first run is at the next daily time, or use Run now.";
            string line = !string.IsNullOrEmpty(st.Summary) ? st.Summary : "Nothing to do.";
            if (!string.IsNullOrEmpty(st.LastError)) line += " Last problem: " + st.LastError;
            if (st.BlockedVendorRestarts > 0) line += " " + BlockedLine(st.BlockedVendorRestarts);
            return line + " Last run " + SmartText.Day(st.WrittenAt, now) + " at " + SmartText.Clock(st.WrittenAt) + ".";
        }

        public static string BlockedLine(int n)
        {
            return "PatchVice stopped " + SmartText.Count(n, "restart") + " that vendor installers started (last 30 days).";
        }

        // A text for a support ticket.
        public static string Ticket(SmartSettings s, SmartStatus st, DateTime now)
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("PatchVice Smart updates on " + Environment.MachineName);
            b.AppendLine(Headline(s, st));
            if (s != null) b.AppendLine("Restart window: " + ScheduleLine(s) + (s.FromPolicy ? " (set by policy)" : ""));
            if (st == null) { b.AppendLine("No status yet."); return b.ToString(); }
            b.AppendLine("Status written: " + st.WrittenAt.ToString("yyyy-MM-dd HH:mm"));
            if (!string.IsNullOrEmpty(st.Summary)) b.AppendLine(st.Summary);
            if (st.RestartDeadline.HasValue) b.AppendLine("Restart needed before " + SmartText.At(st.RestartDeadline.Value, now));
            if (st.NextWindowStart.HasValue) b.AppendLine("Next restart window: " + SmartText.At(st.NextWindowStart.Value, now));
            foreach (KeyValuePair<WaitReason, List<PlannedUpdate>> g in Groups(st))
            {
                b.AppendLine(ReasonLabel(g.Key) + ":");
                foreach (PlannedUpdate p in g.Value) b.AppendLine("  " + p.Finding.Update.Title + " (" + KindLabel(p.Finding.Update.Kind) + ")");
            }
            foreach (HealthFinding h in st.Health) b.AppendLine("Health: " + h.Text);
            if (!string.IsNullOrEmpty(st.LastError)) b.AppendLine("Last problem: " + st.LastError);
            return b.ToString();
        }
    }
}
