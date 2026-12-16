namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // The pure part of the health check: compares the devices with a problem before and after, and says what an update broke.
    public static class SmartHealth
    {
        // A device that has a problem now (and had none before) and that a touched update targets. A problem device that no touched
        // update matches is not ours and gives no finding.
        public static List<HealthFinding> Compare(List<ProblemDevice> before, List<ProblemDevice> after, List<TouchedUpdate> touched, DateTime now)
        {
            List<HealthFinding> result = new List<HealthFinding>();
            if (after == null || touched == null || touched.Count == 0) return result;
            foreach (ProblemDevice p in after)
            {
                if (p == null || p.Code == 0 || WasProblem(before, p)) continue;
                TouchedUpdate best = null;
                int bestRank = 0;
                foreach (TouchedUpdate t in touched)
                {
                    int r = Rank(t, p);
                    if (r > bestRank) { bestRank = r; best = t; }
                }
                if (best == null || bestRank < 2) continue;
                HealthFinding f = new HealthFinding();
                f.CheckedAt = now;
                f.Device = p;
                f.Update = best;
                f.Text = Text(p, best);
                result.Add(f);
            }
            return result;
        }

        static bool WasProblem(List<ProblemDevice> before, ProblemDevice p)
        {
            if (before == null) return false;
            foreach (ProblemDevice b in before)
                if (b != null && b.Code != 0 && string.Equals(b.DeviceId, p.DeviceId, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static int Rank(TouchedUpdate t, ProblemDevice p)
        {
            InstalledDriver d = new InstalledDriver();
            d.DeviceId = p.DeviceId;
            d.DeviceName = p.Name;
            if (p.HardwareIds != null) d.HardwareIds.AddRange(p.HardwareIds);
            if (!string.IsNullOrEmpty(p.DeviceId)) d.HardwareIds.Add(p.DeviceId);
            int best = 0;
            if (t.HardwareIds == null) return 0;
            foreach (string id in t.HardwareIds)
            {
                int r = HardwareMatch.Rank(id, d);
                if (r > best) best = r;
            }
            return best;
        }

        public static string Text(ProblemDevice p, TouchedUpdate t)
        {
            string name = string.IsNullOrEmpty(p.Name) ? "A device" : p.Name;
            string title = string.IsNullOrEmpty(t.Title) ? t.Id : t.Title;
            return name + " has a problem (code " + p.Code.ToString(CultureInfo.InvariantCulture) + ") after " + title +
                " was installed. PatchVice holds this update on this PC.";
        }

        // The findings of the last 7 days whose update is still held on this PC. Only these count as health problems in the status:
        // an old finding, or one whose hold was released, is history and must not keep the status red.
        public static List<HealthFinding> ActiveProblems(SmartState st, DateTime now)
        {
            List<HealthFinding> l = new List<HealthFinding>();
            if (st == null) return l;
            DateTime from = now.AddDays(-7);
            foreach (HealthFinding f in st.Health)
            {
                if (f == null || f.Update == null || f.CheckedAt < from) continue;
                if (IsHeld(st, f.Update)) l.Add(f);
            }
            return l;
        }

        public static bool IsHeld(SmartState st, TouchedUpdate u)
        {
            if (st == null || u == null) return false;
            foreach (string h in st.LocalHolds)
            {
                if (string.IsNullOrEmpty(h)) continue;
                if (!string.IsNullOrEmpty(u.Id) && string.Equals(h, SmartKeys.Of(u), StringComparison.OrdinalIgnoreCase)) return true;
                if (!string.IsNullOrEmpty(u.Family) && string.Equals(h, u.Family, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }

        // The keys for SmartState.LocalHolds: vendor:id, and the family when the update has one.
        public static List<string> HoldKeysFor(List<HealthFinding> findings)
        {
            List<string> keys = new List<string>();
            if (findings == null) return keys;
            foreach (HealthFinding f in findings)
            {
                if (f == null || f.Update == null) continue;
                if (!string.IsNullOrEmpty(f.Update.Id)) Add(keys, SmartKeys.Of(f.Update));
                if (!string.IsNullOrEmpty(f.Update.Family)) Add(keys, f.Update.Family);
            }
            return keys;
        }

        static void Add(List<string> keys, string k)
        {
            foreach (string x in keys)
                if (string.Equals(x, k, StringComparison.OrdinalIgnoreCase)) return;
            keys.Add(k);
        }
    }
}
