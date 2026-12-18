namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    // Lenovo's own detection program: the command rules, the checks before it runs, and the result.
    public static class LenovoExternalDetectionTests
    {
        const string PkgUrl = "https://download.lenovo.com/pccbbs/mobiles/n3pex03w_2_.xml";
        const string Dir = "/tmp/pvdetect/n3pex03w";
        static readonly string Exe = "/tmp/pvdetect/n3pex03w/n3pex03w_detect.exe";

        sealed class FakeFiles : IDetectionFiles
        {
            public int Downloads;
            public bool Throw;
            public string HashOf = new string('A', 64);
            public string Download(CatalogUpdate package, PackageFile file, CancellationToken cancel)
            {
                Downloads++;
                if (Throw) throw new IOException("no network");
                return "/tmp/pvdetect/n3pex03w/" + file.FileName;
            }
            public string Hash(string file, bool md5) { return HashOf; }
        }

        sealed class FakeSig : IDetectionSignature
        {
            public int Checks;
            public bool Valid = true;
            public string Subject = "CN=Lenovo, O=Lenovo, L=Morrisville, S=North Carolina, C=US";
            public DetectSignature Check(string file)
            {
                Checks++;
                DetectSignature s = new DetectSignature();
                s.Valid = Valid; s.Subject = Subject; s.Message = Valid ? "The signature is valid." : "The file is not signed.";
                return s;
            }
        }

        sealed class FakeRunner : IProcessRunner
        {
            public int Runs;
            public int Exit;
            public bool TimedOut, NotStarted;
            public string File, Args, WorkDir;
            public int TimeoutMs;
            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                Runs++;
                File = fileName; Args = arguments; WorkDir = workDir; TimeoutMs = timeoutMs;
                ProcessResult r = new ProcessResult();
                r.Started = !NotStarted; r.TimedOut = TimedOut; r.ExitCode = Exit;
                return r;
            }
        }

        static CatalogUpdate Package(string detectFile, string crc, string size)
        {
            string xml = "<Package id=\"n3pex03w\" name=\"x\" version=\"2.0\"><Title><Desc id=\"EN\">Lenovo Utility</Desc></Title><Version>2.0</Version>"
                + "<Files><Installer><File><Name>n3pex03w.exe</Name><CRC>" + new string('9', 64) + "</CRC><Size>5000000</Size></File></Installer>"
                + "<External><File><Name>" + detectFile + "</Name><CRC>" + crc + "</CRC><Size>" + size + "</Size></File></External></Files>"
                + "<Install rc=\"0\"><Cmdline>n3pex03w.exe /S</Cmdline></Install></Package>";
            return LenovoCatalog.ParsePackage(xml, PkgUrl, "Firmware", new List<string>());
        }

        static CatalogUpdate Ok() { return Package("n3pex03w_detect.exe", new string('A', 64), "40000"); }

        static LenovoExternalDetector Make(CatalogUpdate u, FakeFiles f, FakeSig s, FakeRunner r, LenovoDetectionCache c, string boot)
        {
            return new LenovoExternalDetector(u, boot, f, s, r, c, CancellationToken.None);
        }

        static List<int> Zero() { return new List<int>(new int[] { 0 }); }
        const string Cmd = "%PACKAGEPATH%\\n3pex03w_detect.exe";

        public static void TestCommandParsing()
        {
            DetectCommand c = LenovoDetectCommand.Parse(Cmd);
            T.Check(c.Refusal == null && c.FileName == "n3pex03w_detect.exe" && c.Args.Count == 0, "plain command: " + c.Refusal);
            c = LenovoDetectCommand.Parse("%PACKAGEPATH%\\detect.exe /check -v=2 \"a b\"");
            T.Check(c.Refusal == null && c.Args.Count == 3 && c.Args[2] == "a b", "arguments split by the Windows rules");
            c = LenovoDetectCommand.Parse("\"%PACKAGEPATH%\\my detect.exe\" /q");
            T.Check(c.Refusal == null && c.FileName == "my detect.exe", "quoted program name: " + c.Refusal);
            c = LenovoDetectCommand.Parse("detect.exe");
            T.Check(c.Refusal == null && c.FileName == "detect.exe", "a bare name is the package folder");
            c = LenovoDetectCommand.Parse("%packagepath%/detect.exe");
            T.Check(c.Refusal == null, "forward slash and case");
            c = LenovoDetectCommand.Parse("%PACKAGEPATH%\\detect.exe /log:%PACKAGEPATH%\\d.log");
            T.Check(c.Refusal == null, "the package folder may be in an argument: " + c.Refusal);

            string[] bad =
            {
                "", "   ", "%PACKAGEPATH%\\detect.exe | del x", "%PACKAGEPATH%\\detect.exe & calc", "%PACKAGEPATH%\\detect.exe > out.txt",
                "%PACKAGEPATH%\\detect.exe < in.txt", "%PACKAGEPATH%\\detect.exe ^&", "cmd.exe /c detect.exe", "%PACKAGEPATH%\\detect.bat",
                "%PACKAGEPATH%\\sub\\detect.exe", "%PACKAGEPATH%\\..\\detect.exe", "C:\\Windows\\System32\\calc.exe", "..\\detect.exe",
                "%PACKAGEPATH%\\detect.exe %TEMP%\\x", "%PACKAGEPATH%\\detect.exe ;calc", "%PACKAGEPATH%\\detect.exe $(x)", "%PACKAGEPATH%\\detect.exe \"unclosed",
                "%PACKAGEPATH%\\detect.exe ..\\x", "%PACKAGEPATH%\\detect.exe `x`", "%PACKAGEPATH%\\detect.exe\nx", "%PACKAGEPATH%detect.exe", "\\\\server\\share\\detect.exe",
                "%PACKAGEPATH%\\detect.exe.txt", "%PACKAGEPATH%\\detect.exe \"a\" \"b\" > nul"
            };
            foreach (string b in bad)
                T.Check(LenovoDetectCommand.Parse(b).Refusal != null, "refused: " + b.Replace("\n", "\\n"));
        }

        public static void TestSplitAndQuote()
        {
            List<string> t;
            T.Check(LenovoDetectCommand.Split("a \"b c\" d\\e \"f\\\\\" g\\\"h", out t), "split ok");
            T.Equal(5, t.Count, "five tokens");
            T.Equal("b c", t[1], "quoted");
            T.Equal("d\\e", t[2], "backslash alone is literal");
            T.Equal("f\\", t[3], "two backslashes before a quote");
            T.Equal("g\"h", t[4], "backslash quote");
            T.Equal("/a \"C:\\x y\" /b", LenovoDetectCommand.BuildArguments(new List<string>(new string[] { "/a", "%PACKAGEPATH%", "/b" }), "C:\\x y\\"), "folder with a space is quoted");
            T.Equal("/log:C:\\p\\d.log", LenovoDetectCommand.BuildArguments(new List<string>(new string[] { "/log:%PACKAGEPATH%\\d.log" }), "C:\\p"), "folder in an argument");
        }

        public static void TestHappyPathInstalledAndNot()
        {
            FakeFiles f = new FakeFiles(); FakeSig s = new FakeSig(); FakeRunner r = new FakeRunner();
            RuleResult x = Make(Ok(), f, s, r, null, "b1").Detect(Cmd, Zero());
            T.Equal(RuleValue.True, x.Value, "exit 0 is installed: " + x.Explanation);
            T.Equal(Exe, r.File, "the program of the package ran");
            T.Equal(Dir, r.WorkDir, "in its own folder");
            T.Equal(60000, r.TimeoutMs, "with a 60 second limit");
            T.Equal("", r.Args, "no arguments");
            r.Exit = 1;
            x = Make(Ok(), f, s, r, null, "b1").Detect(Cmd, Zero());
            T.Equal(RuleValue.False, x.Value, "exit 1 is not installed");
            r.Exit = 3010;
            x = Make(Ok(), f, s, r, null, "b1").Detect(Cmd, new List<int>(new int[] { 0, 3010 }));
            T.Equal(RuleValue.True, x.Value, "any listed return code is installed");
            x = Make(Ok(), f, s, r, null, "b1").Detect(Cmd, null);
            T.Equal(RuleValue.False, x.Value, "no ReturnCode means 0");
        }

        public static void TestArgumentsAreBuilt()
        {
            FakeFiles f = new FakeFiles(); FakeSig s = new FakeSig(); FakeRunner r = new FakeRunner();
            RuleResult x = Make(Ok(), f, s, r, null, "b").Detect(Cmd + " /check \"%PACKAGEPATH%\\a.log\"", Zero());
            T.Equal(RuleValue.True, x.Value, "runs: " + x.Explanation);
            T.Equal("/check " + Dir + "\\a.log", r.Args, "package folder is the folder of the program");
        }

        static void Refused(RuleResult x, string part, string what)
        {
            T.Check(x.Value == RuleValue.Unsupported && x.Explanation.StartsWith("Lenovo's detection program could not be checked: ", StringComparison.Ordinal) && x.Explanation.Contains(part),
                what + ": " + x.Value + " " + x.Explanation);
        }

        public static void TestRefusals()
        {
            FakeFiles f = new FakeFiles(); FakeSig s = new FakeSig(); FakeRunner r = new FakeRunner();
            Refused(Make(Ok(), f, s, r, null, "b").Detect("%PACKAGEPATH%\\other.exe", Zero()), "not one of the files", "a file the package does not list");
            Refused(Make(Ok(), f, s, r, null, "b").Detect("%PACKAGEPATH%\\n3pex03w.exe", Zero()), "not one of the files", "the installer itself is not run as detection");
            Refused(Make(Ok(), f, s, r, null, "b").Detect(Cmd + " | calc", Zero()), "not allowed", "pipe");
            Refused(Make(Package("n3pex03w_detect.exe", new string('A', 64), "0"), f, s, r, null, "b").Detect(Cmd, Zero()), "no size", "no size");
            Refused(Make(Package("n3pex03w_detect.exe", "not a hash", "40000"), f, s, r, null, "b").Detect(Cmd, Zero()), "no checksum", "no checksum");
            CatalogUpdate other = Ok();
            other.Files[0].Url = "https://download.lenovo.com/pccbbs/other/n3pex03w_detect.exe";
            Refused(Make(other, f, s, r, null, "b").Detect(Cmd, Zero()), "folder of the package", "another folder");
            other = Ok();
            other.Files[0].Url = "https://example.com/pccbbs/mobiles/n3pex03w_detect.exe";
            Refused(Make(other, f, s, r, null, "b").Detect(Cmd, Zero()), "folder of the package", "another host");
            other = Ok();
            other.Files[0].Url = "http://download.lenovo.com/pccbbs/mobiles/n3pex03w_detect.exe";
            Refused(Make(other, f, s, r, null, "b").Detect(Cmd, Zero()), "folder of the package", "not https");
            T.Equal(0, r.Runs, "nothing ran");
            T.Equal(0, f.Downloads, "nothing was downloaded");
        }

        public static void TestHashSignatureSigner()
        {
            FakeFiles f = new FakeFiles(); FakeSig s = new FakeSig(); FakeRunner r = new FakeRunner();
            f.HashOf = new string('B', 64);
            Refused(Make(Ok(), f, s, r, null, "b").Detect(Cmd, Zero()), "checksum", "wrong hash");
            T.Equal(0, s.Checks, "the signature is not even looked at");
            f.HashOf = new string('a', 64);
            T.Equal(RuleValue.True, Make(Ok(), f, s, r, null, "b").Detect(Cmd, Zero()).Value, "hash compared without case");
            f.HashOf = new string('A', 64);
            s.Valid = false;
            Refused(Make(Ok(), f, s, r, null, "b2").Detect(Cmd, Zero()), "not signed correctly", "bad signature");
            s.Valid = true;
            s.Subject = "CN=Evil Corp, O=Evil Corp, C=US";
            Refused(Make(Ok(), f, s, r, null, "b3").Detect(Cmd, Zero()), "not signed by Lenovo", "another signer");
            s.Subject = "CN=Notlenovo Software, O=Notlenovo Software, C=US";
            Refused(Make(Ok(), f, s, r, null, "b4").Detect(Cmd, Zero()), "not signed by Lenovo", "a name that only contains Lenovo in a word");
            s.Subject = "CN=Some Name, O=\"Lenovo (Beijing) Limited\", C=CN";
            T.Equal(RuleValue.True, Make(Ok(), f, s, r, null, "b5").Detect(Cmd, Zero()).Value, "Lenovo in O");
            s.Subject = "CN=LENOVO Group, O=Other Holding, C=CN";
            T.Equal(RuleValue.True, Make(Ok(), f, s, r, null, "b6").Detect(Cmd, Zero()).Value, "Lenovo in CN, any case");
            T.Check(LenovoExternalDetector.SignedByLenovo("CN=Lenovo, O=Lenovo, C=US") && !LenovoExternalDetector.SignedByLenovo(null) && !LenovoExternalDetector.SignedByLenovo("CN=Dell Inc."), "SignedByLenovo");
            T.Check(!LenovoExternalDetector.SignedByLenovo("CN=Not Lenovo Ltd, O=Not Lenovo Ltd, C=US"), "a name that only has Lenovo as a later word is not Lenovo");
            T.Check(!LenovoExternalDetector.SignedByLenovo("CN=Tools for Lenovo PCs, O=Some Vendor, C=US"), "Lenovo inside a name is not Lenovo");
        }

        sealed class HeldFiles : IDetectionFiles, IDetectionHold
        {
            public bool CanHold = true;
            public int Holds, Released;
            public bool HeldWhileRun;
            public string Download(CatalogUpdate package, PackageFile file, CancellationToken cancel) { return "/tmp/pvdetect/n3pex03w/" + file.FileName; }
            public string Hash(string file, bool md5) { return new string('A', 64); }
            public IDisposable Hold(string file)
            {
                if (!CanHold) return null;
                Holds++;
                return new Release(this);
            }
            sealed class Release : IDisposable
            {
                readonly HeldFiles o;
                public Release(HeldFiles o) { this.o = o; }
                public void Dispose() { o.Released++; }
            }
        }

        sealed class CheckHeldRunner : IProcessRunner
        {
            public HeldFiles Files;
            public int Runs;
            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                Runs++;
                Files.HeldWhileRun = Files.Holds > Files.Released;
                ProcessResult r = new ProcessResult();
                r.Started = true; r.ExitCode = 0;
                return r;
            }
        }

        public static void TestFileHeldFromChecksumUntilEnd()
        {
            HeldFiles f = new HeldFiles(); FakeSig s = new FakeSig(); CheckHeldRunner r = new CheckHeldRunner(); r.Files = f;
            RuleResult x = new LenovoExternalDetector(Ok(), "h1", f, s, r, null, CancellationToken.None).Detect(Cmd, Zero());
            T.Equal(RuleValue.True, x.Value, "held: runs");
            T.Check(f.HeldWhileRun, "the file is held while the program runs");
            T.Equal(1, f.Released, "released after the run");
            f.CanHold = false;
            x = new LenovoExternalDetector(Ok(), "h2", f, s, r, null, CancellationToken.None).Detect(Cmd, Zero());
            Refused(x, "could not be held", "a file that cannot be held is not run");
            T.Equal(1, r.Runs, "not run when it cannot be held");
        }

        public static void TestDownloadFailureTimeoutNotStarted()
        {
            FakeFiles f = new FakeFiles(); FakeSig s = new FakeSig(); FakeRunner r = new FakeRunner();
            f.Throw = true;
            Refused(Make(Ok(), f, s, r, null, "b").Detect(Cmd, Zero()), "could not be downloaded", "download fails");
            f.Throw = false;
            r.TimedOut = true;
            RuleResult x = Make(Ok(), f, s, r, null, "b2").Detect(Cmd, Zero());
            Refused(x, "60 seconds", "timeout");
            r.TimedOut = false; r.NotStarted = true;
            Refused(Make(Ok(), f, s, r, null, "b3").Detect(Cmd, Zero()), "did not start", "no start");
        }

        public static void TestCache()
        {
            FakeFiles f = new FakeFiles(); FakeSig s = new FakeSig(); FakeRunner r = new FakeRunner();
            LenovoDetectionCache c = new LenovoDetectionCache();
            Make(Ok(), f, s, r, c, "boot1").Detect(Cmd, Zero());
            Make(Ok(), f, s, r, c, "boot1").Detect(Cmd, Zero());
            T.Equal(1, r.Runs, "same package, version and boot: one run");
            Make(Ok(), f, s, r, c, "boot2").Detect(Cmd, Zero());
            T.Equal(2, r.Runs, "another boot session: runs again");
            CatalogUpdate v = Ok(); v.Version = "3.0";
            Make(v, f, s, r, c, "boot1").Detect(Cmd, Zero());
            T.Equal(3, r.Runs, "another version: runs again");
            s.Valid = false;
            Make(Ok(), f, s, r, c, "boot9").Detect(Cmd, Zero());
            int checks = s.Checks;
            Make(Ok(), f, s, r, c, "boot9").Detect(Cmd, Zero());
            T.Equal(checks, s.Checks, "a failure is cached too in one scan");
            c.Clear();
            T.Equal(0, c.Count, "cleared");
        }

        public static void TestBlockedAndPolicy()
        {
            FakeFiles f = new FakeFiles(); FakeSig s = new FakeSig(); FakeRunner r = new FakeRunner();
            LenovoExternalDetector d = Make(Ok(), f, s, r, null, "b");
            d.Blocked = "Lenovo's detection program was not run: the RunVendorDetection policy turns this off.";
            RuleResult x = d.Detect(Cmd, Zero());
            T.Check(x.Value == RuleValue.Unsupported && x.Explanation.Contains("RunVendorDetection"), "blocked: " + x.Explanation);
            T.Equal(0, f.Downloads + r.Runs, "nothing downloaded or run");

            Func<string, object> saved = Policy.Source;
            try
            {
                Policy.Source = delegate (string n) { return null; };
                T.Check(Policy.RunVendorDetection, "policy: on by default");
                Policy.Source = delegate (string n) { return n == "RunVendorDetection" ? (object)0 : null; };
                T.Check(!Policy.RunVendorDetection, "policy: 0 is never");
                Policy.Source = delegate (string n) { return n == "RunVendorDetection" ? (object)1 : null; };
                T.Check(Policy.RunVendorDetection, "policy: 1 is on");
            }
            finally { Policy.Source = saved; }
        }

        public static void TestOutsideAScanNothingRuns()
        {
            Func<CatalogUpdate, DeviceInfo, IExternalDetector> savedF = LenovoExternalDetection.Factory;
            try
            {
                LenovoExternalDetection.Factory = null;
                T.Check(!LenovoExternalDetection.InScan, "not in a scan");
                using (LenovoExternalDetection.BeginScan())
                {
                    T.Check(LenovoExternalDetection.InScan, "inside a scan");
                    using (LenovoExternalDetection.BeginScan()) { }
                    T.Check(LenovoExternalDetection.InScan, "nested scan ended, outer goes on");
                }
                T.Check(!LenovoExternalDetection.InScan, "scan over");
            }
            finally { LenovoExternalDetection.Factory = savedF; }
        }

        public static void TestReturnCodesFromXml()
        {
            System.Xml.XmlDocument d = new System.Xml.XmlDocument();
            d.LoadXml("<_ExternalDetection><Command>x.exe</Command><ReturnCode>0</ReturnCode><ReturnCode>3010, 1</ReturnCode></_ExternalDetection>");
            List<int> l = LenovoExternalDetection.ReturnCodes(d.DocumentElement);
            T.Check(l != null && l.Count == 3 && l.Contains(3010), "several return codes");
            d.LoadXml("<_ExternalDetection rc=\"0\">x.exe</_ExternalDetection>");
            l = LenovoExternalDetection.ReturnCodes(d.DocumentElement);
            T.Check(l != null && l.Count == 1 && l[0] == 0, "rc attribute");
            d.LoadXml("<_ExternalDetection><ReturnCode>abc</ReturnCode></_ExternalDetection>");
            T.Check(LenovoExternalDetection.ReturnCodes(d.DocumentElement) == null, "not a number");
        }

        // Through the Lenovo catalog (the real fixture shape): the detection result decides the state.
        static UpdateFinding Scan(IExternalDetector det, string detectXml)
        {
            string xml = File.ReadAllText(FixturePath());
            if (detectXml != null) xml = System.Text.RegularExpressions.Regex.Replace(xml, "<DetectInstall>.*</DetectInstall>", detectXml, System.Text.RegularExpressions.RegexOptions.Singleline);
            CatalogUpdate u = LenovoCatalog.ParsePackage(xml, PkgUrl, "Firmware", new List<string>());
            CatalogResult r = new CatalogResult();
            r.Updates.Add(u);
            DeviceInfo dev = new DeviceInfo();
            dev.Vendor = Vendor.Lenovo; dev.SystemId = "21KS"; dev.OsBuild = 26200; dev.IsWindows11 = true;
            Func<CatalogUpdate, DeviceInfo, IExternalDetector> saved = LenovoExternalDetection.Factory;
            try
            {
                LenovoExternalDetection.Factory = delegate (CatalogUpdate p, DeviceInfo d) { return det; };
                List<UpdateFinding> l = new LenovoCatalog().Evaluate(dev, r, new NullProbe());
                return l[0];
            }
            finally { LenovoExternalDetection.Factory = saved; }
        }

        static string FixturePath()
        {
            string[] tries = { "tests/fixtures/lenovo/n3pex03w_2_.xml", "../tests/fixtures/lenovo/n3pex03w_2_.xml", "fixtures/lenovo/n3pex03w_2_.xml" };
            foreach (string t in tries) if (File.Exists(t)) return t;
            throw new FileNotFoundException("fixture");
        }

        sealed class NullProbe : IDeviceProbe
        {
            public bool FileExists(string path) { return false; }
            public string FileVersion(string path) { return null; }
            public string RegistryValue(string key, string name, bool view64) { return null; }
            public bool RegistryKeyExists(string key, bool view64) { return false; }
        }

        sealed class FixedDetector : IExternalDetector
        {
            public RuleResult Answer;
            public string Seen;
            public RuleResult Detect(string command, List<int> returnCodes) { Seen = command; return Answer; }
        }

        public static void TestCatalogUsesTheDetector()
        {
            FixedDetector d = new FixedDetector();
            d.Answer = new RuleResult(RuleValue.True, "Lenovo's detection program says it is installed (it ended with 0).");
            UpdateFinding f = Scan(d, null);
            T.Equal(UpdateState.UpToDate, f.State, "installed: " + f.Reason);
            T.Check(d.Seen != null && d.Seen.Contains("n3pex03w_detect.exe"), "the command of the XML reached the detector: " + d.Seen);
            d.Answer = new RuleResult(RuleValue.False, "Lenovo's detection program says it is not installed (it ended with 1).");
            f = Scan(d, null);
            T.Equal(UpdateState.Available, f.State, "not installed: " + f.Reason);
            T.Check(!f.Selected || f.Update.Severity != Severity.Optional, "selection follows the usual rules");
            d.Answer = LenovoExternalDetector.Fail("not signed by Lenovo");
            f = Scan(d, null);
            T.Equal(UpdateState.Unknown, f.State, "could not be checked: Not sure");
            T.Check(f.Reason.Contains("Lenovo's detection program could not be checked: not signed by Lenovo"), "plain reason: " + f.Reason);
            T.Check(!f.Selected, "not selected");
        }
    }
}
