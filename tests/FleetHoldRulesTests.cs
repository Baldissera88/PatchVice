namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    public static class FleetHoldRulesTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);

        static FleetHoldDevice Dev(string name, string ring, string failed, string installed)
        {
            FleetHoldDevice d = new FleetHoldDevice();
            d.Name = name; d.Ring = ring;
            d.Failed = failed == null ? null : FleetHoldKeys.ParseList(failed);
            d.Installed = installed == null ? null : FleetHoldKeys.ParseList(installed);
            d.LastReportUtc = Now.AddHours(-3);
            return d;
        }

        static FleetHoldOptions Opt() { FleetHoldOptions o = new FleetHoldOptions(); o.Now = Now; return o; }

        static List<FleetHoldDevice> Pilot(int ok, int bad, string key)
        {
            List<FleetHoldDevice> l = new List<FleetHoldDevice>();
            for (int i = 0; i < ok; i++) l.Add(Dev("P" + i, "Pilot", "", key));
            for (int i = 0; i < bad; i++) l.Add(Dev("F" + i, "Pilot", key, ""));
            return l;
        }

        static FleetHoldDecision One(List<FleetHoldDevice> l, FleetHoldOptions o, params FleetHoldOverride[] ov)
        {
            List<FleetHoldDecision> d = FleetHoldRules.Decide(l, o, ov);
            return d.Count == 0 ? null : d[0];
        }

        public static void TestKeys()
        {
            T.Equal("lenovo:n3xgt12w", FleetHoldKeys.Make("Lenovo", "N3XGT12W"), "key is lower case");
            T.Check(FleetHoldKeys.Make("Dell", "") == null, "no id, no key");
            T.Check(FleetHoldKeys.Clean("a b:c") == null, "space refused");
            T.Check(FleetHoldKeys.Clean("a:b:c") == null, "two colons refused");
            T.Check(FleetHoldKeys.Clean(":x") == null && FleetHoldKeys.Clean("x:") == null, "empty side refused");
            T.Check(FleetHoldKeys.Clean("dell:a|b") == null, "bar refused");
            T.Check(FleetHoldKeys.Clean("dell:" + new string('a', 90)) == null, "long key refused");
            List<string> l = FleetHoldKeys.ParseList("dell:a,dell:a,bad key,hp:b,x:1,x:2,x:3,x:4,x:5,x:6,x:7");
            T.Equal(8, l.Count, "at most 8 keys");
            T.Equal("dell:a", l[0], "first key");
            T.Equal("hp:b", l[1], "no repeats, bad ones dropped");
            T.Equal("dell:a,hp:b", FleetHoldKeys.Fit(l, 11), "Fit keeps whole entries");
            T.Equal("dell:a", FleetHoldKeys.Fit(l, 10), "Fit drops the one that does not fit");
            T.Equal("", FleetHoldKeys.Fit(l, 3), "Fit with no room");
        }

        public static void TestHoldWhenFailedOnTwoPilotPcs()
        {
            FleetHoldDecision d = One(Pilot(10, 2, "lenovo:n3xgt12w"), Opt());
            T.Check(d.Hold && d.AutoHold, "2 of 12 held");
            T.Equal(12, d.Tried, "tried");
            T.Equal(2, d.Failed, "failed");
            T.Equal("failed on 2 of 12 Pilot PCs", d.Reason, "reason text");
            T.Equal("Automatic", d.Origin, "automatic");
            T.Check(d.Until.HasValue && d.Until.Value == Now.AddDays(14), "an automatic hold ends after the window");
        }

        public static void TestOneFailureIsNotEnough()
        {
            FleetHoldDecision d = One(Pilot(3, 1, "dell:abc"), Opt());
            T.Check(!d.Hold, "1 failure is below the minimum of 2");
            T.Check(d.Reason.Contains("fewer than 2 failures"), "says why: " + d.Reason);
        }

        public static void TestRateMustBeReached()
        {
            List<FleetHoldDevice> l = Pilot(30, 2, "dell:abc");
            T.Check(!One(l, Opt()).Hold, "2 of 32 is 6 percent: not held at 10 percent");
            FleetHoldOptions o = Opt(); o.FailRatePercent = 5;
            T.Check(One(l, o).Hold, "held at 5 percent");
            l = Pilot(8, 2, "dell:abc");
            T.Check(One(l, Opt()).Hold, "2 of 10 is exactly 20 percent");
            l = Pilot(18, 2, "dell:abc");
            T.Check(One(l, Opt()).Hold, "2 of 20 is exactly 10 percent: held");
            T.Check(One(Pilot(19, 2, "dell:abc"), Opt()).Hold == false, "2 of 21 is under 10 percent");
        }

        public static void TestPolicyNumbers()
        {
            Func<string, object> saved = Policy.Source;
            try
            {
                Dictionary<string, object> fake = new Dictionary<string, object>();
                Policy.Source = delegate (string n) { object v; return fake.TryGetValue(n, out v) ? v : null; };
                T.Equal(2, Policy.AutoHoldMinFailures, "default min failures");
                T.Equal(10, Policy.AutoHoldFailRatePercent, "default rate");
                fake["AutoHoldMinFailures"] = 3; fake["AutoHoldFailRatePercent"] = 25;
                FleetHoldOptions o = FleetHoldOptions.FromPolicy();
                T.Equal(3, o.MinFailures, "policy min failures");
                T.Equal(25, o.FailRatePercent, "policy rate");
                fake["AutoHoldMinFailures"] = 0; fake["AutoHoldFailRatePercent"] = 500;
                T.Equal(2, Policy.AutoHoldMinFailures, "0 falls back");
                T.Equal(10, Policy.AutoHoldFailRatePercent, "500 falls back");
                fake["AutoHoldMinFailures"] = "4";
                T.Equal(4, Policy.AutoHoldMinFailures, "text number");
            }
            finally { Policy.Source = saved; }
        }

        public static void TestOnlyPilotAndEarlyCount()
        {
            List<FleetHoldDevice> l = new List<FleetHoldDevice>();
            for (int i = 0; i < 5; i++) l.Add(Dev("B" + i, "Broad", "dell:abc", ""));
            l.Add(Dev("P1", "Pilot", "", "dell:abc"));
            FleetHoldDecision d = One(l, Opt());
            T.Check(!d.Hold, "failures on Broad do not hold");
            T.Equal(1, d.Tried, "only Pilot counted");
            T.Equal(2, d.ByRing.Count, "Broad is still shown");
            T.Check(FleetHoldsView.RingText(d).Contains("Broad 5 of 5"), "ring text " + FleetHoldsView.RingText(d));
        }

        public static void TestPilotAndEarlyAdd()
        {
            List<FleetHoldDevice> l = new List<FleetHoldDevice>();
            l.Add(Dev("P1", "Pilot", "dell:abc", ""));
            for (int i = 0; i < 4; i++) l.Add(Dev("P" + (i + 2), "Pilot", "", "dell:abc"));
            l.Add(Dev("E1", "Early", "dell:abc", ""));
            for (int i = 0; i < 9; i++) l.Add(Dev("E" + (i + 2), "Early", "", "dell:abc"));
            FleetHoldDecision d = One(l, Opt());
            T.Check(d.Hold, "1 Pilot and 1 Early failure together: 2 of 15");
            T.Equal("failed on 1 of 5 Pilot PCs and 1 of 10 Early PCs", d.Reason, "both rings in the reason");
        }

        public static void TestStaleAndMissingReportsAreLeftOut()
        {
            List<FleetHoldDevice> l = Pilot(5, 2, "dell:abc");
            foreach (FleetHoldDevice d in l) if (d.Name.StartsWith("F", StringComparison.Ordinal)) d.LastReportUtc = Now.AddDays(-20);
            T.Check(!One(l, Opt()).Hold, "PCs that have not reported for 20 days are not counted");
            l = Pilot(5, 2, "dell:abc");
            l.Add(Dev("old", "Pilot", null, null));
            T.Equal(7, One(l, Opt()).Tried, "a PC of an older agent counts for nothing");
            l.Add(Dev("noring", null, "dell:abc", ""));
            T.Equal(7, One(l, Opt()).Tried, "a PC without a ring counts for nothing");
        }

        public static void TestHoldReleaseAndPin()
        {
            List<FleetHoldDevice> l = Pilot(10, 2, "dell:abc");
            FleetHoldOverride rel = new FleetHoldOverride(); rel.Key = "dell:abc"; rel.Mode = FleetHoldOverride.Release;
            FleetHoldDecision d = One(l, Opt(), rel);
            T.Check(!d.Hold && d.AutoHold, "released: not held, though the evidence says hold");
            T.Equal("Released by you", d.Origin, "origin");
            T.Check(d.Reason.StartsWith("Released by an administrator", StringComparison.Ordinal) && d.Reason.Contains("failed on 2 of 12"), "reason keeps the evidence: " + d.Reason);

            FleetHoldOverride hold = new FleetHoldOverride(); hold.Key = "dell:good"; hold.Mode = FleetHoldOverride.Hold; hold.Note = "wait for the vendor";
            List<FleetHoldDecision> all = FleetHoldRules.Decide(l, Opt(), new FleetHoldOverride[] { hold });
            FleetHoldDecision h = all.Find(delegate (FleetHoldDecision x) { return x.Key == "dell:good"; });
            T.Check(h != null && h.Hold && h.Until == null, "held by hand: kept even though no PC mentions it, no end");
            T.Equal("Held by an administrator: wait for the vendor", h.Reason, "manual reason");

            FleetHoldOverride pin = new FleetHoldOverride(); pin.Key = "dell:abc"; pin.Mode = FleetHoldOverride.Pin; pin.PinnedHold = true; pin.PinnedText = "Pinned: failed on 2 of 12 Pilot PCs";
            List<FleetHoldDevice> better = Pilot(40, 0, "dell:abc");
            d = One(better, Opt(), pin);
            T.Check(d.Hold && d.Origin == "Pinned" && d.Until == null, "a pinned hold stays when the evidence is gone");
            T.Equal("Pinned: failed on 2 of 12 Pilot PCs", d.Reason, "pinned text");
        }

        public static void TestOrderAndFeed()
        {
            List<FleetHoldDevice> l = Pilot(10, 2, "dell:bad");
            l.AddRange(Pilot(10, 0, "dell:fine"));
            l.AddRange(Pilot(3, 1, "dell:flaky"));
            List<FleetHoldDecision> d = FleetHoldRules.Decide(l, Opt(), null);
            T.Equal("dell:bad", d[0].Key, "held first");
            T.Equal("dell:flaky", d[1].Key, "then the ones with failures");
            HoldFeed f = FleetHoldRules.ToFeed(d, Now);
            T.Equal(1, f.Holds.Count, "only held updates go in the feed");
            T.Equal("dell:bad", f.Holds[0].Key, "feed key");
            T.Check(f.Holds[0].Until.HasValue, "feed end");
            T.Equal("dell:bad\r\n", FleetHoldRules.PolicyHoldText(d), "policy text");
            string err;
            HoldFeed back = HoldFeed.Parse(f.ToJson(), out err);
            T.Check(back != null && back.Holds.Count == 1, "the writer's feed is read back: " + err);
        }

        public static void TestOverridesFile()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-holds-" + Guid.NewGuid().ToString("N"));
            try
            {
                string path = Path.Combine(dir, "x", "fleet-holds-overrides.json");
                FleetHoldOverrides o = new FleetHoldOverrides();
                FleetHoldOverride a = new FleetHoldOverride(); a.Key = "Dell:ABC"; a.Mode = FleetHoldOverride.Hold; a.Note = "why"; a.At = Now;
                FleetHoldOverride b = new FleetHoldOverride(); b.Key = "hp:z"; b.Mode = FleetHoldOverride.Pin; b.PinnedHold = true; b.PinnedText = "Pinned: x"; b.At = Now;
                o.Set(a); o.Set(b);
                o.Save(path);
                FleetHoldOverrides r = FleetHoldOverrides.Load(path);
                T.Equal(2, r.Items.Count, "two overrides back");
                T.Equal("hold", r.Find("dell:abc").Mode, "mode");
                T.Equal("why", r.Find("dell:abc").Note, "note");
                T.Check(r.Find("hp:z").PinnedHold && r.Find("hp:z").PinnedText == "Pinned: x", "pin kept");
                r.Remove("dell:abc");
                T.Equal(1, r.Items.Count, "removed");
                File.WriteAllText(path, "{ not json");
                T.Equal(0, FleetHoldOverrides.Load(path).Items.Count, "a broken file gives none");
                T.Equal(0, FleetHoldOverrides.Load(Path.Combine(dir, "missing.json")).Items.Count, "a missing file gives none");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        static HistoryEntry H(string vendor, string id, string result, DateTime at)
        {
            HistoryEntry e = new HistoryEntry(); e.Vendor = vendor; e.Id = id; e.Result = result; e.Time = at; return e;
        }

        public static void TestReportFromHistoryAndState()
        {
            List<HistoryEntry> h = new List<HistoryEntry>();
            h.Add(H("Dell", "A1", "Success", Now.AddDays(-1)));
            h.Add(H("Dell", "B2", "Failed", Now.AddDays(-2)));
            h.Add(H("Dell", "C3", "Failed", Now.AddDays(-5)));
            h.Add(H("Dell", "C3", "Success", Now.AddDays(-3)));
            h.Add(H("Dell", "D4", "Success", Now.AddDays(-6)));
            h.Add(H("Dell", "D4", "Failed", Now.AddDays(-4)));
            h.Add(H("Dell", "OLD", "Failed", Now.AddDays(-30)));
            h.Add(H("Dell", "SK", "Skipped", Now.AddDays(-1)));
            h.Add(H("Dell", VendorRestartRules.HistoryId, "Failed", Now.AddDays(-1)));
            SmartState st = new SmartState();
            st.Failures["Lenovo:N3X"] = 2; st.LastFailure["Lenovo:N3X"] = Now.AddDays(-1);
            TouchedUpdate t = new TouchedUpdate(); t.Vendor = Vendor.HP; t.Id = "SP1"; t.InstalledAt = Now.AddDays(-2);
            HealthFinding hf = new HealthFinding(); hf.CheckedAt = Now.AddDays(-2.5); hf.Update = t; hf.Text = "x";
            st.Health.Add(hf);
            FleetHoldReport r = FleetHoldReport.Build(h, st, Now);
            T.Equal("lenovo:n3x,dell:b2,hp:sp1,dell:d4", string.Join(",", r.Failed.ToArray()), "failed, newest first; C3 was fixed by a later success; OLD is too old");
            T.Equal("dell:a1,dell:c3,dell:d4", string.Join(",", r.Installed.ToArray()), "installed, newest first");
        }

        public static void TestReportLimits()
        {
            List<HistoryEntry> h = new List<HistoryEntry>();
            for (int i = 0; i < 20; i++) { h.Add(H("Dell", "F" + i, "Failed", Now.AddHours(-i))); h.Add(H("Dell", "I" + i, "Success", Now.AddHours(-i))); }
            FleetHoldReport r = FleetHoldReport.Build(h, null, Now);
            T.Equal(8, r.Failed.Count, "at most 8 failed");
            T.Equal(8, r.Installed.Count, "at most 8 installed");
            T.Equal("dell:f0", r.Failed[0], "newest first");
        }

        public static void TestStatusValues()
        {
            Func<List<HistoryEntry>> saved = FleetHoldStatus.History;
            try
            {
                FleetHoldStatus.History = delegate { return new List<HistoryEntry> { H("Dell", "A1", "Success", DateTime.Now.AddDays(-1)), H("Dell", "B2", "Failed", DateTime.Now.AddDays(-1)) }; };
                SmartStatus s = new SmartStatus();
                Dictionary<string, object> v = SmartStatusWriter.Values(s, new SmartState(), DateTime.Now, RestartSchedule.Weekly);
                T.Equal("dell:b2", v["FailedKeys"], "FailedKeys value");
                T.Equal("dell:a1", v["InstalledKeys"], "InstalledKeys value");
                FleetHoldStatus.History = delegate { throw new InvalidOperationException("no history"); };
                v = SmartStatusWriter.Values(s, new SmartState(), DateTime.Now, RestartSchedule.Weekly);
                T.Equal("", v["FailedKeys"], "a history that cannot be read gives none");
            }
            finally { FleetHoldStatus.History = saved; }
        }
    }
}
