namespace PatchVice
{
    using System;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using Microsoft.Win32;

    public static class DeviceProbeRules
    {
        // "HKLM\SOFTWARE\Vendor" or "HKEY_LOCAL_MACHINE\..." -> hive and sub key. False for other text.
        public static bool ParseKey(string key, out RegistryHive hive, out string sub)
        {
            hive = RegistryHive.LocalMachine;
            sub = null;
            if (string.IsNullOrEmpty(key)) return false;
            string k = key.Trim().Replace('/', '\\').TrimStart('\\');
            int i = k.IndexOf('\\');
            string root = i < 0 ? k : k.Substring(0, i);
            sub = i < 0 ? "" : k.Substring(i + 1).TrimEnd('\\');
            switch (root.ToUpperInvariant())
            {
                case "HKLM": case "HKEY_LOCAL_MACHINE": hive = RegistryHive.LocalMachine; return true;
                case "HKCU": case "HKEY_CURRENT_USER": hive = RegistryHive.CurrentUser; return true;
                case "HKCR": case "HKEY_CLASSES_ROOT": hive = RegistryHive.ClassesRoot; return true;
                case "HKU": case "HKEY_USERS": hive = RegistryHive.Users; return true;
                default: return false;
            }
        }

        // A 32-bit process on 64-bit Windows would see a redirected System32; the 64-bit one is meant (Sysnative).
        public static string RedirectSystem32(string path, string windowsDirectory, bool is64BitOs, bool is64BitProcess)
        {
            if (string.IsNullOrEmpty(path) || string.IsNullOrEmpty(windowsDirectory) || !is64BitOs || is64BitProcess) return path;
            string sys = windowsDirectory.TrimEnd('\\') + "\\System32";
            if (path.Equals(sys, StringComparison.OrdinalIgnoreCase)) return windowsDirectory.TrimEnd('\\') + "\\Sysnative";
            if (path.StartsWith(sys + "\\", StringComparison.OrdinalIgnoreCase))
                return windowsDirectory.TrimEnd('\\') + "\\Sysnative" + path.Substring(sys.Length);
            return path;
        }

        public static string ValueText(object v)
        {
            if (v == null) return null;
            string[] multi = v as string[];
            if (multi != null) return string.Join(";", multi);
            byte[] bin = v as byte[];
            if (bin != null)
            {
                StringBuilder sb = new StringBuilder();
                foreach (byte b in bin) sb.Append(b.ToString("X2"));
                return sb.ToString();
            }
            return Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture);
        }
    }

    // The device questions of Lenovo detection rules, answered from the registry and the file system.
    public sealed class DeviceProbe : IDeviceProbe
    {
        static string Expand(string path)
        {
            string p = Environment.ExpandEnvironmentVariables(path ?? "");
            return DeviceProbeRules.RedirectSystem32(p, Environment.GetEnvironmentVariable("SystemRoot"), Environment.Is64BitOperatingSystem, Environment.Is64BitProcess);
        }

        public bool FileExists(string path)
        {
            try { return !string.IsNullOrEmpty(path) && File.Exists(Expand(path)); }
            catch (Exception) { return false; }
        }

        public string FileVersion(string path)
        {
            try
            {
                string p = Expand(path);
                if (!File.Exists(p)) return null;
                FileVersionInfo v = FileVersionInfo.GetVersionInfo(p);
                if (v.FileMajorPart == 0 && v.FileMinorPart == 0 && v.FileBuildPart == 0 && v.FilePrivatePart == 0) return string.IsNullOrEmpty(v.FileVersion) ? null : v.FileVersion;
                return v.FileMajorPart + "." + v.FileMinorPart + "." + v.FileBuildPart + "." + v.FilePrivatePart;
            }
            catch (Exception) { return null; }
        }

        public string RegistryValue(string key, string name, bool view64)
        {
            try
            {
                RegistryHive hive; string sub;
                if (!DeviceProbeRules.ParseKey(key, out hive, out sub)) return null;
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view64 ? RegistryView.Registry64 : RegistryView.Registry32))
                using (RegistryKey k = sub.Length == 0 ? root : root.OpenSubKey(sub))
                {
                    if (k == null) return null;
                    return DeviceProbeRules.ValueText(k.GetValue(name ?? "", null, RegistryValueOptions.DoNotExpandEnvironmentNames));
                }
            }
            catch (Exception) { return null; }
        }

        public bool RegistryKeyExists(string key, bool view64)
        {
            try
            {
                RegistryHive hive; string sub;
                if (!DeviceProbeRules.ParseKey(key, out hive, out sub)) return false;
                using (RegistryKey root = RegistryKey.OpenBaseKey(hive, view64 ? RegistryView.Registry64 : RegistryView.Registry32))
                {
                    if (sub.Length == 0) return true;
                    using (RegistryKey k = root.OpenSubKey(sub)) return k != null;
                }
            }
            catch (Exception) { return false; }
        }
    }
}
