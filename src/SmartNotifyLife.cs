namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Threading;
    using System.Windows.Forms;

    // How the notifier (PatchVice.exe /notify) lives next to updates of PatchVice: it runs from a copy, watches the installed file,
    // hands over to the new version, leaves when Windows asks it to, and leaves when the updater asks it to.

    // /notify [/fromshadow <installed exe>] [/handoff]
    public sealed class NotifyArgs
    {
        public bool FromShadow;
        public bool Handoff;
        public string Origin;

        public static NotifyArgs Parse(string[] args)
        {
            NotifyArgs a = new NotifyArgs();
            if (args == null) return a;
            for (int i = 0; i < args.Length; i++)
            {
                string t = (args[i] ?? "").Trim();
                if (t.Length == 0) continue;
                if (!t.StartsWith("/", StringComparison.Ordinal) && !t.StartsWith("-", StringComparison.Ordinal)) continue;
                string body = t.TrimStart('-', '/');
                string name = body;
                string inline = null;
                int cut = body.IndexOfAny(new char[] { '=', ':' });
                if (cut >= 0) { inline = body.Substring(cut + 1); name = body.Substring(0, cut); }
                name = name.ToLowerInvariant();
                if (name == "fromshadow")
                {
                    a.FromShadow = true;
                    if (inline == null && i + 1 < args.Length)
                    {
                        string next = (args[i + 1] ?? "").Trim();
                        if (next.Length > 0 && !next.StartsWith("/", StringComparison.Ordinal) && !next.StartsWith("-", StringComparison.Ordinal)) inline = args[++i];
                    }
                    if (!string.IsNullOrWhiteSpace(inline)) a.Origin = inline.Trim();
                }
                else if (name == "handoff") a.Handoff = true;
            }
            return a;
        }

        // The arguments the launcher gives the copy.
        public static string CopyArguments(string origin, bool handoff)
        {
            return "/notify " + ShadowRules.FromShadowSwitch + " " + Updates.Quote(origin) + (handoff ? " " + ShadowRules.HandoffSwitch : "");
        }
    }

    public enum WatchAction { None, Handoff, Exit }

    public sealed class InstalledExeInfo
    {
        public bool Exists;
        public bool Readable;
        public string Version;
        // Something that changes when the file changes (size and time).
        public string Signature;
    }

    // Decides, once a minute, what the notifier does about the installed PatchVice.exe: nothing while it is the same version or
    // still being replaced, a handover when a new version has been stable for 30 seconds, and leaving when the file has been gone
    // for 30 seconds (PatchVice was removed).
    public sealed class NotifyWatch
    {
        public static readonly TimeSpan Stable = TimeSpan.FromSeconds(30);

        readonly string running;
        string lastSignature;
        DateTime? changedSince;
        DateTime? missingSince;

        public NotifyWatch(string runningVersion)
        {
            running = runningVersion;
        }

        public WatchAction Check(DateTime now, InstalledExeInfo info)
        {
            if (info == null) return WatchAction.None;
            if (!info.Exists)
            {
                changedSince = null;
                lastSignature = null;
                if (!missingSince.HasValue) missingSince = now;
                return now - missingSince.Value >= Stable ? WatchAction.Exit : WatchAction.None;
            }
            missingSince = null;
            if (!info.Readable || string.IsNullOrEmpty(info.Version) || string.IsNullOrEmpty(running))
            {
                changedSince = null;
                lastSignature = null;
                return WatchAction.None;
            }
            if (string.Equals(info.Version, running, StringComparison.OrdinalIgnoreCase))
            {
                changedSince = null;
                lastSignature = null;
                return WatchAction.None;
            }
            if (!changedSince.HasValue || lastSignature != info.Signature)
            {
                lastSignature = info.Signature;
                changedSince = now;
                return WatchAction.None;
            }
            return now - changedSince.Value >= Stable ? WatchAction.Handoff : WatchAction.None;
        }
    }

    public static class NotifyProbe
    {
        // The four numbers of the file version, or null.
        public static string VersionOf(string path)
        {
            try
            {
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(path);
                return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart;
            }
            catch (Exception) { return null; }
        }

        // What is at the path now. Readable means it can be opened for reading while nobody writes to it.
        public static InstalledExeInfo Read(string path)
        {
            InstalledExeInfo i = new InstalledExeInfo();
            try
            {
                FileInfo f = new FileInfo(path);
                i.Exists = f.Exists;
                if (!i.Exists) return i;
                i.Signature = f.Length + ":" + f.LastWriteTimeUtc.Ticks;
                try
                {
                    using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) { }
                    i.Readable = true;
                }
                catch (IOException) { i.Readable = false; }
                catch (UnauthorizedAccessException) { i.Readable = false; }
                if (i.Readable) i.Version = VersionOf(path);
            }
            catch (Exception) { }
            return i;
        }

        // The installed PatchVice.exe from the registry (HKLM\SOFTWARE\PatchVice, InstallDir), or null.
        public static string InstalledFromRegistry()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey b = Microsoft.Win32.RegistryKey.OpenBaseKey(Microsoft.Win32.RegistryHive.LocalMachine, Microsoft.Win32.RegistryView.Registry64))
                using (Microsoft.Win32.RegistryKey k = b.OpenSubKey(@"SOFTWARE\PatchVice"))
                {
                    string dir = k == null ? null : k.GetValue("InstallDir") as string;
                    return string.IsNullOrWhiteSpace(dir) ? null : Path.Combine(dir.Trim(), "PatchVice.exe");
                }
            }
            catch (Exception) { return null; }
        }
    }

    // The path of the installed exe that a copy watches: the one it was given, else the one of the registry.
    public static class NotifyOrigin
    {
        public static string Resolve(string trustedClaim, string fromRegistry)
        {
            if (!string.IsNullOrEmpty(trustedClaim)) return trustedClaim;
            return string.IsNullOrEmpty(fromRegistry) ? null : fromRegistry;
        }
    }

    // One notifier per session. A handover starts the new notifier while the old one is still leaving, so the new one waits for the
    // mutex for up to 30 seconds; any other start does not wait.
    public static class NotifyMutexGate
    {
        public const int HandoffWaitMs = 30000;

        public static int WaitFor(bool handoff)
        {
            return handoff ? HandoffWaitMs : 0;
        }

        // waitOne gives true when the mutex is now owned (an abandoned one counts as owned).
        public static bool Acquire(Func<int, bool> waitOne, bool handoff)
        {
            return waitOne(WaitFor(handoff));
        }

        // True when a notifier of this session holds the mutex.
        public static bool IsRunning()
        {
            Mutex m;
            try
            {
                if (!Mutex.TryOpenExisting(SmartNotify.MutexName, out m)) return false;
                m.Close();
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    // The messages of Windows when it shuts down, restarts or closes applications (Restart Manager sends ENDSESSION_CLOSEAPP).
    public enum EndSessionAction { None, Allow, Exit }

    public static class EndSessionRules
    {
        public const int WM_CLOSE = 0x0010;
        public const int WM_QUERYENDSESSION = 0x0011;
        public const int WM_ENDSESSION = 0x0016;
        public const long ENDSESSION_CLOSEAPP = 0x1;

        // WM_QUERYENDSESSION: the notifier never holds a shutdown back (Allow, the result is TRUE). WM_ENDSESSION with wParam TRUE (the
        // session ends, or the application is closed for an update) and WM_CLOSE: leave.
        public static EndSessionAction Decide(int msg, long wParam, long lParam)
        {
            if (msg == WM_QUERYENDSESSION) return EndSessionAction.Allow;
            if (msg == WM_ENDSESSION) return wParam != 0 ? EndSessionAction.Exit : EndSessionAction.None;
            if (msg == WM_CLOSE) return EndSessionAction.Exit;
            return EndSessionAction.None;
        }

        public static bool IsCloseApp(long lParam)
        {
            return (lParam & ENDSESSION_CLOSEAPP) != 0;
        }
    }

    // A hidden top level window (a message-only window does not get these messages) that answers Windows.
    public sealed class EndSessionWindow : NativeWindow
    {
        readonly Action leave;
        readonly Action<long> onQuery;

        public EndSessionWindow(Action leave, Action<long> onQuery)
        {
            this.leave = leave;
            this.onQuery = onQuery;
        }

        public void Open()
        {
            CreateParams cp = new CreateParams();
            cp.Caption = "PatchVice";
            CreateHandle(cp);
        }

        protected override void WndProc(ref Message m)
        {
            EndSessionAction a = EndSessionRules.Decide(m.Msg, m.WParam.ToInt64(), m.LParam.ToInt64());
            if (m.Msg == EndSessionRules.WM_QUERYENDSESSION)
            {
                try { if (onQuery != null) onQuery(m.LParam.ToInt64()); }
                catch (Exception) { }
                m.Result = (IntPtr)1;
                return;
            }
            if (a == EndSessionAction.Exit)
            {
                m.Result = IntPtr.Zero;
                try { if (leave != null) leave(); }
                catch (Exception) { }
                return;
            }
            base.WndProc(ref m);
        }
    }

    public interface IRestartApi
    {
        int Register(string commandLine, int flags);
    }

    // RegisterApplicationRestart: after Windows closed the program for an update, it starts it again.
    public static class RestartRegistration
    {
        public const int NoCrash = 1;
        public const int NoHang = 2;
        public const int NoPatch = 4;
        public const int NoReboot = 8;
        public const string NotifierCommandLine = " /notify";

        // Not after a crash or a hang, and not after a restart of Windows (the scheduled task starts it at the next logon).
        public static int NotifierFlags { get { return NoCrash | NoHang | NoReboot; } }

        public static int RegisterNotifier(IRestartApi api)
        {
            return api.Register(NotifierCommandLine, NotifierFlags);
        }

        // The main program: back to the page it showed. Not after a crash or a hang, nor a restart of Windows.
        public static string MainCommandLine(string pageId)
        {
            if (string.IsNullOrEmpty(pageId) || !System.Text.RegularExpressions.Regex.IsMatch(pageId, "^[A-Za-z0-9_-]{1,40}$")) return " ";
            return " --page " + pageId;
        }

        public static int RegisterMain(IRestartApi api, string pageId)
        {
            return api.Register(MainCommandLine(pageId), NotifierFlags);
        }

        public static IRestartApi Real { get { return new WindowsRestartApi(); } }
    }

    sealed class WindowsRestartApi : IRestartApi
    {
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
        static extern int RegisterApplicationRestart(string commandLine, int flags);

        public int Register(string commandLine, int flags)
        {
            try { return RegisterApplicationRestart(commandLine, flags); }
            catch (Exception) { return -1; }
        }
    }

    // Asks the notifier of this session to leave (the updater does this before it starts Windows Installer).
    public interface INotifierControl
    {
        bool IsRunning();
        void RequestExit();
    }

    public sealed class RealNotifierControl : INotifierControl
    {
        public const string ExitEventName = @"Local\PatchVice.NotifyExit";

        public bool IsRunning() { return NotifyMutexGate.IsRunning(); }

        public void RequestExit()
        {
            try
            {
                EventWaitHandle e;
                if (!EventWaitHandle.TryOpenExisting(ExitEventName, System.Security.AccessControl.EventWaitHandleRights.Modify, out e)) return;
                using (e) e.Set();
            }
            catch (Exception) { }
        }
    }

    public static class NotifierExit
    {
        // True when no notifier is left. It waits up to waitMs for it to leave.
        public static bool Ask(INotifierControl c, int waitMs, Func<DateTime> now, Action<int> sleep)
        {
            if (c == null || !c.IsRunning()) return true;
            c.RequestExit();
            DateTime end = now().AddMilliseconds(waitMs);
            while (c.IsRunning())
            {
                if (now() >= end) return false;
                sleep(100);
            }
            return true;
        }

        public static bool AskThisSession()
        {
            try { return Ask(new RealNotifierControl(), 8000, delegate { return DateTime.UtcNow; }, delegate (int ms) { Thread.Sleep(ms); }); }
            catch (Exception) { return false; }
        }
    }

    // The launcher of the notifier: from the installed exe, make the copy in the user's own folder, check its hash, start it, leave.
    public static class NotifyShadow
    {
        public static string Folder
        {
            get { return Path.Combine(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "PatchVice"), "Run"); }
        }

        // True when the copy was started. False: the notifier runs in place, as before.
        public static bool TryStart(IShadowFs fs, string installedExe, string folder, string version, bool handoff, Func<string, string, bool> start)
        {
            try
            {
                string copy = ShadowCopier.Prepare(fs, installedExe, folder, ShadowKind.Notify, version);
                if (copy == null) return false;
                // The hash is checked again right before the start: the folder is the user's own.
                if (fs.Hash(copy) != fs.Hash(installedExe)) return false;
                return start(copy, NotifyArgs.CopyArguments(installedExe, handoff));
            }
            catch (Exception) { return false; }
        }

        public static bool TryStartHere(string installedExe, bool handoff)
        {
            return TryStart(new RealShadowFs(), installedExe, Folder, AppInfo.Version, handoff, delegate (string exe, string args)
            {
                try
                {
                    ProcessStartInfo psi = new ProcessStartInfo(exe, args);
                    psi.UseShellExecute = false;
                    psi.WorkingDirectory = Path.GetDirectoryName(exe);
                    Process p = Process.Start(psi);
                    if (p != null) p.Dispose();
                    return true;
                }
                catch (Exception) { return false; }
            });
        }

        // The notifier hands over: starts the installed exe (which makes a new copy and waits for the mutex), then the old one leaves.
        public static bool StartInstalled(string installedExe)
        {
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(installedExe, "/notify " + ShadowRules.HandoffSwitch);
                psi.UseShellExecute = false;
                psi.WorkingDirectory = Path.GetDirectoryName(installedExe);
                Process p = Process.Start(psi);
                if (p != null) p.Dispose();
                return true;
            }
            catch (Exception) { return false; }
        }
    }
}
