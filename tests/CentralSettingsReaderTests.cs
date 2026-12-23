namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class CentralSettingsReaderTests
    {
        static CentralSettingsResult Feed(string def, string groups, string devices)
        {
            string e;
            CentralSettingsResult r = new CentralSettingsResult();
            r.Settings = CentralSettings.Parse(CentralSettingsTests.File(def, groups, devices), out e);
            r.Source = "cache";
            r.FetchedUtc = new DateTime(2026, 12, 23, 8, 0, 0, DateTimeKind.Utc);
            r.FeedName = "feeds.contoso.example/PatchVice-settings.json";
            return r;
        }

        static void With(Dictionary<string, object> policy, Dictionary<string, string> local, CentralSettingsResult central, Action body)
        {
            Func<string, object> s0 = Policy.SmartSource, g0 = Policy.Source;
            Func<string, string> lg = SmartSettingsReader.LocalGet;
            Action<string, string> ls = SmartSettingsReader.LocalSet;
            Func<CentralSettingsResult> cs = SmartSettingsReader.CentralSource;
            Func<string> dn = SmartSettingsReader.DeviceName;
            try
            {
                Policy.SmartSource = delegate (string n) { object v; return policy.TryGetValue(n, out v) ? v : null; };
                Policy.Source = delegate { return null; };
                SmartSettingsReader.LocalGet = delegate (string n) { string v; return local.TryGetValue(n, out v) ? v : null; };
                SmartSettingsReader.LocalSet = delegate (string n, string v) { if (v == null) local.Remove(n); else local[n] = v; };
                SmartSettingsReader.CentralSource = delegate { return central; };
                SmartSettingsReader.DeviceName = delegate { return "PC-0123"; };
                body();
            }
            finally
            {
                Policy.SmartSource = s0; Policy.Source = g0; SmartSettingsReader.LocalGet = lg; SmartSettingsReader.LocalSet = ls;
                SmartSettingsReader.CentralSource = cs; SmartSettingsReader.DeviceName = dn;
            }
        }

        static Dictionary<string, object> P(params object[] kv)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            for (int i = 0; i < kv.Length; i += 2) d[(string)kv[i]] = kv[i + 1];
            return d;
        }

        static Dictionary<string, string> L(params string[] kv)
        {
            Dictionary<string, string> d = new Dictionary<string, string>();
            for (int i = 0; i < kv.Length; i += 2) d[kv[i]] = kv[i + 1];
            return d;
        }

        static string Dump(SmartSettings s)
        {
            List<string> l = new List<string>();
            foreach (System.Reflection.FieldInfo f in typeof(SmartSettings).GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                object v = f.GetValue(s);
                List<string> parts = new List<string>();
                System.Collections.IDictionary map = v as System.Collections.IDictionary;
                if (map != null) { foreach (object k in map.Keys) parts.Add(k + "=" + map[k]); parts.Sort(StringComparer.Ordinal); }
                else if (v is System.Collections.IEnumerable && !(v is string)) foreach (object o in (System.Collections.IEnumerable)v) parts.Add(Convert.ToString(o));
                else parts.Add(Convert.ToString(v));
                l.Add(f.Name + ":" + string.Join(",", parts.ToArray()));
            }
            l.Sort(StringComparer.Ordinal);
            return string.Join("|", l.ToArray());
        }

        // Without SettingsFeed (no copy), and also with a feed under any policy, Read gives what 1.4 gave.
        public static void TestExistingInstallationsReadAsBefore()
        {
            Dictionary<string, object>[] policies =
            {
                P(), P("SmartMode", "On"), P("Ring", "Pilot"), P("SmartUpdates", 1, "Ring", 1, "WaitBiosDays", 5), P("Hold", "a;b", "RestartSchedule", "Daily"),
                P("SettingsFeed", "C:\\x.json", "SettingsFeedMaxAgeDays", 5, "CentralGroup", "Office"), P("AllowBios", 0, "Kinds", "driver")
            };
            Dictionary<string, string>[] locals =
            {
                L(), L("SmartMode", "On", "SmartRing", "Early"), L("SmartEnabled", "1", "SmartWaitBiosDays", "3", "SmartHold", "x", "SmartRestartEveryDays", "3"),
                L("SmartEnabled", "0", "SmartMode", "On", "SmartRestartSchedule", "Daily")
            };
            CentralSettingsResult feed = Feed("\"SmartMode\":\"ReportOnly\",\"Ring\":\"Broad\",\"Holds\":\"zzz\"", "", "");
            int combos = 0;
            foreach (Dictionary<string, object> p in policies)
                foreach (Dictionary<string, string> l in locals)
                {
                    bool any = false;
                    foreach (string n in SmartSettingsReader.SmartNames) if (p.ContainsKey(n)) any = true;
                    string before = null;
                    // What 1.4 did: all values from policy when any is set, else all local.
                    With(p, l, null, delegate
                    {
                        SmartSettings s = SmartSettingsReader.Read();
                        T.Equal(any, s.FromPolicy, "central reader: FromPolicy as before");
                        before = Dump(s);
                        T.Equal(any ? "policy" : "local", SmartSettingsOrigin.Of(s).Value("Ring"), "central reader: origin without feed");
                    });
                    if (any)
                        With(p, l, feed, delegate
                        {
                            SmartSettings s = SmartSettingsReader.Read();
                            T.Equal(before, Dump(s), "central reader: policy result is not changed by a feed");
                            T.Equal("policy", SmartSettingsOrigin.Of(s).Value("Holds"), "central reader: origin policy");
                            T.Equal(null, SmartSettingsOrigin.Of(s).FeedLine(DateTime.Now), "central reader: no feed line under policy");
                        });
                    With(p, l, new CentralSettingsResult(), delegate
                    {
                        T.Equal(before, Dump(SmartSettingsReader.Read()), "central reader: a result without a feed changes nothing");
                    });
                    combos++;
                }
            T.Equal(28, combos, "central reader: combinations");
            With(P("SettingsFeed", "x", "SettingsFeedMaxAgeDays", 1, "CentralGroup", "A"), L(), null, delegate
            {
                T.Check(!SmartSettingsReader.AnyPolicy(), "central reader: the pointer policies are not settings");
            });
        }

        public static void TestCentralOverLocalPerValue()
        {
            Dictionary<string, string> local = L("SmartMode", "Off", "SmartEnabled", "0", "SmartRing", "Pilot", "SmartWaitBiosDays", "0",
                "SmartRestartEveryDays", "7", "SmartIncludeOptional", "1", "SmartHold", "mine", "SmartMinBatteryPercent", "70");
            CentralSettingsResult feed = Feed("\"SmartMode\":\"On\",\"Ring\":\"Broad\",\"RestartSchedule\":\"Daily\"", "\"Office\":{\"Holds\":[\"theirs\"],\"RestartDeadlineHours\":24}", "\"PC-0123\":\"Office\"");
            With(P(), local, feed, delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Check(s.Enabled && s.Mode == SmartMode.On && !s.FromPolicy, "central reader: central mode wins over the old switch");
                T.Equal(Ring.Broad, s.Ring, "central reader: ring");
                T.Equal(30, s.WaitDays[UpdateKind.Bios], "central reader: the ring's waits, not the own ones");
                T.Equal(1, s.RestartEveryDays, "central reader: daily is daily");
                T.Equal("mine,theirs", string.Join(",", s.Holds.ToArray()), "central reader: holds add up");
                T.Equal(24, s.RestartDeadlineHours, "central reader: group value");
                T.Check(s.IncludeOptional, "central reader: local gives the rest");
                T.Equal(70, s.MinBatteryPercent, "central reader: local value without a central name");
                SmartSettingsOrigin o = SmartSettingsOrigin.Of(s);
                T.Equal("central", o.Value("Ring"), "central reader: origin central");
                T.Equal("central", o.Value("WaitBiosDays"), "central reader: waits follow the ring");
                T.Equal("central", o.Value("Hold"), "central reader: Hold is Holds");
                T.Equal("local", o.Value("IncludeOptional"), "central reader: origin local");
                T.Equal("Office", o.Group, "central reader: group");
                T.Equal("Set centrally (group Office)", o.Words, "central reader: words");

                // Saving keeps the local values of everything that is set centrally.
                s.IncludeOptional = false;
                SmartSettingsReader.Write(s);
                T.Equal("Off", local["SmartMode"], "central reader: mode not written");
                T.Equal("0", local["SmartEnabled"], "central reader: switch not written");
                T.Equal("Pilot", local["SmartRing"], "central reader: ring not written");
                T.Equal("0", local["SmartWaitBiosDays"], "central reader: waits not touched");
                T.Equal("mine", local["SmartHold"], "central reader: holds not written");
                T.Check(!local.ContainsKey("SmartRestartSchedule") && !local.ContainsKey("SmartRestartDeadlineHours"), "central reader: central values not copied");
                T.Equal("7", local["SmartRestartEveryDays"], "central reader: restart gap not touched");
                T.Equal("0", local["SmartIncludeOptional"], "central reader: a local value is written");
            });
            // The policy CentralGroup wins over the devices list, and the pointer policy does not make it a policy PC.
            With(P("CentralGroup", "Pilot"), L(), Feed("\"Ring\":\"Broad\"", "\"Pilot\":{\"Ring\":\"Pilot\"},\"Office\":{\"Ring\":\"Early\"}", "\"PC-0123\":\"Office\""), delegate
            {
                SmartSettings s = SmartSettingsReader.Read();
                T.Equal(Ring.Pilot, s.Ring, "central reader: CentralGroup");
                T.Check(!s.FromPolicy, "central reader: not from policy");
            });
        }

        public static void TestFeedLine()
        {
            CentralSettingsResult feed = Feed("", "", "");
            DateTime read = feed.FetchedUtc.Value.ToLocalTime();
            With(P(), L(), feed, delegate
            {
                SmartSettingsOrigin o = SmartSettingsOrigin.Of(SmartSettingsReader.Read());
                T.Check(o.FeedLine(read).Contains("feeds.contoso.example") && o.FeedLine(read).Contains("read today at"), "central reader: line: " + o.FeedLine(read));
                T.Check(o.FeedLine(read.AddDays(3)).Contains("3 days ago"), "central reader: age");
                feed.Failed = true;
                T.Check(o.FeedLine(read).Contains("could not be read"), "central reader: failed, copy used");
                feed.Settings = null;
                T.Check(o.FeedLine(read).Contains("local settings"), "central reader: local used");
            });
        }

        public static void TestPageShowsCentralValues()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("CentralSettingsReaderTests: no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            Dictionary<string, string> local = L();
            With(P(), local, Feed("\"SmartMode\":\"Off\"", "\"Office\":{\"Ring\":\"Early\"}", "\"PC-0123\":\"Office\""), delegate
            {
                SmartPage p = new SmartPage();
                p.Reload();
                T.Check(p.SettingText("Ring").StartsWith("[read only] Set centrally (group Office). "), "central page: ring read only: " + p.SettingText("Ring"));
                T.Check(!p.SettingText("BIOS updates").Contains("Set centrally"), "central page: a local value has no words");
                T.Check(p.HeaderCard.Line.Detail.Contains("Central settings from feeds.contoso.example"), "central page: status card names the feed");
                p.Reload();
                T.Check(p.SettingText("Ring").IndexOf("Set centrally") == p.SettingText("Ring").LastIndexOf("Set centrally"), "central page: the words are not added twice");
                p.Dispose();
            });
            T.Equal(0, local.Count, "central page: showing writes nothing");
        }
    }
}
