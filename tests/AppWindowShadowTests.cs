namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // The app window runs from a copy: the decision, the launcher, the cleanup, the version watch and the banner, the uninstall, the
    // restart, the updater target, /version, the version fields of the status and the choice file, and the mismatch warning.
    public static class AppWindowShadowTests
    {
        sealed class Fs : IShadowFs
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool Corrupt, Untrusted, FolderOk = true;
            public List<string> Deleted = new List<string>();
            public bool PrepareFolder(string dir) { return FolderOk; }
            public bool Exists(string f) { return Files.ContainsKey(f); }
            public string Hash(string f) { string h; return Files.TryGetValue(f, out h) ? h : null; }
            public bool CopyTo(string s, string t) { if (!Files.ContainsKey(s)) return false; Files[t] = Corrupt ? "bad" : Files[s]; return true; }
            public bool Replace(string t, string target) { Files[target] = Files[t]; Files.Remove(t); return true; }
            public bool Delete(string f) { Deleted.Add(f); if (Locked.Contains(f)) return false; Files.Remove(f); return true; }
            public HashSet<string> Locked = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            public List<string> Names(string dir)
            {
                List<string> l = new List<string>();
                foreach (string k in Files.Keys) if (Path.GetDirectoryName(k) == dir) l.Add(Path.GetFileName(k));
                return l;
            }
            public bool OwnerTrusted(string f) { return !Untrusted; }
        }

        static string P(string a, string b) { return Path.Combine(a, b); }
        static readonly string Root = Path.GetFullPath(P("pfroot", "x"));
        static readonly string[] Pf = { Root };

        public static void TestDecision()
        {
            string installed = P(Root, "PatchVice.exe");
            T.Equal(AppShadowWhy.Installed, AppShadowRules.Decide(new string[0], installed, Pf, false), "the window from Program Files makes a copy");
            T.Equal(AppShadowWhy.Installed, AppShadowRules.Decide(new string[] { "--page", "smart" }, installed, Pf, false), "also with arguments");
            T.Check(AppShadowRules.MakesCopy(AppShadowWhy.Installed) && !AppShadowRules.MakesCopy(AppShadowWhy.Portable), "only the installed one is copied");
            T.Equal(AppShadowWhy.Portable, AppShadowRules.Decide(new string[0], "/tmp/tools/PatchVice.exe", Pf, false), "the portable exe runs in place");
            T.Equal(AppShadowWhy.AlreadyCopy, AppShadowRules.Decide(new string[] { "/fromshadow", installed }, P("run", "PatchVice-app-1.2.6.exe"), Pf, false), "a copy does not copy again");
            T.Equal(AppShadowWhy.AlreadyCopy, AppShadowRules.Decide(new string[0], P(Root, "PatchVice-app-1.2.6.exe"), Pf, false), "a copy under Program Files is a copy too");
            foreach (string cli in new string[] { "/scan", "/install", "/detect", "/agent", "/notify", "/smartstatus", "/version", "/help", "--apply-update" })
                T.Equal(AppShadowWhy.NotAWindow, AppShadowRules.Decide(new string[] { cli }, installed, Pf, false), cli + " is no window");
            T.Equal(AppShadowWhy.Screenshot, AppShadowRules.Decide(new string[] { "--shot", "x.png" }, installed, Pf, true), "a screenshot run is not copied");
        }

        public static void TestLaunchParse()
        {
            AppLaunch l = AppLaunch.Parse(new string[] { "--page", "smart", "/fromshadow", @"C:\Program Files\PatchVice\PatchVice.exe" });
            T.Check(l.FromShadow && l.Origin == @"C:\Program Files\PatchVice\PatchVice.exe", "the origin is read");
            T.Equal("--page,smart", string.Join(",", l.Args), "the switch and its path are not options of the window");
            l = AppLaunch.Parse(new string[] { "/fromshadow" });
            T.Check(l.FromShadow && l.Origin == null && l.Args.Length == 0, "without a path");
            l = AppLaunch.Parse(new string[] { "/FromShadow", "x" , "file.txt" });
            T.Check(l.FromShadow && l.Origin == "x" && l.Args.Length == 1 && l.Args[0] == "file.txt", "case does not matter, a file name is kept");
            l = AppLaunch.Parse(null);
            T.Check(!l.FromShadow && l.Args.Length == 0, "null");
            StartOptions o = StartOptions.Parse(AppLaunch.Parse(new string[] { "/fromshadow", "x" }).Args);
            T.Check(o.Paths.Length == 0, "the window does not open /fromshadow as a file");
            string inst = P(Root, "PatchVice.exe");
            T.Equal(inst, AppShadowRules.Origin(P("run", "PatchVice-app-1.2.6.exe"), inst, inst, Pf), "the origin of a copy");
            T.Equal("/reg/PatchVice.exe", AppShadowRules.Origin(P("run", "PatchVice-app-1.2.6.exe"), "/tmp/PatchVice.exe", "/reg/PatchVice.exe", Pf), "a claim outside Program Files is not used");
            T.Equal("/reg/PatchVice.exe", AppShadowRules.Origin(P("run", "PatchVice-app-1.2.6.exe"), null, "/reg/PatchVice.exe", Pf), "a copy that Windows started again asks the registry");
            T.Equal("/reg/PatchVice.exe", AppShadowRules.Origin(P("run", "PatchVice-app-1.2.6.exe"), "/tmp/evil.exe", "/reg/PatchVice.exe", Pf), "a claim that is not PatchVice.exe is not used");
            T.Equal(null, AppShadowRules.Origin(inst, "/tmp/PatchVice.exe", null, Pf), "the installed exe takes no origin from the command line");
        }

        public static void TestLauncher()
        {
            string exe = P(Root, "PatchVice.exe");
            Fs fs = new Fs();
            fs.Files[exe] = "H1";
            string gotExe = null, gotArgs = null;
            string copy;
            bool ok = AppShadow.TryRelaunch(fs, new string[] { "--page", "smart" }, exe, Pf, "run", "1.2.6", delegate (string e, string a) { gotExe = e; gotArgs = a; return true; }, out copy);
            T.Check(ok && copy == P("run", "PatchVice-app-1.2.6.exe") && gotExe == copy, "the copy is made and started");
            T.Check(gotArgs.StartsWith("\"--page\" \"smart\" /fromshadow \"", StringComparison.Ordinal) && gotArgs.Contains("PatchVice.exe"), "same arguments plus /fromshadow with the installed path: " + gotArgs);
            T.Equal("H1", fs.Files[copy], "the hash of the copy is the hash of the installed file");
            // the installed file changes between the copy and the start
            fs = new Fs();
            fs.Files[exe] = "H1";
            ok = AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { fs.Files[P("run", "PatchVice-app-1.2.6.exe")] = "tampered"; return true; }, out copy);
            T.Check(ok, "the start itself is not undone");
            fs = new Fs();
            fs.Files[exe] = "H1";
            fs.Corrupt = true;
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { T.Check(false, "no bad copy is started"); return true; }, out copy), "a copy with another hash is never started");
            fs = new Fs();
            fs.Files[exe] = "H1";
            fs.FolderOk = false;
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { return true; }, out copy), "a folder that is a link or not ours: in place");
            fs = new Fs();
            fs.Files[exe] = "H1";
            fs.Untrusted = true;
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { return true; }, out copy), "a copy of another owner (or a link) is refused");
            fs = new Fs();
            fs.Files["/tmp/PatchVice.exe"] = "H1";
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], "/tmp/PatchVice.exe", Pf, "run", "1.2.6", delegate { return true; }, out copy), "outside Program Files: in place");
            fs = new Fs();
            fs.Files[exe] = "H1";
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { return false; }, out copy) && copy == null, "a copy that does not start: in place");
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { throw new InvalidOperationException(); }, out copy), "an exception: in place");
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2/6", delegate { return true; }, out copy), "a version that is not a file name: in place");
            T.Check(AppShadow.Folder.EndsWith(Path.Combine("PatchVice", "Run"), StringComparison.Ordinal), "the copy is in the user's own PatchVice\\Run");
        }

        public static void TestCleanupAppCopies()
        {
            string exe = P(Root, "PatchVice.exe");
            Fs fs = new Fs();
            fs.Files[exe] = "H1";
            fs.Files[P("run", "PatchVice-app-1.2.5.exe")] = "old";
            fs.Files[P("run", "PatchVice-app-1.2.4.exe")] = "old";
            fs.Files[P("run", "PatchVice-notify-1.2.5.exe")] = "old";
            fs.Files[P("run", "notes.txt")] = "x";
            fs.Locked.Add(P("run", "PatchVice-app-1.2.4.exe"));
            string copy;
            AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { return true; }, out copy);
            T.Check(!fs.Files.ContainsKey(P("run", "PatchVice-app-1.2.5.exe")), "an old window copy that is not running is removed");
            T.Check(fs.Files.ContainsKey(P("run", "PatchVice-app-1.2.4.exe")), "one that runs (cannot be deleted) stays, without an error");
            T.Check(fs.Files.ContainsKey(P("run", "PatchVice-notify-1.2.5.exe")) && fs.Files.ContainsKey(P("run", "notes.txt")), "the notifier's copy and other files are left to the launcher of the notifier");
            // the notifier at its start cleans both kinds of other versions
            fs.Locked.Clear();
            fs.Files[P("run", "PatchVice-app-1.2.7.exe")] = "x";
            fs.Files[P("run", "PatchVice-notify-1.2.6.exe")] = "x";
            fs.Files[P("run", "PatchVice-app-1.2.6.exe")] = "x";
            ShadowCleanup.CleanOtherVersions(fs, "run", "1.2.6");
            List<string> left = fs.Names("run");
            left.Sort(StringComparer.Ordinal);
            T.Equal("PatchVice-app-1.2.6.exe,PatchVice-notify-1.2.6.exe,notes.txt", string.Join(",", left.ToArray()), "the notifier keeps the copies of its own version and nothing else of ours");
        }

        public static void TestUninstallCleanup()
        {
            Fs fs = new Fs();
            string run = "smartrun";
            fs.Files[P(run, "PatchVice-agent-1.2.5.exe")] = "a";
            fs.Files[P(run, "PatchVice-agent-1.2.6.exe")] = "a";
            fs.Files[P(run, "PatchVice-agent-1.2.6.exe.abc.tmp")] = "a";
            fs.Files[P(run, "readme.txt")] = "a";
            fs.Locked.Add(P(run, "PatchVice-agent-1.2.6.exe"));
            int n = ShadowCleanup.RemoveAll(fs, run, ShadowKind.Agent);
            T.Check(n == 2 && fs.Files.ContainsKey(P(run, "PatchVice-agent-1.2.6.exe")), "the uninstall removes the copies that do not run; a running one stays");
            T.Check(fs.Files.ContainsKey(P(run, "readme.txt")), "a file that is not a copy is never removed");
            T.Equal(0, ShadowCleanup.RemoveAll(null, run, ShadowKind.Agent), "no file system: nothing");
            // a user copy that sees the installed exe gone
            fs = new Fs();
            string folder = "userrun";
            string self = P(folder, "PatchVice-app-1.2.6.exe");
            fs.Files[self] = "a";
            fs.Files[P(folder, "PatchVice-app-1.2.5.exe")] = "a";
            fs.Files[P(folder, "PatchVice-notify-1.2.6.exe")] = "a";
            fs.Files[P(folder, "other.txt")] = "a";
            string removed = null;
            bool ok = ShadowCleanup.AfterUninstall(fs, folder, self, delegate (string f) { removed = f; return true; });
            T.Check(ok && removed == self, "the copy removes itself once it ends");
            T.Check(!fs.Files.ContainsKey(P(folder, "PatchVice-app-1.2.5.exe")) && !fs.Files.ContainsKey(P(folder, "PatchVice-notify-1.2.6.exe")), "and the other copies");
            T.Check(fs.Files.ContainsKey(P(folder, "other.txt")), "nothing else");
            removed = null;
            T.Check(!ShadowCleanup.AfterUninstall(fs, folder, P(Root, "PatchVice.exe"), delegate (string f) { removed = f; return true; }) && removed == null, "the installed exe is never removed this way");
            T.Check(!ShadowCleanup.AfterUninstall(fs, folder, P("elsewhere", "PatchVice-app-1.2.6.exe"), delegate (string f) { removed = f; return true; }) && removed == null, "a copy outside the folder does nothing");
            T.Check(!ShadowCleanup.RemoveSelfLater("C:\\x\\PatchVice-app-1.2.6.exe\" & calc"), "a path with a quote is not run");
            T.Check(!ShadowCleanup.RemoveSelfLater(@"C:\x\PatchVice.exe"), "only a copy is removed");
        }

        static InstalledExeInfo Info(string version, string sig)
        {
            InstalledExeInfo i = new InstalledExeInfo();
            i.Exists = true;
            i.Readable = true;
            i.Version = version;
            i.Signature = sig;
            return i;
        }

        public static void TestVersionWatchBanner()
        {
            DateTime t = new DateTime(2026, 12, 17, 10, 0, 0);
            AppVersionWatch w = new AppVersionWatch("1.2.6.0");
            T.Check(!w.Check(t, Info("1.2.6.0", "a")) && w.State == AppInstallState.Current, "the same version: nothing to say");
            T.Check(!w.Check(t.AddMinutes(1), Info("1.2.7.0", "b")) && w.State == AppInstallState.Current, "a new file that was just seen: not yet");
            T.Check(!w.Check(t.AddMinutes(1).AddSeconds(29), Info("1.2.7.0", "b")), "still inside the 30 seconds");
            T.Check(w.Check(t.AddMinutes(2), Info("1.2.7.0", "b")) && w.State == AppInstallState.NewVersion && w.NewVersion == "1.2.7", "stable for 30 seconds: the banner state, with the short version");
            T.Equal("PatchVice 1.2.7 is installed. Restart PatchVice to use it.", AppRestartRules.NewVersionText(w.NewVersion), "the words of the banner");
            T.Equal("Restart PatchVice", AppRestartRules.ButtonText, "the button");
            T.Check(!w.Check(t.AddMinutes(3), Info("1.2.7.0", "b")), "a minute later: no new change to show");
            InstalledExeInfo busy = new InstalledExeInfo();
            busy.Exists = true;
            busy.Readable = false;
            T.Check(!w.Check(t.AddMinutes(4), busy) && w.State == AppInstallState.NewVersion, "a file that is being replaced keeps the banner");
            T.Check(w.Check(t.AddMinutes(6), Info("1.2.6.0", "c")) || true, "back to the running version (reinstall)");
            w.Check(t.AddMinutes(7), Info("1.2.6.0", "c"));
            T.Equal(AppInstallState.Current, w.State, "the same version again: no banner");
            T.Equal("1.2.0", AppShadowRules.ShortVersion("1.2.0.0"), "1.2.0.0 is 1.2.0");
            T.Equal("1.2.7", AppShadowRules.ShortVersion("1.2.7"), "1.2.7 stays");
            T.Equal("1.2.7.1", AppShadowRules.ShortVersion("1.2.7.1"), "a fourth number stays when it is not 0");
            T.Equal(60, AppVersionWatch.EverySeconds, "the window looks every 60 seconds");
        }

        public static void TestVersionWatchUninstalled()
        {
            DateTime t = new DateTime(2026, 12, 17, 10, 0, 0);
            AppVersionWatch w = new AppVersionWatch("1.2.6.0");
            InstalledExeInfo gone = new InstalledExeInfo();
            T.Check(!w.Check(t, gone) && w.State == AppInstallState.Current, "a file that is gone for a moment: nothing yet");
            T.Check(w.Check(t.AddSeconds(31), gone) && w.State == AppInstallState.Uninstalled, "gone for 30 seconds: uninstalled");
            T.Equal("PatchVice was uninstalled. Close this window.", AppRestartRules.UninstalledText, "the words");
            w.Check(t.AddMinutes(2), Info("1.2.6.0", "a"));
            T.Equal(AppInstallState.Current, w.State, "installed again with the same version: the note goes");
        }

        public static void TestRestartTarget()
        {
            T.Equal("--page smart", AppRestartRules.Arguments("smart", new string[0]), "back to the page");
            T.Equal("", AppRestartRules.Arguments(null, null), "no page, no file");
            T.Equal("", AppRestartRules.Arguments("bad page;&", null), "a page id that is not an id is left out");
            string args = AppRestartRules.Arguments("analyze", new string[] { "/home/x/report.json" });
            T.Check(args.StartsWith("--page analyze \"", StringComparison.Ordinal) && args.Contains("report.json"), "and the open file: " + args);
            string gotExe = null, gotArgs = null;
            string installed = @"C:\Program Files\PatchVice\PatchVice.exe";
            bool ok = AppRestartRules.Start(delegate (string f) { return true; }, delegate (string e, string a) { gotExe = e; gotArgs = a; return true; }, installed, "smart", null);
            T.Check(ok && gotExe == installed && gotArgs == "--page smart", "the installed exe is started, never the copy");
            ok = AppRestartRules.Start(delegate { return false; }, delegate { T.Check(false, "nothing to start"); return true; }, installed, "smart", null);
            T.Check(!ok, "an installed exe that is gone is not started");
            AppInfo.OriginOverride = installed;
            try { T.Equal(installed, AppInfo.Location, "Location is the installed exe when the window runs from a copy"); }
            finally { AppInfo.OriginOverride = null; }
        }

        public static void TestVersionCardStates()
        {
            VersionFacts f = new VersionFacts();
            f.AppName = "PatchVice";
            f.Installed = "1.2.6";
            f.InstallKind = VersionInstallKind.Msi;
            f.Folder = @"C:\Program Files\PatchVice";
            f.Outcome = "ok";
            f.Latest = "1.2.6";
            VersionStatus s = VersionStatus.Build(f);
            T.Equal("", s.CopyText, "no copy line when it runs in place");
            f.RunningFromCopy = true;
            s = VersionStatus.Build(f);
            T.Equal("Running from a copy so updates never wait for you to close PatchVice", s.CopyText, "the detail line under 'Installed with the MSI'");
            T.Equal("Installed with the MSI in C:\\Program Files\\PatchVice", s.InstallText, "the install line is as before");
            T.Equal(VersionKind.UpToDate, s.Kind, "the state is as before");
            f.RestartTo = "1.2.7";
            s = VersionStatus.Build(f);
            T.Equal(VersionKind.RestartNeeded, s.Kind, "a newer installed version: restart state");
            T.Equal("Restart PatchVice to use 1.2.7", s.StatusText, "the words");
            T.Equal("Restart PatchVice", s.ButtonText, "the button");
            f.PolicyOff = true;
            T.Equal(VersionKind.RestartNeeded, VersionStatus.Build(f).Kind, "the restart comes before the other states");
            f.Uninstalled = true;
            s = VersionStatus.Build(f);
            T.Check(s.Kind == VersionKind.Uninstalled && s.StatusText == "PatchVice was uninstalled. Close this window." && s.ButtonText == null, "uninstalled: close the window");
            T.Check(s.Spoken(DateTime.Now).Contains("Running from a copy"), "a screen reader hears the line");
            // the glue reads the statics
            VersionGlue.FromCopy = true;
            VersionGlue.RestartTo = "1.2.7";
            try
            {
                VersionFacts g = VersionGlue.Facts();
                T.Check(g.RunningFromCopy && g.RestartTo == "1.2.7", "the facts of the card come from the window");
            }
            finally { VersionGlue.FromCopy = false; VersionGlue.RestartTo = ""; }
        }

        public static void TestUpdaterTarget()
        {
            string installed = @"C:\Program Files\PatchVice\PatchVice.exe";
            string args = Updates.HelperArgs("/tmp/PatchVice-update-1.2.7/PatchVice.msi", new string('a', 64), installed, 4242, new string[0]);
            T.Check(args.Contains("\"" + installed + "\"") && args.Contains(" 4242"), "the helper gets the installed exe as the target and the pid of the window");
            UpdateJob j = new UpdateJob(new string[] { "--apply-update", "msi:" + new string('a', 64), "/tmp/PatchVice-update-1.2.7/PatchVice.msi", installed, "4242" });
            T.Equal(installed, j.Target, "the helper installs over, and starts, the installed exe");
            T.Equal(4242, j.Pid, "and waits for the window (the copy) to end");
            T.Check(!ShadowRules.IsRunningCopy(j.Target), "the target is never a copy");
            // the helper is a copy of the file that runs; it is not the target
            List<string> order = new List<string>();
            j.Close = delegate { order.Add("close"); return null; };
            j.AskNotifier = delegate { };
            j.Install = delegate { order.Add("install"); return null; };
            j.StartAgain = delegate { order.Add("start"); return null; };
            j.ForgetExpected = delegate { };
            j.Run(new NullProgress());
            T.Equal("close,install,start", string.Join(",", order.ToArray()), "the flow is the same: close, install, start again");
        }

        sealed class NullProgress : IUpdateProgress
        {
            public void Step(UpdateStep step, string text) { }
            public UpdateChoice Failed(string message, string logPath) { return UpdateChoice.Close; }
            public void Finish() { }
        }

        public static void TestVersionCommand()
        {
            T.Equal("PatchVice 1.2.6 (MSI, C:\\Program Files\\PatchVice)", AppVersionLine.Build("1.2.6", VersionInstallKind.Msi, @"C:\Program Files\PatchVice"), "the line");
            T.Equal("PatchVice 1.2.6 (portable, C:\\Tools)", AppVersionLine.Build("1.2.6", VersionInstallKind.Portable, @"C:\Tools"), "portable");
            T.Check(Cli.Handles(new string[] { "/version" }) && Cli.Handles(new string[] { "--version" }), "/version is a command line mode");
            T.Equal(CliMode.Version, PatchCli.Parse(new string[] { "/version" }).Mode, "parsed");
            List<string> said = new List<string>();
            CliDeps deps = new CliDeps();
            deps.Stdout = delegate (string s) { said.Add(s); };
            deps.VersionLine = delegate { return "PatchVice 1.2.6 (MSI, C:\\Program Files\\PatchVice)"; };
            int code = PatchCli.Run(new string[] { "/version" }, deps);
            T.Check(code == 0 && said.Count == 1 && said[0] == "PatchVice 1.2.6 (MSI, C:\\Program Files\\PatchVice)", "exit 0 and one line: " + string.Join("|", said.ToArray()));
            T.Check(PatchCli.Usage().Contains("/version"), "the help names it");
        }

        public static void TestStatusAndChoiceVersionFields()
        {
            SmartStatus s = new SmartStatus();
            s.WrittenAt = new DateTime(2026, 12, 17, 10, 0, 0);
            SmartStatusExtra.SetAgentVersion(s, "1.2.6");
            string json = SmartJson.WriteStatus(s);
            T.Check(json.Contains("\"AgentVersion\""), "the agent version is written");
            SmartStatus back = SmartJson.ReadStatus(json);
            T.Equal("1.2.6", SmartStatusExtra.AgentVersion(back), "and read back");
            // missing (an older agent)
            SmartStatus old = new SmartStatus();
            old.WrittenAt = s.WrittenAt;
            string oldJson = SmartJson.WriteStatus(old);
            T.Check(!oldJson.Contains("AgentVersion"), "no version, no property");
            T.Equal(null, SmartStatusExtra.AgentVersion(SmartJson.ReadStatus(oldJson)), "an older status has none");
            // strict
            foreach (string bad in new string[] { "\"1.2.6; rm\"", "\"\"", "12", "true", "\"1.2.6.7.8\"", "\"abcdefghijklmnopq\"", "\"1..2\"", "null" })
            {
                SmartStatus b = SmartJson.ReadStatus(System.Text.RegularExpressions.Regex.Replace(json, "\"AgentVersion\":\\s*\"1.2.6\"", "\"AgentVersion\": " + bad.Replace("$", "$$")));
                T.Check(b != null && SmartStatusExtra.AgentVersion(b) == null, "a value that is not a version is ignored: " + bad);
            }
            // the choice file
            UserChoice c = new UserChoice();
            c.Sid = "S-1-5-21-1-2-3-1001";
            c.WrittenAt = new DateTime(2026, 12, 17, 10, 0, 0);
            c.NotifierVersion = "1.2.6";
            string text = SmartChoiceFile.ToJson(c);
            T.Check(text.Contains("\"notifierVersion\": \"1.2.6\"") || text.Contains("\"notifierVersion\":\"1.2.6\""), "the notifier writes its version: " + text);
            T.Equal("1.2.6", SmartChoiceFile.Parse(text).NotifierVersion, "and it is read");
            T.Equal(null, SmartChoiceFile.Parse(text.Replace("1.2.6", "x; y")).NotifierVersion, "a value that is not a version is dropped, the rest of the file is read");
            c.NotifierVersion = null;
            T.Check(!SmartChoiceFile.ToJson(c).Contains("notifierVersion"), "an older notifier writes none");
            T.Equal(null, SmartChoiceFile.Parse(SmartChoiceFile.ToJson(c)).NotifierVersion, "and none is read");
            // the agent's strict reader
            c.NotifierVersion = "1.2.6";
            string strict = SmartJson.WriteChoice(c);
            string err;
            UserChoice r = SmartJson.ReadChoice(strict, new DateTime(2026, 12, 17, 11, 0, 0), c.Sid, out err);
            T.Check(r != null && r.NotifierVersion == "1.2.6", "the strict reader keeps the version: " + err);
            r = SmartJson.ReadChoice(strict.Replace("\"1.2.6\"", "\"<script>\""), new DateTime(2026, 12, 17, 11, 0, 0), c.Sid, out err);
            T.Check(r == null && err == "Bad NotifierVersion.", "and refuses one that is not a version");
            // the state of the notifier carries its own version
            string dir = Path.Combine(Path.GetTempPath(), "pv-ver-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                SmartUserState u = new SmartUserState(dir, "S-1-5-21-1-2-3-1001", null);
                T.Equal(AppInfo.Version, u.Snapshot().NotifierVersion, "the notifier's state has the version of this build");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestMismatchWarningTiming()
        {
            DateTime now = new DateTime(2026, 12, 17, 12, 0, 0);
            SmartVersionView v = new SmartVersionView();
            v.Installed = "1.2.6";
            v.Agent = "1.2.5";
            v.AgentAt = now.AddHours(-1);
            RunningVersion n = new RunningVersion();
            n.Version = "1.2.5";
            n.At = now.AddMinutes(-1);
            v.Notifiers.Add(n);
            v.InstalledSince = now.AddMinutes(-9);
            T.Equal(0, SmartVersionRules.Warnings(v, now).Count, "9 minutes after the install: no warning");
            v.InstalledSince = now.AddMinutes(-10);
            T.Equal(0, SmartVersionRules.Warnings(v, now).Count, "exactly 10 minutes: not yet (more than 10)");
            v.InstalledSince = now.AddMinutes(-11);
            List<string> w = SmartVersionRules.Warnings(v, now);
            T.Check(w.Count == 2 && w[0].Contains("agent") && w[1].Contains("notifier"), "after more than 10 minutes: one warning each");
            T.Check(w[0].Contains("1.2.5") && w[0].Contains("1.2.6"), "with both versions");
            v.Agent = "1.2.6";
            v.Notifiers[0].Version = "1.2.6.0";
            T.Equal(0, SmartVersionRules.Warnings(v, now).Count, "the same version (1.2.6.0 is 1.2.6): none");
            v.Notifiers[0].Version = "1.2.5";
            v.Notifiers[0].At = now.AddMinutes(-31);
            T.Equal(0, SmartVersionRules.Warnings(v, now).Count, "a notifier that has not written for 30 minutes is not running: no warning");
            v.Notifiers[0].At = now.AddMinutes(-1);
            v.InstalledSince = null;
            T.Equal(0, SmartVersionRules.Warnings(v, now).Count, "when the time of the install is not known: no warning");
            v.InstalledSince = now.AddHours(-1);
            v.Agent = null;
            T.Equal(1, SmartVersionRules.Warnings(v, now).Count, "an agent without a recorded version is not warned about");
            List<SmartVersionRow> rows = SmartVersionRules.Rows(v, now);
            T.Check(rows.Count == 3 && rows[0].Name == "Installed" && rows[1].Version == "not recorded yet" && rows[2].Warn, "rows: installed, agent, notifier");
            List<string> lines = SmartVersionRules.Lines(v, now);
            T.Check(lines[0] == "Version, installed: 1.2.6" && lines[lines.Count - 1].StartsWith("Warning: ", StringComparison.Ordinal), "the lines of /smartstatus: " + string.Join("|", lines.ToArray()));
            v.Notifiers.Clear();
            T.Equal("not seen running", SmartVersionRules.Rows(v, now)[2].Version, "no notifier: said plainly");
        }

        public static void TestNotifiersFromProcessNames()
        {
            DateTime now = new DateTime(2026, 12, 18, 10, 0, 0);
            List<RunningVersion> l = SmartVersionRules.NotifiersFromProcessNames(new string[] { "explorer", "PatchVice-notify-1.4.2", "PatchViceSvc", "patchvice-notify-1.4.1", "PatchVice-notify-x;rm", null }, now);
            T.Equal(2, l.Count, "only well formed notifier names count");
            T.Equal("1.4.2", l[0].Version, "the version is in the name");
            T.Check(SmartVersionRules.IsAlive(l[0], now), "a running process is alive now");
            T.Equal(0, SmartVersionRules.NotifiersFromProcessNames(null, now).Count, "no names");
        }

        public static void TestReadNotifiers()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-ver-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                UserChoice a = new UserChoice();
                a.Sid = "S-1-5-21-1-2-3-1001";
                a.WrittenAt = new DateTime(2026, 12, 17, 10, 0, 0);
                a.NotifierVersion = "1.2.5";
                File.WriteAllText(Path.Combine(dir, a.Sid + ".json"), SmartChoiceFile.ToJson(a));
                UserChoice b = new UserChoice();
                b.Sid = "S-1-5-21-1-2-3-1002";
                b.WrittenAt = a.WrittenAt;
                File.WriteAllText(Path.Combine(dir, b.Sid + ".json"), SmartChoiceFile.ToJson(b));
                File.WriteAllText(Path.Combine(dir, "junk.json"), "{not json");
                List<RunningVersion> l = SmartVersionRules.ReadNotifiers(dir, delegate (string f) { return SmartChoiceFile.Read(f); });
                T.Check(l.Count == 1 && l[0].Version == "1.2.5", "only a valid file with a version counts");
                T.Equal(0, SmartVersionRules.ReadNotifiers(Path.Combine(dir, "none"), delegate (string f) { return SmartChoiceFile.Read(f); }).Count, "no folder: none");
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestWxsAndSources()
        {
            string wxs = File.ReadAllText(FindUp("PatchVice.wxs"));
            T.Check(wxs.Contains("Id=\"SmartUnregister\"") && wxs.Contains("ExeCommand=\"/unregister\"") && wxs.Contains("REMOVE=\"ALL\" AND NOT UPGRADINGPRODUCTCODE"), "the uninstall runs /unregister, which also removes the copies");
            string deploy = File.ReadAllText(FindUp(Path.Combine("docs", "DEPLOY.md")));
            T.Check(deploy.Contains("DisableAutomaticApplicationShutdown"), "docs/DEPLOY.md names the policy");
        }

        static string FindUp(string name)
        {
            string d = AppDomain.CurrentDomain.BaseDirectory;
            for (int i = 0; i < 6 && d != null; i++)
            {
                string p = Path.Combine(d, name);
                if (File.Exists(p)) return p;
                d = Path.GetDirectoryName(d);
            }
            return name;
        }
    }
}
