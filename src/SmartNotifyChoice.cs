namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.Principal;
    using System.Text;

    // What the user chose on a notice, and the file that tells the agent (Users\<SID>.json).
    // A user can only delay their own notices: a snooze never goes past the deadline.

    public sealed class LaterOption
    {
        public string Key;
        public string Text;
        public DateTime Until;
    }

    public static class SmartChoiceRules
    {
        public const string RestartNow = "now", RestartTonight = "tonight", RestartLater = "later";

        // The time clamped to the deadline. Null when the deadline is reached (nothing can be delayed any more).
        public static DateTime? Clamp(DateTime t, DateTime now, DateTime? deadline)
        {
            if (deadline.HasValue)
            {
                if (deadline.Value <= now) return null;
                if (t > deadline.Value) t = deadline.Value;
            }
            return t > now ? (DateTime?)t : null;
        }

        // "Tonight at 22:00": today at that time, or tomorrow when it is nearly or already past.
        public static DateTime TonightTime(DateTime now, int tonightMinutes)
        {
            int m = Math.Max(0, Math.Min(24 * 60 - 1, tonightMinutes));
            DateTime t = now.Date.AddMinutes(m);
            if (t <= now.AddMinutes(1)) t = t.AddDays(1);
            return t;
        }

        public static DateTime? Tonight(DateTime now, int tonightMinutes, DateTime? deadline)
        {
            return Clamp(TonightTime(now, tonightMinutes), now, deadline);
        }

        // Tomorrow at 9:00 whatever the time is now.
        public static DateTime TomorrowMorning(DateTime now)
        {
            return now.Date.AddDays(1).AddHours(9);
        }

        // Remind me later: 1 hour, 4 hours, tomorrow at 9:00. An option that is past the deadline is left out; when none fits,
        // the only one is "Until the deadline".
        public static List<LaterOption> LaterOptions(DateTime now, DateTime? deadline)
        {
            List<LaterOption> all = new List<LaterOption>();
            all.Add(Option("1h", "In 1 hour", now.AddHours(1)));
            all.Add(Option("4h", "In 4 hours", now.AddHours(4)));
            all.Add(Option("tomorrow", "Tomorrow at 9:00", TomorrowMorning(now)));
            List<LaterOption> fit = new List<LaterOption>();
            foreach (LaterOption o in all)
                if (!deadline.HasValue || o.Until <= deadline.Value) fit.Add(o);
            if (fit.Count == 0 && deadline.HasValue && deadline.Value > now)
                fit.Add(Option("deadline", "Until the deadline, " + SmartNotifyText.Clock(deadline.Value), deadline.Value));
            return fit;
        }

        static LaterOption Option(string key, string text, DateTime until)
        {
            LaterOption o = new LaterOption();
            o.Key = key;
            o.Text = text;
            o.Until = until;
            return o;
        }

        // True when "Tonight" is worth offering: the time is before the deadline.
        public static bool TonightFits(DateTime now, int tonightMinutes, DateTime? deadline)
        {
            DateTime t = TonightTime(now, tonightMinutes);
            return !deadline.HasValue || t <= deadline.Value;
        }
    }

    // The file of one user. Strict reading and writing: fixed fields, short text, no surprises.
    public static class SmartChoiceFile
    {
        public const int MaxBytes = 4096;
        // The count of notices seen stops here; more says nothing more.
        public const int MaxNotices = 1000;
        const string Stamp = "yyyy-MM-ddTHH:mm:ss";

        public static string FileFor(string folder, string sid)
        {
            return Path.Combine(folder, sid + ".json");
        }

        // A SID looks like S-1-5-21-1-2-3-1001. Anything else is not used as a file name.
        public static bool ValidSid(string sid)
        {
            if (string.IsNullOrEmpty(sid) || sid.Length > 184 || !sid.StartsWith("S-1-", StringComparison.Ordinal)) return false;
            foreach (char c in sid) if (!(char.IsDigit(c) || c == 'S' || c == '-')) return false;
            return true;
        }

        public static string OwnSid()
        {
            try
            {
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                    return id != null && id.User != null ? id.User.Value : null;
            }
            catch (Exception) { return null; }
        }

        // A short plain reason: no control characters, at most 60 characters.
        public static string CleanReason(string s)
        {
            if (string.IsNullOrEmpty(s)) return null;
            StringBuilder sb = new StringBuilder();
            foreach (char c in s)
            {
                if (char.IsControl(c)) continue;
                sb.Append(c);
                if (sb.Length >= 60) break;
            }
            string t = sb.ToString().Trim();
            return t.Length == 0 ? null : t;
        }

        public static string ToJson(UserChoice c)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Str("sid", c.Sid);
            w.Str("writtenAt", c.WrittenAt.ToString(Stamp, CultureInfo.InvariantCulture));
            if (c.Busy.HasValue) w.Bool("busy", c.Busy.Value); else w.Null("busy");
            w.Str("busyReason", CleanReason(c.BusyReason));
            if (c.IdleMinutes.HasValue) w.Num("idleMinutes", (long)c.IdleMinutes.Value); else w.Null("idleMinutes");
            if (c.Locked.HasValue) w.Bool("locked", c.Locked.Value); else w.Null("locked");
            w.Str("restart", KnownRestart(c.Restart));
            w.Str("snoozeUntil", c.SnoozeUntil.HasValue ? c.SnoozeUntil.Value.ToString(Stamp, CultureInfo.InvariantCulture) : null);
            w.Str("noticePendingSince", c.NoticePendingSince.HasValue ? c.NoticePendingSince.Value.ToString(Stamp, CultureInfo.InvariantCulture) : null);
            w.Num("noticesSeen", (long)Math.Max(0, Math.Min(MaxNotices, c.NoticesSeen)));
            string nv = SmartStatusExtra.CleanVersion(c.NotifierVersion);
            if (nv != null) w.Str("notifierVersion", nv);
            w.Str("firstNoticeSeenAt", c.FirstNoticeSeenAt.HasValue ? c.FirstNoticeSeenAt.Value.ToString(Stamp, CultureInfo.InvariantCulture) : null);
            w.End();
            return w.ToString() + "\n";
        }

        static string KnownRestart(string r)
        {
            return r == SmartChoiceRules.RestartNow || r == SmartChoiceRules.RestartTonight || r == SmartChoiceRules.RestartLater ? r : null;
        }

        static DateTime? Time(object v)
        {
            string s = v as string;
            DateTime t;
            if (s != null && DateTime.TryParseExact(s, Stamp, CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) return t;
            return null;
        }

        static bool? Flag(object v)
        {
            if (v is bool) return (bool)v;
            return null;
        }

        // Null when the text is not a file of this kind.
        public static UserChoice Parse(string text)
        {
            if (string.IsNullOrEmpty(text) || text.Length > MaxBytes) return null;
            bool complete;
            Dictionary<string, object> d = Json.Parse(text, out complete) as Dictionary<string, object>;
            if (d == null || !complete) return null;
            UserChoice c = new UserChoice();
            c.Sid = Json.Get(d, "sid") as string;
            if (!ValidSid(c.Sid)) return null;
            DateTime? at = Time(Json.Get(d, "writtenAt"));
            if (!at.HasValue) return null;
            c.WrittenAt = at.Value;
            c.Busy = Flag(Json.Get(d, "busy"));
            c.BusyReason = CleanReason(Json.Get(d, "busyReason") as string);
            long? idle = Json.Long(Json.Get(d, "idleMinutes"));
            if (idle.HasValue && idle.Value >= 0 && idle.Value <= 100000) c.IdleMinutes = (int)idle.Value;
            c.Locked = Flag(Json.Get(d, "locked"));
            c.Restart = KnownRestart(Json.Get(d, "restart") as string);
            c.SnoozeUntil = Time(Json.Get(d, "snoozeUntil"));
            c.NoticePendingSince = Time(Json.Get(d, "noticePendingSince"));
            long? seen = Json.Long(Json.Get(d, "noticesSeen"));
            if (seen.HasValue && seen.Value >= 0 && seen.Value <= MaxNotices) c.NoticesSeen = (int)seen.Value;
            c.FirstNoticeSeenAt = Time(Json.Get(d, "firstNoticeSeenAt"));
            c.NotifierVersion = SmartStatusExtra.CleanVersion(Json.Get(d, "notifierVersion"));
            return c;
        }

        public static UserChoice Read(string path)
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length > MaxBytes) return null;
                return Parse(File.ReadAllText(path, Encoding.UTF8));
            }
            catch (Exception) { return null; }
        }

        // Atomic: the agent never reads half a file. Returns false when the folder cannot be written.
        public static bool Write(string path, UserChoice c)
        {
            try
            {
                SafeIo.WriteAtomic(path, ToJson(c), new UTF8Encoding(false));
                RepairAccess(path);
                return true;
            }
            catch (Exception) { return false; }
        }

        // A file this process made must stay readable for SYSTEM (the agent) and the Administrators (the page), and writable for
        // its user. A file was seen on a PC with an empty access list, which nobody could open. Only adds the three rules, never
        // removes one, and never gives anyone else access. Best effort: the owner may always change the access list of the file.
        public static void RepairAccess(string path)
        {
            if (Path.DirectorySeparatorChar != '\\') return;
            try
            {
                System.Security.Principal.SecurityIdentifier me = System.Security.Principal.WindowsIdentity.GetCurrent().User;
                System.Security.Principal.SecurityIdentifier system = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null);
                System.Security.Principal.SecurityIdentifier admins = new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null);
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;
                System.Security.AccessControl.FileSecurity sec = File.GetAccessControl(path);
                sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(system, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(admins, System.Security.AccessControl.FileSystemRights.FullControl, System.Security.AccessControl.AccessControlType.Allow));
                if (me != null && !me.Equals(system))
                    sec.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(me, System.Security.AccessControl.FileSystemRights.Modify, System.Security.AccessControl.AccessControlType.Allow));
                File.SetAccessControl(path, sec);
            }
            catch (Exception) { }
        }
    }

    // The choice of this user as /notify keeps it: presence from the sampler, restart choice from the notices.
    // Every change is written to the file, and the other fields are kept.
    public sealed class SmartUserState
    {
        readonly string path;
        readonly Func<DateTime> now;
        readonly UserChoice choice = new UserChoice();
        readonly object gate = new object();

        public SmartUserState(string folder, string sid, Func<DateTime> now)
        {
            this.now = now ?? delegate { return DateTime.Now; };
            path = SmartChoiceFile.FileFor(folder, sid);
            choice.Sid = sid;
            choice.NotifierVersion = AppInfo.Version;
            UserChoice old = SmartChoiceFile.Read(path);
            DateTime t = this.now();
            // An answer that is still valid is kept after /notify starts again.
            if (old != null && old.SnoozeUntil.HasValue && old.SnoozeUntil.Value > t)
            {
                choice.Restart = old.Restart;
                choice.SnoozeUntil = old.SnoozeUntil;
            }
            // The notices that were seen are kept after /notify starts again (they belong to the pending restart, not to the session).
            if (old != null)
            {
                choice.NoticePendingSince = old.NoticePendingSince;
                choice.NoticesSeen = old.NoticesSeen;
                choice.FirstNoticeSeenAt = old.FirstNoticeSeenAt;
            }
        }

        public string Path { get { return path; } }

        public UserChoice Snapshot()
        {
            lock (gate)
            {
                UserChoice c = new UserChoice();
                c.Sid = choice.Sid;
                c.WrittenAt = choice.WrittenAt;
                c.Busy = choice.Busy;
                c.BusyReason = choice.BusyReason;
                c.IdleMinutes = choice.IdleMinutes;
                c.Locked = choice.Locked;
                c.Restart = choice.Restart;
                c.SnoozeUntil = choice.SnoozeUntil;
                c.NoticePendingSince = choice.NoticePendingSince;
                c.NoticesSeen = choice.NoticesSeen;
                c.FirstNoticeSeenAt = choice.FirstNoticeSeenAt;
                c.NotifierVersion = choice.NotifierVersion;
                return c;
            }
        }

        public bool Presence(PresenceReading r)
        {
            lock (gate)
            {
                choice.Busy = r.Busy;
                choice.BusyReason = r.Busy ? r.BusyReason : null;
                choice.IdleMinutes = r.IdleMinutes;
                choice.Locked = r.Locked;
                // A snooze that has run out is dropped, so the agent sees the plain state again.
                if (choice.SnoozeUntil.HasValue && choice.SnoozeUntil.Value <= now())
                {
                    choice.SnoozeUntil = null;
                    if (choice.Restart != SmartChoiceRules.RestartNow) choice.Restart = null;
                }
                return Save();
            }
        }

        // The user wants to restart now.
        public bool ChooseNow()
        {
            lock (gate)
            {
                choice.Restart = SmartChoiceRules.RestartNow;
                choice.SnoozeUntil = null;
                return Save();
            }
        }

        // Tonight or later: until is already clamped to the deadline. Null (no delay possible) writes nothing.
        public bool ChooseUntil(string restart, DateTime? until)
        {
            if (!until.HasValue) return false;
            lock (gate)
            {
                choice.Restart = restart == SmartChoiceRules.RestartTonight ? SmartChoiceRules.RestartTonight : SmartChoiceRules.RestartLater;
                choice.SnoozeUntil = until;
                return Save();
            }
        }

        // A notice about the pending restart (pendingSince = the status' RestartPendingSince) was on screen long enough to be read.
        // A new pending restart starts the count again. Returns the number seen so far.
        public int NoticeSeen(DateTime pendingSince, DateTime at)
        {
            lock (gate)
            {
                if (!SmartForce.SameInstant(choice.NoticePendingSince, pendingSince))
                {
                    choice.NoticePendingSince = pendingSince;
                    choice.NoticesSeen = 0;
                    choice.FirstNoticeSeenAt = at;
                }
                if (choice.NoticesSeen < SmartChoiceFile.MaxNotices) choice.NoticesSeen++;
                if (!choice.FirstNoticeSeenAt.HasValue) choice.FirstNoticeSeenAt = at;
                Save();
                return choice.NoticesSeen;
            }
        }

        // The restart happened or was cancelled.
        public bool ClearRestart()
        {
            lock (gate)
            {
                choice.Restart = null;
                choice.SnoozeUntil = null;
                return Save();
            }
        }

        bool Save()
        {
            choice.WrittenAt = now();
            return SmartChoiceFile.Write(path, choice);
        }
    }
}
