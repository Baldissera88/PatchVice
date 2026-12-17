namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // 1.2.4: restart exit codes win over success codes, the check after an install, and the installs that wait for a restart
    // (the Lenovo ThinkPad P16s Gen 3, 21KS: nzbef01w exit 0 and nzbli04w exit 3010, both still on the old version after the install).
    public static class RestartPendingTests
    {
        // ---------- exit codes ----------

        static CatalogUpdate Pkg(Vendor v, int[] success, int[] reboot)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = v; u.Id = "p1"; u.Title = "Test"; u.Version = "1.0";
            u.SuccessCodes.AddRange(success);
            u.RebootCodes.AddRange(reboot);
            return u;
        }

        static InstallResult Map(CatalogUpdate u, int code) { string m; return InstallerRules.MapExit(u, code, out m); }

        public static void TestExitCodeMatrixDellHpLenovo()
        {
            // As the catalogs fill them: Dell 0 / 2, HP 0 / 3010, 1641, 273, Lenovo "0,3010" as success and 3010, 1641 as reboot.
            CatalogUpdate dell = Pkg(Vendor.Dell, new int[] { 0 }, new int[] { 2 });
            CatalogUpdate hp = Pkg(Vendor.HP, new int[] { 0 }, new int[] { 3010, 1641, 273 });
            List<string> w = new List<string>();
            CatalogUpdate lenovo = LenovoCatalog.ParsePackage("<Package id=\"nzbli04w\"><Title><Desc id=\"EN\">Intel Serial IO Driver</Desc></Title><Version>30.100.2627.28</Version>"
                + "<ReleaseDate>2026-12-11</ReleaseDate><Severity type=\"2\"/><PackageType type=\"2\"/>"
                + "<Files><Installer><File><Name>nzbli04w.exe</Name><CRC>" + new string('C', 64) + "</CRC></File></Installer></Files>"
                + "<Install rc=\"0,3010\"><Cmdline>nzbli04w.exe /VERYSILENT</Cmdline></Install></Package>", "https://download.lenovo.com/pccbbs/mobiles/nzbli04w.xml", "Driver", w);
            T.Check(lenovo != null, "the Lenovo package parses");
            T.Check(lenovo.SuccessCodes.Contains(3010), "Lenovo puts 3010 in the success codes (the cause of the bug)");
            foreach (CatalogUpdate u in new CatalogUpdate[] { dell, hp, lenovo })
            {
                string n = u.Vendor + ": ";
                T.Equal(InstallResult.Success, Map(u, 0), n + "0 is success");
                T.Equal(InstallResult.SuccessReboot, Map(u, 3010), n + "3010 is restart");
                T.Equal(InstallResult.SuccessReboot, Map(u, 1641), n + "1641 is restart");
                T.Equal(InstallResult.Failed, Map(u, 5), n + "5 fails");
            }
            T.Equal(InstallResult.SuccessReboot, Map(dell, 2), "Dell 2 is restart");
            T.Equal(InstallResult.SuccessReboot, Map(hp, 273), "HP 273 is restart");
            // Also when a vendor lists them only as success, and when it lists no reboot codes at all.
            foreach (Vendor v in new Vendor[] { Vendor.Dell, Vendor.HP, Vendor.Lenovo })
            {
                CatalogUpdate onlySuccess = Pkg(v, new int[] { 0, 3010, 1641 }, new int[0]);
                T.Equal(InstallResult.SuccessReboot, Map(onlySuccess, 3010), v + ": 3010 only in SuccessCodes");
                T.Equal(InstallResult.SuccessReboot, Map(onlySuccess, 1641), v + ": 1641 only in SuccessCodes");
                T.Equal(InstallResult.Success, Map(onlySuccess, 0), v + ": 0 still success");
                CatalogUpdate noLists = Pkg(v, new int[0], new int[0]);
                T.Equal(InstallResult.SuccessReboot, Map(noLists, 3010), v + ": 3010 without lists");
                CatalogUpdate otherReboot = Pkg(v, new int[] { 0 }, new int[] { 7 });
                T.Equal(InstallResult.SuccessReboot, Map(otherReboot, 3010), v + ": 3010 when the vendor lists other restart codes");
            }
            string msg;
            InstallerRules.MapExit(lenovo, 3010, out msg);
            T.Check(msg.Contains("Restart the PC"), "the message asks for the restart: " + msg);
        }

        // ---------- the check after the install ----------

        // Says what Windows uses: one value per read, the last one stays.
        sealed class ScriptReader : IInstalledVersionReader
        {
            public List<string> Values = new List<string>();
            public int Reads;
            public string Read(UpdateFinding f)
            {
                string v = Values.Count == 0 ? null : Values[Math.Min(Reads, Values.Count - 1)];
                Reads++;
                return v;
            }
        }

        sealed class Sleeps
        {
            public int Total, Count;
            public void Sleep(int ms) { Total += ms; Count++; }
        }

        static UpdateFinding Intel(string id, string title, string offered, string installed, UpdateKind kind)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Lenovo; u.Id = id; u.Title = title; u.Kind = kind; u.Version = offered; u.CompareVersion = offered;
            UpdateFinding f = new UpdateFinding();
            f.Update = u; f.State = UpdateState.Available; f.InstalledVersion = installed;
            InstalledDriver d = new InstalledDriver();
            d.DeviceId = "ACPI\\INT3F0D\\3&11583659&0"; d.DriverVersion = installed;
            f.MatchedDriver = d;
            f.MatchedHardwareId = "ACPI\\VEN_INT&DEV_1052";
            return f;
        }

        static VerifyResult Verify(UpdateFinding f, InstallResult res, ScriptReader r, Sleeps s)
        {
            return InstallVerify.Check(f, res, "Installed " + f.Update.Version + ".", r, s.Sleep, null);
        }

        public static void TestVerifyChangesAfterTwoPolls()
        {
            UpdateFinding f = Intel("nzbef01w", "Intel HID Event Filter Driver", "2.2.2.20", "2.2.2.18", UpdateKind.Driver);
            ScriptReader r = new ScriptReader(); r.Values.AddRange(new string[] { "2.2.2.18", "2.2.2.18", "2.2.2.20" });
            Sleeps s = new Sleeps();
            VerifyResult v = Verify(f, InstallResult.Success, r, s);
            T.Equal(InstallResult.Success, v.Result, "now used: the result stays");
            T.Equal("Installed 2.2.2.20. Windows now uses 2.2.2.20.", v.Message, "message");
            T.Equal(3, r.Reads, "three reads");
            T.Equal(2, s.Count, "two waits");
            T.Equal(6000, s.Total, "3 s each");
            // A restart code with the new version already in use keeps the restart.
            r = new ScriptReader(); r.Values.Add("2.2.2.21");
            v = Verify(f, InstallResult.SuccessReboot, r, s = new Sleeps());
            T.Equal(InstallResult.SuccessReboot, v.Result, "restart code keeps the restart");
            T.Check(v.Message.StartsWith("Installed 2.2.2.20. Windows now uses 2.2.2.21."), "a higher version counts: " + v.Message);
            T.Equal(0, s.Count, "no wait when it is right at once");
        }

        public static void TestVerifyNeverChangesExitZero()
        {
            UpdateFinding f = Intel("nzbef01w", "Intel HID Event Filter Driver", "2.2.2.20", "2.2.2.18", UpdateKind.Driver);
            ScriptReader r = new ScriptReader(); r.Values.Add("2.2.2.18");
            Sleeps s = new Sleeps();
            VerifyResult v = Verify(f, InstallResult.Success, r, s);
            T.Equal(InstallResult.SuccessReboot, v.Result, "exit 0 but the old version: restart");
            T.Equal("The installer finished, but Windows still uses 2.2.2.18. It usually switches after a restart.", v.Message, "message");
            T.Equal(15000, s.Total, "waited 15 s");
            T.Equal(6, r.Reads, "six reads");
            T.Check(v.Log.Contains("still uses 2.2.2.18"), "logged: " + v.Log);
        }

        public static void TestVerifyNeverChangesRestartCode()
        {
            UpdateFinding f = Intel("nzbli04w", "Intel Serial IO Driver", "30.100.2627.28", "30.100.2527.40", UpdateKind.Driver);
            ScriptReader r = new ScriptReader(); r.Values.Add("30.100.2527.40");
            VerifyResult v = Verify(f, InstallResult.SuccessReboot, r, new Sleeps());
            T.Equal(InstallResult.SuccessReboot, v.Result, "stays a restart");
            T.Equal("Installed. Windows uses the new driver after a restart (now 30.100.2527.40).", v.Message, "message");
        }

        public static void TestVerifyUnreadable()
        {
            UpdateFinding f = Intel("nzbef01w", "Intel HID Event Filter Driver", "2.2.2.20", "2.2.2.18", UpdateKind.Driver);
            ScriptReader r = new ScriptReader();
            Sleeps s = new Sleeps();
            VerifyResult v = Verify(f, InstallResult.Success, r, s);
            T.Equal(InstallResult.Success, v.Result, "unreadable: the result stays");
            T.Equal("Installed 2.2.2.20. (not verified)", v.Message, "message");
            T.Equal(15000, s.Total, "tried for 15 s");
            v = Verify(f, InstallResult.SuccessReboot, new ScriptReader(), new Sleeps());
            T.Equal(InstallResult.SuccessReboot, v.Result, "restart stays");
            // Not comparable.
            r = new ScriptReader(); r.Values.Add("preview");
            v = Verify(f, InstallResult.Success, r, new Sleeps());
            T.Equal(InstallResult.Success, v.Result, "not comparable: the result stays");
            T.Check(v.Message.EndsWith("(not verified)"), "not verified: " + v.Message);
        }

        public static void TestVerifyBiosFirmwareSoftware()
        {
            ScriptReader r = new ScriptReader(); r.Values.Add("1.29");
            UpdateFinding bios = Intel("n3b", "BIOS", "1.30", "1.29", UpdateKind.Bios);
            Sleeps s = new Sleeps();
            VerifyResult v = Verify(bios, InstallResult.SuccessReboot, r, s);
            T.Equal(InstallResult.SuccessReboot, v.Result, "BIOS stays a restart");
            T.Equal(0, r.Reads, "a BIOS version is never read");
            T.Equal(0, s.Count, "and nothing is waited for");
            // Firmware is checked like a driver.
            UpdateFinding fw = Intel("fw1", "Firmware", "5.0", "4.0", UpdateKind.Firmware);
            r = new ScriptReader(); r.Values.Add("4.0");
            T.Equal(InstallResult.SuccessReboot, Verify(fw, InstallResult.Success, r, new Sleeps()).Result, "firmware unchanged with exit 0");
            // Software: still listed at the old version is a warning, not a restart.
            UpdateFinding sw = Intel("sw1", "Some App", "5.0", "4.0", UpdateKind.Software);
            r = new ScriptReader(); r.Values.Add("4.0");
            v = Verify(sw, InstallResult.Success, r, new Sleeps());
            T.Equal(InstallResult.Success, v.Result, "software stays a success");
            T.Equal("Installed, but Windows still lists 4.0.", v.Message, "software message");
            T.Check(v.Warn, "with a warning");
            r = new ScriptReader(); r.Values.AddRange(new string[] { "4.0", "5.0" });
            v = Verify(sw, InstallResult.Success, r, new Sleeps());
            T.Equal("Installed 5.0. Windows now lists 5.0.", v.Message, "software now listed");
        }

        public static void TestDriverLookupDeviceIdChanged()
        {
            string hw = "ACPI\\VEN_INT&DEV_1052";
            List<DriverRow> rows = new List<DriverRow>();
            DriverRow a = new DriverRow(); a.DeviceId = "ACPI\\INT3F0D\\NEW"; a.Version = "2.2.2.20"; a.HardwareIds.Add(hw); rows.Add(a);
            DriverRow b = new DriverRow(); b.DeviceId = "ACPI\\OTHER\\1"; b.Version = "9.9.9.9"; b.HardwareIds.Add("ACPI\\VEN_OTHER"); rows.Add(b);
            T.Equal("2.2.2.20", DriverLookup.Pick(rows, "ACPI\\INT3F0D\\OLD", hw), "the old instance id is gone: found by hardware id");
            T.Equal("2.2.2.20", DriverLookup.Pick(rows, "acpi\\int3f0d\\new", hw), "same instance id, any case");
            T.Equal("9.9.9.9", DriverLookup.Pick(rows, "ACPI\\OTHER\\1", hw), "the instance id comes first");
            T.Check(DriverLookup.Pick(rows, "ACPI\\INT3F0D\\OLD", null) == null, "no hardware id: not found");
            T.Check(DriverLookup.Pick(rows, "ACPI\\X", "ACPI\\VEN_NONE") == null, "no match");
        }

        // ---------- through the installer ----------

        sealed class Rig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public FakeFetcher Fetcher = new FakeFetcher();
            public FakeRunner Runner = new FakeRunner();
            public FakeEnv Env = new FakeEnv();
            public History History;
            public PendingStore Pending;
            public Sleeps Sleeps = new Sleeps();
            public Rig()
            {
                History = new History(Path.Combine(Dir, "History.jsonl"));
                Pending = new PendingStore(Path.Combine(Dir, "Pending.json"));
            }
            public Installer Installer()
            {
                Installer i = new Installer(new Downloader(Fetcher, Path.Combine(Dir, "dl")), Runner, Env, History);
                i.Pending = Pending;
                return i;
            }
            public InstallOptions Options(IInstalledVersionReader reader)
            {
                InstallOptions o = new InstallOptions();
                o.LogFolder = Path.Combine(Dir, "logs");
                o.VersionReader = reader;
                o.Sleep = Sleeps.Sleep;
                return o;
            }
            public UpdateFinding Make(string id, string title, string offered, string installed)
            {
                UpdateFinding f = TestKit.Update(Fetcher, id, UpdateKind.Driver, "payload-" + id);
                f.Update.Vendor = Vendor.Lenovo; f.Update.Title = title; f.Update.Version = offered; f.Update.CompareVersion = offered;
                f.InstalledVersion = installed;
                InstalledDriver d = new InstalledDriver(); d.DeviceId = "ACPI\\" + id + "\\1"; d.DriverVersion = installed;
                f.MatchedDriver = d;
                return f;
            }
            public void Dispose() { TestKit.Delete(Dir); }
        }

        // The log of the 21KS: both installs ended well and Windows still used the old drivers.
        public static void TestInstaller21KSBothStayOnOldVersion()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding hid = r.Make("nzbef01w", "Intel HID Event Filter Driver", "2.2.2.20", "2.2.2.18");
                UpdateFinding sio = r.Make("nzbli04w", "Intel Serial IO Driver", "30.100.2627.28", "30.100.2527.40");
                hid.Update.SuccessCodes.Clear(); hid.Update.SuccessCodes.Add(0);
                sio.Update.SuccessCodes.Clear(); sio.Update.SuccessCodes.AddRange(new int[] { 0, 3010 });
                r.Runner.Exit = delegate (string exe, string args) { return args.Contains("nzbli04w") ? 3010 : 0; };
                // Windows keeps the old version of both, for the pre-install read and every read after it.
                Dictionary<string, string> now = new Dictionary<string, string>();
                now["nzbef01w"] = "2.2.2.18"; now["nzbli04w"] = "30.100.2527.40";
                InstallOptions o = r.Options(new MapReader(now));
                List<InstallOutcome> oc = r.Installer().Run(new List<UpdateFinding> { hid, sio }, o, null, CancellationToken.None);
                T.Equal(2, oc.Count, "two outcomes");
                foreach (InstallOutcome x in oc) T.Equal(InstallResult.SuccessReboot, x.Result, x.Finding.Update.Id + " needs a restart: " + x.Message);
                T.Equal("The installer finished, but Windows still uses 2.2.2.18. It usually switches after a restart.", oc[0].Message, "nzbef01w message");
                T.Equal("Installed. Windows uses the new driver after a restart (now 30.100.2527.40).", oc[1].Message, "nzbli04w message");
                T.Equal(2, r.Env.Marked.Count, "the restart is marked for both");
                string w;
                List<PendingEntry> p = r.Pending.Load(out w);
                T.Equal(2, p.Count, "both are in Pending.json");
                T.Equal("nzbef01w", p[0].Id, "first id");
                T.Equal("Lenovo", p[0].Vendor, "vendor");
                T.Equal("2.2.2.20", p[0].Version, "version");
                T.Equal("ACPI\\nzbef01w\\1", p[0].DeviceId, "device id");
                T.Check(p[0].BootAt.HasValue && p[0].BootAt.Value == r.Env.Boot.Value, "boot time at the install");
                string log = ReadLog(o);
                T.Check(log.Contains("Treated as waiting for a restart"), "logged clearly");
                T.Check(log.Contains("Run finished: 0 installed, 2 need a restart, 0 failed, 0 other."), "the summary of the run: " + log);
                string cli = PatchCli.InstallSummary(oc);
                T.Check(cli.Contains("0 installed, 2 installed and need a restart, 0 failed"), "CLI summary: " + cli);
                T.Equal(3010, PatchCli.ExitCodeForInstall(oc), "CLI exit code 3010");
            }
        }

        sealed class MapReader : IInstalledVersionReader
        {
            readonly Dictionary<string, string> now;
            public MapReader(Dictionary<string, string> now) { this.now = now; }
            public string Read(UpdateFinding f) { string v; return now.TryGetValue(f.Update.Id, out v) ? v : null; }
        }

        static string ReadLog(InstallOptions o)
        {
            string all = "";
            foreach (string p in Directory.GetFiles(o.LogFolder, "PatchVice-Install-*.log")) all += File.ReadAllText(p);
            return all;
        }

        // The version changes during the wait: a plain success, nothing is remembered.
        public static void TestInstallerVerifiedIsPlainSuccess()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding f = r.Make("nzbef01w", "Intel HID Event Filter Driver", "2.2.2.20", "2.2.2.18");
                ScriptReader sr = new ScriptReader(); sr.Values.AddRange(new string[] { "2.2.2.18", "2.2.2.18", "2.2.2.18", "2.2.2.20" });
                List<InstallOutcome> oc = r.Installer().Run(new List<UpdateFinding> { f }, r.Options(sr), null, CancellationToken.None);
                T.Equal(InstallResult.Success, oc[0].Result, "success: " + oc[0].Message);
                T.Equal("Installed 2.2.2.20. Windows now uses 2.2.2.20.", oc[0].Message, "message");
                T.Equal(0, r.Env.Marked.Count, "no restart marked");
                string w;
                T.Equal(0, r.Pending.Load(out w).Count, "nothing pending");
            }
        }

        // The device gets another instance id after the install; the reader finds it by the hardware id.
        sealed class RowsReader : IInstalledVersionReader
        {
            public List<DriverRow> Rows = new List<DriverRow>();
            public string Read(UpdateFinding f) { return DriverLookup.Pick(Rows, f.MatchedDriver.DeviceId, f.MatchedHardwareId); }
        }

        public static void TestInstallerDeviceIdChanged()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding f = r.Make("nzbef01w", "Intel HID Event Filter Driver", "2.2.2.20", "2.2.2.18");
                f.MatchedHardwareId = "ACPI\\VEN_INT&DEV_1052";
                RowsReader rr = new RowsReader();
                DriverRow before = new DriverRow(); before.DeviceId = f.MatchedDriver.DeviceId; before.Version = "2.2.2.18"; before.HardwareIds.Add(f.MatchedHardwareId);
                rr.Rows.Add(before);
                // After the installer ran, the old instance is gone and a new one has the new driver.
                r.Runner.Exit = delegate (string exe, string args)
                {
                    rr.Rows.Clear();
                    DriverRow after = new DriverRow(); after.DeviceId = "ACPI\\nzbef01w\\2"; after.Version = "2.2.2.20"; after.HardwareIds.Add("ACPI\\VEN_INT&DEV_1052");
                    rr.Rows.Add(after);
                    return 0;
                };
                List<InstallOutcome> oc = r.Installer().Run(new List<UpdateFinding> { f }, r.Options(rr), null, CancellationToken.None);
                T.Equal(InstallResult.Success, oc[0].Result, "found by the hardware id: " + oc[0].Message);
                T.Equal("Installed 2.2.2.20. Windows now uses 2.2.2.20.", oc[0].Message, "message");
            }
        }

        public static void TestInstallerSkipsWhatWaitsForRestart()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding f = r.Make("nzbef01w", "Intel HID Event Filter Driver", "2.2.2.20", "2.2.2.18");
                f.RestartPending = true;
                ScriptReader sr = new ScriptReader(); sr.Values.Add("2.2.2.18");
                List<InstallOutcome> oc = r.Installer().Run(new List<UpdateFinding> { f }, r.Options(sr), null, CancellationToken.None);
                T.Equal(InstallResult.Skipped, oc[0].Result, "flagged finding is skipped");
                T.Equal("Installed already; waits for a restart.", oc[0].Message, "message");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
                T.Equal(0, r.Fetcher.Fetched.Count, "nothing was downloaded");
                // A stale finding (not flagged) is skipped through the file too, until the PC has started again.
                UpdateFinding g = r.Make("nzbli04w", "Intel Serial IO Driver", "30.100.2627.28", "30.100.2527.40");
                r.Pending.Add(PendingStore.For(g, new DateTime(2026, 3, 12, 8, 57, 0), r.Env.Boot));
                oc = r.Installer().Run(new List<UpdateFinding> { g }, r.Options(sr), null, CancellationToken.None);
                T.Equal(InstallResult.Skipped, oc[0].Result, "skipped through the file");
                T.Equal(0, r.Runner.Calls.Count, "still nothing ran");
                r.Env.Boot = new DateTime(2026, 3, 12, 9, 30, 0);
                ScriptReader again = new ScriptReader(); again.Values.AddRange(new string[] { "30.100.2527.40", "30.100.2627.28" });
                oc = r.Installer().Run(new List<UpdateFinding> { g }, r.Options(again), null, CancellationToken.None);
                T.Equal(InstallResult.Success, oc[0].Result, "after the restart it installs: " + oc[0].Message);
            }
        }

        // ---------- the file ----------

        static PendingEntry Entry(string vendor, string id, string version, DateTime at, DateTime? boot)
        {
            PendingEntry e = new PendingEntry();
            e.Vendor = vendor; e.Id = id; e.Version = version; e.DeviceId = "ACPI\\X\\1"; e.InstalledAt = at; e.BootAt = boot;
            return e;
        }

        public static void TestPendingStoreWriteAndRead()
        {
            string dir = TestKit.TempDir();
            try
            {
                PendingStore s = new PendingStore(Path.Combine(dir, "Pending.json"));
                string w;
                T.Equal(0, s.Load(out w).Count, "no file: empty");
                T.Check(w == null, "no warning");
                DateTime at = new DateTime(2026, 12, 17, 8, 57, 12), boot = new DateTime(2026, 12, 14, 7, 0, 3);
                T.Check(s.Add(Entry("Lenovo", "nzbef01w", "2.2.2.20", at, boot)) == null, "add");
                T.Check(s.Add(Entry("Lenovo", "nzbli04w", "30.100.2627.28", at, null)) == null, "add without boot time");
                T.Check(s.Add(Entry("Lenovo", "nzbef01w", "2.2.2.21", at.AddMinutes(5), boot)) == null, "the same update replaces its entry");
                List<PendingEntry> l = s.Load(out w);
                T.Equal(2, l.Count, "two entries");
                T.Equal("2.2.2.21", l[1].Version, "replaced");
                T.Equal(at, l[0].InstalledAt, "time round trip");
                T.Check(!l[0].BootAt.HasValue, "no boot time stays none");
                T.Check(l[1].BootAt.HasValue && l[1].BootAt.Value == boot, "boot time round trip");
                T.Equal("ACPI\\X\\1", l[0].DeviceId, "device id round trip");
                T.Check(s.Save(new List<PendingEntry>()) == null && !File.Exists(s.FilePath), "an empty list removes the file");
            }
            finally { TestKit.Delete(dir); }
        }

        public static void TestPendingStoreStrictRead()
        {
            string good = "{\"schema\":1,\"items\":[{\"vendor\":\"Lenovo\",\"id\":\"a\",\"version\":\"1\",\"deviceId\":null,\"installedAt\":\"2026-12-17T08:57:00.0000000+01:00\",\"bootAt\":null}]}";
            T.Check(PendingStore.Parse(good) != null, "the good file parses");
            string[] bad =
            {
                "", "not json", "[]", "{}", "{\"schema\":2,\"items\":[]}", "{\"schema\":\"1\",\"items\":[]}", "{\"schema\":1}", "{\"schema\":1,\"items\":{}}",
                "{\"schema\":1,\"items\":[1]}",
                good.Replace("\"id\":\"a\"", "\"id\":\"\""),
                good.Replace("\"id\":\"a\",", ""),
                good.Replace("2026-12-17T08:57:00.0000000+01:00", "yesterday"),
                good.Replace("\"bootAt\":null", "\"bootAt\":\"nope\""),
                good.Replace("\"deviceId\":null", "\"deviceId\":5"),
                good + " trailing",
                good.Replace("\"id\":\"a\"", "\"id\":\"" + new string('x', 400) + "\"")
            };
            for (int i = 0; i < bad.Length; i++) T.Check(PendingStore.Parse(bad[i]) == null, "bad file " + i + " is refused");
        }

        public static void TestPendingStoreCorruptFileIsSetAside()
        {
            string dir = TestKit.TempDir();
            try
            {
                string path = Path.Combine(dir, "Pending.json");
                File.WriteAllText(path, "{ this is not json");
                PendingStore s = new PendingStore(path);
                string w;
                List<PendingEntry> l = s.Load(out w);
                T.Equal(0, l.Count, "treated as empty");
                T.Check(w != null && w.Contains("set aside"), "warning: " + w);
                T.Check(!File.Exists(path), "the bad file was moved");
                T.Equal(1, Directory.GetFiles(dir, "Pending.json.broken-*").Length, "kept aside");
                T.Check(s.Add(Entry("Lenovo", "a", "1", DateTime.Now, null)) == null, "a new file can be written");
                T.Equal(1, s.Load(out w).Count, "and read");
            }
            finally { TestKit.Delete(dir); }
        }

        static UpdateFinding Found(string id, string version, string installed, UpdateState state)
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Lenovo; u.Id = id; u.Title = "T " + id; u.Kind = UpdateKind.Driver; u.Version = version; u.CompareVersion = version; u.Severity = Severity.Recommended;
            UpdateFinding f = new UpdateFinding();
            f.Update = u; f.State = state; f.InstalledVersion = installed;
            return f;
        }

        public static void TestPendingStoreDropsAfterRebootOrVersionReached()
        {
            string dir = TestKit.TempDir();
            try
            {
                PendingStore s = new PendingStore(Path.Combine(dir, "Pending.json"));
                DateTime at = new DateTime(2026, 12, 17, 8, 57, 0), boot = new DateTime(2026, 12, 14, 7, 0, 0), now = new DateTime(2026, 12, 17, 9, 30, 0);
                string w;
                s.Add(Entry("Lenovo", "a", "2.0", at, boot));
                List<UpdateFinding> scan = new List<UpdateFinding> { Found("a", "2.0", "1.0", UpdateState.Available) };
                T.Equal(1, s.Refresh(boot, now, scan).Count, "same boot: stays");
                T.Equal(1, s.Refresh(boot.AddSeconds(30), now, scan).Count, "a boot time that is a few seconds off: stays");
                T.Equal(1, s.Refresh(null, now, scan).Count, "boot time unknown: stays");
                T.Equal(1, s.Refresh(boot, now, null).Count, "no scan: stays");
                T.Equal(1, s.Refresh(boot, now, new List<UpdateFinding>()).Count, "the kind was left out of the scan: stays");
                // The PC started again after the install.
                T.Equal(0, s.Refresh(at.AddMinutes(20), now, scan).Count, "restarted: dropped");
                T.Equal(0, s.Load(out w).Count, "and gone from the file");
                // Version reached: up to date, or installed version at or above the entry.
                s.Add(Entry("Lenovo", "a", "2.0", at, boot));
                T.Equal(0, s.Refresh(boot, now, new List<UpdateFinding> { Found("a", "2.0", "2.0", UpdateState.UpToDate) }).Count, "up to date: dropped");
                s.Add(Entry("Lenovo", "a", "2.0", at, boot));
                T.Equal(0, s.Refresh(boot, now, new List<UpdateFinding> { Found("a", "3.0", "2.1", UpdateState.Available) }).Count, "installed 2.1 is at or above 2.0: dropped");
                s.Add(Entry("Lenovo", "a", "2.0", at, boot));
                T.Equal(1, s.Refresh(boot, now, new List<UpdateFinding> { Found("a", "3.0", "1.5", UpdateState.Available) }).Count, "installed 1.5 is below 2.0: stays");
                // Another vendor's id is another entry; a very old entry ends.
                T.Equal(0, s.Refresh(boot, now, new List<UpdateFinding> { Found("a", "3.0", "2.5", UpdateState.UpToDate) }).Count, "same id, up to date: dropped");
                s.Add(Entry("Dell", "a", "2.0", at, boot));
                T.Equal(1, s.Refresh(boot, now, new List<UpdateFinding> { Found("a", "2.0", "2.0", UpdateState.UpToDate) }).Count, "a Lenovo finding does not clear a Dell entry");
                s.Add(Entry("Dell", "old", "2.0", at.AddDays(-90), boot));
                T.Equal(1, s.Refresh(boot, now, null).Count, "older than 60 days: dropped");
                // Restarted() on its own: without a boot time at the install it compares with the install time.
                T.Check(PendingStore.Restarted(Entry("Dell", "x", "1", at, null), at.AddHours(1)), "boot after the install time");
                T.Check(!PendingStore.Restarted(Entry("Dell", "x", "1", at, null), at.AddHours(-1)), "boot before the install time");
            }
            finally { TestKit.Delete(dir); }
        }

        // ---------- the scan ----------

        static UpdateFinding Avail(string id, string version, string installed)
        {
            UpdateFinding f = Found(id, version, installed, UpdateState.Available);
            f.Update.Vendor = Vendor.Dell;
            f.Selected = true;
            f.Reason = "Installed " + installed + ", newer " + version;
            return f;
        }

        static ScanResult DoScan(PendingStore store, DeviceInfo d, params UpdateFinding[] findings)
        {
            FakeCatalog cat = new FakeCatalog();
            cat.Findings.AddRange(findings);
            Dictionary<Vendor, IVendorCatalog> m = new Dictionary<Vendor, IVendorCatalog>();
            m[Vendor.Dell] = cat;
            Scanner sc = new Scanner(m);
            sc.Pending = store;
            return sc.Scan(d, new FakeSource(), new FakeProbe(), CancellationToken.None, null);
        }

        public static void TestScannerMarksWhatWaitsForRestart()
        {
            string dir = TestKit.TempDir();
            try
            {
                PendingStore s = new PendingStore(Path.Combine(dir, "Pending.json"));
                DeviceInfo d = TestKit.Device();
                d.ScannedAt = new DateTime(2026, 12, 17, 9, 30, 0);
                d.LastBoot = new DateTime(2026, 12, 14, 7, 0, 0);
                s.Add(Entry("Dell", "nzbef01w", "2.2.2.20", new DateTime(2026, 12, 17, 8, 57, 0), d.LastBoot));
                UpdateFinding hid = Avail("nzbef01w", "2.2.2.20", "2.2.2.18");
                UpdateFinding sio = Avail("nzbli04w", "30.100.2627.28", "30.100.2527.40");
                ScanResult r = DoScan(s, d, hid, sio);
                T.Equal(UpdateState.Available, hid.State, "the state stays Available");
                T.Check(hid.RestartPending, "marked");
                T.Check(!hid.Selected, "not selected");
                T.Equal("Installed at 08:57. It finishes after a restart.", hid.Reason, "reason");
                T.Check(!sio.RestartPending && sio.Selected, "the other one is untouched");
                T.Equal(1, r.AvailableCount, "one is still available");
                T.Equal(1, r.RestartCount, "one waits for the restart");
                T.Check(!Scanner.DefaultSelected(hid), "never recommended");
                T.Equal("Restart needed", PcText.StateText(hid), "UI chip text");
                T.Equal("New", PcText.StateText(sio), "the other chip");
                StatusLine st = PcText.Status(r, d);
                T.Check(st.Detail.Contains("1 more finishes after a restart"), "status mentions it: " + st.Detail);
                List<UpdateFinding> ticked = PcText.Ticked(r.Findings);
                T.Equal(1, ticked.Count, "only the other is ticked");
                // Both wait: the Home line.
                ScanResult both = DoScan(s, d, Avail("nzbef01w", "2.2.2.20", "2.2.2.18"));
                T.Equal(0, both.AvailableCount, "nothing else is available");
                T.Equal("1 update finishes after a restart", PcText.Status(both, d).Headline, "headline for one");
                s.Add(Entry("Dell", "nzbli04w", "30.100.2627.28", new DateTime(2026, 12, 17, 8, 57, 0), d.LastBoot));
                both = DoScan(s, d, Avail("nzbef01w", "2.2.2.20", "2.2.2.18"), Avail("nzbli04w", "30.100.2627.28", "30.100.2527.40"));
                T.Equal("2 updates finish after a restart", PcText.Status(both, d).Headline, "Home status line for two");
                // After the restart the entries go and the findings are plain again.
                d.LastBoot = new DateTime(2026, 12, 17, 9, 10, 0);
                UpdateFinding again = Avail("nzbef01w", "2.2.2.20", "2.2.2.18");
                r = DoScan(s, d, again);
                T.Check(!again.RestartPending && again.Selected, "after the restart it is offered again");
                string w;
                T.Equal(0, s.Load(out w).Count, "the file is emptied");
                // A day other than today shows the day.
                s.Add(Entry("Dell", "nzbef01w", "2.2.2.20", new DateTime(2026, 12, 15, 16, 5, 0), d.LastBoot));
                d.LastBoot = new DateTime(2026, 12, 14, 7, 0, 0);
                UpdateFinding old = Avail("nzbef01w", "2.2.2.20", "2.2.2.18");
                DoScan(s, d, old);
                T.Equal("Installed 15 Dec at 16:05. It finishes after a restart.", old.Reason, "an install from another day");
            }
            finally { TestKit.Delete(dir); }
        }

        public static void TestScannerWithBadFileWarnsAndScansOn()
        {
            string dir = TestKit.TempDir();
            try
            {
                File.WriteAllText(Path.Combine(dir, "Pending.json"), "garbage");
                UpdateFinding f = Avail("a", "2.0", "1.0");
                ScanResult r = DoScan(new PendingStore(Path.Combine(dir, "Pending.json")), TestKit.Device(), f);
                T.Check(!f.RestartPending && f.Selected, "scanned as if nothing waits");
                bool warned = false;
                foreach (string x in r.Warnings) if (x.Contains("wait for a restart")) warned = true;
                T.Check(warned, "a warning says the file was set aside");
            }
            finally { TestKit.Delete(dir); }
        }

        // ---------- Smart updates ----------

        public static void TestSmartPlannerWaitsForPendingRestart()
        {
            DateTime now = SmartTestKit.Wed.AddHours(11);
            SmartSettings st = SmartTestKit.S(Ring.Broad);
            UpdateFinding f = SmartTestKit.Drv("nzbef01w", now.AddDays(-30));
            f.RestartPending = true;
            PlannedUpdate p = SmartTestKit.One(st, SmartTestKit.Ran(now.AddHours(-1)), SmartTestKit.Sig(now), f);
            T.Equal(SmartAction.Wait, p.Action, "waits");
            T.Equal(WaitReason.RestartAlreadyPending, p.Reason, "for the restart that is already needed");
            // The same update without the mark would install now.
            UpdateFinding g = SmartTestKit.Drv("nzbef01w", now.AddDays(-30));
            T.Equal(SmartAction.InstallNow, SmartTestKit.One(st, SmartTestKit.Ran(now.AddHours(-1)), SmartTestKit.Sig(now), g).Action, "unmarked installs");
        }

        public static void TestSmartAgentRecordsRestartForVerifiedSuccessReboot()
        {
            // SuccessReboot from the check after the install is a restart for Smart updates too (RebootNeeded).
            InstallOutcome oc = new InstallOutcome();
            oc.Result = InstallResult.SuccessReboot;
            T.Check(oc.RebootNeeded, "the outcome says a restart is needed");
            T.Check(oc.Success, "and it is a success");
        }

        // ---------- the command line ----------

        sealed class CliRig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public FakeFetcher Fetcher = new FakeFetcher();
            public FakeRunner Runner = new FakeRunner();
            public FakeEnv Env = new FakeEnv();
            public FakeCatalog Catalog = new FakeCatalog();
            public List<string> Out = new List<string>();
            public Dictionary<string, string> Files = new Dictionary<string, string>();
            public CliDeps Deps = new CliDeps();
            public PendingStore Pending;
            public DeviceInfo Device = TestKit.Device();

            public CliRig()
            {
                Pending = new PendingStore(Path.Combine(Dir, "Pending.json"));
                Device.ScannedAt = new DateTime(2026, 12, 17, 9, 30, 0);
                Device.LastBoot = new DateTime(2026, 12, 14, 7, 0, 0);
                Deps.ReadDevice = delegate { return Device; };
                Deps.Source = delegate { return new FakeSource(); };
                Deps.Scanner = delegate
                {
                    Dictionary<Vendor, IVendorCatalog> d = new Dictionary<Vendor, IVendorCatalog>();
                    d[Vendor.Dell] = Catalog;
                    Scanner sc = new Scanner(d);
                    sc.Pending = Pending;
                    return sc;
                };
                Deps.Installer = delegate
                {
                    Installer i = new Installer(new Downloader(Fetcher, Path.Combine(Dir, "dl")), Runner, Env, new History(Path.Combine(Dir, "h.jsonl")));
                    i.Pending = Pending;
                    return i;
                };
                Deps.Probe = delegate { return new FakeProbe(); };
                Deps.Stdout = delegate (string s) { Out.Add(s); };
                Deps.WriteFile = delegate (string p, string t) { Files[p] = t; };
                Deps.Now = delegate { return new DateTime(2026, 12, 17, 9, 30, 0); };
                Deps.Version = "9.9.9";
                Deps.Policy = new CliPolicy();
            }

            public string AllOut() { return string.Join("\n", Out.ToArray()); }
            public void Dispose() { TestKit.Delete(Dir); }
        }

        public static void TestCliExit3010AndSummary()
        {
            using (CliRig r = new CliRig())
            {
                UpdateFinding f = TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "content");
                f.Update.Severity = Severity.Recommended;
                f.Update.SuccessCodes.Clear(); f.Update.SuccessCodes.AddRange(new int[] { 0, 3010 });
                r.Catalog.Findings.Add(f);
                r.Runner.Exit = delegate (string exe, string args) { return 3010; };
                T.Equal(3010, PatchCli.Run(new string[] { "/install", "/json", "out.json" }, r.Deps), "exit 3010 when a restart is needed");
                string o = r.AllOut();
                T.Check(o.Contains("Result: 0 installed, 1 installed and need a restart, 0 failed, 0 skipped or not needed."), "summary text: " + o);
                T.Check(o.Contains("Restart the PC to finish the installation."), "asks for the restart");
                T.Check(r.Files["out.json"].Contains("\"exitCode\": 3010"), "the JSON has the exit code");
            }
        }

        public static void TestCliFailureWithRestartIsExit2()
        {
            using (CliRig r = new CliRig())
            {
                UpdateFinding a = TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "one"); a.Update.Severity = Severity.Recommended;
                UpdateFinding b = TestKit.Update(r.Fetcher, "D2", UpdateKind.Driver, "two"); b.Update.Severity = Severity.Recommended;
                r.Catalog.Findings.Add(a); r.Catalog.Findings.Add(b);
                r.Runner.Exit = delegate (string exe, string args) { return args.Contains("D2") ? 5 : 3010; };
                T.Equal(2, PatchCli.Run(new string[] { "/install" }, r.Deps), "a failure wins over the restart");
                T.Check(r.AllOut().Contains("1 installed and need a restart, 1 failed"), "counts: " + r.AllOut());
            }
        }

        public static void TestCliShowsRestartAndLeavesItOut()
        {
            using (CliRig r = new CliRig())
            {
                r.Pending.Add(PendingStore.For(Avail("nzbef01w", "2.2.2.20", "2.2.2.18"), new DateTime(2026, 12, 17, 8, 57, 0), r.Device.LastBoot));
                UpdateFinding hid = TestKit.Update(r.Fetcher, "nzbef01w", UpdateKind.Driver, "hid");
                hid.Update.Severity = Severity.Recommended; hid.Update.Version = "2.2.2.20";
                r.Catalog.Findings.Add(hid);
                T.Equal(0, PatchCli.Run(new string[] { "/scan", "/json", "s.json" }, r.Deps), "scan");
                string o = r.AllOut();
                T.Check(o.Contains("[restart] Driver:"), "the row is tagged [restart]: " + o);
                T.Check(o.Contains("Installed at 08:57"), "with its reason");
                T.Check(!o.Contains("[new]"), "not as new");
                T.Check(r.Files["s.json"].Contains("\"restartPending\": 1") && r.Files["s.json"].Contains("\"restartPending\": true"), "JSON says so");
                r.Out.Clear();
                T.Equal(0, PatchCli.Run(new string[] { "/detect" }, r.Deps), "detect: nothing to do while it waits");
                r.Out.Clear();
                T.Equal(0, PatchCli.Run(new string[] { "/install" }, r.Deps), "install: nothing to do");
                T.Check(r.AllOut().Contains("Nothing to install."), "says so");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
            }
        }
    }
}
