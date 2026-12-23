namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.CompilerServices;
    using System.Text;

    // "Pause everything" (1.6, part P): a field of the hold feed. A pause only ever turns an install into a wait and stops the
    // restarts PatchVice starts by itself.
    public sealed class HoldPause
    {
        public const int MaxByLength = 120;

        // UTC.
        public DateTime Since;
        public string By = "";
        public string Reason = "";
        // UTC; null: until somebody ends it.
        public DateTime? Until;
        // Null: every ring.
        public List<Ring> Rings;

        public bool Covers(Ring ring)
        {
            return Rings == null || Rings.Contains(ring);
        }

        public bool Ended(DateTime nowUtc)
        {
            return Until.HasValue && Until.Value <= nowUtc;
        }

        // The pause when it has not ended at nowUtc, else null.
        public static HoldPause At(HoldPause p, DateTime nowUtc)
        {
            return p == null || p.Ended(nowUtc) ? null : p;
        }

        // Exactly "Pilot", "Early" or "Broad".
        public static bool TryRing(string s, out Ring ring)
        {
            ring = Ring.Broad;
            if (s == "Pilot") ring = Ring.Pilot;
            else if (s == "Early") ring = Ring.Early;
            else if (s != "Broad") return false;
            return true;
        }

        public static string CleanBy(string s)
        {
            string t = HoldFeed.CleanReason(s);
            StringBuilder b = new StringBuilder();
            foreach (char c in t) if (!HoldFeed.IsHiddenMark(c)) b.Append(c);
            t = b.ToString();
            return t.Length > MaxByLength ? t.Substring(0, MaxByLength).Trim() : t;
        }

        public static bool Same(HoldPause a, HoldPause b)
        {
            if (a == null || b == null) return a == b;
            return a.Since == b.Since && a.Until == b.Until && a.By == b.By && a.Reason == b.Reason && RingText(a) == RingText(b);
        }

        // "Early and Broad"; "all" for every ring.
        public static string RingText(HoldPause p)
        {
            if (p == null || p.Rings == null) return "all";
            List<string> l = new List<string>();
            foreach (Ring r in new Ring[] { Ring.Pilot, Ring.Early, Ring.Broad }) if (p.Rings.Contains(r)) l.Add(r.ToString());
            if (l.Count == 3) return "all";
            return string.Join(" and ", l.ToArray());
        }
    }

    // The pause on the PC, for one run. SmartModel.cs is fixed, so it hangs on the settings object of that run (as the fleet holds do).
    public static class PauseMerge
    {
        public const string Words = "Paused by your administrator";
        public const string RestartText = "A restart is waiting. PatchVice does not restart the PC while updates are paused. Restart it when it suits you.";

        static readonly ConditionalWeakTable<SmartSettings, HoldPause> table = new ConditionalWeakTable<SmartSettings, HoldPause>();

        // Puts the pause on the settings of this run (replaces an earlier call). A pause of other rings counts as none.
        public static void Apply(SmartSettings s, HoldPause p)
        {
            if (s == null) return;
            table.Remove(s);
            if (p != null && p.Covers(s.Ring)) table.Add(s, p);
        }

        // The pause in force for these settings at now (the local time of the PC), or null.
        public static HoldPause For(SmartSettings s, DateTime now)
        {
            HoldPause p;
            if (s == null || !table.TryGetValue(s, out p)) return null;
            return HoldPause.At(p, now.ToUniversalTime());
        }

        // "Paused by your administrator: Wi-Fi driver breaks docking."
        public static string Text(HoldPause p)
        {
            string r = p == null ? "" : HoldFeed.CleanReason(p.Reason).TrimEnd('.', ' ');
            return Words + (r.Length == 0 ? "" : ": " + r) + ".";
        }

        // Turns an update that could go in (now or later) into one that waits for the pause to end. Holds, what Smart updates never
        // installs and what is installed already keep their own reason.
        public static bool Gate(PlannedUpdate p, HoldPause pause)
        {
            if (p == null || pause == null) return false;
            if (p.Action == SmartAction.Wait)
            {
                if (p.Reason == WaitReason.Held || p.Reason == WaitReason.KindNotIncluded || p.Reason == WaitReason.Optional) return false;
                if (p.Finding != null && p.Finding.RestartPending) return false;
            }
            p.Action = SmartAction.Wait;
            p.Reason = WaitReason.Paused;
            p.NotBefore = pause.Until.HasValue ? (DateTime?)pause.Until.Value.ToLocalTime() : null;
            p.Text = Text(pause);
            return true;
        }
    }

    // What a page on this PC says about a pause.
    public static class PausedHere
    {
        // The warning for the Updates page, or null. feed: a fresh read of the hold feed (or its copy); status: the last run.
        public static string Message(HoldFeedResult feed, Ring ring, SmartStatus status, DateTime nowUtc)
        {
            string text = null;
            if (feed != null && feed.Source != "none")
            {
                HoldPause p = HoldPause.At(feed.Pause, nowUtc);
                if (p != null && p.Covers(ring)) text = PauseMerge.Text(p);
            }
            // Nothing could be read here: what the last run of Smart updates said.
            else if (status != null && SmartStatusExtra.Paused(status))
            {
                DateTime? until = SmartStatusExtra.PauseUntil(status);
                if (!until.HasValue || until.Value > nowUtc) text = SmartStatusExtra.PauseText(status) ?? PauseMerge.Words + ".";
            }
            return text == null ? null : text + " Installing by hand still works here. Check with your administrator before you do.";
        }

        // Reads the feed of this PC without changing its copy. Call it on a worker thread.
        public static string ReadThisPc()
        {
            string source = Policy.HoldFeed;
            if (string.IsNullOrWhiteSpace(source)) return null;
            HoldFeedClient c = HoldFeedClient.ForThisPc(null);
            c.LookOnly = true;
            HoldFeedResult r = c.Read(source, Policy.HoldFeedMaxAgeDays);
            return Message(r, SmartSettingsReader.Read().Ring, SmartStateStore.LoadStatus(SmartPaths.StatusFile), DateTime.UtcNow);
        }
    }
}
