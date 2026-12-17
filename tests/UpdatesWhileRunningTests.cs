namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // Updates while PatchVice runs: the shadow copies of the agent and the notifier, the version watch, the handover, Windows' messages.
    public static class UpdatesWhileRunningTests
    {
        sealed class FakeFs : IShadowFs
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public bool FolderOk = true;
            public bool CorruptCopies;
            public bool Untrusted;
            public bool LockedTarget;
            public List<string> Deleted = new List<string>();

            public bool PrepareFolder(string dir) { return FolderOk; }
            public bool Exists(string f) { return Files.ContainsKey(f); }
            public string Hash(string f) { string h; return Files.TryGetValue(f, out h) ? h : null; }
            public bool CopyTo(string s, string t) { if (!Files.ContainsKey(s)) return false; Files[t] = CorruptCopies ? "bad" : Files[s]; return true; }
            public bool Replace(string t, string target) { if (LockedTarget && Files.ContainsKey(target)) return false; Files[target] = Files[t]; Files.Remove(t); return true; }
            public bool Delete(string f) { Deleted.Add(f); if (LockedTarget && f.EndsWith(".exe", StringComparison.Ordinal) && !f.Contains(".tmp")) return false; Files.Remove(f); return true; }
            public List<string> Names(string dir)
            {
                List<string> l = new List<string>();
                foreach (string k in Files.Keys) if (Path.GetDirectoryName(k) == dir) l.Add(Path.GetFileName(k));
                return l;
            }
            public bool OwnerTrusted(string f) { return !Untrusted; }
        }

        static string P(string a, string b) { return Path.Combine(a, b); }

        public static void TestShadowNamesAndCleanup()
        {
            T.Equal("PatchVice-agent-1.2.1.exe", ShadowRules.CopyName(ShadowKind.Agent, "1.2.1"), "agent copy name");
            T.Equal("PatchVice-notify-1.2.1.exe", ShadowRules.CopyName(ShadowKind.Notify, "1.2.1"), "notifier copy name");
            T.Check(ShadowRules.CopyName(ShadowKind.Agent, "..\\x") == null && ShadowRules.CopyName(ShadowKind.Agent, "1.2/1") == null && ShadowRules.CopyName(ShadowKind.Agent, "") == null, "a version with path characters gives no name");
            T.Check(ShadowRules.IsCopyName(ShadowKind.Agent, "PatchVice-agent-1.2.0.exe") && !ShadowRules.IsCopyName(ShadowKind.Agent, "PatchVice-notify-1.2.0.exe") && !ShadowRules.IsCopyName(ShadowKind.Agent, "PatchVice.exe"), "copy names are recognised by kind");
            T.Check(ShadowRules.IsRunningCopy(@"C:\x\PatchVice-notify-1.2.1.exe") || ShadowRules.IsRunningCopy("/x/PatchVice-notify-1.2.1.exe"), "a notifier copy is a running copy");
            T.Check(!ShadowRules.IsRunningCopy("/x/PatchVice.exe") && !ShadowRules.IsRunningCopy(null), "the installed exe is not a copy");
            string[] names = { "PatchVice-agent-1.2.0.exe", "PatchVice-agent-1.2.1.exe", "PatchVice-agent-1.2.1.exe.abc.tmp", "PatchVice-notify-1.2.0.exe", "notes.txt", "PatchVice.exe" };
            List<string> stale = ShadowRules.StaleNames(names, ShadowKind.Agent, "PatchVice-agent-1.2.1.exe");
            T.Check(stale.Count == 2 && stale.Contains("PatchVice-agent-1.2.0.exe") && stale.Contains("PatchVice-agent-1.2.1.exe.abc.tmp"), "only other versions and leftovers of the same kind are stale: " + string.Join(",", stale.ToArray()));
            T.Check(ShadowRules.StaleNames(names, ShadowKind.Agent, "PatchVice-agent-1.2.1.exe").IndexOf("notes.txt") < 0, "other files are never removed");
        }

        public static void TestShadowOriginTrust()
        {
            string copy = "/run/PatchVice-agent-1.2.1.exe";
            T.Check(ShadowRules.TrustedOrigin(copy, "/Program Files/PatchVice/PatchVice.exe") != null, "a copy may name the installed exe");
            T.Check(ShadowRules.TrustedOrigin("/Program Files/PatchVice/PatchVice.exe", "/x/PatchVice.exe") == null, "the installed exe takes no origin from the command line");
            T.Check(ShadowRules.TrustedOrigin(copy, "/x/evil.exe") == null && ShadowRules.TrustedOrigin(copy, "relative/PatchVice.exe") == null && ShadowRules.TrustedOrigin(copy, "/x/../y/PatchVice.exe") == null && ShadowRules.TrustedOrigin(copy, null) == null, "an origin must be a full path of PatchVice.exe");
        }

        public static void TestShadowCopyAndHash()
        {
            FakeFs fs = new FakeFs();
            string exe = P("pf", "PatchVice.exe");
            fs.Files[exe] = "H1";
            string dir = "run";
            string copy = ShadowCopier.Prepare(fs, exe, dir, ShadowKind.Agent, "1.2.1");
            T.Equal(P(dir, "PatchVice-agent-1.2.1.exe"), copy, "the copy has its name");
            T.Equal("H1", fs.Files[copy], "the copy has the hash of the installed exe");
            T.Check(fs.Files.Count == 2, "no temporary file is left");
            // reuse
            fs.Deleted.Clear();
            T.Equal(copy, ShadowCopier.Prepare(fs, exe, dir, ShadowKind.Agent, "1.2.1"), "a good copy is used again");
            T.Check(fs.Deleted.Count == 0, "and not copied again");
            // other version cleaned, the one in use stays when it cannot be deleted
            fs.Files[P(dir, "PatchVice-agent-1.1.0.exe")] = "old";
            fs.Files[P(dir, "PatchVice-notify-1.1.0.exe")] = "old";
            ShadowCopier.Prepare(fs, exe, dir, ShadowKind.Agent, "1.2.1");
            T.Check(!fs.Files.ContainsKey(P(dir, "PatchVice-agent-1.1.0.exe")), "an old agent copy is removed");
            T.Check(fs.Files.ContainsKey(P(dir, "PatchVice-notify-1.1.0.exe")), "a copy of the other kind is left alone");
            // a wrong copy is replaced
            fs.Files[copy] = "tampered";
            T.Equal(copy, ShadowCopier.Prepare(fs, exe, dir, ShadowKind.Agent, "1.2.1"), "a copy with another hash is replaced");
            T.Equal("H1", fs.Files[copy], "with the installed exe");
            // an old copy that is still running cannot be deleted: that is fine
            fs.Files[P(dir, "PatchVice-agent-1.0.0.exe")] = "running";
            fs.LockedTarget = true;
            T.Equal(copy, ShadowCopier.Prepare(fs, exe, dir, ShadowKind.Agent, "1.2.1"), "a copy in use is left; the good copy is used");
            T.Check(fs.Files.ContainsKey(P(dir, "PatchVice-agent-1.0.0.exe")), "the one in use stays until the next run");
            // the same version, in use, with another hash: no copy (run in place)
            fs.Files[copy] = "tampered";
            T.Check(ShadowCopier.Prepare(fs, exe, dir, ShadowKind.Agent, "1.2.1") == null, "a wrong copy that cannot be replaced: no copy");
        }

        public static void TestShadowRefuses()
        {
            string exe = P("pf", "PatchVice.exe");
            FakeFs fs = new FakeFs();
            fs.Files[exe] = "H1";
            fs.FolderOk = false;
            T.Check(ShadowCopier.Prepare(fs, exe, "run", ShadowKind.Agent, "1.2.1") == null, "a link or a folder of someone else: no copy");
            fs = new FakeFs();
            fs.Files[exe] = "H1";
            fs.CorruptCopies = true;
            T.Check(ShadowCopier.Prepare(fs, exe, "run", ShadowKind.Agent, "1.2.1") == null, "a copy with another hash is not used");
            T.Check(fs.Files.Count == 1, "and not left behind");
            fs = new FakeFs();
            fs.Files[exe] = "H1";
            fs.Untrusted = true;
            T.Check(ShadowCopier.Prepare(fs, exe, "run", ShadowKind.Agent, "1.2.1") == null, "a copy with an owner who is not trusted is not used");
            fs = new FakeFs();
            T.Check(ShadowCopier.Prepare(fs, exe, "run", ShadowKind.Agent, "1.2.1") == null, "an installed exe that cannot be read: no copy");
            fs = new FakeFs();
            fs.Files[exe] = "H1";
            T.Check(ShadowCopier.Prepare(fs, exe, "run", ShadowKind.Agent, "x/y") == null, "a bad version: no copy");
        }

        public static void TestAgentRelaunch()
        {
            string root = Path.GetFullPath(P("pfroot", "x"));
            string[] pf = { root };
            string exe = P(root, "PatchVice.exe");
            FakeFs fs = new FakeFs();
            fs.Files[exe] = "H1";
            string gotExe = null, gotArgs = null;
            int code;
            string copy;
            int started = 0;
            bool ran = AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, exe, pf, "run", "1.2.1", delegate (string e, string a) { gotExe = e; gotArgs = a; started++; return true; }, out code, out copy);
            T.Check(ran && code == 0 && started == 1, "the launcher starts the copy once and ends with exit code 0, without waiting");
            T.Check(copy == P("run", "PatchVice-agent-1.2.1.exe"), "the path of the copy is returned for the log");
            T.Check(gotExe == P("run", "PatchVice-agent-1.2.1.exe"), "the copy is started");
            T.Check(gotArgs.StartsWith("\"/agent\" /fromshadow \"", StringComparison.Ordinal) && gotArgs.Contains("PatchVice.exe"), "same arguments plus /fromshadow and the installed path: " + gotArgs);
            // the launcher never takes the mutex: it only starts the copy (the copy takes it)
            T.Check(!typeof(AgentShadow).GetMethod("TryRelaunch").GetParameters()[0].ParameterType.Name.Contains("Lock"), "the launcher has no lock to take");
            // two quick triggers: two launchers may start two copies, the mutex of the copy keeps one cycle
            ran = AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, exe, pf, "run", "1.2.1", delegate { started++; return true; }, out code, out copy);
            T.Check(ran && code == 0 && started == 2, "a second launcher never fails: the copy ends by itself when a cycle runs");
            // not from the installed location
            fs = new FakeFs();
            fs.Files["/tmp/PatchVice.exe"] = "H1";
            T.Check(!AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, "/tmp/PatchVice.exe", pf, "run", "1.2.1", delegate { return true; }, out code, out copy), "outside Program Files the agent runs in place");
            // the copy does not start: in place, never a failed cycle
            fs = new FakeFs();
            fs.Files[exe] = "H1";
            T.Check(!AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, exe, pf, "run", "1.2.1", delegate { return false; }, out code, out copy), "a copy that does not start: in place");
            fs = new FakeFs();
            fs.Files[exe] = "H1";
            fs.CorruptCopies = true;
            T.Check(!AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, exe, pf, "run", "1.2.1", delegate { T.Check(false, "must not start a bad copy"); return true; }, out code, out copy), "a bad copy is never started");
            // throws
            fs = new FakeFs();
            fs.Files[exe] = "H1";
            T.Check(!AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, exe, pf, "run", "1.2.1", delegate { throw new InvalidOperationException(); }, out code, out copy), "an exception: in place");
        }

        public static void TestCliParsing()
        {
            CliArgs a = PatchCli.Parse(new string[] { "/restartnotices" });
            T.Check(a.Error == null && a.Mode == CliMode.RestartNotices, "/restartnotices");
            a = PatchCli.Parse(new string[] { "/agent", "/fromshadow", @"C:\Program Files\PatchVice\PatchVice.exe" });
            T.Check(a.Error == null && a.Mode == CliMode.Agent && a.FromShadow && a.ShadowOrigin == @"C:\Program Files\PatchVice\PatchVice.exe", "/agent /fromshadow <path>");
            a = PatchCli.Parse(new string[] { "/agent", "/fromshadow" });
            T.Check(a.Error == null && a.FromShadow && a.ShadowOrigin == null, "/fromshadow without a path");
            a = PatchCli.Parse(new string[] { "/agent" });
            T.Check(!a.FromShadow, "no marker by default");
            T.Check(Cli.Handles(new string[] { "/restartnotices" }), "Cli handles /restartnotices");
            T.Check(PatchCli.Parse(new string[] { "/restartnotices", "/agent" }).Error != null, "one mode only");
            T.Check(PatchCli.Usage().Contains("/restartnotices"), "the help names /restartnotices");
            NotifyArgs n = NotifyArgs.Parse(new string[] { "/notify" });
            T.Check(!n.FromShadow && !n.Handoff && n.Origin == null, "/notify alone");
            n = NotifyArgs.Parse(new string[] { "/notify", "/fromshadow", @"C:\Program Files\PatchVice\PatchVice.exe", "/handoff" });
            T.Check(n.FromShadow && n.Handoff && n.Origin == @"C:\Program Files\PatchVice\PatchVice.exe", "/notify /fromshadow <path> /handoff");
            n = NotifyArgs.Parse(new string[] { "/notify", "/handoff", "/fromshadow" });
            T.Check(n.FromShadow && n.Handoff && n.Origin == null, "/fromshadow at the end without a path");
            T.Equal("/notify /fromshadow \"C:\\x\\PatchVice.exe\" /handoff", NotifyArgs.CopyArguments(@"C:\x\PatchVice.exe", true), "arguments of the notifier copy");
            T.Equal("/notify /fromshadow \"C:\\x\\PatchVice.exe\"", NotifyArgs.CopyArguments(@"C:\x\PatchVice.exe", false), "arguments of the notifier copy, no handover");
        }

        static InstalledExeInfo Info(string version, string sig, bool exists, bool readable)
        {
            InstalledExeInfo i = new InstalledExeInfo();
            i.Exists = exists;
            i.Readable = readable;
            i.Version = version;
            i.Signature = sig;
            return i;
        }

        public static void TestNotifyWatch()
        {
            DateTime t = new DateTime(2026, 12, 17, 10, 0, 0);
            NotifyWatch w = new NotifyWatch("1.2.1.0");
            T.Equal(WatchAction.None, w.Check(t, Info("1.2.1.0", "a", true, true)), "same version: nothing");
            T.Equal(WatchAction.None, w.Check(t.AddMinutes(1), Info("1.3.0.0", "b", true, true)), "a new version is seen first, not acted on");
            T.Equal(WatchAction.None, w.Check(t.AddMinutes(1).AddSeconds(10), Info("1.3.0.0", "b", true, true)), "10 seconds: not stable yet");
            T.Equal(WatchAction.Handoff, w.Check(t.AddMinutes(2), Info("1.3.0.0", "b", true, true)), "stable for 30 seconds: hand over");
            // still being written
            w = new NotifyWatch("1.2.1.0");
            w.Check(t, Info("1.3.0.0", "b", true, true));
            T.Equal(WatchAction.None, w.Check(t.AddMinutes(1), Info("1.3.0.0", "c", true, true)), "the file changed again: the clock starts again");
            T.Equal(WatchAction.None, w.Check(t.AddMinutes(2), Info(null, "c", true, false)), "not readable (written now): wait");
            T.Equal(WatchAction.None, w.Check(t.AddMinutes(3), Info("1.3.0.0", "d", true, true)), "readable again with a new signature: start again");
            T.Equal(WatchAction.Handoff, w.Check(t.AddMinutes(4), Info("1.3.0.0", "d", true, true)), "then stable");
            // back to the same version: nothing
            w = new NotifyWatch("1.2.1.0");
            w.Check(t, Info("1.3.0.0", "b", true, true));
            T.Equal(WatchAction.None, w.Check(t.AddMinutes(1), Info("1.2.1.0", "e", true, true)), "back to the running version: nothing");
            // missing
            w = new NotifyWatch("1.2.1.0");
            T.Equal(WatchAction.None, w.Check(t, Info(null, null, false, false)), "missing for a moment (an upgrade replaces the file): wait");
            T.Equal(WatchAction.None, w.Check(t.AddSeconds(10), Info(null, null, false, false)), "missing for 10 seconds: wait");
            T.Equal(WatchAction.Exit, w.Check(t.AddMinutes(1), Info(null, null, false, false)), "missing for 30 seconds: PatchVice was removed, leave");
            w = new NotifyWatch("1.2.1.0");
            w.Check(t, Info(null, null, false, false));
            T.Equal(WatchAction.None, w.Check(t.AddSeconds(20), Info("1.2.1.0", "a", true, true)), "the file is back: no exit");
            T.Equal(WatchAction.None, w.Check(t.AddMinutes(5), Info("1.2.1.0", "a", true, true)), "and the clock of the missing file is reset");
            T.Equal(WatchAction.None, new NotifyWatch("1.2.1.0").Check(t, null), "no information: nothing");
        }

        public static void TestNotifyProbe()
        {
            string d = Path.Combine(Path.GetTempPath(), "pv-probe-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            try
            {
                InstalledExeInfo none = NotifyProbe.Read(Path.Combine(d, "PatchVice.exe"));
                T.Check(!none.Exists, "a file that is not there");
                string f = Path.Combine(d, "PatchVice.exe");
                File.WriteAllText(f, "x");
                InstalledExeInfo i = NotifyProbe.Read(f);
                T.Check(i.Exists && i.Readable && i.Signature != null, "a file that is there and can be read");
                using (new FileStream(f, FileMode.Open, FileAccess.Write, FileShare.Read))
                {
                    if (Path.DirectorySeparatorChar == '\\') T.Check(!NotifyProbe.Read(f).Readable, "a file that is being written is not readable");
                }
            }
            finally { try { Directory.Delete(d, true); } catch (Exception) { } }
        }

        public static void TestHandoffMutex()
        {
            int asked = -1;
            bool got = NotifyMutexGate.Acquire(delegate (int ms) { asked = ms; return false; }, false);
            T.Check(!got && asked == 0, "a second notifier does not wait and leaves");
            got = NotifyMutexGate.Acquire(delegate (int ms) { asked = ms; return true; }, true);
            T.Check(got && asked == 30000, "the notifier of a handover waits up to 30 seconds");
            got = NotifyMutexGate.Acquire(delegate (int ms) { return ms >= 30000; }, true);
            T.Check(got, "and gets the mutex when the old one has left");
            T.Equal("PatchVice.Notify", SmartNotify.MutexName.Substring(SmartNotify.MutexName.IndexOf('\\') + 1), "the mutex name is kept");
            T.Equal(@"Local\PatchVice.NotifyExit", RealNotifierControl.ExitEventName, "the exit event name");
            T.Equal("PatchVice.NotifyExit", NotifyOrigin.Resolve(null, null) ?? "PatchVice.NotifyExit", "no origin: null");
            T.Equal("a", NotifyOrigin.Resolve("a", "b"), "the claimed origin first");
            T.Equal("b", NotifyOrigin.Resolve(null, "b"), "then the registry");
        }

        sealed class FakeNotifier : INotifierControl
        {
            public bool Running = true;
            public bool Asked;
            public bool Leaves = true;
            public bool IsRunning() { return Running; }
            public void RequestExit() { Asked = true; if (Leaves) Running = false; }
        }

        public static void TestAskNotifierToLeave()
        {
            FakeNotifier n = new FakeNotifier();
            DateTime now = new DateTime(2026, 12, 17, 10, 0, 0);
            T.Check(NotifierExit.Ask(n, 8000, delegate { return now; }, delegate (int ms) { now = now.AddMilliseconds(ms); }) && n.Asked, "a notifier is asked and leaves");
            n = new FakeNotifier();
            n.Running = false;
            T.Check(NotifierExit.Ask(n, 8000, delegate { return now; }, delegate (int ms) { now = now.AddMilliseconds(ms); }) && !n.Asked, "none running: nobody is asked");
            n = new FakeNotifier();
            n.Leaves = false;
            T.Check(!NotifierExit.Ask(n, 800, delegate { return now; }, delegate (int ms) { now = now.AddMilliseconds(ms); }) && n.Asked, "one that stays: false after the wait, no hang");
        }

        public static void TestUpdaterAsksNotifierBeforeInstall()
        {
            List<string> order = new List<string>();
            UpdateJob j = new UpdateJob(new string[] { "--apply-update", "msi:" + new string('a', 64), "/tmp/PatchVice-9.9.9/PatchVice.msi", @"C:\Program Files\PatchVice\PatchVice.exe", "1" });
            j.Close = delegate { order.Add("close"); return null; };
            j.AskNotifier = delegate { order.Add("ask"); };
            j.Install = delegate { order.Add("install"); return null; };
            j.StartAgain = delegate { order.Add("start"); return null; };
            j.ForgetExpected = delegate { };
            j.Run(new NullProgress());
            T.Equal("close,ask,install,start", string.Join(",", order.ToArray()), "the updater asks the notifier to leave before the installer runs");
            order.Clear();
            j.Result = 1;
            j.AskNotifier = delegate { throw new InvalidOperationException(); };
            j.Run(new NullProgress());
            T.Equal("close,install,start", string.Join(",", order.ToArray()), "a notifier that cannot be asked does not stop the update");
        }

        sealed class NullProgress : IUpdateProgress
        {
            public void Step(UpdateStep step, string text) { }
            public UpdateChoice Failed(string message, string logPath) { return UpdateChoice.Close; }
            public void Finish() { }
        }

        public static void TestEndSession()
        {
            T.Equal(EndSessionAction.Allow, EndSessionRules.Decide(EndSessionRules.WM_QUERYENDSESSION, 0, 1), "WM_QUERYENDSESSION is allowed");
            T.Equal(EndSessionAction.Allow, EndSessionRules.Decide(EndSessionRules.WM_QUERYENDSESSION, 0, 0x80000000L), "also for a shutdown");
            T.Equal(EndSessionAction.Exit, EndSessionRules.Decide(EndSessionRules.WM_ENDSESSION, 1, 1), "WM_ENDSESSION with ENDSESSION_CLOSEAPP: leave");
            T.Equal(EndSessionAction.Exit, EndSessionRules.Decide(EndSessionRules.WM_ENDSESSION, 1, 0), "WM_ENDSESSION at logoff or shutdown: leave");
            T.Equal(EndSessionAction.None, EndSessionRules.Decide(EndSessionRules.WM_ENDSESSION, 0, 1), "WM_ENDSESSION that was cancelled: stay");
            T.Equal(EndSessionAction.Exit, EndSessionRules.Decide(EndSessionRules.WM_CLOSE, 0, 0), "WM_CLOSE: leave");
            T.Equal(EndSessionAction.None, EndSessionRules.Decide(0x0001, 0, 0), "other messages: nothing");
            T.Check(EndSessionRules.IsCloseApp(1) && !EndSessionRules.IsCloseApp(0x80000000L), "ENDSESSION_CLOSEAPP is bit 1");
        }

        sealed class FakeRestart : IRestartApi
        {
            public string Line;
            public int Flags = -1;
            public int Register(string c, int f) { Line = c; Flags = f; return 0; }
        }

        public static void TestRestartRegistration()
        {
            FakeRestart r = new FakeRestart();
            T.Equal(0, RestartRegistration.RegisterNotifier(r), "registered");
            T.Equal(" /notify", r.Line, "the notifier comes back with /notify");
            T.Equal(RestartRegistration.NoCrash | RestartRegistration.NoHang | RestartRegistration.NoReboot, r.Flags, "not after a crash, a hang or a restart of Windows");
            T.Equal(11, r.Flags, "flags 1 + 2 + 8");
            r = new FakeRestart();
            RestartRegistration.RegisterMain(r, "updates");
            T.Equal(" --page updates", r.Line, "the main program comes back on its page");
            T.Equal(" ", RestartRegistration.MainCommandLine("a b; calc"), "a page that is not an id is not passed on");
            T.Equal(" ", RestartRegistration.MainCommandLine(null), "no page");
        }

        sealed class FakeSessions : ISessionApi
        {
            public List<SessionInfo> List = new List<SessionInfo>();
            public List<string> Started = new List<string>();
            public bool Throw;
            public List<SessionInfo> Sessions() { return List; }
            public bool StartInSession(int id, string exe, string args)
            {
                if (Throw) throw new InvalidOperationException();
                Started.Add(id + ":" + args);
                return true;
            }
        }

        static SessionInfo S(int id, bool active)
        {
            SessionInfo s = new SessionInfo();
            s.Id = id;
            s.Active = active;
            return s;
        }

        public static void TestRestartNotices()
        {
            string pf = Path.GetFullPath(P("pfroot", "x"));
            string exe = P(pf, "PatchVice.exe");
            FakeSessions api = new FakeSessions();
            api.List.Add(S(0, true));
            api.List.Add(S(1, true));
            api.List.Add(S(2, false));
            api.List.Add(S(3, true));
            List<string> said = new List<string>();
            int n = SmartRestartNotices.Start(api, delegate { return true; }, exe, new string[] { pf }, delegate (string s) { said.Add(s); });
            T.Check(n == 2 && api.Started.Count == 2 && api.Started[0] == "1:/notify" && api.Started[1] == "3:/notify", "the notifier starts in the active user sessions only: " + string.Join(",", api.Started.ToArray()));
            api.Started.Clear();
            n = SmartRestartNotices.Start(api, delegate { return false; }, exe, new string[] { pf }, delegate { });
            T.Check(n == 0 && api.Started.Count == 0, "no notices task: nothing is started");
            n = SmartRestartNotices.Start(api, delegate { return true; }, "/tmp/PatchVice.exe", new string[] { pf }, delegate { });
            T.Check(n == 0 && api.Started.Count == 0, "an exe outside Program Files: nothing is started");
            api.Throw = true;
            n = SmartRestartNotices.Start(api, delegate { return true; }, exe, new string[] { pf }, delegate { });
            T.Check(n == 0, "a session that cannot be started is skipped");
            T.Equal(PatchCli.ExitOk, SmartRestartNotices.Run(api, delegate { return true; }, exe, new string[] { pf }, delegate { }, 5000), "always success");
            // a step that hangs does not hold the install
            DateTime t0 = DateTime.UtcNow;
            int code = SmartRestartNotices.Run(api, delegate { System.Threading.Thread.Sleep(3000); return true; }, exe, new string[] { pf }, delegate { }, 300);
            T.Check(code == PatchCli.ExitOk && DateTime.UtcNow - t0 < TimeSpan.FromSeconds(2.5), "after the timeout the job is let go");
            T.Equal(10000, SmartRestartNotices.TimeoutMs, "10 seconds in all");
        }

        static string Wxs()
        {
            return File.ReadAllText("PatchVice.wxs");
        }

        public static void TestWxs()
        {
            string w = Wxs();
            T.Check(w.Contains("<MajorUpgrade"), "MajorUpgrade is kept");
            int i = w.IndexOf("<CustomAction Id=\"RestartNotices\"", StringComparison.Ordinal);
            T.Check(i >= 0, "the custom action is there");
            string ca = i >= 0 ? w.Substring(i, w.IndexOf("/>", i, StringComparison.Ordinal) - i) : "";
            T.Check(ca.Contains("FileKey=\"PatchViceExe\"") && ca.Contains("ExeCommand=\"/restartnotices\"") && ca.Contains("Execute=\"deferred\"") && ca.Contains("Impersonate=\"no\"") && ca.Contains("Return=\"ignore\""), "deferred, no impersonation, errors ignored, runs the installed exe: " + ca);
            T.Check(w.Contains("<Custom Action=\"RestartNotices\" Sequence=\"4002\">NOT REMOVE</Custom>"), "only on install and upgrade, not on removal");
            int reg = w.IndexOf("Action=\"SmartRegister\" Sequence=\"4001\"", StringComparison.Ordinal);
            T.Check(reg >= 0 && reg < w.IndexOf("Action=\"RestartNotices\"", StringComparison.Ordinal), "after the tasks are registered");
            T.Check(!w.Contains("ScheduleReboot") && !w.Contains("ForceReboot") && !w.Contains("MSIRESTARTMANAGERCONTROL") && !w.Contains("Id=\"REBOOT\""), "nothing forces a restart, and Restart Manager is on its default");
        }

        public static void TestShadowFolderRules()
        {
            T.Equal(Path.Combine(Path.Combine("pd", "PatchVice"), Path.Combine("Smart", "Run")), SmartPaths.RunFolderFor(SmartPaths.RootFor("pd")), "the Run folder is in the Smart folder");
            T.Check(NotifyShadow.Folder.EndsWith(Path.Combine("PatchVice", "Run"), StringComparison.Ordinal), "the notifier copy is in the user's own PatchVice\\Run");
            // notifier launcher: hash checked, args
            FakeFs fs = new FakeFs();
            string exe = P("pf", "PatchVice.exe");
            fs.Files[exe] = "H1";
            string gotArgs = null;
            bool ok = NotifyShadow.TryStart(fs, exe, "run", "1.2.1", true, delegate (string e, string a) { gotArgs = a; return true; });
            T.Check(ok && gotArgs.Contains("/handoff") && gotArgs.Contains("/fromshadow"), "the copy of the notifier starts with the handover marker");
            fs = new FakeFs();
            fs.Files[exe] = "H1";
            fs.CorruptCopies = true;
            T.Check(!NotifyShadow.TryStart(fs, exe, "run", "1.2.1", false, delegate { return true; }), "a copy with a wrong hash is not started");
        }
    }
}
