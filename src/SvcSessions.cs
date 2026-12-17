namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public sealed class SvcSession
    {
        public int Id;
        // WTS_CONNECTSTATE_CLASS: 0 Active, 1 Connected, 4 Disconnected, 6 Listen ...
        public int State;
    }

    public sealed class SvcProc
    {
        public int SessionId;
        public int Pid;
        public string Name;
        // The full image path, or null when it could not be read.
        public string Path;
    }

    public interface ISvcSessionApi
    {
        List<SvcSession> Sessions();
        // Processes named PatchVice*.exe, with their image path.
        List<SvcProc> Processes();
        // Starts "<exe> /notify" in the session with the user's limited token. True when it started.
        bool StartTray(int sessionId, string exe);
    }

    public static class SvcTrayRules
    {
        public const int Active = 0;
        public const int LogonDelaySeconds = 10;
        public const int WatchdogSeconds = 60;
        public const int MaxRestartsPerHour = 3;

        // WTS session change reasons.
        public const int ReasonLogon = 5, ReasonLogoff = 6, ReasonLock = 7, ReasonUnlock = 8;

        // A host where many users sign in at once: Windows Server (ProductType 2 or 3, VER_NT_WORKSTATION is 1) or Windows multi-session.
        public static bool IsMultiSession(int productType, string editionId)
        {
            if (productType != 1) return true;
            string e = editionId ?? "";
            return e.IndexOf("ServerRdsh", StringComparison.OrdinalIgnoreCase) >= 0 || e.IndexOf("Multi-Session", StringComparison.OrdinalIgnoreCase) >= 0
                || e.IndexOf("MultiSession", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        // Sessions of users: not session 0 (services), not a disconnected or listening one, once each.
        public static List<int> Candidates(IEnumerable<SvcSession> sessions)
        {
            List<int> r = new List<int>();
            if (sessions == null) return r;
            foreach (SvcSession s in sessions)
                if (s != null && s.Id > 0 && s.State == Active && !r.Contains(s.Id)) r.Add(s.Id);
            return r;
        }

        // The tray of a session: a notifier copy (PatchVice-notify-*.exe) in a PatchVice\Run folder, or PatchVice.exe of the install folder.
        public static bool IsTray(SvcProc p, string installDir)
        {
            if (p == null || string.IsNullOrEmpty(p.Name)) return false;
            if (ShadowRules.IsCopyName(ShadowKind.Notify, p.Name))
            {
                if (string.IsNullOrEmpty(p.Path)) return true;
                string dir = DirOf(p.Path);
                return string.Equals(LastTwo(dir), @"PatchVice\Run", StringComparison.OrdinalIgnoreCase) || SameDir(dir, installDir);
            }
            if (string.Equals(p.Name, "PatchVice.exe", StringComparison.OrdinalIgnoreCase))
                return !string.IsNullOrEmpty(p.Path) && SameDir(DirOf(p.Path), installDir);
            return false;
        }

        public static bool HasTray(IEnumerable<SvcProc> procs, int sessionId, string installDir)
        {
            if (procs == null) return false;
            foreach (SvcProc p in procs)
                if (p != null && p.SessionId == sessionId && IsTray(p, installDir)) return true;
            return false;
        }

        // At most 3 restarts in the last hour.
        public static bool RestartAllowed(IList<DateTime> restarts, DateTime now)
        {
            int n = 0;
            if (restarts != null)
                foreach (DateTime t in restarts)
                    if (t > now.AddHours(-1) && t <= now) n++;
            return n < MaxRestartsPerHour;
        }

        static string DirOf(string path)
        {
            string p = (path ?? "").Replace('/', '\\');
            int i = p.LastIndexOf('\\');
            return i < 0 ? "" : p.Substring(0, i);
        }

        static string LastTwo(string dir)
        {
            string[] parts = (dir ?? "").Split('\\');
            return parts.Length < 2 ? dir : parts[parts.Length - 2] + "\\" + parts[parts.Length - 1];
        }

        static bool SameDir(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(a.TrimEnd('\\', '/'), b.Replace('/', '\\').TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }

        // The exe of the tray must be in a folder users cannot change: under Program Files.
        public static bool IsSafeExe(string exe, string[] programFiles)
        {
            if (string.IsNullOrWhiteSpace(exe) || programFiles == null) return false;
            string e = exe.Replace('/', '\\');
            if (e.IndexOf("..", StringComparison.Ordinal) >= 0) return false;
            foreach (string pf in programFiles)
            {
                if (string.IsNullOrWhiteSpace(pf)) continue;
                string root = pf.Replace('/', '\\').TrimEnd('\\') + "\\";
                if (e.StartsWith(root, StringComparison.OrdinalIgnoreCase)) return true;
            }
            return false;
        }
    }

    // Starts the tray at logon and unlock (after about 10 seconds) and every 60 seconds when a session has none (the watchdog).
    // On a multi-session host it only starts at logon. Never during a logoff; at most 3 restarts per session per hour.
    public sealed class SvcTrayWatch
    {
        readonly ISvcSessionApi api;
        readonly string exe;
        readonly string installDir;
        readonly bool multiSession;
        readonly Func<bool> wanted;
        readonly Func<string, bool> exeIsSafe;
        readonly Action<string> log;
        readonly object gate = new object();
        readonly Dictionary<int, DateTime> due = new Dictionary<int, DateTime>();
        readonly Dictionary<int, List<DateTime>> restarts = new Dictionary<int, List<DateTime>>();
        readonly HashSet<int> loggingOff = new HashSet<int>();
        // Sessions where a tray ran (started by the service or seen by the watchdog) since the logon.
        readonly HashSet<int> hadTray = new HashSet<int>();
        DateTime? lastWatch;

        // LockTray. When it is off, the menu has "Exit for this session": a tray that ran in a session and is gone was ended by the
        // user and is not started again until the next logon or unlock. When it is on (or not given), the watchdog brings it back.
        public Func<bool> Locked;

        public SvcTrayWatch(ISvcSessionApi api, string exe, bool multiSession, Func<bool> wanted, Func<string, bool> exeIsSafe, Action<string> log)
        {
            this.api = api;
            this.exe = exe;
            installDir = exe == null ? null : DirName(exe);
            this.multiSession = multiSession;
            this.wanted = wanted ?? delegate { return true; };
            this.exeIsSafe = exeIsSafe ?? delegate (string s) { return true; };
            this.log = log ?? delegate (string s) { };
        }

        static string DirName(string path)
        {
            string p = path.Replace('/', '\\');
            int i = p.LastIndexOf('\\');
            return i < 0 ? "" : p.Substring(0, i);
        }

        public bool MultiSession { get { return multiSession; } }

        // From SERVICE_CONTROL_SESSIONCHANGE.
        public void OnSessionChange(int reason, int sessionId, DateTime now)
        {
            if (sessionId <= 0) return;
            lock (gate)
            {
                if (reason == SvcTrayRules.ReasonLogoff)
                {
                    loggingOff.Add(sessionId);
                    due.Remove(sessionId);
                    restarts.Remove(sessionId);
                    hadTray.Remove(sessionId);
                    return;
                }
                if (reason == SvcTrayRules.ReasonLogon)
                {
                    loggingOff.Remove(sessionId);
                    hadTray.Remove(sessionId);
                    due[sessionId] = now.AddSeconds(SvcTrayRules.LogonDelaySeconds);
                }
                else if (reason == SvcTrayRules.ReasonUnlock && !multiSession && !loggingOff.Contains(sessionId))
                {
                    hadTray.Remove(sessionId);
                    due[sessionId] = now.AddSeconds(SvcTrayRules.LogonDelaySeconds);
                }
            }
        }

        // At service start: the users who are already signed in get the tray like a logon (also on a multi-session host).
        public void Seed(DateTime now)
        {
            try
            {
                foreach (int id in SvcTrayRules.Candidates(api.Sessions()))
                    lock (gate) due[id] = now.AddSeconds(SvcTrayRules.LogonDelaySeconds);
            }
            catch (Exception ex) { log("The sessions could not be read: " + ex.Message); }
        }

        // Called every second or two. Returns how many trays were started.
        public int Tick(DateTime now)
        {
            if (!SafeWanted()) { lock (gate) due.Clear(); return 0; }
            List<int> logon = new List<int>();
            bool watch = false;
            lock (gate)
            {
                foreach (KeyValuePair<int, DateTime> kv in new List<KeyValuePair<int, DateTime>>(due))
                    if (kv.Value <= now) { logon.Add(kv.Key); due.Remove(kv.Key); }
                if (!multiSession && (!lastWatch.HasValue || (now - lastWatch.Value).TotalSeconds >= SvcTrayRules.WatchdogSeconds))
                {
                    lastWatch = now;
                    watch = true;
                }
            }
            if (logon.Count == 0 && !watch) return 0;
            if (!exeIsSafe(exe)) { log("The tray was not started: " + exe + " is not under Program Files."); return 0; }
            List<SvcSession> sessions;
            List<SvcProc> procs;
            try { sessions = api.Sessions(); procs = api.Processes(); }
            catch (Exception ex) { log("The sessions could not be read: " + ex.Message); return 0; }
            List<int> active = SvcTrayRules.Candidates(sessions);
            bool locked = SafeLocked();
            lock (gate)
                foreach (int id in active)
                    if (SvcTrayRules.HasTray(procs, id, installDir)) hadTray.Add(id);
            int started = 0;
            foreach (int id in logon)
            {
                if (!active.Contains(id) || IsLoggingOff(id) || SvcTrayRules.HasTray(procs, id, installDir)) continue;
                if (Start(id)) started++;
            }
            if (watch)
                foreach (int id in active)
                {
                    if (logon.Contains(id) || IsLoggingOff(id) || SvcTrayRules.HasTray(procs, id, installDir)) continue;
                    if (!locked && HadTray(id)) continue;
                    if (!TakeRestart(id, now)) { log("The tray of session " + id + " was not started again: 3 restarts in the last hour."); continue; }
                    if (Start(id)) started++;
                }
            return started;
        }

        bool SafeWanted()
        {
            try { return wanted(); }
            catch (Exception) { return false; }
        }

        bool SafeLocked()
        {
            Func<bool> f = Locked;
            if (f == null) return true;
            try { return f(); }
            catch (Exception) { return true; }
        }

        bool HadTray(int id)
        {
            lock (gate) return hadTray.Contains(id);
        }

        bool IsLoggingOff(int id)
        {
            lock (gate) return loggingOff.Contains(id);
        }

        bool TakeRestart(int id, DateTime now)
        {
            lock (gate)
            {
                List<DateTime> l;
                if (!restarts.TryGetValue(id, out l)) { l = new List<DateTime>(); restarts[id] = l; }
                l.RemoveAll(delegate (DateTime t) { return t <= now.AddHours(-1); });
                if (!SvcTrayRules.RestartAllowed(l, now)) return false;
                l.Add(now);
                return true;
            }
        }

        bool Start(int id)
        {
            bool ok = false;
            try { ok = api.StartTray(id, exe); }
            catch (Exception ex) { log("The tray could not be started in session " + id + ": " + ex.Message); return false; }
            if (ok) lock (gate) hadTray.Add(id);
            log(ok ? "Started the tray in session " + id + "." : "The tray could not be started in session " + id + ".");
            return ok;
        }
    }
}
