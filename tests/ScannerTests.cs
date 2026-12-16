namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.Threading;

    public static class ScannerTests
    {
        static UpdateFinding F(string id, UpdateKind k, UpdateState s, Severity sev, string title)
        {
            UpdateFinding f = new UpdateFinding();
            f.Update = new CatalogUpdate();
            f.Update.Id = id; f.Update.Kind = k; f.Update.Severity = sev; f.Update.Title = title; f.Update.Vendor = Vendor.Dell;
            f.State = s;
            return f;
        }

        static Scanner Make(FakeCatalog c)
        {
            Dictionary<Vendor, IVendorCatalog> d = new Dictionary<Vendor, IVendorCatalog>();
            d[c.V] = c;
            return new Scanner(d);
        }

        static List<UpdateFinding> Sample()
        {
            return new List<UpdateFinding>
            {
                F("a", UpdateKind.Bios, UpdateState.Available, Severity.Recommended, "BIOS 1.16"),
                F("b", UpdateKind.Driver, UpdateState.UpToDate, Severity.Recommended, "Audio"),
                F("c", UpdateKind.Driver, UpdateState.Available, Severity.Optional, "Zebra driver"),
                F("d", UpdateKind.Driver, UpdateState.Available, Severity.Critical, "Network"),
                F("e", UpdateKind.Software, UpdateState.Available, Severity.Recommended, "App"),
                F("f", UpdateKind.Driver, UpdateState.NotApplicable, Severity.Recommended, "Other model"),
                F("g", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "Chipset"),
                F("h", UpdateKind.Firmware, UpdateState.Unknown, Severity.Recommended, "Dock fw"),
                F("i", UpdateKind.Driver, UpdateState.Available, Severity.Recommended, "Camera"),
            };
        }

        public static void TestSortingAndCounts()
        {
            FakeCatalog c = new FakeCatalog();
            c.Findings = Sample();
            ScanResult r = Make(c).Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            T.Check(r.Supported && r.Error == null, "supported");
            List<string> ids = new List<string>();
            foreach (UpdateFinding f in r.Findings) ids.Add(f.Update.Id);
            // Available: drivers by severity (critical first) then title, then software, then BIOS; then unknown, up to date, not applicable.
            T.Equal("d,i,g,c,e,a,h,b,f", string.Join(",", ids.ToArray()), "order");
            T.Equal(6, r.AvailableCount, "available");
            T.Equal(4, r.AvailableOf(UpdateKind.Driver), "driver count");
            T.Equal(1, r.AvailableOf(UpdateKind.Bios), "bios count");
            T.Equal(0, r.AvailableOf(UpdateKind.Dock), "dock count");
            T.Equal(1, r.Count(UpdateState.UpToDate), "up to date");
            T.Equal(1, r.Count(UpdateState.Unknown), "unknown");
            T.Equal(1, r.Count(UpdateState.NotApplicable), "n/a");
        }

        public static void TestSelectedRule()
        {
            FakeCatalog c = new FakeCatalog();
            c.Findings = Sample();
            foreach (UpdateFinding f in c.Findings) f.Selected = true;
            ScanResult r = Make(c).Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            Dictionary<string, bool> sel = new Dictionary<string, bool>();
            foreach (UpdateFinding f in r.Findings) sel[f.Update.Id] = f.Selected;
            T.Check(sel["d"] && sel["e"] && sel["a"], "critical, recommended and BIOS selected");
            T.Check(!sel["c"], "optional not selected");
            T.Check(!sel["b"] && !sel["h"] && !sel["f"], "not available is never selected");
        }

        public static void TestKindFilterAndNotApplicable()
        {
            FakeCatalog c = new FakeCatalog();
            c.Findings = Sample();
            Scanner s = Make(c);
            s.AllowedKinds = new List<UpdateKind> { UpdateKind.Driver, UpdateKind.Firmware };
            ScanResult r = s.Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            foreach (UpdateFinding f in r.Findings) T.Check(f.Update.Kind == UpdateKind.Driver || f.Update.Kind == UpdateKind.Firmware, "only chosen kinds: " + f.Update.Id);
            T.Equal(4, r.AvailableCount, "available after filter");
            s.IncludeNotApplicable = false;
            r = s.Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            T.Equal(0, r.Count(UpdateState.NotApplicable), "not applicable dropped");
        }

        public static void TestUnsupportedAndErrors()
        {
            FakeCatalog c = new FakeCatalog();
            Scanner s = Make(c);
            DeviceInfo d = TestKit.Device();
            d.Vendor = Vendor.Unknown; d.Manufacturer = "Acme";
            ScanResult r = s.Scan(d, new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            T.Check(!r.Supported && r.UnsupportedReason.Contains("Acme") && r.Findings.Count == 0, "other maker");
            d = TestKit.Device(); d.Vendor = Vendor.HP;
            r = s.Scan(d, new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            T.Check(!r.Supported, "no engine for HP");
            c.Supported = false;
            r = s.Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            T.Check(!r.Supported && r.UnsupportedReason.Contains("0BDA"), "model not matched, id named");
            c.Supported = true;
            c.LoadError = new System.IO.IOException("offline");
            r = s.Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            T.Check(r.Supported && r.Error != null && r.Error.Contains("offline") && r.Findings.Count == 0, "load error");
            c.LoadError = null;
            c.EvaluateError = new InvalidOperationException("bad data");
            r = s.Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null);
            T.Check(r.Error != null && r.Error.Contains("bad data"), "evaluate error");
            c.EvaluateError = new OperationCanceledException();
            bool threw = false;
            try { s.Scan(TestKit.Device(), new FakeSource(), new FakeProbe(), CancellationToken.None, null); } catch (OperationCanceledException) { threw = true; }
            T.Check(threw, "cancel goes up");
        }

        public static void TestDeviceWarningsAndDuration()
        {
            FakeCatalog c = new FakeCatalog();
            c.Findings = new List<UpdateFinding>();
            DeviceInfo d = TestKit.Device();
            d.Warnings.Add("BitLocker status needs administrator rights.");
            List<string> log = new List<string>();
            ScanResult r = Make(c).Scan(d, new FakeSource(), new FakeProbe(), CancellationToken.None, delegate (string s) { log.Add(s); });
            T.Check(r.Warnings.Contains("BitLocker status needs administrator rights."), "device warnings carried");
            T.Check(r.Duration >= TimeSpan.Zero && log.Count > 0, "duration and log");
        }
    }
}
