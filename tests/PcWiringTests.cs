namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // The wiring of the This PC pages: demo data through the real scanner, the demo installer, the HP prep, the settings and the command line door.
    public static class PcWiringTests
    {
        static void With(Dictionary<string, object> values, Action body)
        {
            Func<string, object> saved = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { object v; return values.TryGetValue(n, out v) ? v : null; };
                body();
            }
            finally { Policy.Source = saved; }
        }

        public static void TestDemoScanForEveryVendor()
        {
            foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP, Vendor.Lenovo })
            {
                ScanResult r = DemoDevice.Scan(v, null, CancellationToken.None);
                string n = Vendors.Name(v);
                T.Check(r.Supported && r.Error == null, "demo " + n + ": supported");
                T.Check(r.Device != null && r.Device.Vendor == v && r.Device.Drivers.Count >= 15 && r.Device.Apps.Count >= 15, "demo " + n + ": device with drivers and apps");
                T.Check(r.AvailableCount >= 5, "demo " + n + ": several updates: " + r.AvailableCount);
                T.Equal(1, r.AvailableOf(UpdateKind.Bios), "demo " + n + ": one BIOS");
                T.Check(r.Count(UpdateState.UpToDate) > 0 && r.Count(UpdateState.NotApplicable) > 0, "demo " + n + ": up to date and not for this PC are there");
                T.Check(r.Findings[r.Findings.Count - 1].State != UpdateState.Available, "demo " + n + ": available ones come first");
                bool biosSelected = false;
                foreach (UpdateFinding f in r.Findings)
                {
                    if (f.Update.Kind == UpdateKind.Bios && f.State == UpdateState.Available) biosSelected = f.Selected;
                    T.Check(!string.IsNullOrEmpty(f.Update.Id) && !string.IsNullOrEmpty(f.Update.Title) && !string.IsNullOrEmpty(f.Reason), "demo " + n + ": " + f.Update.Title + " has an id, a title and a reason");
                    if (f.Update.Severity == Severity.Optional && f.State == UpdateState.Available) T.Check(!f.Selected, "demo " + n + ": optional is not ticked");
                }
                T.Check(biosSelected, "demo " + n + ": BIOS is ticked");
                List<string> ids = new List<string>();
                foreach (UpdateFinding f in r.Findings) { T.Check(!ids.Contains(f.Update.Id), "demo " + n + ": id is unique " + f.Update.Id); ids.Add(f.Update.Id); }
                T.Check(DemoDevice.History(v).Count >= 3, "demo " + n + ": has a past");
                T.Check(PcText.Status(r, r.Device).Headline.Contains("updates for this PC"), "demo " + n + ": status line");
            }
            T.Check(DemoDevice.Device(Vendor.HP).RebootPending == true, "demo: the HP PC shows a pending restart");
        }

        public static void TestDemoScanKindFilter()
        {
            ScanResult r = DemoDevice.Scan(Vendor.Dell, new List<UpdateKind> { UpdateKind.Driver }, CancellationToken.None);
            foreach (UpdateFinding f in r.Findings) T.Equal(UpdateKind.Driver, f.Update.Kind, "demo: only drivers");
            T.Equal(0, r.AvailableOf(UpdateKind.Bios), "demo: no BIOS");
        }

        public static void TestDemoInstallRunner()
        {
            DemoDevice.ClearRecorded();
            ScanResult r = DemoDevice.Scan(Vendor.Dell, null, CancellationToken.None);
            List<UpdateFinding> pick = new List<UpdateFinding>();
            foreach (UpdateFinding f in r.Findings) if (f.Selected && f.State == UpdateState.Available) pick.Add(f);
            T.Check(pick.Count >= 4, "demo install: something is ticked");
            DemoInstallRunner run = new DemoInstallRunner();
            run.StepMs = 0;
            List<InstallProgress> seen = new List<InstallProgress>();
            InstallOptions o = new InstallOptions();
            o.Device = r.Device;
            List<InstallOutcome> outcomes = run.Run(pick, o, delegate (InstallProgress p) { seen.Add(p); }, CancellationToken.None);
            T.Equal(pick.Count, outcomes.Count, "demo install: one outcome each");
            T.Equal(UpdateKind.Bios, outcomes[outcomes.Count - 1].Finding.Update.Kind, "demo install: BIOS last");
            T.Equal(InstallResult.SuccessReboot, outcomes[outcomes.Count - 1].Result, "demo install: BIOS needs a restart");
            T.Equal(InstallResult.Success, outcomes[0].Result, "demo install: a driver is installed");
            T.Check(seen.Count > pick.Count * 3, "demo install: progress is reported");
            bool downloading = false, done = false;
            foreach (InstallProgress p in seen) { if (p.Step == "Downloading" && p.Percent == 100) downloading = true; if (p.Step == "Done") done = true; }
            T.Check(downloading && done, "demo install: download and done steps");
            T.Equal(pick.Count, DemoDevice.History(Vendor.Dell).Count - 5, "demo install: recorded in the demo history");
            ScanResult again = DemoDevice.Scan(Vendor.Dell, null, CancellationToken.None);
            T.Equal(0, again.AvailableCount - (r.AvailableCount - pick.Count), "demo install: the next scan shows them as up to date");
            DemoDevice.ClearRecorded();
        }

        public static void TestDemoInstallCancelStopsAfterTheCurrentOne()
        {
            DemoDevice.ClearRecorded();
            ScanResult r = DemoDevice.Scan(Vendor.Dell, null, CancellationToken.None);
            List<UpdateFinding> pick = new List<UpdateFinding>();
            foreach (UpdateFinding f in r.Findings) if (f.Selected && f.State == UpdateState.Available) pick.Add(f);
            CancellationTokenSource cts = new CancellationTokenSource();
            DemoInstallRunner run = new DemoInstallRunner();
            run.StepMs = 0;
            int finished = 0;
            List<InstallOutcome> outcomes = run.Run(pick, new InstallOptions(), delegate (InstallProgress p)
            {
                if (p.Step == "Done" && ++finished == 2) cts.Cancel();
            }, cts.Token);
            T.Equal(pick.Count, outcomes.Count, "demo cancel: an outcome for every item");
            T.Equal(InstallResult.Success, outcomes[0].Result, "demo cancel: first done");
            T.Equal(InstallResult.Success, outcomes[1].Result, "demo cancel: second done");
            T.Equal(InstallResult.Cancelled, outcomes[2].Result, "demo cancel: the rest is cancelled");
            DemoDevice.ClearRecorded();
        }

        public static void TestHpInstallPrep()
        {
            string cva = Fixture("sp160123.cva");
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.HP;
            u.Id = "sp160123";
            u.MetadataUrl = "https://ftp.hp.com/pub/softpaq/sp160001-160500/sp160123.cva";
            FakeText src = new FakeText();
            src.Text[u.MetadataUrl] = cva;
            CatalogUpdate p = new HpInstallPrep("8B41").Prepare(u, "C:\\x", src, CancellationToken.None);
            T.Check(!string.IsNullOrEmpty(p.InstallCommand), "hp prep: an install command is made from the CVA");
            T.Equal(1, src.Requested.Count, "hp prep: the CVA was fetched once");

            CatalogUpdate other = new CatalogUpdate();
            other.Vendor = Vendor.HP; other.MetadataUrl = u.MetadataUrl;
            try { new HpInstallPrep("9999").Prepare(other, "C:\\x", src, CancellationToken.None); T.Check(false, "hp prep: another model is refused"); }
            catch (InvalidOperationException ex) { T.Check(ex.Message.Contains("not for this PC"), "hp prep: refusal in words: " + ex.Message); }

            CatalogUpdate none = new CatalogUpdate();
            none.Vendor = Vendor.HP;
            try { new HpInstallPrep("8B41").Prepare(none, "C:\\x", src, CancellationToken.None); T.Check(false, "hp prep: no CVA is refused"); }
            catch (InvalidOperationException ex) { T.Check(ex.Message.Contains(".cva"), "hp prep: no CVA in words"); }

            CatalogUpdate nosilent = new CatalogUpdate();
            nosilent.Vendor = Vendor.HP; nosilent.MetadataUrl = "https://ftp.hp.com/pub/softpaq/x.cva";
            src.Text[nosilent.MetadataUrl] = "[Software Title]\r\n[Silent Install]\r\n";
            try { new HpInstallPrep(null).Prepare(nosilent, "C:\\x", src, CancellationToken.None); T.Check(false, "hp prep: no silent install is refused"); }
            catch (InvalidOperationException ex) { T.Check(ex.Message.Contains("silent"), "hp prep: no silent install in words: " + ex.Message); }
        }

        sealed class FakeText : ICatalogSource
        {
            public Dictionary<string, string> Text = new Dictionary<string, string>();
            public List<string> Requested = new List<string>();
            public string GetText(string url, CancellationToken c) { Requested.Add(url); return Text[url]; }
            public string GetCabXml(string url, string inner, bool sig, CancellationToken c) { throw new NotSupportedException(); }
            public bool LastFromCache { get { return false; } }
            public bool LastSignatureChecked { get { return false; } }
        }

        static string Fixture(string name)
        {
            string here = Path.GetDirectoryName(typeof(PcWiringTests).Assembly.Location);
            string[] roots = { ".", "..", here, Path.Combine(here, "..") };
            foreach (string r in roots)
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(r, "tests"), "fixtures"), "hp"), name);
                if (File.Exists(p)) return File.ReadAllText(p);
            }
            throw new FileNotFoundException("Fixture not found: " + name);
        }

        public static void TestVendorRegistryUsesMirrors()
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d[PolicyNames.DellCatalogUrl] = "https://mirror.example.com/dell";
            d[PolicyNames.HpCatalogUrl] = "https://mirror.example.com/hp/";
            With(d, delegate
            {
                Dictionary<Vendor, IVendorCatalog> reg = Wiring.VendorRegistry();
                T.Equal(3, reg.Count, "wiring: three vendors");
                T.Equal("https://mirror.example.com/dell", ((DellCatalog)reg[Vendor.Dell]).BaseUrl, "wiring: Dell mirror");
                T.Equal("https://mirror.example.com/hp", ((HpCatalog)reg[Vendor.HP]).BaseUrl, "wiring: HP mirror");
                T.Equal(LenovoCatalog.DefaultBaseUrl, ((LenovoCatalog)reg[Vendor.Lenovo]).BaseUrl, "wiring: Lenovo default");
            });
            With(new Dictionary<string, object>(), delegate
            {
                T.Equal(DellCatalog.DefaultBaseUrl, ((DellCatalog)Wiring.VendorRegistry()[Vendor.Dell]).BaseUrl, "wiring: no mirror, default URL");
            });
        }

        public static void TestPolicyShapesTheScan()
        {
            DemoMode.Force = true;
            try
            {
                Dictionary<string, object> d = new Dictionary<string, object>();
                d[PolicyNames.DisableBiosUpdates] = 1;
                With(d, delegate
                {
                    ScanResult r = PcService.Refine(DemoDevice.Scan(Vendor.Dell, PcSettings.ScanKinds(), CancellationToken.None));
                    T.Equal(0, r.AvailableOf(UpdateKind.Bios), "policy: no BIOS offered");
                    foreach (UpdateFinding f in r.Findings) T.Check(f.Update.Kind != UpdateKind.Bios, "policy: no BIOS in the list");
                });
                d = new Dictionary<string, object>();
                d[PolicyNames.AllowedKinds] = "driver,firmware";
                With(d, delegate
                {
                    ScanResult r = PcService.Refine(DemoDevice.Scan(Vendor.Dell, PcSettings.ScanKinds(), CancellationToken.None));
                    foreach (UpdateFinding f in r.Findings) T.Check(f.Update.Kind == UpdateKind.Driver || f.Update.Kind == UpdateKind.Firmware, "policy: only drivers and firmware: " + f.Update.Kind);
                    T.Check(r.AvailableCount > 0, "policy: those are still found");
                    T.Equal(r.AvailableOf(UpdateKind.Driver) + r.AvailableOf(UpdateKind.Firmware), r.AvailableCount, "policy: counts are made again");
                });
                d = new Dictionary<string, object>();
                d[PolicyNames.AllowedKinds] = "nothing";
                With(d, delegate
                {
                    ScanResult r = PcService.Refine(DemoDevice.Scan(Vendor.Dell, PcSettings.ScanKinds(), CancellationToken.None));
                    T.Equal(0, r.Findings.Count, "policy: a list with no known kind allows nothing");
                });
            }
            finally { DemoMode.Force = null; }
        }

        public static void TestSettingsRules()
        {
            T.Check(PcSettings.ValidProxy("http://proxy.example.com:8080"), "settings: http proxy");
            T.Check(PcSettings.ValidProxy("https://proxy.example.com"), "settings: https proxy");
            T.Check(!PcSettings.ValidProxy("proxy.example.com:8080"), "settings: no scheme");
            T.Check(!PcSettings.ValidProxy("ftp://proxy.example.com"), "settings: not ftp");
            T.Check(!PcSettings.ValidProxy("http://user:pw@proxy.example.com"), "settings: no password in the address");
            T.Check(!PcSettings.ValidProxy(""), "settings: empty");
            Dictionary<string, object> d = new Dictionary<string, object>();
            d[PolicyNames.RequireAcPower] = 1;
            With(d, delegate { T.Check(!PcSettings.AllowBiosOnBattery, "settings: the policy locks battery off"); });
        }

        public static void TestCliHandles()
        {
            foreach (string a in new string[] { "/scan", "/SCAN", "-scan", "--scan", "/install", "/detect", "--detect", "/help", "/?", "-?", "--help", "/scan:x" })
                T.Check(Cli.Handles(new string[] { a }), "cli: handles " + a);
            foreach (string a in new string[] { "--shot", "--page", "scan", "C:\\x.intunewin", "--demo", "/other", "" })
                T.Check(!Cli.Handles(new string[] { a }), "cli: leaves " + a + " to the window");
            T.Check(!Cli.Handles(null) && !Cli.Handles(new string[0]), "cli: no arguments");
        }

        // What Intune remediation reads (RemediationScripts' Get-Summary): a list named updates with state and title.
        public static void TestCliJsonMatchesTheRemediationScript()
        {
            ScanResult r = DemoDevice.Scan(Vendor.Dell, null, CancellationToken.None);
            CliArgs a = PatchCli.Parse(new string[] { "/detect", "/kind", "driver,bios" });
            string json = PatchCli.BuildJson(r, null, a, new CliPolicy(), 1, null);
            Dictionary<string, object> root = Json.Parse(json) as Dictionary<string, object>;
            T.Check(root != null, "cli json: parses");
            List<object> updates = root != null ? root["updates"] as List<object> : null;
            T.Check(updates != null && updates.Count > 0, "cli json: a list named updates");
            int available = 0;
            foreach (object o in updates)
            {
                Dictionary<string, object> u = (Dictionary<string, object>)o;
                T.Check(u.ContainsKey("title") && u.ContainsKey("state"), "cli json: every update has a title and a state");
                // The script compares with -eq, which does not care about case.
                if (string.Equals((string)u["state"], "Available", StringComparison.OrdinalIgnoreCase)) available++;
            }
            T.Check(available > 0, "cli json: available updates are found by the script's test");
            T.Check(RemediationScriptBuilder.Build(new RemediationOptions()).Detection.Contains("'updates', 'findings', 'items'"), "cli json: the script reads a list named updates");
        }
    }
}
