namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // 1.6.3: the Smart updates settings in effect as a file for other PCs: a .reg file with the policy values, or a central settings
    // file with the settings for All PCs. Only the settings: never an address of a feed, a key, or the name of a PC or a person.
    public static class SmartExport
    {
        public const string RegFileName = "PatchVice-Smart-settings.reg";
        public const string Filter = "Registry file (*.reg)|*.reg|Central settings file (*.json)|*.json";

        public sealed class Result
        {
            public bool Ok;
            // True when the file exists and was not to be replaced.
            public bool Exists;
            public string Message = "";
            public string Detail = "";
        }

        public static bool IsRegPath(string path) { return Ends(path, ".reg"); }
        public static bool IsJsonPath(string path) { return Ends(path, ".json"); }

        static bool Ends(string path, string ext)
        {
            return path != null && path.Trim().EndsWith(ext, StringComparison.OrdinalIgnoreCase);
        }

        static string N(long n) { return n.ToString(CultureInfo.InvariantCulture); }

        // Name and value: int (DWORD), string (REG_SZ) or string[] (REG_MULTI_SZ). warn: the policy of the warning about other tools.
        public static List<KeyValuePair<string, object>> Values(SmartSettings s, object warn)
        {
            List<KeyValuePair<string, object>> l = new List<KeyValuePair<string, object>>();
            Action<string, object> add = delegate (string n, object v) { l.Add(new KeyValuePair<string, object>(n, v)); };
            SmartMode mode = s.Enabled ? s.Mode : SmartMode.Off;
            add("SmartUpdates", mode == SmartMode.Off ? 0 : 1);
            add("SmartMode", mode.ToString());
            add("Ring", s.Ring.ToString());
            add("WaitDriverDays", SmartPresets.Wait(s, UpdateKind.Driver));
            add("WaitFirmwareDays", SmartPresets.Wait(s, UpdateKind.Firmware));
            add("WaitBiosDays", SmartPresets.Wait(s, UpdateKind.Bios));
            add("WaitSoftwareDays", SmartPresets.Wait(s, UpdateKind.Software));
            add("CriticalSkipsWait", s.CriticalSkipsWait ? 1 : 0);
            if (s.Holds.Count > 0) add("Hold", s.Holds.ToArray());
            add("Kinds", KindWords(s));
            add("IncludeOptional", s.IncludeOptional ? 1 : 0);
            add("RestartSchedule", s.Schedule.ToString());
            add("MonthlyWeek", s.MonthlyWeek);
            add("RestartDay", s.RestartDay.ToString());
            add("RestartWindowStart", SmartText.Clock(s.RestartWindowStartMinutes));
            add("RestartEveryDays", s.RestartEveryDays);
            add("RestartDeadlineHours", s.RestartDeadlineHours);
            add("DeadlineGraceHours", s.DeadlineGraceHours);
            add("TonightTime", SmartText.Clock(s.TonightMinutes));
            add("MinBatteryPercent", s.MinBatteryPercent);
            add("MeteredMaxMB", (int)(s.MeteredMaxBytes / (1024L * 1024L)));
            add("IdleMinutes", s.IdleMinutes);
            add("HealthCheck", s.HealthCheck ? 1 : 0);
            add("AllowBios", s.AllowBios ? 1 : 0);
            add("RestartEnforcement", s.Enforcement.ToString());
            add("ForceOutsideActiveHoursOnly", s.ForceOutsideActiveHoursOnly ? 1 : 0);
            add("ForceAnyTimeAfterHours", s.ForceAnyTimeAfterHours);
            add("MinNoticesBeforeForce", s.MinNoticesBeforeForce);
            add("MinNoticeHoursBeforeForce", s.MinNoticeHoursBeforeForce);
            add("ActiveInputMinutes", s.ActiveInputMinutes);
            add("BlockVendorRestarts", s.BlockVendorRestarts ? 1 : 0);
            bool b;
            if (SmartSettingsReader.TryBool(warn, out b)) add("WarnUpdateSourceConflicts", b ? 1 : 0);
            return l;
        }

        static string KindWords(SmartSettings s)
        {
            List<string> words = new List<string>();
            foreach (UpdateKind k in s.Kinds) words.Add(k.ToString().ToLowerInvariant());
            return string.Join(",", words.ToArray());
        }

        // The text of the .reg file. Saved as UTF-16 with a byte order mark, as regedit writes its own.
        public static string RegText(SmartSettings s, object warn)
        {
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
            foreach (KeyValuePair<string, object> v in Values(s, warn))
            {
                string[] list = v.Value as string[];
                string text = v.Value as string;
                l.Add(new KeyValuePair<string, string>(v.Key, list != null ? SmartRings.MultiText(v.Key, list)
                    : text != null ? SmartRings.Text(text) : SmartRings.Dword((int)v.Value)));
            }
            return SmartRings.RegDocument(new string[] {
                "PatchVice Smart updates, settings exported from one PC.",
                "The same values as the policy settings under Smart updates (PatchVice.admx)." }, l);
        }

        // The central settings file with these settings for All PCs.
        public static string JsonText(SmartSettings s, DateTime nowUtc)
        {
            CentralSettings c = new CentralSettings();
            c.Generated = nowUtc;
            c.Default["SmartMode"] = (s.Enabled ? s.Mode : SmartMode.Off).ToString();
            c.Default["Ring"] = s.Ring.ToString();
            c.Default["RestartSchedule"] = s.Schedule.ToString();
            c.Default["RestartDay"] = s.RestartDay.ToString();
            c.Default["MonthlyWeek"] = (long)s.MonthlyWeek;
            c.Default["RestartWindowStart"] = SmartText.Clock(s.RestartWindowStartMinutes);
            c.Default["RestartDeadlineHours"] = (long)s.RestartDeadlineHours;
            c.Default["RestartEnforcement"] = s.Enforcement.ToString();
            c.Default["IncludeOptional"] = s.IncludeOptional ? 1L : 0L;
            c.Default["AllowBios"] = s.AllowBios ? 1L : 0L;
            c.Default["ForceOutsideActiveHoursOnly"] = s.ForceOutsideActiveHoursOnly ? 1L : 0L;
            c.Default["BlockVendorRestarts"] = s.BlockVendorRestarts ? 1L : 0L;
            c.Default["Kinds"] = KindWords(s);
            if (s.Holds.Count > 0) c.Default["Holds"] = s.Holds.ToArray();
            return c.ToJson();
        }

        // The settings that differ from what a PC has by itself and that a central settings file has no name for.
        public static List<string> NotInCentralFile(SmartSettings s, object warn)
        {
            SmartSettings d = SmartSettingsReader.Defaults(s.Ring);
            d.RestartEveryDays = SmartSettingsReader.DefaultEveryDays(s.Schedule);
            List<string> l = new List<string>();
            bool waits = false;
            foreach (UpdateKind k in Enum.GetValues(typeof(UpdateKind)))
                if (SmartPresets.Wait(s, k) != SmartPresets.Wait(d, k)) waits = true;
            if (waits) l.Add("wait days");
            if (s.CriticalSkipsWait != d.CriticalSkipsWait) l.Add("critical updates skip the wait");
            if (s.RestartEveryDays != d.RestartEveryDays) l.Add("days between restarts");
            if (s.DeadlineGraceHours != d.DeadlineGraceHours) l.Add("grace hours after the deadline");
            if (s.TonightMinutes != d.TonightMinutes) l.Add("the time of Restart tonight");
            if (s.MinBatteryPercent != d.MinBatteryPercent) l.Add("lowest battery level");
            if (s.MeteredMaxBytes != d.MeteredMaxBytes) l.Add("download limit on metered networks");
            if (s.IdleMinutes != d.IdleMinutes) l.Add("idle minutes");
            if (s.HealthCheck != d.HealthCheck) l.Add("health check");
            if (s.ForceAnyTimeAfterHours != d.ForceAnyTimeAfterHours) l.Add("hours until a restart at any time");
            if (s.MinNoticesBeforeForce != d.MinNoticesBeforeForce) l.Add("notices before a forced restart");
            if (s.MinNoticeHoursBeforeForce != d.MinNoticeHoursBeforeForce) l.Add("hours of notice before a forced restart");
            if (s.ActiveInputMinutes != d.ActiveInputMinutes) l.Add("minutes without typing before a restart");
            bool b;
            if (SmartSettingsReader.TryBool(warn, out b) && !b) l.Add("warning about other update tools");
            return l;
        }

        // Writes the file. The extension chooses the kind. An existing file is only replaced with overwrite.
        public static Result Export(SmartSettings s, object warn, string path, bool overwrite, DateTime nowUtc)
        {
            Result r = new Result();
            if (!IsRegPath(path) && !IsJsonPath(path)) { r.Message = "The file name must end in .reg or .json."; return r; }
            try
            {
                string full = Path.GetFullPath(path.Trim());
                if (!overwrite && File.Exists(full)) { r.Exists = true; r.Message = "The file is already there: " + full; return r; }
                // An empty list of kinds cannot be written: a PC that reads none takes all of them.
                if (s.Kinds.Count == 0) { r.Message = "No kind of update is allowed on this PC, so there is nothing to export."; return r; }
                byte[] data;
                if (IsRegPath(full))
                {
                    List<byte> bytes = new List<byte>(Encoding.Unicode.GetPreamble());
                    bytes.AddRange(Encoding.Unicode.GetBytes(RegText(s, warn)));
                    data = bytes.ToArray();
                }
                else data = new UTF8Encoding(false).GetBytes(JsonText(s, nowUtc));
                SafeIo.WriteAtomic(full, data);
                r.Ok = true;
                r.Message = "The settings are saved in " + full;
                r.Detail = "The mode in the file is " + ModeWord(s) + ". " +
                    (s.Holds.Count > 0 ? "The holds in use on this PC are in it too. " : "") + "Addresses of feeds are not.";
                if (IsJsonPath(full))
                {
                    r.Detail += " In a central store it is " + Path.Combine("config", CentralSettings.FileName) + ".";
                    List<string> missing = NotInCentralFile(s, warn);
                    if (missing.Count > 0) r.Detail += " A central settings file cannot hold these, so they are not in it: " + string.Join(", ", missing.ToArray()) + ". Each PC keeps its own.";
                }
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException || ex is NotSupportedException || ex is InvalidOperationException || ex is System.Security.SecurityException)) throw;
                r.Message = "The settings could not be saved. " + ex.Message;
            }
            return r;
        }

        static string ModeWord(SmartSettings s)
        {
            SmartMode m = s.Enabled ? s.Mode : SmartMode.Off;
            return m == SmartMode.ReportOnly ? "Report only" : m.ToString();
        }
    }

    // PatchVice.exe /exportsettings <file.reg|file.json> [/force]
    public static class SmartExportCli
    {
        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            return (args[0] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant() == "exportsettings";
        }

        public static string Usage()
        {
            return "  PatchVice.exe /exportsettings <file.reg|file.json> [/force]\r\n" +
                   "      saves the Smart updates settings for other PCs; /force replaces a file that is there";
        }

        public static int Run(string[] args, Action<string> say)
        {
            string file = null;
            bool force = false, bad = false;
            for (int i = 1; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim();
                if (a.Equals("/force", StringComparison.OrdinalIgnoreCase) || a.Equals("-force", StringComparison.OrdinalIgnoreCase) || a.Equals("--force", StringComparison.OrdinalIgnoreCase)) force = true;
                else if (file == null && a.Length > 0) file = a;
                else bad = true;
            }
            if (file == null || bad) { say("PatchVice: /exportsettings needs one file name."); say(Usage()); return PatchCli.ExitFailed; }
            SmartExport.Result r = SmartExport.Export(SmartSettingsReader.Read(), Policy.SmartValue("WarnUpdateSourceConflicts"), file, force, DateTime.UtcNow);
            say("PatchVice: " + r.Message + (r.Exists ? " Add /force to replace it." : ""));
            if (r.Detail.Length > 0) say(r.Detail);
            return r.Ok ? PatchCli.ExitOk : PatchCli.ExitFailed;
        }
    }
}
