namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // One PC as the auto-hold sees it: its ring and the keys it reported (PV1 hf= and hi=). Failed or Installed null: the PC did
    // not report that field (an older agent).
    public sealed class FleetHoldDevice
    {
        public string Name;
        // "Pilot", "Early" or "Broad"; null when the PC has no ring.
        public string Ring;
        public List<string> Failed, Installed;
        // When Intune last heard from the PC (UTC); null: not known.
        public DateTime? LastReportUtc;
    }

    public sealed class FleetHoldOptions
    {
        public int MinFailures = Policy.DefaultAutoHoldMinFailures;
        public int FailRatePercent = Policy.DefaultAutoHoldFailRatePercent;
        public int WindowDays = FleetHoldKeys.WindowDays;
        // The rings whose PCs count for the decision.
        public List<string> Rings = new List<string>(new string[] { "Pilot", "Early" });
        public DateTime Now = DateTime.Now;

        public static FleetHoldOptions FromPolicy()
        {
            FleetHoldOptions o = new FleetHoldOptions();
            o.MinFailures = Policy.AutoHoldMinFailures;
            o.FailRatePercent = Policy.AutoHoldFailRatePercent;
            return o;
        }
    }

    // What the administrator did to one update: hold it, release it (never hold it), or pin the decision as it was.
    public sealed class FleetHoldOverride
    {
        public const string Hold = "hold", Release = "release", Pin = "pin";
        public string Key;
        public string Mode;
        // Pin: the decision that is kept, and its text.
        public bool PinnedHold;
        public string PinnedText;
        // Hold: the administrator's own words (optional).
        public string Note;
        public DateTime At;
    }

    public sealed class FleetHoldRing
    {
        public string Ring;
        public int Tried, Failed;
    }

    public sealed class FleetHoldDecision
    {
        public string Key;
        // The PCs of the counted rings that installed or tried it, and those where it failed.
        public int Tried, Failed;
        // All rings, in the order Pilot, Early, Broad.
        public List<FleetHoldRing> ByRing = new List<FleetHoldRing>();
        public bool Hold;
        // What the evidence alone says.
        public bool AutoHold;
        // "failed on 3 of 12 Pilot PCs"
        public string Reason;
        // "Automatic", "Held by you", "Released by you" or "Pinned".
        public string Origin;
        public string Override;
        // When the hold in the feed ends (null: no end).
        public DateTime? Until;
    }

    public static class FleetHoldRules
    {
        public static readonly string[] Rings = { "Pilot", "Early", "Broad" };

        // The decisions for all updates seen in the reports: held first, then by failures. Pure.
        public static List<FleetHoldDecision> Decide(IList<FleetHoldDevice> devices, FleetHoldOptions options, IList<FleetHoldOverride> overrides)
        {
            FleetHoldOptions o = options ?? new FleetHoldOptions();
            DateTime stale = o.Now.ToUniversalTime().AddDays(-Math.Max(1, o.WindowDays));
            // key -> ring -> {tried, failed}
            Dictionary<string, FleetHoldRing[]> table = new Dictionary<string, FleetHoldRing[]>(StringComparer.Ordinal);
            if (devices != null)
                foreach (FleetHoldDevice d in devices)
                {
                    if (d == null) continue;
                    int r = Array.IndexOf(Rings, d.Ring);
                    if (r < 0) continue;
                    if (d.LastReportUtc.HasValue && d.LastReportUtc.Value < stale) continue;
                    Dictionary<string, bool> mine = new Dictionary<string, bool>(StringComparer.Ordinal);
                    if (d.Installed != null) foreach (string k in d.Installed) { string c = FleetHoldKeys.Clean(k); if (c != null && !mine.ContainsKey(c)) mine[c] = false; }
                    if (d.Failed != null) foreach (string k in d.Failed) { string c = FleetHoldKeys.Clean(k); if (c != null) mine[c] = true; }
                    foreach (KeyValuePair<string, bool> kv in mine)
                    {
                        FleetHoldRing[] row;
                        if (!table.TryGetValue(kv.Key, out row))
                        {
                            row = new FleetHoldRing[Rings.Length];
                            for (int i = 0; i < row.Length; i++) { row[i] = new FleetHoldRing(); row[i].Ring = Rings[i]; }
                            table[kv.Key] = row;
                        }
                        row[r].Tried++;
                        if (kv.Value) row[r].Failed++;
                    }
                }
            Dictionary<string, FleetHoldOverride> over = new Dictionary<string, FleetHoldOverride>(StringComparer.Ordinal);
            if (overrides != null)
                foreach (FleetHoldOverride x in overrides)
                {
                    string k = x == null ? null : FleetHoldKeys.Clean(x.Key);
                    if (k != null) over[k] = x;
                }
            // An override of an update that no PC mentions any more still counts (a hold stays until it is released).
            foreach (string k in over.Keys)
                if (!table.ContainsKey(k))
                {
                    FleetHoldRing[] row = new FleetHoldRing[Rings.Length];
                    for (int i = 0; i < row.Length; i++) { row[i] = new FleetHoldRing(); row[i].Ring = Rings[i]; }
                    table[k] = row;
                }
            List<FleetHoldDecision> l = new List<FleetHoldDecision>();
            foreach (KeyValuePair<string, FleetHoldRing[]> kv in table)
            {
                FleetHoldDecision x = new FleetHoldDecision();
                x.Key = kv.Key;
                foreach (FleetHoldRing r in kv.Value)
                {
                    if (r.Tried > 0) x.ByRing.Add(r);
                    if (o.Rings.Contains(r.Ring)) { x.Tried += r.Tried; x.Failed += r.Failed; }
                }
                x.AutoHold = x.Failed >= Math.Max(1, o.MinFailures) && x.Tried > 0 && (long)x.Failed * 100 >= (long)x.Tried * Math.Max(1, o.FailRatePercent);
                string evidence = Evidence(x, o);
                FleetHoldOverride ov;
                over.TryGetValue(kv.Key, out ov);
                x.Origin = "Automatic";
                x.Hold = x.AutoHold;
                x.Reason = evidence;
                if (x.AutoHold) x.Until = o.Now.AddDays(Math.Max(1, o.WindowDays));
                if (ov != null)
                {
                    x.Override = ov.Mode;
                    x.Until = null;
                    if (ov.Mode == FleetHoldOverride.Hold)
                    {
                        x.Origin = "Held by you"; x.Hold = true;
                        x.Reason = string.IsNullOrEmpty(ov.Note) ? "Held by an administrator" : "Held by an administrator: " + ov.Note;
                    }
                    else if (ov.Mode == FleetHoldOverride.Release)
                    {
                        x.Origin = "Released by you"; x.Hold = false;
                        x.Reason = "Released by an administrator" + (evidence.Length > 0 && x.Failed > 0 ? " (" + evidence + ")" : "");
                    }
                    else if (ov.Mode == FleetHoldOverride.Pin)
                    {
                        x.Origin = "Pinned"; x.Hold = ov.PinnedHold;
                        x.Reason = string.IsNullOrEmpty(ov.PinnedText) ? (ov.PinnedHold ? "Pinned: held" : "Pinned: not held") : ov.PinnedText;
                    }
                    else { x.Override = null; if (x.AutoHold) x.Until = o.Now.AddDays(Math.Max(1, o.WindowDays)); }
                }
                l.Add(x);
            }
            l.Sort(delegate (FleetHoldDecision a, FleetHoldDecision b)
            {
                int c = b.Hold.CompareTo(a.Hold);
                if (c != 0) return c;
                c = b.Failed.CompareTo(a.Failed);
                if (c != 0) return c;
                c = b.Tried.CompareTo(a.Tried);
                return c != 0 ? c : string.CompareOrdinal(a.Key, b.Key);
            });
            return l;
        }

        // "failed on 3 of 12 Pilot PCs and 1 of 30 Early PCs", or why it is not held.
        public static string Evidence(FleetHoldDecision x, FleetHoldOptions o)
        {
            List<string> parts = new List<string>();
            foreach (FleetHoldRing r in x.ByRing)
                if (r.Failed > 0) parts.Add(r.Failed + " of " + r.Tried + " " + r.Ring + (r.Tried == 1 ? " PC" : " PCs"));
            if (parts.Count == 0) return x.Tried == 0 ? "Not installed on a Pilot or Early PC yet" : "No failures";
            string text = "failed on " + string.Join(" and ", parts.ToArray());
            if (!x.AutoHold)
                text += x.Failed < o.MinFailures ? " (fewer than " + o.MinFailures + " failures, so not held)" : " (under " + o.FailRatePercent + "% of the PCs, so not held)";
            return text;
        }

        // The feed for the decisions that hold, generated at "now". Manual and pinned holds have no end; automatic ones end after the window.
        public static HoldFeed ToFeed(IList<FleetHoldDecision> decisions, DateTime nowUtc)
        {
            HoldFeed f = new HoldFeed();
            f.Generated = nowUtc;
            foreach (FleetHoldDecision d in decisions)
            {
                if (!d.Hold || f.Holds.Count >= HoldFeed.MaxHolds) continue;
                HoldFeedEntry e = new HoldFeedEntry();
                e.Key = d.Key;
                e.Reason = HoldFeed.CleanReason(d.Reason);
                e.Until = d.Until.HasValue ? (DateTime?)d.Until.Value.ToUniversalTime() : null;
                f.Holds.Add(e);
            }
            return f;
        }

        // The Hold policy text (one entry a line) of the decisions that hold.
        public static string PolicyHoldText(IList<FleetHoldDecision> decisions)
        {
            StringBuilder b = new StringBuilder();
            foreach (FleetHoldDecision d in decisions)
                if (d.Hold) b.Append(d.Key).Append("\r\n");
            return b.ToString();
        }

        // The devices of the Fleet read: every PC with a PV1 line (a PC without one is left out).
        public static List<FleetHoldDevice> FromSmart(IList<SmartDevice> list)
        {
            List<FleetHoldDevice> l = new List<FleetHoldDevice>();
            if (list == null) return l;
            foreach (SmartDevice s in list)
            {
                if (s == null || s.Status == null) continue;
                FleetHoldDevice d = new FleetHoldDevice();
                d.Name = s.Name;
                d.Ring = s.Status.Ring;
                d.Failed = s.Status.FailedKeys;
                d.Installed = s.Status.InstalledKeys;
                d.LastReportUtc = s.LastReport;
                l.Add(d);
            }
            return l;
        }

        // How many PCs reported a ring and at least one of the two fields: the reports the decisions rest on.
        public static int Reporting(IList<FleetHoldDevice> devices, string ring)
        {
            int n = 0;
            foreach (FleetHoldDevice d in devices)
                if (d.Ring == ring && (d.Failed != null || d.Installed != null)) n++;
            return n;
        }
    }

    // The administrator's holds, releases and pins: %LocalAppData%\PatchVice\fleet-holds-overrides.json, on the administrator's PC only.
    public sealed class FleetHoldOverrides
    {
        public const int MaxItems = 1000;
        public static string DefaultPath
        {
            get { return System.IO.Path.Combine(System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatchVice"), "fleet-holds-overrides.json"); }
        }

        public readonly List<FleetHoldOverride> Items = new List<FleetHoldOverride>();

        public FleetHoldOverride Find(string key)
        {
            string k = FleetHoldKeys.Clean(key);
            foreach (FleetHoldOverride o in Items) if (o.Key == k) return o;
            return null;
        }

        public void Set(FleetHoldOverride o)
        {
            string k = FleetHoldKeys.Clean(o.Key);
            if (k == null) return;
            o.Key = k;
            Remove(k);
            if (Items.Count < MaxItems) Items.Add(o);
        }

        public void Remove(string key)
        {
            string k = FleetHoldKeys.Clean(key);
            Items.RemoveAll(delegate (FleetHoldOverride x) { return x.Key == k; });
        }

        public string ToJson()
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null).Num("schema", 1).BeginArray("overrides");
            foreach (FleetHoldOverride o in Items)
            {
                w.Begin(null).Str("key", o.Key).Str("mode", o.Mode);
                if (o.Mode == FleetHoldOverride.Pin) w.Bool("hold", o.PinnedHold).Str("text", o.PinnedText ?? "");
                if (!string.IsNullOrEmpty(o.Note)) w.Str("note", o.Note);
                w.Str("at", o.At.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture));
                w.End();
            }
            w.End().End();
            return w.ToString() + "\n";
        }

        // A file that cannot be read gives an empty list (the file is left as it is).
        public static FleetHoldOverrides Parse(string text)
        {
            FleetHoldOverrides r = new FleetHoldOverrides();
            if (string.IsNullOrEmpty(text) || text.Length > 1024 * 1024) return r;
            bool complete;
            Dictionary<string, object> d = Json.Parse(text, out complete) as Dictionary<string, object>;
            List<object> l = d == null || !complete ? null : Json.Get(d, "overrides") as List<object>;
            if (l == null) return r;
            foreach (object item in l)
            {
                Dictionary<string, object> m = item as Dictionary<string, object>;
                if (m == null) continue;
                FleetHoldOverride o = new FleetHoldOverride();
                o.Key = FleetHoldKeys.Clean(Json.Get(m, "key") as string);
                string mode = Json.Get(m, "mode") as string;
                if (o.Key == null || (mode != FleetHoldOverride.Hold && mode != FleetHoldOverride.Release && mode != FleetHoldOverride.Pin)) continue;
                o.Mode = mode;
                object h = Json.Get(m, "hold");
                o.PinnedHold = h is bool && (bool)h;
                o.PinnedText = HoldFeed.CleanReason(Json.Get(m, "text") as string);
                o.Note = HoldFeed.CleanReason(Json.Get(m, "note") as string);
                DateTime at;
                string ats = Json.Get(m, "at") as string;
                o.At = ats != null && DateTime.TryParse(ats, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out at) ? at : DateTime.MinValue;
                r.Set(o);
            }
            return r;
        }

        public static FleetHoldOverrides Load(string path)
        {
            try
            {
                if (!System.IO.File.Exists(path)) return new FleetHoldOverrides();
                return Parse(new UTF8Encoding(false).GetString(SafeIo.ReadLimited(path, 1024 * 1024)));
            }
            catch (Exception) { return new FleetHoldOverrides(); }
        }

        // Throws when the file cannot be written.
        public void Save(string path)
        {
            SafeIo.WriteAtomic(path, ToJson(), new UTF8Encoding(false));
        }
    }
}
