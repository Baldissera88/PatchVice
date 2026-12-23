namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // 1.5.1: the words about the policy values that make the Smart updates settings read only: which settings, and where the
    // values live, so that left over values can be found. No WinForms.
    public static class SmartPolicyText
    {
        public const string ReadOnlyText = "Set by your administrator. The values below are read only.";
        public const string CopyAction = "Copy the policy values";
        public const string MachinePlace = @"HKLM\SOFTWARE\Policies\PatchVice\Smart";
        public const string UserPlace = @"HKCU\SOFTWARE\Policies\PatchVice\Smart";
        public const int MaxNames = 6;

        // Policies of the same key that hold an address; its query is a secret.
        static readonly string[] Addresses = { Policy.StatusDropName, Policy.HoldFeedName, Policy.ApprovalFeedName, Policy.SettingsFeedName };

        static readonly Dictionary<string, string> Names = new Dictionary<string, string>
        {
            { "SmartUpdates", "Smart updates" },
            { "WaitDriverDays", "Waiting days for drivers" },
            { "WaitFirmwareDays", "Waiting days for firmware" },
            { "WaitBiosDays", "Waiting days for BIOS" },
            { "WaitSoftwareDays", "Waiting days for software" },
            { "CriticalSkipsWait", "Critical updates skip the wait" },
            { "Hold", "Held updates" },
            { "Kinds", "Kinds of updates" },
            { "RestartEveryDays", "Days between restarts" },
            { "DeadlineGraceHours", "Grace after the deadline" },
            { "TonightTime", "Time for Tonight" },
            { "MinBatteryPercent", "Lowest battery level" },
            { "MeteredMaxMB", "Largest download on a metered connection" },
            { "IdleMinutes", "Idle minutes" },
            { "HealthCheck", "Health check" },
            { "ForceAnyTimeAfterHours", "Restart at any time after" },
            { "MinNoticesBeforeForce", "Notices before a restart" },
            { "MinNoticeHoursBeforeForce", "Hours of notice before a restart" },
            { "ActiveInputMinutes", "Minutes of recent input" },
            { "WarnUpdateSourceConflicts", "Warn about other update tools" }
        };

        // The name people see on the page, else a plain name for a setting that has no row there.
        public static string DisplayName(string name)
        {
            SmartSettingText t = SmartSettingText.Of(name);
            if (t != null) return t.Title;
            string s;
            return Names.TryGetValue(name, out s) ? s : name;
        }

        // The display names of the settings that a policy sets, without repeats.
        public static List<string> SetNames(Func<string, object> get)
        {
            List<string> l = new List<string>();
            // The settings with a row on the page come first, in the order of the page.
            List<string> order = new List<string>();
            foreach (SmartSettingText t in SmartSettingText.All) order.Add(t.Name);
            foreach (string n in SmartSettingsReader.SmartNames) if (!order.Contains(n)) order.Add(n);
            foreach (string n in order)
            {
                if (get(n) == null) continue;
                string d = DisplayName(n);
                if (!l.Contains(d)) l.Add(d);
            }
            return l;
        }

        static string Places(Func<string, object> get, Func<string, bool> fromUser)
        {
            bool machine = false, user = false;
            foreach (string n in SmartSettingsReader.SmartNames)
            {
                if (get(n) == null) continue;
                if (fromUser != null && fromUser(n)) user = true; else machine = true;
            }
            if (user && machine) return MachinePlace + " and " + UserPlace;
            return user ? UserPlace : MachinePlace;
        }

        // The text of the bar above the read only settings.
        public static string BarText(Func<string, object> get, Func<string, bool> fromUser)
        {
            List<string> l = SetNames(get);
            if (l.Count == 0) return ReadOnlyText;
            string names = string.Join(", ", l.GetRange(0, Math.Min(MaxNames, l.Count)).ToArray());
            if (l.Count > MaxNames) names += " and " + (l.Count - MaxNames).ToString(CultureInfo.InvariantCulture) + " more";
            return ReadOnlyText + "\nSet by policy: " + names + ". Policies are in " + Places(get, fromUser) + ", set by Group Policy or Intune.";
        }

        // One value as plain text. An address loses everything after the question mark.
        public static string ValueText(string name, object value)
        {
            string[] many = value as string[];
            string s = many != null ? string.Join("; ", many) : Convert.ToString(value, CultureInfo.InvariantCulture) ?? "";
            if (Array.IndexOf(Addresses, name) >= 0)
            {
                int cut = s.IndexOfAny(new char[] { '?', '#' });
                if (cut >= 0) s = s.Substring(0, cut);
                return StatusDropRules.ForLog(s);
            }
            s = System.Text.RegularExpressions.Regex.Replace(s, "(https?://[^\\s?\"';]*)\\?[^\\s\"';]*", "$1");
            s = s.Replace('\r', ' ').Replace('\n', ' ');
            return s.Length > 300 ? s.Substring(0, 300) : s;
        }

        // Names and values, one per line, for a ticket or a mail to whoever makes the policies.
        public static string CopyText(Func<string, object> get, Func<string, bool> fromUser)
        {
            StringBuilder b = new StringBuilder();
            b.AppendLine("PatchVice policy values");
            List<string> all = new List<string>(SmartSettingsReader.SmartNames);
            all.AddRange(Addresses);
            foreach (string n in all)
            {
                object v = get(n);
                if (v == null) continue;
                b.AppendLine((fromUser != null && fromUser(n) ? UserPlace : MachinePlace) + "\\" + n + " = " + ValueText(n, v));
            }
            return b.ToString();
        }
    }
}
