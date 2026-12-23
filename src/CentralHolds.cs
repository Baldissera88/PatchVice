namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // The hold feed of the store with the decisions that are not saved yet. The decisions are those of the Fleet Holds tab
    // (FleetHoldRules), with what is already in the store on top of the evidence: a hold without an end is somebody's decision and
    // stays, and a hold with an end stays until then, also when the reports here no longer show why.
    public sealed class HoldDraft
    {
        public const string StoreOrigin = "Held in the store";

        public HoldFeed Base = new HoldFeed();
        public string ETag;
        public bool Exists;
        // Why the file in the store cannot be read, or null. Saving then replaces it.
        public string Problem;
        // 1.6 (P): the file speaks of a pause that cannot be read. Holds are not saved over it.
        public bool PauseUnreadable;
        // 1.6 review: some or all holds of a file that cannot be read are not in Base, so a save loses them.
        public bool HoldsLost;
        // What replacing a file that cannot be read does with its holds.
        public string ReplaceText
        {
            get { return HoldsLost ? "Holds in it that cannot be read are lost." : "The holds in it are kept."; }
        }
        public const string PauseUnreadableText = "The hold list in the store has a pause that cannot be read, so the holds are not saved over it. Set the pause again with Pause all updates, or correct the file.";
        // Key to the new decision; null: back to what the evidence says.
        public readonly Dictionary<string, FleetHoldOverride> Changes = new Dictionary<string, FleetHoldOverride>(StringComparer.Ordinal);

        public bool Changed { get { return Changes.Count > 0; } }

        public void Load(ICentralStore store)
        {
            CentralFile f = store.Read(CentralPart.Control, CentralNames.Holds);
            Base = new HoldFeed();
            Problem = null;
            PauseUnreadable = false; // 1.6 (P)
            HoldsLost = false; // 1.6 review
            Exists = f != null;
            ETag = f == null ? null : f.ETag;
            if (f == null) return;
            string error;
            HoldFeed feed = HoldFeed.Parse(f.Text, out error);
            if (feed != null) Base = feed;
            else
            {
                Problem = error;
                // 1.6 (P): a save replaces the file, but it keeps the pause.
                bool mentioned;
                Base.Pause = HoldFeed.SalvagePause(f.Text, out mentioned);
                PauseUnreadable = mentioned && Base.Pause == null;
                Base.Holds.AddRange(HoldFeed.SalvageHolds(f.Text, out HoldsLost)); // 1.6 review
            }
        }

        // mode: FleetHoldOverride.Hold, Release or Pin, or null for automatic. d is the decision as it shows now.
        public void Set(FleetHoldDecision d, string mode, DateTime nowUtc)
        {
            string key = FleetHoldKeys.Clean(d.Key);
            if (key == null) return;
            if (mode == null) { Changes[key] = null; return; }
            FleetHoldOverride o = new FleetHoldOverride();
            o.Key = key;
            o.Mode = mode;
            o.At = nowUtc;
            if (mode == FleetHoldOverride.Pin) { o.PinnedHold = d.Hold; o.PinnedText = "Pinned: " + (d.Reason ?? ""); }
            Changes[key] = o;
        }

        // The decisions of this PC (local, not changed) with the changes of this session on top.
        public FleetHoldOverrides Own(FleetHoldOverrides local)
        {
            FleetHoldOverrides r = new FleetHoldOverrides();
            if (local != null) r.Items.AddRange(local.Items);
            foreach (KeyValuePair<string, FleetHoldOverride> c in Changes)
            {
                if (c.Value == null) r.Remove(c.Key);
                else r.Set(c.Value);
            }
            return r;
        }

        public List<FleetHoldDecision> Decide(IList<FleetHoldDevice> devices, FleetHoldOptions options, FleetHoldOverrides local)
        {
            DateTime now = options.Now.ToUniversalTime();
            FleetHoldOverrides own = Own(local);
            // key -> the entry of the store that nothing here has a say about
            Dictionary<string, HoldFeedEntry> stored = new Dictionary<string, HoldFeedEntry>(StringComparer.Ordinal);
            foreach (HoldFeedEntry e in Base.Active(now))
            {
                string k = FleetHoldKeys.Clean(e.Key);
                if (k != null && !Changes.ContainsKey(k) && own.Find(k) == null) stored[k] = e;
            }
            FleetHoldOverrides all = new FleetHoldOverrides();
            all.Items.AddRange(own.Items);
            foreach (KeyValuePair<string, HoldFeedEntry> kv in stored)
            {
                if (kv.Value.Until.HasValue) continue;
                all.Items.Add(Keep(kv.Key, kv.Value));
            }
            List<FleetHoldDecision> l = FleetHoldRules.Decide(devices, options, all.Items);
            Dictionary<string, FleetHoldDecision> byKey = new Dictionary<string, FleetHoldDecision>(StringComparer.Ordinal);
            foreach (FleetHoldDecision d in l) byKey[d.Key] = d;
            foreach (KeyValuePair<string, HoldFeedEntry> kv in stored)
            {
                FleetHoldDecision d;
                if (!byKey.TryGetValue(kv.Key, out d))
                {
                    d = new FleetHoldDecision();
                    d.Key = kv.Key;
                    l.Add(d);
                }
                // Fresh evidence that holds gives a new end. Otherwise the entry of the store stays as it is.
                else if (kv.Value.Until.HasValue && d.Hold) continue;
                d.Hold = true;
                d.Origin = StoreOrigin;
                d.Override = FleetHoldOverride.Pin;
                d.Reason = kv.Value.Reason;
                d.Until = kv.Value.Until;
            }
            return l;
        }

        static FleetHoldOverride Keep(string key, HoldFeedEntry e)
        {
            FleetHoldOverride o = new FleetHoldOverride();
            o.Key = key;
            o.Mode = FleetHoldOverride.Pin;
            o.PinnedHold = true;
            o.PinnedText = e.Reason;
            return o;
        }

        // 1.5 review: the holds of the store with a key that is an id alone (no vendor). The Holds tab has no row for them, so it
        // neither changes nor removes them.
        public List<HoldFeedEntry> Untouched(DateTime nowUtc)
        {
            List<HoldFeedEntry> l = new List<HoldFeedEntry>();
            foreach (HoldFeedEntry e in Base.Active(nowUtc))
                if (FleetHoldKeys.Clean(e.Key) == null) l.Add(e);
            return l;
        }

        // The holds of the store that saving these decisions would take away.
        public List<string> Removed(IList<FleetHoldDecision> decisions, DateTime nowUtc)
        {
            Dictionary<string, bool> held = new Dictionary<string, bool>(StringComparer.Ordinal);
            foreach (HoldFeedEntry e in FleetHoldRules.ToFeed(decisions, nowUtc).Holds) held[FleetHoldKeys.Clean(e.Key) ?? e.Key] = true;
            List<string> l = new List<string>();
            foreach (HoldFeedEntry e in Base.Active(nowUtc))
                if (FleetHoldKeys.Clean(e.Key) != null && !held.ContainsKey(FleetHoldKeys.Clean(e.Key))) l.Add(e.Key);
            return l;
        }

        // Writes the holds of the decisions. Throws CentralConflictException when someone else saved since the feed was read.
        // local is updated with the changes (the caller saves it).
        public void Save(ICentralStore store, IList<FleetHoldDecision> decisions, FleetHoldOverrides local, DateTime nowUtc)
        {
            HoldFeed feed = FleetHoldRules.ToFeed(decisions, nowUtc);
            // 1.5 review: a hold whose key no decision here can stand for stays as it is in the store.
            foreach (HoldFeedEntry e in Untouched(nowUtc))
                if (feed.Holds.Count < HoldFeed.MaxHolds) feed.Holds.Add(e);
            // 1.6 (P): saving holds never ends or changes the pause of the store. After a conflict Base is read again, so the newer one stays.
            if (PauseUnreadable) throw new InvalidOperationException(PauseUnreadableText);
            feed.Pause = Base.Pause;
            string text = feed.ToJsonWhole(); // 1.6 review: refused when a hold would be left out
            CentralNames.CheckTag(Exists, ETag);   // 1.5 review
            CentralActions.RefuseWhenReadOnly(); // 1.5 review
            store.Write(CentralPart.Control, CentralNames.Holds, text, Exists ? ETag : null);
            if (local != null)
                foreach (KeyValuePair<string, FleetHoldOverride> c in Changes)
                {
                    if (c.Value == null) local.Remove(c.Key);
                    else local.Set(c.Value);
                }
            Changes.Clear();
            try { Load(store); }
            catch (CentralException)
            {
                Base = feed;
                Exists = true;
                ETag = CentralNames.UnknownTag;
            }
        }

        // What another person changed between two readings of the feed, one sentence each.
        public static List<string> Differences(HoldFeed before, HoldFeed after)
        {
            Dictionary<string, bool> old = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            if (before != null) foreach (HoldFeedEntry e in before.Holds) old[e.Key] = true;
            Dictionary<string, bool> now = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            List<string> l = new List<string>();
            if (after != null)
                foreach (HoldFeedEntry e in after.Holds)
                {
                    now[e.Key] = true;
                    if (!old.ContainsKey(e.Key)) l.Add("Now held: " + e.Key + (string.IsNullOrEmpty(e.Reason) ? "" : " (" + e.Reason + ")"));
                }
            foreach (string k in old.Keys)
                if (!now.ContainsKey(k)) l.Add("No longer held: " + k);
            // 1.6 (P)
            HoldPause a = before == null ? null : before.Pause, b = after == null ? null : after.Pause;
            if (!HoldPause.Same(a, b))
                l.Insert(0, b == null ? "The pause of all updates was ended." : "Updates are paused" + (b.By.Length > 0 ? " by " + b.By : "") + (b.Reason.Length > 0 ? ": " + b.Reason : "."));
            return l;
        }
    }
}
