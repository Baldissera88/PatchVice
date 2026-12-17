namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using System.Threading;

    public sealed class SessionInfo
    {
        public int Id;
        public bool Active;
    }

    public interface ISessionApi
    {
        List<SessionInfo> Sessions();
        // Starts the exe with the arguments in the session of the signed-in user, without waiting. True when it started.
        bool StartInSession(int sessionId, string exe, string arguments);
    }

    // PatchVice.exe /restartnotices, run by the MSI after an install or upgrade (SYSTEM): starts the notifier for the users who are
    // signed in, so that nobody has to sign out and in again after an update. It starts "/notify" in each active session; that start
    // does nothing when the session already has a notifier. It never blocks the install: 10 seconds in all, and the result is success.
    public static class SmartRestartNotices
    {
        public const int TimeoutMs = 10000;

        // Active sessions of users: not session 0 (services), not a disconnected or listening one.
        public static List<int> Pick(IEnumerable<SessionInfo> sessions)
        {
            List<int> r = new List<int>();
            if (sessions == null) return r;
            foreach (SessionInfo s in sessions)
                if (s != null && s.Active && s.Id > 0 && !r.Contains(s.Id)) r.Add(s.Id);
            return r;
        }

        // Returns how many sessions got a notifier start. Nothing is started when the notices task is not registered (Smart updates are off).
        public static int Start(ISessionApi api, Func<bool> noticesRegistered, string exe, string[] programFiles, Action<string> say)
        {
            if (!SmartTasks.IsSafeExePath(exe, programFiles)) { say("PatchVice is not under Program Files: no notices were started."); return 0; }
            if (!noticesRegistered()) { say("Smart updates are not registered: no notices were started."); return 0; }
            int n = 0;
            foreach (int id in Pick(api.Sessions()))
            {
                bool ok = false;
                try { ok = api.StartInSession(id, exe, "/notify"); }
                catch (Exception) { }
                if (ok) n++;
            }
            say(n == 0 ? "No signed-in user needed the notices started." : "Started the notices in " + n + " session(s).");
            return n;
        }

        // The whole job in a worker, so that a slow step cannot hold the install: after the timeout it is let go.
        public static int Run(ISessionApi api, Func<bool> noticesRegistered, string exe, string[] programFiles, Action<string> say, int timeoutMs)
        {
            Thread t = new Thread(delegate ()
            {
                try { Start(api, noticesRegistered, exe, programFiles, say); }
                catch (Exception) { }
            });
            t.IsBackground = true;
            t.Start();
            if (!t.Join(timeoutMs)) say("The notices could not be started in time. They start at the next sign-in.");
            return PatchCli.ExitOk;
        }

        public static int RunHere(Action<string> say)
        {
            List<string> pf = new List<string>();
            foreach (string v in new string[] { "ProgramFiles", "ProgramW6432", "ProgramFiles(x86)" })
            {
                string p = Environment.GetEnvironmentVariable(v);
                if (!string.IsNullOrEmpty(p) && !pf.Contains(p)) pf.Add(p);
            }
            return Run(new WindowsSessions(), delegate { return SmartTasks.ForThisPc().Status().Notices; }, AppInfo.Location, pf.ToArray(), say, TimeoutMs);
        }
    }

    // WTSEnumerateSessions, then WTSQueryUserToken and CreateProcessAsUser (needs SYSTEM).
    sealed class WindowsSessions : ISessionApi
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WtsSessionInfo
        {
            public int SessionId;
            public IntPtr WinStationName;
            public int State;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StartupInfo
        {
            public int cb;
            public string lpReserved;
            public string lpDesktop;
            public string lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInformation
        {
            public IntPtr hProcess, hThread;
            public int dwProcessId, dwThreadId;
        }

        const int WTSActive = 0;
        const uint CREATE_UNICODE_ENVIRONMENT = 0x400;

        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);

        [DllImport("wtsapi32.dll")]
        static extern void WTSFreeMemory(IntPtr memory);

        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSQueryUserToken(int sessionId, out IntPtr token);

        [DllImport("userenv.dll", SetLastError = true)]
        static extern bool CreateEnvironmentBlock(out IntPtr env, IntPtr token, bool inherit);

        [DllImport("userenv.dll", SetLastError = true)]
        static extern bool DestroyEnvironmentBlock(IntPtr env);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool CreateProcessAsUser(IntPtr token, string application, string commandLine, IntPtr processAttributes, IntPtr threadAttributes,
            bool inherit, uint flags, IntPtr env, string directory, ref StartupInfo startup, out ProcessInformation info);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool CloseHandle(IntPtr handle);

        public List<SessionInfo> Sessions()
        {
            List<SessionInfo> r = new List<SessionInfo>();
            IntPtr p;
            int count;
            if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out p, out count)) return r;
            try
            {
                int size = Marshal.SizeOf(typeof(WtsSessionInfo));
                for (int i = 0; i < count; i++)
                {
                    WtsSessionInfo s = (WtsSessionInfo)Marshal.PtrToStructure(new IntPtr(p.ToInt64() + (long)i * size), typeof(WtsSessionInfo));
                    SessionInfo x = new SessionInfo();
                    x.Id = s.SessionId;
                    x.Active = s.State == WTSActive;
                    r.Add(x);
                }
            }
            finally { WTSFreeMemory(p); }
            return r;
        }

        public bool StartInSession(int sessionId, string exe, string arguments)
        {
            IntPtr token;
            if (!WTSQueryUserToken(sessionId, out token)) return false;
            IntPtr env = IntPtr.Zero;
            try
            {
                if (!CreateEnvironmentBlock(out env, token, false)) env = IntPtr.Zero;
                StartupInfo si = new StartupInfo();
                si.cb = Marshal.SizeOf(typeof(StartupInfo));
                si.lpDesktop = @"winsta0\default";
                ProcessInformation pi;
                string cmd = "\"" + exe + "\" " + arguments;
                string dir = System.IO.Path.GetDirectoryName(exe);
                if (!CreateProcessAsUser(token, null, cmd, IntPtr.Zero, IntPtr.Zero, false, CREATE_UNICODE_ENVIRONMENT, env, dir, ref si, out pi)) return false;
                CloseHandle(pi.hProcess);
                CloseHandle(pi.hThread);
                return true;
            }
            finally
            {
                if (env != IntPtr.Zero) DestroyEnvironmentBlock(env);
                CloseHandle(token);
            }
        }
    }
}
