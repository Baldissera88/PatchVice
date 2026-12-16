namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // Clearing the local holds: the same code for /smartreset holds and the button on the Smart updates page.
    public static class SmartReset
    {
        // The held updates in words: the titles of the findings that caused a hold, and the raw key of a hold that has no finding.
        public static List<string> HeldNames(SmartState st)
        {
            List<string> names = new List<string>();
            if (st == null) return names;
            List<string> used = new List<string>();
            foreach (HealthFinding f in st.Health)
            {
                if (f == null || f.Update == null || !SmartHealth.IsHeld(st, f.Update)) continue;
                string title = string.IsNullOrEmpty(f.Update.Title) ? f.Update.Id : f.Update.Title;
                if (!string.IsNullOrEmpty(title)) AddOnce(names, title);
                MarkUsed(used, st, f.Update);
            }
            foreach (string h in st.LocalHolds)
            {
                if (string.IsNullOrEmpty(h)) continue;
                bool seen = false;
                foreach (string u in used) if (string.Equals(u, h, StringComparison.OrdinalIgnoreCase)) seen = true;
                if (!seen) AddOnce(names, h);
            }
            return names;
        }

        static void MarkUsed(List<string> used, SmartState st, TouchedUpdate u)
        {
            if (!string.IsNullOrEmpty(u.Id)) used.Add(SmartKeys.Of(u));
            if (!string.IsNullOrEmpty(u.Family)) used.Add(u.Family);
        }

        static void AddOnce(List<string> l, string s)
        {
            foreach (string x in l) if (string.Equals(x, s, StringComparison.OrdinalIgnoreCase)) return;
            l.Add(s);
        }

        // Clears LocalHolds and Health in the state file and keeps everything else. A missing file is nothing to clear.
        // Returns null when done (released has the names), or the reason.
        public static string ReleaseHolds(string stateFile, out List<string> released)
        {
            released = new List<string>();
            if (string.IsNullOrEmpty(stateFile) || !File.Exists(stateFile)) return null;
            string warning;
            SmartState st = SmartStateStore.Load(stateFile, out warning);
            if (warning != null) return warning;
            released = HeldNames(st);
            if (st.LocalHolds.Count == 0 && st.Health.Count == 0) return null;
            st.LocalHolds.Clear();
            st.Health.Clear();
            return SmartStateStore.Save(stateFile, st);
        }

        // On this PC: the folder is checked first, the agent's lock is taken (a run in progress would save its own copy over ours),
        // then the status files are brought in line so the status remediation recovers at once. Needs an administrator.
        public static string ReleaseHoldsOnThisPc(out List<string> released)
        {
            released = new List<string>();
            SmartPaths.Ensure();
            NamedMutexLock gate = new NamedMutexLock();
            if (!gate.TryEnter()) return "A Smart updates run is going on. Try again in a minute.";
            try
            {
                string err = ReleaseHolds(SmartPaths.StateFile, out released);
                if (err != null) return err;
                SmartStatus s = SmartStateStore.LoadStatus(SmartPaths.StatusFile);
                if (s != null && s.Health.Count > 0)
                {
                    s.Health = new List<HealthFinding>();
                    SmartStateStore.SaveStatus(SmartPaths.StatusFile, s);
                    SmartPaths.MakeStatusReadable(SmartPaths.StatusFile);
                }
                if (s != null)
                {
                    Dictionary<string, object> v = new Dictionary<string, object>();
                    v["HealthProblems"] = 0;
                    v["LastHealthText"] = "";
                    new WindowsSmartRegistry().Write(v);
                }
                return null;
            }
            finally { gate.Release(); }
        }

        public static string Describe(List<string> released)
        {
            if (released == null || released.Count == 0) return "There are no held updates on this PC.";
            return "Released " + SmartText.Count(released.Count, "held update") + " on this PC: " + string.Join("; ", released.ToArray()) + ".";
        }
    }
}
