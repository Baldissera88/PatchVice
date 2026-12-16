namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Xml;

    public static class SmartRolloutTests
    {
        static void Plain(string text, string name)
        {
            bool ascii = true, tab = false;
            foreach (char c in text)
            {
                if (c == '\t') tab = true;
                if (c > '~' || (c < ' ' && c != '\r' && c != '\n')) ascii = false;
            }
            T.Check(ascii, name + " is ASCII");
            T.Check(!tab, name + " has no tab");
            T.Check(!text.Contains("$("), name + " has no $(");
            T.Check(!text.Contains("@@"), name + " has no unfilled token");
            T.Check(Regex.Matches(text, "\r\n").Count == Regex.Matches(text, "\n").Count, name + " is CRLF only");
            T.Check(text.EndsWith("\r\n", StringComparison.Ordinal), name + " ends with a line break");
        }

        public static void TestScriptsArePlain()
        {
            string[] all = { SmartRollout.RegisterScript(), SmartRollout.UnregisterScript(), SmartRollout.StatusScript() };
            string[] names = { "register", "unregister", "status" };
            for (int i = 0; i < all.Length; i++)
            {
                Plain(all[i], names[i]);
                T.Check(AdminKit.Balanced(all[i]), names[i] + " has balanced brackets");
                T.Check(all[i].Contains("Registry64"), names[i] + " reads the 64-bit view");
            }
        }

        public static void TestRegisterScript()
        {
            string r = SmartRollout.RegisterScript();
            T.Check(r.Contains("'/register'"), "register runs /register");
            T.Check(r.Contains("InstallDir"), "register finds the install folder");
            T.Check(r.Contains("ProgramW6432"), "register falls back to Program Files");
            T.Check(r.Contains("exit $code"), "register exits with the code of PatchVice");
            T.Check(r.Contains("exit 2"), "register exits 2 when PatchVice is missing");
            string u = SmartRollout.UnregisterScript();
            T.Check(u.Contains("'/unregister'") && !u.Contains("'/register'"), "unregister runs /unregister");
            T.Check(u.Contains("exit $code"), "unregister exits with the code");
        }

        public static void TestStatusScriptShape()
        {
            string s = SmartRollout.StatusScript();
            string[] keys = { "ring=", "sched=", "on=", "waiting=", "installed=", "held=", "restart=", "deadline=", "health=", "run=", "err=", "sum=" };
            int last = -1;
            foreach (string k in keys)
            {
                int at = s.IndexOf("'|" + k, StringComparison.Ordinal);
                if (k == "ring=") at = s.IndexOf("'PV1|ring='", StringComparison.Ordinal);
                T.Check(at > last, "status script writes " + k + " in order");
                last = at;
            }
            T.Check(s.Contains("SOFTWARE\\PatchVice\\Smart"), "status script reads the Smart key");
            T.Check(s.Contains("2048"), "status script keeps the line within 2048");
            T.Check(s.Contains("exit 1") && s.Contains("exit 0"), "status script exits 0 or 1");
            T.Check(s.Contains("$restart -ne 0 -or $health -gt 0"), "exit 1 for a restart or a health problem");
            T.Check(s.Contains("[|\\u0000-\\u001F\\u007F\\s]"), "status script removes bars and control characters");
            foreach (SmartValue v in SmartRollout.Values) T.Check(s.Contains("'" + v.Name + "'"), "status script reads " + v.Name + " or ignores it on purpose");
        }

        public static void TestPv1MirrorRoundTrip()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Early"; s.Schedule = "Monthly"; s.On = true; s.Waiting = 3; s.Installed = 2; s.Held = 1; s.RestartPending = true;
            s.Deadline = new DateTime(2026, 12, 18, 17, 0, 0); s.Health = 0; s.Run = new DateTime(2026, 12, 16, 13, 12, 0);
            s.Error = ""; s.Summary = "3 updates wait | 2 installed.\r\nA restart is needed.";
            string line = Pv1.Line(s);
            T.Equal("PV1|ring=Early|sched=Monthly|on=1|waiting=3|installed=2|held=1|restart=1|deadline=2026-12-18T17:00|health=0|run=2026-12-16T13:12|err=|sum=3 updates wait 2 installed. A restart is needed.", line, "the line of the example");
            Pv1Status p = Pv1.Parse(line);
            T.Check(p != null, "the line parses");
            T.Equal("Early", p.Ring, "ring");
            T.Equal("Monthly", p.Schedule, "schedule");
            T.Equal(true, p.RestartPending, "restart");
            T.Equal(new DateTime(2026, 12, 18, 17, 0, 0), p.Deadline, "deadline");
            T.Equal(3, p.Waiting, "waiting");
            T.Equal("3 updates wait 2 installed. A restart is needed.", p.Summary, "summary");
        }

        public static void TestPv1LineIsLimited()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Broad";
            s.Summary = new string('x', 5000);
            s.Error = new string('e', 500);
            string line = Pv1.Line(s);
            T.Check(line.Length <= SmartRollout.MaxLine, "the line is at most 2048 characters: " + line.Length);
            T.Check(Pv1.Parse(line) != null, "a full line parses");
            T.Check(Pv1.Parse(line).Error.Length == 160, "the error is cut at 160");
        }

        public static void TestPv1ParserIsStrict()
        {
            T.Check(Pv1.Parse(null) == null, "null");
            T.Check(Pv1.Parse("") == null, "empty");
            T.Check(Pv1.Parse("hello\r\nworld") == null, "garbage");
            T.Check(Pv1.Parse(" PV1|ring=Early") == null, "a space before the prefix");
            T.Check(Pv1.Parse("pv1|ring=Early") == null, "the prefix is case sensitive");
            Pv1Status p = Pv1.Parse("warning\r\nPV1|ring=Early|waiting=2\r\nmore");
            T.Check(p != null && p.Ring == "Early" && p.Waiting == 2, "a line between other lines");
            T.Check(p.Installed == null && p.On == null && p.Deadline == null, "missing keys stay null");
            p = Pv1.Parse("PV1|ring=Evil|waiting=-3|installed=abc|held=99999999|restart=2|deadline=tomorrow|run=1999-01-01T00:00|health=1 |on=1");
            T.Check(p != null, "bad values still give a line");
            T.Check(p.Ring == null && p.Waiting == null && p.Installed == null && p.Held == null && p.RestartPending == null && p.Deadline == null && p.Run == null && p.Health == null, "bad values are dropped");
            T.Equal(true, p.On, "a good value next to bad ones");
            p = Pv1.Parse("PV1|ring=Pilot|ring=Broad|waiting=1|waiting=9");
            T.Equal("Pilot", p.Ring, "the first key wins");
            T.Equal(1, p.Waiting, "the first number wins");
            p = Pv1.Parse("PV1|noequals|=x|unknown=1|waiting=4");
            T.Equal(4, p.Waiting, "unknown parts are ignored");
            T.Check(Pv1.Parse("PV1|ring=Early|sum=" + new string('a', 2100)) == null, "an oversized line is not a status line");
            p = Pv1.Parse("PV1|ring=early|sched=daily");
            T.Equal("Early", p.Ring, "ring in any case");
            T.Equal("Daily", p.Schedule, "schedule in any case");
            T.Check(Pv1.Parse("PV1|sched=Yearly").Schedule == null, "an unknown schedule is dropped");
        }

        public static void TestPv1Injection()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Pilot";
            s.Error = "bad|health=9|restart=1\r\nPV1|ring=Broad";
            s.Summary = "x|on=0\nPV1|ring=Broad|restart=1";
            string line = Pv1.Line(s);
            T.Check(line.IndexOf('\n') < 0 && line.IndexOf('\r') < 0, "no line break in the line");
            Pv1Status p = Pv1.Parse(line);
            T.Equal(0, p.Health, "an injected health is not read");
            T.Equal(false, p.RestartPending, "an injected restart is not read");
            T.Equal("Pilot", p.Ring, "an injected ring is not read");
            // A line that a PC wrote on its own with a bar in the summary: the first keys win.
            p = Pv1.Parse("PV1|ring=Pilot|restart=0|health=0|sum=hello|restart=1|health=5");
            T.Equal(false, p.RestartPending, "duplicates after the summary do not win");
            T.Equal(0, p.Health, "duplicate health does not win");
            p = Pv1.Parse("PV1|ring=Pilot|sum=\u0001\u0007bell\t");
            T.Equal("bell", p.Summary, "control characters are removed");
        }

        // ---------- the .reg files ----------

        static string RegValue(string reg, string name)
        {
            Match m = Regex.Match(reg, "^\"" + name + "\"=(.*)\r$", RegexOptions.Multiline);
            return m.Success ? m.Groups[1].Value : null;
        }

        public static void TestRegFiles()
        {
            int[][] days = { SmartSettings.PilotDays, SmartSettings.EarlyDays, SmartSettings.BroadDays };
            for (int i = 0; i < 3; i++)
            {
                Ring r = SmartRings.All[i];
                string reg = SmartRings.RegFile(r);
                T.Check(reg.StartsWith("Windows Registry Editor Version 5.00\r\n\r\n", StringComparison.Ordinal), "reg header of " + r);
                T.Check(reg.Contains("[HKEY_LOCAL_MACHINE\\SOFTWARE\\Policies\\PatchVice\\Smart]\r\n"), "reg key of " + r);
                T.Equal("\"" + r + "\"", RegValue(reg, "Ring"), "ring value of " + r);
                T.Equal("dword:" + days[i][0].ToString("x8"), RegValue(reg, "WaitDriverDays"), "driver days of " + r);
                T.Equal("dword:" + days[i][1].ToString("x8"), RegValue(reg, "WaitFirmwareDays"), "firmware days of " + r);
                T.Equal("dword:" + days[i][2].ToString("x8"), RegValue(reg, "WaitBiosDays"), "bios days of " + r);
                T.Equal("dword:" + days[i][3].ToString("x8"), RegValue(reg, "WaitSoftwareDays"), "software days of " + r);
                T.Equal("dword:00000001", RegValue(reg, "SmartUpdates"), "enabled in " + r);
                T.Equal("\"Weekly\"", RegValue(reg, "RestartSchedule"), "weekly in " + r);
                T.Equal("\"Wednesday\"", RegValue(reg, "RestartDay"), "wednesday in " + r);
                T.Equal("\"17:00\"", RegValue(reg, "RestartWindowStart"), "17:00 in " + r);
                T.Equal("dword:00000007", RegValue(reg, "RestartEveryDays"), "7 days in " + r);
                T.Equal("dword:00000002", RegValue(reg, "MonthlyWeek"), "second week in " + r);
                T.Check(reg.Contains("; \"RestartSchedule\"=\"Monthly\""), "commented monthly example in " + r);
                T.Check(Regex.Matches(reg, "\r\n").Count == Regex.Matches(reg, "\n").Count, "reg is CRLF");
                foreach (string line in reg.Split(new string[] { "\r\n" }, StringSplitOptions.None))
                {
                    if (line.Length == 0 || line.StartsWith(";") || line.StartsWith("[") || line.StartsWith("Windows Registry")) continue;
                    T.Check(Regex.IsMatch(line, "^\"[A-Za-z]+\"=(dword:[0-9a-f]{8}|\"[A-Za-z0-9:]+\")$"), "reg line: " + line);
                }
            }
        }

        public static void TestRegValuesAreInTheAdmx()
        {
            XmlDocument admx = Admx();
            if (admx == null) { T.Skip("policy files not found"); return; }
            XmlNamespaceManager ns = Ns(admx);
            foreach (KeyValuePair<string, string> v in SmartRings.RegValues(Ring.Early))
                T.Check(admx.SelectSingleNode("//p:policy[@key='Software\\Policies\\PatchVice\\Smart'][@valueName='" + v.Key + "' or .//@valueName='" + v.Key + "']", ns) != null, "ADMX has a policy for " + v.Key);
        }

        public static void TestRingCsv()
        {
            string csv = SmartRings.Csv(",");
            string[] lines = csv.TrimEnd().Split(new string[] { "\r\n" }, StringSplitOptions.None);
            T.Equal("Setting,Policy value,Pilot,Early,Broad,What it does", lines[0], "csv header");
            bool found = false;
            foreach (string l in lines) if (l.StartsWith("Days to wait for BIOS,WaitBiosDays,0,14,30,")) found = true;
            T.Check(found, "csv has the BIOS waits 0, 14, 30");
            T.Check(csv.Contains("RestartSchedule,Weekly,Weekly,Weekly"), "csv has the schedule");
            T.Check(csv.Contains("MonthlyWeek"), "csv has the monthly week");
            T.Check(SmartRings.Csv(";").Contains("Setting;Policy value;Pilot"), "csv with another separator");
        }

        public static void TestReadme()
        {
            string r = SmartRings.Readme();
            Plain(r, "readme");
            T.Check(r.Contains("Import ADMX") && r.Contains("PatchVice.admx") && r.Contains("PatchVice.adml"), "readme tells to import the ADMX files");
            T.Check(r.Contains("RestartSchedule") && r.Contains("Monthly") && r.Contains("MonthlyWeek"), "readme has the monthly example");
            T.Check(r.IndexOf("Claude", StringComparison.OrdinalIgnoreCase) < 0, "no mention of an assistant");
        }

        // ---------- the MOF ----------

        public static void TestMof()
        {
            string c = SmartMof.Configuration(), im = SmartMof.Import();
            Plain(c, "configuration mof");
            Plain(im, "import mof");
            T.Check(AdminKit.Balanced(c.Replace("\"", "")), "configuration mof braces");
            T.Equal(Regex.Matches(c, "\\{").Count, Regex.Matches(c, "\\}").Count, "configuration braces match");
            T.Equal(Regex.Matches(im, "\\{").Count, Regex.Matches(im, "\\}").Count, "import braces match");
            T.Check(c.Contains("class PatchVice_Smart") && c.Contains("instance of PatchVice_Smart"), "class and instance");
            T.Check(c.Contains("#pragma deleteclass(\"PatchVice_Smart\", NOFAIL)"), "deleteclass");
            T.Check(im.Contains("SMS_Class_ID(\"CUSTOM|PatchVice_Smart|1.0\")") && im.Contains("SMS_Class_Template"), "SMS class");
            T.Check(c.Contains("#pragma namespace (\"\\\\\\\\.\\\\root\\\\cimv2\")"), "cimv2 namespace");
            foreach (SmartValue v in SmartRollout.Values)
            {
                T.Check(c.Contains("Local|HKEY_LOCAL_MACHINE\\\\SOFTWARE\\\\PatchVice\\\\Smart|" + v.Name + "\""), "registry mapping of " + v.Name);
                T.Check(im.Contains((v.Number ? "uint32 " : "string ") + v.Name + ";"), "import has " + v.Name);
                T.Check(c.Contains((v.Number ? "uint32 " : "string ") + v.Name + ";"), "class has " + v.Name);
            }
            T.Equal(SmartRollout.Values.Length, Regex.Matches(c, "RegPropProv").Count, "one mapping per value");
        }

        // ---------- the policy files ----------

        static string Root()
        {
            string d = Directory.GetCurrentDirectory();
            for (int i = 0; i < 4 && d != null; i++)
            {
                if (File.Exists(Path.Combine(d, "policy" + Path.DirectorySeparatorChar + "PatchVice.admx"))) return d;
                d = Path.GetDirectoryName(d);
            }
            return null;
        }

        static XmlDocument Admx()
        {
            string root = Root();
            if (root == null) return null;
            XmlDocument x = new XmlDocument();
            x.Load(Path.Combine(root, "policy" + Path.DirectorySeparatorChar + "PatchVice.admx"));
            return x;
        }

        static XmlNamespaceManager Ns(XmlDocument d)
        {
            XmlNamespaceManager n = new XmlNamespaceManager(d.NameTable);
            n.AddNamespace("p", "http://schemas.microsoft.com/GroupPolicy/2006/07/PolicyDefinitions");
            return n;
        }

        static string Ref(string v, string kind)
        {
            Match m = Regex.Match(v ?? "", "^\\$\\(" + kind + "\\.(.+)\\)$");
            return m.Success ? m.Groups[1].Value : null;
        }

        public static void TestSmartPolicyFiles()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            XmlDocument admx = Admx();
            XmlDocument adml = new XmlDocument();
            adml.Load(Path.Combine(root, "policy" + Path.DirectorySeparatorChar + "en-US" + Path.DirectorySeparatorChar + "PatchVice.adml"));
            XmlNamespaceManager na = Ns(admx), nl = Ns(adml);
            HashSet<string> strings = new HashSet<string>(), presentations = new HashSet<string>();
            foreach (XmlNode s in adml.SelectNodes("//p:string", nl)) strings.Add(s.Attributes["id"].Value);
            foreach (XmlNode s in adml.SelectNodes("//p:presentation", nl)) presentations.Add(s.Attributes["id"].Value);
            // every $(string.x) in the ADMX exists in the ADML
            foreach (Match m in Regex.Matches(admx.OuterXml, "\\$\\(string\\.([A-Za-z0-9_]+)\\)")) T.Check(strings.Contains(m.Groups[1].Value), "ADML string " + m.Groups[1].Value);
            foreach (Match m in Regex.Matches(admx.OuterXml, "\\$\\(presentation\\.([A-Za-z0-9_]+)\\)")) T.Check(presentations.Contains(m.Groups[1].Value), "ADML presentation " + m.Groups[1].Value);
            // every presentation control points at an element of its policy
            Dictionary<string, XmlNode> policies = new Dictionary<string, XmlNode>();
            foreach (XmlNode p in admx.SelectNodes("//p:policy", na)) policies[p.Attributes["name"].Value] = p;
            foreach (XmlNode pr in adml.SelectNodes("//p:presentation", nl))
            {
                string id = pr.Attributes["id"].Value;
                XmlNode pol = null;
                foreach (XmlNode p in policies.Values) if (Ref(p.Attributes["presentation"] == null ? null : p.Attributes["presentation"].Value, "presentation") == id) pol = p;
                T.Check(pol != null, "a policy uses the presentation " + id);
                if (pol == null) continue;
                foreach (XmlNode c in pr.ChildNodes)
                {
                    XmlAttribute r = c.Attributes == null ? null : c.Attributes["refId"];
                    if (r != null) T.Check(pol.SelectSingleNode(".//*[@id='" + r.Value + "']") != null, "element " + r.Value + " exists in " + id);
                }
            }
            string[] smart = { "SmartUpdates", "Ring", "WaitDriverDays", "WaitFirmwareDays", "WaitBiosDays", "WaitSoftwareDays", "CriticalSkipsWait", "Hold", "Kinds", "IncludeOptional",
                "RestartSchedule", "MonthlyWeek", "RestartDay", "RestartWindowStart", "RestartEveryDays", "RestartDeadlineHours", "DeadlineGraceHours", "TonightTime", "MinBatteryPercent", "MeteredMaxMB", "IdleMinutes", "HealthCheck", "AllowBios" };
            foreach (string n in smart)
            {
                XmlNode p;
                T.Check(policies.TryGetValue(n, out p), "ADMX has the policy " + n);
                if (p == null) continue;
                T.Equal("Software\\Policies\\PatchVice\\Smart", p.Attributes["key"].Value, "key of " + n);
                T.Equal("PatchViceSmart", p.SelectSingleNode("p:parentCategory", na).Attributes["ref"].Value, "category of " + n);
                string help = adml.SelectSingleNode("//p:string[@id='" + Ref(p.Attributes["explainText"].Value, "string") + "']", nl).InnerText;
                T.Check(help.Length > 80, "explain text of " + n);
            }
            T.Check(admx.SelectSingleNode("//p:category[@name='PatchViceSmart']/p:parentCategory[@ref='PatchVice']", na) != null, "Smart updates category under PatchVice");
            // value types and limits
            T.Equal("0", policies["WaitBiosDays"].SelectSingleNode(".//p:decimal", na).Attributes["minValue"].Value, "wait min");
            T.Equal("365", policies["WaitBiosDays"].SelectSingleNode(".//p:decimal", na).Attributes["maxValue"].Value, "wait max");
            T.Equal("30", policies["RestartEveryDays"].SelectSingleNode(".//p:decimal", na).Attributes["maxValue"].Value, "every max");
            T.Equal("4", policies["RestartDeadlineHours"].SelectSingleNode(".//p:decimal", na).Attributes["minValue"].Value, "deadline min");
            T.Equal("336", policies["RestartDeadlineHours"].SelectSingleNode(".//p:decimal", na).Attributes["maxValue"].Value, "deadline max");
            T.Equal("72", policies["DeadlineGraceHours"].SelectSingleNode(".//p:decimal", na).Attributes["maxValue"].Value, "grace max");
            T.Equal("100", policies["MinBatteryPercent"].SelectSingleNode(".//p:decimal", na).Attributes["maxValue"].Value, "battery max");
            T.Equal("100000", policies["MeteredMaxMB"].SelectSingleNode(".//p:decimal", na).Attributes["maxValue"].Value, "metered max");
            T.Equal("240", policies["IdleMinutes"].SelectSingleNode(".//p:decimal", na).Attributes["maxValue"].Value, "idle max");
            T.Check(policies["Hold"].SelectSingleNode(".//p:multiText", na) != null, "Hold is a multi text");
            T.Equal(3, policies["Ring"].SelectNodes(".//p:enum/p:item", na).Count, "three rings");
            T.Equal(3, policies["RestartSchedule"].SelectNodes(".//p:enum/p:item", na).Count, "three schedules");
            T.Equal(7, policies["RestartDay"].SelectNodes(".//p:enum/p:item", na).Count, "seven days");
            XmlNodeList weeks = policies["MonthlyWeek"].SelectNodes(".//p:enum/p:item/p:value/p:decimal", na);
            T.Equal(5, weeks.Count, "five weeks");
            T.Equal("5", weeks[4].Attributes["value"].Value, "the last week is 5");
            T.Equal("Monday", policies["RestartDay"].SelectNodes(".//p:enum/p:item/p:value/p:string", na)[0].InnerText, "first day");
            foreach (XmlNode p in admx.SelectNodes("//p:policy[p:parentCategory/@ref='PatchViceSmart']", na))
                T.Check(p.Attributes["key"].Value == "Software\\Policies\\PatchVice\\Smart", "key under Smart: " + p.Attributes["name"].Value);
            // the explain texts talk about the defaults
            string ringHelp = adml.SelectSingleNode("//p:string[@id='Ring_Help']", nl).InnerText;
            T.Check(ringHelp.Contains("Broad"), "ring help names the default");
            T.Check(adml.SelectSingleNode("//p:string[@id='MonthlyWeek_Help']", nl).InnerText.Contains("Patch Tuesday"), "monthly week help explains Patch Tuesday");
            T.Check(adml.SelectSingleNode("//p:string[@id='RestartEveryDays_Help']", nl).InnerText.Contains("28"), "every days help has the monthly default");
        }

        public static void TestPolicyFilesWrite()
        {
            string root = Root();
            if (root == null) { T.Skip("policy files not found"); return; }
            string dir = Path.Combine(Path.GetTempPath(), "pvsr" + Guid.NewGuid().ToString("N"));
            try
            {
                List<string> files = SmartPolicyFiles.Write(dir);
                T.Equal(2, files.Count, "two policy files");
                T.Check(File.Exists(Path.Combine(dir, "PatchVice.admx")) && File.Exists(Path.Combine(dir, "en-US", "PatchVice.adml")), "files saved");
                byte[] a = File.ReadAllBytes(Path.Combine(root, "policy", "PatchVice.admx"));
                T.Check(Convert.ToBase64String(a) == Convert.ToBase64String(File.ReadAllBytes(files[0])), "the saved ADMX is the file of the repository");
                byte[] b = File.ReadAllBytes(Path.Combine(root, "policy", "en-US", "PatchVice.adml"));
                T.Check(Convert.ToBase64String(b) == Convert.ToBase64String(File.ReadAllBytes(files[1])), "the saved ADML is the file of the repository");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestWriteAll()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pvsa" + Guid.NewGuid().ToString("N"));
            try
            {
                List<string> files = SmartRollout.Write(dir);
                T.Check(files.Count == 12, "all files are written: " + files.Count);
                foreach (string f in files) T.Check(File.Exists(f), "exists: " + f);
                string reg = File.ReadAllText(Path.Combine(dir, "rings", "PatchVice-Smart-Early.reg"));
                T.Check(reg.Contains("\"Ring\"=\"Early\""), "the Early file is written");
                byte[] ps = File.ReadAllBytes(Path.Combine(dir, "platform-scripts", SmartRollout.RegisterName));
                T.Check(ps.Length > 0 && ps[0] != 0xEF, "a script is written without a byte order mark");
                try { SmartRollout.Write(""); T.Check(false, "an empty folder is refused"); }
                catch (ArgumentException) { T.Check(true, "an empty folder is refused"); }
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }
    }
}
