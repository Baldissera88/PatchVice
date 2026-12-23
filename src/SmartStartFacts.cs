namespace PatchVice
{
    using System;
    using System.Diagnostics;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // 1.5.1: when PatchVice Service, the PC and this session started, for the "Starting" row of the tray notifier. Each fact that
    // cannot be read stays unknown, and the row then reads as before.
    public static class SmartStartFacts
    {
        // The process id of the running service, 0 when it is not installed or does not run.
        public static Func<int> ServicePid = delegate { return new SvcServicePid().Pid(); };
        // Users can read the service log; the process of a service may not give them its start time.
        public static Func<string> ServiceLog = delegate { return Path.Combine(ProgramDataAcl.Logs, SvcConfig.LogName); };
        // The time since Windows started, in milliseconds.
        public static Func<int> Uptime = delegate { return Environment.TickCount; };
        public static Func<DateTime?> SessionStart = ExplorerStart;

        const int TailBytes = 64 * 1024;
        static readonly Regex RxStarted = new Regex(@"<!\[LOG\[PatchVice Service [^\]]{0,40}? started\.[^\]]{0,80}\]LOG\]!><time=""(\d\d:\d\d:\d\d)\.\d{1,3}[+-]\d{1,4}"" date=""(\d{1,2}-\d{1,2}-\d{4})""", RegexOptions.CultureInvariant);

        public static void Fill(SmartVersionView v, DateTime now)
        {
            if (v == null) return;
            try { v.ServiceRunning = ServicePid() != 0; }
            catch (Exception) { v.ServiceRunning = false; }
            if (!v.ServiceRunning) return;
            try
            {
                v.ServiceStarted = LastServiceStart(Tail(ServiceLog()));
                // The counter turns negative after 24 days, so then it says nothing.
                int up = Uptime();
                if (up >= 0) v.Booted = now.AddMilliseconds(-up);
            }
            catch (Exception) { }
            try { v.SessionStarted = SessionStart(); }
            catch (Exception) { }
        }

        // The time of the last "PatchVice Service <version> started." line, or null.
        public static DateTime? LastServiceStart(string log)
        {
            if (string.IsNullOrEmpty(log)) return null;
            DateTime? found = null;
            foreach (Match m in RxStarted.Matches(log))
            {
                DateTime t;
                if (DateTime.TryParseExact(m.Groups[2].Value + " " + m.Groups[1].Value, "M-d-yyyy HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out t)) found = t;
            }
            return found;
        }

        static string Tail(string file)
        {
            if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete))
            {
                if (fs.Length > TailBytes) fs.Position = fs.Length - TailBytes;
                byte[] b = new byte[TailBytes];
                int n = 0, got;
                while (n < b.Length && (got = fs.Read(b, n, b.Length - n)) > 0) n += got;
                return Encoding.UTF8.GetString(b, 0, n);
            }
        }

        // The desktop of this session: the oldest explorer.exe in it.
        static DateTime? ExplorerStart()
        {
            int session;
            using (Process me = Process.GetCurrentProcess()) session = me.SessionId;
            DateTime? first = null;
            foreach (Process p in Process.GetProcessesByName("explorer"))
                using (p)
                {
                    try
                    {
                        if (p.SessionId == session && (!first.HasValue || p.StartTime < first.Value)) first = p.StartTime;
                    }
                    catch (Exception) { }
                }
            return first;
        }
    }
}
