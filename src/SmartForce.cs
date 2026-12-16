namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using Microsoft.Win32;

    // The hours in which the user works, as Windows Update knows them. A forced restart stays out of them.
    public sealed class ActiveHours
    {
        // Whole hours, 0-23. End is the first hour that is free: 8 to 17 is 8:00 until 17:00. Start after End crosses midnight.
        public int StartHour = 8;
        public int EndHour = 17;
        // "policy", "mdm", "user" or "default".
        public string Source = "default";

        public bool Contains(DateTime t)
        {
            int m = t.Hour * 60 + t.Minute;
            int s = StartHour * 60, e = EndHour * 60;
            if (s == e) return true;
            if (s < e) return m >= s && m < e;
            return m >= s || m < e;
        }

        // "8:00-17:00" with an en dash.
        public string Text()
        {
            return StartHour.ToString(CultureInfo.InvariantCulture) + ":00\u2013" + EndHour.ToString(CultureInfo.InvariantCulture) + ":00";
        }
    }

    // Reads the active hours: the Group Policy, then the MDM policy, then the user's own setting, then 8 to 17. Every value is checked.
    public static class ActiveHoursReader
    {
        public const string PolicyKey = @"SOFTWARE\Policies\Microsoft\Windows\WindowsUpdate";
        public const string MdmKey = @"SOFTWARE\Microsoft\PolicyManager\current\device\Update";
        public const string UserKey = @"SOFTWARE\Microsoft\WindowsUpdate\UX\Settings";

        // (key under HKLM, value name) to the raw value, or null. Tests replace it.
        public static Func<string, string, object> Source = MachineGet;

        static object MachineGet(string key, string name)
        {
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hklm.OpenSubKey(key))
                    return k == null ? null : k.GetValue(name);
            }
            catch (Exception) { return null; }
        }

        static bool Hour(object v, out int h)
        {
            h = 0;
            long n;
            if (v == null || v is bool || v is string) return false;
            if (!SmartSettingsReader.TryInt(v, int.MinValue, int.MaxValue, out n)) return false;
            if (n < 0 || n > 23) return false;
            h = (int)n;
            return true;
        }

        static bool Pair(Func<string, string, object> src, string key, out int start, out int end)
        {
            start = 0; end = 0;
            object a = null, b = null;
            try { a = src(key, "ActiveHoursStart"); b = src(key, "ActiveHoursEnd"); }
            catch (Exception) { return false; }
            return Hour(a, out start) && Hour(b, out end);
        }

        public static ActiveHours Read()
        {
            return Read(Source);
        }

        public static ActiveHours Read(Func<string, string, object> src)
        {
            ActiveHours r = new ActiveHours();
            if (src == null) return r;
            int s, e;
            bool set = false;
            try
            {
                long on;
                object flag = src(PolicyKey, "SetActiveHours");
                set = flag != null && !(flag is string) && !(flag is bool) && SmartSettingsReader.TryInt(flag, int.MinValue, int.MaxValue, out on) && on == 1;
            }
            catch (Exception) { set = false; }
            if (set && Pair(src, PolicyKey, out s, out e)) { r.StartHour = s; r.EndHour = e; r.Source = "policy"; return r; }
            if (Pair(src, MdmKey, out s, out e)) { r.StartHour = s; r.EndHour = e; r.Source = "mdm"; return r; }
            if (Pair(src, UserKey, out s, out e)) { r.StartHour = s; r.EndHour = e; r.Source = "user"; return r; }
            return r;
        }
    }

    public sealed class ForceInput
    {
        public DateTime Now;
        public SmartSettings Settings;
        // The pending restart (state.RestartPendingSince) and its deadline.
        public DateTime? PendingSince;
        public DateTime Deadline;
        public bool UserSignedIn;
        // The signed-in users (SIDs); null when only the choice files are known.
        public List<string> SignedInSids;
        public List<UserChoice> Choices = new List<UserChoice>();
        public int? IdleMinutes;
        public bool? SessionLocked;
        public ActiveHours Hours = new ActiveHours();
    }

    // Whether PatchVice may force a restart now. Pure rules; the answer is null (it may) or the reason in plain words.
    public static class SmartForce
    {
        public const int StatusMaxAgeMinutes = 10;

        // The same instant, give or take the seconds a choice file leaves out.
        public static bool SameInstant(DateTime? a, DateTime? b)
        {
            if (!a.HasValue || !b.HasValue) return false;
            return Math.Abs((a.Value - b.Value).TotalSeconds) < 2;
        }

        public static bool ProofRequired(SmartSettings s)
        {
            return s.MinNoticesBeforeForce > 0 || s.MinNoticeHoursBeforeForce > 0;
        }

        // True when the deadline passed more than ForceAnyTimeAfterHours ago (0: never).
        public static bool AnyTimeNow(ForceInput i)
        {
            return i.Settings.ForceAnyTimeAfterHours > 0 && i.Now > i.Deadline.AddHours(i.Settings.ForceAnyTimeAfterHours);
        }

        // The reason a forced restart waits, or null when it may start. Nobody signed in: always null (there is nobody to surprise).
        public static string HeldBecause(ForceInput i)
        {
            if (!i.UserSignedIn) return null;
            SmartSettings s = i.Settings;
            string r = ActiveHoursReason(i);
            if (r != null) return r;
            r = ProofReason(i);
            if (r != null) return r;
            if (s.ActiveInputMinutes > 0 && i.SessionLocked != true)
            {
                if (i.IdleMinutes.HasValue && i.IdleMinutes.Value < s.ActiveInputMinutes)
                    return "You are working. PatchVice restarts the PC at the next quiet moment.";
                // Not known whether someone is typing (no notice program, or it could not read the last input): that is no quiet moment.
                if (!i.IdleMinutes.HasValue)
                    return "PatchVice cannot tell whether you are working. It restarts the PC at the next quiet moment.";
            }
            return null;
        }

        public static string ActiveHoursReason(ForceInput i)
        {
            if (!i.Settings.ForceOutsideActiveHoursOnly || AnyTimeNow(i)) return null;
            if (!i.Hours.Contains(i.Now)) return null;
            return "The deadline has passed. PatchVice restarts the PC outside your active hours (" + i.Hours.Text() + ").";
        }

        // Proof that every signed-in user was told. A signed-in user without a fresh choice file cannot be told: that blocks.
        public static string ProofReason(ForceInput i)
        {
            SmartSettings s = i.Settings;
            if (!ProofRequired(s)) return null;
            List<UserChoice> users = Fresh(i);
            int signed = i.SignedInSids != null ? i.SignedInSids.Count : users.Count;
            if (signed == 0 || users.Count < signed)
                return "PatchVice could not tell the signed-in user about the restart (the notice program is not running for them). It waits.";
            foreach (UserChoice c in users)
            {
                if (!SameInstant(c.NoticePendingSince, i.PendingSince) || c.NoticesSeen < s.MinNoticesBeforeForce)
                {
                    int seen = SameInstant(c.NoticePendingSince, i.PendingSince) ? c.NoticesSeen : 0;
                    return "The signed-in user has not been told enough yet (" + seen + " of " + s.MinNoticesBeforeForce + " notices seen). PatchVice waits.";
                }
                if (s.MinNoticeHoursBeforeForce > 0 && (!c.FirstNoticeSeenAt.HasValue || c.FirstNoticeSeenAt.Value > i.Now.AddHours(-s.MinNoticeHoursBeforeForce)))
                    return "The first notice was shown less than " + SmartText.Count(s.MinNoticeHoursBeforeForce, "hour") + " ago. PatchVice waits.";
            }
            return null;
        }

        // The fresh choice files of the signed-in users (the signed-in list when it is known, else every fresh file).
        static List<UserChoice> Fresh(ForceInput i)
        {
            List<UserChoice> l = new List<UserChoice>();
            if (i.Choices == null) return l;
            foreach (UserChoice c in i.Choices)
            {
                if (c == null || !SmartSignalRules.IsFresh(c.WrittenAt, i.Now)) continue;
                if (i.SignedInSids != null && !Has(i.SignedInSids, c.Sid)) continue;
                l.Add(c);
            }
            return l;
        }

        static bool Has(List<string> l, string sid)
        {
            foreach (string x in l) if (string.Equals(x, sid, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        // The notice text while a forced restart waits.
        public static string WaitingNotice(string reason)
        {
            return "The restart deadline has passed. PatchVice restarts the PC at the next quiet moment. " + reason;
        }

        public const string RemindText = "Your PC still needs a restart to finish updates. Please save your work and restart it when it suits you.";
    }
}
