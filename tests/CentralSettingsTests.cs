namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class CentralSettingsTests
    {
        const string Head = "{\"schema\":1,\"generated\":\"2026-12-23T09:30:00Z\",\"by\":\"admin@contoso.example\",";

        internal static string File(string def, string groups, string devices)
        {
            return Head + "\"default\":{" + def + "},\"groups\":{" + groups + "},\"devices\":{" + devices + "}}";
        }

        static CentralSettings Ok(string text)
        {
            string e;
            CentralSettings c = CentralSettings.Parse(text, out e);
            T.Check(c != null, "central: valid file read (" + e + "): " + text);
            return c;
        }

        static void Bad(string text, string what)
        {
            string e;
            CentralSettings c = CentralSettings.Parse(text, out e);
            T.Check(c == null && !string.IsNullOrEmpty(e), "central: refused " + what);
        }

        public static void TestAllNamesAndTheirValues()
        {
            CentralSettings c = Ok(File("\"SmartMode\":\"On\",\"Ring\":\"Early\",\"RestartSchedule\":\"Monthly\",\"RestartDay\":\"Fri\",\"MonthlyWeek\":2," +
                "\"RestartWindowStart\":\"7:05\",\"RestartDeadlineHours\":72,\"RestartEnforcement\":\"Remind\",\"IncludeOptional\":true,\"AllowBios\":0," +
                "\"ForceOutsideActiveHoursOnly\":false,\"BlockVendorRestarts\":\"yes\",\"Kinds\":\"driver, bios\",\"Holds\":[\"n3xgt12w\",\"Camera\"]", "", ""));
            if (c == null) return;
            T.Equal(CentralSettings.Names.Length, c.Default.Count, "central: every name of the list");
            T.Equal("07:05", c.Default["RestartWindowStart"], "central: time is normalised");
            T.Equal("Friday", c.Default["RestartDay"], "central: day is normalised");
            T.Equal(1L, c.Default["IncludeOptional"], "central: true is 1");
            T.Equal("driver,bios", c.Default["Kinds"], "central: kinds");
            T.Equal(2, ((string[])c.Default["Holds"]).Length, "central: holds");
            string json = c.ToJson();
            CentralSettings again = Ok(json);
            if (again != null) T.Equal(json, again.ToJson(), "central: written and read back the same");
        }

        public static void TestNothingElseCanBeSet()
        {
            string[] names =
            {
                "HoldFeed", "HoldFeedMaxAgeDays", "ApprovalFeed", "ApprovalRings", "RequireApproval", "StatusDrop", "SettingsFeed", "SettingsFeedMaxAgeDays",
                "CentralGroup", "CentralStore", "CatalogSource", "CatalogMirror", "AllowUnsignedMirror", "Hold", "SmartUpdates", "WaitBiosDays",
                "DeadlineGraceHours", "RestartEveryDays", "DisableBiosUpdates", "AllowedKinds", "AutoRollback", "ProxyUrl", "Script", "Command"
            };
            foreach (string n in names)
            {
                Bad(File("\"Ring\":\"Pilot\",\"" + n + "\":\"https://evil.contoso.example/x\"", "", ""), "default with " + n);
                Bad(File("", "\"Office\":{\"" + n + "\":\"C:\\\\temp\\\\x.json\"}", ""), "group with " + n);
                Bad(File("\"" + n + "\":1", "", ""), "number for " + n);
                object v;
                T.Check(!CentralSettings.TryValue(n, "1", out v), "central: TryValue refuses " + n);
            }
            // A path or an address as the value of an allowed name.
            foreach (string n in CentralSettings.Names)
                if (n != "Holds")
                {
                    Bad(File("\"" + n + "\":\"https://evil.contoso.example/x\"", "", ""), "address as " + n);
                    Bad(File("\"" + n + "\":\"\\\\\\\\server\\\\share\\\\run.cmd\"", "", ""), "path as " + n);
                }
        }

        public static void TestWrongValues()
        {
            string[] bad =
            {
                "\"SmartMode\":true", "\"SmartMode\":3", "\"SmartMode\":\"Onn\"", "\"Ring\":\"Second\"", "\"Ring\":1.5", "\"Ring\":null",
                "\"MonthlyWeek\":0", "\"MonthlyWeek\":6", "\"RestartDeadlineHours\":3", "\"RestartDeadlineHours\":337", "\"RestartDeadlineHours\":99999999999",
                "\"RestartDay\":7", "\"RestartDay\":\"Someday\"", "\"RestartWindowStart\":\"25:00\"", "\"RestartWindowStart\":1020",
                "\"IncludeOptional\":2", "\"AllowBios\":\"maybe\"", "\"AllowBios\":[1]", "\"Kinds\":\"\"", "\"Kinds\":\"driver,virus\"", "\"Kinds\":[\"driver\"]",
                "\"Holds\":5", "\"Holds\":[5]", "\"Holds\":[\"a\\u0001b\"]", "\"Holds\":[\"" + new string('a', 201) + "\"]", "\"Ring\":{}"
            };
            foreach (string b in bad) Bad(File(b, "", ""), b);
            List<string> many = new List<string>();
            for (int i = 0; i < 501; i++) many.Add("\"h" + i + "\"");
            Bad(File("\"Holds\":[" + string.Join(",", many.ToArray()) + "]", "", ""), "501 holds");
        }

        public static void TestWrongShapes()
        {
            Bad("", "empty");
            Bad("[]", "a list");
            Bad("{", "cut off");
            Bad(File("", "", "") + "{}", "text after the object");
            Bad(Head + "\"default\":{},\"script\":\"x\"}", "unknown top level name");
            Bad(Head + "\"groups\":{}}", "no default");
            Bad(Head + "\"default\":[]}", "default is a list");
            Bad(Head + "\"default\":{},\"groups\":[]}", "groups is a list");
            Bad(Head + "\"default\":{},\"devices\":null}", "devices is null");
            Bad(Head.Replace("\"schema\":1", "\"schema\":2") + "\"default\":{}}", "schema 2");
            Bad(Head.Replace("\"schema\":1", "\"schema\":\"1\"") + "\"default\":{}}", "schema as text");
            Bad(Head.Replace("2026-12-23T09:30:00Z", "soon") + "\"default\":{}}", "no time");
            Bad(Head.Replace("\"admin@contoso.example\"", "7") + "\"default\":{}}", "by is a number");
            Bad(Head + "\"default\":{\"HoldFeed\":\"x\"},\"default\":{}}", "a name twice at the top");
            Bad(File("\"Ring\":\"Pilot\",\"ring\":\"Broad\"", "", ""), "a setting twice");
            Bad(File("", "\"Office\":{},\"office\":{}", ""), "a group twice");
            Bad(File("", "\"Off/ice\":{}", ""), "a slash in a group name");
            Bad(File("", "\"" + new string('g', 65) + "\":{}", ""), "a long group name");
            Bad(File("", "\"\":{}", ""), "an empty group name");
            Bad(File("", "\"Office\":{}", "\"PC-0123\":\"Sales\""), "a device in an unknown group");
            Bad(File("", "\"Office\":{}", "\"..\\\\PC\":\"Office\""), "a device name with a path");
            Bad(File("", "\"Office\":{}", "\"PC-0123\":1"), "a device with a number");
            Bad(File("\"Holds\":[\"" + new string('a', 70000) + "\"]", "", ""), "oversized");
            Bad(File("", "", "") + new string(' ', CentralSettings.MaxBytes), "oversized by spaces");
            Bad(Head + "\"default\":" + new string('[', 30000) + new string(']', 30000) + "}", "deep nesting");
            List<string> groups = new List<string>();
            for (int i = 0; i < 201; i++) groups.Add("\"g" + i + "\":{}");
            Bad(File("", string.Join(",", groups.ToArray()), ""), "201 groups");
            Ok("\uFEFF" + File("", "", ""));
        }

        public static void TestGroupOfAPc()
        {
            CentralSettings c = Ok(File("\"Ring\":\"Broad\",\"SmartMode\":\"On\"", "\"Pilot\":{\"Ring\":\"Pilot\"},\"Office\":{\"RestartDay\":\"Monday\"}", "\"PC-0123\":\"Pilot\""));
            if (c == null) return;
            T.Equal("Pilot", c.GroupOf("pc-0123", null), "central: the devices list, case ignored");
            T.Equal("Office", c.GroupOf("PC-0123", "Office"), "central: the policy wins");
            T.Equal(null, c.GroupOf("PC-9999", null), "central: no group");
            T.Equal("Pilot", c.For("pilot")["Ring"], "central: group on top");
            T.Equal("On", c.For("Pilot")["SmartMode"], "central: default below");
            T.Equal("Broad", c.For("Sales")["Ring"], "central: unknown group gives the default");
            T.Equal(2, c.For(null).Count, "central: no group");
        }

        public static void TestToJsonRefusesWhatPcsWouldNotRead()
        {
            CentralSettings c = new CentralSettings();
            c.Generated = new DateTime(2026, 12, 23, 9, 0, 0, DateTimeKind.Utc);
            c.Default["StatusDrop"] = "x";
            bool threw = false;
            try { c.ToJson(); } catch (InvalidOperationException) { threw = true; }
            T.Check(threw, "central: ToJson refuses an unknown name");
            c.Default.Clear();
            c.Devices["PC-0123"] = "Nowhere";
            threw = false;
            try { c.ToJson(); } catch (InvalidOperationException) { threw = true; }
            T.Check(threw, "central: ToJson refuses a device in an unknown group");
        }
    }
}
