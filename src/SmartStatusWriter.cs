namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using Microsoft.Win32;

    // Where the agent leaves its values for ConfigMgr hardware inventory and Intune remediation output.
    public interface ISmartRegistry
    {
        void Write(Dictionary<string, object> values);
    }

    public sealed class WindowsSmartRegistry : ISmartRegistry
    {
        public const string KeyPath = @"SOFTWARE\PatchVice\Smart";

        public void Write(Dictionary<string, object> values)
        {
            if (Path.DirectorySeparatorChar != '\\') return;
            try
            {
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hklm.CreateSubKey(KeyPath))
                    foreach (KeyValuePair<string, object> kv in values)
                    {
                        if (kv.Value is int) k.SetValue(kv.Key, (int)kv.Value, RegistryValueKind.DWord);
                        else k.SetValue(kv.Key, kv.Value as string ?? "", RegistryValueKind.String);
                    }
            }
            catch (Exception) { }
        }
    }

    public static class SmartStatusWriter
    {
        // The values under HKLM\SOFTWARE\PatchVice\Smart: strings and DWORDs (int). Dates are ISO 8601 text.
        public static Dictionary<string, object> Values(SmartStatus s, SmartState st, DateTime now, RestartSchedule schedule)
        {
            Dictionary<string, object> d = new Dictionary<string, object>();
            d["LastRun"] = Iso(now);
            d["Ring"] = s.Ring.ToString();
            d["Schedule"] = schedule.ToString();
            d["Enabled"] = s.Enabled ? 1 : 0;
            d["Waiting"] = s.Waiting;
            d["Installed"] = s.Installed;
            d["Held"] = s.Held;
            d["RestartPending"] = st != null && st.RestartPendingSince.HasValue ? 1 : 0;
            DateTime? dl = st != null && st.RestartDeadline.HasValue ? st.RestartDeadline : s.RestartDeadline;
            d["RestartDeadline"] = dl.HasValue && st != null && st.RestartPendingSince.HasValue && !SmartStatusExtra.Paused(s) ? Iso(dl.Value) : ""; // 1.6 (P): no deadline while paused
            // Only findings of the last 7 days that are still held on this PC, so the status recovers when they age out or are released.
            List<HealthFinding> active = SmartHealth.ActiveProblems(st, now);
            d["HealthProblems"] = active.Count;
            string last = "";
            if (active.Count > 0) last = active[active.Count - 1].Text ?? "";
            d["LastHealthText"] = Cut(last, 500);
            d["Conflicts"] = SmartConflicts.SourceList(s.Conflicts);
            d["ConflictCount"] = s.Conflicts == null ? 0 : s.Conflicts.Count;
            d["Mode"] = s.Mode.ToString();
            // 1.3: open high advisories and differing BIOS settings. -1 means not known (advisories off, no BIOS policy).
            int? cves = SmartSecurityStatus.Cves(s), bios = SmartSecurityStatus.Bios(s);
            d["Cves"] = cves.HasValue ? cves.Value : -1;
            d["BiosDiffering"] = bios.HasValue ? bios.Value : -1;
            d["SecureBootCert"] = SecureBootStatus.Code(s) ?? ""; // 1.4 (A): the code for sbc=, empty when not known
            FleetHoldStatus.Fill(d, st, now);
            int? apw = ApprovalMerge.StatusCount(s); // 1.5 (A): apw=, -1 when approval is not required
            d["AwaitingApproval"] = apw.HasValue ? apw.Value : -1;
            d["ForceHeld"] = Cut(s.ForceHeldBecause ?? "", 300);
            d["BlockedVendorRestarts"] = s.BlockedVendorRestarts;
            d["LastError"] = Cut(s.LastError ?? "", 500);
            d["Summary"] = Cut(s.Summary ?? "", 500);
            return d;
        }

        static string Iso(DateTime t)
        {
            return t.ToString("s", CultureInfo.InvariantCulture);
        }

        static string Cut(string t, int max)
        {
            if (t == null) return "";
            return t.Length <= max ? t : t.Substring(0, max);
        }

        // For /smartstatus: a few plain lines.
        public static string Describe(SmartStatus s, RestartSchedule schedule)
        {
            if (s == null) return "No Smart updates status yet. The agent has not run on this PC.";
            StringBuilder b = new StringBuilder();
            b.AppendLine("Smart updates: " + (!s.Enabled ? "off" : s.Mode == SmartMode.ReportOnly ? "report only" : "on") + ", ring " + s.Ring + ", restart " + schedule.ToString().ToLowerInvariant() + ", last run " + s.WrittenAt.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(s.Summary)) b.AppendLine(s.Summary);
            b.AppendLine("Installed " + s.Installed + ", waiting " + s.Waiting + ", held " + s.Held + ".");
            if (s.NextWindowStart.HasValue) b.AppendLine("Next restart window: " + s.NextWindowStart.Value.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture));
            if (s.RestartDeadline.HasValue) b.AppendLine("Restart needed by " + s.RestartDeadline.Value.ToString("ddd d MMM HH:mm", CultureInfo.InvariantCulture));
            if (!string.IsNullOrEmpty(s.ForceHeldBecause)) b.AppendLine("The forced restart waits: " + s.ForceHeldBecause);
            if (s.BlockedVendorRestarts > 0) b.AppendLine("Restarts by vendor installers that PatchVice stopped (30 days): " + s.BlockedVendorRestarts);
            if (s.CountdownStarted && s.CountdownEnds.HasValue) b.AppendLine("This PC restarts at " + s.CountdownEnds.Value.ToString("HH:mm", CultureInfo.InvariantCulture) + ".");
            foreach (HealthFinding h in s.Health) b.AppendLine("Health: " + h.Text);
            if (s.Conflicts != null) foreach (UpdateSourceConflict c in s.Conflicts) b.AppendLine("Other update tool: " + c.Text + " " + c.Fix);
            if (!string.IsNullOrEmpty(s.LastError)) b.AppendLine("Last error: " + s.LastError);
            return b.ToString().TrimEnd();
        }
    }
}
