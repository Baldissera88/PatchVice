namespace PatchVice
{
    using System;
    using System.IO;

    // Path functions with the rules of .NET Framework on Windows on every platform, so that a path with characters Windows
    // refuses (quotes, < > |, control characters) fails in the tests too, not only on a real PC.
    public static class WinPath
    {
        public static bool IsValid(string p)
        {
            if (p == null) return false;
            foreach (char c in p)
                if (c < 32 || c == '"' || c == '<' || c == '>' || c == '|') return false;
            return true;
        }

        public static void Check(string p)
        {
            if (p == null) throw new ArgumentNullException("path");
            if (!IsValid(p)) throw new ArgumentException("Illegal characters in path.");
        }

        public static string Combine(string a, string b) { Check(a); Check(b); return Path.Combine(a, b); }
        public static bool IsPathRooted(string p) { Check(p); return Path.IsPathRooted(p); }
        public static string GetFileName(string p) { Check(p); return Path.GetFileName(p); }
        public static string GetDirectoryName(string p) { Check(p); return Path.GetDirectoryName(p); }
        public static string GetFullPath(string p) { Check(p); return Path.GetFullPath(p); }
        public static string GetExtension(string p) { Check(p); return Path.GetExtension(p); }
        public static bool FileExists(string p) { return IsValid(p) && File.Exists(p); }
    }
}
