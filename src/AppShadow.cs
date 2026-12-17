namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // The app window runs from a copy too, so that an update (MSI by hand, Intune, the updater of the app) can replace the installed
    // PatchVice.exe while a window is open. Where Restart Manager is off (the policy DisableAutomaticApplicationShutdown), Windows
    // Installer cannot close an open window, and a file that is in use is replaced at the next restart only.
    // The rules here are pure; the file work goes through IShadowFs and the start of a process through a function.

    // What was on the command line of the window: the arguments of the user, and /fromshadow "<installed exe>" when a copy was started.
    public sealed class AppLaunch
    {
        public string[] Args = new string[0];
        public bool FromShadow;
        public string Origin;

        public static AppLaunch Parse(string[] args)
        {
            AppLaunch l = new AppLaunch();
            List<string> rest = new List<string>();
            if (args != null)
                for (int i = 0; i < args.Length; i++)
                {
                    string t = (args[i] ?? "").Trim();
                    string body = t.TrimStart('-', '/');
                    bool switchForm = t.StartsWith("/", StringComparison.Ordinal) || t.StartsWith("-", StringComparison.Ordinal);
                    if (switchForm && string.Equals(body, "fromshadow", StringComparison.OrdinalIgnoreCase))
                    {
                        l.FromShadow = true;
                        if (i + 1 < args.Length)
                        {
                            string next = (args[i + 1] ?? "").Trim();
                            if (next.Length > 0 && !next.StartsWith("/", StringComparison.Ordinal) && !next.StartsWith("-", StringComparison.Ordinal)) { l.Origin = next; i++; }
                        }
                        continue;
                    }
                    rest.Add(args[i]);
                }
            l.Args = rest.ToArray();
            return l;
        }
    }

    public enum AppShadowWhy
    {
        // From the installed PatchVice.exe (under Program Files): a copy is made.
        Installed,
        // A command line mode (/scan, /agent, /notify, --apply-update): no window, no copy.
        NotAWindow,
        // This process is a copy already.
        AlreadyCopy,
        // The portable exe (not under Program Files) runs in place.
        Portable,
        // A screenshot run changes nothing.
        Screenshot
    }

    public static class AppShadowRules
    {
        // True for the arguments that do not open the window: the command line modes and the helper of an update.
        public static bool IsNotAWindow(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            if (string.Equals((args[0] ?? "").Trim(), "--apply-update", StringComparison.Ordinal)) return true;
            return Cli.Handles(args);
        }

        public static AppShadowWhy Decide(string[] args, string running, string[] programFiles, bool screenshot)
        {
            if (IsNotAWindow(args)) return AppShadowWhy.NotAWindow;
            if (screenshot) return AppShadowWhy.Screenshot;
            if (ShadowRules.IsRunningCopy(running)) return AppShadowWhy.AlreadyCopy;
            if (!SmartTasks.IsSafeExePath(running, programFiles)) return AppShadowWhy.Portable;
            return AppShadowWhy.Installed;
        }

        public static bool MakesCopy(AppShadowWhy why) { return why == AppShadowWhy.Installed; }

        // The installed exe a copy came from: the one it was given (a copy only, under Program Files and the one the registry names),
        // else the one of the registry.
        public static string Origin(string running, string claimed, string fromRegistry, string[] programFiles)
        {
            return ShadowRules.ResolveOrigin(running, claimed, programFiles, fromRegistry);
        }

        // The arguments of the user, each quoted, for a start of the installed exe.
        public static string JoinArgs(string[] args)
        {
            System.Text.StringBuilder b = new System.Text.StringBuilder();
            if (args != null)
                foreach (string a in args)
                {
                    if (string.IsNullOrWhiteSpace(a)) continue;
                    if (b.Length > 0) b.Append(' ');
                    b.Append(Updates.Quote(a));
                }
            return b.ToString();
        }

        // "1.2.7.0" is shown as "1.2.7".
        public static string ShortVersion(string v)
        {
            if (string.IsNullOrEmpty(v)) return v;
            string t = v.Trim();
            while (t.EndsWith(".0", StringComparison.Ordinal) && t.Split('.').Length > 3) t = t.Substring(0, t.Length - 2);
            return t;
        }
    }

    public static class AppShadow
    {
        public static string Folder { get { return NotifyShadow.Folder; } }

        // Makes (or finds) the copy of the installed exe and starts it with the same arguments plus /fromshadow "<installed exe>". True
        // when the copy was started: this process then exits at once. False on any problem: the window runs in place, as before.
        public static bool TryRelaunch(IShadowFs fs, string[] args, string installedExe, string[] programFiles, string folder, string version,
            Func<string, string, bool> start, out string copyPath)
        {
            copyPath = null;
            try
            {
                if (!SmartTasks.IsSafeExePath(installedExe, programFiles)) return false;
                string copy = ShadowCopier.Prepare(fs, installedExe, folder, ShadowKind.App, version);
                if (copy == null) return false;
                // The copy is held and its hash checked again right before the start.
                if (!ShadowStart.Verified(fs, copy, installedExe, AgentShadow.CopyArguments(args, installedExe), start)) return false;
                copyPath = copy;
                return true;
            }
            catch (Exception) { return false; }
        }

        // The Program Files folders from the known folders and HKLM, not from %ProgramFiles%: a user can set that variable in
        // HKCU\Environment, and an elevated process of that user would then trust a folder the user controls. The variables are used
        // only where Windows gives no known folder (other systems).
        public static string[] ProgramFilesFolders()
        {
            List<string> pf = new List<string>();
            Action<string> add = delegate (string p)
            {
                if (string.IsNullOrWhiteSpace(p)) return;
                string t = p.Trim().TrimEnd('\\', '/');
                if (t.Length == 0) return;
                foreach (string x in pf) if (string.Equals(x, t, StringComparison.OrdinalIgnoreCase)) return;
                pf.Add(t);
            };
            add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles));
            add(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            if (ShadowSafety.IsWindows)
                try
                {
                    using (Microsoft.Win32.RegistryKey b = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                    using (Microsoft.Win32.RegistryKey k = b.OpenSubKey(@"SOFTWARE\Microsoft\Windows\CurrentVersion"))
                        if (k != null)
                        {
                            add(k.GetValue("ProgramFilesDir") as string);
                            add(k.GetValue("ProgramW6432Dir") as string);
                            add(k.GetValue("ProgramFilesDir (x86)") as string);
                        }
                }
                catch (Exception) { }
            if (pf.Count == 0 && !ShadowSafety.IsWindows)
                foreach (string v in new string[] { "ProgramFiles", "ProgramW6432", "ProgramFiles(x86)" }) add(Environment.GetEnvironmentVariable(v));
            return pf.ToArray();
        }

        public static bool StartProcess(string exe, string arguments)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, arguments);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = WinPath.GetDirectoryName(exe);
                Process p = Process.Start(psi);
                if (p == null) return false;
                p.Dispose();
                return true;
            }
            catch (Exception) { return false; }
        }

        // Not elevated: the copy goes to the user's own folder (the same rights as this process). Elevated: only to the admin folder
        // (%ProgramData%\PatchVice\Smart\Run), never the user's folder; when that folder cannot be made safe the window runs in place.
        public static bool TryRelaunchHere(string[] args, bool elevated, out string copyPath)
        {
            copyPath = null;
            try
            {
                bool adminSafe = elevated && ShadowSafety.PrepareAdminFolder();
                string folder = ShadowSafety.AppCopyFolder(elevated, Folder, ShadowSafety.AdminFolder, adminSafe);
                if (folder == null) return false;
                return TryRelaunch(new RealShadowFs(elevated), args, AppInfo.RunningLocation, ProgramFilesFolders(), folder, AppInfo.Version, StartProcess, out copyPath);
            }
            catch (Exception) { return false; }
        }

        // A copy of the user's folder that was started as an administrator: the installed exe is started instead (it makes a copy in the
        // admin folder) and this process leaves before it loads anything more. True when the installed exe was started.
        public static bool StartInstalledInstead(string[] args)
        {
            try
            {
                string installed = NotifyProbe.InstalledFromRegistry();
                if (!SmartTasks.IsSafeExePath(installed, ProgramFilesFolders()) || !File.Exists(installed)) return false;
                return StartProcess(installed, AppShadowRules.JoinArgs(args));
            }
            catch (Exception) { return false; }
        }
    }

    public enum AppInstallState { Current, NewVersion, Uninstalled }

    // What a window that runs from a copy knows about the installed file. Once a minute: the same version watch as the notifier (a new
    // version counts when it has been stable for 30 seconds; the file gone for 30 seconds is an uninstall).
    public sealed class AppVersionWatch
    {
        public const int EverySeconds = 60;

        readonly NotifyWatch watch;
        readonly string running;
        public AppInstallState State { get { return state; } }
        public string NewVersion { get { return newVersion; } }
        AppInstallState state = AppInstallState.Current;
        string newVersion;

        public AppVersionWatch(string runningVersion)
        {
            running = runningVersion;
            watch = new NotifyWatch(runningVersion);
        }

        // True when the state or the new version changed (the window then shows it).
        public bool Check(DateTime now, InstalledExeInfo info)
        {
            AppInstallState was = state;
            string wasVersion = newVersion;
            WatchAction a = watch.Check(now, info);
            if (a == WatchAction.Exit)
            {
                state = AppInstallState.Uninstalled;
                newVersion = null;
            }
            else if (a == WatchAction.Handoff)
            {
                state = AppInstallState.NewVersion;
                newVersion = AppShadowRules.ShortVersion(info.Version);
            }
            else if (info != null && info.Exists && info.Readable && string.Equals(info.Version, running, StringComparison.OrdinalIgnoreCase))
            {
                // The installed file is the running version again (a reinstall of the same version).
                state = AppInstallState.Current;
                newVersion = null;
            }
            return was != state || wasVersion != newVersion;
        }
    }

    // The words of the banner and what the restart does.
    public static class AppRestartRules
    {
        public const string ButtonText = "Restart PatchVice";
        public const string UninstalledText = "PatchVice was uninstalled. Close this window.";
        public const string CopyLine = "Running from a copy so updates never wait for you to close PatchVice";

        public static string NewVersionText(string version)
        {
            return "PatchVice " + version + " is installed. Restart PatchVice to use it.";
        }

        public static string RestartTo(string version)
        {
            return "Restart PatchVice to use " + version;
        }

        // The arguments of the installed exe: back to the page that is open, and the file that is open.
        public static string Arguments(string pageId, string[] paths)
        {
            StringBuilder b = new StringBuilder();
            if (!string.IsNullOrEmpty(pageId) && Regex.IsMatch(pageId, "^[A-Za-z0-9_-]{1,40}$")) b.Append("--page ").Append(pageId);
            foreach (string p in Updates.ReopenArgs(paths))
            {
                if (b.Length > 0) b.Append(' ');
                b.Append(Updates.Quote(p));
            }
            return b.ToString();
        }

        // Starts the installed exe (which makes the copy of the new version). False when nothing is installed to start.
        public static bool Start(Func<string, bool> exists, Func<string, string, bool> start, string installedExe, string pageId, string[] paths)
        {
            if (string.IsNullOrEmpty(installedExe) || !exists(installedExe)) return false;
            return start(installedExe, Arguments(pageId, paths));
        }
    }

    // The copies in the user's own folder (%LocalAppData%\PatchVice\Run) and in the Smart folder (%ProgramData%).
    public static class ShadowCleanup
    {
        // The notifier at its start: the copies of the notifier and of the window that belong to other versions. A copy that is running
        // cannot be deleted and is left.
        public static void CleanOtherVersions(IShadowFs fs, string folder, string version)
        {
            string notify = ShadowRules.CopyName(ShadowKind.Notify, version);
            string app = ShadowRules.CopyName(ShadowKind.App, version);
            if (notify == null || app == null || fs == null || string.IsNullOrEmpty(folder)) return;
            ShadowCopier.Clean(fs, folder, ShadowKind.Notify, notify);
            ShadowCopier.Clean(fs, folder, ShadowKind.App, app);
        }

        // The uninstall (/unregister from the MSI): every copy of the agent in the Smart Run folder. A copy that runs stays.
        public static int RemoveAll(IShadowFs fs, string folder, ShadowKind kind)
        {
            int removed = 0;
            try
            {
                if (fs == null || string.IsNullOrEmpty(folder)) return 0;
                foreach (string n in ShadowRules.StaleNames(fs.Names(folder), kind, null))
                {
                    try { if (fs.Delete(WinPath.Combine(folder, n))) removed++; }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return removed;
        }

        // A copy that sees the installed exe gone: the other copies of its folder, then itself (a running exe cannot delete itself, so a
        // short command does it a moment after the process has ended). Only a file that is named like a copy.
        public static bool AfterUninstall(IShadowFs fs, string folder, string runningPath, Func<string, bool> removeSelf)
        {
            try
            {
                if (fs == null || string.IsNullOrEmpty(folder) || !ShadowRules.IsRunningCopy(runningPath)) return false;
                if (!string.Equals(WinPath.GetDirectoryName(runningPath), folder.TrimEnd('\\', '/'), StringComparison.OrdinalIgnoreCase)) return false;
                RemoveAll(fs, folder, ShadowKind.Notify);
                RemoveAll(fs, folder, ShadowKind.App);
                return removeSelf != null && removeSelf(runningPath);
            }
            catch (Exception) { return false; }
        }

        // The arguments of cmd.exe that wait a few seconds and delete the file, or null. /d: no AutoRun command of the registry (a user
        // can set one in HKCU, and the copy may be elevated); /v:off: ! is plain text; ping by its full path, so no ping.exe of the
        // working folder or of PATH is run. The whole command is in one more pair of quotes, which cmd /c takes off; inside the quotes
        // of the path, & ( ) ^ and spaces are plain text (C:\Users\Jens & Co\...). % is expanded by cmd even in quotes, so such a path
        // is not removed this way.
        public static string SelfDeleteArguments(string systemDir, string path)
        {
            if (!WinPath.IsValid(path) || !WinPath.IsValid(systemDir) || string.IsNullOrEmpty(systemDir)) return null;
            if (!IsFullWindowsPath(path) || !IsFullWindowsPath(systemDir) || !ShadowRules.IsRunningCopy(path.Substring(path.LastIndexOf('\\') + 1))) return null;
            if (path.IndexOf('%') >= 0 || path.IndexOf('"') >= 0 || systemDir.IndexOf('%') >= 0 || systemDir.IndexOf('"') >= 0) return null;
            if (path.IndexOf('\r') >= 0 || path.IndexOf('\n') >= 0) return null;
            string ping = systemDir.TrimEnd('\\') + "\\PING.EXE";
            return "/d /v:off /c \"\"" + ping + "\" -n 4 127.0.0.1 >nul & del /f /q \"" + path + "\"\"";
        }

        // C:\... or \\server\share\...: what cmd needs to find the file wherever it runs.
        static bool IsFullWindowsPath(string p)
        {
            if (string.IsNullOrEmpty(p)) return false;
            if (p.Length >= 3 && char.IsLetter(p[0]) && p[1] == ':' && p[2] == '\\') return true;
            return p.StartsWith("\\\\", StringComparison.Ordinal);
        }

        // Windows: cmd waits a few seconds and deletes the file. Nothing else is run.
        public static bool RemoveSelfLater(string path)
        {
            try
            {
                string system = Environment.GetFolderPath(Environment.SpecialFolder.System);
                string arguments = SelfDeleteArguments(system, path);
                if (arguments == null) return false;
                ProcessStartInfo psi = new ProcessStartInfo(WinPath.Combine(system, "cmd.exe"), arguments);
                psi.WorkingDirectory = system;
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WindowStyle = ProcessWindowStyle.Hidden;
                Process p = Process.Start(psi);
                if (p != null) p.Dispose();
                return true;
            }
            catch (Exception) { return false; }
        }

        // The folder of the running copy: the user's own or the admin folder, else null.
        public static string FolderOf(string running, string userFolder, string adminFolder)
        {
            if (ShadowSafety.InFolder(running, userFolder)) return userFolder;
            if (ShadowSafety.InFolder(running, adminFolder)) return adminFolder;
            return null;
        }

        public static void AfterUninstallHere()
        {
            try
            {
                string running = AppInfo.RunningLocation;
                string folder = FolderOf(running, NotifyShadow.Folder, ShadowSafety.AdminFolder);
                if (folder == null) return;
                bool admin = string.Equals(folder, ShadowSafety.AdminFolder, StringComparison.OrdinalIgnoreCase);
                AfterUninstall(new RealShadowFs(admin), folder, running, RemoveSelfLater);
            }
            catch (Exception) { }
        }

        // The uninstall (/unregister): the copies of the agent, of the window run as administrator and of the updater in the admin folder.
        public static int RemoveAdminCopies(IShadowFs fs, string folder)
        {
            int n = RemoveAll(fs, folder, ShadowKind.Agent) + RemoveAll(fs, folder, ShadowKind.App);
            try
            {
                if (fs == null || string.IsNullOrEmpty(folder)) return n;
                foreach (string name in fs.Names(folder))
                    if (Updates.IsAdminHelperName(name))
                        try { if (fs.Delete(WinPath.Combine(folder, name))) n++; }
                        catch (Exception) { }
            }
            catch (Exception) { }
            return n;
        }
    }

    // The words of /version.
    public static class AppVersionLine
    {
        // "PatchVice 1.2.6 (MSI, C:\Program Files\PatchVice)" or "PatchVice 1.2.6 (portable, C:\Tools\PatchVice)".
        public static string Build(string version, VersionInstallKind kind, string folder)
        {
            return AppInfo.Name + " " + version + " (" + (kind == VersionInstallKind.Msi ? "MSI" : "portable") + (string.IsNullOrEmpty(folder) ? "" : ", " + folder) + ")";
        }

        public static string Here()
        {
            string folder = "";
            try { folder = WinPath.GetDirectoryName(AppInfo.Location) ?? ""; }
            catch (Exception) { }
            VersionInstallKind kind = VersionInstall.Detect(Updates.RegisteredInstallDir, folder,
                Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86));
            return Build(AppInfo.Version, kind, folder);
        }
    }
}
