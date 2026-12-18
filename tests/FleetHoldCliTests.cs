namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class FleetHoldCliTests
    {
        static readonly DateTime Now = new DateTime(2026, 12, 18, 10, 0, 0, DateTimeKind.Utc);

        static string Pv1Line(string ring, string hf, string hi)
        {
            return "PV1|ring=" + ring + "|sched=Weekly|on=1|waiting=0|installed=0|held=0|restart=0|deadline=|health=0|run=|err=|hf=" + hf + "|hi=" + hi + "|sum=ok";
        }

        static string Dir()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-holdcli-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        static int Run(out string output, params string[] args)
        {
            StringBuilder b = new StringBuilder();
            List<string> a = new List<string>(); a.Add("/fleetholds"); a.AddRange(args);
            int code = FleetHoldCli.Run(a.ToArray(), delegate (string t) { b.AppendLine(t); }, Now);
            output = b.ToString();
            return code;
        }

        public static void TestHandles()
        {
            T.Check(FleetHoldCli.Handles(new string[] { "/fleetholds" }) && FleetHoldCli.Handles(new string[] { "-FleetHolds" }), "handled");
            T.Check(!FleetHoldCli.Handles(new string[] { "/detect" }) && !FleetHoldCli.Handles(new string[0]), "others not");
            T.Check(PatchCli.Usage().Contains("/fleetholds"), "in the usage text");
        }

        public static void TestArguments()
        {
            string o;
            T.Equal(PatchCli.ExitFailed, Run(out o), "no arguments");
            T.Check(o.Contains("/in"), "asks for /in: " + o);
            T.Equal(PatchCli.ExitFailed, Run(out o, "/in", "x"), "no /out");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/in", "x", "/out", "y", "/minfailures", "0"), "minfailures 0");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/in", "x", "/out", "y", "/failrate", "abc"), "failrate text");
            T.Equal(PatchCli.ExitFailed, Run(out o, "/in", "x", "/out", "y", "/nonsense"), "unknown option");
            FleetHoldCli.Options p = FleetHoldCli.Parse(new string[] { "/fleetholds", "/in", "a", "/out", "b", "/minfailures", "3", "/failrate", "20" });
            T.Check(p.Error == null && p.MinFailures == 3 && p.FailRate == 20 && p.In == "a" && p.Out == "b", "parsed");
        }

        public static void TestFolderOfRemediationOutput()
        {
            string dir = Dir();
            try
            {
                string input = Path.Combine(dir, "in"); Directory.CreateDirectory(input);
                for (int i = 0; i < 10; i++) File.WriteAllText(Path.Combine(input, "PC-P" + i + ".txt"), Pv1Line("Pilot", i < 2 ? "lenovo:n3xgt12w" : "", (i < 2 ? "" : "lenovo:n3xgt12w,") + "dell:fine"));
                File.WriteAllText(Path.Combine(input, "PC-B1.txt"), "noise\r\n" + Pv1Line("Broad", "dell:fine", "") + "\r\n");
                File.WriteAllText(Path.Combine(input, "readme.md"), Pv1Line("Pilot", "dell:fine", ""));
                string output = Path.Combine(dir, "out", "PatchVice-holds.json");
                string o;
                T.Equal(PatchCli.ExitOk, Run(out o, "/in", input, "/out", output, "/overrides", Path.Combine(dir, "none.json")), "ok: " + o);
                string err;
                HoldFeed f = HoldFeed.Parse(File.ReadAllText(output), out err);
                T.Check(f != null, "feed is valid: " + err);
                T.Equal(1, f.Holds.Count, "one hold");
                T.Equal("lenovo:n3xgt12w", f.Holds[0].Key, "key");
                T.Equal("failed on 2 of 10 Pilot PCs", f.Holds[0].Reason, "reason");
                T.Check(o.Contains("Held: lenovo:n3xgt12w"), "says what is held: " + o);
                T.Check(o.Contains("Read 11 PCs"), "counts the PCs: " + o);
                T.Equal(PatchCli.ExitOk, Run(out o, "/in", input, "/out", Path.Combine(dir, "out"), "/overrides", Path.Combine(dir, "none.json"), "/minfailures", "3"), "a folder as /out");
                f = HoldFeed.Parse(File.ReadAllText(output), out err);
                T.Equal(0, f.Holds.Count, "with /minfailures 3 nothing is held");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestCsvOfTheFleetTab()
        {
            string dir = Dir();
            try
            {
                List<SmartDevice> list = new List<SmartDevice>();
                for (int i = 0; i < 6; i++)
                {
                    SmartDevice d = new SmartDevice();
                    d.Name = "PC" + i; d.LastReport = Now.AddHours(-2);
                    d.Status = new Pv1Status();
                    d.Status.Ring = i < 5 ? "Pilot" : "Early";
                    d.Status.FailedKeys = new List<string>(); d.Status.InstalledKeys = new List<string>();
                    if (i < 3) d.Status.FailedKeys.Add("hp:sp1"); else d.Status.InstalledKeys.Add("hp:sp1");
                    list.Add(d);
                }
                SmartDevice none = new SmartDevice(); none.Name = "Silent"; list.Add(none);
                string csv = Path.Combine(dir, "fleet.csv");
                File.WriteAllText(csv, SmartFleet.Csv(list, ";", Now.ToLocalTime()), new UTF8Encoding(true));
                string output = Path.Combine(dir, "PatchVice-holds.json");
                string o;
                T.Equal(PatchCli.ExitOk, Run(out o, "/in", csv, "/out", output, "/overrides", Path.Combine(dir, "none.json")), "ok: " + o);
                string err;
                HoldFeed f = HoldFeed.Parse(File.ReadAllText(output), out err);
                T.Equal(1, f.Holds.Count, "the update failed on 3 of 6 PCs");
                T.Equal("hp:sp1", f.Holds[0].Key, "key");
                T.Check(o.Contains("Read 6 PCs"), "the PC without a status line is left out: " + o);
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestCsvWithPv1Column()
        {
            string dir = Dir();
            try
            {
                StringBuilder b = new StringBuilder("Device name,Detection state,Pre-remediation detection output\r\n");
                for (int i = 0; i < 4; i++) b.Append("PC" + i + ",success,\"" + Pv1Line("Early", i < 2 ? "dell:x1" : "", "dell:x1") + "\"\r\n");
                string csv = Path.Combine(dir, "export.csv");
                File.WriteAllText(csv, b.ToString());
                string output = Path.Combine(dir, "h.json");
                string o;
                T.Equal(PatchCli.ExitOk, Run(out o, "/in", csv, "/out", output, "/overrides", Path.Combine(dir, "none.json")), "ok: " + o);
                string err;
                HoldFeed f = HoldFeed.Parse(File.ReadAllText(output), out err);
                T.Equal(1, f.Holds.Count, "2 of 4 Early PCs");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestOverridesFileIsUsedAndBadInputKeepsTheFeed()
        {
            string dir = Dir();
            try
            {
                string input = Path.Combine(dir, "in"); Directory.CreateDirectory(input);
                for (int i = 0; i < 10; i++) File.WriteAllText(Path.Combine(input, "PC" + i + ".txt"), Pv1Line("Pilot", i < 3 ? "dell:abc" : "", "dell:abc"));
                FleetHoldOverrides ov = new FleetHoldOverrides();
                FleetHoldOverride r = new FleetHoldOverride(); r.Key = "dell:abc"; r.Mode = FleetHoldOverride.Release; ov.Set(r);
                FleetHoldOverride h = new FleetHoldOverride(); h.Key = "hp:manual"; h.Mode = FleetHoldOverride.Hold; ov.Set(h);
                string ovf = Path.Combine(dir, "ov.json");
                ov.Save(ovf);
                string output = Path.Combine(dir, "h.json");
                string o;
                T.Equal(PatchCli.ExitOk, Run(out o, "/in", input, "/out", output, "/overrides", ovf), "ok: " + o);
                string err;
                HoldFeed f = HoldFeed.Parse(File.ReadAllText(output), out err);
                T.Equal(1, f.Holds.Count, "released one is not in the feed, the manual hold is");
                T.Equal("hp:manual", f.Holds[0].Key, "manual hold");
                string before = File.ReadAllText(output);
                T.Equal(PatchCli.ExitFailed, Run(out o, "/in", Path.Combine(dir, "nothing-here"), "/out", output, "/overrides", ovf), "missing input fails");
                string empty = Path.Combine(dir, "empty"); Directory.CreateDirectory(empty);
                File.WriteAllText(Path.Combine(empty, "a.txt"), "no status line here");
                T.Equal(PatchCli.ExitFailed, Run(out o, "/in", empty, "/out", output, "/overrides", ovf), "no PC found fails");
                T.Equal(before, File.ReadAllText(output), "a failed run leaves the feed as it was");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestCsvParser()
        {
            List<List<string>> rows = FleetHoldCli.ParseCsv("a;b;c\r\n1;\"x;y\";\"he said \"\"hi\"\"\"\r\n\r\n2;;3");
            T.Equal(3, rows.Count, "blank line skipped");
            T.Equal("x;y", rows[1][1], "separator inside quotes");
            T.Equal("he said \"hi\"", rows[1][2], "doubled quotes");
            T.Equal(3, rows[2].Count, "empty cell kept");
            rows = FleetHoldCli.ParseCsv("a,b\n\"line\nbreak\",2\n");
            T.Equal("line\nbreak", rows[1][0], "line break inside quotes");
            T.Equal(0, FleetHoldCli.ParseCsv("").Count, "empty");
        }

        public static void TestViewText()
        {
            List<FleetHoldDevice> devs = new List<FleetHoldDevice>();
            for (int i = 0; i < 10; i++)
            {
                FleetHoldDevice d = new FleetHoldDevice(); d.Name = "P" + i; d.Ring = "Pilot"; d.LastReportUtc = Now;
                d.Failed = FleetHoldKeys.ParseList(i < 2 ? "dell:a" : ""); d.Installed = FleetHoldKeys.ParseList("dell:a");
                devs.Add(d);
            }
            FleetHoldOptions o = new FleetHoldOptions(); o.Now = Now;
            List<FleetHoldDecision> l = FleetHoldRules.Decide(devs, o, null);
            string[] row = FleetHoldsView.Row(l[0]);
            T.Equal("dell:a", row[0], "update");
            T.Equal("10", row[1], "tried");
            T.Equal("2", row[2], "failed");
            T.Equal("Pilot 2 of 10", row[3], "by ring");
            T.Equal("Held", row[4], "decision");
            T.Check(FleetHoldsView.Summary(l, devs, true).StartsWith("1 update is held (1 by the evidence, 0 by you).", StringComparison.Ordinal), "summary: " + FleetHoldsView.Summary(l, devs, true));
            T.Check(FleetHoldsView.Summary(l, devs, false).Contains("Smart updates tab"), "asks for the status first");
            T.Check(FleetHoldsView.Csv(l, ',').Contains("dell:a,10,2,Pilot 2 of 10,Held"), "csv");
            T.Check(DemoFleetHolds.Devices().Count == 120, "demo devices");
            List<FleetHoldDecision> demo = FleetHoldRules.Decide(FleetHoldRules.FromSmart(DemoFleetHolds.Devices()), new FleetHoldOptions { Now = DemoFleet.Now }, DemoFleetHolds.Overrides().Items);
            T.Check(demo.Count >= 5 && demo[0].Hold, "the demo has held updates: " + demo.Count);
        }
    }
}
