namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // Shared by the compare and switch tests: fixtures and fakes.
    public static class VendorFx
    {
        public static string Fixture(string name)
        {
            string here = Path.GetDirectoryName(typeof(VendorFx).Assembly.Location);
            string[] roots = { ".", "..", here, Path.Combine(here, "..") };
            foreach (string r in roots)
            {
                string p = Path.Combine(Path.Combine(Path.Combine(Path.Combine(r, "tests"), "fixtures"), "compare"), name);
                if (File.Exists(p)) return File.ReadAllText(p, Encoding.UTF8);
            }
            throw new FileNotFoundException("fixture " + name);
        }

        public sealed class FakeFiles : IVendorFiles
        {
            public Dictionary<string, string> Text = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Deleted = new List<string>();
            public string Work = @"C:\ProgramData\PatchVice\Compare\abc";
            public bool NoWork;
            public bool FileExists(string path) { return Text.ContainsKey(path); }
            public bool DirExists(string path) { return false; }
            public string ReadText(string path, int maxBytes) { string t; return Text.TryGetValue(path, out t) && t.Length <= maxBytes ? t : null; }
            public List<string> Files(string folder, string pattern, int max)
            {
                List<string> l = new List<string>();
                string prefix = folder.TrimEnd('\\') + "\\";
                string ext = pattern.StartsWith("*.", StringComparison.Ordinal) ? pattern.Substring(1) : null;
                foreach (string k in Text.Keys)
                {
                    if (!k.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)) continue;
                    string file = k.Substring(prefix.Length);
                    bool ok = pattern == "*.*" || (ext != null && file.EndsWith(ext, StringComparison.OrdinalIgnoreCase) && !pattern.Substring(1, 1).Equals("x"))
                        || string.Equals(file, pattern, StringComparison.OrdinalIgnoreCase)
                        || (pattern.StartsWith("*", StringComparison.Ordinal) && pattern.EndsWith(".xml", StringComparison.Ordinal) && pattern.Length > 5 && file.IndexOf(pattern.Substring(1, pattern.Length - 5), StringComparison.OrdinalIgnoreCase) >= 0);
                    if (ok && l.Count < max) l.Add(k);
                }
                return l;
            }
            public string FileVersion(string path) { return FileExists(path) ? "5.4.0.1" : null; }
            public string MakeWorkFolder(bool admin) { return NoWork ? null : Work; }
            public void DeleteFolder(string path) { Deleted.Add(path); }
        }

        public sealed class FakeRunner : IProcessRunner
        {
            public List<string> Calls = new List<string>();
            public int Exit;
            public bool TimedOut, NotStarted;
            public string Output = "";
            public Action<string> OnRun;
            public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
            {
                Calls.Add(fileName + " " + arguments);
                ProcessResult r = new ProcessResult();
                if (NotStarted) { r.Error = "no such file"; return r; }
                r.Started = true;
                r.ExitCode = Exit;
                r.TimedOut = TimedOut;
                r.Output = Output;
                if (OnRun != null) OnRun(arguments);
                return r;
            }
        }

        public static VendorEnv Env(bool admin)
        {
            VendorEnv e = new VendorEnv();
            e.Admin = admin;
            return e;
        }
    }

    public static class VendorCompareParserTests
    {
        public static void TestDellElements()
        {
            string err;
            List<VendorItem> l = VendorReports.ParseDell(VendorFx.Fixture("dell-DCUApplicableUpdates.xml"), out err);
            T.Check(err == null, "dell: no error");
            T.Equal(6, l.Count, "dell: six updates");
            T.Equal("RYKP3", l[0].Id, "dell: release id");
            T.Equal("Dell Latitude 7440 System BIOS", l[0].Title, "dell: name");
            T.Equal("1.12.0", l[0].Version, "dell: version");
            T.Equal(UpdateKind.Bios, l[0].Kind, "dell: BIOS kind");
            T.Equal(new DateTime(2026, 2, 18), l[0].Date, "dell: date");
            T.Equal("Urgent", l[1].Urgency, "dell: urgency");
            T.Equal(UpdateKind.Driver, l[1].Kind, "dell: network is a driver");
            T.Equal(UpdateKind.Dock, l[3].Kind, "dell: dock firmware is a dock");
            T.Equal(UpdateKind.Software, l[4].Kind, "dell: application is software");
        }

        public static void TestDellAttributes()
        {
            string err;
            List<VendorItem> l = VendorReports.ParseDell(VendorFx.Fixture("dell-attributes.xml"), out err);
            T.Equal(3, l.Count, "dell attrs: the empty update is dropped");
            T.Equal("1.12.0", l[0].Version, "dell attrs: version cut at the comma");
            T.Equal(new DateTime(2026, 2, 18), l[0].Date, "dell attrs: US date");
            T.Check(l[2].Id == null && l[2].Title == "No id here", "dell attrs: an update with only a name stays");
        }

        public static void TestDellBad()
        {
            string err;
            T.Equal(0, VendorReports.ParseDell("not xml at all", out err).Count, "dell bad: nothing");
            T.Check(err != null, "dell bad: says so");
            string xxe = "<?xml version=\"1.0\"?><!DOCTYPE x [<!ENTITY a SYSTEM \"file:///etc/passwd\">]><updates><update><name>&a;</name></update></updates>";
            T.Equal(0, VendorReports.ParseDell(xxe, out err).Count, "dell bad: a DTD is refused");
            T.Equal(0, VendorReports.ParseDell("<updates/>", out err).Count, "dell bad: no updates");
            T.Check(err != null, "dell bad: empty report says so");
            T.Equal(0, VendorReports.ParseDell(new string('x', VendorReports.MaxChars + 1), out err).Count, "dell bad: too big");
        }

        public static void TestDellCaps()
        {
            StringBuilder sb = new StringBuilder("<updates>");
            for (int i = 0; i < VendorReports.MaxItems + 50; i++) sb.Append("<update><release>R" + i + "</release><name>Item " + i + "</name></update>");
            sb.Append("</updates>");
            string err;
            T.Equal(VendorReports.MaxItems, VendorReports.ParseDell(sb.ToString(), out err).Count, "dell caps: at most MaxItems");
            string longName = "<updates><update><release>A</release><name>" + new string('n', 5000) + "</name></update></updates>";
            List<VendorItem> l = VendorReports.ParseDell(longName, out err);
            T.Check(l.Count == 1 && l[0].Title.Length <= VendorReports.MaxText, "dell caps: a long name is cut");
        }

        public static void TestHpiaJson()
        {
            string err;
            List<VendorItem> l = VendorReports.ParseHpia(VendorFx.Fixture("hpia-report.json"), out err);
            T.Check(err == null, "hpia: no error");
            T.Equal(4, l.Count, "hpia: four recommendations (the 'no recommendation' one is left out)");
            T.Equal("sp153612", l[0].Id, "hpia: softpaq id");
            T.Equal(UpdateKind.Bios, l[0].Kind, "hpia: BIOS");
            T.Equal("01.15.00 Rev.A", l[0].Version, "hpia: version as written");
            T.Equal("01.12.00", l[0].Installed, "hpia: reference version is the installed one");
            T.Equal("Critical", l[1].Urgency, "hpia: importance");
            T.Equal(UpdateKind.Driver, l[1].Kind, "hpia: graphics driver");
            T.Equal(UpdateKind.Software, l[3].Kind, "hpia: software");
            T.Equal(new DateTime(2026, 1, 22), l[1].Date, "hpia: date");
        }

        public static void TestHpiaXml()
        {
            string err;
            List<VendorItem> l = VendorReports.ParseHpia(VendorFx.Fixture("hpia-report.xml"), out err);
            T.Equal(2, l.Count, "hpia xml: two");
            T.Equal("sp151047", l[0].Id, "hpia xml: id");
            T.Equal("31.0.101.5186", l[0].Version, "hpia xml: version");
            T.Equal(UpdateKind.Bios, l[1].Kind, "hpia xml: BIOS");
            T.Equal(0, VendorReports.ParseHpia("", out err).Count, "hpia: empty");
            T.Equal(0, VendorReports.ParseHpia("{\"x\":1}", out err).Count, "hpia: no recommendations list");
            T.Check(err != null, "hpia: says so");
            T.Equal(0, VendorReports.ParseHpia("{\"HPIA\":{\"Recommendations\":[1,\"a\",null]}}", out err).Count, "hpia: odd entries are skipped");
        }

        public static void TestLenovoLog()
        {
            string err;
            List<VendorItem> l = VendorReports.ParseLenovo(VendorFx.Fixture("thininstaller-list.log"), out err);
            T.Check(err == null, "lenovo: no error");
            T.Equal(5, l.Count, "lenovo: five packages");
            T.Equal("r1xku43w", l[0].Id, "lenovo: id");
            T.Equal("Intel Wi-Fi 6E AX211 Driver", l[0].Title, "lenovo: title");
            T.Equal("23.60.0.5", l[0].Version, "lenovo: version");
            T.Equal(UpdateKind.Driver, l[0].Kind, "lenovo: type 2 is a driver");
            T.Equal(UpdateKind.Bios, l[1].Kind, "lenovo: type 3 is BIOS");
            T.Equal(UpdateKind.Dock, l[2].Kind, "lenovo: dock firmware");
            T.Equal("r1gl0cw", l[3].Id, "lenovo: block form");
            T.Equal("10.1.19444.8378", l[3].Version, "lenovo: block version");
            T.Equal(UpdateKind.Software, l[4].Kind, "lenovo: type 1 is software");
        }

        public static void TestLenovoXmlAndEmpty()
        {
            string err;
            List<VendorItem> l = VendorReports.ParseLenovo(VendorFx.Fixture("thininstaller-list.xml"), out err);
            T.Equal(2, l.Count, "lenovo xml: two");
            T.Equal("r1xku43w", l[0].Id, "lenovo xml: id attribute");
            T.Equal("n3zuj29w", l[1].Id, "lenovo xml: id element");
            T.Equal(0, VendorReports.ParseLenovo("nothing useful here\r\nat all", out err).Count, "lenovo: no packages");
            T.Check(err != null, "lenovo: says so");
        }

        public static void TestCleanText()
        {
            T.Equal("a b", VendorReports.Clip("a\u0001b", 20), "clip: a control character becomes a space");
            T.Check(VendorReports.Clip("   ", 10) == null, "clip: blank is null");
            T.Equal(5, VendorReports.Clip("123456789", 5).Length, "clip: cut");
            T.Equal("1.2", VendorReports.CleanVersion("v1.2"), "version: leading v");
            T.Equal(new DateTime(2026, 3, 4), VendorReports.ParseDate("20260304"), "date: compact");
            T.Check(VendorReports.ParseDate("soon") == null, "date: nonsense");
        }
    }
}
