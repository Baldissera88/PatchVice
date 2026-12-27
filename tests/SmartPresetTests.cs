namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Reflection;
    using System.Text;
    using System.Windows.Forms;

    // 1.6.3: Turn on in Report only, the presets, the export of the settings and the Beta label.
    public static class SmartPresetTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 27, 10, 0, 0, DateTimeKind.Utc);

        // Runs with no policy, no central settings and an empty store for the local ones.
        static void Alone(Action<Dictionary<string, string>, Dictionary<string, object>> test)
        {
            var oldSource = Policy.SmartSource;
            var oldGet = SmartSettingsReader.LocalGet;
            var oldSet = SmartSettingsReader.LocalSet;
            var oldCentral = SmartSettingsReader.CentralSource;
            Dictionary<string, string> local = new Dictionary<string, string>();
            Dictionary<string, object> policy = new Dictionary<string, object>();
            Policy.SmartSource = delegate (string n) { object v; return policy.TryGetValue(n, out v) ? v : null; };
            SmartSettingsReader.LocalGet = delegate (string n) { string v; return local.TryGetValue(n, out v) ? v : null; };
            SmartSettingsReader.LocalSet = delegate (string n, string v) { if (v == null) local.Remove(n); else local[n] = v; };
            SmartSettingsReader.CentralSource = delegate { return null; };
            try { test(local, policy); }
            finally
            {
                Policy.SmartSource = oldSource;
                SmartSettingsReader.LocalGet = oldGet;
                SmartSettingsReader.LocalSet = oldSet;
                SmartSettingsReader.CentralSource = oldCentral;
            }
        }

        static SmartSettings Preset(SmartPreset p)
        {
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Broad);
            s.Enabled = true;
            SmartPresets.Apply(s, p);
            return s;
        }

        // Every value a reader gives, as text.
        static string All(SmartSettings s)
        {
            StringBuilder b = new StringBuilder();
            foreach (FieldInfo f in typeof(SmartSettings).GetFields())
            {
                if (f.Name == "FromPolicy" || f.Name == "WaitDays" || f.Name == "Holds" || f.Name == "Kinds") continue;
                b.Append(f.Name + "=" + Convert.ToString(f.GetValue(s), CultureInfo.InvariantCulture) + ";");
            }
            foreach (UpdateKind k in Enum.GetValues(typeof(UpdateKind))) b.Append(k + "=" + SmartPresets.Wait(s, k) + ";");
            b.Append("holds=" + string.Join("|", s.Holds.ToArray()) + ";kinds=");
            foreach (UpdateKind k in s.Kinds) b.Append(k + ",");
            return b.ToString();
        }

        public static void TestPresetValues()
        {
            Alone(delegate (Dictionary<string, string> local, Dictionary<string, object> policy)
            {
                SmartSettings c = Preset(SmartPreset.Careful), a = Preset(SmartPreset.Balanced), f = Preset(SmartPreset.Fast);
                T.Check(c.Ring == Ring.Broad && a.Ring == Ring.Broad && f.Ring == Ring.Pilot, "preset: rings");
                T.Check(c.Schedule == RestartSchedule.Monthly && c.MonthlyWeek == 2 && c.RestartDay == DayOfWeek.Wednesday && c.RestartWindowStartMinutes == 1020, "preset: careful window");
                T.Check(a.Schedule == RestartSchedule.Weekly && a.RestartDay == DayOfWeek.Wednesday && f.Schedule == RestartSchedule.Daily && f.RestartWindowStartMinutes == 1020, "preset: windows");
                T.Check(c.RestartEveryDays == 28 && a.RestartEveryDays == 7 && f.RestartEveryDays == 1, "preset: days between restarts");
                T.Check(c.Enforcement == RestartEnforcement.Remind && a.Enforcement == RestartEnforcement.Deadline && f.Enforcement == RestartEnforcement.Deadline, "preset: at the deadline");
                T.Check(a.RestartDeadlineHours == 48 && f.RestartDeadlineHours == 24, "preset: deadline hours");
                T.Check(!c.CriticalSkipsWait && !a.CriticalSkipsWait && f.CriticalSkipsWait, "preset: critical");
                T.Check(!c.AllowBios && a.AllowBios && f.AllowBios, "preset: BIOS");
                foreach (SmartSettings s in new SmartSettings[] { c, a, f })
                    T.Check(!s.IncludeOptional && s.ForceOutsideActiveHoursOnly && s.BlockVendorRestarts && s.HealthCheck, "preset: what all keep");
                foreach (SmartPreset p in SmartPresets.All) T.Equal(p, SmartPresets.Detect(Preset(p)), "preset: detected " + p);
                T.Equal(SmartPreset.Balanced, SmartPresets.Detect(SmartSettingsReader.Read()), "preset: a new PC is Balanced");
            });
        }

        public static void TestAnyOtherValueIsCustom()
        {
            Action<SmartSettings>[] changes =
            {
                s => s.Ring = Ring.Early, s => s.WaitDays[UpdateKind.Bios] = 31, s => s.WaitDays[UpdateKind.Dock] = 1, s => s.CriticalSkipsWait = true,
                s => s.Schedule = RestartSchedule.Daily, s => s.RestartDay = DayOfWeek.Friday, s => s.RestartWindowStartMinutes = 1030,
                s => s.RestartEveryDays = 14, s => s.Enforcement = RestartEnforcement.Remind, s => s.RestartDeadlineHours = 72,
                s => s.AllowBios = false, s => s.IncludeOptional = true, s => s.ForceOutsideActiveHoursOnly = false,
                s => s.BlockVendorRestarts = false, s => s.HealthCheck = false
            };
            for (int i = 0; i < changes.Length; i++)
            {
                SmartSettings s = Preset(SmartPreset.Balanced);
                changes[i](s);
                T.Equal(SmartPreset.Custom, SmartPresets.Detect(s), "preset: change " + i + " is custom");
            }
            SmartSettings m = Preset(SmartPreset.Careful);
            m.MonthlyWeek = 3;
            T.Equal(SmartPreset.Custom, SmartPresets.Detect(m), "preset: another week is custom");
        }

        public static void TestPresetKeepsModeHoldsKindsAndDropsOldWaits()
        {
            Alone(delegate (Dictionary<string, string> local, Dictionary<string, object> policy)
            {
                local["SmartMode"] = "ReportOnly";
                local["SmartEnabled"] = "1";
                local["SmartHold"] = "lenovo:abc";
                local["SmartKinds"] = "driver,bios";
                local["SmartWaitBiosDays"] = "90";
                foreach (SmartPreset p in SmartPresets.All)
                {
                    SmartSettings s = SmartSettingsReader.Read();
                    SmartPresets.Apply(s, p);
                    SmartSettingsReader.Write(s);
                    SmartSettings r = SmartSettingsReader.Read();
                    T.Equal(p, SmartPresets.Detect(r), "preset: saved and read " + p);
                    T.Check(r.Mode == SmartMode.ReportOnly && r.Holds.Count == 1 && r.Kinds.Count == 2, "preset: mode, holds and kinds stay, " + p);
                    T.Check(!local.ContainsKey("SmartWaitBiosDays"), "preset: the old wait day is gone, " + p);
                }
            });
        }

        static CentralSettingsResult Central(string name, object value)
        {
            CentralSettings c = CentralSettingsEdit.Empty();
            c.Default[name] = value;
            CentralSettingsResult r = new CentralSettingsResult();
            r.Settings = c;
            r.Source = "fresh";
            return r;
        }

        public static void TestPresetLock()
        {
            Alone(delegate (Dictionary<string, string> local, Dictionary<string, object> policy)
            {
                T.Check(!SmartPresets.Locked(SmartSettingsReader.Read(), false), "preset lock: local settings");
                T.Check(SmartPresets.Locked(SmartSettingsReader.Read(), true), "preset lock: policy turns BIOS updates off");
                T.Check(SmartPresets.Locked(SmartSettingsReader.Read(Central("Ring", "Broad")), false), "preset lock: central ring");
                T.Check(!SmartPresets.Locked(SmartSettingsReader.Read(Central("SmartMode", "On")), false), "preset lock: central mode only");
                T.Check(!SmartPresets.Locked(SmartSettingsReader.Read(Central("BlockVendorRestarts", 1L)), false), "preset lock: a value no preset changes");
                T.Check(SmartPresets.Locked(SmartSettingsReader.Read(Central("BlockVendorRestarts", 0L)), false), "preset lock: a value presets change");
                policy["Ring"] = "Broad";
                T.Check(SmartPresets.Locked(SmartSettingsReader.Read(), false), "preset lock: policy");
            });
        }

        static void Click(Control c)
        {
            typeof(Control).GetMethod("OnClick", BindingFlags.Instance | BindingFlags.NonPublic).Invoke(c, new object[] { EventArgs.Empty });
        }

        public static void TestTurnOnStartsInReportOnly()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("SmartPresetTests: no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            T.Equal(SmartMode.ReportOnly, SmartPresets.TurnOnMode, "turn on: the mode");
            DemoMode.Force = true;
            try
            {
                using (SmartPage p = new SmartPage())
                {
                    p.Reload();
                    p.ModeChoice.Selected = (int)SmartMode.Off;
                    T.Check(!p.Current.Enabled, "turn on: off first");
                    Click(p.TurnOnButton);
                    T.Check(p.Current.Enabled && p.Current.Mode == SmartMode.ReportOnly, "turn on: Report only");
                    T.Check(SmartPresets.ShowReportBar(p.Current, p.IsEditable), "turn on: the bar offers On");
                    T.Equal(SmartPresets.ReportOnlyText, p.ReportBar.Message, "turn on: the bar text");
                    Click(p.ReportBar.Button);
                    T.Equal(SmartMode.On, p.Current.Mode, "turn on: Switch to On");
                    T.Check(!SmartPresets.ShowReportBar(p.Current, true), "turn on: no bar when on");

                    // The demo has the Early ring: no preset.
                    T.Equal(-1, p.PresetChoice.Selected, "preset row: nothing marked");
                    T.Check(p.SettingText("Preset").StartsWith("Custom:"), "preset row: says Custom");
                    p.PresetChoice.Selected = 2;
                    T.Equal(SmartPreset.Fast, SmartPresets.Detect(p.Current), "preset row: Fast chosen");
                    T.Equal(SmartMode.On, p.Current.Mode, "preset row: the mode stays");
                    T.Equal(SmartPresets.Sentence(SmartPreset.Fast), p.SettingText("Preset"), "preset row: the sentence");
                }
            }
            finally { DemoMode.Force = null; }
        }

        // Reads the values of a .reg file as the registry would hold them.
        static Dictionary<string, object> ReadReg(byte[] data)
        {
            T.Check(data.Length > 2 && data[0] == 0xFF && data[1] == 0xFE, "export: UTF-16 with a byte order mark");
            string text = Encoding.Unicode.GetString(data, 2, data.Length - 2);
            T.Check(text.StartsWith("Windows Registry Editor Version 5.00\r\n\r\n"), "export: the header of regedit");
            T.Check(text.Replace("\r\n", "").IndexOfAny(new char[] { '\r', '\n' }) < 0, "export: CRLF only");
            Dictionary<string, object> d = new Dictionary<string, object>();
            foreach (string line in text.Replace("\\\r\n  ", "").Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries))
            {
                if (line[0] == ';' || line.StartsWith("Windows")) continue;
                if (line[0] == '[') { T.Equal("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Policies\\PatchVice\\Smart]", line, "export: the policy key"); continue; }
                int eq = line.IndexOf("\"=");
                string name = line.Substring(1, eq - 1), v = line.Substring(eq + 2);
                if (v.StartsWith("dword:")) d[name] = int.Parse(v.Substring(6), NumberStyles.HexNumber);
                else if (v.StartsWith("hex(7):"))
                {
                    string[] hex = v.Substring(7).Split(',');
                    byte[] bytes = new byte[hex.Length];
                    for (int i = 0; i < hex.Length; i++) bytes[i] = byte.Parse(hex[i], NumberStyles.HexNumber);
                    T.Check(bytes.Length > 4 && bytes[bytes.Length - 1] == 0 && bytes[bytes.Length - 4] == 0, "export: the list ends in two zeros");
                    d[name] = Encoding.Unicode.GetString(bytes).Split(new char[] { '\0' }, StringSplitOptions.RemoveEmptyEntries);
                }
                else d[name] = v.Substring(1, v.Length - 2).Replace("\\\"", "\"").Replace("\\\\", "\\");
            }
            return d;
        }

        static SmartSettings Custom()
        {
            SmartSettings s = Preset(SmartPreset.Balanced);
            s.Mode = SmartMode.ReportOnly;
            s.WaitDays[UpdateKind.Bios] = 45;
            s.WaitDays[UpdateKind.Driver] = 2;
            s.WaitDays[UpdateKind.Dock] = 2;
            s.Holds = new List<string> { "lenovo:n3xgt12w", "Intel \"Wi-Fi\" \\ driver = [new]", "Lydkort æøå 漢", new string('h', 200) };
            s.Kinds = new List<UpdateKind> { UpdateKind.Driver, UpdateKind.Bios, UpdateKind.Other };
            s.Schedule = RestartSchedule.Monthly;
            s.MonthlyWeek = 5;
            s.RestartDay = DayOfWeek.Sunday;
            s.RestartWindowStartMinutes = 6 * 60 + 5;
            s.RestartEveryDays = 21;
            s.RestartDeadlineHours = 100;
            s.DeadlineGraceHours = 4;
            s.TonightMinutes = 23 * 60;
            s.MinBatteryPercent = 80;
            s.MeteredMaxBytes = 5L * 1024 * 1024;
            s.IdleMinutes = 0;
            s.HealthCheck = false;
            s.ForceAnyTimeAfterHours = 0;
            s.MinNoticesBeforeForce = 5;
            s.MinNoticeHoursBeforeForce = 1;
            s.ActiveInputMinutes = 10;
            return s;
        }

        static string TempFile(string ext)
        {
            return Path.Combine(Path.GetTempPath(), "pv-export-" + Guid.NewGuid().ToString("N") + ext);
        }

        public static void TestRegRoundTrip()
        {
            Alone(delegate (Dictionary<string, string> local, Dictionary<string, object> policy)
            {
                foreach (SmartSettings s in new SmartSettings[] { Preset(SmartPreset.Careful), Preset(SmartPreset.Balanced), Preset(SmartPreset.Fast), Custom() })
                {
                    string path = TempFile(".reg");
                    try
                    {
                        T.Check(SmartExport.Export(s, null, path, false, Now).Ok, "export: .reg written");
                        policy.Clear();
                        foreach (KeyValuePair<string, object> v in ReadReg(File.ReadAllBytes(path))) policy[v.Key] = v.Value;
                        SmartSettings r = SmartSettingsReader.Read();
                        T.Check(r.FromPolicy, "export: read as policy");
                        T.Equal(All(s), All(r), "export: the same settings from .reg");
                    }
                    finally { File.Delete(path); }
                }
                // Every Smart policy name is written, so that a new one is not forgotten.
                List<string> names = new List<string>();
                foreach (KeyValuePair<string, object> v in SmartExport.Values(Custom(), 0)) names.Add(v.Key);
                foreach (string n in SmartSettingsReader.SmartNames) T.Check(names.Contains(n), "export: writes " + n);
            });
        }

        public static void TestJsonRoundTrip()
        {
            Alone(delegate (Dictionary<string, string> local, Dictionary<string, object> policy)
            {
                foreach (SmartPreset p in SmartPresets.All)
                {
                    SmartSettings s = Preset(p);
                    s.Holds = new List<string> { "Intel \"Wi-Fi\" \\ æøå", "lenovo:abc" };
                    s.Kinds = new List<UpdateKind> { UpdateKind.Driver, UpdateKind.Software };
                    string error;
                    CentralSettings c = CentralSettings.Parse(SmartExport.JsonText(s, Now), out error);
                    T.Check(c != null && error == null && c.Groups.Count == 0 && c.Devices.Count == 0 && c.By == null, "export: a valid central file, " + p + " " + error);
                    CentralSettingsResult res = new CentralSettingsResult();
                    res.Settings = c;
                    SmartSettings r = SmartSettingsReader.Read(res);
                    List<string> missing = SmartExport.NotInCentralFile(s, null);
                    if (p == SmartPreset.Fast)
                    {
                        T.Equal("critical updates skip the wait", string.Join(",", missing.ToArray()), "export: Fast names what the file cannot hold");
                        r.CriticalSkipsWait = true;
                    }
                    else T.Equal(0, missing.Count, "export: the file holds all of " + p);
                    T.Equal(All(s), All(r), "export: the same settings from .json, " + p);
                }
                string path = TempFile(".json");
                try
                {
                    SmartExport.Result done = SmartExport.Export(Custom(), null, path, false, Now);
                    foreach (string word in new string[] { "wait days", "health check", "grace hours", "days between restarts", "lowest battery level", "holds in use", "Report only" })
                        T.Check(done.Ok && done.Detail.Contains(word), "export: the answer says " + word);
                }
                finally { File.Delete(path); }
            });
        }

        public static void TestExportHasNoAddressesAndTheCommandLine()
        {
            Alone(delegate (Dictionary<string, string> local, Dictionary<string, object> policy)
            {
                foreach (string n in new string[] { "HoldFeed", "ApprovalFeed", "SettingsFeed", "StatusDrop", "CentralGroup" })
                    policy[n] = "https://secret.contoso.example/PC-0123?sig=SECRET";
                List<string> said = new List<string>();
                Action<string> say = delegate (string t) { said.Add(t); };
                foreach (string ext in new string[] { ".reg", ".json" })
                {
                    string path = TempFile(ext);
                    try
                    {
                        T.Equal(PatchCli.ExitOk, SmartExportCli.Run(new string[] { "/exportsettings", path }, say), "cli: written " + ext);
                        string text = ext == ".reg" ? Encoding.Unicode.GetString(File.ReadAllBytes(path)) : File.ReadAllText(path);
                        T.Check(text.IndexOf("secret", StringComparison.OrdinalIgnoreCase) < 0 && !text.Contains("Feed") && !text.Contains("PC-0123") && !text.Contains(Environment.MachineName + "\""), "export: no address or name " + ext);
                        File.WriteAllText(path, "old");
                        T.Equal(PatchCli.ExitFailed, SmartExportCli.Run(new string[] { "/exportsettings", path }, say), "cli: not replaced");
                        T.Equal("old", File.ReadAllText(path), "cli: the file is as it was");
                        T.Equal(PatchCli.ExitOk, SmartExportCli.Run(new string[] { "/exportsettings", path, "/force" }, say), "cli: replaced with /force");
                        T.Check(File.ReadAllText(path) != "old", "cli: new content");
                    }
                    finally { File.Delete(path); }
                }
                string bad = TempFile(".txt");
                T.Equal(PatchCli.ExitFailed, SmartExportCli.Run(new string[] { "/exportsettings", bad }, say), "cli: other extension");
                T.Check(!File.Exists(bad), "cli: nothing written");
                T.Equal(PatchCli.ExitFailed, SmartExportCli.Run(new string[] { "/exportsettings" }, say), "cli: no file");
                T.Check(Cli.Handles(new string[] { "/exportsettings", "a.reg" }), "cli: the word is known");
                T.Check(PatchCli.Usage().Contains("/exportsettings"), "cli: in the help");
            });
        }

        public static void TestBetaLabel()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("SmartPresetTests: no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            DemoMode.Force = true;
            try
            {
                foreach (ToolPage p in new ToolPage[] { new CentralPage(), new RemotePage(), new FleetPage(), new PackagesPage() })
                    using (p)
                    {
                        PageHead h = (PageHead)p.Head;
                        T.Check(h.ChipText == "Beta" && h.ChipTip == Maturity.BetaText && h.AccessibleDescription == Maturity.BetaText, "beta: " + p.Id);
                    }
                using (SmartPage s = new SmartPage()) T.Equal("", ((PageHead)s.Head).ChipText, "beta: none on Smart updates");
            }
            finally { DemoMode.Force = null; }
        }
    }
}
