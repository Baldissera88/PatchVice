namespace PatchVice
{
    using System;
    using System.Collections.Generic;
    using System.Diagnostics;
    using System.Runtime.InteropServices;
    using System.Text;
    using System.Text.RegularExpressions;
    using System.Threading;

    // Keeps vendor installers from restarting the PC by themselves: the switches of the install command, and a watch that
    // stops a restart that an installer started anyway.
    public static class VendorRestartRules
    {
        public const string HistoryId = "restart-blocked";

        // Switches that mean "restart after the update", for every vendor.
        // /reboot, -reboot, --reboot, /forcereboot, /forcerestart (also --forcereboot and so on).
        static readonly Regex AnyReboot = new Regex(@"(?<![\w\-/%\\.:])(?:--?|/)(?:reboot|forcereboot|forcerestart)(?![\w\-:=\\/.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // HP (-r) and Dell (/r) use the short one.
        static readonly Regex ShortReboot = new Regex(@"(?<![\w\-/%\\.:])(?:-|/)r(?![\w\-:=\\/.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // Dell: /r glued to short switches, "/s/r" or "/s/r/l=log" (after one or more of them), or "/r/s" (before one).
        static readonly Regex DellGluedAfter = new Regex(@"(?<=(?:^|\s)(?:/[A-Za-z0-9])+)/r(?![\w\-:=\\.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex DellGluedBefore = new Regex(@"(?<![\w\-/%\\.:])/r(?=/[A-Za-z0-9])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // HP flash tools: a flag group made of the known letters s, b and r (-sr, -rb, -sbr). Other letters (-p for the password) are not touched.
        static readonly Regex HpFlagGroup = new Regex(@"(?<![\w\-/%\\.:])-([sbrSBR]{2,})(?![\w\-:=\\/.])", RegexOptions.CultureInvariant);
        static readonly Regex HpFlashTool = new Regex(@"hp(?:firmware|bios)updrec", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        // REBOOT=Force, REBOOT="Force" or REBOOT=\"Force\" (inside a quoted cmd line); not REBOOTPROMPT= or MYREBOOT=.
        static readonly Regex RebootProperty = new Regex(@"(?<![\w])REBOOT=(?:\\?""[^""\\]*\\?""|\w*)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex MsiForce = new Regex(@"(?<![\w\-/%\\.:])/(?:forcerestart|promptrestart)(?![\w\-:=\\/.])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex Spaces = new Regex(@"[ \t]{2,}", RegexOptions.CultureInvariant);

        // The command with every restart switch taken out and the "do not restart" switches put in. changes says what was done,
        // for the log. Placeholders (%FILE%, %DIR%) are left as they are.
        public static string Neutralize(string command, Vendor vendor, List<string> changes)
        {
            if (string.IsNullOrEmpty(command)) return command;
            string s = command.Trim();
            string exe, args;
            PatchProcessRules.Split(s, out exe, out args);
            if (args.Length == 0) return command;
            string head = s.Substring(0, s.Length - args.Length);

            string a = args;
            a = Strip(a, AnyReboot, "a reboot switch", changes);
            if (vendor == Vendor.HP || vendor == Vendor.Dell) a = Strip(a, ShortReboot, vendor == Vendor.HP ? "-r (restart after the update)" : "/r (restart after the update)", changes);
            if (vendor == Vendor.Dell)
            {
                a = Strip(a, DellGluedAfter, "/r (restart after the update)", changes);
                a = Strip(a, DellGluedBefore, "/r (restart after the update)", changes);
            }
            if (vendor == Vendor.HP && HpFlashTool.IsMatch(s))
            {
                string g = HpFlagGroup.Replace(a, delegate (Match m)
                {
                    string letters = m.Groups[1].Value;
                    string kept = letters.Replace("r", "").Replace("R", "");
                    if (kept.Length == letters.Length) return m.Value;
                    return kept.Length == 0 ? "" : "-" + kept;
                });
                if (g != a) Note(changes, "removed -r (restart after the update)");
                a = g;
            }

            string name = ExeName(exe);
            if (name == "msiexec")
            {
                a = Strip(a, MsiForce, "a restart switch of msiexec", changes);
                if (a.IndexOf("/norestart", StringComparison.OrdinalIgnoreCase) < 0) { a += " /norestart"; Note(changes, "added /norestart"); }
                if (RebootProperty.IsMatch(a))
                {
                    string r = RebootProperty.Replace(a, "REBOOT=ReallySuppress");
                    if (r != a) Note(changes, "REBOOT=ReallySuppress");
                    a = r;
                }
                else { a += " REBOOT=ReallySuppress"; Note(changes, "added REBOOT=ReallySuppress"); }
            }
            else
            {
                if (RebootProperty.IsMatch(a))
                {
                    string r = RebootProperty.Replace(a, "REBOOT=ReallySuppress");
                    if (r != a) Note(changes, "REBOOT=ReallySuppress");
                    a = r;
                }
                // Inno Setup (/VERYSILENT or /SILENT): /NORESTART.
                if ((a.IndexOf("/VERYSILENT", StringComparison.OrdinalIgnoreCase) >= 0 || Regex.IsMatch(a, @"(?<![\w\-/])/SILENT(?![\w])", RegexOptions.IgnoreCase)) &&
                    a.IndexOf("/NORESTART", StringComparison.OrdinalIgnoreCase) < 0)
                {
                    a += " /NORESTART";
                    Note(changes, "added /NORESTART");
                }
            }
            a = Spaces.Replace(a, " ").Trim();
            return a.Length == 0 ? head.TrimEnd() : head + a;
        }

        static string Strip(string a, Regex re, string what, List<string> changes)
        {
            string r = re.Replace(a, "");
            if (r != a) Note(changes, "removed " + what);
            return r;
        }

        static void Note(List<string> changes, string text)
        {
            if (changes != null && !changes.Contains(text)) changes.Add(text);
        }

        static string ExeName(string exe)
        {
            string n = (exe ?? "").Trim().Trim('"').Replace('/', '\\');
            int i = n.LastIndexOf('\\');
            if (i >= 0) n = n.Substring(i + 1);
            n = n.Trim().ToLowerInvariant();
            return n.EndsWith(".exe", StringComparison.Ordinal) ? n.Substring(0, n.Length - 4) : n;
        }

        public const string ScriptRestartMessage = "This package's script may restart the PC; install it in the restart window.";

        static readonly Regex ScriptPath = new Regex("\"([^\"]+\\.(?:cmd|bat))\"|([^\\s\"]+\\.(?:cmd|bat))", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ShutdownLine = new Regex(@"(?:^|[\s&|(@""\\])shutdown(?:\.exe)?(?=[\s""]|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex ShutdownRestartSwitch = new Regex(@"(?<![\w\-/])[-/][rg](?![\w])", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
        static readonly Regex HpToolName = new Regex(@"hp(?:firmware|bios)updrec\w*(?:\.exe)?""?", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

        // The .cmd or .bat file that an install command runs (cmd.exe /c "...\x.cmd" args), or null.
        public static string ScriptOf(string command)
        {
            if (string.IsNullOrEmpty(command)) return null;
            Match m = ScriptPath.Match(command);
            if (!m.Success) return null;
            return m.Groups[1].Success ? m.Groups[1].Value : m.Groups[2].Value;
        }

        // True when the text of a script restarts the PC: "shutdown" with /r or /g, or a restart switch on a line that runs
        // HpFirmwareUpdRec or HPBIOSUPDREC. Comment lines (rem, ::) do not count.
        public static bool ScriptMayRestart(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (string raw in text.Split('\n'))
            {
                string line = raw.Trim().Trim('\r', '\t', ' ');
                if (line.Length == 0 || line.StartsWith("::", StringComparison.Ordinal)) continue;
                if (Regex.IsMatch(line, @"^(@\s*)?rem(\s|$)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                Match sd = ShutdownLine.Match(line);
                if (sd.Success && ShutdownRestartSwitch.IsMatch(line.Substring(sd.Index))) return true;
                Match hp = HpToolName.Match(line);
                if (hp.Success)
                {
                    List<string> changes = new List<string>();
                    Neutralize("HpFirmwareUpdRec.exe " + line.Substring(hp.Index + hp.Length), Vendor.HP, changes);
                    foreach (string c in changes) if (c.StartsWith("removed", StringComparison.Ordinal)) return true;
                }
            }
            return false;
        }

        // The words of a stopped restart, for the history.
        public static string StoppedText(string package)
        {
            return "Stopped a restart started by " + (string.IsNullOrEmpty(package) ? "an installer" : package);
        }
    }

    // Windows says whether a shutdown or restart is in progress.
    public interface IShutdownProbe
    {
        bool ShutdownPending();
    }

    public interface IShutdownAbort
    {
        // shutdown.exe /a. True when Windows took the abort.
        bool Abort();
    }

    public sealed class WindowsShutdownProbe : IShutdownProbe
    {
        [DllImport("user32.dll")]
        static extern int GetSystemMetrics(int index);

        const int SM_SHUTTINGDOWN = 0x2000;

        public bool ShutdownPending()
        {
            if (System.IO.Path.DirectorySeparatorChar != '\\') return false;
            try { return GetSystemMetrics(SM_SHUTTINGDOWN) != 0; }
            catch (Exception) { return false; }
        }
    }

    public sealed class WindowsShutdownAbort : IShutdownAbort
    {
        public bool Abort()
        {
            try
            {
                string exe = PatchProcessRules.ResolveSystemTool("shutdown.exe");
                ProcessStartInfo psi = new ProcessStartInfo(exe, "/a");
                psi.UseShellExecute = false;
                psi.CreateNoWindow = true;
                using (Process p = Process.Start(psi))
                {
                    if (p == null) return false;
                    p.WaitForExit(10000);
                    return p.HasExited && p.ExitCode == 0;
                }
            }
            catch (Exception) { return false; }
        }
    }

    // Watches one install. While it is active, a restart that Windows reports (and that was not there before the install, and that
    // nobody asked for) is aborted and counted. Poll does one check; Around runs it every 2 seconds on a thread while a job runs, and
    // for a few seconds after, because an installer can start the restart just as it ends.
    public sealed class RestartWatch
    {
        public const int PollMilliseconds = 2000;
        public const int DefaultGraceSeconds = 10;

        // Seconds to keep watching after the installer ended, and how to wait one step (tests replace both).
        public int GraceSeconds = DefaultGraceSeconds;
        public Action<int> Sleep;

        readonly IShutdownProbe probe;
        readonly IShutdownAbort abort;
        readonly Func<bool> userAsked;
        readonly Action<string> onStopped;
        readonly object gate = new object();
        bool active;
        bool pendingAtStart;
        string package;
        int stopped;

        // userAsked: true while a restart that the user or PatchVice asked for is on its way (not touched). onStopped gets the package.
        public RestartWatch(IShutdownProbe probe, IShutdownAbort abort, Func<bool> userAsked, Action<string> onStopped)
        {
            if (probe == null) throw new ArgumentNullException("probe");
            if (abort == null) throw new ArgumentNullException("abort");
            this.probe = probe;
            this.abort = abort;
            this.userAsked = userAsked;
            this.onStopped = onStopped;
        }

        public int Stopped { get { lock (gate) return stopped; } }
        public bool Active { get { lock (gate) return active; } }

        public void Begin(string packageName)
        {
            lock (gate)
            {
                package = packageName;
                stopped = 0;
                // A restart that is already on its way when the install starts is not the installer's.
                pendingAtStart = Safe(probe);
                active = true;
            }
        }

        public int End()
        {
            lock (gate) { active = false; return stopped; }
        }

        static bool Safe(IShutdownProbe p)
        {
            try { return p.ShutdownPending(); }
            catch (Exception) { return false; }
        }

        // One check. Returns true when a restart was stopped.
        public bool Poll()
        {
            string name;
            lock (gate)
            {
                if (!active) return false;
                if (!Safe(probe)) { pendingAtStart = false; return false; }
                if (pendingAtStart) return false;
                name = package;
            }
            bool ours = false;
            try { ours = userAsked != null && userAsked(); }
            catch (Exception) { ours = false; }
            if (ours) return false;
            bool done = false;
            try { done = abort.Abort(); }
            catch (Exception) { done = false; }
            if (!done) return false;
            lock (gate) stopped++;
            if (onStopped != null) { try { onStopped(name); } catch (Exception) { } }
            return true;
        }

        // Runs work with the watch on a thread, then keeps watching for the grace time. Returns what work returned.
        public T Around<T>(string packageName, Func<T> work)
        {
            int graceSeconds = GraceSeconds;
            Action<int> sleep = Sleep;
            Begin(packageName);
            Thread t = new Thread(delegate ()
            {
                while (Active)
                {
                    try { Poll(); } catch (Exception) { }
                    Thread.Sleep(PollMilliseconds);
                }
            });
            t.IsBackground = true;
            t.Start();
            try
            {
                return work();
            }
            finally
            {
                int waited = 0;
                int step = 1;
                while (waited < graceSeconds)
                {
                    if (sleep != null) sleep(step); else Thread.Sleep(step * 1000);
                    waited += step;
                }
                End();
                try { t.Join(PollMilliseconds + 1000); } catch (Exception) { }
            }
        }

        // The real watch: the system probe, shutdown.exe /a.
        public static RestartWatch ForThisPc(Func<bool> userAsked, Action<string> onStopped)
        {
            return new RestartWatch(new WindowsShutdownProbe(), new WindowsShutdownAbort(), userAsked, onStopped);
        }
    }
}
