namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Security.AccessControl;
    using System.Security.Principal;
    using System.Text;
    using System.Text.RegularExpressions;

    // The reports kept on the PC: %ProgramData%\PatchVice\Smart\Reports\report-YYYY-MM-DD.json, the last one of each day, 30 days.
    // SYSTEM and Administrators write them, users may read them (like status.json).
    public static class ReportHistory
    {
        public const string FolderName = "Reports";
        public const int KeepDays = 30;
        static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        static readonly Regex FileRule = new Regex("^report-([0-9]{4}-[0-9]{2}-[0-9]{2})\\.json$", RegexOptions.CultureInvariant);

        public static string FolderFor(string smartRoot) { return Path.Combine(smartRoot, FolderName); }
        public static string Folder { get { return FolderFor(SmartPaths.Root); } }

        public static string FileFor(string folder, DateTime day) { return Path.Combine(folder, "report-" + day.ToString("yyyy-MM-dd", Inv) + ".json"); }

        public static void Save(string folder, string json, DateTime now)
        {
            Secure(folder);
            string file = FileFor(folder, now);
            SafeIo.WriteAtomic(file, json, new UTF8Encoding(false));
            SmartPaths.MakeStatusReadable(file);
            Prune(folder, now);
        }

        // Today and the 29 days before stay. Only files with the name of a report are touched.
        public static void Prune(string folder, DateTime now)
        {
            DateTime first = now.Date.AddDays(1 - KeepDays);
            foreach (string f in Directory.GetFiles(folder, "report-*.json"))
            {
                DateTime day;
                if (!Day(f, out day) || day >= first) continue;
                try { File.Delete(f); } catch (Exception) { }
            }
        }

        static bool Day(string file, out DateTime day)
        {
            day = DateTime.MinValue;
            Match m = FileRule.Match(Path.GetFileName(file));
            return m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyy-MM-dd", Inv, DateTimeStyles.None, out day);
        }

        // The newest report that can be read, or null.
        public static FleetReport Latest(string folder)
        {
            try
            {
                if (!Directory.Exists(folder)) return null;
                List<string> files = new List<string>(Directory.GetFiles(folder, "report-*.json"));
                files.Sort(StringComparer.OrdinalIgnoreCase);
                for (int i = files.Count - 1; i >= 0; i--)
                {
                    DateTime day;
                    if (!Day(files[i], out day) || new FileInfo(files[i]).Length > FleetReport.MaxBytes) continue;
                    string error;
                    FleetReport r = FleetReport.Parse(Encoding.UTF8.GetString(File.ReadAllBytes(files[i])), out error);
                    if (r != null) return r;
                }
            }
            catch (Exception) { }
            return null;
        }

        // A run that did not scan (off, or the scan failed) does not know the model: it is taken from the last report.
        public static void FillIdentity(FleetReport r, string folder)
        {
            if (r.Model != null) return;
            FleetReport last = Latest(folder);
            if (last == null || last.Device != r.Device) return;
            r.Vendor = r.Vendor ?? last.Vendor;
            r.Model = last.Model;
            r.Bios = r.Bios ?? last.Bios;
            r.Os = r.Os ?? last.Os;
        }

        // Makes the folder. As an administrator on Windows: a link or a folder that a user made is removed, and users may only read.
        static void Secure(string folder)
        {
            bool windowsAdmin = Path.DirectorySeparatorChar == '\\' && ProgramDataAcl.IsAdmin();
            if (windowsAdmin && Directory.Exists(folder))
            {
                if ((File.GetAttributes(folder) & FileAttributes.ReparsePoint) != 0) Directory.Delete(folder, false);
                else
                {
                    string me = null;
                    using (WindowsIdentity id = WindowsIdentity.GetCurrent()) me = id.User == null ? null : id.User.Value;
                    if (!ProgramDataAcl.IsTrustedOwner(SmartPaths.OwnerOf(folder), me)) Directory.Delete(folder, true);
                }
            }
            Directory.CreateDirectory(folder);
            if (!windowsAdmin) return;
            DirectorySecurity ds = new DirectorySecurity();
            ds.SetAccessRuleProtection(true, false);
            InheritanceFlags inh = InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit;
            ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
            ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null), FileSystemRights.FullControl, inh, PropagationFlags.None, AccessControlType.Allow));
            ds.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(WellKnownSidType.BuiltinUsersSid, null), FileSystemRights.ReadAndExecute, inh, PropagationFlags.None, AccessControlType.Allow));
            Directory.SetAccessControl(folder, ds);
        }
    }

    // "Export the plan" of the Smart updates page: every update of the plan, whether it waits and why.
    public static class PlanCsv
    {
        public static string Make(SmartStatus status, string sep)
        {
            StringBuilder b = new StringBuilder();
            Row(b, sep, "State", "Why", "Title", "Kind", "Severity", "Installed version", "New version", "What it says", "Not before", "Restart", "Id");
            if (status == null || status.Items == null) return b.ToString();
            foreach (PlannedUpdate p in status.Items)
            {
                if (p == null || p.Finding == null || p.Finding.Update == null) continue;
                CatalogUpdate u = p.Finding.Update;
                bool waits = p.Action == SmartAction.Wait;
                Row(b, sep, waits ? "Waits" : "Installs now", waits ? SmartPageText.ReasonLabel(p.Reason) : "", u.Title, Vendors.KindName(u.Kind), PcText.SeverityText(u.Severity),
                    p.Finding.InstalledVersion, u.Version, p.Text, p.NotBefore.HasValue ? p.NotBefore.Value.ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) : "",
                    p.NeedsRestart ? "Yes" : "No", u.Id);
            }
            return b.ToString();
        }

        static void Row(StringBuilder b, string sep, params string[] cells)
        {
            for (int i = 0; i < cells.Length; i++)
            {
                if (i > 0) b.Append(sep);
                b.Append(SafeIo.CsvCell(cells[i], sep));
            }
            b.Append("\r\n");
        }
    }
}
