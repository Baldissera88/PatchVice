namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;
    using System.Threading;

    // PatchVice 1.2.0, the last fixes: the grace for calls, more vendor restart switches, scripts that restart the PC, one place
    // for the "other update tools" switch.
    public static class UnintendedRestartTests
    {
        static string Fix(Vendor v, string cmd)
        {
            return VendorRestartRules.Neutralize(cmd, v, null);
        }

        // ---------- the grace for calls and presentations ----------

        public static void TestTheDefaultGraceIsSeventyTwoHours()
        {
            T.Equal(72, SmartSettingsReader.DefaultGraceHours, "the constant");
            T.Equal(72, SmartSettingsReader.Defaults(Ring.Early).DeadlineGraceHours, "the defaults of a ring");
            T.Equal(72, SmartSettingsReader.Defaults(Ring.Pilot).DeadlineGraceHours, "pilot too");
            T.Equal(72, new SmartRingPlan().DeadlineGraceHours, "the ring files");
            T.Equal(72, DemoSmart.Settings().DeadlineGraceHours, "the demo");
            Func<string, object> s0 = Policy.SmartSource, g0 = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return null; };
                Policy.SmartSource = delegate (string n) { return n == "SmartUpdates" ? (object)1 : null; };
                T.Equal(72, SmartSettingsReader.Read().DeadlineGraceHours, "read with nothing set");
                Policy.SmartSource = delegate (string n) { return n == "SmartUpdates" ? (object)1 : n == "DeadlineGraceHours" ? (object)4 : null; };
                T.Equal(4, SmartSettingsReader.Read().DeadlineGraceHours, "an administrator can lower it");
                Policy.SmartSource = delegate (string n) { return n == "SmartUpdates" ? (object)1 : n == "DeadlineGraceHours" ? (object)"many" : null; };
                T.Equal(72, SmartSettingsReader.Read().DeadlineGraceHours, "a bad value keeps 72");
            }
            finally { Policy.SmartSource = s0; Policy.Source = g0; }
        }

        public static void TestACallHoldsTheRestartForThreeDaysByDefault()
        {
            SmartSettings s = SmartSettingsReader.Defaults(Ring.Pilot);
            s.Enabled = true;
            SmartState st = new SmartState();
            DateTime deadline = new DateTime(2026, 12, 18, 17, 20, 0);
            st.RestartPendingSince = deadline.AddHours(-48);
            st.RestartDeadline = deadline;
            SmartSignals g = SmartTestKit.Sig(deadline.AddHours(40)); g.UserBusy = true;
            T.Check(!SmartTestKit.Plan(s, st, g).ForceRestart, "40 hours after the deadline a call still holds it");
            g = SmartTestKit.Sig(deadline.AddHours(71)); g.UserBusy = true;
            T.Check(!SmartTestKit.Plan(s, st, g).ForceRestart, "71 hours after");
            RestartInput ri = new RestartInput();
            ri.Now = deadline.AddHours(30); ri.Settings = s; ri.State = st; ri.Signals = SmartTestKit.Sig(ri.Now); ri.Signals.UserBusy = true; ri.Signals.UserSignedIn = true;
            ri.Plan = new SmartPlan(); ri.Plan.ForceRestart = true; ri.Plan.RestartDeadline = deadline;
            T.Equal(RestartKind.None, SmartRestart.Decide(ri).Kind, "Decide: a call at 30 hours holds the restart");
            ri.Now = deadline.AddHours(73); ri.Signals = SmartTestKit.Sig(ri.Now); ri.Signals.UserBusy = true; ri.Signals.UserSignedIn = true;
            T.Equal(RestartKind.Countdown, SmartRestart.Decide(ri).Kind, "Decide: after 72 hours it goes on");
        }

        public static void TestTheGracePolicyFilesSay72()
        {
            string root = FindRoot();
            if (root == null) { T.Skip("policy files not found"); return; }
            string adml = File.ReadAllText(Path.Combine(root, "policy" + Path.DirectorySeparatorChar + "en-US" + Path.DirectorySeparatorChar + "PatchVice.adml"));
            int i = adml.IndexOf("<string id=\"DeadlineGraceHours_Help\">", StringComparison.Ordinal);
            T.Check(i > 0, "the explain text is there");
            string help = adml.Substring(i, adml.IndexOf("</string>", i, StringComparison.Ordinal) - i);
            T.Check(help.Contains("grace is 72 hours") && !help.Contains("grace is 8 hours"), "the explain text names 72 hours");
            T.Check(adml.Contains("refId=\"DeadlineGraceHours\" defaultValue=\"72\""), "the box starts at 72");
            T.Check(SmartRings.RegFile(Ring.Early).Contains("\"DeadlineGraceHours\"=dword:00000048"), "the ring file writes 72 (0x48)");
        }

        static string FindRoot()
        {
            string here = Path.GetDirectoryName(typeof(UnintendedRestartTests).Assembly.Location);
            string[] roots = { ".", "..", here, Path.Combine(here, "..") };
            foreach (string d in roots)
                if (File.Exists(Path.Combine(d, "policy" + Path.DirectorySeparatorChar + "PatchVice.admx"))) return d;
            return null;
        }

        // ---------- more restart switches ----------

        public static void TestHpCombinedFlagsLoseOnlyTheR()
        {
            string hp = "\"%DIR%\\HpFirmwareUpdRec64.exe\" ";
            T.Equal(hp + "-s", Fix(Vendor.HP, hp + "-sr"), "-sr");
            T.Equal(hp + "-b", Fix(Vendor.HP, hp + "-rb"), "-rb");
            T.Equal(hp + "-sb", Fix(Vendor.HP, hp + "-sbr"), "-sbr");
            T.Equal(hp + "-SB", Fix(Vendor.HP, hp + "-SBR"), "-SBR in capitals");
            T.Equal(hp + "-sb -f\"x.bin\"", Fix(Vendor.HP, hp + "-sbr -f\"x.bin\""), "other switches stay");
            T.Equal(hp, Fix(Vendor.HP, hp + "-r").TrimEnd() + " ", "-r alone");
            T.Equal(hp + "-s -b", Fix(Vendor.HP, hp + "-s -b"), "no r: nothing to change");
            T.Equal(hp + "-sb", Fix(Vendor.HP, hp + "-sb"), "a group without r stays");
            T.Equal(hp + "-s -pPrivate", Fix(Vendor.HP, hp + "-sr -pPrivate"), "a password that has an r is not touched");
            T.Equal("\"%DIR%\\HPBIOSUPDREC64.exe\" -s", Fix(Vendor.HP, "\"%DIR%\\HPBIOSUPDREC64.exe\" -rs"), "HPBIOSUPDREC -rs");
            // Not a flash tool: a group of letters is not read as flags.
            T.Equal("\"%DIR%\\Setup.exe\" -sr", Fix(Vendor.HP, "\"%DIR%\\Setup.exe\" -sr"), "another program keeps its own switches");
            List<string> changes = new List<string>();
            Fix2(hp + "-sbr", changes);
            T.Check(changes.Count == 1 && changes[0].Contains("-r"), "the change is told for the log");
        }

        static void Fix2(string cmd, List<string> changes)
        {
            VendorRestartRules.Neutralize(cmd, Vendor.HP, changes);
        }

        public static void TestDellGluedAndLongRestartSwitches()
        {
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /s/r"), "/s/r");
            T.Equal("%FILE% /s /l=\"%LOG%\"", Fix(Vendor.Dell, "%FILE% /s/r /l=\"%LOG%\""), "/s/r then another switch");
            T.Equal("%FILE% /s/l=\"%LOG%\"", Fix(Vendor.Dell, "%FILE% /s/r/l=\"%LOG%\""), "/s/r/l=");
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /s /r"), "/s /r");
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /r/s"), "/r/s");
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /s /reboot"), "/reboot");
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /s /forcerestart"), "/forcerestart");
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /s /forcereboot"), "/forcereboot");
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /s --reboot"), "--reboot");
            T.Equal("%FILE% /s", Fix(Vendor.Dell, "%FILE% /s -reboot"), "-reboot");
            T.Equal("%FILE% /s /l=\"C:\\r\\x.log\"", Fix(Vendor.Dell, "%FILE% /s /l=\"C:\\r\\x.log\""), "a folder named r is not a switch");
            T.Equal("%FILE% /s /l=\"C:\\logs/r\"", Fix(Vendor.Dell, "%FILE% /s /l=\"C:\\logs/r\""), "a path that ends in /r is not a switch");
            T.Equal("\"%DIR%\\x.exe\" /s", Fix(Vendor.Lenovo, "\"%DIR%\\x.exe\" /s --reboot"), "--reboot on Lenovo");
            T.Equal("\"%DIR%\\x.exe\" /s", Fix(Vendor.HP, "\"%DIR%\\x.exe\" /s --forcereboot"), "--forcereboot on HP");
            T.Equal("\"%DIR%\\x.exe\" /s /r", Fix(Vendor.Lenovo, "\"%DIR%\\x.exe\" /s /r"), "Lenovo /r stays");
        }

        // ---------- scripts that restart the PC ----------

        public static void TestScriptMayRestart()
        {
            T.Check(VendorRestartRules.ScriptMayRestart("@echo off\r\nshutdown /r /t 0\r\n"), "shutdown /r");
            T.Check(VendorRestartRules.ScriptMayRestart("%windir%\\system32\\shutdown.exe -r -t 5"), "shutdown.exe -r");
            T.Check(VendorRestartRules.ScriptMayRestart("shutdown /g /t 10"), "shutdown /g");
            T.Check(VendorRestartRules.ScriptMayRestart("SHUTDOWN /R"), "capitals");
            T.Check(VendorRestartRules.ScriptMayRestart("if %ERRORLEVEL%==3010 (shutdown /r /t 60)"), "inside an if");
            T.Check(!VendorRestartRules.ScriptMayRestart("shutdown /a"), "shutdown /a only stops one");
            T.Check(!VendorRestartRules.ScriptMayRestart("rem shutdown /r /t 0"), "a rem line");
            T.Check(!VendorRestartRules.ScriptMayRestart(":: shutdown /r"), "a :: line");
            T.Check(VendorRestartRules.ScriptMayRestart("\"%~dp0HpFirmwareUpdRec64.exe\" -s -r -b"), "HpFirmwareUpdRec -r");
            T.Check(VendorRestartRules.ScriptMayRestart("start /wait HPBIOSUPDREC64.exe /s /r"), "HPBIOSUPDREC /r");
            T.Check(VendorRestartRules.ScriptMayRestart("HpFirmwareUpdRec.exe -sbr"), "a flag group with r");
            T.Check(!VendorRestartRules.ScriptMayRestart("\"%~dp0HpFirmwareUpdRec64.exe\" -s -b"), "no r");
            T.Check(!VendorRestartRules.ScriptMayRestart("xcopy /r a b\r\nsetup.exe -r"), "-r on another program is not ours to judge");
            T.Check(!VendorRestartRules.ScriptMayRestart(""), "empty");
            T.Check(!VendorRestartRules.ScriptMayRestart(null), "null");
            T.Equal("C:\\x\\run.cmd", VendorRestartRules.ScriptOf("cmd.exe /c \"\"C:\\x\\run.cmd\" -s\""), "the script of a cmd /c command");
            T.Equal("C:\\x\\run.bat", VendorRestartRules.ScriptOf("cmd.exe /c C:\\x\\run.bat"), "unquoted");
            T.Equal(null, VendorRestartRules.ScriptOf("\"C:\\x\\setup.exe\" -s"), "an exe is not a script");
            T.Equal(null, VendorRestartRules.ScriptOf(null), "null");
        }

        sealed class ScriptRig : IDisposable
        {
            public string Dir = TestKit.TempDir();
            public FakeFetcher Fetcher = new FakeFetcher();
            public FakeRunner Runner = new FakeRunner();
            public FakeEnv Env = new FakeEnv();
            public Installer Installer;
            public InstallOptions Options = new InstallOptions();
            public string Script;

            public ScriptRig(string scriptText)
            {
                History h = new History(Path.Combine(Dir, "History.jsonl"));
                Installer = new Installer(new Downloader(Fetcher, Path.Combine(Dir, "dl")), Runner, Env, h);
                Options.LogFolder = Path.Combine(Dir, "logs");
                Options.BlockVendorRestarts = true;
                Script = Path.Combine(Dir, "install.cmd");
                File.WriteAllText(Script, scriptText);
            }

            public InstallOutcome Run(Vendor v)
            {
                UpdateFinding f = TestKit.Update(Fetcher, "W", UpdateKind.Driver, "x");
                f.Update.Vendor = v;
                f.Update.InstallCommand = "cmd.exe /c \"\"" + Script + "\" -s\"";
                return Installer.Run(new List<UpdateFinding> { f }, Options, null, CancellationToken.None)[0];
            }

            public void Dispose() { TestKit.Delete(Dir); }
        }

        public static void TestInstallerRefusesAScriptThatRestartsThePc()
        {
            using (ScriptRig r = new ScriptRig("@echo off\r\n\"%~dp0HpFirmwareUpdRec64.exe\" -s -r -b\r\n"))
            {
                InstallOutcome o = r.Run(Vendor.HP);
                T.Equal(InstallResult.Failed, o.Result, "refused as Failed");
                T.Equal("This package's script may restart the PC; install it in the restart window.", o.Message.Trim(), "in plain words");
                T.Equal(0, r.Runner.Calls.Count, "and not run");
            }
            using (ScriptRig r = new ScriptRig("@echo off\r\nsetup.exe /s\r\nshutdown /r /t 0\r\n"))
            {
                T.Equal(InstallResult.Failed, r.Run(Vendor.HP).Result, "shutdown /r");
                T.Equal(0, r.Runner.Calls.Count, "not run");
            }
            using (ScriptRig r = new ScriptRig("@echo off\r\nsetup.exe /s\r\nrem shutdown /r /t 0\r\n"))
            {
                T.Equal(InstallResult.Success, r.Run(Vendor.HP).Result, "a script with no restart runs");
                T.Equal(1, r.Runner.Calls.Count, "once");
            }
            using (ScriptRig r = new ScriptRig("shutdown /r /t 0"))
            {
                r.Options.BlockVendorRestarts = false;
                T.Equal(InstallResult.Success, r.Run(Vendor.HP).Result, "the check belongs to BlockVendorRestarts");
            }
        }

        public static void TestAScriptThatRestartsRunsInTheRestartWindowOrOnRestartNow()
        {
            using (ScriptRig r = new ScriptRig("shutdown /r /t 0"))
            {
                bool ok = true;
                int asked = 0;
                r.Options.ScriptRestartOk = delegate { asked++; return ok; };
                T.Equal(InstallResult.Success, r.Run(Vendor.HP).Result, "allowed: runs");
                T.Equal(1, asked, "asked once, right before");
                ok = false;
                T.Equal(InstallResult.Failed, r.Run(Vendor.HP).Result, "not allowed: refused");
                r.Options.ScriptRestartOk = delegate { throw new InvalidOperationException("WTS"); };
                T.Equal(InstallResult.Failed, r.Run(Vendor.HP).Result, "an error means no");
            }
        }

        // ---------- one place for the "other update tools" switch ----------

        public static void TestOnlyZeroTurnsTheOtherToolsWarningOff()
        {
            T.Check(SmartConflicts.WarningsOn(null), "no policy: on");
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { return null; }), "not set: on");
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { return 1; }), "1: on");
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { return "no"; }), "text: on");
            T.Check(SmartConflicts.WarningsOn(delegate (string n) { return 2; }), "2: on");
            T.Check(!SmartConflicts.WarningsOn(delegate (string n) { return 0; }), "0: off");
            T.Check(!SmartConflicts.WarningsOn(delegate (string n) { return "0"; }), "\"0\": off");
            T.Check(typeof(SmartSettingsReader).GetMethod("WarnUpdateSourceConflicts", BindingFlags.Public | BindingFlags.Static) == null, "the reader has no second copy of the switch");
        }
    }
}
