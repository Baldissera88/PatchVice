namespace PatchVice
{
    using System;
    using System.Globalization;
    using System.IO;
    using System.Reflection;

    // Facts about this program that the non-window code needs too.
    public static class AppInfo
    {
        public const string Name = "PatchVice";
        public const string Developer = "Daniel L. Baldissera";
        // Same as Developer. Kept for the 0.0.2 pages until they are rewritten.
        public const string Author = Developer;
        public const string RepoSlug = "Baldissera88/PatchVice";
        public const string Repo = "https://github.com/" + RepoSlug;

        // The version from the assembly, for example "3.0.0".
        public static string Version
        {
            get
            {
                Assembly a = typeof(AppInfo).Assembly;
                object[] attrs = a.GetCustomAttributes(typeof(AssemblyInformationalVersionAttribute), false);
                if (attrs.Length > 0) return ((AssemblyInformationalVersionAttribute)attrs[0]).InformationalVersion;
                return a.GetName().Version.ToString();
            }
        }

        // Set when this process runs from a shadow copy (PatchVice-agent-*.exe, PatchVice-notify-*.exe, PatchVice-app-*.exe): the installed PatchVice.exe
        // that the copy was made from. Location then names the installed file, which is what the scheduled tasks and the page must use.
        public static string OriginOverride;

        // The full path of the program file, or of the installed file when this is a shadow copy.
        public static string Location
        {
            get { return string.IsNullOrEmpty(OriginOverride) ? RunningLocation : OriginOverride; }
        }

        // The full path of the file this process runs from (the shadow copy when it is one).
        public static string RunningLocation
        {
            get
            {
                try
                {
                    string p = typeof(AppInfo).Assembly.Location;
                    return string.IsNullOrEmpty(p) ? System.Windows.Forms.Application.ExecutablePath : p;
                }
                catch (Exception) { return System.Windows.Forms.Application.ExecutablePath; }
            }
        }

        // The day this build was made (the write time of the program file), as yyyy-MM-dd, or "" when it is not known.
        public static string BuildDate
        {
            get
            {
                try
                {
                    string path = typeof(AppInfo).Assembly.Location;
                    if (string.IsNullOrEmpty(path) || !File.Exists(path)) return "";
                    return File.GetLastWriteTimeUtc(path).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
                }
                catch (Exception) { return ""; }
            }
        }
    }
}
