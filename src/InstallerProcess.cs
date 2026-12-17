namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.ComponentModel;
    using System.Diagnostics;
    using System.IO;
    using System.Text;
    using System.Threading;

    public sealed class ProcessResult
    {
        public bool Started;
        public int ExitCode;
        public bool TimedOut;
        public bool Cancelled;
        // Why it did not start.
        public string Error;
        public string Output;
    }

    // Runs one program. The installer and the cabinet reader use it; tests give a fake.
    public interface IProcessRunner
    {
        // commandLine: the program (quoted when it has spaces) and its arguments. outputLine is called per line, from any thread.
        ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine);
    }

    public static class PatchProcessRules
    {
        // "\"C:\x y\setup.exe\" /s /v\"/qn\"" -> exe and arguments. A name without a quote ends at the first space.
        public static void Split(string commandLine, out string exe, out string args)
        {
            exe = ""; args = "";
            string c = (commandLine ?? "").Trim();
            if (c.Length == 0) return;
            if (c[0] == '"')
            {
                int end = c.IndexOf('"', 1);
                if (end < 0) { exe = c.Substring(1); return; }
                exe = c.Substring(1, end - 1);
                args = c.Substring(end + 1).TrimStart();
                return;
            }
            int sp = c.IndexOf(' ');
            if (sp < 0) { exe = c; return; }
            exe = c.Substring(0, sp);
            args = c.Substring(sp + 1).TrimStart();
        }

        static readonly string[] SystemTools =
        {
            "pnputil", "manage-bde", "msiexec", "expand", "cmd", "wusa", "dism", "shutdown", "reg", "cscript", "wscript", "powershell", "pnputil.exe",
            "manage-bde.exe", "msiexec.exe", "expand.exe", "cmd.exe", "wusa.exe", "dism.exe", "shutdown.exe", "reg.exe", "cscript.exe", "wscript.exe",
            "powershell.exe", "rundll32", "rundll32.exe", "regsvr32", "regsvr32.exe", "sc", "sc.exe", "net", "net.exe",
            "schtasks", "schtasks.exe", "taskkill", "taskkill.exe", "xcopy", "xcopy.exe", "robocopy", "robocopy.exe"
        };

        // A bare name of a Windows tool becomes its full path, so no program of the same name in the working folder runs.
        // A 32-bit process on 64-bit Windows reaches the 64-bit tools through Sysnative. Other names stay as they are.
        public static string ResolveSystemTool(string exe, string windowsDirectory, bool is64BitOs, bool is64BitProcess)
        {
            if (string.IsNullOrEmpty(exe) || string.IsNullOrEmpty(windowsDirectory)) return exe;
            if (exe.IndexOf('\\') >= 0 || exe.IndexOf('/') >= 0) return exe;
            bool known = false;
            foreach (string s in SystemTools)
                if (string.Equals(s, exe, StringComparison.OrdinalIgnoreCase)) { known = true; break; }
            if (!known) return exe;
            string name = exe.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? exe : exe + ".exe";
            string folder = (is64BitOs && !is64BitProcess) ? "Sysnative" : "System32";
            if (string.Equals(name, "powershell.exe", StringComparison.OrdinalIgnoreCase))
                return windowsDirectory.TrimEnd('\\') + "\\" + folder + "\\WindowsPowerShell\\v1.0\\powershell.exe";
            return windowsDirectory.TrimEnd('\\') + "\\" + folder + "\\" + name;
        }

        public static string ResolveSystemTool(string exe)
        {
            string win = Environment.GetEnvironmentVariable("SystemRoot");
            if (string.IsNullOrEmpty(win)) win = Environment.GetEnvironmentVariable("windir");
            return ResolveSystemTool(exe, win, Environment.Is64BitOperatingSystem, Environment.Is64BitProcess);
        }
    }

    // The real runner: no window, output read line by line, the whole process tree stopped on timeout or cancel.
    public sealed class PatchProcess : IProcessRunner
    {
        const int MaxChars = 2 * 1024 * 1024;

        public ProcessResult Run(string fileName, string arguments, string workDir, int timeoutMs, CancellationToken cancel, Action<string> outputLine)
        {
            ProcessResult r = new ProcessResult();
            ProcessStartInfo psi = new ProcessStartInfo(fileName, arguments ?? "");
            psi.UseShellExecute = false;
            psi.CreateNoWindow = true;
            psi.RedirectStandardOutput = true;
            psi.RedirectStandardError = true;
            psi.RedirectStandardInput = true;
            if (!string.IsNullOrEmpty(workDir) && Directory.Exists(workDir)) psi.WorkingDirectory = workDir;
            Process p;
            try { p = Process.Start(psi); }
            catch (Win32Exception ex) { r.Error = ex.Message; return r; }
            catch (Exception ex) { r.Error = ex.Message; return r; }
            if (p == null) { r.Error = "The program did not start."; return r; }
            using (p)
            {
                r.Started = true;
                try { p.StandardInput.Close(); } catch (Exception) { }
                StringBuilder sb = new StringBuilder();
                DataReceivedEventHandler h = delegate (object s, DataReceivedEventArgs e)
                {
                    if (e.Data == null) return;
                    lock (sb) { if (sb.Length < MaxChars) sb.AppendLine(e.Data); }
                    if (outputLine != null) { try { outputLine(e.Data); } catch (Exception) { } }
                };
                p.OutputDataReceived += h;
                p.ErrorDataReceived += h;
                p.BeginOutputReadLine();
                p.BeginErrorReadLine();
                DateTime end = DateTime.UtcNow.AddMilliseconds(timeoutMs <= 0 ? int.MaxValue : timeoutMs);
                bool done = false;
                while (!done)
                {
                    if (p.WaitForExit(250)) { done = true; break; }
                    if (cancel.IsCancellationRequested) { r.Cancelled = true; break; }
                    if (DateTime.UtcNow > end) { r.TimedOut = true; break; }
                }
                if (!done)
                {
                    KillTree(p);
                    try { p.WaitForExit(5000); } catch (Exception) { }
                }
                else
                {
                    // Let the output readers finish.
                    try { p.WaitForExit(); } catch (Exception) { }
                }
                try { r.ExitCode = p.HasExited ? p.ExitCode : -1; } catch (Exception) { r.ExitCode = -1; }
                lock (sb) r.Output = sb.ToString();
            }
            return r;
        }

        static void KillTree(Process p)
        {
            try
            {
                if (Path.DirectorySeparatorChar == '\\')
                {
                    ProcessStartInfo k = new ProcessStartInfo(WinPath.Combine(Environment.SystemDirectory, "taskkill.exe"), "/PID " + p.Id + " /T /F");
                    k.UseShellExecute = false;
                    k.CreateNoWindow = true;
                    using (Process t = Process.Start(k)) { if (t != null) t.WaitForExit(10000); }
                }
            }
            catch (Exception) { }
            try { if (!p.HasExited) p.Kill(); } catch (Exception) { }
        }
    }
}
