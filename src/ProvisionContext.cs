namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;

    // What provisioning mode asks of Windows. Tests give fakes; ProvisionWindows.cs is the real one.
    public interface IProvisionSystem
    {
        bool IsAdmin { get; }
        // The known folder C:\ProgramData.
        string ProgramData { get; }
        DateTime Now { get; }
        DateTime? LastBoot { get; }
        bool? RebootPending { get; }
        bool DirectoryExists(string path);
        bool FileExists(string path);
        // HKLM values; null when the key or value is missing.
        object HklmValue(string subKey, string name);
        bool HklmKeyExists(string subKey);
        string[] HklmSubKeys(string subKey);
        void WriteRecord(Dictionary<string, object> values);
        void CopyFile(string from, string to);
    }

    // The task sequence environment (Microsoft.SMS.TSEnvironment, late bound). Null when there is none.
    public interface ITsEnvironment
    {
        string Get(string name);
        void Set(string name, string value);
    }

    // Where this run happens. The /provision switch decides to run; this only chooses the logs and explains the run in the log.
    public sealed class ProvisionContext
    {
        public const string EspSetupKey = @"SOFTWARE\Microsoft\Windows\Autopilot\EnrollmentStatusTracking\Device\Setup";
        public const string EnrollmentsKey = @"SOFTWARE\Microsoft\Enrollments";
        public const string MiniNtKey = @"SYSTEM\CurrentControlSet\Control\MiniNT";
        public const string LogName = "PatchVice-Provision.log";

        // The Enrollment Status Page is probably running (the tracking key exists and provisioning is not completed).
        public bool Esp;
        public bool EspSetupKeyFound;
        public bool HasProvisioningCompleted;
        public bool FirstSyncPending;
        public bool ImeLogsFolder;
        public bool Osd;
        public bool WinPe;
        public string OsdLogFolder;
        public string ImeLogs;
        public string ProgramDataLogs;

        public string Name
        {
            get { return WinPe ? "Windows PE" : Osd ? "Task sequence" : Esp ? "Enrollment Status Page" : "Standalone"; }
        }

        public static ProvisionContext Detect(IProvisionSystem sys, ITsEnvironment ts)
        {
            ProvisionContext c = new ProvisionContext();
            string pd = sys.ProgramData;
            c.ImeLogs = WinPath.Combine(WinPath.Combine(WinPath.Combine(pd, "Microsoft"), "IntuneManagementExtension"), "Logs");
            c.ProgramDataLogs = WinPath.Combine(WinPath.Combine(pd, "PatchVice"), "Logs");
            c.ImeLogsFolder = Safe(delegate { return sys.DirectoryExists(c.ImeLogs); });
            c.EspSetupKeyFound = Safe(delegate { return sys.HklmKeyExists(EspSetupKey); });
            object done = Value(sys, EspSetupKey, "HasProvisioningCompleted");
            c.HasProvisioningCompleted = IsTrue(done);
            c.FirstSyncPending = FirstSyncPending_(sys);
            c.Esp = c.EspSetupKeyFound && !c.HasProvisioningCompleted;
            if (ts != null)
            {
                string inPe = Get(ts, "_SMSTSInWinPE");
                c.Osd = true;
                c.WinPe = string.Equals(inPe, "true", StringComparison.OrdinalIgnoreCase);
                string log = Get(ts, "_SMSTSLogPath");
                if (!string.IsNullOrEmpty(log)) c.OsdLogFolder = log.Trim().Trim('"');
            }
            if (Safe(delegate { return sys.HklmKeyExists(MiniNtKey); })) c.WinPe = true;
            return c;
        }

        // The log files of a run, the first is the main one. /log replaces the default main file.
        public List<string> LogFiles(string logArg)
        {
            List<string> l = new List<string>();
            string main = !string.IsNullOrEmpty(logArg) ? logArg : WinPath.Combine(ImeLogsFolder ? ImeLogs : ProgramDataLogs, LogName);
            l.Add(main);
            if (Osd && !WinPe && !string.IsNullOrEmpty(OsdLogFolder))
            {
                string copy = WinPath.Combine(OsdLogFolder, LogName);
                if (!string.Equals(copy, main, StringComparison.OrdinalIgnoreCase)) l.Add(copy);
            }
            return l;
        }

        static bool FirstSyncPending_(IProvisionSystem sys)
        {
            try
            {
                string[] ids = sys.HklmSubKeys(EnrollmentsKey);
                if (ids == null) return false;
                foreach (string id in ids)
                {
                    object v = sys.HklmValue(EnrollmentsKey + "\\" + id + "\\FirstSync", "IsSyncDone");
                    if (v != null && !IsTrue(v)) return true;
                }
            }
            catch (Exception) { }
            return false;
        }

        static object Value(IProvisionSystem sys, string key, string name)
        {
            try { return sys.HklmValue(key, name); }
            catch (Exception) { return null; }
        }

        static bool IsTrue(object v)
        {
            if (v == null) return false;
            if (v is int) return (int)v != 0;
            if (v is uint) return (uint)v != 0;
            if (v is long) return (long)v != 0;
            string s = v.ToString().Trim();
            return s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
        }

        static string Get(ITsEnvironment ts, string name)
        {
            try { return ts.Get(name); }
            catch (Exception) { return null; }
        }

        static bool Safe(Func<bool> f)
        {
            try { return f(); }
            catch (Exception) { return false; }
        }
    }

    // The log of a provisioning run: one CMTrace file (InstallLog), copied to the task sequence log folder at the end.
    public sealed class ProvisionLog
    {
        readonly InstallLog main;
        readonly List<string> copies = new List<string>();
        readonly IProvisionSystem sys;
        readonly Action<string> echo;

        public ProvisionLog(List<string> files, IProvisionSystem sys, Action<string> echo)
        {
            main = new InstallLog(files[0]);
            for (int i = 1; i < files.Count; i++) copies.Add(files[i]);
            this.sys = sys;
            this.echo = echo;
        }

        public string FilePath { get { return main.FilePath; } }

        public void Info(string m) { main.Info(m); Echo(m); }
        public void Warn(string m) { main.Warn(m); Echo(m); }
        public void Error(string m) { main.Error(m); Echo(m); }

        void Echo(string m)
        {
            if (echo != null) { try { echo(m); } catch (Exception) { } }
        }

        // The copies in the task sequence log folder. Never throws.
        public void Copy()
        {
            foreach (string c in copies)
            {
                try
                {
                    string dir = WinPath.GetDirectoryName(c);
                    if (!string.IsNullOrEmpty(dir) && !sys.DirectoryExists(dir)) Directory.CreateDirectory(dir);
                    sys.CopyFile(main.FilePath, c);
                }
                catch (Exception) { }
            }
        }
    }
}
