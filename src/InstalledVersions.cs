namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Management;
    using System.Text;
    using System.Text.RegularExpressions;
    using Microsoft.Win32;

    // Reads what is installed right now for the target of an update: the driver of the matched device (by device id),
    // the BIOS, or the app. Null: cannot be read.
    public interface IInstalledVersionReader
    {
        string Read(UpdateFinding f);
    }

    // The rule that PatchVice only ever installs a strictly higher version, checked again right before an install runs.
    public static class NeverOlder
    {
        // The version the update brings, in a form that can be compared with what is installed.
        public static string Offered(CatalogUpdate u)
        {
            if (u == null) return null;
            string v = string.IsNullOrEmpty(u.CompareVersion) ? u.Version : u.CompareVersion;
            if (u.Kind == UpdateKind.Bios && !string.IsNullOrEmpty(v)) v = Versions.BiosComparable(v);
            return v;
        }

        // Null: go on. Otherwise the reason for a Skipped result. note: what to write in the log either way.
        public static string Check(UpdateFinding f, string installedNow, out string note)
        {
            note = null;
            string offered = Offered(f.Update);
            if (string.IsNullOrEmpty(installedNow))
            {
                bool proven = false;
                if (!string.IsNullOrEmpty(f.InstalledVersion) && f.State == UpdateState.Available)
                {
                    int? c0 = Versions.TryCompare(offered, f.InstalledVersion);
                    proven = c0.HasValue && c0.Value > 0;
                }
                if (proven) { note = "The installed version could not be read again; the check at scan time showed " + f.InstalledVersion + " is older than " + offered + "."; return null; }
                if (string.IsNullOrEmpty(f.InstalledVersion)) { note = "Nothing installed was found for this update, so there is nothing to be older than."; return null; }
                return "The installed version (" + f.InstalledVersion + ") could not be read again and the scan did not prove it older; PatchVice never installs an older version.";
            }
            int? c = Versions.TryCompare(offered, installedNow);
            if (!c.HasValue)
                return "PatchVice cannot compare the installed " + installedNow + " with " + offered + ", so it does not install it (it never installs an older version).";
            if (c.Value <= 0)
                return "A newer or the same version is already installed (" + installedNow + "); PatchVice never installs an older version.";
            note = "Version check: installed " + installedNow + ", this is " + offered + ".";
            return null;
        }
    }

    // One row of Win32_PnPSignedDriver, as far as the lookup needs it.
    public sealed class DriverRow
    {
        public string DeviceId;
        public List<string> HardwareIds = new List<string>();
        public string Version;
    }

    public static class DriverLookup
    {
        // The driver version of the device: the row with that device instance id, else the highest version among the rows
        // that have the matched hardware id (the device may have another instance id after a driver install). Null: none.
        public static string Pick(List<DriverRow> rows, string deviceId, string hardwareId)
        {
            if (rows == null) return null;
            if (!string.IsNullOrEmpty(deviceId))
                foreach (DriverRow r in rows)
                    if (string.Equals(r.DeviceId, deviceId, StringComparison.OrdinalIgnoreCase) && !string.IsNullOrEmpty(r.Version)) return r.Version;
            if (string.IsNullOrEmpty(hardwareId)) return null;
            string best = null;
            foreach (DriverRow r in rows)
            {
                if (string.IsNullOrEmpty(r.Version)) continue;
                bool has = false;
                foreach (string h in r.HardwareIds) if (string.Equals(h, hardwareId, StringComparison.OrdinalIgnoreCase)) has = true;
                if (!has) continue;
                if (best == null) { best = r.Version; continue; }
                int? c = Versions.TryCompare(r.Version, best);
                if (c.HasValue && c.Value > 0) best = r.Version;
            }
            return best;
        }
    }

    public sealed class WindowsInstalledVersions : IInstalledVersionReader
    {
        public string Read(UpdateFinding f)
        {
            try
            {
                CatalogUpdate u = f.Update;
                if (u.Kind == UpdateKind.Bios) return ReadBios();
                if (u.Kind == UpdateKind.Software) return ReadApp(u.Title, f.InstalledVersion);
                string devId = f.MatchedDriver != null ? f.MatchedDriver.DeviceId : null;
                if (!string.IsNullOrEmpty(devId) || !string.IsNullOrEmpty(f.MatchedHardwareId)) return ReadDriver(devId, f.MatchedHardwareId);
            }
            catch (Exception ex)
            {
                if (ex is OutOfMemoryException) throw;
            }
            return null;
        }

        static string ReadBios()
        {
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\cimv2", "SELECT SMBIOSBIOSVersion FROM Win32_BIOS"))
                foreach (ManagementBaseObject o in s.Get())
                {
                    object v = o["SMBIOSBIOSVersion"];
                    if (v != null) return Versions.BiosComparable(v.ToString());
                }
            return null;
        }

        // By the device instance id; when Windows gave the device another id after the install (a driver that makes the device
        // again), by the hardware id that was matched.
        static string ReadDriver(string deviceId, string hardwareId)
        {
            if (!string.IsNullOrEmpty(deviceId))
            {
                string q = "SELECT DriverVersion FROM Win32_PnPSignedDriver WHERE DeviceID='" + Wql(deviceId) + "'";
                using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\cimv2", q))
                    foreach (ManagementBaseObject o in s.Get())
                    {
                        object v = o["DriverVersion"];
                        if (v != null && v.ToString().Trim().Length > 0) return v.ToString().Trim();
                    }
            }
            if (string.IsNullOrEmpty(hardwareId)) return null;
            List<DriverRow> rows = new List<DriverRow>();
            string q2 = "SELECT DeviceID, DriverVersion, HardWareID FROM Win32_PnPSignedDriver WHERE HardWareID='" + Wql(hardwareId) + "'";
            using (ManagementObjectSearcher s = new ManagementObjectSearcher(@"root\cimv2", q2))
                foreach (ManagementBaseObject o in s.Get())
                {
                    DriverRow r = new DriverRow();
                    r.DeviceId = o["DeviceID"] as string;
                    object v = o["DriverVersion"];
                    r.Version = v == null ? null : v.ToString().Trim();
                    string h = o["HardWareID"] as string;
                    if (!string.IsNullOrEmpty(h)) r.HardwareIds.Add(h);
                    rows.Add(r);
                }
            return DriverLookup.Pick(rows, deviceId, hardwareId);
        }

        static string Wql(string text)
        {
            return text.Replace("\\", "\\\\").Replace("'", "\\'");
        }

        static string Key(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string s = Regex.Replace(name.ToLowerInvariant(), @"\bv?[0-9]+(?:\.[0-9]+)+\b", " ");
            StringBuilder b = new StringBuilder();
            foreach (char ch in s) b.Append(char.IsLetterOrDigit(ch) ? ch : ' ');
            return Regex.Replace(b.ToString(), @"\s+", " ").Trim();
        }

        static string ReadApp(string title, string evaluated)
        {
            string want = Key(title);
            if (want.Length == 0) return null;
            string best = null;
            string[] paths = { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
            foreach (string path in paths)
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey root = hklm.OpenSubKey(path))
                {
                    if (root == null) continue;
                    foreach (string n in root.GetSubKeyNames())
                        using (RegistryKey k = root.OpenSubKey(n))
                        {
                            if (k == null) continue;
                            object dn = k.GetValue("DisplayName"), dv = k.GetValue("DisplayVersion");
                            if (dn == null || dv == null) continue;
                            string have = Key(dn.ToString());
                            if (have.Length == 0 || !(have == want || have.StartsWith(want + " ", StringComparison.Ordinal))) continue;
                            string v = dv.ToString().Trim();
                            if (v.Length == 0) continue;
                            int? c = best == null ? (int?)1 : Versions.TryCompare(v, best);
                            if (c.HasValue && c.Value > 0) best = v;
                        }
                }
            return best;
        }
    }
}
