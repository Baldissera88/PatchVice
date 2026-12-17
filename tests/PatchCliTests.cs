namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class PatchCliTests
    {
        public static void TestParseForms()
        {
            CliArgs a = PatchCli.Parse(new string[] { "/scan", "/json", "out.json", "/kind", "driver,bios", "/severity", "critical", "/refresh" });
            T.Check(a.Error == null && a.Mode == CliMode.Scan, "scan");
            T.Equal("out.json", a.JsonFile, "json");
            T.Check(a.Kinds.Count == 2 && a.Kinds.Contains(UpdateKind.Driver) && a.Kinds.Contains(UpdateKind.Bios), "kinds");
            T.Equal(CliSeverity.Critical, a.Severity, "severity");
            T.Check(a.Refresh, "refresh");
            a = PatchCli.Parse(new string[] { "--install", "--noreboot", "--dryrun", "--log=C:\\x.log", "-biospassword-file:pw.txt", "--KIND", "Firmware;Dock" });
            T.Check(a.Error == null && a.Mode == CliMode.Install && a.NoReboot && a.DryRun, "install, dashes");
            T.Equal("C:\\x.log", a.LogFile, "log with =");
            T.Equal("pw.txt", a.BiosPasswordFile, "password file with :");
            T.Check(a.Kinds.Contains(UpdateKind.Firmware) && a.Kinds.Contains(UpdateKind.Dock), "kinds case");
            a = PatchCli.Parse(new string[] { "/DETECT" });
            T.Equal(CliMode.Detect, a.Mode, "upper case");
            T.Equal(CliMode.Help, PatchCli.Parse(new string[] { "/?" }).Mode, "/?");
            T.Equal(CliMode.Help, PatchCli.Parse(new string[] { "--help" }).Mode, "--help");
            a = PatchCli.Parse(new string[] { "/kind", "driver", "/kind", "bios" });
            T.Equal(2, a.Kinds.Count, "kind twice adds");
            T.Equal(CliMode.None, PatchCli.Parse(new string[0]).Mode, "nothing");
        }

        public static void TestParseErrors()
        {
            T.Check(PatchCli.Parse(new string[] { "/scan", "/install" }).Error != null, "two modes");
            T.Check(PatchCli.Parse(new string[] { "/bogus" }).Error.Contains("/bogus"), "unknown option");
            T.Check(PatchCli.Parse(new string[] { "scan" }).Error != null, "no prefix");
            T.Check(PatchCli.Parse(new string[] { "/json" }).Error.Contains("needs a value"), "missing value");
            T.Check(PatchCli.Parse(new string[] { "/kind", "toaster" }).Error.Contains("toaster"), "bad kind");
            T.Check(PatchCli.Parse(new string[] { "/severity", "huge" }).Error.Contains("huge"), "bad severity");
        }

        public static void TestSeverityAndKinds()
        {
            T.Check(PatchCli.SeverityMatches(Severity.Critical, CliSeverity.Critical), "critical");
            T.Check(!PatchCli.SeverityMatches(Severity.Recommended, CliSeverity.Critical), "recommended not critical");
            T.Check(PatchCli.SeverityMatches(Severity.Unknown, CliSeverity.Recommended), "unrated counts as recommended");
            T.Check(!PatchCli.SeverityMatches(Severity.Optional, CliSeverity.Recommended), "optional below recommended");
            T.Check(PatchCli.SeverityMatches(Severity.Optional, CliSeverity.All), "all");
            CliArgs inst = PatchCli.Parse(new string[] { "/install" });
            T.Check(!PatchCli.EffectiveKinds(inst, null).Contains(UpdateKind.Bios), "install leaves BIOS out by default");
            CliArgs scan = PatchCli.Parse(new string[] { "/scan" });
            T.Check(PatchCli.EffectiveKinds(scan, null).Contains(UpdateKind.Bios), "scan shows BIOS");
            CliArgs bios = PatchCli.Parse(new string[] { "/install", "/kind", "bios" });
            T.Check(PatchCli.EffectiveKinds(bios, null).Contains(UpdateKind.Bios), "named BIOS is allowed");
            CliPolicy p = new CliPolicy(); p.DisableBiosUpdates = true;
            T.Check(!PatchCli.EffectiveKinds(bios, p).Contains(UpdateKind.Bios), "policy removes BIOS");
            p = new CliPolicy(); p.AllowedKinds = new List<UpdateKind> { UpdateKind.Driver };
            List<UpdateKind> k = PatchCli.EffectiveKinds(PatchCli.Parse(new string[] { "/scan" }), p);
            T.Check(k.Count == 1 && k[0] == UpdateKind.Driver, "policy allowed kinds");
            T.Equal(CliSeverity.All, PatchCli.EffectiveSeverity(scan), "scan default all");
            T.Equal(CliSeverity.Recommended, PatchCli.EffectiveSeverity(inst), "install default recommended");
        }

        // ---------- run with fakes ----------

        sealed class Rig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public FakeFetcher Fetcher = new FakeFetcher();
            public FakeRunner Runner = new FakeRunner();
            public FakeEnv Env = new FakeEnv();
            public FakeCatalog Catalog = new FakeCatalog();
            public DeviceInfo Device = TestKit.Device();
            public List<string> Out = new List<string>();
            public Dictionary<string, string> Files = new Dictionary<string, string>();
            public CliDeps Deps = new CliDeps();
            public History History;
            public CliPolicy Policy = new CliPolicy();

            public Rig()
            {
                History = new History(Path.Combine(Dir, "h.jsonl"));
                Deps.ReadDevice = delegate { return Device; };
                Deps.Source = delegate { return new FakeSource(); };
                Deps.Scanner = delegate
                {
                    Dictionary<Vendor, IVendorCatalog> d = new Dictionary<Vendor, IVendorCatalog>();
                    d[Vendor.Dell] = Catalog;
                    return new Scanner(d);
                };
                Deps.Installer = delegate { return new Installer(new Downloader(Fetcher, Path.Combine(Dir, "dl")), Runner, Env, History); };
                Deps.Probe = delegate { return new FakeProbe(); };
                Deps.Stdout = delegate (string s) { Out.Add(s); };
                Deps.WriteFile = delegate (string p, string t) { Files[p] = t; };
                Deps.ReadFile = delegate (string p) { if (Files.ContainsKey(p)) return Files[p]; throw new FileNotFoundException(p); };
                Deps.Now = delegate { return new DateTime(2026, 3, 12, 10, 0, 0); };
                Deps.Version = "9.9.9";
                Deps.Policy = Policy;
            }

            public int Run(params string[] args)
            {
                Deps.Policy = Policy;
                return PatchCli.Run(args, Deps);
            }

            public string AllOut() { return string.Join("\n", Out.ToArray()); }
            public void Dispose() { TestKit.Delete(Dir); }
        }

        static UpdateFinding Avail(Rig r, string id, UpdateKind k, Severity s)
        {
            UpdateFinding f = TestKit.Update(r.Fetcher, id, k, "content-" + id);
            f.Update.Severity = s;
            return f;
        }

        public static void TestHelpAndUsageErrors()
        {
            using (Rig r = new Rig())
            {
                T.Equal(0, r.Run("/help"), "help is 0");
                T.Check(r.AllOut().Contains("/detect"), "usage printed");
                r.Out.Clear();
                T.Equal(2, r.Run("/nonsense"), "bad option is 2");
                T.Check(r.AllOut().Contains("Unknown option"), "says so");
                T.Equal(2, r.Run(), "nothing given is 2");
            }
        }

        public static void TestDetectExitCodes()
        {
            using (Rig r = new Rig())
            {
                r.Catalog.Findings.Add(Avail(r, "D1", UpdateKind.Driver, Severity.Recommended));
                T.Equal(1, r.Run("/detect"), "updates found");
                T.Check(r.AllOut().Contains("1 update(s) available"), "summary");
                r.Catalog.Findings[0].State = UpdateState.UpToDate;
                T.Equal(0, r.Run("/detect"), "none");
                r.Catalog.Findings[0].State = UpdateState.Available;
                r.Catalog.Findings[0].Update.Severity = Severity.Optional;
                T.Equal(0, r.Run("/detect"), "optional is below the default level");
                T.Equal(1, r.Run("/detect", "/severity", "all"), "optional with all");
                r.Catalog.Findings[0].Update.Severity = Severity.Recommended;
                T.Equal(0, r.Run("/detect", "/severity", "critical"), "recommended is not critical");
                r.Catalog.Findings.Add(Avail(r, "B1", UpdateKind.Bios, Severity.Critical));
                r.Catalog.Findings[0].State = UpdateState.UpToDate;
                T.Equal(0, r.Run("/detect"), "BIOS alone does not trigger by default");
                T.Equal(1, r.Run("/detect", "/kind", "bios"), "BIOS when named");
                r.Policy.DisableBiosUpdates = true;
                T.Equal(0, r.Run("/detect", "/kind", "bios"), "policy hides BIOS");
            }
        }

        public static void TestNotSupportedAndErrors()
        {
            using (Rig r = new Rig())
            {
                r.Device.Vendor = Vendor.Unknown; r.Device.Manufacturer = "Acme";
                T.Equal(4, r.Run("/scan"), "not supported");
                T.Equal(4, r.Run("/detect"), "detect not supported");
                T.Equal(4, r.Run("/install"), "install not supported");
                r.Device.Vendor = Vendor.Dell;
                r.Catalog.LoadError = new IOException("offline");
                T.Equal(2, r.Run("/scan"), "catalog error");
                r.Catalog.LoadError = null;
                r.Deps.ReadDevice = delegate { throw new InvalidOperationException("wmi broke"); };
                T.Equal(2, r.Run("/scan"), "device error");
                T.Check(r.AllOut().Contains("wmi broke"), "says why");
            }
        }

        public static void TestScanWritesJson()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding a = Avail(r, "D1", UpdateKind.Driver, Severity.Critical);
                a.Update.Title = "Intel \"Wi-Fi\" driver";
                a.Update.ReleaseDate = new DateTime(2026, 3, 1);
                r.Catalog.Findings.Add(a);
                r.Catalog.Findings.Add(Avail(r, "B1", UpdateKind.Bios, Severity.Recommended));
                UpdateFinding up = Avail(r, "U1", UpdateKind.Driver, Severity.Recommended);
                up.State = UpdateState.UpToDate;
                r.Catalog.Findings.Add(up);
                T.Equal(0, r.Run("/scan", "/json", "report.json"), "scan is 0");
                string j = r.Files["report.json"];
                T.Check(j.Contains("\"schema\": 1"), "schema");
                T.Check(j.Contains("\"tool\": \"PatchVice\"") && j.Contains("\"version\": \"9.9.9\""), "tool");
                T.Check(j.Contains("\"mode\": \"scan\"") && j.Contains("\"exitCode\": 0"), "mode and exit code");
                T.Check(j.Contains("\"vendor\": \"Dell\"") && j.Contains("\"systemId\": \"0BDA\""), "device");
                T.Check(j.Contains("\"title\": \"Intel \\\"Wi-Fi\\\" driver\""), "escaped title");
                T.Check(j.Contains("\"releaseDate\": \"2026-03-01\""), "date");
                T.Check(j.Contains("\"available\": 2") && j.Contains("\"upToDate\": 1"), "summary counts");
                T.Check(j.Contains("\"bios\": 1") && j.Contains("\"driver\": 1"), "by kind");
                T.Check(j.Contains("\"state\": \"available\"") && j.Contains("\"kind\": \"bios\""), "update fields");
                T.Check(!j.Contains("\"results\""), "no results for a scan");
                T.Check(j.Contains("\"onAcPower\": null"), "null values");
                T.Check(BracesBalanced(j), "balanced");
                T.Check(!j.Contains(",\n}") && !j.Contains(",\n  ]") && !j.Contains(",,"), "no trailing commas");
            }
        }

        static bool BracesBalanced(string j)
        {
            int obj = 0, arr = 0;
            bool inStr = false;
            for (int i = 0; i < j.Length; i++)
            {
                char c = j[i];
                if (inStr) { if (c == '\\') i++; else if (c == '"') inStr = false; continue; }
                if (c == '"') inStr = true;
                else if (c == '{') obj++;
                else if (c == '}') obj--;
                else if (c == '[') arr++;
                else if (c == ']') arr--;
                if (obj < 0 || arr < 0) return false;
            }
            return obj == 0 && arr == 0 && !inStr;
        }

        public static void TestInstallExitCodes()
        {
            using (Rig r = new Rig())
            {
                r.Catalog.Findings.Add(Avail(r, "D1", UpdateKind.Driver, Severity.Recommended));
                T.Equal(0, r.Run("/install", "/json", "i.json"), "installed");
                string j = r.Files["i.json"];
                T.Check(j.Contains("\"mode\": \"install\"") && j.Contains("\"results\"") && j.Contains("\"result\": \"Success\""), "results in json");
                T.Check(BracesBalanced(j), "balanced");
                T.Equal(1, r.History.Read(5).Count, "history written");
            }
            using (Rig r = new Rig())
            {
                UpdateFinding d = Avail(r, "D1", UpdateKind.Driver, Severity.Recommended);
                d.Update.RebootCodes.Add(2);
                r.Catalog.Findings.Add(d);
                r.Runner.Exit = delegate (string exe, string args) { return 2; };
                T.Equal(3010, r.Run("/install"), "restart needed");
                T.Check(r.AllOut().Contains("Restart the PC"), "says so");
            }
            using (Rig r = new Rig())
            {
                UpdateFinding d = Avail(r, "D1", UpdateKind.Driver, Severity.Recommended);
                UpdateFinding e = Avail(r, "D2", UpdateKind.Driver, Severity.Recommended);
                e.Update.RebootCodes.Add(2);
                r.Catalog.Findings.Add(d); r.Catalog.Findings.Add(e);
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("D1") ? 1 : 2; };
                T.Equal(2, r.Run("/install"), "a failure wins over a restart");
                T.Check(r.AllOut().Contains("Failed: Update D1"), "failure listed");
            }
            using (Rig r = new Rig())
            {
                r.Catalog.Findings.Add(Avail(r, "D1", UpdateKind.Driver, Severity.Optional));
                T.Equal(0, r.Run("/install"), "nothing matches the level");
                T.Check(r.AllOut().Contains("Nothing to install"), "says so");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
            }
            using (Rig r = new Rig())
            {
                r.Catalog.Findings.Add(Avail(r, "D1", UpdateKind.Driver, Severity.Recommended));
                r.Env.Reboot = true;
                T.Equal(0, r.Run("/install"), "a waiting restart does not stop a driver");
                T.Check(r.AllOut().Contains("already waiting"), "says it finishes with that restart");
            }
            using (Rig r = new Rig())
            {
                r.Catalog.Findings.Add(Avail(r, "F1", UpdateKind.Firmware, Severity.Recommended));
                r.Env.Reboot = true;
                T.Equal(2, r.Run("/install", "/kind", "firmware"), "a waiting restart refuses firmware with 2");
            }
        }

        public static void TestInstallOptionsReachTheInstaller()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding b = Avail(r, "B1", UpdateKind.Bios, Severity.Recommended);
                b.Update.PasswordArgument = "/p=%PASSWORD%";
                b.Update.InstallCommand = "\"%FILE%\" /s";
                r.Catalog.Findings.Add(b);
                r.Files["pw.txt"] = "\r\n  \r\nHunter2-pass\r\nsecond line\r\n";
                T.Equal(0, r.Run("/install", "/kind", "bios", "/biospassword-file", "pw.txt", "/log", Path.Combine(r.Dir, "my.log")), "bios installed");
                T.Check(r.Runner.Calls[0].Args.Contains("/p=Hunter2-pass"), "first line is the password: " + r.Runner.Calls[0].Args);
                string log = File.ReadAllText(Path.Combine(r.Dir, "my.log"));
                T.Check(log.Contains("/p=****") && !log.Contains("Hunter2-pass"), "log masked, at the given path");
                T.Check(!r.AllOut().Contains("Hunter2-pass"), "stdout has no password");
            }
            using (Rig r = new Rig())
            {
                r.Catalog.Findings.Add(Avail(r, "D1", UpdateKind.Driver, Severity.Recommended));
                T.Equal(0, r.Run("/install", "/dryrun"), "dry run");
                T.Equal(0, r.Runner.Calls.Count, "dry run runs nothing");
                T.Equal(0, r.History.Read(5).Count, "no history");
            }
            using (Rig r = new Rig())
            {
                r.Catalog.Findings.Add(Avail(r, "D1", UpdateKind.Driver, Severity.Recommended));
                T.Equal(2, r.Run("/install", "/biospassword-file", "missing.txt"), "missing password file");
                T.Equal(0, r.Runner.Calls.Count, "before any work");
                r.Policy.ReadOnly = true;
                T.Equal(2, r.Run("/install"), "read only mode");
                T.Check(r.AllOut().Contains("read only"), "says so");
                T.Equal(1, r.Run("/detect"), "detect still works in read only mode");
            }
            using (Rig r = new Rig())
            {
                string bin = Path.Combine(r.Dir, "pw.bin");
                File.WriteAllBytes(bin, new byte[] { 1 });
                UpdateFinding b = Avail(r, "B1", UpdateKind.Bios, Severity.Recommended);
                b.Update.PasswordArgument = "-p\"%PWDBIN%\"";
                r.Catalog.Findings.Add(b);
                T.Equal(0, r.Run("/install", "/kind", "bios", "/biospassword-file", bin), "hp bin");
                T.Check(r.Runner.Calls[0].Args.Contains(bin), ".bin path passed on");
            }
        }

        public static void TestExitCodeForInstallRules()
        {
            List<InstallOutcome> l = new List<InstallOutcome>();
            T.Equal(0, PatchCli.ExitCodeForInstall(l), "empty");
            l.Add(new InstallOutcome { Result = InstallResult.Skipped });
            l.Add(new InstallOutcome { Result = InstallResult.NotApplicable });
            T.Equal(0, PatchCli.ExitCodeForInstall(l), "skipped and n/a");
            l.Add(new InstallOutcome { Result = InstallResult.RebootInitiated });
            T.Equal(3010, PatchCli.ExitCodeForInstall(l), "reboot initiated");
            l.Add(new InstallOutcome { Result = InstallResult.HashMismatch });
            T.Equal(2, PatchCli.ExitCodeForInstall(l), "hash mismatch");
        }
    }
}
