namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.CompilerServices;

    // Approve first: what the approval list allows, for one run. SmartModel.cs is fixed, so it hangs on the settings object of that run
    // (as the fleet holds do). An approval never makes anything install: it only lets the other rules of the planner decide. Holds come
    // before approvals.
    public static class ApprovalMerge
    {
        public const string WaitText = "Waits for approval by your administrator.";
        public const string UnreadText = "Waits for approval. The approval list could not be read, so nothing new is installed.";

        sealed class Box
        {
            public bool Unread;
            public readonly Dictionary<string, List<string>> ByKey = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        }
        static readonly ConditionalWeakTable<SmartSettings, Box> table = new ConditionalWeakTable<SmartSettings, Box>();

        // Puts approve first on the settings of this run (replaces an earlier call). Nothing is gated when approval is not required or
        // the ring of this PC is not one of the rings. A missing result (null, or Source "none") approves nothing.
        public static void Apply(SmartSettings s, ApprovalFeedResult result, bool required, ICollection<Ring> rings)
        {
            if (s == null) return;
            table.Remove(s);
            if (!required || rings == null || !rings.Contains(s.Ring)) return;
            Box b = new Box();
            b.Unread = result == null || (result.Source != "fresh" && result.Source != "cache");
            if (!b.Unread && result.Approved != null)
                foreach (ApprovalEntry e in result.Approved)
                {
                    if (e == null || string.IsNullOrEmpty(e.Key)) continue;
                    List<string> versions;
                    if (!b.ByKey.TryGetValue(e.Key.Trim(), out versions)) b.ByKey[e.Key.Trim()] = versions = new List<string>();
                    versions.Add(e.Version == null ? null : e.Version.Trim());
                }
            table.Add(s, b);
        }

        // The agent's step: reads the list once, only when this PC needs approval. A failure leaves the gate closed.
        public static ApprovalFeedResult ApplyFeed(SmartSettings s, Func<ApprovalFeedResult> read, bool required, ICollection<Ring> rings, Action<string> log)
        {
            if (s == null) return null;
            Apply(s, null, required, rings);
            if (!Gates(s)) return null;
            try
            {
                ApprovalFeedResult r = read == null ? null : read();
                Apply(s, r, required, rings);
                if (r != null && r.Source != "none") Say(log, "Approval list: " + r.Approved.Count + (r.Approved.Count == 1 ? " approval" : " approvals") + " (" + r.Source + ").");
                else Say(log, "No approval list could be read, so nothing that needs approval is installed.");
                return r;
            }
            catch (Exception ex)
            {
                Say(log, "The approval list was not used: " + ex.GetType().Name + ". Nothing that needs approval is installed.");
                return null;
            }
        }

        static void Say(Action<string> log, string text)
        {
            if (log == null) return;
            try { log(text); } catch (Exception) { }
        }

        // Whether updates of this run need approval.
        public static bool Gates(SmartSettings s)
        {
            Box b;
            return s != null && table.TryGetValue(s, out b);
        }

        // Null when the update may go on to the other rules; else why it waits.
        public static string TextFor(SmartSettings s, CatalogUpdate u, string key)
        {
            Box b;
            if (s == null || u == null || !table.TryGetValue(s, out b)) return null;
            if (b.Unread) return UnreadText;
            List<string> versions;
            if (!string.IsNullOrEmpty(key) && b.ByKey.TryGetValue(key, out versions))
                foreach (string v in versions)
                    if (v == null || string.Equals(v, (u.Version ?? "").Trim(), StringComparison.OrdinalIgnoreCase)) return null;
            return WaitText;
        }

        // How many updates of a plan wait for approval.
        public static int CountWaiting(IEnumerable<PlannedUpdate> items)
        {
            int n = 0;
            if (items != null)
                foreach (PlannedUpdate p in items)
                    if (p != null && p.Action == SmartAction.Wait && p.Reason == WaitReason.NeedsApproval) n++;
            return n;
        }

        // For the status values of the PC (PV1 apw=): the number when approval is required for its ring, else null.
        public static int? StatusCount(SmartStatus s)
        {
            if (s == null || !s.Enabled) return null;
            int n = CountWaiting(s.Items);
            if (n > 0) return n;
            return Policy.RequireApproval && Policy.ApprovalRings.Contains(s.Ring) ? (int?)0 : null;
        }
    }
}
