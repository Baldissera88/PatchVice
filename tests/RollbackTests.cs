namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    internal sealed class FakeDriverStore : IDriverStore
    {
        public Dictionary<string, RollbackRecord> Current = new Dictionary<string, RollbackRecord>(StringComparer.OrdinalIgnoreCase);
        public bool PackageThere = true;
        public string InfPath;
        public string ExportError;
        public List<string> Exported = new List<string>();
        public RollbackRecord CurrentDriverOf(string id)
        {
            RollbackRecord r;
            if (!Current.TryGetValue(id, out r)) return null;
            return new RollbackRecord { DeviceInstanceId = r.DeviceInstanceId, MatchingDeviceId = r.MatchingDeviceId, PublishedInf = r.PublishedInf, StoreFolder = r.StoreFolder, OriginalInf = r.OriginalInf, Version = r.Version, Date = r.Date, Provider = r.Provider };
        }
        public string StoreFolderOf(string oemInf) { return null; }
        public bool Exists(RollbackRecord r) { return PackageThere; }
        public string ResolveInfPath(RollbackRecord r) { return PackageThere ? InfPath : null; }
        public string Export(RollbackRecord r, string folder, long maxBytes, out string error)
        {
            error = ExportError;
            if (ExportError != null) return null;
            Exported.Add(folder);
            Directory.CreateDirectory(folder);
            return folder;
        }
    }

    internal sealed class FakeRollbackDriver : IRollbackDriver
    {
        public bool Admin = true;
        public bool DmBackup = true;
        public RollbackApiResult Package = RollbackApiResult.Success(false);
        public RollbackApiResult Dm = RollbackApiResult.Success(false);
        public List<string> Calls = new List<string>();
        public bool IsAdmin { get { return Admin; } }
        public RollbackApiResult InstallPackage(string id, string inf, RollbackRecord r) { Calls.Add("package:" + id + ":" + inf); return Package; }
        public bool HasDeviceManagerBackup(string id) { return DmBackup; }
        public RollbackApiResult DeviceManagerRollback(string id) { Calls.Add("dm:" + id); return Dm; }
    }

    internal sealed class FakeHolds : IRollbackHolds
    {
        public List<string> Added = new List<string>();
        public string Error;
        public string AddHold(string vendor, string id) { Added.Add(vendor + ":" + id); return Error; }
    }

    public static class RollbackTests
    {
        const string Dev = "PCI\\VEN_8086&DEV_46A6&SUBSYS_0A5B1028&REV_0C\\3&11583659&0&10";

        static string Fx(string name)
        {
            string d = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6 && d != null; i++)
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(d, "tests"), "fixtures"), "rollback"), name);
                if (File.Exists(p)) return p;
                p = Path.Combine(Path.Combine(Path.Combine(d, "fixtures"), "rollback"), name);
                if (File.Exists(p)) return p;
                d = Path.GetDirectoryName(d);
            }
            throw new FileNotFoundException(name);
        }

        sealed class Rig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public string StoreRoot, BackupRoot, OldFolder;
            public FakeDriverStore Store = new FakeDriverStore();
            public FakeRollbackDriver Driver = new FakeRollbackDriver();
            public FakeHolds Holds = new FakeHolds();
            public History History;
            public RollbackService Svc;
            public List<string> Marked = new List<string>();

            public Rig()
            {
                StoreRoot = Path.Combine(Dir, "FileRepository");
                BackupRoot = Path.Combine(Dir, "DriverBackup");
                OldFolder = Path.Combine(StoreRoot, "igdlh64.inf_amd64_aaaa");
                Directory.CreateDirectory(OldFolder);
                File.Copy(Fx("igfx-old.inf"), Path.Combine(OldFolder, "igdlh64.inf"));
                Store.InfPath = Path.Combine(OldFolder, "igdlh64.inf");
                Store.Current[Dev] = Record("31.0.101.5186", new DateTime(2026, 2, 20), "oem40.inf", Path.Combine(StoreRoot, "igdlh64.inf_amd64_bbbb"));
                History = new History(Path.Combine(Dir, "History.jsonl"));
                Svc = new RollbackService(Store, Driver, History, Holds);
                Svc.StoreRoot = StoreRoot;
                Svc.BackupRoot = BackupRoot;
                Svc.ComputerName = delegate { return "PC001"; };
                Svc.Now = delegate { return new DateTime(2026, 4, 3, 9, 0, 0); };
                Svc.ReadOnly = delegate { return false; };
                Svc.AutoRollbackOn = delegate { return false; };
                Svc.MarkRebootPending = delegate (string s) { Marked.Add(s); };
            }

            public RollbackRecord Record(string ver, DateTime date, string oem, string folder)
            {
                RollbackRecord r = new RollbackRecord();
                r.DeviceInstanceId = Dev; r.MatchingDeviceId = "PCI\\VEN_8086&DEV_46A6"; r.PublishedInf = oem; r.StoreFolder = folder;
                r.OriginalInf = "igdlh64.inf"; r.Version = ver; r.Date = date; r.Provider = "Intel Corporation";
                return r;
            }

            public RollbackRecord Old() { return Record("31.0.101.4502", new DateTime(2025, 3, 12), "oem12.inf", OldFolder); }

            // An entry as the installer would have written it.
            public HistoryEntry Install(string kind, string result)
            {
                HistoryEntry e = new HistoryEntry();
                e.Time = new DateTime(2026, 4, 2, 8, 30, 0); e.Computer = "PC001"; e.Vendor = "Dell"; e.Id = "DRV-GFX-1"; e.Title = "Intel Graphics Driver";
                e.Kind = kind; e.FromVersion = "31.0.101.4502"; e.ToVersion = "31.0.101.5186"; e.Result = result; e.EntryId = Guid.NewGuid().ToString("D");
                e.Rollback = Old();
                return e;
            }

            public void Dispose() { TestKit.Delete(Dir); }
        }

        // ---------- history: capture, JSON ----------

        // The SetupAPI structs must have the native sizes, or SetupDi* refuses the cbSize: x64 32/584/1568, x86 28/556/1564.
        public static void TestSetupApiLayouts()
        {
            int devinfo = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DriverStoreNative.SP_DEVINFO_DATA));
            int install = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DriverStoreNative.SP_DEVINSTALL_PARAMS));
            int drv = System.Runtime.InteropServices.Marshal.SizeOf(typeof(DriverStoreNative.SP_DRVINFO_DATA));
            long date = System.Runtime.InteropServices.Marshal.OffsetOf(typeof(DriverStoreNative.SP_DRVINFO_DATA), "DriverDate").ToInt64();
            if (IntPtr.Size == 8)
            {
                T.Equal(32, devinfo, "setupapi x64: SP_DEVINFO_DATA");
                T.Equal(584, install, "setupapi x64: SP_DEVINSTALL_PARAMS_W");
                T.Equal(1568, drv, "setupapi x64: SP_DRVINFO_DATA_V2_W");
                T.Equal(1552L, date, "setupapi x64: DriverDate offset");
            }
            else
            {
                T.Equal(28, devinfo, "setupapi x86: SP_DEVINFO_DATA");
                T.Equal(556, install, "setupapi x86: SP_DEVINSTALL_PARAMS_W");
                T.Equal(1564, drv, "setupapi x86: SP_DRVINFO_DATA_V2_W");
                T.Equal(1548L, date, "setupapi x86: DriverDate offset");
            }
        }

        public static void TestRecordRoundTripAndOldLines()
        {
            string t = TestKit.TempDir();
            try
            {
                History h = new History(Path.Combine(t, "History.jsonl"));
                HistoryEntry e = new HistoryEntry();
                e.Time = new DateTime(2026, 4, 2, 8, 30, 0); e.Computer = "PC001"; e.Vendor = "Dell"; e.Id = "D1"; e.Title = "T"; e.Kind = "Driver"; e.Result = "Success";
                e.EntryId = "6f1c2a52-8d0b-4c1e-9a3f-2b7d5e4a9c10";
                e.Rollback = new RollbackRecord { DeviceInstanceId = Dev, MatchingDeviceId = "PCI\\VEN_8086&DEV_46A6", PublishedInf = "oem12.inf", StoreFolder = "C:\\Windows\\System32\\DriverStore\\FileRepository\\igdlh64.inf_amd64_aaaa", OriginalInf = "igdlh64.inf", Version = "31.0.101.4502", Date = new DateTime(2025, 3, 12), Provider = "Intel \"Corp\"", BackupFolder = "C:\\ProgramData\\PatchVice\\DriverBackup\\abc" };
                T.Check(h.Append(e), "append");
                HistoryEntry b = h.Read(5)[0];
                T.Equal(e.EntryId, b.EntryId, "entry id");
                T.Check(b.Rollback != null, "record read");
                T.Equal(Dev, b.Rollback.DeviceInstanceId, "device");
                T.Equal(e.Rollback.StoreFolder, b.Rollback.StoreFolder, "store folder");
                T.Equal("oem12.inf", b.Rollback.PublishedInf, "published inf");
                T.Equal("igdlh64.inf", b.Rollback.OriginalInf, "original inf");
                T.Equal(new DateTime(2025, 3, 12), b.Rollback.Date, "date");
                T.Equal("Intel \"Corp\"", b.Rollback.Provider, "provider with quotes");
                T.Equal(e.Rollback.BackupFolder, b.Rollback.BackupFolder, "backup folder");
                // An entry with no id gets one when it is appended.
                HistoryEntry n = new HistoryEntry(); n.Time = DateTime.Now; n.Result = "Success";
                h.Append(n);
                T.Check(h.Read(1)[0].EntryId != null && h.Read(1)[0].Rollback == null, "id added, no record");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestOldLinesStillRead()
        {
            string t = TestKit.TempDir();
            try
            {
                string p = Path.Combine(t, "History.jsonl");
                File.Copy(Fx("history-12.jsonl"), p);
                List<HistoryEntry> l = new History(p).Read(10);
                T.Equal(2, l.Count, "both old lines");
                T.Check(l[0].EntryId == null && l[0].Rollback == null && l[1].EntryId == null && l[1].Rollback == null, "no id, no record");
                T.Equal("Intel Graphics Driver", l[1].Title, "content intact");
                File.Delete(p);
                File.Copy(Fx("history-13.jsonl"), p);
                l = new History(p).Read(10);
                T.Equal(2, l.Count, "both 1.3 lines");
                // Newest first: the broken one is last in the file.
                T.Check(l[0].EntryId == null, "a bad id is dropped");
                T.Check(l[0].Rollback == null, "a record without a version is dropped");
                T.Equal("6f1c2a52-8d0b-4c1e-9a3f-2b7d5e4a9c10", l[1].EntryId, "good id");
                T.Equal("31.0.101.4502", l[1].Rollback.Version, "good record");
                T.Check(l[1].Rollback.BackupFolder == null, "null stays null");
            }
            finally { TestKit.Delete(t); }
        }

        public static void TestFromOutcomeGivesId()
        {
            InstallOutcome o = new InstallOutcome();
            o.Finding = TestKit.Update(new FakeFetcher(), "DRV1", UpdateKind.Driver, "x");
            o.Result = InstallResult.Success;
            HistoryEntry a = History.FromOutcome("PC1", o), b = History.FromOutcome("PC1", o);
            T.Check(a.EntryId != null && b.EntryId != null && a.EntryId != b.EntryId, "a new id for every entry");
            Guid g;
            T.Check(Guid.TryParse(a.EntryId, out g), "a guid");
        }

        sealed class FakeCapture : IRollbackCapture
        {
            public List<string> Seen = new List<string>();
            public RollbackRecord Capture(UpdateFinding f) { Seen.Add(f.Update.Id); return new RollbackRecord { DeviceInstanceId = Dev, Version = "9.9.9.9", PublishedInf = "oem9.inf" }; }
        }

        public static void TestInstallerPutsRecordIntoHistory()
        {
            string dir = TestKit.TempDir();
            try
            {
                FakeFetcher fetcher = new FakeFetcher();
                FakeRunner runner = new FakeRunner();
                FakeEnv env = new FakeEnv();
                History h = new History(Path.Combine(dir, "History.jsonl"));
                Installer inst = new Installer(new Downloader(fetcher, Path.Combine(dir, "dl")), runner, env, h);
                FakeCapture cap = new FakeCapture();
                inst.Capture = cap;
                UpdateFinding drv = TestKit.Update(fetcher, "DRV1", UpdateKind.Driver, "drv");
                UpdateFinding sw = TestKit.Update(fetcher, "SW1", UpdateKind.Software, "sw");
                InstallOptions o = new InstallOptions();
                o.LogFolder = Path.Combine(dir, "logs");
                inst.Run(new List<UpdateFinding> { drv, sw }, o, null, CancellationToken.None);
                List<HistoryEntry> l = h.Read(10);
                HistoryEntry d = null, s = null;
                foreach (HistoryEntry e in l) { if (e.Id == "DRV1") d = e; if (e.Id == "SW1") s = e; }
                T.Check(d != null && d.Rollback != null && d.Rollback.Version == "9.9.9.9", "driver entry carries the record");
                T.Check(s != null && s.Rollback == null, "software entry has none");
                T.Check(d != null && d.EntryId != null && s != null && s.EntryId != null, "ids on both");
                T.Equal("DRV1", string.Join(",", cap.Seen.ToArray()), "software was not captured (the fake takes whatever it is given, so the installer asked for the driver first)");
            }
            finally { TestKit.Delete(dir); }
        }

        public static void TestCaptureAppliesToDriverDockAndFirmwareOfADevice()
        {
            UpdateFinding f = TestKit.Update(new FakeFetcher(), "D", UpdateKind.Driver, "x");
            T.Check(!RollbackCapture.Applies(f), "no matched driver, no capture");
            f.MatchedDriver = new InstalledDriver { DeviceId = Dev };
            T.Check(RollbackCapture.Applies(f), "driver");
            f.Update.Kind = UpdateKind.Bios;
            T.Check(!RollbackCapture.Applies(f), "bios never");
            f.Update.Kind = UpdateKind.Software;
            T.Check(!RollbackCapture.Applies(f), "software never");
            f.Update.Kind = UpdateKind.Firmware;
            T.Check(RollbackCapture.Applies(f), "firmware of a device");
            f.Update.Kind = UpdateKind.Dock;
            T.Check(RollbackCapture.Applies(f), "dock");
        }

        public static void TestCaptureMakesBackupAndPrunes()
        {
            using (Rig r = new Rig())
            {
                r.Store.Current[Dev] = r.Old();
                RollbackCapture c = new RollbackCapture(r.Store);
                c.BackupRoot = r.BackupRoot;
                c.BackupOn = delegate { return true; };
                c.MaxBytes = delegate { return 1000000; };
                UpdateFinding f = TestKit.Update(new FakeFetcher(), "D", UpdateKind.Driver, "x");
                f.MatchedDriver = new InstalledDriver { DeviceId = Dev };
                RollbackRecord rec = c.Capture(f);
                T.Check(rec != null && rec.BackupFolder != null && rec.BackupFolder.StartsWith(r.BackupRoot), "backup folder noted");
                c.BackupOn = delegate { return false; };
                T.Check(c.Capture(f).BackupFolder == null, "backup off");
                c.BackupOn = delegate { return true; };
                r.Store.ExportError = "The driver is 3000 MB, more than the backup limit.";
                T.Check(c.Capture(f).BackupFolder == null, "too big: record without backup");
                T.Check(new RollbackCapture(null).Capture(f) == null, "no store: null, no throw");
            }
        }

        public static void TestBackupPruneOldestFirst()
        {
            string t = TestKit.TempDir();
            try
            {
                string root = Path.Combine(t, "DriverBackup");
                string[] names = { "a", "b", "c" };
                for (int i = 0; i < 3; i++)
                {
                    string d = Path.Combine(root, names[i]);
                    Directory.CreateDirectory(d);
                    File.WriteAllBytes(Path.Combine(d, "x.sys"), new byte[1000]);
                    Directory.SetCreationTimeUtc(d, new DateTime(2026, 1, 1 + i, 0, 0, 0, DateTimeKind.Utc));
                }
                List<string> gone = DriverBackupStore.Prune(root, 2500, Path.Combine(root, "c"));
                T.Equal(1, gone.Count, "one removed");
                T.Check(!Directory.Exists(Path.Combine(root, "a")) && Directory.Exists(Path.Combine(root, "b")), "the oldest went");
                gone = DriverBackupStore.Prune(root, 100, Path.Combine(root, "c"));
                T.Check(Directory.Exists(Path.Combine(root, "c")) && !Directory.Exists(Path.Combine(root, "b")), "the new one is kept even over the cap");
            }
            finally { TestKit.Delete(t); }
        }

        // ---------- Exists rules ----------

        public static void TestPackagePresentRules()
        {
            using (Rig r = new Rig())
            {
                RollbackRecord rec = r.Old();
                T.Check(DriverStoreRules.PackagePresent(rec, r.StoreRoot), "same folder, inf and version");
                rec.Version = "31.0.101.9999";
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "version differs");
                rec = r.Old(); rec.Date = new DateTime(2024, 1, 1);
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "date differs");
                rec = r.Old(); rec.OriginalInf = "other.inf";
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "inf name differs");
                rec = r.Old(); rec.OriginalInf = "..\\igdlh64.inf";
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "a path in the inf name is refused");
                rec = r.Old(); rec.StoreFolder = Path.Combine(r.Dir, "elsewhere");
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "a folder outside the store is refused");
                rec = r.Old(); rec.StoreFolder = Path.Combine(r.StoreRoot, "..", "FileRepository", "igdlh64.inf_amd64_aaaa");
                T.Check(DriverStoreRules.PackagePresent(rec, r.StoreRoot), "dot dot that stays inside is fine");
                rec = r.Old(); rec.StoreFolder = Path.Combine(r.StoreRoot, "..", "elsewhere");
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "dot dot out of the store is refused");
            }
        }

        public static void TestReusedOemNumberIsNotTrusted()
        {
            using (Rig r = new Rig())
            {
                // oem12.inf was the earlier package. Its folder is gone and oem12 now names another package (new inf, other folder).
                RollbackRecord rec = r.Old();
                Directory.Delete(r.OldFolder, true);
                string other = Path.Combine(r.StoreRoot, "igdlh64.inf_amd64_cccc");
                Directory.CreateDirectory(other);
                File.Copy(Fx("igfx-new.inf"), Path.Combine(other, "igdlh64.inf"));
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "oem12 still exists but it is another package");
                // Same folder name but a different driver inside (a folder that was rebuilt): the version decides.
                Directory.CreateDirectory(r.OldFolder);
                File.Copy(Fx("igfx-new.inf"), Path.Combine(r.OldFolder, "igdlh64.inf"));
                T.Check(!DriverStoreRules.PackagePresent(rec, r.StoreRoot), "same folder, other version");
            }
        }

        public static void TestInfParsing()
        {
            DateTime? d; string v;
            T.Check(DriverStoreRules.ParseDriverVer(File.ReadAllText(Fx("igfx-old.inf")), out d, out v), "parsed");
            T.Equal("31.0.101.4502", v, "version");
            T.Equal(new DateTime(2025, 3, 12), d, "date");
            T.Check(!DriverStoreRules.ParseDriverVer("[Version]\nSignature=x", out d, out v), "no DriverVer");
            string t = TestKit.TempDir();
            try
            {
                string p = Path.Combine(t, "u16.inf");
                File.WriteAllText(p, File.ReadAllText(Fx("igfx-old.inf")), Encoding.Unicode);
                T.Check(DriverStoreRules.InfMatches(p, new RollbackRecord { Version = "31.0.101.4502", Date = new DateTime(2025, 3, 12) }), "a UTF-16 inf reads");
                T.Check(!DriverStoreRules.InfMatches(p, new RollbackRecord { Version = null }), "a record without version never matches");
            }
            finally { TestKit.Delete(t); }
            ulong packed;
            T.Check(DriverStoreRules.PackVersion("31.0.101.4502", out packed) && packed == ((31UL << 48) | (0UL << 32) | (101UL << 16) | 4502UL), "packed version");
            T.Check(!DriverStoreRules.PackVersion("1.2.3", out packed) && !DriverStoreRules.PackVersion("1.2.3.70000", out packed) && !DriverStoreRules.PackVersion("a.b.c.d", out packed), "bad versions");
            RollbackRecord rec = new RollbackRecord { Version = "31.0.101.4502", Date = new DateTime(2025, 3, 12) };
            DriverStoreRules.PackVersion("31.0.101.4502", out packed);
            long ft = new DateTime(2025, 3, 12, 0, 0, 0, DateTimeKind.Utc).ToFileTimeUtc();
            T.Check(DriverStoreRules.NodeMatches(rec, packed, ft), "node matches");
            T.Check(!DriverStoreRules.NodeMatches(rec, packed + 1, ft), "other version");
            T.Check(!DriverStoreRules.NodeMatches(rec, packed, new DateTime(2025, 3, 13, 0, 0, 0, DateTimeKind.Utc).ToFileTimeUtc()), "other date");
        }

        // ---------- plan ----------

        public static void TestPlanReasons()
        {
            using (Rig r = new Rig())
            {
                T.Equal("That history entry was not found.", r.Svc.Plan(null).Reason, "null");
                HistoryEntry e = r.Install("Driver", "Success");
                RollbackPlan p = r.Svc.Plan(e);
                T.Check(p.Can && p.InfPath == r.Store.InfPath && !p.FromBackup && !p.DeviceManagerOnly, "can, from the store");
                T.Check(p.Warnings.Count >= 2 && p.Warnings[0].Contains("added later"), "warns about new devices");

                HistoryEntry x = r.Install("Driver", "Failed");
                T.Equal("This install did not finish, so there is nothing to roll back.", r.Svc.Plan(x).Reason, "failed install");
                x = r.Install("Driver", "RolledBack");
                T.Equal("This line is a rollback, not an install.", r.Svc.Plan(x).Reason, "a rollback line");
                x = r.Install("Software", "Success");
                T.Equal("Only drivers can be rolled back.", r.Svc.Plan(x).Reason, "software");
                x = r.Install("BIOS", "Success");
                T.Equal("Only drivers can be rolled back.", r.Svc.Plan(x).Reason, "bios");
                x = r.Install("Driver", "Success"); x.Rollback = null;
                T.Equal("PatchVice did not note the earlier driver when it installed this one.", r.Svc.Plan(x).Reason, "no record");
                x = r.Install("Driver", "Success"); x.Rollback.StoreFolder = "/etc";
                T.Check(r.Svc.Plan(x).Reason.Contains("outside the driver store"), "folder outside the store");
                x = r.Install("Driver", "Success"); x.Rollback.BackupFolder = "/etc";
                T.Check(r.Svc.Plan(x).Reason.Contains("outside the backup folder"), "backup outside");
                x = r.Install("Driver", "Success"); x.EntryId = null;
                T.Check(r.Svc.Plan(x).Reason.Contains("no id"), "no id");

                r.Store.Current.Remove(Dev);
                T.Equal("The device is not on this PC now.", r.Svc.Plan(e).Reason, "device gone");
                r.Store.Current[Dev] = r.Old();
                T.Equal("The device already uses the earlier driver.", r.Svc.Plan(e).Reason, "already on it");
                r.Store.Current[Dev] = r.Record("31.0.101.5186", new DateTime(2026, 2, 20), "oem40.inf", Path.Combine(r.StoreRoot, "igdlh64.inf_amd64_bbbb"));

                r.Store.PackageThere = false;
                p = r.Svc.Plan(e);
                T.Check(p.Can && p.DeviceManagerOnly && p.InfPath == null, "package gone: Device Manager backup only");
                r.Driver.DmBackup = false;
                T.Equal("The earlier driver is no longer on this PC.", r.Svc.Plan(e).Reason, "nothing left");

                // A backup copy brings it back.
                string bk = Path.Combine(r.BackupRoot, "abc");
                Directory.CreateDirectory(bk);
                File.Copy(Fx("igfx-old.inf"), Path.Combine(bk, "igdlh64.inf"));
                e.Rollback.BackupFolder = bk;
                p = r.Svc.Plan(e);
                T.Check(p.Can && p.FromBackup && p.InfPath == Path.Combine(bk, "igdlh64.inf"), "from the backup");
                // A backup that holds another version is not used.
                File.Copy(Fx("igfx-new.inf"), Path.Combine(bk, "igdlh64.inf"), true);
                T.Check(!r.Svc.Plan(e).Can, "a backup of another version is not the earlier driver");
            }
        }

        public static void TestHasUsableRecord()
        {
            using (Rig r = new Rig())
            {
                HistoryEntry e = r.Install("Driver", "Success");
                T.Check(RollbackService.HasUsableRecord(e), "usable");
                e.Rollback = null;
                T.Check(!RollbackService.HasUsableRecord(e), "no record");
                e = r.Install("Driver", "Failed");
                T.Check(!RollbackService.HasUsableRecord(e), "failed");
                e = r.Install("Driver", "SuccessReboot"); e.EntryId = null;
                T.Check(!RollbackService.HasUsableRecord(e), "no id");
                T.Check(!RollbackService.HasUsableRecord(null), "null");
            }
        }

        // ---------- execute ----------

        public static void TestExecuteSuccess()
        {
            using (Rig r = new Rig())
            {
                HistoryEntry e = r.Install("Driver", "Success");
                RollbackOutcome o = r.Svc.Execute(e, true);
                T.Check(o.Success && !o.RestartNeeded && !o.UsedDeviceManager, "success: " + o.Message);
                T.Equal(1, r.Driver.Calls.Count, "one call");
                T.Equal("package:" + Dev + ":" + r.Store.InfPath, r.Driver.Calls[0], "exact device and the store inf");
                T.Equal("Dell:DRV-GFX-1", string.Join(",", r.Holds.Added.ToArray()), "hold written");
                T.Check(o.Message.Contains("31.0.101.4502") && o.Message.Contains("will not install it again"), "message says what and the hold");
                List<HistoryEntry> h = r.History.Read(5);
                T.Equal(1, h.Count, "one history line");
                T.Equal("RolledBack", h[0].Result, "result name");
                T.Equal("31.0.101.5186", h[0].FromVersion, "from the new version");
                T.Equal("31.0.101.4502", h[0].ToVersion, "to the old one");
                T.Check(h[0].EntryId != null && h[0].EntryId != e.EntryId, "its own id");
                T.Check(h[0].Message.Contains("rollback of " + e.EntryId), "points to the install");
                T.Check(h[0].Rollback == null, "a rollback line cannot be rolled back");
                T.Equal("Intel Graphics Driver", h[0].Title, "title kept");
                T.Equal(0, r.Marked.Count, "no restart marker");
                // A second try: already done.
                RollbackOutcome again = r.Svc.Execute(e, true);
                T.Check(!again.Success && again.Message == "This install was already rolled back.", "only once");
                T.Equal(1, r.Driver.Calls.Count, "no second call");
            }
        }

        public static void TestExecuteNeedsConfirm()
        {
            using (Rig r = new Rig())
            {
                RollbackOutcome o = r.Svc.Execute(r.Install("Driver", "Success"), false);
                T.Check(!o.Success && o.NeedsConfirm, "asks first");
                T.Equal(0, r.Driver.Calls.Count, "nothing was called");
                T.Equal(0, r.Holds.Added.Count, "no hold");
                T.Equal(0, r.History.Read(5).Count, "no history");
            }
        }

        public static void TestExecuteRestartNeeded()
        {
            using (Rig r = new Rig())
            {
                r.Driver.Package = RollbackApiResult.Success(true);
                RollbackOutcome o = r.Svc.Execute(r.Install("Driver", "Success"), true);
                T.Check(o.Success && o.RestartNeeded, "restart needed");
                T.Check(o.Message.Contains("restart is needed"), "says so");
                T.Equal("Driver rollback", string.Join(",", r.Marked.ToArray()), "restart marked");
                T.Equal(3010, r.History.Read(1)[0].ExitCode, "history exit code 3010");
            }
        }

        public static void TestExecutePackageGoneFallsBackToDeviceManager()
        {
            using (Rig r = new Rig())
            {
                r.Store.PackageThere = false;
                RollbackOutcome o = r.Svc.Execute(r.Install("Driver", "Success"), true);
                T.Check(o.Success && o.UsedDeviceManager, "device manager rollback used");
                T.Equal("dm:" + Dev, string.Join(",", r.Driver.Calls.ToArray()), "only the dm call");
                T.Check(o.Message.Contains("kept"), "says which driver");
            }
        }

        public static void TestExecutePackageFailsThenDeviceManager()
        {
            using (Rig r = new Rig())
            {
                RollbackApiResult nf = RollbackApiResult.Fail("no node"); nf.NodeNotFound = true;
                r.Driver.Package = nf;
                RollbackOutcome o = r.Svc.Execute(r.Install("Driver", "Success"), true);
                T.Check(o.Success && o.UsedDeviceManager, "falls back after a package failure");
                T.Equal(2, r.Driver.Calls.Count, "package then dm");
                // Both fail: failure, a Failed history line, no hold.
                r.Driver.Dm = RollbackApiResult.Fail("Windows has no earlier driver to go back to for this device (error 1168).");
                HistoryEntry e = r.Install("Driver", "Success");
                r.Holds.Added.Clear();
                o = r.Svc.Execute(e, true);
                T.Check(!o.Success && o.Message.Contains("could not be put back"), "failure text");
                T.Equal(0, r.Holds.Added.Count, "no hold after a failure");
                T.Equal("Failed", r.History.Read(1)[0].Result, "failure is in the history");
                // And it can be tried again (a failure is not "already rolled back").
                r.Driver.Dm = RollbackApiResult.Success(false);
                T.Check(r.Svc.Execute(e, true).Success, "second try works");
            }
        }

        public static void TestExecuteFromBackupInf()
        {
            using (Rig r = new Rig())
            {
                r.Store.PackageThere = false;
                string bk = Path.Combine(r.BackupRoot, "abc");
                Directory.CreateDirectory(bk);
                File.Copy(Fx("igfx-old.inf"), Path.Combine(bk, "igdlh64.inf"));
                HistoryEntry e = r.Install("Driver", "Success");
                e.Rollback.BackupFolder = bk;
                RollbackOutcome o = r.Svc.Execute(e, true);
                T.Check(o.Success, "success");
                T.Equal("package:" + Dev + ":" + Path.Combine(bk, "igdlh64.inf"), r.Driver.Calls[0], "installed from the backup inf");
                T.Check(o.Message.Contains("backup"), "says backup");
            }
        }

        public static void TestExecuteNotAdminAndReadOnly()
        {
            using (Rig r = new Rig())
            {
                r.Driver.Admin = false;
                RollbackOutcome o = r.Svc.Execute(r.Install("Driver", "Success"), true);
                T.Check(!o.Success && o.Message.Contains("needs administrator rights"), "refused in plain words");
                T.Equal(0, r.Driver.Calls.Count, "nothing called");
                T.Equal(0, r.Holds.Added.Count, "no hold");
                r.Driver.Admin = true;
                r.Svc.ReadOnly = delegate { return true; };
                o = r.Svc.Execute(r.Install("Driver", "Success"), true);
                T.Check(!o.Success && o.Message.Contains("read only"), "read only policy");
            }
        }

        public static void TestHoldWriteFailureIsAWarning()
        {
            using (Rig r = new Rig())
            {
                r.Holds.Error = "The hold could not be saved: disk full";
                RollbackOutcome o = r.Svc.Execute(r.Install("Driver", "Success"), true);
                T.Check(o.Success && o.Warnings.Contains("The hold could not be saved: disk full"), "the rollback stands, the warning shows");
            }
        }

        // ---------- hold written the way the Smart agent does ----------

        public static void TestStaticHoldHelperWritesLocalHolds()
        {
            string t = TestKit.TempDir();
            try
            {
                string p = Path.Combine(t, "state.json");
                T.Equal(null, RollbackHolds.Write(p, "Dell", "DRV-GFX-1"), "written");
                T.Equal(null, RollbackHolds.Write(p, "dell", "drv-gfx-1"), "again: nothing new");
                T.Equal(null, RollbackHolds.Write(p, "HP", "SP1"), "second update");
                string w;
                SmartState st = SmartStateStore.Load(p, out w);
                T.Equal(2, st.LocalHolds.Count, "two keys");
                T.Equal("Dell:DRV-GFX-1", st.LocalHolds[0], "key as SmartKeys.Of writes it");
                TouchedUpdate u = new TouchedUpdate { Vendor = Vendor.Dell, Id = "DRV-GFX-1" };
                T.Equal(SmartKeys.Of(u), st.LocalHolds[0], "same key as the agent");
                T.Check(SmartHealth.IsHeld(st, u), "the planner sees it as held");
                T.Check(RollbackHolds.Write(p, "Dell", "") != null, "no id: reason");
                // Other state is kept.
                SmartState s2 = SmartStateStore.Load(p, out w);
                s2.FirstSeen["Dell:X"] = new DateTime(2026, 1, 1);
                SmartStateStore.Save(p, s2);
                RollbackHolds.Write(p, "Lenovo", "L1");
                T.Equal(1, SmartStateStore.Load(p, out w).FirstSeen.Count, "first seen kept");
            }
            finally { TestKit.Delete(t); }
        }

        // ---------- auto rollback ----------

        static HealthFinding Finding(string id, string deviceId)
        {
            HealthFinding f = new HealthFinding();
            f.Update = new TouchedUpdate { Vendor = Vendor.Dell, Id = id };
            if (deviceId != null) f.Device = new ProblemDevice { DeviceId = deviceId, Name = "Display" };
            f.Text = "x";
            return f;
        }

        public static void TestAutoRollbackFor()
        {
            using (Rig r = new Rig())
            {
                HistoryEntry e = r.Install("Driver", "Success");
                r.History.Append(e);
                List<HistoryEntry> list = r.History.Read(10);
                T.Check(r.Svc.AutoRollbackFor(Finding("DRV-GFX-1", Dev), list) == null, "policy off: nothing");
                T.Equal(0, r.Driver.Calls.Count, "nothing called");
                r.Svc.AutoRollbackOn = delegate { return true; };
                T.Check(r.Svc.AutoRollbackFor(Finding("OTHER", Dev), list) == null, "no install of that update: nothing");
                T.Check(r.Svc.AutoRollbackFor(Finding("DRV-GFX-1", "PCI\\OTHER\\1"), list) == null, "another device: nothing");
                RollbackOutcome o = r.Svc.AutoRollbackFor(Finding("DRV-GFX-1", Dev), r.History);
                T.Check(o != null && o.Success && o.Automatic, "rolled back by policy, history read from the file");
                T.Check(o.Message.Contains("automatically"), "says it was automatic");
                T.Equal("Dell:DRV-GFX-1", string.Join(",", r.Holds.Added.ToArray()), "hold");
                T.Equal("RolledBack", r.History.Read(1)[0].Result, "history");
                // A finding without a device takes the newest install of that update.
                Rig r2 = new Rig();
                try
                {
                    r2.Svc.AutoRollbackOn = delegate { return true; };
                    List<HistoryEntry> l2 = new List<HistoryEntry> { r2.Install("Driver", "Success") };
                    T.Check(r2.Svc.AutoRollbackFor(Finding("DRV-GFX-1", null), l2).Success, "no device in the finding");
                }
                finally { r2.Dispose(); }
                T.Check(r.Svc.AutoRollbackFor(null, list) == null, "null finding");
            }
        }

        public static void TestExecuteAutoNeedsPolicy()
        {
            using (Rig r = new Rig())
            {
                RollbackOutcome o = r.Svc.ExecuteAuto(r.Install("Driver", "Success"));
                T.Check(!o.Success && o.Message.Contains("not switched on"), "off by default");
                T.Equal(0, r.Driver.Calls.Count, "nothing called");
            }
        }

        // ---------- policy ----------

        public static void TestPolicyDefaultsAndValues()
        {
            Func<string, object> saved = Policy.Source, savedSmart = Policy.SmartSource;
            try
            {
                Dictionary<string, object> m = new Dictionary<string, object>(), sm = new Dictionary<string, object>();
                Policy.Source = delegate (string n) { object v; return m.TryGetValue(n, out v) ? v : null; };
                Policy.SmartSource = delegate (string n) { object v; return sm.TryGetValue(n, out v) ? v : null; };
                T.Check(!Policy.AutoRollback, "AutoRollback off by default");
                T.Check(Policy.DriverBackup, "DriverBackup on by default");
                T.Equal(2048, Policy.DriverBackupMaxMB, "max default");
                sm["AutoRollback"] = 1; m["DriverBackup"] = 0; m["DriverBackupMaxMB"] = 512;
                T.Check(Policy.AutoRollback, "AutoRollback on");
                T.Check(!Policy.DriverBackup, "DriverBackup off");
                T.Equal(512, Policy.DriverBackupMaxMB, "max set");
                m["DriverBackupMaxMB"] = 5; T.Equal(64, Policy.DriverBackupMaxMB, "lower limit");
                m["DriverBackupMaxMB"] = 999999; T.Equal(20480, Policy.DriverBackupMaxMB, "upper limit");
                m["DriverBackupMaxMB"] = "x"; T.Equal(2048, Policy.DriverBackupMaxMB, "not a number: default");
                m["DriverBackup"] = 1; T.Check(Policy.DriverBackup, "DriverBackup 1");
            }
            finally { Policy.Source = saved; Policy.SmartSource = savedSmart; }
        }

        // ---------- CLI ----------

        public static void TestCliParsing()
        {
            string id = "6f1c2a52-8d0b-4c1e-9a3f-2b7d5e4a9c10";
            CliArgs a = PatchCli.Parse(new string[] { "/rollback", id, "/confirm" });
            T.Check(a.Error == null && a.Mode == CliMode.Rollback && a.RollbackId == id && a.Confirm && !a.RollbackList, "id and confirm");
            a = PatchCli.Parse(new string[] { "/rollback", "/list" });
            T.Check(a.Error == null && a.Mode == CliMode.Rollback && a.RollbackList && a.RollbackId == null, "list");
            a = PatchCli.Parse(new string[] { "--rollback=" + id });
            T.Check(a.Error == null && a.RollbackId == id && !a.Confirm, "inline id, no confirm");
            T.Check(RollbackCli.Check(PatchCli.Parse(new string[] { "/rollback" })) != null, "needs id or list");
            T.Check(RollbackCli.Check(PatchCli.Parse(new string[] { "/rollback", "nonsense" })).Contains("not a history id"), "bad id");
            T.Check(RollbackCli.Check(PatchCli.Parse(new string[] { "/rollback", id, "/list" })) != null, "id and list");
            T.Check(RollbackCli.Check(PatchCli.Parse(new string[] { "/rollback", "/list", "/confirm" })) != null, "list and confirm");
            T.Check(RollbackCli.Check(PatchCli.Parse(new string[] { "/rollback", id })) == null, "id alone parses");
            T.Check(PatchCli.Parse(new string[] { "/scan", "/rollback", id }).Error != null, "two modes");
            T.Check(Cli.Handles(new string[] { "/rollback", "/list" }), "Cli handles /rollback");
            List<string> say = new List<string>();
            CliDeps deps = new CliDeps();
            deps.Stdout = delegate (string s) { say.Add(s); };
            T.Equal(PatchCli.ExitFailed, PatchCli.Run(new string[] { "/rollback" }, deps), "missing id: failed");
            T.Check(say.Count > 0 && say[0].Contains("needs the id"), "says why");
            T.Equal(PatchCli.ExitFailed, PatchCli.Run(new string[] { "/rollback", id }, deps), "no handler: failed");
            CliArgs got = null;
            deps.Rollback = delegate (CliArgs x) { got = x; return 0; };
            T.Equal(0, PatchCli.Run(new string[] { "/rollback", id, "/confirm" }, deps), "handler called");
            T.Check(got != null && got.Confirm && got.RollbackId == id, "args passed");
            T.Check(PatchCli.Usage().Contains("/rollback"), "usage mentions it");
        }

        public static void TestCliRun()
        {
            using (Rig r = new Rig())
            {
                HistoryEntry e = r.Install("Driver", "SuccessReboot");
                r.History.Append(e);
                List<string> say = new List<string>();
                Action<string> s = delegate (string x) { say.Add(x); };
                CliArgs a = PatchCli.Parse(new string[] { "/rollback", "/list" });
                T.Equal(0, RollbackCli.Run(a, s, r.Svc, r.History), "list ok");
                T.Check(say.Count == 1 && say[0].StartsWith(e.EntryId) && say[0].Contains("can roll back to 31.0.101.4502"), "list line: " + (say.Count > 0 ? say[0] : ""));
                say.Clear();
                a = PatchCli.Parse(new string[] { "/rollback", e.EntryId });
                T.Equal(PatchCli.ExitFailed, RollbackCli.Run(a, s, r.Svc, r.History), "no /confirm: nothing done");
                T.Check(say[say.Count - 1].Contains("/confirm"), "asks for /confirm");
                T.Equal(0, r.Driver.Calls.Count, "no call");
                say.Clear();
                r.Driver.Package = RollbackApiResult.Success(true);
                a = PatchCli.Parse(new string[] { "/rollback", e.EntryId.ToUpperInvariant(), "/confirm" });
                T.Equal(PatchCli.ExitRebootNeeded, RollbackCli.Run(a, s, r.Svc, r.History), "3010 when a restart is needed");
                T.Equal(1, r.Driver.Calls.Count, "rolled back");
                say.Clear();
                T.Equal(PatchCli.ExitFailed, RollbackCli.Run(a, s, r.Svc, r.History), "second time refused");
                T.Check(say[0].Contains("already rolled back"), "says why");
                say.Clear();
                a = PatchCli.Parse(new string[] { "/rollback", Guid.NewGuid().ToString(), "/confirm" });
                T.Equal(PatchCli.ExitFailed, RollbackCli.Run(a, s, r.Svc, r.History), "unknown id");
                T.Check(say[0].Contains("not found"), "not found");
            }
        }
    }
}
