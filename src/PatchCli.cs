namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Threading;

    // The command line of PatchVice (Intune remediation scripts, Configuration Manager, a supporter in a console).
    //
    //   PatchVice.exe /scan    [/json <file>] [/kind <list>] [/severity critical|recommended|all] [/refresh]
    //   PatchVice.exe /detect  [same]            exit 1 when updates of the chosen kinds are available
    //   PatchVice.exe /install [/kind <list>] [/severity ...] [/noreboot] [/biospassword-file <file>] [/log <file>]
    //                          [/dryrun] [/refresh] [/json <file>]
    //   PatchVice.exe /help
    //
    // Both "/name", "-name" and "--name" are read, also "/name=value" and "/name:value". Names are not case sensitive.
    // /kind is a list of bios, driver, firmware, software, dock, other (comma separated). Without /kind, /scan shows all
    // kinds, while /detect and /install leave the BIOS out: a BIOS update on the command line must be asked for with
    // "/kind bios" (or a list with bios in it). /severity: critical = Critical only; recommended = Critical and Recommended
    // (and updates the vendor did not rate); all = every one. Default: all for /scan, recommended for /detect and /install.
    // /biospassword-file: a text file (first line is the password), or a .bin file made by the HP password tool.
    //
    // Exit codes: 0 done or nothing to do, 1 updates found (/detect), 2 failed (also a wrong command line),
    // 3010 done, restart needed, 4 this PC is not supported (no vendor catalog for it).
    // When some updates failed and a restart is also needed, the exit code is 2 and the text says that a restart is needed.
    //
    // JSON report (schema 1; the same shape for every mode, "results" only for /install):
    // {
    //   "schema": 1, "tool": "PatchVice", "version": "1.0.0", "time": "2026-03-12T10:15:00", "mode": "scan|detect|install",
    //   "exitCode": 0, "error": null, "supported": true, "unsupportedReason": null,
    //   "device": { "computer", "vendor", "manufacturer", "model", "friendlyModel", "systemId", "serial", "biosVersion",
    //               "biosDate", "ecVersion", "os", "osBuild", "osDisplayVersion", "osArchitecture", "isAdmin",
    //               "onAcPower", "hasBattery", "batteryPercent", "bitLockerProtection", "rebootPending" },
    //   "catalog": { "source", "fetchedAt", "fromCache", "signatureChecked", "version" },
    //   "summary": { "available", "restartPending", "upToDate", "notApplicable", "unknown", "byKind": { "bios": n, "driver": n, ... } },
    //   "updates": [ { "id", "title", "kind", "state", "restartPending", "severity", "installedVersion", "version", "releaseDate",
    //                  "sizeBytes", "reboot", "selected", "reason", "category", "url" } ],
    //   "results": [ { "id", "title", "kind", "result", "exitCode", "message", "started", "ended", "log" } ],
    //   "warnings": [ "..." ]
    // }
    // "updates" holds the findings that match /kind and /severity, Available ones first.
    public enum CliMode { None, Scan, Install, Detect, Help, Agent, Register, Unregister, SmartStatus, SmartReset, RestartNotices, Version, Rollback, BiosSettings, SecureBoot }

    public enum CliSeverity { All, Recommended, Critical }

    public sealed class CliArgs
    {
        public CliMode Mode = CliMode.None;
        public string JsonFile;
        // Null: every kind (see the default for /detect and /install in the comment above).
        public List<UpdateKind> Kinds;
        public bool KindsGiven;
        public CliSeverity Severity = CliSeverity.All;
        public bool SeverityGiven;
        public bool NoReboot;
        public bool Refresh;
        public bool DryRun;
        public string BiosPasswordFile;
        // /biossettings: /apply writes the changes, /confirm says the person agreed.
        public bool BiosApply;
        // What /smartreset clears: "holds".
        public string ResetTarget;
        public string LogFile;
        // 1.3 rollback: /rollback <entryId> [/confirm], /rollback /list.
        public string RollbackId;
        public bool RollbackList;
        public bool Confirm;
        // /fromshadow: this process is the shadow copy of the installed PatchVice.exe, whose path follows (may be null).
        public bool FromShadow;
        public string ShadowOrigin;
        // A problem with the command line, in plain words.
        public string Error;
    }

    // What an administrator's policy says (ADMX); the program fills it.
    public sealed class CliPolicy
    {
        public bool ReadOnly;
        public bool DisableBiosUpdates;
        public List<UpdateKind> AllowedKinds;
    }

    // How the command line reaches the PC and the engines; tests give fakes.
    public sealed class CliDeps
    {
        public Func<DeviceInfo> ReadDevice;
        public Func<ICatalogSource> Source;
        public Func<Scanner> Scanner;
        public Func<Installer> Installer;
        public Func<IDeviceProbe> Probe;
        public Action<string> Stdout;
        public CliPolicy Policy;
        public Dictionary<Vendor, IVendorInstallPrep> Prep;
        // The vendor hooks for the PC that was read (HP checks the CVA against its system id). Used before Prep when set.
        public Func<DeviceInfo, Dictionary<Vendor, IVendorInstallPrep>> PrepFor;
        public Func<string, string> ReadFile;
        public Action<string, string> WriteFile;
        public Func<string, bool> FileExists;
        public string Version;
        public Func<DateTime> Now;
        // Smart updates: /agent, /register, /unregister, /smartstatus. Returns the exit code.
        public Func<CliMode, int> Smart;
        // /version: "PatchVice 1.2.6 (MSI, C:\Program Files\PatchVice)".
        public Func<string> VersionLine;
        // Security advisories: a fetcher for the online part (tests); null uses the real one when the real catalog source is used.
        public Func<IAdvisoryFetcher> AdvisoryFetcher;
        // 1.3: /rollback. Returns the exit code.
        public Func<CliArgs, int> Rollback;
    }

    public static class PatchCli
    {
        public const int ExitOk = 0;
        public const int ExitUpdatesFound = 1;
        public const int ExitFailed = 2;
        public const int ExitRebootNeeded = 3010;
        public const int ExitNotSupported = 4;

        // ---------- command line ----------

        public static CliArgs Parse(string[] args)
        {
            CliArgs a = new CliArgs();
            if (args == null) return a;
            for (int i = 0; i < args.Length; i++)
            {
                string raw = args[i] ?? "";
                string t = raw.Trim();
                if (t.Length == 0) continue;
                string name;
                string inline = null;
                if (t.StartsWith("--", StringComparison.Ordinal)) name = t.Substring(2);
                else if (t.StartsWith("-", StringComparison.Ordinal) || t.StartsWith("/", StringComparison.Ordinal)) name = t.Substring(1);
                else { a.Error = "Unknown argument: " + raw; return a; }
                int cut = name.IndexOfAny(new char[] { '=', ':' });
                if (cut >= 0) { inline = name.Substring(cut + 1); name = name.Substring(0, cut); }
                name = name.ToLowerInvariant();
                switch (name)
                {
                    case "scan": if (!SetMode(a, CliMode.Scan)) return a; break;
                    case "install": if (!SetMode(a, CliMode.Install)) return a; break;
                    case "detect": if (!SetMode(a, CliMode.Detect)) return a; break;
                    case "help": case "h": case "?": a.Mode = CliMode.Help; break;
                    case "agent": if (!SetMode(a, CliMode.Agent)) return a; break;
                    case "register": if (!SetMode(a, CliMode.Register)) return a; break;
                    case "unregister": if (!SetMode(a, CliMode.Unregister)) return a; break;
                    case "smartstatus": if (!SetMode(a, CliMode.SmartStatus)) return a; break;
                    case "smartreset":
                        if (!SetMode(a, CliMode.SmartReset)) return a;
                        if (inline == null && i + 1 < args.Length && !(args[i + 1] ?? "").Trim().StartsWith("/", StringComparison.Ordinal) && !(args[i + 1] ?? "").Trim().StartsWith("-", StringComparison.Ordinal)) inline = args[++i];
                        a.ResetTarget = inline == null ? null : inline.Trim().ToLowerInvariant();
                        if (a.ResetTarget != "holds") { a.Error = "/smartreset needs what to clear. Use /smartreset holds."; return a; }
                        break;
                    case "rollback":
                        if (!SetMode(a, CliMode.Rollback)) return a;
                        if (inline == null && i + 1 < args.Length && !(args[i + 1] ?? "").Trim().StartsWith("/", StringComparison.Ordinal) && !(args[i + 1] ?? "").Trim().StartsWith("-", StringComparison.Ordinal)) inline = args[++i];
                        if (!string.IsNullOrWhiteSpace(inline)) a.RollbackId = inline.Trim();
                        break;
                    case "list": a.RollbackList = true; break;
                    case "confirm": a.Confirm = true; break;
                    case "restartnotices": if (!SetMode(a, CliMode.RestartNotices)) return a; break;
                    case "version": if (!SetMode(a, CliMode.Version)) return a; break;
                    case "biossettings": if (!SetMode(a, CliMode.BiosSettings)) return a; break;
                    case "secureboot": if (!SetMode(a, CliMode.SecureBoot)) return a; break; // 1.4 (A, Secure Boot certificates)
                    case "apply": a.BiosApply = true; break;
                    case "fromshadow":
                        a.FromShadow = true;
                        if (inline == null && i + 1 < args.Length && !(args[i + 1] ?? "").Trim().StartsWith("/", StringComparison.Ordinal) && !(args[i + 1] ?? "").Trim().StartsWith("-", StringComparison.Ordinal)) inline = args[++i];
                        if (!string.IsNullOrWhiteSpace(inline)) a.ShadowOrigin = inline.Trim();
                        break;
                    case "noreboot": a.NoReboot = true; break;
                    case "refresh": a.Refresh = true; break;
                    case "dryrun": a.DryRun = true; break;
                    case "json": case "log": case "biospassword-file": case "kind": case "severity":
                        string v = inline;
                        // /biossettings /json without a file prints the JSON to the console.
                        if (name == "json" && v == null && Array.Exists(args, delegate (string x) { return string.Equals((x ?? "").Trim().TrimStart('-', '/'), "biossettings", StringComparison.OrdinalIgnoreCase) || string.Equals((x ?? "").Trim().TrimStart('-', '/'), "secureboot", StringComparison.OrdinalIgnoreCase); })
                            && (i + 1 >= args.Length || (args[i + 1] ?? "").Trim().StartsWith("/", StringComparison.Ordinal) || (args[i + 1] ?? "").Trim().StartsWith("-", StringComparison.Ordinal)))
                            v = "-";
                        if (v == null)
                        {
                            if (i + 1 >= args.Length) { a.Error = "/" + name + " needs a value."; return a; }
                            v = args[++i];
                        }
                        if (string.IsNullOrWhiteSpace(v)) { a.Error = "/" + name + " needs a value."; return a; }
                        if (name == "json") a.JsonFile = v.Trim();
                        else if (name == "log") a.LogFile = v.Trim();
                        else if (name == "biospassword-file") a.BiosPasswordFile = v.Trim();
                        else if (name == "kind")
                        {
                            string err;
                            List<UpdateKind> k = ParseKinds(v, out err);
                            if (err != null) { a.Error = err; return a; }
                            a.KindsGiven = true;
                            if (a.Kinds == null) a.Kinds = k;
                            else foreach (UpdateKind x in k) if (!a.Kinds.Contains(x)) a.Kinds.Add(x);
                        }
                        else
                        {
                            CliSeverity s;
                            if (!TryParseSeverity(v, out s)) { a.Error = "/severity must be critical, recommended or all, not \"" + v + "\"."; return a; }
                            a.Severity = s;
                            a.SeverityGiven = true;
                        }
                        break;
                    default:
                        a.Error = "Unknown option: " + raw;
                        return a;
                }
            }
            return a;
        }

        static bool SetMode(CliArgs a, CliMode m)
        {
            if (a.Mode != CliMode.None && a.Mode != CliMode.Help && a.Mode != m)
            {
                a.Error = "Use only one mode (/scan, /detect, /install, /agent, /register, /unregister, /smartstatus, /smartreset, /restartnotices or /version).";
                return false;
            }
            a.Mode = m;
            return true;
        }

        public static List<UpdateKind> ParseKinds(string text, out string error)
        {
            error = null;
            List<UpdateKind> l = new List<UpdateKind>();
            foreach (string part in (text ?? "").Split(new char[] { ',', ';', ' ', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                switch (part.Trim().ToLowerInvariant())
                {
                    case "bios": case "uefi": Add(l, UpdateKind.Bios); break;
                    case "driver": case "drivers": Add(l, UpdateKind.Driver); break;
                    case "firmware": Add(l, UpdateKind.Firmware); break;
                    case "software": case "application": case "applications": case "apps": Add(l, UpdateKind.Software); break;
                    case "dock": case "docks": Add(l, UpdateKind.Dock); break;
                    case "other": Add(l, UpdateKind.Other); break;
                    case "all":
                        foreach (UpdateKind k in new UpdateKind[] { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Other, UpdateKind.Bios }) Add(l, k);
                        break;
                    default:
                        error = "Unknown kind \"" + part + "\". Use bios, driver, firmware, software, dock or other.";
                        return l;
                }
            }
            if (l.Count == 0) error = "/kind needs at least one kind.";
            return l;
        }

        static void Add(List<UpdateKind> l, UpdateKind k)
        {
            if (!l.Contains(k)) l.Add(k);
        }

        public static bool TryParseSeverity(string s, out CliSeverity v)
        {
            v = CliSeverity.All;
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "critical": v = CliSeverity.Critical; return true;
                case "recommended": v = CliSeverity.Recommended; return true;
                case "all": v = CliSeverity.All; return true;
                default: return false;
            }
        }

        public static string Usage()
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("PatchVice command line");
            sb.AppendLine("  PatchVice.exe /scan    [/json <file>] [/kind <list>] [/severity critical|recommended|all] [/refresh]");
            sb.AppendLine("  PatchVice.exe /detect  [/kind <list>] [/severity ...]   exit code 1 when updates are available");
            sb.AppendLine("  PatchVice.exe /install [/kind <list>] [/severity ...] [/noreboot] [/dryrun]");
            sb.AppendLine("                         [/biospassword-file <file>] [/log <file>] [/json <file>]");
            sb.AppendLine("  PatchVice.exe /version   show the version and where PatchVice runs from");
            sb.AppendLine("  PatchVice.exe /biossettings [/json [<file>]]   BIOS settings against the policy; exit code 1 when some differ");
            sb.AppendLine("  PatchVice.exe /biossettings /apply /confirm [/biospassword-file <file>]   write them (administrator); they take effect after a restart");
            sb.AppendLine("Smart updates (1.1):");
            sb.AppendLine("  PatchVice.exe /agent         one cycle: check, plan, install, ask for a restart (SYSTEM; the scheduled task runs this)");
            sb.AppendLine("  PatchVice.exe /register      make the scheduled tasks (PatchVice must be under Program Files)");
            sb.AppendLine("  PatchVice.exe /unregister    remove them");
            sb.AppendLine("  PatchVice.exe /smartstatus   show the last status");
            sb.AppendLine("  PatchVice.exe /restartnotices   start the notices (tray) for the users who are signed in; the MSI runs this after an install (administrator)");
            sb.AppendLine("  PatchVice.exe /smartreset holds   clear the holds of the health check on this PC (administrator)");
            sb.AppendLine("  PatchVice.exe /provision [/kind <list>] [/nobios] [/timeout <minutes>] [/maxsize <MB>] [/log <file>]   provisioning mode for Autopilot and task sequences");
            sb.AppendLine("  PatchVice.exe /serviceconfig   set the options of PatchVice Service (delayed start, restart after a failure) and remove the old scheduled tasks (administrator)");
            // 1.4 (A, Secure Boot certificates)
            sb.AppendLine("  PatchVice.exe /secureboot [/json [<file>]]   the state of the 2023 Secure Boot certificates; exit code 1 when they are not done");
            sb.AppendLine("Rollback (1.3):");
            sb.AppendLine("  PatchVice.exe /rollback /list              the installs that can be rolled back, with their ids");
            sb.AppendLine("  PatchVice.exe /rollback <id> [/confirm]    put the earlier driver back on that device (administrator); without /confirm it only shows what it would do");
            // 1.4 (B, fleet hold)
            sb.AppendLine("  PatchVice.exe /fleetholds /in <csv or folder> /out <PatchVice-holds.json> [/minfailures <n>] [/failrate <percent>]");
            sb.AppendLine("                                             decides from the exported Smart updates status of the fleet which updates failed on the Pilot and Early rings, and writes the hold feed");
            sb.AppendLine("Approve first (1.5):"); // 1.5 (A)
            sb.AppendLine(ApprovalCli.Usage());
            // 1.5 (D1)
            sb.AppendLine("Central store (1.5):");
            sb.AppendLine(CentralCli.Usage());
            sb.AppendLine(UpdateTimingCli.Usage()); // 1.5.1
            sb.AppendLine(SmartExportCli.Usage()); // 1.6.3
            sb.AppendLine("Compare and switch (1.4):");
            sb.AppendLine(CompareCli.Usage());
            sb.AppendLine("Kinds: bios, driver, firmware, software, dock, other. /detect and /install leave the BIOS out unless /kind names it.");
            sb.AppendLine("Exit codes: 0 done or nothing to do, 1 updates found, 2 failed, 3010 restart needed, 4 PC not supported.");
            return sb.ToString().TrimEnd();
        }

        // ---------- choosing ----------

        // The kinds the run works on: /kind (or all but BIOS for /detect and /install), cut by the policy.
        public static List<UpdateKind> EffectiveKinds(CliArgs a, CliPolicy policy)
        {
            List<UpdateKind> k = new List<UpdateKind>();
            if (a.KindsGiven && a.Kinds != null) k.AddRange(a.Kinds);
            else
            {
                k.AddRange(new UpdateKind[] { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Other });
                if (a.Mode == CliMode.Scan) k.Add(UpdateKind.Bios);
            }
            if (policy != null)
            {
                if (policy.AllowedKinds != null && policy.AllowedKinds.Count > 0) k.RemoveAll(delegate (UpdateKind x) { return !policy.AllowedKinds.Contains(x); });
                if (policy.DisableBiosUpdates && a.Mode != CliMode.Scan) k.Remove(UpdateKind.Bios);
            }
            return k;
        }

        public static CliSeverity EffectiveSeverity(CliArgs a)
        {
            if (a.SeverityGiven) return a.Severity;
            return a.Mode == CliMode.Scan ? CliSeverity.All : CliSeverity.Recommended;
        }

        // An update the vendor did not rate counts as Recommended.
        public static bool SeverityMatches(Severity s, CliSeverity filter)
        {
            Severity eff = s == Severity.Unknown ? Severity.Recommended : s;
            switch (filter)
            {
                case CliSeverity.Critical: return eff == Severity.Critical;
                case CliSeverity.Recommended: return eff >= Severity.Recommended;
                default: return true;
            }
        }

        public static List<UpdateFinding> Matching(ScanResult scan, CliArgs a, CliPolicy policy, bool onlyAvailable)
        {
            List<UpdateKind> kinds = EffectiveKinds(a, policy);
            CliSeverity sev = EffectiveSeverity(a);
            List<UpdateFinding> l = new List<UpdateFinding>();
            foreach (UpdateFinding f in scan.Findings)
            {
                if (!kinds.Contains(f.Update.Kind)) continue;
                if (onlyAvailable && (f.State != UpdateState.Available || f.RestartPending)) continue;
                if (f.State == UpdateState.Available && !SeverityMatches(f.Update.Severity, sev)) continue;
                l.Add(f);
            }
            return l;
        }

        // ---------- run ----------

        public static int Run(string[] args, CliDeps deps)
        {
            Action<string> say = deps.Stdout ?? new Action<string>(Console.WriteLine);
            CliArgs a = Parse(args);
            if (a.Error != null)
            {
                say("PatchVice: " + a.Error);
                say("Run PatchVice.exe /help for the options.");
                return ExitFailed;
            }
            if (a.Mode == CliMode.Help) { say(Usage()); return ExitOk; }
            if (a.Mode == CliMode.None) { say(Usage()); return ExitFailed; }
            if (a.Mode == CliMode.Version) { say(deps.VersionLine != null ? deps.VersionLine() : AppInfo.Name + " " + (deps.Version ?? AppInfo.Version)); return ExitOk; }
            if (a.Mode == CliMode.Rollback)
            {
                string rerr = RollbackCli.Check(a);
                if (rerr != null) { say("PatchVice: " + rerr); return ExitFailed; }
                if (deps.Rollback == null) { say("Rolling back is not available here."); return ExitFailed; }
                return deps.Rollback(a);
            }
            if (a.Mode == CliMode.Agent || a.Mode == CliMode.Register || a.Mode == CliMode.Unregister || a.Mode == CliMode.SmartStatus || a.Mode == CliMode.SmartReset || a.Mode == CliMode.RestartNotices)
            {
                if (deps.Smart == null) { say("Smart updates are not available here."); return ExitFailed; }
                return deps.Smart(a.Mode);
            }
            if (a.Mode == CliMode.BiosSettings) return BiosSettingsCli.Run(a, deps, say);
            if (a.Mode == CliMode.SecureBoot) return SecureBootCertCli.Run(a, deps, say); // 1.4 (A)
            CliPolicy policy = deps.Policy ?? new CliPolicy();
            if (a.Mode == CliMode.Install && policy.ReadOnly)
            {
                say("Installing is switched off by your administrator (read only mode).");
                return ExitFailed;
            }

            // Look at the password file before any work is done.
            InstallOptions io = null;
            if (a.Mode == CliMode.Install)
            {
                io = new InstallOptions();
                string perr = ReadPassword(a, deps, io);
                if (perr != null) { say(perr); return ExitFailed; }
            }

            DeviceInfo device;
            try { device = deps.ReadDevice(); }
            catch (Exception ex)
            {
                say("This PC could not be read: " + ex.Message);
                return ExitFailed;
            }

            ScanResult scan;
            try
            {
                ICatalogSource src = deps.Source();
                CatalogSource cs = src as CatalogSource;
                if (cs != null && a.Refresh) cs.ForceRefresh = true;
                Scanner scanner = deps.Scanner();
                scanner.AllowedKinds = EffectiveKinds(a, policy);
                scanner.IncludeNotApplicable = a.Mode == CliMode.Scan;
                IDeviceProbe probe = deps.Probe != null ? deps.Probe() : new DeviceProbe();
                scan = scanner.Scan(device, src, probe, CancellationToken.None, delegate (string s) { say(s); });
                if (io != null) io.Source = src;
                AdvisoryCli.Prepare(scan, src, deps.AdvisoryFetcher);
            }
            catch (Exception ex)
            {
                say("The scan failed: " + ex.Message);
                return ExitFailed;
            }

            if (!scan.Supported)
            {
                say(scan.UnsupportedReason ?? "This PC is not supported.");
                WriteJson(a, deps, BuildJson(scan, null, a, policy, ExitNotSupported, deps), say);
                return ExitNotSupported;
            }
            if (scan.Error != null)
            {
                say(scan.Error);
                WriteJson(a, deps, BuildJson(scan, null, a, policy, ExitFailed, deps), say);
                return ExitFailed;
            }

            List<UpdateFinding> available = Matching(scan, a, policy, true);
            int code;
            List<InstallOutcome> outcomes = null;
            if (a.Mode == CliMode.Scan)
            {
                say(Summary(scan, a, policy));
                code = ExitOk;
            }
            else if (a.Mode == CliMode.Detect)
            {
                say(Summary(scan, a, policy));
                code = available.Count > 0 ? ExitUpdatesFound : ExitOk;
            }
            else
            {
                say(Summary(scan, a, policy));
                if (available.Count == 0)
                {
                    say("Nothing to install.");
                    code = ExitOk;
                }
                else
                {
                    io.Device = device;
                    io.NoReboot = a.NoReboot;
                    io.DryRun = a.DryRun;
                    io.LogFile = a.LogFile;
                    io.DisableBiosUpdates = policy.DisableBiosUpdates;
                    if (deps.PrepFor != null) io.Prep = deps.PrepFor(device);
                    else if (deps.Prep != null) io.Prep = deps.Prep;
                    try
                    {
                        Installer inst = deps.Installer();
                        outcomes = inst.Run(available, io, delegate (InstallProgress p)
                        {
                            if (p.Step == "Done") say("[" + p.Index + "/" + p.Count + "] " + p.Finding.Update.Title + ": " + p.Message);
                        }, CancellationToken.None);
                    }
                    catch (Exception ex)
                    {
                        say("The install failed: " + ex.Message);
                        return ExitFailed;
                    }
                    say(InstallSummary(outcomes));
                    code = ExitCodeForInstall(outcomes);
                }
            }
            WriteJson(a, deps, BuildJson(scan, outcomes, a, policy, code, deps), say);
            return code;
        }

        // The password file: a .bin (HP) is passed on as a path; a text file gives its first line.
        static string ReadPassword(CliArgs a, CliDeps deps, InstallOptions io)
        {
            if (string.IsNullOrEmpty(a.BiosPasswordFile)) return null;
            Func<string, bool> exists = delegate (string p) { return deps.FileExists != null ? deps.FileExists(p) : File.Exists(p); };
            if (a.BiosPasswordFile.EndsWith(".bin", StringComparison.OrdinalIgnoreCase))
            {
                if (!exists(a.BiosPasswordFile)) return "The BIOS password file was not found: " + a.BiosPasswordFile;
                io.BiosPasswordBinFile = a.BiosPasswordFile;
                return null;
            }
            try
            {
                string text = deps.ReadFile != null ? deps.ReadFile(a.BiosPasswordFile) : File.ReadAllText(a.BiosPasswordFile);
                string first = null;
                foreach (string line in (text ?? "").Replace("\r", "").Split('\n'))
                    if (line.Trim().Length > 0) { first = line.TrimEnd(); break; }
                if (first == null) return "The BIOS password file is empty: " + a.BiosPasswordFile;
                io.BiosPassword = first;
                return null;
            }
            catch (Exception ex)
            {
                return "The BIOS password file could not be read: " + ex.Message;
            }
        }

        static void WriteJson(CliArgs a, CliDeps deps, string json, Action<string> say)
        {
            if (string.IsNullOrEmpty(a.JsonFile)) return;
            try
            {
                if (deps.WriteFile != null) deps.WriteFile(a.JsonFile, json);
                else
                {
                    string dir = Path.GetDirectoryName(Path.GetFullPath(a.JsonFile));
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    File.WriteAllText(a.JsonFile, json, new UTF8Encoding(false));
                }
            }
            catch (Exception ex)
            {
                say("The JSON report could not be written: " + ex.Message);
            }
        }

        // ---------- exit codes ----------

        // 2 when something failed, else 3010 when a restart is needed, else 0. Skipped and not applicable are fine.
        public static int ExitCodeForInstall(List<InstallOutcome> outcomes)
        {
            bool reboot = false;
            if (outcomes == null) return ExitOk;
            foreach (InstallOutcome o in outcomes)
            {
                if (o.Result == InstallResult.Failed || o.Result == InstallResult.HashMismatch || o.Result == InstallResult.Cancelled) return ExitFailed;
                if (o.RebootNeeded) reboot = true;
            }
            return reboot ? ExitRebootNeeded : ExitOk;
        }

        // ---------- text ----------

        static string D(DateTime? d)
        {
            return d.HasValue ? d.Value.ToString("d MMM yyyy", CultureInfo.InvariantCulture) : "";
        }

        public static string Summary(ScanResult scan, CliArgs a, CliPolicy policy)
        {
            StringBuilder sb = new StringBuilder();
            DeviceInfo d = scan.Device;
            if (d != null)
                sb.AppendLine((d.FriendlyModel ?? d.Model ?? "This PC") + " (" + Vendors.Name(d.Vendor) + ", model id " + (d.SystemId ?? "unknown") + "), BIOS " + (d.BiosVersion ?? d.BiosVersionRaw ?? "unknown")
                    + (d.BiosDate.HasValue ? " from " + D(d.BiosDate) : "") + ", " + (d.OsCaption ?? "Windows") + ".");
            if (scan.Catalog != null) sb.AppendLine("Catalog: " + (scan.Catalog.FromCache ? "from the cache" : "fresh") + (scan.Catalog.SignatureChecked ? ", signature checked" : "") + ".");
            List<UpdateFinding> match = Matching(scan, a, policy, false);
            int avail = 0, waiting = 0;
            foreach (UpdateFinding f in match) if (f.State == UpdateState.Available) { if (f.RestartPending) waiting++; else avail++; }
            sb.AppendLine(avail == 0 ? "No updates available." : avail + " update(s) available:");
            if (waiting > 0 && avail == 0) sb.AppendLine(waiting + " update(s) installed already and finish after a restart:");
            foreach (UpdateFinding f in match)
            {
                if (f.State != UpdateState.Available && a.Mode != CliMode.Scan) continue;
                if (f.State == UpdateState.NotApplicable) continue;
                CatalogUpdate u = f.Update;
                sb.AppendLine("  " + StateTag(f) + " " + Vendors.KindName(u.Kind) + ": " + u.Title + " " + (u.Version ?? "") + (u.Severity == Severity.Critical ? " [critical]" : "") + (string.IsNullOrEmpty(f.Reason) ? "" : " - " + f.Reason) + (f.State == UpdateState.Available ? SecurityTail(u) : ""));
            }
            foreach (string w in scan.Warnings) sb.AppendLine("Note: " + w);
            return sb.ToString().TrimEnd();
        }

        // " - Fixes INTEL-SA-01234 (CVE-2026-1234, 8.1)" or "", from the advisories of the scan.
        static string SecurityTail(CatalogUpdate u)
        {
            string sec = AdvisoryRules.CliText(AdvisoryCli.For(u), 3);
            return sec == null ? "" : " - " + sec;
        }

        static string StateTag(UpdateFinding f)
        {
            return f.RestartPending ? "[restart]" : StateTag(f.State);
        }

        static string StateTag(UpdateState s)
        {
            switch (s)
            {
                case UpdateState.Available: return "[new]";
                case UpdateState.UpToDate: return "[ok] ";
                case UpdateState.Unknown: return "[?]  ";
                default: return "[n/a]";
            }
        }

        public static string InstallSummary(List<InstallOutcome> outcomes)
        {
            StringBuilder sb = new StringBuilder();
            int ok = 0, reboot = 0, failed = 0, other = 0;
            foreach (InstallOutcome o in outcomes)
            {
                if (o.Result == InstallResult.Success) ok++;
                else if (o.RebootNeeded) reboot++;
                else if (o.Result == InstallResult.Failed || o.Result == InstallResult.HashMismatch || o.Result == InstallResult.Cancelled) failed++;
                else other++;
            }
            sb.Append("Result: " + ok + " installed, " + reboot + " installed and need a restart, " + failed + " failed, " + other + " skipped or not needed.");
            foreach (InstallOutcome o in outcomes)
                if (o.Result == InstallResult.Failed || o.Result == InstallResult.HashMismatch || o.Result == InstallResult.Cancelled)
                    sb.Append("\r\n  Failed: " + o.Finding.Update.Title + ": " + o.Message);
            if (reboot > 0) sb.Append("\r\nRestart the PC to finish the installation.");
            return sb.ToString();
        }

        // ---------- JSON ----------

        public static string BuildJson(ScanResult scan, List<InstallOutcome> outcomes, CliArgs a, CliPolicy policy, int exitCode, CliDeps deps)
        {
            JsonWriter w = new JsonWriter();
            DateTime now = deps != null && deps.Now != null ? deps.Now() : DateTime.Now;
            string ver = deps != null && deps.Version != null ? deps.Version : typeof(PatchCli).Assembly.GetName().Version.ToString(3);
            w.Begin();
            w.Num("schema", 1);
            w.Str("tool", "PatchVice");
            w.Str("version", ver);
            w.Str("time", now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            w.Str("mode", a.Mode == CliMode.Install ? "install" : a.Mode == CliMode.Detect ? "detect" : "scan");
            w.Num("exitCode", exitCode);
            w.Str("error", scan.Error);
            w.Bool("supported", scan.Supported);
            w.Str("unsupportedReason", scan.UnsupportedReason);
            DeviceInfo d = scan.Device;
            w.BeginObj("device");
            if (d != null)
            {
                w.Str("computer", d.ComputerName);
                w.Str("vendor", Vendors.Name(d.Vendor));
                w.Str("manufacturer", d.Manufacturer);
                w.Str("model", d.Model);
                w.Str("friendlyModel", d.FriendlyModel);
                w.Str("systemId", d.SystemId);
                w.Str("serial", PcText.SerialText(d));
                w.Str("biosVersion", d.BiosVersion ?? d.BiosVersionRaw);
                w.Str("biosDate", d.BiosDate.HasValue ? d.BiosDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null);
                w.Str("ecVersion", d.EcVersion);
                w.Str("os", d.OsCaption);
                w.Num("osBuild", d.OsBuild);
                w.Str("osDisplayVersion", d.OsDisplayVersion);
                w.Str("osArchitecture", d.OsArchitecture);
                w.Bool("isAdmin", d.IsAdmin);
                w.NBool("onAcPower", d.OnAcPower);
                w.NBool("hasBattery", d.HasBattery);
                w.NNum("batteryPercent", d.BatteryPercent);
                w.NBool("bitLockerProtection", d.BitLockerProtectionOn);
                w.NBool("rebootPending", d.RebootPending);
            }
            w.EndObj();
            w.BeginObj("catalog");
            if (scan.Catalog != null)
            {
                w.Str("source", scan.Catalog.SourceUrl);
                w.Str("fetchedAt", scan.Catalog.FetchedAt.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
                w.Bool("fromCache", scan.Catalog.FromCache);
                w.Bool("signatureChecked", scan.Catalog.SignatureChecked);
                w.Str("version", scan.Catalog.CatalogVersion);
            }
            w.EndObj();
            w.BeginObj("summary");
            w.Num("available", scan.AvailableCount);
            w.Num("restartPending", scan.RestartCount);
            w.Num("upToDate", scan.Count(UpdateState.UpToDate));
            w.Num("notApplicable", scan.Count(UpdateState.NotApplicable));
            w.Num("unknown", scan.Count(UpdateState.Unknown));
            w.BeginObj("byKind");
            foreach (UpdateKind k in new UpdateKind[] { UpdateKind.Bios, UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Software, UpdateKind.Dock, UpdateKind.Other })
                w.Num(Vendors.KindName(k).ToLowerInvariant(), scan.AvailableOf(k));
            w.EndObj();
            w.EndObj();
            w.BeginArr("updates");
            foreach (UpdateFinding f in Matching(scan, a, policy, false))
            {
                CatalogUpdate u = f.Update;
                w.BeginObj(null);
                w.Str("id", u.Id);
                w.Str("title", u.Title);
                w.Str("kind", Vendors.KindName(u.Kind).ToLowerInvariant());
                w.Str("state", f.State.ToString().ToLowerInvariant());
                w.Bool("restartPending", f.RestartPending);
                w.Str("severity", u.Severity.ToString().ToLowerInvariant());
                w.Str("installedVersion", f.InstalledVersion);
                w.Str("version", u.Version);
                w.Str("releaseDate", u.ReleaseDate.HasValue ? u.ReleaseDate.Value.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) : null);
                w.Num("sizeBytes", u.Size);
                w.Str("reboot", u.Reboot.ToString().ToLowerInvariant());
                w.Bool("selected", f.Selected);
                w.Str("reason", f.Reason);
                w.Str("category", u.Category);
                w.Str("url", u.DownloadUrl);
                w.Raw("advisories", AdvisoryCli.JsonText(AdvisoryCli.For(u)));
                w.EndObj();
            }
            w.EndArr();
            if (outcomes != null)
            {
                w.BeginArr("results");
                foreach (InstallOutcome o in outcomes)
                {
                    CatalogUpdate u = o.Finding.Update;
                    w.BeginObj(null);
                    w.Str("id", u.Id);
                    w.Str("title", u.Title);
                    w.Str("kind", Vendors.KindName(u.Kind).ToLowerInvariant());
                    w.Str("result", o.Result.ToString());
                    w.Num("exitCode", o.ExitCode);
                    w.Str("message", o.Message);
                    w.Str("started", o.Started.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
                    w.Str("ended", o.Ended.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
                    w.Str("log", o.LogFile);
                    w.EndObj();
                }
                w.EndArr();
            }
            w.BeginArr("warnings");
            foreach (string s in scan.Warnings) w.Item(s);
            w.EndArr();
            w.EndObj();
            return w.ToString();
        }

        // Indented JSON with commas handled.
        sealed class JsonWriter
        {
            readonly StringBuilder sb = new StringBuilder();
            readonly Stack<bool> first = new Stack<bool>();

            void Pre(string name)
            {
                if (first.Count > 0)
                {
                    if (!first.Peek()) sb.Append(',');
                    first.Pop(); first.Push(false);
                    sb.Append("\n").Append(' ', first.Count * 2);
                }
                if (name != null) sb.Append(HistoryJson.Quote(name)).Append(": ");
            }

            public void Begin() { sb.Append('{'); first.Push(true); }
            public void BeginObj(string name) { Pre(name); sb.Append('{'); first.Push(true); }
            public void BeginArr(string name) { Pre(name); sb.Append('['); first.Push(true); }
            public void EndObj() { End('}'); }
            public void EndArr() { End(']'); }

            void End(char c)
            {
                bool empty = first.Pop();
                if (!empty) sb.Append("\n").Append(' ', first.Count * 2);
                sb.Append(c);
            }

            public void Str(string n, string v) { Pre(n); sb.Append(HistoryJson.Quote(v)); }
            public void Item(string v) { Pre(null); sb.Append(HistoryJson.Quote(v)); }
            public void Num(string n, long v) { Pre(n); sb.Append(v.ToString(CultureInfo.InvariantCulture)); }
            public void NNum(string n, int? v) { Pre(n); sb.Append(v.HasValue ? v.Value.ToString(CultureInfo.InvariantCulture) : "null"); }
            public void Bool(string n, bool v) { Pre(n); sb.Append(v ? "true" : "false"); }
            public void Raw(string n, string json) { Pre(n); sb.Append(json); }
            public void NBool(string n, bool? v) { Pre(n); sb.Append(v.HasValue ? (v.Value ? "true" : "false") : "null"); }

            public override string ToString()
            {
                // The outer object is closed by the caller's EndObj.
                return sb.ToString() + "\n";
            }
        }
    }
}
