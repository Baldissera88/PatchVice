namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // The rule: PatchVice only ever installs a strictly higher version. Layer 1: every vendor engine offers an update
    // only when the offered version is comparable and higher. Layer 2: the installer reads the installed version again
    // right before the run and refuses anything that is not strictly higher.
    public static class NeverOlderTests
    {
        const string Hw = "PCI\\VEN_8086&DEV_46A6";

        static DeviceInfo Dev(Vendor v, string driverVersion, string bios)
        {
            DeviceInfo d = new DeviceInfo();
            d.Vendor = v;
            d.SystemId = v == Vendor.Lenovo ? "21HD" : "0BDA";
            d.OsBuild = 26100; d.IsWindows11 = true; d.OsArchitecture = "x64"; d.OsCaption = "Microsoft Windows 11 Pro";
            d.BiosVersionRaw = v == Vendor.Lenovo ? "N3QET43W (" + bios + " )" : bios;
            d.BiosVersion = bios;
            InstalledDriver x = new InstalledDriver();
            x.DeviceName = "Test device"; x.DeviceId = "PCI\\VEN_8086&DEV_46A6\\3&1";
            x.DriverVersion = driverVersion; x.DriverDate = new DateTime(2026, 1, 1);
            x.HardwareIds.Add(Hw + "&SUBSYS_22F217AA&REV_0C"); x.HardwareIds.Add(Hw + "&SUBSYS_22F217AA"); x.HardwareIds.Add(Hw);
            d.Drivers.Add(x);
            return d;
        }

        static CatalogResult One(Vendor v, UpdateKind kind, string version)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = v; u.Id = "p1"; u.Title = "Test"; u.Kind = kind; u.Version = version; u.CompareVersion = version;
            u.Severity = Severity.Recommended;
            u.DownloadUrl = "https://example.com/p.exe"; u.FileName = "p.exe"; u.Sha256 = new string('A', 64); u.InstallCommand = "\"%FILE%\" /s";
            if (kind != UpdateKind.Bios) u.HardwareIds.Add(Hw);
            CatalogResult r = new CatalogResult();
            r.Updates.Add(u);
            return r;
        }

        static UpdateState Eval(Vendor v, UpdateKind kind, string installed, string offered)
        {
            DeviceInfo d = Dev(v, installed, installed);
            CatalogResult c = One(v, kind, offered);
            List<UpdateFinding> l;
            if (v == Vendor.Dell) l = new DellCatalog().Evaluate(d, c, null);
            else if (v == Vendor.HP) l = new HpCatalog().Evaluate(d, c, null);
            else
            {
                // Lenovo: the install check only looks at a date that is never met, the version decides.
                c.Updates[0].CompareVersion = null;
                if (kind == UpdateKind.Bios) c.Updates[0].CompareVersion = offered;
                c.Updates[0].Extra["DetectInstall"] = kind == UpdateKind.Bios ? "<DetectInstall><_Bios><Level>ZZZZZ99W</Level></_Bios></DetectInstall>"
                    : "<DetectInstall><_Driver><HardwareID>" + Hw.Replace("&", "&amp;") + "</HardwareID><Date>2099-01-01</Date></_Driver></DetectInstall>";
                l = new LenovoCatalog().Evaluate(d, c, null);
            }
            return l[0].State;
        }

        static void Matrix(Vendor v, UpdateKind kind)
        {
            string n = v + " " + kind + ": ";
            T.Equal(UpdateState.UpToDate, Eval(v, kind, "10.2.0.5", "9.9.0.1"), n + "older offered is never available");
            T.Equal(UpdateState.UpToDate, Eval(v, kind, "10.2.0.5", "10.2.0.5"), n + "same version is never available");
            T.Equal(UpdateState.Available, Eval(v, kind, "10.2.0.5", "10.3.0.1"), n + "higher version is available");
            UpdateState s = Eval(v, kind, "10.2.0.5", "PREVIEW");
            T.Check(s != UpdateState.Available, n + "not comparable is never available (" + s + ")");
        }

        public static void TestEvaluateNeverOlderDell()
        {
            Matrix(Vendor.Dell, UpdateKind.Driver);
            Matrix(Vendor.Dell, UpdateKind.Bios);
        }

        public static void TestEvaluateNeverOlderHp()
        {
            Matrix(Vendor.HP, UpdateKind.Driver);
            Matrix(Vendor.HP, UpdateKind.Bios);
        }

        public static void TestEvaluateNeverOlderLenovo()
        {
            Matrix(Vendor.Lenovo, UpdateKind.Driver);
            Matrix(Vendor.Lenovo, UpdateKind.Bios);
        }

        // ---------- installer ----------

        sealed class FakeReader : IInstalledVersionReader
        {
            public string Version;
            // What Windows says after the install (the second read on). Null: the same as before.
            public string After;
            public int Reads;
            public string Read(UpdateFinding f) { Reads++; return Reads > 1 && After != null ? After : Version; }
        }

        static List<InstallOutcome> Install(Vendor v, UpdateKind kind, string state, string offered, string now, bool reads, out string log, out int ran, string evaluatedInstalled)
        {
            string dir = TestKit.TempDir();
            try
            {
                FakeFetcher fe = new FakeFetcher();
                FakeRunner runner = new FakeRunner();
                History h = new History(Path.Combine(dir, "History.jsonl"));
                Installer inst = new Installer(new Downloader(fe, Path.Combine(dir, "dl")), runner, new FakeEnv(), h);
                InstallOptions o = new InstallOptions();
                o.LogFolder = Path.Combine(dir, "logs");
                FakeReader fr = new FakeReader(); fr.Version = now; fr.After = now == null ? null : offered;
                o.VersionReader = fr;
                o.Sleep = delegate (int ms) { };
                UpdateFinding f = TestKit.Update(fe, "X1", kind, "payload");
                f.Update.Vendor = v; f.Update.Version = offered; f.Update.CompareVersion = offered;
                f.InstalledVersion = evaluatedInstalled;
                List<InstallOutcome> oc = inst.Run(new List<UpdateFinding> { f }, o, null, CancellationToken.None);
                StringWriter sw = new StringWriter();
                foreach (string p in Directory.GetFiles(o.LogFolder, "PatchVice-Install-*.log")) sw.Write(File.ReadAllText(p));
                log = sw.ToString();
                ran = runner.Calls.Count;
                return oc;
            }
            finally { TestKit.Delete(dir); }
        }

        public static void TestInstallerRefusesOlderOrSameForEveryVendor()
        {
            foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP, Vendor.Lenovo })
                foreach (UpdateKind k in new UpdateKind[] { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Bios, UpdateKind.Software, UpdateKind.Dock })
                {
                    string n = v + " " + k + ": ";
                    string log; int ran;
                    List<InstallOutcome> o = Install(v, k, null, "9.9.0.1", "10.2.0.5", true, out log, out ran, "10.2.0.5");
                    T.Equal(InstallResult.Skipped, o[0].Result, n + "older is skipped");
                    T.Check(o[0].Message.Contains("A newer or the same version is already installed (10.2.0.5); PatchVice never installs an older version"), n + "message: " + o[0].Message);
                    T.Equal(0, ran, n + "nothing ran");
                    o = Install(v, k, null, "10.2.0.5", "10.2.0.5", true, out log, out ran, "10.0.0.1");
                    T.Equal(InstallResult.Skipped, o[0].Result, n + "same is skipped, whatever the scan said");
                    o = Install(v, k, null, "10.3.0.1", "10.2.0.5", true, out log, out ran, "10.2.0.5");
                    T.Equal(InstallResult.Success, o[0].Result, n + "higher runs");
                    T.Equal(1, ran, n + "it ran");
                    T.Check(log.Contains("Version check: installed 10.2.0.5"), n + "the check is in the log");
                    o = Install(v, k, null, "PREVIEW", "10.2.0.5", true, out log, out ran, "10.2.0.5");
                    T.Equal(InstallResult.Skipped, o[0].Result, n + "not comparable is skipped");
                    T.Equal(0, ran, n + "not comparable: nothing ran");
                }
        }

        public static void TestInstallerUnreadableVersion()
        {
            string log; int ran;
            // Cannot be read now, but the scan had shown a lower installed version: go on and say so in the log.
            List<InstallOutcome> o = Install(Vendor.Dell, UpdateKind.Driver, null, "10.3.0.1", null, true, out log, out ran, "10.2.0.5");
            T.Equal(InstallResult.Success, o[0].Result, "proven by the scan");
            T.Check(log.Contains("could not be read again"), "logged");
            // Cannot be read and the scan had shown a higher or equal one: refuse.
            o = Install(Vendor.Dell, UpdateKind.Driver, null, "10.3.0.1", null, true, out log, out ran, "10.3.0.1");
            T.Equal(InstallResult.Skipped, o[0].Result, "not proven");
            T.Equal(0, ran, "nothing ran");
        }
    }
}
