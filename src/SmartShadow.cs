namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Security.Cryptography;
    using System.Text;
    using System.Text.RegularExpressions;

    public enum ShadowKind { Agent, Notify, App }

    // Shadow copies of PatchVice.exe. The agent (SYSTEM) and the notifier (tray, all day) run from a copy, so that an update
    // (MSI by hand, Intune, the updater of the app) can replace the installed PatchVice.exe while they run.
    // The rules here are pure; the file work goes through IShadowFs.
    public static class ShadowRules
    {
        public const string FromShadowSwitch = "/fromshadow";
        public const string HandoffSwitch = "/handoff";

        public static string Prefix(ShadowKind kind)
        {
            if (kind == ShadowKind.Agent) return "PatchVice-agent-";
            return kind == ShadowKind.Notify ? "PatchVice-notify-" : "PatchVice-app-";
        }

        // A version that is safe in a file name (digits, letters, dots), else null.
        public static string SafeVersion(string version)
        {
            if (version == null) return null;
            string v = version.Trim();
            return Regex.IsMatch(v, "^[0-9A-Za-z][0-9A-Za-z.+_-]{0,31}$") ? v : null;
        }

        // PatchVice-agent-1.2.1.exe, or null for a version that cannot be in a file name.
        public static string CopyName(ShadowKind kind, string version)
        {
            string v = SafeVersion(version);
            return v == null ? null : Prefix(kind) + v + ".exe";
        }

        public static bool IsCopyName(ShadowKind kind, string fileName)
        {
            if (fileName == null) return false;
            string p = Prefix(kind);
            if (!fileName.StartsWith(p, StringComparison.OrdinalIgnoreCase) || !fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) return false;
            string middle = fileName.Substring(p.Length, fileName.Length - p.Length - 4);
            return SafeVersion(middle) != null;
        }

        // True when the file is one of the shadow copies (of any kind): by its name.
        public static bool IsRunningCopy(string path)
        {
            if (string.IsNullOrEmpty(path)) return false;
            string name = Path.GetFileName(path);
            return IsCopyName(ShadowKind.Agent, name) || IsCopyName(ShadowKind.Notify, name) || IsCopyName(ShadowKind.App, name);
        }

        public static bool IsLeftover(ShadowKind kind, string fileName)
        {
            return fileName != null && fileName.StartsWith(Prefix(kind), StringComparison.OrdinalIgnoreCase) && fileName.EndsWith(".tmp", StringComparison.OrdinalIgnoreCase);
        }

        // The files to remove: copies of other versions and the leftovers of a copy that did not finish. Never the one to keep,
        // never a file that is not named like a copy.
        public static List<string> StaleNames(IEnumerable<string> names, ShadowKind kind, string keep)
        {
            List<string> r = new List<string>();
            if (names == null) return r;
            foreach (string n in names)
            {
                if (string.IsNullOrEmpty(n)) continue;
                if (keep != null && string.Equals(n, keep, StringComparison.OrdinalIgnoreCase)) continue;
                if (IsCopyName(kind, n) || IsLeftover(kind, n)) r.Add(n);
            }
            return r;
        }

        // The installed PatchVice.exe that a copy says it came from. Accepted only for a process that runs from a copy, and only for a
        // full path of a file named PatchVice.exe. Else null.
        public static string TrustedOrigin(string runningPath, string claimed)
        {
            if (!IsRunningCopy(runningPath) || string.IsNullOrWhiteSpace(claimed)) return null;
            string c = claimed.Trim();
            try
            {
                if (!Path.IsPathRooted(c) || c.IndexOf("..", StringComparison.Ordinal) >= 0) return null;
                if (!string.Equals(Path.GetFileName(c), "PatchVice.exe", StringComparison.OrdinalIgnoreCase)) return null;
                return Path.GetFullPath(c);
            }
            catch (Exception) { return null; }
        }

        // TrustedOrigin, and the path must be under Program Files and, when the MSI wrote its InstallDir, be the PatchVice.exe there.
        // A copy can be started by anyone with any command line: a claim that fails this is ignored.
        public static string ValidOrigin(string runningPath, string claimed, string[] programFiles, string registryExe)
        {
            string c = TrustedOrigin(runningPath, claimed);
            if (c == null || !SmartTasks.IsSafeExePath(c, programFiles)) return null;
            if (!string.IsNullOrEmpty(registryExe))
            {
                try { if (!string.Equals(c, Path.GetFullPath(registryExe.Trim()), StringComparison.OrdinalIgnoreCase)) return null; }
                catch (Exception) { return null; }
            }
            return c;
        }

        // The installed exe of a copy: a valid claim, else the one of the registry. Null for a process that is not a copy.
        public static string ResolveOrigin(string runningPath, string claimed, string[] programFiles, string registryExe)
        {
            if (!IsRunningCopy(runningPath)) return null;
            return NotifyOrigin.Resolve(ValidOrigin(runningPath, claimed, programFiles, registryExe), registryExe);
        }

        public static string Hex(byte[] hash)
        {
            StringBuilder b = new StringBuilder();
            foreach (byte x in hash) b.Append(x.ToString("x2"));
            return b.ToString();
        }

        // SHA256 of a file, or null when it cannot be read (it is being written, or not there).
        public static string HashFile(string path)
        {
            try
            {
                using (FileStream f = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (SHA256 sha = SHA256.Create())
                    return Hex(sha.ComputeHash(f));
            }
            catch (Exception) { return null; }
        }
    }

    // The file work of a shadow copy; the tests give a fake.
    public interface IShadowFs
    {
        // Makes the folder. False when it is a link or junction, or when a user who is not the owner of the run made it.
        bool PrepareFolder(string dir);
        bool Exists(string file);
        string Hash(string file);
        bool CopyTo(string source, string target);
        bool Replace(string temp, string target);
        bool Delete(string file);
        List<string> Names(string dir);
        // False for a file that someone else than SYSTEM, an administrator or the current user owns.
        bool OwnerTrusted(string file);
    }

    public static class ShadowCopier
    {
        // Makes (or finds) the copy of the installed exe and returns its path. Null on any problem: the caller runs in place.
        // The copy is made under a temporary name, its hash must equal the hash of the installed file, then it gets its final name
        // and is checked once more.
        public static string Prepare(IShadowFs fs, string installedExe, string folder, ShadowKind kind, string version)
        {
            try
            {
                string name = ShadowRules.CopyName(kind, version);
                if (name == null || fs == null || string.IsNullOrEmpty(installedExe) || string.IsNullOrEmpty(folder)) return null;
                if (!fs.PrepareFolder(folder)) return null;
                string want = fs.Hash(installedExe);
                if (want == null) return null;
                Clean(fs, folder, kind, name);
                string target = Path.Combine(folder, name);
                if (fs.Exists(target) && fs.Hash(target) == want && fs.OwnerTrusted(target)) return target;
                string temp = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                if (!fs.CopyTo(installedExe, temp) || fs.Hash(temp) != want)
                {
                    fs.Delete(temp);
                    return null;
                }
                if (fs.Exists(target)) fs.Delete(target);
                if (!fs.Replace(temp, target))
                {
                    fs.Delete(temp);
                    return null;
                }
                if (fs.Hash(target) != want || !fs.OwnerTrusted(target))
                {
                    fs.Delete(target);
                    return null;
                }
                return target;
            }
            catch (Exception) { return null; }
        }

        // Removes the copies of other versions. A copy that is running cannot be deleted; it is tried again at the next run.
        public static void Clean(IShadowFs fs, string folder, ShadowKind kind, string keep)
        {
            try
            {
                foreach (string n in ShadowRules.StaleNames(fs.Names(folder), kind, keep))
                    try { fs.Delete(Path.Combine(folder, n)); }
                    catch (Exception) { }
            }
            catch (Exception) { }
        }
    }

    // The files on disk. The owner rule: SYSTEM, Administrators, TrustedInstaller or the user who runs this are fine. For the admin
    // folder (adminOnly) the user who runs this is not enough, the folder must be one that only administrators can change, and each
    // copy gets the Administrators group as its owner.
    public sealed class RealShadowFs : IShadowFs, IShadowHold
    {
        readonly string me;
        readonly bool adminOnly;

        public RealShadowFs() : this(false) { }

        public RealShadowFs(bool adminOnly)
        {
            this.adminOnly = adminOnly;
            string sid = null;
            try { using (System.Security.Principal.WindowsIdentity id = System.Security.Principal.WindowsIdentity.GetCurrent()) sid = id.User == null ? null : id.User.Value; }
            catch (Exception) { }
            me = sid;
        }

        public bool PrepareFolder(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                if ((File.GetAttributes(dir) & FileAttributes.ReparsePoint) != 0) return false;
                if (adminOnly) return ShadowSafety.IsAdminOnly(dir);
                return OwnerTrusted(dir);
            }
            catch (Exception) { return false; }
        }

        // Read access, and others may only read: nobody can write, rename or delete the file while this is open.
        public Stream Hold(string file)
        {
            try
            {
                if (!OwnerTrusted(file)) return null;
                return new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.Read);
            }
            catch (Exception) { return null; }
        }

        public bool Exists(string file) { return File.Exists(file); }
        public string Hash(string file) { return ShadowRules.HashFile(file); }

        public bool CopyTo(string source, string target)
        {
            try
            {
                using (FileStream i = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read))
                using (FileStream o = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                {
                    byte[] buf = new byte[81920];
                    int n;
                    while ((n = i.Read(buf, 0, buf.Length)) > 0) o.Write(buf, 0, n);
                }
                return true;
            }
            catch (Exception) { return false; }
        }

        public bool Replace(string temp, string target)
        {
            try
            {
                File.Move(temp, target);
            }
            catch (Exception) { return false; }
            if (adminOnly && ShadowSafety.IsWindows)
                try
                {
                    System.Security.AccessControl.FileSecurity o = new System.Security.AccessControl.FileSecurity();
                    o.SetOwner(new System.Security.Principal.SecurityIdentifier(System.Security.Principal.WellKnownSidType.BuiltinAdministratorsSid, null));
                    File.SetAccessControl(target, o);
                }
                catch (Exception) { }
            return true;
        }

        public bool Delete(string file)
        {
            try
            {
                if (File.Exists(file)) File.Delete(file);
                return true;
            }
            catch (Exception) { return false; }
        }

        public List<string> Names(string dir)
        {
            List<string> r = new List<string>();
            try { foreach (string f in Directory.GetFiles(dir)) r.Add(Path.GetFileName(f)); }
            catch (Exception) { }
            return r;
        }

        public bool OwnerTrusted(string path)
        {
            // A link (symbolic link or junction) is never trusted, on any system.
            try { if (File.Exists(path) && (File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return false; }
            catch (Exception) { return false; }
            // Owners are read on Windows only; elsewhere there is nothing to check.
            if (Path.DirectorySeparatorChar != '\\') return true;
            if (adminOnly) return ShadowSafety.IsAdminOwner(SmartPaths.OwnerOf(path));
            return ProgramDataAcl.IsTrustedOwner(SmartPaths.OwnerOf(path), me);
        }
    }

    // The agent: from the installed PatchVice.exe, start the copy with the same arguments and /fromshadow and return at once, so that this process (and the installed
    // exe it holds) is gone while the copy works. The copy takes the mutex, does the cycle and records its result in the status.
    public static class AgentShadow
    {
        // The arguments of the copy: the same as before, then /fromshadow with the path of the installed file.
        public static string CopyArguments(string[] args, string origin)
        {
            StringBuilder b = new StringBuilder();
            if (args != null)
                foreach (string a in args)
                {
                    if (string.IsNullOrWhiteSpace(a)) continue;
                    if (b.Length > 0) b.Append(' ');
                    b.Append(Updates.Quote(a));
                }
            if (b.Length > 0) b.Append(' ');
            b.Append(ShadowRules.FromShadowSwitch).Append(' ').Append(Updates.Quote(origin));
            return b.ToString();
        }

        // True when the copy was started: the launcher then exits with code 0 and does not wait. The launcher never takes the
        // mutex Global\PatchVice.Smart; the copy does, and it ends at once when another cycle runs. False: run in place, as before.
        public static bool TryRelaunch(IShadowFs fs, string[] args, string installedExe, string[] programFiles, string folder, string version,
            Func<string, string, bool> start, out int code, out string copyPath)
        {
            code = 0;
            copyPath = null;
            try
            {
                if (!SmartTasks.IsSafeExePath(installedExe, programFiles)) return false;
                string copy = ShadowCopier.Prepare(fs, installedExe, folder, ShadowKind.Agent, version);
                if (copy == null) return false;
                if (!ShadowStart.Verified(fs, copy, installedExe, CopyArguments(args, installedExe), start)) return false;
                copyPath = copy;
                return true;
            }
            catch (Exception) { return false; }
        }

        public static bool TryRelaunchHere(string[] args, out int code, out string copyPath)
        {
            code = 0;
            copyPath = null;
            try
            {
                if (!ShadowSafety.PrepareAdminFolder()) return false;
                return TryRelaunch(new RealShadowFs(true), args, AppInfo.RunningLocation, AppShadow.ProgramFilesFolders(), SmartPaths.RunFolder, AppInfo.Version,
                    delegate (string exe, string arguments)
                    {
                        ProcessStartInfo psi = new ProcessStartInfo(exe, arguments);
                        psi.UseShellExecute = false;
                        psi.WorkingDirectory = Path.GetDirectoryName(exe);
                        try
                        {
                            Process p = Process.Start(psi);
                            if (p == null) return false;
                            p.Dispose();
                            return true;
                        }
                        catch (Exception) { return false; }
                    }, out code, out copyPath);
            }
            catch (Exception) { return false; }
        }
    }
}
