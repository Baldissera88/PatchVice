namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.IO;
    using System.Threading;

    public static class CabinetRules
    {
        // expand.exe of this PC. A 32-bit process on 64-bit Windows uses Sysnative, as the file system would else redirect.
        public static string ExpandPath(string windowsDirectory, bool is64BitOs, bool is64BitProcess)
        {
            string win = string.IsNullOrEmpty(windowsDirectory) ? @"C:\Windows" : windowsDirectory.TrimEnd('\\');
            string folder = (is64BitOs && !is64BitProcess) ? "Sysnative" : "System32";
            return win + "\\" + folder + "\\expand.exe";
        }

        public static string Arguments(string cab, string dir)
        {
            return "\"" + cab + "\" -F:* \"" + dir.TrimEnd('\\') + "\"";
        }

        // True when the file is inside the folder (after the full path is worked out), so a name with ".." cannot escape.
        public static bool IsInside(string dir, string file)
        {
            string d = Path.GetFullPath(dir).TrimEnd(Path.DirectorySeparatorChar, '/') + Path.DirectorySeparatorChar;
            string f = Path.GetFullPath(file);
            return f.StartsWith(d, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Unpacks a .cab with expand.exe (part of Windows, no library needed).
    public static class Cabinet
    {
        public static IProcessRunner Runner = new PatchProcess();
        public static string ExpandOverride;

        public static List<string> Extract(byte[] cab, string dir, int timeoutMs, CancellationToken cancel)
        {
            if (cab == null || cab.Length < 8) throw new IOException("The catalog file is empty or too small to be a cabinet.");
            Directory.CreateDirectory(dir);
            string tmp = Path.Combine(dir, "_source-" + Guid.NewGuid().ToString("N") + ".cab");
            try
            {
                File.WriteAllBytes(tmp, cab);
                List<string> files = Extract(tmp, dir, timeoutMs, cancel);
                files.RemoveAll(delegate (string f) { return string.Equals(f, tmp, StringComparison.OrdinalIgnoreCase); });
                return files;
            }
            finally
            {
                try { File.Delete(tmp); } catch (Exception) { }
            }
        }

        // Extracts every file of the cab into dir. Returns the full paths of the extracted files.
        public static List<string> Extract(string cabFile, string dir, int timeoutMs, CancellationToken cancel)
        {
            if (!File.Exists(cabFile)) throw new FileNotFoundException("The cabinet file was not found.", cabFile);
            Directory.CreateDirectory(dir);
            string win = Environment.GetEnvironmentVariable("SystemRoot");
            string expand = ExpandOverride ?? CabinetRules.ExpandPath(win, Environment.Is64BitOperatingSystem, Environment.Is64BitProcess);
            ProcessResult r = Runner.Run(expand, CabinetRules.Arguments(Path.GetFullPath(cabFile), Path.GetFullPath(dir)), dir, timeoutMs <= 0 ? 120000 : timeoutMs, cancel, null);
            if (r.Cancelled) throw new OperationCanceledException();
            if (!r.Started) throw new IOException("The cabinet tool could not start: " + r.Error);
            if (r.TimedOut) throw new IOException("Unpacking the catalog took too long and was stopped.");
            if (r.ExitCode != 0) throw new IOException("Unpacking the catalog failed (exit code " + r.ExitCode + "). " + Trim(r.Output));
            List<string> files = new List<string>();
            foreach (string f in Directory.GetFiles(dir, "*", SearchOption.AllDirectories))
            {
                if (!CabinetRules.IsInside(dir, f))
                {
                    try { File.Delete(f); } catch (Exception) { }
                    throw new IOException("The catalog holds a file outside its folder and was refused.");
                }
                files.Add(f);
            }
            return files;
        }

        static string Trim(string s)
        {
            s = (s ?? "").Trim();
            return s.Length > 300 ? s.Substring(0, 300) : s;
        }
    }
}
