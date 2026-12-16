namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using Microsoft.Win32;

    // The user's settings, in HKCU\Software\PatchVice. Nothing secret goes here.
    public static class Settings
    {
        const string KeyPath = @"Software\PatchVice";

        // Set in tests and for a screenshot run (--shot): nothing is written.
        public static bool ReadOnly;

        public static string Get(string name)
        {
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    if (k == null) return null;
                    object v = k.GetValue(name);
                    return v == null ? null : v.ToString();
                }
            }
            catch (Exception) { return null; }
        }

        public static string Get(string name, string fallback)
        {
            string v = Get(name);
            return v ?? fallback;
        }

        // A null value removes the setting.
        public static void Set(string name, string value)
        {
            if (ReadOnly) return;
            if (value == null) { Remove(name); return; }
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (k != null) k.SetValue(name, value, RegistryValueKind.String);
                }
            }
            catch (Exception) { }
        }

        // Removes a saved value, so its default applies again.
        public static void Remove(string name)
        {
            if (ReadOnly) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath, true))
                {
                    if (k != null) k.DeleteValue(name, false);
                }
            }
            catch (Exception) { }
        }

        public static bool GetBool(string name, bool fallback)
        {
            string v = Get(name);
            if (string.IsNullOrEmpty(v)) return fallback;
            return v == "1" || string.Equals(v, "true", StringComparison.OrdinalIgnoreCase);
        }

        public static void SetBool(string name, bool value)
        {
            Set(name, value ? "1" : "0");
        }

        public static int GetInt(string name, int fallback, int min, int max)
        {
            int v;
            if (!int.TryParse(Get(name), out v)) return fallback;
            return Math.Max(min, Math.Min(max, v));
        }

        public static List<string> GetList(string name)
        {
            List<string> list = new List<string>();
            try
            {
                using (RegistryKey k = Registry.CurrentUser.OpenSubKey(KeyPath))
                {
                    string[] v = k == null ? null : k.GetValue(name) as string[];
                    if (v != null)
                    {
                        foreach (string e in v)
                            if (!string.IsNullOrEmpty(e)) list.Add(e);
                    }
                }
            }
            catch (Exception) { }
            return list;
        }

        public static void SetList(string name, List<string> values)
        {
            if (ReadOnly) return;
            try
            {
                using (RegistryKey k = Registry.CurrentUser.CreateSubKey(KeyPath))
                {
                    if (k != null) k.SetValue(name, (values ?? new List<string>()).ToArray(), RegistryValueKind.MultiString);
                }
            }
            catch (Exception) { }
        }

        // Deletes every saved setting.
        public static void ResetAll()
        {
            if (ReadOnly) return;
            try { Registry.CurrentUser.DeleteSubKeyTree(KeyPath, false); }
            catch (Exception) { }
        }

        public static string Location
        {
            get { return @"HKEY_CURRENT_USER\" + KeyPath; }
        }
    }

    // Values an administrator sets in HKLM\SOFTWARE\Policies\PatchVice (policy/PatchVice.admx). Names are in PolicyNames. The typed properties are in Policy.cs.
    public static partial class Policy
    {
        // Gives the raw registry value of a policy name, or null. Tests replace it. The default reads the registry.
        public static Func<string, object> Source = ReadRegistry;

        // HKLM\SOFTWARE\Policies\PatchVice first, then HKCU\SOFTWARE\Policies\PatchVice (a policy set for the user). A machine
        // policy always wins over a user policy.
        static object ReadRegistry(string name)
        {
            object v = ReadFrom(Registry.LocalMachine, name);
            return v ?? ReadFrom(Registry.CurrentUser, name);
        }

        static object ReadFrom(RegistryKey hive, string name)
        {
            try
            {
                using (RegistryKey k = hive.OpenSubKey(PolicyNames.Key))
                {
                    return k == null ? null : k.GetValue(name);
                }
            }
            catch (Exception) { return null; }
        }

        static object Read(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            Func<string, object> src = Source;
            if (src == null) return null;
            try { return src(name); }
            catch (Exception) { return null; }
        }

        // True when the policy is a DWORD with the value 1.
        public static bool IsOn(string name)
        {
            object v = Read(name);
            if (v is int) return (int)v == 1;
            if (v is uint) return (uint)v == 1;
            if (v is long) return (long)v == 1;
            return false;
        }

        // The policy as text (REG_SZ), trimmed, or null when it is not set or empty.
        public static string Text(string name)
        {
            string s = Read(name) as string;
            if (s == null) return null;
            s = s.Trim();
            return s.Length == 0 ? null : s;
        }

        public static bool Has(string name)
        {
            return Read(name) != null;
        }
    }
}
