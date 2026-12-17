namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Runtime.InteropServices;
    using System.Text;
    using Microsoft.Win32;

    // The Windows side of the service: sessions, processes and starting the tray with the user's token. Only the logic in
    // SvcSessions.cs is tested; this file is the thin P/Invoke layer.
    public sealed class SvcWindowsSessions : ISvcSessionApi
    {
        [StructLayout(LayoutKind.Sequential)]
        struct WtsSessionInfo { public int SessionId; public IntPtr WinStationName; public int State; }

        [StructLayout(LayoutKind.Sequential)]
        struct WtsProcessInfo { public int SessionId; public int ProcessId; public IntPtr ProcessName; public IntPtr UserSid; }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct StartupInfo
        {
            public int cb;
            public string lpReserved, lpDesktop, lpTitle;
            public int dwX, dwY, dwXSize, dwYSize, dwXCountChars, dwYCountChars, dwFillAttribute, dwFlags;
            public short wShowWindow, cbReserved2;
            public IntPtr lpReserved2, hStdInput, hStdOutput, hStdError;
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ProcessInformation { public IntPtr hProcess, hThread; public int dwProcessId, dwThreadId; }

        const uint CREATE_UNICODE_ENVIRONMENT = 0x400;
        const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;

        [DllImport("wtsapi32.dll", SetLastError = true)]
        static extern bool WTSEnumerateSessions(IntPtr server, int reserved, int version, out IntPtr info, out int count);

        [DllImport("wtsapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool WTSEnumerateProcesses(IntPtr server, int reserved, int version, out IntPtr info, out int count);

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

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern IntPtr OpenProcess(uint access, bool inherit, int pid);

        [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern bool QueryFullProcessImageName(IntPtr process, int flags, StringBuilder name, ref int size);

        public List<SvcSession> Sessions()
        {
            List<SvcSession> r = new List<SvcSession>();
            IntPtr p;
            int count;
            if (!WTSEnumerateSessions(IntPtr.Zero, 0, 1, out p, out count)) return r;
            try
            {
                int size = Marshal.SizeOf(typeof(WtsSessionInfo));
                for (int i = 0; i < count; i++)
                {
                    WtsSessionInfo s = (WtsSessionInfo)Marshal.PtrToStructure(new IntPtr(p.ToInt64() + (long)i * size), typeof(WtsSessionInfo));
                    SvcSession x = new SvcSession();
                    x.Id = s.SessionId;
                    x.State = s.State;
                    r.Add(x);
                }
            }
            finally { WTSFreeMemory(p); }
            return r;
        }

        public List<SvcProc> Processes()
        {
            List<SvcProc> r = new List<SvcProc>();
            IntPtr p;
            int count;
            if (!WTSEnumerateProcesses(IntPtr.Zero, 0, 1, out p, out count)) return r;
            try
            {
                int size = Marshal.SizeOf(typeof(WtsProcessInfo));
                for (int i = 0; i < count; i++)
                {
                    WtsProcessInfo w = (WtsProcessInfo)Marshal.PtrToStructure(new IntPtr(p.ToInt64() + (long)i * size), typeof(WtsProcessInfo));
                    string name = Marshal.PtrToStringUni(w.ProcessName);
                    if (name == null || !name.StartsWith("PatchVice", StringComparison.OrdinalIgnoreCase) || !name.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) continue;
                    SvcProc x = new SvcProc();
                    x.SessionId = w.SessionId;
                    x.Pid = w.ProcessId;
                    x.Name = name;
                    x.Path = ImagePath(w.ProcessId);
                    r.Add(x);
                }
            }
            finally { WTSFreeMemory(p); }
            return r;
        }

        static string ImagePath(int pid)
        {
            IntPtr h = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
            if (h == IntPtr.Zero) return null;
            try
            {
                StringBuilder sb = new StringBuilder(1024);
                int n = sb.Capacity;
                return QueryFullProcessImageName(h, 0, sb, ref n) ? sb.ToString(0, n) : null;
            }
            finally { CloseHandle(h); }
        }

        public bool StartTray(int sessionId, string exe)
        {
            IntPtr token;
            if (!WTSQueryUserToken(sessionId, out token)) return false;
            IntPtr env = IntPtr.Zero;
            try
            {
                // Without the user's block, CREATE_UNICODE_ENVIRONMENT with a null block would give the tray the service's own
                // (SYSTEM) environment: its TEMP, APPDATA and USERPROFILE. No tray is better than one with the wrong profile.
                if (!CreateEnvironmentBlock(out env, token, false)) { env = IntPtr.Zero; return false; }
                StartupInfo si = new StartupInfo();
                si.cb = Marshal.SizeOf(typeof(StartupInfo));
                si.lpDesktop = @"winsta0\default";
                ProcessInformation pi;
                string cmd = "\"" + exe + "\" /notify";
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

    public static class SvcOs
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct OsVersionInfoEx
        {
            public int dwOSVersionInfoSize, dwMajorVersion, dwMinorVersion, dwBuildNumber, dwPlatformId;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)] public string szCSDVersion;
            public ushort wServicePackMajor, wServicePackMinor, wSuiteMask;
            public byte wProductType, wReserved;
        }

        [DllImport("ntdll.dll")]
        static extern int RtlGetVersion(ref OsVersionInfoEx info);

        // 1 workstation, 2 domain controller, 3 server. 1 when it cannot be read (a PC, so the watchdog runs).
        public static int ProductType()
        {
            try
            {
                OsVersionInfoEx v = new OsVersionInfoEx();
                v.dwOSVersionInfoSize = Marshal.SizeOf(typeof(OsVersionInfoEx));
                return RtlGetVersion(ref v) == 0 && v.wProductType != 0 ? v.wProductType : 1;
            }
            catch (Exception) { return 1; }
        }

        public static string EditionId()
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion"))
                    return k == null ? null : k.GetValue("EditionID") as string;
            }
            catch (Exception) { return null; }
        }

        public static bool IsMultiSessionHost()
        {
            return SvcTrayRules.IsMultiSession(ProductType(), EditionId());
        }
    }
}
