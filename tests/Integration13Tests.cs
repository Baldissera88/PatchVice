namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    // 1.3 integration: the planner with security fixes and BIOS settings, the PV1 fields, the Fleet columns.
    public static class Integration13Tests
    {
        static SmartSecurity Sec(UpdateFinding f, double cvss, bool kev, bool skip)
        {
            SmartSecurity s = new SmartSecurity();
            s.SkipWait = skip;
            s.Map = new AdvisoryMap();
            Advisory a = new Advisory();
            a.Id = "CVE-2026-1234"; a.Cves.Add("CVE-2026-1234"); a.Cvss = cvss; a.KnownExploited = kev;
            s.Map.ByUpdate[SmartKeys.Of(f.Update)] = new List<Advisory> { a };
            return s;
        }

        static PlannedUpdate Plan(SmartSettings s, DateTime now, UpdateFinding f, SmartSecurity sec)
        {
            SmartPlan p = SmartPlanner.Plan(new List<UpdateFinding> { f }, s, new SmartState(), SmartTestKit.Sig(now), new DeviceInfo(), sec);
            return p.Items[0];
        }

        public static void TestSkipWaitForDriversFirmwareDockSoftware()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Kinds = SmartSettingsReader.ParseKinds("driver,firmware,bios,software,dock,other");
            DateTime rel = new DateTime(2026, 12, 15);
            DateTime now = new DateTime(2026, 12, 16, 10, 0, 0);
            UpdateKind[] kinds = { UpdateKind.Driver, UpdateKind.Dock, UpdateKind.Software, UpdateKind.Firmware };
            foreach (UpdateKind k in kinds)
            {
                UpdateFinding f = SmartTestKit.F(k, "s", "Thing", rel, Severity.Recommended);
                PlannedUpdate off = Plan(s, now, f, Sec(f, 9.8, false, false));
                T.Equal(WaitReason.RingWait, off.Reason, k + " waits without the policy");
                PlannedUpdate on = Plan(s, now, f, Sec(f, 9.8, false, true));
                T.Check(on.Reason != WaitReason.RingWait, k + " skips the ring wait with the policy");
                T.Check(on.Text.Contains("Security fix (CVE-2026-1234, CVSS 9.8): no ring wait."), k + " says why: " + on.Text);
            }
            UpdateFinding kev = SmartTestKit.F(UpdateKind.Driver, "k", "Thing", rel, Severity.Recommended);
            T.Check(Plan(s, now, kev, Sec(kev, 1.0, true, true)).Text.Contains("known exploited"), "known exploited is the reason");
            UpdateFinding low = SmartTestKit.F(UpdateKind.Driver, "l", "Thing", rel, Severity.Recommended);
            T.Equal(WaitReason.RingWait, Plan(s, now, low, Sec(low, 8.9, false, true)).Reason, "below the threshold: waits");
            SmartSecurity t7 = Sec(low, 8.9, false, true);
            t7.Cvss = 8;
            T.Check(Plan(s, now, low, t7).Reason != WaitReason.RingWait, "threshold 8: skips");
            T.Check(Plan(s, now, low, null).Reason == WaitReason.RingWait, "no security facts: as in 1.2");
        }

        public static void TestBiosSkipsOnlyDownToTheEarlyRing()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            DateTime rel = new DateTime(2026, 12, 1);
            UpdateFinding f = SmartTestKit.F(UpdateKind.Bios, "b", "BIOS 1.2", rel, Severity.Recommended);
            f.Update.RebootRequired = true;
            // Broad waits 30 days, Early 14.
            PlannedUpdate p = Plan(s, new DateTime(2026, 12, 14, 10, 0, 0), f, Sec(f, 9.8, true, true));
            T.Equal(WaitReason.RingWait, p.Reason, "day 13: still waits");
            T.Equal(rel.AddDays(14), p.NotBefore, "until the Early ring's day 14");
            T.Check(p.Text.Contains("waits only as long as the Early ring"), "says so: " + p.Text);
            p = Plan(s, new DateTime(2026, 12, 15, 10, 0, 0), f, Sec(f, 9.8, true, true));
            T.Check(p.Reason != WaitReason.RingWait, "day 14: past the ring wait");
            // The restart rules stay: a BIOS needs a restart, so outside the window it waits for the window.
            T.Check(p.Reason == WaitReason.RestartWindow || p.Action == SmartAction.InstallNow, "restart rules still decide");
            // Pilot: no wait at all, nothing to cut.
            SmartSettings pilot = SmartTestKit.S(Ring.Pilot);
            p = Plan(pilot, new DateTime(2026, 12, 2, 10, 0, 0), f, Sec(f, 9.8, true, true));
            T.Check(!p.Text.Contains("Security fix"), "nothing to skip: no reason shown");
        }

        public static void TestSecurityNeverBeatsHoldsOrRestartRules()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Holds.Add("h1");
            DateTime rel = new DateTime(2026, 12, 15);
            DateTime now = new DateTime(2026, 12, 16, 10, 0, 0);
            UpdateFinding f = SmartTestKit.F(UpdateKind.Driver, "h1", "Thing", rel, Severity.Recommended);
            T.Equal(WaitReason.Held, Plan(s, now, f, Sec(f, 9.8, true, true)).Reason, "held stays held");
            SmartSettings s2 = SmartTestKit.S(Ring.Broad);
            UpdateFinding fw = SmartTestKit.F(UpdateKind.Firmware, "fw", "Thing firmware", rel, Severity.Recommended);
            SmartSignals g = SmartTestKit.Sig(now);
            g.UserBusy = true;
            SmartPlan p = SmartPlanner.Plan(new List<UpdateFinding> { fw }, s2, new SmartState(), g, new DeviceInfo(), Sec(fw, 9.8, true, true));
            T.Check(p.Items[0].Action == SmartAction.Wait && p.Items[0].Reason != WaitReason.RingWait, "gates still apply (" + p.Items[0].Reason + ")");
            SmartState st = new SmartState();
            st.RestartPendingSince = now.AddHours(-1);
            st.RestartDeadline = now.AddHours(30);
            p = SmartPlanner.Plan(new List<UpdateFinding> { fw }, s2, st, SmartTestKit.Sig(now), new DeviceInfo(), Sec(fw, 9.8, true, true));
            T.Equal(WaitReason.RestartAlreadyPending, p.Items[0].Reason, "a pending restart still holds restart updates");
            T.Equal(st.RestartDeadline.Value, p.RestartDeadline.Value, "the deadline is the same");
        }

        public static void TestBiosSettingsLineInThePlan()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            SmartSecurity sec = new SmartSecurity();
            sec.BiosChanges = 2; sec.BiosEnforce = true;
            SmartPlan p = SmartPlanner.Plan(new List<UpdateFinding>(), s, new SmartState(), SmartTestKit.Sig(new DateTime(2026, 12, 16, 10, 0, 0)), new DeviceInfo(), sec);
            T.Check(p.Summary.Contains("BIOS settings: 2 changes at the next restart."), "enforced: restart item: " + p.Summary);
            sec.BiosChanges = 1; sec.BiosEnforce = false;
            p = SmartPlanner.Plan(new List<UpdateFinding>(), s, new SmartState(), SmartTestKit.Sig(new DateTime(2026, 12, 16, 10, 0, 0)), new DeviceInfo(), sec);
            T.Check(p.Summary.Contains("BIOS settings: 1 differs from the policy (report only)."), "not enforced: only said: " + p.Summary);
            sec.BiosChanges = 0;
            p = SmartPlanner.Plan(new List<UpdateFinding>(), s, new SmartState(), SmartTestKit.Sig(new DateTime(2026, 12, 16, 10, 0, 0)), new DeviceInfo(), sec);
            T.Equal("Nothing to install.", p.Summary, "no settings, no line");
        }

        public static void TestPv1CarriesCvesAndBios()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Early"; s.On = true; s.Summary = "All good.";
            string plain = Pv1.Line(s);
            T.Check(!plain.Contains("cves=") && !plain.Contains("bios="), "no keys when not known (an older line stays the same)");
            s.Cves = 3; s.Bios = 2;
            string line = Pv1.Line(s);
            T.Check(line.Contains("|cves=3|bios=2|sum=All good."), "before sum: " + line);
            Pv1Status back = Pv1.Parse(line);
            T.Equal(3, back.Cves, "cves back");
            T.Equal(2, back.Bios, "bios back");
            s.Bios = null;
            T.Check(Pv1.Line(s).Contains("|cves=3|sum=") && !Pv1.Line(s).Contains("bios="), "bios only when a policy exists");
            Pv1Status old = Pv1.Parse("PV1|ring=Early|on=1|sum=x");
            T.Check(old.Cves == null && old.Bios == null, "an older line has neither");
            Pv1Status unk = Pv1.Parse("PV1|ring=Early|future=1|cves=4|bios=x|bios=9|sum=y");
            T.Equal(4, unk.Cves, "unknown keys are ignored, cves read");
            T.Check(unk.Bios == null, "a bad number is dropped, the first key counts");
            s.Cves = 100000; s.Bios = 100000;
            s.Summary = new string('x', 5000);
            T.Check(Pv1.Line(s).Length <= SmartRollout.MaxLine, "stays under 2048 characters");
        }

        public static void TestStatusScriptReadsCvesAndBios()
        {
            string script = SmartRollout.StatusScript();
            T.Check(script.Contains("'Cves'") && script.Contains("'BiosDiffering'"), "reads both values");
            T.Check(script.Contains("'|cves=' + $cves") && script.Contains("'|bios=' + $bios"), "writes both keys");
            int conf = script.IndexOf("'|conflicts='", StringComparison.Ordinal);
            int cves = script.IndexOf("'|cves='", StringComparison.Ordinal);
            int sum = script.IndexOf("$head += '|sum='", StringComparison.Ordinal);
            T.Check(conf > 0 && cves > conf && sum > cves, "order: conflicts, cves, bios, sum");
            T.Check(script.Contains("function Get-Known"), "a value of -1 or a missing one is left out");
            SmartStatus st = new SmartStatus();
            st.Ring = Ring.Early;
            SmartSecurityStatus.Set(st, 4, null);
            Dictionary<string, object> v = SmartStatusWriter.Values(st, new SmartState(), new DateTime(2026, 12, 16), RestartSchedule.Weekly);
            T.Equal(4, v["Cves"], "registry cves");
            T.Equal(-1, v["BiosDiffering"], "registry bios not known");
            SmartSecurityStatus.Set(st, null, 0);
            v = SmartStatusWriter.Values(st, new SmartState(), new DateTime(2026, 12, 16), RestartSchedule.Weekly);
            T.Equal(-1, v["Cves"], "cves not known");
            T.Equal(0, v["BiosDiffering"], "no BIOS setting differs");
        }

        public static void TestFleetSmartBiosColumnAndCsv()
        {
            SmartDevice a = new SmartDevice { Name = "A", Status = Pv1.Parse("PV1|ring=Early|bios=2|cves=1|sum=x") };
            SmartDevice b = new SmartDevice { Name = "B", Status = Pv1.Parse("PV1|ring=Early|bios=0|sum=x") };
            SmartDevice c = new SmartDevice { Name = "C", Status = Pv1.Parse("PV1|ring=Early|sum=x") };
            SmartDevice d = new SmartDevice { Name = "D" };
            T.Equal("2 differ", SmartFleet.BiosText(a), "differs");
            T.Equal("OK", SmartFleet.BiosText(b), "ok");
            T.Equal("", SmartFleet.BiosText(c), "no policy");
            T.Equal("", SmartFleet.BiosText(d), "no status");
            T.Check(SmartFleet.Compare(a, b, 8, false) > 0, "sort by the column");
            string csv = SmartFleet.Csv(new List<SmartDevice> { a, c }, ",", DateTime.Now);
            T.Check(csv.Contains(",2,1,"), "csv has both numbers");
        }

        public static void TestFleetSecurityTexts()
        {
            AdvisorySeenStore store = DemoFleetSecurity.Store();
            FleetResult fleet = DemoFleet.Fleet();
            List<AdvisoryExposure> l = AdvisoryExposureCalc.Compute(fleet.Models, store);
            T.Check(l.Count >= 3, "advisories found: " + l.Count);
            T.Check(l[0].KnownExploited, "known exploited first");
            string[] row = FleetSecurity.Row(l[0]);
            T.Equal(6, row.Length, "six columns");
            T.Check(row[3].StartsWith("At most "), "at most wording: " + row[3]);
            T.Check(row[2] == "Known exploited", "kev column");
            T.Check(FleetSecurity.Summary(l, true).Contains("at most"), "summary says at most");
            T.Check(FleetSecurity.Summary(null, false).Contains("Read the fleet"), "no fleet yet");
            T.Check(FleetSecurity.Note.StartsWith("At most"), "the note explains");
            string csv = FleetSecurity.Csv(l, ',');
            T.Check(csv.StartsWith("Advisory,Score,Known exploited"), "csv header");
            T.Check(csv.Split('\n').Length > 3, "csv rows");
        }
    }
}
