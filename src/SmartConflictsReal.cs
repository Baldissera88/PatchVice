namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using Microsoft.Win32;

    // The real readers of the conflict detector. Read only; every failure is an empty answer.
    public sealed class WindowsConflictRegistry : IConflictRegistry
    {
        static RegistryKey Open(RegistryView view, string path)
        {
            using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, view))
                return hklm.OpenSubKey(path, false);
        }

        static readonly RegistryView[] Views = { RegistryView.Registry64, RegistryView.Registry32 };

        public object Get(string path, string name)
        {
            if (Path.DirectorySeparatorChar != '\\') return null;
            foreach (RegistryView v in Views)
            {
                try
                {
                    using (RegistryKey k = Open(v, path))
                    {
                        if (k == null) continue;
                        object o = k.GetValue(name, null);
                        if (o != null) return o;
                    }
                }
                catch (Exception) { }
            }
            return null;
        }

        public List<string> ValueNames(string path)
        {
            List<string> l = new List<string>();
            if (Path.DirectorySeparatorChar != '\\') return l;
            foreach (RegistryView v in Views)
            {
                try
                {
                    using (RegistryKey k = Open(v, path))
                    {
                        if (k == null) continue;
                        foreach (string n in k.GetValueNames()) if (!l.Contains(n) && l.Count < 200) l.Add(n);
                    }
                }
                catch (Exception) { }
            }
            return l;
        }

        public bool KeyExists(string path)
        {
            if (Path.DirectorySeparatorChar != '\\') return false;
            foreach (RegistryView v in Views)
            {
                try
                {
                    using (RegistryKey k = Open(v, path)) if (k != null) return true;
                }
                catch (Exception) { }
            }
            return false;
        }
    }

    // The task names are the files under System32\Tasks, so no process is started.
    public sealed class WindowsConflictTasks : IConflictTasks
    {
        const int MaxNames = 5000;
        readonly string root;

        public WindowsConflictTasks() : this(null) { }

        public WindowsConflictTasks(string folder)
        {
            root = folder ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Tasks");
        }

        public List<string> Names()
        {
            List<string> l = new List<string>();
            try { if (Directory.Exists(root)) Walk(root, "", 0, l); }
            catch (Exception) { }
            return l;
        }

        static void Walk(string dir, string rel, int depth, List<string> l)
        {
            if (depth > 5 || l.Count >= MaxNames) return;
            try
            {
                foreach (string f in Directory.GetFiles(dir))
                {
                    if (l.Count >= MaxNames) return;
                    l.Add(rel + "\\" + Path.GetFileName(f));
                }
            }
            catch (Exception) { }
            try
            {
                foreach (string d in Directory.GetDirectories(dir))
                {
                    if (l.Count >= MaxNames) return;
                    // A link in the tasks folder is not followed.
                    try { if ((File.GetAttributes(d) & FileAttributes.ReparsePoint) != 0) continue; }
                    catch (Exception) { continue; }
                    Walk(d, rel + "\\" + Path.GetFileName(d), depth + 1, l);
                }
            }
            catch (Exception) { }
        }
    }

    public sealed class WindowsConflictApps : IConflictApps
    {
        public List<InstalledApp> Apps()
        {
            List<InstalledApp> l = new List<InstalledApp>();
            if (Path.DirectorySeparatorChar != '\\') return l;
            string[] keys = { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" };
            foreach (string path in keys)
            {
                try
                {
                    using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                    using (RegistryKey k = hklm.OpenSubKey(path, false))
                    {
                        if (k == null) continue;
                        foreach (string sub in k.GetSubKeyNames())
                        {
                            if (l.Count >= 3000) break;
                            try
                            {
                                using (RegistryKey a = k.OpenSubKey(sub, false))
                                {
                                    if (a == null) continue;
                                    string name = a.GetValue("DisplayName") as string;
                                    if (string.IsNullOrEmpty(name)) continue;
                                    InstalledApp app = new InstalledApp();
                                    app.Name = name;
                                    app.Version = a.GetValue("DisplayVersion") as string ?? "";
                                    app.Publisher = a.GetValue("Publisher") as string ?? "";
                                    app.Key = sub;
                                    l.Add(app);
                                }
                            }
                            catch (Exception) { }
                        }
                    }
                }
                catch (Exception) { }
            }
            return l;
        }
    }

    // What the agent calls once per cycle.
    public static class SmartConflictsReal
    {
        // The make of this PC, from the BIOS strings in the registry (no WMI needed).
        public static Vendor ThisVendor()
        {
            try
            {
                if (Path.DirectorySeparatorChar != '\\') return Vendor.Unknown;
                using (RegistryKey hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
                using (RegistryKey k = hklm.OpenSubKey(@"HARDWARE\DESCRIPTION\System\BIOS", false))
                {
                    if (k == null) return Vendor.Unknown;
                    return FromName((k.GetValue("SystemManufacturer") as string) ?? (k.GetValue("BIOSVendor") as string));
                }
            }
            catch (Exception) { return Vendor.Unknown; }
        }

        public static Vendor FromName(string m)
        {
            string s = (m ?? "").ToLowerInvariant();
            if (s.Contains("dell")) return Vendor.Dell;
            if (s.Contains("lenovo")) return Vendor.Lenovo;
            if (s.Contains("hewlett") || s.StartsWith("hp", StringComparison.Ordinal) || s.Contains("hp inc")) return Vendor.HP;
            return Vendor.Unknown;
        }

        // Empty when the policy WarnUpdateSourceConflicts is off. Never throws.
        public static List<UpdateSourceConflict> Read()
        {
            try
            {
                if (!SmartConflicts.WarningsOn(Policy.SmartValue)) return new List<UpdateSourceConflict>();
                return SmartConflicts.Detect(ThisVendor(), new WindowsConflictRegistry(), new WindowsConflictTasks(), new WindowsConflictApps());
            }
            catch (Exception) { return new List<UpdateSourceConflict>(); }
        }
    }
}
