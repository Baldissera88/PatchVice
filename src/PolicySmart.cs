namespace PatchVice
{
    using System;
    using Microsoft.Win32;

    // The policies of Smart updates live in the sub key HKLM\SOFTWARE\Policies\PatchVice\Smart (and the same under HKCU; the machine wins).
    // SmartSource gives the raw value of a name, or null; tests replace it. Used by SmartSettingsReader.
    public static partial class Policy
    {
        public const string SmartSubKey = "Smart";

        public static Func<string, object> SmartSource = ReadSmartRegistry;

        static object ReadSmartRegistry(string name)
        {
            object v = ReadSmartFrom(Registry.LocalMachine, name);
            return v ?? ReadSmartFrom(Registry.CurrentUser, name);
        }

        static object ReadSmartFrom(RegistryKey hive, string name)
        {
            try
            {
                using (RegistryKey k = hive.OpenSubKey(PolicyNames.Key + "\\" + SmartSubKey))
                {
                    return k == null ? null : k.GetValue(name);
                }
            }
            catch (Exception) { return null; }
        }

        // The raw value of a Smart policy, or null when it is not set.
        public static object SmartValue(string name)
        {
            Func<string, object> src = SmartSource;
            if (src == null || string.IsNullOrEmpty(name)) return null;
            try { return src(name); }
            catch (Exception) { return null; }
        }
    }
}
