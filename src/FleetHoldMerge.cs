namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;

    // The holds of the hold feed, next to the holds of the policy (SmartSettings.Holds) and the local holds (SmartState.LocalHolds).
    // The feed can only add holds: it never changes the other two lists and never makes anything install sooner. SmartModel.cs is
    // fixed, so the feed holds of one run hang on the settings object of that run.
    public static class FleetHoldMerge
    {
        public const string TextStart = "Held by fleet: ";

        sealed class Box { public readonly Dictionary<string, HoldFeedEntry> ByKey = new Dictionary<string, HoldFeedEntry>(StringComparer.OrdinalIgnoreCase); }
        static readonly ConditionalWeakTable<SmartSettings, Box> table = new ConditionalWeakTable<SmartSettings, Box>();

        // Puts the feed holds on the settings of this run (replaces an earlier call). Entries without a key and ended ones are ignored.
        public static void Apply(SmartSettings s, IEnumerable<HoldFeedEntry> holds, DateTime nowUtc)
        {
            if (s == null) return;
            table.Remove(s);
            if (holds == null) return;
            Box b = new Box();
            foreach (HoldFeedEntry e in holds)
            {
                if (e == null || string.IsNullOrEmpty(e.Key)) continue;
                if (e.Until.HasValue && e.Until.Value <= nowUtc) continue;
                if (!b.ByKey.ContainsKey(e.Key.Trim())) b.ByKey[e.Key.Trim()] = e;
            }
            if (b.ByKey.Count > 0) table.Add(s, b);
        }

        // The agent's step: reads the feed once (the function must not throw, but a throw is caught too), merges it, and logs a note.
        // Returns the result, or null when there is no feed function.
        public static HoldFeedResult ApplyFeed(SmartSettings s, Func<HoldFeedResult> read, DateTime now, Action<string> log)
        {
            if (s == null || read == null) return null;
            try
            {
                HoldFeedResult r = read();
                if (r == null) return null;
                Apply(s, r.Holds, now.ToUniversalTime());
                if (log != null && Count(s) > 0) log("Hold feed: " + Count(s) + (Count(s) == 1 ? " update is held by the fleet." : " updates are held by the fleet."));
                return r;
            }
            catch (Exception ex)
            {
                if (log != null) { try { log("The hold feed was not used: " + ex.Message); } catch (Exception) { } }
                return null;
            }
        }

        public static int Count(SmartSettings s)
        {
            Box b;
            return s != null && table.TryGetValue(s, out b) ? b.ByKey.Count : 0;
        }

        // The feed hold of this update (its key vendor:id, or its id alone), or null.
        public static HoldFeedEntry For(SmartSettings s, CatalogUpdate u, string key)
        {
            Box b;
            if (s == null || u == null || !table.TryGetValue(s, out b)) return null;
            HoldFeedEntry e;
            if (!string.IsNullOrEmpty(key) && b.ByKey.TryGetValue(key, out e)) return e;
            if (!string.IsNullOrEmpty(u.Id) && b.ByKey.TryGetValue(u.Id, out e)) return e;
            return null;
        }

        // "Held by fleet: failed on 3 of 12 Pilot PCs. It is not installed." Null when the feed does not hold the update.
        public static string TextFor(SmartSettings s, CatalogUpdate u, string key)
        {
            HoldFeedEntry e = For(s, u, key);
            if (e == null) return null;
            string r = HoldFeed.CleanReason(e.Reason).TrimEnd('.', ' ');
            return TextStart + (r.Length == 0 ? "the administrator of your fleet holds this update" : r) + ". It is not installed.";
        }

        // " (2 by the fleet)" for the summary of the plan; empty when none.
        public static string SummaryPart(SmartPlan plan)
        {
            int n = 0;
            if (plan != null)
                foreach (PlannedUpdate p in plan.Items)
                    if (p.Reason == WaitReason.Held && p.Text != null && p.Text.StartsWith(TextStart, StringComparison.Ordinal)) n++;
            return n == 0 ? "" : " (" + n + " by the fleet)";
        }
    }
}
