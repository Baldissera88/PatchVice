namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // What the compare part reads and runs besides the registry readers of the conflict check. Tests give fakes.
    public interface IVendorFiles
    {
        bool FileExists(string path);
        bool DirExists(string path);
        // The text of a file, at most maxBytes (a bigger file is not read: null), or null.
        string ReadText(string path, int maxBytes);
        // Files of a folder (and below, 3 levels) that match the pattern, newest first, at most max.
        List<string> Files(string folder, string pattern, int max);
        string FileVersion(string path);
        // A new folder for one run that only administrators can use (as an administrator), else one in the user's profile. Null when it cannot be made.
        string MakeWorkFolder(bool admin);
        void DeleteFolder(string path);
    }

    public sealed class VendorEnv
    {
        public string ProgramFiles = @"C:\Program Files";
        public string ProgramFilesX86 = @"C:\Program Files (x86)";
        public string ProgramData = @"C:\ProgramData";
        // The policy CompareHpiaPath.
        public string HpiaPath;
        public bool Admin;
        public Vendor ThisVendor = Vendor.Unknown;

        public static VendorEnv Real()
        {
            VendorEnv e = new VendorEnv();
            try
            {
                e.ProgramFiles = Environment.GetEnvironmentVariable("ProgramW6432") ?? Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
                e.ProgramFilesX86 = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
                e.ProgramData = Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData);
            }
            catch (Exception) { }
            e.HpiaPath = Policy.CompareHpiaPath;
            e.Admin = Wiring.IsAdmin;
            e.ThisVendor = SmartConflictsReal.ThisVendor();
            return e;
        }
    }

    // The command lines. Only these forms are ever run, and every one of them only lists or reads: a command with install,
    // apply, uninstall or download in it (outside a quoted folder) is refused before it starts.
    public static class VendorCommands
    {
        public static string DellScan(string reportFolder) { return "/scan -report=\"" + reportFolder + "\""; }

        public static string DellExportSettings(string folder) { return "/configure -exportSettings=\"" + folder + "\""; }

        public static string HpiaList(string reportFolder) { return "/Operation:Analyze /Action:List /Category:All /Silent /ReportFolder:\"" + reportFolder + "\""; }

        public const string LenovoList = "/CM -search A -action LIST -includerebootpackages 1,3,4 -noicon -noreboot";

        static readonly Regex Forbidden = new Regex(@"(install|apply|applyupdates|uninstall|download|remove|reset|import|-schedule|-autoupdate|/driverinstall|/reboot)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // True for the four forms above and nothing else. The folder in quotes is not looked at for the words.
        public static bool IsReadOnly(string args)
        {
            if (string.IsNullOrWhiteSpace(args)) return false;
            string a = args.Trim();
            if (Regex.IsMatch(a, @"^/configure -exportSettings=""[^""\r\n]+""$", RegexOptions.IgnoreCase)) return true;
            string bare = Regex.Replace(a, "\"[^\"]*\"", "\"\"");
            if (bare == "/scan -report=\"\"") return true;
            if (bare == "/Operation:Analyze /Action:List /Category:All /Silent /ReportFolder:\"\"") return true;
            if (a == LenovoList) return true;
            return false;
        }

        // For a message to the person: a command that is refused on sight, with the words that make it unsafe.
        public static bool HasForbiddenWord(string args)
        {
            string bare = Regex.Replace(args ?? "", "\"[^\"]*\"", "\"\"");
            return Forbidden.IsMatch(bare);
        }
    }

    // Which vendor tools are on this PC. Uses the conflict check (SmartConflicts) for the tasks and the settings, and the file system for the CLI programs.
    public static class VendorTools
    {
        static string Join(string a, string b) { return a.TrimEnd('\\') + "\\" + b; }

        public static List<string> DellCliPaths(VendorEnv e)
        {
            List<string> l = new List<string>();
            l.Add(Join(e.ProgramFiles, @"Dell\CommandUpdate\dcu-cli.exe"));
            if (e.ProgramFilesX86 != e.ProgramFiles) l.Add(Join(e.ProgramFilesX86, @"Dell\CommandUpdate\dcu-cli.exe"));
            return l;
        }

        public static List<string> HpiaPaths(VendorEnv e)
        {
            List<string> l = new List<string>();
            if (!string.IsNullOrEmpty(e.HpiaPath))
            {
                string p = e.HpiaPath;
                if (p.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) l.Add(p);
                else l.Add(Join(p, "HPImageAssistant.exe"));
            }
            l.Add(@"C:\HPIA\HPImageAssistant.exe");
            l.Add(Join(e.ProgramFiles, @"HP\HPIA\HPImageAssistant.exe"));
            if (e.ProgramFilesX86 != e.ProgramFiles) l.Add(Join(e.ProgramFilesX86, @"HP\HPIA\HPImageAssistant.exe"));
            return l;
        }

        public static List<string> ThinInstallerPaths(VendorEnv e)
        {
            List<string> l = new List<string>();
            l.Add(Join(e.ProgramFilesX86, @"Lenovo\ThinInstaller\ThinInstaller.exe"));
            if (e.ProgramFilesX86 != e.ProgramFiles) l.Add(Join(e.ProgramFiles, @"Lenovo\ThinInstaller\ThinInstaller.exe"));
            return l;
        }

        static string FirstFile(IVendorFiles files, List<string> paths)
        {
            foreach (string p in paths)
            {
                bool ok = false;
                try { ok = files.FileExists(p); }
                catch (Exception) { }
                if (ok) return p;
            }
            return null;
        }

        static bool HasApp(IConflictApps apps, params string[] words)
        {
            try
            {
                List<InstalledApp> l = apps == null ? null : apps.Apps();
                if (l == null) return false;
                foreach (InstalledApp a in l)
                {
                    if (a == null || a.Name == null) continue;
                    bool all = true;
                    foreach (string w in words) if (a.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) { all = false; break; }
                    if (all) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        static string AppVersion(IConflictApps apps, params string[] words)
        {
            try
            {
                List<InstalledApp> l = apps == null ? null : apps.Apps();
                if (l == null) return null;
                foreach (InstalledApp a in l)
                {
                    if (a == null || a.Name == null) continue;
                    bool all = true;
                    foreach (string w in words) if (a.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) { all = false; break; }
                    if (all && !string.IsNullOrWhiteSpace(a.Version)) return a.Version.Trim();
                }
            }
            catch (Exception) { }
            return null;
        }

        static string Version(IVendorFiles files, string cli)
        {
            if (cli == null) return null;
            try { return files.FileVersion(cli); }
            catch (Exception) { return null; }
        }

        // The tools of one make. A tool that is not there is listed too (Installed false), so the page can say so.
        public static List<VendorToolStatus> Detect(Vendor vendor, VendorEnv env, IVendorFiles files, IConflictRegistry reg, IConflictTasks tasks, IConflictApps apps)
        {
            List<VendorToolStatus> l = new List<VendorToolStatus>();
            List<UpdateSourceConflict> found = new List<UpdateSourceConflict>();
            try { found = SmartConflicts.Detect(vendor, reg, tasks, apps); }
            catch (Exception) { }
            if (vendor == Vendor.Dell)
            {
                string cli = FirstFile(files, DellCliPaths(env));
                VendorToolStatus s = Make(SmartConflicts.DellCommandUpdate, "Dell Command Update", Vendor.Dell, found);
                s.Installed = cli != null || HasApp(apps, "Dell Command", "Update");
                s.CliPath = cli;
                s.CanList = cli != null;
                s.Version = Version(files, cli) ?? AppVersion(apps, "Dell Command", "Update");
                if (!s.Installed) s.Note = "Dell Command | Update is not installed on this PC.";
                else if (cli == null) s.Note = "dcu-cli.exe was not found, so PatchVice cannot ask it for its list.";
                else if (!env.Admin) s.Note = "Dell Command | Update needs administrator rights to scan. Start PatchVice as administrator for the comparison.";
                l.Add(s);
            }
            else if (vendor == Vendor.HP)
            {
                string cli = FirstFile(files, HpiaPaths(env));
                VendorToolStatus s = Make(SmartConflicts.HpImageAssistant, "HP Image Assistant", Vendor.HP, found);
                s.Installed = cli != null;
                s.CliPath = cli;
                s.CanList = cli != null;
                s.Version = Version(files, cli);
                if (!s.Installed) s.Note = "HP Image Assistant was not found (C:\\HPIA or Program Files\\HP\\HPIA). Set the policy CompareHpiaPath if it is somewhere else.";
                else s.Note = "HP Image Assistant reads HP's catalog from the internet while it runs.";
                l.Add(s);
                VendorToolStatus sa = Make(SmartConflicts.HpSupportAssistant, "HP Support Assistant", Vendor.HP, found);
                sa.Installed = HasApp(apps, "HP Support Assistant");
                sa.Version = AppVersion(apps, "HP Support Assistant");
                sa.Note = sa.Installed ? "HP Support Assistant has no list mode. PatchVice can only show that it is there." : null;
                l.Add(sa);
            }
            else if (vendor == Vendor.Lenovo)
            {
                string cli = FirstFile(files, ThinInstallerPaths(env));
                VendorToolStatus t = Make(SmartConflicts.LenovoThinInstaller, "Lenovo Thin Installer", Vendor.Lenovo, found);
                t.Installed = cli != null;
                t.CliPath = cli;
                t.CanList = cli != null;
                t.Version = Version(files, cli);
                if (!t.Installed) t.Note = "Thin Installer is not installed. Without it PatchVice can only show what Lenovo's tools installed earlier.";
                l.Add(t);
                VendorToolStatus su = Make(SmartConflicts.LenovoSystemUpdate, "Lenovo System Update", Vendor.Lenovo, found);
                su.Installed = HasApp(apps, "System Update") || files.FileExists(Join(env.ProgramFilesX86, @"Lenovo\System Update\tvsu.exe"));
                su.Version = AppVersion(apps, "System Update");
                su.Note = su.Installed ? "System Update has no list mode. PatchVice reads what it installed earlier." : null;
                l.Add(su);
                VendorToolStatus v = Make(SmartConflicts.LenovoVantage, "Lenovo Commercial Vantage", Vendor.Lenovo, found);
                v.Installed = HasApp(apps, "Vantage");
                v.Version = AppVersion(apps, "Vantage");
                v.Note = v.Installed ? "Vantage has no list mode. PatchVice reads what it installed earlier." : null;
                l.Add(v);
            }
            return l;
        }

        static VendorToolStatus Make(string id, string name, Vendor v, List<UpdateSourceConflict> found)
        {
            VendorToolStatus s = new VendorToolStatus();
            s.Id = id;
            s.Name = name;
            s.Vendor = v;
            foreach (UpdateSourceConflict c in found)
                if (c != null && c.Source == id) { s.Scheduled = true; s.Evidence = c.Evidence; }
            return s;
        }
    }

    // Runs the list mode of the vendor tool of this PC, reads its report, and never throws.
    public sealed class VendorCompareService
    {
        public const int TimeoutMinutes = 10;
        readonly IVendorFiles files;
        readonly IProcessRunner runner;
        readonly VendorEnv env;

        public VendorCompareService(IVendorFiles files, IProcessRunner runner, VendorEnv env)
        {
            this.files = files;
            this.runner = runner;
            this.env = env;
        }

        public static VendorCompareService Real()
        {
            return new VendorCompareService(new WindowsVendorFiles(), new PatchProcess(), VendorEnv.Real());
        }

        public List<VendorToolStatus> Tools(Vendor vendor, IConflictRegistry reg, IConflictTasks tasks, IConflictApps apps)
        {
            return VendorTools.Detect(vendor, env, files, reg, tasks, apps);
        }

        // Which tool the comparison uses: the first one that can list, else a Lenovo tool that has history, else null.
        public static VendorToolStatus Pick(List<VendorToolStatus> tools)
        {
            foreach (VendorToolStatus t in tools) if (t.Installed && t.CanList) return t;
            foreach (VendorToolStatus t in tools) if (t.Installed && t.Vendor == Vendor.Lenovo) return t;
            return null;
        }

        public VendorReport Run(Vendor vendor, List<VendorToolStatus> tools, CancellationToken cancel, Action<string> progress)
        {
            VendorReport r = new VendorReport();
            r.Vendor = vendor;
            VendorToolStatus tool = Pick(tools);
            if (tool == null)
            {
                VendorToolStatus first = tools.Count > 0 ? tools[0] : null;
                r.ToolId = first != null ? first.Id : null;
                r.ToolName = first != null ? first.Name : "the vendor tool";
                r.Error = first != null && first.Note != null ? first.Note : "No vendor update tool was found on this PC, so there is nothing to compare with.";
                return r;
            }
            r.ToolId = tool.Id;
            r.ToolName = tool.Name;
            try
            {
                if (!tool.CanList) HistoryReport(r, tool, progress);
                else if (vendor == Vendor.Dell) RunDell(r, tool, cancel, progress);
                else if (vendor == Vendor.HP) RunHp(r, tool, cancel, progress);
                else RunLenovo(r, tool, cancel, progress);
            }
            catch (Exception ex) { r.Error = tool.Name + ": " + ex.Message; }
            return r;
        }

        static void Say(Action<string> p, string text) { if (p != null) { try { p(text); } catch (Exception) { } } }

        string Work(VendorReport r, out string note)
        {
            note = null;
            string f = null;
            try { f = files.MakeWorkFolder(env.Admin); }
            catch (Exception) { f = null; }
            if (f == null) r.Error = "PatchVice could not make a folder for the report of " + r.ToolName + ".";
            else r.ReportFolder = f;
            return f;
        }

        // As an administrator the vendor tool runs elevated: only from a folder that users cannot change (C:\HPIA, made in the root of
        // the drive, can be changed by every user by default) and only when the vendor signed it. Null: it may run; else the reason.
        // Tests set this; null: the real check on Windows, none elsewhere.
        public static Func<string, Vendor, string> ElevatedToolCheck;

        static string RealElevatedToolCheck(string exe, Vendor vendor)
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            string dir = null;
            try { dir = Path.GetDirectoryName(exe); }
            catch (Exception) { }
            if (string.IsNullOrEmpty(dir) || !ShadowSafety.IsAdminOnly(dir))
                return "PatchVice runs as administrator and users can change the folder " + (dir ?? exe) + ", so it does not run " + Path.GetFileName(exe)
                    + " from there. Put the tool in a folder only administrators can change (for example under Program Files).";
            TrustResult t = Trust.CheckVendor(exe, vendor, null);
            if (t == null || !t.Valid) return Path.GetFileName(exe) + " was not run: " + (t != null && t.Message != null ? t.Message : "its signature could not be checked.");
            return null;
        }

        public static string CheckElevated(string exe, Vendor vendor, bool admin)
        {
            if (!admin) return null;
            Func<string, Vendor, string> check = ElevatedToolCheck ?? RealElevatedToolCheck;
            try { return check(exe, vendor); }
            catch (Exception ex) { return ex.Message; }
        }

        ProcessResult Go(string exe, string args, string folder, Vendor vendor, CancellationToken cancel)
        {
            if (!VendorCommands.IsReadOnly(args) || VendorCommands.HasForbiddenWord(args))
            {
                ProcessResult bad = new ProcessResult();
                bad.Error = "This command is not allowed in a comparison.";
                return bad;
            }
            string why = CheckElevated(exe, vendor, env.Admin);
            if (why != null)
            {
                ProcessResult bad = new ProcessResult();
                bad.Error = why;
                return bad;
            }
            return runner.Run(exe, args, folder, TimeoutMinutes * 60 * 1000, cancel, null);
        }

        static string Why(ProcessResult p, string tool)
        {
            if (p.Cancelled) return "The comparison was cancelled.";
            if (p.TimedOut) return tool + " did not finish in " + TimeoutMinutes + " minutes. PatchVice stopped it.";
            if (!p.Started) return tool + " did not start" + (string.IsNullOrEmpty(p.Error) ? "." : ": " + p.Error);
            return null;
        }

        void RunDell(VendorReport r, VendorToolStatus tool, CancellationToken cancel, Action<string> progress)
        {
            string note;
            string folder = Work(r, out note);
            if (folder == null) return;
            try
            {
                Say(progress, "Asking Dell Command | Update what it would install...");
                ProcessResult p = Go(tool.CliPath, VendorCommands.DellScan(folder), folder, Vendor.Dell, cancel);
                r.Ran = p.Started;
                string bad = Why(p, tool.Name);
                if (bad != null) { r.Error = bad; return; }
                // Exit codes of dcu-cli: 0 done; 500 no updates found (a good answer, an empty list). Others are a failure.
                bool noUpdates = p.ExitCode == 500;
                if (p.ExitCode != 0 && !noUpdates)
                {
                    r.Error = tool.Name + " ended with code " + p.ExitCode + "." + (env.Admin ? "" : " It needs administrator rights to scan: start PatchVice as administrator.");
                    return;
                }
                if (noUpdates) { r.Notes.Add(tool.Name + " found no updates."); return; }
                string xml = ReadFirst(folder, new string[] { "DCUApplicableUpdates.xml", "*Applicable*.xml", "*.xml" });
                if (xml == null) { r.Error = tool.Name + " did not write a report that PatchVice can read."; return; }
                string err;
                r.Items = VendorReports.ParseDell(xml, out err);
                if (err != null && r.Items.Count == 0) r.Error = err;
            }
            finally { Cleanup(folder); r.ReportFolder = null; }
        }

        void RunHp(VendorReport r, VendorToolStatus tool, CancellationToken cancel, Action<string> progress)
        {
            string note;
            string folder = Work(r, out note);
            if (folder == null) return;
            try
            {
                Say(progress, "Asking HP Image Assistant what it would install...");
                ProcessResult p = Go(tool.CliPath, VendorCommands.HpiaList(folder), folder, Vendor.HP, cancel);
                r.Ran = p.Started;
                string bad = Why(p, tool.Name);
                if (bad != null) { r.Error = bad; return; }
                // 0 done, 256 done without recommendations, 3010 done and a restart would be needed (a restart is not made).
                if (p.ExitCode != 0 && p.ExitCode != 256 && p.ExitCode != 3010)
                {
                    r.Error = tool.Name + " ended with code " + p.ExitCode + ".";
                    return;
                }
                string text = ReadFirst(folder, new string[] { "*.json", "*.xml" });
                if (text == null)
                {
                    if (p.ExitCode == 256) { r.Notes.Add(tool.Name + " has no recommendations for this PC."); return; }
                    r.Error = tool.Name + " did not write a report that PatchVice can read.";
                    return;
                }
                string err;
                r.Items = VendorReports.ParseHpia(text, out err);
                if (err != null && r.Items.Count == 0) r.Error = err;
            }
            finally { Cleanup(folder); r.ReportFolder = null; }
        }

        void RunLenovo(VendorReport r, VendorToolStatus tool, CancellationToken cancel, Action<string> progress)
        {
            string note;
            string folder = Work(r, out note);
            if (folder == null) return;
            try
            {
                Say(progress, "Asking Lenovo Thin Installer what it would install...");
                ProcessResult p = Go(tool.CliPath, VendorCommands.LenovoList, folder, Vendor.Lenovo, cancel);
                r.Ran = p.Started;
                string bad = Why(p, tool.Name);
                if (bad != null) { r.Error = bad; return; }
                // 0 done, 3010 and 3011 to 3013 "a restart would be needed" (none is made).
                if (p.ExitCode != 0 && (p.ExitCode < 3010 || p.ExitCode > 3013))
                {
                    r.Error = tool.Name + " ended with code " + p.ExitCode + ".";
                    return;
                }
                // The list is in the output and in the log files that Thin Installer writes; the output is read first.
                List<string> texts = new List<string>();
                if (!string.IsNullOrEmpty(p.Output)) texts.Add(p.Output);
                foreach (string dir in LenovoLogFolders(tool))
                    foreach (string f in files.Files(dir, "*.log", 3))
                    {
                        string t = files.ReadText(f, 2 * 1024 * 1024);
                        if (t != null) texts.Add(t);
                    }
                r.Items = ParseAll(texts);
                if (r.Items.Count == 0)
                {
                    r.Notes.Add("Thin Installer ran, but its list could not be found in its output or logs. The format of that list is not documented.");
                }
            }
            finally { Cleanup(folder); r.ReportFolder = null; }
        }

        static List<VendorItem> ParseAll(List<string> texts)
        {
            List<VendorItem> all = new List<VendorItem>();
            foreach (string t in texts)
            {
                string err;
                all.AddRange(VendorReports.ParseLenovo(t, out err));
                if (all.Count >= VendorReports.MaxItems) break;
            }
            return Unique(all);
        }

        // The same package in the output and in a log, or in two logs, counts once (the newest line first).
        static List<VendorItem> Unique(List<VendorItem> l)
        {
            List<VendorItem> u = new List<VendorItem>();
            List<string> seen = new List<string>();
            foreach (VendorItem it in l)
            {
                string key = ((it.Id ?? it.Title ?? "") + "|" + (it.Version ?? "")).ToLowerInvariant();
                if (seen.Contains(key)) continue;
                seen.Add(key);
                u.Add(it);
            }
            return u;
        }

        List<string> LenovoLogFolders(VendorToolStatus tool)
        {
            List<string> l = new List<string>();
            l.Add(Join(env.ProgramData, @"Lenovo\ThinInstaller\logs"));
            try
            {
                string dir = Path.GetDirectoryName(tool.CliPath);
                if (!string.IsNullOrEmpty(dir)) l.Add(dir.TrimEnd('\\') + "\\Logs");
            }
            catch (Exception) { }
            return l;
        }

        static string Join(string a, string b) { return a.TrimEnd('\\') + "\\" + b; }

        // System Update and Commercial Vantage cannot list. What they installed earlier is shown as information.
        void HistoryReport(VendorReport r, VendorToolStatus tool, Action<string> progress)
        {
            r.HistoryOnly = true;
            Say(progress, "Reading what " + tool.Name + " installed earlier...");
            // Guessed places: the logs of System Update and of Vantage under ProgramData.
            string[] dirs = { @"Lenovo\SystemUpdate\logs", @"Lenovo\SystemUpdate\sessionSE", @"Lenovo\ImController\Logs", @"Lenovo\Vantage\Logs" };
            List<string> texts = new List<string>();
            int seen = 0;
            foreach (string d in dirs)
            {
                foreach (string pat in new string[] { "*.log", "*.xml" })
                    foreach (string f in files.Files(Join(env.ProgramData, d), pat, 3))
                    {
                        if (++seen > 8) break;
                        string t = files.ReadText(f, 2 * 1024 * 1024);
                        if (t != null) texts.Add(t);
                    }
            }
            List<VendorItem> items = ParseAll(texts);
            r.Items = items;
            r.Notes.Add(tool.Name + " has no list mode, so what it would install cannot be shown. PatchVice shows only what it installed before"
                + (items.Count > 0 ? " (" + items.Count + " packages in its logs)." : " (nothing was found in its logs)."));
        }

        string ReadFirst(string folder, string[] patterns)
        {
            foreach (string pat in patterns)
            {
                foreach (string f in files.Files(folder, pat, 5))
                {
                    string t = files.ReadText(f, VendorReports.MaxChars);
                    if (t != null && t.Trim().Length > 0) return t;
                }
            }
            return null;
        }

        void Cleanup(string folder)
        {
            try { if (folder != null) files.DeleteFolder(folder); }
            catch (Exception) { }
        }
    }

    // The real file access. Reads only; the work folder is made under ProgramData for an administrator (access for SYSTEM and Administrators only).
    public sealed class WindowsVendorFiles : IVendorFiles
    {
        public bool FileExists(string path) { return WinPath.FileExists(path); }

        public bool DirExists(string path) { return WinPath.IsValid(path) && Directory.Exists(path); }

        public string ReadText(string path, int maxBytes)
        {
            try
            {
                if (!WinPath.IsValid(path)) return null;
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length > maxBytes) return null;
                byte[] b = SafeIo.ReadLimited(path, maxBytes);
                if (b == null) return null;
                // UTF-16 with a mark (Thin Installer logs) or UTF-8.
                if (b.Length >= 2 && ((b[0] == 0xFF && b[1] == 0xFE) || (b[0] == 0xFE && b[1] == 0xFF))) return Encoding.Unicode.GetString(b, 2, b.Length - 2);
                return Encoding.UTF8.GetString(b);
            }
            catch (Exception) { return null; }
        }

        public List<string> Files(string folder, string pattern, int max)
        {
            List<string> l = new List<string>();
            try
            {
                if (!WinPath.IsValid(folder) || !Directory.Exists(folder)) return l;
                List<KeyValuePair<DateTime, string>> found = new List<KeyValuePair<DateTime, string>>();
                Scan(folder, pattern, 0, 3, found);
                found.Sort(delegate (KeyValuePair<DateTime, string> a, KeyValuePair<DateTime, string> b) { return b.Key.CompareTo(a.Key); });
                foreach (KeyValuePair<DateTime, string> kv in found) { if (l.Count >= max) break; l.Add(kv.Value); }
            }
            catch (Exception) { }
            return l;
        }

        static void Scan(string dir, string pattern, int depth, int maxDepth, List<KeyValuePair<DateTime, string>> into)
        {
            if (into.Count > 500) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir, pattern))
                    into.Add(new KeyValuePair<DateTime, string>(File.GetLastWriteTimeUtc(f), f));
                if (depth >= maxDepth) return;
                foreach (string d in Directory.GetDirectories(dir))
                {
                    try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; }
                    catch (Exception) { continue; }
                    Scan(d, pattern, depth + 1, maxDepth, into);
                }
            }
            catch (Exception) { }
        }

        public string FileVersion(string path)
        {
            try
            {
                if (!WinPath.FileExists(path)) return null;
                System.Diagnostics.FileVersionInfo v = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
                string s = v.ProductVersion ?? v.FileVersion;
                return string.IsNullOrWhiteSpace(s) ? null : s.Trim();
            }
            catch (Exception) { return null; }
        }

        public string MakeWorkFolder(bool admin)
        {
            try
            {
                string root;
                if (admin) root = Path.Combine(Path.Combine(ProgramDataAcl.Root, "Compare"), Guid.NewGuid().ToString("N"));
                else root = Path.Combine(Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatchVice"), "Compare"), Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(root);
                if (admin && Path.DirectorySeparatorChar == '\\') VendorFolderAcl.AdminOnly(root);
                return root;
            }
            catch (Exception) { return null; }
        }

        public void DeleteFolder(string path)
        {
            try
            {
                if (WinPath.IsValid(path) && Directory.Exists(path) && path.IndexOf("Compare", StringComparison.OrdinalIgnoreCase) >= 0) Directory.Delete(path, true);
            }
            catch (Exception) { }
        }
    }

    // Access for SYSTEM and Administrators only (no inheritance), for the folders of Compare and Switch under ProgramData.
    public static class VendorFolderAcl
    {
        public static bool AdminOnly(string dir)
        {
            try
            {
                System.Security.AccessControl.DirectorySecurity ds = new System.Security.AccessControl.DirectorySecurity();
                ds.SetAccessRuleProtection(true, false);
                System.Security.AccessControl.InheritanceFlags inh = System.Security.AccessControl.InheritanceFlags.ContainerInherit | System.Security.AccessControl.InheritanceFlags.ObjectInherit;
                ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.LocalSystemSid, null),
                    System.Security.AccessControl.FileSystemRights.FullControl, inh, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                ds.AddAccessRule(new System.Security.AccessControl.FileSystemAccessRule(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null),
                    System.Security.AccessControl.FileSystemRights.FullControl, inh, System.Security.AccessControl.PropagationFlags.None, System.Security.AccessControl.AccessControlType.Allow));
                System.IO.Directory.SetAccessControl(dir, ds);
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
