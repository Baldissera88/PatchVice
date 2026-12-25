namespace PatchVice
{
    using System;
    using System.IO;
    using System.ServiceProcess;
    using System.Threading;

    // PatchViceSvc.exe: the Windows service image. All the work is in src/Svc*.cs and src/Pipe*.cs; this class only connects them to the
    // service manager. PatchVice.exe is never held by the service, so an update can replace it.
    public sealed class SvcHost : ServiceBase
    {
        SvcWorker worker;
        PipeNativeServer pipe;
        SvcLog log;

        public SvcHost()
        {
            ServiceName = SvcConfig.ServiceName;
            CanHandleSessionChangeEvent = true;
            CanHandlePowerEvent = true;
            CanStop = true;
            CanPauseAndContinue = false;
            CanShutdown = false;
            AutoLog = false;
        }

        static string InstallDir
        {
            get { return Path.GetDirectoryName(typeof(SvcHost).Assembly.Location); }
        }

        // Returns at once: the work runs in a thread.
        protected override void OnStart(string[] args)
        {
            Thread t = new Thread(delegate () { Begin(); });
            t.IsBackground = true;
            t.Start();
        }

        void Begin()
        {
            try
            {
                SmartPaths.Ensure();
                log = new SvcLog(ProgramDataAcl.Logs);
                string exe = Path.Combine(InstallDir, "PatchVice.exe");
                string[] pf = SvcPrograms.ProgramFiles();
                SvcWorkerDeps d = new SvcWorkerDeps();
                d.SmartEnabled = TrayLockRules.SmartEnabled;
                d.AgentWanted = delegate { return Policy.SettingsFeed != null && !SmartSettingsReader.AnyPolicy(); }; // 1.5 (B2)
                d.WindowsSetup = PatchVice.WindowsSetup.ReasonHere; // 1.6.2
                d.TrayWanted = delegate { return TrayLockRules.TrayWanted(Policy.ServiceTray, TrayLockRules.SmartEnabled(), Policy.LockTrayPolicy); };
                d.TrayLocked = delegate { return Policy.LockTray; };
                d.Store = new SvcFileStore(Path.Combine(SmartPaths.Root, "service.json"));
                d.Agent = new SvcAgentProcess(exe, pf);
                d.Sessions = new SvcWindowsSessions();
                d.TrayExe = exe;
                d.ProgramFiles = pf;
                d.MultiSession = SvcOs.IsMultiSessionHost();
                d.Log = log.Write;
                d.Version = AppInfo.Version;
                d.RunNow = new SvcRunNow(Path.Combine(SmartPaths.Root, SvcRunNow.FileName));   // 1.5 (C)
                worker = new SvcWorker(d);
                string err = SvcConfigNative.Apply();
                if (err != null) log.Write("Service options: " + err);
                pipe = new PipeNativeServer(new SvcPipeActions(worker, SmartPaths.UsersFolder, SmartPaths.StatusFile), log.Write, null);
                pipe.Start();
                worker.Start();
            }
            catch (Exception ex)
            {
                if (log != null) log.Write("The service could not start its work: " + ex.Message);
            }
        }

        // Signals and returns within seconds; a running agent is not waited for.
        protected override void OnStop()
        {
            try { if (pipe != null) pipe.Stop(); }
            catch (Exception) { }
            try { if (worker != null) worker.Stop(1500); }
            catch (Exception) { }
        }

        protected override void OnSessionChange(SessionChangeDescription change)
        {
            try
            {
                if (worker != null) worker.OnSessionChange((int)change.Reason, change.SessionId);
            }
            catch (Exception) { }
            base.OnSessionChange(change);
        }

        protected override bool OnPowerEvent(PowerBroadcastStatus powerStatus)
        {
            try
            {
                if ((powerStatus == PowerBroadcastStatus.ResumeAutomatic || powerStatus == PowerBroadcastStatus.ResumeSuspend) && worker != null) worker.OnResume();
            }
            catch (Exception) { }
            return base.OnPowerEvent(powerStatus);
        }
    }

    public static class SvcPrograms
    {
        public static string[] ProgramFiles()
        {
            System.Collections.Generic.List<string> l = new System.Collections.Generic.List<string>();
            string a = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
            string b = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86);
            if (!string.IsNullOrEmpty(a)) l.Add(a);
            if (!string.IsNullOrEmpty(b) && !l.Contains(b)) l.Add(b);
            return l.ToArray();
        }
    }

    public static class SvcProgram
    {
        public static int Main(string[] args)
        {
            Wiring.UseWindowsSources();
            ServiceBase.Run(new ServiceBase[] { new SvcHost() });
            return 0;
        }
    }
}
