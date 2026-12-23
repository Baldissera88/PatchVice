namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // 1.5.1: how long each step of an update took, read from the verbose log of Windows Installer (/l*v). It only measures.
    // The result holds action names and seconds, nothing about the PC or the person.

    public sealed class UpdateTimingStep
    {
        public string Name;
        // Its own seconds: the time of actions inside it is not counted again.
        public int Seconds;
    }

    public sealed class UpdateTimingResult
    {
        public List<UpdateTimingStep> Steps = new List<UpdateTimingStep>();
        public int Total;
        // All of RemoveExistingProducts, with what runs inside it.
        public int RemovingOld;
        // The log ends before an action it had started (cut off, or the installer stopped).
        public bool Unfinished;
    }

    public static class UpdateTiming
    {
        public const int MaxBytes = 20 * 1024 * 1024;
        public static readonly TimeSpan Fresh = TimeSpan.FromMinutes(15);
        const int MaxActions = 5000;
        const int Day = 86400;

        static readonly Regex RxAction = new Regex(@"^Action (start|ended) (\d{1,2}):(\d\d):(\d\d): ([A-Za-z0-9_.]{1,72})\.(?: Return value \d+\.)?\s*$", RegexOptions.CultureInvariant);
        // The deferred actions run inside InstallFinalize. Their "Action start" lines only say that they were put in the script; the
        // script says when each one really starts.
        static readonly Regex RxScript = new Regex(@"^MSI \([a-z]\) \([0-9A-Fa-f]+.[0-9A-Fa-f]+\) \[(\d{1,2}):(\d\d):(\d\d):\d+\]: Executing op: (?:ActionStart\(Name=([A-Za-z0-9_.]{1,72}),|(End)\()", RegexOptions.CultureInvariant);
        static readonly Regex RxLogName = new Regex(@"^PatchVice-update-\d{8}-\d{6}\.log$", RegexOptions.CultureInvariant | RegexOptions.IgnoreCase);

        sealed class Node
        {
            public string Name;
            public int Start, Inside;
            public Node Parent;
        }

        public static UpdateTimingResult Parse(string text)
        {
            UpdateTimingResult r = new UpdateTimingResult();
            Dictionary<string, int> self = new Dictionary<string, int>(StringComparer.Ordinal);
            List<string> order = new List<string>();
            List<Node> open = new List<Node>();
            Node script = null;
            int days = 0, last = 0, count = 0;
            bool any = false;

            Action<Node, int> close = delegate (Node n, int at)
            {
                int length = Math.Max(0, at - n.Start);
                if (!self.ContainsKey(n.Name)) { self[n.Name] = 0; order.Add(n.Name); }
                self[n.Name] += Math.Max(0, length - n.Inside);
                if (n.Parent != null) n.Parent.Inside += length;
                else r.Total += length;
                if (n.Name == "RemoveExistingProducts") r.RemovingOld += length;
            };

            using (StringReader reader = new StringReader(text ?? ""))
            {
                string line;
                while ((line = reader.ReadLine()) != null)
                {
                    if (line.Length > 4000) continue;
                    Match m = null;
                    bool fromScript = false;
                    if (line.StartsWith("Action ", StringComparison.Ordinal)) m = RxAction.Match(line);
                    else if (line.StartsWith("MSI (", StringComparison.Ordinal) && line.IndexOf("Executing op: ", StringComparison.Ordinal) > 0) { m = RxScript.Match(line); fromScript = true; }
                    if (m == null || !m.Success) continue;
                    int first = fromScript ? 1 : 2;
                    int h = Number(m.Groups[first].Value), min = Number(m.Groups[first + 1].Value), sec = Number(m.Groups[first + 2].Value);
                    if (h > 23 || min > 59 || sec > 59) continue;
                    int at = days + h * 3600 + min * 60 + sec;
                    // The log has no date: a time far before the last one is the next day. A little before is two processes writing.
                    if (any && at < last - Day / 2) { days += Day; at += Day; }
                    if (!any || at > last) last = at;
                    any = true;

                    if (fromScript)
                    {
                        if (script != null) { close(script, at); script = null; }
                        if (m.Groups[4].Success && ++count <= MaxActions)
                        {
                            script = new Node();
                            script.Name = m.Groups[4].Value;
                            script.Start = at;
                            script.Parent = open.Count > 0 ? open[open.Count - 1] : null;
                        }
                        continue;
                    }
                    string name = m.Groups[5].Value;
                    if (m.Groups[1].Value == "start")
                    {
                        if (++count > MaxActions) continue;
                        Node n = new Node();
                        n.Name = name;
                        n.Start = at;
                        n.Parent = open.Count > 0 ? open[open.Count - 1] : null;
                        open.Add(n);
                        continue;
                    }
                    for (int i = open.Count - 1; i >= 0; i--)
                    {
                        if (open[i].Name != name) continue;
                        if (script != null && script.Parent == open[i]) { close(script, at); script = null; }
                        close(open[i], at);
                        open.RemoveAt(i);
                        break;
                    }
                }
            }
            if (script != null) { r.Unfinished = true; close(script, last); }
            for (int i = open.Count - 1; i >= 0; i--) { r.Unfinished = true; close(open[i], last); }

            foreach (string n in order)
            {
                UpdateTimingStep s = new UpdateTimingStep();
                s.Name = n;
                s.Seconds = self[n];
                r.Steps.Add(s);
            }
            // Longest first; equal times stay in the order of the log.
            r.Steps.Sort(delegate (UpdateTimingStep a, UpdateTimingStep b)
            {
                return a.Seconds != b.Seconds ? b.Seconds.CompareTo(a.Seconds) : order.IndexOf(a.Name).CompareTo(order.IndexOf(b.Name));
            });
            return r;
        }

        static int Number(string s)
        {
            return int.Parse(s, CultureInfo.InvariantCulture);
        }

        // The name in plain words, or the action's own name when it is not one we know.
        public static string Plain(string action)
        {
            switch (action)
            {
                // What these two wrap is counted under its own name, so their own time is the waiting between the actions.
                case "INSTALL":
                case "ExecuteAction": return "waiting between the steps";
                case "AppSearch":
                case "LaunchConditions": return "checking what the PC needs";
                case "FindRelatedProducts": return "looking for the old version";
                case "CostInitialize":
                case "FileCost":
                case "CostFinalize": return "working out disk space";
                case "InstallValidate": return "checking for files in use";
                case "InstallInitialize": return "preparing the installation";
                case "RemoveExistingProducts": return "removing the old version";
                case "ProcessComponents": return "registering the parts";
                case "StopServices": return "stopping PatchVice Service";
                case "DeleteServices": return "unregistering PatchVice Service";
                case "RemoveFiles": return "removing the old files";
                case "InstallFiles": return "copying the new files";
                case "InstallServices": return "registering PatchVice Service";
                case "StartServices": return "starting PatchVice Service";
                case "WriteRegistryValues": return "writing the settings in the registry";
                case "RemoveRegistryValues": return "removing the old registry values";
                case "CreateShortcuts": return "making the Start menu shortcut";
                case "RemoveShortcuts": return "removing the Start menu shortcut";
                case "RegisterProduct":
                case "PublishProduct":
                case "PublishFeatures": return "registering PatchVice with Windows";
                case "InstallFinalize": return "finishing the installation";
                // The custom actions of PatchVice.wxs.
                case "SmartUnregister": return "removing the Smart updates tasks";
                case "SmartRegister": return "setting up the Smart updates tasks";
                case "ServiceConfig": return "setting up PatchVice Service";
                case "RestartNotices": return "starting the PatchVice tray";
                default: return action;
            }
        }

        // "The update took 62 seconds. Longest steps: stopping PatchVice Service 32 s, removing the old version 23 s." Null when the
        // log has no action in it.
        public static string Sentence(UpdateTimingResult r)
        {
            if (r == null || r.Steps.Count == 0) return null;
            StringBuilder b = new StringBuilder("The update took " + r.Total.ToString(CultureInfo.InvariantCulture) + (r.Total == 1 ? " second." : " seconds."));
            List<string> longest = new List<string>();
            foreach (UpdateTimingStep s in r.Steps)
            {
                if (s.Seconds < 1 || longest.Count == 3) break;
                longest.Add(Plain(s.Name) + " " + s.Seconds.ToString(CultureInfo.InvariantCulture) + " s");
            }
            if (longest.Count > 0) b.Append(longest.Count == 1 ? " Longest step: " : " Longest steps: ").Append(string.Join(", ", longest.ToArray())).Append('.');
            return b.ToString();
        }

        public static List<string> Table(UpdateTimingResult r)
        {
            List<string> l = new List<string>();
            if (r == null || r.Steps.Count == 0) { l.Add("The log has no installer actions in it."); return l; }
            l.Add("Seconds  Action                        What it is");
            int shown = 0;
            foreach (UpdateTimingStep s in r.Steps)
            {
                if (shown == 15 || (s.Seconds < 1 && shown > 0)) break;
                string plain = Plain(s.Name);
                l.Add((s.Seconds.ToString(CultureInfo.InvariantCulture).PadLeft(7) + "  " + s.Name.PadRight(28) + "  " + (plain == s.Name ? "" : plain)).TrimEnd());
                shown++;
            }
            l.Add(r.Total.ToString(CultureInfo.InvariantCulture).PadLeft(7) + "  in all");
            if (r.RemovingOld > 0) l.Add("Removing the old version, with everything inside it: " + r.RemovingOld.ToString(CultureInfo.InvariantCulture) + " s.");
            if (r.Unfinished) l.Add("The log ends before the installation did, so the last times are short.");
            return l;
        }

        // The log as text: UTF-16 or UTF-8, the first 20 MB at most.
        public static string ReadLog(string file)
        {
            using (FileStream fs = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
            {
                byte[] b = new byte[(int)Math.Min(fs.Length, MaxBytes)];
                int n = 0, got;
                while (n < b.Length && (got = fs.Read(b, n, b.Length - n)) > 0) n += got;
                return Decode(b, n);
            }
        }

        public static string Decode(byte[] b, int n)
        {
            if (b == null || n <= 0) return "";
            if (n >= 2 && b[0] == 0xFF && b[1] == 0xFE) return Encoding.Unicode.GetString(b, 2, (n - 2) & ~1);
            if (n >= 2 && b[0] == 0xFE && b[1] == 0xFF) return Encoding.BigEndianUnicode.GetString(b, 2, (n - 2) & ~1);
            if (n >= 4 && b[1] == 0 && b[3] == 0) return Encoding.Unicode.GetString(b, 0, n & ~1);
            int skip = n >= 3 && b[0] == 0xEF && b[1] == 0xBB && b[2] == 0xBF ? 3 : 0;
            return Encoding.UTF8.GetString(b, skip, n - skip);
        }

        // The newest update log in the folder, or null. maxAge null: of any age.
        public static string NewestLog(string folder, DateTime nowUtc, TimeSpan? maxAge)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
                string best = null;
                DateTime when = DateTime.MinValue;
                foreach (string f in Directory.GetFiles(folder, "PatchVice-update-*.log"))
                {
                    if (!RxLogName.IsMatch(Path.GetFileName(f))) continue;
                    DateTime t = File.GetLastWriteTimeUtc(f);
                    if (maxAge.HasValue && nowUtc - t > maxAge.Value) continue;
                    if (best == null || t > when) { best = f; when = t; }
                }
                return best;
            }
            catch (Exception) { return null; }
        }

        // After an update: the sentence for the newest fresh log, also kept in a small file named after the log. It goes next to the
        // log; only administrators can write there, so otherwise it goes into otherFolder. Null when there is nothing to say.
        public static string AfterUpdate(string logFolder, string otherFolder, DateTime nowUtc)
        {
            try
            {
                string log = NewestLog(logFolder, nowUtc, Fresh);
                if (log == null) return null;
                UpdateTimingResult r = Parse(ReadLog(log));
                string sentence = Sentence(r);
                if (sentence == null) return null;
                string name = Path.GetFileNameWithoutExtension(log) + ".timing.txt";
                byte[] bytes = new UTF8Encoding(false).GetBytes(sentence + "\r\n\r\n" + string.Join("\r\n", Table(r).ToArray()) + "\r\n");
                try { SafeIo.WriteAtomic(Path.Combine(Path.GetDirectoryName(log), name), bytes); }
                catch (Exception)
                {
                    try
                    {
                        Directory.CreateDirectory(otherFolder);
                        SafeIo.WriteAtomic(Path.Combine(otherFolder, name), bytes);
                    }
                    catch (Exception) { }
                }
                return sentence;
            }
            catch (Exception) { return null; }
        }
    }

    // PatchVice.exe /updatetiming [<log file>]
    public static class UpdateTimingCli
    {
        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            return (args[0] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant() == "updatetiming";
        }

        public static string Usage()
        {
            return "  PatchVice.exe /updatetiming [<log file>]\r\n" +
                   "      shows how long each step of the last update of PatchVice took";
        }

        public static int Run(string[] args, Action<string> say)
        {
            return Run(args, say, ProgramDataAcl.Logs);
        }

        public static int Run(string[] args, Action<string> say, string logFolder)
        {
            if (args.Length > 2) { say("PatchVice: /updatetiming takes at most one log file."); say(Usage()); return PatchCli.ExitFailed; }
            string log = args.Length == 2 ? (args[1] ?? "").Trim() : UpdateTiming.NewestLog(logFolder, DateTime.UtcNow, null);
            if (string.IsNullOrEmpty(log)) { say("There is no log of an update in " + logFolder + "."); return PatchCli.ExitFailed; }
            string text;
            try { text = UpdateTiming.ReadLog(log); }
            catch (Exception ex) { say("PatchVice could not read " + log + ": " + ex.Message); return PatchCli.ExitFailed; }
            UpdateTimingResult r = UpdateTiming.Parse(text);
            say(log);
            foreach (string line in UpdateTiming.Table(r)) say(line);
            return r.Steps.Count > 0 ? PatchCli.ExitOk : PatchCli.ExitFailed;
        }
    }
}
