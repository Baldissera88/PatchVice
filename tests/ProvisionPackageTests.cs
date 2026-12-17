namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;

    public static class ProvisionPackageTests
    {
        static void CheckScript(string name, string text)
        {
            bool ascii = true;
            foreach (char c in text) if (c > '~' || (c < ' ' && c != '\r' && c != '\n' && c != '\t')) ascii = false;
            T.Check(ascii, name + " is plain ASCII");
            T.Check(text.IndexOf("\n", StringComparison.Ordinal) >= 0 && text.Replace("\r\n", "").IndexOf('\n') < 0 && text.Replace("\r\n", "").IndexOf('\r') < 0, name + " has CRLF line ends only");
            T.Check(text.EndsWith("\r\n", StringComparison.Ordinal), name + " ends with a line end");
            T.Equal(Count(text, '{'), Count(text, '}'), name + " braces balanced");
            T.Equal(Count(text, '('), Count(text, ')'), name + " parentheses balanced");
            int singles = 0;
            foreach (string line in text.Split('\n'))
            {
                string t = line.TrimStart();
                if (t.StartsWith("#", StringComparison.Ordinal)) continue;
                singles += Count(line, '\'');
            }
            T.Check(singles % 2 == 0, name + " single quotes balanced");
        }

        static int Count(string s, char c)
        {
            int n = 0;
            foreach (char x in s) if (x == c) n++;
            return n;
        }

        static ProvisionPackageRequest Req(string dir)
        {
            string exe = Path.Combine(dir, "PatchVice.exe");
            File.WriteAllText(exe, "MZ");
            ProvisionPackageRequest r = new ProvisionPackageRequest();
            r.ExePath = exe;
            r.OutputFolder = Path.Combine(dir, "pkg");
            r.Kinds = new List<UpdateKind> { UpdateKind.Bios, UpdateKind.Driver, UpdateKind.Firmware };
            r.TimeoutMinutes = 40;
            r.MaxSizeMb = 800;
            return r;
        }

        public static void TestArgumentsText()
        {
            ProvisionPackageRequest r = new ProvisionPackageRequest();
            T.Equal("/provision /timeout 30 /maxsize 1024", ProvisionPackageBuilder.Arguments(r), "defaults");
            r.Kinds = new List<UpdateKind> { UpdateKind.Driver, UpdateKind.Software };
            r.NoBios = true;
            r.TimeoutMinutes = 45;
            r.MaxSizeMb = 500;
            T.Equal("/provision /kind driver,software /nobios /timeout 45 /maxsize 500", ProvisionPackageBuilder.Arguments(r), "chosen");
            r.TimeoutMinutes = 9999;
            T.Check(ProvisionPackageBuilder.Arguments(r).Contains("/timeout 30"), "out of range falls back");
        }

        public static void TestScriptsShape()
        {
            string args = "/provision /kind bios,driver /timeout 40 /maxsize 800";
            string install = ProvisionPackageBuilder.InstallScript(args);
            string detect = ProvisionPackageBuilder.DetectScript();
            CheckScript("install script", install);
            CheckScript("detect script", detect);
            T.Check(install.Contains("PROCESSOR_ARCHITEW6432") && install.Contains("sysnative"), "64-bit relaunch");
            T.Check(install.Contains("$PSCommandPath"), "relaunches itself");
            T.Check(install.Contains("/provision /kind bios,driver /timeout 40 /maxsize 800 /log"), "arguments and log");
            T.Check(install.Contains("PatchVice-Provision.log") && install.Contains("IntuneManagementExtension"), "log location");
            T.Check(install.Contains("0 { exit 0 }") && install.Contains("3010 { exit 3010 }") && install.Contains("default { exit 1 }"), "exit mapping");
            T.Check(install.Contains("-Wait -PassThru"), "waits and reads the exit code");
            T.Check(detect.Contains("HKLM:\\SOFTWARE\\PatchVice\\Provision") && detect.Contains("LastRun"), "detection key");
            T.Check(detect.Contains("'Done', 'RestartNeeded', 'Partial'") && !detect.Contains("'Failed'"), "detection results");
            T.Check(install.IndexOf("Cl"+"aude", StringComparison.Ordinal) < 0 && detect.IndexOf("Cl"+"aude", StringComparison.Ordinal) < 0, "no assistant names");
        }

        public static void TestTaskSequenceText()
        {
            string ts = ProvisionPackageBuilder.TaskSequenceText("/provision /timeout 30");
            T.Check(ts.Contains("Run Command Line") && ts.Contains("PatchVice.exe /provision /timeout 30"), "command line");
            T.Check(ts.Contains("0 3010"), "success codes");
            T.Check(ts.Contains("Restart Computer") && ts.Contains("SMSTSRebootRequested"), "restart step");
            T.Check(ts.Contains("Windows PE"), "not in PE");
            T.Check(ts.IndexOf('\n') >= 0 && ts.Replace("\r\n", "").IndexOf('\n') < 0, "CRLF");
        }

        public static void TestBuildFolderAndApp()
        {
            string dir = TestKit.TempDir();
            try
            {
                ProvisionPackageRequest r = Req(dir);
                ProvisionPackageResult b = ProvisionPackageBuilder.Build(r);
                T.Check(File.Exists(Path.Combine(r.OutputFolder, "PatchVice.exe")), "exe copied");
                T.Check(File.Exists(Path.Combine(r.OutputFolder, ProvisionPackageBuilder.InstallName)), "install script");
                T.Check(File.Exists(Path.Combine(r.OutputFolder, ProvisionPackageBuilder.DetectName)), "detect script");
                T.Check(File.Exists(Path.Combine(r.OutputFolder, ProvisionPackageBuilder.ReadmeName)), "readme");
                CheckScript("written install script", File.ReadAllText(Path.Combine(r.OutputFolder, ProvisionPackageBuilder.InstallName)));
                CheckScript("written detect script", File.ReadAllText(Path.Combine(r.OutputFolder, ProvisionPackageBuilder.DetectName)));
                string readme = File.ReadAllText(Path.Combine(r.OutputFolder, ProvisionPackageBuilder.ReadmeName));
                T.Check(readme.Contains("Blocking apps") && readme.Contains("DEVICE group"), "readme says blocking app and device assignment");
                byte[] head = File.ReadAllBytes(Path.Combine(r.OutputFolder, ProvisionPackageBuilder.InstallName));
                T.Check(!(head.Length >= 3 && head[0] == 0xEF && head[1] == 0xBB), "no BOM");
                T.Equal(70, b.MaxRunMinutes, "run time is the budget plus 30");
                T.Check(b.Warnings.Count == 1, "BIOS warning");
                AppPackage app = ProvisionPackageBuilder.ToApp(b, "x.intunewin");
                T.Equal("x64", app.Architectures, "64-bit");
                T.Equal(InstallContext.System, app.Context, "system context");
                T.Equal(RestartBehavior.BasedOnReturnCode, app.Restart, "restart by return code");
                T.Equal(3, app.ReturnCodes.Count, "three return codes");
                bool soft = false, ok = false, bad = false, hard = false;
                foreach (ReturnCode c in app.ReturnCodes)
                {
                    if (c.Code == 0 && c.Kind == ReturnCodeKind.Success) ok = true;
                    if (c.Code == 3010 && c.Kind == ReturnCodeKind.SoftReboot) soft = true;
                    if (c.Code == 1 && c.Kind == ReturnCodeKind.Failed) bad = true;
                    if (c.Kind == ReturnCodeKind.HardReboot) hard = true;
                }
                T.Check(ok && soft && bad && !hard, "0 success, 3010 soft, 1 failed, no hard reboot");
                T.Equal(1, app.Detection.Count, "one detection rule");
                T.Equal(RuleKind.Script, app.Detection[0].Kind, "script detection");
                T.Check(!app.Detection[0].RunAs32Bit, "64-bit detection");
                T.Equal(ProvisionPackageBuilder.InstallName, app.SetupFile, "setup file");
                T.Check(app.InstallCommand.EndsWith(ProvisionPackageBuilder.InstallName, StringComparison.Ordinal), "install command");
                T.Check(!app.AllowAvailableUninstall, "no uninstall from the portal");
                bool threw = false;
                try { ProvisionPackageBuilder.Build(r); }
                catch (ArgumentException) { threw = true; }
                T.Check(threw, "a second build into the same folder is refused");
            }
            finally { TestKit.Delete(dir); }
        }

        public static void TestBuildRefusals()
        {
            string dir = TestKit.TempDir();
            try
            {
                ProvisionPackageRequest r = Req(dir);
                r.ExePath = Path.Combine(dir, "none.exe");
                bool threw = false;
                try { ProvisionPackageBuilder.Build(r); }
                catch (FileNotFoundException) { threw = true; }
                T.Check(threw, "missing exe");
                r = Req(dir);
                r.NoBios = true;
                r.Kinds = new List<UpdateKind> { UpdateKind.Driver };
                ProvisionPackageResult b = ProvisionPackageBuilder.Build(r);
                T.Equal(0, b.Warnings.Count, "no BIOS, no warning");
            }
            finally { TestKit.Delete(dir); }
        }
    }
}
