namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;
    using Microsoft.Win32;

    // Reads SmartSettings from policy (HKLM\SOFTWARE\Policies\PatchVice\Smart) or, when no Smart policy is set, from the local
    // settings (keys SmartEnabled, SmartRing, ...). Every number is clamped and every bad value is ignored (the default stays).
    // The global policies DisableBiosUpdates and AllowedKinds still win.
    public static class SmartSettingsReader
    {
        public static readonly string[] SmartNames =
        {
            "SmartUpdates", "Ring", "WaitDriverDays", "WaitFirmwareDays", "WaitBiosDays", "WaitSoftwareDays", "CriticalSkipsWait", "Hold",
            "Kinds", "IncludeOptional", "RestartDay", "RestartWindowStart", "RestartEveryDays", "RestartDeadlineHours", "DeadlineGraceHours",
            "TonightTime", "RestartSchedule", "MonthlyWeek", "MinBatteryPercent", "MeteredMaxMB", "IdleMinutes", "HealthCheck", "AllowBios",
            "SmartMode", "RestartEnforcement", "ForceOutsideActiveHoursOnly", "ForceAnyTimeAfterHours", "MinNoticesBeforeForce", "MinNoticeHoursBeforeForce",
            "ActiveInputMinutes", "BlockVendorRestarts", "WarnUpdateSourceConflicts"
        };

        // Where the local settings are read and written. Tests replace them. They are machine wide (HKLM, 64-bit view): the agent runs
        // as SYSTEM and the notices as each user, so the settings of the administrator's own HKCU would reach neither.
        public const string LocalKey = @"SOFTWARE\PatchVice\SmartSettings";
        public static Func<string, string> LocalGet = MachineGet;
        public static Action<string, string> LocalSet = MachineSet;

        static string MachineGet(string name)
        {
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hklm.OpenSubKey(LocalKey))
                {
                    if (k == null) return null;
                    object v = k.GetValue(name);
                    return v == null ? null : v.ToString();
                }
            }
            catch (Exception) { return null; }
        }

        // Needs administrator rights; throws when the value could not be written.
        static void MachineSet(string name, string value)
        {
            if (Settings.ReadOnly) return;
            using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
            {
                if (value == null)
                {
                    using (RegistryKey k = hklm.OpenSubKey(LocalKey, true))
                        if (k != null) k.DeleteValue(name, false);
                    return;
                }
                using (RegistryKey k = hklm.CreateSubKey(LocalKey))
                {
                    if (k == null) throw new InvalidOperationException("HKLM\\" + LocalKey + " could not be opened.");
                    k.SetValue(name, value, RegistryValueKind.String);
                }
            }
        }

        static string writeError;
        static SmartSettingsOrigin written;

        const int MaxHolds = 500;
        const int MaxHoldLength = 200;

        // The local setting name of a policy name.
        public static string LocalName(string policyName)
        {
            if (policyName == "SmartMode") return "SmartMode";
            return policyName == "SmartUpdates" ? "SmartEnabled" : "Smart" + policyName;
        }

        public static bool AnyPolicy()
        {
            foreach (string n in SmartNames)
                if (Policy.SmartValue(n) != null) return true;
            return false;
        }

        // 1.5 (B2): the copy of the central settings on this PC. It never asks the network; the agent fetches the file itself and
        // passes it to Read. Tests replace these.
        public static Func<CentralSettingsResult> CentralSource = CachedCentral;
        public static Func<string> DeviceName = delegate { return Environment.MachineName; };

        static CentralSettingsResult CachedCentral()
        {
            string feed = Policy.SettingsFeed;
            return feed == null ? null : CentralSettingsClient.ForThisPc(null).CachedQuick(feed, Policy.SettingsFeedMaxAgeDays); // 1.5 review
        }

        public static SmartSettings Read()
        {
            return Read(null);
        }

        // 1.5 (B2): the order is defaults, local, central, policy. With any Smart policy set, the values come from policy and the
        // defaults only, as before 1.5: local and central settings are then both ignored. Without one, each value the central
        // settings give wins over the local one, and the local settings give the rest. central null: the copy on this PC.
        public static SmartSettings Read(CentralSettingsResult central)
        {
            SmartSettings s = Defaults(Ring.Broad);
            if (AnyPolicy())
            {
                s.FromPolicy = true;
                Apply(s, delegate (string n) { return Policy.SmartValue(n); });
                SmartSettingsOrigin.Attach(s, null, null, null);
            }
            else
            {
                string group = null;
                Dictionary<string, object> values = null;
                try
                {
                    if (central == null && CentralSource != null) central = CentralSource();
                    if (central != null && central.Settings != null)
                    {
                        group = central.Settings.GroupOf(DeviceName(), Policy.CentralGroup);
                        values = central.Settings.For(group);
                    }
                    else if (central != null && central.Missing)
                    {
                        // 1.5 review: a SettingsFeed is set, but there is neither the file nor a copy young enough. The PC does
                        // not go back to its local settings: it only reports. The holds of a copy that is too old still count.
                        values = CentralSettings.NewValues();
                        values["SmartMode"] = SmartMode.ReportOnly.ToString();
                        if (central.Stale != null)
                        {
                            object old;
                            if (central.Stale.For(central.Stale.GroupOf(DeviceName(), Policy.CentralGroup)).TryGetValue("Holds", out old)) values["Holds"] = old;
                        }
                    }
                }
                catch (Exception)
                {
                    // 1.5 review: what cannot be worked out is not taken for "no central settings".
                    values = null;
                    if (central != null && (central.Missing || central.Settings != null))
                    {
                        values = CentralSettings.NewValues();
                        values["SmartMode"] = SmartMode.ReportOnly.ToString();
                    }
                }
                Func<string, object> local = delegate (string n)
                {
                    string v = null;
                    try { v = LocalGet == null ? null : LocalGet(LocalName(n)); }
                    catch (Exception) { }
                    return string.IsNullOrEmpty(v) ? null : v;
                };
                Apply(s, delegate (string n) { return SmartSettingsOrigin.Layer(values, n, local); });
                // 1.5 review: holds are a union. The local holds stay, the central ones (default and group) are added.
                object centralHolds;
                if (values != null && values.TryGetValue("Holds", out centralHolds) && centralHolds is string[])
                    foreach (string h in (string[])centralHolds)
                        if (!string.IsNullOrEmpty(h) && !HasEntry(s.Holds, h)) s.Holds.Add(h);
                SmartSettingsOrigin.Attach(s, central, group, values);
            }
            ApplyGlobal(s);
            return s;
        }

        // A call or a presentation holds a forced restart for this long after the deadline, so a call is never cut off unless an
        // administrator lowers it (policy DeadlineGraceHours).
        public const int DefaultGraceHours = 72;

        // A settings object with the defaults of a ring and no policy.
        public static SmartSettings Defaults(Ring ring)
        {
            SmartSettings s = new SmartSettings();
            s.Ring = ring;
            s.DeadlineGraceHours = DefaultGraceHours;
            FillWaits(s, ring);
            s.Kinds = DefaultKinds();
            return s;
        }

        public static List<UpdateKind> DefaultKinds()
        {
            return new List<UpdateKind> { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Bios };
        }

        public static int[] RingDays(Ring r)
        {
            return r == Ring.Pilot ? SmartSettings.PilotDays : r == Ring.Early ? SmartSettings.EarlyDays : SmartSettings.BroadDays;
        }

        static void FillWaits(SmartSettings s, Ring ring)
        {
            int[] d = RingDays(ring);
            s.WaitDays = new Dictionary<UpdateKind, int>();
            SetWait(s, WaitGroup.Driver, d[0]);
            SetWait(s, WaitGroup.Firmware, d[1]);
            SetWait(s, WaitGroup.Bios, d[2]);
            SetWait(s, WaitGroup.Software, d[3]);
        }

        enum WaitGroup { Driver, Firmware, Bios, Software }

        // Dock uses the driver wait, Other the software wait.
        static void SetWait(SmartSettings s, WaitGroup g, int days)
        {
            switch (g)
            {
                case WaitGroup.Driver: s.WaitDays[UpdateKind.Driver] = days; s.WaitDays[UpdateKind.Dock] = days; break;
                case WaitGroup.Firmware: s.WaitDays[UpdateKind.Firmware] = days; break;
                case WaitGroup.Bios: s.WaitDays[UpdateKind.Bios] = days; break;
                case WaitGroup.Software: s.WaitDays[UpdateKind.Software] = days; s.WaitDays[UpdateKind.Other] = days; break;
            }
        }

        static void Apply(SmartSettings s, Func<string, object> get)
        {
            bool b;
            long n;
            object v = get("SmartUpdates");
            bool haveEnabled = TryBool(v, out b);
            bool enabled = haveEnabled && b;
            SmartMode mode;
            object rawMode = get("SmartMode");
            bool haveMode = TryMode(rawMode, out mode);
            // A SmartMode that is set but cannot be read (a typo) is not taken for On: Smart updates then only report.
            bool badMode = !haveMode && rawMode != null && !(rawMode is string && ((string)rawMode).Trim().Length == 0);
            // The old on/off switch maps to On and Off. SmartUpdates = 0 is a "no" that SmartMode cannot turn into a yes.
            if (!haveMode) mode = enabled ? (badMode ? SmartMode.ReportOnly : SmartMode.On) : SmartMode.Off;
            else if (haveEnabled && !enabled) mode = SmartMode.Off;
            s.Mode = mode;
            s.Enabled = mode != SmartMode.Off;

            Ring ring;
            if (TryRing(get("Ring"), out ring)) s.Ring = ring;
            FillWaits(s, s.Ring);
            if (TryInt(get("WaitDriverDays"), 0, 365, out n)) SetWait(s, WaitGroup.Driver, (int)n);
            if (TryInt(get("WaitFirmwareDays"), 0, 365, out n)) SetWait(s, WaitGroup.Firmware, (int)n);
            if (TryInt(get("WaitBiosDays"), 0, 365, out n)) SetWait(s, WaitGroup.Bios, (int)n);
            if (TryInt(get("WaitSoftwareDays"), 0, 365, out n)) SetWait(s, WaitGroup.Software, (int)n);

            if (TryBool(get("CriticalSkipsWait"), out b)) s.CriticalSkipsWait = b;
            List<string> holds = ParseHolds(get("Hold"));
            if (holds != null) s.Holds = holds;
            List<UpdateKind> kinds = ParseKinds(get("Kinds") as string);
            if (kinds != null && kinds.Count > 0) s.Kinds = kinds;
            if (TryBool(get("IncludeOptional"), out b)) s.IncludeOptional = b;

            DayOfWeek day;
            if (TryDay(get("RestartDay"), out day)) s.RestartDay = day;
            int min;
            if (TryTime(get("RestartWindowStart"), out min)) s.RestartWindowStartMinutes = min;
            RestartSchedule sched;
            if (TryScheduleValue(get("RestartSchedule"), out sched)) s.Schedule = sched;
            if (TryInt(get("MonthlyWeek"), 1, 5, out n)) s.MonthlyWeek = (int)n;
            s.RestartEveryDays = DefaultEveryDays(s.Schedule);
            if (TryInt(get("RestartEveryDays"), 1, 30, out n)) s.RestartEveryDays = (int)n;
            if (TryInt(get("RestartDeadlineHours"), 4, 336, out n)) s.RestartDeadlineHours = (int)n;
            if (TryInt(get("DeadlineGraceHours"), 0, 72, out n)) s.DeadlineGraceHours = (int)n;
            if (TryTime(get("TonightTime"), out min)) s.TonightMinutes = min;
            if (TryInt(get("MinBatteryPercent"), 0, 100, out n)) s.MinBatteryPercent = (int)n;
            if (TryInt(get("MeteredMaxMB"), 0, 100000, out n)) s.MeteredMaxBytes = n * 1024L * 1024L;
            if (TryInt(get("IdleMinutes"), 0, 240, out n)) s.IdleMinutes = (int)n;
            if (TryBool(get("HealthCheck"), out b)) s.HealthCheck = b;
            if (TryBool(get("AllowBios"), out b)) s.AllowBios = b;

            RestartEnforcement enf;
            if (TryEnforcement(get("RestartEnforcement"), out enf)) s.Enforcement = enf;
            if (TryBool(get("ForceOutsideActiveHoursOnly"), out b)) s.ForceOutsideActiveHoursOnly = b;
            if (TryInt(get("ForceAnyTimeAfterHours"), 0, 336, out n)) s.ForceAnyTimeAfterHours = (int)n;
            if (TryInt(get("MinNoticesBeforeForce"), 0, 10, out n)) s.MinNoticesBeforeForce = (int)n;
            if (TryInt(get("MinNoticeHoursBeforeForce"), 0, 168, out n)) s.MinNoticeHoursBeforeForce = (int)n;
            if (TryInt(get("ActiveInputMinutes"), 0, 60, out n)) s.ActiveInputMinutes = (int)n;
            if (TryBool(get("BlockVendorRestarts"), out b)) s.BlockVendorRestarts = b;
        }

        // The global policies win over the Smart values.
        static void ApplyGlobal(SmartSettings s)
        {
            string[] allowed = Policy.AllowedKindList;
            if (allowed != null)
            {
                List<UpdateKind> keep = new List<UpdateKind>();
                foreach (UpdateKind k in s.Kinds)
                    if (Array.IndexOf(allowed, k.ToString().ToLowerInvariant()) >= 0) keep.Add(k);
                s.Kinds = keep;
            }
            if (Policy.DisableBiosUpdates)
            {
                s.AllowBios = false;
                s.Kinds.Remove(UpdateKind.Bios);
            }
        }

        // Saves the local settings (used by the Smart updates page when no policy sets them). Only values that differ from the ring stay.
        public static void Write(SmartSettings s)
        {
            if (s == null || LocalSet == null) return;
            writeError = null;
            written = SmartSettingsOrigin.Of(s); // 1.5 (B2): a value set centrally is not copied to the local settings
            Set("SmartUpdates", s.Enabled && s.Mode != SmartMode.Off ? "1" : "0");
            Set("SmartMode", (s.Enabled ? s.Mode : SmartMode.Off).ToString());
            Set("Ring", s.Ring.ToString());
            int[] d = RingDays(s.Ring);
            WriteWait("WaitDriverDays", s, UpdateKind.Driver, d[0]);
            WriteWait("WaitFirmwareDays", s, UpdateKind.Firmware, d[1]);
            WriteWait("WaitBiosDays", s, UpdateKind.Bios, d[2]);
            WriteWait("WaitSoftwareDays", s, UpdateKind.Software, d[3]);
            Set("CriticalSkipsWait", s.CriticalSkipsWait ? "1" : "0");
            // 1.5 review: the local holds are what is left without the central ones, so a central hold is never copied to this PC
            // and a local hold is never lost.
            List<string> own = new List<string>();
            foreach (string h in s.Holds)
                if (written == null || !HasEntry(new List<string>(written.CentralHolds), h)) own.Add(h);
            try { LocalSet(LocalName("Hold"), own.Count == 0 ? null : string.Join("\n", own.ToArray())); }
            catch (Exception ex) { if (writeError == null) writeError = ex.Message; }
            List<string> kinds = new List<string>();
            foreach (UpdateKind k in s.Kinds) kinds.Add(k.ToString().ToLowerInvariant());
            Set("Kinds", string.Join(",", kinds.ToArray()));
            Set("IncludeOptional", s.IncludeOptional ? "1" : "0");
            Set("RestartDay", s.RestartDay.ToString());
            Set("RestartWindowStart", SmartText.Clock(s.RestartWindowStartMinutes));
            Set("RestartSchedule", s.Schedule.ToString());
            Set("MonthlyWeek", s.MonthlyWeek.ToString(CultureInfo.InvariantCulture));
            Set("RestartEveryDays", s.RestartEveryDays == DefaultEveryDays(s.Schedule) ? null : s.RestartEveryDays.ToString(CultureInfo.InvariantCulture));
            Set("RestartDeadlineHours", s.RestartDeadlineHours.ToString(CultureInfo.InvariantCulture));
            Set("DeadlineGraceHours", s.DeadlineGraceHours.ToString(CultureInfo.InvariantCulture));
            Set("TonightTime", SmartText.Clock(s.TonightMinutes));
            Set("MinBatteryPercent", s.MinBatteryPercent.ToString(CultureInfo.InvariantCulture));
            Set("MeteredMaxMB", (s.MeteredMaxBytes / (1024L * 1024L)).ToString(CultureInfo.InvariantCulture));
            Set("IdleMinutes", s.IdleMinutes.ToString(CultureInfo.InvariantCulture));
            Set("HealthCheck", s.HealthCheck ? "1" : "0");
            Set("AllowBios", s.AllowBios ? "1" : "0");
            Set("RestartEnforcement", s.Enforcement.ToString());
            Set("ForceOutsideActiveHoursOnly", s.ForceOutsideActiveHoursOnly ? "1" : "0");
            Set("ForceAnyTimeAfterHours", s.ForceAnyTimeAfterHours.ToString(CultureInfo.InvariantCulture));
            Set("MinNoticesBeforeForce", s.MinNoticesBeforeForce.ToString(CultureInfo.InvariantCulture));
            Set("MinNoticeHoursBeforeForce", s.MinNoticeHoursBeforeForce.ToString(CultureInfo.InvariantCulture));
            Set("ActiveInputMinutes", s.ActiveInputMinutes.ToString(CultureInfo.InvariantCulture));
            Set("BlockVendorRestarts", s.BlockVendorRestarts ? "1" : "0");
            string err = writeError;
            writeError = null;
            written = null;
            if (err != null) throw new InvalidOperationException("The Smart updates settings could not be saved for this PC: " + err);
        }

        static void Set(string policyName, string value)
        {
            if (written != null && written.IsCentral(policyName)) return; // 1.5 (B2)
            try { LocalSet(LocalName(policyName), value); }
            catch (Exception ex) { if (writeError == null) writeError = ex.Message; }
        }

        static void WriteWait(string name, SmartSettings s, UpdateKind kind, int ringDefault)
        {
            int v;
            if (s.WaitDays.TryGetValue(kind, out v) && v != ringDefault) Set(name, v.ToString(CultureInfo.InvariantCulture));
            else Set(name, null);
        }

        // ---- parsing ----

        public static bool TryInt(object v, int min, int max, out long result)
        {
            result = 0;
            long n;
            if (v is int) n = (int)v;
            else if (v is uint) n = (uint)v;
            else if (v is long) n = (long)v;
            else if (v is short) n = (short)v;
            else if (v is string)
            {
                if (!long.TryParse(((string)v).Trim(), NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out n)) return false;
            }
            else return false;
            result = Math.Max(min, Math.Min(max, n));
            return true;
        }

        // The minimum gap between two PatchVice restarts when policy does not set RestartEveryDays.
        public static int DefaultEveryDays(RestartSchedule r)
        {
            return r == RestartSchedule.Daily ? 1 : r == RestartSchedule.Monthly ? 28 : 7;
        }

        public static bool TryScheduleValue(object v, out RestartSchedule r)
        {
            r = RestartSchedule.Weekly;
            string s = v as string;
            if (s != null)
            {
                s = s.Trim();
                if (string.Equals(s, "Daily", StringComparison.OrdinalIgnoreCase)) { r = RestartSchedule.Daily; return true; }
                if (string.Equals(s, "Weekly", StringComparison.OrdinalIgnoreCase)) { r = RestartSchedule.Weekly; return true; }
                if (string.Equals(s, "Monthly", StringComparison.OrdinalIgnoreCase)) { r = RestartSchedule.Monthly; return true; }
                long x;
                if (!long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out x)) return false;
            }
            long n;
            if (v == null || v is bool || !TryInt(v, int.MinValue, int.MaxValue, out n) || n < 0 || n > 2) return false;
            r = n == 0 ? RestartSchedule.Daily : n == 1 ? RestartSchedule.Weekly : RestartSchedule.Monthly;
            return true;
        }

        // Off, ReportOnly (also "Report only") or On; or 0, 1, 2.
        public static bool TryMode(object v, out SmartMode mode)
        {
            mode = SmartMode.Off;
            if (v == null || v is bool) return false;
            string s = v as string;
            if (s != null)
            {
                s = s.Trim().Replace(" ", "").Replace("-", "").Replace("_", "");
                if (string.Equals(s, "Off", StringComparison.OrdinalIgnoreCase)) { mode = SmartMode.Off; return true; }
                if (string.Equals(s, "ReportOnly", StringComparison.OrdinalIgnoreCase) || string.Equals(s, "Report", StringComparison.OrdinalIgnoreCase)) { mode = SmartMode.ReportOnly; return true; }
                if (string.Equals(s, "On", StringComparison.OrdinalIgnoreCase)) { mode = SmartMode.On; return true; }
                long x;
                if (!long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out x)) return false;
            }
            long n;
            if (!TryInt(v, int.MinValue, int.MaxValue, out n) || n < 0 || n > 2) return false;
            mode = n == 0 ? SmartMode.Off : n == 1 ? SmartMode.ReportOnly : SmartMode.On;
            return true;
        }

        // Deadline or Remind; or 0, 1.
        public static bool TryEnforcement(object v, out RestartEnforcement e)
        {
            e = RestartEnforcement.Deadline;
            if (v == null || v is bool) return false;
            string s = v as string;
            if (s != null)
            {
                s = s.Trim();
                if (string.Equals(s, "Deadline", StringComparison.OrdinalIgnoreCase)) { e = RestartEnforcement.Deadline; return true; }
                if (string.Equals(s, "Remind", StringComparison.OrdinalIgnoreCase)) { e = RestartEnforcement.Remind; return true; }
                long x;
                if (!long.TryParse(s, NumberStyles.None, CultureInfo.InvariantCulture, out x)) return false;
            }
            long n;
            if (!TryInt(v, int.MinValue, int.MaxValue, out n) || n < 0 || n > 1) return false;
            e = n == 0 ? RestartEnforcement.Deadline : RestartEnforcement.Remind;
            return true;
        }

        public static bool TryBool(object v, out bool result)
        {
            result = false;
            long n;
            if (v is int || v is uint || v is long || v is short)
            {
                if (!TryInt(v, int.MinValue, int.MaxValue, out n)) return false;
                if (n == 1) { result = true; return true; }
                if (n == 0) { result = false; return true; }
                return false;
            }
            string s = v as string;
            if (s == null) return false;
            s = s.Trim().ToLowerInvariant();
            if (s == "1" || s == "true" || s == "yes" || s == "on") { result = true; return true; }
            if (s == "0" || s == "false" || s == "no" || s == "off") { result = false; return true; }
            return false;
        }

        public static bool TryRing(object v, out Ring ring)
        {
            ring = Ring.Broad;
            string s = v as string;
            if (s != null)
            {
                s = s.Trim();
                if (string.Equals(s, "Pilot", StringComparison.OrdinalIgnoreCase)) { ring = Ring.Pilot; return true; }
                if (string.Equals(s, "Early", StringComparison.OrdinalIgnoreCase)) { ring = Ring.Early; return true; }
                if (string.Equals(s, "Broad", StringComparison.OrdinalIgnoreCase)) { ring = Ring.Broad; return true; }
            }
            long n;
            if (v == null || v is bool) return false;
            if (v is string && !long.TryParse(((string)v).Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n)) return false;
            if (!TryInt(v, int.MinValue, int.MaxValue, out n)) return false;
            if (n < 0 || n > 2) return false;
            ring = n == 0 ? Ring.Pilot : n == 1 ? Ring.Early : Ring.Broad;
            return true;
        }

        // Monday..Sunday (or the first three letters), or 0-6 with 0 = Sunday as in .NET.
        public static bool TryDay(object v, out DayOfWeek day)
        {
            day = DayOfWeek.Wednesday;
            if (v is int || v is uint || v is long || v is short || v is string)
            {
                long n;
                string s = v as string;
                if (s == null || long.TryParse(s.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out n))
                {
                    if (!TryInt(v, int.MinValue, int.MaxValue, out n) || n < 0 || n > 6) return false;
                    day = (DayOfWeek)(int)n;
                    return true;
                }
                s = s.Trim();
                if (s.Length < 3) return false;
                for (int i = 0; i < 7; i++)
                {
                    string name = ((DayOfWeek)i).ToString();
                    if (name.StartsWith(s, StringComparison.OrdinalIgnoreCase)) { day = (DayOfWeek)i; return true; }
                }
            }
            return false;
        }

        // "17:00" or "7:05". Returns minutes after midnight.
        public static bool TryTime(object v, out int minutes)
        {
            minutes = 0;
            string s = v as string;
            if (s == null) return false;
            s = s.Trim();
            string[] p = s.Split(':');
            if (p.Length != 2 || p[0].Length < 1 || p[0].Length > 2 || p[1].Length != 2) return false;
            int h, m;
            if (!int.TryParse(p[0], NumberStyles.None, CultureInfo.InvariantCulture, out h)) return false;
            if (!int.TryParse(p[1], NumberStyles.None, CultureInfo.InvariantCulture, out m)) return false;
            if (h > 23 || m > 59) return false;
            minutes = h * 60 + m;
            return true;
        }

        // Entries from a REG_MULTI_SZ or text split on ; and line breaks. Null when the value is not text.
        public static List<string> ParseHolds(object v)
        {
            string[] parts;
            string[] arr = v as string[];
            string text = v as string;
            if (arr != null) parts = arr;
            else if (text != null) parts = text.Split(';', '\r', '\n');
            else return null;
            List<string> l = new List<string>();
            foreach (string part in parts)
            {
                if (part == null) continue;
                foreach (string piece in part.Split(';', '\r', '\n'))
                {
                    string e = piece.Trim();
                    if (e.Length == 0 || e.Length > MaxHoldLength || HasControl(e)) continue;
                    if (!HasEntry(l, e) && l.Count < MaxHolds) l.Add(e);
                }
            }
            return l;
        }

        static bool HasEntry(List<string> l, string e)
        {
            foreach (string x in l)
                if (string.Equals(x, e, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool HasControl(string s)
        {
            foreach (char c in s)
                if (c < ' ' || c == 0x7f || HoldFeed.IsHiddenMark(c)) return true; // 1.5 review
            return false;
        }

        // driver,firmware,software,dock,bios (and other) as the words of AllowedKinds. Null when the text is null; unknown words are skipped.
        public static List<UpdateKind> ParseKinds(string text)
        {
            if (text == null) return null;
            List<UpdateKind> l = new List<UpdateKind>();
            foreach (string part in text.Split(',', ';', ' ', '\r', '\n', '\t'))
            {
                string k = part.Trim().ToLowerInvariant();
                UpdateKind kind;
                switch (k)
                {
                    case "driver": case "drivers": kind = UpdateKind.Driver; break;
                    case "firmware": kind = UpdateKind.Firmware; break;
                    case "software": kind = UpdateKind.Software; break;
                    case "dock": case "docks": kind = UpdateKind.Dock; break;
                    case "bios": kind = UpdateKind.Bios; break;
                    case "other": kind = UpdateKind.Other; break;
                    default: continue;
                }
                if (!l.Contains(kind)) l.Add(kind);
            }
            return l;
        }
    }
}
