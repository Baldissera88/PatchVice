namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Win32;

    // The policy of BIOS settings: HKLM\SOFTWARE\Policies\PatchVice\BiosSettings
    //   one value per normalized name (SecureBoot, Virtualization, ...): "On", "Off" or a vendor value; empty or missing = not configured
    //   BiosSettingsEnforce  DWORD  0 report only (default), 1 write at the next restart PatchVice makes
    //   BiosPasswordFile     string path of a text file (first line = BIOS password) that only administrators can read
    // Only the machine hive counts: a BIOS change is never taken from a policy of a user. Tests set Policy.BiosSource.
    public static partial class Policy
    {
        public const string BiosSubKey = "BiosSettings";
        public const string BiosEnforceName = "BiosSettingsEnforce";
        public const string BiosPasswordFileName = "BiosPasswordFile";

        public static Func<string, object> BiosSource = ReadBiosRegistry;

        static object ReadBiosRegistry(string name)
        {
            try
            {
                using (RegistryKey k = Registry.LocalMachine.OpenSubKey(PolicyNames.Key + "\\" + BiosSubKey))
                {
                    return k == null ? null : k.GetValue(name);
                }
            }
            catch (Exception) { return null; }
        }

        static object BiosValue(string name)
        {
            Func<string, object> src = BiosSource;
            if (src == null) return null;
            try { return src(name); }
            catch (Exception) { return null; }
        }

        // 1 enforce, anything else report only.
        public static bool BiosSettingsEnforce
        {
            get
            {
                object v = BiosValue(BiosEnforceName);
                if (v == null) return false;
                try { return Convert.ToInt64(v) == 1; }
                catch (Exception) { return false; }
            }
        }

        // The path of the password file, or null.
        public static string BiosPasswordFile
        {
            get
            {
                string s = BiosValue(BiosPasswordFileName) as string;
                if (string.IsNullOrWhiteSpace(s)) return null;
                s = Environment.ExpandEnvironmentVariables(s.Trim().Trim('"'));
                return s.Length > 260 ? null : s;
            }
        }

        // "On", "Off", the vendor value as written, or null for not configured. Also takes a DWORD 1 (On) and 0 (Off).
        public static string ParseBiosValue(object raw)
        {
            if (raw == null) return null;
            string s;
            if (raw is int || raw is long || raw is uint)
            {
                long n = Convert.ToInt64(raw);
                return n == 1 ? "On" : n == 0 ? "Off" : null;
            }
            s = raw as string;
            if (s == null) return null;
            s = s.Trim();
            if (s.Length == 0 || s.Length > 64) return null;
            switch (s.ToLowerInvariant())
            {
                case "on": case "enable": case "enabled": case "true": case "yes": case "1": return "On";
                case "off": case "disable": case "disabled": case "false": case "no": case "0": return "Off";
            }
            return s;
        }

        // The wanted value of one normalized setting, or null.
        public static string BiosWanted(string normalizedName)
        {
            return ParseBiosValue(BiosValue(normalizedName));
        }

        // Every configured setting: normalized name to value.
        public static Dictionary<string, string> BiosWantedAll()
        {
            Dictionary<string, string> d = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (string n in BiosNames.All)
            {
                string v = BiosWanted(n);
                if (v != null) d[n] = v;
            }
            return d;
        }
    }
}
