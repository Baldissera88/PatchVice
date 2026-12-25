namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // Provisioning mode (PatchVice.exe /provision): the command line, the plan and the result rules. No Windows calls here.

    public enum ProvisionResult { Done, RestartNeeded, Partial, Failed }

    public sealed class ProvisionArgs
    {
        // Null: the default kinds (bios, driver, firmware, dock).
        public List<UpdateKind> Kinds;
        public bool KindsGiven;
        public bool NoBios;
        public int TimeoutMinutes;
        public long MaxSizeMb;
        public string LogFile;
        public string Error;

        // /provision [/kind <list>] [/nobios] [/timeout <minutes>] [/maxsize <MB>] [/log <file>]
        public static ProvisionArgs Parse(string[] args, int defaultTimeout, long defaultMaxMb)
        {
            ProvisionArgs a = new ProvisionArgs();
            a.TimeoutMinutes = defaultTimeout;
            a.MaxSizeMb = defaultMaxMb;
            bool seen = false;
            if (args == null) { a.Error = "Use /provision."; return a; }
            for (int i = 0; i < args.Length; i++)
            {
                string t = (args[i] ?? "").Trim();
                if (t.Length == 0) continue;
                string name;
                string inline = null;
                if (t.StartsWith("--", StringComparison.Ordinal)) name = t.Substring(2);
                else if (t.StartsWith("-", StringComparison.Ordinal) || t.StartsWith("/", StringComparison.Ordinal)) name = t.Substring(1);
                else { a.Error = "Unknown argument: " + t; return a; }
                int cut = name.IndexOfAny(new char[] { '=', ':' });
                if (cut >= 0) { inline = name.Substring(cut + 1); name = name.Substring(0, cut); }
                name = name.ToLowerInvariant();
                switch (name)
                {
                    case "provision": seen = true; break;
                    case "nobios": a.NoBios = true; break;
                    case "kind": case "timeout": case "maxsize": case "log":
                        string v = inline;
                        if (v == null)
                        {
                            if (i + 1 >= args.Length) { a.Error = "/" + name + " needs a value."; return a; }
                            v = args[++i];
                        }
                        v = (v ?? "").Trim();
                        if (v.Length == 0) { a.Error = "/" + name + " needs a value."; return a; }
                        if (name == "log") a.LogFile = v;
                        else if (name == "kind")
                        {
                            string err;
                            List<UpdateKind> k = PatchCli.ParseKinds(v, out err);
                            if (err != null) { a.Error = err; return a; }
                            a.KindsGiven = true;
                            if (a.Kinds == null) a.Kinds = k;
                            else foreach (UpdateKind x in k) if (!a.Kinds.Contains(x)) a.Kinds.Add(x);
                        }
                        else
                        {
                            int n;
                            if (!int.TryParse(v, NumberStyles.Integer, CultureInfo.InvariantCulture, out n)) { a.Error = "/" + name + " needs a whole number."; return a; }
                            if (name == "timeout")
                            {
                                if (n < 1 || n > 720) { a.Error = "/timeout is the time budget in minutes, from 1 to 720."; return a; }
                                a.TimeoutMinutes = n;
                            }
                            else
                            {
                                if (n < 1 || n > 102400) { a.Error = "/maxsize is the size cap of one item in MB, from 1 to 102400."; return a; }
                                a.MaxSizeMb = n;
                            }
                        }
                        break;
                    default:
                        a.Error = "Unknown option: " + t;
                        return a;
                }
            }
            if (!seen) a.Error = "Use /provision.";
            return a;
        }
    }

    // What one run chose to do with one update.
    public enum ProvisionStep { Install, SkipSize, SkipTime, SkipRestartFirst, SkipRequires }

    public sealed class ProvisionItem
    {
        public UpdateFinding Finding;
        public ProvisionStep Step;
        public string Reason;
    }

    public static class ProvisionRules
    {
        // A restart that is waiting does not block flashes when this run starts this soon after boot.
        public const int FreshBootMinutes = 10;

        // The kinds of a run: /kind, else bios, driver, firmware, dock; /nobios; then the policy (AllowedKinds, DisableBiosUpdates).
        public static List<UpdateKind> Kinds(ProvisionArgs a, CliPolicy policy)
        {
            List<UpdateKind> k = new List<UpdateKind>();
            if (a.KindsGiven && a.Kinds != null) k.AddRange(a.Kinds);
            else k.AddRange(new UpdateKind[] { UpdateKind.Driver, UpdateKind.Firmware, UpdateKind.Dock, UpdateKind.Bios });
            if (a.NoBios) k.Remove(UpdateKind.Bios);
            if (policy != null)
            {
                if (policy.AllowedKinds != null && policy.AllowedKinds.Count > 0) k.RemoveAll(delegate (UpdateKind x) { return !policy.AllowedKinds.Contains(x); });
                if (policy.DisableBiosUpdates) k.Remove(UpdateKind.Bios);
            }
            return k;
        }

        // Available updates of the chosen kinds, drivers first and BIOS last. Items over the size cap are not in the list.
        public static List<UpdateFinding> Order(List<UpdateFinding> findings, List<UpdateKind> kinds)
        {
            List<UpdateFinding> pick = new List<UpdateFinding>();
            foreach (UpdateFinding f in findings)
                if (f != null && f.Update != null && f.State == UpdateState.Available && !f.RestartPending && kinds.Contains(f.Update.Kind)) pick.Add(f);
            List<UpdateFinding> ordered = InstallerRules.Order(pick);
            List<UpdateFinding> result = new List<UpdateFinding>();
            foreach (UpdateFinding f in ordered) if (f.Update.Kind != UpdateKind.Bios) result.Add(f);
            foreach (UpdateFinding f in ordered) if (f.Update.Kind == UpdateKind.Bios) result.Add(f);
            return NetworkLate(result);
        }

        static readonly string[] NetworkWords = { "wi-fi", "wifi", "wireless", "wlan", "ethernet", "lan", "network", "wwan" };

        // 1.6.2: a driver that drops the connection for a moment while it installs. Bluetooth is not one.
        public static bool IsNetworkDriver(UpdateFinding f)
        {
            if (f == null || f.Update == null || f.Update.Kind != UpdateKind.Driver) return false;
            if (f.MatchedDriver != null && !string.IsNullOrEmpty(f.MatchedDriver.DeviceClass))
                return string.Equals(f.MatchedDriver.DeviceClass.Trim(), "net", StringComparison.OrdinalIgnoreCase);
            foreach (string w in NetworkWords) if (SmartDisruptive.ContainsWord(f.Update.Title, w)) return true;
            return false;
        }

        // 1.6.2: the network drivers after the other drivers and docks, so those are downloaded before the connection drops. Firmware and
        // BIOS stay last. When an update needs another one, and this would turn the two around, the order stays as it was.
        public static List<UpdateFinding> NetworkLate(List<UpdateFinding> l)
        {
            List<UpdateFinding> r = new List<UpdateFinding>();
            foreach (UpdateFinding f in l) if (!IsFlash(f.Update.Kind) && !IsNetworkDriver(f)) r.Add(f);
            foreach (UpdateFinding f in l) if (IsNetworkDriver(f)) r.Add(f);
            foreach (UpdateFinding f in l) if (IsFlash(f.Update.Kind)) r.Add(f);
            for (int i = 0; i < r.Count; i++)
            {
                if (r[i].Update.Requires == null) continue;
                foreach (string id in r[i].Update.Requires)
                {
                    int now = IndexOf(r, id), was = IndexOf(l, id);
                    if (now > i && was >= 0 && was < l.IndexOf(r[i])) return l;
                }
            }
            return r;
        }

        static int IndexOf(List<UpdateFinding> l, string id)
        {
            for (int i = 0; i < l.Count; i++) if (string.Equals(l[i].Update.Id, id, StringComparison.OrdinalIgnoreCase)) return i;
            return -1;
        }

        public static bool OverSizeCap(CatalogUpdate u, long maxMb)
        {
            return u != null && maxMb > 0 && u.Size > maxMb * 1024L * 1024L;
        }

        public static bool IsFlash(UpdateKind k)
        {
            return k == UpdateKind.Bios || k == UpdateKind.Firmware;
        }

        // Fresh boot: the PC started less than FreshBootMinutes ago.
        public static bool FreshBoot(DateTime now, DateTime? lastBoot)
        {
            if (!lastBoot.HasValue) return false;
            TimeSpan up = now - lastBoot.Value;
            return up >= TimeSpan.Zero && up < TimeSpan.FromMinutes(FreshBootMinutes);
        }

        // BIOS and firmware wait for a restart that is already pending, unless the run started right after boot.
        public static bool FlashBlocked(bool? restartPending, bool freshBoot)
        {
            return restartPending == true && !freshBoot;
        }

        // The time budget is used.
        public static bool OutOfTime(DateTime start, DateTime now, int timeoutMinutes)
        {
            return now - start >= TimeSpan.FromMinutes(timeoutMinutes);
        }

        // The result and the exit code. Failed beats RestartNeeded beats Partial beats Done.
        public static ProvisionResult Decide(bool flashFailed, bool restartNeeded, bool anyFailedOrSkipped)
        {
            if (flashFailed) return ProvisionResult.Failed;
            if (restartNeeded) return ProvisionResult.RestartNeeded;
            if (anyFailedOrSkipped) return ProvisionResult.Partial;
            return ProvisionResult.Done;
        }

        public const int ExitDone = 0;
        public const int ExitFailed = 1;
        public const int ExitRestart = 3010;
        public const int ExitWinPe = 4;

        public static int ExitCode(ProvisionResult r)
        {
            switch (r)
            {
                case ProvisionResult.RestartNeeded: return ExitRestart;
                case ProvisionResult.Failed: return ExitFailed;
                default: return ExitDone;
            }
        }

        // A flash the installer refused for lack of power (charger, battery, unreadable power state): a wait, not a failure.
        public static bool IsPowerProblem(string message)
        {
            string m = message ?? "";
            return m.IndexOf("Connect the charger", StringComparison.Ordinal) >= 0 || m.IndexOf("The battery is at", StringComparison.Ordinal) >= 0
                || m.IndexOf("power state of this PC", StringComparison.Ordinal) >= 0;
        }

        // Counts an outcome: installed, failed, or skipped (with the kind of the failure).
        public static bool Failed(InstallResult r)
        {
            return r == InstallResult.Failed || r == InstallResult.HashMismatch || r == InstallResult.Cancelled;
        }

        public static bool Installed(InstallResult r)
        {
            return r == InstallResult.Success || r == InstallResult.SuccessReboot || r == InstallResult.RebootInitiated;
        }
    }

    // What the run wrote to HKLM\SOFTWARE\PatchVice\Provision.
    public sealed class ProvisionRecord
    {
        public const string KeyPath = @"SOFTWARE\PatchVice\Provision";
        public DateTime LastRun;
        public string Version;
        public ProvisionResult Result;
        public int Installed, Failed, Skipped;
        public int DurationSeconds;
        public string Context;
        public string Note;

        public Dictionary<string, object> ToValues()
        {
            Dictionary<string, object> d = new Dictionary<string, object>(StringComparer.Ordinal);
            d["LastRun"] = LastRun.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture);
            d["Version"] = Version ?? "";
            d["Result"] = Result.ToString();
            d["Installed"] = Installed;
            d["Failed"] = Failed;
            d["Skipped"] = Skipped;
            d["Duration"] = DurationSeconds;
            d["Context"] = Context ?? "";
            if (!string.IsNullOrEmpty(Note)) d["Note"] = Note;
            return d;
        }

        // The detection script of the Intune app accepts these results.
        public static bool CountsAsRun(string result)
        {
            return result == "Done" || result == "RestartNeeded" || result == "Partial";
        }
    }
}
