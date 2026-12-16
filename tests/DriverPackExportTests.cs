namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.IO.Compression;
    using System.Text;

    public static class DriverPackExportTests
    {
        sealed class FakeRunner : IExtractRunner
        {
            public string Exe, Args, WorkDir;
            public int Timeout, Calls, ExitCode;
            public Func<string, string, string> Effect;
            public bool Throw;
            public int Run(string exe, string args, string workDir, int timeoutMs)
            {
                Calls++; Exe = exe; Args = args; WorkDir = workDir; Timeout = timeoutMs;
                if (Throw) throw new TimeoutException();
                if (Effect != null) Effect(exe, args);
                return ExitCode;
            }
        }

        static DriverPackInfo Pack(string cmd)
        {
            DriverPackInfo p = new DriverPackInfo();
            p.Vendor = Vendor.Dell;
            p.Model = "Latitude 7440";
            p.SystemIds = new List<string>(new string[] { "0BDA" });
            p.Os = "Win11";
            p.Arch = "x64";
            p.Version = "A05";
            p.ReleaseDate = new DateTime(2026, 11, 3);
            p.FileName = "Latitude-7440-Win11-A05.exe";
            p.ExtractCommand = cmd;
            return p;
        }

        static string Download(string root, string name)
        {
            string d = Path.Combine(root, "dl");
            Directory.CreateDirectory(d);
            string f = Path.Combine(d, name);
            File.WriteAllText(f, "pack");
            return f;
        }

        // The fake extract tool writes drivers into the folder named by /e= in the command line.
        static string Writes(string args, string tag)
        {
            int i = args.IndexOf("/e=\"", StringComparison.Ordinal);
            string dir = args.Substring(i + 4).TrimEnd('"');
            Directory.CreateDirectory(Path.Combine(dir, "Audio"));
            File.WriteAllText(Path.Combine(dir, "Audio" + Path.DirectorySeparatorChar + "audio.inf"), "inf");
            File.WriteAllText(Path.Combine(dir, "Audio" + Path.DirectorySeparatorChar + "audio.sys"), "sys");
            File.WriteAllText(Path.Combine(dir, "net.inf"), tag);
            return null;
        }

        public static void TestTargetFolderAndSegments()
        {
            DriverPackInfo p = Pack(null);
            AdminKit.Eq(Path.Combine(Path.Combine(Path.Combine(Path.Combine("out", "Dell"), "Latitude 7440"), "Win11"), "A05"), DriverPackExporter.TargetFolder("out", p), "layout");
            p.Model = "Pro/Max:..\\Evil*";
            string t = DriverPackExporter.TargetFolder("out", p);
            AdminKit.Ok(Array.IndexOf(t.Split(Path.DirectorySeparatorChar), "..") < 0 && t.Split(Path.DirectorySeparatorChar).Length == 5 && t.IndexOfAny(new char[] { '*', ':' }) < 0, "no path tricks: " + t);
            AdminKit.Eq("unknown", DriverPackExporter.Segment(null), "empty");
            AdminKit.Eq("unknown", DriverPackExporter.Segment(" .. "), "dots only");
            AdminKit.Eq(60, DriverPackExporter.Segment(new string('a', 200)).Length, "cut");
        }

        public static void TestBuildCommand()
        {
            string exe, args;
            DriverPackExporter.BuildCommand("\"%FILE%\" /s /e=\"%DIR%\"", "C:\\dl\\a b.exe", "C:\\out\\x y", "C:\\l.log", out exe, out args);
            AdminKit.Eq("C:\\dl\\a b.exe", exe, "quoted exe");
            AdminKit.Eq("/s /e=\"C:\\out\\x y\"", args, "args");
            DriverPackExporter.BuildCommand("expand.exe -F:* \"%FILE%\" \"%DIR%\"", "a.cab", "out", null, out exe, out args);
            AdminKit.Eq("expand.exe", exe, "plain exe");
            AdminKit.Eq("-F:* \"a.cab\" \"out\"", args, "plain args");
            DriverPackExporter.BuildCommand("\"%FILE%\" /VERYSILENT /DIR=\"%PACKAGEPATH%\" /LOG=\"%LOG%\"", "f.exe", "d", "l.log", out exe, out args);
            AdminKit.Eq("/VERYSILENT /DIR=\"d\" /LOG=\"l.log\"", args, "PACKAGEPATH and LOG");
            AdminKit.Throws<ArgumentException>(delegate { string e, a; DriverPackExporter.BuildCommand("  ", "f", "d", "l", out e, out a); }, "empty");
            AdminKit.Throws<ArgumentException>(delegate { string e, a; DriverPackExporter.BuildCommand("\"x", "f", "d", "l", out e, out a); }, "unclosed quote");
        }

        public static void TestExportRunsCommandAndWritesScripts()
        {
            string root = AdminKit.TempDir();
            try
            {
                FakeRunner run = new FakeRunner();
                run.Effect = delegate (string e, string a) { return Writes(a, "x"); };
                DriverPackExportRequest req = new DriverPackExportRequest();
                req.Pack = Pack("\"%FILE%\" /s /e=\"%DIR%\"");
                req.DownloadedFile = Download(root, "pack.exe");
                req.OutputRoot = Path.Combine(root, "out");
                req.TimeoutMinutes = 7;
                DriverPackExportResult r = DriverPackExporter.Export(req, run);

                AdminKit.Eq(Path.Combine(Path.Combine(Path.Combine(Path.Combine(req.OutputRoot, "Dell"), "Latitude 7440"), "Win11"), "A05"), r.Folder, "folder");
                AdminKit.Eq(req.DownloadedFile, run.Exe, "exe is the download");
                AdminKit.Eq("/s /e=\"" + r.Folder + "\"", run.Args, "%DIR% filled in");
                AdminKit.Eq(7 * 60000, run.Timeout, "timeout");
                AdminKit.Eq(Path.GetDirectoryName(req.DownloadedFile), run.WorkDir, "work dir");
                AdminKit.Eq(2, r.InfCount, "inf count");
                AdminKit.Eq(3, r.FileCount, "files counted before the scripts are written");
                AdminKit.Ok(File.Exists(r.ImportScriptPath) && File.Exists(r.InstallScriptPath) && File.Exists(r.ReadmePath), "scripts written");

                string imp = File.ReadAllText(r.ImportScriptPath);
                AdminKit.Plain(imp, "import");
                foreach (string part in new string[] {
                    "[Parameter(Mandatory = $true)][string]$SiteCode", "[string]$SourcePath", "New-CMDriverPackage", "Import-CMDriver", "-ImportDuplicateDriverOption AppendCategory",
                    "-EnableAndAllowInstall $true", "-DriverPackage $package", "-AdministrativeCategory $cat", "New-CMCategory -CategoryType DriverCategories", "New-CMPackage",
                    "[switch]$Standard", "Start-CMContentDistribution", "'Dell Latitude 7440'", "'Dell Latitude 7440 Win11 A05'", "Set-StrictMode -Version Latest",
                    "DISM /Image:%OSDTargetSystemDrive%\\ /Add-Driver /Driver:.\\ /Recurse" })
                    AdminKit.Ok(imp.Contains(part), "import script has " + part);

                string ins = File.ReadAllText(r.InstallScriptPath);
                AdminKit.Plain(ins, "install");
                AdminKit.Ok(ins.Contains("/add-driver *.inf /subdirs /install"), "pnputil arguments");
                AdminKit.Ok(ins.Contains("Sysnative") && ins.Contains("PROCESSOR_ARCHITEW6432"), "64-bit pnputil");
                AdminKit.Ok(ins.Contains("exit $exitCode") && ins.Contains("3010"), "exit codes");
                AdminKit.Ok(ins.Contains("$PackVersion = 'A05'"), "version for the detection value");

                string rd = File.ReadAllText(r.ReadmePath);
                AdminKit.Ok(rd.Contains("DISM /Image:%OSDTargetSystemDrive%\\ /Add-Driver /Driver:.\\ /Recurse"), "README has the DISM command");
                AdminKit.Ok(rd.Contains("-Standard") && rd.Contains("pnputil".Substring(0, 3)) && rd.Contains("0BDA"), "README covers the options and ids");
                AdminKit.Ok(rd.Contains("Released: 3 Nov 2026"), "release date");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestExportFailures()
        {
            string root = AdminKit.TempDir();
            try
            {
                FakeRunner run = new FakeRunner();
                DriverPackExportRequest req = new DriverPackExportRequest();
                req.Pack = Pack("\"%FILE%\" /s /e=\"%DIR%\"");
                req.DownloadedFile = Download(root, "pack.exe");
                req.OutputRoot = Path.Combine(root, "out");

                run.ExitCode = 5;
                AdminKit.Throws<InvalidOperationException>(delegate { DriverPackExporter.Export(req, run); }, "non-zero exit code");
                Directory.Delete(req.OutputRoot, true);

                run.ExitCode = 0;
                AdminKit.Throws<InvalidOperationException>(delegate { DriverPackExporter.Export(req, run); }, "no inf files");
                Directory.Delete(req.OutputRoot, true);

                run.Throw = true;
                InvalidOperationException ex = null;
                try { DriverPackExporter.Export(req, run); } catch (InvalidOperationException e) { ex = e; }
                AdminKit.Ok(ex != null && ex.Message.Contains("longer than"), "timeout words");
                run.Throw = false;
                Directory.Delete(req.OutputRoot, true);

                // The folder has files already: never mix two packs.
                run.Effect = delegate (string e, string a) { return Writes(a, "x"); };
                DriverPackExporter.Export(req, run);
                AdminKit.Throws<InvalidOperationException>(delegate { DriverPackExporter.Export(req, run); }, "folder in use");

                // An exe with no extract command cannot be unpacked.
                req.Pack = Pack(null);
                req.Pack.Version = "B01";
                AdminKit.Throws<InvalidOperationException>(delegate { DriverPackExporter.Export(req, run); }, "no command for an exe");
                req.DownloadedFile = Path.Combine(root, "missing.exe");
                AdminKit.Throws<FileNotFoundException>(delegate { DriverPackExporter.Export(req, run); }, "missing file");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestCabUsesExpand()
        {
            string root = AdminKit.TempDir();
            try
            {
                FakeRunner run = new FakeRunner();
                run.Effect = delegate (string e, string a)
                {
                    string dir = a.Substring(a.LastIndexOf('"', a.Length - 2) + 1).TrimEnd('"');
                    File.WriteAllText(Path.Combine(dir, "a.inf"), "x");
                    return null;
                };
                DriverPackExportRequest req = new DriverPackExportRequest();
                req.Pack = Pack(null);
                req.DownloadedFile = Download(root, "pack.cab");
                req.OutputRoot = Path.Combine(root, "out");
                DriverPackExportResult r = DriverPackExporter.Export(req, run);
                AdminKit.Eq("expand.exe", run.Exe, "cab uses expand.exe");
                AdminKit.Ok(run.Args.StartsWith("-F:* \"" + req.DownloadedFile + "\" \"" + r.Folder + "\""), "expand arguments: " + run.Args);
                AdminKit.Eq(1, r.InfCount, "one inf");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestZipExtractsAndRefusesEscapes()
        {
            string root = AdminKit.TempDir();
            try
            {
                string dl = Path.Combine(root, "dl");
                Directory.CreateDirectory(dl);
                string zip = Path.Combine(dl, "pack.zip");
                using (ZipArchive a = ZipFile.Open(zip, ZipArchiveMode.Create))
                {
                    using (StreamWriter w = new StreamWriter(a.CreateEntry("Net/net.inf").Open())) w.Write("inf");
                    using (StreamWriter w = new StreamWriter(a.CreateEntry("Net/net.sys").Open())) w.Write("sys");
                }
                FakeRunner run = new FakeRunner();
                DriverPackExportRequest req = new DriverPackExportRequest();
                req.Pack = Pack(null);
                req.DownloadedFile = zip;
                req.OutputRoot = Path.Combine(root, "out");
                DriverPackExportResult r = DriverPackExporter.Export(req, run);
                AdminKit.Eq(0, run.Calls, "no program for a zip");
                AdminKit.Eq(1, r.InfCount, "inf found");
                AdminKit.Ok(File.Exists(Path.Combine(r.Folder, "Net" + Path.DirectorySeparatorChar + "net.sys")), "sub folders kept");

                string evil = Path.Combine(dl, "evil.zip");
                using (ZipArchive a = ZipFile.Open(evil, ZipArchiveMode.Create))
                    using (StreamWriter w = new StreamWriter(a.CreateEntry("../../outside.inf").Open())) w.Write("x");
                req.DownloadedFile = evil;
                req.Pack.Version = "evil";
                AdminKit.Throws<InvalidDataException>(delegate { DriverPackExporter.Export(req, run); }, "zip slip");
                AdminKit.Ok(!File.Exists(Path.Combine(root, "outside.inf")) && !File.Exists(Path.Combine(Path.Combine(root, "out"), "outside.inf")), "nothing written outside");
            }
            finally { Directory.Delete(root, true); }
        }

        public static void TestScriptsForOtherVendorsAndOddNames()
        {
            DriverPackInfo p = Pack(null);
            p.Vendor = Vendor.HP;
            p.Model = "HP EliteBook 840 G10 'Pro'";
            p.Version = "1.0";
            string imp = DriverPackExporter.ImportScript(p);
            AdminKit.Plain(imp, "import");
            AdminKit.Ok(imp.Contains("'HP HP EliteBook 840 G10 ''Pro'''"), "quotes doubled");
            string ins = DriverPackExporter.InstallScript(p);
            AdminKit.Plain(ins, "install");
            AdminKit.Ok(ins.Contains("''Pro''"), "install quotes doubled");
        }
    }
}
