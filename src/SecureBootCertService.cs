namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Runtime.CompilerServices;
    using System.Text;

    public sealed class SecureBootCertResult
    {
        public SecureBootCertSnapshot Snapshot;
        public SecureBootCertState State;
    }

    // What the Smart agent needs for one run.
    public sealed class SmartSecureBootInfo
    {
        public SecureBootCertStatus Status;
        public string Code;
        // The PC needs a BIOS before the certificates can be added: an Available BIOS gets the reason "Secure Boot certificates".
        public bool NeedsBios;
    }

    public sealed class SecureBootStartOutcome
    {
        public bool Started;
        // A line for the log; null when there was nothing to say (the update is not waiting to start).
        public string Text;
    }

    // The code of a run's status for PV1 (sbc=). SmartModel.cs is fixed, so it lives here as the 1.3 numbers do.
    public static class SecureBootStatus
    {
        static readonly ConditionalWeakTable<SmartStatus, string> table = new ConditionalWeakTable<SmartStatus, string>();

        public static void Set(SmartStatus s, string code)
        {
            if (s == null) return;
            table.Remove(s);
            string c = SecureBootCertRules.CleanCode(code);
            if (c != null) table.Add(s, c);
        }

        // One of the nine codes, or null: not known or switched off.
        public static string Code(SmartStatus s)
        {
            string c;
            return s != null && table.TryGetValue(s, out c) ? c : null;
        }
    }

    public static class SecureBootCertService
    {
        // Tests replace them.
        public static Func<ISecureBootCertSource> SourceFactory = delegate
        {
            if (DemoMode.Active) return new DemoSecureBootSource();
            return new WindowsSecureBootSource();
        };
        public static Func<ISecureBootCertWriter> WriterFactory = delegate { return new WindowsSecureBootWriter(); };

        // The version of the newest Available BIOS of a scan, or null.
        public static string AvailableBios(ScanResult scan)
        {
            if (scan == null || scan.Findings == null || !Policy.AllowsKind(UpdateKind.Bios)) return null;
            foreach (UpdateFinding f in scan.Findings)
                if (f != null && f.Update != null && f.Update.Kind == UpdateKind.Bios && f.State == UpdateState.Available && !string.IsNullOrEmpty(f.Update.Version))
                    return f.Update.Version;
            return null;
        }

        public static SecureBootCertResult Check(ISecureBootCertSource src, bool readVariables, ScanResult scan)
        {
            SecureBootCertResult r = new SecureBootCertResult();
            r.Snapshot = SecureBootCertReader.Read(src, readVariables);
            r.State = SecureBootCertRules.WithBios(SecureBootCertRules.Evaluate(r.Snapshot), AvailableBios(scan));
            return r;
        }

        // On this PC. Reads the firmware variables too when the person is an administrator.
        public static SecureBootCertResult Check(ScanResult scan)
        {
            ISecureBootCertSource src = SourceFactory();
            return Check(src, src.IsAdmin, scan);
        }

        // For the Smart agent: the status (no firmware variables, so a daily run touches nothing but the registry). Null when the check is off.
        public static SmartSecureBootInfo AgentInfo(DeviceInfo device)
        {
            if (!Policy.SecureBootCertCheck) return null;
            SecureBootCertResult r = Check(SourceFactory(), false, null);
            SmartSecureBootInfo i = new SmartSecureBootInfo();
            i.Status = r.State.Status;
            i.Code = r.State.Code;
            i.NeedsBios = r.State.Status == SecureBootCertStatus.NeedsBios;
            return i;
        }

        // The Smart agent calls this right before a restart that PatchVice makes. Policy SecureBootCertUpdate decides; the rules in
        // StartBlocker keep it off every PC where Intune, a group policy or an opt-out owns the update.
        public static string StartForAgent(DeviceInfo device, Action<string> say)
        {
            if (!Policy.SecureBootCertUpdate || Policy.ReadOnly) return null;
            SecureBootStartOutcome o = Start(SourceFactory(), WriterFactory(), BiosSettingsService.BitLockerFactory(), say);
            return o.Text;
        }

        public static SecureBootStartOutcome Start(ISecureBootCertSource src, ISecureBootCertWriter writer, IBiosBitLocker bitLocker, Action<string> say)
        {
            SecureBootStartOutcome o = new SecureBootStartOutcome();
            SecureBootCertSnapshot snap = SecureBootCertReader.Read(src, false);
            SecureBootCertState st = SecureBootCertRules.Evaluate(snap);
            string why = SecureBootCertRules.StartBlocker(snap, st, src != null && src.IsAdmin);
            if (why != null)
            {
                // Only a PC that waits to start has something to explain.
                if (st.Status == SecureBootCertStatus.NotStarted) o.Text = "Secure Boot certificates: not started. " + why;
                return o;
            }
            if (writer == null) { o.Text = "Secure Boot certificates: not started. There is no way to write on this PC."; return o; }
            bool suspended = false;
            if (bitLocker != null)
            {
                bool? on = bitLocker.ProtectionOn();
                if (on != false)
                {
                    string err = bitLocker.SuspendOneRestart();
                    if (err != null)
                    {
                        o.Text = "Secure Boot certificates: not started. BitLocker could not be suspended (" + err + "), and a change of the certificates could make the PC ask for the recovery key.";
                        return o;
                    }
                    suspended = true;
                    if (say != null) say("BitLocker is suspended for one restart.");
                }
            }
            string e1 = writer.SetAvailableUpdates(SecureBootCertRules.AllSteps);
            if (e1 != null)
            {
                if (suspended && bitLocker != null) bitLocker.Resume();
                o.Text = "Secure Boot certificates: not started. " + e1;
                return o;
            }
            o.Started = true;
            string e2 = writer.StartTask();
            o.Text = "Secure Boot certificates: update started (AvailableUpdates " + SecureBootCertRules.Hex(SecureBootCertRules.AllSteps) + "). The steps finish over the next restarts." +
                (e2 != null ? " " + e2 + " Windows runs the task itself within a few hours." : "");
            return o;
        }

        // ---------- text ----------

        static string Steps(SecureBootSteps s)
        {
            return "KEK " + SecureBootCertRules.StepLabel(s.Kek).ToLowerInvariant() + ", DB " + SecureBootCertRules.StepLabel(s.Db).ToLowerInvariant() +
                ", boot manager " + SecureBootCertRules.StepLabel(s.BootManager).ToLowerInvariant();
        }

        public static string StepsLine(SecureBootCertState s)
        {
            return s == null ? "" : Steps(s.Steps);
        }

        public static string Table(SecureBootCertResult r)
        {
            SecureBootCertState s = r.State;
            StringBuilder b = new StringBuilder();
            b.AppendLine("Secure Boot certificates: " + s.Label);
            b.AppendLine(s.Text);
            if (s.Status != SecureBootCertStatus.Updated && s.Status != SecureBootCertStatus.NotUefi && s.Status != SecureBootCertStatus.SecureBootOff && s.Status != SecureBootCertStatus.Unknown)
                b.AppendLine("Steps: " + Steps(s.Steps));
            b.AppendLine("Next: " + s.NextAction);
            if (s.ManagedByPolicy) b.AppendLine("The update is controlled by Intune or a group policy on this PC.");
            if (s.OptedOut) b.AppendLine("An administrator opted this PC out of the automatic update.");
            foreach (string d in s.Details) b.AppendLine("  " + d);
            foreach (string w in r.Snapshot.Warnings) b.AppendLine("Note: " + w);
            return b.ToString().TrimEnd();
        }

        static string StepWord(SecureBootStepState s) { return SecureBootCertRules.StepLabel(s).ToLowerInvariant(); }

        public static string Json(SecureBootCertResult r, string version, DateTime now)
        {
            SecureBootCertState s = r.State;
            JsonWriter w = new JsonWriter();
            w.Begin(null);
            w.Num("schema", 1);
            w.Str("tool", "PatchVice");
            w.Str("version", version);
            w.Str("time", now.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
            w.Str("mode", "secureboot");
            w.Str("status", s.Code);
            w.Str("statusName", s.Status.ToString());
            w.Str("label", s.Label);
            w.Str("text", s.Text);
            w.Str("nextAction", s.NextAction);
            if (!string.IsNullOrEmpty(s.BiosVersion)) w.Str("biosVersion", s.BiosVersion); else w.Null("biosVersion");
            w.Begin("steps");
            w.Str("kek", StepWord(s.Steps.Kek));
            w.Str("db", StepWord(s.Steps.Db));
            w.Str("bootManager", StepWord(s.Steps.BootManager));
            w.End();
            w.Bool("managedByPolicy", s.ManagedByPolicy);
            w.Bool("optedOut", s.OptedOut);
            if (s.AvailableUpdates.HasValue) w.Str("availableUpdates", SecureBootCertRules.Hex(s.AvailableUpdates)); else w.Null("availableUpdates");
            SecureBootCertSnapshot n = r.Snapshot;
            if (n.UefiBoot.HasValue) w.Bool("uefi", n.UefiBoot.Value); else w.Null("uefi");
            if (n.SecureBootEnabled.HasValue) w.Bool("secureBoot", n.SecureBootEnabled.Value); else w.Null("secureBoot");
            if (n.Capable.HasValue) w.Num("windowsUefiCa2023Capable", n.Capable.Value); else w.Null("windowsUefiCa2023Capable");
            if (n.TaskPresent.HasValue) w.Bool("taskPresent", n.TaskPresent.Value); else w.Null("taskPresent");
            w.Bool("firmwareRead", n.VariablesRead);
            w.BeginArray("kekCertificates");
            foreach (string c in n.KekNames) w.Str(null, c);
            w.End();
            w.BeginArray("dbCertificates");
            foreach (string c in n.DbNames) w.Str(null, c);
            w.End();
            w.BeginArray("events");
            foreach (SecureBootCertEvent e in n.Events)
            {
                w.Begin(null);
                w.Num("id", e.Id);
                w.Str("time", e.Time.ToString("yyyy-MM-ddTHH:mm:ss", CultureInfo.InvariantCulture));
                w.End();
            }
            w.End();
            w.BeginArray("warnings");
            foreach (string x in n.Warnings) w.Str(null, x);
            w.End();
            w.End();
            return w.ToString();
        }
    }
}
