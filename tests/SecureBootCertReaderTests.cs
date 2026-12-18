namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // The reader (numbers, events, the task), PV1 sbc=, the script, the status writer, Fleet, the skip-wait rule, the command line and the JSON.
    public static class SecureBootCertReaderTests
    {
        public static void TestNumbersAsTheRegistryGivesThem()
        {
            T.Equal(0x5944L, SecureBootCertReader.Number(0x5944), "int");
            T.Equal(0x80070005L, SecureBootCertReader.Number(unchecked((int)0x80070005)), "a DWORD with the high bit is unsigned");
            T.Equal(7L, SecureBootCertReader.Number(7L), "long");
            T.Equal(0x4004L, SecureBootCertReader.Number("0x4004"), "hex text");
            T.Equal(2L, SecureBootCertReader.Number(" 2 "), "decimal text");
            T.Check(SecureBootCertReader.Number("abc") == null && SecureBootCertReader.Number(null) == null && SecureBootCertReader.Number(new byte[1]) == null, "not a number");
        }

        public static void TestEventsAreSortedNewestFirst()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("updated.txt");
            src.EventList.Clear();
            src.EventList.Add(new SecureBootCertEvent(1801, new DateTime(2026, 1, 1)));
            src.EventList.Add(new SecureBootCertEvent(1808, new DateTime(2026, 6, 1)));
            src.EventList.Add(new SecureBootCertEvent(1799, new DateTime(2026, 3, 1)));
            SecureBootCertSnapshot s = SecureBootCertReader.Read(src, false);
            T.Equal(1808, s.Events[0].Id, "newest first");
            T.Equal(1801, s.Events[2].Id, "oldest last");
            src.EventsFail = true;
            s = SecureBootCertReader.Read(src, false);
            T.Check(s.Events.Count == 0 && s.Warnings.Count == 1, "events that cannot be read: a warning");
            T.Check(SecureBootCertRules.EventIds.Length == 9, "the nine ids");
            foreach (int id in new int[] { 1808, 1801, 1795, 1796, 1799, 1036, 1043, 1044, 1045 }) T.Check(Array.IndexOf(SecureBootCertRules.EventIds, id) >= 0, "id " + id);
        }

        public static void TestReaderSurvivesASourceThatThrows()
        {
            SecureBootCertSnapshot s = SecureBootCertReader.Read(new ThrowingSource(), true);
            T.Check(s != null && s.Warnings.Count >= 1, "a snapshot with a warning");
            T.Equal(SecureBootCertStatus.Unknown, SecureBootCertRules.Evaluate(s).Status, "unknown");
            T.Check(SecureBootCertReader.Read(null, false) != null, "null source");
        }

        sealed class ThrowingSource : ISecureBootCertSource
        {
            public bool IsAdmin { get { throw new InvalidOperationException("x"); } }
            public bool? BootedUefi() { throw new InvalidOperationException("x"); }
            public object RegistryValue(string subKey, string name) { throw new InvalidOperationException("x"); }
            public List<SecureBootCertEvent> Events(int max) { throw new InvalidOperationException("x"); }
            public void Task(out bool? present, out bool? enabled) { throw new InvalidOperationException("x"); }
            public byte[] FirmwareVariable(string name, out string problem) { throw new InvalidOperationException("x"); }
        }

        public static void TestUefiFromTheStateKeyWhenTheTypeIsNotKnown()
        {
            SbcFakeSource src = SbcFakeSource.FromFixture("not-started.txt");
            src.Uefi = null;
            T.Equal(true, SecureBootCertReader.Read(src, false).UefiBoot, "State key means UEFI");
            src = SbcFakeSource.FromFixture("old-windows.txt");
            src.Uefi = null;
            src.Registry.Clear();
            T.Check(SecureBootCertReader.Read(src, false).UefiBoot == null, "not known");
        }

        public static void TestTaskXml()
        {
            bool? present, enabled;
            SecureBootTaskRules.Parse(0, "<?xml version=\"1.0\"?><Task version=\"1.2\"><Triggers><TimeTrigger><Enabled>false</Enabled></TimeTrigger></Triggers><Settings><Enabled>true</Enabled></Settings></Task>", out present, out enabled);
            T.Check(present == true && enabled == true, "enabled (a trigger that is off is not the task)");
            SecureBootTaskRules.Parse(0, "<Task><Settings><Enabled>false</Enabled></Settings></Task>", out present, out enabled);
            T.Check(present == true && enabled == false, "turned off");
            SecureBootTaskRules.Parse(0, "<Task><Settings><MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy></Settings></Task>", out present, out enabled);
            T.Check(present == true && enabled == true, "no Enabled element: on");
            SecureBootTaskRules.Parse(1, "ERROR: The system cannot find the path specified.", out present, out enabled);
            T.Check(present == null && enabled == null, "an error is not 'missing' (the source decides)");
            SecureBootTaskRules.Parse(0, "", out present, out enabled);
            T.Check(present == null, "no output");
        }

        // ---------- PV1 ----------

        public static void TestPv1CarriesSbcBeforeSum()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Early"; s.On = true; s.Summary = "All good.";
            T.Check(!Pv1.Line(s).Contains("sbc="), "no key when not known");
            s.Cves = 3; s.Bios = 2; s.Sbc = "bios";
            string line = Pv1.Line(s);
            T.Check(line.Contains("|sbc=bios|") && line.IndexOf("|sbc=", StringComparison.Ordinal) < line.IndexOf("|sum=", StringComparison.Ordinal), "sbc before sum: " + line);
            T.Check(line.IndexOf("|bios=2", StringComparison.Ordinal) < line.IndexOf("|sbc=", StringComparison.Ordinal), "after the 1.3 fields");
            T.Equal("bios", Pv1.Parse(line).Sbc, "back");
            foreach (string c in SecureBootCertRules.Codes)
            {
                s.Sbc = c;
                T.Equal(c, Pv1.Parse(Pv1.Line(s)).Sbc, "code " + c);
            }
            s.Sbc = "nonsense";
            T.Check(!Pv1.Line(s).Contains("sbc="), "a word that is not a code is left out");
            s.Sbc = "UPD";
            T.Check(Pv1.Line(s).Contains("|sbc=upd|"), "case is fixed");
            Pv1Status old = Pv1.Parse("PV1|ring=Early|on=1|sum=x");
            T.Check(old.Sbc == null, "an older line has none");
            T.Check(Pv1.Parse("PV1|ring=Early|sbc=evil|sum=x").Sbc == null, "a bad code is dropped");
            T.Check(Pv1.Parse("PV1|ring=Early|sbc=err|sbc=upd|sum=x").Sbc == "err", "the first key counts");
        }

        public static void TestPv1StaysUnder2048WithSbc()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Early"; s.On = true; s.Sbc = "legacy"; s.Cves = 100000; s.Bios = 100000;
            s.Error = new string('e', 400);
            s.Summary = new string('x', 5000);
            string line = Pv1.Line(s);
            T.Check(line.Length <= SmartRollout.MaxLine, "length " + line.Length);
            T.Check(line.Contains("|sbc=legacy|"), "sbc survives");
            T.Equal("legacy", Pv1.Parse(line).Sbc, "and reads back");
        }

        public static void TestTheScriptReadsTheValue()
        {
            string script = SmartRollout.StatusScript();
            T.Check(script.Contains("'SecureBootCert'") && script.Contains("'|sbc='"), "reads SecureBootCert, writes |sbc=");
            foreach (string c in SecureBootCertRules.Codes) T.Check(script.Contains("'" + c + "'"), "the script knows the code " + c);
            T.Check(script.IndexOf("|sbc=", StringComparison.Ordinal) < script.IndexOf("'|sum='", StringComparison.Ordinal), "before sum");
            T.Check(script.IndexOf("'|bios='", StringComparison.Ordinal) < script.IndexOf("'|sbc='", StringComparison.Ordinal), "after bios");
        }

        public static void TestStatusWriterGivesTheCode()
        {
            SmartStatus st = new SmartStatus();
            Dictionary<string, object> v = SmartStatusWriter.Values(st, new SmartState(), new DateTime(2026, 12, 16, 10, 0, 0), RestartSchedule.Weekly);
            T.Equal("", v["SecureBootCert"], "not known: empty");
            SecureBootStatus.Set(st, "bios");
            v = SmartStatusWriter.Values(st, new SmartState(), new DateTime(2026, 12, 16, 10, 0, 0), RestartSchedule.Weekly);
            T.Equal("bios", v["SecureBootCert"], "the code");
            SecureBootStatus.Set(st, "nonsense");
            T.Check(SecureBootStatus.Code(st) == null, "a bad code is dropped");
            SecureBootStatus.Set(st, "off");
            SecureBootStatus.Set(st, null);
            T.Check(SecureBootStatus.Code(st) == null, "null clears");
        }

        // ---------- Fleet ----------

        static SmartDevice Dev(string name, string sbc)
        {
            SmartDevice d = new SmartDevice();
            d.Name = name; d.Model = "Latitude 7440"; d.Manufacturer = "Dell";
            d.LastReport = DateTime.UtcNow.AddHours(-2);
            d.Status = Pv1.Parse("PV1|ring=Early|on=1|waiting=0|installed=0|held=0|restart=0|health=0" + (sbc != null ? "|sbc=" + sbc : "") + "|sum=ok");
            return d;
        }

        public static void TestFleetCountsAndColumn()
        {
            List<SmartDevice> l = new List<SmartDevice>();
            l.Add(Dev("A", "upd")); l.Add(Dev("B", "bios")); l.Add(Dev("C", "prog")); l.Add(Dev("D", "none"));
            l.Add(Dev("E", "off")); l.Add(Dev("F", "legacy")); l.Add(Dev("G", null)); l.Add(Dev("H", "err")); l.Add(Dev("I", "task")); l.Add(Dev("J", "unk"));
            SmartSummary s = SmartFleet.Summarize(l, DateTime.Now);
            T.Equal(6, s.SecureBoot, "bios, prog, none, err, task, unk are not done; upd, off, legacy and 'not said' are not counted");
            T.Equal("Updated", SmartFleet.SecureBootText(l[0]), "text upd");
            T.Equal("Needs BIOS", SmartFleet.SecureBootText(l[1]), "text bios");
            T.Equal("Legacy BIOS", SmartFleet.SecureBootText(l[5]), "text legacy");
            T.Equal("", SmartFleet.SecureBootText(l[6]), "an older agent says nothing");
            SmartDevice none = new SmartDevice(); none.Name = "Z";
            T.Equal("", SmartFleet.SecureBootText(none), "no status line");
            T.Check(!SmartFleet.HasSecureBootWork(none), "no status: no work");
        }

        public static void TestFleetSortAndCsv()
        {
            SmartDevice a = Dev("A", "bios"), b = Dev("B", "upd");
            T.Check(SmartFleet.Compare(a, b, 10, false) < 0, "Needs BIOS sorts before Updated (by the words)");
            T.Check(SmartFleet.Compare(a, b, 10, true) > 0, "descending");
            string csv = SmartFleet.Csv(new List<SmartDevice> { a, Dev("C", null) }, ",", DateTime.Now);
            string[] lines = csv.Split(new string[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            T.Check(lines[0].Contains("Secure Boot certificates"), "header");
            string[] head = lines[0].Split(',');
            int col = Array.IndexOf(head, "Secure Boot certificates");
            T.Check(col > 0 && lines[1].Split(',')[col] == "Needs BIOS", "cell of the first row");
            T.Equal("", lines[2].Split(',')[col], "empty when not said");
            T.Equal(col, Array.IndexOf(head, "Last report (UTC)") + 1, "after the last report");
        }

        public static void TestDemoFleetHasEveryStateAndOlderAgents()
        {
            List<SmartDevice> l = DemoFleetSmart.Devices();
            Dictionary<string, int> seen = new Dictionary<string, int>();
            int none = 0;
            foreach (SmartDevice d in l)
            {
                if (d.Status == null) continue;
                if (d.Status.Sbc == null) { none++; continue; }
                int n; seen.TryGetValue(d.Status.Sbc, out n); seen[d.Status.Sbc] = n + 1;
            }
            foreach (string c in new string[] { "upd", "prog", "bios", "none", "task", "off", "legacy", "err" })
                T.Check(seen.ContainsKey(c), "the demo has " + c);
            T.Check(none > 0, "some older agents");
            T.Check(SmartFleet.Summarize(l, DemoFleet.Now).SecureBoot > 0, "the demo count");
        }

        // ---------- skip-wait ----------

        static SmartSecurity Sec(bool skip, bool needsBios)
        {
            SmartSecurity s = new SmartSecurity();
            s.SkipWait = skip; s.SecureBootNeedsBios = needsBios;
            return s;
        }

        public static void TestSecureBootBiosSkipsTheWaitUnderTheSamePolicy()
        {
            CatalogUpdate bios = SmartTestKit.F(UpdateKind.Bios, "B", "BIOS", null, Severity.Recommended).Update;
            CatalogUpdate drv = SmartTestKit.F(UpdateKind.Driver, "D", "Driver", null, Severity.Recommended).Update;
            T.Check(SmartSecurityRules.Skips(Sec(true, true), bios), "BIOS, needs it, policy on");
            T.Check(!SmartSecurityRules.Skips(Sec(false, true), bios), "the policy SecurityFixesSkipWait is off");
            T.Check(!SmartSecurityRules.Skips(Sec(true, false), bios), "the PC does not need it");
            T.Check(!SmartSecurityRules.Skips(Sec(true, true), drv), "a driver is not the BIOS");
            T.Check(!SmartSecurityRules.Skips(null, bios) && !SmartSecurityRules.Skips(Sec(true, true), null), "nulls");
            T.Equal("Security fix (Secure Boot certificates)", SmartSecurityRules.Label(Sec(true, true), bios), "the reason");
            T.Check(SmartSecurityRules.IsSecurityText(SmartSecurityRules.Label(Sec(true, true), bios)), "counts as security text");
        }

        public static void TestPlannerCutsTheBiosWaitToTheEarlyRing()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Kinds = SmartSettingsReader.ParseKinds("driver,firmware,bios,software,dock,other");
            DateTime now = new DateTime(2026, 12, 16, 10, 0, 0);
            UpdateFinding f = SmartTestKit.F(UpdateKind.Bios, "B", "BIOS", new DateTime(2026, 12, 15), Severity.Recommended);
            SmartPlan wait = SmartPlanner.Plan(new List<UpdateFinding> { f }, s, new SmartState(), SmartTestKit.Sig(now), new DeviceInfo(), Sec(false, true));
            T.Equal(WaitReason.RingWait, wait.Items[0].Reason, "without the policy the Broad ring waits");
            SmartPlan p = SmartPlanner.Plan(new List<UpdateFinding> { f }, s, new SmartState(), SmartTestKit.Sig(now), new DeviceInfo(), Sec(true, true));
            T.Check(p.Items[0].Text.Contains("Secure Boot certificates"), "the reason in the plan: " + p.Items[0].Text);
            T.Check(p.Items[0].Reason != WaitReason.RingWait || p.Items[0].Text.Contains("Early ring"), "BIOS waits at most as long as the Early ring: " + p.Items[0].Text);
            // Not before the Early ring's wait is over: a BIOS released today still waits for it.
            UpdateFinding fresh = SmartTestKit.F(UpdateKind.Bios, "B2", "BIOS", now.Date, Severity.Recommended);
            p = SmartPlanner.Plan(new List<UpdateFinding> { fresh }, s, new SmartState(), SmartTestKit.Sig(now), new DeviceInfo(), Sec(true, true));
            T.Check(p.Items[0].Reason == WaitReason.RingWait && p.Items[0].Text.Contains("Early ring"), "a fresh BIOS still waits as the Early ring does: " + p.Items[0].Text);
        }

        // ---------- the command line ----------

        sealed class Out
        {
            public List<string> Lines = new List<string>();
            public string Text { get { return string.Join("\n", Lines.ToArray()); } }
        }

        static int Cli(string[] args, string fixture, Out o, string[] written)
        {
            Func<ISecureBootCertSource> old = SecureBootCertService.SourceFactory;
            try
            {
                SecureBootCertService.SourceFactory = delegate { return SbcFakeSource.FromFixture(fixture); };
                CliDeps deps = new CliDeps();
                deps.Version = "1.4.0";
                deps.Now = delegate { return new DateTime(2026, 12, 18, 9, 30, 0); };
                if (written != null) deps.WriteFile = delegate (string f, string t) { written[0] = f; written[1] = t; };
                deps.Stdout = delegate (string line) { o.Lines.Add(line); };
                return PatchCli.Run(args, deps);
            }
            finally { SecureBootCertService.SourceFactory = old; }
        }

        public static void TestCommandLineParse()
        {
            CliArgs a = PatchCli.Parse(new string[] { "/secureboot" });
            T.Check(a.Error == null && a.Mode == CliMode.SecureBoot, "mode");
            a = PatchCli.Parse(new string[] { "/secureboot", "/json" });
            T.Equal("-", a.JsonFile, "/json alone goes to the console");
            a = PatchCli.Parse(new string[] { "--SecureBoot", "/json", "out.json" });
            T.Check(a.Mode == CliMode.SecureBoot && a.JsonFile == "out.json", "a file");
            T.Check(PatchCli.Parse(new string[] { "/secureboot", "/scan" }).Error != null, "two modes");
            T.Check(Cli_Handles("/secureboot") && Cli_Handles("-secureboot") && Cli_Handles("--SECUREBOOT"), "the program door knows it");
            T.Check(PatchCli.Usage().Contains("/secureboot"), "help mentions it");
        }

        static bool Cli_Handles(string a) { return PatchVice.Cli.Handles(new string[] { a }); }

        public static void TestCommandLineExitCodesAndText()
        {
            Out o = new Out();
            T.Equal(0, Cli(new string[] { "/secureboot" }, "updated.txt", o, null), "updated: 0");
            T.Check(o.Text.Contains("Secure Boot certificates: Updated") && o.Text.Contains("in place"), "text: " + o.Text);
            o = new Out();
            T.Equal(1, Cli(new string[] { "/secureboot" }, "stuck-4004.txt", o, null), "needs BIOS: 1");
            T.Check(o.Text.Contains("This PC needs a newer BIOS before the 2023 Secure Boot certificates can be added."), "the sentence: " + o.Text);
            T.Check(o.Text.Contains("Steps: KEK failed, DB done, boot manager done"), "steps: " + o.Text);
            T.Check(o.Text.Contains("AvailableUpdates: 0x4004"), "the facts: " + o.Text);
            T.Equal(0, Cli(new string[] { "/secureboot" }, "legacy-bios.txt", new Out(), null), "legacy: 0");
            T.Equal(0, Cli(new string[] { "/secureboot" }, "secureboot-off.txt", new Out(), null), "off: 0");
            T.Equal(1, Cli(new string[] { "/secureboot" }, "not-started.txt", new Out(), null), "not started: 1");
            T.Equal(1, Cli(new string[] { "/secureboot" }, "error.txt", new Out(), null), "error: 1");
            T.Equal(1, Cli(new string[] { "/secureboot" }, "old-windows.txt", new Out(), null), "unknown: 1");
        }

        public static void TestCommandLineJson()
        {
            Out o = new Out();
            T.Equal(1, Cli(new string[] { "/secureboot", "/json" }, "stuck-4004.txt", o, null), "exit");
            bool complete;
            Dictionary<string, object> d = Json.Parse(o.Text, out complete) as Dictionary<string, object>;
            T.Check(complete && d != null, "valid JSON on the console");
            T.Equal("secureboot", Json.Get(d, "mode"), "mode");
            T.Equal("bios", Json.Get(d, "status"), "status code");
            T.Equal("NeedsBios", Json.Get(d, "statusName"), "status name");
            T.Equal("Needs BIOS", Json.Get(d, "label"), "label");
            T.Equal(1L, Json.Long(Json.Get(d, "schema")), "schema");
            T.Equal("0x4004", Json.Get(d, "availableUpdates"), "AvailableUpdates");
            T.Equal("2026-12-18T09:30:00", Json.Get(d, "time"), "time");
            Dictionary<string, object> steps = Json.Get(d, "steps") as Dictionary<string, object>;
            T.Check(steps != null && (string)Json.Get(steps, "kek") == "failed" && (string)Json.Get(steps, "db") == "done" && (string)Json.Get(steps, "bootManager") == "done", "steps");
            List<object> ev = Json.Get(d, "events") as List<object>;
            T.Check(ev != null && ev.Count == 3, "events");
            T.Check(((string)Json.Get(d, "nextAction")).Length > 0 && (bool)Json.Get(d, "managedByPolicy") == false, "next action, not managed");
            string[] written = new string[2];
            o = new Out();
            Cli(new string[] { "/secureboot", "/json", "x.json" }, "updated.txt", o, written);
            T.Equal("x.json", written[0], "file name");
            T.Check(written[1].Contains("\"status\": \"upd\""), "file content");
            T.Check(o.Text.Contains("Secure Boot certificates: Updated"), "the table is printed beside the file");
        }

        public static void TestCommandLineSwitchedOffByPolicy()
        {
            Func<string, object> old = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return n == "SecureBootCertCheck" ? (object)0 : null; };
                Out o = new Out();
                T.Equal(0, Cli(new string[] { "/secureboot" }, "stuck-4004.txt", o, null), "exit 0");
                T.Check(o.Text.Contains("switched off by your administrator"), "says why: " + o.Text);
            }
            finally { Policy.Source = old; }
        }

        public static void TestTableAndJsonWithTheBiosVersion()
        {
            SecureBootCertResult r = SbcFixtures.Check("stuck-4004.txt");
            r.State = SecureBootCertRules.WithBios(r.State, "1.18.0");
            T.Check(SecureBootCertService.Table(r).Contains("Next: Install BIOS 1.18.0, then the certificates can be applied."), "table");
            bool complete;
            Dictionary<string, object> d = Json.Parse(SecureBootCertService.Json(r, "1.4.0", DateTime.Now), out complete) as Dictionary<string, object>;
            T.Equal("1.18.0", Json.Get(d, "biosVersion"), "json");
            T.Equal("Install BIOS 1.18.0, then the certificates can be applied.", Json.Get(d, "nextAction"), "json next action");
        }

        // ---------- the demo ----------

        public static void TestDemoSourceGivesNeedsBios()
        {
            string old = DemoSecureBootSource.Which;
            try
            {
                foreach (string w in new string[] { "bios", "updated", "none", "prog" })
                {
                    DemoSecureBootSource.Which = w;
                    SecureBootCertResult r = SecureBootCertService.Check(new DemoSecureBootSource(), true, null);
                    T.Equal(w == "bios" ? SecureBootCertStatus.NeedsBios : w == "updated" ? SecureBootCertStatus.Updated : w == "none" ? SecureBootCertStatus.NotStarted : SecureBootCertStatus.InProgress, r.State.Status, "demo " + w);
                }
            }
            finally { DemoSecureBootSource.Which = old; }
        }

        public static void TestUiWords()
        {
            SecureBootCertState s = SecureBootCertRules.WithBios(SbcFixtures.Check("stuck-4004.txt").State, "1.18.0");
            string m = SecureBootCertUi.Message(s, true);
            T.Check(m.Contains("Needs BIOS") && m.Contains("Steps: KEK failed") && m.Contains("Install BIOS 1.18.0"), "message: " + m);
            T.Check(!SecureBootCertUi.Message(s, false).Contains("Steps:"), "no steps on Home");
            T.Equal(Chips.Warn, SecureBootCertUi.Tone(s), "warn");
            T.Equal(Chips.Good, SecureBootCertUi.Tone(SbcFixtures.Check("updated.txt").State), "good");
            T.Equal(Chips.Bad, SecureBootCertUi.Tone(SbcFixtures.Check("error.txt").State), "bad");
            T.Equal(Chips.Accent, SecureBootCertUi.Tone(SbcFixtures.Check("secureboot-off.txt").State), "accent");
            T.Check(!SecureBootCertUi.Message(SbcFixtures.Check("updated.txt").State, true).Contains("Nothing to do"), "updated: no next action line");
        }
    }
}
