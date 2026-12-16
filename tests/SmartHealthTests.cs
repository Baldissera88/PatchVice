namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;

    public static class SmartHealthTests
    {
        static TouchedUpdate Touch(string id, string title, params string[] hw)
        {
            TouchedUpdate t = new TouchedUpdate();
            t.Vendor = Vendor.Dell; t.Id = id; t.Title = title;
            t.HardwareIds.AddRange(hw);
            t.InstalledAt = new DateTime(2026, 12, 16, 17, 30, 0);
            return t;
        }

        static ProblemDevice Prob(string id, string name, int code, params string[] hw)
        {
            ProblemDevice p = new ProblemDevice();
            p.DeviceId = id; p.Name = name; p.Code = code;
            p.HardwareIds.AddRange(hw);
            return p;
        }

        static readonly DateTime Now = new DateTime(2026, 12, 17, 8, 0, 0);
        const string WifiDev = "PCI\\VEN_8086&DEV_51F0&SUBSYS_00948086&REV_01";

        public static void TestNewProblemMatchesTouchedUpdate()
        {
            List<TouchedUpdate> touched = new List<TouchedUpdate> { Touch("w1", "Intel Wi-Fi 6E AX211 driver 23.80.0.4", "PCI\\VEN_8086&DEV_51F0") };
            List<ProblemDevice> after = new List<ProblemDevice> { Prob("PCI\\VEN_8086&DEV_51F0\\3&1&0", "Intel Wi-Fi 6E AX211", 43, WifiDev) };
            List<HealthFinding> f = SmartHealth.Compare(new List<ProblemDevice>(), after, touched, Now);
            T.Equal(1, f.Count, "one finding");
            T.Equal("Intel Wi-Fi 6E AX211 has a problem (code 43) after Intel Wi-Fi 6E AX211 driver 23.80.0.4 was installed. PatchVice holds this update on this PC.", f[0].Text, "plain text");
            T.Check(f[0].CheckedAt == Now && f[0].Device == after[0] && f[0].Update == touched[0], "finding fields");
        }

        public static void TestNoFindingWhenNotOurs()
        {
            List<TouchedUpdate> touched = new List<TouchedUpdate> { Touch("w1", "Wi-Fi", "PCI\\VEN_8086&DEV_51F0") };
            List<ProblemDevice> after = new List<ProblemDevice> { Prob("USB\\VID_1&PID_2\\x", "USB thing", 28, "USB\\VID_0BDA&PID_8153") };
            T.Equal(0, SmartHealth.Compare(null, after, touched, Now).Count, "a problem device no update touched");
            T.Equal(0, SmartHealth.Compare(null, after, new List<TouchedUpdate>(), Now).Count, "nothing touched");
            T.Equal(0, SmartHealth.Compare(null, null, touched, Now).Count, "no after list");
        }

        public static void TestProblemAlreadyThereBefore()
        {
            List<TouchedUpdate> touched = new List<TouchedUpdate> { Touch("w1", "Wi-Fi", "PCI\\VEN_8086&DEV_51F0") };
            ProblemDevice p = Prob("PCI\\VEN_8086&DEV_51F0\\3&1&0", "Wi-Fi", 43, WifiDev);
            List<ProblemDevice> before = new List<ProblemDevice> { Prob("pci\\ven_8086&dev_51f0\\3&1&0", "Wi-Fi", 10, WifiDev) };
            T.Equal(0, SmartHealth.Compare(before, new List<ProblemDevice> { p }, touched, Now).Count, "already had a problem (any case)");
            before[0].Code = 0;
            T.Equal(1, SmartHealth.Compare(before, new List<ProblemDevice> { p }, touched, Now).Count, "code was 0 before");
            T.Equal(0, SmartHealth.Compare(null, new List<ProblemDevice> { Prob(p.DeviceId, "Wi-Fi", 0, WifiDev) }, touched, Now).Count, "code 0 is no problem");
        }

        public static void TestRankNeedsTwo()
        {
            // A compatible id only (rank 1) is not enough; a bare vendor prefix names no device.
            List<TouchedUpdate> touched = new List<TouchedUpdate> { Touch("v", "Vendor wide", "PCI\\VEN_8086") };
            List<ProblemDevice> after = new List<ProblemDevice> { Prob("PCI\\VEN_8086&DEV_9999\\1", "Other Intel", 43, "PCI\\VEN_8086&DEV_9999") };
            T.Equal(0, SmartHealth.Compare(null, after, touched, Now).Count, "maker prefix only");
            touched[0].HardwareIds.Clear(); touched[0].HardwareIds.Add("PCI\\VEN_8086&DEV_9999&SUBSYS_00948086");
            T.Equal(0, SmartHealth.Compare(null, after, touched, Now).Count, "more specific than the device");
        }

        public static void TestBestUpdateWinsAndOneFindingPerDevice()
        {
            List<TouchedUpdate> touched = new List<TouchedUpdate>
            {
                Touch("a", "Generic", "PCI\\VEN_8086&DEV_51F0"),
                Touch("b", "Exact", WifiDev)
            };
            List<ProblemDevice> after = new List<ProblemDevice> { Prob("PCI\\VEN_8086&DEV_51F0\\3&1&0", "Wi-Fi", 43, WifiDev) };
            List<HealthFinding> f = SmartHealth.Compare(null, after, touched, Now);
            T.Equal(1, f.Count, "one finding per device");
            T.Equal("b", f[0].Update.Id, "the best match is blamed");
        }

        public static void TestMatchesByInstanceId()
        {
            List<TouchedUpdate> touched = new List<TouchedUpdate> { Touch("w", "Wi-Fi", "PCI\\VEN_8086&DEV_51F0") };
            List<ProblemDevice> after = new List<ProblemDevice> { Prob("PCI\\VEN_8086&DEV_51F0&SUBSYS_1&REV_01\\3&1&0", null, 43) };
            List<HealthFinding> f = SmartHealth.Compare(null, after, touched, Now);
            T.Equal(1, f.Count, "no hardware ids: the instance id is used");
            T.Check(f[0].Text.StartsWith("A device has a problem (code 43)"), "no name");
        }

        public static void TestHoldKeys()
        {
            TouchedUpdate t = Touch("w1", "Wi-Fi", "x"); t.Family = "WIFI-FAM";
            TouchedUpdate u = Touch("w2", "Other", "y");
            HealthFinding a = new HealthFinding(); a.Update = t;
            HealthFinding b = new HealthFinding(); b.Update = u;
            HealthFinding dup = new HealthFinding(); dup.Update = t;
            HealthFinding none = new HealthFinding();
            List<string> keys = SmartHealth.HoldKeysFor(new List<HealthFinding> { a, b, dup, none, null });
            T.Equal(3, keys.Count, "keys: vendor:id, family, vendor:id");
            T.Check(keys.Contains("Dell:w1") && keys.Contains("WIFI-FAM") && keys.Contains("Dell:w2"), "key content");
            T.Equal(0, SmartHealth.HoldKeysFor(null).Count, "null list");
        }

        public static void TestHeldAfterFinding()
        {
            // The keys block the update in the planner.
            List<TouchedUpdate> touched = new List<TouchedUpdate> { Touch("w1", "Wi-Fi", "PCI\\VEN_8086&DEV_51F0") };
            List<HealthFinding> f = SmartHealth.Compare(null, new List<ProblemDevice> { Prob("PCI\\VEN_8086&DEV_51F0\\1", "Wi-Fi", 43) }, touched, Now);
            SmartState st = new SmartState();
            st.LocalHolds.AddRange(SmartHealth.HoldKeysFor(f));
            UpdateFinding uf = SmartTestKit.F(UpdateKind.Driver, "w1", "Wi-Fi driver", null, Severity.Recommended);
            SmartSignals g = SmartTestKit.Sig(new DateTime(2026, 12, 18, 10, 0, 0)); g.UserSignedIn = false;
            SmartPlan plan = SmartPlanner.Plan(new List<UpdateFinding> { uf }, SmartTestKit.S(Ring.Pilot), st, g, new DeviceInfo());
            T.Equal(WaitReason.Held, plan.Items[0].Reason, "held on this PC after the finding");
        }

        public static void TestDisruptiveAndRestartRules()
        {
            CatalogUpdate u = new CatalogUpdate();
            T.Check(!SmartDisruptive.NeedsRestart(u), "plain driver needs no restart");
            u.Kind = UpdateKind.Bios; T.Check(SmartDisruptive.NeedsRestart(u), "BIOS");
            u.Kind = UpdateKind.Firmware; T.Check(SmartDisruptive.NeedsRestart(u), "firmware");
            u.Kind = UpdateKind.Driver; u.RebootRequired = true; T.Check(SmartDisruptive.NeedsRestart(u), "RebootRequired");
            u.RebootRequired = false; u.Reboot = RebootBehavior.Required; T.Check(SmartDisruptive.NeedsRestart(u), "Reboot Required");
            u.Reboot = RebootBehavior.Shutdown; T.Check(SmartDisruptive.NeedsRestart(u), "Reboot Shutdown");
            u.Reboot = RebootBehavior.None; T.Check(!SmartDisruptive.NeedsRestart(u), "Reboot None");
            T.Check(!SmartDisruptive.NeedsRestart(null), "null");

            string[] classes = { "Display", "Net", "Bluetooth", "MEDIA", "AudioEndpoint", "USB", "Camera", "Image", "display" };
            foreach (string c in classes)
            {
                UpdateFinding f = SmartTestKit.F(UpdateKind.Driver, "x", "Some driver", null, Severity.Recommended);
                f.MatchedDriver = new InstalledDriver(); f.MatchedDriver.DeviceClass = c;
                T.Check(SmartDisruptive.IsDisruptive(f), "class " + c);
            }
            foreach (string c in new string[] { "HIDClass", "System", "Keyboard", "Mouse", "Bluetoothish" })
            {
                UpdateFinding f = SmartTestKit.F(UpdateKind.Driver, "x", "Some driver", null, Severity.Recommended);
                f.MatchedDriver = new InstalledDriver(); f.MatchedDriver.DeviceClass = c;
                T.Check(!SmartDisruptive.IsDisruptive(f), "class " + c + " is fine");
            }
            string[] words = { "Intel Graphics Driver", "Realtek Audio", "Intel Wi-Fi 6E", "Intel WiFi", "Wireless LAN", "Intel WLAN", "Ethernet Controller", "Intel LAN driver",
                "Network adapter", "Bluetooth", "Sound Blaster", "USB Camera", "Thunderbolt", "USB 3.0 Controller", "Dock firmware", "Display link" };
            foreach (string w in words)
                T.Check(SmartDisruptive.IsDisruptive(SmartTestKit.F(UpdateKind.Driver, "x", w, null, Severity.Recommended)), "title " + w);
            string[] fine = { "Intel Chipset", "Planner utility", "Card reader", "Storage RST", "Management Engine", "Keyboard filter", "Dockerizer", "Fan control" };
            foreach (string w in fine)
                T.Check(!SmartDisruptive.IsDisruptive(SmartTestKit.F(UpdateKind.Driver, "x", w, null, Severity.Recommended)), "title " + w + " is fine");
            T.Check(SmartDisruptive.IsDisruptive(SmartTestKit.F(UpdateKind.Dock, "x", "Plain name", null, Severity.Recommended)), "dock kind");
            T.Check(!SmartDisruptive.IsDisruptive(SmartTestKit.F(UpdateKind.Software, "x", "Intel Graphics Command Center", null, Severity.Recommended)), "software is never disruptive");
            UpdateFinding cat = SmartTestKit.F(UpdateKind.Driver, "x", "Driver 1.2", null, Severity.Recommended);
            cat.Update.Category = "Network";
            T.Check(SmartDisruptive.IsDisruptive(cat), "vendor category word");
            T.Check(!SmartDisruptive.IsDisruptive(null), "null");
        }

        public static void TestSmartText()
        {
            DateTime now = new DateTime(2026, 12, 16, 9, 0, 0);
            T.Equal("today at 09:00", SmartText.At(new DateTime(2026, 12, 16, 9, 0, 0), now), "today");
            T.Equal("tonight at 17:00", SmartText.At(new DateTime(2026, 12, 16, 17, 0, 0), now), "tonight");
            T.Equal("tomorrow at 22:00", SmartText.At(new DateTime(2026, 12, 17, 22, 0, 0), now), "tomorrow");
            T.Equal("Wednesday 23 Dec at 17:00", SmartText.At(new DateTime(2026, 12, 23, 17, 0, 0), now), "next week");
            T.Equal("Thursday 7 Jan at 07:05", SmartText.At(new DateTime(2027, 1, 7, 7, 5, 0), now), "no leading zero on the day");
            T.Equal("yesterday", SmartText.Day(new DateTime(2026, 12, 15, 9, 0, 0), now), "yesterday");
            T.Equal("tomorrow", SmartText.Day(new DateTime(2026, 12, 17, 0, 1, 0), new DateTime(2026, 12, 16, 23, 59, 0)), "tomorrow across midnight");
            T.Equal("17:00", SmartText.Clock(17 * 60), "clock from minutes");
            T.Equal("1 update", SmartText.Count(1, "update"), "one");
            T.Equal("3 updates", SmartText.Count(3, "update"), "many");
            T.Equal("15 minutes", SmartText.Span(TimeSpan.FromMinutes(15)), "15 minutes");
            T.Equal("2 hours", SmartText.Span(TimeSpan.FromHours(2)), "2 hours");
            T.Equal("3 days", SmartText.Span(TimeSpan.FromDays(3)), "3 days");
        }
    }
}
