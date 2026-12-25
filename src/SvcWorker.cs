namespace PatchVice
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Runtime.InteropServices;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using System.Threading;

    // Starts the agent. Real: "<InstallDir>\PatchVice.exe /agent" as a child, no window (it hands over to its admin shadow copy itself).
    public interface ISvcAgent
    {
        bool IsRunning();
        bool Start(out string error);
    }

    public sealed class SvcAgentProcess : ISvcAgent
    {
        readonly string exe;
        readonly string[] programFiles;
        Process child;

        public SvcAgentProcess(string exe, string[] programFiles)
        {
            this.exe = exe;
            this.programFiles = programFiles;
        }

        public bool IsRunning()
        {
            try { return child != null && !child.HasExited; }
            catch (Exception) { return false; }
        }

        public bool Start(out string error)
        {
            error = null;
            if (IsRunning()) { error = "The agent is still running."; return false; }
            if (!SvcTrayRules.IsSafeExe(exe, programFiles)) { error = exe + " is not under Program Files."; return false; }
            if (!File.Exists(exe)) { error = exe + " was not found."; return false; }
            try
            {
                ProcessStartInfo psi = new ProcessStartInfo(exe, "/agent");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                psi.WorkingDirectory = Path.GetDirectoryName(exe);
                if (child != null) child.Dispose();
                child = Process.Start(psi);
                return child != null;
            }
            catch (Exception ex) { error = ex.Message; return false; }
        }
    }

    // The log of the service, in the CMTrace line format: %ProgramData%\PatchVice\Logs\Service.log. About 1 MB, then the old file is kept as .old.
    public sealed class SvcLog
    {
        readonly string path;
        readonly object gate = new object();
        InstallLog log;
        public const long MaxBytes = 1024 * 1024;

        public SvcLog(string folder)
        {
            path = Path.Combine(folder, SvcConfig.LogName);
        }

        public string FilePath { get { return path; } }

        public void Write(string message)
        {
            try
            {
                lock (gate)
                {
                    Rotate();
                    if (log == null) log = new InstallLog(path);
                    log.Info(message);
                }
            }
            catch (Exception) { }
        }

        void Rotate()
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (fi.Exists && fi.Length > MaxBytes)
                {
                    string old = path + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(path, old);
                }
            }
            catch (Exception) { }
        }
    }

    // The daily time of the scheduler, kept in %ProgramData%\PatchVice\Smart\service.json (SYSTEM and Administrators only).
    public sealed class SvcFileStore : ISvcStore
    {
        readonly string path;

        public SvcFileStore(string path) { this.path = path; }

        public int? LoadDailyMinutes()
        {
            try
            {
                FileInfo fi = new FileInfo(path);
                if (!fi.Exists || fi.Length > 4096) return null;
                bool complete;
                System.Collections.Generic.Dictionary<string, object> d = Json.Parse(File.ReadAllText(path), out complete) as System.Collections.Generic.Dictionary<string, object>;
                long? m = complete ? Json.Long(Json.Get(d, "dailyMinutes")) : null;
                return m.HasValue && m.Value >= 0 && m.Value <= SvcSchedule.DailyMaxMinutes ? (int?)m.Value : null;
            }
            catch (Exception) { return null; }
        }

        public void SaveDailyMinutes(int minutes)
        {
            JsonWriter w = new JsonWriter(true);
            w.Begin(null).Num("dailyMinutes", (long)SvcSchedule.ClampMinutes(minutes)).End();
            SafeIo.WriteAtomic(path, new System.Text.UTF8Encoding(false).GetBytes(w.ToString() + "\n"));
        }
    }

    // What the pipe asks of the service: the status, a run now, and the choice file of the caller's user (as the 1.2 files are).
    public sealed class SvcPipeActions : IPipeActions
    {
        readonly SvcWorker worker;
        readonly string usersFolder;
        readonly string statusFile;

        public SvcPipeActions(SvcWorker worker, string usersFolder, string statusFile)
        {
            this.worker = worker;
            this.usersFolder = usersFolder;
            this.statusFile = statusFile;
        }

        public SvcStatus Status() { return worker.Snapshot(); }

        public bool RunNow() { return worker.AskRunNow(); }

        public DateTime? RestartDeadline()
        {
            try
            {
                SmartStatus s = SmartStateStore.LoadStatus(statusFile);
                return s == null ? null : s.RestartDeadline;
            }
            catch (Exception) { return null; }
        }

        public PipeChoiceResult WriteChoice(string sid, string restart, DateTime? until)
        {
            PipeChoiceResult r = new PipeChoiceResult();
            try
            {
                if (!SmartChoiceFile.ValidSid(sid)) { r.Error = "The user could not be identified."; return r; }
                SmartUserState state = new SmartUserState(usersFolder, sid, null);
                bool ok = restart == SmartChoiceRules.RestartNow ? state.ChooseNow() : state.ChooseUntil(restart, until);
                if (!ok) { r.Error = "The choice could not be saved."; return r; }
                GiveToUser(state.Path, sid);
                r.Written = true;
            }
            catch (Exception) { r.Error = "The choice could not be saved."; }
            return r;
        }

        // The file is the user's to change again (the tray writes the same file), as when the user made it. The rule is set through
        // a handle of the file this service just wrote, and only when it is a plain file with one name: a user who could swap the name
        // for a link (or a hard link to a system file) between the write and this call must not get write access to another file.
        static void GiveToUser(string path, string sid)
        {
            if (Path.DirectorySeparatorChar != '\\') return;
            try
            {
                if ((File.GetAttributes(path) & FileAttributes.ReparsePoint) != 0) return;
                using (FileStream fs = new FileStream(path, FileMode.Open, FileSystemRights.ReadPermissions | FileSystemRights.ChangePermissions | FileSystemRights.ReadAttributes,
                    FileShare.Read, 4096, FileOptions.None))
                {
                    ByHandleFileInformation info;
                    if (!GetFileInformationByHandle(fs.SafeFileHandle, out info) || info.NumberOfLinks != 1 || (info.Attributes & (uint)FileAttributes.ReparsePoint) != 0) return;
                    FileSecurity sec = fs.GetAccessControl();
                    sec.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(sid), FileSystemRights.Modify, AccessControlType.Allow));
                    fs.SetAccessControl(sec);
                }
            }
            catch (Exception) { }
        }

        [StructLayout(LayoutKind.Sequential)]
        struct ByHandleFileInformation
        {
            public uint Attributes;
            public uint CreationLow, CreationHigh, AccessLow, AccessHigh, WriteLow, WriteHigh;
            public uint VolumeSerial, SizeHigh, SizeLow, NumberOfLinks, IndexHigh, IndexLow;
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool GetFileInformationByHandle(Microsoft.Win32.SafeHandles.SafeFileHandle file, out ByHandleFileInformation info);
    }

    public sealed class SvcWorkerDeps
    {
        public Func<DateTime> Now = delegate { return DateTime.Now; };
        public Func<bool> SmartEnabled;
        // 1.5 (B2): true when the daily run is needed although Smart updates are off, to fetch the central settings that can
        // turn them on. Null: never.
        public Func<bool> AgentWanted;
        // 1.6.2: why the agent waits because Windows is being set up, or null. Null function: not looked at.
        public Func<string> WindowsSetup;
        public Func<bool> TrayWanted;
        // LockTray: the watchdog brings back a tray that the user ended only when it is on. Null: always (as 1.3.0).
        public Func<bool> TrayLocked;
        public ISvcStore Store;
        public ISvcAgent Agent;
        public ISvcSessionApi Sessions;
        public string TrayExe;
        public string[] ProgramFiles;
        public bool MultiSession;
        public Action<string> Log = delegate (string s) { };
        public string Version = "";
        public Random Random;
        // 1.5 (C): "Check now" from another PC (Smart\run-now.request). Null: not looked for.
        public SvcRunNow RunNow;
    }

    // The service's work: the schedule, the tray starter and the watchdog. OnStart only starts the thread; Stop returns at once.
    public sealed class SvcWorker
    {
        readonly SvcWorkerDeps d;
        readonly SvcSchedState state;
        readonly SvcTrayWatch tray;
        readonly object gate = new object();
        readonly ManualResetEvent stop = new ManualResetEvent(false);
        Thread thread;
        int traysStarted;
        // 1.6.2: the last answer about Windows setup, asked at most every 30 seconds, and the last time it held the agent.
        string setupWhy;
        DateTime? setupAsked, setupHeld;

        public SvcWorker(SvcWorkerDeps deps)
        {
            d = deps;
            DateTime now = d.Now();
            state = SvcSchedule.NewState(now, SvcSchedule.ChooseMinutes(d.Store, d.Random));
            tray = new SvcTrayWatch(d.Sessions, d.TrayExe, d.MultiSession, d.TrayWanted, delegate (string exe) { return SvcTrayRules.IsSafeExe(exe, d.ProgramFiles); }, d.Log);
            tray.Locked = d.TrayLocked;
        }

        public SvcSchedState State { get { return state; } }
        public SvcTrayWatch Tray { get { return tray; } }

        public void Start()
        {
            thread = new Thread(Loop);
            thread.IsBackground = true;
            thread.Name = "PatchVice service";
            thread.Start();
        }

        // Signals the loop and waits a moment for it; never for a running agent.
        public void Stop(int waitMs)
        {
            stop.Set();
            Thread t = thread;
            if (t != null) t.Join(waitMs);
        }

        public void OnSessionChange(int reason, int sessionId)
        {
            tray.OnSessionChange(reason, sessionId, d.Now());
        }

        public void OnResume()
        {
            lock (gate) SvcSchedule.Resumed(state, d.Now());
            d.Log("The PC woke from sleep.");
        }

        // From the pipe (an administrator). False when Smart updates are off or the agent runs.
        public bool AskRunNow()
        {
            bool enabled = Enabled();
            lock (gate)
            {
                if (!enabled || d.Agent.IsRunning()) return false;
                SvcSchedule.AskRunNow(state);
                return true;
            }
        }

        public SvcStatus Snapshot()
        {
            SvcStatus s = new SvcStatus();
            s.Version = d.Version;
            s.SmartEnabled = Enabled();
            s.AgentRunning = d.Agent.IsRunning();
            lock (gate)
            {
                s.LastRun = state.LastRun;
                s.NextRun = SvcSchedule.Next(state, d.Now());
                s.TraysStarted = traysStarted;
            }
            return s;
        }

        bool Enabled()
        {
            try { return d.SmartEnabled != null && d.SmartEnabled(); }
            catch (Exception) { return false; }
        }

        bool AgentWanted()
        {
            try { return d.AgentWanted != null && d.AgentWanted(); }
            catch (Exception) { return false; }
        }

        void Loop()
        {
            d.Log("PatchVice Service " + d.Version + " started. Daily run " + SvcSchedule.DailyTime(d.Now(), state.DailyMinutes).ToString("HH:mm") + ".");
            try { tray.Seed(d.Now()); } catch (Exception) { }
            while (!stop.WaitOne(2000))
            {
                try { Step(); }
                catch (Exception ex) { d.Log("A step failed: " + ex.Message); }
            }
            d.Log("PatchVice Service stopped.");
        }

        // 1.6.2: true while Windows is being set up, and for a while after it (WindowsSetup.SettleMinutes).
        bool WaitsForSetup(DateTime now)
        {
            if (d.WindowsSetup == null) return false;
            if (!setupAsked.HasValue || now < setupAsked.Value || now >= setupAsked.Value.AddSeconds(30))
            {
                setupAsked = now;
                try { setupWhy = d.WindowsSetup(); }
                catch (Exception) { setupWhy = null; }
            }
            if (setupWhy != null)
            {
                if (!setupHeld.HasValue) d.Log("Smart updates wait: " + setupWhy + ".");
                setupHeld = now;
                return true;
            }
            if (!setupHeld.HasValue) return false;
            // A clock that was set back must not make the wait longer.
            if (now >= setupHeld.Value && now < setupHeld.Value.AddMinutes(WindowsSetup.SettleMinutes)) return true;
            setupHeld = null;
            d.Log("Windows is set up. Smart updates start.");
            return false;
        }

        // One pass: the tray, then the schedule. Public for tests.
        public void Step()
        {
            DateTime now = d.Now();
            int n = tray.Tick(now);
            if (n > 0) lock (gate) traysStarted += n;
            bool running = d.Agent.IsRunning();
            // 1.5 (C): an administrator asked from another PC.
            // 1.5 review: one answer for both uses, and a PC that waits for its central settings can be asked to check too.
            bool wanted = Enabled() || AgentWanted();
            // 1.6.2: what is due, also a "Check now", stays due until Windows is set up.
            if (wanted && !running && WaitsForSetup(now)) return;
            if (d.RunNow != null && d.RunNow.Check(now, wanted, running, d.Log)) lock (gate) SvcSchedule.AskRunNow(state);
            SvcTrigger t;
            lock (gate) t = SvcSchedule.Due(state, now, wanted, running); // 1.5 (B2)
            if (t == SvcTrigger.None) return;
            string error;
            if (d.Agent.Start(out error))
            {
                lock (gate) SvcSchedule.Started(state, now);
                d.Log("Started the agent (" + t + ").");
            }
            else
            {
                // Try again in 10 minutes rather than every pass. The trigger counts as served (a Startup or Daily trigger would
                // otherwise stay due and be tried, and logged, every 2 seconds); the 2-hour rule brings the retry.
                lock (gate)
                {
                    SvcSchedule.Started(state, now);
                    state.LastRun = now.AddMinutes(10 - SvcSchedule.EveryMinutes);
                    state.RunNowAsked = false;
                }
                d.Log("The agent could not be started (" + t + "): " + error);
            }
        }
    }
}
