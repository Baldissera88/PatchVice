namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Reflection;

    // The policy files (ADMX and ADML). The MSI does not install them, so they are also inside PatchVice.exe, and this saves
    // them for Intune (Import ADMX) and for the central store of Group Policy.
    public static class SmartPolicyFiles
    {
        public const string AdmxName = "PatchVice.admx";
        public const string AdmlName = "PatchVice.adml";

        // The file next to the program (policy\PatchVice.admx), else the copy inside the exe.
        public static byte[] Admx() { return Load(AdmxName, AdmxName); }
        public static byte[] Adml() { return Load(Path.Combine("en-US", AdmlName), AdmlName); }

        static byte[] Load(string relative, string resource)
        {
            try
            {
                string p = Path.Combine(Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "policy"), relative);
                FileInfo fi = new FileInfo(p);
                if (fi.Exists && fi.Length > 0 && fi.Length < 1024 * 1024) return File.ReadAllBytes(p);
            }
            catch (Exception) { }
            using (Stream s = typeof(SmartPolicyFiles).Assembly.GetManifestResourceStream(resource))
            {
                if (s == null) throw new FileNotFoundException("The policy file " + resource + " is not part of this build.");
                using (MemoryStream m = new MemoryStream())
                {
                    byte[] buf = new byte[8192];
                    int n;
                    while ((n = s.Read(buf, 0, buf.Length)) > 0) m.Write(buf, 0, n);
                    return m.ToArray();
                }
            }
        }

        // folder\PatchVice.admx and folder\en-US\PatchVice.adml
        public static List<string> Write(string folder)
        {
            if (string.IsNullOrEmpty(folder)) throw new ArgumentException("Give a folder.");
            string lang = Path.Combine(folder, "en-US");
            Directory.CreateDirectory(lang);
            string a = Path.Combine(folder, AdmxName);
            string l = Path.Combine(lang, AdmlName);
            File.WriteAllBytes(a, Admx());
            File.WriteAllBytes(l, Adml());
            List<string> r = new List<string>();
            r.Add(a);
            r.Add(l);
            return r;
        }
    }
}
