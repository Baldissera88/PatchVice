namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class SmartSettingsTests
    {
        static void With(Dictionary<string, object> smart, Dictionary<string, object> global, Dictionary<string, string> local, Action body)
        {
            Func<string, object> s0 = Policy.SmartSource, g0 = Policy.Source;
            Func<string, string> lg = SmartSettingsReader.LocalGet;
            Action<string, string> ls = SmartSettingsReader.LocalSet;
            Dictionary<string, string> loc = local ?? new Dictionary<string, string>();
            try
            {
                Policy.SmartSource = delegate (string n) { object v; return smart != null && smart.TryGetValue(n, out v) ? v : null; };
                Policy.Source = delegate (string n) { object v; return global != null && global.TryGetValue(n, out v) ? v : null; };
                SmartSettingsReader.LocalGet = delegate (string n) { string v; return loc.TryGetValue(n, out v) ? v : null; };
                SmartSettingsReader.LocalSet = delegate (string n, string v) { if (v == null) loc.Remove(n); else loc[n] = v; };
                body();
            }
            finally
            {
                Policy.SmartSource = s0; Policy.Source = g0; SmartSettingsReader.LocalGet = lg; SmartSettingsReader.LocalSet = ls;
            }
        }

        static Dictionary<string, object> P(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        public static void TestDefaultsWithoutAnyPolicy()
        {
            With(null, null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(!s.Enabled && !s.FromPolicy, "no policy: off and local");
                T.Equal(Ring.Broad, s.Ring, "default ring");
                T.Equal(7, s.WaitDays[UpdateKind.Driver], "broad driver");
                T.Equal(14, s.WaitDays[UpdateKind.Firmware], "broad firmware");
                T.Equal(30, s.WaitDays[UpdateKind.Bios], "broad bios");
                T.Equal(7, s.WaitDays[UpdateKind.Software], "broad software");
                T.Equal(7, s.WaitDays[UpdateKind.Dock], "dock uses the driver wait");
                T.Equal(7, s.WaitDays[UpdateKind.Other], "other uses the software wait");
                T.Equal(5, s.Kinds.Count, "default kinds");
                T.Check(s.Kinds.Contains(UpdateKind.Bios) && !s.Kinds.Contains(UpdateKind.Other), "default kinds content");
                T.Equal(DayOfWeek.Wednesday, s.RestartDay, "Wednesday");
                T.Equal(17 * 60, s.RestartWindowStartMinutes, "17:00");
                T.Equal(RestartSchedule.Weekly, s.Schedule, "weekly");
                T.Equal(7, s.RestartEveryDays, "every 7 days");
                T.Equal(48, s.RestartDeadlineHours, "48 h");
                T.Equal(22 * 60, s.TonightMinutes, "22:00");
                T.Equal(50, s.MinBatteryPercent, "50 %");
                T.Equal(200L * 1024 * 1024, s.MeteredMaxBytes, "200 MB");
                T.Equal(15, s.IdleMinutes, "15 minutes");
                T.Check(s.HealthCheck && s.AllowBios && !s.IncludeOptional && !s.CriticalSkipsWait, "default switches");
            });
        }

        public static void TestPolicyValues()
        {
            Dictionary<string, object> p = P("SmartUpdates", 1, "Ring", "early", "WaitDriverDays", 5, "WaitFirmwareDays", 0, "WaitBiosDays", 90,
                "WaitSoftwareDays", 2, "CriticalSkipsWait", 1, "Hold", new string[] { "abc", "Thunderbolt", "", "abc" }, "Kinds", "driver, bios;docks",
                "IncludeOptional", 1, "RestartDay", "friday", "RestartWindowStart", "18:30", "RestartEveryDays", 14, "RestartDeadlineHours", 72,
                "DeadlineGraceHours", 2, "TonightTime", "21:15", "MinBatteryPercent", 30, "MeteredMaxMB", 50, "IdleMinutes", 5, "HealthCheck", 0, "AllowBios", 0);
            With(p, null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Enabled && s.FromPolicy, "policy on");
                T.Equal(Ring.Early, s.Ring, "ring text");
                T.Equal(5, s.WaitDays[UpdateKind.Driver], "driver override");
                T.Equal(5, s.WaitDays[UpdateKind.Dock], "dock follows driver");
                T.Equal(0, s.WaitDays[UpdateKind.Firmware], "firmware 0");
                T.Equal(90, s.WaitDays[UpdateKind.Bios], "bios 90");
                T.Equal(2, s.WaitDays[UpdateKind.Software], "software 2");
                T.Equal(2, s.WaitDays[UpdateKind.Other], "other follows software");
                T.Check(s.CriticalSkipsWait && s.IncludeOptional, "switches on");
                T.Equal(2, s.Holds.Count, "holds de-duplicated, empty dropped");
                T.Equal("abc", s.Holds[0], "hold 1");
                T.Equal("Thunderbolt", s.Holds[1], "hold 2");
                T.Equal(3, s.Kinds.Count, "kinds");
                T.Check(s.Kinds.Contains(UpdateKind.Driver) && s.Kinds.Contains(UpdateKind.Dock) && s.Kinds.Contains(UpdateKind.Bios), "kinds content");
                T.Equal(DayOfWeek.Friday, s.RestartDay, "Friday");
                T.Equal(18 * 60 + 30, s.RestartWindowStartMinutes, "18:30");
                T.Equal(14, s.RestartEveryDays, "14");
                T.Equal(72, s.RestartDeadlineHours, "72");
                T.Equal(2, s.DeadlineGraceHours, "2");
                T.Equal(21 * 60 + 15, s.TonightMinutes, "21:15");
                T.Equal(30, s.MinBatteryPercent, "30");
                T.Equal(50L * 1024 * 1024, s.MeteredMaxBytes, "50 MB");
                T.Equal(5, s.IdleMinutes, "5");
                T.Check(!s.HealthCheck && !s.AllowBios, "off switches");
            });
        }

        public static void TestHoldsAsText()
        {
            With(P("SmartUpdates", 1, "Hold", "abc; def\r\nghi Words here\n\n  jkl  "), null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(4, s.Holds.Count, "hold entries");
                T.Equal("ghi Words here", s.Holds[2], "an entry may hold spaces");
                T.Equal("jkl", s.Holds[3], "trimmed");
            });
        }

        public static void TestRingForms()
        {
            Ring r;
            T.Check(SmartSettingsReader.TryRing("Pilot", out r) && r == Ring.Pilot, "Pilot");
            T.Check(SmartSettingsReader.TryRing(" BROAD ", out r) && r == Ring.Broad, "BROAD");
            T.Check(SmartSettingsReader.TryRing(0, out r) && r == Ring.Pilot, "0");
            T.Check(SmartSettingsReader.TryRing(1, out r) && r == Ring.Early, "1");
            T.Check(SmartSettingsReader.TryRing("2", out r) && r == Ring.Broad, "string 2");
            T.Check(!SmartSettingsReader.TryRing(3, out r), "3 is bad");
            T.Check(!SmartSettingsReader.TryRing(-1, out r), "-1 is bad");
            T.Check(!SmartSettingsReader.TryRing("Fast", out r), "unknown word");
            T.Check(!SmartSettingsReader.TryRing(null, out r), "null");
            // Ring defaults fill the waits.
            With(P("SmartUpdates", 1, "Ring", 0), null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(Ring.Pilot, s.Ring, "pilot by number");
                T.Equal(0, s.WaitDays[UpdateKind.Bios], "pilot waits 0");
            });
            With(P("SmartUpdates", 1, "Ring", 1, "WaitBiosDays", 3), null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(3, s.WaitDays[UpdateKind.Bios], "override over ring");
                T.Equal(7, s.WaitDays[UpdateKind.Firmware], "early firmware stays");
            });
        }

        public static void TestClampingAndBadValues()
        {
            Dictionary<string, object> p = P("SmartUpdates", 1, "WaitDriverDays", 9999, "WaitFirmwareDays", -5, "WaitBiosDays", "abc", "WaitSoftwareDays", "12",
                "RestartEveryDays", 100, "RestartDeadlineHours", 1, "DeadlineGraceHours", 500, "MinBatteryPercent", 400, "MeteredMaxMB", -1, "IdleMinutes", 99999,
                "RestartDay", "Someday", "RestartWindowStart", "25:00", "TonightTime", "9pm", "Ring", "Fast", "Kinds", "nothing, here", "HealthCheck", 7);
            With(p, null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(365, s.WaitDays[UpdateKind.Driver], "wait clamped to 365");
                T.Equal(0, s.WaitDays[UpdateKind.Firmware], "wait clamped to 0");
                T.Equal(30, s.WaitDays[UpdateKind.Bios], "bad text keeps the ring default");
                T.Equal(12, s.WaitDays[UpdateKind.Software], "numeric text");
                T.Equal(30, s.RestartEveryDays, "every days clamped to 30");
                T.Equal(4, s.RestartDeadlineHours, "deadline clamped to 4");
                T.Equal(72, s.DeadlineGraceHours, "grace clamped to 72");
                T.Equal(100, s.MinBatteryPercent, "battery clamped");
                T.Equal(0L, s.MeteredMaxBytes, "metered clamped to 0");
                T.Equal(240, s.IdleMinutes, "idle clamped");
                T.Equal(DayOfWeek.Wednesday, s.RestartDay, "bad day keeps Wednesday");
                T.Equal(17 * 60, s.RestartWindowStartMinutes, "bad time keeps 17:00");
                T.Equal(22 * 60, s.TonightMinutes, "bad time keeps 22:00");
                T.Equal(Ring.Broad, s.Ring, "bad ring keeps Broad");
                T.Equal(5, s.Kinds.Count, "a Kinds text with no known word keeps the default");
                T.Check(s.HealthCheck, "7 is no switch");
            });
            With(P("SmartUpdates", 5), null, null, delegate { T.Check(!SmartSettingsReader.Read().Enabled, "SmartUpdates 5 is off"); });
            With(P("SmartUpdates", "1"), null, null, delegate { T.Check(SmartSettingsReader.Read().Enabled, "SmartUpdates as text 1"); });
        }

        public static void TestDayAndTimeParsing()
        {
            DayOfWeek d;
            T.Check(SmartSettingsReader.TryDay("Monday", out d) && d == DayOfWeek.Monday, "Monday");
            T.Check(SmartSettingsReader.TryDay("sun", out d) && d == DayOfWeek.Sunday, "sun");
            T.Check(SmartSettingsReader.TryDay(0, out d) && d == DayOfWeek.Sunday, "0 is Sunday");
            T.Check(SmartSettingsReader.TryDay(6, out d) && d == DayOfWeek.Saturday, "6 is Saturday");
            T.Check(SmartSettingsReader.TryDay("3", out d) && d == DayOfWeek.Wednesday, "3 as text");
            T.Check(!SmartSettingsReader.TryDay(7, out d), "7 is bad");
            T.Check(!SmartSettingsReader.TryDay("Mo", out d), "two letters are bad");
            T.Check(!SmartSettingsReader.TryDay("Funday", out d), "Funday");
            int m;
            T.Check(SmartSettingsReader.TryTime("0:05", out m) && m == 5, "0:05");
            T.Check(SmartSettingsReader.TryTime("23:59", out m) && m == 23 * 60 + 59, "23:59");
            T.Check(!SmartSettingsReader.TryTime("24:00", out m), "24:00");
            T.Check(!SmartSettingsReader.TryTime("17", out m), "17");
            T.Check(!SmartSettingsReader.TryTime("17:5", out m), "17:5");
            T.Check(!SmartSettingsReader.TryTime("-1:00", out m), "-1:00");
            T.Check(!SmartSettingsReader.TryTime(1700, out m), "number");
        }

        public static void TestScheduleSettings()
        {
            With(P("SmartUpdates", 1, "RestartSchedule", "Daily"), null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(RestartSchedule.Daily, s.Schedule, "daily");
                T.Equal(1, s.RestartEveryDays, "daily gap 1");
            });
            With(P("SmartUpdates", 1, "RestartSchedule", 2, "MonthlyWeek", 5), null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(RestartSchedule.Monthly, s.Schedule, "monthly by number");
                T.Equal(28, s.RestartEveryDays, "monthly gap 28");
                T.Equal(5, s.MonthlyWeek, "last");
            });
            With(P("SmartUpdates", 1, "RestartSchedule", "monthly", "MonthlyWeek", 9, "RestartEveryDays", 21), null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(5, s.MonthlyWeek, "MonthlyWeek clamped to 5");
                T.Equal(21, s.RestartEveryDays, "gap set by policy wins");
            });
            With(P("SmartUpdates", 1, "RestartSchedule", "Yearly", "MonthlyWeek", "x"), null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(RestartSchedule.Weekly, s.Schedule, "bad schedule keeps weekly");
                T.Equal(2, s.MonthlyWeek, "bad week keeps 2");
                T.Equal(7, s.RestartEveryDays, "weekly gap");
            });
            With(P("SmartUpdates", 1, "RestartSchedule", 1), null, null, delegate { T.Equal(RestartSchedule.Weekly, SmartSettingsReader.Read().Schedule, "1 is weekly"); });
        }

        public static void TestGlobalPoliciesWin()
        {
            With(P("SmartUpdates", 1, "Kinds", "driver,firmware,bios,dock,software", "AllowBios", 1), P(PolicyNames.DisableBiosUpdates, 1), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(!s.AllowBios && !s.Kinds.Contains(UpdateKind.Bios), "DisableBiosUpdates removes BIOS");
            });
            With(P("SmartUpdates", 1), P(PolicyNames.AllowedKinds, "driver,dock"), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(2, s.Kinds.Count, "AllowedKinds narrows");
                T.Check(s.Kinds.Contains(UpdateKind.Driver) && s.Kinds.Contains(UpdateKind.Dock), "AllowedKinds content");
            });
            With(P("SmartUpdates", 1, "Kinds", "driver"), P(PolicyNames.AllowedKinds, "software"), null, delegate
            {
                T.Equal(0, SmartSettingsReader.Read().Kinds.Count, "no overlap means nothing");
            });
        }

        public static void TestLocalFallbackAndWrite()
        {
            Dictionary<string, string> loc = new Dictionary<string, string>();
            With(null, null, loc, delegate
            {
                SmartSettings s = SmartSettingsReader.Defaults(Ring.Early);
                s.Enabled = true;
                s.WaitDays[UpdateKind.Bios] = 21;
                s.Holds.Add("abc"); s.Holds.Add("two words");
                s.Kinds = SmartSettingsReader.ParseKinds("driver,bios");
                s.RestartDay = DayOfWeek.Tuesday;
                s.RestartWindowStartMinutes = 19 * 60 + 5;
                s.Schedule = RestartSchedule.Monthly; s.MonthlyWeek = 3; s.RestartEveryDays = 28;
                s.MinBatteryPercent = 40;
                s.MeteredMaxBytes = 100L * 1024 * 1024;
                s.IncludeOptional = true; s.CriticalSkipsWait = true; s.HealthCheck = false; s.AllowBios = false;
                SmartSettingsReader.Write(s);
                T.Equal("1", loc["SmartEnabled"], "SmartEnabled written");
                T.Equal("Early", loc["SmartRing"], "ring written");
                T.Check(!loc.ContainsKey("SmartWaitDriverDays"), "values equal to the ring are not stored");
                T.Equal("21", loc["SmartWaitBiosDays"], "override stored");
                SmartSettings r = SmartSettingsReader.Read();
                T.Check(r.Enabled && !r.FromPolicy, "read back: local");
                T.Equal(Ring.Early, r.Ring, "ring back");
                T.Equal(21, r.WaitDays[UpdateKind.Bios], "bios back");
                T.Equal(3, r.WaitDays[UpdateKind.Driver], "driver from ring");
                T.Equal(2, r.Holds.Count, "holds back");
                T.Equal("two words", r.Holds[1], "hold with a space");
                T.Equal(2, r.Kinds.Count, "kinds back");
                T.Equal(DayOfWeek.Tuesday, r.RestartDay, "day back");
                T.Equal(19 * 60 + 5, r.RestartWindowStartMinutes, "time back");
                T.Equal(RestartSchedule.Monthly, r.Schedule, "schedule back");
                T.Equal(3, r.MonthlyWeek, "week back");
                T.Equal(28, r.RestartEveryDays, "gap back");
                T.Equal(40, r.MinBatteryPercent, "battery back");
                T.Equal(100L * 1024 * 1024, r.MeteredMaxBytes, "metered back");
                T.Check(r.IncludeOptional && r.CriticalSkipsWait && !r.HealthCheck && !r.AllowBios, "switches back");
                // Writing a ring change drops the stale override.
                s.Ring = Ring.Broad; s.WaitDays[UpdateKind.Bios] = 30;
                SmartSettingsReader.Write(s);
                T.Check(!loc.ContainsKey("SmartWaitBiosDays"), "override removed when it equals the ring");
                s.Holds.Clear();
                SmartSettingsReader.Write(s);
                T.Check(!loc.ContainsKey("SmartHold"), "empty holds are removed");
            });
        }

        public static void TestPolicyBeatsLocal()
        {
            Dictionary<string, string> loc = new Dictionary<string, string>();
            loc["SmartEnabled"] = "1"; loc["SmartRing"] = "Pilot";
            With(P("SmartUpdates", 0), null, loc, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(!s.Enabled && s.FromPolicy, "policy off beats local on");
                T.Equal(Ring.Broad, s.Ring, "local ring ignored when a policy exists");
            });
            With(P("Ring", "Early"), null, loc, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.FromPolicy && !s.Enabled, "any Smart policy value makes it policy");
            });
        }

        public static void TestBadLocalValues()
        {
            Dictionary<string, string> loc = new Dictionary<string, string>();
            loc["SmartEnabled"] = "true"; loc["SmartRing"] = "nonsense"; loc["SmartIdleMinutes"] = "-4"; loc["SmartRestartDay"] = "x";
            With(null, null, loc, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Enabled, "true is on");
                T.Equal(Ring.Broad, s.Ring, "bad ring");
                T.Equal(0, s.IdleMinutes, "clamped");
                T.Equal(DayOfWeek.Wednesday, s.RestartDay, "bad day");
            });
        }
    }
}
