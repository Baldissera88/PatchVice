namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Text;
    using System.Threading;

    // What the Compare page and the command line both use: the readers, the scan of PatchVice, and the controls of tasks and services.
    // Tests and the demo give their own.
    public sealed class CompareDeps
    {
        public IVendorFiles Files;
        public IProcessRunner Runner;
        public VendorEnv Env = new VendorEnv();
        public IConflictRegistry Registry;
        public IConflictTasks TaskNames;
        public IConflictApps Apps;
        public ITaskControl Tasks;
        public IServiceControl Services;
        public ISwitchStore Store;
        // The scan of PatchVice for this PC, with the findings of every state (the reasons need the ones that are not available).
        public Func<CancellationToken, ScanResult> Scan;
        public Func<UpdateKind, bool> AllowsKind;
        public Func<List<string>> Holds;
        public bool ReadOnly;
        public bool Admin;
        public bool ServicesAllowed;
        public string Version;
        public Func<DateTime> Now = delegate { return DateTime.Now; };

        public static CompareDeps Real()
        {
            CompareDeps d = new CompareDeps();
            PatchProcess proc = new PatchProcess();
            d.Env = VendorEnv.Real();
            d.Files = new WindowsVendorFiles();
            d.Runner = proc;
            d.Registry = new WindowsConflictRegistry();
            d.TaskNames = new WindowsConflictTasks();
            d.Apps = new WindowsConflictApps();
            d.Tasks = new SchtasksControl(proc);
            d.Services = new ScServiceControl(proc);
            d.Store = new FileSwitchStore();
            d.Admin = d.Env.Admin;
            d.ReadOnly = Policy.ReadOnly;
            d.ServicesAllowed = Policy.SwitchDisableServices;
            d.Version = AppInfo.Version;
            d.AllowsKind = delegate (UpdateKind k) { return k == UpdateKind.Other || Policy.AllowsKind(k); };
            d.Holds = delegate
            {
                try { return SmartSettingsReader.Read().Holds; }
                catch (Exception) { return new List<string>(); }
            };
            d.Scan = delegate (CancellationToken c)
            {
                DeviceInfo device = Inventory.Read(null);
                ICatalogSource src = Wiring.NewSource();
                Scanner scanner = Wiring.NewScanner();
                scanner.IncludeNotApplicable = true;
                scanner.AllowedKinds = new List<UpdateKind> { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Other, UpdateKind.Bios };
                return scanner.Scan(device, src, Wiring.NewProbe(), c, null);
            };
            return d;
        }

        public VendorCompareService Service() { return new VendorCompareService(Files, Runner, Env); }

        public List<VendorToolStatus> Tools(Vendor vendor)
        {
            return Service().Tools(vendor, Registry, TaskNames, Apps);
        }

        public CompareContext Context(Vendor vendor, string toolName)
        {
            CompareContext c = new CompareContext();
            c.Vendor = vendor;
            c.ToolName = toolName;
            c.AllowsKind = AllowsKind;
            try { c.Holds = Holds == null ? new List<string>() : Holds(); }
            catch (Exception) { c.Holds = new List<string>(); }
            c.Now = Now();
            return c;
        }

        // The whole comparison: the tool's report, PatchVice's scan, the rows. Never throws.
        public CompareResult RunCompare(Vendor vendor, CancellationToken cancel, Action<string> progress, out VendorReport report, out string error)
        {
            error = null;
            report = null;
            List<VendorToolStatus> tools = Tools(vendor);
            VendorCompareService svc = Service();
            report = svc.Run(vendor, tools, cancel, progress);
            if (report.Error != null) { error = report.Error; return null; }
            if (progress != null) progress("Scanning this PC with PatchVice...");
            ScanResult scan = null;
            try { scan = Scan == null ? null : Scan(cancel); }
            catch (Exception ex) { error = "PatchVice could not scan this PC: " + ex.Message; return null; }
            if (scan == null) { error = "PatchVice could not scan this PC."; return null; }
            if (scan.Error != null) { error = "PatchVice could not read its catalog: " + scan.Error; return null; }
            return VendorCompareEngine.Compare(report, scan.Findings, Context(vendor, report.ToolName));
        }

        public SwitchReport SwitchReport(Vendor vendor, string dellExport)
        {
            return VendorSwitch.Build(vendor, Registry, TaskNames, Apps, dellExport, ServicesAllowed, Services);
        }

        // The state of the tasks now, for the report (the names come from the file system, the state from schtasks).
        public SwitchReport SwitchReportWithState(Vendor vendor, string dellExport)
        {
            SwitchReport r = SwitchReport(vendor, dellExport);
            try
            {
                List<SwitchTask> now = Tasks == null ? null : Tasks.List();
                if (now != null)
                    foreach (SwitchTask t in r.Tasks)
                        foreach (SwitchTask n in now)
                            if (string.Equals(n.Path, t.Path, StringComparison.OrdinalIgnoreCase)) { t.Enabled = n.Enabled; break; }
            }
            catch (Exception) { }
            return r;
        }

        public SwitchOutcome TurnOff(SwitchReport report, bool confirm)
        {
            return VendorSwitchApply.Apply(Tasks, Services, Store, report, confirm, Admin, ReadOnly, Now());
        }

        public SwitchOutcome Undo()
        {
            return VendorSwitchApply.Undo(Tasks, Services, Store, Admin);
        }

        // Reads the settings of Dell Command | Update with its own export, only when asked (it needs the program and administrator rights).
        public string DellExport(CancellationToken cancel)
        {
            VendorToolStatus dell = null;
            foreach (VendorToolStatus t in Tools(Vendor.Dell)) if (t.Id == SmartConflicts.DellCommandUpdate && t.CanList) dell = t;
            if (dell == null) return null;
            string folder = null;
            try
            {
                folder = Files.MakeWorkFolder(Env.Admin);
                if (folder == null) return null;
                string args = VendorCommands.DellExportSettings(folder);
                if (!VendorCommands.IsReadOnly(args)) return null;
                if (VendorCompareService.CheckElevated(dell.CliPath, Vendor.Dell, Env.Admin) != null) return null;
                ProcessResult p = Runner.Run(dell.CliPath, args, folder, 120000, cancel, null);
                if (p == null || !p.Started || p.ExitCode != 0) return null;
                foreach (string f in Files.Files(folder, "*.xml", 5))
                {
                    string t = Files.ReadText(f, VendorReports.MaxChars);
                    if (t != null) return t;
                }
                return null;
            }
            catch (Exception) { return null; }
            finally { try { if (folder != null) Files.DeleteFolder(folder); } catch (Exception) { } }
        }
    }

    // PatchVice.exe /compare [/run] [/json [<file>]] [/csv <file>] [/html <file>]
    // PatchVice.exe /switch /report [/dellexport] | /apply /confirm | /undo
    // Exit codes of /compare: 0 the lists are the same, 1 they differ, 2 failed, 4 no vendor tool to compare with.
    public static class CompareCli
    {
        public static bool Handles(string[] args)
        {
            if (args == null || args.Length == 0) return false;
            string a = (args[0] ?? "").Trim();
            if (!(a.StartsWith("/", StringComparison.Ordinal) || a.StartsWith("-", StringComparison.Ordinal))) return false;
            a = a.TrimStart('-', '/');
            int cut = a.IndexOfAny(new char[] { '=', ':' });
            if (cut >= 0) a = a.Substring(0, cut);
            a = a.ToLowerInvariant();
            return a == "compare" || a == "switch";
        }

        sealed class Opts
        {
            public bool Compare, Switch, Run, Json, Report, Apply, Confirm, Undo, DellExport;
            public string JsonFile, CsvFile, HtmlFile, Error;
        }

        static Opts ParseArgs(string[] args)
        {
            Opts o = new Opts();
            for (int i = 0; i < args.Length; i++)
            {
                string t = (args[i] ?? "").Trim();
                if (t.Length == 0) continue;
                if (!(t.StartsWith("/", StringComparison.Ordinal) || t.StartsWith("-", StringComparison.Ordinal))) { o.Error = "Unknown argument: " + t; return o; }
                string name = t.TrimStart('-', '/');
                string inline = null;
                int cut = name.IndexOfAny(new char[] { '=', ':' });
                if (cut >= 0) { inline = name.Substring(cut + 1); name = name.Substring(0, cut); }
                name = name.ToLowerInvariant();
                switch (name)
                {
                    case "compare": o.Compare = true; break;
                    case "switch": o.Switch = true; break;
                    case "run": o.Run = true; break;
                    case "report": o.Report = true; break;
                    case "apply": o.Apply = true; break;
                    case "confirm": o.Confirm = true; break;
                    case "undo": o.Undo = true; break;
                    case "dellexport": o.DellExport = true; break;
                    case "json":
                        o.Json = true;
                        if (inline == null && i + 1 < args.Length && !IsOption(args[i + 1])) inline = args[++i];
                        o.JsonFile = string.IsNullOrWhiteSpace(inline) ? null : inline.Trim();
                        break;
                    case "csv":
                    case "html":
                        if (inline == null && i + 1 < args.Length && !IsOption(args[i + 1])) inline = args[++i];
                        if (string.IsNullOrWhiteSpace(inline)) { o.Error = "/" + name + " needs a file name."; return o; }
                        if (name == "csv") o.CsvFile = inline.Trim(); else o.HtmlFile = inline.Trim();
                        break;
                    default: o.Error = "Unknown option: " + t; return o;
                }
            }
            return o;
        }

        static bool IsOption(string s)
        {
            // "/run" or "--json=x" is an option; "/tmp/out/c.csv" (a path on another system) is not.
            return System.Text.RegularExpressions.Regex.IsMatch((s ?? "").Trim(), @"^(-{1,2}|/)[A-Za-z]+([:=].*)?$");
        }

        public static string Usage()
        {
            return "  PatchVice.exe /compare [/run] [/json [<file>]] [/csv <file>] [/html <file>]   PatchVice against the vendor tool (Dell Command Update, HP Image Assistant, Lenovo); /run asks the tool for its list\r\n"
                + "  PatchVice.exe /switch /report [/dellexport]   how the vendor tools are set, and the PatchVice Smart settings that match\r\n"
                + "  PatchVice.exe /switch /apply /confirm         turn off the update tasks of the vendor tools (administrator); nothing is uninstalled\r\n"
                + "  PatchVice.exe /switch /undo                   put back what /switch /apply turned off (administrator)";
        }

        public static int Run(string[] args, CompareDeps d, Action<string> say, Vendor vendor)
        {
            Opts o = ParseArgs(args);
            if (o.Error != null) { say("PatchVice: " + o.Error); say(Usage()); return PatchCli.ExitFailed; }
            if (o.Compare && o.Switch) { say("PatchVice: use /compare or /switch, not both."); return PatchCli.ExitFailed; }
            if (o.Switch) return RunSwitch(o, d, say, vendor);
            return RunCompare(o, d, say, vendor);
        }

        static int RunCompare(Opts o, CompareDeps d, Action<string> say, Vendor vendor)
        {
            List<VendorToolStatus> tools = d.Tools(vendor);
            if (vendor == Vendor.Unknown) { say("This PC is not a Dell, HP or Lenovo, so there is no vendor tool to compare with."); return PatchCli.ExitNotSupported; }
            if (!o.Run)
            {
                if (o.Json)
                {
                    JsonWriter w = new JsonWriter();
                    w.Begin(null);
                    w.Num("schema", 1);
                    w.Str("vendor", Vendors.Name(vendor));
                    w.BeginArray("tools");
                    foreach (VendorToolStatus t in tools)
                    {
                        w.Begin(null);
                        w.Str("name", t.Name);
                        w.Bool("installed", t.Installed);
                        w.Str("version", t.Version);
                        w.Bool("canList", t.CanList);
                        w.Bool("scheduled", t.Scheduled);
                        w.Str("note", t.Note);
                        w.End();
                    }
                    w.End();
                    w.End();
                    return Emit(o, w.ToString(), say, PatchCli.ExitOk);
                }
                say("Vendor update tools on this PC (" + Vendors.Name(vendor) + ")");
                foreach (VendorToolStatus t in tools)
                    say("  " + t.Name + ": " + (t.Installed ? "found" + (t.Version != null ? " " + t.Version : "") + (t.Scheduled ? ", updates on a schedule" : "") + (t.CanList ? "" : ", no list mode") : "not found") + (t.Note != null ? "  (" + t.Note + ")" : ""));
                say("Add /run to ask the tool what it would install and put that next to PatchVice's list. The tool is only asked to list; nothing is installed.");
                return PatchCli.ExitOk;
            }
            VendorReport report;
            string error;
            CompareResult r = d.RunCompare(vendor, CancellationToken.None, delegate (string s) { if (!o.Json || o.JsonFile != null) say(s); }, out report, out error);
            if (r == null)
            {
                say("PatchVice: " + error);
                bool none = report != null && !report.Ran && report.ToolName != null && error != null && (error.IndexOf("not installed", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("was not found", StringComparison.OrdinalIgnoreCase) >= 0 || error.IndexOf("No vendor", StringComparison.OrdinalIgnoreCase) >= 0);
                return none ? PatchCli.ExitNotSupported : PatchCli.ExitFailed;
            }
            string pc = d.Env.ThisVendor == Vendor.Unknown ? Vendors.Name(vendor) + " PC" : Vendors.Name(d.Env.ThisVendor) + " PC";
            try
            {
                if (o.CsvFile != null) File.WriteAllText(o.CsvFile, VendorCompareEngine.Csv(r), new UTF8Encoding(true));
                if (o.HtmlFile != null) File.WriteAllText(o.HtmlFile, VendorCompareEngine.Html(r, pc, d.Version), new UTF8Encoding(false));
            }
            catch (Exception ex) { say("The file could not be written: " + ex.Message); return PatchCli.ExitFailed; }
            int code = r.Both == r.PatchViceCount && r.PatchViceCount == r.VendorCount && r.OnlyVendor == 0 && r.OnlyPatchVice == 0 && r.Different == 0 ? PatchCli.ExitOk : PatchCli.ExitUpdatesFound;
            if (o.Json) return Emit(o, VendorCompareEngine.Json(r, d.Version, d.Now()), say, code);
            say(r.Summary);
            foreach (CompareRow w in r.Rows)
                say("  " + VendorCompareEngine.StatusWord(w.Status, r.ToolName) + ": " + w.Title + (w.PatchViceVersion != null ? "  PatchVice " + w.PatchViceVersion : "") + (w.VendorVersion != null ? "  " + r.ToolName + " " + w.VendorVersion : "")
                    + (string.IsNullOrEmpty(w.Reason) ? "" : "\r\n      " + w.Reason));
            foreach (string n in r.Notes) say("Note: " + n);
            if (o.CsvFile != null) say("CSV written to " + o.CsvFile);
            if (o.HtmlFile != null) say("HTML report written to " + o.HtmlFile);
            return code;
        }

        static int Emit(Opts o, string json, Action<string> say, int code)
        {
            if (o.JsonFile == null || o.JsonFile == "-") { say(json); return code; }
            try { File.WriteAllText(o.JsonFile, json, new UTF8Encoding(false)); }
            catch (Exception ex) { say("The file could not be written: " + ex.Message); return PatchCli.ExitFailed; }
            return code;
        }

        static int RunSwitch(Opts o, CompareDeps d, Action<string> say, Vendor vendor)
        {
            int modes = (o.Report ? 1 : 0) + (o.Apply ? 1 : 0) + (o.Undo ? 1 : 0);
            if (modes != 1) { say("PatchVice: use one of /switch /report, /switch /apply /confirm or /switch /undo."); return PatchCli.ExitFailed; }
            if (o.Report)
            {
                string export = o.DellExport ? d.DellExport(CancellationToken.None) : null;
                if (o.DellExport && export == null) say("Note: the settings of Dell Command | Update could not be exported; the registry values are used.");
                SwitchReport r = d.SwitchReportWithState(vendor, export);
                say(VendorSwitch.ReportText(r));
                return PatchCli.ExitOk;
            }
            if (o.Apply)
            {
                SwitchReport r = d.SwitchReportWithState(vendor, null);
                SwitchOutcome res = d.TurnOff(r, o.Confirm);
                say(res.Text);
                foreach (string s in res.Done) say("  " + s);
                foreach (string s in res.Skipped) say("  skipped: " + s);
                foreach (string s in res.Errors) say("  problem: " + s);
                if (res.NeedsConfirm || res.NeedsAdmin || res.Refused) return PatchCli.ExitFailed;
                return res.Ok ? PatchCli.ExitOk : PatchCli.ExitFailed;
            }
            SwitchOutcome u = d.Undo();
            say(u.Text);
            foreach (string s in u.Done) say("  " + s);
            foreach (string s in u.Skipped) say("  skipped: " + s);
            foreach (string s in u.Errors) say("  problem: " + s);
            return u.Ok ? PatchCli.ExitOk : PatchCli.ExitFailed;
        }
    }
}
