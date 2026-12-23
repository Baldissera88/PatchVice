namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // Decides what Smart updates installs now and what waits, from the rules in docs/SMART-UPDATES.md. Pure: no clock (sig.Now),
    // no registry, no files. Plan() writes one thing into the state: st.FirstSeen for updates it sees for the first time.
    public static class SmartPlanner
    {
        // The window opens at the start time on RestartDay and stays open for this many days, until a restart was asked for.
        public const int WindowOpenDays = 6;
        static readonly TimeSpan EveryTolerance = TimeSpan.FromHours(12);

        public static SmartPlan Plan(List<UpdateFinding> findings, SmartSettings s, SmartState st, SmartSignals sig, DeviceInfo d)
        {
            return Plan(findings, s, st, sig, d, null);
        }

        // With the 1.3 facts: a security fix may skip the ring wait (BIOS: at most down to the Early ring), and BIOS settings that wait
        // for the next restart are said in the summary. Holds, deadlines and every restart rule are the same.
        public static SmartPlan Plan(List<UpdateFinding> findings, SmartSettings s, SmartState st, SmartSignals sig, DeviceInfo d, SmartSecurity sec)
        {
            if (s == null) s = SmartSettingsReader.Defaults(Ring.Broad);
            if (st == null) st = new SmartState();
            if (sig == null) sig = new SmartSignals();
            DateTime now = sig.Now;
            SmartPlan plan = new SmartPlan();
            plan.NextWindowStart = NextWindowStart(now, s, st, true);

            bool windowOpen = InWindow(now, s, st);
            bool windowRuleOk = RuleOk(now, s, st);
            bool pending = st.RestartPendingSince != null;

            if (findings != null)
            {
                foreach (UpdateFinding f in findings)
                {
                    if (f == null || f.Update == null || f.State != UpdateState.Available) continue;
                    plan.Items.Add(PlanOne(f, s, st, sig, now, windowOpen, windowRuleOk, pending, plan.NextWindowStart, sec));
                }
            }

            bool restartInstalling = false;
            foreach (PlannedUpdate p in plan.Items)
                if (p.Action == SmartAction.InstallNow && p.NeedsRestart) restartInstalling = true;

            Notice(plan, s, st, sig, now, restartInstalling);
            plan.Summary = Summary(plan, now);
            string bios = sec == null ? null : SmartSecurityRules.BiosLine(sec.BiosChanges, sec.BiosEnforce);
            if (bios != null) plan.Summary = plan.Summary + " " + bios;
            return plan;
        }

        // The security reason ("Security fix (CVE-..., known exploited): no ring wait.") goes in front of the text of whatever the update
        // waits for next (the restart window, a gate) or of "Installs now.".
        static PlannedUpdate PlanOne(UpdateFinding f, SmartSettings s, SmartState st, SmartSignals sig, DateTime now,
            bool windowOpen, bool windowRuleOk, bool pending, DateTime? nextWindow, SmartSecurity sec)
        {
            string note = null;
            PlannedUpdate p = PlanCore(f, s, st, sig, now, windowOpen, windowRuleOk, pending, nextWindow, sec, ref note);
            // 1.6 (P): a pause only makes an update wait, and wins over approvals and every "skips the wait".
            HoldPause pause = PauseMerge.For(s, now);
            if (pause != null && PauseMerge.Gate(p, pause)) return p;
            if (note != null && !SmartSecurityRules.IsSecurityText(p.Text)) p.Text = note + " " + p.Text;
            return p;
        }

        static PlannedUpdate PlanCore(UpdateFinding f, SmartSettings s, SmartState st, SmartSignals sig, DateTime now,
            bool windowOpen, bool windowRuleOk, bool pending, DateTime? nextWindow, SmartSecurity sec, ref string secNote)
        {
            CatalogUpdate u = f.Update;
            string key = SmartKeys.Of(u);
            PlannedUpdate p = new PlannedUpdate();
            p.Finding = f;
            p.Action = SmartAction.Wait;
            p.NeedsRestart = SmartDisruptive.NeedsRestart(u);
            p.Disruptive = SmartDisruptive.IsDisruptive(f);

            if (!st.FirstSeen.ContainsKey(key)) st.FirstSeen[key] = now;

            // 0. installed already (by PatchVice, in any way) and waiting for the restart that makes Windows use it
            if (f.RestartPending)
            {
                p.Reason = WaitReason.RestartAlreadyPending;
                p.NotBefore = nextWindow;
                p.Text = "Installed already. Windows uses it after the restart that is waiting.";
                return p;
            }
            // 1. holds
            string why = HeldBy(u, key, s, st);
            if (why != null)
            {
                p.Reason = WaitReason.Held;
                p.Text = why;
                return p;
            }
            // 1.5 (A) approve first, after the holds. It only makes an update wait. Kinds and optional updates that Smart updates never
            // installs keep their own reason below, so nobody is asked to approve them.
            if (s.Kinds.Contains(u.Kind) && (u.Kind != UpdateKind.Bios || s.AllowBios) && (u.Severity != Severity.Optional || s.IncludeOptional))
            {
                string approval = ApprovalMerge.TextFor(s, u, key);
                if (approval != null)
                {
                    p.Reason = WaitReason.NeedsApproval;
                    p.Text = approval;
                    return p;
                }
            }
            // 2. kinds
            if (u.Kind == UpdateKind.Bios && !s.AllowBios)
            {
                p.Reason = WaitReason.KindNotIncluded;
                p.Text = "BIOS updates are switched off for Smart updates.";
                return p;
            }
            if (!s.Kinds.Contains(u.Kind))
            {
                p.Reason = WaitReason.KindNotIncluded;
                p.Text = "This kind of update is not part of Smart updates.";
                return p;
            }
            // 3. optional
            if (u.Severity == Severity.Optional && !s.IncludeOptional)
            {
                p.Reason = WaitReason.Optional;
                p.Text = "Optional updates are not installed by Smart updates.";
                return p;
            }
            // 4. failures
            int fails;
            if (st.Failures.TryGetValue(key, out fails) && fails > 0)
            {
                if (fails >= 3)
                {
                    p.Reason = WaitReason.Failed;
                    p.Text = "Failed 3 times. Smart updates tries again when a newer version is out.";
                    return p;
                }
                DateTime last;
                if (st.LastFailure.TryGetValue(key, out last))
                {
                    DateTime retry = last.AddDays(Math.Pow(2, fails - 1));
                    if (now < retry)
                    {
                        p.Reason = WaitReason.Failed;
                        p.NotBefore = retry;
                        p.Text = "Failed " + SmartText.Count(fails, "time") + ". Tries again " + SmartText.At(retry, now) + ".";
                        return p;
                    }
                }
            }
            // 5. ring wait
            if (!(u.Severity == Severity.Critical && s.CriticalSkipsWait))
            {
                int days;
                if (!s.WaitDays.TryGetValue(u.Kind, out days)) days = 0;
                if (days > 0 && SmartSecurityRules.Skips(sec, u))
                {
                    int cut = SmartSecurityRules.ReducedDays(u.Kind, days);
                    if (cut < days)
                    {
                        secNote = SmartSecurityRules.Label(sec, u) + (cut == 0 ? ": no ring wait." : ": waits only as long as the Early ring.");
                        days = cut;
                    }
                }
                DateTime release = u.ReleaseDate.HasValue ? u.ReleaseDate.Value : st.FirstSeen[key];
                DateTime ready = release.Date.AddDays(days);
                if (now < ready)
                {
                    p.Reason = WaitReason.RingWait;
                    p.NotBefore = ready;
                    string from = u.ReleaseDate.HasValue ? "the release on " + u.ReleaseDate.Value.ToString("d MMM", System.Globalization.CultureInfo.InvariantCulture)
                        : "the day it was first seen";
                    p.Text = (secNote != null ? secNote + " " : "") + "Waits until " + SmartText.Day(ready, now) + " (" + (secNote != null ? Ring.Early : s.Ring) + " ring: " + SmartText.Count(days, "day") + " after " + from + ").";
                    return p;
                }
            }

            // 6. schedule
            if (!p.NeedsRestart)
            {
                if (p.Disruptive && !(!sig.UserSignedIn || sig.SessionLocked == true || (sig.IdleMinutes.HasValue && sig.IdleMinutes.Value >= s.IdleMinutes) || windowOpen))
                {
                    p.Reason = WaitReason.Disruptive;
                    p.NotBefore = NextWindowStart(now, s, st, false);
                    p.Text = "Can interrupt your work, so it waits until the PC is locked, signed out or idle for " + SmartText.Count(s.IdleMinutes, "minute") +
                        ", or until the restart window" + AtText(p.NotBefore, now, " on ") + ".";
                    return p;
                }
            }
            else if (pending)
            {
                p.Reason = WaitReason.RestartAlreadyPending;
                p.NotBefore = nextWindow;
                p.Text = "Waits for the restart that is already needed. It goes in the next restart window" + AtText(nextWindow, now, " on ") + ".";
                return p;
            }
            else if (!sig.WindowsRestartPending && !(windowOpen && windowRuleOk))
            {
                p.Reason = WaitReason.RestartWindow;
                p.NotBefore = nextWindow;
                p.Text = "Waits for the restart window" + AtText(nextWindow, now, " on ") + ".";
                return p;
            }

            // 6b. A package that restarts or shuts down the PC itself (Lenovo reboot type 1 or 4) runs only when nobody is signed in.
            if (RestartsItself(u) && sig.UserSignedIn)
            {
                p.Reason = WaitReason.RestartWindow;
                p.NotBefore = nextWindow;
                p.Text = "This package restarts the PC by itself, so it installs only when nobody is signed in.";
                return p;
            }

            // 7. gates
            if (sig.UserBusy == true)
            {
                p.Reason = WaitReason.UserBusy;
                string r = sig.UserBusyReason;
                p.Text = "Waits because you are busy" + (string.IsNullOrEmpty(r) ? "" : " (" + r + ")") + ". Tries again later.";
                return p;
            }
            bool onBattery = sig.OnAc == false;
            bool unknownPower = sig.OnAc == null && sig.HasBattery == true;
            bool fw = u.Kind == UpdateKind.Bios || u.Kind == UpdateKind.Firmware;
            if (fw && (onBattery || unknownPower))
            {
                p.Reason = WaitReason.Power;
                p.Text = "Waits for AC power. BIOS and firmware are never installed on battery.";
                return p;
            }
            if (onBattery && (Policy.RequireAcPower || (sig.BatteryPercent.HasValue && sig.BatteryPercent.Value < s.MinBatteryPercent)))
            {
                p.Reason = WaitReason.Power;
                p.Text = Policy.RequireAcPower ? "Waits for AC power." : "Waits until the battery is at " + s.MinBatteryPercent + " % or the PC is plugged in.";
                return p;
            }
            if (sig.Metered == true && u.Size > s.MeteredMaxBytes)
            {
                p.Reason = WaitReason.Metered;
                p.Text = "Waits for a connection that is not metered (" + (u.Size / (1024 * 1024)) + " MB).";
                return p;
            }

            p.Action = SmartAction.InstallNow;
            p.Reason = WaitReason.None;
            if (p.NeedsRestart && sig.WindowsRestartPending && !pending && !(windowOpen && windowRuleOk))
                p.Text = "Installs now and finishes with the restart Windows already needs.";
            else if (p.NeedsRestart)
                p.Text = "Installs now in the restart window. A restart finishes it.";
            else
                p.Text = "Installs now.";
            return p;
        }

        // The package restarts or shuts down the PC on its own (Lenovo reboot type 1 or 4).
        public static bool RestartsItself(CatalogUpdate u)
        {
            return u != null && (u.Reboot == RebootBehavior.PackageReboots || u.Reboot == RebootBehavior.Shutdown);
        }

        // " on Wednesday 23 Dec at 17:00" or " tonight at 17:00".
        static string AtText(DateTime? t, DateTime now, string prefix)
        {
            if (!t.HasValue) return "";
            string d = SmartText.Day(t.Value, now);
            bool relative = d == "today" || d == "tomorrow" || d == "yesterday";
            return (relative ? " " : prefix) + SmartText.At(t.Value, now);
        }

        static string HeldBy(CatalogUpdate u, string key, SmartSettings s, SmartState st)
        {
            foreach (string h in s.Holds)
            {
                if (string.IsNullOrEmpty(h)) continue;
                if (string.Equals(h, u.Id, StringComparison.OrdinalIgnoreCase) || string.Equals(h, key, StringComparison.OrdinalIgnoreCase) ||
                    SmartDisruptive.ContainsWord(u.Title, h))
                    return "Held by your administrator. It is not installed.";
            }
            // 1.4 fleet hold: a hold of the hold feed (it only adds holds).
            string byFleet = FleetHoldMerge.TextFor(s, u, key);
            if (byFleet != null) return byFleet;
            foreach (string h in st.LocalHolds)
            {
                if (string.IsNullOrEmpty(h)) continue;
                if (string.Equals(h, key, StringComparison.OrdinalIgnoreCase) ||
                    (!string.IsNullOrEmpty(u.Family) && string.Equals(h, u.Family, StringComparison.OrdinalIgnoreCase)))
                    return "Held on this PC after the health check found a problem. It is not installed.";
            }
            return null;
        }

        // ---- the restart window ----

        // The window start on a date, in local wall clock time (no 24 hour arithmetic, so a daylight saving change does not move it).
        public static DateTime WindowStart(DateTime date, SmartSettings s)
        {
            return date.Date.AddMinutes(s.RestartWindowStartMinutes);
        }

        // Whether a date is a window day: every day (Daily), RestartDay (Weekly), or the MonthlyWeek'th RestartDay of the month (Monthly,
        // 5 = the last one).
        public static bool IsWindowDay(DateTime date, SmartSettings s)
        {
            if (s.Schedule == RestartSchedule.Daily) return true;
            if (date.DayOfWeek != s.RestartDay) return false;
            if (s.Schedule == RestartSchedule.Weekly) return true;
            int week = s.MonthlyWeek;
            if (week >= 5) return date.Day + 7 > DateTime.DaysInMonth(date.Year, date.Month);
            return (date.Day - 1) / 7 + 1 == week;
        }

        // The latest window start at or before now.
        public static DateTime RecentWindowStart(DateTime now, SmartSettings s)
        {
            DateTime d = now.Date;
            int back = s.Schedule == RestartSchedule.Monthly ? 70 : 8;
            for (int i = 0; i < back; i++)
            {
                if (IsWindowDay(d, s))
                {
                    DateTime start = WindowStart(d, s);
                    if (start <= now) return start;
                }
                d = d.AddDays(-1);
            }
            return WindowStart(now.Date, s);
        }

        // The "every N days" rule: at least RestartEveryDays (less 12 hours) since the last restart PatchVice asked for.
        public static bool RuleOk(DateTime at, SmartSettings s, SmartState st)
        {
            if (st.LastRestartRequested == null) return true;
            return at - st.LastRestartRequested.Value >= TimeSpan.FromDays(s.RestartEveryDays) - EveryTolerance;
        }

        // Weekly and Monthly: open from the window start to the end of that day. A PC that was off then (the run before this one was
        // before the start) still counts for up to 6 days after the start, so Thursday morning is in the window when the PC was off on
        // Wednesday evening. Daily: open until 06:00 the next morning or the next start, whichever comes first. In every case the window
        // is closed once a restart was asked for since the start. st.LastRun must be the time of the run before this one.
        public static bool InWindow(DateTime now, SmartSettings s, SmartState st)
        {
            DateTime start = RecentWindowStart(now, s);
            if (st != null && st.LastRestartRequested != null && st.LastRestartRequested.Value >= start) return false;
            if (s.Schedule == RestartSchedule.Daily)
            {
                DateTime nextStart = WindowStart(start.Date.AddDays(1), s);
                DateTime morning = start.Date.AddDays(1).AddHours(6);
                return now < (nextStart < morning ? nextStart : morning);
            }
            if (now.Date == start.Date) return true;
            bool missed = st != null && st.LastRun.HasValue && st.LastRun.Value < start;
            return missed && now < start.AddDays(WindowOpenDays);
        }

        // The next window start after now. With applyRule, one that the every-days rule allows.
        public static DateTime? NextWindowStart(DateTime now, SmartSettings s, SmartState st, bool applyRule)
        {
            DateTime d = now.Date;
            for (int i = 0; i < 1200; i++)
            {
                if (IsWindowDay(d, s))
                {
                    DateTime start = WindowStart(d, s);
                    if (start > now && (!applyRule || RuleOk(start, s, st))) return start;
                }
                d = d.AddDays(1);
            }
            return null;
        }

        // ---- the restart notice ----

        static void Notice(SmartPlan plan, SmartSettings s, SmartState st, SmartSignals sig, DateTime now, bool restartInstalling)
        {
            plan.Notice = NoticeLevel.None;
            int count = 0;
            foreach (TouchedUpdate t in st.AwaitingCheck)
                if (t != null && t.NeedsRestart) count++;
            foreach (PlannedUpdate p in plan.Items)
                if (p.Action == SmartAction.InstallNow && p.NeedsRestart) count++;

            // 1.6 (P): while paused there is no deadline and no countdown; the person may still restart.
            if (st.RestartPendingSince != null && PauseMerge.For(s, now) != null)
            {
                plan.Notice = NoticeLevel.RestartNeeded;
                plan.NoticeText = PauseMerge.RestartText;
            }
            else if (st.RestartPendingSince != null)
            {
                DateTime deadline = st.RestartDeadline.HasValue ? st.RestartDeadline.Value : st.RestartPendingSince.Value.AddHours(s.RestartDeadlineHours);
                plan.RestartDeadline = deadline;
                double left = (deadline - now).TotalHours;
                if (left <= 0 && (s.Enforcement == RestartEnforcement.Remind || s.Mode == SmartMode.ReportOnly))
                {
                    // Never forced: the notice comes back every hour, and the status says the restart is overdue.
                    plan.Notice = NoticeLevel.DeadlineSoon;
                    plan.NoticeText = SmartForce.RemindText;
                }
                else if (left <= 0)
                {
                    if (sig.UserBusy == true && now < deadline.AddHours(s.DeadlineGraceHours))
                    {
                        plan.Notice = NoticeLevel.DeadlineSoon;
                        plan.NoticeText = "The restart is overdue. It starts when your call or presentation ends.";
                    }
                    else
                    {
                        plan.Notice = NoticeLevel.Countdown;
                        plan.ForceRestart = true;
                        plan.NoticeText = "This PC restarts in " + SmartText.Span(TimeSpan.FromSeconds(plan.ForceRestartSeconds)) + " to finish " + Updates(count) + ". Save your work.";
                    }
                }
                else if (left <= 4)
                {
                    plan.Notice = NoticeLevel.DeadlineSoon;
                    plan.NoticeText = "Restart by " + SmartText.At(deadline, now) + " to finish " + Updates(count) + ". Restart soon.";
                }
                else
                {
                    plan.Notice = NoticeLevel.RestartNeeded;
                    plan.NoticeText = "Restart by " + SmartText.At(deadline, now) + " to finish " + Updates(count) + ".";
                }
            }
            else if (restartInstalling)
            {
                DateTime deadline = now.AddHours(s.RestartDeadlineHours);
                plan.RestartDeadline = deadline;
                plan.Notice = NoticeLevel.RestartNeeded;
                plan.NoticeText = "Restart by " + SmartText.At(deadline, now) + " to finish " + Updates(count) + "." +
                    (sig.WindowsRestartPending ? " Windows needs this restart too." : "");
            }
        }

        static string Updates(int n)
        {
            return n <= 0 ? "the updates" : SmartText.Count(n, "update");
        }

        static string Summary(SmartPlan plan, DateTime now)
        {
            int install = 0, window = 0, ring = 0, held = 0, failed = 0, busy = 0, approval = 0, paused = 0; // 1.5 (A), 1.6 (P)
            foreach (PlannedUpdate p in plan.Items)
            {
                if (p.Action == SmartAction.InstallNow) { install++; continue; }
                switch (p.Reason)
                {
                    case WaitReason.Held: held++; break;
                    case WaitReason.RingWait: ring++; break;
                    case WaitReason.RestartWindow: case WaitReason.RestartAlreadyPending: window++; break;
                    case WaitReason.Failed: failed++; break;
                    case WaitReason.NeedsApproval: approval++; break; // 1.5 (A)
                    case WaitReason.Paused: paused++; break; // 1.6 (P)
                    case WaitReason.Disruptive: case WaitReason.UserBusy: case WaitReason.Power: case WaitReason.Metered: busy++; break;
                }
            }
            List<string> parts = new List<string>();
            if (install > 0) parts.Add(SmartText.Count(install, "update") + SmartText.Plural(install, " installs", " install") + " now.");
            if (window > 0)
            {
                DateTime? w = plan.NextWindowStart;
                parts.Add(window.ToString() + SmartText.Plural(window, " waits", " wait") + " for the restart window" + AtText(w, now, " on ") + ".");
            }
            if (busy > 0) parts.Add(busy.ToString() + SmartText.Plural(busy, " waits", " wait") + " for a better moment.");
            if (ring > 0) parts.Add(ring.ToString() + SmartText.Plural(ring, " waits", " wait") + " for its ring.");
            if (failed > 0) parts.Add(failed.ToString() + SmartText.Plural(failed, " failed and waits", " failed and wait") + " to retry.");
            if (approval > 0) parts.Add(approval.ToString() + SmartText.Plural(approval, " waits", " wait") + " for approval."); // 1.5 (A)
            if (paused > 0) parts.Add(paused.ToString() + SmartText.Plural(paused, " waits", " wait") + " for the pause to end."); // 1.6 (P)
            if (held > 0) parts.Add(held.ToString() + SmartText.Plural(held, " is held", " are held") + FleetHoldMerge.SummaryPart(plan) + ".");
            if (parts.Count == 0) return "Nothing to install.";
            return string.Join(" ", parts.ToArray());
        }
    }
}
