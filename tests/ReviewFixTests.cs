namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // Regression tests for the fixes of the pre-release review.
    public static class ReviewFixTests
    {
        // A runner that remembers the token of each call and can act while a call runs.
        sealed class TokenRunner : IProcessRunner
        {
            public List<string> Exes = new List<string>();
            public List<string> Args = new List<string>();
            public List<bool> Cancellable = new List<bool>();
            public Func<string, string, int> Exit;
            public Action<string, string> During;

            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                Exes.Add(fileName); Args.Add(arguments ?? ""); Cancellable.Add(cancel.CanBeCanceled);
                if (During != null) During(fileName, arguments);
                ProcessResult r = new ProcessResult();
                r.Started = true;
                r.ExitCode = Exit == null ? 0 : Exit(fileName, arguments);
                return r;
            }

            public int Count(string argsContain)
            {
                int n = 0;
                foreach (string a in Args) if (a.Contains(argsContain)) n++;
                return n;
            }
        }

        sealed class Rig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public FakeFetcher Fetcher = new FakeFetcher();
            public TokenRunner Runner = new TokenRunner();
            public FakeEnv Env = new FakeEnv();
            public Installer Installer;
            public InstallOptions Options = new InstallOptions();

            public Rig()
            {
                Installer = new Installer(new Downloader(Fetcher, Path.Combine(Dir, "dl")), Runner, Env, new History(Path.Combine(Dir, "History.jsonl")));
                Options.LogFolder = Path.Combine(Dir, "logs");
            }

            public List<InstallOutcome> Run(CancellationToken c, params UpdateFinding[] items)
            {
                return Installer.Run(new List<UpdateFinding>(items), Options, null, c);
            }

            public string LogText()
            {
                StringBuilder sb = new StringBuilder();
                foreach (string x in Directory.GetFiles(Options.LogFolder, "*.log")) sb.Append(File.ReadAllText(x));
                return sb.ToString();
            }

            public void Dispose() { TestKit.Delete(Dir); }
        }

        static UpdateFinding Bios(FakeFetcher fe, string id)
        {
            UpdateFinding f = TestKit.Update(fe, id, UpdateKind.Bios, "bios image " + id);
            f.Update.InstallCommand = "\"%FILE%\" /s";
            f.Update.PasswordArgument = "/p=%PASSWORD%";
            f.Update.RebootCodes.Add(2);
            return f;
        }

        public static void TestBitLockerTurnedOnWhenUnpackFails()
        {
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = true;
                UpdateFinding b = Bios(r.Fetcher, "BX1");
                b.Update.ExtractCommand = "%FILE% /e";
                r.Runner.Exit = delegate (string exe, string args) { return args.StartsWith("/e") ? 5 : 0; };
                List<InstallOutcome> o = r.Run(CancellationToken.None, b);
                T.Equal(InstallResult.Failed, o[0].Result, "unpack failed");
                T.Equal(1, r.Runner.Count("-protectors -disable"), "suspended once");
                T.Equal(1, r.Runner.Count("-protectors -enable"), "protection on again after the unpack failed");
            }
        }

        public static void TestBitLockerTurnedOnWhenNotApplicable()
        {
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = true;
                UpdateFinding b = Bios(r.Fetcher, "BX2");
                b.Update.NotApplicableCodes.Add(3);
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("BX2") ? 3 : 0; };
                List<InstallOutcome> o = r.Run(CancellationToken.None, b);
                T.Equal(InstallResult.NotApplicable, o[0].Result, "not applicable");
                T.Equal(1, r.Runner.Count("-protectors -enable"), "nothing staged, so protection is on again");
            }
        }

        public static void TestBitLockerKeptForStagedEarlierBios()
        {
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = true;
                UpdateFinding a = Bios(r.Fetcher, "BA");
                UpdateFinding b = Bios(r.Fetcher, "BB");
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("BA") ? 2 : exe.Contains("BB") ? 1 : 0; };
                List<InstallOutcome> o = r.Run(CancellationToken.None, a, b);
                T.Equal(InstallResult.SuccessReboot, o[0].Result, "first BIOS staged");
                T.Equal(InstallResult.Failed, o[1].Result, "second failed");
                T.Equal(0, r.Runner.Count("-protectors -enable"), "the staged BIOS still needs BitLocker suspended");
            }
        }

        public static void TestRunningInstallerIgnoresCancel()
        {
            using (Rig r = new Rig())
            {
                CancellationTokenSource cts = new CancellationTokenSource();
                UpdateFinding a = TestKit.Update(r.Fetcher, "C1", UpdateKind.Driver, "c1");
                UpdateFinding b = TestKit.Update(r.Fetcher, "C2", UpdateKind.Driver, "c2");
                r.Runner.During = delegate (string exe, string args) { cts.Cancel(); };
                List<InstallOutcome> o = r.Run(cts.Token, a, b);
                T.Equal(1, r.Runner.Exes.Count, "only the first ran");
                T.Check(!r.Runner.Cancellable[0], "the running installer gets no cancel token");
                T.Equal(InstallResult.Success, o[0].Result, "the running one finished");
                T.Equal(InstallResult.Cancelled, o[1].Result, "the next one did not start");
            }
        }

        public static void TestFileHeldWhileInstalling()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding a = TestKit.Update(r.Fetcher, "H1", UpdateKind.Driver, "h1");
                string file = Path.Combine(Path.Combine(Path.Combine(r.Dir, "dl"), "Dell"), Path.Combine("H1", "H1.exe"));
                bool blocked = false;
                r.Runner.During = delegate (string exe, string args)
                {
                    try { using (FileStream w = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) w.WriteByte(1); }
                    catch (IOException) { blocked = true; }
                };
                List<InstallOutcome> o = r.Run(CancellationToken.None, a);
                T.Equal(InstallResult.Success, o[0].Result, "installed");
                T.Check(blocked, "the checked file cannot be changed while the installer runs");
                using (FileStream w = new FileStream(file, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) w.WriteByte(1);
                T.Check(true, "the file is released after the run");
            }
        }

        public static void TestOpenVerifiedChecksThroughTheHandle()
        {
            string d = TestKit.TempDir();
            try
            {
                string f = Path.Combine(d, "x.exe");
                File.WriteAllText(f, "good");
                CatalogUpdate u = new CatalogUpdate();
                u.Sha256 = TestKit.Sha256(Encoding.UTF8.GetBytes("good"));
                Downloader dl = new Downloader(new FakeFetcher(), d);
                using (FileStream s = dl.OpenVerified(f, u)) T.Check(s.CanRead, "open and verified");
                u.Sha256 = TestKit.Sha256(Encoding.UTF8.GetBytes("other"));
                bool threw = false;
                try { using (dl.OpenVerified(f, u)) { } }
                catch (HashMismatchException) { threw = true; }
                T.Check(threw && !File.Exists(f), "a changed file is refused and deleted");
            }
            finally { TestKit.Delete(d); }
        }

        public static void TestPasswordWithSpaceNeverTried()
        {
            using (Rig r = new Rig())
            {
                r.Options.BiosPassword = "two words";
                List<InstallOutcome> o = r.Run(CancellationToken.None, Bios(r.Fetcher, "BP1"));
                T.Equal(InstallResult.Failed, o[0].Result, "refused");
                T.Equal(0, r.Runner.Exes.Count, "the BIOS tool was not run with a split password");
            }
        }

        sealed class LeakyPrep : IVendorInstallPrep
        {
            public CatalogUpdate Prepare(CatalogUpdate u, string dir, ICatalogSource src, CancellationToken c)
            {
                throw new InvalidOperationException("bad line /p=Hunter2x");
            }
        }

        public static void TestPasswordMaskedInOutcomeAndHistory()
        {
            using (Rig r = new Rig())
            {
                r.Options.BiosPassword = "Hunter2x";
                r.Options.Prep[Vendor.Dell] = new LeakyPrep();
                List<InstallOutcome> o = r.Run(CancellationToken.None, Bios(r.Fetcher, "BM1"));
                T.Equal(InstallResult.Failed, o[0].Result, "prep failed");
                T.Check(!o[0].Message.Contains("Hunter2x") && o[0].Message.Contains("****"), "message masked: " + o[0].Message);
                T.Check(!File.ReadAllText(Path.Combine(r.Dir, "History.jsonl")).Contains("Hunter2x"), "history masked");
                T.Check(!r.LogText().Contains("Hunter2x"), "log masked");
            }
        }

        public static void TestHpBiosWithoutDashBLeavesBitLockerToPatchVice()
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.HP; u.Kind = UpdateKind.Bios; u.Id = "sp1";
            u.Extra["SuspendsBitLocker"] = "true";
            HpCatalog.PrepareInstall(u, "[General]\r\nVersion=01.10.00\r\n[Install Execution]\r\nSilentInstall=HpFirmwareUpdRec64.exe -s -r\r\n");
            T.Check(!InstallerRules.ExtraTrue(u, "SuspendsBitLocker"), "no -b: PatchVice suspends BitLocker");
            CatalogUpdate w = new CatalogUpdate();
            w.Vendor = Vendor.HP; w.Kind = UpdateKind.Bios; w.Id = "sp2";
            w.Extra["SuspendsBitLocker"] = "true";
            HpCatalog.PrepareInstall(w, "[General]\r\nVersion=01.10.00\r\n[Install Execution]\r\nSilentInstall=HpFirmwareUpdRec64.exe -s -r -b\r\n");
            T.Check(InstallerRules.ExtraTrue(w, "SuspendsBitLocker"), "-b: the HP tool suspends it");
        }

        public static void TestVendorOnlyIdIsWeakMatch()
        {
            InstalledDriver d = new InstalledDriver();
            d.HardwareIds.Add("PCI\\VEN_8086&DEV_A0F0&SUBSYS_0A1F1028&REV_20");
            T.Equal(1, HardwareMatch.Rank("PCI\\VEN_8086", d), "maker only");
            T.Equal(0, HardwareMatch.Rank("USB\\VID_8086", d), "other bus");
            T.Equal(2, HardwareMatch.Rank("PCI\\VEN_8086&DEV_A0F0", d), "device");
            T.Equal(3, HardwareMatch.Rank("PCI\\VEN_8086&DEV_A0F0&SUBSYS_0A1F1028", d), "subsys");
            T.Equal(4, HardwareMatch.Rank("PCI\\VEN_8086&DEV_A0F0&SUBSYS_0A1F1028&REV_20", d), "exact");
        }

        public static void TestTrustedOwner()
        {
            T.Check(ProgramDataAcl.IsTrustedOwner("S-1-5-18", null), "SYSTEM");
            T.Check(ProgramDataAcl.IsTrustedOwner("S-1-5-32-544", null), "Administrators");
            T.Check(ProgramDataAcl.IsTrustedOwner("S-1-5-21-1-2-3-1001", "S-1-5-21-1-2-3-1001"), "the admin running now");
            T.Check(!ProgramDataAcl.IsTrustedOwner("S-1-5-21-1-2-3-1002", "S-1-5-21-1-2-3-1001"), "another user");
            T.Check(!ProgramDataAcl.IsTrustedOwner(null, null), "unknown");
        }

        public static void TestBiosPackageQuotesFileAndSecuresWorkFolder()
        {
            T.Equal("\"%FILE%\" /VERYSILENT /DIR=%DIR%", BiosPackageBuilder.QuoteFile("%FILE% /VERYSILENT /DIR=%DIR%"), "quoted");
            T.Equal("\"%FILE%\" /s", BiosPackageBuilder.QuoteFile("\"%FILE%\" /s"), "not twice");
            string root = TestKit.TempDir();
            try
            {
                string f = Path.Combine(root, "n3qur23w.exe");
                File.WriteAllText(f, "x");
                BiosPackageRequest r = new BiosPackageRequest();
                r.Vendor = Vendor.Lenovo; r.Model = "21HD ThinkPad"; r.SystemIds.Add("21HD");
                r.Update = new CatalogUpdate(); r.Update.Vendor = Vendor.Lenovo; r.Update.Kind = UpdateKind.Bios; r.Update.Version = "1.43";
                r.Update.ExtractCommand = LenovoCatalog.MapCommand("n3qur23w.exe /VERYSILENT /DIR=%PACKAGEPATH% /EXTRACT=\"YES\"", "n3qur23w.exe");
                r.DownloadedFile = f; r.OutputFolder = Path.Combine(root, "pkg");
                BiosPackageResult b = BiosPackageBuilder.Build(r);
                string s = File.ReadAllText(Path.Combine(b.Folder, BiosPackageBuilder.InstallName));
                T.Check(s.Contains("$ExtractCommand = '\"%FILE%\" /VERYSILENT"), "the BIOS file is quoted in the extract line");
                T.Check(!s.Contains("PatchVice\\Work\\Bios'"), "no user-writable work folder under ProgramData");
                T.Check(s.Contains("New-SecureFolder $WorkDir") && s.Contains("SetAccessRuleProtection($true, $false)"), "work folder for SYSTEM and Administrators only");
                T.Check(s.Contains("Resume-BitLocker -MountPoint $env:SystemDrive"), "BitLocker is turned on again when nothing was staged");
            }
            finally { TestKit.Delete(root); }
        }

        public static void TestDriverPackScriptRunsIn64Bit()
        {
            DriverPackInfo p = new DriverPackInfo();
            p.Vendor = Vendor.Dell; p.Model = "Latitude 7440"; p.Os = "Windows 11"; p.Version = "A05";
            string s = DriverPackExporter.InstallScript(p);
            int relaunch = s.IndexOf("Sysnative\\WindowsPowerShell\\v1.0\\powershell.exe", StringComparison.Ordinal);
            int reg = s.IndexOf("HKLM:\\SOFTWARE\\PatchVice\\DriverPacks", StringComparison.Ordinal);
            T.Check(relaunch > 0 && relaunch < reg, "64-bit relaunch before the detection value is written");
            string exe, args;
            DriverPackExporter.BuildCommand("%FILE% /s /e /f \"%DIR%\"", "C:\\My Packs\\Downloads\\sp1.exe", "C:\\My Packs\\out", null, out exe, out args);
            T.Equal("C:\\My Packs\\Downloads\\sp1.exe", exe, "unquoted %FILE% with a space");
            T.Equal("/s /e /f \"C:\\My Packs\\out\"", args, "arguments");
        }
        sealed class SeenPrep : IVendorInstallPrep
        {
            public CatalogUpdate Prepare(CatalogUpdate u, string dir, ICatalogSource src, CancellationToken c) { return u; }
        }

        public static void TestCliPrepGetsTheDevice()
        {
            string dir = TestKit.TempDir();
            try
            {
                FakeFetcher fe = new FakeFetcher();
                FakeCatalog cat = new FakeCatalog();
                UpdateFinding f = TestKit.Update(fe, "P1", UpdateKind.Driver, "p1");
                f.Update.Severity = Severity.Recommended;
                cat.Findings.Add(f);
                DeviceInfo device = TestKit.Device();
                DeviceInfo seen = null;
                CliDeps d = new CliDeps();
                d.ReadDevice = delegate { return device; };
                d.Source = delegate { return new FakeSource(); };
                d.Scanner = delegate { Dictionary<Vendor, IVendorCatalog> m = new Dictionary<Vendor, IVendorCatalog>(); m[Vendor.Dell] = cat; return new Scanner(m); };
                d.Installer = delegate { return new Installer(new Downloader(fe, Path.Combine(dir, "dl")), new FakeRunner(), new FakeEnv(), new History(Path.Combine(dir, "h.jsonl"))); };
                d.Probe = delegate { return new FakeProbe(); };
                d.Stdout = delegate (string x) { };
                d.Policy = new CliPolicy();
                d.Prep = new Dictionary<Vendor, IVendorInstallPrep>();
                d.PrepFor = delegate (DeviceInfo x) { seen = x; Dictionary<Vendor, IVendorInstallPrep> m = new Dictionary<Vendor, IVendorInstallPrep>(); m[Vendor.HP] = new SeenPrep(); return m; };
                T.Equal(0, PatchCli.Run(new string[] { "/install" }, d), "installed");
                T.Check(ReferenceEquals(seen, device), "the HP CVA check gets the PC that was read, not null");
            }
            finally { TestKit.Delete(dir); }
        }
        public static void TestHpInboxDriverIsNotOlder()
        {
            DeviceInfo d = TestKit.Device();
            d.Vendor = Vendor.HP;
            InstalledDriver drv = new InstalledDriver();
            drv.DeviceName = "Standard SATA AHCI Controller";
            drv.Provider = "Microsoft";
            drv.DriverVersion = "10.0.22621.1";
            drv.HardwareIds.Add("PCI\\VEN_8086&DEV_51D3&SUBSYS_8B41103C&REV_01");
            d.Drivers.Add(drv);
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.HP; u.Kind = UpdateKind.Driver; u.Id = "sp150001"; u.Title = "Intel Rapid Storage Technology";
            u.Version = "19.5.1.1040"; u.CompareVersion = "19.5.1.1040";
            u.HardwareIds.Add("PCI\\VEN_8086&DEV_51D3");
            CatalogResult cr = new CatalogResult();
            cr.Updates.Add(u);
            List<UpdateFinding> l = new HpCatalog().Evaluate(d, cr, new FakeProbe());
            T.Equal(UpdateState.Unknown, l[0].State, "inbox driver with only VEN&DEV: not offered as newer");
            T.Check(!l[0].Selected, "not ticked");
            u.HardwareIds.Clear();
            u.HardwareIds.Add("PCI\\VEN_8086&DEV_51D3&SUBSYS_8B41103C");
            l = new HpCatalog().Evaluate(d, cr, new FakeProbe());
            T.Equal(UpdateState.Available, l[0].State, "HP names this exact device");
        }
        public static void TestLenovoBiosNotOfferedWhenNotComparable()
        {
            DeviceInfo d = TestKit.Device();
            d.Vendor = Vendor.Lenovo;
            d.BiosVersionRaw = "N3QET50W";
            d.BiosVersion = "";
            CatalogUpdate u = new CatalogUpdate();
            u.Vendor = Vendor.Lenovo; u.Kind = UpdateKind.Bios; u.Id = "n3qur23w"; u.Title = "BIOS Update";
            u.Version = "1.43"; u.CompareVersion = "1.43";
            u.Extra["DetectInstall"] = "<DetectInstall><_Bios><Level>N3QET43W</Level></_Bios></DetectInstall>";
            CatalogResult cr = new CatalogResult();
            cr.Updates.Add(u);
            List<UpdateFinding> l = new LenovoCatalog().Evaluate(d, cr, new FakeProbe());
            T.Equal(UpdateState.Unknown, l[0].State, "level differs and no version to compare: maybe newer, not offered");
            d.BiosVersion = "1.30";
            l = new LenovoCatalog().Evaluate(d, cr, new FakeProbe());
            T.Equal(UpdateState.Available, l[0].State, "older version: offered");
        }
        public static void TestPowerShellExeIsResolved()
        {
            T.Equal("C:\\Windows\\System32\\WindowsPowerShell\\v1.0\\powershell.exe", PatchProcessRules.ResolveSystemTool("powershell.exe", "C:\\Windows", true, true), "powershell.exe by full path");
            T.Equal("C:\\Windows\\Sysnative\\rundll32.exe", PatchProcessRules.ResolveSystemTool("rundll32", "C:\\Windows", true, false), "rundll32 from a 32-bit process");
            T.Equal("setup.exe", PatchProcessRules.ResolveSystemTool("setup.exe", "C:\\Windows", true, true), "other names unchanged");
        }
        public static void TestPlanNamesSelfRestartingPackages()
        {
            FakeFetcher fe = new FakeFetcher();
            UpdateFinding a = TestKit.Update(fe, "R1", UpdateKind.Firmware, "r1");
            a.Update.Reboot = RebootBehavior.PackageReboots;
            UpdateFinding b = TestKit.Update(fe, "R2", UpdateKind.Driver, "r2");
            InstallPlan p = InstallPlan.Make(new UpdateFinding[] { a, b }, TestKit.Device(), true, false, false, false, false);
            T.Equal(1, p.SelfRestart.Count, "one package restarts the PC by itself");
            T.Equal("Update R1", p.SelfRestart[0], "named in the confirmation");
        }
    }
}
