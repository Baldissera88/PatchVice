namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class FleetHoldMergeTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 17, 30, 0);

        static HoldFeedEntry E(string key, string reason, DateTime? until)
        {
            HoldFeedEntry e = new HoldFeedEntry(); e.Key = key; e.Reason = reason; e.Until = until; return e;
        }

        static PlannedUpdate Plan(SmartSettings s, SmartState st, string id)
        {
            SmartSignals g = SmartTestKit.Sig(Now);
            return SmartTestKit.One(s, st ?? SmartTestKit.Ran(Now.AddDays(-1)), g, SmartTestKit.Drv(id, Now.AddDays(-60)));
        }

        public static void TestFeedHoldStopsAnInstall()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            PlannedUpdate p = Plan(s, null, "ABC123");
            T.Equal(SmartAction.InstallNow, p.Action, "without the feed it installs");
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { E("dell:abc123", "failed on 3 of 12 Pilot PCs", null) }, Now.ToUniversalTime());
            p = Plan(s, null, "ABC123");
            T.Equal(WaitReason.Held, p.Reason, "held");
            T.Equal(SmartAction.Wait, p.Action, "waits");
            T.Equal("Held by fleet: failed on 3 of 12 Pilot PCs. It is not installed.", p.Text, "plan text");
            T.Equal(WaitReason.None, Plan(s, null, "OTHER").Reason, "another update is not held");
        }

        public static void TestFeedMatchesByIdAndIgnoresCase()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { E("ABC123", "x", null) }, Now.ToUniversalTime());
            T.Equal(WaitReason.Held, Plan(s, null, "abc123").Reason, "the id alone, any case");
        }

        public static void TestEndedHoldAndNoFeed()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { E("dell:abc123", "x", Now.ToUniversalTime().AddHours(-1)) }, Now.ToUniversalTime());
            T.Equal(WaitReason.None, Plan(s, null, "ABC123").Reason, "an ended hold is ignored");
            T.Equal(0, FleetHoldMerge.Count(s), "none kept");
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { E("dell:abc123", "x", null) }, Now.ToUniversalTime());
            FleetHoldMerge.Apply(s, null, Now.ToUniversalTime());
            T.Equal(WaitReason.None, Plan(s, null, "ABC123").Reason, "a new Apply replaces the old one");
        }

        public static void TestFeedOnlyAddsHolds()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Holds.Add("dell:abc123");
            s.Holds.Add("thunder");
            SmartState st = SmartTestKit.Ran(Now.AddDays(-1));
            st.LocalHolds.Add("dell:local1");
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { E("dell:other", "x", null) }, Now.ToUniversalTime());
            T.Equal(2, s.Holds.Count, "the policy holds are not changed");
            T.Equal(1, st.LocalHolds.Count, "the local holds are not changed");
            T.Equal("Held by your administrator. It is not installed.", Plan(s, st, "ABC123").Text, "a policy hold keeps its own text");
            T.Equal(WaitReason.Held, Plan(s, st, "local1").Reason, "a local hold still holds");
            T.Equal(WaitReason.Held, Plan(s, st, "other").Reason, "the feed hold holds");
            // A feed that holds nothing, or tries to name something that is not held, never releases anything.
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { E("dell:release-abc123", "release", null) }, Now.ToUniversalTime());
            T.Equal(WaitReason.Held, Plan(s, st, "ABC123").Reason, "a policy hold stays");
            FleetHoldMerge.Apply(s, null, Now.ToUniversalTime());
            T.Equal(WaitReason.Held, Plan(s, st, "ABC123").Reason, "no feed: policy hold stays");
        }

        public static void TestSummaryNamesTheFleet()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Holds.Add("dell:p1");
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { E("dell:f1", "x", null) }, Now.ToUniversalTime());
            SmartPlan plan = SmartTestKit.Plan(s, SmartTestKit.Ran(Now.AddDays(-1)), SmartTestKit.Sig(Now),
                SmartTestKit.Drv("P1", Now.AddDays(-60)), SmartTestKit.Drv("F1", Now.AddDays(-60)));
            T.Check(plan.Summary.Contains("2 are held (1 by the fleet)."), "summary: " + plan.Summary);
            SmartSettings s2 = SmartTestKit.S(Ring.Broad);
            s2.Holds.Add("dell:p1");
            plan = SmartTestKit.Plan(s2, SmartTestKit.Ran(Now.AddDays(-1)), SmartTestKit.Sig(Now), SmartTestKit.Drv("P1", Now.AddDays(-60)));
            T.Check(plan.Summary.Contains("1 is held.") && !plan.Summary.Contains("fleet"), "summary without the fleet is as before: " + plan.Summary);
        }

        public static void TestApplyFeedStep()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            List<string> logs = new List<string>();
            HoldFeedResult r = new HoldFeedResult();
            r.Source = "fresh";
            r.Holds.Add(E("dell:abc123", "x", null));
            T.Check(FleetHoldMerge.ApplyFeed(s, delegate { return r; }, Now, delegate (string t) { logs.Add(t); }) == r, "result returned");
            T.Equal(1, FleetHoldMerge.Count(s), "merged");
            T.Equal(1, logs.Count, "one log line");
            T.Check(FleetHoldMerge.ApplyFeed(s, delegate { throw new InvalidOperationException("boom"); }, Now, delegate (string t) { logs.Add(t); }) == null, "a feed that throws is not fatal");
            T.Check(FleetHoldMerge.ApplyFeed(s, null, Now, null) == null, "no feed function: nothing");
        }

        // The agent reads the feed once per run, merges it, and its status says what is held.
        public static void TestAgentReadsFeedOncePerRun()
        {
            int reads = 0;
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            Func<HoldFeedResult> read = delegate { reads++; HoldFeedResult r = new HoldFeedResult(); r.Holds.Add(E("dell:abc123", "failed on 2 of 5 Pilot PCs", null)); return r; };
            FleetHoldMerge.ApplyFeed(s, read, Now, null);
            Plan(s, null, "ABC123"); Plan(s, null, "ABC123");
            T.Equal(1, reads, "one read, however many plans");
        }

        // PV1: hf= and hi= before sum=, the line fits 2048 characters, and the oldest entries go first.
        public static void TestPv1RoundTrip()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Pilot"; s.Schedule = "Weekly"; s.On = true; s.Summary = "All good.";
            s.FailedKeys = new List<string> { "lenovo:n3xgt12w", "dell:abc" };
            s.InstalledKeys = new List<string> { "hp:sp1" };
            string line = Pv1.Line(s);
            T.Check(line.Contains("|hf=lenovo:n3xgt12w,dell:abc|hi=hp:sp1|sum=All good."), "fields before sum: " + line);
            Pv1Status r = Pv1.ParseLine(line);
            T.Equal("lenovo:n3xgt12w,dell:abc", string.Join(",", r.FailedKeys.ToArray()), "hf back");
            T.Equal("hp:sp1", string.Join(",", r.InstalledKeys.ToArray()), "hi back");
            T.Equal("All good.", r.Summary, "summary back");
            Pv1Status old = Pv1.ParseLine("PV1|ring=Pilot|sched=Weekly|on=1|waiting=0|installed=0|held=0|restart=0|deadline=|health=0|run=|err=|sum=x");
            T.Check(old.FailedKeys == null && old.InstalledKeys == null, "an older line has none");
            s.FailedKeys = new List<string>(); s.InstalledKeys = new List<string>();
            r = Pv1.ParseLine(Pv1.Line(s));
            T.Check(r.FailedKeys != null && r.FailedKeys.Count == 0 && r.InstalledKeys.Count == 0, "empty lists are reported as empty, not as missing");
            r = Pv1.ParseLine("PV1|ring=Pilot|hf=bad key,ok:1,|hi=" + new string('a', 3000));
            T.Check(r == null, "a line over the limit is refused");
            r = Pv1.ParseLine("PV1|ring=Pilot|hf=bad key,ok:1,x:2|hi=a:b:c");
            T.Equal("ok:1,x:2", string.Join(",", r.FailedKeys.ToArray()), "bad keys are dropped when reading");
            T.Equal(0, r.InstalledKeys.Count, "a key with two colons is dropped");
        }

        public static void TestPv1LineFitsAndKeepsRoom()
        {
            Pv1Status s = new Pv1Status();
            s.Ring = "Early"; s.Schedule = "Weekly"; s.On = true; s.Error = new string('e', 160);
            s.Conflicts = new List<string> { SmartConflicts.WindowsUpdateDrivers, SmartConflicts.DellCommandUpdate };
            s.Cves = 3; s.Bios = 1;
            s.Summary = new string('s', 2000);
            s.FailedKeys = new List<string>(); s.InstalledKeys = new List<string>();
            for (int i = 0; i < 8; i++) { s.FailedKeys.Add("vendor:" + new string((char)('a' + i), 70)); s.InstalledKeys.Add("vendor:" + new string((char)('k' + i), 70)); }
            string line = Pv1.Line(s);
            T.Check(line.Length <= SmartRollout.MaxLine, "line is at most " + SmartRollout.MaxLine + ": " + line.Length);
            Pv1Status r = Pv1.ParseLine(line);
            T.Check(r != null, "it still reads");
            T.Check(r.FailedKeys.Count > 0 && r.FailedKeys.Count <= 8, "some failed keys kept: " + r.FailedKeys.Count);
            T.Equal(s.FailedKeys[0], r.FailedKeys[0], "the newest is kept, the oldest go first");
            T.Equal(8, r.InstalledKeys.Count, "eight installed keys");
            T.Check(r.Summary.Length >= 60, "the summary keeps room: " + r.Summary.Length);
            int head = line.IndexOf("|sum=", StringComparison.Ordinal);
            T.Check(SmartRollout.MaxLine - head >= 60, "at least 60 characters stay free for sum= and other fields: " + (SmartRollout.MaxLine - head));
            // More keys than a line can carry (a line with other fields that fill 1900 characters): whole entries go, the oldest first.
            s.Error = ""; s.Conflicts = null;
            Pv1Status big = new Pv1Status();
            big.Ring = "Early"; big.On = true;
            big.FailedKeys = s.FailedKeys; big.InstalledKeys = s.InstalledKeys;
            big.Error = new string('e', 160);
            T.Check(Pv1.Line(big).Length <= SmartRollout.MaxLine, "stays under the limit");
            T.Equal("vendor:" + new string('a', 70) + "," + "vendor:" + new string('b', 70), FleetHoldKeys.Fit(s.FailedKeys, 2 * 78 + 1), "Fit drops the oldest whole entries");
        }

        public static void TestScriptMatchesLine()
        {
            string script = SmartRollout.StatusScript();
            T.Check(script.Contains("'FailedKeys'") && script.Contains("'InstalledKeys'"), "the script reads the two values");
            int hf = script.IndexOf("'|hf='", StringComparison.Ordinal), hi = script.IndexOf("'|hi='", StringComparison.Ordinal);
            int sum = script.IndexOf("$head += '|sum='", StringComparison.Ordinal);
            T.Check(hf > 0 && hi > hf && sum > hi, "hf and hi come before sum");
            T.Check(script.Contains("-notmatch '^[a-z0-9._-]+:[a-z0-9._-]+$'"), "the script checks keys like FleetHoldKeys.Clean");
            T.Check(script.Contains("$out.Count -ge 8"), "at most 8");
        }

        public static void TestCsvHasTheColumns()
        {
            SmartDevice d = new SmartDevice();
            d.Name = "PC1";
            d.Status = new Pv1Status();
            d.Status.Ring = "Pilot";
            d.Status.FailedKeys = new List<string> { "dell:a", "hp:b" };
            d.Status.InstalledKeys = new List<string> { "dell:c" };
            string csv = SmartFleet.Csv(new List<SmartDevice> { d }, ",", Now);
            T.Check(csv.Contains("Failed updates (14 days),Installed updates (14 days)"), "headers");
            T.Check(csv.Contains("dell:a hp:b,dell:c,"), "cells: " + csv);
        }
    }
}
