namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // The health count in the status (only recent findings that are still held) and the release of local holds.
    public static class SmartResetTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 16, 12, 0, 0);

        static HealthFinding Finding(string id, string title, DateTime at, string family)
        {
            HealthFinding f = new HealthFinding();
            f.CheckedAt = at;
            f.Update = new TouchedUpdate();
            f.Update.Vendor = Vendor.Dell;
            f.Update.Id = id;
            f.Update.Title = title;
            f.Update.Family = family;
            f.Text = title + " broke a device.";
            return f;
        }

        static SmartState State()
        {
            SmartState st = new SmartState();
            st.Health.Add(Finding("old1", "Old audio driver", Now.AddDays(-9), null));
            st.Health.Add(Finding("rel1", "Released network driver", Now.AddDays(-2), null));
            st.Health.Add(Finding("w1", "Wi-Fi driver 23.80", Now.AddDays(-1), "wifi-family"));
            st.Health.Add(Finding("g1", "Graphics driver 31.0", Now.AddHours(-5), null));
            st.LocalHolds.Add("Dell:old1");
            st.LocalHolds.Add("Dell:w1");
            st.LocalHolds.Add("wifi-family");
            st.LocalHolds.Add("Dell:g1");
            st.FirstSeen["Dell:x"] = Now;
            st.RestartPendingSince = Now.AddHours(-1);
            return st;
        }

        public static void TestOnlyRecentHeldFindingsCount()
        {
            SmartState st = State();
            List<HealthFinding> a = SmartHealth.ActiveProblems(st, Now);
            T.Equal(2, a.Count, "the old one and the released one do not count");
            T.Equal("Wi-Fi driver 23.80", a[0].Update.Title, "first active");
            Dictionary<string, object> v = SmartStatusWriter.Values(new SmartStatus(), st, Now, RestartSchedule.Weekly);
            T.Equal(2, (int)v["HealthProblems"], "status HealthProblems");
            T.Equal("Graphics driver 31.0 broke a device.", (string)v["LastHealthText"], "last text is the newest active one");
        }

        public static void TestStatusRecoversWhenHoldsAreGone()
        {
            SmartState st = State();
            st.LocalHolds.Clear();
            T.Equal(0, (int)SmartStatusWriter.Values(new SmartStatus(), st, Now, RestartSchedule.Weekly)["HealthProblems"], "no holds, no problems");
            T.Equal("", (string)SmartStatusWriter.Values(new SmartStatus(), st, Now, RestartSchedule.Weekly)["LastHealthText"], "no text");
            st = State();
            T.Equal(0, (int)SmartStatusWriter.Values(new SmartStatus(), st, Now.AddDays(8), RestartSchedule.Weekly)["HealthProblems"], "after 7 days the status recovers");
            T.Equal(0, (int)SmartStatusWriter.Values(new SmartStatus(), null, Now, RestartSchedule.Weekly)["HealthProblems"], "no state");
        }

        public static void TestHeldNames()
        {
            SmartState st = State();
            List<string> n = SmartReset.HeldNames(st);
            T.Check(n.Contains("Wi-Fi driver 23.80") && n.Contains("Graphics driver 31.0"), "titles of held findings");
            T.Check(!n.Contains("Released network driver"), "a released one is not listed");
            T.Equal(3, n.Count, "old findings that are still held are listed too");
            st.LocalHolds.Add("Dell:orphan");
            T.Check(SmartReset.HeldNames(st).Contains("Dell:orphan"), "a hold with no finding shows its key");
            T.Equal(0, SmartReset.HeldNames(null).Count, "no state");
        }

        public static void TestReleaseKeepsTheRest()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-reset-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string file = Path.Combine(dir, "state.json");
                T.Equal(null, SmartStateStore.Save(file, State()), "saved");
                List<string> released;
                T.Equal(null, SmartReset.ReleaseHolds(file, out released), "released");
                T.Check(released.Count >= 2, "names are given");
                string w;
                SmartState st = SmartStateStore.Load(file, out w);
                T.Equal(0, st.LocalHolds.Count, "holds are cleared");
                T.Equal(0, st.Health.Count, "health list is cleared");
                T.Check(st.FirstSeen.ContainsKey("Dell:x") && st.RestartPendingSince.HasValue, "everything else is kept");
                T.Equal(null, SmartReset.ReleaseHolds(file, out released), "again is fine");
                T.Equal(0, released.Count, "nothing to release the second time");
                T.Equal(null, SmartReset.ReleaseHolds(Path.Combine(dir, "none.json"), out released), "a missing file is nothing to do");
                T.Check(!File.Exists(Path.Combine(dir, "none.json")), "no file is made");
                T.Equal("There are no held updates on this PC.", SmartReset.Describe(released), "text for none");
                T.Check(SmartReset.Describe(new List<string> { "A", "B" }).StartsWith("Released 2 held updates"), "text for two");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestSmartResetSwitch()
        {
            CliArgs a = PatchCli.Parse(new string[] { "/smartreset", "holds" });
            T.Equal(CliMode.SmartReset, a.Mode, "mode");
            T.Equal("holds", a.ResetTarget, "target");
            T.Check(a.Error == null, "no error");
            T.Equal(CliMode.SmartReset, PatchCli.Parse(new string[] { "-smartreset:holds" }).Mode, "inline form");
            T.Check(PatchCli.Parse(new string[] { "/smartreset" }).Error != null, "needs a target");
            T.Check(PatchCli.Parse(new string[] { "/smartreset", "everything" }).Error != null, "unknown target");
            T.Check(PatchCli.Parse(new string[] { "/smartreset", "/scan" }).Error != null, "a switch is not a target");
            T.Check(PatchCli.Parse(new string[] { "/smartreset", "holds", "/agent" }).Error != null, "one mode only");
            T.Check(Cli.Handles(new string[] { "/smartreset", "holds" }), "Cli handles it");
            T.Check(PatchCli.Usage().Contains("/smartreset holds"), "help text");
            CliDeps d = new CliDeps();
            d.Stdout = delegate (string s) { };
            CliMode seen = CliMode.None;
            d.Smart = delegate (CliMode m) { seen = m; return 0; };
            T.Equal(0, PatchCli.Run(new string[] { "/smartreset", "holds" }, d), "runs the hook");
            T.Equal(CliMode.SmartReset, seen, "hook mode");
        }

        public static void TestPageHasTheReleaseButton()
        {
            if (Type.GetType("Mono.Runtime") != null && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("DISPLAY"))) { T.Skip("SmartResetTests: no display"); return; }
            if (Fonts.Ui == null) Fonts.Init();
            DemoMode.Force = true;
            try
            {
                SmartPage p = new SmartPage();
                p.Reload();
                T.Equal(1, p.HeldUpdates.Count, "the demo has one held update");
                T.Equal("Intel Ethernet driver 12.19.2.45", p.HeldUpdates[0], "named");
                T.Check(p.HealthCard.Buttons.Contains(p.ReleaseHoldsButton), "the button is on the health card");
                T.Equal("Release holds on this PC", p.ReleaseHoldsButton.AccessibleName, "button name");
                T.Equal(Wiring.IsAdmin, p.ReleaseHoldsButton.Visible, "only for administrators");
                p.Dispose();
            }
            finally { DemoMode.Force = null; }
        }
    }
}
