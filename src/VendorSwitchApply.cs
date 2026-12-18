namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // The scheduled tasks and services of this PC, as far as "Turn off vendor updates" needs them. Tests give fakes.
    public interface ITaskControl
    {
        // Every task with its state now (Enabled false for a disabled one). Never throws.
        List<SwitchTask> List();
        bool SetEnabled(string path, bool enabled, out string error);
    }

    public interface IServiceControl
    {
        // "auto", "delayed-auto", "demand" or "disabled" (the words of sc config start=), or null when there is no such service
        // or its start type is not one of these (boot and system drivers are never touched).
        string StartType(string name);
        bool SetStartType(string name, string startType, out string error);
    }

    // Where the record of the changes is kept (%ProgramData%\PatchVice\Switch\changes.json, administrators only).
    public interface ISwitchStore
    {
        // The text, or null when there is no record.
        string Read();
        void Write(string text);
        void Delete();
    }

    public sealed class SwitchChange
    {
        // "task" or "service".
        public string Kind;
        // The task path or the service name.
        public string Target;
        public string Tool;
        // Task: it was enabled before. Service: the start type before.
        public bool WasEnabled;
        public string PreviousStart;
        public string At;
    }

    public sealed class SwitchOutcome
    {
        public bool Ok;
        public bool NeedsConfirm, NeedsAdmin, Refused;
        public string Text;
        public List<string> Done = new List<string>();
        public List<string> Skipped = new List<string>();
        public List<string> Errors = new List<string>();
    }

    public static class VendorSwitchApply
    {
        static readonly string[] StartTypes = { "auto", "delayed-auto", "demand", "disabled" };
        static readonly Regex ServiceName = new Regex(@"^[A-Za-z0-9_.\-]{1,80}$", RegexOptions.CultureInvariant);

        // ---------- the record ----------

        public static string Write(List<SwitchChange> l)
        {
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("schema", 1);
            w.BeginArray("changes");
            foreach (SwitchChange c in l)
            {
                w.Begin(null);
                w.Str("kind", c.Kind);
                w.Str("target", c.Target);
                w.Str("tool", c.Tool);
                if (c.Kind == "task") w.Bool("wasEnabled", c.WasEnabled);
                else w.Str("previousStart", c.PreviousStart);
                w.Str("at", c.At);
                w.End();
            }
            w.End();
            w.End();
            return w.ToString();
        }

        // The record is read as data: an entry that is not a task path or a known start type is dropped.
        public static List<SwitchChange> Parse(string text)
        {
            List<SwitchChange> l = new List<SwitchChange>();
            if (string.IsNullOrWhiteSpace(text) || text.Length > 1024 * 1024) return l;
            Dictionary<string, object> root = Json.Parse(text) as Dictionary<string, object>;
            if (root == null) return l;
            List<object> arr = Json.Get(root, "changes") as List<object>;
            if (arr == null) return l;
            foreach (object o in arr)
            {
                Dictionary<string, object> d = o as Dictionary<string, object>;
                if (d == null || l.Count >= 200) continue;
                SwitchChange c = new SwitchChange();
                c.Kind = Json.Get(d, "kind") as string;
                c.Target = Json.Get(d, "target") as string;
                c.Tool = Json.Get(d, "tool") as string;
                c.At = Json.Get(d, "at") as string;
                object we = Json.Get(d, "wasEnabled");
                c.WasEnabled = we is bool && (bool)we;
                c.PreviousStart = Json.Get(d, "previousStart") as string;
                // Only what Apply can have changed: an update task of a vendor tool, and the Dell service. Anything else in the file
                // was not written by PatchVice, and Undo must never turn it on.
                if (c.Kind == "task")
                {
                    if (!ValidTask(c.Target) || VendorSwitch.ToolOfTask(c.Target) == null) continue;
                }
                else if (c.Kind == "service")
                {
                    if (c.Target == null || !ServiceName.IsMatch(c.Target) || !string.Equals(c.Target, VendorSwitch.DellServiceName, StringComparison.OrdinalIgnoreCase)
                        || Array.IndexOf(StartTypes, c.PreviousStart) < 0) continue;
                }
                else continue;
                l.Add(c);
            }
            return l;
        }

        public static bool ValidTask(string p)
        {
            if (string.IsNullOrEmpty(p) || p.Length > 260 || p[0] != '\\') return false;
            foreach (char c in p) if (c < ' ' || c == '"' || c == '<' || c == '>' || c == '|' || c == '*' || c == '?') return false;
            return !p.Contains("..");
        }

        static List<SwitchChange> Load(ISwitchStore store)
        {
            try { return Parse(store.Read()); }
            catch (Exception) { return new List<SwitchChange>(); }
        }

        public static bool HasRecord(ISwitchStore store)
        {
            return Load(store).Count > 0;
        }

        static string Stamp(DateTime now) { return now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture); }

        // ---------- Turn off vendor updates ----------

        // Disables the update tasks of the vendor tools that the report names (and, with the policy, the Dell service), after /confirm,
        // as an administrator. Every change is written down before the next one. A task that is off already is left alone and not recorded.
        public static SwitchOutcome Apply(ITaskControl tasks, IServiceControl services, ISwitchStore store, SwitchReport report, bool confirm, bool admin, bool readOnly, DateTime now)
        {
            SwitchOutcome o = new SwitchOutcome();
            if (readOnly) { o.Refused = true; o.Text = "Changes are switched off by your administrator (read only), so no vendor update was turned off."; return o; }
            if (!admin) { o.NeedsAdmin = true; o.Text = "Turning off vendor updates needs administrator rights. Start PatchVice as administrator."; return o; }
            if (!confirm) { o.NeedsConfirm = true; o.Text = "Nothing was changed. Confirm to turn off the update tasks of the vendor tools."; return o; }

            List<SwitchChange> record = Load(store);
            Dictionary<string, bool> enabledNow = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            List<SwitchTask> now0 = new List<SwitchTask>();
            try { now0 = tasks.List() ?? new List<SwitchTask>(); }
            catch (Exception) { }
            foreach (SwitchTask t in now0) if (t != null && t.Path != null) enabledNow[t.Path] = t.Enabled;

            List<string> targets = new List<string>();
            foreach (SwitchTask t in report.Tasks) if (ValidTask(t.Path) && !targets.Contains(t.Path)) targets.Add(t.Path);
            foreach (string path in targets)
            {
                string tool = VendorSwitch.ToolOfTask(path);
                // Only the update tasks that PatchVice knows by name: a path from a report is checked again here.
                if (tool == null) { o.Skipped.Add(path + ": not a known vendor update task"); continue; }
                bool on;
                if (!enabledNow.TryGetValue(path, out on)) { o.Skipped.Add(path + ": the task is not there any more"); continue; }
                if (Recorded(record, "task", path)) { o.Skipped.Add(path + ": already turned off by PatchVice"); continue; }
                if (!on) { o.Skipped.Add(path + ": already off"); continue; }
                SwitchChange c = new SwitchChange();
                c.Kind = "task";
                c.Target = path;
                c.Tool = tool;
                c.WasEnabled = true;
                c.At = Stamp(now);
                record.Add(c);
                if (!Save(store, record, o)) { record.Remove(c); break; }
                string err;
                bool ok = false;
                try { ok = tasks.SetEnabled(path, false, out err); }
                catch (Exception ex) { err = ex.Message; }
                if (!ok)
                {
                    record.Remove(c);
                    Save(store, record, o);
                    o.Errors.Add(path + ": " + err);
                    continue;
                }
                o.Done.Add("Turned off task " + path);
            }

            if (report.ServicesAllowed)
                foreach (SwitchService sv in report.Services)
                {
                    if (sv.Name == null || !ServiceName.IsMatch(sv.Name)) continue;
                    if (Recorded(record, "service", sv.Name)) { o.Skipped.Add(sv.Name + ": already turned off by PatchVice"); continue; }
                    string start = null;
                    try { start = services.StartType(sv.Name); }
                    catch (Exception) { }
                    if (start == null) { o.Skipped.Add(sv.Name + ": the service is not there, or its start type is not one PatchVice changes"); continue; }
                    if (start == "disabled") { o.Skipped.Add(sv.Name + ": already disabled"); continue; }
                    SwitchChange c = new SwitchChange();
                    c.Kind = "service";
                    c.Target = sv.Name;
                    c.Tool = sv.Tool;
                    c.PreviousStart = start;
                    c.At = Stamp(now);
                    record.Add(c);
                    if (!Save(store, record, o)) { record.Remove(c); break; }
                    string err;
                    bool ok = false;
                    try { ok = services.SetStartType(sv.Name, "disabled", out err); }
                    catch (Exception ex) { err = ex.Message; }
                    if (!ok)
                    {
                        record.Remove(c);
                        Save(store, record, o);
                        o.Errors.Add(sv.Name + ": " + err);
                        continue;
                    }
                    o.Done.Add("Disabled service " + sv.Name + " (was " + start + "); it stops at the next restart");
                }

            o.Ok = o.Errors.Count == 0;
            if (o.Done.Count == 0 && o.Errors.Count == 0) o.Text = o.Skipped.Count > 0 ? "Nothing to turn off: the vendor update tasks are off already or not there." : "Nothing to turn off: no update task of a vendor tool was found.";
            else if (o.Errors.Count > 0) o.Text = "Turned off " + o.Done.Count + ", " + o.Errors.Count + " could not be changed. Undo puts back what was changed.";
            else o.Text = "Turned off " + o.Done.Count + (o.Done.Count == 1 ? " item." : " items.") + " Undo puts it back as it was. Nothing was uninstalled.";
            return o;
        }

        static bool Recorded(List<SwitchChange> record, string kind, string target)
        {
            foreach (SwitchChange c in record)
                if (c.Kind == kind && string.Equals(c.Target, target, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        static bool Save(ISwitchStore store, List<SwitchChange> record, SwitchOutcome o)
        {
            try
            {
                if (record.Count == 0) store.Delete();
                else store.Write(Write(record));
                return true;
            }
            catch (Exception ex)
            {
                o.Errors.Add("The record of the changes could not be saved, so nothing more was changed: " + ex.Message);
                return false;
            }
        }

        // ---------- Undo ----------

        // Puts back exactly what the record says, then removes the entry. Again with nothing recorded does nothing.
        public static SwitchOutcome Undo(ITaskControl tasks, IServiceControl services, ISwitchStore store, bool admin)
        {
            SwitchOutcome o = new SwitchOutcome();
            if (!admin) { o.NeedsAdmin = true; o.Text = "Undo needs administrator rights. Start PatchVice as administrator."; return o; }
            List<SwitchChange> record = Load(store);
            if (record.Count == 0) { o.Ok = true; o.Text = "Nothing to undo: PatchVice has not turned off any vendor update on this PC."; return o; }
            Dictionary<string, bool> exists = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
            List<SwitchTask> now0 = new List<SwitchTask>();
            try { now0 = tasks.List() ?? new List<SwitchTask>(); }
            catch (Exception) { }
            foreach (SwitchTask t in now0) if (t != null && t.Path != null) exists[t.Path] = t.Enabled;
            List<SwitchChange> left = new List<SwitchChange>();
            foreach (SwitchChange c in record)
            {
                string err = null;
                bool ok = false;
                if (c.Kind == "task")
                {
                    bool on;
                    if (!exists.TryGetValue(c.Target, out on)) { o.Skipped.Add(c.Target + ": the task is not there any more"); continue; }
                    if (on == c.WasEnabled) { o.Skipped.Add(c.Target + ": already as it was"); continue; }
                    try { ok = tasks.SetEnabled(c.Target, c.WasEnabled, out err); }
                    catch (Exception ex) { err = ex.Message; }
                    if (ok) o.Done.Add((c.WasEnabled ? "Turned on task " : "Turned off task ") + c.Target);
                }
                else
                {
                    string cur = null;
                    try { cur = services.StartType(c.Target); }
                    catch (Exception) { }
                    if (cur == null) { o.Skipped.Add(c.Target + ": the service is not there any more"); continue; }
                    if (cur == c.PreviousStart) { o.Skipped.Add(c.Target + ": already as it was"); continue; }
                    try { ok = services.SetStartType(c.Target, c.PreviousStart, out err); }
                    catch (Exception ex) { err = ex.Message; }
                    if (ok) o.Done.Add("Service " + c.Target + " put back to " + c.PreviousStart);
                }
                if (!ok && err != null) { o.Errors.Add(c.Target + ": " + err); left.Add(c); }
            }
            string saveError = null;
            try
            {
                if (left.Count == 0) store.Delete();
                else store.Write(Write(left));
            }
            catch (Exception ex) { saveError = ex.Message; }
            if (saveError != null) o.Errors.Add("The record could not be updated: " + saveError);
            o.Ok = o.Errors.Count == 0;
            o.Text = o.Ok ? (o.Done.Count > 0 ? "Put back " + o.Done.Count + (o.Done.Count == 1 ? " item" : " items") + " as they were." : "Everything was as it was already.") : "Some items could not be put back. The record keeps them, so Undo can be run again.";
            return o;
        }
    }

    // ---------- the real ones ----------

    public sealed class FileSwitchStore : ISwitchStore
    {
        readonly string file;

        public FileSwitchStore() : this(Path.Combine(Path.Combine(ProgramDataAcl.Root, "Switch"), "changes.json")) { }

        public FileSwitchStore(string path) { file = path; }

        public string FilePath { get { return file; } }

        public string Read()
        {
            try
            {
                if (!File.Exists(file)) return null;
                // A record in a folder that users can change was not written by PatchVice: Undo does not act on it.
                if (!ShadowSafety.IsAdminOnly(Path.GetDirectoryName(file))) return null;
                byte[] b = SafeIo.ReadLimited(file, 1024 * 1024);
                return b == null ? null : Encoding.UTF8.GetString(b);
            }
            catch (Exception) { return null; }
        }

        public void Write(string text)
        {
            string dir = Path.GetDirectoryName(file);
            Directory.CreateDirectory(dir);
            if (Path.DirectorySeparatorChar == '\\') VendorFolderAcl.AdminOnly(dir);
            SafeIo.WriteAtomic(file, text, new UTF8Encoding(false));
        }

        public void Delete()
        {
            try { if (File.Exists(file)) File.Delete(file); }
            catch (Exception) { }
        }
    }

    // schtasks.exe: the list (with the state) and /Change /ENABLE or /DISABLE. Only the task path goes in, in quotes.
    public sealed class SchtasksControl : ITaskControl
    {
        readonly IProcessRunner runner;

        public SchtasksControl(IProcessRunner runner) { this.runner = runner; }

        string Exe
        {
            get { return PatchProcessRules.ResolveSystemTool("schtasks.exe", Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.Is64BitOperatingSystem, Environment.Is64BitProcess); }
        }

        public List<SwitchTask> List()
        {
            List<SwitchTask> l = new List<SwitchTask>();
            try
            {
                ProcessResult r = runner.Run(Exe, "/Query /FO CSV /NH", null, 60000, System.Threading.CancellationToken.None, null);
                if (r == null || !r.Started || r.Output == null) return l;
                foreach (string line in r.Output.Split('\n'))
                {
                    List<string> f = Csv(line.TrimEnd('\r'));
                    if (f.Count < 3 || !f[0].StartsWith("\\", StringComparison.Ordinal)) continue;
                    SwitchTask t = new SwitchTask();
                    t.Path = f[0];
                    t.Enabled = !string.Equals(f[f.Count - 1].Trim(), "Disabled", StringComparison.OrdinalIgnoreCase);
                    l.Add(t);
                    if (l.Count > 5000) break;
                }
            }
            catch (Exception) { }
            return l;
        }

        public static List<string> Csv(string line)
        {
            List<string> l = new List<string>();
            StringBuilder b = new StringBuilder();
            bool q = false;
            for (int i = 0; i < line.Length; i++)
            {
                char c = line[i];
                if (q)
                {
                    if (c == '"' && i + 1 < line.Length && line[i + 1] == '"') { b.Append('"'); i++; }
                    else if (c == '"') q = false;
                    else b.Append(c);
                }
                else if (c == '"') q = true;
                else if (c == ',') { l.Add(b.ToString()); b.Length = 0; }
                else b.Append(c);
            }
            l.Add(b.ToString());
            return l;
        }

        public bool SetEnabled(string path, bool enabled, out string error)
        {
            error = null;
            if (!VendorSwitchApply.ValidTask(path)) { error = "That is not a task path."; return false; }
            ProcessResult r = runner.Run(Exe, "/Change /TN \"" + path + "\" " + (enabled ? "/ENABLE" : "/DISABLE"), null, 60000, System.Threading.CancellationToken.None, null);
            if (r == null || !r.Started) { error = r != null && r.Error != null ? r.Error : "schtasks did not start."; return false; }
            if (r.ExitCode != 0) { error = "schtasks ended with code " + r.ExitCode + (string.IsNullOrWhiteSpace(r.Output) ? "." : ": " + VendorReports.Clip(r.Output, 160)); return false; }
            return true;
        }
    }

    // sc.exe: qc for the start type, config start= to change it.
    public sealed class ScServiceControl : IServiceControl
    {
        readonly IProcessRunner runner;

        public ScServiceControl(IProcessRunner runner) { this.runner = runner; }

        string Exe
        {
            get { return PatchProcessRules.ResolveSystemTool("sc.exe", Environment.GetFolderPath(Environment.SpecialFolder.Windows), Environment.Is64BitOperatingSystem, Environment.Is64BitProcess); }
        }

        public string StartType(string name)
        {
            if (name == null || !Regex.IsMatch(name, @"^[A-Za-z0-9_.\-]{1,80}$")) return null;
            ProcessResult r = runner.Run(Exe, "qc " + name, null, 30000, System.Threading.CancellationToken.None, null);
            if (r == null || !r.Started || r.ExitCode != 0 || r.Output == null) return null;
            return ParseStart(r.Output);
        }

        // "START_TYPE         : 2   AUTO_START (DELAYED)" -> "delayed-auto". Boot and system start return null.
        public static string ParseStart(string output)
        {
            Match m = Regex.Match(output ?? "", @"START_TYPE\s*:\s*\d+\s+([A-Z_]+)(\s*\(DELAYED\))?", RegexOptions.IgnoreCase);
            if (!m.Success) return null;
            string t = m.Groups[1].Value.ToUpperInvariant();
            if (t == "AUTO_START") return m.Groups[2].Success ? "delayed-auto" : "auto";
            if (t == "DEMAND_START") return "demand";
            if (t == "DISABLED") return "disabled";
            return null;
        }

        public bool SetStartType(string name, string startType, out string error)
        {
            error = null;
            if (name == null || !Regex.IsMatch(name, @"^[A-Za-z0-9_.\-]{1,80}$") || Array.IndexOf(new string[] { "auto", "delayed-auto", "demand", "disabled" }, startType) < 0)
            { error = "That service or start type is not allowed."; return false; }
            ProcessResult r = runner.Run(Exe, "config " + name + " start= " + startType, null, 30000, System.Threading.CancellationToken.None, null);
            if (r == null || !r.Started) { error = r != null && r.Error != null ? r.Error : "sc did not start."; return false; }
            if (r.ExitCode != 0) { error = "sc ended with code " + r.ExitCode + (string.IsNullOrWhiteSpace(r.Output) ? "." : ": " + VendorReports.Clip(r.Output, 160)); return false; }
            return true;
        }
    }
}
