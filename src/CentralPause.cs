namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // How far a pause has reached, from the reports in the store.
    public sealed class PauseReach
    {
        // PCs with Smart updates on in the paused rings, and those that cannot be reached whatever their ring.
        public int Targets, Confirmed, NoHoldFeed, OldVersion;
    }

    // "Pause everything" in the central store (1.6, part P).
    public static class CentralPause
    {
        public const string What = "PCs that read the hold list install nothing from their next Smart updates run, and PatchVice does not restart them. " +
            "An install that is already running is not stopped. A run that works through a list looks again before each install, once its last look is two minutes old. " +
            "People can still install by hand and restart their PC. PCs without the policy HoldFeed are not reached.";

        public static HoldPause Make(IList<Ring> rings, string reason, string by, DateTime? untilUtc, DateTime nowUtc)
        {
            HoldPause p = new HoldPause();
            p.Since = new DateTime(nowUtc.Ticks - nowUtc.Ticks % TimeSpan.TicksPerSecond, DateTimeKind.Utc);
            p.By = HoldPause.CleanBy(by);
            p.Reason = HoldFeed.CleanReason(reason);
            p.Until = untilUtc;
            if (rings != null)
            {
                List<Ring> l = new List<Ring>();
                foreach (Ring r in rings) if (!l.Contains(r)) l.Add(r);
                if (l.Count > 0 && l.Count < 3) p.Rings = l;
            }
            return p;
        }

        // Writes the pause (null: ends it) with the holds of the feed as they were read into the draft. Throws
        // CentralConflictException when somebody saved since then. Decisions that are not saved stay in the draft.
        public static void Save(ICentralStore store, HoldDraft draft, HoldPause pause, DateTime nowUtc)
        {
            HoldFeed feed = new HoldFeed();
            feed.Generated = nowUtc;
            feed.Holds.AddRange(draft.Base.Holds);
            feed.Pause = pause;
            string text = feed.ToJsonWhole(); // 1.6 review: refused when a hold would be left out
            CentralNames.CheckTag(draft.Exists, draft.ETag);
            CentralActions.RefuseWhenReadOnly();
            store.Write(CentralPart.Control, CentralNames.Holds, text, draft.Exists ? draft.ETag : null);
            try { draft.Load(store); }
            catch (CentralException)
            {
                draft.Base = feed;
                draft.Exists = true;
                draft.ETag = CentralNames.UnknownTag;
                draft.Problem = null;
                draft.PauseUnreadable = draft.HoldsLost = false;
            }
        }

        public static PauseReach Reach(IEnumerable<FleetReport> reports, HoldPause p)
        {
            PauseReach r = new PauseReach();
            if (reports == null || p == null) return r;
            foreach (FleetReport x in reports)
            {
                if (x == null || !x.On || x.Mode == "Off") continue;
                // A PC that cannot be paused is counted whatever its ring says.
                if (x.HoldFeed == false) { r.NoHoldFeed++; continue; }
                Ring ring;
                if (HoldPause.TryRing(x.Ring, out ring) && !p.Covers(ring)) continue;
                if (x.HoldFeed == null) { r.OldVersion++; continue; }
                r.Targets++;
                // 1.6 review: only a PC that names this very pause has confirmed it. "Paused" alone can be an earlier pause that ends
                // sooner, from a copy on a PC that could not read the list since. The clock of the PC plays no part.
                if (x.Paused == true && x.PausedSince.HasValue && SameSecond(x.PausedSince.Value, p.Since)) r.Confirmed++;
            }
            return r;
        }

        static bool SameSecond(DateTime a, DateTime b)
        {
            return a.Ticks / TimeSpan.TicksPerSecond == b.Ticks / TimeSpan.TicksPerSecond;
        }

        static string When(DateTime utc, DateTime now)
        {
            DateTime t = utc.ToLocalTime();
            return t.ToString(t.Year == now.Year ? "ddd d MMM HH:mm" : "d MMM yyyy HH:mm", CultureInfo.InvariantCulture);
        }

        // now: local time.
        public static string Sentence(HoldPause p, DateTime now)
        {
            string rings = HoldPause.RingText(p);
            string s = (rings == "all" ? "All updates are paused" : "Updates are paused for the " + rings + (rings.Contains(" and ") ? " rings" : " ring")) +
                " since " + When(p.Since, now) + (p.By.Length > 0 ? " by " + p.By : "") + ".";
            if (p.Reason.Length > 0) s += " Reason: " + p.Reason.TrimEnd('.') + ".";
            if (p.Until.HasValue) s += " The pause ends by itself " + When(p.Until.Value, now) + ".";
            return s;
        }

        static string PCs(int n) { return FleetView.N(n) + (n == 1 ? " PC" : " PCs"); }

        public static string ReachText(PauseReach r)
        {
            string s = r.Targets == 0 ? "No report shows a PC that can confirm it." :
                FleetView.N(r.Confirmed) + " of " + PCs(r.Targets) + (r.Confirmed == 1 ? " has" : " have") + " confirmed it in a report.";
            if (r.NoHoldFeed > 0) s += " " + PCs(r.NoHoldFeed) + (r.NoHoldFeed == 1 ? " does" : " do") + " not read the hold list, so the pause does not reach " + (r.NoHoldFeed == 1 ? "it." : "them.");
            if (r.OldVersion > 0) s += " " + PCs(r.OldVersion) + (r.OldVersion == 1 ? " has a report" : " have reports") + " of an older PatchVice that does not know the pause.";
            return s;
        }
    }
}
