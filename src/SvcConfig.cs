namespace PatchVice
{
    using System;
    using System.Runtime.InteropServices;

    // The values of the Windows service PatchViceSvc. The MSI installs it (PatchVice.wxs); the service sets what the MSI cannot
    // (delayed start, failure actions) with ChangeServiceConfig2 when it starts, and "PatchVice.exe /serviceconfig" does the same by hand.
    public static class SvcConfig
    {
        public const string ServiceName = "PatchViceSvc";
        public const string DisplayName = "PatchVice Service";
        public const string Description = "Runs the PatchVice Smart updates schedule and keeps the PatchVice tray running for signed-in users.";
        public const string ExeName = "PatchViceSvc.exe";
        public const string LogName = "Service.log";

        public const int FailureResetSeconds = 24 * 60 * 60;
        public const int FailureRestartDelayMs = 60 * 1000;
        // Restart after 60 s, twice; then nothing.
        public static readonly int[] FailureActionTypes = { SC_ACTION_RESTART, SC_ACTION_RESTART, SC_ACTION_NONE };
        public static readonly int[] FailureActionDelaysMs = { FailureRestartDelayMs, FailureRestartDelayMs, 0 };
        public const bool DelayedAutoStart = true;

        public const int SC_ACTION_NONE = 0;
        public const int SC_ACTION_RESTART = 1;

        // OnStop signals and returns within this time; it never waits for a running agent.
        public const int StopWaitMs = 5000;
    }

    // Is the service installed on this PC: its key under Services.
    public static class SvcInstall
    {
        // Tests replace it.
        public static Func<bool> Probe = FromRegistry;

        public static bool IsInstalled()
        {
            Func<bool> p = Probe;
            try { return p != null && p(); }
            catch (Exception) { return false; }
        }

        static bool FromRegistry()
        {
            using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\" + SvcConfig.ServiceName))
                return k != null && k.GetValue("ImagePath") != null;
        }
    }

    // ChangeServiceConfig2 for the service: delayed automatic start and the failure actions. Windows only.
    public static class SvcConfigNative
    {
        const uint SC_MANAGER_CONNECT = 0x1;
        const uint SERVICE_CHANGE_CONFIG = 0x2;
        // ChangeServiceConfig2 with SC_ACTION_RESTART in the failure actions needs SERVICE_START on the handle too.
        const uint SERVICE_START = 0x10;
        const int SERVICE_CONFIG_DELAYED_AUTO_START_INFO = 3;
        const int SERVICE_CONFIG_FAILURE_ACTIONS = 2;

        [StructLayout(LayoutKind.Sequential)]
        struct ServiceDelayedAutoStartInfo { public int fDelayedAutostart; }

        [StructLayout(LayoutKind.Sequential)]
        struct ScAction { public int Type; public int Delay; }

        [StructLayout(LayoutKind.Sequential)]
        struct ServiceFailureActions
        {
            public int dwResetPeriod;
            public IntPtr lpRebootMsg;
            public IntPtr lpCommand;
            public int cActions;
            public IntPtr lpsaActions;
        }

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenSCManager(string machine, string database, uint access);

        [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
        static extern IntPtr OpenService(IntPtr manager, string name, uint access);

        [DllImport("advapi32.dll", SetLastError = true, EntryPoint = "ChangeServiceConfig2W")]
        static extern bool ChangeServiceConfig2(IntPtr service, int infoLevel, IntPtr info);

        [DllImport("advapi32.dll", SetLastError = true)]
        static extern bool CloseServiceHandle(IntPtr handle);

        [DllImport("advapi32.dll", SetLastError = true, EntryPoint = "StartServiceW")]
        static extern bool StartService(IntPtr service, int argc, IntPtr argv);

        const int ERROR_SERVICE_ALREADY_RUNNING = 1056;

        // Returns null when it worked, else a sentence.
        public static string Apply()
        {
            IntPtr scm = IntPtr.Zero, svc = IntPtr.Zero;
            try
            {
                scm = OpenSCManager(null, null, SC_MANAGER_CONNECT);
                if (scm == IntPtr.Zero) return "The service manager could not be opened (error " + Marshal.GetLastWin32Error() + ").";
                svc = OpenService(scm, SvcConfig.ServiceName, SERVICE_CHANGE_CONFIG | SERVICE_START);
                if (svc == IntPtr.Zero) return "The service " + SvcConfig.ServiceName + " is not installed or cannot be changed (error " + Marshal.GetLastWin32Error() + ").";
                string problem = null;
                if (!Delayed(svc)) problem = "Delayed start could not be set (error " + Marshal.GetLastWin32Error() + "). ";
                if (!Failure(svc)) problem = (problem ?? "") + "The failure actions could not be set (error " + Marshal.GetLastWin32Error() + "). ";
                // The MSI does not start the service itself, so a service that can't start never fails a silent install.
                if (!StartService(svc, 0, IntPtr.Zero))
                {
                    int e = Marshal.GetLastWin32Error();
                    if (e != ERROR_SERVICE_ALREADY_RUNNING) problem = (problem ?? "") + "The service could not be started (error " + e + ").";
                }
                return problem == null ? null : problem.Trim();
            }
            catch (Exception ex) { return "The service settings could not be set: " + ex.Message; }
            finally
            {
                if (svc != IntPtr.Zero) CloseServiceHandle(svc);
                if (scm != IntPtr.Zero) CloseServiceHandle(scm);
            }
        }

        static bool Delayed(IntPtr svc)
        {
            ServiceDelayedAutoStartInfo d = new ServiceDelayedAutoStartInfo();
            d.fDelayedAutostart = SvcConfig.DelayedAutoStart ? 1 : 0;
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ServiceDelayedAutoStartInfo)));
            try
            {
                Marshal.StructureToPtr(d, p, false);
                return ChangeServiceConfig2(svc, SERVICE_CONFIG_DELAYED_AUTO_START_INFO, p);
            }
            finally { Marshal.FreeHGlobal(p); }
        }

        static bool Failure(IntPtr svc)
        {
            int n = SvcConfig.FailureActionTypes.Length;
            int sz = Marshal.SizeOf(typeof(ScAction));
            IntPtr actions = Marshal.AllocHGlobal(sz * n);
            IntPtr p = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(ServiceFailureActions)));
            try
            {
                for (int i = 0; i < n; i++)
                {
                    ScAction a = new ScAction();
                    a.Type = SvcConfig.FailureActionTypes[i];
                    a.Delay = SvcConfig.FailureActionDelaysMs[i];
                    Marshal.StructureToPtr(a, new IntPtr(actions.ToInt64() + (long)i * sz), false);
                }
                ServiceFailureActions f = new ServiceFailureActions();
                f.dwResetPeriod = SvcConfig.FailureResetSeconds;
                f.cActions = n;
                f.lpsaActions = actions;
                Marshal.StructureToPtr(f, p, false);
                return ChangeServiceConfig2(svc, SERVICE_CONFIG_FAILURE_ACTIONS, p);
            }
            finally
            {
                Marshal.FreeHGlobal(p);
                Marshal.FreeHGlobal(actions);
            }
        }
    }

    // PatchVice.exe /serviceconfig: sets the same values by hand (administrator), and takes the scheduled tasks of Smart updates away.
    public static class SvcConfigCli
    {
        public static int Run(Action<string> say)
        {
            if (!ProgramDataAcl.IsAdmin()) { say("Setting the service options needs administrator rights."); return PatchCli.ExitFailed; }
            string err = SvcConfigNative.Apply();
            if (err != null) say(err);
            else say("The service " + SvcConfig.ServiceName + " starts with delay and restarts after a failure.");
            // The service runs the schedule: the tasks of an older version would start a second agent. They go also when the options
            // could not be set (the MSI runs this after an upgrade from 1.2, and the service starts the agent either way).
            string left = SvcInstall.IsInstalled() ? SmartTasks.ForThisPc().Unregister() : null;
            if (left != null) say(left);
            return err != null ? PatchCli.ExitFailed : PatchCli.ExitOk;
        }
    }
}
