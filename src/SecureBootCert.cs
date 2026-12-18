namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;

    // The 2011 Secure Boot certificates of Microsoft expire in 2026. This file is the pure part: what was read (a snapshot), the plain
    // status and the next step. Reading is in SecureBootCertSource.cs, the actions in SecureBootCertService.cs. Nothing here touches the PC.

    public enum SecureBootCertStatus { Unknown, Updated, InProgress, NeedsBios, NotStarted, TaskMissing, SecureBootOff, NotUefi, Error }

    public enum SecureBootStepState { Unknown, Done, Pending, Failed }

    // One event of the provider Microsoft-Windows-TPM-WMI.
    public sealed class SecureBootCertEvent
    {
        public int Id;
        public DateTime Time;

        public SecureBootCertEvent() { }
        public SecureBootCertEvent(int id, DateTime time) { Id = id; Time = time; }
    }

    // Everything that was read. A null value means "could not be read" or "not there".
    public sealed class SecureBootCertSnapshot
    {
        // Windows started in UEFI mode.
        public bool? UefiBoot;
        // State\UEFISecureBootEnabled
        public bool? SecureBootEnabled;
        // SecureBoot\AvailableUpdates (bitmask), AvailableUpdatesPolicy (set by Intune or a group policy), HighConfidenceOptOut.
        public long? AvailableUpdates, AvailableUpdatesPolicy, HighConfidenceOptOut;
        // SecureBoot\Servicing: UEFICA2023Status ("NotStarted", "InProgress", "Updated"), UEFICA2023Error, UEFICA2023ErrorEvent,
        // WindowsUEFICA2023Capable (0 not in DB, 1 in DB, 2 in DB and booting the 2023 boot manager).
        public string ServicingStatus;
        public long? ServicingError, ServicingErrorEvent, Capable;
        // The task \Microsoft\Windows\PI\Secure-Boot-Update: is it there, is it enabled.
        public bool? TaskPresent, TaskEnabled;
        // The newest events first.
        public List<SecureBootCertEvent> Events = new List<SecureBootCertEvent>();
        // The common names of the certificates in the firmware variables KEK and db. VariablesRead: the variables could be read
        // (administrator only); then an empty list means "no certificate", else nothing is known.
        public bool VariablesRead;
        public List<string> KekNames = new List<string>();
        public List<string> DbNames = new List<string>();
        // What could not be read, in plain words.
        public List<string> Warnings = new List<string>();
    }

    public sealed class SecureBootSteps
    {
        // The KEK "Microsoft Corporation KEK 2K CA 2023", the DB "Windows UEFI CA 2023" (and the other 2023 certificates), and the
        // boot manager signed by Windows UEFI CA 2023.
        public SecureBootStepState Kek = SecureBootStepState.Unknown;
        public SecureBootStepState Db = SecureBootStepState.Unknown;
        public SecureBootStepState BootManager = SecureBootStepState.Unknown;
    }

    // What the rules say. Text and NextAction are plain words for the person at the PC.
    public sealed class SecureBootCertState
    {
        public SecureBootCertStatus Status = SecureBootCertStatus.Unknown;
        public SecureBootSteps Steps = new SecureBootSteps();
        public string Text = "";
        public string NextAction = "";
        // Intune or a group policy owns the update (AvailableUpdatesPolicy is set); PatchVice never touches such a PC.
        public bool ManagedByPolicy;
        // HighConfidenceOptOut is set: the administrator keeps Windows from updating this PC on its own.
        public bool OptedOut;
        public long? AvailableUpdates;
        // The newest BIOS PatchVice offers for this PC, when the status is NeedsBios (set by WithBios).
        public string BiosVersion;
        // The facts behind the status, one short line each.
        public List<string> Details = new List<string>();

        public string Code { get { return SecureBootCertRules.Code(Status); } }
        public string Label { get { return SecureBootCertRules.Label(Status); } }

        public SecureBootCertState Copy()
        {
            SecureBootCertState c = (SecureBootCertState)MemberwiseClone();
            c.Steps = new SecureBootSteps();
            c.Steps.Kek = Steps.Kek; c.Steps.Db = Steps.Db; c.Steps.BootManager = Steps.BootManager;
            c.Details = new List<string>(Details);
            return c;
        }
    }

    public static class SecureBootCertRules
    {
        // Bits of AvailableUpdates.
        public const long BitKek = 0x4;
        public const long BitBootManager = 0x100;
        public const long BitDb = 0x40;
        public const long BitOptionRom = 0x800;
        public const long BitUefiCa = 0x1000;
        public const long BitFlag = 0x4000;
        // All steps asked for.
        public const long AllSteps = 0x5944;
        // The DB and boot manager steps (the ones that finish before the KEK).
        public const long BitsBeforeKek = BitDb | BitBootManager | BitOptionRom | BitUefiCa;

        public const string TaskPath = @"\Microsoft\Windows\PI\Secure-Boot-Update";
        public const string ProviderName = "Microsoft-Windows-TPM-WMI";
        public static readonly int[] EventIds = { 1808, 1801, 1795, 1796, 1799, 1036, 1043, 1044, 1045 };

        public const string KekName2023 = "Microsoft Corporation KEK 2K CA 2023";
        public const string WindowsCaName2023 = "Windows UEFI CA 2023";
        public const string UefiCaName2023 = "Microsoft UEFI CA 2023";
        public const string OptionRomCaName2023 = "Microsoft Option ROM UEFI CA 2023";

        // The codes of PV1 (sbc=).
        public static string Code(SecureBootCertStatus s)
        {
            switch (s)
            {
                case SecureBootCertStatus.Updated: return "upd";
                case SecureBootCertStatus.InProgress: return "prog";
                case SecureBootCertStatus.NeedsBios: return "bios";
                case SecureBootCertStatus.NotStarted: return "none";
                case SecureBootCertStatus.TaskMissing: return "task";
                case SecureBootCertStatus.SecureBootOff: return "off";
                case SecureBootCertStatus.NotUefi: return "legacy";
                case SecureBootCertStatus.Error: return "err";
            }
            return "unk";
        }

        public static readonly string[] Codes = { "upd", "prog", "bios", "none", "task", "off", "legacy", "err", "unk" };

        // The status of a code, or null for a word that is not a code.
        public static SecureBootCertStatus? FromCode(string code)
        {
            string c = (code ?? "").Trim().ToLowerInvariant();
            foreach (SecureBootCertStatus s in Enum.GetValues(typeof(SecureBootCertStatus)))
                if (Code(s) == c) return s;
            return null;
        }

        // The code itself when it is one of the nine, else null.
        public static string CleanCode(string code)
        {
            SecureBootCertStatus? s = FromCode(code);
            return s.HasValue ? Code(s.Value) : null;
        }

        public static string Label(SecureBootCertStatus s)
        {
            switch (s)
            {
                case SecureBootCertStatus.Updated: return "Updated";
                case SecureBootCertStatus.InProgress: return "In progress";
                case SecureBootCertStatus.NeedsBios: return "Needs BIOS";
                case SecureBootCertStatus.NotStarted: return "Not started";
                case SecureBootCertStatus.TaskMissing: return "Task missing";
                case SecureBootCertStatus.SecureBootOff: return "Secure Boot off";
                case SecureBootCertStatus.NotUefi: return "Legacy BIOS";
                case SecureBootCertStatus.Error: return "Error";
            }
            return "Unknown";
        }

        public static string StepLabel(SecureBootStepState s)
        {
            switch (s)
            {
                case SecureBootStepState.Done: return "Done";
                case SecureBootStepState.Pending: return "Pending";
                case SecureBootStepState.Failed: return "Failed";
            }
            return "Unknown";
        }

        public static string Hex(long? v)
        {
            return v.HasValue ? "0x" + v.Value.ToString("X", CultureInfo.InvariantCulture) : "";
        }

        static bool Has(List<string> names, string cn)
        {
            if (names == null) return false;
            foreach (string n in names)
                if (n != null && n.IndexOf(cn, StringComparison.OrdinalIgnoreCase) >= 0) return true;
            return false;
        }

        static bool HasEvent(List<SecureBootCertEvent> events, params int[] ids)
        {
            if (events == null) return false;
            foreach (SecureBootCertEvent e in events)
                if (e != null && Array.IndexOf(ids, e.Id) >= 0) return true;
            return false;
        }

        // The id of the newest event that says where the update stands (1808 done, 1801 not applied, 1795 and 1796 errors), or 0.
        static int LatestStateEvent(List<SecureBootCertEvent> events)
        {
            if (events == null) return 0;
            SecureBootCertEvent best = null;
            foreach (SecureBootCertEvent e in events)
            {
                if (e == null || (e.Id != 1808 && e.Id != 1801 && e.Id != 1795 && e.Id != 1796)) continue;
                if (best == null || e.Time > best.Time) best = e;
            }
            return best == null ? 0 : best.Id;
        }

        // The KEK step is stuck: the DB and boot manager steps are finished, only the KEK (0x4) is left. The usual case is 0x4004.
        public static bool KekStuck(long? availableUpdates)
        {
            long au = availableUpdates ?? 0;
            return (au & BitKek) != 0 && (au & BitsBeforeKek) == 0;
        }

        public static SecureBootCertState Evaluate(SecureBootCertSnapshot s)
        {
            if (s == null) s = new SecureBootCertSnapshot();
            SecureBootCertState st = new SecureBootCertState();
            st.ManagedByPolicy = s.AvailableUpdatesPolicy.HasValue;
            st.OptedOut = s.HighConfidenceOptOut.GetValueOrDefault() != 0;
            st.AvailableUpdates = s.AvailableUpdates;
            long au = s.AvailableUpdates ?? 0;
            string status = (s.ServicingStatus ?? "").Trim();
            Details(s, st);

            if (s.UefiBoot == false)
            {
                st.Status = SecureBootCertStatus.NotUefi;
                st.Text = "This PC starts in legacy BIOS mode. It has no Secure Boot, so the 2023 certificates do not apply.";
                st.NextAction = "Nothing to do for the certificates.";
                return st;
            }
            if (s.SecureBootEnabled == false)
            {
                st.Status = SecureBootCertStatus.SecureBootOff;
                st.Text = "Secure Boot is turned off on this PC, so the certificates are not used now. They are needed when Secure Boot is turned on.";
                st.NextAction = "Turn Secure Boot on in the BIOS if this PC should be protected, then check again.";
                return st;
            }

            bool? kekVar = s.VariablesRead ? (bool?)Has(s.KekNames, KekName2023) : null;
            bool? dbVar = s.VariablesRead ? (bool?)Has(s.DbNames, WindowsCaName2023) : null;
            int latest = LatestStateEvent(s.Events);
            bool kekPending = (au & BitKek) != 0 && kekVar != true;
            bool inProgressText = string.Equals(status, "InProgress", StringComparison.OrdinalIgnoreCase);

            bool updated = string.Equals(status, "Updated", StringComparison.OrdinalIgnoreCase)
                || (s.Capable == 2 && !kekPending && !inProgressText)
                || (latest == 1808 && status.Length == 0);
            if (updated)
            {
                st.Status = SecureBootCertStatus.Updated;
                st.Steps.Kek = st.Steps.Db = st.Steps.BootManager = SecureBootStepState.Done;
                st.Text = "The 2023 Secure Boot certificates are in place.";
                st.NextAction = "Nothing to do.";
                return st;
            }

            long errEvent = s.ServicingErrorEvent ?? 0;
            bool firmwareError = latest == 1795 || latest == 1796 || errEvent == 1795 || errEvent == 1796;
            if (kekVar != true && (KekStuck(s.AvailableUpdates) || firmwareError))
            {
                st.Status = SecureBootCertStatus.NeedsBios;
                st.Text = "This PC needs a newer BIOS before the 2023 Secure Boot certificates can be added.";
                st.NextAction = "Install the newest BIOS for this PC, then the certificates can be applied.";
                Steps(s, st, kekVar, dbVar, au, true);
                return st;
            }

            if (s.ServicingError.HasValue && s.ServicingError.Value != 0)
            {
                st.Status = SecureBootCertStatus.Error;
                st.Text = "Windows could not add the 2023 Secure Boot certificates (error " + ErrorHex(s.ServicingError) + (errEvent != 0 ? ", event " + errEvent : "") + ").";
                st.NextAction = "Install the latest Windows updates and the newest BIOS, then restart. If it stays, look for events 1795 and 1796 of TPM-WMI in the System log.";
                Steps(s, st, kekVar, dbVar, au, false);
                return st;
            }

            if (s.TaskPresent == false || s.TaskEnabled == false)
            {
                st.Status = SecureBootCertStatus.TaskMissing;
                st.Text = s.TaskPresent == false
                    ? "The Windows task that adds the certificates (Secure-Boot-Update) is missing on this PC."
                    : "The Windows task that adds the certificates (Secure-Boot-Update) is turned off on this PC.";
                st.NextAction = "Install the latest Windows updates, or turn the task Secure-Boot-Update on again.";
                Steps(s, st, kekVar, dbVar, au, false);
                return st;
            }

            if (inProgressText || au != 0 || s.Capable == 1)
            {
                st.Status = SecureBootCertStatus.InProgress;
                st.Text = "The 2023 Secure Boot certificates are being added. The steps finish over one or two restarts.";
                st.NextAction = st.ManagedByPolicy
                    ? "Restart the PC when it suits you. Your administrator's policy runs the steps."
                    : "Restart the PC when it suits you. Windows finishes the steps by itself.";
                Steps(s, st, kekVar, dbVar, au, false);
                return st;
            }

            bool known = status.Length > 0 || s.Capable.HasValue || s.AvailableUpdates.HasValue || s.VariablesRead || latest != 0;
            if (!known)
            {
                st.Status = SecureBootCertStatus.Unknown;
                st.Text = "PatchVice cannot tell the state of the Secure Boot certificates on this PC.";
                st.NextAction = "Install the latest Windows updates, then check again.";
                return st;
            }
            st.Status = SecureBootCertStatus.NotStarted;
            st.Text = "The 2023 Secure Boot certificates have not been added to this PC yet.";
            st.NextAction = st.ManagedByPolicy
                ? "Your administrator's policy starts the update. Nothing to do here."
                : st.OptedOut
                    ? "Your administrator has kept Windows from updating this PC on its own. Ask them to start it."
                    : "Install the latest Windows updates. Windows adds the certificates by itself, in steps.";
            Steps(s, st, kekVar, dbVar, au, false);
            return st;
        }

        static string ErrorHex(long? v)
        {
            return v.HasValue ? "0x" + ((uint)v.Value).ToString("X8", CultureInfo.InvariantCulture) : "";
        }

        // The three steps. Evidence first (the certificates, Capable, events), then the bits of AvailableUpdates, then the status.
        static void Steps(SecureBootCertSnapshot s, SecureBootCertState st, bool? kekVar, bool? dbVar, long au, bool kekFailed)
        {
            bool dbDone = s.Capable >= 1 || dbVar == true || HasEvent(s.Events, 1036, 1043, 1044, 1045);
            bool kekDone = kekVar == true;
            bool bootDone = s.Capable == 2 || HasEvent(s.Events, 1799);
            bool error = st.Status == SecureBootCertStatus.Error;

            st.Steps.Db = dbDone ? SecureBootStepState.Done : SecureBootStepState.Pending;
            st.Steps.BootManager = bootDone ? SecureBootStepState.Done : SecureBootStepState.Pending;
            if (kekDone) st.Steps.Kek = SecureBootStepState.Done;
            else if (kekFailed) st.Steps.Kek = SecureBootStepState.Failed;
            else st.Steps.Kek = SecureBootStepState.Pending;

            // The boot manager follows the DB. A KEK that is not done while the other two are, is the next one (and, for an error, the failed one).
            if (error)
            {
                // The first step that is not done, in the order Windows takes them: DB, boot manager, KEK.
                if (st.Steps.Db == SecureBootStepState.Pending) st.Steps.Db = SecureBootStepState.Failed;
                else if (st.Steps.BootManager == SecureBootStepState.Pending) st.Steps.BootManager = SecureBootStepState.Failed;
                else if (st.Steps.Kek == SecureBootStepState.Pending) st.Steps.Kek = SecureBootStepState.Failed;
            }
        }

        static void Details(SecureBootCertSnapshot s, SecureBootCertState st)
        {
            List<string> d = st.Details;
            if (s.UefiBoot.HasValue) d.Add("Start mode: " + (s.UefiBoot.Value ? "UEFI" : "legacy BIOS"));
            if (s.SecureBootEnabled.HasValue) d.Add("Secure Boot: " + (s.SecureBootEnabled.Value ? "on" : "off"));
            if (s.AvailableUpdates.HasValue) d.Add("AvailableUpdates: " + Hex(s.AvailableUpdates));
            if (s.AvailableUpdatesPolicy.HasValue) d.Add("AvailableUpdatesPolicy: " + Hex(s.AvailableUpdatesPolicy) + " (set by Intune or a group policy)");
            if (s.HighConfidenceOptOut.HasValue) d.Add("HighConfidenceOptOut: " + s.HighConfidenceOptOut.Value);
            if (!string.IsNullOrEmpty(s.ServicingStatus)) d.Add("Windows status: " + s.ServicingStatus);
            if (s.Capable.HasValue) d.Add("WindowsUEFICA2023Capable: " + s.Capable.Value);
            if (s.ServicingError.HasValue && s.ServicingError.Value != 0) d.Add("Error: " + ErrorHex(s.ServicingError) + (s.ServicingErrorEvent.HasValue && s.ServicingErrorEvent.Value != 0 ? " (event " + s.ServicingErrorEvent.Value + ")" : ""));
            if (s.TaskPresent.HasValue) d.Add("Task Secure-Boot-Update: " + (s.TaskPresent.Value ? (s.TaskEnabled == false ? "turned off" : "present") : "missing"));
            if (s.Events != null && s.Events.Count > 0)
            {
                List<string> ids = new List<string>();
                foreach (SecureBootCertEvent e in s.Events)
                {
                    if (e == null || ids.Count >= 5) continue;
                    ids.Add(e.Id + " (" + e.Time.ToString("d MMM yyyy", CultureInfo.InvariantCulture) + ")");
                }
                d.Add("Events: " + string.Join(", ", ids.ToArray()));
            }
            if (s.VariablesRead)
            {
                d.Add("Firmware KEK: " + (s.KekNames.Count == 0 ? "no certificate read" : string.Join("; ", s.KekNames.ToArray())));
                d.Add("Firmware db: " + (s.DbNames.Count == 0 ? "no certificate read" : string.Join("; ", s.DbNames.ToArray())));
            }
        }

        // When the PC needs a BIOS and PatchVice has an Available BIOS for it, the next step names it.
        public static SecureBootCertState WithBios(SecureBootCertState state, string availableBiosVersion)
        {
            if (state == null) return null;
            string v = Pv1.Clean(availableBiosVersion, 40);
            if (state.Status != SecureBootCertStatus.NeedsBios || v.Length == 0) return state;
            SecureBootCertState c = state.Copy();
            c.BiosVersion = v;
            c.NextAction = "Install BIOS " + v + ", then the certificates can be applied.";
            return c;
        }

        // Home shows a card for these: everything but done, and a legacy PC where nothing can be done.
        public static bool ShowsCard(SecureBootCertState s)
        {
            return s != null && s.Status != SecureBootCertStatus.Updated && s.Status != SecureBootCertStatus.NotUefi;
        }

        // Not done and something can be (or has to be) done about it: the Fleet count.
        public static bool NeedsAttention(SecureBootCertStatus s)
        {
            return s != SecureBootCertStatus.Updated && s != SecureBootCertStatus.NotUefi && s != SecureBootCertStatus.SecureBootOff;
        }

        // Null when PatchVice may start the update (AvailableUpdates = 0x5944 and the task); else why not, in plain words.
        // Never on a PC where Intune or a group policy owns the update or the administrator opted out.
        public static string StartBlocker(SecureBootCertSnapshot s, SecureBootCertState st, bool isAdmin)
        {
            if (s == null || st == null) return "The state of the certificates is not known.";
            if (st.Status != SecureBootCertStatus.NotStarted) return "The update is not waiting to start (" + st.Label + ").";
            if (s.AvailableUpdatesPolicy.HasValue) return "Intune or a group policy controls the update on this PC.";
            if (s.HighConfidenceOptOut.GetValueOrDefault() != 0) return "The administrator opted this PC out (HighConfidenceOptOut).";
            if ((s.AvailableUpdates ?? 0) != 0) return "AvailableUpdates is already set.";
            if (s.TaskPresent != true || s.TaskEnabled == false) return "The Secure-Boot-Update task is not there or turned off.";
            if (!isAdmin) return "Starting the update needs administrator rights.";
            return null;
        }
    }
}
