namespace PatchVice.Tests
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;

    // Run from a copy, seen from the side of privilege: an elevated process never starts a file of the user's folder, a copy is held
    // from the check to the start, a claimed origin is checked, the self-delete cannot be steered, the updater helper of an elevated
    // window is in the admin folder.
    public static class CopySafetyTests
    {
        static string Sha(string content)
        {
            using (SHA256 s = SHA256.Create()) return ShadowRules.Hex(s.ComputeHash(Encoding.UTF8.GetBytes(content)));
        }

        // A file system that holds files: what Hold returns is what is on disk at that moment (Swap changes it first, as malware at the
        // user's level would right after the copy was checked).
        sealed class HoldFs : IShadowFs, IShadowHold
        {
            public Dictionary<string, string> Files = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string SwapPath, SwapTo;
            public bool Held, HoldFails;
            public bool PrepareFolder(string dir) { return true; }
            public bool Exists(string f) { return Files.ContainsKey(f); }
            public string Hash(string f) { string c; return Files.TryGetValue(f, out c) ? Sha(c) : null; }
            public bool CopyTo(string s, string t) { if (!Files.ContainsKey(s)) return false; Files[t] = Files[s]; return true; }
            public bool Replace(string t, string target) { Files[target] = Files[t]; Files.Remove(t); return true; }
            public bool Delete(string f) { Files.Remove(f); return true; }
            public List<string> Names(string dir)
            {
                List<string> l = new List<string>();
                foreach (string k in Files.Keys) if (Path.GetDirectoryName(k) == dir) l.Add(Path.GetFileName(k));
                return l;
            }
            public bool OwnerTrusted(string f) { return true; }
            public Stream Hold(string file)
            {
                if (HoldFails) return null;
                if (SwapPath != null && string.Equals(SwapPath, file, StringComparison.OrdinalIgnoreCase)) Files[file] = SwapTo;
                string c;
                if (!Files.TryGetValue(file, out c)) return null;
                Held = true;
                return new Released(Encoding.UTF8.GetBytes(c), this);
            }
        }

        sealed class Released : MemoryStream
        {
            readonly HoldFs fs;
            public Released(byte[] b, HoldFs fs) : base(b) { this.fs = fs; }
            protected override void Dispose(bool disposing) { fs.Held = false; base.Dispose(disposing); }
        }

        static string P(string a, string b) { return Path.Combine(a, b); }
        static readonly string Root = Path.GetFullPath(P("pfroot", "y"));
        static readonly string[] Pf = { Root };

        public static void TestElevatedWindowNeverUsesTheUserFolder()
        {
            T.Equal("user", ShadowSafety.AppCopyFolder(false, "user", "admin", false), "not elevated: the user's own folder");
            T.Equal("admin", ShadowSafety.AppCopyFolder(true, "user", "admin", true), "elevated: the admin folder");
            T.Equal(null, ShadowSafety.AppCopyFolder(true, "user", "admin", false), "elevated and the admin folder is not safe: in place, never the user's folder");
            T.Equal(null, ShadowSafety.AppCopyFolder(true, "user", null, true), "elevated without an admin folder: in place");
            T.Check(ShadowSafety.NotifierMayCopy(false) && !ShadowSafety.NotifierMayCopy(true), "an elevated notifier is not copied to the user's folder");
            string admin = Path.GetFullPath("adminrun");
            string user = Path.GetFullPath("userrun");
            T.Check(ShadowSafety.IsMisplacedElevatedCopy(true, P(user, "PatchVice-app-1.2.6.exe"), admin), "an elevated copy in the user's folder is refused");
            T.Check(ShadowSafety.IsMisplacedElevatedCopy(true, P(user, "PatchVice-notify-1.2.6.exe"), admin), "also the notifier");
            T.Check(!ShadowSafety.IsMisplacedElevatedCopy(true, P(admin, "PatchVice-app-1.2.6.exe"), admin), "an elevated copy in the admin folder runs");
            T.Check(!ShadowSafety.IsMisplacedElevatedCopy(false, P(user, "PatchVice-app-1.2.6.exe"), admin), "not elevated: the user's folder is fine");
            T.Check(!ShadowSafety.IsMisplacedElevatedCopy(true, P(Root, "PatchVice.exe"), admin), "the installed exe is no copy");
            T.Check(!ShadowSafety.IsElevated() || Path.DirectorySeparatorChar == '\\', "elevation is a Windows matter");
        }

        public static void TestAdminFolderAccessRules()
        {
            const int write = 0x2, append = 0x4, readExec = 0x1 | 0x8 | 0x20 | 0x80 | 0x20000, full = 0x1F01FF, genericWrite = 0x40000000, writeDac = 0x40000;
            T.Check(ShadowSafety.IsAdminOwner("S-1-5-18") && ShadowSafety.IsAdminOwner("S-1-5-32-544") && ShadowSafety.IsAdminOwner(ProgramDataAcl.TrustedInstallerSid), "SYSTEM, Administrators and TrustedInstaller own the admin folder");
            T.Check(!ShadowSafety.IsAdminOwner("S-1-5-21-1-2-3-1001"), "the administrator's own account is not enough: the same user at the user's level is that owner too");
            T.Check(!ShadowSafety.IsAdminOwner(null), "no owner");
            T.Check(!ShadowSafety.LetsOthersChange("S-1-5-18", full, true) && !ShadowSafety.LetsOthersChange("S-1-5-32-544", full, true), "SYSTEM and Administrators may change it");
            T.Check(!ShadowSafety.LetsOthersChange("S-1-5-32-545", readExec, true), "Users may read");
            T.Check(ShadowSafety.LetsOthersChange("S-1-5-32-545", write, true) && ShadowSafety.LetsOthersChange("S-1-5-32-545", append, true), "Users may not make files");
            T.Check(ShadowSafety.LetsOthersChange("S-1-5-11", genericWrite, true), "a generic write of an inherit-only entry counts");
            T.Check(ShadowSafety.LetsOthersChange("S-1-5-21-1-2-3-1001", writeDac, true), "changing the access counts");
            T.Check(!ShadowSafety.LetsOthersChange("S-1-5-32-545", full, false), "a deny entry is no problem");
            T.Check(!ShadowSafety.LetsOthersChange(ShadowSafety.CreatorOwnerSid, full, true), "CREATOR OWNER is whoever may make files there");
        }

        public static void TestCopyIsHeldFromCheckToStart()
        {
            string exe = P(Root, "PatchVice.exe");
            HoldFs fs = new HoldFs();
            fs.Files[exe] = "good";
            bool heldAtStart = false;
            string copy;
            T.Check(AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { heldAtStart = fs.Held; return true; }, out copy), "a good copy starts");
            T.Check(heldAtStart && !fs.Held, "the copy is held while the process starts, and let go after");
            // swapped after Prepare checked it, before the start
            fs = new HoldFs();
            fs.Files[exe] = "good";
            fs.SwapPath = P("run", "PatchVice-app-1.2.6.exe");
            fs.SwapTo = "evil";
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { T.Check(false, "a swapped copy must not start"); return true; }, out copy), "a copy swapped before the hold is never started");
            fs = new HoldFs();
            fs.Files[exe] = "good";
            fs.HoldFails = true;
            T.Check(!AppShadow.TryRelaunch(fs, new string[0], exe, Pf, "run", "1.2.6", delegate { return true; }, out copy), "a copy that cannot be held is not started");
            // the notifier and the agent too
            fs = new HoldFs();
            fs.Files[exe] = "good";
            fs.SwapPath = P("run", "PatchVice-notify-1.2.6.exe");
            fs.SwapTo = "evil";
            T.Check(!NotifyShadow.TryStart(fs, exe, "run", "1.2.6", false, delegate { return true; }), "the notifier: a swapped copy is not started");
            fs = new HoldFs();
            fs.Files[exe] = "good";
            fs.SwapPath = P("run", "PatchVice-agent-1.2.6.exe");
            fs.SwapTo = "evil";
            int code;
            T.Check(!AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, exe, Pf, "run", "1.2.6", delegate { return true; }, out code, out copy), "the agent: a swapped copy is not started");
            fs = new HoldFs();
            fs.Files[exe] = "good";
            heldAtStart = false;
            T.Check(AgentShadow.TryRelaunch(fs, new string[] { "/agent" }, exe, Pf, "run", "1.2.6", delegate { heldAtStart = fs.Held; return true; }, out code, out copy) && heldAtStart, "the agent's copy is held while it starts");
        }

        public static void TestRealHoldBlocksWritesButNotReads()
        {
            string dir = Path.Combine(Path.GetTempPath(), "pv-hold-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            try
            {
                string f = Path.Combine(dir, "PatchVice-app-1.2.6.exe");
                File.WriteAllText(f, "x");
                using (Stream h = new RealShadowFs().Hold(f))
                {
                    T.Check(h != null, "the file is held");
                    T.Check(ShadowRules.HashFile(f) != null, "it can still be read (Windows can start it)");
                    if (Path.DirectorySeparatorChar == '\\')
                    {
                        bool blocked = false;
                        try { using (new FileStream(f, FileMode.Open, FileAccess.Write, FileShare.ReadWrite)) { } }
                        catch (IOException) { blocked = true; }
                        T.Check(blocked, "nobody can write it while it is held");
                    }
                }
            }
            finally { try { Directory.Delete(dir, true); } catch (Exception) { } }
        }

        public static void TestClaimedOriginIsChecked()
        {
            string copy = P("run", "PatchVice-app-1.2.6.exe");
            string inst = P(Root, "PatchVice.exe");
            T.Equal(inst, ShadowRules.ValidOrigin(copy, inst, Pf, inst), "the installed exe of the registry");
            T.Equal(inst, ShadowRules.ValidOrigin(copy, inst, Pf, null), "under Program Files without a registry value");
            T.Equal(null, ShadowRules.ValidOrigin(copy, "/tmp/evil/PatchVice.exe", Pf, null), "/fromshadow outside Program Files is ignored");
            T.Equal(null, ShadowRules.ValidOrigin(copy, P(P(Root, "Other"), "PatchVice.exe"), Pf, inst), "under Program Files but not the installed one: ignored");
            T.Equal(null, ShadowRules.ValidOrigin(copy, inst, new string[0], inst), "no Program Files: nothing is trusted");
            T.Equal(inst, ShadowRules.ResolveOrigin(copy, "/tmp/evil/PatchVice.exe", Pf, inst), "a bad claim falls back to the registry");
            T.Equal(null, ShadowRules.ResolveOrigin(inst, inst, Pf, inst), "a process that is no copy has no origin");
            T.Equal(null, ShadowRules.ResolveOrigin(copy, "/tmp/evil/PatchVice.exe", Pf, null), "no registry and a bad claim: no origin");
        }

        public static void TestSelfDeleteCommandCannotBeSteered()
        {
            string sys = @"C:\Windows\System32";
            string path = @"C:\Users\Jens & Co\AppData\Local\PatchVice\Run\PatchVice-app-1.2.6.exe";
            string a = ShadowCleanup.SelfDeleteArguments(sys, path);
            T.Check(a != null, "a user name with & is fine: " + a);
            if (a == null) return;
            T.Check(a.StartsWith("/d /v:off /c \"", StringComparison.Ordinal), "no AutoRun of the registry, no delayed expansion: " + a);
            T.Check(a.Contains("\"" + sys + "\\PING.EXE\" -n 4 127.0.0.1"), "ping by its full path: " + a);
            T.Check(a.Contains("del /f /q \"" + path + "\""), "the path is in quotes, & is plain text there: " + a);
            T.Check(a.EndsWith("\"\"", StringComparison.Ordinal) && a.IndexOf("/c \"\"", StringComparison.Ordinal) > 0, "one more pair of quotes around the whole command for cmd /c: " + a);
            T.Check(ShadowCleanup.SelfDeleteArguments(sys, @"C:\Users\%USERNAME%\PatchVice-app-1.2.6.exe") == null, "% is expanded by cmd even in quotes: not run");
            T.Check(ShadowCleanup.SelfDeleteArguments(sys, @"C:\x\PatchVice.exe") == null, "only a copy");
            T.Check(ShadowCleanup.SelfDeleteArguments(sys, @"relative\PatchVice-app-1.2.6.exe") == null, "only a full path");
            T.Check(ShadowCleanup.SelfDeleteArguments(null, path) == null, "no system folder: nothing");
        }

        public static void TestUpdaterHelperOfAnElevatedWindow()
        {
            T.Equal("work", Updates.HelperFolder(false, "work", "admin", false), "not elevated: the work folder, as before");
            T.Equal("admin", Updates.HelperFolder(true, "work", "admin", true), "elevated: the admin folder");
            T.Equal(null, Updates.HelperFolder(true, "work", "admin", false), "elevated and no safe folder: no helper (Windows Installer directly)");
            T.Check(Updates.IsAdminHelperName("PatchVice-updater-" + Guid.NewGuid().ToString("N") + ".exe"), "the name of the helper in the admin folder");
            T.Check(!Updates.IsAdminHelperName("PatchVice-updater.exe") && !Updates.IsAdminHelperName("PatchVice-updater-x.exe") && !Updates.IsAdminHelperName("PatchVice.exe"), "nothing else");
            T.Check(UpdateJob.StartsNotices(true, true, false), "a helper at the user's level starts the notices again");
            T.Check(!UpdateJob.StartsNotices(true, true, true), "an elevated helper does not start the notifier (the MSI does it with the user's token)");
            T.Check(!UpdateJob.StartsNotices(false, true, false) && !UpdateJob.StartsNotices(true, false, false), "only after an MSI, with the exe there");
        }

        public static void TestAdminCopiesCleanup()
        {
            HoldFs fs = new HoldFs();
            string run = "adminrun2";
            string helper = "PatchVice-updater-" + Guid.NewGuid().ToString("N") + ".exe";
            foreach (string n in new string[] { "PatchVice-agent-1.2.5.exe", "PatchVice-app-1.2.6.exe", helper, "readme.txt", "PatchVice-notify-1.2.6.exe" })
                fs.Files[P(run, n)] = "x";
            int removed = ShadowCleanup.RemoveAdminCopies(fs, run);
            List<string> left = fs.Names(run);
            left.Sort(StringComparer.Ordinal);
            T.Check(removed == 3, "agent, window and updater copies go: " + removed);
            T.Equal("PatchVice-notify-1.2.6.exe,readme.txt", string.Join(",", left.ToArray()), "nothing else");
            string user = Path.GetFullPath("u1"), admin = Path.GetFullPath("a1");
            T.Equal(user, ShadowCleanup.FolderOf(P(user, "PatchVice-app-1.2.6.exe"), user, admin), "a copy of the user's folder");
            T.Equal(admin, ShadowCleanup.FolderOf(P(admin, "PatchVice-app-1.2.6.exe"), user, admin), "a copy of the admin folder");
            T.Equal(null, ShadowCleanup.FolderOf(P(Root, "PatchVice-app-1.2.6.exe"), user, admin), "elsewhere: nothing");
        }

        public static void TestProgramDataIsNotTakenFromTheEnvironment()
        {
            string was = Environment.GetEnvironmentVariable("ProgramData");
            string evil = Path.Combine(Path.GetTempPath(), "pv-evil-programdata");
            try
            {
                Environment.SetEnvironmentVariable("ProgramData", evil);
                T.Check(!ProgramDataAcl.Root.StartsWith(evil, StringComparison.OrdinalIgnoreCase), "%ProgramData% of the user is not used: " + ProgramDataAcl.Root);
                T.Check(!SmartPaths.Root.StartsWith(evil, StringComparison.OrdinalIgnoreCase) && !SmartPaths.RunFolder.StartsWith(evil, StringComparison.OrdinalIgnoreCase), "nor for the Smart folders");
                T.Equal(ProgramDataAcl.RootFor(null), ProgramDataAcl.Root, "the known folder");
            }
            finally { Environment.SetEnvironmentVariable("ProgramData", was); }
            if (Path.DirectorySeparatorChar == '\\')
            {
                string pfWas = Environment.GetEnvironmentVariable("ProgramFiles");
                try
                {
                    Environment.SetEnvironmentVariable("ProgramFiles", evil);
                    foreach (string p in AppShadow.ProgramFilesFolders())
                        T.Check(!p.StartsWith(evil, StringComparison.OrdinalIgnoreCase), "%ProgramFiles% of the user is not trusted: " + p);
                }
                finally { Environment.SetEnvironmentVariable("ProgramFiles", pfWas); }
            }
        }

        public static void TestJoinArgsForTheInstalledExe()
        {
            T.Equal("\"--page\" \"smart\" \"C:\\a b\\x.json\"", AppShadowRules.JoinArgs(new string[] { "--page", "smart", "", @"C:\a b\x.json" }), "each argument quoted");
            T.Equal("", AppShadowRules.JoinArgs(null), "none");
        }
    }
}
