namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Globalization;
    using System.Runtime.InteropServices;
    using System.Security.Principal;
    using Microsoft.Win32;

    // What Windows says about its own setup. Read by WindowsSetup.ReadFacts; tests fill it in.
    public sealed class SetupFacts
    {
        public DateTime NowUtc;
        // OOBEComplete of kernel32. Null: Windows did not say.
        public bool? OobeDone;
        // HKLM\SYSTEM\Setup, OOBEInProgress. Only asked when OobeDone is null.
        public bool OobeFlag;
        // HKLM\SYSTEM\Setup, SystemSetupInProgress.
        public bool SetupFlag;
        // A Configuration Manager task sequence runs.
        public bool TaskSequence;
        // The Enrollment Status Page: its device phase, and the account phase of somebody's first sign-in, are not done.
        public bool DevicePhase, AccountPhase;
        // Somebody other than the setup account (defaultuser0) has a session, or Windows could not say who.
        public bool RealUser;
        // Since when traces that may be stale have held the agent back. Null: they did not.
        public DateTime? SinceUtc;
    }

    // Smart updates wait while Windows is being set up: they would install next to the apps of the Enrollment Status Page, drop its
    // network, or restart the PC in the account phase, where Windows does not support a restart. PatchVice.exe /provision is the part
    // that is made for this time, and it is not held back here.
    public static class WindowsSetup
    {
        // The registry can keep "not done" for ever (an Enrollment Status Page that failed, timed out or was skipped). Such a trace
        // holds the agent for this long and then no more, so a PC never stays without updates because of it.
        public const int StaleHours = 8;
        // The person just got the PC: let the desktop settle before the first run.
        public const int SettleMinutes = 10;

        public const string MemoryKey = @"SOFTWARE\PatchVice";
        public const string MemoryValue = "WindowsSetupSince";

        // Why the agent waits, or null. "since" is what to remember for the next time (null: forget).
        public static string Reason(SetupFacts f, out DateTime? since)
        {
            since = null;
            if (f == null) return null;
            if (f.TaskSequence) { since = f.SinceUtc; return "a task sequence runs"; }
            if (f.SetupFlag && !f.RealUser) { since = f.SinceUtc; return "Windows setup runs"; }
            bool oobe = f.OobeDone.HasValue ? !f.OobeDone.Value : f.OobeFlag;
            // Nobody but the setup account: this is certain, also for a PC that lies in stock for weeks after pre-provisioning.
            if (oobe && !f.RealUser) { since = f.SinceUtc; return "Windows is being set up"; }

            string why = f.AccountPhase ? "the account setup of the Enrollment Status Page is not done"
                : f.DevicePhase ? "the device setup of the Enrollment Status Page is not done"
                : oobe || f.SetupFlag ? "Windows is being set up" : null;
            if (why == null) return null;
            // A time in the future comes from a clock that was wrong before Windows set it.
            since = f.SinceUtc.HasValue && f.SinceUtc.Value <= f.NowUtc ? f.SinceUtc : f.NowUtc;
            return f.NowUtc - since.Value < TimeSpan.FromHours(StaleHours) ? why : null;
        }

        // The Enrollment Status Page in the registry. A phase that the policy skips (0xffffffff) is not waited for.
        public static void ReadPhases(IProvisionSystem sys, SetupFacts f)
        {
            try
            {
                if (sys.HklmKeyExists(ProvisionContext.EspSetupKey) && !On(sys.HklmValue(ProvisionContext.EspSetupKey, "HasProvisioningCompleted"))) f.DevicePhase = true;
            }
            catch (Exception) { }
            string[] ids = null;
            try { ids = sys.HklmSubKeys(ProvisionContext.EnrollmentsKey); }
            catch (Exception) { }
            if (ids == null) return;
            foreach (string id in ids)
            {
                try
                {
                    string first = ProvisionContext.EnrollmentsKey + "\\" + id + "\\FirstSync";
                    if (!sys.HklmKeyExists(first)) continue;
                    object done = sys.HklmValue(first, "IsSyncDone");
                    if (done != null && !On(done) && !On(sys.HklmValue(first, "SkipDeviceStatusPage"))) f.DevicePhase = true;
                    if (On(sys.HklmValue(first, "SkipUserStatusPage"))) continue;
                    string[] sids = sys.HklmSubKeys(first);
                    if (sids == null) continue;
                    foreach (string sid in sids)
                    {
                        if (!sid.StartsWith("S-1-", StringComparison.OrdinalIgnoreCase)) continue;
                        object user = sys.HklmValue(first + "\\" + sid, "IsSyncDone");
                        if (user != null && !On(user)) f.AccountPhase = true;
                    }
                }
                catch (Exception) { }
            }
        }

        static bool On(object v)
        {
            if (v == null) return false;
            if (v is int) return (int)v != 0;
            if (v is long) return (long)v != 0;
            string s = Convert.ToString(v, CultureInfo.InvariantCulture).Trim();
            return s == "1" || string.Equals(s, "true", StringComparison.OrdinalIgnoreCase);
        }

        // "defaultuser0" and its like: the account Windows uses for its setup.
        public static bool IsSetupAccount(string account)
        {
            string a = account ?? "";
            int i = a.LastIndexOf('\\');
            if (i >= 0) a = a.Substring(i + 1);
            const string Name = "defaultuser";
            if (!a.StartsWith(Name, StringComparison.OrdinalIgnoreCase) || a.Length == Name.Length) return false;
            for (int n = Name.Length; n < a.Length; n++) if (a[n] < '0' || a[n] > '9') return false;
            return true;
        }

        public static bool AnyRealUser(IEnumerable<string> sids, Func<string, string> accountOf)
        {
            foreach (string sid in sids)
            {
                string name = null;
                try { name = accountOf(sid); }
                catch (Exception) { }
                if (!IsSetupAccount(name)) return true;
            }
            return false;
        }

        // ---------- this PC ----------

        // Why Smart updates wait on this PC, or null. Remembers since when a trace that may be stale holds them. Never throws.
        public static string ReasonHere()
        {
            if (System.IO.Path.DirectorySeparatorChar != '\\') return null;
            try
            {
                SetupFacts f = ReadFacts();
                DateTime? since;
                string why = Reason(f, out since);
                if (since != f.SinceUtc) Remember(since);
                return why;
            }
            catch (Exception) { return null; }
        }

        static SetupFacts ReadFacts()
        {
            WindowsProvisionSystem sys = new WindowsProvisionSystem();
            SetupFacts f = new SetupFacts();
            f.NowUtc = DateTime.UtcNow;
            f.OobeDone = ReadOobeDone();
            f.OobeFlag = On(sys.HklmValue(@"SYSTEM\Setup", "OOBEInProgress"));
            f.SetupFlag = On(sys.HklmValue(@"SYSTEM\Setup", "SystemSetupInProgress"));
            f.TaskSequence = Running("TSManager");
            ReadPhases(sys, f);
            f.RealUser = AnyRealUser(SmartSignalsReader.CurrentSignedIn(), delegate (string sid)
            {
                return new SecurityIdentifier(sid).Translate(typeof(NTAccount)).Value;
            });
            DateTime t;
            string s = sys.HklmValue(MemoryKey, MemoryValue) as string;
            if (s != null && DateTime.TryParseExact(s, "yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal, out t)) f.SinceUtc = t;
            return f;
        }

        static void Remember(DateTime? since)
        {
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hklm.CreateSubKey(MemoryKey))
                {
                    if (since.HasValue) k.SetValue(MemoryValue, since.Value.ToString("yyyy-MM-ddTHH:mm:ssZ", CultureInfo.InvariantCulture), RegistryValueKind.String);
                    else k.DeleteValue(MemoryValue, false);
                }
            }
            catch (Exception) { }
        }

        static bool Running(string process)
        {
            Process[] all = Process.GetProcessesByName(process);
            foreach (Process p in all) p.Dispose();
            return all.Length > 0;
        }

        static bool? ReadOobeDone()
        {
            try
            {
                int done;
                return OOBEComplete(out done) ? (bool?)(done != 0) : null;
            }
            catch (Exception) { return null; }
        }

        [DllImport("kernel32.dll", SetLastError = true)]
        [return: MarshalAs(UnmanagedType.Bool)]
        static extern bool OOBEComplete(out int isOobeComplete);
    }
}
