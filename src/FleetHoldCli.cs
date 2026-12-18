namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;

    // PatchVice.exe /fleetholds /in <csv or folder> /out <PatchVice-holds.json> [/minfailures n] [/failrate percent] [/overrides <file>]
    // Reads the exported Smart updates status of the fleet (the CSV of the Fleet tab, or a folder of exported remediation output with
    // PV1 lines), decides which updates fail on the Pilot and Early rings, and writes the hold feed. Safe to schedule.
    public static class FleetHoldCli
    {
        const long MaxInputFile = 8L * 1024 * 1024;
        const int MaxFiles = 20000;

        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            return (args[0] ?? "").Trim().TrimStart('-', '/').ToLowerInvariant() == "fleetholds";
        }

        public static string Usage()
        {
            return "  PatchVice.exe /fleetholds /in <csv or folder> /out <PatchVice-holds.json> [/minfailures <n>] [/failrate <percent>] [/overrides <file>]\r\n" +
                   "      decides from the exported Smart updates status of the fleet which updates failed on the Pilot and Early rings, and writes the hold feed";
        }

        public sealed class Options
        {
            public string In, Out, OverridesFile;
            public int MinFailures = Policy.AutoHoldMinFailures;
            public int FailRate = Policy.AutoHoldFailRatePercent;
            public string Error;
        }

        public static Options Parse(string[] args)
        {
            Options o = new Options();
            for (int i = 1; i < args.Length; i++)
            {
                string a = (args[i] ?? "").Trim();
                string name = a.TrimStart('-', '/').ToLowerInvariant();
                string next = i + 1 < args.Length ? args[i + 1] : null;
                switch (name)
                {
                    case "in": if (next == null) { o.Error = "/in needs a CSV file or a folder."; return o; } o.In = next; i++; break;
                    case "out": if (next == null) { o.Error = "/out needs the file to write."; return o; } o.Out = next; i++; break;
                    case "overrides": if (next == null) { o.Error = "/overrides needs a file."; return o; } o.OverridesFile = next; i++; break;
                    case "minfailures":
                    case "failrate":
                        int n;
                        if (next == null || !int.TryParse(next, NumberStyles.None, CultureInfo.InvariantCulture, out n) || n < 1 || n > 100) { o.Error = "/" + name + " needs a number from 1 to 100."; return o; }
                        if (name == "minfailures") o.MinFailures = n; else o.FailRate = n;
                        i++;
                        break;
                    default: o.Error = "PatchVice does not know \"" + a + "\" after /fleetholds."; return o;
                }
            }
            if (string.IsNullOrEmpty(o.In)) o.Error = "/fleetholds needs /in <csv or folder>.";
            else if (string.IsNullOrEmpty(o.Out)) o.Error = "/fleetholds needs /out <file>.";
            return o;
        }

        public static int Run(string[] args, Action<string> say)
        {
            return Run(args, say, DateTime.Now);
        }

        public static int Run(string[] args, Action<string> say, DateTime now)
        {
            Options o = Parse(args);
            if (o.Error != null) { say("PatchVice: " + o.Error); say(Usage()); return PatchCli.ExitFailed; }
            List<string> notes = new List<string>();
            List<FleetHoldDevice> devices = ReadInput(o.In, notes);
            foreach (string n in notes) say(n);
            if (devices.Count == 0)
            {
                say("PatchVice: no PC with a Smart updates status line was found in " + o.In + ". The hold feed was not changed.");
                return PatchCli.ExitFailed;
            }
            FleetHoldOptions opt = new FleetHoldOptions();
            opt.MinFailures = o.MinFailures;
            opt.FailRatePercent = o.FailRate;
            opt.Now = now;
            FleetHoldOverrides ov = FleetHoldOverrides.Load(o.OverridesFile ?? FleetHoldOverrides.DefaultPath);
            List<FleetHoldDecision> decisions = FleetHoldRules.Decide(devices, opt, ov.Items);
            HoldFeed feed = FleetHoldRules.ToFeed(decisions, now.ToUniversalTime());
            string target = o.Out;
            try
            {
                if (Directory.Exists(target)) target = WinPath.Combine(target, HoldFeed.FileName);
                SafeIo.WriteAtomic(target, new UTF8Encoding(false).GetBytes(feed.ToJson()));
            }
            catch (Exception ex)
            {
                say("PatchVice: the hold feed could not be written to " + o.Out + ": " + ex.Message);
                return PatchCli.ExitFailed;
            }
            int reporting = 0;
            foreach (FleetHoldDevice d in devices) if (d.Failed != null || d.Installed != null) reporting++;
            say("Read " + devices.Count + " PCs, " + reporting + " of them report installs and failures. " + decisions.Count + " updates seen.");
            foreach (FleetHoldDecision d in decisions)
                if (d.Hold) say("Held: " + d.Key + " - " + d.Reason);
            say(feed.Holds.Count + (feed.Holds.Count == 1 ? " hold" : " holds") + " written to " + target + ".");
            return PatchCli.ExitOk;
        }

        // ---------- reading the export ----------

        public static List<FleetHoldDevice> ReadInput(string path, List<string> notes)
        {
            Dictionary<string, FleetHoldDevice> byName = new Dictionary<string, FleetHoldDevice>(StringComparer.OrdinalIgnoreCase);
            List<string> files = new List<string>();
            try
            {
                if (Directory.Exists(path))
                {
                    foreach (string f in Directory.GetFiles(path))
                    {
                        string e = Path.GetExtension(f).ToLowerInvariant();
                        if ((e == ".csv" || e == ".txt" || e == ".log" || e == ".out") && files.Count < MaxFiles) files.Add(f);
                    }
                    files.Sort(StringComparer.OrdinalIgnoreCase);
                }
                else if (File.Exists(path)) files.Add(path);
                else notes.Add("PatchVice: " + path + " was not found.");
            }
            catch (Exception ex) { notes.Add("PatchVice: " + path + " could not be read: " + ex.Message); }
            foreach (string f in files)
            {
                try
                {
                    FileInfo fi = new FileInfo(f);
                    if (fi.Length > MaxInputFile) { notes.Add("Skipped " + fi.Name + ": it is larger than " + MaxInputFile / 1024 / 1024 + " MB."); continue; }
                    string text = new UTF8Encoding(false).GetString(File.ReadAllBytes(f)).TrimStart('\uFEFF');
                    List<FleetHoldDevice> got = string.Equals(Path.GetExtension(f), ".csv", StringComparison.OrdinalIgnoreCase)
                        ? FromCsv(text) : FromText(text, Path.GetFileNameWithoutExtension(f));
                    foreach (FleetHoldDevice d in got) byName[d.Name ?? Guid.NewGuid().ToString("N")] = d;
                }
                catch (Exception ex) { notes.Add("Skipped " + Path.GetFileName(f) + ": " + ex.Message); }
            }
            return new List<FleetHoldDevice>(byName.Values);
        }

        // Output of the status remediation of one or more PCs: every line that starts with PV1| is one PC.
        public static List<FleetHoldDevice> FromText(string text, string name)
        {
            List<FleetHoldDevice> l = new List<FleetHoldDevice>();
            int n = 0;
            foreach (string raw in (text ?? "").Split('\n'))
            {
                string line = raw.Trim();
                if (!line.StartsWith(Pv1.Prefix, StringComparison.Ordinal)) continue;
                Pv1Status s = Pv1.ParseLine(line);
                if (s == null) continue;
                n++;
                l.Add(Make(s, n == 1 ? name : name + "#" + n, null));
            }
            return l;
        }

        static FleetHoldDevice Make(Pv1Status s, string name, DateTime? lastReportUtc)
        {
            FleetHoldDevice d = new FleetHoldDevice();
            d.Name = name;
            d.Ring = s.Ring;
            d.Failed = s.FailedKeys;
            d.Installed = s.InstalledKeys;
            d.LastReportUtc = lastReportUtc;
            return d;
        }

        // The CSV of the Smart updates tab (columns Device, Ring, Failed updates (14 days), Installed updates (14 days), Last report (UTC)),
        // or any CSV with a cell that holds a PV1 line (the export of the remediation's device status).
        public static List<FleetHoldDevice> FromCsv(string text)
        {
            List<FleetHoldDevice> l = new List<FleetHoldDevice>();
            List<List<string>> rows = ParseCsv(text);
            if (rows.Count == 0) return l;
            List<string> head = rows[0];
            int cName = Find(head, "device", "device name", "devicename", "name");
            int cRing = Find(head, "ring");
            int cFail = Find(head, "failed updates (14 days)", "failed updates", "hf");
            int cInst = Find(head, "installed updates (14 days)", "installed updates", "hi");
            int cSeen = Find(head, "last report (utc)");
            for (int r = 1; r < rows.Count; r++)
            {
                List<string> c = rows[r];
                string name = cName >= 0 && cName < c.Count ? Unformula(c[cName]) : "";
                if (name.Length == 0) name = "row " + (r + 1);
                DateTime? seen = null;
                DateTime t;
                if (cSeen >= 0 && cSeen < c.Count && DateTime.TryParseExact(c[cSeen].Trim(), "yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out t)) seen = t;
                Pv1Status line = null;
                foreach (string cell in c)
                    if (cell != null && cell.TrimStart().StartsWith(Pv1.Prefix, StringComparison.Ordinal)) { line = Pv1.ParseLine(cell.Trim()); if (line != null) break; }
                if (line != null) { l.Add(Make(line, name, seen)); continue; }
                if (cFail < 0 && cInst < 0) continue;
                Pv1Status s = new Pv1Status();
                string ring = cRing >= 0 && cRing < c.Count ? c[cRing].Trim() : "";
                int sp = ring.IndexOf(' ');
                if (sp > 0) ring = ring.Substring(0, sp);
                s.Ring = ring.Equals("Pilot", StringComparison.OrdinalIgnoreCase) ? "Pilot" : ring.Equals("Early", StringComparison.OrdinalIgnoreCase) ? "Early" : ring.Equals("Broad", StringComparison.OrdinalIgnoreCase) ? "Broad" : null;
                // A PC without a status line has empty cells: it did not report, so it is left out.
                bool any = cRing >= 0 && cRing < c.Count && c[cRing].Trim().Length > 0 && !c[cRing].StartsWith("No report", StringComparison.OrdinalIgnoreCase);
                if (!any) continue;
                if (cFail >= 0 && cFail < c.Count) s.FailedKeys = FleetHoldKeys.ParseList(c[cFail].Replace(' ', ',').Replace(';', ','));
                if (cInst >= 0 && cInst < c.Count) s.InstalledKeys = FleetHoldKeys.ParseList(c[cInst].Replace(' ', ',').Replace(';', ','));
                l.Add(Make(s, name, seen));
            }
            return l;
        }

        static string Unformula(string s)
        {
            s = (s ?? "").Trim();
            if (s.Length > 1 && s[0] == '\'' && "=+-@".IndexOf(s[1]) >= 0) s = s.Substring(1);
            return s;
        }

        static int Find(List<string> head, params string[] names)
        {
            foreach (string n in names)
                for (int i = 0; i < head.Count; i++)
                    if (string.Equals((head[i] ?? "").Trim(), n, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        // RFC 4180: quoted cells with doubled quotes and line breaks inside; the separator (comma, semicolon or tab) is taken from the first line.
        public static List<List<string>> ParseCsv(string text)
        {
            List<List<string>> rows = new List<List<string>>();
            if (string.IsNullOrEmpty(text)) return rows;
            int firstEnd = text.IndexOfAny(new char[] { '\r', '\n' });
            string first = firstEnd < 0 ? text : text.Substring(0, firstEnd);
            char sep = ',';
            int best = Count(first, ',');
            if (Count(first, ';') > best) { sep = ';'; best = Count(first, ';'); }
            if (Count(first, '\t') > best) sep = '\t';
            List<string> row = new List<string>();
            StringBuilder cell = new StringBuilder();
            bool quoted = false, any = false;
            for (int i = 0; i < text.Length; i++)
            {
                char ch = text[i];
                if (quoted)
                {
                    if (ch == '"') { if (i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; } else quoted = false; }
                    else cell.Append(ch);
                    continue;
                }
                if (ch == '"' && cell.Length == 0) { quoted = true; any = true; }
                else if (ch == sep) { row.Add(cell.ToString()); cell.Length = 0; any = true; }
                else if (ch == '\r' || ch == '\n')
                {
                    if (ch == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                    if (any || cell.Length > 0) { row.Add(cell.ToString()); rows.Add(row); }
                    row = new List<string>(); cell.Length = 0; any = false;
                }
                else { cell.Append(ch); any = true; }
            }
            if (any || cell.Length > 0) { row.Add(cell.ToString()); rows.Add(row); }
            return rows;
        }

        static int Count(string s, char c)
        {
            int n = 0;
            foreach (char x in s) if (x == c) n++;
            return n;
        }
    }
}
