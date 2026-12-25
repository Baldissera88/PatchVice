namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    public static class InstallerTests
    {
        internal sealed class Rig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public FakeFetcher Fetcher = new FakeFetcher();
            public FakeRunner Runner = new FakeRunner();
            public FakeEnv Env = new FakeEnv();
            public History History;
            public Installer Installer;
            public InstallOptions Options = new InstallOptions();
            public List<InstallProgress> Progress = new List<InstallProgress>();

            public Rig()
            {
                History = new History(Path.Combine(Dir, "History.jsonl"));
                Installer = new Installer(new Downloader(Fetcher, Path.Combine(Dir, "dl")), Runner, Env, History);
                Options.LogFolder = Path.Combine(Dir, "logs");
            }

            public List<InstallOutcome> Run(params UpdateFinding[] items)
            {
                return Installer.Run(new List<UpdateFinding>(items), Options, delegate (InstallProgress p) { Progress.Add(p); }, CancellationToken.None);
            }

            public string LogText()
            {
                string[] f = Directory.GetFiles(Options.LogFolder, "PatchVice-Install-*.log");
                StringBuilder sb = new StringBuilder();
                foreach (string x in f) sb.Append(File.ReadAllText(x));
                return sb.ToString();
            }

            public void Dispose() { TestKit.Delete(Dir); }
        }

        static UpdateFinding Bios(Rig r)
        {
            UpdateFinding f = TestKit.Update(r.Fetcher, "BIOS1", UpdateKind.Bios, "bios image");
            f.Update.InstallCommand = "\"%FILE%\" /s /l=\"%LOG%\"";
            f.Update.PasswordArgument = "/p=%PASSWORD%";
            f.Update.SuccessCodes.Add(0);
            f.Update.RebootCodes.Add(2);
            return f;
        }

        // ---------- order ----------

        public static void TestOrderByKindAndRunLast()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding bios = Bios(r);
                UpdateFinding sw = TestKit.Update(r.Fetcher, "SW1", UpdateKind.Software, "sw");
                UpdateFinding drv = TestKit.Update(r.Fetcher, "DRV1", UpdateKind.Driver, "drv");
                UpdateFinding fw = TestKit.Update(r.Fetcher, "FW1", UpdateKind.Firmware, "fw");
                UpdateFinding dock = TestKit.Update(r.Fetcher, "DOCK1", UpdateKind.Dock, "dock");
                UpdateFinding last = TestKit.Update(r.Fetcher, "LAST1", UpdateKind.Driver, "last");
                last.Update.Extra["RunLast"] = "true";
                List<InstallOutcome> o = r.Run(bios, sw, last, dock, fw, drv);
                List<string> ids = new List<string>();
                foreach (InstallOutcome x in o) ids.Add(x.Finding.Update.Id);
                T.Equal("DRV1,FW1,SW1,DOCK1,BIOS1,LAST1", string.Join(",", ids.ToArray()), "outcome order");
                List<string> ran = new List<string>();
                foreach (FakeRunner.Call c in r.Runner.Calls) ran.Add(c.Exe);
                T.Check(ran[0].Contains("DRV1") || ran[0].EndsWith("setup-DRV1.exe") || ran[0].Contains("setup-DRV1"), "driver ran first: " + ran[0]);
                T.Check(ran[ran.Count - 1].Contains("setup-LAST1"), "RunLast ran last");
            }
        }

        public static void TestRequiresOrdersAndSkips()
        {
            List<UpdateFinding> l = new List<UpdateFinding>();
            FakeFetcher fe = new FakeFetcher();
            UpdateFinding a = TestKit.Update(fe, "A", UpdateKind.Driver, "a");
            UpdateFinding b = TestKit.Update(fe, "B", UpdateKind.Software, "b");
            a.Update.Requires.Add("B");
            l.Add(a); l.Add(b);
            List<UpdateFinding> o = InstallerRules.Order(l);
            T.Equal("B", o[0].Update.Id, "required one first");
            // A cycle does not hang.
            b.Update.Requires.Add("A");
            T.Equal(2, InstallerRules.Order(l).Count, "cycle ends");
            b.Update.Requires.Clear();
            using (Rig r = new Rig())
            {
                UpdateFinding req = TestKit.Update(r.Fetcher, "REQ", UpdateKind.Driver, "req");
                UpdateFinding dep = TestKit.Update(r.Fetcher, "DEP", UpdateKind.Driver, "dep");
                dep.Update.Requires.Add("REQ");
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("REQ") ? 1 : 0; };
                List<InstallOutcome> oc = r.Run(dep, req);
                T.Equal(InstallResult.Failed, oc[0].Result, "required failed");
                T.Equal(InstallResult.Skipped, oc[1].Result, "dependent skipped");
                T.Check(oc[1].Message.Contains("REQ"), "names the one it needs");
                T.Equal(1, r.Runner.Calls.Count, "dependent never ran");
            }
        }

        // ---------- refusals ----------

        public static void TestPendingRebootRefused()
        {
            using (Rig r = new Rig())
            {
                // A waiting restart blocks firmware, not a driver: the driver installs and finishes with that restart.
                r.Env.Reboot = true;
                UpdateFinding fw = TestKit.Update(r.Fetcher, "F1", UpdateKind.Firmware, "f");
                UpdateFinding d = TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "d");
                List<InstallOutcome> o = r.Run(d, fw);
                InstallOutcome od = o.Find(delegate (InstallOutcome x) { return x.Finding == d; });
                InstallOutcome of = o.Find(delegate (InstallOutcome x) { return x.Finding == fw; });
                T.Equal(InstallResult.Failed, of.Result, "firmware refused");
                T.Check(of.Message.StartsWith("Restart this PC first"), "plain message");
                T.Check(od.Result == InstallResult.Success || od.Result == InstallResult.SuccessReboot, "driver installs");
                T.Check(od.Message.IndexOf("already waiting", System.StringComparison.Ordinal) >= 0, "driver says it finishes with the waiting restart");
                T.Equal(1, r.Fetcher.Fetched.Count, "only the driver downloaded");
                r.Options.IgnorePendingReboot = true;
                o = r.Run(fw);
                T.Equal(InstallResult.Success, o[0].Result, "firmware runs when ignored");
            }
            using (Rig r = new Rig())
            {
                // The scan said a restart is pending but the PC cannot be asked again.
                r.Env.Reboot = null;
                r.Options.Device = TestKit.Device();
                r.Options.Device.RebootPending = true;
                T.Equal(InstallResult.Failed, r.Run(TestKit.Update(r.Fetcher, "F2", UpdateKind.Firmware, "f"))[0].Result, "device value used for firmware");
            }
        }

        public static void TestFirmwarePowerRule()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding fw = TestKit.Update(r.Fetcher, "F1", UpdateKind.Firmware, "fw");
                r.Env.Power = new PowerState { OnAc = false, HasBattery = true, Percent = 90 };
                List<InstallOutcome> o = r.Run(fw);
                T.Equal(InstallResult.Failed, o[0].Result, "firmware on battery refused");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
                r.Env.Power = new PowerState { OnAc = true, HasBattery = true, Percent = 90 };
                T.Equal(InstallResult.Success, r.Run(fw)[0].Result, "firmware on the charger runs");
            }
        }

        public static void TestBiosPowerRules()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding b = Bios(r);
                r.Env.Power = new PowerState { OnAc = false, HasBattery = true, Percent = 90 };
                List<InstallOutcome> o = r.Run(b);
                T.Equal(InstallResult.Failed, o[0].Result, "on battery refused");
                T.Check(o[0].Message.Contains("charger"), "says what to do");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
                r.Env.Power = new PowerState { OnAc = true, HasBattery = true, Percent = 20 };
                o = r.Run(b);
                T.Equal(InstallResult.Failed, o[0].Result, "20 % refused");
                T.Check(o[0].Message.Contains("20 %") && o[0].Message.Contains("30 %"), "numbers in the message");
                r.Env.Power = new PowerState { OnAc = true, HasBattery = true, Percent = 30 };
                T.Equal(InstallResult.Success, r.Run(b)[0].Result, "30 % passes");
                r.Env.Power = new PowerState { OnAc = null, HasBattery = true, Percent = 80 };
                T.Equal(InstallResult.Failed, r.Run(b)[0].Result, "unknown ac refused");
                r.Env.Power = new PowerState { OnAc = true, HasBattery = false };
                T.Equal(InstallResult.Success, r.Run(b)[0].Result, "desktop passes");
                r.Env.Power = new PowerState { OnAc = false, HasBattery = true, Percent = 80 };
                r.Options.AllowBiosOnBattery = true;
                T.Equal(InstallResult.Success, r.Run(b)[0].Result, "allowed on battery by setting");
                r.Env.Power = new PowerState { OnAc = false, HasBattery = true, Percent = 10 };
                T.Equal(InstallResult.Failed, r.Run(b)[0].Result, "even then not below the minimum");
                r.Env.Power = null;
                r.Options.AllowBiosOnBattery = false;
                T.Equal(InstallResult.Failed, r.Run(b)[0].Result, "unreadable power refused");
            }
            // A driver does not care about power.
            using (Rig r = new Rig())
            {
                r.Env.Power = new PowerState { OnAc = false, HasBattery = true, Percent = 5 };
                T.Equal(InstallResult.Success, r.Run(TestKit.Update(r.Fetcher, "D", UpdateKind.Driver, "d"))[0].Result, "driver on battery");
            }
        }

        public static void TestBiosDisabledByPolicyAndNoReboot()
        {
            using (Rig r = new Rig())
            {
                r.Options.DisableBiosUpdates = true;
                List<InstallOutcome> o = r.Run(Bios(r));
                T.Equal(InstallResult.Skipped, o[0].Result, "policy");
                T.Check(o[0].Message.Contains("policy"), "says policy");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
            }
            using (Rig r = new Rig())
            {
                r.Options.NoReboot = true;
                UpdateFinding p = TestKit.Update(r.Fetcher, "PR", UpdateKind.Driver, "x");
                p.Update.Reboot = RebootBehavior.PackageReboots;
                UpdateFinding n = TestKit.Update(r.Fetcher, "NR", UpdateKind.Driver, "y");
                List<InstallOutcome> o = r.Run(p, n);
                T.Equal(InstallResult.Skipped, o[0].Result, "package that restarts is skipped");
                T.Equal(InstallResult.Success, o[1].Result, "others run");
            }
        }

        // ---------- BitLocker ----------

        public static void TestBitLockerSuspendedBeforeBios()
        {
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = true;
                UpdateFinding b = Bios(r);
                List<InstallOutcome> o = r.Run(b);
                T.Equal(2, r.Runner.Calls.Count, "manage-bde then the update");
                T.Check(r.Runner.Calls[0].Exe.Contains("manage-bde"), "first manage-bde");
                T.Equal("-protectors -disable C: -RebootCount 2", r.Runner.Calls[0].Args, "arguments");
                T.Equal(InstallResult.Success, o[0].Result, "installed");
                T.Check(o[0].Message.Contains("BitLocker was suspended for 2 restarts"), "recorded in the message");
                T.Check(r.LogText().Contains("Suspending BitLocker"), "in the log");
            }
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = true;
                UpdateFinding b = Bios(r);
                b.Update.Extra["SuspendsBitLocker"] = "true";
                r.Run(b);
                T.Equal(1, r.Runner.Calls.Count, "package does it itself: no manage-bde");
            }
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = false;
                r.Run(Bios(r));
                T.Equal(1, r.Runner.Calls.Count, "protection off: no manage-bde");
            }
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = true;
                r.Options.SuspendBitLocker = false;
                r.Run(Bios(r));
                T.Equal(1, r.Runner.Calls.Count, "setting off: no manage-bde");
            }
            using (Rig r = new Rig())
            {
                // Drivers never touch BitLocker.
                r.Env.BitLocker = true;
                r.Run(TestKit.Update(r.Fetcher, "D", UpdateKind.Driver, "d"));
                T.Equal(1, r.Runner.Calls.Count, "driver: no manage-bde");
            }
        }

        public static void TestBitLockerFailureStopsBios()
        {
            using (Rig r = new Rig())
            {
                r.Env.BitLocker = true;
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("manage-bde") ? 1 : 0; };
                List<InstallOutcome> o = r.Run(Bios(r));
                T.Equal(InstallResult.Failed, o[0].Result, "failed");
                T.Check(o[0].Message.Contains("BitLocker"), "message names BitLocker");
                T.Equal(1, r.Runner.Calls.Count, "BIOS not started");
                T.Check(!o[0].InstallerRan, "and the outcome says so"); // 1.6.2
            }
            using (Rig r = new Rig())
            {
                // State unknown: a failed suspend is only a warning.
                r.Env.BitLocker = null;
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("manage-bde") ? 1 : 0; };
                T.Equal(InstallResult.Success, r.Run(Bios(r))[0].Result, "unknown state goes on");
            }
            using (Rig r = new Rig())
            {
                // The BIOS update fails after BitLocker was suspended: protection is turned on again.
                r.Env.BitLocker = true;
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("BIOS") || exe.Contains("bios") ? 1 : (args.Contains("-enable") ? 0 : 0); };
                UpdateFinding b = Bios(r);
                b.Update.InstallCommand = "bios-setup.exe /s";
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("bios-setup") ? 1 : 0; };
                List<InstallOutcome> o = r.Run(b);
                T.Equal(InstallResult.Failed, o[0].Result, "failed");
                T.Check(r.Runner.Calls[r.Runner.Calls.Count - 1].Args.Contains("-protectors -enable C:"), "protection turned on again");
            }
        }

        // ---------- commands ----------

        public static void TestPlaceholders()
        {
            string f = @"C:\ProgramData\PatchVice\Downloads\Dell\X\pkg.exe";
            string d = @"C:\ProgramData\PatchVice\Downloads\Dell\X";
            T.Equal("\"" + f + "\" /s", InstallerRules.Substitute("%FILE% /s", f, d, "L", null, null), "file quoted");
            T.Equal("\"" + f + "\" /s", InstallerRules.Substitute("\"%FILE%\" /s", f, d, "L", null, null), "no double quote");
            T.Equal("pnputil /add-driver \"" + d + "\\a.inf\" /install", InstallerRules.Substitute("pnputil /add-driver \"%DIR%\\a.inf\" /install", f, d, "L", null, null), "dir");
            T.Equal("x " + d + " " + d, InstallerRules.Substitute("x %DIR% %PACKAGEPATH%", f, d + "\\", "L", null, null), "package path is dir");
            T.Equal("/l=\"C:\\log.txt\"", InstallerRules.Substitute("/l=\"%LOG%\"", f, d, "C:\\log.txt", null, null), "log");
            T.Equal("/p=Pa55 -p\"C:\\x.bin\"", InstallerRules.Substitute("/p=%PASSWORD% -p\"%PWDBIN%\"", f, d, "L", "Pa55", "C:\\x.bin"), "password and bin");
            T.Equal("a %FILE% b", InstallerRules.Substitute("a %file% b", "%FILE%", d, "L", null, null).Replace("\"%FILE%\"", "%FILE%"), "a value is not searched again");
            T.Equal("%OTHER%", InstallerRules.Substitute("%OTHER%", f, d, "L", null, null), "unknown placeholder stays");
            T.Equal("****", InstallerRules.Mask("secret", "secret"), "mask");
            T.Equal("keep", InstallerRules.Mask("keep", null), "mask nothing");
            T.Check(InstallerRules.PasswordUsable("S3cret-pass!") && !InstallerRules.PasswordUsable("S3cret pass!") && !InstallerRules.PasswordUsable("a\"b") && !InstallerRules.PasswordUsable("a\nb"), "usable password");
        }

        public static void TestCommandRunsInPackageFolderWithTimeout()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding d = TestKit.Update(r.Fetcher, "DRV", UpdateKind.Driver, "d");
                d.Update.ExtractCommand = "\"%FILE%\" /s /e=\"%DIR%\\x\"";
                d.Update.InstallCommand = "pnputil /add-driver \"%DIR%\\x\\a.inf\" /install";
                r.Run(d);
                T.Equal(2, r.Runner.Calls.Count, "unpack and install");
                T.Check(r.Runner.Calls[0].Exe.EndsWith("DRV.exe"), "extract runs the download");
                T.Check(r.Runner.Calls[0].Args.StartsWith("/s /e="), "extract args");
                T.Equal("pnputil", r.Runner.Calls[1].Exe, "install exe");
                T.Check(r.Runner.Calls[1].Args.StartsWith("/add-driver \"") && r.Runner.Calls[1].Args.EndsWith("\\x\\a.inf\" /install"), "install args: " + r.Runner.Calls[1].Args);
                T.Equal(r.Runner.Calls[0].WorkDir, r.Runner.Calls[1].WorkDir, "same folder");
                T.Check(r.Runner.Calls[1].WorkDir.Replace('\\', '/').EndsWith("/Dell/DRV"), "working folder is the package folder");
                T.Equal(30 * 60 * 1000, r.Runner.Calls[1].TimeoutMs, "driver timeout 30 min");
            }
            using (Rig r = new Rig())
            {
                r.Run(Bios(r));
                T.Equal(0, r.Runner.Calls[0].TimeoutMs, "BIOS flash waits with no timeout");
            }
            using (Rig r = new Rig())
            {
                UpdateFinding d = TestKit.Update(r.Fetcher, "DRV", UpdateKind.Driver, "d");
                d.Update.ExtractCommand = "\"%FILE%\" /x";
                r.Runner.Exit = delegate (string exe, string args) { return args.StartsWith("/x") ? 9 : 0; };
                List<InstallOutcome> o = r.Run(d);
                T.Equal(InstallResult.Failed, o[0].Result, "unpack failure");
                T.Equal(1, r.Runner.Calls.Count, "install not run after failed unpack");
            }
            using (Rig r = new Rig())
            {
                UpdateFinding d = TestKit.Update(r.Fetcher, "DRV", UpdateKind.Driver, "d");
                d.Update.InstallCommand = null;
                T.Equal(InstallResult.Failed, r.Run(d)[0].Result, "no command");
            }
        }

        public static void TestPasswordIsMasked()
        {
            using (Rig r = new Rig())
            {
                r.Options.BiosPassword = "S3cret-Pw!";
                r.Runner.OutputLine = "tool echoes S3cret-Pw! by mistake";
                List<InstallOutcome> o = r.Run(Bios(r));
                T.Equal(InstallResult.Success, o[0].Result, "installed");
                string args = r.Runner.Calls[0].Args;
                T.Check(args.Contains("/p=S3cret-Pw!"), "the real command has the password");
                string log = r.LogText();
                T.Check(!log.Contains("S3cret-Pw!"), "log has no password");
                T.Check(log.Contains("/p=****"), "log shows the masked command");
                T.Check(log.Contains("echoes ****"), "output masked too");
                string hist = File.ReadAllText(r.History.Path);
                T.Check(!hist.Contains("S3cret-Pw!"), "history has no password");
                foreach (InstallProgress p in r.Progress) T.Check(p.Message == null || !p.Message.Contains("S3cret-Pw!"), "progress has no password");
                T.Check(!o[0].Message.Contains("S3cret-Pw!"), "message has no password");
            }
            using (Rig r = new Rig())
            {
                // No password given: no argument added. Password given for a package without argument: not used, warned.
                UpdateFinding b = Bios(r);
                r.Run(b);
                T.Check(!r.Runner.Calls[0].Args.Contains("/p="), "no argument without a password");
                b.Update.PasswordArgument = null;
                r.Options.BiosPassword = "x1y2z3";
                r.Runner.Calls.Clear();
                r.Run(b);
                T.Check(!r.Runner.Calls[0].Args.Contains("x1y2z3"), "package without argument gets none");
                T.Check(r.LogText().Contains("cannot take one"), "warns in the log");
            }
            using (Rig r = new Rig())
            {
                // HP: the password is a .bin file.
                string bin = Path.Combine(r.Dir, "pw.bin");
                File.WriteAllBytes(bin, new byte[] { 1, 2, 3 });
                r.Options.BiosPasswordBinFile = bin;
                UpdateFinding b = Bios(r);
                b.Update.PasswordArgument = "-p\"%PWDBIN%\"";
                r.Run(b);
                T.Check(r.Runner.Calls[0].Args.Contains("-p\"" + bin + "\""), "bin file passed: " + r.Runner.Calls[0].Args);
            }
            using (Rig r = new Rig())
            {
                r.Options.BiosPassword = "bad\"pw";
                T.Equal(InstallResult.Failed, r.Run(Bios(r))[0].Result, "password with a quote refused");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
            }
        }

        // ---------- exit codes ----------

        public static void TestExitCodeMapping()
        {
            CatalogUpdate u = new CatalogUpdate();
            u.Version = "2.0";
            u.SuccessCodes.Add(0);
            u.RebootCodes.Add(2); u.RebootCodes.Add(3010);
            u.NotApplicableCodes.Add(3); u.NotApplicableCodes.Add(5);
            u.ExitCodeText[1] = "The update failed.";
            u.ExitCodeText[5] = "Not for this model.";
            u.ExitCodeText[7] = "The BIOS password is wrong.";
            string m;
            T.Equal(InstallResult.Success, InstallerRules.MapExit(u, 0, out m), "0");
            T.Equal("Installed 2.0.", m, "message 0");
            T.Equal(InstallResult.SuccessReboot, InstallerRules.MapExit(u, 2, out m), "2");
            T.Check(m.Contains("Restart"), "reboot message");
            T.Equal(InstallResult.SuccessReboot, InstallerRules.MapExit(u, 3010, out m), "3010");
            T.Equal(InstallResult.NotApplicable, InstallerRules.MapExit(u, 3, out m), "3");
            T.Equal(InstallResult.NotApplicable, InstallerRules.MapExit(u, 5, out m), "5");
            T.Equal("Not for this model.", m, "n/a text");
            T.Equal(InstallResult.Failed, InstallerRules.MapExit(u, 1, out m), "1");
            T.Check(m.Contains("exit code 1") && m.Contains("The update failed."), "failure text");
            T.Equal(InstallResult.Failed, InstallerRules.MapExit(u, 7, out m), "7");
            T.Check(m.Contains("password is wrong"), "password text");
            T.Equal(InstallResult.Failed, InstallerRules.MapExit(u, 4, out m), "unlisted");
            T.Equal(InstallResult.Failed, InstallerRules.MapExit(u, -1, out m), "negative");
            T.Equal(InstallResult.Failed, InstallerRules.MapExit(u, 1603, out m), "msi 1603");
            T.Check(m.Contains("1603"), "code in message");
            // Defaults when the vendor gave no lists.
            CatalogUpdate d = new CatalogUpdate();
            T.Equal(InstallResult.Success, InstallerRules.MapExit(d, 0, out m), "default 0");
            T.Equal(InstallResult.SuccessReboot, InstallerRules.MapExit(d, 3010, out m), "default 3010");
            T.Equal(InstallResult.Failed, InstallerRules.MapExit(d, 1, out m), "default 1");
            // A list that does not name 0 means 0 is not success.
            CatalogUpdate h = new CatalogUpdate();
            h.SuccessCodes.Add(3);
            T.Equal(InstallResult.Failed, InstallerRules.MapExit(h, 0, out m), "listed codes only");
            // Stop code.
            CatalogUpdate s = new CatalogUpdate();
            s.SuccessCodes.Add(0); s.Extra["StopAfterCode"] = "6";
            T.Equal(InstallResult.RebootInitiated, InstallerRules.MapExit(s, 6, out m), "6");
            T.Check(m.Contains("restarting"), "stop message");
        }

        public static void TestExitCodesThroughInstaller()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding a = TestKit.Update(r.Fetcher, "OK", UpdateKind.Driver, "a");
                UpdateFinding b = TestKit.Update(r.Fetcher, "RB", UpdateKind.Driver, "b");
                b.Update.RebootCodes.Add(2);
                UpdateFinding c = TestKit.Update(r.Fetcher, "NA", UpdateKind.Driver, "c");
                c.Update.NotApplicableCodes.Add(3);
                UpdateFinding d = TestKit.Update(r.Fetcher, "BAD", UpdateKind.Driver, "d");
                d.Update.ExitCodeText[1] = "Install failed.";
                r.Runner.Exit = delegate (string exe, string args)
                {
                    if (exe.Contains("RB")) return 2;
                    if (exe.Contains("NA")) return 3;
                    if (exe.Contains("BAD")) return 1;
                    return 0;
                };
                List<InstallOutcome> o = r.Run(a, b, c, d);
                T.Equal(InstallResult.Success, o[0].Result, "ok");
                T.Equal(InstallResult.SuccessReboot, o[1].Result, "reboot");
                T.Equal(InstallResult.NotApplicable, o[2].Result, "not applicable");
                T.Check(o[0].InstallerRan && o[3].InstallerRan, "the installer ran, also when it failed"); // 1.6.2
                T.Equal(InstallResult.Failed, o[3].Result, "failed");
                T.Equal(1, o[3].ExitCode, "exit code kept");
                T.Check(o[0].Success && o[1].Success && o[1].RebootNeeded && o[2].Success && !o[3].Success, "flags");
                T.Equal(1, r.Env.Marked.Count, "reboot marker written once");
                T.Equal(4, r.History.Read(10).Count, "history for each");
            }
        }

        public static void TestStopAfterCodeStopsQueue()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding a = TestKit.Update(r.Fetcher, "DUP1", UpdateKind.Driver, "a");
                a.Update.Extra["StopAfterCode"] = "6";
                UpdateFinding b = TestKit.Update(r.Fetcher, "DUP2", UpdateKind.Software, "b");
                r.Runner.Exit = delegate (string exe, string args) { return exe.Contains("DUP1") ? 6 : 0; };
                List<InstallOutcome> o = r.Run(a, b);
                T.Equal(InstallResult.RebootInitiated, o[0].Result, "stop code");
                T.Check(o[0].RebootNeeded && o[0].Success, "counts as installed with restart");
                T.Equal(InstallResult.Skipped, o[1].Result, "next one skipped");
                T.Check(o[1].Message.Contains("restarting"), "says why");
                T.Equal(1, r.Runner.Calls.Count, "second never ran");
                T.Equal(1, r.Env.Marked.Count, "marker");
                T.Equal(1, r.History.Read(10).Count, "only the real one in the history");
            }
        }

        public static void TestProcessProblems()
        {
            using (Rig r = new Rig())
            {
                r.Runner.NotStarted = true;
                T.Equal(InstallResult.Failed, r.Run(TestKit.Update(r.Fetcher, "D", UpdateKind.Driver, "d"))[0].Result, "not started");
            }
            using (Rig r = new Rig())
            {
                r.Runner.TimedOut = true;
                List<InstallOutcome> o = r.Run(TestKit.Update(r.Fetcher, "D", UpdateKind.Driver, "d"));
                T.Equal(InstallResult.Failed, o[0].Result, "timeout");
                T.Check(o[0].Message.Contains("30 minutes"), "timeout in words");
            }
        }

        // ---------- download problems, dry run, history ----------

        public static void TestHashMismatchAndDownloadFailure()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding d = TestKit.Update(r.Fetcher, "H1", UpdateKind.Driver, "real");
                r.Fetcher.Files[d.Update.DownloadUrl] = Encoding.UTF8.GetBytes("swapped");
                List<InstallOutcome> o = r.Run(d);
                T.Equal(InstallResult.HashMismatch, o[0].Result, "mismatch");
                T.Check(!o[0].InstallerRan, "a file that does not match never ran"); // 1.6.2
                T.Equal(0, r.Runner.Calls.Count, "never run");
                T.Equal("HashMismatch", r.History.Read(1)[0].Result, "in history");
            }
            using (Rig r = new Rig())
            {
                r.Fetcher.Fail = true;
                List<InstallOutcome> o = r.Run(TestKit.Update(r.Fetcher, "H2", UpdateKind.Driver, "x"));
                T.Equal(InstallResult.Failed, o[0].Result, "download failed");
                T.Check(o[0].Message.StartsWith("Download failed"), "message");
            }
        }

        public static void TestDryRun()
        {
            using (Rig r = new Rig())
            {
                r.Options.DryRun = true;
                r.Options.BiosPassword = "dry-secret";
                r.Env.BitLocker = true;
                UpdateFinding d = TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "d");
                List<InstallOutcome> o = r.Run(d, Bios(r));
                T.Equal(2, o.Count, "outcomes");
                foreach (InstallOutcome x in o) T.Check(x.Result == InstallResult.Skipped && x.Message.StartsWith("Dry run"), "dry run outcome");
                T.Equal(0, r.Runner.Calls.Count, "nothing run");
                T.Equal(0, r.Fetcher.Fetched.Count, "nothing downloaded");
                T.Equal(0, r.History.Read(10).Count, "no history for a plan");
                string log = r.LogText();
                T.Check(log.Contains("Dry run: would install") || log.Contains("Dry run: install"), "plan in the log");
                T.Check(log.Contains("would suspend BitLocker"), "bitlocker in the plan");
                T.Check(!log.Contains("dry-secret") && log.Contains("/p=****"), "password masked in the plan");
                T.Equal(0, r.Env.Marked.Count, "no marker");
            }
            using (Rig r = new Rig())
            {
                // A dry run is not stopped by a pending restart (it changes nothing).
                r.Options.DryRun = true;
                r.Env.Reboot = true;
                T.Equal(InstallResult.Skipped, r.Run(TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "d"))[0].Result, "plans anyway");
            }
        }

        public static void TestHistoryAndLogWritten()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding d = TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "d");
                List<InstallOutcome> o = r.Run(d);
                List<HistoryEntry> h = r.History.Read(5);
                T.Equal(1, h.Count, "one entry");
                T.Equal("D1", h[0].Id, "id");
                T.Equal("Success", h[0].Result, "result");
                T.Equal("PC001", h[0].Computer, "computer");
                T.Equal("1.0.0", h[0].FromVersion, "from");
                T.Equal("1.2.3", h[0].ToVersion, "to");
                T.Equal(o[0].LogFile, h[0].LogFile, "log file");
                T.Check(File.Exists(o[0].LogFile), "log exists");
                string log = File.ReadAllText(o[0].LogFile);
                T.Check(log.StartsWith("<![LOG["), "CMTrace format");
                T.Check(log.Contains("component=\"PatchVice\""), "component");
                T.Check(r.Progress.Count > 0 && r.Progress[r.Progress.Count - 1].Step == "Done", "progress ends with Done");
                T.Check(o[0].Started <= o[0].Ended, "times");
            }
        }

        public static void TestCancel()
        {
            using (Rig r = new Rig())
            {
                CancellationTokenSource cts = new CancellationTokenSource();
                cts.Cancel();
                List<UpdateFinding> items = new List<UpdateFinding>();
                items.Add(TestKit.Update(r.Fetcher, "D1", UpdateKind.Driver, "d"));
                items.Add(TestKit.Update(r.Fetcher, "D2", UpdateKind.Driver, "d2"));
                List<InstallOutcome> o = r.Installer.Run(items, r.Options, null, cts.Token);
                T.Equal(2, o.Count, "an outcome each");
                T.Check(o[0].Result == InstallResult.Cancelled && o[1].Result == InstallResult.Cancelled, "cancelled");
                T.Equal(0, r.Runner.Calls.Count, "nothing ran");
            }
        }

        public static void TestPrepHookReplacesCommand()
        {
            using (Rig r = new Rig())
            {
                UpdateFinding d = TestKit.Update(r.Fetcher, "SP1", UpdateKind.Driver, "sp");
                d.Update.Vendor = Vendor.HP;
                d.Update.InstallCommand = null;
                PrepFake prep = new PrepFake();
                r.Options.Prep[Vendor.HP] = prep;
                List<InstallOutcome> o = r.Run(d);
                T.Equal(InstallResult.Success, o[0].Result, "installed with the prepared command");
                T.Check(prep.Dir != null && prep.Dir.Replace('\\', '/').EndsWith("/HP/SP1"), "prep got the package folder");
                T.Equal("hpsetup.exe", r.Runner.Calls[0].Exe, "command from the hook");
                prep.Throw = true;
                o = r.Run(d);
                T.Equal(InstallResult.Failed, o[0].Result, "hook failure");
                T.Check(o[0].Message.Contains("prepared"), "message");
            }
        }

        sealed class PrepFake : IVendorInstallPrep
        {
            public string Dir;
            public bool Throw;
            public CatalogUpdate Prepare(CatalogUpdate u, string dir, ICatalogSource src, CancellationToken c)
            {
                Dir = dir;
                if (Throw) throw new InvalidOperationException("no CVA");
                CatalogUpdate n = u.GetType() == typeof(CatalogUpdate) ? new CatalogUpdate() : u;
                n.Vendor = u.Vendor; n.Id = u.Id; n.Title = u.Title; n.Kind = u.Kind; n.Version = u.Version;
                n.InstallCommand = "hpsetup.exe -s";
                n.SuccessCodes.Add(0);
                return n;
            }
        }

        public static void TestLogFormatAndEmptyRun()
        {
            string line = InstallLog.Format("hello", 2, new DateTime(2026, 3, 12, 10, 5, 6, 7), TimeSpan.FromHours(1), 5);
            T.Equal("<![LOG[hello]LOG]!><time=\"10:05:06.007-060\" date=\"3-12-2026\" component=\"PatchVice\" context=\"\" type=\"2\" thread=\"5\" file=\"\">", line, "cmtrace line");
            using (Rig r = new Rig())
            {
                T.Equal(0, r.Installer.Run(new List<UpdateFinding>(), r.Options, null, CancellationToken.None).Count, "empty list");
                T.Equal(0, r.Installer.Run(null, r.Options, null, CancellationToken.None).Count, "null list");
            }
        }
    }
}
