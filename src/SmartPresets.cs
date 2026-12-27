namespace PatchVice
{
    using System;
    using System.Collections.Generic;

    // 1.6.3: the three presets of the Smart updates page, and what Turn on does. No window here, so tests can check it all.
    public enum SmartPreset { Custom, Careful, Balanced, Fast }

    public static class SmartPresets
    {
        // Turn on starts carefully: the PC reports what it would do until somebody chooses On.
        public const SmartMode TurnOnMode = SmartMode.ReportOnly;
        public const string ReportOnlyText = "Smart updates only report for now: nothing is installed and nothing restarts. Look at What waits and why, then choose On.";
        public const string SwitchToOnText = "Switch to On";

        public const string Title = "Preset";
        public static readonly string[] Labels = { "Careful", "Balanced", "Fast" };
        public static readonly SmartPreset[] All = { SmartPreset.Careful, SmartPreset.Balanced, SmartPreset.Fast };

        // The setting names a preset writes. Mode, holds and kinds are never among them.
        static readonly string[] Covered =
        {
            "Ring", "CriticalSkipsWait", "RestartSchedule", "RestartDay", "MonthlyWeek", "RestartWindowStart", "RestartDeadlineHours",
            "RestartEnforcement", "AllowBios", "IncludeOptional", "ForceOutsideActiveHoursOnly", "BlockVendorRestarts", "HealthCheck"
        };

        // The bar that offers On: while the PC only reports and the person at it may change that.
        public static bool ShowReportBar(SmartSettings s, bool editable)
        {
            return editable && s != null && s.Enabled && s.Mode == SmartMode.ReportOnly && !SmartSettingsOrigin.Of(s).IsCentral("SmartMode");
        }

        // Puts the values of a preset into the settings. The wait days go back to those of the ring.
        public static void Apply(SmartSettings s, SmartPreset p)
        {
            if (s == null || p == SmartPreset.Custom) return;
            bool fast = p == SmartPreset.Fast, careful = p == SmartPreset.Careful;
            s.Ring = fast ? Ring.Pilot : Ring.Broad;
            s.WaitDays = SmartSettingsReader.Defaults(s.Ring).WaitDays;
            s.Schedule = fast ? RestartSchedule.Daily : careful ? RestartSchedule.Monthly : RestartSchedule.Weekly;
            // A day or a week that the schedule does not use is left alone.
            if (!fast) s.RestartDay = DayOfWeek.Wednesday;
            if (careful) s.MonthlyWeek = 2;
            s.RestartWindowStartMinutes = 17 * 60;
            s.RestartEveryDays = SmartSettingsReader.DefaultEveryDays(s.Schedule);
            s.Enforcement = careful ? RestartEnforcement.Remind : RestartEnforcement.Deadline;
            s.RestartDeadlineHours = fast ? 24 : 48;
            s.CriticalSkipsWait = fast;
            s.AllowBios = !careful;
            s.IncludeOptional = false;
            s.ForceOutsideActiveHoursOnly = true;
            s.BlockVendorRestarts = true;
            s.HealthCheck = true;
        }

        // The preset whose every value the settings have, or Custom.
        public static SmartPreset Detect(SmartSettings s)
        {
            if (s == null) return SmartPreset.Custom;
            foreach (SmartPreset p in All)
            {
                SmartSettings t = Copy(s);
                Apply(t, p);
                bool same = SameWaits(s, t) && s.RestartEveryDays == t.RestartEveryDays;
                foreach (string n in Covered)
                    if (Value(s, n) != Value(t, n)) same = false;
                if (same) return p;
            }
            return SmartPreset.Custom;
        }

        // True when a policy or the central settings hold a value that one of the presets would change.
        public static bool Locked(SmartSettings s, bool biosOffByPolicy)
        {
            if (s == null || s.FromPolicy || biosOffByPolicy) return true;
            SmartSettingsOrigin origin = SmartSettingsOrigin.Of(s);
            foreach (SmartPreset p in All)
            {
                SmartSettings t = Copy(s);
                Apply(t, p);
                foreach (string n in Covered)
                    if (origin.IsCentral(n) && Value(s, n) != Value(t, n)) return true;
            }
            return false;
        }

        // The sentence under the row.
        public static string Sentence(SmartPreset p)
        {
            const string keeps = " The mode, holds and kinds stay as they are.";
            switch (p)
            {
                case SmartPreset.Careful: return "Waits 7 to 30 days after a release. One restart window a month, the second Wednesday from 17:00. Only reminds at the deadline. No BIOS or optional updates." + keeps;
                case SmartPreset.Balanced: return "Waits 7 to 30 days after a release. A restart window every Wednesday from 17:00, a restart 48 hours after the install. BIOS updates, no optional ones. A new PC starts like this." + keeps;
                case SmartPreset.Fast: return "No wait after a release. A restart window every day from 17:00, a restart 24 hours after the install. BIOS updates, no optional ones." + keeps;
                default: return "Custom: the settings match no preset. A preset sets the ring, the restart window and the restart rules." + keeps;
            }
        }

        static bool SameWaits(SmartSettings a, SmartSettings b)
        {
            foreach (UpdateKind k in Enum.GetValues(typeof(UpdateKind)))
                if (Wait(a, k) != Wait(b, k)) return false;
            return true;
        }

        // A kind without a wait of its own has the one of the ring.
        internal static int Wait(SmartSettings s, UpdateKind k)
        {
            int v;
            if (s.WaitDays != null && s.WaitDays.TryGetValue(k, out v)) return v;
            return SmartSettingsReader.Defaults(s.Ring).WaitDays.TryGetValue(k, out v) ? v : 0;
        }

        // Only what a preset writes.
        static SmartSettings Copy(SmartSettings s)
        {
            SmartSettings t = new SmartSettings();
            t.Ring = s.Ring;
            t.WaitDays = s.WaitDays;
            t.Schedule = s.Schedule;
            t.RestartDay = s.RestartDay;
            t.MonthlyWeek = s.MonthlyWeek;
            t.RestartWindowStartMinutes = s.RestartWindowStartMinutes;
            t.RestartEveryDays = s.RestartEveryDays;
            t.Enforcement = s.Enforcement;
            t.RestartDeadlineHours = s.RestartDeadlineHours;
            t.CriticalSkipsWait = s.CriticalSkipsWait;
            t.AllowBios = s.AllowBios;
            t.IncludeOptional = s.IncludeOptional;
            t.ForceOutsideActiveHoursOnly = s.ForceOutsideActiveHoursOnly;
            t.BlockVendorRestarts = s.BlockVendorRestarts;
            t.HealthCheck = s.HealthCheck;
            return t;
        }

        static string Value(SmartSettings s, string name)
        {
            switch (name)
            {
                case "Ring": return s.Ring.ToString();
                case "CriticalSkipsWait": return s.CriticalSkipsWait.ToString();
                case "RestartSchedule": return s.Schedule.ToString();
                case "RestartDay": return s.Schedule == RestartSchedule.Daily ? "" : s.RestartDay.ToString();
                case "MonthlyWeek": return s.Schedule != RestartSchedule.Monthly ? "" : s.MonthlyWeek.ToString();
                case "RestartWindowStart": return s.RestartWindowStartMinutes.ToString();
                case "RestartDeadlineHours": return s.RestartDeadlineHours.ToString();
                case "RestartEnforcement": return s.Enforcement.ToString();
                case "AllowBios": return s.AllowBios.ToString();
                case "IncludeOptional": return s.IncludeOptional.ToString();
                case "ForceOutsideActiveHoursOnly": return s.ForceOutsideActiveHoursOnly.ToString();
                case "BlockVendorRestarts": return s.BlockVendorRestarts.ToString();
                case "HealthCheck": return s.HealthCheck.ToString();
                default: return "";
            }
        }
    }
}
