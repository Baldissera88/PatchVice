namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Globalization;
    using System.IO;
    using System.Text;
    using System.Text.RegularExpressions;

    // The Windows driver store, behind an interface so the rollback logic can be tested with fakes.
    public interface IDriverStore
    {
        // The driver the device uses now (null when the device is not here or has no driver).
        RollbackRecord CurrentDriverOf(string deviceInstanceId);
        // The driver store folder of an installed INF (oemNN.inf), or null.
        string StoreFolderOf(string oemInf);
        // True when the package of the record is still in the store: same store folder, same original INF, same version.
        // The oemNN number alone proves nothing (numbers get reused).
        bool Exists(RollbackRecord record);
        // The full path of the original INF inside the store folder, or null when the package is gone.
        string ResolveInfPath(RollbackRecord record);
        // Copies the package to folder (pnputil /export-driver). Returns the folder, or null with the reason in error.
        string Export(RollbackRecord record, string folder, long maxBytes, out string error);
    }

    // Pure rules over the store folder, INF text and version numbers.
    public static class DriverStoreRules
    {
        // The folder of the driver store: System32 for a 64-bit process, Sysnative for a 32-bit one on 64-bit Windows.
        public static string StoreRoot()
        {
            string win = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(win)) win = Environment.GetEnvironmentVariable("windir");
            if (string.IsNullOrEmpty(win)) return null;
            string sys = (Environment.Is64BitOperatingSystem && !Environment.Is64BitProcess) ? "Sysnative" : "System32";
            return win.TrimEnd('\\') + "\\" + sys + "\\DriverStore\\FileRepository";
        }

        static string Norm(string p)
        {
            if (string.IsNullOrEmpty(p)) return null;
            try { return Path.GetFullPath(p).TrimEnd('\\', '/'); }
            catch (Exception) { return null; }
        }

        // True when path is inside root (not root itself). Dot dot parts are resolved first.
        public static bool IsUnder(string path, string root)
        {
            string p = Norm(path), r = Norm(root);
            if (p == null || r == null) return false;
            char sep = Path.DirectorySeparatorChar;
            return p.Length > r.Length + 1 && p.StartsWith(r + sep, StringComparison.OrdinalIgnoreCase);
        }

        public static bool SameFolder(string a, string b)
        {
            string x = Norm(a), y = Norm(b);
            return x != null && y != null && string.Equals(x, y, StringComparison.OrdinalIgnoreCase);
        }

        // A bare INF file name: no folder part.
        public static bool IsBareInfName(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            if (name.IndexOfAny(new char[] { '\\', '/', ':', '*', '?', '"', '<', '>', '|' }) >= 0) return false;
            return name.EndsWith(".inf", StringComparison.OrdinalIgnoreCase) && name.Length <= 128;
        }

        public static bool IsOemName(string inf)
        {
            return IsBareInfName(inf) && Regex.IsMatch(inf, @"^oem\d+\.inf$", RegexOptions.IgnoreCase);
        }

        // "31.0.101.5186" to a 64-bit number (a<<48 | b<<32 | c<<16 | d). False when it is not four parts of 0..65535.
        public static bool PackVersion(string v, out ulong packed)
        {
            packed = 0;
            if (string.IsNullOrEmpty(v)) return false;
            string[] p = v.Trim().Split('.');
            if (p.Length != 4) return false;
            for (int i = 0; i < 4; i++)
            {
                ushort n;
                if (!ushort.TryParse(p[i], NumberStyles.None, CultureInfo.InvariantCulture, out n)) return false;
                packed = (packed << 16) | n;
            }
            return true;
        }

        // A driver node (version number and FILETIME from SetupAPI) is the one of the record when the version is the same and,
        // when the record has a date, the date too.
        public static bool NodeMatches(RollbackRecord r, ulong nodeVersion, long nodeFileTime)
        {
            if (r == null) return false;
            ulong want;
            if (!PackVersion(r.Version, out want) || want != nodeVersion) return false;
            if (r.Date.HasValue)
            {
                DateTime d;
                try { d = DateTime.FromFileTimeUtc(nodeFileTime).Date; }
                catch (Exception) { return false; }
                if (d != r.Date.Value.Date) return false;
            }
            return true;
        }

        static readonly Regex DriverVer = new Regex(@"^\s*DriverVer\s*=\s*(\d{1,2})/(\d{1,2})/(\d{4})\s*(?:,\s*([0-9.]+))?", RegexOptions.IgnoreCase | RegexOptions.Multiline);

        // The DriverVer line of an INF: date and version. False when there is none.
        public static bool ParseDriverVer(string infText, out DateTime? date, out string version)
        {
            date = null; version = null;
            if (infText == null) return false;
            Match m = DriverVer.Match(infText);
            if (!m.Success) return false;
            int mo, d, y;
            if (int.TryParse(m.Groups[1].Value, out mo) && int.TryParse(m.Groups[2].Value, out d) && int.TryParse(m.Groups[3].Value, out y))
            {
                try { date = new DateTime(y, mo, d); }
                catch (Exception) { date = null; }
            }
            if (m.Groups[4].Success) version = m.Groups[4].Value.Trim('.');
            return true;
        }

        // The first 256 KB of an INF as text (UTF-16 and UTF-8 marks are read), or null.
        public static string ReadInfText(string path)
        {
            try
            {
                byte[] b = new byte[256 * 1024];
                int got = 0;
                using (FileStream s = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                    while (got < b.Length) { int n = s.Read(b, got, b.Length - got); if (n <= 0) break; got += n; }
                using (StreamReader sr = new StreamReader(new MemoryStream(b, 0, got), Encoding.Default, true))
                    return sr.ReadToEnd();
            }
            catch (Exception) { return null; }
        }

        // The package is in the store: the folder is under storeRoot, the original INF is in it, and its DriverVer is the recorded one.
        // Never decided by the oemNN number.
        public static bool PackagePresent(RollbackRecord r, string storeRoot)
        {
            return ResolveInf(r, storeRoot) != null;
        }

        public static string ResolveInf(RollbackRecord r, string storeRoot)
        {
            if (r == null || string.IsNullOrEmpty(r.StoreFolder) || !IsBareInfName(r.OriginalInf)) return null;
            if (!IsUnder(r.StoreFolder, storeRoot)) return null;
            string inf = Path.Combine(r.StoreFolder, r.OriginalInf);
            if (!File.Exists(inf)) return null;
            return InfMatches(inf, r) ? inf : null;
        }

        // The INF carries the version (and date) of the record. A record without a version cannot be checked and does not match.
        public static bool InfMatches(string infPath, RollbackRecord r)
        {
            if (r == null || string.IsNullOrEmpty(r.Version)) return false;
            DateTime? d; string v;
            if (!ParseDriverVer(ReadInfText(infPath), out d, out v)) return false;
            if (!string.Equals(v, r.Version, StringComparison.OrdinalIgnoreCase)) return false;
            if (r.Date.HasValue && d.HasValue && d.Value.Date != r.Date.Value.Date) return false;
            return true;
        }

        public static long FolderSize(string folder)
        {
            long total = 0;
            try
            {
                foreach (string f in Directory.GetFiles(folder, "*", SearchOption.AllDirectories))
                    try { total += new FileInfo(f).Length; } catch (Exception) { }
            }
            catch (Exception) { }
            return total;
        }

        // The same version of a driver: record against the one the device uses now.
        public static bool SameDriver(RollbackRecord a, RollbackRecord b)
        {
            if (a == null || b == null) return false;
            if (!string.Equals(a.Version ?? "", b.Version ?? "", StringComparison.OrdinalIgnoreCase)) return false;
            if (!string.IsNullOrEmpty(a.StoreFolder) && !string.IsNullOrEmpty(b.StoreFolder)) return SameFolder(a.StoreFolder, b.StoreFolder);
            return !string.IsNullOrEmpty(a.Version);
        }

        // A record as it is read from the history is used only when it is complete and its paths are where they must be.
        // Returns null when fine, else the reason.
        public static string ValidateRecord(RollbackRecord r, string storeRoot, string backupRoot)
        {
            if (r == null) return "There is no note about the earlier driver.";
            if (string.IsNullOrEmpty(r.DeviceInstanceId) || r.DeviceInstanceId.Length > 400 || HasControl(r.DeviceInstanceId)) return "The note about the earlier driver has no valid device.";
            if (string.IsNullOrEmpty(r.Version)) return "The note about the earlier driver has no version.";
            if (!string.IsNullOrEmpty(r.OriginalInf) && !IsBareInfName(r.OriginalInf)) return "The note about the earlier driver is not valid.";
            if (!string.IsNullOrEmpty(r.StoreFolder) && !IsUnder(r.StoreFolder, storeRoot)) return "The note about the earlier driver points outside the driver store.";
            if (!string.IsNullOrEmpty(r.BackupFolder) && !IsUnder(r.BackupFolder, backupRoot)) return "The note about the earlier driver points outside the backup folder.";
            return null;
        }

        static bool HasControl(string s)
        {
            foreach (char c in s) if (c < 0x20) return true;
            return false;
        }
    }

    // The backup folders under %ProgramData%\PatchVice\DriverBackup\<guid>. Administrators and SYSTEM only.
    public static class DriverBackupStore
    {
        public static string Root { get { return Path.Combine(ProgramDataAcl.Root, "DriverBackup"); } }

        public static string NewFolder(string root)
        {
            return Path.Combine(root, Guid.NewGuid().ToString("N"));
        }

        public static long MaxBytes(int megabytes)
        {
            if (megabytes < 1) megabytes = 1;
            return (long)megabytes * 1024L * 1024L;
        }

        // The first INF in a backup folder (the original name first), or null.
        public static string FindInf(string folder, string originalInf)
        {
            try
            {
                if (string.IsNullOrEmpty(folder) || !Directory.Exists(folder)) return null;
                if (DriverStoreRules.IsBareInfName(originalInf))
                {
                    string p = Path.Combine(folder, originalInf);
                    if (File.Exists(p)) return p;
                }
                string[] l = Directory.GetFiles(folder, "*.inf", SearchOption.TopDirectoryOnly);
                Array.Sort(l, StringComparer.OrdinalIgnoreCase);
                return l.Length > 0 ? l[0] : null;
            }
            catch (Exception) { return null; }
        }

        // Deletes the oldest backup folders until the total is at most capBytes. keep is never deleted. Returns what was removed.
        public static List<string> Prune(string root, long capBytes, string keep)
        {
            List<string> removed = new List<string>();
            try
            {
                if (!Directory.Exists(root)) return removed;
                List<DirectoryInfo> dirs = new List<DirectoryInfo>(new DirectoryInfo(root).GetDirectories());
                dirs.Sort(delegate (DirectoryInfo a, DirectoryInfo b) { return a.CreationTimeUtc.CompareTo(b.CreationTimeUtc); });
                Dictionary<string, long> size = new Dictionary<string, long>();
                long total = 0;
                foreach (DirectoryInfo d in dirs) { long s = DriverStoreRules.FolderSize(d.FullName); size[d.FullName] = s; total += s; }
                foreach (DirectoryInfo d in dirs)
                {
                    if (total <= capBytes) break;
                    if (keep != null && DriverStoreRules.SameFolder(d.FullName, keep)) continue;
                    try { d.Delete(true); total -= size[d.FullName]; removed.Add(d.FullName); }
                    catch (Exception) { }
                }
            }
            catch (Exception) { }
            return removed;
        }
    }
}
