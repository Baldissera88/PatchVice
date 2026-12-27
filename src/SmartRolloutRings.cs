namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.Text;

    // What a ring recommends: the waits from SmartSettings and a restart day that follows the ring.
    public sealed class SmartRingPlan
    {
        public Ring Ring;
        public int DriverDays, FirmwareDays, BiosDays, SoftwareDays;
        public bool CriticalSkipsWait;
        public RestartSchedule Schedule = RestartSchedule.Weekly;
        public int MonthlyWeek = 2;
        public DayOfWeek RestartDay;
        public string RestartWindowStart = "17:00";
        public int RestartEveryDays = 7;
        public int RestartDeadlineHours = 48;
        public int DeadlineGraceHours = SmartSettingsReader.DefaultGraceHours;
        public bool HealthCheck = true;
        public bool AllowBios = true;
        // Restart safety (1.2): the same for every ring. Pilot starts On; ReportOnly is a pilot of the pilot.
        public SmartMode Mode = SmartMode.On;
        public RestartEnforcement Enforcement = RestartEnforcement.Deadline;
        public bool ForceOutsideActiveHoursOnly = true;
        public int ForceAnyTimeAfterHours = 72;
        public int MinNoticesBeforeForce = 2;
        public int MinNoticeHoursBeforeForce = 24;
        public int ActiveInputMinutes = 2;
        public bool BlockVendorRestarts = true;
        public bool WarnUpdateSourceConflicts = true;
        public string Who;
    }

    // The ring files of Smart updates: a table (CSV), .reg files for GPO and Configuration Manager, and a short README that
    // says how to import the ADMX files in Intune and which group gets which ring.
    public static class SmartRings
    {
        public const string CsvName = "PatchVice-Smart-rings.csv";
        public const string ReadmeName = "README-Smart-rings.txt";

        public static readonly Ring[] All = { Ring.Pilot, Ring.Early, Ring.Broad };

        public static string RegName(Ring r) { return "PatchVice-Smart-" + r + ".reg"; }

        public static SmartRingPlan Plan(Ring r)
        {
            int[] d = r == Ring.Pilot ? SmartSettings.PilotDays : r == Ring.Early ? SmartSettings.EarlyDays : SmartSettings.BroadDays;
            SmartRingPlan p = new SmartRingPlan();
            p.Ring = r;
            p.DriverDays = d[0];
            p.FirmwareDays = d[1];
            p.BiosDays = d[2];
            p.SoftwareDays = d[3];
            // The same weekly window for every ring: the waits already put the rings in order.
            p.RestartDay = DayOfWeek.Wednesday;
            p.Who = r == Ring.Pilot ? "IT staff and a few volunteers (about 2 to 5 percent of the PCs, from every model)"
                : r == Ring.Early ? "A broader test group (about 10 to 20 percent, from every model)"
                : "Everyone else";
            return p;
        }

        internal static string Dword(int n) { return "dword:" + n.ToString("x8", CultureInfo.InvariantCulture); }

        // 1.6.3: also for the export of the settings (SmartExport). A text in .reg syntax.
        internal static string Text(string s) { return "\"" + s.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""; }

        // A REG_MULTI_SZ: UTF-16 bytes, each text ended by a zero and the list by one more, in lines as regedit writes them.
        internal static string MultiText(string name, string[] list)
        {
            List<byte> bytes = new List<byte>();
            foreach (string s in list) bytes.AddRange(Encoding.Unicode.GetBytes(s + "\0"));
            bytes.Add(0);
            bytes.Add(0);
            StringBuilder b = new StringBuilder("hex(7):");
            int column = name.Length + 3 + b.Length;
            for (int i = 0; i < bytes.Count; i++)
            {
                string one = bytes[i].ToString("x2", CultureInfo.InvariantCulture) + (i + 1 < bytes.Count ? "," : "");
                if (column + one.Length > 79) { b.Append("\\\r\n  "); column = 2; }
                b.Append(one);
                column += one.Length;
            }
            return b.ToString();
        }

        // A .reg file that sets values (name, value in .reg syntax) under the policy key of Smart updates.
        internal static string RegDocument(string[] comments, List<KeyValuePair<string, string>> values)
        {
            StringBuilder b = new StringBuilder();
            b.Append("Windows Registry Editor Version 5.00\r\n\r\n");
            foreach (string c in comments) b.Append("; " + c + "\r\n");
            b.Append("[HKEY_LOCAL_MACHINE\\" + SmartRollout.PolicyKey + "]\r\n");
            foreach (KeyValuePair<string, string> v in values) b.Append("\"" + v.Key + "\"=" + v.Value + "\r\n");
            return b.ToString();
        }

        // The registry values of a ring as name, text of the value in .reg syntax.
        public static List<KeyValuePair<string, string>> RegValues(Ring r)
        {
            SmartRingPlan p = Plan(r);
            List<KeyValuePair<string, string>> l = new List<KeyValuePair<string, string>>();
            l.Add(new KeyValuePair<string, string>("SmartUpdates", Dword(1)));
            l.Add(new KeyValuePair<string, string>("Ring", "\"" + r + "\""));
            l.Add(new KeyValuePair<string, string>("WaitDriverDays", Dword(p.DriverDays)));
            l.Add(new KeyValuePair<string, string>("WaitFirmwareDays", Dword(p.FirmwareDays)));
            l.Add(new KeyValuePair<string, string>("WaitBiosDays", Dword(p.BiosDays)));
            l.Add(new KeyValuePair<string, string>("WaitSoftwareDays", Dword(p.SoftwareDays)));
            l.Add(new KeyValuePair<string, string>("CriticalSkipsWait", Dword(p.CriticalSkipsWait ? 1 : 0)));
            l.Add(new KeyValuePair<string, string>("RestartSchedule", "\"" + p.Schedule + "\""));
            l.Add(new KeyValuePair<string, string>("MonthlyWeek", Dword(p.MonthlyWeek)));
            l.Add(new KeyValuePair<string, string>("RestartDay", "\"" + p.RestartDay + "\""));
            l.Add(new KeyValuePair<string, string>("RestartWindowStart", "\"" + p.RestartWindowStart + "\""));
            l.Add(new KeyValuePair<string, string>("RestartEveryDays", Dword(p.RestartEveryDays)));
            l.Add(new KeyValuePair<string, string>("RestartDeadlineHours", Dword(p.RestartDeadlineHours)));
            l.Add(new KeyValuePair<string, string>("DeadlineGraceHours", Dword(p.DeadlineGraceHours)));
            l.Add(new KeyValuePair<string, string>("HealthCheck", Dword(p.HealthCheck ? 1 : 0)));
            l.Add(new KeyValuePair<string, string>("AllowBios", Dword(p.AllowBios ? 1 : 0)));
            l.Add(new KeyValuePair<string, string>("SmartMode", "\"" + p.Mode + "\""));
            l.Add(new KeyValuePair<string, string>("RestartEnforcement", "\"" + p.Enforcement + "\""));
            l.Add(new KeyValuePair<string, string>("ForceOutsideActiveHoursOnly", Dword(p.ForceOutsideActiveHoursOnly ? 1 : 0)));
            l.Add(new KeyValuePair<string, string>("ForceAnyTimeAfterHours", Dword(p.ForceAnyTimeAfterHours)));
            l.Add(new KeyValuePair<string, string>("MinNoticesBeforeForce", Dword(p.MinNoticesBeforeForce)));
            l.Add(new KeyValuePair<string, string>("MinNoticeHoursBeforeForce", Dword(p.MinNoticeHoursBeforeForce)));
            l.Add(new KeyValuePair<string, string>("ActiveInputMinutes", Dword(p.ActiveInputMinutes)));
            l.Add(new KeyValuePair<string, string>("BlockVendorRestarts", Dword(p.BlockVendorRestarts ? 1 : 0)));
            l.Add(new KeyValuePair<string, string>("WarnUpdateSourceConflicts", Dword(p.WarnUpdateSourceConflicts ? 1 : 0)));
            return l;
        }

        // A .reg file with the policy values of one ring, for a Group Policy Preferences registry item, a Configuration Manager
        // script or a configuration item. Importing it on a PC sets the values at once.
        public static string RegFile(Ring r)
        {
            StringBuilder b = new StringBuilder(RegDocument(new string[] {
                "PatchVice Smart updates, ring " + r + ". " + Plan(r).Who + ".",
                "The same values as the policy settings under Smart updates (PatchVice.admx)." }, RegValues(r))); // 1.6.3
            b.Append("\r\n; Monthly instead of weekly (the 2nd Wednesday, the day after Patch Tuesday): replace these three values.\r\n");
            b.Append("; \"RestartSchedule\"=\"Monthly\"\r\n; \"MonthlyWeek\"=dword:00000002\r\n; \"RestartEveryDays\"=dword:0000001c\r\n");
            b.Append("\r\n; Report only (a pilot without risk): PatchVice checks and plans, installs nothing and never restarts the PC. Replace the value of SmartMode.\r\n");
            b.Append("; \"SmartMode\"=\"ReportOnly\"\r\n");
            b.Append("; Never restart by force, only remind (after the deadline the notice comes back every hour): replace the value of RestartEnforcement.\r\n");
            b.Append("; \"RestartEnforcement\"=\"Remind\"\r\n");
            return b.ToString();
        }

        static string Cell(string s, string sep)
        {
            return SafeIo.CsvCell(s, sep);
        }

        // The recommended settings per ring as a table: one row per setting, one column per ring.
        public static string Csv(string sep)
        {
            if (string.IsNullOrEmpty(sep)) sep = ",";
            StringBuilder b = new StringBuilder();
            string[] head = { "Setting", "Policy value", "Pilot", "Early", "Broad", "What it does" };
            for (int i = 0; i < head.Length; i++) { if (i > 0) b.Append(sep); b.Append(Cell(head[i], sep)); }
            b.Append("\r\n");
            SmartRingPlan[] p = { Plan(Ring.Pilot), Plan(Ring.Early), Plan(Ring.Broad) };
            Row(b, sep, "Smart updates", "SmartUpdates", "On", "On", "On", "Turns Smart updates on.");
            Row(b, sep, "Mode", "SmartMode", p[0].Mode + "", p[1].Mode + "", p[2].Mode + "", "Off, ReportOnly (check and plan, install nothing, never restart) or On.");
            Row(b, sep, "At the deadline", "RestartEnforcement", p[0].Enforcement + "", p[1].Enforcement + "", p[2].Enforcement + "", "Deadline restarts after a countdown. Remind never restarts by force.");
            Row(b, sep, "Force only outside active hours", "ForceOutsideActiveHoursOnly", Off(p[0].ForceOutsideActiveHoursOnly), Off(p[1].ForceOutsideActiveHoursOnly), Off(p[2].ForceOutsideActiveHoursOnly), "Uses the Windows Update active hours (8 to 17 when none are set).");
            Row(b, sep, "Force at any time after (hours)", "ForceAnyTimeAfterHours", p[0].ForceAnyTimeAfterHours + "", p[1].ForceAnyTimeAfterHours + "", p[2].ForceAnyTimeAfterHours + "", "Hours after the deadline. 0 means never inside active hours.");
            Row(b, sep, "Notices before a forced restart", "MinNoticesBeforeForce", p[0].MinNoticesBeforeForce + "", p[1].MinNoticesBeforeForce + "", p[2].MinNoticesBeforeForce + "", "0 to 10 notices that the user must have seen.");
            Row(b, sep, "Hours since the first notice", "MinNoticeHoursBeforeForce", p[0].MinNoticeHoursBeforeForce + "", p[1].MinNoticeHoursBeforeForce + "", p[2].MinNoticeHoursBeforeForce + "", "0 to 168 hours.");
            Row(b, sep, "No restart while typing (minutes)", "ActiveInputMinutes", p[0].ActiveInputMinutes + "", p[1].ActiveInputMinutes + "", p[2].ActiveInputMinutes + "", "The countdown waits while the user typed or moved the mouse in this time.");
            Row(b, sep, "Stop vendor installers from restarting", "BlockVendorRestarts", Off(p[0].BlockVendorRestarts), Off(p[1].BlockVendorRestarts), Off(p[2].BlockVendorRestarts), "Takes restart switches out and stops a restart that an installer starts.");
            Row(b, sep, "Warn about other update tools", "WarnUpdateSourceConflicts", Off(p[0].WarnUpdateSourceConflicts), Off(p[1].WarnUpdateSourceConflicts), Off(p[2].WarnUpdateSourceConflicts), "Windows Update drivers, Dell Command Update, Vantage and others.");
            Row(b, sep, "Ring", "Ring", "Pilot", "Early", "Broad", "Which waits PatchVice uses when you set no wait of your own.");
            Row(b, sep, "Days to wait for drivers", "WaitDriverDays", p[0].DriverDays + "", p[1].DriverDays + "", p[2].DriverDays + "", "Days after the vendor's release date.");
            Row(b, sep, "Days to wait for firmware", "WaitFirmwareDays", p[0].FirmwareDays + "", p[1].FirmwareDays + "", p[2].FirmwareDays + "", "Days after the vendor's release date.");
            Row(b, sep, "Days to wait for BIOS", "WaitBiosDays", p[0].BiosDays + "", p[1].BiosDays + "", p[2].BiosDays + "", "Days after the vendor's release date.");
            Row(b, sep, "Days to wait for vendor software", "WaitSoftwareDays", p[0].SoftwareDays + "", p[1].SoftwareDays + "", p[2].SoftwareDays + "", "Days after the vendor's release date.");
            Row(b, sep, "Critical updates skip the wait", "CriticalSkipsWait", Off(p[0].CriticalSkipsWait), Off(p[1].CriticalSkipsWait), Off(p[2].CriticalSkipsWait), "Turn on where you accept a critical update at once.");
            Row(b, sep, "Restart schedule", "RestartSchedule", p[0].Schedule + "", p[1].Schedule + "", p[2].Schedule + "", "Daily, Weekly or Monthly.");
            Row(b, sep, "Week of the month (Monthly only)", "MonthlyWeek", p[0].MonthlyWeek + "", p[1].MonthlyWeek + "", p[2].MonthlyWeek + "", "1 to 4, or 5 for the last. 2 with Wednesday is the day after Patch Tuesday.");
            Row(b, sep, "Restart day", "RestartDay", p[0].RestartDay + "", p[1].RestartDay + "", p[2].RestartDay + "", "The day of the restart window (Weekly and Monthly).");
            Row(b, sep, "Restart window starts", "RestartWindowStart", p[0].RestartWindowStart, p[1].RestartWindowStart, p[2].RestartWindowStart, "Local time.");
            Row(b, sep, "Days between restarts", "RestartEveryDays", p[0].RestartEveryDays + "", p[1].RestartEveryDays + "", p[2].RestartEveryDays + "", "One restart a week at most. Use 1 for Daily and 28 for Monthly.");
            Row(b, sep, "Hours until the restart is required", "RestartDeadlineHours", p[0].RestartDeadlineHours + "", p[1].RestartDeadlineHours + "", p[2].RestartDeadlineHours + "", "From the install.");
            Row(b, sep, "Grace hours after the deadline", "DeadlineGraceHours", p[0].DeadlineGraceHours + "", p[1].DeadlineGraceHours + "", p[2].DeadlineGraceHours + "", "Extra time when the user is in a call.");
            Row(b, sep, "Check the PC after the restart", "HealthCheck", Off(p[0].HealthCheck), Off(p[1].HealthCheck), Off(p[2].HealthCheck), "Holds an update that broke a device.");
            Row(b, sep, "Allow BIOS updates", "AllowBios", Off(p[0].AllowBios), Off(p[1].AllowBios), Off(p[2].AllowBios), "BIOS installs only in the restart window, never on battery.");
            Row(b, sep, "Who", "", p[0].Who, p[1].Who, p[2].Who, "");
            return b.ToString();
        }

        static string Off(bool on) { return on ? "On" : "Off"; }

        static void Row(StringBuilder b, string sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++) { if (i > 0) b.Append(sep); b.Append(Cell(cells[i], sep)); }
            b.Append("\r\n");
        }

        public static string Readme()
        {
            string t = @"PatchVice Smart updates: rings

What is in this folder
  PatchVice-Smart-Pilot.reg, -Early.reg, -Broad.reg   the policy values of one ring, as registry files
  PatchVice-Smart-rings.csv                            the same values as a table, one column per ring

The rings
  Pilot   waits 0 days. For IT staff and a few volunteers, from every model.
  Early   waits 3 days for drivers and software, 7 for firmware, 14 for BIOS. 
  Broad   waits 7 days for drivers and software, 14 for firmware, 30 for BIOS.
  All rings use the same restart window: every Wednesday from 17:00 local time (Schedule Weekly). A PC restarts
  for PatchVice once a week at most.
  Make the Pilot and Early groups from every model you own, so a bad update shows up there first.

Intune: set the ring with the policy settings
  1. Devices, Configuration, Import ADMX. Choose Import, upload PatchVice.admx and then PatchVice.adml
     (language English, United States). Wait until the status says Available.
     The files are in the policy folder that PatchVice saved.
  2. Devices, Configuration, Create, New policy. Platform Windows 10 and later, profile type Templates,
     template Imported Administrative templates.
  3. Name it PatchVice Smart updates, Pilot. Under Computer configuration, PatchVice, Smart updates, set
     Turn on Smart updates to Enabled, Ring to Pilot, and the other settings as in PatchVice-Smart-rings.csv.
     Settings that you leave Not configured use the defaults of the ring.
  4. Assign it to the Pilot device group. Repeat for Early and Broad with their groups.
     Use one group per ring, and a device in only one of them.
  5. Platform script: Devices, Scripts and remediations, Platform scripts, Add, Windows 10 and later. Upload
     Register-PatchViceSmartUpdates.ps1 and set Run this script using the logged on credentials to No,
     Enforce script signature check to No, Run script in 64 bit PowerShell host to Yes. Assign it to all rings.
     It creates the scheduled tasks of Smart updates (PatchVice.exe /register). The MSI of PatchVice 1.1 does it too.
  6. Status: Devices, Scripts and remediations, Remediations, Create. Name it exactly
     ""PatchVice Smart updates status"". Upload Report-PatchViceSmartStatus.ps1 as the detection script and
     no remediation script. Run it with the logged on credentials No, signature check No, 64 bit Yes. Schedule it daily.
     Intune then shows the PCs with a restart pending or a health problem as With issues.
  7. In PatchVice, Fleet, Smart updates: read the status of every PC.

Configuration Manager and Group Policy
  1. Group Policy: copy PatchVice.admx to the central store (PolicyDefinitions) and PatchVice.adml to its en-US folder.
     Computer Configuration, Administrative Templates, PatchVice, Smart updates.
     Without the ADMX files, a Group Policy Preferences registry item can import the .reg file of the ring.
  2. Configuration Manager: run the .reg file of the ring from a package or a script on the PCs of the ring
     (regedit /s PatchVice-Smart-Early.reg).
  3. Hardware inventory: add the text of PatchVice-Smart-configuration.mof to the end of configuration.mof on the
     site server, then import PatchVice-Smart-import.mof (Administration, Client Settings, Default Client Settings,
     Hardware Inventory, Set Classes, Import) and turn on the class PatchVice Smart updates.

Daily, weekly or monthly
  RestartSchedule sets how often the restart window comes: Daily, Weekly (the default) or Monthly.
  For a monthly window, set RestartSchedule to Monthly, MonthlyWeek to 2 (the second one), RestartDay to Wednesday and
  RestartEveryDays to 28. That is the second Wednesday of the month, the day after Patch Tuesday. In a .reg file:
    ; ""RestartSchedule""=""Monthly""
    ; ""MonthlyWeek""=dword:00000002
    ; ""RestartEveryDays""=dword:0000001c
  (Remove the semicolons to use it.) For a daily window, set RestartSchedule to Daily and RestartEveryDays to 1.

Move a PC to another ring
  Change its group in Intune or its collection in Configuration Manager. The next run of PatchVice uses the new ring.
  The policy always wins over the local setting on the Smart updates page.
";
            return SmartRollout.Crlf(t);
        }
    }
}
