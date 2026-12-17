namespace PatchVice
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // The log of one install run, in the line format that CMTrace and LogVice read. A password is replaced by **** in every line.
    public sealed class InstallLog
    {
        readonly string path;
        readonly object gate = new object();
        string secret;

        public InstallLog(string path)
        {
            this.path = path;
            try
            {
                string dir = WinPath.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
            }
            catch (Exception) { }
        }

        public string FilePath { get { return path; } }

        // Text to hide in every line from now on (the BIOS password).
        public void SetSecret(string s)
        {
            lock (gate) secret = string.IsNullOrEmpty(s) ? null : s;
        }

        public void Info(string m) { Write(m, 1); }
        public void Warn(string m) { Write(m, 2); }
        public void Error(string m) { Write(m, 3); }

        public static string Format(string message, int type, DateTime now, TimeSpan utcOffset, int thread)
        {
            int bias = -(int)utcOffset.TotalMinutes;
            string b = (bias < 0 ? "-" : "+") + Math.Abs(bias).ToString("000", CultureInfo.InvariantCulture);
            return "<![LOG[" + message + "]LOG]!><time=\"" + now.ToString("HH:mm:ss.fff", CultureInfo.InvariantCulture) + b + "\" date=\""
                + now.ToString("M-d-yyyy", CultureInfo.InvariantCulture) + "\" component=\"PatchVice\" context=\"\" type=\"" + type
                + "\" thread=\"" + thread + "\" file=\"\">";
        }

        void Write(string message, int type)
        {
            try
            {
                string m = message ?? "";
                lock (gate)
                {
                    m = InstallerRules.Mask(m, secret);
                    // One log line per message line, so a log viewer shows each.
                    string[] lines = m.Replace("\r\n", "\n").Split('\n');
                    DateTime now = DateTime.Now;
                    StringBuilder sb = new StringBuilder();
                    foreach (string l in lines)
                        sb.Append(Format(l, type, now, TimeZoneInfo.Local.GetUtcOffset(now), System.Threading.Thread.CurrentThread.ManagedThreadId)).Append("\r\n");
                    File.AppendAllText(path, sb.ToString(), new UTF8Encoding(false));
                }
            }
            catch (Exception) { }
        }
    }
}
