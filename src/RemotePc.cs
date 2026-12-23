namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // The name of another PC, checked before it becomes part of a path.
    public static class RemotePcName
    {
        public const int MaxLength = 253;

        // The name as it goes into \\name\..., or null with the reason. Only ASCII letters, digits, '-' and '.', so the name cannot
        // hold a path, a drive, a wildcard, a device (\\.\ or \\?\) or a second server.
        public static string Check(string given, out string error)
        {
            error = null;
            string n = (given ?? "").Trim();
            if (n.Length == 0) { error = "Type the name of a computer."; return null; }
            if (n.Length > MaxLength) { error = "The name is too long."; return null; }
            foreach (char c in n)
                if (!((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '.'))
                { error = "That is not a computer name."; return null; }
            if (n[0] == '.' || n[0] == '-' || n[n.Length - 1] == '.' || n[n.Length - 1] == '-' || n.Contains("..")) { error = "That is not a computer name."; return null; }
            return n;
        }

        public static bool IsValid(string name)
        {
            string e;
            return name != null && Check(name, out e) == name;
        }

        // "C" for "c", "C:" or "C$". Null for anything but one letter.
        public static string Drive(string given)
        {
            string d = (given ?? "").Trim().TrimEnd(':', '$');
            if (d.Length != 1) return null;
            char c = char.ToUpperInvariant(d[0]);
            return c >= 'A' && c <= 'Z' ? c.ToString() : null;
        }
    }

    public enum RemotePcProblem { None, BadName, NotReachable, AccessDenied, NoPatchVice, SmartOff, StatusTooOld, StatusUnreadable, Failed }

    // What was read from another PC. Everything in it is that PC's data: text to show, never a command.
    public sealed class RemotePc
    {
        public string Name;
        public string Drive = "C";
        public RemotePcProblem Problem;
        // One plain sentence, and what to do. Empty when there is no problem.
        public string Sentence = "";
        public string Todo = "";
        // The Windows error number behind AccessDenied or NotReachable, 0 when not known.
        public int ErrorCode;
        public string Version;
        public SmartStatus Status;
        // status.json as it was read, for the export.
        public string StatusText;
        public List<string> HeldNames = new List<string>();
        public List<HistoryEntry> History = new List<HistoryEntry>();
        public List<string> LogLines = new List<string>();
        // The days that have a report in Smart\Reports ("2026-12-22"), newest first, and the newest report as it was read.
        public List<string> ReportDays = new List<string>();
        public string NewestReport;
        // Service.log is there, so PatchVice Service has run on that PC.
        public bool HasService;
        // Parts that could not be read.
        public List<string> Notes = new List<string>();
        public DateTime ReadAt;
    }

    public static class RemotePcText
    {
        public const int StaleDays = 7;

        public static void Set(RemotePc pc, RemotePcProblem problem)
        {
            string n = pc.Name ?? "The PC";
            pc.Problem = problem;
            pc.Sentence = "";
            pc.Todo = "";
            switch (problem)
            {
                case RemotePcProblem.NotReachable:
                    pc.Sentence = n + " does not answer.";
                    pc.Todo = "Check the name, that the PC is on and on your network, and that its share " + pc.Drive + "$ can be reached through the firewall.";
                    break;
                case RemotePcProblem.AccessDenied:
                    pc.Sentence = n + " did not let you in.";
                    pc.Todo = pc.ErrorCode != 0 ? RemoteLogin.Explain(pc.ErrorCode, n) : "Use an account that is an administrator on " + n + ".";
                    break;
                case RemotePcProblem.NoPatchVice:
                    pc.Sentence = "PatchVice is not installed on " + n + ".";
                    pc.Todo = "Install PatchVice there, then connect again.";
                    break;
                case RemotePcProblem.SmartOff:
                    pc.Sentence = pc.Status == null ? "Smart updates are off on " + n + ", or have not run yet." : "Smart updates are off on " + n + ".";
                    pc.Todo = "Turn them on by policy, or on the Smart updates page of that PC.";
                    break;
                case RemotePcProblem.StatusTooOld:
                    int days = pc.Status == null ? 0 : (int)(pc.ReadAt - pc.Status.WrittenAt).TotalDays;
                    pc.Sentence = days > 0 && days < 3650 ? "The status of " + n + " is " + SmartText.Count(days, "day") + " old." : "The status of " + n + " has no usable date.";
                    pc.Todo = "The PC may have been off, or PatchVice no longer runs there. Check that PatchVice Service runs on it.";
                    break;
                case RemotePcProblem.StatusUnreadable:
                    pc.Sentence = "The status file on " + n + " could not be read.";
                    pc.Todo = "It may be damaged. The next run on that PC writes it again.";
                    break;
                case RemotePcProblem.Failed:
                    pc.Sentence = n + " could not be read.";
                    pc.Todo = "Try again in a moment.";
                    break;
                case RemotePcProblem.BadName:
                    pc.Sentence = "That is not a computer name.";
                    pc.Todo = "Use letters, digits, hyphens and dots, for example PC-0123 or pc-0123.contoso.example.";
                    break;
            }
        }

        // Whether "Check now" can be asked for, and why not.
        public static bool CanCheckNow(RemotePc pc, out string why)
        {
            why = null;
            if (pc == null) why = "Connect to a PC first.";
            else if (pc.Problem != RemotePcProblem.None && pc.Problem != RemotePcProblem.StatusTooOld && pc.Problem != RemotePcProblem.StatusUnreadable)
                why = pc.Sentence;
            else if (!pc.HasService) why = "PatchVice Service does not seem to run on that PC, and only the service sees the request.";
            else if (OlderThan15(pc.Version)) why = "That PC has PatchVice " + pc.Version + ". Check now needs 1.5 or newer there.";
            return why == null;
        }

        static bool OlderThan15(string version)
        {
            System.Version v;
            return System.Version.TryParse(version ?? "", out v) && (v.Major < 1 || (v.Major == 1 && v.Minor < 5));
        }

        public static string ModeText(SmartStatus s)
        {
            if (s == null) return "unknown";
            if (!s.Enabled || s.Mode == SmartMode.Off) return "Off";
            return s.Mode == SmartMode.ReportOnly ? "Report only" : "On";
        }

        // The line under the PC: version, mode, ring and last run.
        public static string Facts(RemotePc pc, DateTime now)
        {
            if (pc == null) return "";
            List<string> l = new List<string>();
            l.Add(string.IsNullOrEmpty(pc.Version) ? "PatchVice version unknown" : "PatchVice " + pc.Version);
            SmartStatus s = pc.Status;
            if (s != null)
            {
                l.Add("Mode: " + ModeText(s));
                l.Add("Ring: " + s.Ring);
                if (s.WrittenAt > DateTime.MinValue) l.Add("Last run " + SmartText.Day(s.WrittenAt, now) + " at " + SmartText.Clock(s.WrittenAt));
            }
            if (pc.ReportDays.Count > 0) l.Add("Daily reports: " + pc.ReportDays.Count.ToString(CultureInfo.InvariantCulture));
            return string.Join("  \u00b7  ", l.ToArray());
        }

        // The plan of that PC: what installs and what waits, and why.
        public static string PlanCsv(RemotePc pc, string sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "Computer", "State", "Title", "Kind", "Version", "Why", "Not before", "Needs restart");
            if (pc != null && pc.Status != null)
                foreach (PlannedUpdate p in pc.Status.Items)
                {
                    if (p == null || p.Finding == null || p.Finding.Update == null) continue;
                    CatalogUpdate u = p.Finding.Update;
                    Row(b, sep, pc.Name, p.Action == SmartAction.Wait ? SmartPageText.ReasonLabel(p.Reason) : "Installs", u.Title, SmartPageText.KindLabel(u.Kind), u.Version,
                        p.Text, p.NotBefore.HasValue ? p.NotBefore.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "", p.NeedsRestart ? "Yes" : "No");
                }
            return b.ToString();
        }

        static void Row(StringBuilder b, string sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) b.Append(sep);
                b.Append(SafeIo.CsvCell(cells[i], sep));
            }
            b.Append("\r\n");
        }
    }
}
