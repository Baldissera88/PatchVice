namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // PatchVice 1.2: no unintended restarts. The settings, the active hours, the proof that the user was told, the vendor
    // restart switches and the watch that stops a restart an installer starts.
    public static class RestartSafetyTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 17, 30, 0);
        const string Sid = "S-1-5-21-1-2-3-1001";

        static void With(Dictionary<string, object> smart, Dictionary<string, string> local, Action body)
        {
            Func<string, object> s0 = Policy.SmartSource, g0 = Policy.Source;
            Func<string, string> lg = SmartSettingsReader.LocalGet;
            Action<string, string> ls = SmartSettingsReader.LocalSet;
            Dictionary<string, string> loc = local ?? new Dictionary<string, string>();
            try
            {
                Policy.SmartSource = delegate (string n) { object v; return smart != null && smart.TryGetValue(n, out v) ? v : null; };
                Policy.Source = delegate (string n) { return null; };
                SmartSettingsReader.LocalGet = delegate (string n) { string v; return loc.TryGetValue(n, out v) ? v : null; };
                SmartSettingsReader.LocalSet = delegate (string n, string v) { if (v == null) loc.Remove(n); else loc[n] = v; };
                body();
            }
            finally { Policy.SmartSource = s0; Policy.Source = g0; SmartSettingsReader.LocalGet = lg; SmartSettingsReader.LocalSet = ls; }
        }

        static Dictionary<string, object> P(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        // ---------- settings ----------

        public static void TestModeFromPolicyAndTheOldSwitch()
        {
            With(null, null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(!s.Enabled && s.Mode == SmartMode.Off, "nothing set: off");
            });
            With(P("SmartUpdates", 1), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Enabled && s.Mode == SmartMode.On, "the old switch on means On");
            });
            With(P("SmartUpdates", 0), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(!s.Enabled && s.Mode == SmartMode.Off, "the old switch off means Off");
            });
            With(P("SmartMode", "ReportOnly"), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Enabled && s.Mode == SmartMode.ReportOnly && s.FromPolicy, "report only from policy");
            });
            With(P("SmartUpdates", 1, "SmartMode", "ReportOnly"), null, delegate
            {
                T.Equal(SmartMode.ReportOnly, SmartSettingsReader.Read().Mode, "report only wins over the old On");
            });
            With(P("SmartUpdates", 0, "SmartMode", "On"), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Mode == SmartMode.Off && !s.Enabled, "the old switch set to No stays No");
            });
            With(P("SmartMode", "Off"), null, delegate { T.Equal(SmartMode.Off, SmartSettingsReader.Read().Mode, "off"); });
            With(P("SmartMode", "On"), null, delegate { T.Check(SmartSettingsReader.Read().Enabled, "on"); });
            With(P("SmartMode", 1), null, delegate { T.Equal(SmartMode.ReportOnly, SmartSettingsReader.Read().Mode, "1 is report only"); });
            With(P("SmartMode", "Banana"), null, delegate { T.Equal(SmartMode.Off, SmartSettingsReader.Read().Mode, "a bad value is ignored"); });
            With(P("SmartMode", "report only"), null, delegate { T.Equal(SmartMode.ReportOnly, SmartSettingsReader.Read().Mode, "with a space"); });
        }

        public static void TestRestartSafetyDefaultsAndLimits()
        {
            With(P("SmartUpdates", 1), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(RestartEnforcement.Deadline, s.Enforcement, "deadline");
                T.Check(s.ForceOutsideActiveHoursOnly, "outside active hours");
                T.Equal(72, s.ForceAnyTimeAfterHours, "72 hours");
                T.Equal(2, s.MinNoticesBeforeForce, "2 notices");
                T.Equal(24, s.MinNoticeHoursBeforeForce, "24 hours");
                T.Equal(2, s.ActiveInputMinutes, "2 minutes");
                T.Check(s.BlockVendorRestarts, "block vendor restarts");
                T.Check(SmartConflicts.WarningsOn(Policy.SmartValue), "warn about other tools");
            });
            With(P("SmartUpdates", 1, "RestartEnforcement", "Remind", "ForceOutsideActiveHoursOnly", 0, "ForceAnyTimeAfterHours", 9999, "MinNoticesBeforeForce", 50,
                "MinNoticeHoursBeforeForce", 1000, "ActiveInputMinutes", -4, "BlockVendorRestarts", 0, "WarnUpdateSourceConflicts", 0), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(RestartEnforcement.Remind, s.Enforcement, "remind");
                T.Check(!s.ForceOutsideActiveHoursOnly, "any time of day");
                T.Equal(336, s.ForceAnyTimeAfterHours, "limit 336");
                T.Equal(10, s.MinNoticesBeforeForce, "limit 10");
                T.Equal(168, s.MinNoticeHoursBeforeForce, "limit 168");
                T.Equal(0, s.ActiveInputMinutes, "limit 0");
                T.Check(!s.BlockVendorRestarts, "off");
                T.Check(!SmartConflicts.WarningsOn(Policy.SmartValue), "no warning");
            });
            With(P("SmartUpdates", 1, "RestartEnforcement", "Maybe", "MinNoticesBeforeForce", "two"), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(RestartEnforcement.Deadline, s.Enforcement, "a bad value keeps the default");
                T.Equal(2, s.MinNoticesBeforeForce, "text is not a number");
            });
        }

        public static void TestLocalSettingsRoundTrip()
        {
            Dictionary<string, string> local = new Dictionary<string, string>();
            With(null, local, delegate
            {
                SmartSettings s = SmartSettingsReader.Defaults(Ring.Early);
                s.Enabled = true; s.Mode = SmartMode.ReportOnly;
                s.Enforcement = RestartEnforcement.Remind;
                s.ForceOutsideActiveHoursOnly = false; s.ForceAnyTimeAfterHours = 10; s.MinNoticesBeforeForce = 3; s.MinNoticeHoursBeforeForce = 5;
                s.ActiveInputMinutes = 7; s.BlockVendorRestarts = false;
                SmartSettingsReader.Write(s);
                T.Equal("ReportOnly", local["SmartMode"], "the local name of the mode");
                T.Equal("1", local["SmartEnabled"], "report only is on for the old switch");
                SmartSettings b = SmartSettingsReader.Read();
                T.Check(b.Enabled && b.Mode == SmartMode.ReportOnly && !b.FromPolicy, "mode read back");
                T.Equal(RestartEnforcement.Remind, b.Enforcement, "enforcement");
                T.Check(!b.ForceOutsideActiveHoursOnly && b.ForceAnyTimeAfterHours == 10 && b.MinNoticesBeforeForce == 3 && b.MinNoticeHoursBeforeForce == 5 && b.ActiveInputMinutes == 7 && !b.BlockVendorRestarts, "numbers");
                s.Mode = SmartMode.Off;
                SmartSettingsReader.Write(s);
                T.Check(!SmartSettingsReader.Read().Enabled, "off is off");
                s.Mode = SmartMode.On; s.Enabled = false;
                SmartSettingsReader.Write(s);
                T.Check(!SmartSettingsReader.Read().Enabled, "Enabled false wins over a mode of On");
            });
        }

        // ---------- active hours ----------

        static DateTime At(int h, int m) { return new DateTime(2026, 12, 16, h, m, 0); }

        public static void TestActiveHoursMath()
        {
            ActiveHours a = new ActiveHours { StartHour = 8, EndHour = 17 };
            T.Check(a.Contains(At(8, 0)) && a.Contains(At(12, 0)) && a.Contains(At(16, 59)), "inside 8-17");
            T.Check(!a.Contains(At(17, 0)) && !a.Contains(At(7, 59)) && !a.Contains(At(23, 0)), "outside 8-17 (the end hour is free)");
            ActiveHours night = new ActiveHours { StartHour = 22, EndHour = 6 };
            T.Check(night.Contains(At(22, 0)) && night.Contains(At(23, 59)) && night.Contains(At(0, 0)) && night.Contains(At(5, 59)), "inside 22-6, across midnight");
            T.Check(!night.Contains(At(6, 0)) && !night.Contains(At(12, 0)) && !night.Contains(At(21, 59)), "outside 22-6");
            ActiveHours all = new ActiveHours { StartHour = 0, EndHour = 0 };
            T.Check(all.Contains(At(3, 0)) && all.Contains(At(15, 0)), "equal hours mean all day: nothing is forced");
            T.Equal("8:00\u201317:00", a.Text(), "text");
            T.Equal("22:00\u20136:00", night.Text(), "text across midnight");
            ActiveHours day = new ActiveHours { StartHour = 9, EndHour = 9 };
            T.Check(day.Contains(At(9, 0)), "equal, any hour");
        }

        static Func<string, string, object> Reg(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            for (int i = 0; i < kv.Length; i += 3) d[(string)kv[i] + "|" + (string)kv[i + 1]] = kv[i + 2];
            return delegate (string key, string name) { object v; return d.TryGetValue(key + "|" + name, out v) ? v : null; };
        }

        public static void TestActiveHoursReaderPolicyBeforeUserValues()
        {
            ActiveHours h = ActiveHoursReader.Read(Reg());
            T.Check(h.StartHour == 8 && h.EndHour == 17 && h.Source == "default", "defaults are 8 to 17");
            h = ActiveHoursReader.Read(Reg(ActiveHoursReader.UserKey, "ActiveHoursStart", 7, ActiveHoursReader.UserKey, "ActiveHoursEnd", 19));
            T.Check(h.StartHour == 7 && h.EndHour == 19 && h.Source == "user", "the user's own hours");
            h = ActiveHoursReader.Read(Reg(ActiveHoursReader.UserKey, "ActiveHoursStart", 7, ActiveHoursReader.UserKey, "ActiveHoursEnd", 19,
                ActiveHoursReader.MdmKey, "ActiveHoursStart", 6, ActiveHoursReader.MdmKey, "ActiveHoursEnd", 20));
            T.Check(h.StartHour == 6 && h.EndHour == 20 && h.Source == "mdm", "the MDM policy wins over the user");
            h = ActiveHoursReader.Read(Reg(ActiveHoursReader.UserKey, "ActiveHoursStart", 7, ActiveHoursReader.UserKey, "ActiveHoursEnd", 19,
                ActiveHoursReader.MdmKey, "ActiveHoursStart", 6, ActiveHoursReader.MdmKey, "ActiveHoursEnd", 20,
                ActiveHoursReader.PolicyKey, "SetActiveHours", 1, ActiveHoursReader.PolicyKey, "ActiveHoursStart", 10, ActiveHoursReader.PolicyKey, "ActiveHoursEnd", 15));
            T.Check(h.StartHour == 10 && h.EndHour == 15 && h.Source == "policy", "the Group Policy wins over both");
            h = ActiveHoursReader.Read(Reg(ActiveHoursReader.UserKey, "ActiveHoursStart", 7, ActiveHoursReader.UserKey, "ActiveHoursEnd", 19,
                ActiveHoursReader.PolicyKey, "SetActiveHours", 0, ActiveHoursReader.PolicyKey, "ActiveHoursStart", 10, ActiveHoursReader.PolicyKey, "ActiveHoursEnd", 15));
            T.Check(h.Source == "user", "the policy values count only when SetActiveHours is 1");
            h = ActiveHoursReader.Read(Reg(ActiveHoursReader.UserKey, "ActiveHoursStart", 25, ActiveHoursReader.UserKey, "ActiveHoursEnd", 19));
            T.Check(h.Source == "default", "an hour of 25 is not valid");
            h = ActiveHoursReader.Read(Reg(ActiveHoursReader.UserKey, "ActiveHoursStart", "7", ActiveHoursReader.UserKey, "ActiveHoursEnd", 19));
            T.Check(h.Source == "default", "text is not an hour");
            h = ActiveHoursReader.Read(Reg(ActiveHoursReader.UserKey, "ActiveHoursStart", 22, ActiveHoursReader.UserKey, "ActiveHoursEnd", 6));
            T.Check(h.StartHour == 22 && h.EndHour == 6, "hours across midnight are valid");
            h = ActiveHoursReader.Read(delegate (string k, string n) { throw new InvalidOperationException("no registry"); });
            T.Check(h.Source == "default", "a registry that fails gives the defaults");
        }

        // ---------- the rules of a forced restart ----------

        static ForceInput Input(SmartSettings s)
        {
            ForceInput i = new ForceInput();
            i.Now = Now; i.Settings = s; i.UserSignedIn = true; i.PendingSince = Now.AddDays(-2); i.Deadline = Now.AddHours(-1);
            i.Hours = new ActiveHours();
            i.IdleMinutes = 30;
            return i;
        }

        static UserChoice Seen(ForceInput i, int n, int hoursAgo)
        {
            UserChoice c = new UserChoice();
            c.Sid = Sid; c.WrittenAt = Now.AddMinutes(-2); c.NoticePendingSince = i.PendingSince; c.NoticesSeen = n; c.FirstNoticeSeenAt = Now.AddHours(-hoursAgo);
            i.Choices.Add(c);
            return c;
        }

        public static void TestForceRulesInOrder()
        {
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Early);
            ForceInput i = Input(s);
            Seen(i, 2, 30);
            T.Check(SmartForce.HeldBecause(i) == null, "all rules are met");
            i.Hours = new ActiveHours { StartHour = 9, EndHour = 19 };
            T.Check(SmartForce.HeldBecause(i).Contains("active hours (9:00\u201319:00)"), "inside the active hours");
            i.Deadline = Now.AddHours(-73);
            T.Check(SmartForce.HeldBecause(i) == null, "after the any-time limit");
            i.Deadline = Now.AddHours(-72);
            T.Check(SmartForce.HeldBecause(i) != null, "exactly at the limit is not past it");
            i.UserSignedIn = false;
            T.Check(SmartForce.HeldBecause(i) == null, "nobody signed in");
        }

        public static void TestProofRules()
        {
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Early);
            ForceInput i = Input(s);
            T.Check(SmartForce.HeldBecause(i).Contains("could not tell the signed-in user"), "no choice file");
            UserChoice c = Seen(i, 2, 30);
            T.Check(SmartForce.HeldBecause(i) == null, "told twice, 30 hours ago");
            c.NoticePendingSince = null;
            T.Check(SmartForce.HeldBecause(i) != null, "a count without a pending restart");
            c.NoticePendingSince = i.PendingSince.Value.AddSeconds(1);
            T.Check(SmartForce.HeldBecause(i) == null, "a second of difference is the file's rounding");
            c.NoticePendingSince = i.PendingSince.Value.AddMinutes(1);
            T.Check(SmartForce.HeldBecause(i) != null, "a minute of difference is another restart");
            c.NoticePendingSince = i.PendingSince;
            c.FirstNoticeSeenAt = null;
            T.Check(SmartForce.HeldBecause(i) != null, "no first time");
            c.FirstNoticeSeenAt = Now.AddHours(-24);
            T.Check(SmartForce.HeldBecause(i) == null, "exactly 24 hours");
            c.FirstNoticeSeenAt = Now.AddHours(-24).AddMinutes(1);
            T.Check(SmartForce.HeldBecause(i) != null, "a minute short of 24 hours");
            s.MinNoticeHoursBeforeForce = 0;
            c.NoticesSeen = 1;
            T.Check(SmartForce.HeldBecause(i) != null, "one of two");
            s.MinNoticesBeforeForce = 1;
            T.Check(SmartForce.HeldBecause(i) == null, "only the count is asked for");
            s.MinNoticesBeforeForce = 0;
            i.Choices.Clear();
            T.Check(SmartForce.HeldBecause(i) == null, "0 and 0: no proof, no notifier needed");
            s.MinNoticesBeforeForce = 2; s.MinNoticeHoursBeforeForce = 24;
            Seen(i, 2, 30);
            i.SignedInSids = new List<string> { Sid, "S-1-5-21-1-2-3-1002" };
            T.Check(SmartForce.HeldBecause(i) != null, "a second signed-in user without a notifier");
            i.SignedInSids = new List<string> { Sid };
            T.Check(SmartForce.HeldBecause(i) == null, "only the user with the notifier is signed in");
            i.Choices[0].Sid = "S-1-5-21-9-9-9-1";
            T.Check(SmartForce.HeldBecause(i) != null, "a choice file of someone who is not signed in does not count");
        }

        public static void TestActiveInputRule()
        {
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Early);
            s.MinNoticesBeforeForce = 0; s.MinNoticeHoursBeforeForce = 0;
            ForceInput i = Input(s);
            i.IdleMinutes = 1;
            T.Check(SmartForce.HeldBecause(i).Contains("working"), "one minute idle");
            i.IdleMinutes = 2;
            T.Check(SmartForce.HeldBecause(i) == null, "two minutes idle");
            i.IdleMinutes = null;
            T.Check(SmartForce.HeldBecause(i) != null && SmartForce.HeldBecause(i).Contains("cannot tell"), "idle time not known: no quiet moment");
            i.IdleMinutes = 0; i.SessionLocked = true;
            T.Check(SmartForce.HeldBecause(i) == null, "locked");
            i.SessionLocked = false; s.ActiveInputMinutes = 0;
            T.Check(SmartForce.HeldBecause(i) == null, "the check is off");
        }

        // ---------- the planner ----------

        public static void TestPackageThatRestartsItself()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding rb = SmartTestKit.F(UpdateKind.Driver, "p", "Storage", null, Severity.Recommended);
            rb.Update.Reboot = RebootBehavior.PackageReboots;
            UpdateFinding sd = SmartTestKit.F(UpdateKind.Firmware, "q", "Thing", null, Severity.Recommended);
            sd.Update.Reboot = RebootBehavior.Shutdown;
            DateTime win = new DateTime(2026, 12, 16, 17, 0, 0);
            SmartSignals signed = SmartTestKit.Sig(win);
            SmartPlan plan = SmartTestKit.Plan(s, new SmartState(), signed, rb, sd);
            foreach (PlannedUpdate p in plan.Items)
            {
                T.Check(p.Action == SmartAction.Wait && p.Reason == WaitReason.RestartWindow, "waits while someone is signed in: " + p.Finding.Update.Id);
                T.Check(p.Text.Contains("nobody is signed in"), "the words: " + p.Text);
            }
            SmartSignals empty = SmartTestKit.Sig(win);
            empty.UserSignedIn = false;
            plan = SmartTestKit.Plan(s, new SmartState(), empty, rb, sd);
            foreach (PlannedUpdate p in plan.Items) T.Check(p.Action == SmartAction.InstallNow, "installs when nobody is signed in: " + p.Finding.Update.Id);
            s.BlockVendorRestarts = false;
            plan = SmartTestKit.Plan(s, new SmartState(), signed, rb, sd);
            // BlockVendorRestarts off only drops the switch removal and the watch: a package that restarts the PC by itself still never
            // runs while someone is signed in.
            foreach (PlannedUpdate p in plan.Items) T.Check(p.Action == SmartAction.Wait, "still waits with a user signed in: " + p.Finding.Update.Id);
        }

        // ---------- the install command ----------

        static string Fix(Vendor v, string cmd)
        {
            return VendorRestartRules.Neutralize(cmd, v, null);
        }

        public static void TestHpRestartSwitchesAreTakenOut()
        {
            T.Equal("\"%DIR%\\HpFirmwareUpdRec64.exe\" -s -b", Fix(Vendor.HP, "\"%DIR%\\HpFirmwareUpdRec64.exe\" -s -r -b"), "-r in the middle");
            T.Equal("\"%DIR%\\HPBIOSUPDREC64.exe\" -s -b", Fix(Vendor.HP, "\"%DIR%\\HPBIOSUPDREC64.exe\" -s -b -r"), "-r at the end");
            T.Equal("\"%DIR%\\HpFirmwareUpdRec64.exe\" -s -b", Fix(Vendor.HP, "\"%DIR%\\HpFirmwareUpdRec64.exe\" /r -s -b"), "/r first");
            T.Equal("\"%DIR%\\x.exe\" -s", Fix(Vendor.HP, "\"%DIR%\\x.exe\" -s -reboot"), "-reboot");
            T.Equal("\"%DIR%\\x.exe\" -s", Fix(Vendor.HP, "\"%DIR%\\x.exe\" /s /reboot".Replace("/s", "-s")), "/reboot");
            T.Equal("\"%DIR%\\x.exe\" -s", Fix(Vendor.HP, "\"%DIR%\\x.exe\" -s -ForceReboot"), "-forcereboot");
            T.Equal("\"%DIR%\\x.exe\" -s -r1 -rf /root -a-r", Fix(Vendor.HP, "\"%DIR%\\x.exe\" -s -r1 -rf /root -a-r"), "words that only start with r stay");
            T.Equal("\"%DIR%\\x.exe\" -s -p\"%PWDBIN%\"", Fix(Vendor.HP, "\"%DIR%\\x.exe\" -s -r -p\"%PWDBIN%\""), "the password argument stays");
            T.Equal("\"%DIR%\\Setup.exe\" /s /v\"/qn REBOOT=ReallySuppress\"", Fix(Vendor.HP, "\"%DIR%\\Setup.exe\" /s /v\"/qn REBOOT=Force\""), "REBOOT=Force");
            T.Equal("\"%DIR%\\Setup.exe\" /s", Fix(Vendor.HP, "\"%DIR%\\Setup.exe\" /s"), "nothing to change");
            T.Equal("cmd.exe /c \"x.bat\"", Fix(Vendor.HP, "cmd.exe /c \"x.bat\""), "a command with a quote at the end");
            T.Equal(null, Fix(Vendor.HP, null), "null stays null");
            T.Equal("", Fix(Vendor.HP, ""), "empty stays empty");
            List<string> changes = new List<string>();
            VendorRestartRules.Neutralize("\"%DIR%\\HpFirmwareUpdRec64.exe\" -s -r -b", Vendor.HP, changes);
            T.Check(changes.Count == 1 && changes[0].Contains("-r"), "the change is told for the log");
        }

        public static void TestDellRestartSwitchesAreTakenOut()
        {
            T.Equal("\"%FILE%\" /s /l=\"%LOG%\"", Fix(Vendor.Dell, "\"%FILE%\" /s /l=\"%LOG%\""), "the catalog command has none");
            T.Equal("%FILE% /s /l=\"%LOG%\"", Fix(Vendor.Dell, "%FILE% /s /r /l=\"%LOG%\""), "/r");
            T.Equal("%FILE% /s /l=\"%LOG%\"", Fix(Vendor.Dell, "%FILE% /s /reboot /l=\"%LOG%\""), "/reboot");
            T.Equal("%FILE% /s /l=\"%LOG%\" /p=%PASSWORD%", Fix(Vendor.Dell, "%FILE% /s /r /l=\"%LOG%\" /p=%PASSWORD%"), "the password stays");
            T.Equal("%FILE% /s /l=\"C:\\r\\x.log\"", Fix(Vendor.Dell, "%FILE% /s /l=\"C:\\r\\x.log\""), "a folder named r is not a switch");
            // Lenovo: -r and /r are not touched (they mean something else there).
            T.Equal("\"%DIR%\\x.exe\" /r", Fix(Vendor.Lenovo, "\"%DIR%\\x.exe\" /r"), "Lenovo /r stays");
        }

        public static void TestMsiAndInnoCommands()
        {
            T.Equal("msiexec /i \"%DIR%\\x.msi\" /qn /norestart REBOOT=ReallySuppress", Fix(Vendor.Lenovo, "msiexec /i \"%DIR%\\x.msi\" /qn"), "msiexec gets both");
            T.Equal("msiexec /i \"%DIR%\\x.msi\" /qn /norestart REBOOT=ReallySuppress", Fix(Vendor.Dell, "msiexec /i \"%DIR%\\x.msi\" /qn /norestart REBOOT=ReallySuppress"), "msiexec that has both");
            T.Equal("msiexec.exe /i \"%DIR%\\x.msi\" /qn /norestart REBOOT=ReallySuppress", Fix(Vendor.Lenovo, "msiexec.exe /i \"%DIR%\\x.msi\" /qn /forcerestart REBOOT=Force").Replace("REBOOT=ReallySuppress /norestart", "/norestart REBOOT=ReallySuppress"), "forcerestart and REBOOT=Force");
            T.Equal("\"C:\\Windows\\System32\\msiexec.exe\" /i \"%DIR%\\x.msi\" /qn /norestart REBOOT=ReallySuppress", Fix(Vendor.Lenovo, "\"C:\\Windows\\System32\\msiexec.exe\" /i \"%DIR%\\x.msi\" /qn /promptrestart"), "a full path, promptrestart");
            T.Equal("\"%DIR%\\setup.exe\" /VERYSILENT /NORESTART", Fix(Vendor.Lenovo, "\"%DIR%\\setup.exe\" /VERYSILENT"), "Inno VERYSILENT");
            T.Equal("\"%DIR%\\setup.exe\" /SILENT /SP- /NORESTART", Fix(Vendor.Lenovo, "\"%DIR%\\setup.exe\" /SILENT /SP-"), "Inno SILENT");
            T.Equal("\"%DIR%\\setup.exe\" /VERYSILENT /norestart", Fix(Vendor.Lenovo, "\"%DIR%\\setup.exe\" /VERYSILENT /norestart"), "Inno that has it");
            T.Equal("\"%DIR%\\setup.exe\" /s", Fix(Vendor.Lenovo, "\"%DIR%\\setup.exe\" /s"), "InstallShield /s is left alone (not clearly an MSI wrapper)");
            T.Equal("\"%DIR%\\setup.exe\" /s /v\"/qn\"", Fix(Vendor.Lenovo, "\"%DIR%\\setup.exe\" /s /v\"/qn\""), "InstallShield with /v is left alone");
            T.Equal("pnputil /add-driver \"%DIR%\\x.inf\" /install", Fix(Vendor.Lenovo, "pnputil /add-driver \"%DIR%\\x.inf\" /install"), "pnputil is left alone");
        }

        public static void TestHpPrepareInstallTakesOutTheRestart()
        {
            string cva = "[General]\r\nVersion=01.10.00\r\n[Install Execution]\r\nSilentInstall={0}\r\n";
            CatalogUpdate u = new CatalogUpdate { Vendor = Vendor.HP, Kind = UpdateKind.Bios, Id = "sp1" };
            T.Check(HpCatalog.PrepareInstall(u, string.Format(cva, "HpFirmwareUpdRec64.exe -s -r -b")), "prepared");
            T.Equal("\"%DIR%\\HpFirmwareUpdRec64.exe\" -s -b", u.InstallCommand, "-r is gone, -b stays");
            T.Equal("HpFirmwareUpdRec64.exe -s -r -b", u.Extra["SilentInstall"], "the vendor line is kept as written");
            T.Check(u.Extra["RestartSwitchRemoved"].Contains("-r"), "and the change is noted");
            u = new CatalogUpdate { Vendor = Vendor.HP, Kind = UpdateKind.Driver, Id = "sp2" };
            HpCatalog.PrepareInstall(u, string.Format(cva, "Setup.exe /s /reboot"));
            T.Equal("\"%DIR%\\Setup.exe\" /s", u.InstallCommand, "/reboot");
            u = new CatalogUpdate { Vendor = Vendor.HP, Kind = UpdateKind.Driver, Id = "sp4" };
            HpCatalog.PrepareInstall(u, string.Format(cva, "Setup.exe /s"));
            T.Check(!u.Extra.ContainsKey("RestartSwitchRemoved"), "no note when nothing changed");
        }

        // ---------- the watch ----------

        sealed class FakeShutdown : IShutdownProbe, IShutdownAbort
        {
            public bool Pending;
            public int Aborts;
            public bool AbortWorks = true;
            public bool ShutdownPending() { return Pending; }
            public bool Abort() { Aborts++; if (AbortWorks) Pending = false; return AbortWorks; }
        }

        public static void TestWatchStopsARestartOnlyDuringTheInstall()
        {
            FakeShutdown f = new FakeShutdown();
            List<string> stopped = new List<string>();
            RestartWatch w = new RestartWatch(f, f, null, delegate (string p) { stopped.Add(p); });
            f.Pending = true;
            T.Check(!w.Poll(), "before the install: not touched");
            T.Equal(0, f.Aborts, "no abort before");
            w.Begin("BIOS 1.2");
            f.Pending = false;
            T.Check(!w.Poll(), "nothing pending");
            f.Pending = true;
            T.Check(w.Poll(), "a restart started by the installer is stopped");
            T.Equal(1, f.Aborts, "one abort");
            T.Equal("BIOS 1.2", stopped[0], "it says which package");
            T.Equal(1, w.Stopped, "counted");
            f.Pending = true;
            T.Check(w.Poll(), "a second one is stopped too");
            T.Equal(2, w.End(), "two in all");
            f.Pending = true;
            T.Check(!w.Poll(), "after the install: not touched");
            T.Equal(2, f.Aborts, "no abort after");
        }

        public static void TestWatchLeavesAnEarlierOrAskedForRestartAlone()
        {
            FakeShutdown f = new FakeShutdown();
            f.Pending = true;
            RestartWatch w = new RestartWatch(f, f, null, null);
            w.Begin("x");
            T.Check(!w.Poll(), "a restart that was on its way before the install is not the installer's");
            T.Equal(0, f.Aborts, "not aborted");
            f.Pending = false;
            w.Poll();
            f.Pending = true;
            T.Check(w.Poll(), "a new one after it ended is");
            w.End();

            f = new FakeShutdown();
            bool asked = true;
            w = new RestartWatch(f, f, delegate { return asked; }, null);
            w.Begin("x");
            f.Pending = true;
            T.Check(!w.Poll(), "the user asked for this restart");
            T.Equal(0, f.Aborts, "so it is not aborted");
            asked = false;
            T.Check(w.Poll(), "when nobody asked, it is");

            f = new FakeShutdown();
            f.AbortWorks = false;
            List<string> stopped = new List<string>();
            w = new RestartWatch(f, f, null, delegate (string p) { stopped.Add(p); });
            w.Begin("y");
            f.Pending = true;
            T.Check(!w.Poll() && stopped.Count == 0 && w.Stopped == 0, "an abort that failed is not counted");

            RestartWatch broken = new RestartWatch(new ThrowingProbe(), f, null, null);
            broken.Begin("z");
            T.Check(!broken.Poll(), "a probe that throws does nothing");
        }

        sealed class ThrowingProbe : IShutdownProbe
        {
            public bool ShutdownPending() { throw new InvalidOperationException("no"); }
        }

        // ---------- the installer ----------

        sealed class Rig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public FakeFetcher Fetcher = new FakeFetcher();
            public FakeRunner Runner = new FakeRunner();
            public FakeEnv Env = new FakeEnv();
            public History History;
            public Installer Installer;
            public InstallOptions Options = new InstallOptions();

            public Rig()
            {
                History = new History(Path.Combine(Dir, "History.jsonl"));
                Installer = new Installer(new Downloader(Fetcher, Path.Combine(Dir, "dl")), Runner, Env, History);
                Options.LogFolder = Path.Combine(Dir, "logs");
            }

            public List<InstallOutcome> Run(params UpdateFinding[] items)
            {
                return Installer.Run(new List<UpdateFinding>(items), Options, null, CancellationToken.None);
            }

            public void Dispose() { TestKit.Delete(Dir); }
        }

        public static void TestInstallerTakesRestartSwitchesOutOfTheCommand()
        {
            using (Rig r = new Rig())
            {
                r.Options.BlockVendorRestarts = true;
                UpdateFinding f = TestKit.Update(r.Fetcher, "H", UpdateKind.Driver, "x");
                f.Update.Vendor = Vendor.HP;
                f.Update.InstallCommand = "\"%DIR%\\Setup.exe\" -s -r";
                r.Run(f);
                T.Equal(1, r.Runner.Calls.Count, "one run");
                T.Check(r.Runner.Calls[0].Args.Trim() == "-s", "-r was not passed: " + r.Runner.Calls[0].Args);
            }
            using (Rig r = new Rig())
            {
                UpdateFinding f = TestKit.Update(r.Fetcher, "H", UpdateKind.Driver, "x");
                f.Update.Vendor = Vendor.HP;
                f.Update.InstallCommand = "\"%DIR%\\Setup.exe\" -s -r";
                r.Run(f);
                T.Check(r.Runner.Calls[0].Args.Contains("-r"), "without the option the command is as the catalog gave it");
            }
            using (Rig r = new Rig())
            {
                r.Options.BlockVendorRestarts = true;
                UpdateFinding f = TestKit.Update(r.Fetcher, "M", UpdateKind.Software, "x");
                f.Update.Vendor = Vendor.Lenovo;
                f.Update.InstallCommand = "msiexec /i \"%FILE%\" /qn";
                r.Run(f);
                T.Check(r.Runner.Calls[0].Args.Contains("/norestart") && r.Runner.Calls[0].Args.Contains("REBOOT=ReallySuppress"), "msiexec: " + r.Runner.Calls[0].Args);
            }
        }

        public static void TestInstallerRunsAPackageThatRestartsOnlyWhenAllowed()
        {
            using (Rig r = new Rig())
            {
                r.Options.NoReboot = true;
                UpdateFinding p = TestKit.Update(r.Fetcher, "PR", UpdateKind.Driver, "x");
                p.Update.Reboot = RebootBehavior.PackageReboots;
                T.Equal(InstallResult.Skipped, r.Run(p)[0].Result, "skipped by default");
                T.Equal(0, r.Runner.Calls.Count, "and not run");
            }
            using (Rig r = new Rig())
            {
                r.Options.NoReboot = true;
                r.Options.AllowPackageReboot = true;
                UpdateFinding p = TestKit.Update(r.Fetcher, "PR", UpdateKind.Driver, "x");
                p.Update.Reboot = RebootBehavior.Shutdown;
                T.Equal(InstallResult.Success, r.Run(p)[0].Result, "run when nobody is signed in");
            }
        }

        public static void TestInstallerWatchStopsARestartAndWritesTheHistory()
        {
            using (Rig r = new Rig())
            {
                FakeShutdown f = new FakeShutdown();
                RestartWatch watch = null;
                r.Options.BlockVendorRestarts = true;
                r.Options.Watch = delegate (Action<string> stopped)
                {
                    watch = new RestartWatch(f, f, null, stopped);
                    watch.GraceSeconds = 2;
                    watch.Sleep = delegate (int s) { watch.Poll(); };
                    return watch;
                };
                // The installer asks Windows to restart while it runs.
                r.Runner.Exit = delegate (string exe, string args) { f.Pending = true; return 0; };
                UpdateFinding u = TestKit.Update(r.Fetcher, "FW", UpdateKind.Driver, "x");
                List<InstallOutcome> o = r.Run(u);
                T.Equal(InstallResult.Success, o[0].Result, "the install worked");
                T.Check(f.Aborts >= 1 && !f.Pending, "the restart was aborted");
                bool entry = false;
                foreach (HistoryEntry e in r.History.Read(50))
                    if (e.Id == VendorRestartRules.HistoryId && e.Title.StartsWith("Stopped a restart started by", StringComparison.Ordinal) && e.Title.Contains("Update FW")) entry = true;
                T.Check(entry, "the history says which package");
                f.Pending = true;
                T.Check(!watch.Poll(), "the watch is off after the install");
            }
            using (Rig r = new Rig())
            {
                // Without the option no watch is made.
                bool made = false;
                r.Options.Watch = delegate (Action<string> stopped) { made = true; return null; };
                r.Run(TestKit.Update(r.Fetcher, "X", UpdateKind.Driver, "x"));
                T.Check(!made, "no watch without BlockVendorRestarts");
            }
        }

        // ---------- the policy files ----------

        static string Root()
        {
            string here = Path.GetDirectoryName(typeof(RestartSafetyTests).Assembly.Location);
            string[] roots = { ".", "..", here, Path.Combine(here, "..") };
            foreach (string d in roots)
                if (File.Exists(Path.Combine(d, "policy" + Path.DirectorySeparatorChar + "PatchVice.admx"))) return d;
            return null;
        }

        public static void TestRestartPoliciesAreInTheAdmx()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            System.Xml.XmlDocument admx = new System.Xml.XmlDocument();
            admx.Load(Path.Combine(root, "policy" + Path.DirectorySeparatorChar + "PatchVice.admx"));
            System.Xml.XmlDocument adml = new System.Xml.XmlDocument();
            adml.Load(Path.Combine(root, "policy" + Path.DirectorySeparatorChar + "en-US" + Path.DirectorySeparatorChar + "PatchVice.adml"));
            System.Xml.XmlNamespaceManager na = new System.Xml.XmlNamespaceManager(admx.NameTable);
            na.AddNamespace("p", "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions");
            System.Xml.XmlNamespaceManager nl = new System.Xml.XmlNamespaceManager(adml.NameTable);
            nl.AddNamespace("p", "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions");
            string[] names = { "SmartMode", "RestartEnforcement", "ForceOutsideActiveHoursOnly", "ForceAnyTimeAfterHours", "MinNoticesBeforeForce", "MinNoticeHoursBeforeForce",
                "ActiveInputMinutes", "BlockVendorRestarts", "WarnUpdateSourceConflicts" };
            foreach (string n in names)
            {
                System.Xml.XmlNode p = admx.SelectSingleNode("//p:policy[@name='" + n + "']", na);
                T.Check(p != null, "policy " + n);
                if (p == null) continue;
                T.Equal("Software\\Policies\\PatchVice\\Smart", p.Attributes["key"].Value, "key of " + n);
                T.Equal("PatchViceSmart", p.SelectSingleNode("p:parentCategory", na).Attributes["ref"].Value, "category of " + n);
                T.Check(SmartSettingsReader.SmartNames.Length > 0 && Array.IndexOf(SmartSettingsReader.SmartNames, n) >= 0, "the settings reader knows " + n);
                string id = p.Attributes["explainText"].Value.Substring("$(string.".Length).TrimEnd(')');
                System.Xml.XmlNode help = adml.SelectSingleNode("//p:string[@id='" + id + "']", nl);
                T.Check(help != null && help.InnerText.Length > 150, "explain text of " + n);
                T.Check(help.InnerText.Contains("default") || help.InnerText.Contains("not configure"), "the explain text of " + n + " names the default");
            }
            System.Xml.XmlNode mode = admx.SelectSingleNode("//p:policy[@name='SmartMode']", na);
            T.Equal(3, mode.SelectNodes(".//p:enum/p:item", na).Count, "Off, Report only, On");
            T.Equal("ReportOnly", mode.SelectNodes(".//p:enum/p:item/p:value/p:string", na)[1].InnerText, "the value of Report only");
            T.Equal(2, admx.SelectNodes("//p:policy[@name='RestartEnforcement']//p:enum/p:item", na).Count, "Deadline and Remind");
            T.Equal("336", admx.SelectSingleNode("//p:policy[@name='ForceAnyTimeAfterHours']//p:decimal", na).Attributes["maxValue"].Value, "any time max");
            T.Equal("10", admx.SelectSingleNode("//p:policy[@name='MinNoticesBeforeForce']//p:decimal", na).Attributes["maxValue"].Value, "notices max");
            T.Equal("168", admx.SelectSingleNode("//p:policy[@name='MinNoticeHoursBeforeForce']//p:decimal", na).Attributes["maxValue"].Value, "hours max");
            T.Equal("0", admx.SelectSingleNode("//p:policy[@name='ActiveInputMinutes']//p:decimal", na).Attributes["minValue"].Value, "typing min");
        }

        public static void TestRingFilesCarryTheRestartSettings()
        {
            string reg = SmartRings.RegFile(Ring.Pilot);
            T.Check(reg.Contains("\"SmartMode\"=\"On\""), "the pilot ring is On");
            T.Check(reg.Contains("; \"SmartMode\"=\"ReportOnly\""), "and has a commented report only example");
            T.Check(reg.Contains("\"RestartEnforcement\"=\"Deadline\"") && reg.Contains("; \"RestartEnforcement\"=\"Remind\""), "enforcement");
            T.Check(reg.Contains("\"MinNoticesBeforeForce\"=dword:00000002") && reg.Contains("\"ForceAnyTimeAfterHours\"=dword:00000048"), "numbers");
            T.Check(reg.Contains("\"BlockVendorRestarts\"=dword:00000001") && reg.Contains("\"WarnUpdateSourceConflicts\"=dword:00000001"), "switches");
            string csv = SmartRings.Csv(",");
            T.Check(csv.Contains("SmartMode") && csv.Contains("MinNoticeHoursBeforeForce") && csv.Contains("BlockVendorRestarts"), "the table");
        }
    
        // ---------- review 1.2 ----------

        static SessionRow Row(int id, int state, string user, string sid)
        {
            SessionRow r = new SessionRow();
            r.Id = id; r.State = state; r.User = user; r.Sid = sid;
            return r;
        }

        public static void TestSignedInUsersByName()
        {
            string dsid = "S-1-5-21-9-8-7-1001";
            List<string> asked = new List<string>();
            Func<string, string> ok = delegate (string n) { asked.Add(n); return n == "AzureAD\\pilotuser" ? dsid : null; };
            SessionRow r = Row(2, 0, "pilotuser", null);
            r.Domain = "AzureAD";
            List<SessionRow> rows = new List<SessionRow>();
            rows.Add(r);
            List<string> l = SmartSignalRules.SignedInUsers(rows, ok);
            T.Check(l.Count == 1 && l[0] == dsid, "no token (elevated console, not SYSTEM): the user is found by name and domain");
            T.Check(asked.Count == 1 && asked[0] == "AzureAD\\pilotuser", "domain\\user is asked first");
            l = SmartSignalRules.SignedInUsers(rows, delegate { return null; });
            T.Check(l.Count == 1 && l[0] == SmartSignalRules.UnknownUser, "a name that cannot be translated stays unknown (fail-safe)");
            l = SmartSignalRules.SignedInUsers(rows, delegate { throw new InvalidOperationException(); });
            T.Check(l.Count == 1 && l[0] == SmartSignalRules.UnknownUser, "a translation that throws stays unknown");
            l = SmartSignalRules.SignedInUsers(rows, delegate { return "nonsense"; });
            T.Check(l.Count == 1 && l[0] == SmartSignalRules.UnknownUser, "an answer that is no SID stays unknown");
            SessionRow plain = Row(3, 0, "bob", null);
            asked.Clear();
            l = SmartSignalRules.SignedInUsers(new List<SessionRow> { plain }, delegate (string n) { asked.Add(n); return n == "bob" ? dsid : null; });
            T.Check(l.Count == 1 && l[0] == dsid && asked.Count == 1, "without a domain the user name alone is tried");
            r.Sid = Sid;
            asked.Clear();
            l = SmartSignalRules.SignedInUsers(rows, ok);
            T.Check(l.Count == 1 && l[0] == Sid && asked.Count == 0, "a SID from the token is used as is, nothing is translated");
            l = SmartSignalRules.SignedInUsers(rows, null);
            T.Check(l.Count == 1 && l[0] == Sid, "no translator: the SID of the token");
        }

        public static void TestSignedInUsersFailSafe()
        {
            List<string> l = SmartSignalRules.SignedInUsers(null);
            T.Check(l.Count == 1 && l[0] == SmartSignalRules.UnknownUser, "Windows could not list the sessions: someone may be signed in");
            List<SessionRow> rows = new List<SessionRow>();
            rows.Add(Row(0, 4, "", null));
            rows.Add(Row(65536, SessionRow.Listen, "", null));
            rows.Add(Row(1, 1, "", null));
            T.Equal(0, SmartSignalRules.SignedInUsers(rows).Count, "services, listeners and the logon screen are nobody");
            rows.Add(Row(2, 0, "anna", Sid));
            rows.Add(Row(3, 4, "bob", "S-1-5-21-1-2-3-1002"));
            l = SmartSignalRules.SignedInUsers(rows);
            T.Check(l.Count == 2 && l.Contains(Sid) && l.Contains("S-1-5-21-1-2-3-1002"), "active and disconnected (switched away, RDP) users count");
            rows.Add(Row(4, 4, "AzureAD\\carl", null));
            l = SmartSignalRules.SignedInUsers(rows);
            T.Check(l.Contains(SmartSignalRules.UnknownUser) && l.Count == 3, "a user whose SID cannot be found still counts");
            rows.Clear();
            rows.Add(Row(5, 7, "dave", "not a sid"));
            l = SmartSignalRules.SignedInUsers(rows);
            T.Check(l.Count == 1 && l[0] == SmartSignalRules.UnknownUser, "a session in another state with a user counts, a bad SID is unknown");

            SmartSignals sig = new SmartSignals();
            SmartSignalRules.ApplyUsers(sig, SmartSignalRules.SignedInUsers(null), new Dictionary<string, UserChoice>(), false, Now);
            T.Check(sig.UserSignedIn && !sig.IdleMinutes.HasValue && sig.UserBusy == null, "unknown counts as signed in, nothing known about them");

            SmartSettings s = SmartSettingsReader.Defaults(Ring.Early);
            ForceInput i = Input(s);
            i.SignedInSids = new List<string> { SmartSignalRules.UnknownUser };
            T.Check(SmartForce.HeldBecause(i) != null, "a user that cannot be told holds the forced restart");
        }

        public static void TestPostponeFileStore()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-postpone-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = Path.Combine(dir, "postpone.json");
                SmartPostponeFile f = new SmartPostponeFile(path);
                DateTime since = new DateTime(2026, 12, 14, 17, 5, 0);
                T.Check(!f.Used(since).HasValue, "no file: not postponed");
                f.Use(since, Now.AddMinutes(50));
                T.Equal(Now.AddMinutes(50), f.Used(since), "read back");
                T.Check(!f.Used(since.AddDays(1)).HasValue, "another pending restart has its own postpone");
                File.WriteAllText(path, "{not json");
                DateTime? bad = f.Used(since);
                T.Check(bad.HasValue && bad.Value <= Now, "a broken file counts as used, never as a new postpone");
                File.WriteAllText(path, new string('x', 5000));
                T.Check(f.Used(since).HasValue, "a large file counts as used");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestBadSmartModeOnlyReports()
        {
            With(P("SmartUpdates", 1, "SmartMode", "Onn"), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(SmartMode.ReportOnly, s.Mode, "a mode that cannot be read is not taken for On");
                T.Check(s.Enabled, "still runs (reports)");
            });
            With(P("SmartUpdates", 1, "SmartMode", "  "), null, delegate
            {
                T.Equal(SmartMode.On, SmartSettingsReader.Read().Mode, "an empty mode: the 1.1 switch decides");
            });
            With(P("SmartUpdates", 1), null, delegate
            {
                T.Equal(SmartMode.On, SmartSettingsReader.Read().Mode, "1.1 policy SmartUpdates = 1 still means On");
            });
            With(P("SmartUpdates", 0), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Mode == SmartMode.Off && !s.Enabled, "1.1 policy SmartUpdates = 0 still means Off");
            });
            With(P("SmartUpdates", 0, "SmartMode", "garbage"), null, delegate
            {
                T.Equal(SmartMode.Off, SmartSettingsReader.Read().Mode, "off stays off");
            });
            With(P("SmartMode", "ReportOnly"), null, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Mode == SmartMode.ReportOnly && s.Enabled, "SmartMode alone");
            });
        }

        public static void TestQuotedRebootPropertyIsSuppressed()
        {
            string m = Fix(Vendor.Lenovo, "msiexec /i \"%FILE%\" /qn REBOOT=\"Force\"");
            T.Check(m.Contains("REBOOT=ReallySuppress") && !m.Contains("Force"), "quoted REBOOT value: " + m);
            T.Equal(1, System.Text.RegularExpressions.Regex.Matches(m, "REBOOT=").Count, "one REBOOT property: " + m);
            m = Fix(Vendor.Lenovo, "msiexec /i \"%FILE%\" /qn REBOOTPROMPT=S MYREBOOT=1");
            T.Check(m.Contains("REBOOTPROMPT=S") && m.Contains("MYREBOOT=1") && m.Contains(" REBOOT=ReallySuppress"), "other properties are left alone: " + m);
            m = Fix(Vendor.Lenovo, "msiexec /i \"%FILE%\" /qn REBOOT=");
            T.Check(m.Contains("REBOOT=ReallySuppress"), "an empty REBOOT: " + m);
        }

        public static void TestInstallerAsksAgainBeforeASelfRestartingPackage()
        {
            using (Rig r = new Rig())
            {
                r.Options.NoReboot = true;
                r.Options.AllowPackageReboot = true;
                r.Options.PackageRebootOk = delegate { return false; };
                UpdateFinding p = TestKit.Update(r.Fetcher, "PR", UpdateKind.Driver, "x");
                p.Update.Reboot = RebootBehavior.PackageReboots;
                InstallOutcome o = r.Run(p)[0];
                T.Equal(InstallResult.Skipped, o.Result, "someone signed in during the run");
                T.Equal(0, r.Runner.Calls.Count, "not run");
            }
            using (Rig r = new Rig())
            {
                r.Options.NoReboot = true;
                r.Options.AllowPackageReboot = true;
                r.Options.PackageRebootOk = delegate { throw new InvalidOperationException("WTS"); };
                UpdateFinding p = TestKit.Update(r.Fetcher, "PR", UpdateKind.Driver, "x");
                p.Update.Reboot = RebootBehavior.Shutdown;
                T.Equal(InstallResult.Skipped, r.Run(p)[0].Result, "an error counts as someone signed in");
            }
            using (Rig r = new Rig())
            {
                r.Options.NoReboot = true;
                r.Options.AllowPackageReboot = true;
                r.Options.PackageRebootOk = delegate { return true; };
                UpdateFinding p = TestKit.Update(r.Fetcher, "PR", UpdateKind.Driver, "x");
                p.Update.Reboot = RebootBehavior.PackageReboots;
                T.Equal(InstallResult.Success, r.Run(p)[0].Result, "still nobody: it runs");
            }
        }

        public static void TestTheUsersOwnRestartInTheAppIsNotStopped()
        {
            PcService.NoteUserRestart(DateTime.MinValue.AddTicks(1));
            DateTime t = new DateTime(2026, 12, 16, 12, 0, 0);
            T.Check(!PcService.UserRestartAsked(t), "no restart asked");
            PcService.NoteUserRestart(t);
            T.Check(PcService.UserRestartAsked(t.AddSeconds(20)), "asked 20 seconds ago");
            T.Check(!PcService.UserRestartAsked(t.AddMinutes(3)), "too long ago");
            T.Check(!PcService.UserRestartAsked(t.AddMinutes(-1)), "not from the future");
            FakeShutdown f = new FakeShutdown();
            DateTime now = t.AddSeconds(10);
            RestartWatch w = new RestartWatch(f, f, delegate { return PcService.UserRestartAsked(now); }, null);
            w.Begin("x");
            f.Pending = true;
            T.Check(!w.Poll() && f.Aborts == 0, "the watch leaves the user's restart alone");
            now = t.AddMinutes(5);
            T.Check(w.Poll() && f.Aborts == 1, "an installer's restart later is stopped");
            w.End();
            PcService.NoteUserRestart(DateTime.MinValue.AddTicks(1));
        }

        public static void TestPv1CarriesTheMode()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Early"; s.On = true; s.Mode = "reportonly"; s.Summary = "x";
            string line = Pv1.Line(s);
            T.Check(line.Contains("|on=1|mode=ReportOnly|waiting="), "mode after on: " + line);
            Pv1Status p = Pv1.Parse(line);
            T.Equal("ReportOnly", p.Mode, "parsed");
            SmartDevice d = new SmartDevice(); d.Status = p;
            T.Check(SmartFleet.IsReportOnly(d) && SmartFleet.RingText(d) == "Early (report only)", "ring text: " + SmartFleet.RingText(d));
            T.Equal(1, SmartFleet.Summarize(new List<SmartDevice> { d }, Now).ReportOnly, "counted");
            T.Check(SmartFleet.Matches(d, 7, 0, "", Now), "the Report only filter");
            T.Check(SmartFleet.Csv(new List<SmartDevice> { d }, ",", Now).Contains(",Report only,"), "the CSV column");
            T.Check(Pv1.Parse("PV1|ring=Early|on=1|mode=Evil").Mode == null, "a bad mode is dropped");
            s.Mode = null;
            T.Check(!Pv1.Line(s).Contains("mode="), "no mode (older agent): no key");
            T.Check(Pv1.Parse("PV1|ring=Early|on=0|mode=Off") != null && SmartFleet.RingText(new SmartDevice { Status = Pv1.Parse("PV1|ring=Early|on=1|mode=Off") }) == "Early (off)", "mode Off");
            string script = SmartRollout.StatusScript();
            T.Check(script.Contains("Get-Text $key 'Mode' 12") && script.Contains("'|mode=' + $mode"), "the script writes mode=");
            T.Check(script.IndexOf("'|on='", StringComparison.Ordinal) < script.IndexOf("'|mode='", StringComparison.Ordinal) &&
                script.IndexOf("'|mode='", StringComparison.Ordinal) < script.IndexOf("'|waiting='", StringComparison.Ordinal), "in the order of the mirror");
            SmartStatus st = new SmartStatus(); st.Mode = SmartMode.ReportOnly; st.Enabled = true;
            T.Equal("ReportOnly", SmartStatusWriter.Values(st, new SmartState(), Now, RestartSchedule.Weekly)["Mode"], "the registry value Mode");
            bool listed = false;
            foreach (SmartValue v in SmartRollout.Values) if (v.Name == "Mode" && v.Pv1 == "mode") listed = true;
            T.Check(listed, "Mode is a status value (hardware inventory)");
        }

        public static void TestAPackageAllowedToRestartIsNotWatched()
        {
            using (Rig r = new Rig())
            {
                bool made = false;
                r.Options.NoReboot = true;
                r.Options.AllowPackageReboot = true;
                r.Options.BlockVendorRestarts = true;
                r.Options.Watch = delegate (Action<string> stopped) { made = true; return null; };
                UpdateFinding p = TestKit.Update(r.Fetcher, "PR", UpdateKind.Driver, "x");
                p.Update.Reboot = RebootBehavior.PackageReboots;
                r.Run(p);
                T.Check(!made, "its own restart is the plan, not stopped");
                UpdateFinding n = TestKit.Update(r.Fetcher, "N", UpdateKind.Driver, "x");
                r.Run(n);
                T.Check(made, "an ordinary package is watched");
            }
        }
}
}
