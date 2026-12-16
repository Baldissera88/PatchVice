namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class SmartTestKit
    {
        // 2026-12-16 is a Wednesday.
        public static readonly DateTime Wed = new DateTime(2026, 12, 16, 0, 0, 0);

        public static UpdateFinding F(UpdateKind kind, string id, string title, DateTime? release, Severity sev)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Dell;
            u.Id = id;
            u.Title = title;
            u.Kind = kind;
            u.Version = "1.0";
            u.ReleaseDate = release;
            u.Severity = sev;
            u.Size = 10L * 1024 * 1024;
            UpdateFinding f = new UpdateFinding();
            f.Update = u;
            f.State = UpdateState.Available;
            return f;
        }

        public static UpdateFinding Drv(string id, DateTime? release)
        {
            return F(UpdateKind.Driver, id, "Chipset driver", release, Severity.Recommended);
        }

        public static UpdateFinding Restart(string id, DateTime? release)
        {
            UpdateFinding f = F(UpdateKind.Firmware, id, "Thing firmware", release, Severity.Recommended);
            return f;
        }

        // A state whose previous run was at the given time.
        public static SmartState Ran(DateTime lastRun)
        {
            SmartState st = new SmartState();
            st.LastRun = lastRun;
            return st;
        }

        public static SmartSettings S(Ring ring)
        {
            SmartSettings s = SmartSettingsReader.Defaults(ring);
            s.Enabled = true;
            return s;
        }

        public static SmartSignals Sig(DateTime now)
        {
            SmartSignals g = new SmartSignals();
            g.Now = now;
            g.UserSignedIn = true;
            g.OnAc = true;
            g.HasBattery = false;
            return g;
        }

        public static SmartPlan Plan(SmartSettings s, SmartState st, SmartSignals g, params UpdateFinding[] f)
        {
            return SmartPlanner.Plan(new List<UpdateFinding>(f), s, st, g, new DeviceInfo());
        }

        public static PlannedUpdate One(SmartSettings s, SmartState st, SmartSignals g, UpdateFinding f)
        {
            SmartPlan p = Plan(s, st, g, f);
            return p.Items.Count == 1 ? p.Items[0] : null;
        }
    }

    public static class SmartPlannerTests
    {
        static DateTime D(int y, int m, int d, int h, int min) { return new DateTime(y, m, d, h, min, 0); }

        static void Is(PlannedUpdate p, SmartAction a, WaitReason r, string what)
        {
            T.Check(p != null, what + ": item planned");
            if (p == null) return;
            T.Equal(a, p.Action, what + " action");
            T.Equal(r, p.Reason, what + " reason");
        }

        public static void TestOnlyAvailableIsPlanned()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding a = SmartTestKit.Drv("a", null);
            UpdateFinding b = SmartTestKit.Drv("b", null); b.State = UpdateState.UpToDate;
            UpdateFinding c = SmartTestKit.Drv("c", null); c.State = UpdateState.Unknown;
            UpdateFinding d = SmartTestKit.Drv("d", null); d.State = UpdateState.NotApplicable;
            SmartPlan p = SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 14, 10, 0)), a, b, c, d);
            T.Equal(1, p.Items.Count, "planner: only Available is planned");
            T.Equal("Nothing to install.", SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 14, 10, 0))).Summary, "planner: empty summary");
        }

        public static void TestRingWaitsPerKindAndRing()
        {
            DateTime rel = D(2026, 12, 1, 8, 0);
            // Broad: driver 7, firmware 14, bios 30, software 7. Early: 3, 7, 14, 3. Pilot: 0.
            Ring[] rings = { Ring.Pilot, Ring.Early, Ring.Broad };
            UpdateKind[] kinds = { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Bios, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Other };
            int[][] days = { SmartSettings.PilotDays, SmartSettings.EarlyDays, SmartSettings.BroadDays };
            for (int r = 0; r < 3; r++)
                for (int k = 0; k < kinds.Length; k++)
                {
                    int idx = kinds[k] == UpdateKind.Driver || kinds[k] == UpdateKind.Dock ? 0 : kinds[k] == UpdateKind.Firmware ? 1 : kinds[k] == UpdateKind.Bios ? 2 : 3;
                    int n = days[r][idx];
                    SmartSettings s = SmartTestKit.S(rings[r]);
                    s.Kinds = SmartSettingsReader.ParseKinds("driver,firmware,bios,software,dock,other");
                    UpdateFinding f = SmartTestKit.F(kinds[k], "x", "Foo", rel, Severity.Recommended);
                    // Not a window; use signals that never block: signed out so disruptive dock goes, restart kinds checked on the ring only.
                    DateTime ready = rel.Date.AddDays(n);
                    SmartSignals g = SmartTestKit.Sig(ready.AddMinutes(-1));
                    PlannedUpdate p = SmartTestKit.One(s, new SmartState(), g, f);
                    string w = rings[r] + " " + kinds[k];
                    if (n > 0)
                    {
                        Is(p, SmartAction.Wait, WaitReason.RingWait, w + " waits before day " + n);
                        T.Check(p != null && p.NotBefore == ready, w + " NotBefore is release day + " + n);
                    }
                    PlannedUpdate q = SmartTestKit.One(s, new SmartState(), SmartTestKit.Sig(ready), f);
                    T.Check(q != null && q.Reason != WaitReason.RingWait, w + " is past the ring wait on day " + n);
                }
        }

        public static void TestFirstSeenForUndated()
        {
            SmartSettings s = SmartTestKit.S(Ring.Early);
            SmartState st = new SmartState();
            UpdateFinding f = SmartTestKit.Drv("nodate", null);
            DateTime seen = D(2026, 12, 10, 14, 0);
            PlannedUpdate p = SmartTestKit.One(s, st, SmartTestKit.Sig(seen), f);
            Is(p, SmartAction.Wait, WaitReason.RingWait, "undated first seen");
            T.Check(st.FirstSeen.ContainsKey("Dell:nodate") && st.FirstSeen["Dell:nodate"] == seen, "planner records FirstSeen");
            T.Check(p.NotBefore == D(2026, 12, 13, 0, 0), "undated waits 3 days from the day first seen");
            p = SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 13, 9, 0)), f);
            Is(p, SmartAction.InstallNow, WaitReason.None, "undated after the wait");
            T.Check(st.FirstSeen["Dell:nodate"] == seen, "FirstSeen is kept");
        }

        public static void TestCriticalSkipsWait()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            UpdateFinding f = SmartTestKit.F(UpdateKind.Driver, "c", "Chipset", D(2026, 12, 15, 0, 0), Severity.Critical);
            SmartSignals g = SmartTestKit.Sig(D(2026, 12, 16, 10, 0));
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.RingWait, "critical waits by default");
            s.CriticalSkipsWait = true;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.InstallNow, WaitReason.None, "critical skips the wait");
            f.Update.Severity = Severity.Recommended;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.RingWait, "recommended still waits");
        }

        public static void TestHolds()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            SmartSignals g = SmartTestKit.Sig(D(2026, 12, 14, 10, 0));
            g.UserSignedIn = false;
            UpdateFinding f = SmartTestKit.F(UpdateKind.Driver, "ABC123", "Intel Thunderbolt Controller", null, Severity.Recommended);
            s.Holds.Add("abc123");
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.Held, "policy hold by id");
            s.Holds.Clear(); s.Holds.Add("thunderbolt");
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.Held, "policy hold by title word");
            s.Holds.Clear(); s.Holds.Add("thunder");
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.InstallNow, WaitReason.None, "part of a word is no hold");
            s.Holds.Clear(); s.Holds.Add("Dell:ABC123");
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.Held, "policy hold by vendor:id");
            s.Holds.Clear();
            SmartState st = new SmartState();
            st.LocalHolds.Add("Dell:ABC123");
            Is(SmartTestKit.One(s, st, g, f), SmartAction.Wait, WaitReason.Held, "local hold by key");
            st.LocalHolds.Clear(); st.LocalHolds.Add("fam-1");
            Is(SmartTestKit.One(s, st, g, f), SmartAction.InstallNow, WaitReason.None, "family hold needs the family");
            f.Update.Family = "FAM-1";
            Is(SmartTestKit.One(s, st, g, f), SmartAction.Wait, WaitReason.Held, "local hold by family");
            T.Check(SmartTestKit.One(s, st, g, f).Text.Contains("health check"), "local hold text says why");
            // A hold beats the ring wait and the kind.
            s.Holds.Add("thunderbolt"); s.Kinds.Clear();
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.Held, "hold is checked first");
        }

        public static void TestKindsBiosOptional()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            SmartSignals g = SmartTestKit.Sig(D(2026, 12, 14, 10, 0));
            UpdateFinding sw = SmartTestKit.F(UpdateKind.Software, "s", "Command Update", null, Severity.Recommended);
            s.Kinds = SmartSettingsReader.ParseKinds("driver");
            Is(SmartTestKit.One(s, new SmartState(), g, sw), SmartAction.Wait, WaitReason.KindNotIncluded, "software not in Kinds");
            UpdateFinding other = SmartTestKit.F(UpdateKind.Other, "o", "Thing", null, Severity.Recommended);
            s = SmartTestKit.S(Ring.Pilot);
            Is(SmartTestKit.One(s, new SmartState(), g, other), SmartAction.Wait, WaitReason.KindNotIncluded, "Other is not in the default kinds");
            UpdateFinding bios = SmartTestKit.F(UpdateKind.Bios, "b", "BIOS 1.2", null, Severity.Recommended);
            s.AllowBios = false;
            Is(SmartTestKit.One(s, new SmartState(), g, bios), SmartAction.Wait, WaitReason.KindNotIncluded, "BIOS switched off");
            UpdateFinding opt = SmartTestKit.F(UpdateKind.Driver, "op", "Card reader", null, Severity.Optional);
            Is(SmartTestKit.One(s, new SmartState(), g, opt), SmartAction.Wait, WaitReason.Optional, "optional is skipped");
            s.IncludeOptional = true;
            Is(SmartTestKit.One(s, new SmartState(), g, opt), SmartAction.InstallNow, WaitReason.None, "optional when included");
        }

        public static void TestFailureBackoff()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding f = SmartTestKit.Drv("fail", null);
            SmartState st = new SmartState();
            DateTime fail = D(2026, 12, 14, 12, 0);
            st.Failures["Dell:fail"] = 1; st.LastFailure["Dell:fail"] = fail;
            PlannedUpdate p = SmartTestKit.One(s, st, SmartTestKit.Sig(fail.AddHours(23)), f);
            Is(p, SmartAction.Wait, WaitReason.Failed, "one failure waits 1 day");
            T.Check(p.NotBefore == fail.AddDays(1), "retry after 1 day");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(fail.AddDays(1)), f), SmartAction.InstallNow, WaitReason.None, "retry after a day");
            st.Failures["Dell:fail"] = 2;
            p = SmartTestKit.One(s, st, SmartTestKit.Sig(fail.AddDays(1).AddHours(1)), f);
            Is(p, SmartAction.Wait, WaitReason.Failed, "two failures wait 2 days");
            T.Check(p.NotBefore == fail.AddDays(2), "retry after 2 days");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(fail.AddDays(2)), f), SmartAction.InstallNow, WaitReason.None, "retry after 2 days is allowed");
            st.Failures["Dell:fail"] = 3;
            p = SmartTestKit.One(s, st, SmartTestKit.Sig(fail.AddDays(100)), f);
            Is(p, SmartAction.Wait, WaitReason.Failed, "three failures are final");
            T.Check(p.NotBefore == null, "no retry date after three failures");
        }

        public static void TestNoRestartInstallsNow()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding f = SmartTestKit.Drv("a", null);
            PlannedUpdate p = SmartTestKit.One(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 14, 10, 0)), f);
            Is(p, SmartAction.InstallNow, WaitReason.None, "plain driver installs");
            T.Check(!p.NeedsRestart && !p.Disruptive, "plain driver flags");
            T.Equal("1 update installs now.", SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 14, 10, 0)), f).Summary, "summary of one");
        }

        public static void TestGates()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding f = SmartTestKit.Drv("a", null);
            DateTime now = D(2026, 12, 14, 10, 0);
            SmartSignals g = SmartTestKit.Sig(now); g.UserBusy = true; g.UserBusyReason = "in a call";
            PlannedUpdate p = SmartTestKit.One(s, new SmartState(), g, f);
            Is(p, SmartAction.Wait, WaitReason.UserBusy, "busy");
            T.Check(p.Text.Contains("in a call"), "busy text has the reason");
            g.UserBusy = false;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.InstallNow, WaitReason.None, "not busy");

            g = SmartTestKit.Sig(now); g.OnAc = false; g.HasBattery = true; g.BatteryPercent = 49;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.Power, "battery 49 %");
            g.BatteryPercent = 50;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.InstallNow, WaitReason.None, "battery 50 %");
            g.BatteryPercent = null;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.InstallNow, WaitReason.None, "battery percent unknown");

            UpdateFinding bios = SmartTestKit.F(UpdateKind.Bios, "b", "BIOS", null, Severity.Recommended);
            UpdateFinding fw = SmartTestKit.F(UpdateKind.Firmware, "w", "Firmware", null, Severity.Recommended);
            g = SmartTestKit.Sig(D(2026, 12, 16, 17, 30)); g.OnAc = false; g.HasBattery = true; g.BatteryPercent = 100;
            Is(SmartTestKit.One(s, new SmartState(), g, bios), SmartAction.Wait, WaitReason.Power, "BIOS on battery at 100 %");
            Is(SmartTestKit.One(s, new SmartState(), g, fw), SmartAction.Wait, WaitReason.Power, "firmware on battery");
            g.OnAc = true;
            Is(SmartTestKit.One(s, new SmartState(), g, bios), SmartAction.InstallNow, WaitReason.None, "BIOS on AC in the window");
            g.OnAc = null; g.HasBattery = true;
            Is(SmartTestKit.One(s, new SmartState(), g, bios), SmartAction.Wait, WaitReason.Power, "BIOS with unknown power on a laptop waits");
            g.HasBattery = false;
            Is(SmartTestKit.One(s, new SmartState(), g, bios), SmartAction.InstallNow, WaitReason.None, "BIOS on a desktop");

            g = SmartTestKit.Sig(now); g.Metered = true;
            f.Update.Size = 201L * 1024 * 1024;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.Wait, WaitReason.Metered, "big on metered");
            f.Update.Size = 200L * 1024 * 1024;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.InstallNow, WaitReason.None, "200 MB on metered is allowed");
            g.Metered = false; f.Update.Size = 900L * 1024 * 1024;
            Is(SmartTestKit.One(s, new SmartState(), g, f), SmartAction.InstallNow, WaitReason.None, "big on a normal connection");
        }

        public static void TestBusyDoesNotHideTheWindow()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            SmartSignals g = SmartTestKit.Sig(D(2026, 12, 14, 10, 0)); g.UserBusy = true;
            Is(SmartTestKit.One(s, new SmartState(), g, fw), SmartAction.Wait, WaitReason.RestartWindow, "outside the window the window is the reason");
            g = SmartTestKit.Sig(D(2026, 12, 16, 17, 30)); g.UserBusy = true;
            Is(SmartTestKit.One(s, new SmartState(), g, fw), SmartAction.Wait, WaitReason.UserBusy, "in the window, busy blocks it");
        }

        public static void TestDisruptiveRules()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding gfx = SmartTestKit.F(UpdateKind.Driver, "g", "Intel Graphics driver", null, Severity.Recommended);
            DateTime now = D(2026, 12, 14, 10, 0);
            SmartSignals g = SmartTestKit.Sig(now);
            PlannedUpdate p = SmartTestKit.One(s, new SmartState(), g, gfx);
            Is(p, SmartAction.Wait, WaitReason.Disruptive, "signed in and active");
            T.Check(p.Disruptive && !p.NeedsRestart, "disruptive flags");
            T.Check(p.NotBefore == D(2026, 12, 16, 17, 0), "disruptive NotBefore is the next window");
            g.IdleMinutes = 14;
            Is(SmartTestKit.One(s, new SmartState(), g, gfx), SmartAction.Wait, WaitReason.Disruptive, "idle 14 minutes");
            g.IdleMinutes = 15;
            Is(SmartTestKit.One(s, new SmartState(), g, gfx), SmartAction.InstallNow, WaitReason.None, "idle 15 minutes");
            g = SmartTestKit.Sig(now); g.SessionLocked = true;
            Is(SmartTestKit.One(s, new SmartState(), g, gfx), SmartAction.InstallNow, WaitReason.None, "locked");
            g = SmartTestKit.Sig(now); g.UserSignedIn = false;
            Is(SmartTestKit.One(s, new SmartState(), g, gfx), SmartAction.InstallNow, WaitReason.None, "signed out");
            g = SmartTestKit.Sig(D(2026, 12, 16, 17, 5));
            Is(SmartTestKit.One(s, new SmartState(), g, gfx), SmartAction.InstallNow, WaitReason.None, "in the window");
            g = SmartTestKit.Sig(D(2026, 12, 16, 16, 59));
            Is(SmartTestKit.One(s, new SmartState(), g, gfx), SmartAction.Wait, WaitReason.Disruptive, "one minute before the window");
            g = SmartTestKit.Sig(now); g.SessionLocked = true; g.UserBusy = true;
            Is(SmartTestKit.One(s, new SmartState(), g, gfx), SmartAction.Wait, WaitReason.UserBusy, "busy blocks even when locked");
        }

        public static void TestRestartItemsInAndOutsideWindow()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding bios = SmartTestKit.F(UpdateKind.Bios, "b", "BIOS 1.2", null, Severity.Recommended);
            UpdateFinding rr = SmartTestKit.F(UpdateKind.Driver, "r", "Chipset", null, Severity.Recommended);
            rr.Update.RebootRequired = true;
            UpdateFinding rb = SmartTestKit.F(UpdateKind.Driver, "p", "Storage", null, Severity.Recommended);
            rb.Update.Reboot = RebootBehavior.PackageReboots;
            DateTime tue = D(2026, 12, 15, 12, 0);
            SmartPlan plan = SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(tue), bios, rr, rb);
            foreach (PlannedUpdate p in plan.Items)
            {
                Is(p, SmartAction.Wait, WaitReason.RestartWindow, "outside the window " + p.Finding.Update.Id);
                T.Check(p.NeedsRestart, "needs restart " + p.Finding.Update.Id);
                T.Check(p.NotBefore == D(2026, 12, 16, 17, 0), "waits for Wednesday 17:00");
            }
            T.Equal("3 wait for the restart window tomorrow at 17:00.", plan.Summary, "summary outside the window");
            T.Check(plan.Notice == NoticeLevel.None, "no notice yet");

            DateTime now = D(2026, 12, 16, 17, 0);
            plan = SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(now), bios, rr, rb);
            foreach (PlannedUpdate p in plan.Items)
            {
                // A package that restarts the PC itself waits while someone is signed in (see TestPackageThatRestartsItself).
                if (p.Finding.Update.Id == "p") Is(p, SmartAction.Wait, WaitReason.RestartWindow, "in the window, signed in: " + p.Finding.Update.Id);
                else Is(p, SmartAction.InstallNow, WaitReason.None, "in the window " + p.Finding.Update.Id);
            }
            T.Check(plan.RestartDeadline == now.AddHours(48), "deadline is 48 hours later");
            T.Equal(NoticeLevel.RestartNeeded, plan.Notice, "restart needed notice");
            T.Equal("Restart by Friday 18 Dec at 17:00 to finish 2 updates.", plan.NoticeText, "notice text");
            T.Equal("2 updates install now. 1 waits for the restart window on Wednesday 23 Dec at 17:00.", plan.Summary, "summary in the window");
            // Window day, before the start.
            Is(SmartTestKit.One(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 16, 16, 59)), bios), SmartAction.Wait, WaitReason.RestartWindow, "16:59");
        }

        public static void TestEveryDaysRule()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            SmartState st = new SmartState();
            // Restart asked on Wednesday 9 Dec 17:10. Window 16 Dec 17:00 is 6 d 23 h 50 min later: inside the 12 h tolerance.
            st.LastRestartRequested = D(2026, 12, 9, 17, 10);
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 16, 17, 0)), fw), SmartAction.InstallNow, WaitReason.None, "7 days with tolerance");
            // Asked on Dec 16 itself: closed for the rest of that window, next one on 23 Dec.
            st.LastRestartRequested = D(2026, 12, 16, 17, 10);
            PlannedUpdate p = SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 16, 20, 0)), fw);
            Is(p, SmartAction.Wait, WaitReason.RestartWindow, "second restart the same week");
            T.Check(p.NotBefore == D(2026, 12, 23, 17, 0), "next window is the following Wednesday");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 17, 9, 0)), fw), SmartAction.Wait, WaitReason.RestartWindow, "Thursday after the restart");
            // Every 14 days: the 23 Dec window is too early, 30 Dec is the one.
            s.RestartEveryDays = 14;
            p = SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 20, 9, 0)), fw);
            T.Check(p.NotBefore == D(2026, 12, 30, 17, 0), "14 day rule skips a window: " + p.NotBefore);
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 23, 17, 30)), fw), SmartAction.Wait, WaitReason.RestartWindow, "in the window but the gap is too short");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 30, 17, 0)), fw), SmartAction.InstallNow, WaitReason.None, "14 days later");
            // A restart asked long ago does not matter.
            st.LastRestartRequested = D(2026, 10, 1, 17, 0);
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 16, 17, 0)), fw), SmartAction.InstallNow, WaitReason.None, "old restart");
        }

        public static void TestRidingAlong()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            SmartState st = new SmartState();
            st.LastRestartRequested = D(2026, 12, 14, 9, 0);
            SmartSignals g = SmartTestKit.Sig(D(2026, 12, 15, 11, 0));
            g.WindowsRestartPending = true;
            PlannedUpdate p = SmartTestKit.One(s, st, g, fw);
            Is(p, SmartAction.InstallNow, WaitReason.None, "rides along outside the window and the weekly limit");
            T.Check(p.Text.Contains("Windows already needs"), "riding text");
            SmartPlan plan = SmartTestKit.Plan(s, st, g, fw);
            T.Equal(NoticeLevel.RestartNeeded, plan.Notice, "riding notice");
            T.Check(plan.NoticeText.Contains("Windows needs this restart too"), "riding notice text");
            T.Check(st.LastRestartRequested == D(2026, 12, 14, 9, 0), "planner does not change LastRestartRequested");
            // Power gates still apply.
            g.OnAc = false; g.HasBattery = true; g.BatteryPercent = 90;
            Is(SmartTestKit.One(s, st, g, fw), SmartAction.Wait, WaitReason.Power, "riding along still never on battery");
        }

        public static void TestAlreadyPending()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            UpdateFinding drv = SmartTestKit.Drv("d", null);
            SmartState st = new SmartState();
            st.RestartPendingSince = D(2026, 12, 16, 17, 20);
            st.LastRestartRequested = D(2026, 12, 16, 17, 20);
            SmartSignals g = SmartTestKit.Sig(D(2026, 12, 16, 18, 0));
            SmartPlan plan = SmartTestKit.Plan(s, st, g, fw, drv);
            Is(plan.Items[0], SmartAction.Wait, WaitReason.RestartAlreadyPending, "restart item while one is pending");
            T.Check(plan.Items[0].NotBefore == D(2026, 12, 23, 17, 0), "goes in the next window");
            Is(plan.Items[1], SmartAction.InstallNow, WaitReason.None, "no restart item still installs");
            g.WindowsRestartPending = true;
            Is(SmartTestKit.One(s, st, g, fw), SmartAction.Wait, WaitReason.RestartAlreadyPending, "pending beats riding along");
        }

        public static void TestPcOffOnWednesday()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            DateTime lastRun = D(2026, 12, 15, 12, 0);   // the PC was off on Wednesday evening
            Is(SmartTestKit.One(s, SmartTestKit.Ran(lastRun), SmartTestKit.Sig(D(2026, 12, 17, 8, 30)), fw), SmartAction.InstallNow, WaitReason.None, "Thursday morning counts as the window");
            Is(SmartTestKit.One(s, SmartTestKit.Ran(lastRun), SmartTestKit.Sig(D(2026, 12, 21, 12, 0)), fw), SmartAction.InstallNow, WaitReason.None, "Monday still counts");
            Is(SmartTestKit.One(s, SmartTestKit.Ran(lastRun), SmartTestKit.Sig(D(2026, 12, 22, 16, 59)), fw), SmartAction.InstallNow, WaitReason.None, "Tuesday 16:59 is 6 days less a minute");
            Is(SmartTestKit.One(s, SmartTestKit.Ran(lastRun), SmartTestKit.Sig(D(2026, 12, 22, 17, 0)), fw), SmartAction.Wait, WaitReason.RestartWindow, "6 days after the start the window is over");
            // The PC was on during the window (a run after the start): Thursday does not count.
            Is(SmartTestKit.One(s, SmartTestKit.Ran(D(2026, 12, 16, 18, 0)), SmartTestKit.Sig(D(2026, 12, 17, 8, 30)), fw), SmartAction.Wait, WaitReason.RestartWindow, "the window was seen");
            // A new agent that never ran waits for the window.
            Is(SmartTestKit.One(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 17, 8, 30)), fw), SmartAction.Wait, WaitReason.RestartWindow, "first run waits");
            // Unless a restart was asked for since the start.
            SmartState st = SmartTestKit.Ran(lastRun);
            st.LastRestartRequested = D(2026, 12, 16, 17, 30);
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 17, 8, 30)), fw), SmartAction.Wait, WaitReason.RestartWindow, "closed after a restart was asked for");
            // Later the same evening: still open for the rest of Wednesday.
            Is(SmartTestKit.One(s, SmartTestKit.Ran(D(2026, 12, 16, 17, 5)), SmartTestKit.Sig(D(2026, 12, 16, 23, 30)), fw), SmartAction.InstallNow, WaitReason.None, "open until the end of Wednesday");
            T.Check(SmartPlanner.InWindow(D(2026, 12, 16, 17, 0), s, new SmartState()), "InWindow at the start");
            T.Check(!SmartPlanner.InWindow(D(2026, 12, 16, 16, 59), s, new SmartState()), "InWindow before the start");
        }

        public static void TestDstCalendarDays()
        {
            // Europe/Copenhagen: summer time starts Sun 29 Mar 2026 and ends Sun 25 Oct 2026. Local wall clock dates, so a window
            // on Wednesday 17:00 stays on Wednesday 17:00 across the change (adding 7 * 24 h would not on a real zone).
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            SmartState st = new SmartState();
            DateTime? n = SmartPlanner.NextWindowStart(D(2026, 3, 25, 18, 0), s, st, true);
            T.Check(n == D(2026, 4, 1, 17, 0), "Wednesday after 25 Mar is 1 Apr at 17:00: " + n);
            n = SmartPlanner.NextWindowStart(D(2026, 3, 22, 10, 0), s, st, true);
            T.Check(n == D(2026, 3, 25, 17, 0), "25 Mar");
            n = SmartPlanner.NextWindowStart(D(2026, 10, 21, 18, 0), s, st, true);
            T.Check(n == D(2026, 10, 28, 17, 0), "28 Oct at 17:00 after the change back: " + n);
            T.Check(n.Value.Hour == 17 && n.Value.DayOfWeek == DayOfWeek.Wednesday, "still Wednesday 17:00");
            // Calendar days, not hours: the date arithmetic adds days.
            DateTime start = SmartPlanner.WindowStart(D(2026, 3, 25, 0, 0), s);
            T.Check(start.AddDays(7) == D(2026, 4, 1, 17, 0), "AddDays(7) keeps the clock time");
            // The every-days rule over the change, with the 12 h tolerance.
            st.LastRestartRequested = D(2026, 3, 25, 17, 20);
            T.Check(SmartPlanner.RuleOk(D(2026, 4, 1, 17, 0), s, st), "a week over the change is allowed");
            // A restart item in the window right after the change.
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            st.LastRestartRequested = null;
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 10, 28, 17, 0)), fw), SmartAction.InstallNow, WaitReason.None, "window after the clock change");
            // Window open across the change: Wednesday 25 Mar, PC on Monday 30 Mar (after the change).
            Is(SmartTestKit.One(s, SmartTestKit.Ran(D(2026, 3, 24, 9, 0)), SmartTestKit.Sig(D(2026, 3, 30, 9, 0)), fw), SmartAction.InstallNow, WaitReason.None, "Monday after the change is still the window of 25 Mar");
        }

        public static void TestDeadlineNotices()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            SmartState st = new SmartState();
            DateTime since = D(2026, 12, 16, 17, 20);
            st.RestartPendingSince = since;
            st.RestartDeadline = since.AddHours(48);
            for (int i = 0; i < 3; i++)
            {
                TouchedUpdate t = new TouchedUpdate(); t.Id = "i" + i; t.NeedsRestart = true; st.AwaitingCheck.Add(t);
            }
            TouchedUpdate nr = new TouchedUpdate(); nr.Id = "nr"; nr.NeedsRestart = false; st.AwaitingCheck.Add(nr);
            SmartPlan p = SmartTestKit.Plan(s, st, SmartTestKit.Sig(D(2026, 12, 17, 9, 0)));
            T.Equal(NoticeLevel.RestartNeeded, p.Notice, "far from the deadline");
            T.Equal("Restart by tomorrow at 17:20 to finish 3 updates.", p.NoticeText, "text far");
            T.Check(!p.ForceRestart, "no force far");
            p = SmartTestKit.Plan(s, st, SmartTestKit.Sig(D(2026, 12, 18, 13, 20)));
            T.Equal(NoticeLevel.DeadlineSoon, p.Notice, "4 hours left");
            T.Check(p.NoticeText.StartsWith("Restart by tonight at 17:20 to finish 3 updates."), "soon text: " + p.NoticeText);
            p = SmartTestKit.Plan(s, st, SmartTestKit.Sig(D(2026, 12, 18, 13, 19)));
            T.Equal(NoticeLevel.RestartNeeded, p.Notice, "just over 4 hours left: " + p.Notice);
            // Deadline passed.
            SmartSignals g = SmartTestKit.Sig(D(2026, 12, 18, 17, 20));
            p = SmartTestKit.Plan(s, st, g);
            T.Check(p.ForceRestart && p.Notice == NoticeLevel.Countdown, "deadline reached forces the restart");
            T.Equal(900, p.ForceRestartSeconds, "15 minutes");
            T.Check(p.NoticeText.Contains("15 minutes"), "countdown text");
            // Busy: wait during the grace period.
            g.UserBusy = true;
            p = SmartTestKit.Plan(s, st, g);
            T.Check(!p.ForceRestart && p.Notice == NoticeLevel.DeadlineSoon, "busy at the deadline waits");
            T.Equal(72, s.DeadlineGraceHours, "the default grace is 72 hours");
            g = SmartTestKit.Sig(D(2026, 12, 19, 1, 20)); g.UserBusy = true;
            T.Check(!SmartTestKit.Plan(s, st, g).ForceRestart, "a call still holds the restart 8 hours after the deadline");
            g = SmartTestKit.Sig(D(2026, 12, 21, 17, 19)); g.UserBusy = true;
            T.Check(!SmartTestKit.Plan(s, st, g).ForceRestart, "busy inside the 72 hour grace");
            g = SmartTestKit.Sig(D(2026, 12, 21, 17, 21)); g.UserBusy = true;
            T.Check(SmartTestKit.Plan(s, st, g).ForceRestart, "busy after 72 hours is forced");
            // An administrator can lower it to 8 hours.
            s.DeadlineGraceHours = 8;
            g = SmartTestKit.Sig(D(2026, 12, 19, 1, 19)); g.UserBusy = true;
            T.Check(!SmartTestKit.Plan(s, st, g).ForceRestart, "busy inside a lowered 8 hour grace");
            g = SmartTestKit.Sig(D(2026, 12, 19, 1, 21)); g.UserBusy = true;
            T.Check(SmartTestKit.Plan(s, st, g).ForceRestart, "busy after a lowered grace is forced");
            // No stored deadline: pending since + hours.
            st.RestartDeadline = null;
            p = SmartTestKit.Plan(s, st, SmartTestKit.Sig(D(2026, 12, 17, 9, 0)));
            T.Check(p.RestartDeadline == since.AddHours(48), "deadline from RestartPendingSince");
            // Grace 0.
            s.DeadlineGraceHours = 0;
            g = SmartTestKit.Sig(D(2026, 12, 18, 17, 21)); g.UserBusy = true;
            T.Check(SmartTestKit.Plan(s, st, g).ForceRestart, "grace 0 forces at once");
        }

        public static void TestKeepsStoredDeadline()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            SmartState st = new SmartState();
            st.RestartPendingSince = D(2026, 12, 16, 17, 20);
            st.RestartDeadline = D(2026, 12, 17, 12, 0);
            SmartPlan p = SmartTestKit.Plan(s, st, SmartTestKit.Sig(D(2026, 12, 17, 9, 0)));
            T.Check(p.RestartDeadline == D(2026, 12, 17, 12, 0), "the stored deadline stays");
            T.Equal(NoticeLevel.DeadlineSoon, p.Notice, "3 hours left");
        }

        public static void TestSummary()
        {
            SmartSettings s = SmartTestKit.S(Ring.Early);
            s.Holds.Add("held");
            DateTime now = D(2026, 12, 14, 10, 0);
            UpdateFinding a = SmartTestKit.Drv("a", D(2026, 11, 1, 0, 0));
            UpdateFinding b = SmartTestKit.Drv("b", D(2026, 11, 1, 0, 0));
            UpdateFinding c = SmartTestKit.Restart("c", D(2026, 11, 1, 0, 0));
            UpdateFinding d = SmartTestKit.Restart("d", D(2026, 11, 1, 0, 0));
            UpdateFinding e = SmartTestKit.Restart("e", D(2026, 11, 1, 0, 0));
            UpdateFinding h = SmartTestKit.F(UpdateKind.Driver, "x", "A held thing", D(2026, 11, 1, 0, 0), Severity.Recommended);
            SmartPlan p = SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(now), a, b, c, d, e, h);
            T.Equal("2 updates install now. 3 wait for the restart window on Wednesday 16 Dec at 17:00. 1 is held.", p.Summary, "summary");
            UpdateFinding young = SmartTestKit.Drv("y", D(2026, 12, 13, 0, 0));
            p = SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(now), young);
            T.Equal("1 waits for its ring.", p.Summary, "ring summary");
        }

        public static void TestPlannerUsesInjectedNow()
        {
            SmartSettings s = SmartTestKit.S(Ring.Broad);
            UpdateFinding f = SmartTestKit.Drv("a", D(2030, 1, 1, 0, 0));
            SmartPlan p = SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(D(2030, 1, 8, 0, 0)), f);
            T.Equal(SmartAction.InstallNow, p.Items[0].Action, "now comes from the signals");
            p = SmartTestKit.Plan(s, new SmartState(), SmartTestKit.Sig(D(2030, 1, 7, 23, 59)), f);
            T.Equal(SmartAction.Wait, p.Items[0].Action, "one minute earlier waits");
        }

        // ---- schedules ----

        public static void TestScheduleWindowDays()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            s.Schedule = RestartSchedule.Monthly; s.MonthlyWeek = 2; s.RestartDay = DayOfWeek.Wednesday;
            // 2nd Wednesday: Jan 13 2027, Feb 10, Dec 9 2026.
            T.Check(SmartPlanner.IsWindowDay(D(2027, 1, 13, 0, 0), s), "13 Jan 2027 is the 2nd Wednesday");
            T.Check(!SmartPlanner.IsWindowDay(D(2027, 1, 6, 0, 0), s), "6 Jan is the 1st");
            T.Check(!SmartPlanner.IsWindowDay(D(2027, 1, 20, 0, 0), s), "20 Jan is the 3rd");
            T.Check(!SmartPlanner.IsWindowDay(D(2027, 1, 14, 0, 0), s), "a Thursday");
            T.Check(SmartPlanner.IsWindowDay(D(2026, 12, 9, 0, 0), s), "9 Dec 2026");
            s.MonthlyWeek = 1;
            T.Check(SmartPlanner.IsWindowDay(D(2026, 12, 2, 0, 0), s) && SmartPlanner.IsWindowDay(D(2027, 1, 6, 0, 0), s), "1st Wednesdays");
            s.MonthlyWeek = 4;
            T.Check(SmartPlanner.IsWindowDay(D(2026, 12, 23, 0, 0), s), "4th Wednesday Dec 2026");
            // 5 = last. Dec 2026 has 4 Wednesdays (2, 9, 16, 23, 30 -> actually 5), Feb 2027 has 4 (3, 10, 17, 24).
            s.MonthlyWeek = 5;
            T.Check(SmartPlanner.IsWindowDay(D(2026, 12, 30, 0, 0), s) && !SmartPlanner.IsWindowDay(D(2026, 12, 23, 0, 0), s), "last Wednesday of a month with 5");
            T.Check(SmartPlanner.IsWindowDay(D(2027, 2, 24, 0, 0), s) && !SmartPlanner.IsWindowDay(D(2027, 2, 17, 0, 0), s), "last Wednesday of a month with 4");
            T.Check(SmartPlanner.IsWindowDay(D(2027, 1, 27, 0, 0), s), "last Wednesday Jan 2027");
        }

        public static void TestMonthlyNextWindowAndYearChange()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            s.Schedule = RestartSchedule.Monthly; s.MonthlyWeek = 2; s.RestartEveryDays = 28;
            SmartState st = new SmartState();
            T.Check(SmartPlanner.NextWindowStart(D(2026, 12, 16, 10, 0), s, st, true) == D(2027, 1, 13, 17, 0), "from Dec 2026 to 13 Jan 2027 (year change)");
            T.Check(SmartPlanner.NextWindowStart(D(2026, 12, 9, 17, 0), s, st, true) == D(2027, 1, 13, 17, 0), "at the start itself the next one is next month");
            T.Check(SmartPlanner.NextWindowStart(D(2026, 12, 9, 16, 59), s, st, true) == D(2026, 12, 9, 17, 0), "a minute before");
            s.MonthlyWeek = 5;
            T.Check(SmartPlanner.NextWindowStart(D(2026, 12, 31, 0, 0), s, st, true) == D(2027, 1, 27, 17, 0), "last Wednesday after Dec 2026");
            T.Check(SmartPlanner.NextWindowStart(D(2027, 1, 28, 0, 0), s, st, true) == D(2027, 2, 24, 17, 0), "last Wednesday Feb 2027");
            // Every-days: last restart 9 Dec 17:10; 28 days minus 12 h is 27.5 days.
            s.MonthlyWeek = 2;
            st.LastRestartRequested = D(2026, 12, 9, 17, 10);
            T.Check(SmartPlanner.NextWindowStart(D(2026, 12, 10, 0, 0), s, st, true) == D(2027, 1, 13, 17, 0), "monthly gap met");
            s.MonthlyWeek = 1;   // 6 Jan 2027: 28 days minus 10 min... 6 Jan 17:00 is 28 d -10 min after 9 Dec 17:10? (28 days after is 6 Jan)
            T.Check(SmartPlanner.NextWindowStart(D(2026, 12, 10, 0, 0), s, st, true) == D(2027, 1, 6, 17, 0), "28 day gap with tolerance");
            s.RestartEveryDays = 30;
            T.Check(SmartPlanner.NextWindowStart(D(2026, 12, 10, 0, 0), s, st, true) == D(2027, 2, 3, 17, 0), "30 day gap skips January's window");
        }

        public static void TestMonthlyWindowOpenAndOffPc()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            s.Schedule = RestartSchedule.Monthly; s.MonthlyWeek = 2; s.RestartEveryDays = 28;
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            Is(SmartTestKit.One(s, SmartTestKit.Ran(D(2026, 12, 15, 9, 0)), SmartTestKit.Sig(D(2026, 12, 16, 17, 0)), fw), SmartAction.Wait, WaitReason.RestartWindow, "3rd Wednesday of a monthly schedule: the window was the 9th");
            DateTime off = D(2026, 12, 8, 12, 0);   // the PC was off on 9 Dec
            Is(SmartTestKit.One(s, SmartTestKit.Ran(off), SmartTestKit.Sig(D(2026, 12, 11, 9, 0)), fw), SmartAction.InstallNow, WaitReason.None, "two days after the monthly start");
            Is(SmartTestKit.One(s, SmartTestKit.Ran(off), SmartTestKit.Sig(D(2026, 12, 15, 16, 59)), fw), SmartAction.InstallNow, WaitReason.None, "6 days less a minute");
            PlannedUpdate p = SmartTestKit.One(s, SmartTestKit.Ran(off), SmartTestKit.Sig(D(2026, 12, 15, 17, 0)), fw);
            Is(p, SmartAction.Wait, WaitReason.RestartWindow, "after 6 days");
            T.Check(p.NotBefore == D(2027, 1, 13, 17, 0), "next month");
            T.Equal("1 waits for the restart window on Wednesday 13 Jan at 17:00.", SmartTestKit.Plan(s, SmartTestKit.Ran(off), SmartTestKit.Sig(D(2026, 12, 15, 17, 0)), fw).Summary, "monthly summary names the date");
            SmartState st = SmartTestKit.Ran(off);
            st.LastRestartRequested = D(2026, 12, 9, 17, 30);
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 10, 9, 0)), fw), SmartAction.Wait, WaitReason.RestartWindow, "closed after the restart");
            Is(SmartTestKit.One(s, new SmartState(), SmartTestKit.Sig(D(2027, 1, 13, 17, 0)), fw), SmartAction.InstallNow, WaitReason.None, "the next month's window across the year change");
        }

        public static void TestWeeklyUnchangedByScheduleFields()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            T.Equal(RestartSchedule.Weekly, s.Schedule, "default schedule is weekly");
            T.Equal(7, s.RestartEveryDays, "weekly gap");
            T.Check(SmartPlanner.IsWindowDay(D(2026, 12, 16, 0, 0), s) && SmartPlanner.IsWindowDay(D(2026, 12, 23, 0, 0), s) && !SmartPlanner.IsWindowDay(D(2026, 12, 17, 0, 0), s), "weekly window days");
        }

        public static void TestDailySchedule()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            s.Schedule = RestartSchedule.Daily; s.RestartEveryDays = 1;
            UpdateFinding fw = SmartTestKit.Restart("w", null);
            SmartState st = new SmartState();
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 14, 16, 59)), fw), SmartAction.Wait, WaitReason.RestartWindow, "before 17:00 on a Monday");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 14, 17, 0)), fw), SmartAction.InstallNow, WaitReason.None, "Monday 17:00");
            PlannedUpdate p = SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 14, 10, 0)), fw);
            T.Check(p.NotBefore == D(2026, 12, 14, 17, 0), "next start is today");
            T.Equal("1 waits for the restart window tonight at 17:00.", SmartTestKit.Plan(s, st, SmartTestKit.Sig(D(2026, 12, 14, 10, 0)), fw).Summary, "daily summary says tonight");
            // Across midnight: open until 06:00.
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 0, 30)), fw), SmartAction.InstallNow, WaitReason.None, "00:30 is still last evening's window");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 5, 59)), fw), SmartAction.InstallNow, WaitReason.None, "05:59");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 6, 0)), fw), SmartAction.Wait, WaitReason.RestartWindow, "06:00 closes it");
            // A restart already asked in that window closes it.
            st.LastRestartRequested = D(2026, 12, 14, 17, 20);
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 0, 30)), fw), SmartAction.Wait, WaitReason.RestartWindow, "already restarted tonight");
            // Gap of one day, 17:20 yesterday to 17:00 today is 23 h 40 min: inside the tolerance.
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 17, 0)), fw), SmartAction.InstallNow, WaitReason.None, "next day");
            // Every 2 days: the next day does not count.
            s.RestartEveryDays = 2;
            p = SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 17, 0)), fw);
            Is(p, SmartAction.Wait, WaitReason.RestartWindow, "every 2 days");
            T.Check(p.NotBefore == D(2026, 12, 16, 17, 0), "day after next: " + p.NotBefore);
            // Early start window: 03:00 start, open until the next start (03:00) or 06:00.
            s.RestartEveryDays = 1; s.RestartWindowStartMinutes = 3 * 60; st.LastRestartRequested = null;
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 3, 0)), fw), SmartAction.InstallNow, WaitReason.None, "03:00 start");
            Is(SmartTestKit.One(s, st, SmartTestKit.Sig(D(2026, 12, 15, 6, 0)), fw), SmartAction.InstallNow, WaitReason.None, "an early start stays open until the next start");
        }

        public static void TestDailyAcrossDst()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            s.Schedule = RestartSchedule.Daily; s.RestartEveryDays = 1;
            SmartState st = new SmartState();
            T.Check(SmartPlanner.NextWindowStart(D(2026, 3, 28, 18, 0), s, st, false) == D(2026, 3, 29, 17, 0), "daily across the change to summer time");
            T.Check(SmartPlanner.NextWindowStart(D(2026, 10, 24, 18, 0), s, st, false) == D(2026, 10, 25, 17, 0), "daily across the change back");
        }

        public static void TestDailyDisruptiveUsesWindow()
        {
            SmartSettings s = SmartTestKit.S(Ring.Pilot);
            s.Schedule = RestartSchedule.Daily;
            UpdateFinding gfx = SmartTestKit.F(UpdateKind.Driver, "g", "Intel Graphics driver", null, Severity.Recommended);
            Is(SmartTestKit.One(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 14, 10, 0)), gfx), SmartAction.Wait, WaitReason.Disruptive, "daily: morning");
            Is(SmartTestKit.One(s, new SmartState(), SmartTestKit.Sig(D(2026, 12, 14, 17, 0)), gfx), SmartAction.InstallNow, WaitReason.None, "daily: evening window");
        }
    }
}
