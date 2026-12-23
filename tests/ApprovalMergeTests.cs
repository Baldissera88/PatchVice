namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class ApprovalMergeTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 17, 30, 0);
        static readonly Ring[] Default = { Ring.Early, Ring.Broad };

        static ApprovalFeedResult Result(params string[] entries)
        {
            ApprovalFeedResult r = new ApprovalFeedResult();
            r.Source = "fresh";
            foreach (string x in entries)
            {
                string[] p = x.Split(' ');
                ApprovalEntry e = new ApprovalEntry();
                e.Key = p[0];
                e.Version = p.Length > 1 ? p[1] : null;
                r.Approved.Add(e);
            }
            return r;
        }

        static UpdateFinding Drv(string id) { return SmartTestKit.Drv(id, Now.AddDays(-60)); }

        static PlannedUpdate One(SmartSettings s, UpdateFinding f)
        {
            return SmartTestKit.One(s, SmartTestKit.Ran(Now.AddDays(-1)), SmartTestKit.Sig(Now), f);
        }

        public static void TestApprovedInstallsOthersWait()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            ApprovalMerge.Apply(s, Result("dell:abc"), true, Default);
            T.Equal(SmartAction.InstallNow, One(s, Drv("ABC")).Action, "approved, case ignored");
            PlannedUpdate p = One(s, Drv("other"));
            T.Equal(SmartAction.Wait, p.Action, "waits");
            T.Equal(WaitReason.NeedsApproval, p.Reason, "reason");
            T.Equal("Waits for approval by your administrator.", p.Text, "text");
        }

        public static void TestVersionLimitsTheApproval()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            ApprovalMerge.Apply(s, Result("dell:abc 0.9"), true, Default);
            T.Equal(WaitReason.NeedsApproval, One(s, Drv("abc")).Reason, "another version (the update is 1.0)");
            ApprovalMerge.Apply(s, Result("dell:abc 0.9", "dell:abc 1.0"), true, Default);
            T.Equal(SmartAction.InstallNow, One(s, Drv("abc")).Action, "the version");
        }

        public static void TestUnreadableListFailsClosed()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            ApprovalFeedResult none = Result("dell:abc");
            none.Source = "none";
            foreach (ApprovalFeedResult r in new ApprovalFeedResult[] { null, none })
            {
                ApprovalMerge.Apply(s, r, true, Default);
                PlannedUpdate p = One(s, Drv("abc"));
                T.Equal(SmartAction.Wait, p.Action, "waits");
                T.Equal("Waits for approval. The approval list could not be read, so nothing new is installed.", p.Text, "why");
            }
            ApprovalMerge.ApplyFeed(s, null, true, Default, null);
            T.Equal(WaitReason.NeedsApproval, One(s, Drv("abc")).Reason, "no reader");
            ApprovalMerge.ApplyFeed(s, delegate { throw new Exception("boom"); }, true, Default, null);
            T.Equal(WaitReason.NeedsApproval, One(s, Drv("abc")).Reason, "a reader that throws");
        }

        public static void TestRingsAndPolicyOff()
        {
            int reads = 0;
            Func<ApprovalFeedResult> read = delegate { reads++; return Result(); };
            SmartSettings pilot = SmartTestKit.S(Ring.Pilot);
            ApprovalMerge.ApplyFeed(pilot, read, true, Default, null);
            T.Equal(SmartAction.InstallNow, One(pilot, Drv("a")).Action, "Pilot is not gated");
            SmartSettings broad = SmartTestKit.S(Ring.Broad);
            ApprovalMerge.ApplyFeed(broad, read, false, Default, null);
            T.Equal(SmartAction.InstallNow, One(broad, Drv("a")).Action, "not required");
            T.Equal(0, reads, "not read when not needed");
            ApprovalMerge.ApplyFeed(broad, read, true, Default, null);
            T.Equal(1, reads, "read once");
            T.Equal(SmartAction.Wait, One(broad, Drv("a")).Action, "gated");
            ApprovalMerge.Apply(broad, null, false, Default);
            T.Equal(SmartAction.InstallNow, One(broad, Drv("a")).Action, "a new Apply replaces the old one");
        }

        public static void TestHoldsWin()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            s.Holds.Add("dell:abc");
            ApprovalMerge.Apply(s, Result("dell:abc", "dell:f1", "dell:loc"), true, Default);
            T.Equal(WaitReason.Held, One(s, Drv("abc")).Reason, "policy hold");
            HoldFeedEntry h = new HoldFeedEntry(); h.Key = "dell:f1";
            FleetHoldMerge.Apply(s, new HoldFeedEntry[] { h }, Now.ToUniversalTime());
            T.Equal(WaitReason.Held, One(s, Drv("f1")).Reason, "fleet hold");
            SmartState st = SmartTestKit.Ran(Now.AddDays(-1));
            st.LocalHolds.Add("dell:loc");
            T.Equal(WaitReason.Held, SmartTestKit.One(s, st, SmartTestKit.Sig(Now), Drv("loc")).Reason, "local hold");
            T.Equal(WaitReason.Held, One(s, Drv("abc")).Reason, "a held update that is not approved says held too");
        }

        // Every other reason the planner has: with the update approved the plan is as without approve first, and without the approval
        // nothing installs.
        public static void TestApprovalNeverMakesAnythingInstall()
        {
            List<string> seen = new List<string>();
            for (int c = 0; c < 14; c++)
            {
                UpdateFinding f = Drv("x");
                SmartSettings s = SmartTestKit.S(Ring.Broad);
                SmartState st = SmartTestKit.Ran(Now.AddDays(-1));
                SmartSignals g = SmartTestKit.Sig(Now);
                if (c == 1) s.Holds.Add("dell:x");
                if (c == 2) s.Kinds.Remove(UpdateKind.Driver);
                if (c == 3) f.Update.Severity = Severity.Optional;
                if (c == 4) { st.Failures["Dell:x"] = 3; }
                if (c == 5) f.Update.ReleaseDate = Now;
                if (c == 6) { f = SmartTestKit.Restart("x", Now.AddDays(-60)); g.Now = Now.AddDays(1); }
                if (c == 7) g.UserBusy = true;
                if (c == 8) { f = SmartTestKit.Restart("x", Now.AddDays(-60)); g.OnAc = false; }
                if (c == 9) { g.Metered = true; f.Update.Size = 1L << 30; }
                if (c == 10) { f = SmartTestKit.Restart("x", Now.AddDays(-60)); st.RestartPendingSince = Now.AddHours(-1); }
                if (c == 11) f.RestartPending = true;
                if (c == 12) { f.Update.Kind = UpdateKind.Bios; s.AllowBios = false; }
                if (c == 13) { s.Mode = SmartMode.ReportOnly; }

                PlannedUpdate plain = SmartTestKit.One(s, st, g, f);
                ApprovalMerge.Apply(s, Result("dell:x"), true, Default);
                PlannedUpdate approved = SmartTestKit.One(s, st, g, f);
                T.Equal(plain.Action, approved.Action, c + ": approved, same action");
                T.Equal(plain.Reason, approved.Reason, c + ": approved, same reason");
                T.Equal(plain.Text, approved.Text, c + ": approved, same text");
                foreach (ApprovalFeedResult r in new ApprovalFeedResult[] { Result(), null })
                {
                    ApprovalMerge.Apply(s, r, true, Default);
                    PlannedUpdate gated = SmartTestKit.One(s, st, g, f);
                    T.Equal(SmartAction.Wait, gated.Action, c + ": not approved never installs");
                    T.Check(gated.Reason == WaitReason.NeedsApproval || gated.Reason == plain.Reason, c + ": " + gated.Reason);
                }
                if (!seen.Contains(plain.Reason.ToString())) seen.Add(plain.Reason.ToString());
            }
            T.Check(seen.Count >= 10, "many reasons covered: " + string.Join(",", seen.ToArray()));
        }

        public static void TestSummaryGroupsAndStatusFile()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            ApprovalMerge.Apply(s, Result("dell:ok"), true, Default);
            SmartPlan plan = SmartTestKit.Plan(s, SmartTestKit.Ran(Now.AddDays(-1)), SmartTestKit.Sig(Now), Drv("ok"), Drv("a"), Drv("b"));
            T.Check(plan.Summary.Contains("2 wait for approval."), plan.Summary);
            SmartStatus st = new SmartStatus();
            st.Enabled = true;
            st.Items = plan.Items;
            SmartStatus back = SmartJson.ReadStatus(SmartJson.WriteStatus(st));
            T.Equal(2, ApprovalMerge.CountWaiting(back.Items), "status.json keeps the reason");
            List<KeyValuePair<WaitReason, List<PlannedUpdate>>> groups = SmartPageText.Groups(back);
            T.Equal(1, groups.Count, "one group");
            T.Equal("Waits for approval", SmartPageText.ReasonLabel(groups[0].Key), "its name");
            T.Equal(2, ApprovalMerge.StatusCount(back).Value, "count for apw=");
            SmartStatus later = SmartJson.ReadStatus(SmartJson.WriteStatus(st).Replace("NeedsApproval", "SomethingNewer"));
            T.Check(later != null && later.Items.Count == 3, "a reason a reader does not know does no harm");
        }

        public static void TestPv1RoundTrip()
        {
            Func<string, object> saved = Policy.SmartSource;
            try
            {
                Dictionary<string, object> v = new Dictionary<string, object>();
                Policy.SmartSource = delegate (string n) { object o; return v.TryGetValue(n, out o) ? o : null; };
                SmartStatus st = new SmartStatus();
                st.Enabled = true;
                st.Ring = Ring.Broad;
                Dictionary<string, object> reg = SmartStatusWriter.Values(st, new SmartState(), Now, RestartSchedule.Weekly);
                T.Equal(-1, (int)reg["AwaitingApproval"], "not required: not known");
                v["RequireApproval"] = 1;
                reg = SmartStatusWriter.Values(st, new SmartState(), Now, RestartSchedule.Weekly);
                T.Equal(0, (int)reg["AwaitingApproval"], "required, nothing waits");
            }
            finally { Policy.SmartSource = saved; }
            Pv1Status s = new Pv1Status();
            s.Ring = "Broad";
            T.Check(!Pv1.Line(s).Contains("apw="), "no key when not required");
            T.Check(Pv1.Parse(Pv1.Line(s)).AwaitingApproval == null, "null");
            s.AwaitingApproval = 3;
            s.Summary = "ok";
            T.Check(Pv1.Line(s).Contains("|apw=3|sum=ok"), Pv1.Line(s));
            T.Equal(3, Pv1.Parse(Pv1.Line(s)).AwaitingApproval.Value, "round trip");
            string script = SmartRollout.StatusScript();
            T.Check(script.Contains("Get-Known $key 'AwaitingApproval'") && script.Contains("'|apw=' + $apw"), "the script writes it");
            T.Check(script.IndexOf("'|apw='", StringComparison.Ordinal) > script.IndexOf("'|sbc='", StringComparison.Ordinal), "in the order of the mirror");
        }
    }
}
